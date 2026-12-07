using OpenDeviceToolkit.Core;

namespace OpenDeviceToolkit.Tests;

public sealed class ToolLocatorTests
{
    private static string NewRoot() =>
        Path.Combine(Path.GetTempPath(), "odt-tool-test-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Find_FindsExecutableInWorkspaceToolsDirectory()
    {
        var root = NewRoot();
        var workspace = new Workspace(root);
        workspace.EnsureDirectories();

        // Windows searches "adb" and "adb.exe"; Unix searches "adb" only.
        var fileName = PlatformPaths.IsWindows ? "adb.exe" : "adb";
        var expected = Path.Combine(workspace.Tools, fileName);
        File.WriteAllText(expected, string.Empty);
        PlatformPaths.EnsureExecutable(expected);

        try
        {
            var locator = new ToolLocator(workspace, new AdbConfig());
            var result = locator.Find("adb");

            Assert.True(result.Found, "Expected to find " + expected);
            Assert.Equal(expected, result.Path);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Find_ReturnsNotFoundWhenToolDoesNotExist()
    {
        var root = NewRoot();
        var workspace = new Workspace(root);
        workspace.EnsureDirectories();

        try
        {
            var locator = new ToolLocator(workspace, new AdbConfig());
            var result = locator.Find("definitely-not-a-real-tool");

            Assert.False(result.Found);
            Assert.Null(result.Path);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Find_FindsToolInConfiguredCustomPath()
    {
        var root = NewRoot();
        var custom = Path.Combine(root, "custom-tools");
        Directory.CreateDirectory(custom);

        var fileName = PlatformPaths.IsWindows ? "fastboot.exe" : "fastboot";
        var expected = Path.Combine(custom, fileName);
        File.WriteAllText(expected, string.Empty);
        PlatformPaths.EnsureExecutable(expected);

        var workspace = new Workspace(Path.Combine(root, "workspace"));
        workspace.EnsureDirectories();

        try
        {
            var locator = new ToolLocator(workspace, new AdbConfig { CustomPath = custom });
            var result = locator.Find("fastboot");

            Assert.True(result.Found);
            Assert.Equal(expected, result.Path);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void EnumerateCandidates_IncludesPlatformSdkLocationsAndPathEntry()
    {
        var workspace = new Workspace(NewRoot());
        var locator = new ToolLocator(workspace, new AdbConfig());
        var candidates = locator.EnumerateCandidates("adb").ToList();

        Assert.NotEmpty(candidates);
        Assert.Equal(candidates.Count, candidates.Distinct(StringComparer.Ordinal).Count());

        if (!PlatformPaths.IsWindows)
        {
            Assert.Contains(candidates, c => c.Contains("/usr/bin/", StringComparison.Ordinal) || c.EndsWith("/usr/bin/adb", StringComparison.Ordinal));
            Assert.DoesNotContain(candidates, c => c.EndsWith("adb.exe", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void FindAllAdbTools_ReturnsEntryForEachKnownTool()
    {
        var workspace = new Workspace(NewRoot());
        var tools = new ToolLocator(workspace, new AdbConfig()).FindAllAdbTools();

        Assert.Contains("adb", tools.Keys);
        Assert.Contains("fastboot", tools.Keys);
    }

    [Fact]
    public void IsExecutableFile_RequiresExecuteBitOnUnix()
    {
        var path = Path.Combine(Path.GetTempPath(), "odt-exec-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(path, string.Empty);

        try
        {
            if (PlatformPaths.IsWindows)
            {
                Assert.True(PlatformPaths.IsExecutableFile(path));
            }
            else
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                Assert.False(PlatformPaths.IsExecutableFile(path));

                PlatformPaths.EnsureExecutable(path);
                Assert.True(PlatformPaths.IsExecutableFile(path));
            }
        }
        finally { File.Delete(path); }
    }
}
