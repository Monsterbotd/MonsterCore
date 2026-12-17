using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using MonsterCore.Shared.Models;

namespace MonsterCore.Core.Hosting;

public sealed record ClientIdentity(string Fingerprint, string Name = "", bool Revoked = false,
    DateTimeOffset? LastConnected = null, DateTimeOffset? Expires = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string Label => Name.Length == 0 ? Fingerprint[..12] : Name;
}

public sealed partial class TcpProfile
{
    private readonly ConcurrentDictionary<string, (DateTimeOffset Seen, DateTimeOffset? Expiry)> _recent =
        new(StringComparer.OrdinalIgnoreCase);

    internal void Track(object? sender, ClientConnectionInfo info)
    {
        if (info.Fingerprint is not string pin) return;
        var now = DateTimeOffset.UtcNow;
        _recent.AddOrUpdate(pin, (now, info.CertificateExpiry),
            (_, old) => old.Seen > now ? old : (now, info.CertificateExpiry));
    }

    public ClientIdentity Identity(string pin)
    {
        var identity = Store.Current.Identities?.FirstOrDefault(c =>
            c.Fingerprint.Equals(pin, StringComparison.OrdinalIgnoreCase)) ?? new ClientIdentity(pin.ToUpperInvariant());
        if (_recent.TryGetValue(pin, out var hit))
            identity = identity with { LastConnected = hit.Seen, Expires = hit.Expiry };
        return identity;
    }

    public IEnumerable<ClientIdentity> Identities =>
        (Store.Current.Security?.Clients() ?? []).Select(Identity);

    internal void ApplyRevocations()
    {
        var configured = Store.Current.Security?.Clients() ?? [];
        var removed = (SessionSettings?.Security?.Clients() ?? [])
            .Except(configured, StringComparer.OrdinalIgnoreCase);
        Server.SetRevoked(Identities.Where(c => c.Revoked).Select(c => c.Fingerprint).Concat(removed));
    }

    private void SaveIdentities(IEnumerable<ClientIdentity> entries)
    {
        var snapshot = entries.ToArray();
        Store.Save(Store.Current with { Identities = snapshot.Length == 0 ? null : snapshot });
        foreach (var item in snapshot)
            if (item.LastConnected is DateTimeOffset seen)
                _recent.TryRemove(new(item.Fingerprint, (seen, item.Expires)));
    }

    public void ChangeIdentity(string fingerprint, string? name = null, bool? revoked = null)
    {
        var entries = Identities.ToArray();
        var index = Array.FindIndex(entries, c => c.Fingerprint.Equals(fingerprint, StringComparison.OrdinalIgnoreCase));
        if (index < 0) throw new InvalidOperationException("This certificate is no longer configured.");
        var current = entries[index];
        var updated = current with { Name = name?.Trim() ?? current.Name, Revoked = revoked ?? current.Revoked };
        entries[index] = updated;
        // Persist first. A failed save must not appear to have revoked a live certificate.
        SaveIdentities(entries);
        ApplyRevocations();
        Logger.LogInformation("[Security] Certificate {Fingerprint}: {Action}", current.Fingerprint[..12],
            revoked == null ? "name updated" : updated.Revoked ? "revoked" : "access restored");
    }

    public void FlushConnections()
    {
        if (_recent.IsEmpty) return;
        try
        {
            foreach (var pin in _recent.Keys.Except(Store.Current.Security?.Clients() ?? [], StringComparer.OrdinalIgnoreCase))
                _recent.TryRemove(pin, out _);
            if (!_recent.IsEmpty) SaveIdentities(Identities);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Logger.LogWarning(ex, "[Security] Could not save last connection times");
        }
    }
}
