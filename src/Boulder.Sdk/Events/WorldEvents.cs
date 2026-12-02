namespace Boulder.Sdk.Events;

/// <summary>Notification: a world file is about to load. A dedicated server's load cannot be cancelled.</summary>
public sealed class WorldLoadingEvent : BoulderEvent
{
    public WorldLoadingEvent(string worldPath) => WorldPath = worldPath;
    public string WorldPath { get; }
}

/// <summary>Fired after a Terraria world has finished loading into memory.</summary>
public sealed class WorldLoadedEvent : BoulderEvent
{
    public WorldLoadedEvent(string worldName, int width, int height, bool isHardmode)
    {
        WorldName = worldName;
        Width = width;
        Height = height;
        IsHardmode = isHardmode;
    }

    public string WorldName { get; }
    public int Width { get; }
    public int Height { get; }
    public bool IsHardmode { get; }
}

/// <summary>Fired immediately before world persistence begins (WorldFile.SaveWorldTiles / InternalSaveWorld).</summary>
public sealed class WorldSavingEvent : CancellableBoulderEvent
{
    public WorldSavingEvent(string worldName, bool isCloudSave = false, bool resetTime = false)
    {
        WorldName = worldName;
        IsCloudSave = isCloudSave;
        ResetTime = resetTime;
    }

    public string WorldName { get; }
    public bool IsCloudSave { get; }
    public bool ResetTime { get; }
}

/// <summary>Fired after world persistence has completed.</summary>
public sealed class WorldSavedEvent : BoulderEvent
{
    public WorldSavedEvent(string worldName, double durationMs)
    {
        WorldName = worldName;
        DurationMs = durationMs;
    }

    public string WorldName { get; }
    public double DurationMs { get; }
}

/// <summary>
/// Notification: world generation is starting. Not cancellable, because the server has no world without it;
/// individual passes can be skipped through <see cref="WorldGenerationStepEvent"/>.
/// </summary>
public sealed class WorldGenerationEvent : BoulderEvent
{
    public WorldGenerationEvent(string worldName, int seed, int width, int height)
    {
        WorldName = worldName;
        Seed = seed;
        Width = width;
        Height = height;
    }

    public string WorldName { get; }
    public int Seed { get; }
    public int Width { get; }
    public int Height { get; }
}

/// <summary>Fired when an individual WorldGen generation pass executes or is registered.</summary>
public sealed class WorldGenerationStepEvent : CancellableBoulderEvent
{
    public WorldGenerationStepEvent(string stepName, double weight)
    {
        StepName = stepName;
        Weight = weight;
    }

    public string StepName { get; }
    public double Weight { get; }
}

/// <summary>Fired for any player-initiated or engine tile edit operation (Packet 17 / WorldGen).</summary>
public sealed class WorldTileUpdateEvent : CancellableBoulderEvent
{
    private short _tileData;

    public WorldTileUpdateEvent(IBoulderPlayer? actor, byte action, int tileX, int tileY, short tileData, byte flags)
    {
        Actor = actor;
        Action = action;
        TileX = tileX;
        TileY = tileY;
        _tileData = tileData;
        Flags = flags;
    }

    public IBoulderPlayer? Actor { get; }
    public byte Action { get; }
    public int TileX { get; }
    public int TileY { get; }
    public short TileData { get => _tileData; set => SetMutated(ref _tileData, value, nameof(TileData)); }
    public byte Flags { get; }
}

/// <summary>Fired when a tile is placed in the world (Packet 17 PlaceTile / Packet 79 PlaceObject / WorldGen.PlaceTile).</summary>
public sealed class WorldTilePlaceEvent : CancellableBoulderEvent
{
    private int _tileType;
    private int _style;

    public WorldTilePlaceEvent(IBoulderPlayer? actor, int tileX, int tileY, int tileType, int style = 0)
    {
        Actor = actor;
        TileX = tileX;
        TileY = tileY;
        _tileType = tileType;
        _style = style;
    }

    public IBoulderPlayer? Actor { get; }
    public int TileX { get; }
    public int TileY { get; }
    public int TileType { get => _tileType; set => SetMutated(ref _tileType, value, nameof(TileType)); }
    public int Style { get => _style; set => SetMutated(ref _style, value, nameof(Style)); }
}

/// <summary>Fired when a tile is broken/mined (Packet 17 KillTile / WorldGen.KillTile).</summary>
public sealed class WorldTileBreakEvent : CancellableBoulderEvent
{
    public WorldTileBreakEvent(IBoulderPlayer? actor, int tileX, int tileY, ushort existingTileType, bool failOnly = false)
    {
        Actor = actor;
        TileX = tileX;
        TileY = tileY;
        ExistingTileType = existingTileType;
        FailOnly = failOnly;
    }

    public IBoulderPlayer? Actor { get; }
    public int TileX { get; }
    public int TileY { get; }
    public ushort ExistingTileType { get; }
    public bool FailOnly { get; }
}

/// <summary>Fired when a background wall is placed, broken, or painted (Packet 17 wall actions / Packet 64 PaintWall).</summary>
public sealed class WorldWallUpdateEvent : CancellableBoulderEvent
{
    private ushort _wallType;

    public WorldWallUpdateEvent(IBoulderPlayer? actor, int tileX, int tileY, ushort wallType, bool isRemoval)
    {
        Actor = actor;
        TileX = tileX;
        TileY = tileY;
        _wallType = wallType;
        IsRemoval = isRemoval;
    }

    public IBoulderPlayer? Actor { get; }
    public int TileX { get; }
    public int TileY { get; }
    public ushort WallType { get => _wallType; set => SetMutated(ref _wallType, value, nameof(WallType)); }
    public bool IsRemoval { get; }
}

/// <summary>Fired when liquid is placed or changed (Packet 48 LiquidSet).</summary>
public sealed class WorldLiquidUpdateEvent : CancellableBoulderEvent
{
    private byte _amount;
    private byte _liquidType;

    public WorldLiquidUpdateEvent(IBoulderPlayer? actor, int tileX, int tileY, byte amount, byte liquidType)
    {
        Actor = actor;
        TileX = tileX;
        TileY = tileY;
        _amount = amount;
        _liquidType = liquidType;
    }

    public IBoulderPlayer? Actor { get; }
    public int TileX { get; }
    public int TileY { get; }
    public byte Amount { get => _amount; set => SetMutated(ref _amount, value, nameof(Amount)); }
    public byte LiquidType { get => _liquidType; set => SetMutated(ref _liquidType, value, nameof(LiquidType)); }
}

/// <summary>Fired when a player requests to open a world chest (Packet 31 ChestGetContents / Packet 33 ChestOpen).</summary>
public sealed class WorldChestOpenEvent : CancellableBoulderEvent
{
    public WorldChestOpenEvent(IBoulderPlayer player, int chestIndex, int tileX, int tileY)
    {
        Player = player;
        ChestIndex = chestIndex;
        TileX = tileX;
        TileY = tileY;
    }

    public IBoulderPlayer Player { get; }
    public int ChestIndex { get; }
    public int TileX { get; }
    public int TileY { get; }
}

/// <summary>Fired when a player closes a world chest (Packet 33 ChestOpen with id == -1).</summary>
public sealed class WorldChestCloseEvent : BoulderEvent
{
    public WorldChestCloseEvent(IBoulderPlayer player, int previousChestIndex)
    {
        Player = player;
        PreviousChestIndex = previousChestIndex;
    }

    public IBoulderPlayer Player { get; }
    public int PreviousChestIndex { get; }
}

/// <summary>Fired when world time transitions or is explicitly modified (Main.UpdateTime / TimeSet).</summary>
public sealed class WorldTimeUpdateEvent : CancellableBoulderEvent
{
    private double _time;
    private bool _isDayTime;

    public WorldTimeUpdateEvent(double time, bool isDayTime, double dayRate)
    {
        _time = time;
        _isDayTime = isDayTime;
        DayRate = dayRate;
    }

    public double Time { get => _time; set => SetMutated(ref _time, value, nameof(Time)); }
    public bool IsDayTime { get => _isDayTime; set => SetMutated(ref _isDayTime, value, nameof(IsDayTime)); }
    public double DayRate { get; }
}

/// <summary>Fired when weather state changes (rain start/stop, wind speed change).</summary>
public sealed class WorldWeatherUpdateEvent : CancellableBoulderEvent
{
    private bool _isRaining;
    private float _windSpeedTarget;

    public WorldWeatherUpdateEvent(bool isRaining, double rainTime, float windSpeedTarget)
    {
        _isRaining = isRaining;
        RainTime = rainTime;
        _windSpeedTarget = windSpeedTarget;
    }

    public bool IsRaining { get => _isRaining; set => SetMutated(ref _isRaining, value, nameof(IsRaining)); }
    public double RainTime { get; }
    public float WindSpeedTarget { get => _windSpeedTarget; set => SetMutated(ref _windSpeedTarget, value, nameof(WindSpeedTarget)); }
}

/// <summary>Fired when an invasion starts, progresses, or is requested (Packet 61 / Main.StartInvasion).</summary>
public sealed class WorldInvasionEvent : CancellableBoulderEvent
{
    private int _invasionType;
    private int _invasionSize;

    public WorldInvasionEvent(int invasionType, int invasionSize, IBoulderPlayer? summonedBy = null)
    {
        _invasionType = invasionType;
        _invasionSize = invasionSize;
        SummonedBy = summonedBy;
    }

    public int InvasionType { get => _invasionType; set => SetMutated(ref _invasionType, value, nameof(InvasionType)); }
    public int InvasionSize { get => _invasionSize; set => SetMutated(ref _invasionSize, value, nameof(InvasionSize)); }
    public IBoulderPlayer? SummonedBy { get; }
}

/// <summary>Fired when a global world event starts (Blood Moon, Solar Eclipse, Meteor, Pumpkin/Frost Moon, Hardmode, Boss summon).</summary>
public sealed class WorldEventStartEvent : CancellableBoulderEvent
{
    public WorldEventStartEvent(string eventKind, int tileX = -1, int tileY = -1, IBoulderPlayer? triggeredBy = null)
    {
        EventKind = eventKind;
        TileX = tileX;
        TileY = tileY;
        TriggeredBy = triggeredBy;
    }

    public string EventKind { get; }
    public int TileX { get; }
    public int TileY { get; }
    public IBoulderPlayer? TriggeredBy { get; }
}

/// <summary>Fired when an active global world event concludes.</summary>
public sealed class WorldEventEndEvent : BoulderEvent
{
    public WorldEventEndEvent(string eventKind) => EventKind = eventKind;
    public string EventKind { get; }
}
