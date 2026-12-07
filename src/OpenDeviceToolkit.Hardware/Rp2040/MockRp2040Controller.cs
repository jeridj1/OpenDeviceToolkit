namespace OpenDeviceToolkit.Hardware.Rp2040;

/// <summary>
/// In-memory controller used for tests, UI demos, and dry runs without hardware.
/// It never claims to be real hardware: captures are a deterministic synthetic
/// square wave and voltages are a fixed nominal 3.3 V. Use a serial controller
/// (<see cref="SerialRp2040Controller"/>) for a real RP2040 bridge.
/// </summary>
public sealed class MockRp2040Controller : Rp2040ControllerBase
{
    /// <summary>Upper bound on simulated samples so a 1 MHz request cannot exhaust memory.</summary>
    public const int MaxSimulatedSamples = 100_000;

    private Rp2040Mode _currentMode = Rp2040Mode.Gpio;
    private bool _isConnected = true;

    public override Rp2040Mode CurrentMode { get => _currentMode; protected set => _currentMode = value; }
    public override bool IsConnected { get => _isConnected; protected set => _isConnected = value; }

    public override IReadOnlyList<Rp2040Mode> AvailableModes =>
        Enum.GetValues(typeof(Rp2040Mode)).Cast<Rp2040Mode>().ToList().AsReadOnly();

    public override Task<bool> ConnectAsync(CancellationToken ct = default)
    {
        IsConnected = true;
        return Task.FromResult(true);
    }

    public override Task DisconnectAsync(CancellationToken ct = default)
    {
        IsConnected = false;
        return Task.CompletedTask;
    }

    public override Task<bool> SwitchModeAsync(Rp2040Mode mode, CancellationToken ct = default)
    {
        CurrentMode = mode;
        return Task.FromResult(true);
    }

    public override Task<string> ExecuteCommandAsync(string command, CancellationToken ct = default) =>
        Task.FromResult($"MOCK: {command}");

    public override Task<byte[]> ReadAsync(int count, CancellationToken ct = default) =>
        Task.FromResult(count <= 0 ? Array.Empty<byte>() : CreateWaveform(count, 0));

    public override Task<int> WriteAsync(byte[] data, CancellationToken ct = default) =>
        Task.FromResult(data?.Length ?? 0);

    /// <summary>
    /// Produces a deterministic ~1 kHz square wave (per pin, with a half-period offset
    /// between pins) with monotonically increasing timestamps. Samples are generated
    /// as fast as possible instead of sleeping for the requested wall-clock duration,
    /// and cancellation is honoured throughout.
    /// </summary>
    public override async Task<LogicCapture> CaptureLogicAsync(
        IReadOnlyList<int> pins,
        TimeSpan duration,
        int sampleRateHz,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pins);
        if (pins.Count == 0)
            throw new ArgumentException("At least one pin is required.", nameof(pins));
        if (sampleRateHz <= 0)
            throw new ArgumentOutOfRangeException(nameof(sampleRateHz), "Sample rate must be positive.");
        if (duration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(duration), "Capture duration must be positive.");

        var requested = (long)Math.Ceiling(duration.TotalSeconds * sampleRateHz);
        var count = (int)Math.Clamp(requested, 1, MaxSimulatedSamples);
        var halfPeriod = Math.Max(1, sampleRateHz / 2000); // ~1 kHz square wave
        var pinsList = pins.Distinct().ToList();

        var samples = new List<LogicSample>(count);
        for (var i = 0; i < count; i++)
        {
            if ((i & 0x3FF) == 0)
                await Task.Delay(0, ct).ConfigureAwait(false); // yield + observe cancellation

            var states = new bool[pinsList.Count];
            for (var p = 0; p < pinsList.Count; p++)
                states[p] = ((i / halfPeriod) + p) % 2 == 0;

            samples.Add(new LogicSample(TimeSpan.FromSeconds(i / (double)sampleRateHz), states));
        }

        CurrentMode = Rp2040Mode.LogicAnalyzer;
        return new LogicCapture(
            DateTime.UtcNow,
            TimeSpan.FromSeconds(count / (double)sampleRateHz),
            sampleRateHz,
            pinsList.AsReadOnly(),
            samples.AsReadOnly());
    }

    public override Task<double?> MeasureVoltageAsync(int pin, CancellationToken ct = default)
    {
        // ADC0 (GPIO26) reads the nominal 3.3 V rail; other pins are not measured.
        return Task.FromResult<double?>(pin == SerialRp2040Controller.VoltageMeasurementPin ? 3.3 : null);
    }

    public override Task<bool> ConfigurePinsAsync(IReadOnlyList<Rp2040PinConfig> configs, CancellationToken ct = default) =>
        Task.FromResult(configs is not null);

    private static byte[] CreateWaveform(int count, int pinOffset)
    {
        var buffer = new byte[count];
        for (var i = 0; i < count; i++)
            buffer[i] = (byte)(((i / 500) + pinOffset) % 2 == 0 ? 0x01 : 0x00);
        return buffer;
    }

    public override void Dispose() => IsConnected = false;
}
