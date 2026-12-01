namespace Boulder.Sdk.Events;

public sealed class ServerTickEvent : BoulderEvent
{
    public ServerTickEvent(long tickNumber, double deltaMs)
    {
        TickNumber = tickNumber;
        DeltaMs = deltaMs;
    }

    public long TickNumber { get; }
    public double DeltaMs { get; }
}

public sealed class PlayerJoiningEvent : CancellableBoulderEvent
{
    public PlayerJoiningEvent(int playerIndex, string name, string ipAddress, string clientUuid)
    {
        PlayerIndex = playerIndex;
        Name = name;
        IpAddress = ipAddress;
        ClientUuid = clientUuid;
    }

    public int PlayerIndex { get; }
    public string Name { get; }
    public string IpAddress { get; }
    public string ClientUuid { get; }
}

public sealed class PlayerJoinedEvent : BoulderEvent
{
    public PlayerJoinedEvent(IBoulderPlayer player) => Player = player;
    public IBoulderPlayer Player { get; }
}

public sealed class PlayerLeftEvent : BoulderEvent
{
    public PlayerLeftEvent(int playerIndex, string playerName, string reason)
    {
        PlayerIndex = playerIndex;
        PlayerName = playerName;
        Reason = reason;
    }

    public int PlayerIndex { get; }
    public string PlayerName { get; }
    public string Reason { get; }
}

public sealed class PlayerChatEvent : CancellableBoulderEvent
{
    public PlayerChatEvent(IBoulderPlayer player, string message)
    {
        Player = player;
        Message = message;
    }

    public IBoulderPlayer Player { get; }
    public string Message { get; set; }
}

public sealed class TileEditEvent : CancellableBoulderEvent
{
    public TileEditEvent(IBoulderPlayer player, byte action, int tileX, int tileY, short data, byte flags)
    {
        Player = player;
        Action = action;
        TileX = tileX;
        TileY = tileY;
        Data = data;
        Flags = flags;
    }

    public IBoulderPlayer Player { get; }
    public byte Action { get; }
    public int TileX { get; }
    public int TileY { get; }
    public short Data { get; }
    public byte Flags { get; }
}

public sealed class NpcSpawnEvent : CancellableBoulderEvent
{
    public NpcSpawnEvent(int npcIndex, int npcType, float x, float y)
    {
        NpcIndex = npcIndex;
        NpcType = npcType;
        X = x;
        Y = y;
    }

    public int NpcIndex { get; }
    public int NpcType { get; }
    public float X { get; }
    public float Y { get; }
}

public sealed class NpcKilledEvent : BoulderEvent
{
    public NpcKilledEvent(int npcIndex, int npcType, string name, bool isBoss, float x, float y)
    {
        NpcIndex = npcIndex;
        NpcType = npcType;
        Name = name;
        IsBoss = isBoss;
        X = x;
        Y = y;
    }

    public int NpcIndex { get; }
    public int NpcType { get; }
    public string Name { get; }
    public bool IsBoss { get; }
    public float X { get; }
    public float Y { get; }
}

public sealed class PlayerInventoryChangeEvent : BoulderEvent
{
    public PlayerInventoryChangeEvent(
        IBoulderPlayer player,
        short slot,
        short itemType,
        short stack,
        byte prefix,
        bool favorited)
    {
        Player = player;
        Slot = slot;
        ItemType = itemType;
        Stack = stack;
        Prefix = prefix;
        Favorited = favorited;
    }

    public IBoulderPlayer Player { get; }
    public short Slot { get; }
    public short ItemType { get; }
    public short Stack { get; }
    public byte Prefix { get; }
    public bool Favorited { get; }
}
