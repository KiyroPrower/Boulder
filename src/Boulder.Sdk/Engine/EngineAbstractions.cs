namespace Boulder.Sdk.Engine;

/// <summary>Immutable snapshot of a single Terraria tile cell.</summary>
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

/// <summary>Immutable snapshot of an item slot inside a chest or inventory.</summary>
public readonly record struct ItemSlotSnapshot(
    int Slot,
    int ItemType,
    string Name,
    int Stack,
    byte Prefix,
    int Rarity);

/// <summary>Immutable snapshot of a world chest and its contents.</summary>
public sealed record ChestSnapshot(
    int Index,
    int TileX,
    int TileY,
    string Name,
    IReadOnlyList<ItemSlotSnapshot> Items);

/// <summary>Immutable snapshot of world weather parameters.</summary>
public readonly record struct WeatherSnapshot(
    bool IsRaining,
    double RainTimeRemaining,
    float MaxRaining,
    float WindSpeedCurrent,
    float WindSpeedTarget,
    bool IsSandstorm);

/// <summary>Immutable snapshot of active global Terraria world events.</summary>
public readonly record struct WorldEventState(
    bool IsBloodMoon,
    bool IsEclipse,
    bool IsPumpkinMoon,
    bool IsFrostMoon,
    bool IsSlimeRain,
    int InvasionType,
    int InvasionSize,
    bool IsLanternNight);

/// <summary>Immutable snapshot of world progression milestones.</summary>
public readonly record struct WorldProgressionSnapshot(
    bool IsHardmode,
    bool DownedBoss1EyeOfCthulhu,
    bool DownedBoss2EvilBoss,
    bool DownedBoss3Skeletron,
    bool DownedQueenBee,
    bool DownedSlimeKing,
    bool DownedMechBossAny,
    bool DownedPlantBoss,
    bool DownedGolemBoss,
    bool DownedAncientCultist,
    bool DownedMoonLord);

/// <summary>High-level strongly-typed handle to an active Terraria NPC.</summary>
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

    // --- API 2.0 additive high-level extensions ---
    float VelocityX => 0f;
    float VelocityY => 0f;
    int Damage => 0;
    int Defense => 0;
    int AiStyle => 0;
    int TargetPlayerIndex => 255;
    float[] GetAiArray() => Array.Empty<float>();
    void SetVelocity(float vx, float vy) { }
    void SetAi(int slot, float value) { }
    void AddBuff(int buffType, int durationTicks) { }
    void ClearBuff(int buffType) { }
    void Despawn() => Kill();
}

/// <summary>High-level strongly-typed handle to an active Terraria projectile.</summary>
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

    // --- API 2.0 additive high-level extensions ---
    float VelocityX => 0f;
    float VelocityY => 0f;
    float KnockBack => 0f;
    int TimeLeft => 0;
    void SetVelocity(float vx, float vy) { }
    void SetAi(int slot, float value) { }
}

/// <summary>High-level strongly-typed handle to a dropped world item entity.</summary>
public interface IItemEntity
{
    int Index { get; }
    int Type { get; }
    string Name { get; }
    bool IsActive { get; }
    int Stack { get; set; }
    byte Prefix { get; set; }
    int Rarity { get; }
    int Damage { get; set; }
    float X { get; }
    float Y { get; }
    void SetVelocity(float vx, float vy);
    void Remove();
}

/// <summary>High-level manager for spawning, inspecting, and modifying world items.</summary>
public interface IItemManager
{
    IReadOnlyList<IItemEntity> GetActiveItems();
    IItemEntity? GetItem(int index);
    int SpawnItem(float x, float y, int itemType, int stack = 1, byte prefix = 0, bool broadcast = true);
    bool RemoveItem(int index);
}

/// <summary>High-level manager for spawning, inspecting, and modifying active projectiles.</summary>
public interface IProjectileManager
{
    IReadOnlyList<IProjectile> GetActiveProjectiles();
    IProjectile? GetProjectile(int index);
    int SpawnProjectile(float x, float y, float vx, float vy, int projectileType, int damage, float knockBack = 0f, int ownerPlayerIndex = 255, float ai0 = 0f, float ai1 = 0f);
    bool KillProjectile(int index);
}

/// <summary>High-level strongly-typed Terraria world facade respecting CompactTileStorage integrity.</summary>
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

    // --- API 2.0 additive high-level extensions (walls, liquids, regions, chests, weather, events, progression) ---
    bool SetWall(int x, int y, ushort wallType, bool sync = true) => false;
    bool ClearWall(int x, int y, bool sync = true) => false;
    bool SetLiquid(int x, int y, byte amount, byte liquidType, bool sync = true) => false;
    int FillRegion(int startX, int startY, int width, int height, ushort? tileType, ushort? wallType = null, bool sync = true) => 0;
    void SetTime(double time, bool isDayTime, bool sync = true) { }
    void SetSpawn(int tileX, int tileY, bool sync = true) { }
    WeatherSnapshot GetWeather() => default;
    void SetRain(bool enabled, double durationTicks = 18000, bool sync = true) { }
    WorldEventState GetWorldEvents() => default;
    WorldProgressionSnapshot GetProgression() => default;
    void SetHardmode(bool enabled, bool sync = true) { }
    bool StartInvasion(int invasionType) => false;
    void StopInvasion() { }
    IReadOnlyList<ChestSnapshot> GetChests() => Array.Empty<ChestSnapshot>();
    ChestSnapshot? GetChest(int chestIndex) => null;
    bool SetChestItem(int chestIndex, int slot, int itemType, int stack = 1, byte prefix = 0) => false;
    string GetBiomeSummaryAt(int tileX, int tileY) => "Unknown";
    void SyncSectionToAll(int tileX, int tileY, int width, int height) => SyncTileSquare(tileX, tileY, width, height);
}

/// <summary>
/// Explicit Low-Level API bridge clearly separated from the High-Level SDK.
/// Advanced plugins opt in here when direct access to underlying engine objects is required.
/// For strongly-typed direct engine access without casting, reference <c>Boulder.Engine.Api</c>.
/// </summary>
public interface ILowLevelAccess
{
    string RuntimeEngine { get; }
    string ProtocolVersion { get; }
    object? GetNativeGame();
    object? GetNativePlayer(int playerIndex);
    object? GetNativeNpc(int npcIndex);
    object? GetNativeProjectile(int projectileIndex);
    object? GetNativeItem(int itemIndex) => null;
    object? GetNativeChest(int chestIndex) => null;
    object? GetNativeTileCollection() => null;
}
