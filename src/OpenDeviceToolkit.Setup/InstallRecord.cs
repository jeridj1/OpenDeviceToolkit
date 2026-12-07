using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenDeviceToolkit.Setup;

/// <summary>
/// What the installer did, written next to the program so uninstall can undo
/// exactly those changes and nothing else.
/// </summary>
public sealed class InstallRecord
{
    public const string FileName = "install.json";

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("platform")]
    public string Platform { get; set; } = string.Empty;

    [JsonPropertyName("installedUtc")]
    public string InstalledUtc { get; set; } = string.Empty;

    [JsonPropertyName("installDirectory")]
    public string InstallDirectory { get; set; } = string.Empty;

    [JsonPropertyName("model")]
    public string? Model { get; set; }

    [JsonPropertyName("pathEntries")]
    public List<string> PathEntries { get; set; } = new();

    [JsonPropertyName("links")]
    public List<string> Links { get; set; } = new();

    [JsonPropertyName("shortcuts")]
    public List<string> Shortcuts { get; set; } = new();

    [JsonPropertyName("profilePathModified")]
    public bool ProfilePathModified { get; set; }

    [JsonPropertyName("setupCopyPath")]
    public string? SetupCopyPath { get; set; }

    public static InstallRecord? TryRead(string installDirectory)
    {
        try
        {
            var path = Path.Combine(installDirectory, FileName);
            if (!File.Exists(path))
                return null;

            return JsonSerializer.Deserialize<InstallRecord>(File.ReadAllText(path), new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
        }
        catch (Exception)
        {
            return null;
        }
    }

    public void Save(string installDirectory)
    {
        Directory.CreateDirectory(installDirectory);
        var path = Path.Combine(installDirectory, FileName);
        File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions
        {
            WriteIndented = true
        }));
    }
}

/// <summary>
/// PATH list editing as pure string functions. Windows PATH is case-insensitive
/// and semicolon-separated; Unix PATH is colon-separated. Both are handled
/// explicitly so the behaviour is testable.
/// </summary>
public static class PathList
{
    public static bool Contains(string? pathList, string entry, bool caseInsensitive = false)
    {
        if (string.IsNullOrWhiteSpace(pathList) || string.IsNullOrWhiteSpace(entry))
            return false;

        var comparison = caseInsensitive ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var wanted = Normalize(entry);

        return Split(pathList).Any(item => string.Equals(Normalize(item), wanted, comparison));
    }

    public static string Add(string? pathList, string entry, bool caseInsensitive = false)
    {
        if (string.IsNullOrWhiteSpace(entry))
            return pathList ?? string.Empty;

        if (Contains(pathList, entry, caseInsensitive))
            return pathList ?? string.Empty;

        return string.IsNullOrWhiteSpace(pathList)
            ? entry
            : pathList.TrimEnd(Path.PathSeparator) + Path.PathSeparator + entry;
    }

    public static string Remove(string? pathList, string entry, bool caseInsensitive = false)
    {
        if (string.IsNullOrWhiteSpace(pathList))
            return string.Empty;

        var comparison = caseInsensitive ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var wanted = Normalize(entry);

        var kept = Split(pathList)
            .Where(item => !string.Equals(Normalize(item), wanted, comparison))
            .ToList();

        return string.Join(Path.PathSeparator, kept);
    }

    private static IEnumerable<string> Split(string pathList) =>
        pathList.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string Normalize(string path) =>
        path.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
