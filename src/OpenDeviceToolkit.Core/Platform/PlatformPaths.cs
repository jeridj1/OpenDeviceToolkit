namespace OpenDeviceToolkit.Core;

/// <summary>
/// Cross-platform locations and platform probes. ODT runs its WinForms UI on
/// Windows and its command-line workbench on Windows, Linux and macOS, so no
/// code may assume a drive letter, a ".exe" suffix, or %APPDATA%.
/// </summary>
public static class PlatformPaths
{
    /// <summary>Short application name used for config and data directories.</summary>
    public const string AppName = "OpenDeviceToolkit";

    /// <summary>Lower-case directory name used on Unix-style systems.</summary>
    public const string UnixAppName = "opendevicektoolkit";

    public static bool IsWindows => OperatingSystem.IsWindows();
    public static bool IsLinux => OperatingSystem.IsLinux();
    public static bool IsMacOS => OperatingSystem.IsMacOS();

    /// <summary>Human-readable platform name for diagnostics.</summary>
    public static string PlatformName =>
        IsWindows ? "Windows" : IsLinux ? "Linux" : IsMacOS ? "macOS" : "Unknown";

    /// <summary>
    /// Per-user configuration directory:
    /// <c>%APPDATA%\OpenDeviceToolkit</c> on Windows,
    /// <c>$XDG_CONFIG_HOME/opendevicektoolkit</c> (default <c>~/.config/opendevicektoolkit</c>) elsewhere.
    /// </summary>
    public static string ConfigDirectory
    {
        get
        {
            if (IsWindows)
            {
                var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (string.IsNullOrWhiteSpace(appData))
                    appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Roaming");
                return Path.Combine(appData, AppName);
            }

            var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            if (!string.IsNullOrWhiteSpace(xdg))
                return Path.Combine(xdg, UnixAppName);

            return Path.Combine(HomeDirectory, ".config", UnixAppName);
        }
    }

    /// <summary>Per-user data directory (logs of last resort, saved sessions).</summary>
    public static string DataDirectory
    {
        get
        {
            if (IsWindows)
                return ConfigDirectory;

            var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            if (!string.IsNullOrWhiteSpace(xdg))
                return Path.Combine(xdg, UnixAppName);

            return Path.Combine(HomeDirectory, ".local", "share", UnixAppName);
        }
    }

    /// <summary>The current user's home directory.</summary>
    public static string HomeDirectory
    {
        get
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(home))
                return home;

            var env = IsWindows ? Environment.GetEnvironmentVariable("USERPROFILE") : Environment.GetEnvironmentVariable("HOME");
            return string.IsNullOrWhiteSpace(env) ? Environment.CurrentDirectory : env;
        }
    }

    /// <summary>
    /// Default workspace root. Windows keeps the documented D:\OpenDeviceToolkit
    /// layout when that drive exists, otherwise falls back to Documents.
    /// Unix systems use <c>~/OpenDeviceToolkit</c>.
    /// </summary>
    public static string DefaultWorkspacePath
    {
        get
        {
            if (IsWindows)
            {
                try
                {
                    var preferred = Path.Combine("D:", "OpenDeviceToolkit");
                    if (Directory.Exists(Path.GetPathRoot(preferred) ?? string.Empty))
                        return preferred;
                }
                catch
                {
                    // Drive probing is best effort; fall through to Documents.
                }

                var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (string.IsNullOrWhiteSpace(documents))
                    documents = HomeDirectory;
                return Path.Combine(documents, AppName);
            }

            return Path.Combine(HomeDirectory, AppName);
        }
    }

    /// <summary>Adds the platform executable suffix when needed.</summary>
    public static string ExecutableName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("A tool name is required.", nameof(name));

        return IsWindows && !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? name + ".exe"
            : name;
    }

    /// <summary>
    /// True when the path is a file the current user can execute. On Windows the
    /// existence check is enough; on Unix an execute bit must be set.
    /// </summary>
    public static bool IsExecutableFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return false;

        if (IsWindows)
            return true;

        try
        {
            var mode = File.GetUnixFileMode(path);
            const UnixFileMode executeBits =
                UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            return (mode & executeBits) != 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Makes a file executable for the current user where that applies.</summary>
    public static void EnsureExecutable(string path)
    {
        if (IsWindows || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;

        try
        {
            var mode = File.GetUnixFileMode(path);
            File.SetUnixFileMode(path, mode | UnixFileMode.UserExecute | UnixFileMode.GroupExecute);
        }
        catch
        {
            // Best effort: the caller still reports the tool as unusable if it cannot run.
        }
    }

    /// <summary>Restricts a file to the current user (0600) where the platform supports it.</summary>
    public static void RestrictToOwner(string path)
    {
        if (IsWindows || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;

        try
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch
        {
            // Best effort only.
        }
    }
}
