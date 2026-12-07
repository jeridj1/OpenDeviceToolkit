using OpenDeviceToolkit.Hardware.Rp2040;

namespace OpenDeviceToolkit.Hardware;

using ChipPinout = OpenDeviceToolkit.Hardware.Rp2040.ChipPinout;

public sealed record ProbeWorkflowObservation(string Name, string Value, bool Success);
public sealed record ProbeWorkflowCapability(string Name, string Evidence, bool Available);

public sealed record ProbeWorkflowResult(
    string TargetDescription,
    IReadOnlyList<string> ConnectionGuidance,
    bool Connected,
    IReadOnlyList<ProbeWorkflowObservation> Observations,
    IReadOnlyList<ProbeWorkflowCapability> Capabilities,
    IReadOnlyList<string> Notes);

/// <summary>
/// Guided RP2040 probe workflow. It (1) tells the user what to connect, (2) tests the
/// connection, (3) captures read-only observations (voltage, logic activity), and
/// (4) infers which operations are possible from the evidence — never assuming a
/// capability that the observations do not support. Built over the existing
/// <see cref="ProbePlanner"/> and <see cref="IRp2040Controller"/> stack.
/// </summary>
public sealed class ProbeWorkflow
{
    /// <summary>Upper bound on captured samples so a high sample rate cannot freeze the app.</summary>
    public const int MaxCaptureSamples = 10_000;

    /// <summary>Duration requested for the guided logic observation.</summary>
    public static readonly TimeSpan ObservationDuration = TimeSpan.FromMilliseconds(10);

    /// <summary>Requested sample rate for the guided logic observation.</summary>
    public const int ObservationSampleRateHz = 1_000;

    private readonly IRp2040Controller _controller;
    private readonly ProbePlanner _planner = new();

    public ProbeWorkflow(IRp2040Controller controller) => _controller = controller;

    /// <summary>
    /// Infers capabilities purely from observed voltage and any known chip pinout.
    /// Kept static so it can be unit-tested without a controller or hardware.
    /// </summary>
    public static IReadOnlyList<ProbeWorkflowCapability> InferCapabilities(double? voltage, ChipPinout? pinout)
    {
        var caps = new List<ProbeWorkflowCapability>();

        var voltageKnown = voltage is > 0 and <= 5.5;
        caps.Add(new ProbeWorkflowCapability(
            "Read-only GPIO/logic observation",
            voltageKnown ? "Target voltage within measurable range." : "Voltage unknown.",
            voltageKnown));

        var inRp2040Domain = voltage is >= 1.8 and <= 3.6;
        caps.Add(new ProbeWorkflowCapability(
            "Direct GPIO drive (no level shifting)",
            inRp2040Domain ? "Target voltage in RP2040 1.8-3.6V domain." : "Voltage outside the RP2040 GPIO domain; level shifting required.",
            inRp2040Domain));

        if (pinout is not null)
        {
            foreach (var iface in pinout.ProgrammingInterfaces)
                caps.Add(new ProbeWorkflowCapability(
                    iface.Type + " (known pinout)",
                    "Pinout for " + pinout.Name + " is in the database.",
                    Available: true));
        }
        else
        {
            caps.Add(new ProbeWorkflowCapability(
                "Known-chip programming interface",
                "No matching pinout in the database.",
                Available: false));
        }

        return caps;
    }

    /// <summary>
    /// Resolves a chip pinout from an explicit part hint first, then from the target
    /// description. Descriptions are matched as free text ("UART console on STM32F103")
    /// so a known chip name inside a sentence still resolves.
    /// </summary>
    public static ChipPinout? ResolvePinout(ProbeTarget target)
    {
        if (!string.IsNullOrWhiteSpace(target.PartHint))
        {
            var hinted = PinoutDatabase.GetPinout(target.PartHint.Trim());
            if (hinted is not null) return hinted;
        }

        if (string.IsNullOrWhiteSpace(target.Description)) return null;

        var description = target.Description.Trim();
        var direct = PinoutDatabase.GetPinout(description);
        if (direct is not null) return direct;

        var match = PinoutDatabase.GetChipIdentifiers()
            .Where(id => description.Contains(id, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(id => id.Length)
            .FirstOrDefault();

        if (match is not null) return PinoutDatabase.GetPinout(match);

        var nameMatch = PinoutDatabase.GetChipIdentifiers()
            .FirstOrDefault(id => PinoutDatabase.GetPinout(id)?.Name.Contains(description, StringComparison.OrdinalIgnoreCase) == true);
        return nameMatch is null ? null : PinoutDatabase.GetPinout(nameMatch);
    }

    /// <summary>
    /// Chooses a sample rate that keeps the guided capture at or below
    /// <see cref="MaxCaptureSamples"/> samples.
    /// </summary>
    public static int ClampSampleRate(TimeSpan duration, int requestedRateHz)
    {
        if (duration <= TimeSpan.Zero) return Math.Max(1, requestedRateHz);
        var maxRate = (int)Math.Floor(MaxCaptureSamples / duration.TotalSeconds);
        maxRate = Math.Max(1, maxRate);
        return Math.Min(Math.Max(1, requestedRateHz), maxRate);
    }

    public async Task<ProbeWorkflowResult> RunAsync(ProbeTarget target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);

        // Phase 1: what to connect (reuse the existing planner).
        var plan = _planner.Build(target);
        var guidance = new List<string>();
        guidance.AddRange(plan.Steps);
        guidance.Add("Connections:");
        foreach (var c in plan.Connections)
            guidance.Add("  " + c.Signal + " -> " + c.Pin + " (" + c.Purpose + ")");
        guidance.AddRange(plan.SafetyNotes.Select(n => "Safety: " + n));

        // Phase 2: test the connection.
        var connected = false;
        var connectionError = (string?)null;
        try
        {
            connected = await _controller.ConnectAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            connected = _controller.IsConnected;
            connectionError = ex.Message;
        }

        // Phase 3: capture read-only observations.
        var observations = new List<ProbeWorkflowObservation>();
        double? voltage = null;
        if (connected)
        {
            if (_controller is SerialRp2040Controller serial && serial.Info is not null)
            {
                var info = serial.Info;
                observations.Add(new ProbeWorkflowObservation(
                    "Bridge firmware",
                    $"ODT {info.FirmwareVersion} (protocol {info.ProtocolVersion}) on {serial.PortName ?? "unknown port"}",
                    Success: true));
            }

            try
            {
                voltage = await _controller.MeasureVoltageAsync(SerialRp2040Controller.VoltageMeasurementPin, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                voltage = null;
            }
            observations.Add(new ProbeWorkflowObservation("Target voltage (GPIO26)", voltage is > 0 ? voltage.Value.ToString("0.0") + "V" : "unknown", voltage is > 0));
            observations.Add(new ProbeWorkflowObservation("Controller mode", _controller.CurrentMode.ToString(), Success: true));
            observations.Add(new ProbeWorkflowObservation("Available modes", string.Join(", ", _controller.AvailableModes), Success: true));

            try
            {
                var sampleRate = ClampSampleRate(ObservationDuration, ObservationSampleRateHz);
                var capture = await _controller.CaptureLogicAsync(new[] { 0 }, ObservationDuration, sampleRate, cancellationToken).ConfigureAwait(false);
                observations.Add(new ProbeWorkflowObservation("Logic activity (GP0)", capture.Samples.Count + " samples", capture.Samples.Count > 0));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                observations.Add(new ProbeWorkflowObservation("Logic activity (GP0)", "capture failed: " + ex.Message, Success: false));
            }
        }

        // Phase 4: infer possible operations from the evidence.
        var pinout = ResolvePinout(target);
        var capabilities = InferCapabilities(voltage, pinout);

        var notes = new List<string>();
        if (!connected)
        {
            notes.Add("Could not establish a connection; observations and capabilities are limited.");
            if (!string.IsNullOrWhiteSpace(connectionError)) notes.Add("Controller error: " + connectionError);
            if (_controller is SerialRp2040Controller serial && !string.IsNullOrWhiteSpace(serial.LastError)) notes.Add(serial.LastError!);
        }
        if (voltage is null or 0)
            notes.Add("Target voltage unknown; keep all target-facing GPIO high-impedance until measured.");
        if (voltage is > 0 and (< 1.8 or > 3.6))
            notes.Add("Target voltage outside the RP2040 GPIO domain; use level shifting before any drive.");
        if (pinout is not null)
            notes.Add("Pinout resolved from the database for " + pinout.Name + " (" + pinout.Manufacturer + ").");
        if (_controller is MockRp2040Controller)
            notes.Add("Running against the mock controller: observations are synthetic and do not describe real hardware.");

        return new ProbeWorkflowResult(target.Description, guidance, connected, observations, capabilities, notes);
    }
}
