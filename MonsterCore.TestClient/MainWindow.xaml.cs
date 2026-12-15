using System.Net;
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
        Log("Ready. Start the server first, then connect.");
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
        try { await _session.ConnectAsync(address, port, count); }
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
