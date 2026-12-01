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

            string level = logLevel switch
            {
                LogLevel.Trace => "TRACE",
                LogLevel.Debug => "DEBUG",
                LogLevel.Information => "INFO",
                LogLevel.Warning => "WARN",
                LogLevel.Error => "ERROR",
                LogLevel.Critical => "CRIT",
                _ => "INFO"
            };

            _hub.Publish(level, _category, msg);
            System.Console.WriteLine($"[{DateTime.Now:HH:mm:ss} {level}] [{_category}] {msg}");
        }
    }
}
