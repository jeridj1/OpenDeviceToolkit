using System.Globalization;

namespace OpenDeviceToolkit.Core;

/// <summary>
/// Represents information about a USB device.
/// </summary>
public sealed record UsbDeviceInfo(
    string DeviceId,
    string? Name,
    string? Description,
    string? Manufacturer,
    string? DriverVersion,
    string? DriverProvider,
    string? DriverDate,
    string? UsbClass,
    string? UsbSubclass,
    string? UsbProtocol,
    int? VendorId,
    int? ProductId,
    string? LocationInfo,
    bool IsConnected)
{
    /// <summary>
    /// Gets a user-friendly display name for the device.
    /// </summary>
    public string DisplayName => !string.IsNullOrWhiteSpace(Name)
        ? Name
        : !string.IsNullOrWhiteSpace(Description)
            ? Description
            : DeviceId;

    /// <summary>
    /// Gets a string representation of the VID/PID.
    /// </summary>
    public string VidPid => VendorId.HasValue && ProductId.HasValue
        ? $"VID_{VendorId:X4}&PID_{ProductId:X4}"
        : string.Empty;
}

/// <summary>
/// Enumerates connected USB devices and their driver information.
/// Windows uses WMI; Linux reads /sys/bus/usb (no root required for the
/// descriptors exposed there). Other platforms report an empty inventory
/// rather than guessing.
/// </summary>
public sealed class UsbDeviceEnumerator
{
    private readonly AppLogger? _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="UsbDeviceEnumerator"/> class.
    /// </summary>
    public UsbDeviceEnumerator(AppLogger? logger = null)
    {
        _logger = logger;
    }

    /// <summary>True when this platform has a real enumeration backend.</summary>
    public static bool IsSupported => OperatingSystem.IsWindows() || OperatingSystem.IsLinux();

    /// <summary>Backend in use, for diagnostics.</summary>
    public static string BackendDescription =>
        OperatingSystem.IsWindows() ? "WMI (Win32_USBControllerDevice / Win32_PnPEntity)"
        : OperatingSystem.IsLinux() ? "/sys/bus/usb/devices"
        : "unsupported on this platform";

    /// <summary>
    /// Enumerates all connected USB devices.
    /// </summary>
    public IReadOnlyList<UsbDeviceInfo> EnumerateDevices()
    {
        try
        {
            if (OperatingSystem.IsWindows())
                return EnumerateWindows();
            if (OperatingSystem.IsLinux())
                return EnumerateLinux();

            return Array.Empty<UsbDeviceInfo>();
        }
        catch (Exception ex)
        {
            _logger?.Error("Failed to enumerate USB devices", ex);
            return Array.Empty<UsbDeviceInfo>();
        }
    }

    // ---------------------------------------------------------------- Linux

    private IReadOnlyList<UsbDeviceInfo> EnumerateLinux()
    {
        const string sysRoot = "/sys/bus/usb/devices";
        var devices = new List<UsbDeviceInfo>();

        if (!Directory.Exists(sysRoot))
        {
            _logger?.Warning("USB inventory unavailable: /sys/bus/usb/devices does not exist.");
            return devices;
        }

        foreach (var directory in Directory.EnumerateDirectories(sysRoot).OrderBy(d => d, StringComparer.Ordinal))
        {
            try
            {
                var vendorHex = ReadSysValue(directory, "idVendor");
                var productHex = ReadSysValue(directory, "idProduct");
                if (vendorHex is null || productHex is null)
                    continue; // Interface nodes (e.g. 1-1:1.0) carry no device IDs.

                var vendorId = int.Parse(vendorHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                var productId = int.Parse(productHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                var manufacturer = ReadSysValue(directory, "manufacturer");
                var product = ReadSysValue(directory, "product");
                var serial = ReadSysValue(directory, "serial");
                var bus = ReadSysValue(directory, "busnum");
                var port = ReadSysValue(directory, "devnum");
                var speed = ReadSysValue(directory, "speed");

                var node = Path.GetFileName(directory);
                var location = FormatUsbLocation(bus, port, speed);
                var name = string.IsNullOrWhiteSpace(product)
                    ? $"USB {vendorId:X4}:{productId:X4}"
                    : product;

                devices.Add(new UsbDeviceInfo(
                    DeviceId: node,
                    Name: name,
                    Description: product,
                    Manufacturer: manufacturer,
                    DriverVersion: null,
                    DriverProvider: null,
                    DriverDate: null,
                    UsbClass: ReadSysValue(directory, "bDeviceClass"),
                    UsbSubclass: ReadSysValue(directory, "bDeviceSubClass"),
                    UsbProtocol: ReadSysValue(directory, "bDeviceProtocol"),
                    VendorId: vendorId,
                    ProductId: productId,
                    LocationInfo: string.IsNullOrWhiteSpace(serial) ? location : location + " serial=" + serial,
                    IsConnected: true));
            }
            catch (Exception ex)
            {
                _logger?.Warning($"Skipped USB sysfs entry '{directory}': {ex.Message}");
            }
        }

        return devices;
    }

    private static string? ReadSysValue(string directory, string fileName)
    {
        var path = Path.Combine(directory, fileName);
        if (!File.Exists(path))
            return null;

        try
        {
            var value = File.ReadAllText(path).Trim();
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        catch
        {
            return null;
        }
    }

    private static string FormatUsbLocation(string? bus, string? devnum, string? speed)
    {
        var location = "sysfs";
        if (int.TryParse(bus, out var busNumber) && int.TryParse(devnum, out var deviceNumber))
            location = string.Format(CultureInfo.InvariantCulture, "bus {0} device {1} (/dev/bus/usb/{0:D3}/{1:D3})", busNumber, deviceNumber);
        if (!string.IsNullOrWhiteSpace(speed))
            location += " " + speed + "Mbps";
        return location;
    }

    // -------------------------------------------------------------- Windows

    private IReadOnlyList<UsbDeviceInfo> EnumerateWindows()
    {
        // System.Management is Windows-only; this method is only reached on Windows.
        var devices = new List<UsbDeviceInfo>();

        try
        {
            using var searcher = new System.Management.ManagementObjectSearcher(
                "SELECT * FROM Win32_USBControllerDevice");

            foreach (var controllerDevice in searcher.Get())
            {
                try
                {
                    var dependent = (System.Management.ManagementObject)controllerDevice["Dependent"];
                    var deviceId = dependent["DeviceID"]?.ToString() ?? string.Empty;

                    var pnpEntity = GetPnpEntity(deviceId);
                    var (vendorId, productId) = ParseVidPid(deviceId);
                    var (driverVersion, driverProvider, driverDate) = GetDriverInfo(deviceId);

                    devices.Add(new UsbDeviceInfo(
                        DeviceId: deviceId,
                        Name: pnpEntity?.GetPropertyValue("Name")?.ToString(),
                        Description: pnpEntity?.GetPropertyValue("Description")?.ToString(),
                        Manufacturer: pnpEntity?.GetPropertyValue("Manufacturer")?.ToString(),
                        DriverVersion: driverVersion,
                        DriverProvider: driverProvider,
                        DriverDate: driverDate,
                        UsbClass: pnpEntity?.GetPropertyValue("USBClass")?.ToString(),
                        UsbSubclass: pnpEntity?.GetPropertyValue("USBSubClass")?.ToString(),
                        UsbProtocol: pnpEntity?.GetPropertyValue("USBProtocol")?.ToString(),
                        VendorId: vendorId,
                        ProductId: productId,
                        LocationInfo: pnpEntity?.GetPropertyValue("LocationInfo")?.ToString(),
                        IsConnected: true));
                }
                catch (Exception ex)
                {
                    _logger?.Warning($"Error processing USB controller device: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.Error("Failed to enumerate USB devices via WMI", ex);
        }

        // PnP entities catch devices WMI's controller association misses (e.g. ADB interfaces).
        try
        {
            using var pnpSearcher = new System.Management.ManagementObjectSearcher(
                "SELECT * FROM Win32_PnPEntity WHERE PNPClass = 'USB' OR PNPClass = 'AndroidAdbInterface'");

            foreach (var pnpEntity in pnpSearcher.Get())
            {
                try
                {
                    var deviceId = pnpEntity["DeviceID"]?.ToString() ?? string.Empty;
                    if (devices.Any(d => d.DeviceId == deviceId))
                        continue;

                    var (vendorId, productId) = ParseVidPid(deviceId);
                    var (driverVersion, driverProvider, driverDate) = GetDriverInfo(deviceId);

                    devices.Add(new UsbDeviceInfo(
                        DeviceId: deviceId,
                        Name: pnpEntity["Name"]?.ToString(),
                        Description: pnpEntity["Description"]?.ToString(),
                        Manufacturer: pnpEntity["Manufacturer"]?.ToString(),
                        DriverVersion: driverVersion,
                        DriverProvider: driverProvider,
                        DriverDate: driverDate,
                        UsbClass: pnpEntity["USBClass"]?.ToString(),
                        UsbSubclass: pnpEntity["USBSubClass"]?.ToString(),
                        UsbProtocol: pnpEntity["USBProtocol"]?.ToString(),
                        VendorId: vendorId,
                        ProductId: productId,
                        LocationInfo: pnpEntity["LocationInfo"]?.ToString(),
                        IsConnected: true));
                }
                catch (Exception ex)
                {
                    _logger?.Warning($"Error processing PnP entity: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.Error("Failed to enumerate PnP entities via WMI", ex);
        }

        return devices;
    }

    private static System.Management.ManagementObject? GetPnpEntity(string deviceId)
    {
        try
        {
            var query = $"SELECT * FROM Win32_PnPEntity WHERE DeviceID = '{deviceId.Replace("\\", "\\\\")}'";
            using var searcher = new System.Management.ManagementObjectSearcher(query);
            using var results = searcher.Get();
            return results.Cast<System.Management.ManagementObject>().FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Parses Vendor ID and Product ID from a device ID string
    /// (USB\VID_XXXX&amp;PID_XXXX\XXXX).
    /// </summary>
    private static (int? VendorId, int? ProductId) ParseVidPid(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return (null, null);

        var vidIndex = deviceId.IndexOf("VID_", StringComparison.OrdinalIgnoreCase);
        var pidIndex = deviceId.IndexOf("PID_", StringComparison.OrdinalIgnoreCase);
        if (vidIndex < 0 || pidIndex < 0 || vidIndex + 8 > deviceId.Length || pidIndex + 8 > deviceId.Length)
            return (null, null);

        try
        {
            var vidStr = deviceId.Substring(vidIndex + 4, 4);
            var pidStr = deviceId.Substring(pidIndex + 4, 4);

            if (int.TryParse(vidStr, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var vendorId) &&
                int.TryParse(pidStr, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var productId))
                return (vendorId, productId);
        }
        catch
        {
            // Parsing failed: report unknown rather than a guess.
        }

        return (null, null);
    }

    private static (string? Version, string? Provider, string? Date) GetDriverInfo(string deviceId)
    {
        try
        {
            var query = $"ASSOCIATORS OF {{Win32_PnPEntity.DeviceID='{deviceId.Replace("\\", "\\\\")}'}} WHERE AssocClass = Win32_PnPEntityDriver";
            using var searcher = new System.Management.ManagementObjectSearcher(query);
            using var results = searcher.Get();

            foreach (var driver in results.Cast<System.Management.ManagementObject>())
            {
                var version = driver["DriverVersion"]?.ToString();
                var provider = driver["ProviderName"]?.ToString();
                var date = driver["DriverDate"]?.ToString();

                if (!string.IsNullOrWhiteSpace(version) || !string.IsNullOrWhiteSpace(provider) || !string.IsNullOrWhiteSpace(date))
                    return (version, provider, date);
            }
        }
        catch
        {
            // Driver info not available
        }

        return (null, null, null);
    }

    // -------------------------------------------------------------- Shared

    /// <summary>
    /// Filters devices to only Android devices (based on VID/PID or interface class).
    /// </summary>
    public IReadOnlyList<UsbDeviceInfo> GetAndroidDevices(IEnumerable<UsbDeviceInfo>? devices = null)
    {
        var allDevices = devices ?? EnumerateDevices();
        var androidDevices = new List<UsbDeviceInfo>();

        // Known Android USB VIDs (Google, LG, Samsung, etc.)
        var androidVendors = new HashSet<int>
        {
            0x18D1, // Google
            0x1004, // LG
            0x04E8, // Samsung
            0x2207, // HTC
            0x0BB4, // HTC
            0x2717, // OnePlus
            0x2976, // Xiaomi
            0x05C6, // Qualcomm
            0x0FCE, // Sony
            0x19D2, // ZTE
            0x201E, // Haier
            0x22B8, // Motorola
            0x2A47, // Oppo
            0x2C3F, // Realme
            0x2E1A, // Vivo
            0x2E8A, // Raspberry Pi (Pico / RP2040 bridge)
        };

        foreach (var device in allDevices)
        {
            if (device.VendorId.HasValue && androidVendors.Contains(device.VendorId.Value))
            {
                androidDevices.Add(device);
                continue;
            }

            if (string.Equals(device.UsbClass, "FF", StringComparison.OrdinalIgnoreCase) &&
                device.UsbSubclass == "42" && device.UsbProtocol == "01")
            {
                androidDevices.Add(device);
                continue;
            }

            if (device.DeviceId.Contains("AndroidAdbInterface", StringComparison.OrdinalIgnoreCase) ||
                device.DeviceId.Contains("ADB", StringComparison.OrdinalIgnoreCase) ||
                device.Name?.Contains("ADB", StringComparison.OrdinalIgnoreCase) == true ||
                device.Description?.Contains("ADB", StringComparison.OrdinalIgnoreCase) == true)
                androidDevices.Add(device);
        }

        return androidDevices;
    }

    /// <summary>
    /// Checks if a specific Android device is connected via USB.
    /// </summary>
    public bool IsAndroidDeviceConnected(string serialNumber)
    {
        if (string.IsNullOrWhiteSpace(serialNumber))
            return false;

        foreach (var device in EnumerateDevices())
        {
            if (device.DeviceId.Contains(serialNumber, StringComparison.OrdinalIgnoreCase) ||
                (device.Name?.Contains(serialNumber, StringComparison.OrdinalIgnoreCase) ?? false))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Gets a summary of USB device inventory for diagnostics.
    /// </summary>
    public DiagnosticItem GetUsbInventorySummary()
    {
        if (!IsSupported)
        {
            return new DiagnosticItem("USB Device Inventory", DiagnosticStatus.Warning,
                "USB enumeration is not implemented on " + PlatformPaths.PlatformName,
                "Android devices can still be reached through ADB if platform-tools is installed.");
        }

        try
        {
            var devices = EnumerateDevices();
            var androidDevices = GetAndroidDevices(devices);
            var otherDevices = devices.Count - androidDevices.Count;
            var summary = $"{devices.Count} USB devices, {androidDevices.Count} Android/RP2040, {otherDevices} other";

            return new DiagnosticItem("USB Device Inventory",
                devices.Count > 0 ? DiagnosticStatus.Pass : DiagnosticStatus.Warning,
                summary,
                "Backend: " + BackendDescription);
        }
        catch (Exception ex)
        {
            return new DiagnosticItem("USB Device Inventory", DiagnosticStatus.Fail, "Error enumerating devices", ex.Message);
        }
    }
}
