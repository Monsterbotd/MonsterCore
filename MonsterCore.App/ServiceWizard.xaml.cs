using System.IO;
using System.Windows;
using System.Windows.Media;
using MonsterCore.Core.Hosting;

namespace MonsterCore.App;

public partial class ServiceWizard : Window
{
    private enum Step { Details, Network, Review }
    private readonly TcpProfiles _profiles;
    private readonly SettingsStore _draft;
    private Step _step;
    private ServerSettings? _reviewed;
    public TcpProfile? Created { get; private set; }

    public ServiceWizard(ServiceCatalog catalog, TcpProfiles profiles)
    {
        InitializeComponent();
        _profiles = profiles;
        _draft = profiles.Draft();
        // Only list registered types with an editor in this build.
        TypePicker.ItemsSource = catalog.Types.Where(type => type.Id == ServiceCatalog.Tcp.Id);
        TypePicker.SelectedIndex = 0;
        ServiceName.Text = _draft.Current.Name;
        Network.Populate(_draft.Current);
        ShowStep(Step.Details);
    }

    private void ShowStep(Step step)
    {
        _step = step;
        ErrorText.Text = "";
        Progress.Text = $"ADD SERVICE    /    STEP {(int)step + 1} OF 3";
        Heading.Text = step switch
        {
            Step.Details => "Choose a service",
            Step.Network => "Configure the TCP listener",
            _ => "Review your service"
        };
        Details.Visibility = step == Step.Details ? Visibility.Visible : Visibility.Collapsed;
        Network.Visibility = step == Step.Network ? Visibility.Visible : Visibility.Collapsed;
        Review.Visibility = step == Step.Review ? Visibility.Visible : Visibility.Collapsed;
        Back.Visibility = step == Step.Details ? Visibility.Collapsed : Visibility.Visible;
        var inactive = (Brush)FindResource("UiDivider");
        NetworkBar.Background = step >= Step.Network ? Progress.Foreground : inactive;
        ReviewBar.Background = step == Step.Review ? Progress.Foreground : inactive;
        Next.Content = step switch { Step.Details => "Next", Step.Network => "Review", _ => "Create" };
        Scroller.ScrollToTop();
        if (step == Step.Details) ServiceName.Focus();
        else if (step == Step.Network) Network.Mode.Focus();
        else Next.Focus();
    }

    private void BackClick(object sender, RoutedEventArgs e) =>
        ShowStep(_step == Step.Review ? Step.Network : Step.Details);

    private ServerSettings ReadDetails() => _draft.Current with
    {
        Name = ServiceName.Text.Trim(),
        Description = Description.Text.Trim(),
        AutoStart = AutoStart.IsChecked == true
    };

    private void NextClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (TypePicker.SelectedItem is not ServiceType type || type.Id != ServiceCatalog.Tcp.Id)
                throw new InvalidDataException("Choose a supported service type.");
            switch (_step)
            {
                case Step.Details:
                    _profiles.ValidateNew(ReadDetails());
                    ShowStep(Step.Network);
                    break;
                case Step.Network:
                    var settings = Network.Apply(ReadDetails());
                    _profiles.ValidateNew(settings);
                    _reviewed = settings;
                    ReviewType.Text = type.DisplayName;
                    ReviewName.Text = settings.Name;
                    ReviewDescription.Text = settings.Description;
                    var idle = settings.EffectiveIdle == 0 ? "Off" : $"{settings.EffectiveIdle} seconds";
                    var startup = settings.AutoStart ? "When MonsterCore opens" : "Off";
                    Summary.Text = $"{settings.HostingLabel}  {settings.Address}:{settings.Port}\n{settings.MaxClients}\n{idle}\n{startup}";
                    Notice.Text = settings.Security != null ? "Mutual TLS required. Only authorized client certificates can connect."
                        : settings.Address == "127.0.0.1" ? "Only this PC can connect."
                        : "Other devices may be able to connect. Use this unencrypted TCP listener only on trusted networks.";
                    if (settings.EffectiveLimits is { } limits)
                        Notice.Text += $" Per IP: {limits.ClientsPerIp} clients, {limits.AttemptsPerMinute} attempts/min, {limits.ReceiveKiBPerSecond} KiB/s. Messages up to {limits.MessageKiB} KiB.";
                    if (settings.Access != null) Notice.Text += " IP restrictions apply.";
                    if (settings.Security is { } tls)
                        Notice.Text += $" {tls.Clients().Length} client certificate(s), {tls.FailureLimit} failures per IP per minute.";
                    ShowStep(Step.Review);
                    break;
                case Step.Review:
                    Created = _profiles.Save(_draft, _reviewed!);
                    DialogResult = true;
                    break;
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ErrorText.Text = ex.Message;
        }
    }
}
