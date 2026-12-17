using System.Net;
using MonsterCore.Core.Hosting;
using MonsterCore.Networking.Tcp;

internal static class AccessChecks
{
    private sealed class Clock : TimeProvider
    {
        public long Seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
    }

    private static void TestLimits(Action<bool, string> check)
    {
        var ip = IPAddress.Loopback;
        var other = IPAddress.Parse("192.168.0.3");
        var clock = new Clock();
        var policy = new ConnectionLimits(AttemptsPerMinute: 3, ClientsPerIp: 1, ReceiveKiBPerSecond: 1);
        var guard = new SourceLimits(policy, clock);
        check(guard.Reserve(null, false) != null && guard.Reserve(ip, false) == null &&
            guard.Reserve(ip, false) != null && guard.Reserve(other, false) == null, "Client cap isolates IPs and rejects missing IPs");
        guard.Release(ip);
        check(guard.Reserve(ip, false) == null, "Releasing a client returns the per-IP slot");
        guard.Release(ip);
        check(guard.Reserve(ip, false) == "connection rate exceeded", "Rolling attempts include rejected excess clients");
        check(guard.BlockedCount == 1, "Hosting counts active rate blocks");
        clock.Seconds = 59;
        check(guard.Reserve(ip, false) == SourceLimits.Blocked, "Repeated attempts during a block are denied");
        clock.Seconds = 60;
        check(guard.BlockedCount == 0, "Hosting drops expired blocks even before another connection");
        check(guard.Reserve(ip, false) == null, "Temporary block expires without extending on retry");
        check(guard.Receive(ip, 1024, false) == null && guard.Receive(ip, 1, false) == "receive rate exceeded"
            && guard.Receive(other, 1024, false) == null, "Receive budget permits an exact burst and isolates peers");
        clock.Seconds++;
        check(guard.Receive(other, 1024, false) == null, "Receive budget refills after one second");
        var messages = new MessageLimit(4);
        check(!messages.Exceeded("ab"u8) && !messages.Exceeded("cd\n1234\nxx"u8) && messages.Exceeded("xxx"u8),
            "Message limit spans reads and resets at each line feed");
        var shared = new SourceLimits(policy with { ClientsPerIp = 2 }, clock);
        check(shared.Reserve(ip, false) == null && shared.Reserve(ip, false) == null &&
            shared.Receive(ip, 600, false) == null && shared.Receive(ip, 600, false) != null,
            "Sessions from the same IP share one receive budget");
        var bounded = new SourceLimits(policy, clock);
        for (int i = 0; i < 4096; i++)
        {
            var address = IPAddress.Parse($"10.1.{i / 256}.{i % 256}");
            if (bounded.Reserve(address, false) != null) throw new Exception("Early capacity exhaustion");
            bounded.Release(address);
        }
        check(bounded.Reserve(ip, false) == SourceLimits.Full, "Source history has a fixed bound");
        clock.Seconds += 60;
        check(bounded.Reserve(ip, false) == null, "Inactive histories expire under capacity pressure");
        foreach (var invalid in new[] { policy with { AttemptsPerMinute = 0 }, policy with { ClientsPerIp = -1 },
            policy with { BlockSeconds = 3601 }, policy with { HandshakeSeconds = 61 },
            policy with { MessageKiB = int.MaxValue }, policy with { ReceiveKiBPerSecond = 0 } })
        {
            try { new ServerSettings { Limits = invalid }.Validate(); throw new Exception("Invalid protection accepted"); }
            catch (InvalidDataException) { }
        }
        check(true, "Profile validation rejects out-of-range protection settings");
    }

    public static void Run(Action<bool, string> check)
    {
        TestLimits(check);
        var clock = new Clock();
        var lan = new AdmissionRules(new AddressRules("192.168.0.0/16", "192.168.1.9")
            .ForLan("192.168.1.22", 25), 0, clock);
        check(lan.Denial(IPAddress.Parse("192.168.1.8")) == null &&
            lan.Denial(IPAddress.Parse("192.168.1.9")) == "blocked address" &&
            lan.Denial(IPAddress.Parse("192.168.1.128")) == "outside LAN subnet" &&
            lan.Denial(null) != null, "LAN restricts a broad allowlist to the adapter prefix and honors blocks");
        var narrow = new AdmissionRules(new AddressRules("10.1.0.7", "").ForLan("10.1.0.2", 24), 0, clock);
        check(narrow.Denial(IPAddress.Parse("10.1.0.8")) == "outside allowlist", "LAN honors a narrower allowlist");
        var wide = new AdmissionRules(new AddressRules("", "").ForLan("172.16.0.1", 8), 0, clock);
        check(wide.Denial(IPAddress.Parse("172.32.0.1")) != null, "Wide adapter prefixes stay inside private ranges");
        var rules = new AddressRules("192.168.5.0/24, 127.0.0.1", "192.168.5.12");
        var guard = new AdmissionRules(rules, 2, clock);
        var first = IPAddress.Parse("192.168.5.11");
        var second = IPAddress.Loopback;
        check(guard.Denial(first) == null && guard.Denial(second) == null &&
            guard.Denial(IPAddress.Parse("192.168.6.11")) != null, "IP allowlist supports addresses and CIDR");
        check(guard.Denial(IPAddress.Parse("192.168.5.12")) == "blocked address" &&
            guard.Denial(null) != null, "Block wins and unknown IP fails closed");
        foreach (var bad in new[] { "127.1", "192.168.5.2/24", "::1", ",", "invalid" })
        {
            try { new AddressRules(bad, "").Validate(); throw new Exception("Accepted " + bad); }
            catch (InvalidDataException) { }
        }
        check(true, "Malformed IPv4 lists rejected");
        guard.Failed(first);
        clock.Seconds = 10;
        check(guard.Denial(first) == null, "TLS failure below limit allows retry");
        guard.Failed(first);
        clock.Seconds = 59;
        check(guard.Denial(first) != null && guard.Denial(second) == null,
            "TLS failure limit isolates source IPs");
        clock.Seconds = 60;
        check(guard.Denial(first) == null, "First failure expires at 60 seconds");
        var log = new TestLog();
        var pool = new ClientPool(log, 1, TimeSpan.Zero, rules: rules);
        using var denied = new MemoryStream();
        pool.Admit(denied, "blocked", IPAddress.Parse("192.168.5.12"));
        check(!denied.CanWrite && pool.Statistics.Rejected == 1 && pool.Statistics.Total == 0 &&
            log.Contains("[Security] Denied"), "Plain TCP applies IP rules and logs denials before admission");
        var settings = new ServerSettings { Access = rules };
        check(!settings.HasSameNetwork(new()), "IP policy changes require restart");
    }
}
