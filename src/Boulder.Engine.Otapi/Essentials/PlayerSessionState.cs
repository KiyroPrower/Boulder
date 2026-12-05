namespace Boulder.Engine.Otapi.Essentials;

public readonly record struct WorldPoint(float X, float Y);

public readonly record struct TilePoint(int X, int Y);

internal sealed class PlayerSessionState : IDisposable
{
    private readonly object _sync = new();
    private readonly List<WorldPoint> _backHistory = new();
    private readonly List<IDisposable> _timeCmdHandles = new();

    private IDisposable? _muteTimer;
    private TilePoint? _rulerPoint1;
    private TilePoint? _rulerPoint2;
    private int _awaitingRulerPoint;
    private string? _lastCommand;
    private bool _suppressNextTeleportBack;

    public string? LastCommand
    {
        get { lock (_sync) return _lastCommand; }
        set { lock (_sync) _lastCommand = value; }
    }

    public int AwaitingRulerPoint
    {
        get { lock (_sync) return _awaitingRulerPoint; }
        set { lock (_sync) _awaitingRulerPoint = value; }
    }

    public int BackHistoryCount
    {
        get { lock (_sync) return _backHistory.Count; }
    }

    public bool ConsumeSuppressNextTeleportBack()
    {
        lock (_sync)
        {
            if (!_suppressNextTeleportBack)
            {
                return false;
            }

            _suppressNextTeleportBack = false;
            return true;
        }
    }

    public void SuppressNextTeleportBack()
    {
        lock (_sync)
        {
            _suppressNextTeleportBack = true;
        }
    }

    public void PushBackHistory(float x, float y, int maxHistory)
    {
        int limit = Math.Max(1, maxHistory);
        lock (_sync)
        {
            _backHistory.Insert(0, new WorldPoint(x, y));
            while (_backHistory.Count > limit)
            {
                _backHistory.RemoveAt(_backHistory.Count - 1);
            }
        }
    }

    public bool TryPopBackHistory(int requestedSteps, out WorldPoint target, out int actualSteps)
    {
        lock (_sync)
        {
            if (_backHistory.Count == 0)
            {
                target = default;
                actualSteps = 0;
                return false;
            }

            actualSteps = Math.Clamp(requestedSteps, 1, _backHistory.Count);
            target = _backHistory[actualSteps - 1];
            _backHistory.RemoveRange(0, actualSteps);
            return true;
        }
    }

    public void SetRulerPoint(int slot, int tileX, int tileY)
    {
        lock (_sync)
        {
            var point = new TilePoint(tileX, tileY);
            if (slot == 1)
            {
                _rulerPoint1 = point;
            }
            else if (slot == 2)
            {
                _rulerPoint2 = point;
            }

            _awaitingRulerPoint = 0;
        }
    }

    public bool TryGetRulerPoints(out TilePoint point1, out TilePoint point2)
    {
        lock (_sync)
        {
            if (_rulerPoint1 is null || _rulerPoint2 is null)
            {
                point1 = default;
                point2 = default;
                return false;
            }

            point1 = _rulerPoint1.Value;
            point2 = _rulerPoint2.Value;
            return true;
        }
    }

    public void AddTimeCmdHandle(IDisposable handle)
    {
        lock (_sync)
        {
            _timeCmdHandles.Add(handle);
        }
    }

    public void RemoveTimeCmdHandle(IDisposable handle)
    {
        lock (_sync)
        {
            _timeCmdHandles.Remove(handle);
        }
    }

    public int CancelAllTimeCmds()
    {
        List<IDisposable> handles;
        lock (_sync)
        {
            if (_timeCmdHandles.Count == 0)
            {
                return 0;
            }

            handles = new List<IDisposable>(_timeCmdHandles);
            _timeCmdHandles.Clear();
        }

        foreach (IDisposable handle in handles)
        {
            handle.Dispose();
        }

        return handles.Count;
    }

    public void ReplaceMuteTimer(IDisposable? timer)
    {
        IDisposable? previous;
        lock (_sync)
        {
            previous = _muteTimer;
            _muteTimer = timer;
        }

        previous?.Dispose();
    }

    public void Dispose()
    {
        CancelAllTimeCmds();
        ReplaceMuteTimer(null);
    }
}
