namespace Boulder.Sdk.Events;

/// <summary>Fired at the start of Boulder server subsystem initialization.</summary>
public sealed class ServerInitializingEvent : BoulderEvent
{
    public ServerInitializingEvent(string serverVersion, string terrariaVersion)
    {
        ServerVersion = serverVersion;
        TerrariaVersion = terrariaVersion;
    }

    public string ServerVersion { get; }
    public string TerrariaVersion { get; }
}

/// <summary>Fired once core Boulder subsystems and plugins are initialized.</summary>
public sealed class ServerInitializedEvent : BoulderEvent
{
    public ServerInitializedEvent(int loadedPluginCount, string tileStorageProvider)
    {
        LoadedPluginCount = loadedPluginCount;
        TileStorageProvider = tileStorageProvider;
    }

    public int LoadedPluginCount { get; }
    public string TileStorageProvider { get; }
}

/// <summary>Fired immediately before the Terraria dedicated server loop starts listening.</summary>
public sealed class ServerStartingEvent : BoulderEvent
{
    public ServerStartingEvent(int port, int maxPlayers)
    {
        Port = port;
        MaxPlayers = maxPlayers;
    }

    public int Port { get; }
    public int MaxPlayers { get; }
}

/// <summary>Fired after the Terraria server has started and is ready to accept connections.</summary>
public sealed class ServerStartedEvent : BoulderEvent
{
    public ServerStartedEvent(string worldName, int port, int maxPlayers)
    {
        WorldName = worldName;
        Port = port;
        MaxPlayers = maxPlayers;
    }

    public string WorldName { get; }
    public int Port { get; }
    public int MaxPlayers { get; }
}

/// <summary>Fired when server shutdown has been requested and teardown is beginning.</summary>
public sealed class ServerStoppingEvent : BoulderEvent
{
    public ServerStoppingEvent(string reason) => Reason = reason;
    public string Reason { get; }
}

/// <summary>Fired after server loops and plugins have cleanly stopped.</summary>
public sealed class ServerStoppedEvent : BoulderEvent
{
    public ServerStoppedEvent(string reason) => Reason = reason;
    public string Reason { get; }
}

/// <summary>Fired whenever an isolated engine, hook, or plugin exception is captured by Boulder.</summary>
public sealed class ServerErrorEvent : BoulderEvent
{
    public override bool ExecutesOnMainThread => false;
    public override bool IsAsyncSafe => true;

    public ServerErrorEvent(string source, string message, Exception? exception = null, bool isFatal = false)
    {
        Source = source;
        Message = message;
        Exception = exception;
        IsFatal = isFatal;
    }

    public string Source { get; }
    public string Message { get; }
    public Exception? Exception { get; }
    public bool IsFatal { get; }
}
