using System.IO;
using System.Windows;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using MonsterCore.Core.Hosting;

namespace MonsterCore.App;

public partial class SettingsWindow : Window
{
    private readonly SettingsStore _store;
    private readonly List<BindingChoice> _choices = ServerManager.GetBindings();

    private readonly TcpProfiles _profiles;
    public TcpProfile? Saved { get; private set; }

    public SettingsWindow(TcpProfiles profiles, SettingsStore store, bool online)
    {
        InitializeComponent();
        _store = store;
        _profiles = profiles;
        Minimum.ItemsSource = Enum.GetValues<LogLevel>().Where(x => x != LogLevel.None);
        Hint.Text = online ? "Network changes take effect after you stop and restart the server."
            : "Save sets your defaults. Import and Defaults only change this draft until you save.";
        Location.Text = store.FilePath;
        if (store != profiles.Primary.Store)
        {
            AppTab.Visibility = LoggingTab.Visibility = ProfileTools.Visibility = Visibility.Collapsed;
            bool create = !profiles.All.Any(p => p.Store == store);
            Title = DialogHeading.Text = create ? "Add TCP server" : "Configure TCP server";
            if (create)
            {
                SaveButton.Content = "Create";
                Hint.Text = "Review the address and port under Network. New servers are stopped until you start them.";
            }
            else if (!online) Hint.Text = "Save changes to this TCP server. Logging and app settings are shared.";
        }
        Populate(store.Current);
    }

    private void Populate(ServerSettings s)
    {
        ServerName.Text = s.Name;
        Description.Text = s.Description;
        AutoStart.IsChecked = s.AutoStart;
        Adapter.ItemsSource = _choices.Any(x => x.Address == s.Address) ? _choices :
            _choices.Append(new BindingChoice(s.Address, $"Unavailable ({s.Address})")).ToList();
        Adapter.SelectedValue = s.Address;
        Port.Text = s.Port.ToString();
        Limit.Text = s.MaxClients.ToString();
        Idle.Text = s.IdleSeconds.ToString();
        Minimum.SelectedItem = s.MinimumLevel;
        Retention.Text = s.RetentionDays.ToString();
        Folder.Text = s.LogFolder;
        Debug.IsChecked = s.DebugMode;
        Tray.IsChecked = s.MinimizeToTray;
        Minimized.IsChecked = s.StartMinimized;
        Confirm.IsChecked = s.ConfirmExit;
    }

    private ServerSettings Draft()
    {
        if (!int.TryParse(Port.Text, out int port) || !int.TryParse(Limit.Text, out int limit)
            || !int.TryParse(Idle.Text, out int idle) || !int.TryParse(Retention.Text, out int days))
            throw new InvalidDataException("Use whole numbers for port, client limit, idle timeout and retention.");
        var s = new ServerSettings
        {
            Name = ServerName.Text.Trim(), Description = Description.Text.Trim(),
            AutoStart = AutoStart.IsChecked == true, Address = (string)Adapter.SelectedValue,
            Port = port, MaxClients = limit, IdleSeconds = idle, MinimumLevel = (LogLevel)Minimum.SelectedItem,
            RetentionDays = days, LogFolder = Folder.Text.Trim(), DebugMode = Debug.IsChecked == true,
            MinimizeToTray = Tray.IsChecked == true, StartMinimized = Minimized.IsChecked == true,
            ConfirmExit = Confirm.IsChecked == true
        };
        s.Validate();
        return s;
    }

    private void Run(Action action)
    {
        try { action(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Settings", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void SaveClick(object sender, RoutedEventArgs e) => Run(() =>
    {
        var settings = Draft();
        if (_store == _profiles.Primary.Store) Directory.CreateDirectory(settings.LogFolder);
        Saved = _profiles.Save(_store, settings);
        DialogResult = true;
    });

    private void ImportClick(object sender, RoutedEventArgs e) => Run(() =>
    {
        var picker = new OpenFileDialog { Filter = "Server settings|*.json" };
        if (picker.ShowDialog(this) != true) return;
        var imported = SettingsStore.Read(picker.FileName);
        Populate(imported);
        Hint.Text = $"Review before saving. Listen on {imported.Address}:{imported.Port}, auto-start {(imported.AutoStart ? "on" : "off")}. Check the log folder and retention.";
    });

    private void ExportClick(object sender, RoutedEventArgs e) => Run(() =>
    {
        var settings = Draft();
        var picker = new SaveFileDialog { Filter = "Server settings|*.json", FileName = "MonsterCore-settings.json" };
        if (picker.ShowDialog(this) != true) return;
        if (string.Equals(picker.FileName, _store.FilePath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Use Save to update the active settings file.");
        SettingsStore.Write(picker.FileName, settings);
    });

    private void BrowseClick(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "Choose a log folder" };
        if (picker.ShowDialog(this) == true) Folder.Text = picker.FolderName;
    }

    private void DefaultsClick(object sender, RoutedEventArgs e) => Populate(new());
}
