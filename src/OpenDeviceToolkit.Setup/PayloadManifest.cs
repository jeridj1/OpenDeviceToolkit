using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenDeviceToolkit.Setup;

/// <summary>
/// Describes what a payload contains. The platform check prevents the classic
/// mistake of installing a Windows payload on Linux (or the reverse) and then
/// reporting a confusing "file not found".
/// </summary>
public sealed class PayloadManifest
{
    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("platform")]
    public string Platform { get; set; } = string.Empty;

    [JsonPropertyName("built")]
    public string Built { get; set; } = string.Empty;

    [JsonPropertyName("notes")]
    public string? Notes { get; set; }

    public static PayloadManifest? Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<PayloadManifest>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static PayloadManifest? ReadFromDirectory(string directory)
    {
        var path = Path.Combine(directory, "manifest.json");
        return File.Exists(path) ? Parse(File.ReadAllText(path)) : null;
    }

    public bool MatchesCurrentPlatform(out string reason)
    {
        if (string.IsNullOrWhiteSpace(Platform))
        {
            reason = "The payload manifest does not name a platform.";
            return false;
        }

        if (!Platform.Equals(InstallLayout.CurrentPlatformId, StringComparison.OrdinalIgnoreCase))
        {
            reason = $"The payload is for {Platform}, but this machine is {InstallLayout.CurrentPlatformId}.";
            return false;
        }

        reason = string.Empty;
        return true;
    }
}
