using System.Text;
using Microsoft.Extensions.Logging;
using MonsterCore.Core.Hosting;
using MonsterCore.Networking.Tcp;

internal static class MessageChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        var folder = Directory.CreateTempSubdirectory("MonsterCore-Messages-");
        try
        {
            var store = new SettingsStore(Path.Combine(folder.FullName, "settings.json"),
                new ServerSettings { LogFolder = folder.FullName, DebugMode = true });
            var live = store.Current with { LogMessageContents = true };
            var save = live with { SaveMessageContents = true };
            var report = Path.Combine(folder.FullName, "export.txt");
            using (var log = new DiagnosticLog(store))
            {
                var logger = log.CreateServiceLogger(store, "tcp");
                var reader = new MessageReader((IMessageLog)logger, "abc12345");
                reader.Read("private\npartial"u8);
                check(log.Snapshot().Length == 0, "Debug alone never records messages");
                log.Configure(save with { DebugMode = false, MinimumLevel = LogLevel.Warning });
                reader.Read("tail\nsuppressed-content\npartial"u8);
                check(log.Snapshot().Length == 0, "Warning minimum excludes message contents from live history");
                log.Configure(live);
                reader.Read("tail\nlive-"u8);
                var bytes = Encoding.UTF8.GetBytes("\U0001F30D\r\nsecond\n");
                reader.Read(bytes.AsSpan(0, 2));
                reader.Read(bytes.AsSpan(2));
                var entries = log.Snapshot("tcp", LogLevel.Information);
                check(entries.Length == 2 && entries[0].Message == "[Received] [abc12345] live-\U0001F30D" &&
                    entries[1].Message.EndsWith("second") && entries.All(e => e.LiveOnly),
                    "Live capture handles split UTF-8, multiple lines and mid-message enable");
                reader.Read("safe\rtext\u001b\n"u8);
                reader.Read([0xff, 10]);
                reader.Read(Encoding.UTF8.GetBytes(new string('x', 3000) + "\nnext\n"));
                check(log.Snapshot(search: @"safe\u000Dtext\u001B").Length == 1 &&
                    log.Snapshot(search: "omitted").Length == 2 && log.Snapshot(search: "next").Length == 1,
                    "Unsafe, binary and oversized content cannot corrupt later lines");
                reader.Read("never-persist"u8);
                log.Configure(save);
                reader.Read("suffix\nsaved-line\n"u8);
                log.Export(report, "test", log.Snapshot());
                var output = File.ReadAllText(report);
                check(output.Contains("saved-line") && !output.Contains("second") && !output.Contains("suffix"),
                    "Exports exclude live-only entries and partial messages across mode changes");
                log.Configure(store.Current);
                check(log.Snapshot().All(e => !e.LiveOnly), "Switching off clears live-only history");
                log.Configure(live);
                var pool = new ClientPool(logger, 1, TimeSpan.Zero);
                var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                pool.Disconnected += _ => closed.TrySetResult();
                pool.Admit(new InputStream("test-client\nend-of-stream"u8.ToArray()), "in-memory");
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await pool.DrainAsync();
                check(log.Snapshot(search: "test-client").Any(e => e.LiveOnly) &&
                    log.Snapshot(search: "end-of-stream").Any(e => e.LiveOnly) &&
                    pool.Statistics.Received == 25, "Client pool captures lines and final text without changing byte counts");
            }
            var files = string.Join("", folder.GetFiles("*.log").Select(f => File.ReadAllText(f.FullName)));
            check(files.Contains("saved-line") && !files.Contains("suppressed-content") && !files.Contains("second") && !files.Contains("test-client")
                && !files.Contains("never-persist"), "Daily log persists only explicitly enabled messages");
            store.Save(save);
            check(SettingsStore.Read(store.FilePath) == save, "Message logging choices survive settings reload");
        }
        finally { folder.Delete(true); }
    }

    private sealed class InputStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken token = default)
            => ValueTask.CompletedTask;
    }
}
