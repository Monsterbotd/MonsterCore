using Microsoft.Extensions.Logging;
using MonsterCore.Networking.Tcp;

namespace MonsterCore.Core.Hosting;

// A type is registered once. Each saved profile gets its own service instance.
public sealed record ServiceType(string Id, string DisplayName, Func<string, ILogger, IManagedService> Create);

public sealed class ServiceCatalog(IEnumerable<ServiceType> types)
{
    private readonly Dictionary<string, ServiceType> _types =
        types.ToDictionary(type => type.Id, StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<ServiceType> Types => _types.Values;

    public TService Create<TService>(string typeId, string instanceId, ILogger logger)
        where TService : class, IManagedService
    {
        if (!_types.TryGetValue(typeId, out var type))
            throw new NotSupportedException($"Unknown service type '{typeId}'.");
        if (type.Create(instanceId, logger) is not TService service || service.Id != instanceId)
            throw new InvalidOperationException($"Invalid instance returned by '{typeId}'.");
        return service;
    }

    public static ServiceType Tcp { get; } = new("tcp", "TCP Server",
        (id, logger) => new ServerManager(new TcpServer(logger), id));
}
