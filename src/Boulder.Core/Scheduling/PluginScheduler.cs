using System.Collections.Concurrent;
using System.Diagnostics;
using Boulder.Sdk;

namespace Boulder.Core.Scheduling;

/// <summary>
/// Owner-scoped main-thread task scheduler. All scheduled timers for a plugin are automatically
/// cancelled when that plugin unloads or hot-reloads — zero leaked timers.
/// </summary>
public sealed class PluginScheduler : IDisposable
{
    private readonly IBoulderServer _server;
    private readonly ConcurrentDictionary<string, List<ScheduledHandle>> _byOwner = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();

    private sealed class ScheduledHandle : IDisposable
    {
        private readonly Timer _timer;
        private int _disposed;

        public ScheduledHandle(Timer timer) => _timer = timer;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _timer.Dispose();
            }
        }
    }

    public PluginScheduler(IBoulderServer server) => _server = server;

    public IDisposable RunEvery(string ownerId, TimeSpan interval, Action action)
    {
        TimeSpan safe = interval < TimeSpan.FromMilliseconds(50) ? TimeSpan.FromMilliseconds(50) : interval;
        var timer = new Timer(_ => _server.RunOnMainThread(action), null, safe, safe);
        return Track(ownerId, timer);
    }

    public IDisposable RunAfter(string ownerId, TimeSpan delay, Action action)
    {
        TimeSpan safe = delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
        var timer = new Timer(_ => _server.RunOnMainThread(action), null, safe, Timeout.InfiniteTimeSpan);
        return Track(ownerId, timer);
    }

    public int CancelOwner(string ownerId)
    {
        lock (_sync)
        {
            if (!_byOwner.TryRemove(ownerId, out List<ScheduledHandle>? list))
            {
                return 0;
            }

            foreach (ScheduledHandle h in list)
            {
                h.Dispose();
            }

            return list.Count;
        }
    }

    private IDisposable Track(string ownerId, Timer timer)
    {
        var handle = new ScheduledHandle(timer);
        lock (_sync)
        {
            List<ScheduledHandle> list = _byOwner.GetOrAdd(ownerId, _ => new List<ScheduledHandle>());
            list.Add(handle);
        }

        return handle;
    }

    public void Dispose()
    {
        lock (_sync)
        {
            foreach (List<ScheduledHandle> list in _byOwner.Values)
            {
                foreach (ScheduledHandle h in list)
                {
                    h.Dispose();
                }
            }

            _byOwner.Clear();
        }
    }
}
