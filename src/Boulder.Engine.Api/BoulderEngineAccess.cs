using Boulder.Hooking;
using Boulder.Sdk.Engine;
using Boulder.Sdk.Threading;
using Boulder.Sdk.Versioning;
using Terraria;
using Terraria.ID;
using Terraria.Localization;

namespace Boulder.Engine.Api;

/// <summary>
/// Default <see cref="IBoulderEngineAccess"/>. Array properties are the engine's own arrays. Mutating
/// helpers assert the game thread; reading or writing the raw arrays is the plugin's responsibility.
/// </summary>
public sealed class BoulderEngineAccess : IBoulderEngineAccess
{
    private readonly IGameThreadDispatcher _dispatcher;

    public BoulderEngineAccess(
        IGameThreadDispatcher dispatcher,
        Func<string> activeTileStorageProvider,
        EngineVersionAdapter versionAdapter,
        IHookManager hooks,
        IReflectionService reflection)
    {
        _dispatcher = dispatcher;
        Tiles = new GuardedTileAccess(dispatcher, activeTileStorageProvider);
        VersionAdapter = versionAdapter;
        Capabilities = versionAdapter;
        Hooks = hooks;
        Reflection = reflection;
    }

    public Main? GameInstance => Main.instance;
    public Player[] Players => Main.player;
    public NPC[] Npcs => Main.npc;
    public Projectile[] Projectiles => Main.projectile;
    public WorldItem[] Items => Main.item;
    public Chest[] Chests => Main.chest;
    public Recipe[] Recipes => Main.recipe;
    public Liquid[] Liquids => Main.liquid;
    public RemoteClient[] Clients => Netplay.Clients;
    public MessageBuffer[] MessageBuffers => NetMessage.buffer;
    public IGuardedTileAccess Tiles { get; }
    public IEngineVersionAdapter VersionAdapter { get; }
    public IEngineCapabilityRegistry Capabilities { get; }
    public IHookManager Hooks { get; }
    public IReflectionService Reflection { get; }

    public bool PlaceTile(int x, int y, int tileType, bool mute = true, bool forced = true, int player = -1, int style = 0, bool sync = true)
    {
        _dispatcher.AssertMainThread(nameof(PlaceTile));
        if (!Tiles.InBounds(x, y))
        {
            return false;
        }

        bool placed = WorldGen.PlaceTile(x, y, tileType, mute, forced, player, style);
        if (placed && sync)
        {
            NetMessage.SendTileSquare(-1, x, y, 5);
        }

        return placed;
    }

    public void KillTile(int x, int y, bool fail = false, bool effectOnly = false, bool noItem = false, bool sync = true)
    {
        _dispatcher.AssertMainThread(nameof(KillTile));
        if (!Tiles.InBounds(x, y))
        {
            return;
        }

        WorldGen.KillTile(x, y, fail, effectOnly, noItem);
        if (sync)
        {
            NetMessage.SendTileSquare(-1, x, y, 5);
        }
    }

    public void TripWire(int left, int top, int width, int height)
    {
        _dispatcher.AssertMainThread(nameof(TripWire));
        Wiring.TripWire(left, top, width, height);
    }

    public void SendNetMessage(int msgType, int remoteClient = -1, int ignoreClient = -1, NetworkText? text = null,
        int number = 0, float number2 = 0f, float number3 = 0f, float number4 = 0f, int number5 = 0, int number6 = 0, int number7 = 0)
    {
        _dispatcher.AssertMainThread(nameof(SendNetMessage));
        NetMessage.SendData(msgType, remoteClient, ignoreClient, text, number, number2, number3, number4, number5, number6, number7);
    }

    public void SendTileSquare(int whoAmI, int tileX, int tileY, int xSize, int ySize, TileChangeType changeType = TileChangeType.None)
    {
        _dispatcher.AssertMainThread(nameof(SendTileSquare));
        NetMessage.SendTileSquare(whoAmI, tileX, tileY, xSize, ySize, changeType);
    }
}

internal sealed class GuardedTileAccess : IGuardedTileAccess
{
    private readonly IGameThreadDispatcher _dispatcher;
    private readonly Func<string> _provider;

    public GuardedTileAccess(IGameThreadDispatcher dispatcher, Func<string> activeTileStorageProvider)
    {
        _dispatcher = dispatcher;
        _provider = activeTileStorageProvider;
    }

    public int Width => Main.maxTilesX;
    public int Height => Main.maxTilesY;
    public string StorageProvider => _provider();
    public bool IsCompactStorageActive => string.Equals(StorageProvider, "compact", StringComparison.OrdinalIgnoreCase);

    public bool InBounds(int x, int y) => Main.tile is not null && x >= 0 && x < Width && y >= 0 && y < Height;

    public ITile? GetTile(int x, int y) => InBounds(x, y) ? Main.tile[x, y] : null;

    public TileSnapshot? ReadSnapshot(int x, int y) => GetTile(x, y) is { } t
        ? new TileSnapshot(x, y, t.active(), t.type, t.wall, t.liquid, t.liquidType(), t.frameX, t.frameY)
        : null;

    public bool MutateTile(int x, int y, Action<ITile> mutator, bool sync = false)
    {
        ArgumentNullException.ThrowIfNull(mutator);
        _dispatcher.AssertMainThread(nameof(MutateTile));
        if (GetTile(x, y) is not { } tile)
        {
            return false;
        }

        mutator(tile);
        if (sync)
        {
            NetMessage.SendTileSquare(-1, x, y, 3);
        }

        return true;
    }

    public int MutateRegion(int startX, int startY, int width, int height, Action<int, int, ITile> mutator, bool sync = true)
    {
        ArgumentNullException.ThrowIfNull(mutator);
        _dispatcher.AssertMainThread(nameof(MutateRegion));
        int x0 = Math.Max(0, startX);
        int y0 = Math.Max(0, startY);
        int x1 = (int)Math.Min(Width, (long)startX + width);
        int y1 = (int)Math.Min(Height, (long)startY + height);

        int count = 0;
        for (int x = x0; x < x1; x++)
        {
            for (int y = y0; y < y1; y++)
            {
                if (GetTile(x, y) is { } tile)
                {
                    mutator(x, y, tile);
                    count++;
                }
            }
        }

        if (sync && count > 0)
        {
            for (int x = x0; x < x1; x += 50)
            {
                for (int y = y0; y < y1; y += 50)
                {
                    NetMessage.SendTileSquare(-1, x, y, Math.Min(50, x1 - x), Math.Min(50, y1 - y), TileChangeType.None);
                }
            }
        }

        return count;
    }

    public bool VerifyStorageIntegrity(out string? violation)
    {
        violation = null;
        if (Main.tile is null)
        {
            violation = "Main.tile is null.";
        }
        else if (IsCompactStorageActive && Main.tile.GetType().Name != "CompactTileStorage")
        {
            violation = $"Main.tile was replaced by '{Main.tile.GetType().FullName}' while compact storage is active.";
        }

        return violation is null;
    }
}
