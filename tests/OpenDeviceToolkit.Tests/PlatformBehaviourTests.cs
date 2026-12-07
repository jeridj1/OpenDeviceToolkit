using OpenDeviceToolkit.Core;

namespace OpenDeviceToolkit.Tests;

public sealed class PlatformBehaviourTests
{
    [Fact]
    public void PlatformName_IsKnown()
    {
        var name = PlatformPaths.PlatformName;

        Assert.False(string.IsNullOrWhiteSpace(name));
        Assert.NotEqual("Unknown", name);
    }

    [Fact]
    public void DefaultWorkspacePath_IsAbsoluteAndPlatformAppropriate()
    {
        var path = PlatformPaths.DefaultWorkspacePath;

        Assert.True(Path.IsPathRooted(path), "Workspace path must be absolute: " + path);

        if (OperatingSystem.IsWindows())
            Assert.Matches(@"^[A-Za-z]:\\", path);
        else
            Assert.StartsWith("/", path, StringComparison.Ordinal);
    }

    [Fact]
    public void Workspace_WithoutRoot_UsesPlatformDefault()
    {
        var workspace = new Workspace(null);

        Assert.Equal(PlatformPaths.DefaultWorkspacePath, workspace.Root);
    }

    [Fact]
    public void ConfigDirectory_IsAbsoluteAndPerUser()
    {
        var directory = PlatformPaths.ConfigDirectory;

        Assert.True(Path.IsPathRooted(directory), "Config directory must be absolute: " + directory);
        Assert.False(string.IsNullOrWhiteSpace(directory));
    }

    [Fact]
    public void ExecutableName_AddsExeOnlyOnWindows()
    {
        var name = PlatformPaths.ExecutableName("adb");

        if (OperatingSystem.IsWindows())
            Assert.Equal("adb.exe", name);
        else
            Assert.Equal("adb", name);
    }

    [Fact]
    public void UsbEnumerator_IsSupportedOnLinuxAndWindows()
    {
        if (OperatingSystem.IsLinux() || OperatingSystem.IsWindows())
        {
            Assert.True(UsbDeviceEnumerator.IsSupported);
            Assert.False(string.IsNullOrWhiteSpace(UsbDeviceEnumerator.BackendDescription));
        }
    }
}
