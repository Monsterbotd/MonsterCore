namespace MonsterCore.Core.Hosting;

public interface IManagedService
{
    string Id { get; }
    string DisplayName { get; }
    bool IsRunning { get; }
    void ValidateStart(ServerSettings settings);
    Task StartAsync(ServerSettings settings);
    Task StopAsync();
}

public sealed class ServiceManager(IEnumerable<IManagedService> services)
{
    private sealed class Entry(IManagedService service)
    {
        public IManagedService Service { get; } = service;
        public SemaphoreSlim Gate { get; } = new(1, 1);
    }

    private readonly Dictionary<string, Entry> _entries = services.ToDictionary(
        s => s.Id, s => new Entry(s), StringComparer.OrdinalIgnoreCase);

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
            await service.StopAsync().ConfigureAwait(false);
            await service.StartAsync(settings).ConfigureAwait(false);
        }, token);

    public Task StopAllAsync() => Task.WhenAll(_entries.Keys.Select(StopAsync));

    // Cancellation applies while queued. Once a restart begins, finish both steps.
    private async Task RunAsync(string id, Func<IManagedService, Task> operation, CancellationToken token = default)
    {
        var entry = _entries[id];
        await entry.Gate.WaitAsync(token).ConfigureAwait(false);
        try { await operation(entry.Service).ConfigureAwait(false); }
        finally { entry.Gate.Release(); }
    }
}
