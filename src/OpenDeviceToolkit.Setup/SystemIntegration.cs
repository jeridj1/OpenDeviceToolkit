using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;

namespace OpenDeviceToolkit.Setup;

/// <summary>
/// Everything the installer changes outside its own folder is recorded in
/// install.json and reversed by uninstall. Nothing here runs on a platform it
/// was not written for: the Windows registry, Start Menu and PATH edits are all
/// behind an OS check.
/// </summary>
public static class SystemIntegration
{
    public const string ProfileMarkerStart = "# >>> Open Device Toolkit >>>";
    public const string ProfileMarkerEnd = "# <<< Open Device Toolkit <<<";

    private const string UninstallKey = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenDeviceToolkit";

    // ------------------------------------------------------------------- PATH

    public static void AddToUserPath(InstallRecord record, string installDirectory, Action<string> log)
    {
        if (OperatingSystem.IsWindows())
            AddWindowsPath(record, installDirectory, log);
        else if (OperatingSystem.IsLinux())
            AddLinuxPath(record, installDirectory, log);
    }

    public static void RemoveFromUserPath(InstallRecord record, Action<string> log)
    {
        if (OperatingSystem.IsWindows())
            RemoveWindowsPath(record, log);
        else if (OperatingSystem.IsLinux())
            RemoveLinuxPath(record, log);
    }

    [SupportedOSPlatform("windows")]
    private static void AddWindowsPath(InstallRecord record, string installDirectory, Action<string> log)
    {
        var entry = InstallLayout.CliDirectory(installDirectory);
        var current = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? string.Empty;
        var updated = PathList.Add(current, entry, caseInsensitive: true);

        if (PathList.Contains(current, entry, caseInsensitive: true))
        {
            log("odt is already on PATH.");
            return;
        }

        Environment.SetEnvironmentVariable("Path", updated, EnvironmentVariableTarget.User);
        record.PathEntries.Add(entry);
        log("Added the odt folder to your user PATH. Open a new terminal to use 'odt'.");
    }

    [SupportedOSPlatform("windows")]
    private static void RemoveWindowsPath(InstallRecord record, Action<string> log)
    {
        var current = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User);
        if (string.IsNullOrWhiteSpace(current))
            return;

        var updated = current;
        foreach (var entry in record.PathEntries)
            updated = PathList.Remove(updated, entry, caseInsensitive: true);

        if (!string.Equals(updated, current, StringComparison.Ordinal))
        {
            Environment.SetEnvironmentVariable("Path", updated, EnvironmentVariableTarget.User);
            log("Removed the odt folder from your user PATH.");
        }
    }

    [SupportedOSPlatform("linux")]
    private static void AddLinuxPath(InstallRecord record, string installDirectory, Action<string> log)
    {
        var bin = InstallLayout.UserBinDirectory;
        Directory.CreateDirectory(bin);

        var link = Path.Combine(bin, "odt");
        var target = InstallLayout.CliExecutable(installDirectory);

        var info = new FileInfo(link);
        if (info.Exists || info.LinkTarget is not null)
            info.Delete();

        File.CreateSymbolicLink(link, target);
        record.Links.Add(link);
        log($"Linked {link} -> {target}");

        if (PathList.Contains(Environment.GetEnvironmentVariable("PATH"), bin))
            return;

        var profile = Path.Combine(InstallLayout.HomeDirectory, ".profile");
        if (File.Exists(profile) && File.ReadAllText(profile).Contains(ProfileMarkerStart, StringComparison.Ordinal))
            return;

        try
        {
            var block = new StringBuilder()
                .AppendLine()
                .AppendLine(ProfileMarkerStart)
                .AppendLine("export PATH=\"$HOME/.local/bin:$PATH\"")
                .AppendLine(ProfileMarkerEnd)
                .ToString();

            File.AppendAllText(profile, block);
            record.ProfilePathModified = true;
            log("Added ~/.local/bin to PATH in ~/.profile. Open a new terminal.");
        }
        catch (Exception ex)
        {
            log("Could not edit ~/.profile: " + ex.Message);
        }
    }

    [SupportedOSPlatform("linux")]
    private static void RemoveLinuxPath(InstallRecord record, Action<string> log)
    {
        foreach (var link in record.Links)
        {
            try
            {
                var info = new FileInfo(link);
                if (info.Exists || info.LinkTarget is not null)
                {
                    info.Delete();
                    log("Removed " + link);
                }
            }
            catch (Exception ex)
            {
                log($"Could not remove {link}: {ex.Message}");
            }
        }

        if (!record.ProfilePathModified)
            return;

        try
        {
            var profile = Path.Combine(InstallLayout.HomeDirectory, ".profile");
            if (!File.Exists(profile))
                return;

            var lines = File.ReadAllLines(profile).ToList();
            var start = lines.FindIndex(line => line.Trim() == ProfileMarkerStart);
            if (start < 0)
                return;

            var end = lines.FindIndex(start, line => line.Trim() == ProfileMarkerEnd);
            if (end < 0)
                return;

            lines.RemoveRange(start, end - start + 1);
            File.WriteAllLines(profile, lines);
            log("Removed the ODT PATH block from ~/.profile.");
        }
        catch (Exception ex)
        {
            log("Could not edit ~/.profile: " + ex.Message);
        }
    }

    // -------------------------------------------------------------- shortcuts

    public static void CreateShortcuts(InstallRecord record, bool desktop, Action<string> log)
    {
        if (OperatingSystem.IsWindows())
            CreateWindowsShortcuts(record, desktop, log);
        else if (OperatingSystem.IsLinux())
            CreateLinuxShortcut(record, log);
    }

    [SupportedOSPlatform("windows")]
    private static void CreateWindowsShortcuts(InstallRecord record, bool desktop, Action<string> log)
    {
        var app = InstallLayout.FindGui(record.InstallDirectory);
        if (!File.Exists(app))
        {
            log("This payload has no desktop app, so no Start Menu shortcut was created (odt is installed).");
            return;
        }

        var startMenu = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft", "Windows", "Start Menu", "Programs");

        Directory.CreateDirectory(startMenu);
        var link = Path.Combine(startMenu, "Open Device Toolkit.lnk");
        CreateShellLink(link, app, "Open Device Toolkit - device diagnostics workbench");
        record.Shortcuts.Add(link);
        log("Start Menu shortcut: " + link);

        if (!desktop)
            return;

        var desktopDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (string.IsNullOrWhiteSpace(desktopDirectory) || !Directory.Exists(desktopDirectory))
            return;

        var desktopLink = Path.Combine(desktopDirectory, "Open Device Toolkit.lnk");
        CreateShellLink(desktopLink, app, "Open Device Toolkit");
        record.Shortcuts.Add(desktopLink);
        log("Desktop shortcut: " + desktopLink);
    }

    [SupportedOSPlatform("windows")]
    private static void CreateShellLink(string linkPath, string targetPath, string description)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("WScript.Shell is unavailable on this system.");

        dynamic shell = Activator.CreateInstance(shellType)
            ?? throw new InvalidOperationException("Could not create the WScript.Shell helper.");

        dynamic shortcut = shell.CreateShortcut(linkPath);
        shortcut.TargetPath = targetPath;
        shortcut.WorkingDirectory = Path.GetDirectoryName(targetPath) ?? string.Empty;
        shortcut.Description = description;
        shortcut.Save();
    }

    [SupportedOSPlatform("linux")]
    private static void CreateLinuxShortcut(InstallRecord record, Action<string> log)
    {
        var directory = Path.Combine(InstallLayout.HomeDirectory, ".local", "share", "applications");
        Directory.CreateDirectory(directory);

        var file = Path.Combine(directory, "opendevicektoolkit.desktop");
        var gui = InstallLayout.FindGui(record.InstallDirectory);
        var cli = InstallLayout.CliExecutable(record.InstallDirectory);
        var launch = gui ?? cli;

        var content = new StringBuilder()
            .AppendLine("[Desktop Entry]")
            .AppendLine("Type=Application")
            .AppendLine("Version=1.0")
            .AppendLine("Name=Open Device Toolkit")
            .AppendLine("GenericName=Hardware diagnostics workbench")
            .AppendLine("Comment=Inspect devices, validate firmware, analyse board photos and probe hardware")
            .AppendLine(gui is null ? $"Exec=\"{launch}\" --help" : $"Exec=\"{launch}\"")
            .AppendLine(gui is null ? "Terminal=true" : "Terminal=false")
            .AppendLine("Categories=Utility;Development;Electronics;")
            .AppendLine("Keywords=android;adb;fastboot;firmware;rp2040;hardware;")
            .AppendLine("StartupNotify=false")
            .ToString();

        File.WriteAllText(file, content);
        record.Shortcuts.Add(file);
        log("Application launcher: " + file);
    }

    public static void RemoveShortcuts(InstallRecord record, Action<string> log)
    {
        foreach (var path in record.Shortcuts)
        {
            if (!IsSafeToDelete(path))
                continue;

            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                    log("Removed " + path);
                }
            }
            catch (Exception ex)
            {
                log($"Could not remove {path}: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Only deletes files under the user's home directory or profile. The record
    /// is ours, but a tampered install.json must not be able to delete arbitrary
    /// files.
    /// </summary>
    private static bool IsSafeToDelete(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        try
        {
            var full = Path.GetFullPath(path);
            var home = Path.GetFullPath(InstallLayout.HomeDirectory)
                .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

            return full.StartsWith(home, OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal);
        }
        catch (Exception)
        {
            return false;
        }
    }

    // -------------------------------------------------------------- uninstall

    public static void CopySetupForUninstall(InstallRecord record, Action<string> log)
    {
        var processPath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(processPath) || !File.Exists(processPath))
        {
            log("No uninstaller copy was made (the setup path is unknown).");
            return;
        }

        if (!Path.GetFileName(processPath).Contains("OpenDeviceToolkitSetup", StringComparison.OrdinalIgnoreCase))
        {
            log("Running from a development host; no uninstaller copy was made.");
            return;
        }

        var destination = Path.Combine(record.InstallDirectory, InstallLayout.SetupExecutableName);
        if (!PathsEqual(processPath, destination))
        {
            File.Copy(processPath, destination, overwrite: true);
            EnsureExecutable(destination);
        }

        record.SetupCopyPath = destination;
        log("Uninstaller: " + destination);
    }

    public static void RegisterUninstall(InstallRecord record, Action<string> log)
    {
        if (!OperatingSystem.IsWindows())
            return;

        var setup = record.SetupCopyPath;
        if (string.IsNullOrWhiteSpace(setup) || !File.Exists(setup))
        {
            log("Skipped the Settings > Apps entry: no uninstaller copy is available.");
            return;
        }

        var app = InstallLayout.FindGui(record.InstallDirectory);
        var icon = app ?? setup;

        var values = new (string Name, string Type, string Value)[]
        {
            ("DisplayName", "REG_SZ", InstallLayout.ProductName),
            ("DisplayVersion", "REG_SZ", record.Version),
            ("Publisher", "REG_SZ", "OpenDeviceToolkit"),
            ("InstallLocation", "REG_SZ", record.InstallDirectory),
            ("DisplayIcon", "REG_SZ", icon),
            ("UninstallString", "REG_SZ", $"\"{setup}\" --uninstall"),
            ("QuietUninstallString", "REG_SZ", $"\"{setup}\" --uninstall --silent --yes"),
            ("NoModify", "REG_DWORD", "1"),
            ("NoRepair", "REG_DWORD", "1")
        };

        var complete = true;
        foreach (var (name, type, value) in values)
        {
            if (RunReg("add", UninstallKey, "/v", name, "/t", type, "/d", value, "/f"))
                continue;

            complete = false;
            log($"Could not write the Apps & Features value '{name}' (the install itself is unaffected).");
        }

        if (complete)
            log("Registered in Settings > Apps.");
    }

    public static void UnregisterUninstall(Action<string> log)
    {
        if (!OperatingSystem.IsWindows())
            return;

        if (RunReg("delete", UninstallKey, "/f"))
            log("Removed the Settings > Apps entry.");
    }

    [SupportedOSPlatform("windows")]
    private static bool RunReg(params string[] arguments)
    {
        try
        {
            var startInfo = new ProcessStartInfo("reg.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            foreach (var argument in arguments)
                startInfo.ArgumentList.Add(argument);

            using var process = Process.Start(startInfo);
            if (process is null)
                return false;

            process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // ------------------------------------------------------------------ misc

    public static void EnsureExecutable(string path)
    {
        if (OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;

        try
        {
            var mode = File.GetUnixFileMode(path);
            File.SetUnixFileMode(path, mode | UnixFileMode.UserExecute | UnixFileMode.GroupExecute);
        }
        catch (Exception)
        {
            // Best effort: the install still reports what it verified.
        }
    }

    public static bool PathsEqual(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            return false;

        try
        {
            var comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), comparison);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
