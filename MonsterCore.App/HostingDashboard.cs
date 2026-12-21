using System.Windows;
using System.Windows.Media;
using MonsterCore.Core.Hosting;

namespace MonsterCore.App;

public partial class MainWindow
{
    private TcpProfile? _hostProfile;
    private ServerSettings? _hostSettings;
    private ServerSettings? _checkedSetupSettings;
    private long _hostGeneration, _nextBindingCheck, _lookupExpires, _copyExpires;
    private IReadOnlyList<BindingChoice> _hostBindings = [];
    private BindingChoice? _hostBinding;
    private string? _outgoing;
    private bool _updatingHosting;

    private void ResetHosting()
    {
        _hostGeneration++;
        _hostProfile = null;
        _hostSettings = null;
        _nextBindingCheck = 0;
        _outgoing = null;
        HostPublicIp.Text = "Not checked";
        HostLookup.IsEnabled = true;
        HostExternalPort.Clear();
        HostCopyStatus.Text = "";
        _checkedSetupSettings = null;
        HostSetupResult.Visibility = Visibility.Collapsed;
    }

    private HostingSnapshot CurrentHosting()
    {
        var server = _serverManager;
        var active = server.IsRunning ? server.ActiveSettings : null;
        var current = active ?? _store.Current;
        if (_hostProfile != _selected || _hostSettings != current)
        {
            ResetHosting();
            _hostProfile = _selected;
            _hostSettings = current;
        }
        long now = Environment.TickCount64;
        if (now >= _nextBindingCheck)
        {
            _hostBindings = ServerManager.GetBindings();
            _hostBinding = _hostBindings.FirstOrDefault(b => b.Address == current.Address);
            _nextBindingCheck = now + 5000;
        }
        if (_outgoing != null && now >= _lookupExpires)
        {
            _outgoing = null;
            HostPublicIp.Text = "Check again";
        }
        return HostingSnapshot.Create(_store.Current, active, _hostBinding != null, _outgoing,
            HostExternalPort.Text, _selected.PendingNetwork, server.ListenerFailure?.Message ?? _selected.StartError,
            _selected.Recovery.Waiting);
    }

    private void RefreshHosting()
    {
        if (_updatingHosting) return;
        _updatingHosting = true;
        try
        {
            var view = CurrentHosting();
            var s = view.Settings;
            var server = _serverManager;
            HostScope.Text = $"{s.HostingLabel}   /   {view.Scope}";
            HostAccess.Text = view.Access;
            HostAccess.Foreground = (Brush)FindResource(!server.IsRunning ? "UiMuted" :
                view.LocalEndpoint != null ? "StatusGood" : "StatusCaution");
            HostEndpoint.Text = $"{s.Address}:{s.Port}";
            CopyLocal.IsEnabled = SettingsButton.IsEnabled && view.LocalEndpoint != null;
            HostAdapter.Text = (_hostBinding?.Label ?? "Adapter unavailable") +
                (s.Address == "0.0.0.0" ? "   /   Choose a specific adapter to copy an address." : "");
            HostClients.Text = $"{server.ConnectionCount} / {s.MaxClients}";
            SetCount(HostBlocks, server.BlockedCount, "StatusCaution");
            SetCount(HostRejected, server.LifetimeTotals.Rejected, "StatusCaution");
            SetCount(HostFailures, server.Security.Failed, "StatusError");
            HostMapping.Visibility = s.Hosting == HostingMode.Public ? Visibility.Visible : Visibility.Collapsed;
            HostLookupHint.Text = "Checking shares your outgoing IP with api.ipify.org. A VPN or shared gateway may change the result. This does not test incoming connections.";
            HostCandidate.Text = view.PublicEndpoint ?? (view.LocalEndpoint == null ? "Listener unavailable" : "No public address");
            CopyPublic.IsEnabled = SettingsButton.IsEnabled && view.PublicEndpoint != null;
            var transport = s.Security == null ? "Plain TCP" : s.Security.LocalTest ? "Local test TLS" : "Mutual TLS";
            var idle = s.EffectiveIdle == 0 ? "Idle timeout off" : $"Idle timeout {s.EffectiveIdle} s";
            HostLimits.Text = $"{transport}   /   {idle}   /   " + (s.EffectiveLimits is { } caps
                ? $"Per IP: {caps.ClientsPerIp} clients, {caps.AttemptsPerMinute} attempts/min, {caps.ReceiveKiBPerSecond:N0} KiB/s\nMessage limit {caps.MessageKiB:N0} KiB   /   Block {caps.BlockSeconds} s"
                : "Connection limits off");
            if (s.Security != null) HostLimits.Text += $"   /   TLS timeout {s.EffectiveLimits?.HandshakeSeconds ?? 10} s";
            HostWarnings.Text = view.Notice;
            HostWarnings.Visibility = view.Notice.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (_checkedSetupSettings != _store.Current) HostSetupResult.Visibility = Visibility.Collapsed;
            if (Environment.TickCount64 >= _copyExpires) HostCopyStatus.Text = "";
        }
        finally { _updatingHosting = false; }
    }

    private void CheckHostSetup(object sender, RoutedEventArgs e)
    {
        PlayMascot("MonsterCore_icon_bar_light_scanning.gif", allowWhileFailed: true);
        _nextBindingCheck = 0;
        RefreshHosting();
        var saved = _store.Current;
        var result = HostingReadiness.Check(saved, _hostBindings, _selected.PendingNetwork);
        bool passed = result.Issues.Count == 0;
        _checkedSetupSettings = saved;
        HostSetupResult.Foreground = (Brush)FindResource(passed ? "StatusGood" : "StatusCaution");
        var summary = passed ? "Saved setup checks passed" : "Saved setup needs attention";
        var details = passed ? "" : "\n" + string.Join("\n", result.Issues);
        HostSetupResult.Text = $"{summary} · {saved.HostingLabel} · {saved.Address}:{saved.Port}{details}\n" +
            "Verify reachability with a client on the intended network.";
        HostSetupResult.Visibility = Visibility.Visible;
    }

    private async void CheckHostAddress(object sender, RoutedEventArgs e)
    {
        long generation = _hostGeneration;
        _outgoing = null;
        HostLookup.IsEnabled = false;
        HostPublicIp.Text = "Checking...";
        RefreshHosting();
        var result = await PublicAddress.LookupAsync();
        if (_closing || generation != _hostGeneration) return;
        _outgoing = result;
        _lookupExpires = Environment.TickCount64 + 300000;
        HostPublicIp.Text = result ?? "Lookup unavailable";
        HostLookup.IsEnabled = true;
        RefreshHosting();
    }

    private void HostPortChanged(object sender, RoutedEventArgs e)
    {
        if (_hostProfile != null && HostingPage.IsVisible) RefreshHosting();
    }

    private void CopyHostAddress(object sender, RoutedEventArgs e)
    {
        _nextBindingCheck = 0;
        RefreshHosting();
        var view = CurrentHosting();
        var address = sender == CopyPublic ? view.PublicEndpoint : view.LocalEndpoint;
        if (address == null) return;
        _copyExpires = Environment.TickCount64 + 3500;
        try
        {
            Clipboard.SetText(address);
            HostCopyStatus.Foreground = (Brush)FindResource("StatusGood");
            HostCopyStatus.Text = $"Copied {address}";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            HostCopyStatus.Foreground = (Brush)FindResource("StatusCaution");
            HostCopyStatus.Text = "Clipboard busy. Try again.";
        }
    }

    private void HostLogs(object sender, RoutedEventArgs e)
    {
        ShowSecurityLogs(_serverManager.Id);
    }

    private void ExportHostDiagnostics(object sender, RoutedEventArgs e) => RunLogAction(() =>
    {
        var profile = _selected;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = $"Export diagnostics for {profile.Store.Current.Name}",
            Filter = "Text report|*.txt",
            FileName = $"MonsterCore-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.txt"
        };
        if (dialog.ShowDialog(this) == true)
            _log.ExportService(dialog.FileName, profile, ServerManager.GetBindings());
    });
}
