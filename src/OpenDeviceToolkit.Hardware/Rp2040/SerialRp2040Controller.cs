using System.Globalization;
using System.IO.Ports;

namespace OpenDeviceToolkit.Hardware.Rp2040;

/// <summary>
/// Serial transport for the ODT RP2040 bridge firmware.
///
/// The controller speaks the firmware's real line protocol (see
/// firmware/rp2040-bridge/main.c and README.md):
///   HELLO                         -> HELLO &lt;version&gt; &lt;protocol&gt; &lt;capabilities...&gt;
///   SAFE                          -> OK SAFE            (all configured pins high impedance)
///   VOLTAGE                       -> VOLTAGE &lt;volts&gt;    (ADC0 / GPIO26 only)
///   SNIFF pin,pin,...             -> OK SNIFF &lt;count&gt;   (configure pins as high-impedance inputs)
///   CAPTURE pin rate_hz word_count-&gt; CAPTURE &lt;rate&gt; &lt;words&gt; &lt;hex words...&gt;
///
/// Firmware limits that are enforced here instead of being hidden:
///   * one pin per CAPTURE command (multi-pin captures run sequentially),
///   * at most 1024 capture words (32768 samples) per capture,
///   * voltage measurement is only available on GPIO26,
///   * pins are only ever configured as high-impedance inputs; the firmware has no
///     output/drive or protocol-engine modes, so those requests report failure.
///
/// The firmware packs 32 samples per 32-bit word, oldest sample in bit 31.
/// </summary>
public sealed class SerialRp2040Controller : Rp2040ControllerBase
{
    /// <summary>Default baud rate of the bridge firmware's USB CDC port.</summary>
    public const int DefaultBaudRate = 115200;

    /// <summary>Firmware capture buffer size in 32-bit words (CAPTURE_WORDS in main.c).</summary>
    public const int FirmwareMaxCaptureWords = 1024;

    /// <summary>Samples packed into one 32-bit capture word.</summary>
    public const int SamplesPerWord = 32;

    /// <summary>ADC channel exposed by the firmware (GPIO26 = ADC0).</summary>
    public const int VoltageMeasurementPin = 26;

    private const int FirmwareMaxPins = 8;
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan DefaultCommandTimeout = TimeSpan.FromSeconds(5);

    private readonly object _sync = new();
    private SerialPort? _port;
    private readonly int _baudRate;
    private string? _portName;
    private Rp2040Info? _info;

    public override Rp2040Mode CurrentMode { get; protected set; } = Rp2040Mode.Gpio;
    public override bool IsConnected { get; protected set; }

    /// <summary>
    /// Modes the firmware actually implements: high-impedance GPIO observation and
    /// logic capture. Protocol engines (UART/SPI/I2C/SWD/JTAG/CMSIS-DAP/1-Wire/CAN)
    /// are listed on the roadmap but are not present in the firmware, so they are
    /// deliberately absent here rather than reported as available.
    /// </summary>
    public override IReadOnlyList<Rp2040Mode> AvailableModes { get; } =
        new[] { Rp2040Mode.Gpio, Rp2040Mode.LogicAnalyzer };

    /// <summary>Port the controller is (or was last) connected to.</summary>
    public string? PortName => _portName;

    /// <summary>Identity reported by the firmware's HELLO handshake, when connected.</summary>
    public Rp2040Info? Info => _info;

    /// <summary>Human-readable reason the last operation failed, when it did.</summary>
    public string? LastError { get; private set; }

    public SerialRp2040Controller(string? portName = null, int baudRate = DefaultBaudRate)
    {
        _portName = string.IsNullOrWhiteSpace(portName) ? null : portName.Trim();
        _baudRate = baudRate > 0 ? baudRate : DefaultBaudRate;
    }

    public override Task<bool> ConnectAsync(CancellationToken ct = default)
    {
        lock (_sync)
        {
            if (IsConnected) return Task.FromResult(true);

            try
            {
                ct.ThrowIfCancellationRequested();

                var portName = _portName;
                if (string.IsNullOrEmpty(portName))
                    portName = AutoDetectPort(ct);

                if (string.IsNullOrEmpty(portName))
                {
                    LastError = DescribeNoPort();
                    return Task.FromResult(false);
                }

                var port = new SerialPort(portName, _baudRate)
                {
                    Handshake = Handshake.None,
                    Parity = Parity.None,
                    DataBits = 8,
                    StopBits = StopBits.One,
                    ReadTimeout = 1000,
                    WriteTimeout = 2000,
                    NewLine = "\n",
                    DtrEnable = true,
                    RtsEnable = true
                };
                port.Open();
                _port = port;
                _portName = portName;
                IsConnected = true;

                var hello = SendCommandCore("HELLO", HandshakeTimeout);
                // The board prints ODT_READY on boot, which SendCommandCore skips; retry
                // briefly in case the firmware was still starting when the port opened.
                for (var attempt = 0; attempt < 3 && hello is not null && !IsHello(hello); attempt++)
                    hello = SendCommandCore("HELLO", HandshakeTimeout);

                if (hello is not null && IsHello(hello))
                {
                    _info = ParseHello(hello);
                    CurrentMode = Rp2040Mode.Gpio;
                    LastError = null;
                    return Task.FromResult(true);
                }

                DisconnectCore();
                LastError = $"Opened '{portName}' but the ODT RP2040 firmware did not answer HELLO. " +
                            "Check that the ODT bridge firmware is flashed and that the port is the Pico's USB CDC port.";
                return Task.FromResult(false);
            }
            catch (OperationCanceledException)
            {
                DisconnectCore();
                throw;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                DisconnectCore();
                LastError = $"Could not open the serial port: {ex.Message}";
                return Task.FromResult(false);
            }
        }
    }

    public override Task DisconnectAsync(CancellationToken ct = default)
    {
        lock (_sync)
            DisconnectCore();
        return Task.CompletedTask;
    }

    public override async Task<bool> SwitchModeAsync(Rp2040Mode mode, CancellationToken ct = default)
    {
        if (!AvailableModes.Contains(mode))
        {
            LastError = $"The ODT RP2040 firmware does not implement {mode}; available modes: " +
                        string.Join(", ", AvailableModes) + ".";
            return false;
        }

        if (!IsConnected && !await ConnectAsync(ct).ConfigureAwait(false))
            return false;

        if (mode == Rp2040Mode.Gpio)
        {
            // "GPIO mode" means every configured pin returns to high impedance.
            var response = await SendCommandAsync("SAFE", DefaultCommandTimeout, ct).ConfigureAwait(false);
            if (response is null || !response.StartsWith("OK", StringComparison.OrdinalIgnoreCase))
            {
                LastError = response is null ? "SAFE timed out." : "Firmware rejected SAFE: " + response;
                return false;
            }
        }

        CurrentMode = mode;
        return true;
    }

    public override async Task<string> ExecuteCommandAsync(string command, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(command))
            throw new ArgumentException("A command is required.", nameof(command));
        if (!IsConnected && !await ConnectAsync(ct).ConfigureAwait(false))
            throw new Rp2040Exception(LastError ?? "Not connected.");

        var response = await SendCommandAsync(command, DefaultCommandTimeout, ct).ConfigureAwait(false);
        return response ?? "TIMEOUT";
    }

    public override async Task<byte[]> ReadAsync(int count, CancellationToken ct = default)
    {
        if (count <= 0) return Array.Empty<byte>();
        if (!IsConnected && !await ConnectAsync(ct).ConfigureAwait(false))
            throw new Rp2040Exception(LastError ?? "Not connected.");

        var port = _port ?? throw new Rp2040Exception("Not connected.");
        var buffer = new byte[count];
        var read = 0;
        while (read < count && !ct.IsCancellationRequested)
        {
            var n = await port.BaseStream.ReadAsync(buffer.AsMemory(read, count - read), ct).ConfigureAwait(false);
            if (n == 0) break;
            read += n;
        }
        return read == count ? buffer : buffer.AsSpan(0, read).ToArray();
    }

    public override async Task<int> WriteAsync(byte[] data, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!IsConnected && !await ConnectAsync(ct).ConfigureAwait(false))
            throw new Rp2040Exception(LastError ?? "Not connected.");

        var port = _port ?? throw new Rp2040Exception("Not connected.");
        await port.BaseStream.WriteAsync(data, ct).ConfigureAwait(false);
        return data.Length;
    }

    public override async Task<LogicCapture> CaptureLogicAsync(
        IReadOnlyList<int> pins,
        TimeSpan duration,
        int sampleRateHz,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pins);
        if (pins.Count == 0)
            throw new ArgumentException("At least one pin is required.", nameof(pins));
        if (pins.Count > FirmwareMaxPins)
            throw new ArgumentOutOfRangeException(nameof(pins), $"The firmware supports at most {FirmwareMaxPins} pins per sniff set.");
        if (sampleRateHz <= 0)
            throw new ArgumentOutOfRangeException(nameof(sampleRateHz), "Sample rate must be positive.");
        if (duration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(duration), "Capture duration must be positive.");

        if (!IsConnected && !await ConnectAsync(ct).ConfigureAwait(false))
            throw new Rp2040Exception(LastError ?? "Not connected.");

        var distinctPins = pins.Distinct().ToList();
        var requestedSamples = (long)Math.Ceiling(duration.TotalSeconds * sampleRateHz);
        var words = (int)Math.Clamp((requestedSamples + SamplesPerWord - 1) / SamplesPerWord, 1, FirmwareMaxCaptureWords);
        var capturedSamples = words * SamplesPerWord;

        // The firmware line is ~9 bytes per word; allow capture time plus transfer time.
        var transferSeconds = words * 9.0 / Math.Max(1, _baudRate / 10.0);
        var timeout = TimeSpan.FromSeconds(Math.Max(3, duration.TotalSeconds + transferSeconds + 2));

        var perPin = new List<IReadOnlyList<bool>>(distinctPins.Count);
        var effectiveRate = sampleRateHz;

        foreach (var pin in distinctPins)
        {
            ct.ThrowIfCancellationRequested();
            if (pin is < 0 or > 29)
                throw new ArgumentOutOfRangeException(nameof(pins), $"GPIO {pin} is outside the RP2040 range 0-29.");

            var response = await SendCommandAsync($"CAPTURE {pin} {sampleRateHz} {words}", timeout, ct).ConfigureAwait(false);
            if (response is null)
                throw new Rp2040Exception($"Capture on GPIO {pin} timed out.");

            var parsed = ParseCaptureResponse(response);
            effectiveRate = parsed.RateHz > 0 ? parsed.RateHz : sampleRateHz;
            perPin.Add(parsed.Samples);
        }

        var sampleCount = perPin.Min(s => s.Count);
        var samples = new List<LogicSample>(sampleCount);
        for (var i = 0; i < sampleCount; i++)
        {
            var states = new bool[perPin.Count];
            for (var p = 0; p < perPin.Count; p++)
                states[p] = perPin[p][i];
            samples.Add(new LogicSample(TimeSpan.FromSeconds(i / (double)effectiveRate), states));
        }

        CurrentMode = Rp2040Mode.LogicAnalyzer;
        var capturedWindow = TimeSpan.FromSeconds(sampleCount / (double)effectiveRate);
        return new LogicCapture(
            DateTime.UtcNow,
            capturedWindow,
            effectiveRate,
            distinctPins.AsReadOnly(),
            samples.AsReadOnly());
    }

    /// <summary>
    /// Measures the target voltage. The firmware only exposes ADC0, which is GPIO26,
    /// so any other pin returns null with an explanatory <see cref="LastError"/>
    /// rather than an invented reading.
    /// </summary>
    public override async Task<double?> MeasureVoltageAsync(int pin, CancellationToken ct = default)
    {
        if (pin != VoltageMeasurementPin)
        {
            LastError = $"The firmware only measures GPIO{VoltageMeasurementPin} (ADC0); GPIO {pin} is not measurable.";
            return null;
        }

        if (!IsConnected && !await ConnectAsync(ct).ConfigureAwait(false))
            return null;

        var response = await SendCommandAsync("VOLTAGE", DefaultCommandTimeout, ct).ConfigureAwait(false);
        if (response is null)
        {
            LastError = "VOLTAGE timed out.";
            return null;
        }

        var value = ParseVoltage(response);
        if (value is null)
            LastError = "Unexpected VOLTAGE response: " + response;
        return value;
    }

    public override async Task<bool> ConfigurePinsAsync(IReadOnlyList<Rp2040PinConfig> configs, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(configs);
        if (configs.Count == 0) return true;

        if (configs.Any(c => c.Mode is Rp2040PinMode.Output or Rp2040PinMode.InputWithPullUp or Rp2040PinMode.InputWithPullDown))
        {
            LastError = "The ODT RP2040 firmware only supports high-impedance inputs; output and pull-up/pull-down " +
                        "configuration is not implemented.";
            return false;
        }

        if (!IsConnected && !await ConnectAsync(ct).ConfigureAwait(false))
            return false;

        var pins = string.Join(",", configs.Select(c => c.PinNumber).Where(p => p is >= 0 and <= 29));
        var response = await SendCommandAsync("SNIFF " + pins, DefaultCommandTimeout, ct).ConfigureAwait(false);
        if (response is not null && response.StartsWith("OK SNIFF", StringComparison.OrdinalIgnoreCase))
            return true;

        LastError = response is null ? "SNIFF timed out." : "Firmware rejected SNIFF: " + response;
        return false;
    }

    public override void Dispose()
    {
        lock (_sync)
            DisconnectCore();
    }

    // ------------------------------------------------------------------
    // Port discovery
    // ------------------------------------------------------------------

    /// <summary>
    /// Returns candidate serial ports in preference order. On Linux/macOS the Pico's
    /// USB CDC port (/dev/ttyACM*) is preferred, then USB-serial adapters
    /// (/dev/ttyUSB*). On Windows every COM port reported by the OS is scanned.
    /// </summary>
    public static IReadOnlyList<string> GetCandidatePorts()
    {
        var reported = new List<string>();
        try { reported.AddRange(SerialPort.GetPortNames()); }
        catch { /* no serial support / no ports */ }

        if (OperatingSystem.IsWindows())
        {
            for (var i = 1; i <= 32; i++) reported.Add($"COM{i}");
        }
        else
        {
            reported.AddRange(EnumerateUnixDevices("/dev/ttyACM*"));
            reported.AddRange(EnumerateUnixDevices("/dev/ttyUSB*"));
            reported.AddRange(EnumerateUnixDevices("/dev/ttyAMA*"));
        }

        return reported
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(PortPreference)
            .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList()
            .AsReadOnly();
    }

    /// <summary>Ranks a port name; lower is a better candidate for the Pico bridge.</summary>
    public static int PortPreference(string portName)
    {
        if (string.IsNullOrWhiteSpace(portName)) return 99;
        if (portName.StartsWith("/dev/ttyACM", StringComparison.OrdinalIgnoreCase)) return 0;
        if (portName.StartsWith("/dev/ttyUSB", StringComparison.OrdinalIgnoreCase)) return 1;
        if (portName.StartsWith("/dev/ttyAMA", StringComparison.OrdinalIgnoreCase)) return 2;
        if (portName.StartsWith("COM", StringComparison.OrdinalIgnoreCase)) return 3;
        return 4;
    }

    private static IEnumerable<string> EnumerateUnixDevices(string pattern)
    {
        var directory = Path.GetDirectoryName(pattern);
        var search = Path.GetFileName(pattern);
        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(search) || !Directory.Exists(directory))
            yield break;

        string[] matches;
        try { matches = Directory.GetFiles(directory, search); }
        catch { yield break; }

        foreach (var match in matches)
            yield return match;
    }

    private string? AutoDetectPort(CancellationToken ct)
    {
        string? firstOpenable = null;
        foreach (var candidate in GetCandidatePorts())
        {
            ct.ThrowIfCancellationRequested();
            SerialPort? probe = null;
            try
            {
                probe = new SerialPort(candidate, _baudRate)
                {
                    Handshake = Handshake.None,
                    ReadTimeout = 700,
                    WriteTimeout = 700,
                    NewLine = "\n",
                    DtrEnable = true,
                    RtsEnable = true
                };
                probe.Open();
                firstOpenable ??= candidate;

                probe.DiscardInBuffer();
                probe.Write("HELLO\n");
                for (var attempt = 0; attempt < 3; attempt++)
                {
                    string line;
                    try { line = probe.ReadLine().Trim(); }
                    catch (TimeoutException) { break; }
                    if (IsHello(line)) return candidate;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                // Port busy or not a serial device; try the next candidate.
            }
            finally
            {
                try { probe?.Dispose(); } catch { /* best effort */ }
            }
        }

        return firstOpenable;
    }

    private static string DescribeNoPort()
    {
        if (OperatingSystem.IsWindows())
            return "No serial port found. Plug in the RP2040 and check Device Manager for its COM port.";
        return "No serial port found. Plug in the RP2040 bridge and check that it appears as /dev/ttyACM* " +
               "(USB CDC). On Linux your user usually needs membership of the 'dialout' group: " +
               "sudo usermod -aG dialout $USER (then log out and back in).";
    }

    // ------------------------------------------------------------------
    // Firmware protocol helpers
    // ------------------------------------------------------------------

    private Task<string?> SendCommandAsync(string command, TimeSpan timeout, CancellationToken ct)
        // SerialPort I/O is synchronous and bounded by ReadTimeout; run it off the
        // caller's thread so UI callers stay responsive.
        => Task.Run(() => SendCommandCore(command, timeout), ct);

    private string? SendCommandCore(string command, TimeSpan timeout)
    {
        var port = _port;
        if (port is null || !port.IsOpen)
            throw new Rp2040Exception("Serial port is not open.");

        lock (_sync)
        {
            port.ReadTimeout = Math.Max(100, (int)timeout.TotalMilliseconds);
            try
            {
                port.DiscardInBuffer();
                port.Write(command + "\n");

                // Skip boot banners and blank lines; the firmware answers one line per command.
                for (var attempt = 0; attempt < 4; attempt++)
                {
                    string line;
                    try { line = port.ReadLine(); }
                    catch (TimeoutException) { return null; }

                    line = line.Trim();
                    if (line.Length == 0) continue;
                    if (line.StartsWith("ODT_READY", StringComparison.OrdinalIgnoreCase)) continue;
                    return line;
                }
            }
            catch (TimeoutException)
            {
                return null;
            }
            catch (InvalidOperationException ex)
            {
                throw new Rp2040Exception("Serial port closed unexpectedly: " + ex.Message, ex);
            }
            catch (IOException ex)
            {
                throw new Rp2040Exception("Serial I/O error: " + ex.Message, ex);
            }
        }

        return null;
    }

    private static bool IsHello(string line) =>
        line.StartsWith("HELLO", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Parses <c>HELLO &lt;version&gt; &lt;protocol&gt; &lt;capabilities...&gt;</c>.
    /// The firmware sends "HELLO 0.3.0 1 SNIFF VOLTAGE LOGIC_CAPTURE".
    /// </summary>
    public static Rp2040Info ParseHello(string line, string serialNumber = "unknown")
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var version = parts.Length > 1 ? parts[1] : "unknown";
        var protocol = parts.Length > 2 && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) ? p : 0;

        var modes = new List<Rp2040Mode> { Rp2040Mode.Gpio };
        var capabilities = parts.Skip(3).Select(s => s.ToUpperInvariant()).ToHashSet(StringComparer.Ordinal);
        if (capabilities.Contains("LOGIC_CAPTURE") || capabilities.Contains("CAPTURE"))
            modes.Add(Rp2040Mode.LogicAnalyzer);

        return new Rp2040Info(serialNumber, version, protocol, modes.AsReadOnly());
    }

    /// <summary>
    /// Parses <c>CAPTURE &lt;rate&gt; &lt;words&gt; &lt;hex&gt;...</c>. Each word holds 32
    /// samples with the oldest sample in bit 31 (PIO shift-left, autopush at 32 bits).
    /// Firmware error replies surface as <see cref="Rp2040Exception"/>.
    /// </summary>
    public static (int RateHz, int Words, IReadOnlyList<bool> Samples) ParseCaptureResponse(string response)
    {
        if (response.StartsWith("ERR", StringComparison.OrdinalIgnoreCase))
            throw new Rp2040Exception("Firmware rejected the capture: " + response);

        var parts = response.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 || !parts[0].StartsWith("CAPTURE", StringComparison.OrdinalIgnoreCase))
            throw new Rp2040Exception("Unexpected capture response: " + response);

        if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rate) || rate < 0)
            throw new Rp2040Exception("Capture response had an invalid sample rate: " + response);
        if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var words) || words < 0)
            throw new Rp2040Exception("Capture response had an invalid word count: " + response);

        var expectedWords = Math.Min(words, parts.Length - 3);
        if (expectedWords != words)
            throw new Rp2040Exception($"Capture response declared {words} words but only {expectedWords} were received.");

        var samples = new List<bool>(words * SamplesPerWord);
        for (var w = 0; w < words; w++)
        {
            if (!uint.TryParse(parts[3 + w], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var word))
                throw new Rp2040Exception($"Capture word {w} was not valid hexadecimal.");
            for (var bit = 31; bit >= 0; bit--)
                samples.Add(((word >> bit) & 1) != 0);
        }

        return (rate, words, samples);
    }

    /// <summary>
    /// Parses a <c>VOLTAGE &lt;volts&gt;</c> reply (an optional trailing unit is tolerated).
    /// Returns null for unparseable, non-finite, or negative readings.
    /// </summary>
    public static double? ParseVoltage(string response)
    {
        if (string.IsNullOrWhiteSpace(response)) return null;

        var text = response.Trim();
        if (text.StartsWith("VOLTAGE", StringComparison.OrdinalIgnoreCase))
            text = text["VOLTAGE".Length..].Trim();
        text = text.TrimEnd('V', 'v').Trim();
        if (!text.Contains('.', StringComparison.Ordinal) && text.Contains(',', StringComparison.Ordinal))
            text = text.Replace(',', '.'); // tolerate a decimal comma from a localized build

        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            return null;
        if (double.IsNaN(value) || double.IsInfinity(value) || value < 0)
            return null;
        return value;
    }

    private void DisconnectCore()
    {
        var port = _port;
        _port = null;
        IsConnected = false;
        _info = null;

        if (port is null) return;
        try { if (port.IsOpen) port.Close(); } catch { /* best effort */ }
        try { port.Dispose(); } catch { /* best effort */ }
    }
}
