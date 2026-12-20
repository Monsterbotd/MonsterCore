using MonsterCore.Core.Hosting;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging;
using MonsterCore.Networking.Tcp;

if (args.Length > 0)
{
    if (args.Length != 2 || args[0] != "--soak" || !int.TryParse(args[1], out var minutes))
        throw new ArgumentException("Usage: --soak <minutes>");
    await StabilityRun.RunAsync(minutes);
    return;
}

var log = new TestLog();
var welcome = $"MONSTERCORE/{typeof(TcpServer).Assembly.GetName().Version!.ToString(3)}\n";
int welcomeBytes = Encoding.UTF8.GetByteCount(welcome);
await using var server = new TcpServer(log) { BindAddress = IPAddress.Loopback };
static void Check(bool ok, string name)
{
    if (!ok) throw new Exception($"FAILED: {name}");
    Console.WriteLine($"PASS  {name}");
}

await MessageChecks.RunAsync(Check);
AccessChecks.Run(Check);
await TlsChecks.RunAsync(new TestLog(), welcome, Check);
Check(StabilityRun.OccupiedBytes(6L << 30, 1L << 30) == 5L << 30, "64-bit managed memory calculation");
foreach (var (heap, fragmented) in new[] { (-1, 0), (100, -1), (100, 101) })
{
    try { StabilityRun.OccupiedBytes(heap, fragmented); throw new Exception("Invalid memory accepted"); }
    catch (InvalidDataException) { }
}
Check(true, "Impossible memory samples fail the test");
var retained = new byte[2 * 1024 * 1024];
for (int i = 0; i < 64; i++)
{
    var bytes = StabilityRun.SampleManagedBytes();
    if (bytes < retained.Length) throw new Exception($"Managed memory undercount: {bytes}");
}
GC.KeepAlive(retained);
Check(true, "64 full-GC samples include retained 2 MiB buffer");

static async Task WaitUntil(Func<bool> predicate)
{
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    while (!predicate()) await Task.Delay(10, deadline.Token);
}

var temp = Directory.CreateTempSubdirectory("MonsterCoreTests-");
try
{
    var path = Path.Combine(temp.FullName, "settings.json");
    var store = new SettingsStore(path);
    store.Load();
    Check(store.Current.Address == "127.0.0.1" && !store.Current.AutoStart, "First run defaults to offline and loopback");
    var profile = new ServerSettings
    {
        Name = "Local test", Description = "Integration tests", Address = "127.0.0.1",
        Port = 12345, MaxClients = 8, IdleSeconds = 44, AutoStart = true,
        DebugMode = true, MinimumLevel = LogLevel.Warning, RetentionDays = 8,
        LogFolder = temp.FullName, MinimizeToTray = true, StartMinimized = true, ConfirmExit = true
    };
    store.Save(profile);
    var file = Path.Combine(temp.FullName, "hosting.json");
    var lan = profile with { Hosting = HostingMode.Lan, Address = "192.168.2.14" };
    var tls = new MutualTls(new string('A', 64), new string('B', 64));
    var internet = lan with { Hosting = HostingMode.Public, Security = tls };
    Check(internet.EffectiveLimits == new ConnectionLimits() && internet with { IdleSeconds = 0 } is { EffectiveIdle: 300 }
        && lan.EffectiveLimits == null, "Public mode supplies required defaults and keeps LAN opt-in");
    HostingSnapshot View(ServerSettings? active, string external = "", bool available = true,
        string outgoing = "203.0.113.7", string? error = null, bool waiting = false) =>
        HostingSnapshot.Create(internet, active, available, outgoing, external, true, error, waiting);
    var live = View(internet with { Port = 42000 });
    Check(live.LocalEndpoint == "192.168.2.14:42000" && live.PublicEndpoint == "203.0.113.7:42000"
        && live.Notice.Contains("Restart") && live.Notice.Contains("unverified"), "Hosting uses live port and flags pending changes and unverified internet access");
    var revokedView = HostingSnapshot.Create(internet with { Identities = [new ClientIdentity(new string('B', 64), Revoked: true)] },
        internet, true, "203.0.113.7", "", false, null, false);
    Check(revokedView.PublicEndpoint == null && revokedView.Notice.Contains("No client"), "No public copy when all client certificates are revoked");
    Check(View(internet, "55555").PublicEndpoint == "203.0.113.7:55555" && internet.Port == 12345,
        "Public copy port leaves listener settings unchanged");
    Check(View(lan).PublicEndpoint == null && View(profile).PublicEndpoint == null &&
        View(profile with { Address = "0.0.0.0" }).LocalEndpoint == null, "LAN, Local and wildcard bindings do not advertise a public endpoint");
    foreach (var off in new[] { View(null), View(internet, available: false), View(internet, error: "Offline"),
        View(internet, waiting: true) })
        Check(off.PublicEndpoint == null && off.LocalEndpoint == null, "Unavailable listener disables copy: " + off.Access);
    foreach (var portText in new[] { "-1", "0", "65536", "1:2", "abc" })
        if (View(internet, portText).PublicEndpoint != null) throw new Exception("Invalid port offered for copying");
    Check(true, "Hosting rejects invalid external ports");
    foreach (var address in new[] { "127.0.0.1", "10.0.0.1", "100.64.0.1", "::1", "bad", "0.0.0.0", "1.2.3.4:22" })
        if (View(internet, outgoing: address).PublicEndpoint != null) throw new Exception("Invalid address offered for copying");
    Check(true, "Hosting rejects local and malformed lookup results");
    var protectedLan = lan with { Limits = new ConnectionLimits(12, 4, 512, 32, 15, 6) };
    Check(!protectedLan.HasSameNetwork(lan), "Changing protection needs a restart");
    var lanBinding = new BindingChoice(lan.Address, "Simulated Ethernet", 24);
    Check(HostingReadiness.Check(lan, [lanBinding], false).Issues.Count == 0,
        "Hosting setup accepts a simulated LAN adapter");
    Check(HostingReadiness.Check(lan, [], false).Issues.Single().Contains(lan.Address),
        "Hosting setup reports a missing LAN adapter");
    Check(HostingReadiness.Check(lan, [lanBinding with { Prefix = 0 }], false)
            .Issues.Single().Contains("valid network prefix"),
        "Hosting setup rejects an invalid LAN subnet prefix");
    Check(HostingReadiness.Check(lan, [lanBinding, lanBinding], false)
            .Issues.Single().Contains("unique LAN adapter"),
        "Hosting setup rejects an ambiguous LAN adapter");
    Check(HostingReadiness.Check(internet, [lanBinding], false).Issues.Count == 0,
        "Hosting setup accepts a simulated Public profile with an authorized client");
    var revokedPublic = internet with { Identities = [new ClientIdentity(new string('b', 64), Revoked: true)] };
    Check(HostingReadiness.Check(revokedPublic, [lanBinding], false).Issues.Single().Contains("No client certificates"),
        "Hosting setup reports when all saved Public client certificates are revoked");
    Check(HostingReadiness.Check(internet with { Security = tls with { LocalTest = true } }, [lanBinding], false)
            .Issues.Single().Contains("Windows trust"),
        "Hosting setup rejects local test TLS for a simulated Public profile");
    var pendingSetup = HostingReadiness.Check(internet, [], true);
    Check(pendingSetup.Issues.Count == 2 && pendingSetup.Issues.Any(issue => issue.Contains(internet.Address))
            && pendingSetup.Issues.Any(issue => issue.Contains("Restart")),
        "Hosting setup checks the saved Public adapter and surfaces a pending restart");
    using (var diagnostics = new DiagnosticLog(new SettingsStore(path, profile with { LogMessageContents = true })))
    {
        string report = Path.Combine(temp.FullName, "service-diagnostics.txt");
        var lanStore = new SettingsStore(file, lan);
        var lanServer = new ServerManager(server, "simulated-lan");
        var lanLog = diagnostics.CreateServiceLogger(lanStore, lanServer.Id);
        var simulatedLan = new TcpProfile(lanStore, lanServer, lanLog);
        var publicStore = new SettingsStore(file, revokedPublic);
        var publicServer = new ServerManager(server, "simulated-public");
        var publicLog = diagnostics.CreateServiceLogger(publicStore, publicServer.Id);
        var simulatedPublic = new TcpProfile(publicStore, publicServer, publicLog);
        lanLog.LogWarning("LAN adapter unavailable");
        diagnostics.ExportService(report, simulatedLan, []);
        var content = File.ReadAllText(report);
        Check(content.Contains("Mode: LAN") && content.Contains($"Saved address {lan.Address} is unavailable")
                && content.Contains("No active listener settings.") && content.Contains("LAN adapter unavailable"),
            "LAN diagnostic report includes saved settings, offline readiness and service warnings");

        for (int i = 0; i < 25; i++) publicLog.LogWarning("Public warning {Number:00}", i);
        publicLog.LogError("Public listener error");
        diagnostics.CreateLogger("Application").LogError("Unrelated application error");
        var messageLog = (IMessageLog)publicLog;
        messageLog.Write(messageLog.Capture!, "client", "private live-only message");
        diagnostics.ExportService(report, simulatedPublic, [lanBinding]);
        content = File.ReadAllText(report);
        Check(content.Contains("Mode: Public") && content.Contains("Mutual TLS (Windows trust)")
                && content.Contains("No client certificates are authorized") && !content.Contains(tls.ServerSha256),
            "Public diagnostic report shows trust and authorization findings without certificate fingerprints");
        Check(content.Contains("Public listener error") && content.Contains("Public warning 01")
                && content.IndexOf("Public listener error", StringComparison.Ordinal) < content.IndexOf("Public warning 24", StringComparison.Ordinal)
                && !content.Contains("Public warning 00") && !content.Contains("LAN adapter unavailable")
                && !content.Contains("Unrelated application error") && !content.Contains("private live-only message"),
            "Service diagnostic report includes only the latest 25 service warnings and errors");
    }
    foreach (var valid in new[] { protectedLan, lan, internet, profile with { Hosting = HostingMode.Local },
        profile with { Address = "0.0.0.0" } })
    {
        SettingsStore.Write(file, valid);
        Check(SettingsStore.Read(file) == valid, $"{valid.HostingLabel} profile keeps its network settings");
    }
    Check(!internet.HasSameNetwork(lan with { Security = tls }), "Mode-only edits need a listener restart");
    foreach (var bad in new[] { lan with { Address = "8.8.8.8" }, lan with { Address = "0.0.0.0" },
        lan with { Hosting = HostingMode.Local }, internet with { Security = null },
        internet with { Security = tls with { LocalTest = true } }, internet with { Address = "127.0.0.1" },
        internet with { Address = "0.0.0.0" }, lan with { Hosting = (HostingMode)88 } })
    {
        try { bad.Validate(); throw new Exception("Unsafe mode accepted"); }
        catch (InvalidDataException) { }
    }
    Check(true, "Mode validation rejects invalid bindings, plain public TCP and test trust");
    var loaded = new SettingsStore(path);
    loaded.Load();
    Check(loaded.Current == profile && loaded.Warning == null, "All settings persist across launches");
    var migrated = new SettingsStore(Path.Combine(temp.FullName, "new.json"));
    migrated.LoadWithMigration(path);
    Check(migrated.Current == profile && SettingsStore.Read(path) == profile, "Migration preserves custom profile and original file");
    migrated.Save(profile with { AutoStart = false });
    migrated.LoadWithMigration(path);
    Check(!migrated.Current.AutoStart, "Existing MonsterCore settings take priority");
    var export = Path.Combine(temp.FullName, "export.json");
    SettingsStore.Write(export, profile with { Name = "Exported" });
    Check(SettingsStore.Read(export).Name == "Exported" && SettingsStore.Read(path) == profile,
        "Export and import leave active settings unchanged");
    foreach (var invalid in new[] { profile with { Port = 0 }, profile with { Name = " " },
        profile with { MaxClients = 0 }, profile with { IdleSeconds = -1 }, profile with { Address = "localhost" },
        profile with { MinimumLevel = LogLevel.None }, profile with { LogFolder = "relative" },
        profile with { RetentionDays = 0 } })
    {
        try { loaded.Save(invalid); throw new Exception("Invalid setting accepted"); }
        catch (InvalidDataException) { }
    }
    Check(loaded.Current == profile && SettingsStore.Read(path) == profile, "Invalid changes preserve saved settings");
    File.WriteAllText(path, "{broken");
    loaded.Load();
    Check(loaded.Warning != null && loaded.Current == new ServerSettings() &&
        File.ReadAllText(Directory.GetFiles(temp.FullName, "*.invalid-*").Single()) == "{broken" &&
        SettingsStore.Read(path) == loaded.Current, "Corrupt file backed up and replaced with offline defaults");
    try
    {
        await new ServerManager(server).StartAsync(profile with { Address = "192.0.2.199" });
        throw new Exception("Unavailable binding was accepted");
    }
    catch (InvalidOperationException) { Check(!server.IsRunning, "Missing binding keeps listener offline"); }
}
finally { temp.Delete(recursive: true); }

foreach (var (port, limit, idle) in new[] { (0, 1, 0), (65536, 1, 0), (1, 0, 0), (1, 10001, 0), (1, 1, -1), (1, 1, 86401) })
{
    try { await server.StartAsync(port, limit, idle); throw new Exception("Accepted invalid settings"); }
    catch (ArgumentOutOfRangeException) { }
}
Check(!server.IsRunning, "Invalid settings leave listener offline");

using var reservation = new TcpListener(IPAddress.Loopback, 0);
reservation.Start();
int testPort = ((IPEndPoint)reservation.LocalEndpoint).Port;
try { await server.StartAsync(testPort); throw new Exception("Duplicate listener"); }
catch (InvalidOperationException ex)
{
    Check(!server.IsRunning && ex.Message.Contains(testPort.ToString()), "Port conflict identifies port");
}
reservation.Stop();

for (int i = 0; i < 5; i++)
{
    await server.StartAsync(testPort);
    await Task.WhenAll(server.StopAsync(), server.StopAsync()).WaitAsync(TimeSpan.FromSeconds(5));
}
Check(!server.IsRunning, "Repeated stop and same-port restart");

var pool = new ClientPool(log, 10, TimeSpan.Zero);
var clients = Enumerable.Range(0, 10).Select(_ => new TestStream()).ToArray();
foreach (var stream in clients) pool.Admit(stream, "local");
var rejected = new TestStream();
pool.Admit(rejected, "overflow");
await WaitUntil(() => pool.Statistics.Received == 570);
Check(pool.Statistics == new ServerStats(10, 10, 1, 570, 10 * welcomeBytes) && !rejected.CanWrite, "Limit, peak, rejection and byte totals");
Check(clients.All(c => Encoding.UTF8.GetString(c.ToArray()) == welcome), "Ten greetings");
var id = pool.Connections.First().Id;
Check(pool.Disconnect(id), "Administrator disconnect accepted");
await WaitUntil(() => log.Contains("(administrator)"));
Check(pool.Count == 9 && !pool.Disconnect(id), "Only selected client removed");

var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
using var release = new ManualResetEventSlim();
pool.Disconnected += _ =>
{
    if (entered.TrySetResult()) release.Wait(TimeSpan.FromSeconds(5));
};
var drain = Task.Run(pool.DrainAsync);
await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
Check(!drain.IsCompleted, "Shutdown waits for delayed disconnect callback");
release.Set();
await drain.WaitAsync(TimeSpan.FromSeconds(5));
Check(pool.Count == 0 && log.Count("(server shutdown)") == 9 && clients.All(c => !c.CanWrite),
    "Drain closes all remaining streams and records reasons");

var notifications = new ClientPool(log, 1, TimeSpan.Zero);
notifications.Disconnected += _ => throw new InvalidOperationException("Test subscriber failure");
notifications.Admit(new TestStream(), "notification");
await WaitUntil(() => notifications.Statistics.Received == 57);
await notifications.DrainAsync().WaitAsync(TimeSpan.FromSeconds(5));
Check(notifications.Count == 0 && log.Contains("Disconnect notification failed"), "Failed subscriber cannot interrupt shutdown");

var timed = new ClientPool(log, 1, TimeSpan.FromMilliseconds(120));
timed.Admit(new TestStream(), "idle");
await WaitUntil(() => log.Contains("(idle timeout)"));
Check(timed.Count == 0, "Idle timeout frees slot");
timed.Admit(new TestStream(true), "peer");
await WaitUntil(() => log.Contains("(peer closed)"));
await timed.DrainAsync();
Check(timed.Statistics.Total == 2, "Peer close and slot reuse");

await RecoveryChecks.RunAsync(Check);
await server.StartAsync(testPort, 10, 0);
using var client = new TcpClient();
try
{
    await client.ConnectAsync(IPAddress.Loopback, testPort).WaitAsync(TimeSpan.FromSeconds(3));
}
catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AccessDenied)
{
    Console.WriteLine("SKIP  Windows denied the loopback connection. Rerun outside the restricted environment.");
    await server.StopAsync();
    return;
}
var socket = client.GetStream();
var greeting = new byte[welcomeBytes];
await socket.ReadExactlyAsync(greeting).AsTask().WaitAsync(TimeSpan.FromSeconds(3));
Check(Encoding.UTF8.GetString(greeting) == welcome, "TCP greeting");
await using (var guarded = new TcpServer(new TestLog()))
{
    using var probe = new TcpListener(IPAddress.Loopback, 0);
    probe.Start();
    int port = ((IPEndPoint)probe.LocalEndpoint).Port;
    probe.Stop();
    var manager = new ServerManager(guarded);
    await manager.StartAsync(new ServerSettings { Port = port, Limits = new ConnectionLimits(MessageKiB: 1) });
    using var peer = new TcpClient();
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    await peer.ConnectAsync(IPAddress.Loopback, port, timeout.Token);
    await peer.GetStream().ReadExactlyAsync(new byte[welcomeBytes], timeout.Token);
    await peer.GetStream().WriteAsync(new byte[1024], timeout.Token);
    await WaitUntil(() => guarded.Statistics.Received == 1024);
    Check(guarded.ConnectionCount == 1, "Live listener permits a message at the byte limit");
    await peer.GetStream().WriteAsync(new byte[1], timeout.Token);
    await WaitUntil(() => guarded.ConnectionCount == 0);
    Check(guarded.Security.Throttled == 1 && guarded.BlockedCount == 1, "Oversized message closes a live session with content logging off");
    using var retry = new TcpClient();
    await retry.ConnectAsync(IPAddress.Loopback, port, timeout.Token);
    await WaitUntil(() => guarded.Statistics.Rejected == 1);
    Check(guarded.Statistics.Total == 1, "Temporary IP block rejects reconnects before greeting");
    await manager.StopAsync();
    Check(guarded.BlockedCount == 0, "Stopped services have no live blocks");
}
await socket.WriteAsync(new byte[57]);
await WaitUntil(() => server.Statistics.Received == 57);
int priorStops = log.Count("(server shutdown)");
var peers = Enumerable.Range(0, 9).Select(_ => new TcpClient()).ToArray();
try
{
    await Task.WhenAll(peers.Select(async peer =>
    {
        await peer.ConnectAsync(IPAddress.Loopback, testPort);
        await peer.GetStream().ReadExactlyAsync(new byte[welcomeBytes]);
    })).WaitAsync(TimeSpan.FromSeconds(5));
    await WaitUntil(() => server.Statistics.Sent == 10 * welcomeBytes);
    Check(server.ConnectionCount == 10, "Ten simultaneous TCP clients");
    long received = server.Statistics.Received;
    var packet = new byte[256];
    for (int i = 0; i < 60; i++)
    {
        await socket.WriteAsync(packet);
        received += packet.Length;
        await WaitUntil(() => server.Statistics.Received == received);
        if (StabilityRun.SampleManagedBytes() <= 0) throw new InvalidDataException("Empty live heap");
    }
    Check(server.ConnectionCount == 10, "60 managed memory samples during live TCP traffic");
    await server.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
}
finally
{
    foreach (var peer in peers) peer.Dispose();
}
Check(server.ConnectionCount == 0 && log.LastIsStop && server.Statistics.Sent == 10 * welcomeBytes && log.Count("(server shutdown)") == priorStops + 10, "TCP traffic and final shutdown order");
await server.StartAsync(testPort);
Check(server.Statistics == default, "Restart resets counters");
await server.StopAsync();

var tcp = new ServerManager(server);
var testType = new ServiceType("test", "Test service", (id, _) => new TestService(id));
var catalog = new ServiceCatalog([ServiceCatalog.Tcp, testType]);
var other = catalog.Create<TestService>("TEST", "independent", log);
Check(catalog.Types.Count == 2 && other.Id == "independent", "Service type and instance identity are independent");
try { _ = new ServiceCatalog([testType, testType with { Id = "TEST" }]); throw new Exception("Duplicate type accepted"); }
catch (ArgumentException) { Check(true, "Duplicate service types are rejected regardless of case"); }
try { catalog.Create<IManagedService>("unknown", "missing", log); throw new Exception("Unknown type accepted"); }
catch (NotSupportedException) { Check(true, "Unknown service types never fall back to TCP"); }
var services = new ServiceManager([tcp, other]);
var local = new ServerSettings { Address = "127.0.0.1", Port = testPort };
Check(services.Services.Count() == 2, "Two managed services registered");
try { _ = new ServiceManager([tcp, tcp]); throw new Exception("Duplicate ID accepted"); }
catch (ArgumentException) { Check(true, "Duplicate service IDs rejected"); }
try { await services.StartAsync(other.Id, local); throw new Exception("Unexpected TCP settings accepted"); }
catch (ArgumentException) { Check(!other.IsRunning, "Non-TCP service rejects TCP settings before startup"); }
await services.StartAsync(other.Id, new TestSettings("first"));
Check(other.IsRunning && other.Label == "first", "Service starts with its own non-network settings");
try { await services.RestartAsync(other.Id, new TestSettings("")); throw new Exception("Invalid label accepted"); }
catch (ArgumentException) { Check(other.IsRunning && other.Label == "first", "Invalid service settings preserve the active instance"); }
await services.RestartAsync(other.Id, new TestSettings("second"));
Check(other.IsRunning && other.Label == "second", "Default restart applies non-network settings");
await services.StartAsync(tcp.Id, local);
using (var connected = new TcpClient())
{
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
    await connected.ConnectAsync(IPAddress.Loopback, testPort, deadline.Token);
    var bytes = new byte[welcomeBytes];
    await connected.GetStream().ReadExactlyAsync(bytes, deadline.Token);
    Check(Encoding.UTF8.GetString(bytes) == welcome, "Managed TCP greeting");
    await WaitUntil(() => tcp.ConnectionCount == 1);
    var readiness = HostingReadiness.Check(local, ServerManager.GetBindings(), false);
    Check(readiness.Issues.Count == 0 && tcp.IsRunning && tcp.ActiveSettings == local && tcp.ConnectionCount == 1,
        "Hosting setup passes against the real loopback binding and preserves the connected client");
    try { await services.RestartAsync(tcp.Id, new TestSettings("wrong")); throw new Exception("Wrong settings accepted"); }
    catch (ArgumentException) { Check(tcp.IsRunning && tcp.ConnectionCount == 1, "Wrong service type preserves the live TCP connection"); }
    try { await services.RestartAsync(tcp.Id, local with { Port = 0 }); throw new Exception("Invalid restart accepted"); }
    catch (InvalidDataException) { Check(tcp.IsRunning && tcp.ConnectionCount == 1, "Invalid restart preserves connections"); }
    using (var occupied = new TcpListener(IPAddress.Loopback, 0))
    {
        occupied.Start();
        int busyPort = ((IPEndPoint)occupied.LocalEndpoint).Port;
        try
        {
            await services.RestartAsync(tcp.Id, local with { Port = busyPort }).WaitAsync(deadline.Token);
            throw new Exception("Occupied restart port accepted");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains(busyPort.ToString())) { }
        Check(tcp.IsRunning && tcp.ConnectionCount == 1 && tcp.ActiveSettings == local,
            "Occupied replacement port preserves original listener and client");
        await connected.GetStream().WriteAsync(new byte[7], deadline.Token);
        await WaitUntil(() => tcp.Statistics.Received == 7);
    }
    await services.RestartAsync(tcp.Id, local with { MaxClients = 8 }).WaitAsync(deadline.Token);
    Check(await connected.GetStream().ReadAsync(bytes, deadline.Token) == 0 && tcp.ConnectionCount == 0 &&
        tcp.ActiveSettings?.MaxClients == 8 && other.IsRunning, "Restart drains only the selected service and applies settings");
    using var reconnected = new TcpClient();
    await reconnected.ConnectAsync(IPAddress.Loopback, testPort, deadline.Token);
    await reconnected.GetStream().ReadExactlyAsync(bytes, deadline.Token);
    Check(Encoding.UTF8.GetString(bytes) == welcome, "Restarted service accepts new clients");
    using var replacement = new TcpListener(IPAddress.Loopback, 0);
    replacement.Start();
    int nextPort = ((IPEndPoint)replacement.LocalEndpoint).Port;
    replacement.Stop();
    await services.RestartAsync(tcp.Id, local with { Port = nextPort }).WaitAsync(deadline.Token);
    using var migrated = new TcpClient();
    await migrated.ConnectAsync(IPAddress.Loopback, nextPort, deadline.Token);
    await migrated.GetStream().ReadExactlyAsync(bytes, deadline.Token);
    Check(tcp.ActiveSettings?.Port == nextPort && Encoding.UTF8.GetString(bytes) == welcome &&
        await reconnected.GetStream().ReadAsync(bytes, deadline.Token) == 0, "Successful port change drains old clients and accepts on new port");
    await services.StopAllAsync().WaitAsync(deadline.Token);
    Check(!tcp.IsRunning && !other.IsRunning && tcp.ActiveSettings == null, "Shutdown stops all managed services");
}

var sandbox = Directory.CreateTempSubdirectory("MonsterCoreProfiles-");
var registry = new ServiceManager([]);
try
{
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));
    var primary = new SettingsStore(Path.Combine(sandbox.FullName, "settings.json"));
    primary.Save(local);
    var profiles = new TcpProfiles(primary, registry, (_, _) => log, catalog);
    var first = profiles.Primary;
    Check(profiles.Dashboard() is { Servers: 1, Running: 0, Capacity: 0, Clients: 0, FailedStarts: 0 },
        "Dashboard opens idle without counting offline capacity");
    await profiles.StartAsync(first, local);
    var draft = profiles.Draft();
    Check(!File.Exists(draft.FilePath) && !draft.Current.AutoStart && draft.Current.Address == "127.0.0.1",
        "New service drafts are local, stopped and unsaved");
    profiles.ValidateNew(draft.Current);
    Check(!File.Exists(draft.FilePath) && profiles.All.Count == 1 && registry.Services.Count() == 1,
        "Reviewing a service draft does not save or register it");
    foreach (var invalid in new[] { draft.Current with { Name = " " }, draft.Current with { Name = local.Name },
        draft.Current with { Port = testPort }, draft.Current with { MaxClients = 0 }, draft.Current with { IdleSeconds = -1 } })
    {
        try { profiles.ValidateNew(invalid); throw new Exception("Invalid service draft accepted"); }
        catch (InvalidDataException) { }
    }
    Check(!File.Exists(draft.FilePath) && profiles.All.Count == 1, "Wizard validation rejects invalid or conflicting drafts without writes");
    foreach (var invalid in new[] { draft.Current with { Name = local.Name.ToLowerInvariant() },
        draft.Current with { Address = "0.0.0.0", Port = testPort } })
    {
        try { profiles.Save(draft, invalid); throw new Exception("Conflicting profile saved"); }
        catch (InvalidDataException) { }
    }
    Check(profiles.All.Count == 1 && !File.Exists(draft.FilePath), "Duplicate names and overlapping bindings rejected");
    using var free = new TcpListener(IPAddress.Loopback, 0);
    free.Start();
    int secondPort = ((IPEndPoint)free.LocalEndpoint).Port;
    free.Stop();
    var second = profiles.Save(draft, draft.Current with { Port = secondPort, AutoStart = true, MaxClients = 1 });
    Check(!second.Server.IsRunning && second.Store.Current.AutoStart && registry.Services.Count() == 2,
        "Creating a service with automatic startup still leaves it stopped until launch");
    foreach (var path in new[] { primary.FilePath, draft.FilePath })
    {
        try { profiles.Export(path, local with { Name = "Overwrite" }); throw new Exception("Export overwrote a profile"); }
        catch (InvalidDataException) { }
    }
    Check(SettingsStore.Read(primary.FilePath) == primary.Current && SettingsStore.Read(draft.FilePath) == draft.Current,
        "Settings export preserves primary and additional profiles");
    await profiles.StartAsync(second, draft.Current);
    using var a = new TcpClient();
    using var b = new TcpClient();
    await a.ConnectAsync(IPAddress.Loopback, testPort, deadline.Token);
    await b.ConnectAsync(IPAddress.Loopback, secondPort, deadline.Token);
    var buffer = new byte[welcomeBytes];
    await a.GetStream().ReadExactlyAsync(buffer, deadline.Token);
    await b.GetStream().ReadExactlyAsync(buffer, deadline.Token);
    Check(first.Server.ConnectionCount == 1 && second.Server.ConnectionCount == 1, "Two live TCP profiles track separate clients");
    await b.GetStream().WriteAsync(new byte[31], deadline.Token);
    await WaitUntil(() => profiles.Dashboard().Totals.Received == 31 && profiles.Dashboard().Totals.Sent == 2 * welcomeBytes);
    var both = profiles.Dashboard();
    var allClients = profiles.Clients().ToArray();
    var firstRow = allClients.Single(c => c.Key.ServerId == first.Server.Id);
    var secondRow = allClients.Single(c => c.Key.ServerId == second.Server.Id);
    Check(allClients.Length == 2 && firstRow.Port == testPort && secondRow.Port == secondPort &&
        secondRow.BytesReceived == 31 && firstRow.BytesReceived == 0 && firstRow.BytesSent == welcomeBytes,
        "Aggregate client list includes both ports and independent traffic counters");
    Check(profiles.Clients(second.Server.Id, secondRow.Key.ClientId.ToString("N")[..8]).Single().Key == secondRow.Key &&
        profiles.Clients(first.Server.Id, secondRow.Key.ClientId.ToString()).Count() == 0 &&
        profiles.Clients(second.Server.Id, secondRow.RemoteEndPoint).Single().Key == secondRow.Key &&
        profiles.Clients(first.Server.Id, testPort.ToString()).Single().Key == firstRow.Key,
        "Client filters combine server identity, short ID, endpoint and port");
    Check(!profiles.Disconnect(new(first.Server.Id, secondRow.Key.ClientId)) && profiles.Clients().Count() == 2,
        "Mismatched client key cannot disconnect another listener");
    Check(both is { Servers: 2, Running: 2, Clients: 2, Capacity: 101, Totals.Accepted: 2 },
        "Dashboard combines live clients, capacity, greetings and traffic");
    using (var extra = new TcpClient())
    {
        await extra.ConnectAsync(IPAddress.Loopback, secondPort, deadline.Token);
        await WaitUntil(() => profiles.Dashboard().Totals.Rejected == 1);
        Check(profiles.Dashboard() is { Clients: 2, AtCapacity: 1, Totals.Accepted: 2 },
            "Dashboard flags a full listener even when other servers have spare capacity");
    }
    var meter = new TrafficMeter();
    Check(meter.Sample(both.Totals, 2) == (15.5, welcomeBytes), "Combined rates use actual elapsed time");
    try { profiles.Remove(second); throw new Exception("Removed running service"); }
    catch (InvalidOperationException) { Check(File.Exists(draft.FilePath), "Running profile cannot be removed"); }
    var primaryBeforeEdit = primary.Current;
    profiles.SaveService(second, draft.Current with { Name = "Second listener", MaxClients = 3, RetentionDays = 91 });
    Check(primary.Current == primaryBeforeEdit && draft.Current.RetentionDays != 91 &&
        SettingsStore.Read(draft.FilePath) == draft.Current, "Secondary TCP editor saves only its own service fields");
    var secondBeforePreferences = draft.Current;
    profiles.SavePreferences(draft.Current with { RetentionDays = 23, MinimizeToTray = true });
    Check(primary.Current == (primaryBeforeEdit with { RetentionDays = 23, MinimizeToTray = true }) &&
        SettingsStore.Read(primary.FilePath) == primary.Current && second.PendingNetwork &&
        draft.Current == secondBeforePreferences, "Preference imports preserve primary TCP settings and pending changes");
    var beforePrimaryEdit = primary.Current;
    profiles.SaveService(first, primary.Current with { Description = "Updated", RetentionDays = 32, MinimizeToTray = false });
    Check(primary.Current == (beforePrimaryEdit with { Description = "Updated" }) &&
        !first.PendingNetwork && first.Server.ConnectionCount == 1, "Primary service edits preserve preferences and live connections");
    Check(profiles.Clients(search: " SECOND LISTENER ").Single().Key == secondRow.Key,
        "Renaming a server preserves its client row identity");
    Check(second.PendingNetwork && second.Server.ActiveSettings?.MaxClients == 1, "Saved changes wait for restart");
    Check(profiles.Dashboard() is { PendingRestarts: 1, Capacity: 101 }, "Pending limits do not change live capacity");
    using (var diagnostics = new DiagnosticLog(primary))
    {
        string report = Path.Combine(sandbox.FullName, "loopback-diagnostics.txt");
        diagnostics.ExportService(report, second, ServerManager.GetBindings());
        var content = File.ReadAllText(report);
        var savedSection = content.IndexOf("Saved settings", StringComparison.Ordinal);
        Check(savedSection > 0 && content[..savedSection].Contains($"Endpoint: 127.0.0.1:{secondPort}")
                && content[..savedSection].Contains("Client limit: 1") && content[savedSection..].Contains("Client limit: 3")
                && content.Contains("Connected clients: 1") && content.Contains("Restart the service")
                && content.Contains("No recent warnings or errors.") && second.Server.ConnectionCount == 1,
            "Loopback diagnostic report shows live and pending saved settings while the client remains connected");
    }
    await profiles.RestartAsync(second).WaitAsync(deadline.Token);
    Check(await b.GetStream().ReadAsync(buffer, deadline.Token) == 0 && second.Server.ActiveSettings?.MaxClients == 3,
        "Only restarted listener disconnects its client");
    await a.GetStream().WriteAsync(new byte[17], deadline.Token);
    await WaitUntil(() => first.Server.Statistics.Received == 17);
    Check(second.Server.Statistics.Received == 0 && first.Server.ConnectionCount == 1, "Other listener stays connected with independent traffic totals");
    var afterRestart = profiles.Dashboard();
    Check(afterRestart is { PendingRestarts: 0, AtCapacity: 0, Clients: 1, Capacity: 103, Totals.Received: 48, Totals.Rejected: 1 } &&
        meter.Sample(afterRestart.Totals, 4) == (8.5, 0), "Restart preserves earlier bytes without spiking combined rates");
    await profiles.StopAsync(second);
    await a.GetStream().WriteAsync(new byte[2], deadline.Token);
    await WaitUntil(() => first.Server.Statistics.Received == 19);
    Check(first.Server.IsRunning && !second.Server.IsRunning, "Stopping one listener preserves the other");
    Check(profiles.Dashboard() is { Running: 1, Capacity: 100, Clients: 1, Totals.Received: 50 },
        "Stopped servers retain traffic but contribute no capacity");
    var restored = new TcpProfiles(primary, new ServiceManager([]), (_, _) => log, catalog);
    Check(restored.All.Count == 2 && restored.All[1].Server.Id == second.Server.Id &&
        restored.All[1].Store.Current == draft.Current, "Service identity, configuration and auto-start survive reload");
    var started = await profiles.RunAllAsync(ServerAction.Start);
    Check(started.Single().Profile == second && second.Server.IsRunning && first.Server.ConnectionCount == 1,
        "Start All starts only stopped servers and leaves existing clients connected");
    Check((await profiles.RunAllAsync(ServerAction.Start)).Count == 0, "Repeated Start All skips running servers");
    profiles.Save(draft, draft.Current with { MaxClients = 6 });
    var restarted = await profiles.RunAllAsync(ServerAction.Restart);
    Check(restarted.Count == 2 && restarted.All(r => r.Error == null) && !second.PendingNetwork &&
        second.Server.ActiveSettings?.MaxClients == 6 && await a.GetStream().ReadAsync(buffer, deadline.Token) == 0,
        "Restart All drains clients and applies pending settings");
    await profiles.StopAsync(first);
    Check((await profiles.RunAllAsync(ServerAction.Restart)).Single().Profile == second &&
        !first.Server.IsRunning && second.Server.IsRunning, "Restart All leaves stopped servers offline");
    await profiles.RunAllAsync(ServerAction.Stop);
    using (var conflict = new TcpListener(IPAddress.Loopback, testPort))
    {
        conflict.Start();
        var partial = await profiles.RunAllAsync(ServerAction.Start);
        Check(partial.Count == 2 && partial[0].Error is InvalidOperationException && partial[1].Error == null &&
            !first.Server.IsRunning && second.Server.IsRunning, "Port conflict does not block later starts");
        Check(profiles.Dashboard() is { FailedStarts: 1, Running: 1, Capacity: 6, Totals.Received: 50 },
            "Dashboard reports a failed bind without double-counting prior sessions");
    }
    await profiles.RunAllAsync(ServerAction.Start);
    Check(profiles.Dashboard() is { FailedStarts: 0, Running: 2 }, "Successful retry clears dashboard warning");
    using var peer = new TcpClient();
    await peer.ConnectAsync(IPAddress.Loopback, secondPort, deadline.Token);
    await peer.GetStream().ReadExactlyAsync(buffer, deadline.Token);
    using var survivor = new TcpClient();
    await survivor.ConnectAsync(IPAddress.Loopback, testPort, deadline.Token);
    await survivor.GetStream().ReadExactlyAsync(buffer, deadline.Token);
    var target = profiles.Clients(second.Server.Id).Single();
    Check(!profiles.Disconnect(secondRow.Key) && profiles.Clients().Count() == 2,
        "Stale client row cannot disconnect a replacement connection");
    Check(profiles.Disconnect(target.Key) && await peer.GetStream().ReadAsync(buffer, deadline.Token) == 0,
        "Aggregate client disconnect targets the selected server");
    await WaitUntil(() => profiles.Clients().Count() == 1);
    await survivor.GetStream().WriteAsync(new byte[5], deadline.Token);
    await WaitUntil(() => first.Server.Statistics.Received == 5);
    Check(profiles.Clients().Single().Key.ServerId == first.Server.Id && !profiles.Disconnect(target.Key),
        "Aggregate client disconnect leaves unrelated traffic flowing");
    var stopped = await profiles.RunAllAsync(ServerAction.Stop);
    Check(stopped.Count == 2 && stopped.All(r => r.Error == null && !r.Profile.Server.IsRunning) &&
        await survivor.GetStream().ReadAsync(buffer, deadline.Token) == 0 && !profiles.Clients().Any(),
        "Stop All drains all running servers");
    Check((await profiles.RunAllAsync(ServerAction.Stop)).Count == 0, "Repeated Stop All is safe");
    Check((await profiles.RunAllAsync(ServerAction.Start, autoStartOnly: true)).Single().Profile == second &&
        !first.Server.IsRunning && second.Server.IsRunning, "Startup still honors each auto-start preference");
    await profiles.RunAllAsync(ServerAction.Stop);

    primary.Save(primary.Current with { LogFolder = Path.Combine(sandbox.FullName, "Logs") });
    using (var diagnostics = new DiagnosticLog(primary))
    {
        var tcpLog = diagnostics.CreateServiceLogger(draft, second.Server.Id);
        tcpLog.LogInformation("before rename");
        profiles.Save(draft, draft.Current with { Name = "Renamed listener" });
        tcpLog.LogWarning("after rename");
        diagnostics.CreateServiceLogger(primary, first.Server.Id).LogWarning("other listener after rename");
        diagnostics.CreateLogger("Host").LogWarning("application after rename");
        var visible = diagnostics.Snapshot(second.Server.Id, LogLevel.Warning, "AFTER");
        Check(diagnostics.Snapshot(second.Server.Id).Length == 2 && visible.Length == 1 &&
            visible[0].Message == "after rename", "Server filter survives renaming and combines with severity and search");
        string report = Path.Combine(sandbox.FullName, "filtered.txt");
        diagnostics.Export(report, draft.Current.Name, visible);
        var content = File.ReadAllText(report);
        Check(content.Contains("after rename") && !content.Contains("before rename") &&
            !content.Contains("other listener") && !content.Contains("application after"),
            "Filtered export contains only visible entries");
        diagnostics.ClearView(visible);
        Check(diagnostics.Snapshot().Length == 3 && diagnostics.Snapshot(first.Server.Id).Length == 1 &&
            diagnostics.Snapshot(second.Server.Id).Single().Message == "before rename",
            "Clear preserves hidden and unrelated log entries");
    }
    Check(Directory.GetFiles(primary.Current.LogFolder, "*.log").Any(f => File.ReadAllText(f).Contains("after rename")),
        "Clearing the view preserves file logs");
    var beforeRemoval = profiles.Dashboard();
    profiles.Remove(second);
    try { profiles.SaveService(second, draft.Current); throw new Exception("Removed service saved"); }
    catch (InvalidOperationException) { Check(!File.Exists(draft.FilePath), "A stale editor cannot recreate a removed service"); }
    Check(profiles.Dashboard() is { Servers: 1, Running: 0, Clients: 0, Capacity: 0 } &&
        profiles.Dashboard().Totals == beforeRemoval.Totals && beforeRemoval.Totals.Accepted == 4,
        "Removing a profile preserves app-session totals");
    Check(!File.Exists(draft.FilePath) && registry.Services.Single() == first.Server && File.Exists(primary.FilePath),
        "Removing a stopped profile preserves the primary server");

    var invalidSession = await profiles.RunAllAsync(ServerAction.Start, _ => throw new InvalidDataException("Invalid session port"));
    Check(invalidSession.Single().Error is InvalidDataException && profiles.Dashboard().FailedStarts == 1,
        "Dashboard reports session input failures during Start All");
    await profiles.StartAsync(first, primary.Current with { MaxClients = 17 });
    profiles.Save(primary, primary.Current with { Description = "Description only" });
    Check(!first.PendingNetwork && first.Server.ActiveSettings?.MaxClients == 17,
        "Unrelated profile edits preserve temporary session limits");

    var replacementStore = profiles.Draft();
    var rotating = profiles.Save(replacementStore, replacementStore.Current with { Port = secondPort });
    await profiles.StartAsync(rotating, replacementStore.Current);
    await MultiServerCheck.RunAsync(profiles, first, rotating, welcome);
    Check(true, "100 managed restarts preserve the other listener, client identity and aggregate counters");
}
finally
{
    await registry.StopAllAsync();
    sandbox.Delete(recursive: true);
}


sealed record TestSettings(string Label);

sealed class TestService(string id) : IManagedService<TestSettings>
{
    public string Id => id;
    public string DisplayName => "Test service";
    public bool IsRunning { get; private set; }
    public string? Label { get; private set; }
    public void ValidateStart(TestSettings settings) => ArgumentException.ThrowIfNullOrWhiteSpace(settings.Label);
    public Task StartAsync(TestSettings settings)
    {
        ValidateStart(settings);
        Label = settings.Label;
        IsRunning = true;
        return Task.CompletedTask;
    }
    public Task StopAsync() { IsRunning = false; return Task.CompletedTask; }
}

sealed class TestStream(bool close = false) : MemoryStream
{
    private int _remaining = 3;
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_remaining-- > 0) return 19;
        if (close) return 0;
        await Task.Delay(Timeout.Infinite, cancellationToken);
        return 0;
    }
}

sealed class TestLog : ILogger<TcpServer>
{
    private readonly ConcurrentQueue<string> _lines = new();
    public bool LastIsStop => _lines.Last() == "TCP server stopped.";
    public bool Contains(string value) => _lines.Any(line => line.Contains(value));
    public int Count(string value) => _lines.Count(line => line.Contains(value));
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel level) => true;
    public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> formatter)
        => _lines.Enqueue(formatter(state, ex));
}
