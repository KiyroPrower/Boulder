using System.Collections.Concurrent;
using Boulder.Core.Scheduling;
using Boulder.Sdk.Diagnostics;
using Boulder.Sdk.Threading;

namespace Boulder.Core.Threading;

/// <summary>
/// Marshals work onto Terraria's main thread. The engine calls <see cref="BindMainThread"/> from its tick;
/// until then <see cref="IsMainThread"/> is false and <see cref="AssertMainThread"/> does not throw (unbound).
/// Queueing is delegated to the host's own main-thread queue (<c>IBoulderServer.RunOnMainThread</c>).
/// </summary>
public sealed class GameThreadDispatcher : IGameThreadDispatcher, IOwnerResourceCleaner
{
    private readonly Action<Action> _enqueue;
    private readonly PluginScheduler? _scheduler;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _owners = new(StringComparer.OrdinalIgnoreCase);
    private int _mainThreadId = -1;
    private int _pending;

    public GameThreadDispatcher(Action<Action> enqueueOnMainThread, PluginScheduler? scheduler = null)
    {
        _enqueue = enqueueOnMainThread;
        _scheduler = scheduler;
    }

    public string ResourceName => "dispatcher owner token(s)";
    public int MainThreadId => Volatile.Read(ref _mainThreadId);
    public bool IsMainThread => MainThreadId == Environment.CurrentManagedThreadId;
    public int PendingMainThreadWorkCount => Volatile.Read(ref _pending);

    /// <summary>Records the calling thread as the main game thread (idempotent).</summary>
    public void BindMainThread() => Interlocked.CompareExchange(ref _mainThreadId, Environment.CurrentManagedThreadId, -1);

    public void AssertMainThread(string? operationName = null)
    {
        if (MainThreadId != -1 && !IsMainThread)
        {
            throw new InvalidOperationException(
                $"{operationName ?? "This operation"} must run on the Terraria main thread (current thread {Environment.CurrentManagedThreadId}, main {MainThreadId}). Use IGameThreadDispatcher.RunOnMainThread / InvokeOnMainThreadAsync.");
        }
    }

    public void RunOnMainThread(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Interlocked.Increment(ref _pending);
        _enqueue(() =>
        {
            try
            {
                action();
            }
            finally
            {
                Interlocked.Decrement(ref _pending);
            }
        });
    }

    public Task InvokeOnMainThreadAsync(Action action, CancellationToken cancellationToken = default) =>
        InvokeOnMainThreadAsync<object?>(() =>
        {
            action();
            return null;
        }, cancellationToken);

    public Task<T> InvokeOnMainThreadAsync<T>(Func<T> func, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(func);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<T>(cancellationToken);
        }

        if (IsMainThread)
        {
            try
            {
                return Task.FromResult(func());
            }
            catch (Exception ex)
            {
                return Task.FromException<T>(ex);
            }
        }

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration reg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken))
            : default;

        RunOnMainThread(() =>
        {
            try
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    tcs.TrySetCanceled(cancellationToken);
                    return;
                }

                tcs.TrySetResult(func());
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
            finally
            {
                reg.Dispose();
            }
        });

        return tcs.Task;
    }

    public Task RunBackgroundAsync(string ownerId, Func<CancellationToken, Task> work, CancellationToken cancellationToken = default) =>
        RunBackgroundAsync<object?>(ownerId, async ct =>
        {
            await work(ct).ConfigureAwait(false);
            return null;
        }, cancellationToken);

    public Task<T> RunBackgroundAsync<T>(string ownerId, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(GetOwnerCancellationToken(ownerId), cancellationToken);
        return Task.Run(async () =>
        {
            try
            {
                return await work(linked.Token).ConfigureAwait(false);
            }
            finally
            {
                linked.Dispose();
            }
        }, linked.Token);
    }

    public IDisposable ScheduleRepeating(string ownerId, TimeSpan interval, Action action) =>
        (_scheduler ?? throw new InvalidOperationException("No PluginScheduler configured.")).RunEvery(ownerId, interval, action);

    public IDisposable ScheduleOnce(string ownerId, TimeSpan delay, Action action) =>
        (_scheduler ?? throw new InvalidOperationException("No PluginScheduler configured.")).RunAfter(ownerId, delay, action);

    public CancellationToken GetOwnerCancellationToken(string ownerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        return _owners.GetOrAdd(ownerId, _ => new CancellationTokenSource()).Token;
    }

    public int CleanupOwner(string ownerId)
    {
        if (_owners.TryRemove(ownerId, out CancellationTokenSource? cts))
        {
            cts.Cancel();
            cts.Dispose();
            return 1;
        }

        return 0;
    }
}
