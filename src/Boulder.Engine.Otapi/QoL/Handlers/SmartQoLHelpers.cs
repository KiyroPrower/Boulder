using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.NetModules;
using Terraria.ID;
using Terraria.Localization;
using Terraria.Net;

namespace Boulder.Engine.Otapi.QoL.Handlers;

internal readonly record struct BuffGrant(int BuffId, int DurationTicks, int MinRemainingTicks = 0);

internal static class SmartQoLHelpers
{
    public static bool HasPermissionOrConsole(ICommandSender sender, string permission) =>
        sender.IsConsole || sender.HasPermission(permission);

    public static bool TryGetNativePlayer(
        IBoulderPlayer player,
        IBoulderEngineAccess engine,
        out Player nativePlayer,
        bool requireAlive = false)
    {
        nativePlayer = null!;
        if (!player.IsConnected || player.Index < 0)
        {
            return false;
        }

        Player[] players = engine.Players;
        if (players is null || player.Index >= players.Length || player.Index >= Main.maxPlayers)
        {
            return false;
        }

        Player? candidate = players[player.Index];
        if (candidate is not { active: true })
        {
            return false;
        }

        if (requireAlive && candidate.dead)
        {
            return false;
        }

        nativePlayer = candidate;
        return true;
    }

    public static Vector2 GetOriginTile(IBoulderPlayer? player, IBoulderEngineAccess engine)
    {
        if (player is not null && TryGetNativePlayer(player, engine, out Player nativePlayer))
        {
            return new Vector2(nativePlayer.Center.X / 16f, nativePlayer.Center.Y / 16f);
        }

        return new Vector2(Main.spawnTileX, Main.spawnTileY);
    }

    public static bool IsAnyBossActive(NPC[]? npcs)
    {
        if (npcs is null)
        {
            return false;
        }

        int maxNpcs = Math.Min(npcs.Length, Main.maxNPCs);
        for (int i = 0; i < maxNpcs; i++)
        {
            if (npcs[i] is { active: true, boss: true })
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsNearTownNpcHome(NPC[]? npcs, Vector2 tilePos, int radiusTiles)
    {
        if (npcs is null)
        {
            return false;
        }

        float radiusSq = radiusTiles * (float)radiusTiles;
        int maxNpcs = Math.Min(npcs.Length, Main.maxNPCs);

        for (int i = 0; i < maxNpcs; i++)
        {
            NPC? npc = npcs[i];
            if (npc is not { active: true, townNPC: true } || npc.homeless)
            {
                continue;
            }

            if (Vector2.DistanceSquared(tilePos, new Vector2(npc.homeTileX, npc.homeTileY)) <= radiusSq)
            {
                return true;
            }
        }

        return false;
    }

    public static string GetCompassDirection(
        Vector2 from,
        Vector2 to,
        float nearDistSq = 9f,
        float axisThreshold = 8f)
    {
        Vector2 delta = to - from;
        if (delta.LengthSquared() < nearDistSq)
        {
            return "Here";
        }

        string vertical = delta.Y < -axisThreshold ? "N" : (delta.Y > axisThreshold ? "S" : string.Empty);
        string horizontal = delta.X < -axisThreshold ? "W" : (delta.X > axisThreshold ? "E" : string.Empty);
        string result = vertical + horizontal;
        return string.IsNullOrEmpty(result) ? "Nearby" : result;
    }

    public static bool IsStandardConsumableBuffFlagValid(int buffId)
    {
        if (buffId <= 0 || buffId >= BuffID.Count)
        {
            return false;
        }

        return !Main.debuff[buffId] &&
               !Main.buffNoSave[buffId] &&
               !Main.buffNoTimeDisplay[buffId] &&
               !Main.vanityPet[buffId] &&
               !Main.lightPet[buffId];
    }

    public static bool HasBuffWithTime(Player player, int buffId, int minTicks)
    {
        int maxBuffs = Math.Min(player.buffType.Length, Player.maxBuffs);
        for (int i = 0; i < maxBuffs; i++)
        {
            if (player.buffType[i] == buffId && player.buffTime[i] >= minTicks)
            {
                return true;
            }
        }

        return false;
    }

    public static bool EnsureBuff(
        IBoulderEngineAccess engine,
        int playerIndex,
        Player nativePlayer,
        BuffGrant grant)
    {
        if ((uint)(grant.BuffId - 1) >= BuffID.Count - 1 || grant.DurationTicks <= 0)
        {
            return false;
        }

        if (grant.MinRemainingTicks > 0 && HasBuffWithTime(nativePlayer, grant.BuffId, grant.MinRemainingTicks))
        {
            return false;
        }

        nativePlayer.AddBuff(grant.BuffId, grant.DurationTicks);
        engine.SendNetMessage((int)PacketId.PlayerAddBuff, playerIndex, -1, null, playerIndex, grant.BuffId, grant.DurationTicks);
        return true;
    }

    public static void SendCombatText(
        IBoulderEngineAccess engine,
        int remoteClient,
        string text,
        Color color,
        float worldX,
        float worldY)
    {
        engine.SendNetMessage(
            (int)PacketId.CreateCombatTextExtended,
            remoteClient,
            -1,
            NetworkText.FromLiteral(text),
            (int)color.PackedValue,
            worldX,
            worldY);
    }

    public static void SyncTileArea(
        QoLHostContext context,
        IBoulderEngineAccess engine,
        int startX,
        int startY,
        int width,
        int height)
    {
        int clampedX = Math.Clamp(startX, 0, Math.Max(0, engine.Tiles.Width - 1));
        int clampedY = Math.Clamp(startY, 0, Math.Max(0, engine.Tiles.Height - 1));
        int clampedW = Math.Min(width, engine.Tiles.Width - clampedX);
        int clampedH = Math.Min(height, engine.Tiles.Height - clampedY);
        if (clampedW <= 0 || clampedH <= 0)
        {
            return;
        }

        if (context.Server.World is { } world)
        {
            world.SyncSectionToAll(clampedX, clampedY, clampedW, clampedH);
        }
        else
        {
            engine.SendTileSquare(-1, clampedX, clampedY, clampedW, clampedH);
        }
    }

    public static void SendMapPing(int playerIndex, Vector2 tilePos)
    {
        NetManager.Instance.SendToClient(NetPingModule.Serialize(tilePos), playerIndex);
    }
}
