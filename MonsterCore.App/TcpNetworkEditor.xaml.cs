using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using MonsterCore.Networking.Tcp;
using System.Windows;
using MonsterCore.Shared;
using System.Windows.Controls;
using MonsterCore.Core.Hosting;

namespace MonsterCore.App;

public partial class TcpNetworkEditor : UserControl
{
    public TcpNetworkEditor() => InitializeComponent();

    private sealed record Option(HostingMode? Value, string Label);
    private string? _legacy;
    private HostingMode? Selected => (Mode.SelectedItem as Option)?.Value;

    private void ModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Mode.SelectedItem == null) return;
        var mode = Selected;
        bool external = mode == HostingMode.Public;
        ModeHint.Text = mode switch
        {
            HostingMode.Local => "Only applications on this PC can connect.",
            HostingMode.Lan => "Allow only private IPv4 sources on this adapter’s subnet. Your IP rules can restrict access further.",
            HostingMode.Public => "Requires mutual TLS and Windows-trusted certificates. Select the local adapter that will receive connections.",
            _ => "Existing binding with no LAN restriction. Other networks may reach it. Choose a mode to migrate."
        };
        PublicTools.Visibility = external ? Visibility.Visible : Visibility.Collapsed;
        Guidance.Visibility = mode == HostingMode.Local ? Visibility.Collapsed : Visibility.Visible;
        GuideText.Text = "In Windows Defender Firewall with Advanced Security, review Inbound Rules for MonsterCore.exe. Limit access to the TCP port above, intended remote addresses and active network profile. Keep the firewall enabled. " +
            (external ? "Before considering router forwarding, verify trusted certificates and access rules on your LAN. For IPv4 NAT, reserve the selected adapter address and map only the required TCP port to it. Carrier-grade NAT may prevent incoming connections. No changes are made automatically."
                      : "For LAN use, restrict the rule to the local subnet on a private network. Leave router forwarding off.");
        if (external)
        {
            RequireTls.IsChecked = true;
            Protect.IsChecked = true;
        }
        Protect.IsEnabled = !external;
        RequireTls.IsEnabled = !external;
        Local.IsEnabled = PairButton.IsEnabled = mode == HostingMode.Local;
        if (!Local.IsEnabled) Local.IsChecked = false;
        BindAdapters(Adapter.SelectedValue as string);
    }

    private void RefreshAdapters(object sender, RoutedEventArgs e) => BindAdapters(Adapter.SelectedValue as string);

    private void BindAdapters(string? preferred, bool loading = false)
    {
        var choices = ServerManager.GetBindings().Where(x => Selected switch
        {
            HostingMode.Local => x.Address == "127.0.0.1",
            HostingMode.Lan => x.Prefix > 0 && AddressRules.IsPrivate(x.Address),
            HostingMode.Public => x.Prefix > 0,
            _ => x.Address == _legacy
        }).ToList();
        var target = Selected switch { HostingMode.Local => "127.0.0.1", null => _legacy, _ => preferred };
        bool missing = target != null && !choices.Any(x => x.Address == target);
        if (missing && (loading || Selected == null))
            choices.Add(new BindingChoice(target!, $"Unavailable ({target})"));
        Adapter.ItemsSource = choices;
        Adapter.IsEnabled = Selected is HostingMode.Public or HostingMode.Lan;
        Adapter.SelectedValue = target;
        AdapterHint.Text = choices.Count == 0 ? "No matching adapter. Connect to a network and refresh."
            : missing && Adapter.SelectedItem != null ? "This saved address is unavailable. Startup will stop until it returns."
            : Adapter.IsEnabled ? "Select an adapter before saving. Restart to apply changes." : "";
        AdapterHint.Visibility = AdapterHint.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static readonly HttpClient IpClient = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(6), MaxResponseContentBufferSize = 128 };

    private async void LookupClick(object sender, RoutedEventArgs e)
    {
        Lookup.IsEnabled = false;
        Result.Text = "Checking…";
        try
        {
            var text = (await IpClient.GetStringAsync("https://api.ipify.org/")).Trim();
            Result.Text = IPAddress.TryParse(text, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork
                && ip.ToString() == text ? text : "Invalid response";
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        { Result.Text = "Lookup unavailable"; }
        finally { Lookup.IsEnabled = true; }
    }

    private void Reload(object? sender, RoutedEventArgs? e)
    {
        try
        {
            Servers.ItemsSource = PersonalCertificate.List(true);
            Clients.ItemsSource = PersonalCertificate.List(false);
            Feedback.Text = "";
        }
        catch (Exception ex) { Feedback.Text = ex.Message; }
    }

    private void ChooseServer(object sender, SelectionChangedEventArgs e)
    {
        if (Servers.SelectedItem is CertificateChoice item) ServerHash.Text = item.Fingerprint;
    }

    private void AddClient(object sender, RoutedEventArgs e)
    {
        if (Clients.SelectedItem is not CertificateChoice item) { Feedback.Text = "Select a client certificate first."; return; }
        if (!ClientHash.Text.Contains(item.Fingerprint, StringComparison.OrdinalIgnoreCase))
            ClientHash.Text = (ClientHash.Text.Trim() + Environment.NewLine + item.Fingerprint).Trim();
        Feedback.Text = "";
    }

    private void CreatePair(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(Window.GetWindow(this),
            "Add two 30-day certificates and private keys to Current User / Personal? They stay there even if you cancel editing. This replaces the draft certificates and sets the address to This PC only.",
            "Create local test pair", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            var pair = PersonalCertificate.InstallLocalPair();
            Reload(null, null);
            Adapter.SelectedValue = "127.0.0.1";
            Local.IsChecked = true;
            ServerHash.Text = pair.Server;
            ClientHash.Text = pair.Client;
            Feedback.Text = $"Pair created. In the test client select the matching local pair (server {pair.Server[..12]}). Save and restart this service.";
        }
        catch (Exception ex) { Feedback.Text = ex.Message; }
    }

    public void Populate(ServerSettings settings)
    {
        Result.Text = "Not checked";
        _legacy = settings.Hosting == null && settings.Address != "127.0.0.1" ? settings.Address : null;
        var modes = new List<Option> { new(HostingMode.Local, "Local · This PC only"),
            new(HostingMode.Lan, "LAN · Private subnet"), new(HostingMode.Public, "Public · Mutual TLS") };
        if (_legacy != null) modes.Add(new(null, "Legacy · Existing binding"));
        Mode.ItemsSource = modes;
        HostingMode? current = _legacy == null ? settings.Hosting ?? HostingMode.Local : null;
        Mode.SelectedItem = modes.Single(x => x.Value == current);
        BindAdapters(settings.Address, true);
        Port.Text = settings.Port.ToString();
        Limit.Text = settings.MaxClients.ToString();
        RequireTls.IsChecked = settings.Security != null;
        Allow.Text = settings.Access?.Allow ?? "";
        Block.Text = settings.Access?.Block ?? "";
        Local.IsChecked = settings.Security?.LocalTest == true;
        Failures.Text = (settings.Security?.FailureLimit ?? 5).ToString();
        Reload(null, null);
        ServerHash.Text = settings.Security?.ServerSha256 ?? "";
        ClientHash.Text = string.Join(Environment.NewLine, settings.Security?.Clients() ?? []);
        Idle.Text = settings.EffectiveIdle.ToString();
        Protect.IsChecked = settings.EffectiveLimits != null;
        ShowLimits(settings.EffectiveLimits ?? new());
    }

    private void ResetLimits(object sender, RoutedEventArgs e) => ShowLimits(new());

    private void ShowLimits(ConnectionLimits limits)
    {
        Attempts.Text = limits.AttemptsPerMinute.ToString();
        PerIp.Text = limits.ClientsPerIp.ToString();
        Rate.Text = limits.ReceiveKiBPerSecond.ToString();
        Size.Text = limits.MessageKiB.ToString();
        Cooldown.Text = limits.BlockSeconds.ToString();
        Handshake.Text = limits.HandshakeSeconds.ToString();
    }

    private ConnectionLimits? ReadLimits()
    {
        if (Selected != HostingMode.Public && Protect.IsChecked != true) return null;
        static int Number(TextBox field) => int.TryParse(field.Text, out int value)
            ? value : throw new InvalidDataException("Use whole numbers for all protection limits.");
        var limits = new ConnectionLimits(Number(Attempts), Number(PerIp), Number(Rate),
            Number(Size), Number(Cooldown), Number(Handshake));
        limits.Validate();
        return limits;
    }

    public ServerSettings Apply(ServerSettings settings)
    {
        if (Adapter.SelectedValue is not string address)
            throw new InvalidDataException("Choose a listening address.");
        if (!int.TryParse(Port.Text, out int port) || !int.TryParse(Limit.Text, out int limit)
            || !int.TryParse(Idle.Text, out int idle))
            throw new InvalidDataException("Use whole numbers for port, client limit and idle timeout.");
        int failures = 5;
        if (RequireTls.IsChecked == true && !int.TryParse(Failures.Text, out failures))
            throw new InvalidDataException("Enter a whole number of TLS failures per minute.");
        return settings with { Limits = ReadLimits(), Hosting = Selected, Address = address, Port = port, MaxClients = limit, IdleSeconds = idle,
            Access = Allow.Text.Trim().Length + Block.Text.Trim().Length == 0 ? null : new(Allow.Text.Trim(), Block.Text.Trim()),
            Security = RequireTls.IsChecked == true
                ? new(ServerHash.Text.Trim().ToUpperInvariant(), ClientHash.Text.Trim().ToUpperInvariant(), failures, Local.IsChecked == true)
                : null };
    }
}
