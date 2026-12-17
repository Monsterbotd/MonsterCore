using System.Security.Cryptography.X509Certificates;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using MonsterCore.Shared.Models;

namespace MonsterCore.Networking.Tcp;

// Peaks from separate listeners cannot be added because they need not coincide.
public readonly record struct TrafficTotals(long Accepted, long Rejected, long Received, long Sent)
{
    public static TrafficTotals operator +(TrafficTotals a, TrafficTotals b) =>
        new(a.Accepted + b.Accepted, a.Rejected + b.Rejected, a.Received + b.Received, a.Sent + b.Sent);

    internal static TrafficTotals From(ServerStats stats) =>
        new(stats.Total, stats.Rejected, stats.Received, stats.Sent);
}

public sealed class TcpServer(ILogger logger) : IAsyncDisposable
{
    public IPAddress BindAddress { get; internal init; } = IPAddress.Any;
    private readonly SemaphoreSlim _lifetime = new(1, 1);
    private X509Certificate2? _certificate;
    private TcpListener? _listener;
    private CancellationTokenSource? _stop;
    private Task<Exception?>? _acceptLoop;
    internal Func<TcpListener, CancellationToken, ValueTask<TcpClient>> AcceptClient { get; init; } =
        static (listener, token) => listener.AcceptTcpClientAsync(token);
    public Exception? ListenerFailure => _acceptLoop is { IsCompletedSuccessfully: true } loop ? loop.Result : null;
    private ClientPool? _pool;
    public ListenerSecurity Security { get; } = new();

    public void SetRevoked(IEnumerable<string> fingerprints)
    {
        Security.SetRevoked(fingerprints);
        ClientPool? pool;
        lock (_totalsLock) pool = _pool;
        pool?.DisconnectRevoked();
    }
    private readonly object _totalsLock = new();
    private TrafficTotals _previousRuns;

    public TrafficTotals LifetimeTotals
    {
        get { lock (_totalsLock) return _previousRuns + TrafficTotals.From(Statistics); }
    }

    public bool IsRunning => _listener != null;
    public int Port { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public int BlockedCount => IsRunning ? _pool?.BlockedCount ?? 0 : 0;
    public int ConnectionCount => _pool?.Count ?? 0;
    public ServerStats Statistics => _pool?.Statistics ?? default;
    public IReadOnlyCollection<ClientConnectionInfo> Connections => _pool?.Connections ?? [];

    public event EventHandler<ClientConnectionInfo>? ClientConnected;
    public event EventHandler<ClientConnectionInfo>? ClientDisconnected;

    public Task StartAsync(int port, CancellationToken cancellationToken = default) =>
        StartAsync(port, 100, 0, cancellationToken);

    public Task StartAsync(int port, int limit, int idleSeconds, CancellationToken cancellationToken = default) =>
        StartAsync(BindAddress, port, limit, idleSeconds, cancellationToken);

    public Task StartAsync(IPAddress address, int port, int limit, int idleSeconds, CancellationToken cancellationToken = default, MutualTls? security = null, AddressRules? rules = null, ConnectionLimits? limits = null) =>
        StartCoreAsync(address, port, limit, idleSeconds, false, cancellationToken, security, rules, limits);

    public Task RestartAsync(IPAddress address, int port, int limit, int idleSeconds, MutualTls? security = null, AddressRules? rules = null, ConnectionLimits? limits = null) =>
        StartCoreAsync(address, port, limit, idleSeconds, true, default, security, rules, limits);

    private async Task StartCoreAsync(IPAddress address, int port, int limit, int idleSeconds, bool restart, CancellationToken cancellationToken, MutualTls? security, AddressRules? rules, ConnectionLimits? limits)
    {
        if (port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        if (limit is < 1 or > 10000) throw new ArgumentOutOfRangeException(nameof(limit));
        if (idleSeconds is < 0 or > 86400) throw new ArgumentOutOfRangeException(nameof(idleSeconds));

        limits?.Validate();
        rules?.Validate();
        if (security?.LocalTest == true && !address.Equals(IPAddress.Loopback))
            throw new InvalidDataException("Local test certificates require 127.0.0.1.");
        X509Certificate2? certificate = null;
        await _lifetime.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (restart != IsRunning)
                throw new InvalidOperationException(restart ? "Server is stopped." : "Server already running.");
            certificate = security?.OpenServerCertificate();
            var tls = certificate == null ? null : security!.CreateOptions(certificate, Security);
            // A different port can be held before draining the old clients. Keep that
            // exact listener, avoiding a race between a port check and a second bind.
            bool samePort = restart && port == Port;
            if (samePort) await StopCoreAsync().ConfigureAwait(false);
            var listener = new TcpListener(address, port);
            try { listener.Start(); }
            catch (SocketException ex)
            {
                listener.Dispose();
                string message = ex.SocketErrorCode switch
                {
                    SocketError.AddressAlreadyInUse => $"Port {port} is in use. Stop the other listener or choose another port.",
                    SocketError.AddressNotAvailable => $"Address {address} is unavailable. Choose another address in Settings.",
                    SocketError.AccessDenied => $"Windows denied access to port {port}. It may be reserved or in use. Try another port.",
                    _ => $"Cannot listen on port {port}. {ex.Message}"
                };
                throw new InvalidOperationException(message, ex);
            }

            if (restart && !samePort)
            {
                try { await StopCoreAsync().ConfigureAwait(false); }
                catch { listener.Dispose(); throw; }
            }

            var pool = BeginRun(limit, idleSeconds, tls, rules, security?.FailureLimit ?? 0, limits);
            _certificate = certificate;
            certificate = null;
            _listener = listener;
            _stop = new();
            Port = port;
            StartedAt = DateTimeOffset.Now;
            logger.LogInformation("TCP server started on {Address}:{Port}. Limit {Limit}, idle timeout {Seconds}s (0 = off)", address, port, limit, idleSeconds);
            logger.LogInformation("[Security] Transport: {Mode}. IP rules: {Rules}",
                security == null ? "Plain TCP" : security.LocalTest ? "Local test TLS" : "Mutual TLS",
                rules == null ? "off" : "on");
            _acceptLoop = AcceptLoopAsync(listener, pool, _stop.Token);
        }
        finally { certificate?.Dispose(); _lifetime.Release(); }
    }

    internal ClientPool BeginRun(int limit, int idleSeconds, System.Net.Security.SslServerAuthenticationOptions? tls,
        AddressRules? rules, int failureLimit, ConnectionLimits? limits = null)
    {
        // The previous pool is fully drained. Roll it forward only on successful bind.
        lock (_totalsLock)
        {
            _previousRuns += TrafficTotals.From(Statistics);
            _pool = new ClientPool(logger, limit, TimeSpan.FromSeconds(idleSeconds), tls, rules, failureLimit, Security, limits);
        }
        _pool.Connected += info => ClientConnected?.Invoke(this, info);
        _pool.Disconnected += info => ClientDisconnected?.Invoke(this, info);
        return _pool;
    }

    public async Task StopAsync()
    {
        await _lifetime.WaitAsync().ConfigureAwait(false);
        try { await StopCoreAsync().ConfigureAwait(false); }
        finally { _lifetime.Release(); }
    }

    private async Task StopCoreAsync()
    {
        if (_listener == null) return;
        logger.LogInformation("Stopping TCP server with {Count} active clients", ConnectionCount);
        _stop!.Cancel();
        _listener.Stop();
        try { await _acceptLoop!.ConfigureAwait(false); }
        finally
        {
            try { await _pool!.DrainAsync().ConfigureAwait(false); }
            finally
            {
                _certificate?.Dispose();
                _certificate = null;
                _stop.Dispose();
                _stop = null;
                _listener = null;
                _acceptLoop = null;
                StartedAt = null;
            }
        }
        logger.LogInformation("TCP server stopped.");
    }

    public bool DisconnectClient(Guid clientId) => _pool?.Disconnect(clientId) == true;

    private async Task<Exception?> AcceptLoopAsync(TcpListener listener, ClientPool pool, CancellationToken token)
    {
        int failures = 0;
        while (!token.IsCancellationRequested)
        {
            TcpClient? client = null;
            try
            {
                client = await AcceptClient(listener, token).ConfigureAwait(false);
                failures = 0;
                token.ThrowIfCancellationRequested();
                var endpoint = client.Client.RemoteEndPoint as IPEndPoint;
                // The NetworkStream returned by TcpClient owns the socket.
                pool.Admit(client.GetStream(), endpoint?.ToString() ?? "Unknown", endpoint?.Address);
                client = null;
            }
            catch (Exception) when (token.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                // A peer dropping during setup is not a listener failure.
                if (client == null && ex is not SocketException { SocketErrorCode: SocketError.ConnectionReset or SocketError.ConnectionAborted }
                    && ++failures >= 3)
                {
                    logger.LogError(ex, "TCP listener failed repeatedly on port {Port}", Port);
                    return ex;
                }
                logger.LogError(ex, "Error accepting TCP client");
                try { await Task.Delay(250, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
            finally { client?.Dispose(); }
        }
        return null;
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);
}
