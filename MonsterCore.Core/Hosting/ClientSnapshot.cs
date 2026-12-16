namespace MonsterCore.Core.Hosting;

public readonly record struct ClientKey(string ServerId, Guid ClientId);

public readonly record struct ClientSnapshot(ClientKey Key, string ServerName, int Port,
    string RemoteEndPoint, DateTimeOffset ConnectedAt, long BytesReceived, long BytesSent)
{
    internal bool Matches(string search) =>
        search.Length == 0 || ServerName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        RemoteEndPoint.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        Port.ToString().Contains(search, StringComparison.Ordinal) ||
        Key.ClientId.ToString("N").Contains(search, StringComparison.OrdinalIgnoreCase) ||
        Key.ClientId.ToString().Contains(search, StringComparison.OrdinalIgnoreCase);
}
