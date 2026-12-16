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

    public TcpConfigurationWindow(TcpProfiles profiles, TcpProfile profile)
    {
        InitializeComponent();
        _profiles = profiles;
        _profile = profile;
        var saved = profile.Store.Current;
        var live = profile.Server.ActiveSettings;
        Kind.Text = profile == profiles.Primary ? "TCP SERVER    /    PRIMARY" : "TCP SERVER";
        Heading.Text = saved.Name;
        Heading.ToolTip = saved.Name;
        State.Text = live == null ? "Stopped" : "Running";
        State.Foreground = live == null ? Brushes.LightSlateGray : Brushes.MediumAquamarine;
        Hint.Text = profile.PendingNetwork ? "Saved network changes are waiting for a restart. Connected clients stay online until then."
            : live == null ? "Save defaults for this service. Use Overview for temporary session changes."
            : !live.HasSameNetwork(saved) ? "This session uses temporary network values. Compare them under Live vs saved."
            : "Saving network changes keeps clients connected. Restart this service to apply them.";
        Live.Text = live == null ? "Live\nStopped\n—\n—\n—" : Describe("Live", live);
        Saved.Text = Describe("Saved", saved);
        UseLive.Visibility = live == null ? Visibility.Collapsed : Visibility.Visible;
        Populate(saved);
    }

    private static string Describe(string label, ServerSettings settings)
    {
        var idle = settings.IdleSeconds == 0 ? "Off" : $"{settings.IdleSeconds} s";
        return $"{label}\n{settings.Address}\n{settings.Port}\n{settings.MaxClients}\n{idle}";
    }

    private void Populate(ServerSettings settings)
    {
        ServiceName.Text = settings.Name;
        Description.Text = settings.Description;
        AutoStart.IsChecked = settings.AutoStart;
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
            var draft = Network.Apply(_profile.Store.Current) with
            {
                Name = ServiceName.Text.Trim(), Description = Description.Text.Trim(),
                AutoStart = AutoStart.IsChecked == true
            };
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
            Populate(settings);
            Pages.SelectedItem = GeneralPage;
            ShowMessage($"Imported TCP settings for {settings.Address}:{settings.Port}. Automatic startup is {(settings.AutoStart ? "on" : "off")}. Review before saving.");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            ShowMessage(ex.Message, error: true);
        }
    }
}
