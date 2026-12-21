using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Mochi.Core.Diagnostics;

public sealed class RollingFileLoggerProvider : ILoggerProvider
{
    private const long MaxFileBytes = 2 * 1024 * 1024;
    private readonly string _logPath;
    private readonly string _backupPath;
    private readonly LogLevel _minLevel;
    private readonly object _writeLock = new();
    private readonly ConcurrentDictionary<string, RollingFileLogger> _loggers = new(StringComparer.Ordinal);
    private bool _disposed;

    public RollingFileLoggerProvider(string logPath, LogLevel minLevel = LogLevel.Information)
    {
        _logPath = logPath;
        _backupPath = logPath + ".1";
        _minLevel = minLevel;
    }

    public ILogger CreateLogger(string categoryName)
        => _loggers.GetOrAdd(categoryName, name => new RollingFileLogger(this, name, _minLevel));

    public void Dispose()
    {
        _disposed = true;
        _loggers.Clear();
    }

    private void WriteLine(LogLevel level, string category, string message, Exception? exception)
    {
        if (_disposed)
        {
            return;
        }

        var shortCategory = category.Contains('.') ? category[(category.LastIndexOf('.') + 1)..] : category;
        var builder = new StringBuilder(160);
        builder.Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"))
            .Append(" [").Append(LevelTag(level)).Append("] ")
            .Append(shortCategory).Append(": ")
            .AppendLine(message);
        if (exception is not null)
        {
            builder.AppendLine(exception.ToString());
        }

        var line = builder.ToString();
        lock (_writeLock)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                var dir = Path.GetDirectoryName(_logPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                if (File.Exists(_logPath) && new FileInfo(_logPath).Length >= MaxFileBytes)
                {
                    File.Move(_logPath, _backupPath, overwrite: true);
                }

                File.AppendAllText(_logPath, line, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
            catch (Exception)
            {
                // 日志写入失败不应影响应用主流程。
            }
        }
    }

    private static string LevelTag(LogLevel level) => level switch
    {
        LogLevel.Trace => "TRC",
        LogLevel.Debug => "DBG",
        LogLevel.Information => "INF",
        LogLevel.Warning => "WRN",
        LogLevel.Error => "ERR",
        LogLevel.Critical => "CRT",
        _ => "INF",
    };

    private sealed class RollingFileLogger(RollingFileLoggerProvider owner, string category, LogLevel minLevel) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= minLevel && logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var text = formatter(state, exception);
            owner.WriteLine(logLevel, category, text, exception);
        }
    }
}
