namespace MonsterCore.Shared.Models;

public sealed class ClientConnectionInfo
{
    private long _bytesReceived;
    private long _bytesSent;

    public required Guid Id { get; init; }
    public required string RemoteEndPoint { get; init; }
    public required DateTimeOffset ConnectedAt { get; init; }

    public string? Fingerprint { get; private set; }
    public string Transport { get; private set; } = "Plain TCP";
    public DateTimeOffset? CertificateExpiry { get; private set; }

    public void SetAuthenticated(string fingerprint, string transport, DateTimeOffset expiry)
    {
        Fingerprint = fingerprint;
        Transport = transport;
        CertificateExpiry = expiry;
    }

    public long BytesReceived => Interlocked.Read(ref _bytesReceived);
    public long BytesSent => Interlocked.Read(ref _bytesSent);

    public void AddBytesReceived(int count) => Interlocked.Add(ref _bytesReceived, count);
    public void AddBytesSent(int count) => Interlocked.Add(ref _bytesSent, count);
}
