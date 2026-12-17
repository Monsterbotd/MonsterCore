using System.Net;
using System.Net.Sockets;

namespace MonsterCore.Networking.Tcp;

public sealed record AddressRules(string Allow, string Block)
{
    // Derived from the live adapter on every start. Never trust a profile-supplied subnet.
    [System.Text.Json.Serialization.JsonIgnore]
    internal IPNetwork? LanSubnet { get; private init; }

    private static readonly IPNetwork[] PrivateRanges =
        [IPNetwork.Parse("10.0.0.0/8"), IPNetwork.Parse("172.16.0.0/12"), IPNetwork.Parse("192.168.0.0/16")];

    public static bool IsPrivate(string address) =>
        IPAddress.TryParse(address, out var ip) && PrivateRanges.Any(range => range.Contains(ip));

    public AddressRules ForLan(string address, int prefix)
    {
        if (!IsPrivate(address) || prefix is < 1 or > 32)
            throw new InvalidDataException("Select a private IPv4 adapter with a valid network prefix.");
        var ip = IPAddress.Parse(address);
        var range = PrivateRanges.Single(r => r.Contains(ip));
        prefix = Math.Max(prefix, range.PrefixLength);
        var bytes = ip.GetAddressBytes();
        for (int bit = prefix; bit < 32; bit++)
            bytes[bit / 8] &= (byte)~(128 >> (bit % 8));
        return this with { LanSubnet = new IPNetwork(new IPAddress(bytes), prefix) };
    }

    internal (IPNetwork[] Allowed, IPNetwork[] Blocked) Compile() => (Parse(Allow), Parse(Block));

    public void Validate() => Compile();

    private static IPNetwork[] Parse(string text)
    {
        if (text == null || text.Length > 4096) throw new InvalidDataException("Each IP list must be at most 4096 characters.");
        var result = new List<IPNetwork>();
        foreach (var item in text.Split([',', ';', ' ', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            var cidr = item.Contains('/') ? item : item + "/32";
            if (!IPNetwork.TryParse(cidr, out var network) ||
                network.BaseAddress.AddressFamily != AddressFamily.InterNetwork || network.ToString() != cidr)
                throw new InvalidDataException($"Invalid IPv4 address or network: {item}. Use 192.168.1.5 or 192.168.1.0/24.");
            result.Add(network);
        }
        if (text.Length > 0 && result.Count == 0) throw new InvalidDataException("Enter IPv4 addresses or leave the list empty.");
        return result.ToArray();
    }
}

// Accessed under the pool lock. Each run has its own bounded failure history.
internal sealed class AdmissionRules(AddressRules? rules, int failureLimit, TimeProvider clock)
{
    private readonly (IPNetwork[] Allowed, IPNetwork[] Blocked) _ranges = rules?.Compile() ?? ([], []);
    private readonly Dictionary<IPAddress, Queue<long>> _failed = new();
    private const int MaxSources = 4096;
    private long? _overflow;

    public string? Denial(IPAddress? ip)
    {
        if (ip == null) return rules != null || failureLimit > 0 ? "unknown address" : null;
        if (rules?.LanSubnet is { } subnet && !subnet.Contains(ip)) return "outside LAN subnet";
        if (_ranges.Blocked.Any(n => n.Contains(ip))) return "blocked address";
        if (_ranges.Allowed.Length > 0 && !_ranges.Allowed.Any(n => n.Contains(ip))) return "outside allowlist";
        if (failureLimit == 0) return null;
        var now = clock.GetTimestamp();
        if (_failed.TryGetValue(ip, out var attempts))
        {
            Expire(attempts, now);
            if (attempts.Count >= failureLimit) return "TLS failure limit";
        }
        else if (_overflow is long since && clock.GetElapsedTime(since, now) < TimeSpan.FromMinutes(1))
            return "TLS failure history full";
        return null;
    }

    public void Failed(IPAddress ip)
    {
        if (failureLimit == 0) return;
        var now = clock.GetTimestamp();
        if (!_failed.TryGetValue(ip, out var attempts))
        {
            if (_failed.Count >= MaxSources)
            {
                foreach (var entry in _failed)
                {
                    Expire(entry.Value, now);
                    if (entry.Value.Count == 0) _failed.Remove(entry.Key);
                }
                if (_failed.Count >= MaxSources) { _overflow = now; return; }
            }
            _failed.Add(ip, attempts = new());
        }
        Expire(attempts, now);
        if (attempts.Count >= failureLimit) attempts.Dequeue();
        attempts.Enqueue(now);
    }

    private void Expire(Queue<long> attempts, long now)
    {
        while (attempts.TryPeek(out var stamp) && clock.GetElapsedTime(stamp, now) >= TimeSpan.FromMinutes(1))
            attempts.Dequeue();
    }
}
