using System.Buffers.Binary;
using Boulder.Protocol;
using Boulder.Protocol.Packets;
using Boulder.Sdk;
using Boulder.Sdk.Events;
using Boulder.Sdk.Gameplay;

namespace Boulder.Engine.Otapi.Events;

/// <summary>
/// Turns inbound client packets into typed Boulder events and gameplay-rule evaluations.
/// Runs before vanilla processes the packet. Modifications are patched into the payload in place;
/// a <c>false</c> result drops the packet. Field offsets follow the MessageBuffer.GetData reader
/// order, identical in OTAPI 3.3.14 and 3.3.15 for every packet handled here.
/// </summary>
internal sealed class PacketEventTranslator
{
    private const int NewWorldItemIndex = 400; // Client sends this index when it drops a new item.
    private const int FirstEquipmentSlot = 59;
    private const int FirstStorageSlot = 99;

    private readonly IEventBus _events;
    private readonly Func<IGameplayRulesEngine?> _rules;
    private readonly IPacketEngineView _view;

    public PacketEventTranslator(IEventBus events, Func<IGameplayRulesEngine?> rules, IPacketEngineView view)
    {
        _events = events;
        _rules = rules;
        _view = view;
    }

    /// <summary>Packet 1 arrives before a player object exists.</summary>
    public bool TranslateConnectRequest(int clientId, string ipAddress, ReadOnlySpan<byte> payload, string serverVersion, out string? reason)
    {
        reason = null;
        if (!CommonPacketParsers.TryParseConnectRequest(payload, out ConnectRequestPacket request))
        {
            return true;
        }

        if (_events.HasSubscribers<ProtocolValidationEvent>())
        {
            var validation = new ProtocolValidationEvent(clientId, request.VersionString, serverVersion,
                string.Equals(request.VersionString, serverVersion, StringComparison.Ordinal));
            if (!Passes(validation))
            {
                reason = validation.CancelReason ?? "Protocol validation rejected the connection.";
                return false;
            }
        }

        if (_events.HasSubscribers<PlayerConnectingEvent>())
        {
            var connecting = new PlayerConnectingEvent(clientId, ipAddress, request.VersionString);
            if (!Passes(connecting))
            {
                reason = connecting.CancelReason ?? "Connection rejected.";
                return false;
            }
        }

        return true;
    }

    public bool Translate(IBoulderPlayer player, byte rawPacketId, Span<byte> payload)
    {
        int client = player.Index;
        return (PacketId)rawPacketId switch
        {
            PacketId.PlayerSlot => InventorySlot(player, payload),
            PacketId.PlayerSpawn => Spawn(player, payload),
            PacketId.PlayerUpdate => Update(player, payload),
            PacketId.TileEdit => TileEdit(player, payload),
            PacketId.PlaceObject => PlaceObject(player, payload),
            PacketId.LiquidSet => Liquid(player, payload),
            PacketId.DoorUse => Interaction(player, "door", payload, 1, resyncTile: true),
            PacketId.SignRead => Interaction(player, "sign-read", payload, 0),
            PacketId.SignNew => Interaction(player, "sign-edit", payload, 2),
            PacketId.HitSwitch => Interaction(player, "switch", payload, 0),
            PacketId.ItemDrop => ItemSync(player, payload),
            (PacketId)151 => ItemRemoved(player, payload),
            PacketId.ProjectileNew => ProjectileSync(player, payload),
            PacketId.TogglePvp => Pvp(player, payload),
            PacketId.PlayerTeam or (PacketId)157 => TeamChange(player, payload),
            PacketId.ChestGetContents => ChestOpen(player, payload),
            PacketId.ChestOpen => ChestSync(player, payload),
            PacketId.EffectHeal => Heal(player, payload),
            PacketId.NpcTalk => NpcTalk(player, payload),
            PacketId.CatchNpc => CatchNpc(player, payload),
            PacketId.ReleaseNpc => ReleaseNpc(player, payload),
            PacketId.PlayerBuff => BuffList(player, payload),
            PacketId.PlayerAddBuff => AddBuff(player, payload),
            PacketId.SpawnBossOrInvasion => Summon(player, payload),
            PacketId.Teleport => Teleport(player, payload),
            PacketId.PlayerHurtV2 => Hurt(player, payload),
            PacketId.PlayerDeathV2 => Death(player, payload),
            PacketId.FinishedConnectingToServer => Initialized(player),
            _ => true
        };
    }

    private bool InventorySlot(IBoulderPlayer player, Span<byte> payload)
    {
        PacketCodec<PlayerSlotPacket> codec = PacketCodecs.Get<PlayerSlotPacket>()!;
        if (!codec.TryParse(payload, out PlayerSlotPacket packet))
        {
            return true;
        }

        int client = player.Index;
        ItemSlotState before = _view.InventorySlot(client, packet.Slot);
        short type = packet.ItemType;
        short stack = packet.Stack;
        byte prefix = packet.Prefix;
        bool allowed = true;

        if (_events.HasSubscribers<PlayerInventoryUpdateEvent>())
        {
            var evt = new PlayerInventoryUpdateEvent(player, packet.Slot, type, stack, prefix, packet.Favorited);
            allowed = Passes(evt);
            (type, stack, prefix) = (evt.ItemType, evt.Stack, evt.Prefix);
        }

        bool sameItem = before.Type != 0 && before.Type == type;
        if (allowed && packet.Slot >= FirstEquipmentSlot && packet.Slot < FirstStorageSlot &&
            (before.Type != type || before.Prefix != prefix) && _events.HasSubscribers<PlayerEquipmentChangeEvent>())
        {
            allowed = Passes(new PlayerEquipmentChangeEvent(player, packet.Slot, type, prefix));
        }

        // A stack decrease also happens when the player moves or splits a stack; the server cannot tell them apart.
        if (allowed && sameItem && stack < before.Stack && _events.HasSubscribers<ItemConsumeEvent>())
        {
            allowed = Passes(new ItemConsumeEvent(player, packet.Slot, type, before.Stack, stack));
        }

        if (allowed && sameItem && prefix != before.Prefix && _events.HasSubscribers<ItemPrefixChangeEvent>())
        {
            var evt = new ItemPrefixChangeEvent(player, type, (byte)before.Prefix, prefix);
            allowed = Passes(evt);
            prefix = evt.NewPrefix;
        }

        if (!allowed)
        {
            _view.ResyncInventorySlot(client, packet.Slot);
            return false;
        }

        if (type != packet.ItemType || stack != packet.Stack || prefix != packet.Prefix)
        {
            PlayerSlotPacket updated = packet with { ItemType = type, Stack = stack, Prefix = prefix };
            codec.Patch!(in updated, payload);
        }

        return true;
    }

    private bool Spawn(IBoulderPlayer player, Span<byte> payload)
    {
        if (payload.Length < 15)
        {
            return true;
        }

        short x = I16(payload, 1);
        short y = I16(payload, 3);
        byte context = payload[14]; // PlayerSpawnContext: 0 ReviveFromDeath, 1 SpawningIntoWorld, 2 Recall, 3 TeamSwap.

        if (_events.HasSubscribers<PlayerSpawnEvent>())
        {
            var evt = new PlayerSpawnEvent(player, x, y, context);
            if (!Passes(evt))
            {
                return false;
            }

            (x, y) = (ClampShort(evt.SpawnX), ClampShort(evt.SpawnY));
        }

        if (context == 0 && _events.HasSubscribers<PlayerRespawnEvent>())
        {
            var evt = new PlayerRespawnEvent(player, x, y);
            _events.Publish(evt);
            (x, y) = (ClampShort(evt.SpawnX), ClampShort(evt.SpawnY));
        }

        Write16(payload, 1, x);
        Write16(payload, 3, y);
        return true;
    }

    private bool Update(IBoulderPlayer player, Span<byte> payload)
    {
        if (payload.Length < 14)
        {
            return true;
        }

        int client = player.Index;
        float toX = F32(payload, 6);
        float toY = F32(payload, 10);
        bool hasVelocity = (payload[2] & 0x04) != 0 && payload.Length >= 22;

        if (_events.HasSubscribers<PlayerMoveEvent>())
        {
            (float fromX, float fromY) = _view.PlayerPosition(client);
            if (fromX != toX || fromY != toY)
            {
                var move = new PlayerMoveEvent(player, fromX, fromY, toX, toY,
                    hasVelocity ? F32(payload, 14) : 0f, hasVelocity ? F32(payload, 18) : 0f);
                if (!Passes(move))
                {
                    _view.ResyncPosition(client);
                    return false;
                }
            }
        }

        bool startsUsing = (payload[1] & 0x20) != 0 && !_view.IsUsingItem(client);
        if (startsUsing &&
            (_events.HasSubscribers<PlayerItemUseEvent>() || _events.HasSubscribers<ItemUseEvent>()))
        {
            int slot = payload[5];
            ItemSlotState held = _view.SelectedItem(client, slot);
            var playerUse = new PlayerItemUseEvent(player, slot, held.Type, held.Prefix);
            bool allowed = Passes(playerUse) &&
                Passes(new ItemUseEvent(player, held.Type, held.Stack, (byte)held.Prefix));
            if (!allowed)
            {
                // Clear only the "use item" control so movement still syncs.
                payload[1] = (byte)(payload[1] & ~0x20);
            }
        }

        return true;
    }

    private bool TileEdit(IBoulderPlayer player, Span<byte> payload)
    {
        PacketCodec<TileEditPacket> codec = PacketCodecs.Get<TileEditPacket>()!;
        if (!codec.TryParse(payload, out TileEditPacket packet))
        {
            return true;
        }

        int client = player.Index;
        int x = packet.TileX;
        int y = packet.TileY;
        bool isTileKill = packet.Action is 0 or 4 or 20;
        bool isTilePlace = packet.Action is 1 or 21;
        bool isWallKill = packet.Action == 2;
        bool isWallPlace = packet.Action is 3 or 22;
        short data = packet.Data;
        byte style = packet.Flags;

        string? ruleKind = isTileKill || isWallKill ? "mine" : isTilePlace || isWallPlace ? "build" : null;
        if (ruleKind is not null && !AllowInteraction(ruleKind, player, x, y, data))
        {
            _view.ResyncTile(client, x, y);
            return false;
        }

        bool allowed = true;
        if (_events.HasSubscribers<WorldTileUpdateEvent>())
        {
            var evt = new WorldTileUpdateEvent(player, packet.Action, x, y, data, style);
            allowed = Passes(evt);
            data = evt.TileData;
        }

        if (allowed && isTileKill && _events.HasSubscribers<WorldTileBreakEvent>())
        {
            allowed = Passes(new WorldTileBreakEvent(player, x, y, _view.TileTypeAt(x, y), failOnly: data == 1));
        }
        else if (allowed && isTilePlace && _events.HasSubscribers<WorldTilePlaceEvent>())
        {
            var evt = new WorldTilePlaceEvent(player, x, y, data, style);
            allowed = Passes(evt);
            data = ClampShort(evt.TileType);
            style = (byte)Math.Clamp(evt.Style, 0, byte.MaxValue);
        }
        else if (allowed && (isWallKill || isWallPlace) && _events.HasSubscribers<WorldWallUpdateEvent>())
        {
            var evt = new WorldWallUpdateEvent(player, x, y, (ushort)Math.Max((short)0, data), isWallKill);
            allowed = Passes(evt);
            if (isWallPlace)
            {
                data = ClampShort(evt.WallType);
            }
        }

        if (!allowed)
        {
            _view.ResyncTile(client, x, y);
            return false;
        }

        if (data != packet.Data || style != packet.Flags)
        {
            TileEditPacket updated = packet with { Data = data, Flags = style };
            codec.Patch!(in updated, payload);
        }

        return true;
    }

    private bool PlaceObject(IBoulderPlayer player, Span<byte> payload)
    {
        PacketCodec<PlaceObjectPacket> codec = PacketCodecs.Get<PlaceObjectPacket>()!;
        if (!codec.TryParse(payload, out PlaceObjectPacket packet))
        {
            return true;
        }

        if (!AllowInteraction("build", player, packet.TileX, packet.TileY, packet.TileType))
        {
            _view.ResyncTile(player.Index, packet.TileX, packet.TileY);
            return false;
        }

        if (_events.HasSubscribers<WorldTilePlaceEvent>())
        {
            var evt = new WorldTilePlaceEvent(player, packet.TileX, packet.TileY, packet.TileType, packet.Style);
            if (!Passes(evt))
            {
                _view.ResyncTile(player.Index, packet.TileX, packet.TileY);
                return false;
            }

            PlaceObjectPacket updated = packet with { TileType = ClampShort(evt.TileType), Style = ClampShort(evt.Style) };
            codec.Patch!(in updated, payload);
        }

        return true;
    }

    private bool Liquid(IBoulderPlayer player, Span<byte> payload)
    {
        PacketCodec<LiquidSetPacket> codec = PacketCodecs.Get<LiquidSetPacket>()!;
        if (!codec.TryParse(payload, out LiquidSetPacket packet))
        {
            return true;
        }

        if (!AllowInteraction("build", player, packet.TileX, packet.TileY, packet.LiquidType))
        {
            _view.ResyncTile(player.Index, packet.TileX, packet.TileY);
            return false;
        }

        if (_events.HasSubscribers<WorldLiquidUpdateEvent>())
        {
            var evt = new WorldLiquidUpdateEvent(player, packet.TileX, packet.TileY, packet.Amount, packet.LiquidType);
            if (!Passes(evt))
            {
                _view.ResyncTile(player.Index, packet.TileX, packet.TileY);
                return false;
            }

            LiquidSetPacket updated = packet with { Amount = evt.Amount, LiquidType = evt.LiquidType };
            codec.Patch!(in updated, payload);
        }

        return true;
    }

    private bool Interaction(IBoulderPlayer player, string kind, ReadOnlySpan<byte> payload, int coordinateOffset, bool resyncTile = false)
    {
        if (!_events.HasSubscribers<PlayerInteractionEvent>() || payload.Length < coordinateOffset + 4)
        {
            return true;
        }

        int x = I16(payload, coordinateOffset);
        int y = I16(payload, coordinateOffset + 2);
        if (Passes(new PlayerInteractionEvent(player, kind, x, y)))
        {
            return true;
        }

        if (resyncTile)
        {
            _view.ResyncTile(player.Index, x, y);
        }

        return false;
    }

    private bool ItemSync(IBoulderPlayer player, Span<byte> payload)
    {
        if (payload.Length < 24)
        {
            return true;
        }

        int index = I16(payload, 0);
        float x = F32(payload, 2);
        float y = F32(payload, 6);
        short stack = I16(payload, 18);
        byte prefix = payload[20];
        short type = I16(payload, 22);

        if (index != NewWorldItemIndex)
        {
            if ((type == 0 || stack <= 0) && _view.TryGetWorldItem(index, out ItemSlotState item, out int reservedFor) &&
                reservedFor == player.Index)
            {
                NotifyPickup(player, index, item);
            }

            return true;
        }

        if (type == 0 || stack <= 0)
        {
            return true;
        }

        int newType = type;
        int newStack = stack;
        byte newPrefix = prefix;
        bool allowed = true;

        if (_events.HasSubscribers<PlayerItemDropEvent>())
        {
            var evt = new PlayerItemDropEvent(player, index, newType, newStack, newPrefix, x, y);
            allowed = Passes(evt);
            (newType, newStack, newPrefix) = (evt.ItemType, evt.Stack, evt.Prefix);
        }

        if (allowed && _events.HasSubscribers<ItemDropEvent>())
        {
            var evt = new ItemDropEvent(index, newType, newStack, newPrefix, x, y, player);
            allowed = Passes(evt);
            (newType, newStack, newPrefix) = (evt.ItemType, evt.Stack, evt.Prefix);
        }

        if (!allowed)
        {
            // The client already removed the stack from its inventory: hand it back so nothing is lost.
            _view.ReturnDroppedItem(player.Index, type, stack, prefix);
            return false;
        }

        Write16(payload, 18, ClampShort(newStack));
        payload[20] = newPrefix;
        Write16(payload, 22, ClampShort(newType));
        return true;
    }

    private bool ItemRemoved(IBoulderPlayer player, ReadOnlySpan<byte> payload)
    {
        if (payload.Length >= 2 && _view.TryGetWorldItem(I16(payload, 0), out ItemSlotState item, out int reservedFor) &&
            reservedFor == player.Index)
        {
            NotifyPickup(player, I16(payload, 0), item);
        }

        return true;
    }

    private void NotifyPickup(IBoulderPlayer player, int index, ItemSlotState item)
    {
        bool cancelled = false;
        if (_events.HasSubscribers<PlayerItemPickupEvent>())
        {
            cancelled |= !Passes(new PlayerItemPickupEvent(player, index, item.Type, item.Stack));
        }

        if (_events.HasSubscribers<ItemPickupEvent>())
        {
            cancelled |= !Passes(new ItemPickupEvent(player, index, item.Type, item.Stack));
        }

        if (cancelled)
        {
            _view.Warn($"Item pickup by slot {player.Index} cannot be cancelled: the vanilla client already holds the item (keeping the world copy would duplicate it).");
        }
    }

    private bool ProjectileSync(IBoulderPlayer player, Span<byte> payload)
    {
        // key(4) position(8) velocity(8) type(2) flags(1) [flags2(1)] [ai0] [ai1] [banner(2)] [damage(2)] [knockback(4)] ...
        if (payload.Length < 23 || !_events.HasSubscribers<ProjectileSpawnEvent>())
        {
            return true;
        }

        int key = I32(payload, 0);
        if (_view.TryGetProjectile(key, out _))
        {
            return true; // Update of an existing projectile, not a spawn.
        }

        byte flags = payload[22];
        int offset = 23 + ((flags & 0x04) != 0 ? 1 : 0);
        offset += (flags & 0x01) != 0 ? 4 : 0;
        offset += (flags & 0x02) != 0 ? 4 : 0;
        offset += (flags & 0x08) != 0 ? 2 : 0;
        int damageOffset = (flags & 0x10) != 0 ? offset : -1;
        offset += (flags & 0x10) != 0 ? 2 : 0;
        int knockBackOffset = (flags & 0x20) != 0 ? offset : -1;
        if ((damageOffset >= 0 && damageOffset + 2 > payload.Length) || (knockBackOffset >= 0 && knockBackOffset + 4 > payload.Length))
        {
            return true;
        }

        float x = F32(payload, 4);
        float y = F32(payload, 8);
        short damage = damageOffset >= 0 ? I16(payload, damageOffset) : (short)0;
        float knockBack = knockBackOffset >= 0 ? F32(payload, knockBackOffset) : 0f;

        var evt = new ProjectileSpawnEvent((key >> 8) & 0x3FF, I16(payload, 20), player.Index, x, y,
            F32(payload, 12), F32(payload, 16), damage, knockBack, player);
        if (!Passes(evt))
        {
            _view.DestroyClientProjectile(player.Index, key, x, y);
            return false;
        }

        WriteF32(payload, 12, evt.VelocityX);
        WriteF32(payload, 16, evt.VelocityY);
        Write16(payload, 20, ClampShort(evt.ProjectileType));
        if (damageOffset >= 0)
        {
            Write16(payload, damageOffset, ClampShort(evt.Damage));
        }

        if (knockBackOffset >= 0)
        {
            WriteF32(payload, knockBackOffset, evt.KnockBack);
        }

        return true;
    }

    private bool Pvp(IBoulderPlayer player, Span<byte> payload)
    {
        PacketCodec<PvpTogglePacket> codec = PacketCodecs.Get<PvpTogglePacket>()!;
        if (!codec.TryParse(payload, out PvpTogglePacket packet))
        {
            return true;
        }

        if (packet.Enabled && !AllowInteraction("pvp", player, -1, -1, 0))
        {
            _view.ResyncPvp(player.Index);
            return false;
        }

        if (_events.HasSubscribers<PlayerPvpToggleEvent>())
        {
            var evt = new PlayerPvpToggleEvent(player, packet.Enabled);
            if (!Passes(evt))
            {
                _view.ResyncPvp(player.Index);
                return false;
            }

            PvpTogglePacket updated = packet with { Enabled = evt.Enabled };
            codec.Patch!(in updated, payload);
        }

        return true;
    }

    private bool TeamChange(IBoulderPlayer player, Span<byte> payload)
    {
        PacketCodec<PlayerTeamPacket> codec = PacketCodecs.Get<PlayerTeamPacket>()!;
        if (!_events.HasSubscribers<PlayerTeamChangeEvent>() || !codec.TryParse(payload, out PlayerTeamPacket packet))
        {
            return true;
        }

        var evt = new PlayerTeamChangeEvent(player, _view.Team(player.Index), packet.Team);
        if (!Passes(evt))
        {
            _view.ResyncTeam(player.Index);
            return false;
        }

        PlayerTeamPacket updated = packet with { Team = evt.NewTeam };
        codec.Patch!(in updated, payload);
        return true;
    }

    private bool ChestOpen(IBoulderPlayer player, ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 4 || !_events.HasSubscribers<WorldChestOpenEvent>())
        {
            return true;
        }

        int x = I16(payload, 0);
        int y = I16(payload, 2);
        int chest = _view.FindChest(x, y);
        return chest < 0 || Passes(new WorldChestOpenEvent(player, chest, x, y));
    }

    private bool ChestSync(IBoulderPlayer player, ReadOnlySpan<byte> payload)
    {
        if (payload.Length >= 2 && I16(payload, 0) == -1 && _events.HasSubscribers<WorldChestCloseEvent>())
        {
            int open = _view.OpenChest(player.Index);
            if (open != -1)
            {
                _events.Publish(new WorldChestCloseEvent(player, open));
            }
        }

        return true;
    }

    private bool Heal(IBoulderPlayer player, Span<byte> payload)
    {
        PacketCodec<PlayerHealPacket> codec = PacketCodecs.Get<PlayerHealPacket>()!;
        if (!_events.HasSubscribers<PlayerHealEvent>() || !codec.TryParse(payload, out PlayerHealPacket packet))
        {
            return true;
        }

        var evt = new PlayerHealEvent(player, packet.Amount);
        if (!Passes(evt))
        {
            return false;
        }

        PlayerHealPacket updated = packet with { Amount = ClampShort(evt.Amount) };
        codec.Patch!(in updated, payload);
        return true;
    }

    private bool NpcTalk(IBoulderPlayer player, ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 3 || !_events.HasSubscribers<NpcInteractionEvent>())
        {
            return true;
        }

        int npc = I16(payload, 1);
        return npc < 0 || Passes(new NpcInteractionEvent(player, npc, _view.NpcType(npc), "talk"));
    }

    private bool CatchNpc(IBoulderPlayer player, ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 2 || !_events.HasSubscribers<NpcInteractionEvent>())
        {
            return true;
        }

        int npc = I16(payload, 0);
        return Passes(new NpcInteractionEvent(player, npc, _view.NpcType(npc), "catch"));
    }

    private bool ReleaseNpc(IBoulderPlayer player, ReadOnlySpan<byte> payload) =>
        payload.Length < 11 || !_events.HasSubscribers<NpcInteractionEvent>() ||
        Passes(new NpcInteractionEvent(player, -1, I16(payload, 8), "release"));

    private bool BuffList(IBoulderPlayer player, Span<byte> payload)
    {
        bool wantsApply = _events.HasSubscribers<PlayerBuffApplyEvent>();
        bool wantsRemove = _events.HasSubscribers<PlayerBuffRemoveEvent>();
        if (!wantsApply && !wantsRemove)
        {
            return true;
        }

        IReadOnlyList<int> before = _view.Buffs(player.Index);
        var after = new List<int>();
        for (int offset = 1; offset + 2 <= payload.Length; offset += 2)
        {
            ushort buff = BinaryPrimitives.ReadUInt16LittleEndian(payload[offset..]);
            if (buff == 0)
            {
                break;
            }

            after.Add(buff);
            if (wantsApply && !before.Contains(buff))
            {
                // Packet 50 carries no durations: DurationTicks is 0 and changing it has no effect.
                var evt = new PlayerBuffApplyEvent(player, buff, 0);
                if (!Passes(evt))
                {
                    return false;
                }

                if (evt.BuffType is > 0 and <= ushort.MaxValue)
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(payload[offset..], (ushort)evt.BuffType);
                }
            }
        }

        if (wantsRemove)
        {
            for (int slot = 0; slot < before.Count; slot++)
            {
                if (before[slot] > 0 && !after.Contains(before[slot]) &&
                    !Passes(new PlayerBuffRemoveEvent(player, before[slot], slot)))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private bool AddBuff(IBoulderPlayer sender, Span<byte> payload)
    {
        PacketCodec<PlayerAddBuffPacket> codec = PacketCodecs.Get<PlayerAddBuffPacket>()!;
        if (!_events.HasSubscribers<PlayerBuffApplyEvent>() || !codec.TryParse(payload, out PlayerAddBuffPacket packet))
        {
            return true;
        }

        IBoulderPlayer target = _view.GetPlayer(packet.TargetPlayerId) ?? sender;
        var evt = new PlayerBuffApplyEvent(target, packet.BuffType, packet.DurationTicks);
        if (!Passes(evt))
        {
            return false;
        }

        PlayerAddBuffPacket updated = packet with
        {
            BuffType = (ushort)Math.Clamp(evt.BuffType, 0, ushort.MaxValue),
            DurationTicks = evt.DurationTicks
        };
        codec.Patch!(in updated, payload);
        return true;
    }

    private bool Summon(IBoulderPlayer player, ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 4)
        {
            return true;
        }

        short code = I16(payload, 2);
        if (!AllowInteraction("progression", player, -1, -1, code))
        {
            return false;
        }

        return !_events.HasSubscribers<WorldEventStartEvent>() ||
            Passes(new WorldEventStartEvent(code >= 0 ? $"boss:{code}" : $"summon:{code}", triggeredBy: player));
    }

    private bool Teleport(IBoulderPlayer player, Span<byte> payload)
    {
        // flags(1) id(2) position(8). Bit 0 set = NPC teleport, not a player.
        if (payload.Length < 12 || (payload[0] & 0x01) != 0 || !_events.HasSubscribers<PlayerTeleportEvent>())
        {
            return true;
        }

        var evt = new PlayerTeleportEvent(player, F32(payload, 3), F32(payload, 7), payload[11]);
        if (!Passes(evt))
        {
            _view.ResyncPosition(player.Index);
            return false;
        }

        WriteF32(payload, 3, evt.TargetX);
        WriteF32(payload, 7, evt.TargetY);
        return true;
    }

    private bool Hurt(IBoulderPlayer sender, Span<byte> payload)
    {
        // target(1) PlayerDeathReason(variable) damage(2) direction(1) flags(1) cooldown(1)
        if (payload.Length < 7)
        {
            return true;
        }

        int targetIndex = payload[0];
        bool selfReport = targetIndex == sender.Index;
        if (!selfReport && !(_view.IsHostile(targetIndex) && _view.IsHostile(sender.Index)))
        {
            return true; // Vanilla ignores this packet.
        }

        IBoulderPlayer? victim = selfReport ? sender : _view.GetPlayer(targetIndex);
        if (victim is null)
        {
            return true;
        }

        int damageOffset = payload.Length - 5;
        int originalDamage = I16(payload, damageOffset);
        int damage = originalDamage;
        int direction = payload[payload.Length - 3] - 1;
        bool critical = (payload[payload.Length - 2] & 0x01) != 0;
        bool pvp = (payload[payload.Length - 2] & 0x02) != 0;
        IBoulderPlayer? attacker = selfReport ? null : sender;

        IGameplayRulesEngine? rules = _rules();
        if (rules is { HasCombatRules: true })
        {
            var combat = new CombatDamageContext(pvp ? "pvp" : "player", damage, victim.Defense, critical, 0f, attacker, victim);
            rules.EvaluateCombat(combat);
            if (combat.IsCancelled)
            {
                return false;
            }

            damage = combat.ComputeEffectiveDamage();
            critical = combat.IsCritical;
        }

        if (_events.HasSubscribers<PlayerHurtEvent>())
        {
            var evt = new PlayerHurtEvent(victim, damage, direction, pvp, critical, sourcePlayerIndex: attacker?.Index ?? -1);
            if (!Passes(evt))
            {
                return false;
            }

            damage = evt.Damage;
            critical = evt.IsCritical;
        }

        if (damage != originalDamage)
        {
            Write16(payload, damageOffset, ClampShort(Math.Max(0, damage)));
        }

        int flagsOffset = payload.Length - 2;
        payload[flagsOffset] = (byte)((payload[flagsOffset] & ~0x01) | (critical ? 0x01 : 0));
        return true;
    }

    private bool Death(IBoulderPlayer player, Span<byte> payload)
    {
        // playerId(1) PlayerDeathReason(variable) damage(2) direction(1) flags(1)
        if (payload.Length < 6 || !_events.HasSubscribers<PlayerDeathEvent>())
        {
            return true;
        }

        int damageOffset = payload.Length - 4;
        short original = I16(payload, damageOffset);
        var evt = new PlayerDeathEvent(player, original, payload[payload.Length - 2] - 1,
            (payload[payload.Length - 1] & 0x01) != 0, string.Empty);
        if (!Passes(evt))
        {
            return false;
        }

        if ((int)evt.Damage != original)
        {
            Write16(payload, damageOffset, ClampShort((int)evt.Damage));
        }

        return true;
    }

    private bool Initialized(IBoulderPlayer player)
    {
        if (_events.HasSubscribers<PlayerInitializedEvent>())
        {
            _events.Publish(new PlayerInitializedEvent(player));
        }

        return true;
    }

    private bool AllowInteraction(string kind, IBoulderPlayer player, int x, int y, int subject)
    {
        IGameplayRulesEngine? rules = _rules();
        if (rules is not { HasWorldInteractionRules: true })
        {
            return true;
        }

        var context = new WorldInteractionRuleContext(kind, player, x, y, subject, _view.IsHardmode);
        rules.EvaluateWorldInteraction(context);
        if (context.IsDenied && !string.IsNullOrEmpty(context.DenyMessage))
        {
            player.SendWarning(context.DenyMessage);
        }

        return !context.IsDenied;
    }

    private bool Passes<TEvent>(TEvent evt) where TEvent : CancellableBoulderEvent
    {
        _events.Publish(evt);
        return !evt.IsCancelled;
    }

    private static short I16(ReadOnlySpan<byte> b, int offset) => BinaryPrimitives.ReadInt16LittleEndian(b[offset..]);
    private static int I32(ReadOnlySpan<byte> b, int offset) => BinaryPrimitives.ReadInt32LittleEndian(b[offset..]);
    private static float F32(ReadOnlySpan<byte> b, int offset) => BinaryPrimitives.ReadSingleLittleEndian(b[offset..]);
    private static void Write16(Span<byte> b, int offset, short value) => BinaryPrimitives.WriteInt16LittleEndian(b[offset..], value);
    private static void WriteF32(Span<byte> b, int offset, float value) => BinaryPrimitives.WriteSingleLittleEndian(b[offset..], value);
    private static short ClampShort(int value) => (short)Math.Clamp(value, short.MinValue, short.MaxValue);
}
