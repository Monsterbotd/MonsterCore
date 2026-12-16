using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace MonsterCore.Core.Hosting;

public sealed record RecoveryPolicy(int Attempts = 3, int DelaySeconds = 10);

public sealed record ServerSettings
{
    public string Name { get; init; } = "MonsterCore";
    public string Description { get; init; } = "";
    public string Address { get; init; } = "0.0.0.0";
    public int Port { get; init; } = 42000;
    public int MaxClients { get; init; } = 100;
    public int IdleSeconds { get; init; }
    public bool AutoStart { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RecoveryPolicy? Recovery { get; init; }
    public bool StartMinimized { get; init; }
    public bool MinimizeToTray { get; init; }
    public bool ConfirmExit { get; init; }
    public bool DebugMode { get; init; }
    public LogLevel MinimumLevel { get; init; } = LogLevel.Information;
    public int RetentionDays { get; init; } = 14;
    public string LogFolder { get; init; } = Path.Combine(AppContext.BaseDirectory, "Logs");

    public bool HasSameNetwork(ServerSettings other) => Address == other.Address && Port == other.Port
        && MaxClients == other.MaxClients && IdleSeconds == other.IdleSeconds;

    public void Validate()
    {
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
        Converters = { new JsonStringEnumConverter<LogLevel>(allowIntegerValues: false) }
    };

    public string FilePath { get; } = filePath;
    public ServerSettings Current { get; private set; } = initial ?? new();
    public string? Warning { get; private set; }

    public static ServerSettings Read(string path)
    {
        using var input = File.OpenRead(path);
        if (input.Length > 65536) throw new InvalidDataException("Settings file exceeds 64 KB.");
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

    public void Load()
    {
        Warning = null;
        Current = new();
        try
        {
            if (File.Exists(FilePath)) Current = Read(FilePath);
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException)
        {
            var backup = FilePath + $".invalid-{Guid.NewGuid():N}";
            try
            {
                File.Move(FilePath, backup);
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

    public void Save(ServerSettings settings)
    {
        Write(FilePath, settings);
        Current = settings;
    }

    public static void Write(string path, ServerSettings settings)
    {
        settings.Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, Options));
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
