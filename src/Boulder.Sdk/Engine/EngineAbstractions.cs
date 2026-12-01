namespace Boulder.Sdk.Engine;

public readonly record struct TileSnapshot(
    int X,
    int Y,
    bool IsActive,
    ushort TileType,
    ushort WallType,
    byte LiquidAmount,
    byte LiquidType,
    short FrameX,
    short FrameY);

public interface INpc
{
    int Index { get; }
    int Type { get; }
    string FullName { get; }
    bool IsActive { get; }
    bool IsBoss { get; }
    bool IsTownNpc { get; }
    bool IsFriendly { get; }
    int Life { get; set; }
    int LifeMax { get; }
    float X { get; }
    float Y { get; }
    void Teleport(float x, float y);
    void Strike(int damage, float knockBack = 0f, int hitDirection = 0, bool crit = false);
    void Kill();
}

public interface IProjectile
{
    int Index { get; }
    int Type { get; }
    int OwnerPlayerIndex { get; }
    bool IsActive { get; }
    bool IsHostile { get; }
    int Damage { get; set; }
    float X { get; }
    float Y { get; }
    void Kill();
}

public interface IWorld
{
    string Name { get; }
    int Width { get; }
    int Height { get; }
    bool IsHardmode { get; }
    bool IsDayTime { get; }
    double Time { get; }
    int SpawnX { get; }
    int SpawnY { get; }

    TileSnapshot? GetTile(int x, int y);
    bool SetTile(int x, int y, ushort tileType, bool sync = true);
    bool ClearTile(int x, int y, bool sync = true);
    void SyncTileSquare(int x, int y, int width = 1, int height = 1);

    IReadOnlyList<INpc> GetActiveNpcs();
    INpc? GetNpc(int index);
    int SpawnNpc(int npcType, int tileX, int tileY);

    IReadOnlyList<IProjectile> GetActiveProjectiles();
    IProjectile? GetProjectile(int index);
}

/// <summary>
/// Explicit Low-Level API bridge clearly separated from the High-Level SDK.
/// Advanced plugins opt in here when direct access to underlying engine objects is required.
/// </summary>
public interface ILowLevelAccess
{
    string RuntimeEngine { get; }
    string ProtocolVersion { get; }
    object? GetNativeGame();
    object? GetNativePlayer(int playerIndex);
    object? GetNativeNpc(int npcIndex);
    object? GetNativeProjectile(int projectileIndex);
}
