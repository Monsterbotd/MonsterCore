using System.Text;
using Microsoft.Extensions.Logging;
using MonsterCore.Shared.Models;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("MonsterCore.Tests")]

namespace MonsterCore.Networking.Tcp;

public readonly record struct ServerStats(long Total, int Peak, long Rejected, long Received, long Sent);

// One pool per listener run. Only the accept loop admits clients, and it exits before drain.
internal sealed class ClientPool(ILogger logger, int limit, TimeSpan idle)
{
    private static readonly byte[] Greeting = Encoding.UTF8.GetBytes($"MONSTERCORE/{typeof(ClientPool).Assembly.GetName().Version!.ToString(3)}\n");
    private readonly Dictionary<Guid, Session> _active = new();
    private readonly HashSet<Task> _handlers = new();
    private readonly object _gate = new();
    private long _total, _rejected, _received, _sent;
    private int _peak;

    internal event Action<ClientConnectionInfo>? Connected;
    internal event Action<ClientConnectionInfo>? Disconnected;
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

    internal void Admit(Stream stream, string remote)
    {
        var info = new ClientConnectionInfo { Id = Guid.NewGuid(), RemoteEndPoint = remote, ConnectedAt = DateTimeOffset.Now };
        Session session;
        lock (_gate)
        {
            if (_active.Count >= limit)
            {
                _rejected++;
                stream.Dispose();
                logger.LogWarning("Rejected {Remote}: client limit {Limit} reached", remote, limit);
                return;
            }
            session = new Session(info);
            _active.Add(info.Id, session);
            _total++;
            _peak = Math.Max(_peak, _active.Count);
        }

        var task = Task.Run(() => HandleAsync(session, stream));
        lock (_gate) _handlers.Add(task);
        _ = task.ContinueWith(done =>
        {
            if (done.IsFaulted) logger.LogError(done.Exception, "Client cleanup failed");
            lock (_gate) _handlers.Remove(done);
        }, TaskScheduler.Default);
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
            foreach (var session in _active.Values.ToArray()) session.Cancel("server shutdown");
            pending = _handlers.ToArray();
        }
        await Task.WhenAll(pending).ConfigureAwait(false);
    }

    private async Task HandleAsync(Session session, Stream stream)
    {
        var info = session.Info;
        string id = info.Id.ToString("N")[..8];
        string reason = "peer closed";
        var token = session.Stop.Token;
        try
        {
            logger.LogInformation("Client {Id} connected from {Remote}", id, info.RemoteEndPoint);
            Connected?.Invoke(info);
            await stream.WriteAsync(Greeting, token).ConfigureAwait(false);
            info.AddBytesSent(Greeting.Length);
            Interlocked.Add(ref _sent, Greeting.Length);
            logger.LogDebug("Sent {Bytes} B to {Id}", Greeting.Length, id);
            var buffer = new byte[16384];
            while (true)
            {
                if (idle > TimeSpan.Zero) session.Stop.CancelAfter(idle);
                token.ThrowIfCancellationRequested();
                int read = await stream.ReadAsync(buffer, token).ConfigureAwait(false);
                if (read == 0) break;
                info.AddBytesReceived(read);
                Interlocked.Add(ref _received, read);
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
