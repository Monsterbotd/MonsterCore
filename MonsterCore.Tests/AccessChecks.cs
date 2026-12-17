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

    public static void Run(Action<bool, string> check)
    {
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
