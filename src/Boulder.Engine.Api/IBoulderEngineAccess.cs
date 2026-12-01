using Boulder.Hooking;
using Boulder.Sdk.Versioning;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.Localization;
using Terraria.Net.Sockets;

namespace Boulder.Engine.Api;

/// <summary>
/// Dual-target version adapter abstracting verified differences between Terraria 1.4.5.8 (OTAPI 3.3.14)
/// and Terraria 1.4.6.1 (OTAPI 3.3.15).
/// </summary>
public interface IEngineVersionAdapter
{
    EngineVersionInfo VersionInfo { get; }
    bool IsGnsSupported { get; }
    bool IsGnsEnabled { get; }
    bool IsRemoteClientActive(RemoteClient client);
    ISocket? GetRemoteClientSocket(RemoteClient client);
    int SpawnProjectile(
        IEntitySource? source,
        float x,
        float y,
        float vx,
        float vy,
        int type,
        int damage,
        float knockBack,
        int owner = 255,
        float ai0 = 0f,
        float ai1 = 0f,
        float ai2 = 0f);
    int SpawnItem(
        IEntitySource? source,
        int x,
        int y,
        int width,
        int height,
        int type,
        int stack = 1,
        bool noBroadcast = false,
        int prefix = 0);
    void SendPlayerHurt(
        int playerIndex,
        PlayerDeathReason reason,
        int damage,
        int direction,
        bool critical,
        bool pvp,
        int cooldownCounter,
        int remoteClient = -1,
        int ignoreClient = -1);
}

/// <summary>
/// Boulder API 2.0 Layer 2 — Direct strongly-typed access to real Terraria engine structures
/// without mandatory high-level wrappers, while protecting <c>CompactTileStorage</c> integrity.
/// </summary>
public interface IBoulderEngineAccess
{
    /// <summary>Active <see cref="Terraria.Main"/> instance, or null in headless control-plane mode.</summary>
    Main? GameInstance { get; }

    /// <summary>Real <c>Terraria.Main.player</c> array.</summary>
    Player[] Players { get; }

    /// <summary>Real <c>Terraria.Main.npc</c> array.</summary>
    NPC[] Npcs { get; }

    /// <summary>Real <c>Terraria.Main.projectile</c> array.</summary>
    Projectile[] Projectiles { get; }

    /// <summary>Real <c>Terraria.Main.item</c> array.</summary>
    WorldItem[] Items { get; }

    /// <summary>Real <c>Terraria.Main.chest</c> array (includes town shops via <c>Main.shop</c>).</summary>
    Chest[] Chests { get; }

    /// <summary>Real <c>Terraria.Main.recipe</c> array.</summary>
    Recipe[] Recipes { get; }

    /// <summary>Real <c>Terraria.Main.liquid</c> array.</summary>
    Liquid[] Liquids { get; }

    /// <summary>Real <c>Terraria.Netplay.Clients</c> array.</summary>
    RemoteClient[] Clients { get; }

    /// <summary>Real <c>Terraria.NetMessage.buffer</c> array.</summary>
    MessageBuffer[] MessageBuffers { get; }

    /// <summary>Guarded direct tile grid access preserving <c>CompactTileStorage</c>.</summary>
    IGuardedTileAccess Tiles { get; }

    /// <summary>Dual-target version adapter for Terraria 1.4.5.8 / 1.4.6.1.</summary>
    IEngineVersionAdapter VersionAdapter { get; }

    /// <summary>Runtime version and capability registry.</summary>
    IEngineCapabilityRegistry Capabilities { get; }

    /// <summary>Layer 3 runtime detour and IL hook manager.</summary>
    IHookManager Hooks { get; }

    /// <summary>Layer 3 reflection discovery and dynamic invocation service.</summary>
    IReflectionService Reflection { get; }

    /// <summary>Invokes <c>Terraria.WorldGen.PlaceTile</c> directly with optional network sync.</summary>
    bool PlaceTile(int x, int y, int tileType, bool mute = true, bool forced = true, int player = -1, int style = 0, bool sync = true);

    /// <summary>Invokes <c>Terraria.WorldGen.KillTile</c> directly with optional network sync.</summary>
    void KillTile(int x, int y, bool fail = false, bool effectOnly = false, bool noItem = false, bool sync = true);

    /// <summary>Invokes <c>Terraria.Wiring.TripWire</c> directly.</summary>
    void TripWire(int left, int top, int width, int height);

    /// <summary>Invokes <c>Terraria.NetMessage.SendData</c> directly.</summary>
    void SendNetMessage(
        int msgType,
        int remoteClient = -1,
        int ignoreClient = -1,
        NetworkText? text = null,
        int number = 0,
        float number2 = 0f,
        float number3 = 0f,
        float number4 = 0f,
        int number5 = 0,
        int number6 = 0,
        int number7 = 0);

    /// <summary>Invokes <c>Terraria.NetMessage.SendTileSquare</c> directly.</summary>
    void SendTileSquare(int whoAmI, int tileX, int tileY, int xSize, int ySize, TileChangeType changeType = TileChangeType.None);
}
