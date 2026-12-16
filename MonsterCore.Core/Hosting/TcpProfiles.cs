using Microsoft.Extensions.Logging;
using MonsterCore.Networking.Tcp;

namespace MonsterCore.Core.Hosting;

public sealed class TcpProfile(SettingsStore store, ServerManager server)
{
    public SettingsStore Store { get; } = store;
    public ServerManager Server { get; } = server;
    public bool PendingNetwork { get; internal set; }
}

// Profile edits are made on the UI thread. Listener operations go through ServiceManager.
public sealed class TcpProfiles
{
    private readonly string _folder;
    private readonly Func<SettingsStore, ILogger> _logger;
    private readonly ServiceManager _services;
    private readonly List<TcpProfile> _profiles = [];
    private readonly List<string> _warnings = [];
    public IReadOnlyList<TcpProfile> All => _profiles;
    public IReadOnlyList<string> Warnings => _warnings;
    public TcpProfile Primary => _profiles[0];

    public TcpProfiles(SettingsStore primary, ServiceManager services, Func<SettingsStore, ILogger> logger)
    {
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
                    var settings = SettingsStore.Read(path);
                    Validate(settings);
                    Register(new SettingsStore(path, settings), id);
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
        var server = new ServerManager(new TcpServer(_logger(store)), id);
        var profile = new TcpProfile(store, server);
        _services.Register(server);
        _profiles.Add(profile);
        return profile;
    }

    public SettingsStore Draft()
    {
        var used = _profiles.SelectMany(p => new[] { p.Store.Current.Port, p.Server.ActiveSettings?.Port ?? 0 }).ToHashSet();
        int port = Enumerable.Range(42001, 65535 - 42000).Concat(Enumerable.Range(1024, 42001 - 1024))
            .FirstOrDefault(candidate => !used.Contains(candidate), 42001);
        int n = 2;
        while (_profiles.Any(p => p.Store.Current.Name.Equals($"TCP Server {n}", StringComparison.OrdinalIgnoreCase))) n++;
        return new SettingsStore(Path.Combine(_folder, $"{Guid.NewGuid():N}.json"),
            new ServerSettings { Name = $"TCP Server {n}", Address = "127.0.0.1", Port = port });
    }

    private void Validate(ServerSettings settings, TcpProfile? except = null)
    {
        settings.Validate();
        foreach (var p in _profiles)
        {
            if (p == except) continue;
            var saved = p.Store.Current;
            if (saved.Name.Equals(settings.Name, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a unique service name.");
            if (Conflicts(saved, settings) || p.Server.ActiveSettings is { } active && Conflicts(active, settings))
                throw new InvalidDataException($"Port {settings.Port} overlaps with {saved.Name}. Choose another port or address.");
        }
    }

    private static bool Conflicts(ServerSettings a, ServerSettings b) =>
        a.Port == b.Port && (a.Address == b.Address || a.Address == "0.0.0.0" || b.Address == "0.0.0.0");

    public TcpProfile Save(SettingsStore store, ServerSettings settings)
    {
        var match = _profiles.SingleOrDefault(p => p.Store == store);
        if (match == null && (Path.GetDirectoryName(store.FilePath) != _folder ||
            !Guid.TryParseExact(Path.GetFileNameWithoutExtension(store.FilePath), "N", out _) || File.Exists(store.FilePath)))
            throw new InvalidOperationException("Create a new service draft before saving.");
        Validate(settings, match);
        store.Save(settings);
        var profile = match ?? Register(store, Path.GetFileNameWithoutExtension(store.FilePath));
        profile.PendingNetwork = profile.Server.ActiveSettings is { } active &&
            (active.Address != settings.Address || active.Port != settings.Port ||
             active.MaxClients != settings.MaxClients || active.IdleSeconds != settings.IdleSeconds);
        return profile;
    }

    public async Task RestartAsync(TcpProfile profile)
    {
        var settings = profile.PendingNetwork ? profile.Store.Current : profile.Server.ActiveSettings
            ?? throw new InvalidOperationException("Service is stopped.");
        Validate(settings, profile);
        try
        {
            await _services.RestartAsync(profile.Server.Id, settings);
            profile.PendingNetwork = false;
        }
        catch
        {
            if (!profile.Server.IsRunning) profile.PendingNetwork = false;
            throw;
        }
    }

    public async Task StopAsync(TcpProfile profile)
    {
        await _services.StopAsync(profile.Server.Id);
        profile.PendingNetwork = false;
    }

    public Task StartAsync(TcpProfile profile, ServerSettings settings)
    {
        Validate(settings, profile);
        profile.PendingNetwork = false;
        return _services.StartAsync(profile.Server.Id, settings);
    }

    public void Remove(TcpProfile profile)
    {
        if (profile == Primary || !_profiles.Contains(profile))
            throw new InvalidOperationException("Only additional TCP services can be removed.");
        _services.RemoveStopped(profile.Server.Id, () => File.Delete(profile.Store.FilePath));
        _profiles.Remove(profile);
    }
}
