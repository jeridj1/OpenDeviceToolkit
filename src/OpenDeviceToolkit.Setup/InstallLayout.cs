using System.Runtime.InteropServices;

namespace OpenDeviceToolkit.Setup;

/// <summary>
/// Pure path decisions for the installer, kept free of side effects so the
/// layout can be tested on any platform.
/// </summary>
public static class InstallLayout
{
    public const string ProductName = "Open Device Toolkit";
    public const string CliFolderName = "cli";
    public const string AppFolderName = "app";
    public const string DesktopFolderName = "desktop";

    public static bool IsSupported(out string reason)
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
        {
            reason = "This installer supports Windows and Linux only.";
            return false;
        }

        var architecture = RuntimeInformation.ProcessArchitecture;
        if (architecture is not (Architecture.X64 or Architecture.Arm64))
        {
            reason = $"Unsupported CPU architecture: {architecture}.";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    /// <summary>Identifier stored in the payload manifest, e.g. "linux-x64".</summary>
    public static string CurrentPlatformId
    {
        get
        {
            var platform = OperatingSystem.IsWindows() ? "windows"
                : OperatingSystem.IsLinux() ? "linux"
                : "macos";

            var architecture = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X64 => "x64",
                Architecture.Arm64 => "arm64",
                Architecture.X86 => "x86",
                Architecture.Arm => "arm",
                _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()
            };

            return $"{platform}-{architecture}";
        }
    }

    /// <summary>
    /// Per-user default, chosen so the installer never needs administrator
    /// rights: %LOCALAPPDATA%\Programs on Windows, ~/.local/opt on Linux.
    /// </summary>
    public static string DefaultInstallDirectory
    {
        get
        {
            if (OperatingSystem.IsWindows())
            {
                var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrWhiteSpace(localAppData))
                    localAppData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Local");

                return Path.Combine(localAppData, "Programs", "OpenDeviceToolkit");
            }

            if (OperatingSystem.IsLinux())
                return Path.Combine(HomeDirectory, ".local", "opt", "opendevicektoolkit");

            throw new PlatformNotSupportedException("This installer supports Windows and Linux only.");
        }
    }

    public static string HomeDirectory
    {
        get
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(home))
                return home;

            var variable = OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME";
            var value = Environment.GetEnvironmentVariable(variable);
            return string.IsNullOrWhiteSpace(value) ? Environment.CurrentDirectory : value;
        }
    }

    public static string CliDirectory(string installDirectory) =>
        Path.Combine(installDirectory, CliFolderName);

    public static string CliExecutable(string installDirectory) =>
        Path.Combine(installDirectory, CliFolderName, OperatingSystem.IsWindows() ? "odt.exe" : "odt");

    public static string AppExecutable(string installDirectory) =>
        Path.Combine(installDirectory, AppFolderName, "OpenDeviceToolkit.App.exe");

    /// <summary>The cross-platform Avalonia app, installed on both platforms.</summary>
    public static string DesktopExecutable(string installDirectory) =>
        Path.Combine(installDirectory, DesktopFolderName,
            OperatingSystem.IsWindows() ? "OpenDeviceToolkit.Desktop.exe" : "OpenDeviceToolkit.Desktop");

    /// <summary>
    /// The program a shortcut should start: the cross-platform app when the
    /// payload has it, otherwise the older Windows-only app.
    /// </summary>
    public static string? FindGui(string installDirectory)
    {
        var desktop = DesktopExecutable(installDirectory);
        if (File.Exists(desktop))
            return desktop;

        var app = AppExecutable(installDirectory);
        return File.Exists(app) ? app : null;
    }

    /// <summary>~/.local/bin on Linux; used for the odt symlink.</summary>
    public static string UserBinDirectory =>
        Path.Combine(HomeDirectory, ".local", "bin");

    public static string SetupExecutableName =>
        OperatingSystem.IsWindows() ? "OpenDeviceToolkitSetup.exe" : "OpenDeviceToolkitSetup";
}
