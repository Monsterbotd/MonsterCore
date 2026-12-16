using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using MonsterCore.Shared.Models;

namespace MonsterCore.Networking.Tcp;

public sealed class TcpServer(ILogger<TcpServer> logger) : IAsyncDisposable
{
    public IPAddress BindAddress { get; internal init; } = IPAddress.Any;
    private readonly SemaphoreSlim _lifetime = new(1, 1);
    private TcpListener? _listener;
    private CancellationTokenSource? _stop;
    private Task? _acceptLoop;
    private ClientPool? _pool;

    public bool IsRunning => _listener != null;
    public int Port { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public int ConnectionCount => _pool?.Count ?? 0;
    public ServerStats Statistics => _pool?.Statistics ?? default;
    public IReadOnlyCollection<ClientConnectionInfo> Connections => _pool?.Connections ?? [];

    public event EventHandler<ClientConnectionInfo>? ClientConnected;
    public event EventHandler<ClientConnectionInfo>? ClientDisconnected;

    public Task StartAsync(int port, CancellationToken cancellationToken = default) =>
        StartAsync(port, 100, 0, cancellationToken);

    public Task StartAsync(int port, int limit, int idleSeconds, CancellationToken cancellationToken = default) =>
        StartAsync(BindAddress, port, limit, idleSeconds, cancellationToken);

    public async Task StartAsync(IPAddress address, int port, int limit, int idleSeconds, CancellationToken cancellationToken = default)
    {
        if (port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        if (limit is < 1 or > 10000) throw new ArgumentOutOfRangeException(nameof(limit));
        if (idleSeconds is < 0 or > 86400) throw new ArgumentOutOfRangeException(nameof(idleSeconds));

        await _lifetime.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsRunning) throw new InvalidOperationException("Server already running.");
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

            _pool = new ClientPool(logger, limit, TimeSpan.FromSeconds(idleSeconds));
            _pool.Connected += info => ClientConnected?.Invoke(this, info);
            _pool.Disconnected += info => ClientDisconnected?.Invoke(this, info);
            _listener = listener;
            _stop = new();
            Port = port;
            StartedAt = DateTimeOffset.Now;
            logger.LogInformation("TCP server started on {Address}:{Port}. Limit {Limit}, idle timeout {Seconds}s (0 = off)", address, port, limit, idleSeconds);
            _acceptLoop = AcceptLoopAsync(listener, _pool, _stop.Token);
        }
        finally { _lifetime.Release(); }
    }

    public async Task StopAsync()
    {
        await _lifetime.WaitAsync().ConfigureAwait(false);
        try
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
                    _stop.Dispose();
                    _stop = null;
                    _listener = null;
                    _acceptLoop = null;
                    StartedAt = null;
                }
            }
            logger.LogInformation("TCP server stopped.");
        }
        finally { _lifetime.Release(); }
    }

    public bool DisconnectClient(Guid clientId) => _pool?.Disconnect(clientId) == true;

    private async Task AcceptLoopAsync(TcpListener listener, ClientPool pool, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient? client = null;
            try
            {
                client = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var remote = client.Client.RemoteEndPoint?.ToString() ?? "Unknown";
                // The NetworkStream returned by TcpClient owns the socket.
                pool.Admit(client.GetStream(), remote);
                client = null;
            }
            catch (Exception) when (token.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error accepting TCP client");
                try { await Task.Delay(250, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
            finally { client?.Dispose(); }
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);
}
