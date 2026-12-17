using System.IO;
using System.Windows;
using MonsterCore.Shared;
using System.Windows.Controls;
using MonsterCore.Core.Hosting;

namespace MonsterCore.App;

public partial class TcpNetworkEditor : UserControl
{
    public TcpNetworkEditor() => InitializeComponent();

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
        var choices = ServerManager.GetBindings();
        if (!choices.Any(x => x.Address == settings.Address))
            choices.Add(new BindingChoice(settings.Address, $"Unavailable ({settings.Address})"));
        Adapter.ItemsSource = choices;
        Adapter.SelectedValue = settings.Address;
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
        Idle.Text = settings.IdleSeconds.ToString();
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
        return settings with { Address = address, Port = port, MaxClients = limit, IdleSeconds = idle,
            Access = Allow.Text.Trim().Length + Block.Text.Trim().Length == 0 ? null : new(Allow.Text.Trim(), Block.Text.Trim()),
            Security = RequireTls.IsChecked == true
                ? new(ServerHash.Text.Trim().ToUpperInvariant(), ClientHash.Text.Trim().ToUpperInvariant(), failures, Local.IsChecked == true)
                : null };
    }
}
