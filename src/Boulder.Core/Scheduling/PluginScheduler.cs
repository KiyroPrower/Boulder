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
        private Action? _action;
        private int _disposed;

        public ScheduledHandle(IBoulderServer server, Action action, TimeSpan dueTime, TimeSpan period)
        {
            _action = action;
            _timer = new Timer(_ =>
            {
                Action? cb = Volatile.Read(ref _action);
                if (cb is not null)
                {
                    server.RunOnMainThread(cb);
                }
            }, null, dueTime, period);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                // Sever the plugin delegate immediately so TimerQueue can never pin a collectible ALC.
                Volatile.Write(ref _action, null);
                _timer.Dispose();
            }
        }
    }

    public PluginScheduler(IBoulderServer server) => _server = server;

    public IDisposable RunEvery(string ownerId, TimeSpan interval, Action action)
    {
        TimeSpan safe = interval < TimeSpan.FromMilliseconds(50) ? TimeSpan.FromMilliseconds(50) : interval;
        return Track(ownerId, new ScheduledHandle(_server, action, safe, safe));
    }

    public IDisposable RunAfter(string ownerId, TimeSpan delay, Action action)
    {
        TimeSpan safe = delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
        return Track(ownerId, new ScheduledHandle(_server, action, safe, Timeout.InfiniteTimeSpan));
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

    private IDisposable Track(string ownerId, ScheduledHandle handle)
    {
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
