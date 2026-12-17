using System.Net;

namespace MonsterCore.Networking.Tcp;

public sealed record ConnectionLimits(int AttemptsPerMinute = 30, int ClientsPerIp = 5,
    int ReceiveKiBPerSecond = 1024, int MessageKiB = 64, int BlockSeconds = 60, int HandshakeSeconds = 10)
{
    public void Validate()
    {
        if (AttemptsPerMinute is < 1 or > 240) throw new InvalidDataException("Enter 1 to 240 attempts per IP per minute.");
        if (ClientsPerIp is < 1 or > 10000) throw new InvalidDataException("Enter 1 to 10,000 clients per IP.");
        if (ReceiveKiBPerSecond is < 1 or > 1048576) throw new InvalidDataException("Enter 1 to 1,048,576 KiB/s per IP.");
        if (MessageKiB is < 1 or > 1048576) throw new InvalidDataException("Enter 1 to 1,048,576 KiB per message.");
        if (BlockSeconds is < 1 or > 3600) throw new InvalidDataException("Enter 1 to 3,600 seconds for temporary blocks.");
        if (HandshakeSeconds is < 1 or > 60) throw new InvalidDataException("Enter 1 to 60 seconds for TLS handshakes.");
    }
}

// One instance per listener run. ClientPool serializes all mutations under its admission lock.
internal sealed class SourceLimits(ConnectionLimits limits, TimeProvider clock)
{
    internal const string Blocked = "temporarily blocked";
    internal const string Full = "IP tracking capacity reached";
    private const int Capacity = 4096;
    private readonly Dictionary<IPAddress, Source> _sources = new();
    private readonly TimeSpan _duration = TimeSpan.FromSeconds(limits.BlockSeconds);
    private readonly double _rate = limits.ReceiveKiBPerSecond * 1024d;
    private long? _lastSweep;

    private sealed class Source(long now, double rate)
    {
        public readonly Queue<long> Attempts = new();
        public int Clients;
        public long? Block;
        public long LastRefill = now;
        public double Available = rate;
    }

    private void Expire(Source source, long now)
    {
        if (source.Block is long start && clock.GetElapsedTime(start, now) >= _duration)
            source.Block = null;
        while (source.Attempts.TryPeek(out long first) && clock.GetElapsedTime(first, now) >= TimeSpan.FromMinutes(1))
            source.Attempts.Dequeue();
    }

    public string? Reserve(IPAddress? ip, bool atCapacity)
    {
        if (ip == null) return "unknown source IP";
        long now = clock.GetTimestamp();
        if (!_sources.TryGetValue(ip, out var source))
        {
            if (atCapacity) return "client limit reached";
            if (_sources.Count >= Capacity)
            {
                if (_lastSweep is long last && clock.GetElapsedTime(last, now) < TimeSpan.FromSeconds(1)) return Full;
                _lastSweep = now;
                foreach (var pair in _sources)
                {
                    var item = pair.Value;
                    if (item.Clients != 0) continue;
                    Expire(item, now);
                    if (item.Block == null && item.Attempts.Count == 0 &&
                        clock.GetElapsedTime(item.LastRefill, now) >= TimeSpan.FromSeconds(1))
                        _sources.Remove(pair.Key);
                }
                if (_sources.Count >= Capacity) return Full;
            }
            _sources.Add(ip, source = new(now, _rate));
        }
        Expire(source, now);
        if (source.Block != null) return Blocked;
        if (source.Attempts.Count >= limits.AttemptsPerMinute)
        {
            source.Block = now;
            return "connection rate exceeded";
        }
        source.Attempts.Enqueue(now);
        if (source.Clients >= limits.ClientsPerIp) return "simultaneous client limit per IP";
        if (atCapacity) return "client limit reached";
        source.Clients++;
        return null;
    }

    public int BlockedCount
    {
        get
        {
            long now = clock.GetTimestamp();
            return _sources.Values.Count(s => s.Block is long start && clock.GetElapsedTime(start, now) < _duration);
        }
    }

    public void Release(IPAddress ip) => _sources[ip].Clients--;

    // One second of burst capacity shared by all sessions from the same IP.
    public string? Receive(IPAddress ip, int bytes, bool oversized)
    {
        var source = _sources[ip];
        long now = clock.GetTimestamp();
        Expire(source, now);
        if (source.Block != null) return Blocked;
        source.Available = Math.Min(_rate, source.Available + clock.GetElapsedTime(source.LastRefill, now).TotalSeconds * _rate);
        source.LastRefill = now;
        if (oversized || source.Available < bytes)
        {
            source.Block = now;
            return oversized ? "message size exceeded" : "receive rate exceeded";
        }
        source.Available -= bytes;
        return null;
    }
}

// Count bytes across arbitrary read boundaries without retaining any payload.
internal sealed class MessageLimit(int maximum)
{
    private int _length;
    public bool Exceeded(ReadOnlySpan<byte> data)
    {
        while (!data.IsEmpty)
        {
            int end = data.IndexOf((byte)'\n');
            int count = end < 0 ? data.Length : end;
            if (count > maximum - _length) return true;
            if (end < 0) { _length += count; break; }
            _length = 0;
            data = data[(end + 1)..];
        }
        return false;
    }
}
