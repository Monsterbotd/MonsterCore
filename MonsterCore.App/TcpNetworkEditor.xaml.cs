using System.IO;
using System.Windows.Controls;
using MonsterCore.Core.Hosting;

namespace MonsterCore.App;

public partial class TcpNetworkEditor : UserControl
{
    public TcpNetworkEditor() => InitializeComponent();

    public void Populate(ServerSettings settings)
    {
        var choices = ServerManager.GetBindings();
        if (!choices.Any(x => x.Address == settings.Address))
            choices.Add(new BindingChoice(settings.Address, $"Unavailable ({settings.Address})"));
        Adapter.ItemsSource = choices;
        Adapter.SelectedValue = settings.Address;
        Port.Text = settings.Port.ToString();
        Limit.Text = settings.MaxClients.ToString();
        Idle.Text = settings.IdleSeconds.ToString();
    }

    public ServerSettings Apply(ServerSettings settings)
    {
        if (Adapter.SelectedValue is not string address)
            throw new InvalidDataException("Choose a listening address.");
        if (!int.TryParse(Port.Text, out int port) || !int.TryParse(Limit.Text, out int limit)
            || !int.TryParse(Idle.Text, out int idle))
            throw new InvalidDataException("Use whole numbers for port, client limit and idle timeout.");
        return settings with { Address = address, Port = port, MaxClients = limit, IdleSeconds = idle };
    }
}
