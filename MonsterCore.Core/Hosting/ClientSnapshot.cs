namespace MonsterCore.Core.Hosting;

public readonly record struct ClientKey(string ServerId, Guid ClientId);

public readonly record struct ClientSnapshot(ClientKey Key, string ServerName, int Port,
    string RemoteEndPoint, DateTimeOffset ConnectedAt, long BytesReceived, long BytesSent,
    string Identity = "Unknown", string Transport = "Plain TCP", string? Fingerprint = null)
{
    internal bool Matches(string search) =>
        search.Length == 0 || Identity.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        Transport.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        Fingerprint?.Contains(search, StringComparison.OrdinalIgnoreCase) == true || ServerName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        RemoteEndPoint.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        Port.ToString().Contains(search, StringComparison.Ordinal) ||
        Key.ClientId.ToString("N").Contains(search, StringComparison.OrdinalIgnoreCase) ||
        Key.ClientId.ToString().Contains(search, StringComparison.OrdinalIgnoreCase);
}
