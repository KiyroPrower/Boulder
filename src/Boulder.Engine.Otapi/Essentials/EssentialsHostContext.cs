using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Networking;
using Boulder.Sdk.Services;
using Boulder.Sdk.Threading;
using Microsoft.Extensions.Logging;

namespace Boulder.Engine.Otapi.Essentials;

public sealed record EssentialsHostContext(
    IBoulderServer Server,
    ICommandRegistry Commands,
    IPluginStorage Storage,
    IGameThreadDispatcher? Dispatcher,
    IPacketService? PacketService,
    ILogger Logger,
    CancellationToken UnloadToken)
{
    public IDisposable RunEvery(TimeSpan interval, Action action) =>
        new System.Threading.Timer(_ => action(), null, interval, interval);

    public IDisposable RunAfter(TimeSpan delay, Action action) =>
        new System.Threading.Timer(_ => action(), null, delay, Timeout.InfiniteTimeSpan);
}
