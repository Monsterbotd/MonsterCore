namespace MonsterCore.Shared.Models;

public sealed class ClientConnectionInfo
{
    private long _bytesReceived;
    private long _bytesSent;

    public required Guid Id { get; init; }
    public required string RemoteEndPoint { get; init; }
    public required DateTimeOffset ConnectedAt { get; init; }

    public long BytesReceived => Interlocked.Read(ref _bytesReceived);
    public long BytesSent => Interlocked.Read(ref _bytesSent);

    public void AddBytesReceived(int count) => Interlocked.Add(ref _bytesReceived, count);
    public void AddBytesSent(int count) => Interlocked.Add(ref _bytesSent, count);
}
