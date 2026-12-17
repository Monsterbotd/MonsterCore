using System.IO.Pipelines;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging;
using MonsterCore.Core.Hosting;
using MonsterCore.Shared;
using MonsterCore.Networking.Tcp;

internal static class TlsChecks
{
    internal static async Task RunAsync(ILogger log, string greeting, Action<bool, string> check)
    {
        using var server = Certificate(true);
        using var client = Certificate(false);
        using var second = Certificate(false);
        var policy = new MutualTls(server.GetCertHashString(HashAlgorithmName.SHA256),
            second.GetCertHashString(HashAlgorithmName.SHA256) + "\n" + client.GetCertHashString(HashAlgorithmName.SHA256));
        try { (policy with { ClientSha256 = policy.ClientSha256 + "\n" + policy.Clients()[0] }).Validate(); throw new Exception("Duplicate pin"); }
        catch (InvalidDataException) { check(true, "Duplicate client pins rejected"); }
        try { new ServerSettings { Address = "192.168.1.2", Security = policy with { LocalTest = true } }.Validate(); throw new Exception("Local trust on LAN"); }
        catch (InvalidDataException) { check(true, "Local test trust restricted to loopback"); }
        try { (policy with { FailureLimit = 0 }).Validate(); throw new Exception("Zero limit"); }
        catch (InvalidDataException) { check(true, "Invalid TLS failure limit rejected"); }
        var settings = new ServerSettings { Security = policy, Access = new("127.0.0.1", "") };
        settings.Validate();
        check(!settings.HasSameNetwork(new()), "Changing TLS policy requires restart");
        try { (policy with { ClientSha256 = "" }).Validate(); throw new Exception("Empty pin"); }
        catch (InvalidDataException) { check(true, "Incomplete TLS settings rejected"); }

        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        try
        {
            SettingsStore.Write(path, settings);
            check(SettingsStore.Read(path) == settings, "TLS fingerprints survive profile reload");
            SettingsStore.Write(path, new ServerSettings());
            check(!File.ReadAllText(path).Contains("Security") && SettingsStore.Read(path).Security == null,
                "Plain TCP profiles keep the legacy format");
        }
        finally { File.Delete(path); }

        await using var listener = new TcpServer(log);
        try
        {
            await listener.StartAsync(System.Net.IPAddress.Loopback, 42000, 1, 0, security: policy);
            throw new Exception("Missing certificate accepted");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("certificate"))
        {
            check(!listener.IsRunning, "Missing server certificate prevents listener startup");
        }

        await IdentityChecks(log, greeting, check, policy, server, client, second);
        var options = policy.CreateOptions(server);
        var slow = new ClientPool(log, 4, TimeSpan.Zero, options,
            limits: new ConnectionLimits(ClientsPerIp: 1, HandshakeSeconds: 1));
        slow.Admit(new Duplex(new Pipe(), new Pipe()), "waiting", System.Net.IPAddress.Loopback);
        using var extra = new MemoryStream();
        slow.Admit(extra, "second", System.Net.IPAddress.Loopback);
        check(!extra.CanWrite && slow.Statistics.Rejected == 1, "Pending TLS consumes a per-IP slot");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (slow.Statistics.Rejected < 2) await Task.Delay(10, timeout.Token);
        slow.Admit(new Duplex(new Pipe(), new Pipe()), "retry", System.Net.IPAddress.Loopback);
        check(slow.Statistics.Rejected == 2, "Configured TLS timeout frees the pending IP slot");
        await slow.DrainAsync().WaitAsync(timeout.Token);
        var restricted = new ClientPool(log, 1, TimeSpan.Zero, options, failureLimit: 1);
        var source = System.Net.IPAddress.Loopback;
        restricted.Admit(new MemoryStream("plain TCP"u8.ToArray()), "local", source);
        using var rejected = new MemoryStream();
        using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (restricted.Statistics.Rejected == 0) await Task.Delay(10, wait.Token);
        restricted.Admit(rejected, "local", source);
        await restricted.DrainAsync().WaitAsync(wait.Token);
        check(!rejected.CanWrite && restricted.Statistics.Rejected == 2 && log is TestLog events &&
            events.Contains("TLS failure limit"), "Failure limit rejects before the next TLS handshake and logs the decision");
        // Trust only our throwaway certificate for this test, without changing Windows trust.
        options.CertificateChainPolicy = Trust(client, false);
        var pool = new ClientPool(log, 1, TimeSpan.Zero, options);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = deadline.Token;
        var a = new Pipe();
        var b = new Pipe();
        pool.Admit(new Duplex(a, b), "test");
        check(pool.Count == 0 && pool.Statistics.Total == 0, "Handshake does not count as admission");
        pool.Admit(new MemoryStream(), "over limit");
        check(pool.Statistics.Rejected == 1, "Pending TLS handshake reserves capacity");
        using var stream = new SslStream(new Duplex(b, a));
        await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = "localhost", ClientCertificates = new() { client },
            CertificateChainPolicy = Trust(server, true), CertificateRevocationCheckMode = X509RevocationMode.Online, AllowTlsResume = false
        }, token);
        var bytes = new byte[greeting.Length];
        await stream.ReadExactlyAsync(bytes, token);
        check(stream.IsMutuallyAuthenticated && System.Text.Encoding.UTF8.GetString(bytes) == greeting &&
            pool.Count == 1, "Trusted pinned client receives encrypted greeting");
        await pool.DrainAsync().WaitAsync(token);
        check(log is TestLog history && history.Contains("[Security] Authenticated") &&
            !history.Contains(policy.Clients()[1]), "Security events abbreviate client fingerprints");
        var validate = options.RemoteCertificateValidationCallback!;
        check(validate(stream, second, null, SslPolicyErrors.None) && validate(stream, client, null, SslPolicyErrors.None),
            "Two distinct trusted client pins authorized");
        check(!validate(stream, server, null, SslPolicyErrors.None)
            && !validate(stream, client, null, SslPolicyErrors.RemoteCertificateChainErrors)
            && !validate(stream, null, null, SslPolicyErrors.RemoteCertificateNotAvailable),
            "Wrong, untrusted and missing client certificates denied");
        pool.Admit(new MemoryStream("plain TCP"u8.ToArray()), "plain");
        while (pool.Statistics.Rejected < 2) await Task.Delay(10, token);
        check(pool.Statistics.Total == 1 && pool.Statistics.Sent == greeting.Length, "No plaintext fallback");
        pool.Admit(new Duplex(new Pipe(), new Pipe()), "pending");
        await pool.DrainAsync().WaitAsync(token);
        check(pool.Count == 0 && pool.Statistics.Rejected == 2, "Shutdown cancels pending TLS");
    }

    private static async Task IdentityChecks(ILogger log, string greeting, Action<bool, string> check,
        MutualTls policy, X509Certificate2 server, X509Certificate2 client, X509Certificate2 second)
    {
        var folder = Directory.CreateTempSubdirectory("MonsterCoreIdentity-");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = deadline.Token;
        var store = new SettingsStore(Path.Combine(folder.FullName, "settings.json"));
        store.Save(new ServerSettings { Security = policy, LogFolder = folder.FullName, LogMessageContents = true });
        var diagnostics = new DiagnosticLog(store);
        await using var listener = new TcpServer(diagnostics.CreateServiceLogger(store, "tcp"));
        var catalog = new ServiceCatalog([ServiceCatalog.Tcp with
        {
            Create = (id, _) => new ServerManager(listener, id)
        }]);
        var profiles = new TcpProfiles(store, new ServiceManager([]), (_, _) => log, catalog);
        var profile = profiles.Primary;
        var options = policy.CreateOptions(server, listener.Security);
        options.CertificateChainPolicy = Trust(client, false);
        options.CertificateChainPolicy.CustomTrustStore.Add(second);
        var pool = listener.BeginRun(8, 0, options, null, 5);
        var pin = client.GetCertHashString(HashAlgorithmName.SHA256);

        async Task<SslStream> Connect(X509Certificate2 cert)
        {
            var a = new Pipe();
            var b = new Pipe();
            pool.Admit(new Duplex(a, b), "in-memory", System.Net.IPAddress.Loopback);
            var stream = new SslStream(new Duplex(b, a));
            try
            {
                await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = "localhost", ClientCertificates = new() { cert },
                    CertificateChainPolicy = Trust(server, true), AllowTlsResume = false
                }, token);
                await stream.ReadExactlyAsync(new byte[greeting.Length], token);
                return stream;
            }
            catch { stream.Dispose(); throw; }
        }

        try
        {
            using var one = await Connect(client);
            using var two = await Connect(client);
            using var other = await Connect(second);
            await one.WriteAsync("secure-message\n"u8.ToArray(), token);
            while (!diagnostics.Snapshot("tcp", LogLevel.Information, "secure-message").Any(e => e.LiveOnly))
                await Task.Delay(10, token);
            check(pool.Statistics.Received == "secure-message\n"u8.Length, "Encrypted message reaches live-only logging");
            profile.FlushConnections();
            var saved = SettingsStore.Read(store.FilePath);
            check(saved.Identities!.All(i => i.LastConnected != null && i.Expires != null),
                "Last authenticated connection and certificate expiry survive reload");
            var stale = new SettingsStore(store.FilePath);
            stale.Load();
            var oldProfiles = new TcpProfiles(stale, new ServiceManager([]), (_, _) => log, new ServiceCatalog([ServiceCatalog.Tcp]));
            profile.ChangeIdentity(pin, name: "Home PC");
            check(profiles.Clients(search: "home pc").Count(c => c.Fingerprint == pin && c.Transport.StartsWith("TLS")) == 2,
                "Renaming immediately updates both sessions and search");
            profile.ChangeIdentity(pin, revoked: true);
            try { oldProfiles.Primary.ChangeIdentity(pin, name: "Old name"); throw new Exception("Stale profile saved"); }
            catch (IOException) { }
            check(SettingsStore.Read(store.FilePath).Identities!.Any(i => i.Name == "Home PC" && i.Revoked),
                "Stale profile cannot overwrite a newer identity or revocation");
            while (pool.Count > 1) await Task.Delay(10, token);
            check(pool.Connections.Single().Fingerprint != pin && pool.Statistics.Total == 3,
                "Revocation disconnects only matching sessions");
            try
            {
                using var unexpected = await Connect(client);
                throw new Exception("Revoked client admitted");
            }
            catch (Exception ex) when (ex is IOException or System.Security.Authentication.AuthenticationException) { }
            while (listener.Security.Failed == 0) await Task.Delay(10, token);
            check(pool.Count == 1 && pool.Statistics.Total == 3, "Revoked client cannot receive another greeting");
            profiles.SaveService(profile, saved with { Description = "Edited" });
            var reload = new SettingsStore(store.FilePath);
            reload.Load();
            var restored = new TcpProfiles(reload, new ServiceManager([]), (_, _) => log, new ServiceCatalog([ServiceCatalog.Tcp]));
            check(restored.Primary.Identity(pin) is { Name: "Home PC", Revoked: true } &&
                restored.Primary.Server.Security.Revoked(pin), "Revocation survives unrelated edits and service reload");
            profile.ChangeIdentity(pin, revoked: false);
            using var again = await Connect(client);
            check(pool.Count == 2 && !restored.Primary.Server.Security.Revoked(policy.Clients()[0]) &&
                restored.Primary.Server.Security.Revoked(pin), "Restoring access is isolated to the selected service");
        }
        finally
        {
            try
            {
                await pool.DrainAsync().WaitAsync(token);
                diagnostics.Dispose();
                check(!folder.GetFiles("*.log").Any(f => File.ReadAllText(f.FullName).Contains("secure-message")),
                    "Live-only TLS message stayed out of daily files");
            }
            finally { folder.Delete(true); }
        }
    }

    private static X509ChainPolicy Trust(X509Certificate2 cert, bool server) =>
        PersonalCertificate.LocalTrust([cert.GetCertHashString(HashAlgorithmName.SHA256)], server, _ => new X509Certificate2(cert));

    private static X509Certificate2 Certificate(bool server)
    {
        using var cert = PersonalCertificate.GenerateLocal(server, Guid.NewGuid().ToString("N")[..8]);
        return X509CertificateLoader.LoadPkcs12(cert.Export(X509ContentType.Pfx), null);
    }

    private sealed class Duplex(Pipe incoming, Pipe outgoing) : Stream
    {
        private readonly Stream _read = incoming.Reader.AsStream();
        private readonly Stream _write = outgoing.Writer.AsStream();
        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => _write.Flush();
        public override int Read(byte[] b, int offset, int count) => _read.Read(b, offset, count);
        public override void Write(byte[] b, int offset, int count) => _write.Write(b, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> b, CancellationToken ct = default) => _read.ReadAsync(b, ct);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> b, CancellationToken ct = default) => _write.WriteAsync(b, ct);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) { _read.Dispose(); _write.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
