using System.IO;
using MonsterCore.Networking.Tcp;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace MonsterCore.Core.Hosting;

public sealed record LogEntry(DateTimeOffset Time, LogLevel Level, string Category, string Message, string? ServerId, bool LiveOnly = false)
{
    public string Text => $"{Time:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level}] [{Category}] {Message}";
}

public sealed class DiagnosticLog : ILoggerProvider
{
    private readonly Queue<LogEntry> _history = new();
    private readonly Channel<LogEntry> _pending = Channel.CreateBounded<LogEntry>(4096);
    private readonly Task _writer;
    private volatile string? _error;
    private volatile string? _cleanupWarning;
    private int _dropped;
    private long _revision;
    public volatile bool DebugMode;
    private volatile ServerSettings _settings;
    private volatile object? _capture;
    public string Folder => _settings.LogFolder;
    public string Status => _error ?? (_dropped > 0 ? $"File logging skipped {_dropped} entries." : _cleanupWarning ?? "");
    public long Revision => Interlocked.Read(ref _revision);

    public DiagnosticLog(SettingsStore store)
    {
        _settings = store.Current;
        Configure(_settings);
        _writer = Task.Run(WriteFilesAsync);
    }

    public void Configure(ServerSettings settings)
    {
        lock (_history)
        {
            if ((_capture != null) != settings.LogMessageContents ||
                _settings.SaveMessageContents != settings.SaveMessageContents)
            {
                _capture = settings.LogMessageContents ? new object() : null;
                if (_capture == null) ClearView(_history.Where(e => e.LiveOnly));
            }
            _settings = settings;
            DebugMode = settings.DebugMode;
        }
    }

    public ILogger CreateLogger(string categoryName) => new Logger(this, () => categoryName);
    public ILogger CreateServiceLogger(SettingsStore profile, string id) =>
        new Logger(this, () => $"TCP · {profile.Current.Name}", id);

    private sealed class Logger(DiagnosticLog owner, Func<string> category, string? serverId = null) : ILogger, IMessageLog
    {
        public object? Capture => IsEnabled(LogLevel.Information) ? owner._capture : null;

        public void Write(object capture, string client, string message)
        {
            lock (owner._history)
            {
                if (Capture != capture) return;
                owner.Append(new(DateTimeOffset.Now, LogLevel.Information, category(),
                    $"[Received] [{client}] {message}", serverId, LiveOnly: !owner._settings.SaveMessageContents));
            }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level != LogLevel.None &&
            (owner.DebugMode || level >= owner._settings.MinimumLevel);
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(level)) return;
            var message = formatter(state, exception);
            if (exception != null) message += Environment.NewLine + exception;
            owner.Append(new(DateTimeOffset.Now, level, category(), message, serverId));
        }
    }

    private void Append(LogEntry entry)
    {
        lock (_history)
        {
            if (_history.Count == 1000) _history.Dequeue();
            _history.Enqueue(entry);
            if (!entry.LiveOnly && !_pending.Writer.TryWrite(entry)) Interlocked.Increment(ref _dropped);
            Interlocked.Increment(ref _revision);
        }
    }

    public LogEntry[] Snapshot(string? serverId = null, LogLevel? level = null, string search = "")
    {
        LogEntry[] entries;
        lock (_history) entries = _history.ToArray();
        return entries.Where(e => (serverId == null || e.ServerId == serverId) &&
            (level == null || e.Level == level) &&
            (search.Length == 0 || e.Text.Contains(search, StringComparison.OrdinalIgnoreCase))).ToArray();
    }

    public void ClearView(IEnumerable<LogEntry> visible)
    {
        var removed = new HashSet<LogEntry>(visible, ReferenceEqualityComparer.Instance);
        lock (_history)
        {
            int count = _history.Count;
            for (int i = 0; i < count; i++)
            {
                var entry = _history.Dequeue();
                if (!removed.Contains(entry)) _history.Enqueue(entry);
            }
            Interlocked.Increment(ref _revision);
        }
    }

    public void Export(string path, string summary, IEnumerable<LogEntry> visible)
    {
        File.WriteAllLines(path, new[] {
            $"MonsterCore {typeof(DiagnosticLog).Assembly.GetName().Version} | {DateTimeOffset.Now:O}",
            $"{RuntimeInformation.OSDescription} | {RuntimeInformation.FrameworkDescription}",
            $"{summary} Debug={DebugMode}",
            $"File logging: {(Status.Length == 0 ? "OK" : Status)}",
            "Recent events (may include IP addresses and local paths)"
        }.Concat(visible.Where(e => !e.LiveOnly).Select(e => e.Text)));
    }

    private async Task WriteFilesAsync()
    {
        (DateTime Day, string Folder, int Days)? lastCleanup = null;
        while (await _pending.Reader.WaitToReadAsync())
        {
            var batch = new List<LogEntry>();
            while (batch.Count < 256 && _pending.Reader.TryRead(out var entry)) batch.Add(entry);
            try
            {
                var settings = _settings;
                var folder = settings.LogFolder;
                Directory.CreateDirectory(folder);
                var today = DateTime.Today;
                var cleanup = (today, folder, settings.RetentionDays);
                if (lastCleanup != cleanup)
                {
                    // A locked old file must not discard today's pending entries.
                    _cleanupWarning = null;
                    try
                    {
                        foreach (var file in Directory.EnumerateFiles(folder, "MonsterCore-????-??-??.log"))
                        {
                            var date = Path.GetFileNameWithoutExtension(file)["MonsterCore-".Length..];
                            if (DateTime.TryParseExact(date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                                System.Globalization.DateTimeStyles.None, out var day) && day < today.AddDays(-settings.RetentionDays))
                            {
                                try { File.Delete(file); }
                                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                                {
                                    _cleanupWarning = $"Log cleanup incomplete: {ex.Message}";
                                }
                            }
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        _cleanupWarning = $"Log cleanup unavailable: {ex.Message}";
                    }
                    lastCleanup = cleanup;
                }
                foreach (var group in batch.GroupBy(e => e.Time.Date))
                {
                    var name = FormattableString.Invariant($"MonsterCore-{group.Key:yyyy-MM-dd}.log");
                    await File.AppendAllLinesAsync(Path.Combine(folder, name), group.Select(e => e.Text));
                }
                _error = null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Interlocked.Add(ref _dropped, batch.Count);
                _error = $"File logging failed: {ex.Message}";
            }
        }
    }

    public void Dispose()
    {
        _pending.Writer.TryComplete();
        _writer.GetAwaiter().GetResult();
    }
}
