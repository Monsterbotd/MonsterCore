using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace MonsterCore.Core.Hosting;

public static class PublicAddress
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(6), MaxResponseContentBufferSize = 128 };

    public static bool IsIPv4(string? text) => IPAddress.TryParse(text, out var address)
        && address.AddressFamily == AddressFamily.InterNetwork && address.ToString() == text
        && !IPAddress.IsLoopback(address) && address.GetAddressBytes()[0] is > 0 and < 224
        && !MonsterCore.Networking.Tcp.AddressRules.IsPrivate(text!)
        && !IPNetwork.Parse("169.254.0.0/16").Contains(address)
        && !IPNetwork.Parse("100.64.0.0/10").Contains(address);

    public static async Task<string?> LookupAsync()
    {
        try
        {
            var result = (await Client.GetStringAsync("https://api.ipify.org/").ConfigureAwait(false)).Trim();
            return IsIPv4(result) ? result : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { return null; }
    }
}

public sealed record HostingSnapshot(ServerSettings Settings, string Scope, string? LocalEndpoint,
    string? PublicEndpoint, string Access, string Notice)
{
    public static HostingSnapshot Create(ServerSettings saved, ServerSettings? active, bool available,
        string? outgoing, string externalPort, bool pending, string? error, bool waiting)
    {
        var settings = active ?? saved;
        bool live = active != null && available && error == null && !waiting;
        var local = live && settings.Address != "0.0.0.0" ? $"{settings.Address}:{settings.Port}" : null;
        int port = settings.Port;
        bool valid = string.IsNullOrWhiteSpace(externalPort) ||
            (int.TryParse(externalPort, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1 and <= 65535);
        var internet = live && settings.Hosting == HostingMode.Public && settings.Security is { LocalTest: false }
            && valid && PublicAddress.IsIPv4(outgoing) ? $"{outgoing}:{port}" : null;

        var access = error != null ? "Listener error" : waiting ? "Waiting for retry" : active == null ? "Stopped"
            : !available ? "Address unavailable" : settings.Address == "127.0.0.1" ? "This PC only"
            : settings.Hosting == HostingMode.Lan ? "Private subnet only" : "Listening · inbound unverified";
        var notes = new List<string>();
        if (error != null) notes.Add(error);
        if (!available) notes.Add("The configured address is missing. Check the adapter in Network settings.");
        if (pending) notes.Add($"Restart to apply saved settings ({saved.HostingLabel}, {saved.Address}:{saved.Port}).");
        if (settings.HostingLabel == "Legacy") notes.Add("Legacy binding has no automatic LAN restriction. Review the listening address.");
        if (settings.Address != "127.0.0.1" && settings.Security == null)
            notes.Add("Plain TCP has no encryption or client authentication.");
        if (settings.Hosting == HostingMode.Public)
        {
            if (settings.Security == null || !settings.Security.Clients().Intersect(saved.AuthorizedClients(), StringComparer.OrdinalIgnoreCase).Any())
            {
                internet = null;
                notes.Add("No client certificates currently have access.");
            }
            if (!valid) notes.Add("Enter an external port from 1 to 65535 or leave it blank.");
            notes.Add("Inbound internet access is unverified. Check firewall rules, port mapping and certificate names before sharing.");
        }
        return new(settings, active == null ? "Saved settings" : "Live settings", local, internet, access, string.Join(" ", notes));
    }
}

public sealed record HostingReadiness(IReadOnlyList<string> Issues)
{
    public static HostingReadiness Check(ServerSettings saved, IReadOnlyList<BindingChoice> bindings, bool pendingRestart)
    {
        var issues = new List<string>();
        try
        {
            saved.Validate();
            if (!bindings.Any(binding => binding.Address == saved.Address))
                issues.Add($"Saved address {saved.Address} is unavailable. Select an adapter in Configure > Network.");
            else if (saved.Hosting == HostingMode.Lan)
                ServerManager.LanRules(saved, bindings);

            if (saved.Hosting == HostingMode.Public && !saved.AuthorizedClients().Any())
                issues.Add("No client certificates are authorized in the saved profile. Review allowed certificates in Configure > Network or restore access in Security.");
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException)
        {
            issues.Add($"Review Configure > Network. {ex.Message}");
        }

        if (saved.HostingLabel == "Legacy")
            issues.Add("This legacy binding has no automatic LAN restriction. Review the hosting mode in Configure > Network.");
        if (pendingRestart)
            issues.Add("Restart the service to apply its saved network settings.");

        return new(issues.AsReadOnly());
    }
}
