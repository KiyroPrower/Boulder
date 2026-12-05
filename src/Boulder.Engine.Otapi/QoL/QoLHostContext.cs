using Boulder.Sdk;
using Boulder.Sdk.Services;
using Boulder.Sdk.Threading;
using Microsoft.Extensions.Logging;

namespace Boulder.Engine.Otapi.QoL;

public sealed record QoLHostContext(
    IBoulderServer Server,
    IRegionService Regions,
    ILogger Logger,
    IGameThreadDispatcher? Dispatcher);
