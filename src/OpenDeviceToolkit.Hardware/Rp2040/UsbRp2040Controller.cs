namespace OpenDeviceToolkit.Hardware.Rp2040;

/// <summary>
/// Reserved USB HID transport for the ODT RP2040 bridge.
///
/// The bridge firmware only exposes a USB CDC serial port, and the previous
/// "USB HID" implementation was a simulation that reported success without
/// talking to any device. Rather than pretending, this transport now reports
/// that it is not implemented and every operation fails explicitly. Use
/// <see cref="SerialRp2040Controller"/> (the Pico's /dev/ttyACM* or COMx port)
/// for real hardware.
/// </summary>
public sealed class UsbRp2040Controller : Rp2040ControllerBase
{
    /// <summary>Message returned to operators when the USB HID transport is selected.</summary>
    public const string UnsupportedMessage =
        "The USB HID transport is not implemented. The ODT RP2040 firmware exposes a USB CDC serial port instead: " +
        "select the serial transport and use the Pico port (/dev/ttyACM* on Linux, COMx on Windows).";

    public override Rp2040Mode CurrentMode { get; protected set; } = Rp2040Mode.Gpio;
    public override bool IsConnected { get; protected set; }

    /// <summary>No modes are available until this transport is actually implemented.</summary>
    public override IReadOnlyList<Rp2040Mode> AvailableModes { get; } = Array.Empty<Rp2040Mode>();

    /// <summary>Human-readable reason the last operation failed.</summary>
    public string? LastError { get; private set; } = UnsupportedMessage;

    public override Task<bool> ConnectAsync(CancellationToken ct = default)
    {
        IsConnected = false;
        LastError = UnsupportedMessage;
        return Task.FromResult(false);
    }

    public override Task DisconnectAsync(CancellationToken ct = default)
    {
        IsConnected = false;
        return Task.CompletedTask;
    }

    public override Task<bool> SwitchModeAsync(Rp2040Mode mode, CancellationToken ct = default)
    {
        LastError = UnsupportedMessage;
        return Task.FromResult(false);
    }

    public override Task<string> ExecuteCommandAsync(string command, CancellationToken ct = default) =>
        throw new Rp2040Exception(UnsupportedMessage);

    public override Task<byte[]> ReadAsync(int count, CancellationToken ct = default) =>
        throw new Rp2040Exception(UnsupportedMessage);

    public override Task<int> WriteAsync(byte[] data, CancellationToken ct = default) =>
        throw new Rp2040Exception(UnsupportedMessage);

    public override Task<LogicCapture> CaptureLogicAsync(
        IReadOnlyList<int> pins,
        TimeSpan duration,
        int sampleRateHz,
        CancellationToken ct = default) =>
        throw new Rp2040Exception(UnsupportedMessage);

    public override Task<double?> MeasureVoltageAsync(int pin, CancellationToken ct = default)
    {
        LastError = UnsupportedMessage;
        return Task.FromResult<double?>(null);
    }

    public override Task<bool> ConfigurePinsAsync(IReadOnlyList<Rp2040PinConfig> configs, CancellationToken ct = default)
    {
        LastError = UnsupportedMessage;
        return Task.FromResult(false);
    }

    public override void Dispose() => IsConnected = false;
}
