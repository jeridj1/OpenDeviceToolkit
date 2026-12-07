using System.Text.Json;
using OpenDeviceToolkit.Core;

namespace OpenDeviceToolkit.Tests;

public sealed class AppConfigTests
{
    private static string WriteConfig(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), "odt-config-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, json);
        return path;
    }

    [Fact]
    public void TryLoadFrom_MissingFile_ReturnsNull()
    {
        var missing = Path.Combine(Path.GetTempPath(), "odt-missing-" + Guid.NewGuid().ToString("N") + ".json");
        Assert.Null(AppConfig.TryLoadFrom(missing));
    }

    [Fact]
    public void Load_WithNoConfigFile_ReturnsDefaults()
    {
        var config = AppConfig.Load();

        Assert.NotNull(config);
        Assert.NotNull(config.Workspace);
        Assert.NotNull(config.Adb);
        Assert.NotNull(config.Logging);
        Assert.NotNull(config.Ai);
        Assert.False(string.IsNullOrWhiteSpace(config.Workspace.RootPath));
    }

    [Fact]
    public void TryLoadFrom_WithValidFile_ReturnsConfiguredValues()
    {
        var expectedRoot = Path.Combine(Path.GetTempPath(), "odt-workspace");
        var json = $$"""
        {
          "workspace": { "rootPath": {{JsonSerializer.Serialize(expectedRoot)}} },
          "adb": { "customPath": "/opt/platform-tools" },
          "logging": { "logLevel": "Debug", "maxFileSizeKB": 5120, "retentionDays": 14 },
          "research": { "enableOnlineSearch": false }
        }
        """;
        var path = WriteConfig(json);

        try
        {
            var config = AppConfig.TryLoadFrom(path);

            Assert.NotNull(config);
            Assert.Equal(expectedRoot, config!.Workspace.RootPath);
            Assert.Equal("/opt/platform-tools", config.Adb.CustomPath);
            Assert.Equal("Debug", config.Logging.LogLevel);
            Assert.Equal(5120, config.Logging.MaxFileSizeKB);
            Assert.Equal(14, config.Logging.RetentionDays);
            Assert.False(config.Research.EnableOnlineSearch);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void SerializeRoundTrip_PreservesValues()
    {
        var original = new AppConfig
        {
            Workspace = new WorkspaceConfig { RootPath = Path.Combine(Path.GetTempPath(), "odt-rt") },
            Adb = new AdbConfig { SearchPaths = new List<string> { "platform-tools" } },
            Logging = new LoggingConfig { LogLevel = "Warning", RetentionDays = 60 }
        };

        var json = JsonSerializer.Serialize(original);
        var path = WriteConfig(json);

        try
        {
            var loaded = AppConfig.TryLoadFrom(path);
            Assert.NotNull(loaded);
            Assert.Equal(original.Workspace.RootPath, loaded!.Workspace.RootPath);
            Assert.Equal("platform-tools", Assert.Single(loaded.Adb.SearchPaths));
            Assert.Equal("Warning", loaded.Logging.LogLevel);
            Assert.Equal(60, loaded.Logging.RetentionDays);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void UserConfigPath_IsAbsoluteAndPlatformAppropriate()
    {
        var path = AppConfig.UserConfigPath;

        Assert.True(Path.IsPathRooted(path), "Configuration path must be absolute: " + path);
        Assert.Contains("settings.json", path, StringComparison.OrdinalIgnoreCase);

        if (!OperatingSystem.IsWindows())
            Assert.DoesNotContain("\\", path, StringComparison.Ordinal);
    }

    [Fact]
    public void ToWorkspace_WithValidConfig_ReturnsWorkspace()
    {
        var root = Path.Combine(Path.GetTempPath(), "odt-config-workspace");
        var workspace = new WorkspaceConfig { RootPath = root }.ToWorkspace();

        Assert.Equal(Path.GetFullPath(root), workspace.Root);
    }

    [Fact]
    public void ToWorkspace_WithEmptyRootPath_UsesDefault()
    {
        var workspace = new WorkspaceConfig { RootPath = string.Empty }.ToWorkspace();

        Assert.False(string.IsNullOrWhiteSpace(workspace.Root));
        Assert.True(Path.IsPathRooted(workspace.Root));
        Assert.Equal(PlatformPaths.DefaultWorkspacePath, workspace.Root);
    }

    [Fact]
    public void Config_Current_ReturnsSingleton()
    {
        Assert.Same(Config.Current, Config.Current);
    }

    [Fact]
    public void Config_Reload_DoesNotThrow()
    {
        Config.Reload();
        Assert.NotNull(Config.Current);
    }
}
