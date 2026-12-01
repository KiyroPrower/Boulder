using System.Text;

namespace Boulder.Core.Console;

/// <summary>
/// Lightweight Tee TextWriter that mirrors stdout lines from Terraria / legacy plugins
/// into Boulder's LiveConsoleHub so WebSocket console clients see every line in real time.
/// </summary>
public sealed class ConsoleTapWriter : TextWriter
{
    private readonly TextWriter _inner;
    private readonly LiveConsoleHub _hub;
    private readonly StringBuilder _lineBuffer = new();
    private readonly object _lock = new();

    public ConsoleTapWriter(TextWriter inner, LiveConsoleHub hub)
    {
        _inner = inner;
        _hub = hub;
    }

    public override Encoding Encoding => _inner.Encoding;

    public override void Write(char value)
    {
        _inner.Write(value);
        if (value == '\r')
        {
            return;
        }

        if (value == '\n')
        {
            FlushBufferedLine();
            return;
        }

        lock (_lock)
        {
            if (_lineBuffer.Length < 4096)
            {
                _lineBuffer.Append(value);
            }
        }
    }

    public override void Write(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        _inner.Write(value);
        foreach (char c in value)
        {
            if (c == '\r') continue;
            if (c == '\n')
            {
                FlushBufferedLine();
            }
            else
            {
                lock (_lock)
                {
                    if (_lineBuffer.Length < 4096)
                    {
                        _lineBuffer.Append(c);
                    }
                }
            }
        }
    }

    public override void WriteLine(string? value)
    {
        _inner.WriteLine(value);
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        PublishIfNotBoulderFormatted(value);
    }

    private void FlushBufferedLine()
    {
        string line;
        lock (_lock)
        {
            if (_lineBuffer.Length == 0)
            {
                return;
            }

            line = _lineBuffer.ToString();
            _lineBuffer.Clear();
        }

        PublishIfNotBoulderFormatted(line);
    }

    private void PublishIfNotBoulderFormatted(string line)
    {
        string trimmed = line.TrimEnd();
        if (trimmed.Length == 0)
        {
            return;
        }

        // Avoid duplicating lines already published directly by LiveConsoleLoggerProvider or ConsoleCommandSender
        if (trimmed.StartsWith("[Boulder]", StringComparison.Ordinal) ||
            (trimmed.Length > 15 && trimmed[0] == '[' && trimmed[3] == ':' && trimmed[6] == ':'))
        {
            return;
        }

        string level = trimmed.Contains("error", StringComparison.OrdinalIgnoreCase)
            ? "ERROR"
            : trimmed.Contains("warn", StringComparison.OrdinalIgnoreCase)
                ? "WARN"
                : "INFO";

        _hub.Publish(level, "Server", trimmed);
    }
}
