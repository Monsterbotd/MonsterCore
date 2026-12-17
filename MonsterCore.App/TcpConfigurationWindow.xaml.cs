using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using MonsterCore.Core.Hosting;

namespace MonsterCore.App;

public partial class TcpConfigurationWindow : Window
{
    private readonly TcpProfiles _profiles;
    private readonly TcpProfile _profile;
    private ClientIdentity[]? _importedIdentities;

    public TcpConfigurationWindow(TcpProfiles profiles, TcpProfile profile)
    {
        InitializeComponent();
        _profiles = profiles;
        _profile = profile;
        var saved = profile.Store.Current;
        Kind.Text = profile == profiles.Primary ? "TCP SERVER    /    PRIMARY" : "TCP SERVER";
        Heading.Text = saved.Name;
        Heading.ToolTip = saved.Name;
        Saved.Text = Describe("Saved", saved);
        Populate(saved);
        RefreshLiveStatus();
    }

    internal void RefreshLiveStatus()
    {
        var live = _profile.Server.ActiveSettings;
        var saved = _profile.Store.Current;
        var recovery = _profile.Recovery;
        State.Text = recovery.Waiting ? $"Retry in {recovery.SecondsRemaining}s" : live == null ? "Stopped" : "Running";
        State.Foreground = recovery.Waiting ? Brushes.Khaki : live == null ? Brushes.LightSlateGray : Brushes.MediumAquamarine;
        Hint.Text = recovery.Waiting ? $"Waiting for retry {recovery.AttemptsUsed + 1} of {saved.Recovery!.Attempts}."
            : recovery.Exhausted ? "Recovery limit reached. Start this service manually to try again."
            : _profile.PendingNetwork ? "Saved network changes are waiting for a restart. Connected clients stay online until then."
            : live == null ? "Save defaults for this service. Use Overview for temporary session changes."
            : !live.HasSameNetwork(saved) ? "This session uses temporary network values. Compare them under Live vs saved."
            : "Saving network changes keeps clients connected. Restart this service to apply them.";
        Live.Text = live == null ? "Live\nStopped\n—\n—\n—" : Describe("Live", live);
        UseLive.Visibility = live == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string Describe(string label, ServerSettings settings)
    {
        var idle = settings.EffectiveIdle == 0 ? "Off" : $"{settings.EffectiveIdle} s";
        var mode = settings.Security == null ? "Plain TCP" : settings.Security.LocalTest ? "Local test TLS" : "Mutual TLS";
        var access = settings.Hosting == HostingMode.Lan
            ? settings.Access == null ? "Subnet" : "Subnet + rules"
            : settings.Access == null ? "Off" : "On";
        var clients = settings.Security?.Clients().Length.ToString() ?? "-";
        var failures = settings.Security?.FailureLimit.ToString() ?? "-";
        var protection = settings.EffectiveLimits is { } caps
            ? $"{caps.ClientsPerIp}\n{caps.AttemptsPerMinute}\n{caps.ReceiveKiBPerSecond}\n{caps.MessageKiB}\n{caps.BlockSeconds}" : "Off\n-\n-\n-\n-";
        var handshake = settings.Security == null ? "-" : (settings.EffectiveLimits?.HandshakeSeconds ?? 10).ToString();
        return $"{label}\n{settings.HostingLabel}\n{settings.Address}\n{settings.Port}\n{settings.MaxClients}\n{idle}\n{mode}\n{access}\n{clients}\n{failures}\n{protection}\n{handshake}";
    }

    private void Populate(ServerSettings settings)
    {
        ServiceName.Text = settings.Name;
        Description.Text = settings.Description;
        AutoStart.IsChecked = settings.AutoStart;
        EnableRecovery.IsChecked = settings.Recovery != null;
        var policy = settings.Recovery ?? new RecoveryPolicy();
        Attempts.Text = policy.Attempts.ToString();
        Delay.Text = policy.DelaySeconds.ToString();
        Network.Populate(settings);
    }

    private void ShowMessage(string text, bool error = false)
    {
        Message.Foreground = error ? Brushes.LightSalmon : Brushes.LightSteelBlue;
        Message.Text = text;
    }

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        try
        {
            RecoveryPolicy? recovery = null;
            if (EnableRecovery.IsChecked == true)
            {
                if (!int.TryParse(Attempts.Text, out var count) || !int.TryParse(Delay.Text, out var delay))
                    throw new InvalidDataException("Use whole numbers for recovery attempts and delay.");
                recovery = new(count, delay);
            }
            var draft = Network.Apply(_profile.Store.Current) with
            {
                Name = ServiceName.Text.Trim(), Description = Description.Text.Trim(),
                AutoStart = AutoStart.IsChecked == true, Recovery = recovery, Identities = _importedIdentities
            };
            var warnings = new List<string>();
            if (_profile.Store.Current.Security != null && draft.Security == null)
                warnings.Add("Allowed clients will connect without encryption or authentication.");
            if (_profile.Store.Current.Access != null && draft.Access == null)
                warnings.Add("The custom IP rules will be removed.");
            if (draft.Hosting == HostingMode.Public && _profile.Store.Current.Hosting != HostingMode.Public)
                warnings.Add("Public mode accepts authorized TLS clients across networks. Review your firewall before starting.");
            if (_profile.Store.Current.EffectiveLimits != null && draft.EffectiveLimits == null)
                warnings.Add("Connection protection will be turned off.");
            var pins = (draft.Security?.Clients() ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (_profile.Identities.Any(c => !pins.Contains(c.Fingerprint)))
                warnings.Add("Removing certificates disconnects matching sessions now and deletes their names, history and revocation status. Adding a removed fingerprint again grants access.");
            if (warnings.Count > 0 && MessageBox.Show(this,
                    string.Join(" ", warnings) + " Save these changes?",
                    "Change access rules?", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            _profiles.SaveService(_profile, draft);
            DialogResult = true;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowMessage(ex.Message, error: true);
        }
    }

    private void ResetClick(object sender, RoutedEventArgs e)
    {
        _importedIdentities = null;
        Populate(_profile.Store.Current);
        Pages.SelectedItem = GeneralPage;
        ShowMessage("Restored the last saved values.");
    }

    private void UseLiveClick(object sender, RoutedEventArgs e)
    {
        if (_profile.Server.ActiveSettings is not { } active) return;
        Network.Populate(active);
        Pages.SelectedItem = NetworkPage;
        ShowMessage("Copied the live network values. Save to make them the defaults.");
    }

    private void ImportClick(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Filter = "TCP profile or MonsterCore backup|*.json" };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            var settings = SettingsStore.Read(picker.FileName);
            _importedIdentities = settings.Identities;
            Populate(settings);
            Pages.SelectedItem = GeneralPage;
            ShowMessage($"Imported {settings.Address}:{settings.Port}. Automatic startup {(settings.AutoStart ? "on" : "off")}, recovery {(settings.Recovery != null ? "on" : "off")}. Review before saving.");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            ShowMessage(ex.Message, error: true);
        }
    }
}
