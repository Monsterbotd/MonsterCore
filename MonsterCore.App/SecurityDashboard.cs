using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MonsterCore.Core.Hosting;

namespace MonsterCore.App;

public partial class MainWindow
{
    private sealed record IdentityRow(TcpProfile Profile, string Service, ClientIdentity Client, int Sessions, bool Pending)
    {
        // Include the time band in record equality so the grid refreshes at each threshold.
        public string ExpiryStatus { get; } = Client.Expires <= DateTimeOffset.UtcNow ? "Expired"
            : Client.Expires <= DateTimeOffset.UtcNow.AddDays(7) ? "Soon" : "Normal";
        public string Label => Client.Label;
        public string State => Client.Revoked ? "Revoked" : Pending ? "Pending" : "Allowed";
        public string Last => Client.LastConnected?.LocalDateTime.ToString("g") ?? "Never";
        public string Expiry => Client.Expires?.LocalDateTime.ToString("d") ?? "Unknown";
    }

    private bool _updatingIdentities;
    private IdentityRow[] _identities = [];

    private void RefreshSecurity()
    {
        var filter = SecurityService.SelectedValue as string;
        var profiles = _profiles.All.Where(p => string.IsNullOrEmpty(filter) || p.Server.Id == filter).ToArray();
        int tls = 0, plain = 0, protectedServers = 0, openServers = 0;
        var rows = new List<IdentityRow>();
        foreach (var profile in profiles)
        {
            var active = profile.Server.ActiveSettings;
            if (active != null)
            {
                if (active.Security != null) protectedServers++;
                else openServers++;
            }
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var connection in profile.Server.Connections)
            {
                if (connection.Fingerprint is not string pin) { plain++; continue; }
                tls++;
                counts[pin] = counts.GetValueOrDefault(pin) + 1;
            }
            var activePins = (active?.Security?.Clients() ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var client in profile.Identities)
                rows.Add(new(profile, profile.Store.Current.Name, client, counts.GetValueOrDefault(client.Fingerprint),
                    active != null && !activePins.Contains(client.Fingerprint)));
        }
        SetCount(TlsSessions, tls, "StatusGood");
        SetCount(PlainSessions, plain, "StatusCaution");
        SetCount(TlsFailures, profiles.Sum(p => p.Server.Security.Failed), "StatusError");
        var throttled = profiles.Sum(p => p.Server.Security.Throttled);
        var blocked = profiles.Sum(p => p.Server.Security.Denied);
        SetCount(IpDenials, throttled + blocked, "StatusCaution");
        IpDenials.ToolTip = $"{blocked} denied by address rules, {throttled} protection limit events";
        ServiceProtection.Text = $"{protectedServers} mutual TLS   /   {openServers} plain TCP   /   {profiles.Length - protectedServers - openServers} stopped";
        AccessSummary.Text = $"{rows.Count} configured   /   {rows.Count(r => r.Client.Revoked)} revoked";
        var notices = new List<string>();
        if (openServers > 0) notices.Add("Plain TCP has no authentication or encryption.");
        if (profiles.Any(p => p.PendingNetwork)) notices.Add("Restart pending for saved network changes.");
        var expired = rows.Count(r => !r.Client.Revoked && r.ExpiryStatus == "Expired");
        var expiring = rows.Count(r => !r.Client.Revoked && r.ExpiryStatus == "Soon");
        if (expired > 0) notices.Add($"Expired client certificates: {expired}.");
        if (expiring > 0) notices.Add($"Client certificates expiring within 7 days: {expiring}.");
        SecurityNotice.Text = notices.Count == 0 ? "Last connection and expiry are recorded after a successful sign-in." : string.Join("  ", notices);
        SecurityNotice.Foreground = (Brush)FindResource(notices.Count == 0 ? "UiMuted" : "StatusSoon");
        NoIdentities.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_identities.SequenceEqual(rows)) return;

        // A timer refresh must not discard a name being edited or move the action to another key.
        var selected = IdentityGrid.SelectedItem as IdentityRow;
        var draft = IdentityName.Text;
        _updatingIdentities = true;
        _identities = rows.ToArray();
        IdentityGrid.ItemsSource = _identities;
        IdentityGrid.SelectedItem = rows.FirstOrDefault(r => r.Profile == selected?.Profile &&
            r.Client.Fingerprint == selected?.Client.Fingerprint);
        _updatingIdentities = false;
        ShowIdentity();
        if (IdentityGrid.SelectedItem is IdentityRow current && current.Client.Name == selected?.Client.Name)
            IdentityName.Text = draft;
    }

    private void SecurityServiceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IdentityGrid != null && SecurityPage.IsVisible) RefreshSecurity();
    }

    private void IdentitySelected(object sender, SelectionChangedEventArgs e)
    {
        if (!_updatingIdentities && IdentityActions != null) ShowIdentity();
    }

    private void ShowIdentity()
    {
        var row = IdentityGrid.SelectedItem as IdentityRow;
        IdentityActions.IsEnabled = row != null;
        IdentityName.Text = row?.Client.Name ?? "";
        IdentityTarget.Text = row == null ? "Select a certificate to manage access." : $"{row.Client.Label}  ·  {row.Service}";
        IdentityTarget.ToolTip = row == null ? null : IdentityTarget.Text;
        IdentityPin.Text = row == null ? "" : $"SHA-256   {row.Client.Fingerprint}";
        IdentityPin.Visibility = row == null ? Visibility.Collapsed : Visibility.Visible;
        ChangeAccess.Content = row?.Client.Revoked == true ? "Restore access" : "Revoke access";
        ChangeAccess.Foreground = (Brush)FindResource(row?.Client.Revoked == true ? "UiGreen" : "StatusError");
    }

    private void OpenIdentity(object sender, RoutedEventArgs e)
    {
        if (ConnectionsGrid.SelectedItem is not ClientRow row || row.Fingerprint == null) return;
        SecurityService.SelectedValue = row.Key.ServerId;
        SecurityNav.IsChecked = true;
        RefreshSecurity();
        IdentityGrid.SelectedItem = _identities.FirstOrDefault(r => r.Profile.Server.Id == row.Key.ServerId &&
            r.Client.Fingerprint.Equals(row.Fingerprint, StringComparison.OrdinalIgnoreCase));
        if (IdentityGrid.SelectedItem != null) IdentityGrid.ScrollIntoView(IdentityGrid.SelectedItem);
    }

    private void SaveIdentity(object sender, RoutedEventArgs e) => EditIdentity(false);
    private void ToggleCertificate(object sender, RoutedEventArgs e) => EditIdentity(true);

    private void EditIdentity(bool access)
    {
        if (IdentityGrid.SelectedItem is not IdentityRow row) return;
        var client = row.Client;
        if (access)
        {
            var consequence = client.Revoked ? "This certificate will be allowed to reconnect if it meets the service's TLS and IP rules."
                : "All sessions using this certificate on this service will disconnect immediately. Reconnection will be blocked.";
            if (MessageBox.Show(this, $"{row.Service} / {client.Label}\nSHA-256: {client.Fingerprint}\n\n{consequence}",
                client.Revoked ? "Restore access?" : "Revoke access?", MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        }
        try
        {
            if (access) row.Profile.ChangeIdentity(client.Fingerprint, revoked: !client.Revoked);
            else row.Profile.ChangeIdentity(client.Fingerprint, name: IdentityName.Text);
            RefreshSecurity();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Client identity", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void SetCount(TextBlock target, long count, string color)
    {
        target.Text = count.ToString();
        target.Foreground = (Brush)FindResource(count == 0 ? "UiMuted" : color);
    }

    private void OpenSecurityLogs(object sender, RoutedEventArgs e) => ShowSecurityLogs(SecurityService.SelectedValue);

    private void ShowSecurityLogs(object filter)
    {
        ServerFilter.SelectedValue = filter;
        LevelFilter.SelectedIndex = 0;
        SearchBox.Clear();
        SecurityOnly.IsChecked = true;
        LogsNav.IsChecked = true;
    }
}
