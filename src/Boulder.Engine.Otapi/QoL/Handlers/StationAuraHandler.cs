using Boulder.Engine.Api;
using Boulder.Core.Configuration;
using Boulder.Engine.Otapi.QoL.Models;
using Boulder.Sdk;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace Boulder.Engine.Otapi.QoL.Handlers;

public sealed class StationAuraHandler
{
    private const int MaskCrystalBall = 1 << 0;
    private const int MaskAmmoBox = 1 << 1;
    private const int MaskBewitching = 1 << 2;
    private const int MaskSharpening = 1 << 3;
    private const int MaskWarTable = 1 << 4;
    private const int MaskSliceOfCake = 1 << 5;
    private const int AllStationsMask = MaskCrystalBall | MaskAmmoBox | MaskBewitching | MaskSharpening | MaskWarTable | MaskSliceOfCake;

    private static readonly (int Mask, int BuffId)[] StationBuffMappings =
    {
        (MaskCrystalBall, BuffID.Clairvoyance),
        (MaskAmmoBox, BuffID.AmmoBox),
        (MaskBewitching, BuffID.Bewitched),
        (MaskSharpening, BuffID.Sharpened),
        (MaskWarTable, BuffID.WarTable),
        (MaskSliceOfCake, BuffID.SugarRush)
    };

    private readonly QoLHostContext _context;
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<QoLSettings> _getConfig;
    private readonly Func<int, PlayerQoLState?> _getPlayerState;

    public StationAuraHandler(
        QoLHostContext context,
        IBoulderEngineAccess engine,
        Func<QoLSettings> getConfig,
        Func<int, PlayerQoLState?> getPlayerState)
    {
        _context = context;
        _engine = engine;
        _getConfig = getConfig;
        _getPlayerState = getPlayerState;
    }

    public void Tick(long currentTick)
    {
        QoLSettings config = _getConfig();
        if (!config.LootAndBuffs.EnableStationAura || currentTick % config.LootAndBuffs.StationScanIntervalTicks != 0)
        {
            return;
        }

        IReadOnlyList<IBoulderPlayer> players = _context.Server.OnlinePlayers;
        if (players.Count == 0 || _engine.Tiles.Width <= 0 || _engine.Tiles.Height <= 0)
        {
            return;
        }

        int radius = config.LootAndBuffs.StationScanRadiusTiles;
        int buffTicks = config.LootAndBuffs.StationBuffDurationMinutes * 60 * 60;

        for (int p = 0; p < players.Count; p++)
        {
            IBoulderPlayer bp = players[p];
            if (!SmartQoLHelpers.TryGetNativePlayer(bp, _engine, out Player tPlayer, requireAlive: true))
            {
                continue;
            }

            PlayerQoLState? state = _getPlayerState(bp.Index);
            if (state is null || !state.StationAuraEnabled)
            {
                continue;
            }

            int centerX = (int)(tPlayer.Center.X / 16f);
            int centerY = (int)(tPlayer.Center.Y / 16f);
            int foundMask = ScanNearbyStations(centerX, centerY, radius);
            if (foundMask == 0)
            {
                continue;
            }

            int newlyApplied = ApplyFoundStationBuffs(bp.Index, tPlayer, foundMask, buffTicks);
            if (newlyApplied > 0)
            {
                SmartQoLHelpers.SendCombatText(
                    _engine,
                    bp.Index,
                    $"Station Buffs +{newlyApplied}",
                    new Color(130, 235, 255),
                    tPlayer.Center.X,
                    tPlayer.Center.Y - 24f);
            }
        }
    }

    private int ScanNearbyStations(int centerX, int centerY, int radius)
    {
        IGuardedTileAccess tiles = _engine.Tiles;
        int minX = Math.Max(0, centerX - radius);
        int maxX = Math.Min(tiles.Width - 1, centerX + radius);
        int minY = Math.Max(0, centerY - radius);
        int maxY = Math.Min(tiles.Height - 1, centerY + radius);

        int foundMask = 0;
        for (int x = minX; x <= maxX && foundMask != AllStationsMask; x++)
        {
            for (int y = minY; y <= maxY && foundMask != AllStationsMask; y++)
            {
                ITile? tile = tiles.GetTile(x, y);
                if (tile is null || !tile.active())
                {
                    continue;
                }

                foundMask |= GetStationMask(tile.type);
            }
        }

        return foundMask;
    }

    private int ApplyFoundStationBuffs(int playerIndex, Player tPlayer, int foundMask, int buffTicks)
    {
        int newlyApplied = 0;
        for (int i = 0; i < StationBuffMappings.Length; i++)
        {
            var (mask, buffId) = StationBuffMappings[i];
            if ((foundMask & mask) != 0 && SmartQoLHelpers.EnsureBuff(_engine, playerIndex, tPlayer, new BuffGrant(buffId, buffTicks, 3601)))
            {
                newlyApplied++;
            }
        }

        return newlyApplied;
    }

    private static int GetStationMask(ushort tileType) => tileType switch
    {
        TileID.CrystalBall => MaskCrystalBall,
        TileID.AmmoBox => MaskAmmoBox,
        TileID.BewitchingTable => MaskBewitching,
        TileID.SharpeningStation => MaskSharpening,
        TileID.WarTable => MaskWarTable,
        TileID.SliceOfCake => MaskSliceOfCake,
        _ => 0
    };
}
