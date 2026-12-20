using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using MonsterCore.Networking.Tcp;
using MonsterCore.Shared.Models;

namespace MonsterCore.Core.Hosting;

public sealed record BindingChoice(string Address, string Label, int Prefix = 0);

public sealed class ServerManager : IManagedService<ServerSettings>
{
    public string Id { get; }
    public string DisplayName => ServiceCatalog.Tcp.DisplayName;
    public ServerSettings? ActiveSettings { get; private set; }
    private readonly TcpServer _tcpServer;

    public ServerManager(TcpServer tcpServer, string id = "tcp")
    {
        Id = id;
        _tcpServer = tcpServer;
        _tcpServer.ClientConnected += (_, client) => ClientConnected?.Invoke(this, client);
        _tcpServer.ClientDisconnected += (_, client) => ClientDisconnected?.Invoke(this, client);
    }

    public ListenerSecurity Security => _tcpServer.Security;
    internal void SetRevoked(IEnumerable<string> pins) => _tcpServer.SetRevoked(pins);
    public bool IsRunning => _tcpServer.IsRunning;
    public Exception? ListenerFailure => _tcpServer.ListenerFailure;
    public int Port => _tcpServer.Port;
    public int BlockedCount => _tcpServer.BlockedCount;
    public int ConnectionCount => _tcpServer.ConnectionCount;
    public DateTimeOffset? StartedAt => _tcpServer.StartedAt;
    public IReadOnlyCollection<ClientConnectionInfo> Connections => _tcpServer.Connections;

    public event EventHandler<ClientConnectionInfo>? ClientConnected;
    public event EventHandler<ClientConnectionInfo>? ClientDisconnected;

    public ServerStats Statistics => _tcpServer.Statistics;
    public TrafficTotals LifetimeTotals => _tcpServer.LifetimeTotals;

    public Task StartAsync(int port, CancellationToken cancellationToken = default) =>
        StartCoreAsync(new ServerSettings { Address = _tcpServer.BindAddress.ToString(), Port = port }, cancellationToken);

    public Task StartAsync(int port, int limit, int idleSeconds) =>
        StartCoreAsync(new ServerSettings
        {
            Address = _tcpServer.BindAddress.ToString(), Port = port, MaxClients = limit, IdleSeconds = idleSeconds
        }, default);

    public async Task StopAsync()
    {
        try { await _tcpServer.StopAsync().ConfigureAwait(false); }
        finally { if (!IsRunning) ActiveSettings = null; }
    }

    async Task IManagedService<ServerSettings>.RestartAsync(ServerSettings settings)
    {
        try
        {
            await _tcpServer.RestartAsync(IPAddress.Parse(settings.Address), settings.Port,
                settings.MaxClients, settings.EffectiveIdle, settings.Security, ListenerRules(settings), settings.EffectiveLimits).ConfigureAwait(false);
            ActiveSettings = settings;
        }
        finally { if (!IsRunning) ActiveSettings = null; }
    }

    public bool DisconnectClient(Guid clientId) => _tcpServer.DisconnectClient(clientId);

    public static List<BindingChoice> GetBindings()
    {
        var choices = new List<BindingChoice>
        {
            new("0.0.0.0", "All IPv4 interfaces (0.0.0.0)"),
            new("127.0.0.1", "This PC only (127.0.0.1)")
        };
        try
        {
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up) continue;
                foreach (var entry in adapter.GetIPProperties().UnicastAddresses)
                {
                    var ip = entry.Address;
                    if (ip.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(ip)) continue;
                    choices.Add(new(ip.ToString(), $"{adapter.Name} ({ip}/{entry.PrefixLength})", entry.PrefixLength));
                }
            }
        }
        catch (NetworkInformationException) { }
        return choices;
    }

    private static AddressRules? ListenerRules(ServerSettings settings)
    {
        settings.Validate();
        if (settings.Hosting != HostingMode.Lan) return settings.Access;
        return LanRules(settings, GetBindings());
    }

    internal static AddressRules LanRules(ServerSettings settings, IEnumerable<BindingChoice> bindings)
    {
        var matches = bindings.Where(x => x.Address == settings.Address).ToArray();
        if (matches.Length != 1) throw new InvalidOperationException("Select an available, unique LAN adapter.");
        return (settings.Access ?? new AddressRules("", "")).ForLan(settings.Address, matches[0].Prefix);
    }

    public void ValidateStart(ServerSettings settings)
    {
        settings.Validate();
        if (!GetBindings().Any(x => x.Address == settings.Address))
            throw new InvalidOperationException($"Saved IP {settings.Address} is unavailable. Select another address in Services > Configure > Network.");
    }

    public Task StartAsync(ServerSettings settings)
    {
        ValidateStart(settings);
        return StartCoreAsync(settings, default);
    }

    private async Task StartCoreAsync(ServerSettings settings, CancellationToken token)
    {
        await _tcpServer.StartAsync(IPAddress.Parse(settings.Address), settings.Port, settings.MaxClients, settings.EffectiveIdle, token, settings.Security, ListenerRules(settings), settings.EffectiveLimits).ConfigureAwait(false);
        ActiveSettings = settings;
    }

    public static string GetPrimaryLocalIpv4Address()
    {
        try
        {
            var candidates = new List<(int Score, string Address)>();
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up ||
                    adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                try
                {
                    var properties = adapter.GetIPProperties();
                    bool routed = properties.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork
                        && !g.Address.Equals(IPAddress.Any));
                    bool physical = adapter.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211
                        && !new[] { "virtual", "vmware", "hyper-v", "vpn", "tap-", "vEthernet" }
                            .Any(x => (adapter.Name + adapter.Description).Contains(x, StringComparison.OrdinalIgnoreCase));
                    foreach (var entry in properties.UnicastAddresses)
                    {
                        var ip = entry.Address;
                        if (ip.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(ip)) continue;
                        var bytes = ip.GetAddressBytes();
                        int score = (routed ? 4 : 0) + (physical ? 2 : 0)
                            - (bytes[0] == 169 && bytes[1] == 254 ? 8 : 0);
                        candidates.Add((score, ip.ToString()));
                    }
                }
                catch (NetworkInformationException) { continue; }
            }
            return candidates.OrderByDescending(c => c.Score).FirstOrDefault().Address ?? "Unavailable";
        }
        catch (NetworkInformationException) { return "Unavailable"; }
    }
}
