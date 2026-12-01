namespace Boulder.Protocol;

/// <summary>
/// Intercepts inbound or outbound Terraria packets before the engine processes or transmits them.
/// </summary>
public interface IPacketMiddleware
{
    /// <summary>
    /// Owning subsystem or plugin ID (used for automatic cleanup on hot-unload and profiling).
    /// </summary>
    string OwnerId { get; }

    /// <summary>
    /// Lower numeric priority executes earlier (e.g., Firewall = -1000, Security = -500, Plugins = 0).
    /// </summary>
    int Priority { get; }

    /// <summary>
    /// Processes the packet context. Call <see cref="PacketContext.Cancel"/> to block processing.
    /// </summary>
    void Handle(ref PacketContext context);
}
