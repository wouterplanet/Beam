using System.Globalization;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace Beam.Infrastructure.Logging;

/// <summary>
/// Minimal local file logger. Writes happen on a background task through a bounded channel so logging never
/// blocks the capture path. Keeps 7 daily files. Callers must not log secrets, URLs with signatures or image data.
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private const int RetainDays = 7;
    private readonly string _directory;
    private readonly LogLevel _minimum;
    private readonly Channel<string> _channel = Channel.CreateBounded<string>(new BoundedChannelOptions(2048) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    private readonly Task _writer;

    public FileLoggerProvider(string directory, LogLevel minimum)
    {
        _directory = directory;
        _minimum = minimum;
        _writer = Task.Run(WriteLoopAsync);
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public void Dispose()
    {
        _channel.Writer.TryComplete();
        _writer.Wait(TimeSpan.FromSeconds(2));
    }

    private void Enqueue(string line) => _channel.Writer.TryWrite(line);

    private async Task WriteLoopAsync()
    {
        try
        {
            Directory.CreateDirectory(_directory);
            CleanupOldFiles();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        var sb = new StringBuilder();
        while (await _channel.Reader.WaitToReadAsync())
        {
            sb.Clear();
            while (_channel.Reader.TryRead(out var line))
            {
                sb.AppendLine(line);
            }

            try
            {
                var file = Path.Combine(_directory, "beam-" + DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log");
                await File.AppendAllTextAsync(file, sb.ToString());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Logging is best-effort.
            }
        }
    }

    private void CleanupOldFiles()
    {
        foreach (var file in Directory.EnumerateFiles(_directory, "beam-*.log"))
        {
            if (File.GetLastWriteTime(file) < DateTime.Now.AddDays(-RetainDays))
            {
                File.Delete(file);
            }
        }
    }

    private sealed class FileLogger(FileLoggerProvider provider, string category) : ILogger
    {
        private readonly string _category = category.StartsWith("Beam.", StringComparison.Ordinal) ? category[(category.LastIndexOf('.') + 1)..] : category;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= provider._minimum && logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var line = string.Create(CultureInfo.InvariantCulture, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{logLevel.ToString()[..3].ToUpperInvariant()}] {_category}: {formatter(state, exception)}");
            if (exception is not null)
            {
                line += Environment.NewLine + Beam.Core.Diagnostics.CrashReportSanitizer.Sanitize(exception.ToString());
            }

            provider.Enqueue(line);
        }
    }
}
