namespace MonsterCore.Core.Hosting;

public interface IManagedService
{
    string Id { get; }
    string DisplayName { get; }
    bool IsRunning { get; }
    void ValidateStart(ServerSettings settings);
    Task StartAsync(ServerSettings settings);
    Task StopAsync();
    async Task RestartAsync(ServerSettings settings)
    {
        await StopAsync().ConfigureAwait(false);
        await StartAsync(settings).ConfigureAwait(false);
    }
}

public sealed class ServiceManager(IEnumerable<IManagedService> services)
{
    private sealed class Entry(IManagedService service)
    {
        public IManagedService Service { get; } = service;
        public SemaphoreSlim Gate { get; } = new(1, 1);
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Entry> _entries =
        new(services.Select(s => KeyValuePair.Create(s.Id, new Entry(s))), StringComparer.OrdinalIgnoreCase);

    public void Register(IManagedService service)
    {
        if (!_entries.TryAdd(service.Id, new Entry(service)))
            throw new ArgumentException($"Duplicate service ID: {service.Id}");
    }

    internal void RemoveStopped(string id, Action removeProfile)
    {
        var entry = _entries[id];
        if (!entry.Gate.Wait(0)) throw new InvalidOperationException("Service is busy.");
        try
        {
            if (entry.Service.IsRunning) throw new InvalidOperationException("Stop this service before removing it.");
            removeProfile();
            _entries.TryRemove(id, out _);
        }
        finally { entry.Gate.Release(); }
    }

    public IEnumerable<IManagedService> Services => _entries.Values.Select(e => e.Service);

    public Task StartAsync(string id, ServerSettings settings, CancellationToken token = default) =>
        RunAsync(id, service => service.StartAsync(settings), token);

    public Task StopAsync(string id) => RunAsync(id, service => service.StopAsync());

    public Task RestartAsync(string id, ServerSettings settings, CancellationToken token = default) =>
        RunAsync(id, async service =>
        {
            if (!service.IsRunning) throw new InvalidOperationException("Start the service before restarting it.");
            // Reject invalid settings before dropping any live connections.
            service.ValidateStart(settings);
            await service.RestartAsync(settings).ConfigureAwait(false);
        }, token);

    public Task StopAllAsync() => Task.WhenAll(_entries.Keys.Select(StopAsync));

    // Cancellation applies while queued. Once a restart begins, finish both steps.
    private async Task RunAsync(string id, Func<IManagedService, Task> operation, CancellationToken token = default)
    {
        var entry = _entries[id];
        await entry.Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (!_entries.TryGetValue(id, out var current) || current != entry)
                throw new InvalidOperationException("This service was removed.");
            await operation(entry.Service).ConfigureAwait(false);
        }
        finally { entry.Gate.Release(); }
    }
}
