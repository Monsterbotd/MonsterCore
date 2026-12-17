using System.Net;
using System.Net.Security;
using System.Text;
using Microsoft.Extensions.Logging;
using MonsterCore.Shared.Models;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("MonsterCore.Tests")]

namespace MonsterCore.Networking.Tcp;

public readonly record struct ServerStats(long Total, int Peak, long Rejected, long Received, long Sent);

// One pool per listener run. Only the accept loop admits clients, and it exits before drain.
internal sealed class ClientPool(ILogger logger, int limit, TimeSpan idle, SslServerAuthenticationOptions? tls = null,
    AddressRules? rules = null, int failureLimit = 0, ListenerSecurity? security = null, ConnectionLimits? limits = null)
{
    private readonly SourceLimits? _sources = limits == null ? null : new(limits, TimeProvider.System);
    private readonly ListenerSecurity _security = security ?? new();
    private readonly AdmissionRules _access = new(rules, failureLimit, TimeProvider.System);
    private static readonly byte[] Greeting = Encoding.UTF8.GetBytes($"MONSTERCORE/{typeof(ClientPool).Assembly.GetName().Version!.ToString(3)}\n");
    private readonly Dictionary<Guid, Session> _active = new();
    private readonly HashSet<Session> _pending = new();
    private readonly HashSet<Task> _handlers = new();
    private readonly object _gate = new();
    private long _total, _rejected, _received, _sent;
    private int _peak;

    internal event Action<ClientConnectionInfo>? Connected;
    internal event Action<ClientConnectionInfo>? Disconnected;
    internal int BlockedCount { get { lock (_gate) return _sources?.BlockedCount ?? 0; } }
    internal int Count { get { lock (_gate) return _active.Count; } }
    internal ClientConnectionInfo[] Connections
    {
        get { lock (_gate) return _active.Values.Select(c => c.Info).OrderBy(c => c.ConnectedAt).ToArray(); }
    }
    internal ServerStats Statistics
    {
        get
        {
            lock (_gate) return new(_total, _peak, _rejected, Interlocked.Read(ref _received), Interlocked.Read(ref _sent));
        }
    }

    internal void Admit(Stream stream, string remote, IPAddress? address = null)
    {
        var info = new ClientConnectionInfo { Id = Guid.NewGuid(), RemoteEndPoint = remote, ConnectedAt = DateTimeOffset.Now };
        Session session;
        lock (_gate)
        {
            if (_access.Denial(address) is string denial)
            {
                _rejected++;
                stream.Dispose();
                _security.Deny(denial.StartsWith("TLS ", StringComparison.Ordinal));
                logger.LogWarning("[Security] Denied {Remote}: {Reason}", remote, denial);
                return;
            }
            bool full = _active.Count + _pending.Count >= limit;
            if (_sources?.Reserve(address, full) is string refusal)
            {
                _rejected++;
                stream.Dispose();
                _security.Deny(true);
                if (refusal != SourceLimits.Blocked)
                    logger.LogWarning("[Security] Denied {Remote}: {Reason}", remote, refusal);
                return;
            }
            if (full)
            {
                _rejected++;
                stream.Dispose();
                logger.LogWarning("Rejected {Remote}: client limit {Limit} reached", remote, limit);
                return;
            }
            session = new Session(info);
            if (tls == null) Activate(session);
            else _pending.Add(session);
        }

        var task = Task.Run(() => HandleAsync(session, stream, address));
        lock (_gate) _handlers.Add(task);
        _ = task.ContinueWith(done =>
        {
            if (done.IsFaulted) logger.LogError(done.Exception, "Client cleanup failed");
            lock (_gate) _handlers.Remove(done);
        }, TaskScheduler.Default);
    }

    // Called under _gate only after admission requirements are satisfied.
    private void Activate(Session session)
    {
        _active.Add(session.Info.Id, session);
        _total++;
        _peak = Math.Max(_peak, _active.Count);
    }

    internal void DisconnectRevoked()
    {
        lock (_gate)
        {
            foreach (var session in _active.Values.ToArray())
                if (session.Info.Fingerprint is string pin && _security.Revoked(pin))
                    session.Cancel("certificate revoked");
        }
    }

    internal bool Disconnect(Guid id)
    {
        lock (_gate)
        {
            if (!_active.TryGetValue(id, out var session)) return false;
            session.Cancel("administrator");
            return true;
        }
    }

    internal async Task DrainAsync()
    {
        Task[] pending;
        lock (_gate)
        {
            foreach (var session in _active.Values.Concat(_pending).ToArray()) session.Cancel("server shutdown");
            pending = _handlers.ToArray();
        }
        await Task.WhenAll(pending).ConfigureAwait(false);
    }

    private async Task HandleAsync(Session session, Stream stream, IPAddress? address)
    {
        var info = session.Info;
        string id = info.Id.ToString("N")[..8];
        string reason = "peer closed";
        var token = session.Stop.Token;
        if (tls != null)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(limits?.HandshakeSeconds ?? 10));
                var encrypted = new SslStream(stream);
                stream = encrypted;
                await encrypted.AuthenticateAsServerAsync(tls, timeout.Token).ConfigureAwait(false);
                var cert = encrypted.RemoteCertificate as System.Security.Cryptography.X509Certificates.X509Certificate2
                    ?? throw new System.Security.Authentication.AuthenticationException("Missing client certificate.");
                var pin = cert.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256);
                var protocol = encrypted.SslProtocol switch
                {
                    System.Security.Authentication.SslProtocols.Tls13 => "TLS 1.3",
                    System.Security.Authentication.SslProtocols.Tls12 => "TLS 1.2",
                    _ => encrypted.SslProtocol.ToString()
                };
                info.SetAuthenticated(pin, protocol, cert.NotAfter);
                lock (_gate)
                {
                    timeout.Token.ThrowIfCancellationRequested();
                    // Recheck after the handshake in case the operator revoked access mid-flight.
                    if (_security.Revoked(pin))
                        throw new System.Security.Authentication.AuthenticationException("Certificate revoked.");
                    _pending.Remove(session);
                    Activate(session);
                }
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    _pending.Remove(session);
                    _sources?.Release(address!);
                    if (!token.IsCancellationRequested)
                    {
                        _rejected++;
                        _security.Fail();
                        if (address != null) _access.Failed(address);
                    }
                }
                session.Stop.Dispose();
                stream.Dispose();
                if (!token.IsCancellationRequested)
                    logger.LogWarning("[Security] TLS admission failed for {Remote} ({Error})", info.RemoteEndPoint, ex.GetType().Name);
                return;
            }
        }
        try
        {
            token.ThrowIfCancellationRequested();
            if (info.Fingerprint is string fingerprint)
                logger.LogInformation("[Security] Authenticated {Remote} via {Protocol}, client {Fingerprint}",
                    info.RemoteEndPoint, info.Transport, fingerprint[..12]);
            logger.LogInformation("Client {Id} connected from {Remote}", id, info.RemoteEndPoint);
            Connected?.Invoke(info);
            await stream.WriteAsync(Greeting, token).ConfigureAwait(false);
            info.AddBytesSent(Greeting.Length);
            Interlocked.Add(ref _sent, Greeting.Length);
            logger.LogDebug("Sent {Bytes} B to {Id}", Greeting.Length, id);
            var messages = logger is IMessageLog sink ? new MessageReader(sink, id) : null;
            var messageLimit = limits == null ? null : new MessageLimit(limits.MessageKiB * 1024);
            var buffer = new byte[16384];
            while (true)
            {
                if (idle > TimeSpan.Zero) session.Stop.CancelAfter(idle);
                token.ThrowIfCancellationRequested();
                int read = await stream.ReadAsync(buffer, token).ConfigureAwait(false);
                if (read == 0) { messages?.Complete(); break; }
                info.AddBytesReceived(read);
                Interlocked.Add(ref _received, read);
                if (_sources != null)
                {
                    bool oversized = messageLimit!.Exceeded(buffer.AsSpan(0, read));
                    string? violation;
                    lock (_gate) violation = _sources.Receive(address!, read, oversized);
                    if (violation != null)
                    {
                        reason = violation;
                        _security.Deny(true);
                        logger.LogWarning("[Security] Disconnected {Remote}: {Reason}", info.RemoteEndPoint, reason);
                        break;
                    }
                }
                messages?.Read(buffer.AsSpan(0, read));
                logger.LogTrace("Received {Bytes} B from {Id}", read, id);
            }
        }
        catch (Exception) when (token.IsCancellationRequested) { reason = "idle timeout"; }
        catch (IOException ex)
        {
            reason = "connection lost";
            logger.LogDebug(ex, "Connection lost for {Id}", id);
        }
        catch (Exception ex)
        {
            reason = "handler error";
            logger.LogError(ex, "Error handling {Id}", id);
        }
        finally
        {
            lock (_gate)
            {
                _active.Remove(info.Id);
                _sources?.Release(address!);
                reason = session.Reason ?? reason;
            }
            session.Stop.Dispose();
            stream.Dispose();
            logger.LogInformation("Client {Id} disconnected ({Reason}). Received {Rx} B, sent {Tx} B",
                id, reason, info.BytesReceived, info.BytesSent);
            try { Disconnected?.Invoke(info); }
            catch (Exception ex) { logger.LogError(ex, "Disconnect notification failed for {Id}", id); }
        }
    }

    private sealed class Session(ClientConnectionInfo info)
    {
        internal ClientConnectionInfo Info { get; } = info;
        internal CancellationTokenSource Stop { get; } = new();
        internal string? Reason { get; private set; }
        internal void Cancel(string reason)
        {
            if (Stop.IsCancellationRequested) return;
            Reason = reason;
            Stop.Cancel();
        }
    }
}
