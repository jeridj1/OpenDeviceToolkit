using OpenDeviceToolkit.Core;

namespace OpenDeviceToolkit.Tests;

public sealed class EnhancedToolLocatorTests
{
    private static string ToolFileName(string name) => PlatformPaths.ExecutableName(name);

    private static string NewRoot() =>
        Path.Combine(Path.GetTempPath(), "odt-test-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Find_WithCustomPathInConfig_ReturnsCustomPath()
    {
        var root = NewRoot();
        var workspace = new Workspace(root);
        workspace.EnsureDirectories();

        var customAdbDir = Path.Combine(root, "CustomAdb");
        Directory.CreateDirectory(customAdbDir);
        var customAdbPath = Path.Combine(customAdbDir, ToolFileName("adb"));
        File.WriteAllText(customAdbPath, string.Empty);
        PlatformPaths.EnsureExecutable(customAdbPath);

        try
        {
            var locator = new ToolLocator(workspace, new AdbConfig { CustomPath = customAdbDir });
            var result = locator.Find("adb");

            Assert.True(result.Found);
            Assert.Equal(customAdbPath, result.Path);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Find_WithSdkPathInWorkspace_FindsTool()
    {
        var root = NewRoot();
        var workspace = new Workspace(root);
        workspace.EnsureDirectories();

        var sdkPath = Path.Combine(workspace.Tools, "Android", "sdk", "platform-tools");
        Directory.CreateDirectory(sdkPath);
        var adbPath = Path.Combine(sdkPath, ToolFileName("adb"));
        File.WriteAllText(adbPath, string.Empty);
        PlatformPaths.EnsureExecutable(adbPath);

        try
        {
            var config = new AdbConfig
            {
                SearchPaths = new List<string> { Path.Combine("Android", "sdk", "platform-tools") }
            };
            var locator = new ToolLocator(workspace, config);
            var result = locator.Find("adb");

            Assert.True(result.Found);
            Assert.Equal(adbPath, result.Path);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void FindAllAdbTools_ReturnsMultipleTools()
    {
        var root = NewRoot();
        var workspace = new Workspace(root);
        workspace.EnsureDirectories();

        var platformToolsDir = Path.Combine(workspace.Tools, "platform-tools");
        Directory.CreateDirectory(platformToolsDir);
        var adbPath = Path.Combine(platformToolsDir, ToolFileName("adb"));
        var fastbootPath = Path.Combine(platformToolsDir, ToolFileName("fastboot"));
        File.WriteAllText(adbPath, string.Empty);
        File.WriteAllText(fastbootPath, string.Empty);
        PlatformPaths.EnsureExecutable(adbPath);
        PlatformPaths.EnsureExecutable(fastbootPath);

        try
        {
            var tools = new ToolLocator(workspace, new AdbConfig()).FindAllAdbTools();

            Assert.True(tools["adb"].Found);
            Assert.True(tools["fastboot"].Found);
            // Every known ADB-family tool gets an entry; only the two created above are
            // guaranteed to resolve (a real Linux host may also ship mke2fs/e2fsck).
            Assert.Equal(7, tools.Count);
            Assert.All(tools.Values, tool => Assert.Equal(tool.Found, tool.Path is not null));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Find_UnknownTool_ReturnsNotFound()
    {
        var root = NewRoot();
        var workspace = new Workspace(root);
        workspace.EnsureDirectories();

        try
        {
            var result = new ToolLocator(workspace, new AdbConfig()).Find("nonexistent-tool");

            Assert.False(result.Found);
            Assert.Null(result.Path);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Find_WithPathEnvironmentVariable_FindsTool()
    {
        var root = NewRoot();
        var workspace = new Workspace(root);
        workspace.EnsureDirectories();

        var tempToolDir = Path.Combine(root, "temp-tools");
        Directory.CreateDirectory(tempToolDir);
        var adbPath = Path.Combine(tempToolDir, ToolFileName("adb"));
        File.WriteAllText(adbPath, string.Empty);
        PlatformPaths.EnsureExecutable(adbPath);

        var originalPath = Environment.GetEnvironmentVariable("PATH");

        try
        {
            Environment.SetEnvironmentVariable("PATH",
                Path.PathSeparator + tempToolDir + Path.PathSeparator + originalPath);

            var result = new ToolLocator(workspace, new AdbConfig()).Find("adb");

            Assert.True(result.Found);
            Assert.Equal(adbPath, result.Path);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", originalPath);
            Directory.Delete(root, recursive: true);
        }
    }
}
