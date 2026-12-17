using System.IO;
using System.Windows;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using MonsterCore.Core.Hosting;

namespace MonsterCore.App;

public partial class SettingsWindow : Window
{
    private readonly SettingsStore _store;

    private readonly TcpProfiles _profiles;

    public SettingsWindow(TcpProfiles profiles)
    {
        InitializeComponent();
        _store = profiles.Primary.Store;
        _profiles = profiles;
        Minimum.ItemsSource = Enum.GetValues<LogLevel>().Where(x => x != LogLevel.None);
        Hint.Text = "Logging and application preferences apply to all services. To edit a TCP server, open Services and choose Configure.";
        Location.Text = _store.FilePath;
        Populate(_store.Current);
    }

    private void Populate(ServerSettings s)
    {
        Minimum.SelectedItem = s.MinimumLevel;
        Retention.Text = s.RetentionDays.ToString();
        Folder.Text = s.LogFolder;
        Debug.IsChecked = s.DebugMode;
        Contents.IsChecked = s.LogMessageContents;
        SaveContents.IsChecked = s.SaveMessageContents;
        Tray.IsChecked = s.MinimizeToTray;
        Minimized.IsChecked = s.StartMinimized;
        Confirm.IsChecked = s.ConfirmExit;
    }

    private void ContentsOff(object sender, RoutedEventArgs e)
    {
        if (SaveContents != null) SaveContents.IsChecked = false;
    }

    private ServerSettings Draft()
    {
        if (!int.TryParse(Retention.Text, out int days))
            throw new InvalidDataException("Use a whole number for log retention.");
        var s = _store.Current with
        {
            LogMessageContents = Contents.IsChecked == true,
            SaveMessageContents = Contents.IsChecked == true && SaveContents.IsChecked == true,
            MinimumLevel = (LogLevel)Minimum.SelectedItem,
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
        Directory.CreateDirectory(settings.LogFolder);
        _profiles.SavePreferences(settings);
        DialogResult = true;
    });

    private void ImportClick(object sender, RoutedEventArgs e) => Run(() =>
    {
        var picker = new OpenFileDialog { Filter = "Server settings|*.json" };
        if (picker.ShowDialog(this) != true) return;
        var imported = SettingsStore.Read(picker.FileName);
        // A backup must not silently enable recording on this machine.
        Populate(imported with { LogMessageContents = false, SaveMessageContents = false });
        Hint.Text = "Imported preferences. Message logging is off. Review the logging options before saving.";
    });

    private void ExportClick(object sender, RoutedEventArgs e) => Run(() =>
    {
        var settings = Draft();
        var picker = new SaveFileDialog { Filter = "Server settings|*.json", FileName = "MonsterCore-settings.json" };
        if (picker.ShowDialog(this) != true) return;
        _profiles.Export(picker.FileName, settings);
    });

    private void BrowseClick(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "Choose a log folder" };
        if (picker.ShowDialog(this) == true) Folder.Text = picker.FolderName;
    }

    private void DefaultsClick(object sender, RoutedEventArgs e)
    {
        Populate(new());
        Hint.Text = "Default app and logging preferences will apply when you save. Service settings are unchanged.";
    }
}
