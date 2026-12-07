namespace OpenDeviceToolkit.Hardware.Rp2040;

/// <summary>
/// Creates <see cref="IRp2040Controller"/> instances for the available transports.
///
/// Real hardware talks over the Pico's USB CDC serial port on every supported
/// platform (Debian Linux: /dev/ttyACM*, Windows 11: COMx). The mock controller
/// is only returned when it is explicitly requested, so the application never
/// silently "succeeds" against a simulated device.
/// </summary>
public static class Rp2040ControllerFactory
{
    private static IRp2040Controller? _defaultController;
    private static TransportType _defaultTransport = TransportType.Serial;

    /// <summary>Gets (and caches) the default controller for the current transport.</summary>
    public static IRp2040Controller GetController()
    {
        _defaultController ??= CreateForPlatform();
        return _defaultController;
    }

    /// <summary>Gets a controller for a specific transport, replacing the cached default.</summary>
    public static IRp2040Controller GetController(TransportType transport)
    {
        _defaultTransport = transport;
        _defaultController = Create(transport);
        return _defaultController;
    }

    /// <summary>Creates a new controller for a transport without touching the cached default.</summary>
    public static IRp2040Controller Create(TransportType transport) => transport switch
    {
        TransportType.Serial => new SerialRp2040Controller(),
        TransportType.Usb => new UsbRp2040Controller(),
        _ => new MockRp2040Controller()
    };

    /// <summary>Creates a serial controller on a specific port and baud rate.</summary>
    public static IRp2040Controller Create(TransportType transport, string portName, int baudRate = SerialRp2040Controller.DefaultBaudRate)
    {
        if (transport == TransportType.Usb)
            return new UsbRp2040Controller();
        return new SerialRp2040Controller(portName, baudRate);
    }

    /// <summary>
    /// Creates the platform default: a serial controller pointed at the most likely
    /// Pico port when one is present, otherwise a serial controller that will
    /// auto-detect a port when it connects.
    /// </summary>
    public static IRp2040Controller CreateForPlatform()
    {
        var port = FindLikelyPicoPort();
        return port is null
            ? new SerialRp2040Controller()
            : new SerialRp2040Controller(port);
    }

    /// <summary>Sets the transport used by <see cref="GetController()"/>.</summary>
    public static void SetDefaultTransport(TransportType transport)
    {
        _defaultTransport = transport;
        _defaultController = null;
    }

    /// <summary>Lists serial ports currently reported by the operating system.</summary>
    public static IReadOnlyList<string> ListSerialPorts() => SerialRp2040Controller.GetCandidatePorts();

    /// <summary>
    /// Returns the best guess for the Pico's port, or null when no serial ports exist.
    /// /dev/ttyACM* (Pico CDC) is preferred over USB-serial adapters.
    /// </summary>
    public static string? FindLikelyPicoPort()
    {
        var ports = SerialRp2040Controller.GetCandidatePorts();
        return ports.Count == 0 ? null : ports[0];
    }
}

/// <summary>Transports ODT can target. Only <see cref="Serial"/> is implemented.</summary>
public enum TransportType { Serial, Usb, Bluetooth, Network }
