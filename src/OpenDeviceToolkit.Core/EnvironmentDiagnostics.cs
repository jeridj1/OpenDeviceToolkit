using System.Runtime.InteropServices;

namespace OpenDeviceToolkit.Core;

public enum DiagnosticStatus
{
    Pass,
    Warning,
    Fail,
    Unknown
}

public sealed record DiagnosticItem(string Name, DiagnosticStatus Status, string Value, string? Evidence = null);

/// <summary>
/// Read-only environment checks: platform, runtime, workspace writability,
/// ADB/Fastboot availability, USB inventory and Android device presence.
/// Every check reports Pass, Warning, Fail or Unknown — a check that cannot be
/// performed on this platform says so instead of pretending to pass.
/// </summary>
public sealed class EnvironmentDiagnostics
{
    private readonly Workspace _workspace;
    private readonly ToolLocator _tools;
    private readonly CommandRunner _runner;
    private readonly UsbDeviceEnumerator? _usbEnumerator;

    public EnvironmentDiagnostics(Workspace workspace, CommandRunner runner, UsbDeviceEnumerator? usbEnumerator = null)
    {
        _workspace = workspace;
        _tools = new ToolLocator(workspace);
        _runner = runner;
        _usbEnumerator = usbEnumerator ?? (UsbDeviceEnumerator.IsSupported ? new UsbDeviceEnumerator() : null);
    }

    public async Task<IReadOnlyList<DiagnosticItem>> RunAsync(CancellationToken cancellationToken = default)
    {
        var results = new List<DiagnosticItem>
        {
            new("Operating system", DiagnosticStatus.Pass,
                RuntimeInformation.OSDescription,
                PlatformPaths.PlatformName + " (" + RuntimeInformation.OSArchitecture + ")"),
            new("Process architecture", RuntimeInformation.ProcessArchitecture == Architecture.X64 ? DiagnosticStatus.Pass : DiagnosticStatus.Warning,
                RuntimeInformation.ProcessArchitecture.ToString()),
            new(".NET runtime", DiagnosticStatus.Pass, Environment.Version.ToString()),
            new("Configuration", DiagnosticStatus.Pass,
                AppConfig.LoadedFrom ?? "defaults (no configuration file found)",
                "User config path: " + AppConfig.UserConfigPath)
        };

        _workspace.EnsureDirectories();
        results.Add(CheckWorkspace());

        results.Add(await CheckToolAsync("ADB", "adb", "version", cancellationToken));
        results.Add(await CheckToolAsync("Fastboot", "fastboot", "--version", cancellationToken));

        if (_usbEnumerator is not null)
        {
            results.Add(_usbEnumerator.GetUsbInventorySummary());
            results.Add(CheckAndroidDevices());
        }
        else
        {
            results.Add(new DiagnosticItem("USB Device Inventory", DiagnosticStatus.Warning,
                "USB enumeration is not implemented on " + PlatformPaths.PlatformName,
                "Android devices can still be reached through ADB."));
        }

        if (PlatformPaths.IsLinux)
        {
            results.Add(CheckLinuxUsbAccess());
            results.Add(CheckLinuxSerialAccess());
        }

        return results;
    }

    private DiagnosticItem CheckWorkspace()
    {
        try
        {
            var probe = Path.Combine(_workspace.Logs, ".write-test");
            File.WriteAllText(probe, "Open Device Toolkit workspace write test.");
            File.Delete(probe);
            return new DiagnosticItem("Workspace", DiagnosticStatus.Pass, _workspace.Root, "Read/write test succeeded.");
        }
        catch (Exception ex)
        {
            return new DiagnosticItem("Workspace", DiagnosticStatus.Fail, _workspace.Root, ex.Message);
        }
    }

    private DiagnosticItem CheckAndroidDevices()
    {
        if (_usbEnumerator == null)
            return new DiagnosticItem("Android Devices", DiagnosticStatus.Unknown, "USB enumerator not available");

        try
        {
            var androidDevices = _usbEnumerator.GetAndroidDevices();
            if (androidDevices.Count == 0)
                return new DiagnosticItem("Android Devices", DiagnosticStatus.Warning, "No Android devices detected via USB");

            var deviceNames = string.Join(", ", androidDevices.Select(d =>
                !string.IsNullOrWhiteSpace(d.Name) ? d.Name : d.VidPid));
            return new DiagnosticItem("Android Devices", DiagnosticStatus.Pass,
                $"{androidDevices.Count} device(s): {deviceNames}");
        }
        catch (Exception ex)
        {
            return new DiagnosticItem("Android Devices", DiagnosticStatus.Fail, "Error detecting Android devices", ex.Message);
        }
    }

    /// <summary>
    /// On Linux, ADB needs read/write access to the USB device nodes. Without a
    /// udev rule or plugdev membership, list access works but opening fails.
    /// </summary>
    private static DiagnosticItem CheckLinuxUsbAccess()
    {
        const string busRoot = "/dev/bus/usb";
        if (!Directory.Exists(busRoot))
        {
            return new DiagnosticItem("USB permissions", DiagnosticStatus.Unknown,
                busRoot + " does not exist",
                "No USB bus nodes are exposed in this environment.");
        }

        try
        {
            var readable = Directory.EnumerateFiles(busRoot, "*", SearchOption.AllDirectories)
                .Count(path =>
                {
                    try
                    {
                        using var stream = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
                        return true;
                    }
                    catch
                    {
                        return false;
                    }
                });

            return readable > 0
                ? new DiagnosticItem("USB permissions", DiagnosticStatus.Pass,
                    readable + " USB device node(s) are writable by this user")
                : new DiagnosticItem("USB permissions", DiagnosticStatus.Warning,
                    "No USB device node is writable by this user",
                    "Install the ODT udev rules and add yourself to the plugdev group (sudo scripts/install-linux.sh --udev), then replug the device.");
        }
        catch (Exception ex)
        {
            return new DiagnosticItem("USB permissions", DiagnosticStatus.Unknown, "Could not inspect " + busRoot, ex.Message);
        }
    }

    private static DiagnosticItem CheckLinuxSerialAccess()
    {
        var group = Environment.GetEnvironmentVariable("USER") ?? Environment.GetEnvironmentVariable("LOGNAME") ?? "current user";
        var ports = SafeSerialPorts();

        if (ports.Count == 0)
        {
            return new DiagnosticItem("Serial ports", DiagnosticStatus.Unknown,
                "No serial ports reported",
                "The RP2040 bridge appears as /dev/ttyACM* once its firmware runs.");
        }

        return new DiagnosticItem("Serial ports", DiagnosticStatus.Pass,
            string.Join(", ", ports),
            "If opening a port fails, add " + group + " to the dialout group: sudo usermod -aG dialout " + group);
    }

    private static IReadOnlyList<string> SafeSerialPorts()
    {
        try
        {
            return System.IO.Ports.SerialPort.GetPortNames().OrderBy(p => p, StringComparer.Ordinal).ToList();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private async Task<DiagnosticItem> CheckToolAsync(
        string displayName,
        string executableName,
        string arguments,
        CancellationToken cancellationToken)
    {
        var tool = _tools.Find(executableName);
        if (!tool.Found || string.IsNullOrWhiteSpace(tool.Path))
        {
            return new DiagnosticItem(displayName, DiagnosticStatus.Warning, "Not found",
                "Checked the workspace Tools folder, common Android SDK locations (including ANDROID_HOME/ANDROID_SDK_ROOT) and PATH.");
        }

        try
        {
            var result = await _runner.RunAsync(tool.Path, arguments, timeout: TimeSpan.FromSeconds(10), cancellationToken: cancellationToken);
            var firstLine = FirstNonEmptyLine(result.StandardOutput + Environment.NewLine + result.StandardError);
            if (!result.Success)
                return new DiagnosticItem(displayName, DiagnosticStatus.Fail, "Found, but failed to run", firstLine);

            return new DiagnosticItem(displayName, DiagnosticStatus.Pass, firstLine, tool.Path);
        }
        catch (Exception ex)
        {
            return new DiagnosticItem(displayName, DiagnosticStatus.Fail, "Found, but could not execute", ex.Message);
        }
    }

    private static string FirstNonEmptyLine(string text)
    {
        var line = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
        return string.IsNullOrWhiteSpace(line) ? "Version command returned no output" : line;
    }
}
