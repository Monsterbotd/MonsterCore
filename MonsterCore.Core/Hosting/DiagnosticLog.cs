using System.IO;
using MonsterCore.Networking.Tcp;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace MonsterCore.Core.Hosting;

public sealed record LogEntry(DateTimeOffset Time, LogLevel Level, string Category, string Message, string? ServerId, bool LiveOnly = false)
{
    public string Text => $"{Time:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level}] [{Category}] {Message}";
    private int FirstLineEnd => Message.AsSpan().IndexOfAny('\r', '\n');
    public string Summary => FirstLineEnd is int end and >= 0 ? Message[..end] : Message;
    public string? Details => FirstLineEnd is int end and >= 0 ? Message[end..].TrimStart('\r', '\n') : null;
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
        File.WriteAllLines(path, ReportHeader().Concat(new[] {
            $"{summary} Debug={DebugMode}",
            $"File logging: {(Status.Length == 0 ? "OK" : Status)}",
            "Recent events (may include IP addresses and local paths)"
        }).Concat(ExportableEvents(visible)));
    }

    public void ExportService(string path, TcpProfile profile, IReadOnlyList<BindingChoice> bindings)
    {
        var server = profile.Server;
        var saved = profile.Store.Current;
        var active = server.IsRunning ? server.ActiveSettings : null;
        var failure = server.ListenerFailure?.Message ?? profile.StartError;
        var readiness = HostingReadiness.Check(saved, bindings, profile.PendingNetwork);
        var recent = ExportableEvents(Snapshot(server.Id)
            .Where(entry => entry.Level is LogLevel.Warning or LogLevel.Error or LogLevel.Critical)
            .Reverse()).Take(25).ToArray();

        var lines = new List<string>(ReportHeader())
        {
            $"Service diagnostics | {saved.Name}",
            $"Listener: {(active != null ? "Running" : profile.Recovery.Waiting ? "Waiting for retry" : "Stopped")}",
            $"Connected clients: {server.ConnectionCount}",
            $"Pending network changes: {(profile.PendingNetwork ? "Yes" : "No")}"
        };
        if (failure != null) lines.Add($"Listener error: {failure}");
        lines.AddRange(["", "Live settings"]);
        if (active != null) lines.AddRange(DescribeNetworkSettings(active));
        else lines.Add("No active listener settings.");
        lines.AddRange(["", "Saved settings"]);
        lines.AddRange(DescribeNetworkSettings(saved));
        lines.Add($"Start automatically: {(saved.AutoStart ? "Yes" : "No")}");
        lines.Add(saved.Recovery is { } recovery
            ? $"Recovery: {recovery.Attempts} attempts, {recovery.DelaySeconds} s between attempts"
            : "Recovery: Off");
        lines.AddRange(["", "Saved setup checks"]);
        if (readiness.Issues.Count == 0) lines.Add("Saved setup checks passed.");
        else lines.AddRange(readiness.Issues);
        lines.Add("Verify reachability with a client on the intended network.");
        lines.AddRange(["", "Recent service warnings and errors (up to 25 from this session, newest first)"]);
        if (recent.Length == 0) lines.Add("No recent warnings or errors.");
        else lines.AddRange(recent);
        File.WriteAllLines(path, lines);
    }

    private static string[] ReportHeader() =>
    [
        $"MonsterCore {typeof(DiagnosticLog).Assembly.GetName().Version} | {DateTimeOffset.Now:O}",
        $"{RuntimeInformation.OSDescription} | {RuntimeInformation.FrameworkDescription}"
    ];

    private static IEnumerable<string> ExportableEvents(IEnumerable<LogEntry> entries) =>
        entries.Where(entry => !entry.LiveOnly).Select(entry => entry.Text);

    private static IEnumerable<string> DescribeNetworkSettings(ServerSettings settings)
    {
        yield return $"Mode: {settings.HostingLabel}";
        yield return $"Endpoint: {settings.Address}:{settings.Port}";
        yield return $"Client limit: {settings.MaxClients}";
        yield return settings.EffectiveIdle == 0 ? "Idle timeout: Off" : $"Idle timeout: {settings.EffectiveIdle} s";
        yield return settings.Security is { } tls
            ? $"Transport: Mutual TLS ({(tls.LocalTest ? "local test" : "Windows trust")}), {tls.Clients().Length} configured client certificates, failure limit {tls.FailureLimit}, handshake timeout {settings.EffectiveLimits?.HandshakeSeconds ?? 10} s"
            : "Transport: Plain TCP";
        yield return $"IP allowlist: {(settings.Access is { Allow.Length: > 0 } allow ? allow.Allow : "Empty")}";
        yield return $"IP blocklist: {(settings.Access is { Block.Length: > 0 } block ? block.Block : "Empty")}";
        yield return settings.EffectiveLimits is { } limits
            ? $"Connection protection: {limits.ClientsPerIp} clients per IP, {limits.AttemptsPerMinute} attempts/min per IP, {limits.ReceiveKiBPerSecond} KiB/s per IP, {limits.MessageKiB} KiB per message, block for {limits.BlockSeconds} s"
            : "Connection protection: Off";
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
