using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenDeviceToolkit.Core;

/// <summary>
/// Configuration for workspace paths.
/// </summary>
public sealed class WorkspaceConfig
{
    [JsonPropertyName("rootPath")]
    public string RootPath { get; set; } = PlatformPaths.DefaultWorkspacePath;

    public Workspace ToWorkspace() => new Workspace(RootPath);
}

/// <summary>
/// Configuration for ADB tool discovery.
/// </summary>
public sealed class AdbConfig
{
    [JsonPropertyName("customPath")]
    public string? CustomPath { get; set; }

    [JsonPropertyName("searchPaths")]
    public List<string> SearchPaths { get; set; } = new();
}

/// <summary>
/// Configuration for logging.
/// </summary>
public sealed class LoggingConfig
{
    [JsonPropertyName("logLevel")]
    public string LogLevel { get; set; } = "Info";

    [JsonPropertyName("logDirectory")]
    public string? LogDirectory { get; set; }

    [JsonPropertyName("maxFileSizeKB")]
    public int MaxFileSizeKB { get; set; } = 1024;

    [JsonPropertyName("retentionDays")]
    public int RetentionDays { get; set; } = 30;
}

/// <summary>
/// Configuration for voice interaction. Speech recognition is Windows-only;
/// other platforms keep the setting for a future cross-platform backend.
/// </summary>
public sealed class VoiceConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = false;

    [JsonPropertyName("rate")]
    public int Rate { get; set; } = 0;

    [JsonPropertyName("volume")]
    public int Volume { get; set; } = 100;
}

/// <summary>
/// Configuration for research engine.
/// </summary>
public sealed class ResearchConfig
{
    [JsonPropertyName("enableOnlineSearch")]
    public bool EnableOnlineSearch { get; set; } = true;

    [JsonPropertyName("maxSearchResults")]
    public int MaxSearchResults { get; set; } = 10;

    [JsonPropertyName("searchTimeoutSeconds")]
    public int SearchTimeoutSeconds { get; set; } = 30;
}

/// <summary>
/// Configuration for the AI assist router. Provider API keys are NEVER stored
/// here; they live in the protected key store (DPAPI on Windows, AES-GCM with a
/// user-only key file elsewhere).
/// </summary>
public sealed class AiConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Provider names in fallback priority order. The router tries the first
    /// available provider and falls back down this list on failure.
    /// Valid names: Ollama, Mistral, OpenAi, OpenRouter.
    /// </summary>
    [JsonPropertyName("providerPriority")]
    public List<string> ProviderPriority { get; set; } = new() { "Ollama", "Mistral", "OpenRouter", "OpenAi" };

    [JsonPropertyName("ollamaUrl")]
    public string OllamaUrl { get; set; } = "http://localhost:11434";

    [JsonPropertyName("ollamaModel")]
    public string OllamaModel { get; set; } = "llama3.2";

    [JsonPropertyName("mistralModel")]
    public string MistralModel { get; set; } = "mistral-small-latest";

    [JsonPropertyName("openAiModel")]
    public string OpenAiModel { get; set; } = "gpt-4o-mini";

    [JsonPropertyName("openRouterModel")]
    public string OpenRouterModel { get; set; } = "meta-llama/llama-3.3-70b-instruct:free";
}

/// <summary>
/// Represents the application configuration loaded from appsettings.json.
/// </summary>
public sealed class AppConfig
{
    [JsonPropertyName("workspace")]
    public WorkspaceConfig Workspace { get; set; } = new();

    [JsonPropertyName("adb")]
    public AdbConfig Adb { get; set; } = new();

    [JsonPropertyName("logging")]
    public LoggingConfig Logging { get; set; } = new();

    [JsonPropertyName("voice")]
    public VoiceConfig Voice { get; set; } = new();

    [JsonPropertyName("research")]
    public ResearchConfig Research { get; set; } = new();

    [JsonPropertyName("ai")]
    public AiConfig Ai { get; set; } = new();

    /// <summary>
    /// Optional explicit configuration file, set with the ODT_CONFIG environment
    /// variable. Useful for portable installs and tests.
    /// </summary>
    public const string ConfigPathEnvironmentVariable = "ODT_CONFIG";

    /// <summary>
    /// Per-user, writable configuration path. The installer may ship an
    /// appsettings.json next to the executable, but that directory can be
    /// read-only (Program Files, /opt), so saved settings always go here.
    /// </summary>
    public static string UserConfigPath
    {
        get
        {
            var overridePath = Environment.GetEnvironmentVariable(ConfigPathEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(overridePath))
                return Path.GetFullPath(overridePath.Trim());

            return Path.Combine(PlatformPaths.ConfigDirectory, "appsettings.json");
        }
    }

    /// <summary>Configuration file shipped next to the executable, if any.</summary>
    public static string BundledConfigPath => Path.Combine(AppContext.BaseDirectory, "appsettings.json");

    /// <summary>Path the current configuration was loaded from, or null for defaults.</summary>
    public static string? LoadedFrom { get; private set; }

    public static AppConfig Load()
    {
        foreach (var candidate in new[] { UserConfigPath, BundledConfigPath })
        {
            if (!File.Exists(candidate))
                continue;

            var config = TryLoadFrom(candidate);
            if (config is not null)
            {
                LoadedFrom = candidate;
                return config;
            }
        }

        LoadedFrom = null;
        return new AppConfig();
    }

    /// <summary>Loads a specific configuration file; exposed for tests and tooling.</summary>
    public static AppConfig? TryLoadFrom(string path)
    {
        try
        {
            var json = File.ReadAllText(path);
            var options = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                WriteIndented = true
            };
            return JsonSerializer.Deserialize<AppConfig>(json, options) ?? new AppConfig();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error loading configuration from '{path}': {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Persists the current configuration to <see cref="UserConfigPath"/>.
    /// Never writes into the installation directory.
    /// </summary>
    public void Save()
    {
        var configPath = UserConfigPath;
        var directory = Path.GetDirectoryName(configPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var options = new JsonSerializerOptions
        {
            WriteIndented = true
        };
        File.WriteAllText(configPath, JsonSerializer.Serialize(this, options));
        LoadedFrom = configPath;
    }
}
