using Microsoft.Extensions.Logging;
using MonsterCore.Networking.Tcp;

namespace MonsterCore.Core.Hosting;

public enum ServerAction { Start, Stop, Restart }
public sealed record ServerResult(TcpProfile Profile, Exception? Error);

public sealed partial class TcpProfile(SettingsStore store, ServerManager server, ILogger logger)
{
    public ILogger Logger { get; } = logger;
    public SettingsStore Store { get; } = store;
    public ServerManager Server { get; } = server;
    public ServiceRecovery Recovery { get; } = new();
    public ServerSettings? SessionSettings => Server.ActiveSettings ?? Recovery.PendingSettings;
    public bool PendingNetwork { get; internal set; }
    public string? StartError { get; internal set; }
}

// Profile edits are made on the UI thread. Listener operations go through ServiceManager.
public sealed class TcpProfiles
{
    private readonly TimeProvider _clock;
    private readonly string _folder;
    private readonly Func<SettingsStore, string, ILogger> _logger;
    private readonly ServiceManager _services;
    private readonly ServiceCatalog _catalog;
    private readonly List<TcpProfile> _profiles = [];
    private readonly List<string> _warnings = [];
    private TrafficTotals _removed;

    public IEnumerable<ClientSnapshot> Clients(string? serverId = null, string search = "")
    {
        search = search.Trim();
        foreach (var profile in _profiles)
        {
            var server = profile.Server;
            if (serverId != null && server.Id != serverId) continue;
            var name = profile.Store.Current.Name;
            foreach (var client in server.Connections)
            {
                var snapshot = new ClientSnapshot(new(server.Id, client.Id), name, server.Port,
                    client.RemoteEndPoint, client.ConnectedAt, client.BytesReceived, client.BytesSent,
                    client.Fingerprint is string pin ? profile.Identity(pin).Label : "Unknown", client.Transport, client.Fingerprint);
                if (snapshot.Matches(search)) yield return snapshot;
            }
        }
    }

    public bool Disconnect(ClientKey key) => _profiles.Find(p => p.Server.Id == key.ServerId)
        ?.Server.DisconnectClient(key.ClientId) == true;

    public DashboardSnapshot Dashboard()
    {
        int running = 0, pending = 0, failed = 0, full = 0;
        long clients = 0, capacity = 0;
        var totals = _removed;
        foreach (var profile in _profiles)
        {
            var server = profile.Server;
            totals += server.LifetimeTotals;
            if (profile.StartError != null) failed++;
            if (!server.IsRunning) continue;
            running++;
            if (profile.PendingNetwork) pending++;
            var count = server.ConnectionCount;
            clients += count;
            if (server.ActiveSettings is { } active)
            {
                capacity += active.MaxClients;
                if (count >= active.MaxClients) full++;
            }
        }
        return new(_profiles.Count, running, clients, capacity, full, pending, failed, totals);
    }
    public IReadOnlyList<TcpProfile> All => _profiles;
    public IReadOnlyList<string> Warnings => _warnings;
    public TcpProfile Primary => _profiles[0];

    public TcpProfiles(SettingsStore primary, ServiceManager services, Func<SettingsStore, string, ILogger> logger,
        ServiceCatalog catalog, TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _catalog = catalog;
        _services = services;
        _logger = logger;
        _folder = Path.Combine(Path.GetDirectoryName(primary.FilePath)!, "Services");
        Register(primary, "tcp");
        try
        {
            if (!Directory.Exists(_folder)) return;
            foreach (var path in Directory.EnumerateFiles(_folder, "*.json").Order())
            {
                var id = Path.GetFileNameWithoutExtension(path);
                if (!Guid.TryParseExact(id, "N", out _)) continue;
                try
                {
                    var store = SettingsStore.OpenExisting(path);
                    Validate(store.Current);
                    Register(store, id);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
                {
                    _warnings.Add($"Skipped {path}. {ex.Message}");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _warnings.Add($"Cannot load services. {ex.Message}");
        }
    }

    private TcpProfile Register(SettingsStore store, string id)
    {
        var logger = _logger(store, id);
        var server = _catalog.Create<ServerManager>(ServiceCatalog.Tcp.Id, id, logger);
        var profile = new TcpProfile(store, server, logger);
        server.ClientConnected += profile.Track;
        profile.ApplyRevocations();
        _services.Register(server);
        _profiles.Add(profile);
        return profile;
    }

    public SettingsStore Draft()
    {
        var used = _profiles.SelectMany(p => new[] { p.Store.Current.Port, p.SessionSettings?.Port ?? 0 }).ToHashSet();
        int port = Enumerable.Range(42001, 65535 - 42000).Concat(Enumerable.Range(1024, 42001 - 1024))
            .FirstOrDefault(candidate => !used.Contains(candidate), 42001);
        int n = 2;
        while (_profiles.Any(p => p.Store.Current.Name.Equals($"TCP Server {n}", StringComparison.OrdinalIgnoreCase))) n++;
        return new SettingsStore(Path.Combine(_folder, $"{Guid.NewGuid():N}.json"),
            new ServerSettings { Name = $"TCP Server {n}", Address = "127.0.0.1", Port = port });
    }

    public void ValidateNew(ServerSettings settings) => Validate(settings);

    private void Validate(ServerSettings settings, TcpProfile? except = null)
    {
        settings.Validate();
        foreach (var p in _profiles)
        {
            if (p == except) continue;
            var saved = p.Store.Current;
            if (saved.Name.Equals(settings.Name, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a unique service name.");
            if (Conflicts(saved, settings) || p.SessionSettings is { } session && Conflicts(session, settings))
                throw new InvalidDataException($"Port {settings.Port} overlaps with {saved.Name}. Choose another port or address.");
        }
    }

    private static bool Conflicts(ServerSettings a, ServerSettings b) =>
        a.Port == b.Port && (a.Address == b.Address || a.Address == "0.0.0.0" || b.Address == "0.0.0.0");

    public void Export(string path, ServerSettings settings)
    {
        var destination = Path.GetFullPath(path);
        if (destination.Equals(Path.GetFullPath(Primary.Store.FilePath), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Path.GetDirectoryName(destination), Path.GetFullPath(_folder), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Export outside the active server profiles folder. Use Configure to edit a server.");
        SettingsStore.Write(destination, settings);
    }

    // The primary file still contains both sections for compatibility with 1.1.
    // Each editor can only replace its own section, including on import.
    private static ServerSettings WithTcpSettings(ServerSettings target, ServerSettings source) => target with
    {
        Identities = source.Identities,
        Name = source.Name, Description = source.Description, AutoStart = source.AutoStart, Recovery = source.Recovery, Security = source.Security, Access = source.Access,
        Limits = source.Limits, Hosting = source.Hosting, Address = source.Address, Port = source.Port, MaxClients = source.MaxClients, IdleSeconds = source.IdleSeconds
    };

    public void SavePreferences(ServerSettings preferences) =>
        Primary.Store.Save(WithTcpSettings(preferences, Primary.Store.Current));

    public void SaveService(TcpProfile profile, ServerSettings settings)
    {
        if (!_profiles.Contains(profile)) throw new InvalidOperationException("This service was removed.");
        Save(profile.Store, WithTcpSettings(profile.Store.Current, settings));
    }

    public TcpProfile Save(SettingsStore store, ServerSettings settings)
    {
        var match = _profiles.SingleOrDefault(p => p.Store == store);
        if (match == null && (Path.GetDirectoryName(store.FilePath) != _folder ||
            !Guid.TryParseExact(Path.GetFileNameWithoutExtension(store.FilePath), "N", out _) || File.Exists(store.FilePath)))
            throw new InvalidOperationException("Create a new service draft before saving.");
        Validate(settings, match);
        bool networkChanged = !store.Current.HasSameNetwork(settings);
        bool policyChanged = store.Current.Recovery != settings.Recovery;
        // Import names for new pins but never lift an existing revocation through an older draft.
        var known = (store.Current.Identities ?? []).ToDictionary(i => i.Fingerprint, StringComparer.OrdinalIgnoreCase);
        foreach (var imported in settings.Identities ?? [])
        {
            if (!known.TryGetValue(imported.Fingerprint, out var current))
                known.Add(imported.Fingerprint, imported with { LastConnected = null, Expires = null });
            else if (imported.Revoked)
                known[imported.Fingerprint] = current with { Revoked = true };
        }
        var pins = (settings.Security?.Clients() ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var kept = known.Values.Where(i => pins.Contains(i.Fingerprint)).ToArray();
        settings = settings with { Identities = kept.Length == 0 ? null : kept };
        store.Save(settings);
        var profile = match ?? Register(store, Path.GetFileNameWithoutExtension(store.FilePath));
        profile.ApplyRevocations();
        if (policyChanged || (networkChanged && !profile.Server.IsRunning))
        {
            CancelRecovery(profile);
            if (!profile.Server.IsRunning) profile.PendingNetwork = false;
        }
        // Saving a name or logging preference must not replace a temporary session override.
        if (networkChanged)
            profile.PendingNetwork = profile.Server.ActiveSettings is { } active && !active.HasSameNetwork(settings);
        return profile;
    }

    // A session may predate a rename. Keep only its network overrides.
    private static ServerSettings ResumeSettings(TcpProfile profile, ServerSettings session) =>
        profile.Store.Current with
        {
            Limits = session.Limits, Hosting = session.Hosting, Address = session.Address, Port = session.Port,
            MaxClients = session.MaxClients, IdleSeconds = session.IdleSeconds,
            Security = session.Security, Access = session.Access
        };

    public async Task RestartAsync(TcpProfile profile)
    {
        var active = profile.Server.ActiveSettings ?? throw new InvalidOperationException("Service is stopped.");
        var settings = profile.PendingNetwork ? profile.Store.Current : ResumeSettings(profile, active);
        try
        {
            Validate(settings, profile);
            await _services.RestartAsync(profile.Server.Id, settings);
            profile.Recovery.Reset();
            profile.PendingNetwork = false;
            profile.StartError = null;
        }
        catch (Exception ex)
        {
            profile.StartError = ex.Message;
            if (!profile.Server.IsRunning)
            {
                profile.PendingNetwork = false;
                profile.Recovery.Schedule(profile, settings, ex, _clock);
            }
            throw;
        }
    }

    public async Task StopAsync(TcpProfile profile)
    {
        CancelRecovery(profile);
        await _services.StopAsync(profile.Server.Id);
        profile.PendingNetwork = false;
        profile.StartError = null;
    }

    public async Task StartAsync(TcpProfile profile, ServerSettings settings)
    {
        CancelRecovery(profile);
        try
        {
            // Session overrides cannot replace the saved authentication policy.
            settings = settings with { Security = profile.Store.Current.Security, Access = profile.Store.Current.Access };
            Validate(settings, profile);
            await _services.StartAsync(profile.Server.Id, settings);
            profile.PendingNetwork = false;
            profile.StartError = null;
        }
        catch (Exception ex)
        {
            if (!profile.Server.IsRunning) profile.Recovery.Schedule(profile, settings, ex, _clock);
            else profile.StartError = ex.Message;
            throw;
        }
    }

    private static void CancelRecovery(TcpProfile profile)
    {
        if (profile.Recovery.Waiting) profile.Logger.LogInformation("Pending recovery cancelled");
        if (profile.Recovery.Waiting || profile.Recovery.Exhausted) profile.StartError = null;
        profile.Recovery.Reset();
    }

    public void CancelAllRecovery()
    {
        foreach (var profile in _profiles) CancelRecovery(profile);
    }

    // Called from the same serialized lifecycle loop as manual commands.
    public async Task CheckRecoveryAsync()
    {
        foreach (var profile in _profiles)
        {
            var server = profile.Server;
            var recovery = profile.Recovery;
            if (server.ListenerFailure is { } failure && server.ActiveSettings is { } active)
            {
                await _services.StopAsync(server.Id);
                recovery.Schedule(profile, active, failure, _clock);
                if (!recovery.Waiting) profile.PendingNetwork = false;
                continue;
            }
            if (!recovery.Due(_clock, profile)) continue;
            var settings = ResumeSettings(profile, recovery.TakeRetry());
            profile.Logger.LogInformation("Starting recovery attempt {Attempt}", recovery.AttemptsUsed);
            try
            {
                Validate(settings, profile);
                await _services.StartAsync(server.Id, settings);
                profile.StartError = null;
                recovery.Started(_clock);
                profile.Logger.LogInformation("Recovery succeeded on attempt {Attempt}", recovery.AttemptsUsed);
            }
            catch (Exception ex)
            {
                recovery.Schedule(profile, settings, ex, _clock);
                if (!recovery.Waiting) profile.PendingNetwork = false;
            }
        }
    }

    // Take a snapshot before awaiting. A failure on one listener must not skip the rest.
    public async Task<IReadOnlyList<ServerResult>> RunAllAsync(ServerAction action,
        Func<TcpProfile, ServerSettings>? startSettings = null, bool autoStartOnly = false)
    {
        var targets = _profiles.Where(p => action == ServerAction.Start
            ? !p.Server.IsRunning && !p.Recovery.Waiting && (!autoStartOnly || p.Store.Current.AutoStart)
            : p.Server.IsRunning || (action == ServerAction.Stop && p.Recovery.Waiting)).ToArray();
        var results = new List<ServerResult>(targets.Length);
        foreach (var profile in targets)
        {
            try
            {
                switch (action)
                {
                    case ServerAction.Start:
                        await StartAsync(profile, startSettings?.Invoke(profile) ?? profile.Store.Current);
                        break;
                    case ServerAction.Stop:
                        await StopAsync(profile);
                        break;
                    case ServerAction.Restart:
                        await RestartAsync(profile);
                        break;
                    default: throw new ArgumentOutOfRangeException(nameof(action));
                }
                results.Add(new(profile, null));
            }
            catch (Exception ex)
            {
                if (action == ServerAction.Start) profile.StartError = ex.Message;
                profile.Logger.LogError(ex, "{Action} failed for {Name}", action, profile.Store.Current.Name);
                results.Add(new(profile, ex));
            }
        }
        return results;
    }

    public void Remove(TcpProfile profile)
    {
        if (profile == Primary || !_profiles.Contains(profile))
            throw new InvalidOperationException("Only additional TCP services can be removed.");
        _services.RemoveStopped(profile.Server.Id, profile.Store.Delete);
        CancelRecovery(profile);
        _removed += profile.Server.LifetimeTotals;
        _profiles.Remove(profile);
    }
}
