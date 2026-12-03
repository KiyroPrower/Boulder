namespace Boulder.Plugin.GhostView;

internal sealed class RespawnTracker
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, DateTime> _timers = new(StringComparer.Ordinal);
    private readonly HashSet<string> _reconnectPlayers = new(StringComparer.Ordinal);

    internal double StartCountdown(string playerName, int durationSeconds, DateTime utcNow)
    {
        lock (_lock)
        {
            if (_timers.TryGetValue(playerName, out DateTime existingExpiry) && existingExpiry > utcNow)
            {
                return Math.Max(0.0, (existingExpiry - utcNow).TotalSeconds);
            }

            _timers[playerName] = utcNow.AddSeconds(durationSeconds);
            return durationSeconds;
        }
    }

    internal double GetRemainingSeconds(string playerName, DateTime utcNow)
    {
        lock (_lock)
        {
            if (!_timers.TryGetValue(playerName, out DateTime expiry))
            {
                return 0.0;
            }

            return Math.Max(0.0, (expiry - utcNow).TotalSeconds);
        }
    }

    internal bool IsFinished(string playerName, DateTime utcNow)
    {
        lock (_lock)
        {
            return !_timers.TryGetValue(playerName, out DateTime expiry) || expiry <= utcNow;
        }
    }

    internal void MarkReconnect(string playerName)
    {
        lock (_lock)
        {
            _reconnectPlayers.Add(playerName);
        }
    }

    internal bool IsReconnectPlayer(string playerName)
    {
        lock (_lock)
        {
            return _reconnectPlayers.Contains(playerName);
        }
    }

    internal bool ConsumeReconnect(string playerName)
    {
        lock (_lock)
        {
            return _reconnectPlayers.Remove(playerName);
        }
    }

    internal List<string>? DrainExpired(DateTime utcNow)
    {
        lock (_lock)
        {
            if (_timers.Count == 0)
            {
                return null;
            }

            List<string>? expired = null;
            foreach (KeyValuePair<string, DateTime> entry in _timers)
            {
                if (entry.Value <= utcNow)
                {
                    (expired ??= []).Add(entry.Key);
                }
            }

            if (expired is not null)
            {
                foreach (string name in expired)
                {
                    _timers.Remove(name);
                }
            }

            return expired;
        }
    }

    internal void Clear()
    {
        lock (_lock)
        {
            _timers.Clear();
            _reconnectPlayers.Clear();
        }
    }
}
