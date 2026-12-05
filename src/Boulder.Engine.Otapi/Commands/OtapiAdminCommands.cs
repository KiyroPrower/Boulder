using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent.Events;
using Terraria.ID;
using Terraria.Localization;

namespace Boulder.Engine.Otapi.Commands;

/// <summary>
/// Terraria/OTAPI-backed TShock base commands (player heal/kill/buff, items, world/time/events, NPCs, spawns).
/// </summary>
public sealed class OtapiAdminCommands
{
    private readonly IBoulderServer _server;

    public OtapiAdminCommands(IBoulderServer server)
    {
        _server = server;
    }

    [Command("heal", Permission = "boulder.admin.heal", Description = "Heals yourself or another player.", Usage = "/heal [player] [amount]")]
    public void Heal(CommandContext ctx)
    {
        IBoulderPlayer? target = ctx.Args.Count > 0 ? _server.FindPlayerByName(ctx.Args[0]) : ctx.Player;
        if (target is null)
        {
            ctx.ReplyError(ctx.Args.Count > 0 ? $"Player '{ctx.Args[0]}' not found." : "Specify a player from console: /heal <player> [amount]");
            return;
        }

        int amount = ctx.Args.Count >= 2 && int.TryParse(ctx.Args[1], out int parsed) && parsed > 0
            ? parsed
            : Math.Max(1, target.MaxHealth);
        target.Heal(amount);
        target.SendSuccess($"You were healed for {amount} HP.");
        if (!ReferenceEquals(target, ctx.Player))
        {
            ctx.ReplySuccess($"Healed '{target.Name}' for {amount} HP.");
        }
    }

    [Command("kill", Permission = "boulder.admin.kill", Description = "Kills a player.", Usage = "/kill <player>")]
    public void Kill(CommandContext ctx)
    {
        if (ctx.Args.Count < 1)
        {
            ctx.ReplyError("Usage: /kill <player>");
            return;
        }

        IBoulderPlayer? target = _server.FindPlayerByName(ctx.Args[0]);
        if (target is null)
        {
            ctx.ReplyError($"Player '{ctx.Args[0]}' not found.");
            return;
        }

        int idx = target.Index;
        _server.RunOnMainThread(() =>
        {
            var reason = PlayerDeathReason.ByCustomReason($"{target.Name} was slain by an admin.");
            NetMessage.SendPlayerDeath(idx, reason, 999999, 0, pvp: false);
        });
        ctx.ReplySuccess($"Killed '{target.Name}'.");
    }

    [Command("slap", Permission = "boulder.admin.slap", Description = "Slaps a player for minor damage.", Usage = "/slap <player> [damage]")]
    public void Slap(CommandContext ctx)
    {
        if (ctx.Args.Count < 1)
        {
            ctx.ReplyError("Usage: /slap <player> [damage]");
            return;
        }

        IBoulderPlayer? target = _server.FindPlayerByName(ctx.Args[0]);
        if (target is null)
        {
            ctx.ReplyError($"Player '{ctx.Args[0]}' not found.");
            return;
        }

        int dmg = ctx.Args.Count >= 2 && int.TryParse(ctx.Args[1], out int parsed) && parsed > 0 ? parsed : 5;
        int idx = target.Index;
        _server.RunOnMainThread(() =>
        {
            var reason = PlayerDeathReason.ByCustomReason($"{target.Name} was slapped.");
            NetMessage.SendPlayerHurt(idx, reason, dmg, 0, false, false, -1);
        });
        ctx.ReplySuccess($"Slapped '{target.Name}' for {dmg} damage.");
    }

    [Command("buff", Permission = "boulder.admin.buff", Description = "Applies a buff to yourself.", Usage = "/buff <buffId|name> [seconds]", PlayerOnly = true)]
    public void Buff(CommandContext ctx)
    {
        if (ctx.Args.Count < 1)
        {
            ctx.ReplyError("Usage: /buff <buffId|name> [seconds]");
            return;
        }

        if (!TryResolveBuff(ctx.Args[0], out int buffId, out string buffName))
        {
            ctx.ReplyError($"Unknown buff '{ctx.Args[0]}'.");
            return;
        }

        int seconds = ctx.Args.Count >= 2 && int.TryParse(ctx.Args[1], out int s) && s > 0 ? s : 60;
        ctx.Player!.AddBuff(buffId, seconds * 60);
        ctx.ReplySuccess($"Applied buff '{buffName}' (#{buffId}) for {seconds}s.");
    }

    [Command("gbuff", Permission = "boulder.admin.buff.others", Description = "Applies a buff to another player.", Usage = "/gbuff <player> <buffId|name> [seconds]")]
    public void GiveBuff(CommandContext ctx)
    {
        if (ctx.Args.Count < 2)
        {
            ctx.ReplyError("Usage: /gbuff <player> <buffId|name> [seconds]");
            return;
        }

        IBoulderPlayer? target = _server.FindPlayerByName(ctx.Args[0]);
        if (target is null)
        {
            ctx.ReplyError($"Player '{ctx.Args[0]}' not found.");
            return;
        }

        if (!TryResolveBuff(ctx.Args[1], out int buffId, out string buffName))
        {
            ctx.ReplyError($"Unknown buff '{ctx.Args[1]}'.");
            return;
        }

        int seconds = ctx.Args.Count >= 3 && int.TryParse(ctx.Args[2], out int s) && s > 0 ? s : 60;
        target.AddBuff(buffId, seconds * 60);
        target.SendInfo($"Received buff '{buffName}' for {seconds}s.");
        ctx.ReplySuccess($"Applied buff '{buffName}' (#{buffId}) to '{target.Name}' for {seconds}s.");
    }

    [Command("respawn", Permission = "boulder.admin.respawn", Description = "Immediately respawns a dead player.", Usage = "/respawn [player]")]
    public void Respawn(CommandContext ctx)
    {
        IBoulderPlayer? target = ctx.Args.Count > 0 ? _server.FindPlayerByName(ctx.Args[0]) : ctx.Player;
        if (target is null)
        {
            ctx.ReplyError("Player not found.");
            return;
        }

        int idx = target.Index;
        _server.RunOnMainThread(() =>
        {
            if ((uint)idx < (uint)Main.player.Length && Main.player[idx] is { active: true } p)
            {
                p.respawnTimer = 0;
            }
        });
        ctx.ReplySuccess($"Triggered respawn for '{target.Name}'.");
    }

    [Command("tphere", Permission = "boulder.tp.here", Description = "Teleports another player to your position.", Usage = "/tphere <player>", PlayerOnly = true)]
    public void TpHere(CommandContext ctx)
    {
        if (ctx.Args.Count < 1)
        {
            ctx.ReplyError("Usage: /tphere <player>");
            return;
        }

        IBoulderPlayer? target = _server.FindPlayerByName(ctx.Args[0]);
        if (target is null)
        {
            ctx.ReplyError($"Player '{ctx.Args[0]}' not found.");
            return;
        }

        IBoulderPlayer self = ctx.Player!;
        target.Teleport(self.TileX, self.TileY);
        target.SendInfo($"You were summoned by '{self.Name}'.");
        ctx.ReplySuccess($"Teleported '{target.Name}' to you.");
    }

    [Command("tppos", Permission = "boulder.tp.pos", Description = "Teleports you to tile coordinates.", Usage = "/tppos <tileX> <tileY>", PlayerOnly = true)]
    public void TpPos(CommandContext ctx)
    {
        if (ctx.Args.Count < 2 || !int.TryParse(ctx.Args[0], out int x) || !int.TryParse(ctx.Args[1], out int y))
        {
            ctx.ReplyError("Usage: /tppos <tileX> <tileY>");
            return;
        }

        ctx.Player!.Teleport(x, y);
        ctx.ReplySuccess($"Teleported to <{x}, {y}>.");
    }

    [Command("tpnpc", Permission = "boulder.tp.npc", Description = "Teleports you to a matching active NPC.", Usage = "/tpnpc <npcId|name>", PlayerOnly = true)]
    public void TpNpc(CommandContext ctx)
    {
        if (ctx.Args.Count < 1)
        {
            ctx.ReplyError("Usage: /tpnpc <npcId|name>");
            return;
        }

        string query = ctx.JoinArgs();
        IBoulderPlayer caller = ctx.Player!;
        _server.RunOnMainThread(() =>
        {
            NPC? match = FindActiveNpc(query);
            if (match is null)
            {
                caller.SendError($"No active NPC matching '{query}' found.");
                return;
            }

            caller.Teleport((int)(match.Center.X / 16f), (int)(match.Center.Y / 16f));
            caller.SendSuccess($"Teleported to '{match.FullName}'.");
        });
    }

    [Command("time", Permission = "boulder.world.time", Description = "Views or sets world time.", Usage = "/time [day|night|noon|midnight|dusk|dawn|watch|<HH:MM>]")]
    public void Time(CommandContext ctx)
    {
        if (ctx.Args.Count == 0 || ctx.Args[0].Equals("watch", StringComparison.OrdinalIgnoreCase))
        {
            ctx.ReplyInfo(FormatWorldTime());
            return;
        }

        string arg = ctx.Args[0].ToLowerInvariant();
        _server.RunOnMainThread(() =>
        {
            switch (arg)
            {
                case "day" or "dawn":
                    Main.dayTime = true;
                    Main.time = 0;
                    break;
                case "noon":
                    Main.dayTime = true;
                    Main.time = 27000;
                    break;
                case "night" or "dusk":
                    Main.dayTime = false;
                    Main.time = 0;
                    break;
                case "midnight":
                    Main.dayTime = false;
                    Main.time = 16200;
                    break;
                default:
                    if (!TryParseClock(arg, out bool isDay, out double ticks))
                    {
                        ctx.ReplyError("Usage: /time [day|night|noon|midnight|dusk|dawn|watch|<HH:MM>]");
                        return;
                    }
                    Main.dayTime = isDay;
                    Main.time = ticks;
                    break;
            }

            NetMessage.SendData((int)PacketId.WorldInfo);
            ctx.ReplySuccess($"Time set: {FormatWorldTime()}");
        });
    }

    [Command("worldinfo", Permission = "boulder.world.info", Description = "Displays current world metadata.", Usage = "/worldinfo")]
    public void WorldInfo(CommandContext ctx)
    {
        WorldSummary w = _server.GetWorldSummary();
        string mode = Main.GameMode switch { 0 => "Classic", 1 => "Expert", 2 => "Master", 3 => "Journey", _ => Main.GameMode.ToString() };
        ctx.ReplyInfo(
            $"World '{w.Name}' (ID={Main.worldID}) | Size={w.Width}x{w.Height} | Mode={mode} | " +
            $"Hardmode={w.IsHardmode} | Spawn=<{w.SpawnX},{w.SpawnY}> | {FormatWorldTime()}");
    }

    [Command("worldmode", Permission = "boulder.world.mode", Description = "Changes world difficulty mode.", Usage = "/worldmode <normal|expert|master|journey>")]
    public void WorldMode(CommandContext ctx)
    {
        if (ctx.Args.Count < 1)
        {
            ctx.ReplyError("Usage: /worldmode <normal|expert|master|journey>");
            return;
        }

        int? mode = ctx.Args[0].ToLowerInvariant() switch
        {
            "normal" or "classic" or "0" => 0,
            "expert" or "1" => 1,
            "master" or "2" => 2,
            "journey" or "creative" or "3" => 3,
            _ => null
        };
        if (!mode.HasValue)
        {
            ctx.ReplyError("Invalid mode. Use: normal, expert, master, or journey.");
            return;
        }

        _server.RunOnMainThread(() =>
        {
            Main.GameMode = mode.Value;
            NetMessage.SendData((int)PacketId.WorldInfo);
        });
        ctx.ReplySuccess($"World mode changed to '{ctx.Args[0]}'.");
    }

    [Command("hardmode", Permission = "boulder.world.hardmode", Description = "Toggles Hardmode on or off.", Usage = "/hardmode")]
    public void Hardmode(CommandContext ctx)
    {
        _server.RunOnMainThread(() =>
        {
            Main.hardMode = !Main.hardMode;
            NetMessage.SendData((int)PacketId.WorldInfo);
            ctx.ReplySuccess($"Hardmode is now {(Main.hardMode ? "ENABLED" : "DISABLED")}.");
        });
    }

    [Command("setspawn", Permission = "boulder.world.setspawn", Description = "Sets world spawn to your current tile coordinates.", Usage = "/setspawn", PlayerOnly = true)]
    public void SetSpawn(CommandContext ctx)
    {
        IBoulderPlayer player = ctx.Player!;
        int x = player.TileX;
        int y = player.TileY;
        _server.RunOnMainThread(() =>
        {
            Main.spawnTileX = x;
            Main.spawnTileY = y;
            NetMessage.SendData((int)PacketId.WorldInfo);
        });
        ctx.ReplySuccess($"World spawn set to <{x}, {y}>.");
    }

    [Command("wind", Permission = "boulder.world.wind", Description = "Views or sets world wind speed (-1.5 to 1.5).", Usage = "/wind [speed]")]
    public void Wind(CommandContext ctx)
    {
        if (ctx.Args.Count == 0)
        {
            ctx.ReplyInfo($"Wind speed: {Main.windSpeedCurrent:0.00} (target {Main.windSpeedTarget:0.00})");
            return;
        }

        if (!float.TryParse(ctx.Args[0], out float speed))
        {
            ctx.ReplyError("Usage: /wind [speed]");
            return;
        }

        float clamped = Math.Clamp(speed, -1.5f, 1.5f);
        _server.RunOnMainThread(() =>
        {
            Main.windSpeedTarget = clamped;
            Main.windSpeedCurrent = clamped;
            NetMessage.SendData((int)PacketId.WorldInfo);
        });
        ctx.ReplySuccess($"Wind speed set to {clamped:0.00}.");
    }

    [Command("settle", Permission = "boulder.world.settle", Description = "Settles all liquids in the world.", Usage = "/settle")]
    public void Settle(CommandContext ctx)
    {
        _server.RunOnMainThread(() => Liquid.QuickWater(3));
        ctx.ReplySuccess("Liquids settled.");
    }

    [Command("forcehalloween", Permission = "boulder.world.events", Description = "Toggles Halloween seasonal mode for today.", Usage = "/forcehalloween")]
    public void ForceHalloween(CommandContext ctx)
    {
        _server.RunOnMainThread(() =>
        {
            Main.forceHalloweenForToday = !Main.forceHalloweenForToday;
            NetMessage.SendData((int)PacketId.WorldInfo);
            ctx.ReplySuccess($"Force Halloween: {(Main.forceHalloweenForToday ? "ON" : "OFF")}.");
        });
    }

    [Command("forcexmas", Permission = "boulder.world.events", Description = "Toggles Christmas seasonal mode for today.", Usage = "/forcexmas")]
    public void ForceXmas(CommandContext ctx)
    {
        _server.RunOnMainThread(() =>
        {
            Main.forceXMasForToday = !Main.forceXMasForToday;
            NetMessage.SendData((int)PacketId.WorldInfo);
            ctx.ReplySuccess($"Force Christmas: {(Main.forceXMasForToday ? "ON" : "OFF")}.");
        });
    }

    [Command("worldevent", Permission = "boulder.world.events", Description = "Toggles or triggers a world event.", Usage = "/worldevent <bloodmoon|eclipse|rain|sandstorm|meteor|lantern>")]
    public void WorldEvent(CommandContext ctx)
    {
        string ev = ctx.ArgOrDefault(0).ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(ev))
        {
            ctx.ReplyError("Usage: /worldevent <bloodmoon|eclipse|rain|sandstorm|meteor|lantern>");
            return;
        }

        _server.RunOnMainThread(() =>
        {
            switch (ev)
            {
                case "bloodmoon":
                    Main.dayTime = false;
                    Main.time = 0;
                    Main.bloodMoon = !Main.bloodMoon;
                    break;
                case "eclipse":
                    Main.dayTime = true;
                    Main.time = 0;
                    Main.eclipse = !Main.eclipse;
                    break;
                case "rain":
                    if (Main.raining) Main.StopRain(); else Main.StartRain();
                    break;
                case "sandstorm":
                    if (Sandstorm.Happening) Sandstorm.StopSandstorm(); else Sandstorm.StartSandstorm();
                    break;
                case "meteor":
                    WorldGen.dropMeteor();
                    break;
                case "lantern":
                    BirthdayParty.ManualParty = !BirthdayParty.ManualParty;
                    break;
                default:
                    ctx.ReplyError("Unknown event. Use: bloodmoon, eclipse, rain, sandstorm, meteor, or lantern.");
                    return;
            }

            NetMessage.SendData((int)PacketId.WorldInfo);
            ctx.ReplySuccess($"Toggled world event '{ev}'.");
        });
    }

    [Command("item", Aliases = new[] { "i" }, Permission = "boulder.item.give", Description = "Gives an item to yourself.", Usage = "/item <itemId|name> [amount] [prefix]", PlayerOnly = true)]
    public void ItemCmd(CommandContext ctx)
    {
        if (ctx.Args.Count < 1)
        {
            ctx.ReplyError("Usage: /item <itemId|name> [amount] [prefix]");
            return;
        }

        GiveItemInternal(ctx, ctx.Player!, ctx.Args[0], ctx.ArgOrDefault(1), ctx.ArgOrDefault(2));
    }

    [Command("give", Permission = "boulder.item.give.others", Description = "Gives an item to another player.", Usage = "/give <itemId|name> <player> [amount] [prefix]")]
    public void GiveCmd(CommandContext ctx)
    {
        if (ctx.Args.Count < 2)
        {
            ctx.ReplyError("Usage: /give <itemId|name> <player> [amount] [prefix]");
            return;
        }

        IBoulderPlayer? target = _server.FindPlayerByName(ctx.Args[1]);
        if (target is null)
        {
            ctx.ReplyError($"Player '{ctx.Args[1]}' not found.");
            return;
        }

        GiveItemInternal(ctx, target, ctx.Args[0], ctx.ArgOrDefault(2), ctx.ArgOrDefault(3));
    }

    private void GiveItemInternal(CommandContext ctx, IBoulderPlayer target, string itemQuery, string amountStr, string prefixStr)
    {
        if (!TryResolveItem(itemQuery, out int itemId, out string itemName))
        {
            ctx.ReplyError($"Unknown item '{itemQuery}'.");
            return;
        }

        int amount = int.TryParse(amountStr, out int parsedAmt) && parsedAmt > 0 ? parsedAmt : 1;
        int prefix = int.TryParse(prefixStr, out int parsedPrefix) && parsedPrefix >= 0 ? parsedPrefix : 0;
        float px = target.PositionX;
        float py = target.PositionY;

        _server.RunOnMainThread(() =>
        {
            int idx = Terraria.Item.NewItem(new EntitySource_WorldEvent(), new Vector2(px, py), itemId, amount, prefix, noBroadcast: false);
            if (idx >= 0 && idx < Main.item.Length)
            {
                NetMessage.SendData((int)PacketId.ItemDrop, -1, -1, null, idx, 1f);
            }
        });

        ctx.ReplySuccess($"Gave {amount}x {itemName} (#{itemId}) to '{target.Name}'.");
    }

    [Command("clear", Permission = "boulder.world.clear", Description = "Clears ground items, projectiles, or hostile NPCs.", Usage = "/clear <item|proj|npc|all> [radiusTiles]")]
    public void Clear(CommandContext ctx)
    {
        string kind = ctx.ArgOrDefault(0, "item").ToLowerInvariant();
        float radiusPx = int.TryParse(ctx.ArgOrDefault(1), out int r) && r > 0 ? r * 16f : float.MaxValue;
        Vector2 origin = ctx.Player is { } p ? new Vector2(p.PositionX, p.PositionY) : Vector2.Zero;

        _server.RunOnMainThread(() =>
        {
            int cleared = 0;
            if (kind is "item" or "items" or "all")
            {
                for (int i = 0; i < Main.maxItems; i++)
                {
                    if (Main.item[i].active && (radiusPx == float.MaxValue || Vector2.Distance(origin, Main.item[i].Center) <= radiusPx))
                    {
                        Main.item[i].TurnToAir();
                        NetMessage.SendData((int)PacketId.ItemDrop, -1, -1, null, i);
                        cleared++;
                    }
                }
            }

            if (kind is "proj" or "projectiles" or "all")
            {
                for (int i = 0; i < Main.maxProjectiles; i++)
                {
                    if (Main.projectile[i].active && (radiusPx == float.MaxValue || Vector2.Distance(origin, Main.projectile[i].Center) <= radiusPx))
                    {
                        Main.projectile[i].active = false;
                        NetMessage.SendData((int)PacketId.ProjectileDestroy, -1, -1, null, (int)Main.projectile[i].key, Main.projectile[i].position.X, Main.projectile[i].position.Y);
                        cleared++;
                    }
                }
            }

            if (kind is "npc" or "npcs" or "all")
            {
                for (int i = 0; i < Main.maxNPCs; i++)
                {
                    NPC n = Main.npc[i];
                    if (n.active && !n.townNPC && !n.friendly && (radiusPx == float.MaxValue || Vector2.Distance(origin, n.Center) <= radiusPx))
                    {
                        n.active = false;
                        NetMessage.SendData((int)PacketId.NpcUpdate, -1, -1, null, i);
                        cleared++;
                    }
                }
            }

            ctx.ReplySuccess($"Cleared {cleared} entity(ies) ({kind}).");
        });
    }

    [Command("butcher", Permission = "boulder.npc.butcher", Description = "Kills all hostile (or all non-town) NPCs.", Usage = "/butcher [all]")]
    public void Butcher(CommandContext ctx)
    {
        bool includeFriendly = ctx.ArgOrDefault(0).Equals("all", StringComparison.OrdinalIgnoreCase);
        _server.RunOnMainThread(() =>
        {
            int killed = 0;
            for (int i = 0; i < Main.maxNPCs; i++)
            {
                NPC n = Main.npc[i];
                if (!n.active || n.townNPC || (!includeFriendly && n.friendly))
                {
                    continue;
                }

                n.life = 0;
                n.checkDead();
                NetMessage.SendData((int)PacketId.NpcUpdate, -1, -1, null, i);
                killed++;
            }

            ctx.ReplySuccess($"Butchered {killed} NPC(s).");
        });
    }

    [Command("spawnmob", Aliases = new[] { "sm" }, Permission = "boulder.npc.spawnmob", Description = "Spawns NPCs near your position.", Usage = "/spawnmob <npcId|name> [amount]", PlayerOnly = true)]
    public void SpawnMob(CommandContext ctx)
    {
        if (ctx.Args.Count < 1)
        {
            ctx.ReplyError("Usage: /spawnmob <npcId|name> [amount]");
            return;
        }

        if (!TryResolveNpcType(ctx.Args[0], out int npcType, out string npcName))
        {
            ctx.ReplyError($"Unknown NPC '{ctx.Args[0]}'.");
            return;
        }

        int amount = ctx.Args.Count >= 2 && int.TryParse(ctx.Args[1], out int parsed) ? Math.Clamp(parsed, 1, 50) : 1;
        IBoulderPlayer caller = ctx.Player!;
        _server.RunOnMainThread(() =>
        {
            int baseX = (int)caller.PositionX + 96;
            int baseY = (int)caller.PositionY;
            for (int i = 0; i < amount; i++)
            {
                int slot = NPC.NewNPC(null, baseX + (i * 16), baseY, npcType);
                if (slot >= 0 && slot < Main.maxNPCs)
                {
                    NetMessage.SendData((int)PacketId.NpcUpdate, -1, -1, null, slot);
                }
            }
        });
        ctx.ReplySuccess($"Spawned {amount}x {npcName} (#{npcType}).");
    }

    [Command("spawnboss", Aliases = new[] { "sb" }, Permission = "boulder.npc.spawnboss", Description = "Spawns a boss near you.", Usage = "/spawnboss <bossName|id> [amount]", PlayerOnly = true)]
    public void SpawnBoss(CommandContext ctx)
    {
        if (ctx.Args.Count < 1)
        {
            ctx.ReplyError("Usage: /spawnboss <eoc|eow|boc|qb|skeletron|wof|slime|twins|destroyer|prime|plantera|golem|fishron|empress|cultist|moonlord|deerclops|queenslime|id>");
            return;
        }

        if (!TryResolveBossType(ctx.Args[0], out int npcType, out string bossName))
        {
            ctx.ReplyError($"Unknown boss '{ctx.Args[0]}'.");
            return;
        }

        int amount = ctx.Args.Count >= 2 && int.TryParse(ctx.Args[1], out int parsed) ? Math.Clamp(parsed, 1, 10) : 1;
        IBoulderPlayer caller = ctx.Player!;
        _server.RunOnMainThread(() =>
        {
            for (int i = 0; i < amount; i++)
            {
                NPC.SpawnOnPlayer(caller.Index, npcType);
            }
        });
        ctx.ReplySuccess($"Summoned {amount}x {bossName}.");
    }

    [Command("renamenpc", Permission = "boulder.npc.rename", Description = "Renames a town NPC.", Usage = "/renamenpc <npcId|name> <newName>")]
    public void RenameNpc(CommandContext ctx)
    {
        if (ctx.Args.Count < 2)
        {
            ctx.ReplyError("Usage: /renamenpc <npcId|name> <newName>");
            return;
        }

        string query = ctx.Args[0];
        string newName = ctx.JoinArgs(1);
        _server.RunOnMainThread(() =>
        {
            NPC? match = FindActiveNpc(query);
            if (match is null)
            {
                ctx.ReplyError($"No active NPC matching '{query}' found.");
                return;
            }

            match.GivenName = newName;
            NetMessage.SendData((int)PacketId.NpcUpdate, -1, -1, null, match.whoAmI);
            ctx.ReplySuccess($"Renamed NPC to '{newName}'.");
        });
    }

    [Command("clearangler", Permission = "boulder.npc.clearangler", Description = "Clears completed Angler quest tracking for today.", Usage = "/clearangler")]
    public void ClearAngler(CommandContext ctx)
    {
        _server.RunOnMainThread(() => Main.anglerWhoFinishedToday.Clear());
        ctx.ReplySuccess("Cleared today's Angler quest completions.");
    }

    [Command("serverpassword", Permission = "boulder.admin.password", Description = "Sets or clears the runtime server join password.", Usage = "/serverpassword [password|none]")]
    public void ServerPassword(CommandContext ctx)
    {
        string raw = ctx.Args.Count > 0 ? ctx.JoinArgs() : string.Empty;
        string next = raw.Equals("none", StringComparison.OrdinalIgnoreCase) ? string.Empty : raw;
        _server.RunOnMainThread(() => Netplay.ServerPassword = next);
        ctx.ReplySuccess(string.IsNullOrEmpty(next) ? "Server password cleared." : "Server password updated.");
    }

    private static string FormatWorldTime()
    {
        double time = Main.time;
        if (!Main.dayTime)
        {
            time += 54000.0;
        }

        time = (time / 86400.0 * 24.0) - 7.5 - 12.0;
        if (time < 0)
        {
            time += 24.0;
        }

        int hour = (int)time;
        int min = (int)((time - hour) * 60.0);
        return $"{(Main.dayTime ? "Day" : "Night")} {hour:D2}:{min:D2}";
    }

    private static bool TryParseClock(string input, out bool isDay, out double ticks)
    {
        isDay = true;
        ticks = 0;
        string[] parts = input.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[0], out int h) || !int.TryParse(parts[1], out int m) || h is < 0 or > 23 || m is < 0 or > 59)
        {
            return false;
        }

        double hours = h + (m / 60.0) - 4.5;
        if (hours < 0)
        {
            hours += 24.0;
        }

        double totalTicks = hours / 24.0 * 86400.0;
        if (totalTicks >= 54000.0)
        {
            isDay = false;
            ticks = totalTicks - 54000.0;
        }
        else
        {
            isDay = true;
            ticks = totalTicks;
        }

        return true;
    }

    private static NPC? FindActiveNpc(string query)
    {
        bool byId = int.TryParse(query, out int typeId);
        for (int i = 0; i < Main.maxNPCs; i++)
        {
            NPC n = Main.npc[i];
            if (!n.active)
            {
                continue;
            }

            if ((byId && n.type == typeId) ||
                n.FullName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                n.GivenName.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                return n;
            }
        }

        return null;
    }

    private static bool TryResolveItem(string query, out int itemId, out string itemName)
    {
        if (int.TryParse(query, out itemId) && itemId > 0 && itemId < ItemID.Count)
        {
            itemName = Lang.GetItemNameValue(itemId);
            return true;
        }

        if (ItemID.Search.TryGetId(query, out itemId))
        {
            itemName = Lang.GetItemNameValue(itemId);
            return true;
        }

        for (int i = 1; i < ItemID.Count; i++)
        {
            string name = Lang.GetItemNameValue(i);
            if (!string.IsNullOrEmpty(name) && name.Equals(query, StringComparison.OrdinalIgnoreCase))
            {
                itemId = i;
                itemName = name;
                return true;
            }
        }

        itemId = 0;
        itemName = string.Empty;
        return false;
    }

    private static bool TryResolveBuff(string query, out int buffId, out string buffName)
    {
        if (int.TryParse(query, out buffId) && buffId > 0 && buffId < BuffID.Count)
        {
            buffName = Lang.GetBuffName(buffId);
            return true;
        }

        if (BuffID.Search.TryGetId(query, out buffId))
        {
            buffName = Lang.GetBuffName(buffId);
            return true;
        }

        for (int i = 1; i < BuffID.Count; i++)
        {
            string name = Lang.GetBuffName(i);
            if (!string.IsNullOrEmpty(name) && name.Equals(query, StringComparison.OrdinalIgnoreCase))
            {
                buffId = i;
                buffName = name;
                return true;
            }
        }

        buffId = 0;
        buffName = string.Empty;
        return false;
    }

    private static bool TryResolveNpcType(string query, out int npcType, out string npcName)
    {
        if (int.TryParse(query, out npcType) && npcType != 0 && npcType < NPCID.Count)
        {
            npcName = Lang.GetNPCNameValue(npcType);
            return true;
        }

        if (NPCID.Search.TryGetId(query, out npcType))
        {
            npcName = Lang.GetNPCNameValue(npcType);
            return true;
        }

        for (int i = 1; i < NPCID.Count; i++)
        {
            string name = Lang.GetNPCNameValue(i);
            if (!string.IsNullOrEmpty(name) && name.Equals(query, StringComparison.OrdinalIgnoreCase))
            {
                npcType = i;
                npcName = name;
                return true;
            }
        }

        npcType = 0;
        npcName = string.Empty;
        return false;
    }

    private static bool TryResolveBossType(string query, out int npcType, out string bossName)
    {
        npcType = query.ToLowerInvariant() switch
        {
            "slime" or "kingslime" => NPCID.KingSlime,
            "eoc" or "eye" => NPCID.EyeofCthulhu,
            "eow" or "eater" => NPCID.EaterofWorldsHead,
            "boc" or "brain" => NPCID.BrainofCthulhu,
            "qb" or "queenbee" => NPCID.QueenBee,
            "skeletron" => NPCID.SkeletronHead,
            "deerclops" => NPCID.Deerclops,
            "wof" or "wall" => NPCID.WallofFlesh,
            "queenslime" or "qs" => NPCID.QueenSlimeBoss,
            "twins" => NPCID.Retinazer,
            "destroyer" => NPCID.TheDestroyer,
            "prime" or "skeletronprime" => NPCID.SkeletronPrime,
            "plantera" => NPCID.Plantera,
            "golem" => NPCID.Golem,
            "fishron" or "duke" => NPCID.DukeFishron,
            "empress" or "eol" => NPCID.HallowBoss,
            "cultist" => NPCID.CultistBoss,
            "moonlord" or "ml" => NPCID.MoonLordCore,
            _ => 0
        };
        if (npcType != 0)
        {
            bossName = Lang.GetNPCNameValue(npcType);
            return true;
        }

        return TryResolveNpcType(query, out npcType, out bossName);
    }
}
