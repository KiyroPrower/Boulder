namespace Boulder.Sdk.Events;

/// <summary>Fired when a TCP/network connection attempt is received for a remote client slot before greeting.</summary>
public sealed class ConnectionAttemptEvent : CancellableBoulderEvent
{
    public ConnectionAttemptEvent(int clientIndex, string ipAddress, string? protocolVersion = null)
    {
        ClientIndex = clientIndex;
        IpAddress = ipAddress;
        ProtocolVersion = protocolVersion ?? string.Empty;
    }

    public int ClientIndex { get; }
    public string IpAddress { get; }
    public string ProtocolVersion { get; }
}

/// <summary>Fired when a player begins the Terraria connection handshake (Packet 1 / ConnectRequest).</summary>
public sealed class PlayerConnectingEvent : CancellableBoulderEvent
{
    public PlayerConnectingEvent(int playerIndex, string ipAddress, string versionString)
    {
        PlayerIndex = playerIndex;
        IpAddress = ipAddress;
        VersionString = versionString;
    }

    public int PlayerIndex { get; }
    public string IpAddress { get; }
    public string VersionString { get; }
}

/// <summary>Fired after a player finishes joining and is greeted into the world.</summary>
public sealed class PlayerConnectedEvent : BoulderEvent
{
    public PlayerConnectedEvent(IBoulderPlayer player) => Player = player;
    public IBoulderPlayer Player { get; }
}

/// <summary>Fired once a player completes initial world/inventory sync (Packet 129 / FinishedConnectingToServer).</summary>
public sealed class PlayerInitializedEvent : BoulderEvent
{
    public PlayerInitializedEvent(IBoulderPlayer player) => Player = player;
    public IBoulderPlayer Player { get; }
}

/// <summary>Fired when a player spawns into the world (Packet 12 / PlayerSpawn).</summary>
public sealed class PlayerSpawnEvent : CancellableBoulderEvent
{
    private int _spawnX;
    private int _spawnY;

    public PlayerSpawnEvent(IBoulderPlayer player, int spawnX, int spawnY, byte spawnContext)
    {
        Player = player;
        _spawnX = spawnX;
        _spawnY = spawnY;
        SpawnContext = spawnContext;
    }

    public IBoulderPlayer Player { get; }
    public int SpawnX { get => _spawnX; set => SetMutated(ref _spawnX, value, nameof(SpawnX)); }
    public int SpawnY { get => _spawnY; set => SetMutated(ref _spawnY, value, nameof(SpawnY)); }
    public byte SpawnContext { get; }
}

/// <summary>Fired when a dead player respawns after death.</summary>
public sealed class PlayerRespawnEvent : BoulderEvent
{
    private int _spawnX;
    private int _spawnY;

    public PlayerRespawnEvent(IBoulderPlayer player, int spawnX, int spawnY)
    {
        Player = player;
        _spawnX = spawnX;
        _spawnY = spawnY;
    }

    public IBoulderPlayer Player { get; }
    public int SpawnX { get => _spawnX; set => SetMutated(ref _spawnX, value, nameof(SpawnX)); }
    public int SpawnY { get => _spawnY; set => SetMutated(ref _spawnY, value, nameof(SpawnY)); }
}

/// <summary>Fired immediately before a player's client slot is reset and disconnected.</summary>
public sealed class PlayerDisconnectingEvent : BoulderEvent
{
    public PlayerDisconnectingEvent(int playerIndex, string playerName, string reason)
    {
        PlayerIndex = playerIndex;
        PlayerName = playerName;
        Reason = reason;
    }

    public int PlayerIndex { get; }
    public string PlayerName { get; }
    public string Reason { get; }
}

/// <summary>Fired after a player has disconnected and their slot has been cleared.</summary>
public sealed class PlayerDisconnectedEvent : BoulderEvent
{
    public PlayerDisconnectedEvent(int playerIndex, string playerName, string reason)
    {
        PlayerIndex = playerIndex;
        PlayerName = playerName;
        Reason = reason;
    }

    public int PlayerIndex { get; }
    public string PlayerName { get; }
    public string Reason { get; }
}

/// <summary>Fired when a player dies (Player.KillMe / Packet 118 PlayerDeathV2).</summary>
public sealed class PlayerDeathEvent : CancellableBoulderEvent
{
    private double _damage;
    private string _deathReason;

    public PlayerDeathEvent(IBoulderPlayer player, double damage, int hitDirection, bool pvp, string deathReason)
    {
        Player = player;
        _damage = damage;
        HitDirection = hitDirection;
        IsPvp = pvp;
        _deathReason = deathReason;
    }

    public IBoulderPlayer Player { get; }
    public double Damage { get => _damage; set => SetMutated(ref _damage, value, nameof(Damage)); }
    public int HitDirection { get; }
    public bool IsPvp { get; }
    public string DeathReason { get => _deathReason; set => SetMutated(ref _deathReason, value, nameof(DeathReason)); }
}

/// <summary>Fired when a player takes damage (Player.Hurt / Packet 117 PlayerHurtV2). Damage and crit are modifiable.</summary>
public sealed class PlayerHurtEvent : CancellableBoulderEvent
{
    private int _damage;
    private bool _isCritical;

    public PlayerHurtEvent(
        IBoulderPlayer player,
        int damage,
        int hitDirection,
        bool isPvp,
        bool isCritical,
        int sourcePlayerIndex = -1,
        int sourceNpcIndex = -1,
        int sourceProjectileIndex = -1)
    {
        Player = player;
        _damage = damage;
        HitDirection = hitDirection;
        IsPvp = isPvp;
        _isCritical = isCritical;
        SourcePlayerIndex = sourcePlayerIndex;
        SourceNpcIndex = sourceNpcIndex;
        SourceProjectileIndex = sourceProjectileIndex;
    }

    public IBoulderPlayer Player { get; }
    public int Damage { get => _damage; set => SetMutated(ref _damage, value, nameof(Damage)); }
    public int HitDirection { get; }
    public bool IsPvp { get; }
    public bool IsCritical { get => _isCritical; set => SetMutated(ref _isCritical, value, nameof(IsCritical)); }
    public int SourcePlayerIndex { get; }
    public int SourceNpcIndex { get; }
    public int SourceProjectileIndex { get; }
}

/// <summary>Fired when a player is healed (Player.Heal / Packet 35 EffectHeal). Heal amount is modifiable.</summary>
public sealed class PlayerHealEvent : CancellableBoulderEvent
{
    private int _amount;

    public PlayerHealEvent(IBoulderPlayer player, int amount)
    {
        Player = player;
        _amount = amount;
    }

    public IBoulderPlayer Player { get; }
    public int Amount { get => _amount; set => SetMutated(ref _amount, value, nameof(Amount)); }
}

/// <summary>Fired when a player sends movement/control state updates (Packet 13 PlayerUpdate).</summary>
public sealed class PlayerMoveEvent : CancellableBoulderEvent
{
    public PlayerMoveEvent(
        IBoulderPlayer player,
        float fromX,
        float fromY,
        float toX,
        float toY,
        float velocityX,
        float velocityY)
    {
        Player = player;
        FromX = fromX;
        FromY = fromY;
        ToX = toX;
        ToY = toY;
        VelocityX = velocityX;
        VelocityY = velocityY;
    }

    public IBoulderPlayer Player { get; }
    public float FromX { get; }
    public float FromY { get; }
    public float ToX { get; }
    public float ToY { get; }
    public float VelocityX { get; }
    public float VelocityY { get; }
}

/// <summary>Fired when a player teleports (Player.Teleport / Packet 65 Teleport). Destination is modifiable.</summary>
public sealed class PlayerTeleportEvent : CancellableBoulderEvent
{
    private float _targetX;
    private float _targetY;

    public PlayerTeleportEvent(IBoulderPlayer player, float targetX, float targetY, int style)
    {
        Player = player;
        _targetX = targetX;
        _targetY = targetY;
        Style = style;
    }

    public IBoulderPlayer Player { get; }
    public float TargetX { get => _targetX; set => SetMutated(ref _targetX, value, nameof(TargetX)); }
    public float TargetY { get => _targetY; set => SetMutated(ref _targetY, value, nameof(TargetY)); }
    public int Style { get; }
}

/// <summary>Fired before a slash command submitted by a player is dispatched.</summary>
public sealed class PlayerCommandEvent : CancellableBoulderEvent
{
    private string _rawCommand;

    public PlayerCommandEvent(IBoulderPlayer player, string commandName, string rawCommand)
    {
        Player = player;
        CommandName = commandName;
        _rawCommand = rawCommand;
    }

    public IBoulderPlayer Player { get; }
    public string CommandName { get; }
    public string RawCommand { get => _rawCommand; set => SetMutated(ref _rawCommand, value, nameof(RawCommand)); }
}

/// <summary>Fired when a player inventory slot updates (Packet 5 PlayerSlot). Modifiable &amp; cancellable.</summary>
public sealed class PlayerInventoryUpdateEvent : CancellableBoulderEvent
{
    private short _itemType;
    private short _stack;
    private byte _prefix;

    public PlayerInventoryUpdateEvent(IBoulderPlayer player, short slot, short itemType, short stack, byte prefix, bool favorited)
    {
        Player = player;
        Slot = slot;
        _itemType = itemType;
        _stack = stack;
        _prefix = prefix;
        Favorited = favorited;
    }

    public IBoulderPlayer Player { get; }
    public short Slot { get; }
    public short ItemType { get => _itemType; set => SetMutated(ref _itemType, value, nameof(ItemType)); }
    public short Stack { get => _stack; set => SetMutated(ref _stack, value, nameof(Stack)); }
    public byte Prefix { get => _prefix; set => SetMutated(ref _prefix, value, nameof(Prefix)); }
    public bool Favorited { get; }
}

/// <summary>Fired when a player uses an item (Packet 13 controlUseItem / Packet 41 PlayerAnimation).</summary>
public sealed class PlayerItemUseEvent : CancellableBoulderEvent
{
    public PlayerItemUseEvent(IBoulderPlayer player, int selectedSlot, int itemType, int prefix)
    {
        Player = player;
        SelectedSlot = selectedSlot;
        ItemType = itemType;
        Prefix = prefix;
    }

    public IBoulderPlayer Player { get; }
    public int SelectedSlot { get; }
    public int ItemType { get; }
    public int Prefix { get; }
}

/// <summary>Fired when a player drops an item into the world (Packet 21 / 90 ItemDrop).</summary>
public sealed class PlayerItemDropEvent : CancellableBoulderEvent
{
    private int _itemType;
    private int _stack;
    private byte _prefix;

    public PlayerItemDropEvent(IBoulderPlayer player, int worldItemIndex, int itemType, int stack, byte prefix, float x, float y)
    {
        Player = player;
        WorldItemIndex = worldItemIndex;
        _itemType = itemType;
        _stack = stack;
        _prefix = prefix;
        X = x;
        Y = y;
    }

    public IBoulderPlayer Player { get; }
    public int WorldItemIndex { get; }
    public int ItemType { get => _itemType; set => SetMutated(ref _itemType, value, nameof(ItemType)); }
    public int Stack { get => _stack; set => SetMutated(ref _stack, value, nameof(Stack)); }
    public byte Prefix { get => _prefix; set => SetMutated(ref _prefix, value, nameof(Prefix)); }
    public float X { get; }
    public float Y { get; }
}

/// <summary>Fired when a player claims/picks up a dropped world item (Packet 22 ItemOwner).</summary>
public sealed class PlayerItemPickupEvent : CancellableBoulderEvent
{
    public PlayerItemPickupEvent(IBoulderPlayer player, int worldItemIndex, int itemType, int stack)
    {
        Player = player;
        WorldItemIndex = worldItemIndex;
        ItemType = itemType;
        Stack = stack;
    }

    public IBoulderPlayer Player { get; }
    public int WorldItemIndex { get; }
    public int ItemType { get; }
    public int Stack { get; }
}

/// <summary>Fired when a player's armor, accessory, or dye equipment slot changes (Packet 5 slots >= 59).</summary>
public sealed class PlayerEquipmentChangeEvent : CancellableBoulderEvent
{
    public PlayerEquipmentChangeEvent(IBoulderPlayer player, short slot, short itemType, byte prefix)
    {
        Player = player;
        Slot = slot;
        ItemType = itemType;
        Prefix = prefix;
    }

    public IBoulderPlayer Player { get; }
    public short Slot { get; }
    public short ItemType { get; }
    public byte Prefix { get; }
}

/// <summary>Fired when a buff or debuff is applied to a player (Packet 55 PlayerAddBuff / Player.AddBuff).</summary>
public sealed class PlayerBuffApplyEvent : CancellableBoulderEvent
{
    private int _buffType;
    private int _durationTicks;

    public PlayerBuffApplyEvent(IBoulderPlayer player, int buffType, int durationTicks)
    {
        Player = player;
        _buffType = buffType;
        _durationTicks = durationTicks;
    }

    public IBoulderPlayer Player { get; }
    public int BuffType { get => _buffType; set => SetMutated(ref _buffType, value, nameof(BuffType)); }
    public int DurationTicks { get => _durationTicks; set => SetMutated(ref _durationTicks, value, nameof(DurationTicks)); }
}

/// <summary>Fired when a buff or debuff is removed from a player (Player.DelBuff / Packet 50 sync).</summary>
public sealed class PlayerBuffRemoveEvent : CancellableBoulderEvent
{
    public PlayerBuffRemoveEvent(IBoulderPlayer player, int buffType, int buffSlot)
    {
        Player = player;
        BuffType = buffType;
        BuffSlot = buffSlot;
    }

    public IBoulderPlayer Player { get; }
    public int BuffType { get; }
    public int BuffSlot { get; }
}

/// <summary>Fired when a player toggles PvP state (Packet 30 TogglePvp).</summary>
public sealed class PlayerPvpToggleEvent : CancellableBoulderEvent
{
    private bool _enabled;

    public PlayerPvpToggleEvent(IBoulderPlayer player, bool enabled)
    {
        Player = player;
        _enabled = enabled;
    }

    public IBoulderPlayer Player { get; }
    public bool Enabled { get => _enabled; set => SetMutated(ref _enabled, value, nameof(Enabled)); }
}

/// <summary>Fired when a player switches team (Packet 45 PlayerTeam / Packet 157 TeamChangeFromUI).</summary>
public sealed class PlayerTeamChangeEvent : CancellableBoulderEvent
{
    private byte _newTeam;

    public PlayerTeamChangeEvent(IBoulderPlayer player, byte previousTeam, byte newTeam)
    {
        Player = player;
        PreviousTeam = previousTeam;
        _newTeam = newTeam;
    }

    public IBoulderPlayer Player { get; }
    public byte PreviousTeam { get; }
    public byte NewTeam { get => _newTeam; set => SetMutated(ref _newTeam, value, nameof(NewTeam)); }
}

/// <summary>Fired when a player interacts with doors, switches, signs, or tile entities (Packets 19, 46, 59, 122).</summary>
public sealed class PlayerInteractionEvent : CancellableBoulderEvent
{
    public PlayerInteractionEvent(IBoulderPlayer player, string interactionKind, int tileX, int tileY, int targetId = -1)
    {
        Player = player;
        InteractionKind = interactionKind;
        TileX = tileX;
        TileY = tileY;
        TargetId = targetId;
    }

    public IBoulderPlayer Player { get; }
    public string InteractionKind { get; }
    public int TileX { get; }
    public int TileY { get; }
    public int TargetId { get; }
}
