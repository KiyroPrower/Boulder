using System.Collections.Concurrent;
using System.Threading.Channels;

namespace Boulder.Core.Console;

public sealed record ConsoleLogEntry(
    long Sequence,
    DateTimeOffset TimestampUtc,
    string Level,
    string Category,
    string Message);

/// <summary>
/// Thread-safe bounded ring buffer + real-time fan-out hub powering the live WebSocket admin console.
/// </summary>
public sealed class LiveConsoleHub
{
    private const int HistoryCapacity = 400;
    private readonly object _historyLock = new();
    private readonly Queue<ConsoleLogEntry> _history = new(HistoryCapacity);
    private readonly ConcurrentDictionary<Guid, Channel<ConsoleLogEntry>> _subscribers = new();
    private long _sequence;

    public ConsoleLogEntry Publish(string level, string category, string message)
    {
        var entry = new ConsoleLogEntry(
            Interlocked.Increment(ref _sequence),
            DateTimeOffset.UtcNow,
            level,
            category,
            message);

        lock (_historyLock)
        {
            if (_history.Count >= HistoryCapacity)
            {
                _history.Dequeue();
            }

            _history.Enqueue(entry);
        }

        foreach (Channel<ConsoleLogEntry> ch in _subscribers.Values)
        {
            ch.Writer.TryWrite(entry);
        }

        return entry;
    }

    public IReadOnlyList<ConsoleLogEntry> GetRecent(int maxCount = 150)
    {
        lock (_historyLock)
        {
            int skip = Math.Max(0, _history.Count - maxCount);
            return _history.Skip(skip).ToArray();
        }
    }

    public (Guid Id, ChannelReader<ConsoleLogEntry> Reader) Subscribe()
    {
        Guid id = Guid.NewGuid();
        var channel = Channel.CreateBounded<ConsoleLogEntry>(new BoundedChannelOptions(256)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });
        _subscribers[id] = channel;
        return (id, channel.Reader);
    }

    public void Unsubscribe(Guid id)
    {
        if (_subscribers.TryRemove(id, out Channel<ConsoleLogEntry>? channel))
        {
            channel.Writer.TryComplete();
        }
    }
}
