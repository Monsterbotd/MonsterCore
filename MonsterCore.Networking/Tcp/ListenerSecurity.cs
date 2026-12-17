namespace MonsterCore.Networking.Tcp;

// Shared by the successive pools of a single service, including recovery starts.
public sealed class ListenerSecurity
{
    private long _denied, _failed, _throttled;
    private volatile HashSet<string> _revoked = new(StringComparer.OrdinalIgnoreCase);
    public long Denied => Interlocked.Read(ref _denied);
    public long Failed => Interlocked.Read(ref _failed);
    public long Throttled => Interlocked.Read(ref _throttled);

    internal void Deny(bool throttled)
    {
        if (throttled) Interlocked.Increment(ref _throttled);
        else Interlocked.Increment(ref _denied);
    }

    internal void Fail() => Interlocked.Increment(ref _failed);
    internal bool Revoked(string fingerprint) => _revoked.Contains(fingerprint);
    internal void SetRevoked(IEnumerable<string> fingerprints) =>
        _revoked = fingerprints.ToHashSet(StringComparer.OrdinalIgnoreCase);
}
