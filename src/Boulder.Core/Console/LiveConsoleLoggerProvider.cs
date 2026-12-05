using Microsoft.Extensions.Logging;

namespace Boulder.Core.Console;

public sealed class LiveConsoleLoggerProvider : ILoggerProvider
{
    private readonly LiveConsoleHub _hub;

    public LiveConsoleLoggerProvider(LiveConsoleHub hub) => _hub = hub;

    public ILogger CreateLogger(string categoryName) => new LiveConsoleLogger(categoryName, _hub);

    public void Dispose() { }

    private sealed class LiveConsoleLogger : ILogger
    {
        private static readonly object ConsoleLock = new();
        private readonly string _category;
        private readonly LiveConsoleHub _hub;

        public LiveConsoleLogger(string category, LiveConsoleHub hub)
        {
            int lastDot = category.LastIndexOf('.');
            _category = lastDot >= 0 ? category[(lastDot + 1)..] : category;
            _hub = hub;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            string msg = formatter(state, exception);
            if (exception is not null)
            {
                msg = $"{msg} | {exception.GetType().Name}: {exception.Message}";
            }

            (string level, ConsoleColor levelColor, ConsoleColor msgColor) = logLevel switch
            {
                LogLevel.Trace => ("TRACE", ConsoleColor.DarkGray, ConsoleColor.DarkGray),
                LogLevel.Debug => ("DEBUG", ConsoleColor.Gray, ConsoleColor.Gray),
                LogLevel.Information => ("INFO", ConsoleColor.Cyan, ConsoleColor.Gray),
                LogLevel.Warning => ("WARN", ConsoleColor.Yellow, ConsoleColor.Yellow),
                LogLevel.Error => ("ERROR", ConsoleColor.Red, ConsoleColor.Red),
                LogLevel.Critical => ("CRIT", ConsoleColor.DarkRed, ConsoleColor.Red),
                _ => ("INFO", ConsoleColor.Cyan, ConsoleColor.Gray)
            };

            _hub.Publish(level, _category, msg);

            string timestamp = DateTime.Now.ToString("HH:mm:ss");
            if (System.Console.IsOutputRedirected)
            {
                System.Console.WriteLine($"[{timestamp} {level}] [{_category}] {msg}");
                return;
            }

            lock (ConsoleLock)
            {
                WriteColored("[", ConsoleColor.DarkGray);
                WriteColored(timestamp, ConsoleColor.DarkGray);
                WriteColored(" ", ConsoleColor.DarkGray);
                WriteColored(level, levelColor);
                WriteColored("] [", ConsoleColor.DarkGray);
                WriteColored(_category, ConsoleColor.DarkCyan);
                WriteColored("] ", ConsoleColor.DarkGray);
                WriteColored(msg, msgColor);
                System.Console.WriteLine();
                System.Console.ResetColor();
            }
        }

        private static void WriteColored(string text, ConsoleColor color)
        {
            System.Console.ForegroundColor = color;
            System.Console.Write(text);
        }
    }
}
