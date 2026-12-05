using Boulder.Engine.Api;
using Boulder.Core.Configuration;
using Boulder.Engine.Otapi.QoL.Models;
using Boulder.Sdk;
using Terraria;
using Terraria.ID;

namespace Boulder.Engine.Otapi.QoL.Handlers;

public sealed class ArenaBuffsHandler
{
    private const int MaskCampfire = 1 << 0;
    private const int MaskHeartLantern = 1 << 1;
    private const int MaskStarInBottle = 1 << 2;
    private const int MaskSunflower = 1 << 3;
    private const int MaskBastStatue = 1 << 4;
    private const int AllArenaMask = MaskCampfire | MaskHeartLantern | MaskStarInBottle | MaskSunflower | MaskBastStatue;

    private static readonly (int Mask, int BuffId)[] ArenaBuffMappings =
    {
        (MaskCampfire, BuffID.Campfire),
        (MaskHeartLantern, BuffID.HeartLamp),
        (MaskStarInBottle, BuffID.StarInBottle),
        (MaskSunflower, BuffID.Sunflower),
        (MaskBastStatue, BuffID.CatBast)
    };

    private readonly QoLHostContext _context;
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<QoLSettings> _getConfig;
    private readonly Func<int, PlayerQoLState?> _getPlayerState;

    public ArenaBuffsHandler(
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
        if (!config.LootAndBuffs.EnablePortableArenaBuffs || currentTick % 120 != 0)
        {
            return;
        }

        IReadOnlyList<IBoulderPlayer> players = _context.Server.OnlinePlayers;
        for (int p = 0; p < players.Count; p++)
        {
            IBoulderPlayer bp = players[p];
            if (!SmartQoLHelpers.TryGetNativePlayer(bp, _engine, out Player tPlayer, requireAlive: true))
            {
                continue;
            }

            PlayerQoLState? state = _getPlayerState(bp.Index);
            if (state is null || !state.PortableArenaBuffsEnabled)
            {
                continue;
            }

            int mask = ScanPlayerArenaItems(tPlayer, config.LootAndBuffs.PortableArenaCheckBanks);
            if (mask == 0)
            {
                continue;
            }

            ApplyArenaBuffs(bp.Index, tPlayer, mask);
        }
    }

    private static int ScanPlayerArenaItems(Player tPlayer, bool checkBanks)
    {
        int mask = 0;
        ScanItems(tPlayer.inventory, ref mask);
        if (checkBanks && mask != AllArenaMask)
        {
            ScanItems(tPlayer.bank?.item, ref mask);
            ScanItems(tPlayer.bank2?.item, ref mask);
            ScanItems(tPlayer.bank3?.item, ref mask);
            ScanItems(tPlayer.bank4?.item, ref mask);
        }

        return mask;
    }

    private static void ScanItems(Item[]? items, ref int mask)
    {
        if (items is null || mask == AllArenaMask)
        {
            return;
        }

        for (int i = 0; i < items.Length && mask != AllArenaMask; i++)
        {
            Item? item = items[i];
            if (item is null || item.type <= 0 || item.stack <= 0)
            {
                continue;
            }

            if (item.type == ItemID.Campfire || item.createTile == TileID.Campfire)
            {
                mask |= MaskCampfire;
            }
            else if (item.type == ItemID.HeartLantern)
            {
                mask |= MaskHeartLantern;
            }
            else if (item.type == ItemID.StarinaBottle)
            {
                mask |= MaskStarInBottle;
            }
            else if (item.type == ItemID.Sunflower)
            {
                mask |= MaskSunflower;
            }
            else if (item.type == ItemID.CatBast)
            {
                mask |= MaskBastStatue;
            }
        }
    }

    private void ApplyArenaBuffs(int playerIndex, Player tPlayer, int mask)
    {
        for (int i = 0; i < ArenaBuffMappings.Length; i++)
        {
            var (bit, buffId) = ArenaBuffMappings[i];
            if ((mask & bit) != 0)
            {
                SmartQoLHelpers.EnsureBuff(_engine, playerIndex, tPlayer, new BuffGrant(buffId, 360, 181));
            }
        }
    }
}
