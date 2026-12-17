using System.Net;
using MonsterCore.Shared;
using System.Windows;

namespace MonsterCore.TestClient;

public partial class MainWindow : Window
{
    private TestSession _session = new();
    private bool _connecting;
    private bool _sending;

    public MainWindow()
    {
        InitializeComponent();
        RefreshCertificates(null, null);
        Log("Ready. Start the server first, then connect.");
    }

    private sealed record Choice(string Label, string? Client = null, string? Server = null)
    {
        public override string ToString() => Label;
    }

    private void RefreshCertificates(object? sender, RoutedEventArgs? e)
    {
        var choices = new List<Choice> { new("Manual fingerprint / Windows trust") };
        try
        {
            var servers = PersonalCertificate.List(true);
            foreach (var client in PersonalCertificate.List(false))
            {
                const string prefix = "MonsterCore local client ";
                if (client.Name.StartsWith(prefix, StringComparison.Ordinal))
                {
                    var id = client.Name[prefix.Length..];
                    var server = servers.FirstOrDefault(s => s.Name == $"MonsterCore local server {id}");
                    if (server != null)
                        choices.Add(new($"Local pair {id}  |  server {server.Fingerprint[..12]}  |  client {client.Fingerprint[..12]}",
                            client.Fingerprint, server.Fingerprint));
                }
                else choices.Add(new(client.Label, client.Fingerprint));
            }
        }
        catch (Exception ex) { Log(ex.Message); }
        CertificatePicker.ItemsSource = choices;
        CertificatePicker.SelectedIndex = 0;
    }

    private void SelectCertificate(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (CertificatePicker.SelectedItem is not Choice choice) return;
        ClientHash.IsReadOnly = choice.Client != null;
        if (choice.Client == null) { ClientHash.Clear(); return; }
        ClientHash.Text = choice.Client;
        RequireTls.IsChecked = true;
        if (choice.Server != null)
        {
            Address.Text = "127.0.0.1";
            Host.Text = "localhost";
        }
    }

    private void Log(string message)
    {
        if (Events.Items.Count >= 500) Events.Items.RemoveAt(0);
        Events.Items.Add($"{DateTime.Now:HH:mm:ss.fff}  {message}");
        Events.ScrollIntoView(Events.Items[^1]);
        Refresh();
    }

    private void Refresh()
    {
        var state = _connecting ? "Connecting" : _session.Count > 0 ? "Connected" : "Disconnected";
        Status.Text = $"{state}     |     Active: {_session.Count}     |     Sent: {_session.Sent} B     |     Received: {_session.Received} B";
        Settings.IsEnabled = ConnectButton.IsEnabled = !_connecting && !_sending && _session.Count == 0;
        DisconnectButton.IsEnabled = _connecting || _session.Count > 0;
        SendButton.IsEnabled = !_connecting && !_sending && _session.Count > 0;
    }

    private async void ConnectClick(object sender, RoutedEventArgs args)
    {
        if (!IPAddress.TryParse(Address.Text.Trim(), out var address) ||
            !int.TryParse(Port.Text, out var port) || port is < 1 or > 65535 ||
            !int.TryParse(CountBox.Text, out var count))
        {
            Log("Enter an IP address, a port from 1 to 65535 and a client count.");
            return;
        }

        _session.Dispose();
        _session = new();
        _session.Activity += Log;
        _connecting = true;
        Log($"Connecting to {address}:{port} with {count} client(s)");
        try
        {
            using var certificate = RequireTls.IsChecked == true
                ? MonsterCore.Shared.PersonalCertificate.Open(ClientHash.Text.Trim()) : null;
            var target = string.IsNullOrWhiteSpace(Host.Text) ? address.ToString() : Host.Text.Trim();
            var localServer = (CertificatePicker.SelectedItem as Choice)?.Server;
            if (localServer != null && certificate == null) throw new InvalidOperationException("Local pairs require mutual TLS.");
            await _session.ConnectAsync(address, port, count, certificate, target, localServer);
        }
        catch (Exception ex) { Log(ex.Message); }
        finally { _connecting = false; Refresh(); }
    }

    private async void SendClick(object sender, RoutedEventArgs args)
    {
        _sending = true;
        Refresh();
        try { await _session.SendAsync(MessageBoxInput.Text); }
        catch (Exception ex) { Log(ex.Message); }
        finally { _sending = false; Refresh(); }
    }

    private void DisconnectClick(object sender, RoutedEventArgs args)
    {
        _session.Dispose();
        Log("Session stopped.");
    }

    protected override void OnClosed(EventArgs e)
    {
        _session.Activity -= Log;
        _session.Dispose();
        base.OnClosed(e);
    }
}
