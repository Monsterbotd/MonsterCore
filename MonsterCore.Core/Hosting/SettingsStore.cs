using MonsterCore.Networking.Tcp;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace MonsterCore.Core.Hosting;

public sealed record RecoveryPolicy(int Attempts = 3, int DelaySeconds = 10);

public enum HostingMode { Local, Lan, Public }

public sealed record ServerSettings
{
    public string Name { get; init; } = "MonsterCore";
    public string Description { get; init; } = "";
    public string Address { get; init; } = "127.0.0.1";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HostingMode? Hosting { get; init; }
    [JsonIgnore]
    public string HostingLabel => Hosting switch
    {
        HostingMode.Public => "Public",
        HostingMode.Lan => "LAN",
        _ => Address == "127.0.0.1" ? "Local" : "Legacy"
    };
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ConnectionLimits? Limits { get; init; }
    [JsonIgnore]
    public ConnectionLimits? EffectiveLimits => Limits ?? (Hosting == HostingMode.Public ? new ConnectionLimits() : null);
    [JsonIgnore]
    public int EffectiveIdle => Hosting == HostingMode.Public && IdleSeconds == 0 ? 300 : IdleSeconds;
    public int Port { get; init; } = 42000;
    public int MaxClients { get; init; } = 100;
    public int IdleSeconds { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MutualTls? Security { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AddressRules? Access { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ClientIdentity[]? Identities { get; init; }
    public bool AutoStart { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RecoveryPolicy? Recovery { get; init; }
    public bool StartMinimized { get; init; }
    public bool MinimizeToTray { get; init; }
    public bool ConfirmExit { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool LogMessageContents { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SaveMessageContents { get; init; }
    public bool DebugMode { get; init; }
    public LogLevel MinimumLevel { get; init; } = LogLevel.Information;
    public int RetentionDays { get; init; } = 14;
    public string LogFolder { get; init; } = Path.Combine(AppContext.BaseDirectory, "Logs");

    public bool HasSameNetwork(ServerSettings other) => Hosting == other.Hosting && Address == other.Address && Port == other.Port
        && MaxClients == other.MaxClients && EffectiveIdle == other.EffectiveIdle && EffectiveLimits == other.EffectiveLimits && Security == other.Security && Access == other.Access;

    internal IEnumerable<string> AuthorizedClients() =>
        (Security?.Clients() ?? []).Except((Identities ?? []).Where(i => i.Revoked).Select(i => i.Fingerprint),
            StringComparer.OrdinalIgnoreCase);

    public void Validate()
    {
        if (SaveMessageContents && !LogMessageContents)
            throw new InvalidDataException("Enable Log Message Contents before saving messages to files.");
        if (Identities != null)
        {
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Identities.Length > 64) throw new InvalidDataException("Too many certificate identities.");
            foreach (var identity in Identities)
            {
                if (identity?.Fingerprint is not { Length: 64 } pin || !pin.All(char.IsAsciiHexDigit) || !known.Add(pin))
                    throw new InvalidDataException("Invalid or duplicate client fingerprint.");
                if (identity.Name == null || identity.Name.Length > 48 || identity.Name.Any(c =>
                    char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format))
                    throw new InvalidDataException("Use a single line of up to 48 characters for a client name.");
            }
        }
        if (Hosting is { } mode && !Enum.IsDefined(mode))
            throw new InvalidDataException("Choose a valid hosting mode.");
        if (Hosting == HostingMode.Local && Address != "127.0.0.1")
            throw new InvalidDataException("Local hosting requires 127.0.0.1.");
        if (Hosting is HostingMode.Lan or HostingMode.Public &&
            (!IPAddress.TryParse(Address, out var bind) || IPAddress.IsLoopback(bind) || bind.Equals(IPAddress.Any)))
            throw new InvalidDataException("Select a specific network adapter.");
        if (Hosting == HostingMode.Lan && !AddressRules.IsPrivate(Address))
            throw new InvalidDataException("LAN hosting requires a private IPv4 adapter.");
        if (Hosting == HostingMode.Public && Security is not { LocalTest: false })
            throw new InvalidDataException("Public hosting requires mutual TLS with Windows trust.");
        Limits?.Validate();
        Access?.Validate();
        Security?.Validate();
        if (Security?.LocalTest == true && Address != "127.0.0.1")
            throw new InvalidDataException("Local test certificates require This PC only (127.0.0.1).");
        if (Recovery is { Attempts: < 1 or > 10 }) throw new InvalidDataException("Recovery attempts must be 1 to 10.");
        if (Recovery is { DelaySeconds: < 1 or > 3600 }) throw new InvalidDataException("Recovery delay must be 1 to 3,600 seconds.");
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 64 || Name.Any(char.IsControl))
            throw new InvalidDataException("Enter a server name of 1 to 64 characters.");
        if (Description is null || Description.Length > 200 || Description.Any(char.IsControl))
            throw new InvalidDataException("Description must be one line of up to 200 characters.");
        if (!IPAddress.TryParse(Address, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork || ip.ToString() != Address)
            throw new InvalidDataException("Choose a valid IPv4 address.");
        if (Port is < 1 or > 65535) throw new InvalidDataException("Port must be 1 to 65535.");
        if (MaxClients is < 1 or > 10000) throw new InvalidDataException("Max clients must be 1 to 10,000.");
        if (IdleSeconds is < 0 or > 86400) throw new InvalidDataException("Idle seconds must be 0 to 86,400.");
        if (RetentionDays is < 1 or > 3650) throw new InvalidDataException("Keep logs for 1 to 3,650 days.");
        if (MinimumLevel is < LogLevel.Trace or > LogLevel.Critical)
            throw new InvalidDataException("Choose a minimum log level.");
        if (string.IsNullOrWhiteSpace(LogFolder) || !Path.IsPathFullyQualified(LogFolder)
            || !Path.IsPathRooted(LogFolder) || !char.IsAsciiLetter(LogFolder[0]) || LogFolder.Contains('\0')
            || LogFolder[2..].IndexOfAny(['*', '?', '"', '<', '>', '|', ':']) >= 0)
            throw new InvalidDataException("Choose an absolute log folder on a local drive.");
    }
}

public sealed class SettingsStore(string filePath, ServerSettings? initial = null)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<HostingMode>(allowIntegerValues: false), new JsonStringEnumConverter<LogLevel>(allowIntegerValues: false) }
    };

    // The same cross-process lock covers the version check and the atomic file replacement.
    private byte[]? _revision;
    private static void WithLock(string path, Action action)
    {
        var key = System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant());
        var suffix = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(key));
        using var mutex = new Mutex(false, @"Global\MonsterCore-Profile-" + suffix);
        try
        {
            if (!mutex.WaitOne(TimeSpan.FromSeconds(2))) throw new IOException("Profile is busy. Try again.");
        }
        catch (AbandonedMutexException) { /* The prior owner exited. Verify the revision below. */ }
        try { action(); }
        finally { mutex.ReleaseMutex(); }
    }

    private void CheckRevision()
    {
        if (File.Exists(FilePath))
        {
            using var input = File.OpenRead(FilePath);
            if (_revision != null && System.Security.Cryptography.SHA256.HashData(input).AsSpan().SequenceEqual(_revision))
                return;
        }
        else if (_revision == null) return;
        throw new IOException("This profile changed outside this window. Reopen MonsterCore to load the latest settings before editing.");
    }

    public string FilePath { get; } = filePath;
    public ServerSettings Current { get; private set; } = initial ?? new();
    public string? Warning { get; private set; }

    public static ServerSettings Read(string path) => Read(path, out _);

    internal static SettingsStore OpenExisting(string path)
    {
        var store = new SettingsStore(path);
        store.Current = Read(path, out store._revision);
        return store;
    }

    private static ServerSettings Read(string path, out byte[] revision)
    {
        using var input = File.OpenRead(path);
        if (input.Length > 65536) throw new InvalidDataException("Settings file exceeds 64 KB.");
        revision = System.Security.Cryptography.SHA256.HashData(input);
        input.Position = 0;
        var settings = JsonSerializer.Deserialize<ServerSettings>(input, Options)
            ?? throw new InvalidDataException("Settings file is empty.");
        settings.Validate();
        return settings;
    }

    public void LoadWithMigration(string previousPath)
    {
        if (File.Exists(FilePath) || !File.Exists(previousPath))
        {
            Load();
            return;
        }

        try
        {
            var previous = Read(previousPath);
            bool defaultLogs = previous.LogFolder.EndsWith(
                @"\ServerHost.App\bin\Debug\net10.0-windows\Logs", StringComparison.OrdinalIgnoreCase)
                || previous.LogFolder.EndsWith(
                @"\ServerHost.App\bin\Release\net10.0-windows\Logs", StringComparison.OrdinalIgnoreCase);
            Save(previous with
            {
                Name = previous.Name == "ServerHost" ? "MonsterCore" : previous.Name,
                LogFolder = defaultLogs ? new ServerSettings().LogFolder : previous.LogFolder
            });
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Warning = $"Could not migrate ServerHost settings. Starting offline. {ex.Message}";
        }
    }

    public void Load() => WithLock(FilePath, LoadLocked);

    private void LoadLocked()
    {
        _revision = null;
        Warning = null;
        Current = new();
        try
        {
            if (File.Exists(FilePath)) Current = Read(FilePath, out _revision);
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException)
        {
            var backup = FilePath + $".invalid-{Guid.NewGuid():N}";
            try
            {
                File.Move(FilePath, backup);
                _revision = null;
                Warning = $"Using defaults. Invalid settings preserved at {backup}. {ex.Message}";
                Save(new());
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Warning = $"Using defaults. Could not repair settings: {error.Message}";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warning = $"Using defaults. Cannot read settings: {ex.Message}";
        }
    }

    public void Save(ServerSettings settings) => WithLock(FilePath, () =>
    {
        CheckRevision();
        _revision = WriteLocked(FilePath, settings);
        Current = settings;
    });

    internal void Delete() => WithLock(FilePath, () =>
    {
        CheckRevision();
        File.Delete(FilePath);
    });

    public static void Write(string path, ServerSettings settings) =>
        WithLock(path, () => WriteLocked(path, settings));

    private static byte[] WriteLocked(string path, ServerSettings settings)
    {
        settings.Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(settings, Options);
            if (bytes.Length > 65536)
                throw new InvalidDataException("Settings exceed the 64 KB profile limit.");
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
            return System.Security.Cryptography.SHA256.HashData(bytes);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
