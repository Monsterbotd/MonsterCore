using System.Windows.Controls;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using System.IO;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using MonsterCore.Core.Hosting;

namespace MonsterCore.App;

public partial class MainWindow : Window
{
    private readonly TcpProfiles _profiles;
    private TcpProfile _selected;
    private ServerManager _serverManager => _selected.Server;
    private SettingsStore _store => _selected.Store;
    private ServerSettings AppSettings => _profiles.Primary.Store.Current;
    private readonly ObservableCollection<ServiceRow> _rows = [];
    private readonly Dictionary<TcpProfile, (string Port, string Limit, string Idle)> _sessionFields = [];
    private readonly ServiceManager _services;
    private readonly ObservableCollection<ClientRow> _connections = new();
    private readonly DispatcherTimer _uiTimer;
    private const string MascotBlinkClip = "MonsterCore_icon_blink.gif";
    private const int MascotBlinkInterval = 10_000;
    private const int MascotIdleAnimationInterval = 30_000;
    private static readonly string[] MascotIdleClips =
    [
        "MonsterCore_icon_bar_light_pingpong.gif",
        "MonsterCore_icon_eye_grow.gif",
        "MonsterCore_icon_eye_shrink.gif"
    ];
    private MascotAnimator? _mascot;
    private HashSet<(string Id, DateTimeOffset? StartedAt)>? _mascotListeners;
    private long _nextMascotBlink = Environment.TickCount64 + MascotBlinkInterval;
    private long _nextMascotIdleAnimation = Environment.TickCount64 + MascotBlinkInterval / 2;
    private int _nextMascotIdleClip;

    private readonly DiagnosticLog _log;
    private readonly ILogger<MainWindow> _logger;
    private long _revision = -1;

    private System.Windows.Forms.NotifyIcon? _tray;
    private bool _applying;

    private readonly ServiceCatalog _catalog;
    private TcpConfigurationWindow? _configuration;

    public MainWindow(TcpProfiles profiles, ServiceManager services, ServiceCatalog catalog, DiagnosticLog log, ILogger<MainWindow> logger)
    {
        _catalog = catalog;
        _profiles = profiles;
        _selected = profiles.Primary;
        _log = log;
        _logger = logger;
        InitializeComponent();
        _mascot = new(MascotIcon);
        _services = services;
        var version = typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        VersionText.Text = $"MonsterCore    v{version?.Split('+')[0]}";
        LevelFilter.ItemsSource = new[] { "All levels", "Trace", "Debug", "Information", "Warning", "Error", "Critical" };
        LevelFilter.SelectedIndex = 0;
        foreach (var profile in profiles.All) _rows.Add(new ServiceRow(profile, this));
        ServiceList.ItemsSource = _rows;
        ServiceList.SelectedIndex = 0;
        UpdateServerFilter();

        ConnectionsGrid.ItemsSource = _connections;
        ApplyAppSettings();
        ApplySettings();
        UpdateDashboardLayout();
        Loaded += OnFirstLoad;

        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _uiTimer.Tick += MonitorServices;
        _uiTimer.Start();

        _logger.LogInformation("MonsterCore UI started. Local IPv4: {IP}", LocalIpText.Text);
        RefreshStatus();
    }

    private async void MonitorServices(object? sender, EventArgs e)
    {
        if (_closing || !StartStopButton.IsEnabled) return;
        bool waiting = _selected.Recovery.Waiting;
        bool busy = false;
        try
        {
            var check = _profiles.CheckRecoveryAsync();
            if (!check.IsCompleted)
            {
                busy = true;
                SetBusy(true);
            }
            await check;
            if (Environment.TickCount64 >= _nextHistorySave)
            {
                _nextHistorySave = Environment.TickCount64 + 15000;
                foreach (var profile in _profiles.All) profile.FlushConnections();
            }
            if (waiting && _serverManager.ActiveSettings is { } restored)
            {
                SyncNetworkFields(restored);
                ResetRates();
            }
        }
        catch (Exception ex) { _logger.LogError(ex, "Service recovery check failed"); }
        finally
        {
            if (busy) SetBusy(false);
            else RefreshStatus();
        }
    }

    private void SyncNetworkFields(ServerSettings s)
    {
        PortTextBox.Text = s.Port.ToString();
        LimitBox.Text = s.MaxClients.ToString();
        IdleBox.Text = s.EffectiveIdle.ToString();
        LocalIpText.Text = s.Address == "0.0.0.0" ? ServerManager.GetPrimaryLocalIpv4Address() : s.Address;
        LocalIpText.ToolTip = $"Listener address: {s.Address}";
    }

    private void ApplySettings(bool syncNetwork = true)
    {
        var s = _store.Current;
        NameText.Text = s.Name;
        UpdateTitle();
        Subtitle.Text = $"{(s.Description.Length == 0 ? "Local server management" : s.Description)}";
        Subtitle.ToolTip = Subtitle.Text;
        if (syncNetwork) SyncNetworkFields(_selected.SessionSettings ?? s);
    }

    private void ApplyAppSettings()
    {
        var s = AppSettings;
        _applying = true;
        _log.Configure(s);
        DebugToggle.IsChecked = s.DebugMode;
        _applying = false;
    }

    private async void OnFirstLoad(object sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstLoad;
        if (_store.Warning is string warning)
        {
            _logger.LogWarning("{Warning}", warning);
            MessageBox.Show(this, warning, "Settings recovery", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var warnings = _profiles.Warnings.ToList();
        IsEnabled = false;
        StartStopButton.IsEnabled = false;
        try
        {
            var results = await _profiles.RunAllAsync(ServerAction.Start, autoStartOnly: true);
            warnings.AddRange(Errors(results));
        }
        finally
        {
            IsEnabled = StartStopButton.IsEnabled = true;
            RefreshStatus();
        }
        if (warnings.Count != 0)
        {
            var message = string.Join(Environment.NewLine, warnings);
            _logger.LogWarning("{Warnings}", message);
            MessageBox.Show(this, message, "Service startup", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        else if (AppSettings.StartMinimized) WindowState = WindowState.Minimized;
    }

    private void SettingsClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow(_profiles) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        ApplyAppSettings();
        RefreshLog();
        _logger.LogInformation("Saved application and logging preferences");
        RefreshStatus();
    }

    private void AddService(object sender, RoutedEventArgs e)
    {
        var wizard = new ServiceWizard(_catalog, _profiles) { Owner = this };
        if (wizard.ShowDialog() != true || wizard.Created is not { } created) return;
        var row = new ServiceRow(created, this);
        _rows.Add(row);
        ServiceList.SelectedItem = row;
        ServiceList.ScrollIntoView(row);
        created.Logger.LogInformation("Created TCP service {Server}", created.Store.Current.Name);
        UpdateServerFilter();
        RefreshStatus();
    }

    private void ConfigureService(object sender, RoutedEventArgs e)
    {
        var profile = _selected;
        var previous = profile.Store.Current;
        _configuration = new TcpConfigurationWindow(_profiles, profile) { Owner = this };
        try { if (_configuration.ShowDialog() != true) return; }
        finally { _configuration = null; }
        bool networkChanged = !previous.HasSameNetwork(profile.Store.Current);
        if (networkChanged) _sessionFields.Remove(profile);
        ApplySettings(networkChanged);
        profile.Logger.LogInformation("Saved settings for {Server}", profile.Store.Current.Name);
        UpdateServerFilter();
        RefreshStatus();
    }

    private void SelectService(object sender, SelectionChangedEventArgs e)
    {
        if (ServiceList.SelectedItem is not ServiceRow row || row.Profile == _selected) return;
        if (!_serverManager.IsRunning)
            _sessionFields[_selected] = (PortTextBox.Text, LimitBox.Text, IdleBox.Text);
        _selected = row.Profile;
        ApplySettings();
        if (!_serverManager.IsRunning && _sessionFields.Remove(_selected, out var fields))
            (PortTextBox.Text, LimitBox.Text, IdleBox.Text) = fields;
        NetworkChart.Clear();
        _lastRx = _serverManager.Statistics.Received;
        _lastTx = _serverManager.Statistics.Sent;
        _rxRate = _txRate = 0;
        _lastNetwork = Stopwatch.GetTimestamp();
        RefreshStatus();
    }

    private void RemoveService(object sender, RoutedEventArgs e)
    {
        if (_serverManager.IsRunning || _selected == _profiles.Primary) return;
        if (MessageBox.Show(this, $"Remove {_store.Current.Name} and delete its saved settings?",
            "Remove TCP server", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        var row = (ServiceRow)ServiceList.SelectedItem;
        try { _profiles.Remove(row.Profile); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Remove failed"); return; }
        ServiceList.SelectedIndex = 0;
        _sessionFields.Remove(row.Profile);
        _rows.Remove(row);
        UpdateServerFilter();
        RefreshStatus();
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState != WindowState.Minimized || !AppSettings.MinimizeToTray || _closing) return;
        if (_tray == null)
        {
            _tray = new System.Windows.Forms.NotifyIcon
            {
                Text = "MonsterCore - double-click to restore",
                Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application
            };
            _tray.DoubleClick += (_, _) =>
            {
                _tray.Visible = false;
                Show();
                WindowState = WindowState.Normal;
                Activate();
            };
        }
        _tray.Visible = true;
        Hide();
    }

    private async void StartStopButton_Click(object sender, RoutedEventArgs e) => await ToggleServerAsync();

    private async void ToggleServiceRow(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ServiceRow row }) return;
        ServiceList.SelectedItem = row;
        await ToggleServerAsync();
    }

    private async void StartAllClick(object sender, RoutedEventArgs e) => await RunAllAsync(ServerAction.Start);
    private async void StopAllClick(object sender, RoutedEventArgs e) => await RunAllAsync(ServerAction.Stop);
    private async void RestartAllClick(object sender, RoutedEventArgs e) => await RunAllAsync(ServerAction.Restart);

    private static IEnumerable<string> Errors(IEnumerable<ServerResult> results) =>
        results.Where(r => r.Error != null && !r.Profile.Recovery.Waiting).Select(r => $"{r.Profile.Store.Current.Name}: {r.Error!.Message}");

    private ServerSettings SessionSettings(TcpProfile profile)
    {
        var saved = profile.Store.Current;
        (string Port, string Limit, string Idle) fields;
        if (profile == _selected) fields = (PortTextBox.Text, LimitBox.Text, IdleBox.Text);
        else if (!_sessionFields.TryGetValue(profile, out fields)) return saved;

        if (!int.TryParse(fields.Port, NumberStyles.None, CultureInfo.InvariantCulture, out int port) ||
            port is < 1 or > 65535)
            throw new InvalidDataException("Enter a TCP port between 1 and 65535.");
        if (!int.TryParse(fields.Limit, out int limit) || limit is < 1 or > 10000 ||
            !int.TryParse(fields.Idle, out int idle) || idle is < 0 or > 86400)
            throw new InvalidDataException("Enter 1 to 10,000 clients and 0 to 86,400 idle seconds.");
        return saved with { Port = port, MaxClients = limit, IdleSeconds = idle };
    }

    private void SetBusy(bool busy)
    {
        StartStopButton.IsEnabled = SettingsButton.IsEnabled = !busy;
        RefreshStatus();
    }

    private void ResetRates()
    {
        _lastRx = _lastTx = _rxRate = _txRate = 0;
        _lastNetwork = Stopwatch.GetTimestamp();
    }

    private async Task RunAllAsync(ServerAction action)
    {
        if (!StartStopButton.IsEnabled || _closing) return;
        int clients = _profiles.All.Sum(p => p.Server.ConnectionCount);
        if (action != ServerAction.Start && clients > 0 &&
            MessageBox.Show(this, $"{action} all running servers and disconnect {clients} client(s)?",
                $"{action} All", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        SetBusy(true);
        try
        {
            bool pending = _selected.PendingNetwork;
            var results = await _profiles.RunAllAsync(action, SessionSettings);
            foreach (var result in results)
            {
                if (result.Error == null) _sessionFields.Remove(result.Profile);
                if (result.Profile != _selected) continue;
                if (result.Error == null && action != ServerAction.Stop)
                {
                    SyncNetworkFields(_serverManager.ActiveSettings!);
                    ResetRates();
                }
                else if (!_serverManager.IsRunning && (pending || action == ServerAction.Restart))
                    SyncNetworkFields(_store.Current);
            }
            var errors = Errors(results).ToArray();
            _logger.LogInformation("{Action} All completed. {Succeeded} succeeded, {Waiting} waiting for recovery, {Failed} failed",
                action, results.Count(r => r.Error == null), results.Count(r => r.Profile.Recovery.Waiting), errors.Length);
            if (errors.Length > 0)
                MessageBox.Show(this, string.Join(Environment.NewLine, errors), $"{action} All — {errors.Length} failed",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "{Action} All failed", action);
            MessageBox.Show(this, ex.Message, $"{action} All", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { SetBusy(false); }
    }

    private async void RestartClick(object sender, RoutedEventArgs e)
    {
        if (!_serverManager.IsRunning) return;
        if (_serverManager.ConnectionCount > 0 && MessageBox.Show(this,
            $"Restart {_store.Current.Name} and disconnect {_serverManager.ConnectionCount} client(s)?",
            "Restart service", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await ToggleServerAsync(restart: true);
    }

    private async Task ToggleServerAsync(bool restart = false)
    {
        if (!StartStopButton.IsEnabled || _closing) return;
        SetBusy(true);

        try
        {
            if (restart)
            {
                await _profiles.RestartAsync(_selected);
                SyncNetworkFields(_serverManager.ActiveSettings!);
                ResetRates();
            }
            else if (_serverManager.IsRunning || _selected.Recovery.Waiting)
            {
                bool pending = _selected.PendingNetwork;
                await _profiles.StopAsync(_selected);
                if (pending) ApplySettings();
            }
            else
            {
                var settings = SessionSettings(_selected);
                await _profiles.StartAsync(_selected, settings);
                if (settings.Address == "0.0.0.0") LocalIpText.Text = ServerManager.GetPrimaryLocalIpv4Address();
                ResetRates();
            }
        }
        catch (Exception ex)
        {
            if (!_serverManager.IsRunning && restart) SyncNetworkFields(_store.Current);
            _selected.Logger.LogError(ex, "Server operation failed");
            if (!_selected.Recovery.Waiting) MessageBox.Show(ex.Message, "Server error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void DisconnectSelected_Click(object sender, RoutedEventArgs e)
    {
        if (ConnectionsGrid.SelectedItem is not ClientRow row) return;
        ConnectionsGrid.SelectedItem = null;
        _profiles.Disconnect(row.Key);
        RefreshStatus();
    }

    private void ClientSelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshClientTarget();

    private void RefreshClientTarget()
    {
        var row = ConnectionsGrid.SelectedItem as ClientRow;
        DisconnectButton.IsEnabled = row != null;
        ManageIdentity.IsEnabled = row?.Fingerprint != null;
        ClientTarget.Text = row == null ? "Select a connection to manage it."
            : $"{row.RemoteEndPoint}  →  {row.ServerName} (port {row.Port})";
        ClientTarget.ToolTip = ClientTarget.Text;
    }

    private void ClientFilterChanged(object sender, RoutedEventArgs e)
    {
        if (ConnectionsGrid == null) return;
        ConnectionsGrid.SelectedItem = null;
        if (ClientsPage.IsVisible) RefreshConnections();
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e)
    {
        _log.ClearView(LogList.Items.Cast<LogEntry>());
        RefreshLog();
    }

    private void DebugChanged(object sender, RoutedEventArgs e)
    {
        if (_applying) return;
        _log.DebugMode = DebugToggle.IsChecked == true;
        _logger.LogInformation("Debug mode: {Enabled}", _log.DebugMode);
        _logger.LogDebug("Detailed connection logging enabled");
        RefreshLog();
    }

    private sealed record ServerChoice(string Id, string Name);

    private void UpdateServerFilter()
    {
        Populate(ServerFilter, "All servers");
        Populate(ClientServerFilter, "All servers");
        Populate(SecurityService, "All services");

        void Populate(ComboBox filter, string label)
        {
            string id = filter.SelectedValue as string ?? "";
            var sources = _profiles.All.Select(p => new ServerChoice(p.Server.Id, p.Store.Current.Name))
                .Prepend(new ServerChoice("", label)).ToArray();
            filter.ItemsSource = sources;
            filter.SelectedItem = sources.FirstOrDefault(s => s.Id == id) ?? sources[0];
        }
    }

    private void FilterChanged(object sender, RoutedEventArgs e)
    {
        if (LogList != null) RefreshLog();
    }

    private void RefreshLog()
    {
        _revision = _log.Revision;
        var entries = _log.Snapshot(ServerFilter.SelectedValue is string { Length: > 0 } id ? id : null,
            LevelFilter.SelectedIndex <= 0 ? null : (LogLevel)(LevelFilter.SelectedIndex - 1), SearchBox.Text);
        if (SecurityOnly.IsChecked == true)
            entries = entries.Where(entry => entry.Message.StartsWith("[Security] ", StringComparison.Ordinal)).ToArray();
        LogCount.Text = $"{entries.Length} visible" + (!AppSettings.LogMessageContents ? "" :
            AppSettings.SaveMessageContents ? "  |  Messages saved" : "  |  Messages live only");
        EmptyLogs.Visibility = entries.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var selected = LogList.SelectedItems.Cast<LogEntry>().ToArray();
        LogList.ItemsSource = entries;
        foreach (var item in selected.Intersect(entries)) LogList.SelectedItems.Add(item);
        if (selected.Length == 0 && entries.Length > 0) LogList.ScrollIntoView(entries[^1]);
    }

    private void CopyLog(object sender, RoutedEventArgs e) => RunLogAction(() =>
    {
        var entries = LogList.SelectedItems.Count > 0 ? LogList.SelectedItems.Cast<LogEntry>() : LogList.Items.Cast<LogEntry>();
        // Exclude live-only messages from bulk clipboard copies unless explicitly selected.
        if (LogList.SelectedItems.Count == 0) entries = entries.Where(x => !x.LiveOnly);
        var text = string.Join(Environment.NewLine, entries.Select(x => x.Text));
        if (text.Length > 0) Clipboard.SetText(text);
    });

    private void OpenFolder(object sender, RoutedEventArgs e) => RunLogAction(() =>
    {
        Directory.CreateDirectory(_log.Folder);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_log.Folder) { UseShellExecute = true });
    });

    private void ExportLog(object sender, RoutedEventArgs e) => RunLogAction(() =>
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "Text report|*.txt", FileName = $"MonsterCore-{DateTime.Now:yyyyMMdd-HHmmss}.txt"
        };
        if (dialog.ShowDialog(this) != true) return;
        var profile = _profiles.All.FirstOrDefault(p => p.Server.Id == ServerFilter.SelectedValue as string);
        var summary = profile == null ? $"All logs | Servers={_profiles.All.Count}"
            : $"{profile.Store.Current.Name} | Running={profile.Server.IsRunning} Port={profile.Server.ActiveSettings?.Port ?? profile.Store.Current.Port} Clients={profile.Server.ConnectionCount}";
        _log.Export(dialog.FileName, summary, LogList.Items.Cast<LogEntry>());
    });

    private void RunLogAction(Action action)
    {
        try { action(); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Log action failed");
            MessageBox.Show(this, ex.Message, "Log error");
        }
    }

    private bool Aggregate => DashboardNav.IsChecked == true;
    private bool GlobalPage => Aggregate || ClientsNav.IsChecked == true || SecurityNav.IsChecked == true;
    private void UpdateTitle() => Title = GlobalPage || _store.Current.Name == "MonsterCore"
        ? "MonsterCore" : $"{_store.Current.Name} | MonsterCore";

    private void ManageServersClick(object sender, RoutedEventArgs e) => ServicesNav.IsChecked = true;

    private void UpdateDashboardLayout()
    {
        bool all = Aggregate;
        bool overview = OverviewNav.IsChecked == true;
        bool performance = PerformanceNav.IsChecked == true;
        var shared = all ? Visibility.Visible : Visibility.Collapsed;
        var single = all ? Visibility.Collapsed : Visibility.Visible;
        Dashboard.Visibility = all || overview || performance ? Visibility.Visible : Visibility.Collapsed;
        Totals.Visibility = all || overview ? Visibility.Visible : Visibility.Collapsed;
        PerformanceTotals.Visibility = performance ? Visibility.Visible : Visibility.Collapsed;
        CPUValue.Visibility = RAMValue.Visibility = InValue.Visibility = OutValue.Visibility =
            performance ? Visibility.Collapsed : Visibility.Visible;
        ServicePicker.Visibility = overview || performance || HostingNav.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (overview || performance) HostScope.Text = "";
        ControlsPanel.Visibility = overview ? Visibility.Visible : Visibility.Collapsed;
        Range.Visibility = all || performance ? Visibility.Visible : Visibility.Collapsed;
        RunningCard.Visibility = HealthPanel.Visibility = CombinedChart.Visibility = shared;
        UptimeCard.Visibility = NetworkChart.Visibility = single;
        ManageServers.Visibility = DashboardSubtitle.Visibility = GlobalPage ? Visibility.Visible : Visibility.Collapsed;
        SelectedHeading.Visibility = SelectedAddress.Visibility = GlobalPage ? Visibility.Collapsed : Visibility.Visible;
        StartStopButton.Visibility = GlobalPage || ServicesNav.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
        DashboardSubtitle.Text = all ? "All TCP servers   /   Totals since MonsterCore opened" : SecurityNav.IsChecked == true ? "Access and client identities" : "Live TCP connections across servers";
        ClientsCard.Margin = new Thickness(all ? 6 : 0, 0, 6, 0);
        TrafficHeading.Text = all ? "Combined network traffic" : performance ? "Selected server traffic" : "Network traffic";
        UpdateTitle();
    }

    private void PageChanged(object sender, RoutedEventArgs e)
    {
        if (Dashboard == null) return;
        var selected = (RadioButton)sender;
        PageTitle.Text = selected.Content.ToString();
        UpdateDashboardLayout();
        HostingPage.Visibility = selected == HostingNav ? Visibility.Visible : Visibility.Collapsed;
        ResetHosting();
        ServicesPage.Visibility = selected == ServicesNav ? Visibility.Visible : Visibility.Collapsed;
        SecurityPage.Visibility = selected == SecurityNav ? Visibility.Visible : Visibility.Collapsed;
        ClientsPage.Visibility = selected == ClientsNav ? Visibility.Visible : Visibility.Collapsed;
        LogsPage.Visibility = selected == LogsNav ? Visibility.Visible : Visibility.Collapsed;
        UpdateRange();
        RefreshStatus();
        if (selected == LogsNav) RefreshLog();
        if (selected != ClientsNav) ConnectionsGrid.SelectedItem = null;
        if (_mascot is { CanPlayNavigation: true } && IsActive) PlayMascot("MonsterCore_icon_look.gif");
    }

    private void RangeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NetworkChart != null) UpdateRange();
    }

    private void UpdateRange()
    {
        int seconds = Aggregate || PerformanceNav.IsChecked == true ? Range.SelectedIndex switch
        {
            1 => 300, 2 => 600, _ => 60
        } : 60;
        foreach (var chart in new[] { CPUChart, RAMChart, NetworkChart, CombinedChart })
        {
            chart.Seconds = seconds;
            chart.InvalidateVisual();
        }
        if (!Aggregate) ShowStatistics();
    }

    private void ShowStatistics()
    {
        var stats = _serverManager.Statistics;
        StatsText.Text = PerformanceNav.IsChecked == true
            ? "CPU and memory cover the MonsterCore app. Traffic is for the selected server."
            : $"Last 60 seconds     /     Accepted {stats.Total}      Peak {stats.Peak}      Rejected {stats.Rejected}";
    }

    private readonly Stopwatch _historyTime = Stopwatch.StartNew();
    private long _lastRx, _lastTx;
    private long _lastNetwork = Stopwatch.GetTimestamp();
    private long _lastSample = Stopwatch.GetTimestamp();
    private TimeSpan? _lastCpu;
    private long _rxRate, _txRate;
    private readonly TrafficMeter _combinedMeter = new();
    private (double Received, double Sent) _combinedRate;

    private void RefreshMetrics(bool running, DashboardSnapshot snapshot)
    {
        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        double elapsed = Stopwatch.GetElapsedTime(_lastSample).TotalSeconds;
        bool sample = _lastCpu == null || elapsed >= 0.5;
        double time = _historyTime.Elapsed.TotalSeconds;
        if (sample)
        {
            double percent = 100 * (cpu - (_lastCpu ?? cpu)).TotalSeconds / (elapsed * Environment.ProcessorCount);
            double ram = process.WorkingSet64 / 1048576d;
            percent = Math.Clamp(percent, 0, 100);
            CPUValue.Text = $"{percent:F1}%";
            RAMValue.Text = $"{ram:F1} MiB";
            CPUChart.Add(time, percent);
            RAMChart.Add(time, ram);
            _combinedRate = _combinedMeter.Sample(snapshot.Totals, time);
            CombinedChart.Add(time, _combinedRate.Received, _combinedRate.Sent);
            _lastSample = Stopwatch.GetTimestamp();
            _lastCpu = cpu;
        }

        var stats = _serverManager.Statistics;
        double interval = Stopwatch.GetElapsedTime(_lastNetwork).TotalSeconds;
        if (!running) _rxRate = _txRate = 0;
        else if (interval >= 0.5)
        {
            _rxRate = (long)((stats.Received - _lastRx) / interval);
            _txRate = (long)((stats.Sent - _lastTx) / interval);
            _lastRx = stats.Received;
            _lastTx = stats.Sent;
            _lastNetwork = Stopwatch.GetTimestamp();
        }
        ReceivedTotal.Text = ClientRow.FormatBytes(Aggregate ? snapshot.Totals.Received : stats.Received);
        SentTotal.Text = ClientRow.FormatBytes(Aggregate ? snapshot.Totals.Sent : stats.Sent);
        var receiveRate = HistoryChart.Rate(Aggregate ? _combinedRate.Received : _rxRate);
        var sendRate = HistoryChart.Rate(Aggregate ? _combinedRate.Sent : _txRate);
        InValue.Text = $"Received  {receiveRate}";
        OutValue.Text = $"Sent  {sendRate}";
        if (PerformanceNav.IsChecked == true)
        {
            PerformanceReceived.Text = receiveRate;
            PerformanceSent.Text = sendRate;
        }
        if (sample) NetworkChart.Add(time, _rxRate, _txRate);
        if (Aggregate) ShowDashboard(snapshot);
        else ShowStatistics();
    }

    private void ShowGlobalStatus(DashboardSnapshot snapshot)
    {
        StatusText.Text = _profiles.All.Any(p => p.Recovery.Waiting) ? "Recovering" : snapshot.Running == 0 ? "All stopped"
            : snapshot.Running == snapshot.Servers ? "All running" : "Partially running";
        StatusDot.Fill = (Brush)FindResource(StatusText.Text == "Recovering" ? "StatusCaution"
            : snapshot.Running == 0 ? "UiMuted"
            : snapshot.Running == snapshot.Servers ? "StatusGood" : "StatusCaution");
    }

    private void ShowDashboard(DashboardSnapshot snapshot)
    {
        RunningTotal.Text = $"{snapshot.Running} / {snapshot.Servers}";
        var uptime = _historyTime.Elapsed;
        AppUptime.Text = $"{(int)uptime.TotalHours:00}:{uptime.Minutes:00}:{uptime.Seconds:00}";
        CapacityBar.Value = snapshot.Capacity == 0 ? 0 : 100d * snapshot.Clients / snapshot.Capacity;
        CapacityText.Text = snapshot.Capacity == 0 ? "Idle" : $"{snapshot.Clients} / {snapshot.Capacity}";
        StatsText.Text = $"Session totals     /     Accepted {snapshot.Totals.Accepted}      Rejected {snapshot.Totals.Rejected}";

        var issues = new List<string>();
        int recovering = _profiles.All.Count(p => p.Recovery.Waiting);
        if (recovering > 0) issues.Add($"{recovering} recovering");
        if (snapshot.FailedStarts > recovering) issues.Add($"{snapshot.FailedStarts - recovering} service failures");
        if (_profiles.Warnings.Count > 0 || _profiles.Primary.Store.Warning != null) issues.Add("Profile warning");
        if (_log.Status.Length > 0) issues.Add("Logging warning");
        if (snapshot.AtCapacity > 0) issues.Add($"{snapshot.AtCapacity} at client limit");
        if (snapshot.PendingRestarts > 0) issues.Add($"{snapshot.PendingRestarts} pending restart");
        HealthText.Text = issues.Count > 0 ? string.Join("  ·  ", issues)
            : snapshot.Running == 0 ? "Idle" : "No issues detected";
        HealthText.Foreground = (Brush)FindResource(issues.Count > 0 ? "StatusError"
            : snapshot.Running == 0 ? "UiMuted" : "StatusGood");
        HealthText.ToolTip = issues.Count == 0 ? "Checks startup, profile loading, client limits, pending changes and logging."
            : string.Join(Environment.NewLine, issues
                .Concat(_profiles.All.Where(p => p.StartError != null).Select(p => $"{p.Store.Current.Name}: {p.StartError}"))
                .Concat(_profiles.Warnings).Append(_profiles.Primary.Store.Warning).Append(_log.Status)
                .Where(s => !string.IsNullOrEmpty(s)));
    }

    private void RefreshService(int online)
    {
        foreach (var row in _rows) row.Refresh();
        ServiceSummary.Text = $"TCP servers    ·    {online} of {_profiles.All.Count} running";
        StartAllButton.IsEnabled = _profiles.All.Any(p => !p.Server.IsRunning && !p.Recovery.Waiting);
        StopAllButton.IsEnabled = online > 0 || _profiles.All.Any(p => p.Recovery.Waiting);
        RestartAllButton.IsEnabled = online > 0;
        ServiceName.Text = _store.Current.Name;
        var active = _selected.SessionSettings;
        bool running = _serverManager.IsRunning;
        var recovery = _selected.Recovery;
        RemoveButton.IsEnabled = !running && !recovery.Waiting && _selected != _profiles.Primary && StartStopButton.IsEnabled;
        ServiceState.Text = ServiceStatus(_selected);
        ServiceState.Foreground = ServiceTint(_selected);
        RestartButton.IsEnabled = running && StartStopButton.IsEnabled;
        ServiceEndpoint.Text = $"{active?.Address ?? _store.Current.Address}:{active?.Port.ToString() ?? PortTextBox.Text}";
        ServiceClients.Text = $"{_serverManager.ConnectionCount} / {active?.MaxClients.ToString() ?? LimitBox.Text}";
        string idle = active?.EffectiveIdle.ToString() ?? IdleBox.Text;
        if (idle == "0" && !running && _store.Current.Hosting == HostingMode.Public) idle = "300";
        ServiceTimeout.Text = idle == "0" ? "Off" : $"{idle} s";
        ServiceAuto.Text = _store.Current.AutoStart ? "On" : "Off";
        ServiceHint.Text = recovery.Waiting ? $"Retry {recovery.AttemptsUsed + 1} of {_store.Current.Recovery!.Attempts} in {recovery.SecondsRemaining}s. {_selected.StartError}"
            : recovery.Exhausted ? $"Retry limit reached. Start manually to try again. {_selected.StartError}"
            : !running && _selected.StartError != null ? _selected.StartError
            : _selected.PendingNetwork ? $"Restart to apply saved network settings ({_store.Current.Address}:{_store.Current.Port})."
            : running ? "Restarting disconnects all clients and resets session counters."
            : "Start uses the session controls on Overview. Use Configure to save defaults.";
    }

    private void RefreshStatus()
    {
        _configuration?.RefreshLiveStatus();
        FileStatus.Text = _log.Status;
        if (LogsPage.IsVisible && _revision != _log.Revision) RefreshLog();
        bool running = _serverManager.IsRunning;
        bool waiting = _selected.Recovery.Waiting;
        StatusText.Text = waiting ? "Recovering" : running ? "Online" : "Offline";
        StatusDot.Fill = ServiceTint(_selected);
        StartStopButton.Background = (Brush)FindResource(running || waiting ? "StatusError" : "UiGreen");
        StartStopButton.Content = waiting ? "Cancel retry" : running ? "Stop Server" : "Start Server";
        PortTextBox.IsEnabled = LimitBox.IsEnabled = IdleBox.IsEnabled = !running && !waiting && StartStopButton.IsEnabled;
        var snapshot = _profiles.Dashboard();
        RefreshMascot(snapshot);
        if (GlobalPage) ShowGlobalStatus(snapshot);
        RefreshService(snapshot.Running);
        RefreshMetrics(running, snapshot);
        ConnectionCountText.Text = (Aggregate ? snapshot.Clients : _serverManager.ConnectionCount).ToString(CultureInfo.InvariantCulture);

        if (running && _serverManager.StartedAt is DateTimeOffset started)
        {
            TimeSpan uptime = DateTimeOffset.Now - started;
            UptimeText.Text = $"{(int)uptime.TotalHours:00}:{uptime.Minutes:00}:{uptime.Seconds:00}";
        }
        else
        {
            UptimeText.Text = "00:00:00";
        }

        if (ClientsPage.IsVisible) RefreshConnections();
        if (SecurityPage.IsVisible) RefreshSecurity();
        if (HostingPage.IsVisible) RefreshHosting();
    }

    private void PreviewMascot(object sender, RoutedEventArgs e) => PlayMascot("MonsterCore_Icon_all.gif");

    private void PreviewMascotClip(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string file }) PlayMascot(file);
    }

    private void RefreshMascot(DashboardSnapshot snapshot)
    {
        if (_mascot == null || _closing) return;
        _mascot.SetFailed(snapshot.FailedStarts > 0);
        var listeners = _profiles.All
            .Select(profile => (profile.Server.Id, profile.Server.StartedAt))
            .Where(listener => listener.StartedAt.HasValue)
            .ToHashSet();
        bool listenerStarted = _mascotListeners != null && !listeners.IsSubsetOf(_mascotListeners);
        bool listenerStopped = listeners.Count < _mascotListeners?.Count;
        _mascotListeners = listeners;
        long now = Environment.TickCount64;
        bool blinkDue = now >= _nextMascotBlink;
        if (blinkDue) _nextMascotBlink = now + MascotBlinkInterval - (now - _nextMascotBlink) % MascotBlinkInterval;
        if (!IsActive) return;
        if (listenerStarted)
        {
            PlayMascot("MonsterCore_icon_bar_light_filling.gif", allowWhileFailed: true);
            return;
        }
        if (snapshot.FailedStarts > 0) return;
        if (listenerStopped) PlayMascot("MonsterCore_icon_lights.gif");
        else if (blinkDue && !_mascot.IsPlaying) PlayMascot(MascotBlinkClip);
        else if (now >= _nextMascotIdleAnimation && !_mascot.IsPlaying)
        {
            PlayMascot(MascotIdleClips[_nextMascotIdleClip]);
            _nextMascotIdleClip = (_nextMascotIdleClip + 1) % MascotIdleClips.Length;
            _nextMascotIdleAnimation = now + MascotIdleAnimationInterval;
        }
    }

    private async void PlayMascot(string file, bool allowWhileFailed = false)
    {
        if (_mascot == null || _closing) return;
        try { await _mascot.PlayAsync(file, file == MascotBlinkClip, allowWhileFailed); }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException or System.Runtime.InteropServices.ExternalException)
        {
            _mascot = null;
            _logger.LogWarning(ex, "MonsterCore icon animation unavailable");
        }
    }

    private void RefreshConnections()
    {
        var id = ClientServerFilter.SelectedValue is string { Length: > 0 } value ? value : null;
        var latest = _profiles.Clients(id, ClientSearch.Text).ToDictionary(x => x.Key);
        var total = _profiles.All.Sum(p => p.Server.ConnectionCount);
        ClientCount.Text = $"{latest.Count} of {total} connections";
        EmptyClients.Text = total == 0 ? "No clients connected" : "No connections match these filters";
        EmptyClients.Visibility = latest.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (ConnectionsGrid.SelectedItem is ClientRow selected && !latest.ContainsKey(selected.Key))
            ConnectionsGrid.SelectedItem = null;
        if (latest.Count == 0)
        {
            if (_connections.Count > 0) _connections.Clear();
            return;
        }
        for (int i = _connections.Count - 1; i >= 0; i--)
        {
            var row = _connections[i];
            if (latest.Remove(row.Key, out var current)) row.Refresh(current);
            else _connections.RemoveAt(i);
        }
        foreach (var client in latest.Values) _connections.Add(new ClientRow(client));
        if (ConnectionsGrid.SelectedItem != null) RefreshClientTarget();
    }

    private long _nextHistorySave;
    private bool _closing;
    private bool _canClose;

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_canClose || e.Cancel) return;
        e.Cancel = true;
        if (_closing || !StartStopButton.IsEnabled) return;
        var running = _profiles.All.Where(p => p.Server.IsRunning).ToArray();
        if (AppSettings.ConfirmExit && running.Length > 0 &&
            MessageBox.Show(this, $"Stop {running.Length} server(s) and disconnect {running.Sum(p => p.Server.ConnectionCount)} client(s)?",
                "Close MonsterCore", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        _closing = true;
        _mascot?.Stop();
        _tray?.Dispose();
        IsEnabled = false;
        _uiTimer.Stop();
        _profiles.CancelAllRecovery();
        await Task.Yield();
        try { await _services.StopAllAsync(); }
        catch (Exception ex) { _logger.LogError(ex, "Shutdown failed"); }
        foreach (var profile in _profiles.All) profile.FlushConnections();
        _logger.LogInformation("Closing MonsterCore");
        _canClose = true;
        Close();
    }

    private static string ServiceStatus(TcpProfile profile) => profile.Recovery.Waiting
        ? $"Retry in {profile.Recovery.SecondsRemaining}s"
        : profile.Server.IsRunning ? "Running" : profile.StartError != null ? "Failed" : "Stopped";

    private Brush ServiceTint(TcpProfile profile) => (Brush)FindResource(profile.Recovery.Waiting ? "StatusCaution"
        : profile.Server.IsRunning ? "StatusGood" : profile.StartError != null ? "StatusError" : "UiMuted");

    private sealed class ServiceRow(TcpProfile profile, MainWindow window) : INotifyPropertyChanged
    {
        public TcpProfile Profile => profile;
        public string Name => profile.Store.Current.Name;
        public string Endpoint => $"{Settings.Address}:{Settings.Port}";
        private ServerSettings Settings => profile.SessionSettings ?? profile.Store.Current;
        public string Clients => profile.Server.ConnectionCount == 1 ? "1 client" : $"{profile.Server.ConnectionCount} clients";
        public string State => ServiceStatus(profile);
        public Brush Tint => window.ServiceTint(profile);
        public string ActionLabel => profile.Recovery.Waiting ? "Cancel retry" : profile.Server.IsRunning ? "Stop" : "Start";
        public string ActionName => $"{ActionLabel} {Name}";
        public Brush ActionTint => (Brush)window.FindResource(profile.Recovery.Waiting ? "StatusCaution"
            : profile.Server.IsRunning ? "StatusError" : "UiGreen");
        public event PropertyChangedEventHandler? PropertyChanged;
        public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    private sealed class ClientRow : INotifyPropertyChanged
    {
        public ClientRow(ClientSnapshot info)
        {
            Key = info.Key;
            Fingerprint = info.Fingerprint;
            Transport = info.Transport;
            Port = info.Port;
            RemoteEndPoint = info.RemoteEndPoint;
            ConnectedAt = info.ConnectedAt;
            Refresh(info);
        }

        public ClientKey Key { get; }
        public string? Fingerprint { get; }
        public string Transport { get; }
        public string Authentication => Fingerprint == null ? "Unauthenticated" : "Authenticated";
        public string Identity { get; private set; } = "";
        public string ServerName { get; private set; } = "";
        public int Port { get; }
        public string ShortId => Key.ClientId.ToString("N")[..8];
        public string RemoteEndPoint { get; }
        public DateTimeOffset ConnectedAt { get; }
        public string ConnectedAtText => ConnectedAt.LocalDateTime.ToString("HH:mm:ss");
        public long BytesReceived { get; private set; }
        public long BytesSent { get; private set; }
        public string BytesReceivedText => FormatBytes(BytesReceived);
        public string BytesSentText => FormatBytes(BytesSent);

        public event PropertyChangedEventHandler? PropertyChanged;

        public void Refresh(ClientSnapshot info)
        {
            if (Identity == info.Identity && ServerName == info.ServerName && BytesReceived == info.BytesReceived && BytesSent == info.BytesSent) return;
            Identity = info.Identity;
            ServerName = info.ServerName;
            BytesReceived = info.BytesReceived;
            BytesSent = info.BytesSent;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        }

        public static string FormatBytes(long bytes)
        {
            string[] units = ["B", "KB", "MB", "GB", "TB"];
            double value = bytes;
            int unit = 0;

            while (value >= 1024 && unit < units.Length - 1)
            {
                value /= 1024;
                unit++;
            }

            return $"{value:0.##} {units[unit]}";
        }
    }
}
