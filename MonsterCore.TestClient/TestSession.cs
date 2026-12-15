using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MonsterCore.TestClient;

// Session state and callbacks run on the caller's synchronization context.
internal sealed class TestSession : IDisposable
{
    private readonly Dictionary<int, TcpClient> _clients = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly CancellationToken _token;
    public int Count => _clients.Count;
    public long Received { get; private set; }
    public long Sent { get; private set; }
    public event Action<string>? Activity;

    public TestSession() => _token = _stop.Token;

    public async Task ConnectAsync(IPAddress address, int port, int count)
    {
        if (count is < 1 or > 10 || (count > 1 && !IPAddress.IsLoopback(address)))
            throw new ArgumentException("Choose 1 client for remote hosts or 1-10 for loopback.");
        await Task.WhenAll(Enumerable.Range(1, count).Select(id => ConnectOneAsync(id, address, port)));
    }

    private async Task ConnectOneAsync(int id, IPAddress address, int port)
    {
        var client = new TcpClient(address.AddressFamily);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await client.ConnectAsync(address, port, timeout.Token);
            _token.ThrowIfCancellationRequested();
            _clients.Add(id, client);
            Activity?.Invoke($"#{id} connected from {client.Client.LocalEndPoint}");
            _ = ReceiveAsync(id, client);
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            client.Dispose();
            if (!_token.IsCancellationRequested)
                Activity?.Invoke($"#{id} connection failed: {(ex is OperationCanceledException ? "Timed out" : ex.Message)}");
        }
    }

    private async Task ReceiveAsync(int id, TcpClient client)
    {
        var bytes = new byte[4096];
        var chars = new char[Encoding.UTF8.GetMaxCharCount(bytes.Length)];
        var decoder = Encoding.UTF8.GetDecoder();
        try
        {
            var stream = client.GetStream();
            while (!_token.IsCancellationRequested)
            {
                int n = await stream.ReadAsync(bytes, _token);
                if (n == 0) break;
                Received += n;
                var text = new string(chars, 0, decoder.GetChars(bytes, 0, n, chars, 0));
                Activity?.Invoke($"#{id} received {n} B | {text.TrimEnd()}");
                await Task.Yield();
            }
        }
        catch (Exception ex) when (IsConnectionError(ex))
        {
            if (!_token.IsCancellationRequested) Activity?.Invoke($"#{id} read failed: {ex.Message}");
        }
        finally { Remove(id); }
    }

    public async Task SendAsync(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text + "\n");
        foreach (var (id, client) in _clients.ToArray())
        {
            if (_token.IsCancellationRequested) return;
            try
            {
                await client.GetStream().WriteAsync(bytes, _token);
                Sent += bytes.Length;
                Activity?.Invoke($"#{id} sent {bytes.Length} B");
            }
            catch (Exception ex) when (IsConnectionError(ex))
            {
                if (!_token.IsCancellationRequested) Activity?.Invoke($"#{id} send failed: {ex.Message}");
                Remove(id);
            }
        }
    }

    private static bool IsConnectionError(Exception ex) =>
        ex is IOException or SocketException or OperationCanceledException or InvalidOperationException;

    private void Remove(int id)
    {
        if (!_clients.Remove(id, out var client)) return;
        client.Dispose();
        Activity?.Invoke($"#{id} disconnected");
    }

    public void Dispose()
    {
        if (_token.IsCancellationRequested) return;
        _stop.Cancel();
        foreach (var id in _clients.Keys.ToArray()) Remove(id);
        _stop.Dispose();
    }
}
