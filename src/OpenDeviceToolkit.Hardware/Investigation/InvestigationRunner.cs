using System.Globalization;
using OpenDeviceToolkit.Core;
using OpenDeviceToolkit.Core.Analysis;
using OpenDeviceToolkit.Core.Evidence;
using OpenDeviceToolkit.Core.Investigation;
using OpenDeviceToolkit.Core.Research;
using OpenDeviceToolkit.Hardware.Rp2040;

namespace OpenDeviceToolkit.Hardware.Investigation;

/// <summary>The result of attempting one experiment.</summary>
public sealed record ExperimentRunResult(Experiment Experiment, bool Executed, bool Succeeded, string Message);

/// <summary>
/// Executes an investigation plan for real and records what happened.
///
/// This replaces the placeholder stepper that used to report every step as
/// successful after a short delay. Each experiment here either runs against the
/// instrument, the host or the research sources, or it is marked blocked with a
/// reason the operator can act on — it is never reported as done when it did not
/// happen.
///
/// Safety: nothing above the session's authorized risk envelope is executed, and
/// an electrical experiment whose preconditions are not yet supported by
/// recorded evidence (for example an observation with no measured rail) is
/// blocked rather than guessed at.
/// </summary>
public sealed class InvestigationRunner
{
    /// <summary>Source label for evidence read from the real bridge firmware.</summary>
    public const string InstrumentSource = "odt-rp2040";

    /// <summary>Source label for the in-memory mock, so synthetic readings are never mistaken for measurements.</summary>
    public const string MockSource = "odt-rp2040-mock";

    /// <summary>Pin observed by the guided logic experiment.</summary>
    public const int SignalPin = 0;

    /// <summary>Sample rate for the guided observation: 10 ms at 1 MHz, well inside the firmware's buffer.</summary>
    public const int CaptureSampleRateHz = 1_000_000;

    /// <summary>Observation window for the guided logic experiment.</summary>
    public static readonly TimeSpan CaptureWindow = TimeSpan.FromMilliseconds(10);

    /// <summary>Highest target voltage the RP2040 inputs may see without level shifting.</summary>
    public const double MaxSafeVolts = 3.3;

    private const int ResearchFindingLimit = 6;

    /// <summary>Upper bound on experiments the selector may add in one run, so a loop can never run forever.</summary>
    private const int MaxSelectedExperiments = 16;

    private readonly InvestigationSession _session;
    private readonly IRp2040Controller? _controller;
    private readonly ResearchEngine? _research;
    private readonly UsbDeviceEnumerator? _usb;

    public InvestigationRunner(
        InvestigationSession session,
        IRp2040Controller? controller = null,
        ResearchEngine? research = null,
        UsbDeviceEnumerator? usb = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _controller = controller;
        _research = research;
        _usb = usb;
    }

    /// <summary>
    /// What this machine can do right now, established before a plan is built so
    /// the plan never contains steps the machine cannot even attempt.
    /// </summary>
    public static InstrumentAvailability DetectAvailability() =>
        new(UsbDeviceEnumerator.IsSupported, SerialRp2040Controller.GetCandidatePorts().Count > 0);

    /// <summary>
    /// Runs the next proposed experiment, or returns null when the planned steps
    /// are finished and no open hypothesis has an experiment left that can test it.
    /// </summary>
    public async Task<ExperimentRunResult?> RunNextAsync(CancellationToken cancellationToken = default)
    {
        EnsureHypotheses();
        HypothesisEvaluator.Evaluate(_session.Hypotheses, _session.Evidence);

        var next = NextExperiment();
        return next is null
            ? null
            : await RunAsync(next, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs every remaining experiment in order, then every experiment the
    /// selector adds from the still-open hypotheses. Blocked steps are recorded
    /// and the run continues, so an investigation without hardware still
    /// produces the full set of reasons and requirements.
    /// </summary>
    public async Task<IReadOnlyList<ExperimentRunResult>> RunAllReadOnlyAsync(CancellationToken cancellationToken = default)
    {
        EnsureHypotheses();

        var results = new List<ExperimentRunResult>();
        var attempted = new HashSet<string>(StringComparer.Ordinal);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            HypothesisEvaluator.Evaluate(_session.Hypotheses, _session.Evidence);

            var next = NextExperiment();
            if (next is null)
                break;

            // Defensive: an experiment that somehow stays Proposed would loop forever.
            if (!attempted.Add(next.Id))
            {
                next.State = ExperimentState.Skipped;
                next.Outcome = "Skipped by the runner: the experiment did not reach a final state.";
                break;
            }

            results.Add(await RunAsync(next, cancellationToken).ConfigureAwait(false));
        }

        return results;
    }

    /// <summary>
    /// The next experiment to run: the next planned step if one is left,
    /// otherwise the best proposal from the open hypotheses. A selected
    /// experiment is added to the session so it is saved and reported like any
    /// other step.
    /// </summary>
    private Experiment? NextExperiment()
    {
        var next = _session.NextProposed;
        if (next is not null)
            return next;

        EnsureHypotheses();

        if (_session.Experiments.Count(experiment => experiment.TestsHypotheses.Count > 0) >= MaxSelectedExperiments)
            return null;

        var proposal = NextExperimentSelector.Select(_session, SelectionAvailability());
        if (proposal is null)
            return null;

        _session.Experiments.Add(proposal.Experiment);
        return proposal.Experiment;
    }

    /// <summary>What the injected components can really do in this runner instance.</summary>
    private InstrumentAvailability SelectionAvailability() =>
        new(UsbInventory: _usb is not null && UsbDeviceEnumerator.IsSupported, PicoBridge: _controller is not null);

    /// <summary>Gives a session loaded from before hypotheses existed the standard set of claims.</summary>
    private void EnsureHypotheses()
    {
        if (_session.Hypotheses.Count == 0)
            _session.Hypotheses.AddRange(HypothesisCatalog.Form(_session.TargetDescription));
    }

    private async Task<ExperimentRunResult> RunAsync(Experiment experiment, CancellationToken cancellationToken)
    {
        if (experiment.Risk > _session.Envelope)
        {
            return Finish(
                experiment,
                StepOutcome.Blocked($"Not run: {experiment.Risk} is above the authorized risk envelope ({_session.Envelope})."));
        }

        experiment.State = ExperimentState.Running;

        try
        {
            var outcome = experiment.Kind switch
            {
                ExperimentKind.InstrumentCheck => await CheckInstrumentAsync(cancellationToken).ConfigureAwait(false),
                ExperimentKind.FingerprintUsb => FingerprintUsb(),
                ExperimentKind.ResearchObjective => await ResearchAsync(cancellationToken).ConfigureAwait(false),
                ExperimentKind.MeasureTargetVoltage => await MeasureVoltageAsync(cancellationToken).ConfigureAwait(false),
                ExperimentKind.CaptureLogic => await CaptureLogicAsync(cancellationToken).ConfigureAwait(false),
                _ => StepOutcome.Failure($"No runner is implemented for {experiment.Kind}.")
            };

            return Finish(experiment, outcome);
        }
        catch (OperationCanceledException)
        {
            experiment.State = ExperimentState.Proposed;
            experiment.Outcome = null;
            throw;
        }
        catch (Exception ex)
        {
            return Finish(experiment, StepOutcome.Failure(ex.Message));
        }
    }

    private ExperimentRunResult Finish(Experiment experiment, StepOutcome outcome)
    {
        experiment.State = outcome.Ok
            ? ExperimentState.Succeeded
            : outcome.Executed ? ExperimentState.Failed : ExperimentState.Blocked;
        experiment.Outcome = outcome.Message;
        experiment.CompletedAt = DateTimeOffset.UtcNow;

        _session.Evidence.Add(
            EvidenceKind.ExperimentOutcome,
            experiment.Title,
            $"{experiment.State}: {outcome.Message}",
            experiment.Instrument,
            EvidenceStanding.Observed,
            new Dictionary<string, string>
            {
                ["experiment"] = experiment.Id,
                ["kind"] = experiment.Kind.ToString(),
                ["state"] = experiment.State.ToString(),
                ["risk"] = experiment.Risk.ToString()
            },
            new[] { "experiment", experiment.Kind.ToString() });

        // Keep every hypothesis verdict current so the next selection sees the new evidence.
        HypothesisEvaluator.Evaluate(_session.Hypotheses, _session.Evidence);

        return new ExperimentRunResult(experiment, outcome.Executed, outcome.Ok, outcome.Message);
    }

    // ------------------------------------------------------- experiments

    private async Task<StepOutcome> CheckInstrumentAsync(CancellationToken cancellationToken)
    {
        if (_controller is null)
        {
            return StepOutcome.Failure(
                "No RP2040 bridge was found. Flash firmware/rp2040-bridge to a Pico, plug it in by USB, and check that its port is visible " +
                "(Linux: /dev/ttyACM*, which usually needs membership of the dialout group; Windows: a COM port in Device Manager).");
        }

        bool connected;
        try
        {
            connected = await _controller.ConnectAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return StepOutcome.Failure("The bridge could not be opened: " + ex.Message);
        }

        if (!connected)
        {
            var detail = _controller is SerialRp2040Controller serial ? serial.LastError : null;
            return StepOutcome.Failure(
                "The bridge did not answer, so nothing electrical can be trusted yet. " +
                (string.IsNullOrWhiteSpace(detail) ? "The port opened but the firmware did not respond." : detail));
        }

        if (_controller is MockRp2040Controller)
        {
            _session.Evidence.Add(
                EvidenceKind.Note,
                "Instrument is simulated",
                "The in-memory mock controller is in use. Every reading below is synthetic and must not be read as a measurement of real hardware.",
                MockSource,
                EvidenceStanding.Observed,
                tags: new[] { "instrument", "mock" });

            return StepOutcome.Success("Mock controller connected; readings are synthetic.");
        }

        var info = (_controller as SerialRp2040Controller)?.Info;
        var port = (_controller as SerialRp2040Controller)?.PortName;
        var modes = string.Join(", ", _controller.AvailableModes);

        _session.Evidence.Add(
            EvidenceKind.InstrumentState,
            "RP2040 bridge",
            $"ODT firmware {info?.FirmwareVersion ?? "unknown"} (protocol {info?.ProtocolVersion.ToString(CultureInfo.InvariantCulture) ?? "unknown"}) on {port ?? "unknown port"}; modes: {modes}.",
            InstrumentSource,
            EvidenceStanding.Observed,
            new Dictionary<string, string>
            {
                ["firmware"] = info?.FirmwareVersion ?? "unknown",
                ["protocol"] = info?.ProtocolVersion.ToString(CultureInfo.InvariantCulture) ?? "unknown",
                ["port"] = port ?? "unknown",
                ["modes"] = modes
            },
            new[] { "instrument" });

        return StepOutcome.Success($"ODT firmware {info?.FirmwareVersion ?? "unknown"} on {port ?? "unknown port"}.");
    }

    private StepOutcome FingerprintUsb()
    {
        if (_usb is null || !UsbDeviceEnumerator.IsSupported)
        {
            return StepOutcome.Blocked(
                "USB descriptors cannot be read on this platform. ODT implements the host inventory on Windows and Linux only.");
        }

        IReadOnlyList<UsbDeviceInfo> devices;
        try
        {
            devices = _usb.EnumerateDevices();
        }
        catch (Exception ex)
        {
            return StepOutcome.Failure("The USB inventory failed: " + ex.Message);
        }

        _session.Evidence.Add(
            EvidenceKind.Fingerprint,
            "USB inventory",
            $"{devices.Count} USB device(s) reported by the host.",
            "usb-enumeration",
            EvidenceStanding.Observed,
            new Dictionary<string, string> { ["count"] = devices.Count.ToString(CultureInfo.InvariantCulture) },
            new[] { "usb" });

        if (devices.Count == 0)
        {
            return StepOutcome.Failure(
                "The host reported no USB devices at all. That usually means the inventory itself is unavailable, not that nothing is plugged in.");
        }

        var terms = TargetTerms(_session.TargetDescription);
        var candidates = terms.Count == 0
            ? new List<UsbDeviceInfo>()
            : devices.Where(device => terms.Any(term => Matches(device, term))).ToList();

        foreach (var device in candidates)
            AddDeviceEvidence(device);

        if (candidates.Count == 0)
        {
            _session.Evidence.Add(
                EvidenceKind.Note,
                "No USB device matched the target",
                $"None of the {devices.Count} connected devices matches “{_session.TargetDescription}”. " +
                "A device that does not enumerate — no pull-up, the wrong speed, blank or crashed firmware, or a bootloader that only appears during a short window — " +
                "cannot be identified in software. That case needs electrical observation, not another scan.",
                "usb-enumeration",
                EvidenceStanding.Inferred,
                tags: new[] { "usb", "gap" });

            return StepOutcome.Success($"{devices.Count} device(s) enumerated; none matched the target.");
        }

        return StepOutcome.Success($"{candidates.Count} candidate(s) among {devices.Count} device(s).");
    }

    private async Task<StepOutcome> ResearchAsync(CancellationToken cancellationToken)
    {
        if (_research is null)
            return StepOutcome.Blocked("No research sources are configured, so nothing could be looked up.");

        var query = string.Join(
            ' ',
            new[] { _session.TargetDescription, _session.Objective }.Where(part => !string.IsNullOrWhiteSpace(part))).Trim();

        if (query.Length == 0)
            return StepOutcome.Blocked("There is nothing to search for: describe the target or the objective first.");

        var results = await _research.SearchAsync(query, null, cancellationToken).ConfigureAwait(false);

        if (results.Count == 0)
        {
            return StepOutcome.Failure(
                "No source returned anything. Offline knowledge covers only a few device families; enable online research or search by hand with 'odt research'.");
        }

        foreach (var result in results.Take(ResearchFindingLimit))
        {
            _session.Evidence.Add(
                EvidenceKind.ResearchFinding,
                result.Title,
                string.IsNullOrWhiteSpace(result.Snippet) ? $"Reported by {result.Source}." : result.Snippet.Trim(),
                $"{result.Source}: {result.Url}",
                EvidenceStanding.Reported,
                new Dictionary<string, string>
                {
                    ["url"] = result.Url,
                    ["source"] = result.Source,
                    ["confidence"] = result.Confidence.ToString("0.00", CultureInfo.InvariantCulture),
                    ["risk"] = result.EstimatedRisk.ToString()
                },
                new[] { "research", result.Source });
        }

        var recorded = Math.Min(results.Count, ResearchFindingLimit);
        return StepOutcome.Success($"{results.Count} finding(s); {recorded} recorded as reported material, not as verified fact.");
    }

    private async Task<StepOutcome> MeasureVoltageAsync(CancellationToken cancellationToken)
    {
        if (_controller is null)
            return StepOutcome.Blocked("No instrument is connected, so there is nothing to measure with.");

        if (!_controller.IsConnected && !await _controller.ConnectAsync(cancellationToken).ConfigureAwait(false))
        {
            var detail = _controller is SerialRp2040Controller serial ? serial.LastError : null;
            return StepOutcome.Failure(
                "The bridge is not connected." + (string.IsNullOrWhiteSpace(detail) ? string.Empty : " " + detail));
        }

        var pin = SerialRp2040Controller.VoltageMeasurementPin;
        var volts = await _controller.MeasureVoltageAsync(pin, cancellationToken).ConfigureAwait(false);

        if (volts is null)
        {
            var detail = _controller is SerialRp2040Controller serial ? serial.LastError : null;
            return StepOutcome.Failure("No voltage reading was returned. " + (detail ?? "The ADC channel did not answer."));
        }

        var source = _controller is MockRp2040Controller ? MockSource : InstrumentSource;

        _session.Evidence.Add(
            EvidenceKind.Voltage,
            $"Target voltage on GPIO{pin}",
            $"{volts.Value.ToString("0.00", CultureInfo.InvariantCulture)} V measured on ADC0 (GPIO{pin}).",
            source,
            EvidenceStanding.Observed,
            new Dictionary<string, string>
            {
                ["volts"] = volts.Value.ToString("0.###", CultureInfo.InvariantCulture),
                ["pin"] = pin.ToString(CultureInfo.InvariantCulture)
            },
            new[] { "electrical", "voltage" });

        return StepOutcome.Success($"{volts.Value.ToString("0.00", CultureInfo.InvariantCulture)} V measured on GPIO{pin}.");
    }

    private async Task<StepOutcome> CaptureLogicAsync(CancellationToken cancellationToken)
    {
        if (_controller is null)
            return StepOutcome.Blocked("No instrument is connected, so no signal can be observed.");

        var voltage = _session.Evidence.LastOfKind(EvidenceKind.Voltage);
        if (voltage is null)
        {
            return StepOutcome.Blocked(
                "The target voltage has not been measured, so the signal's domain is unknown. ODT keeps target-facing pins high-impedance until the rail is known; measure first.");
        }

        if (!voltage.Data.TryGetValue("volts", out var voltsText)
            || !double.TryParse(voltsText, NumberStyles.Float, CultureInfo.InvariantCulture, out var volts))
        {
            return StepOutcome.Blocked("The recorded voltage could not be read back, so the signal's domain is unknown.");
        }

        if (volts > MaxSafeVolts)
        {
            return StepOutcome.Blocked(
                $"{volts.ToString("0.00", CultureInfo.InvariantCulture)} V is above the RP2040's 3.3 V input domain. Add level shifting before observing this signal; nothing was connected.");
        }

        if (!_controller.IsConnected && !await _controller.ConnectAsync(cancellationToken).ConfigureAwait(false))
            return StepOutcome.Failure("The bridge is not connected.");

        // Configure the pin as a high-impedance input first; the firmware refuses
        // anything else, which is the behaviour we want here.
        await _controller.ConfigurePinsAsync(
            new[] { new Rp2040PinConfig(SignalPin, Rp2040PinMode.HighImpedance) },
            cancellationToken).ConfigureAwait(false);

        var capture = await _controller
            .CaptureLogicAsync(new[] { SignalPin }, CaptureWindow, CaptureSampleRateHz, cancellationToken)
            .ConfigureAwait(false);

        if (capture.Samples.Count == 0)
            return StepOutcome.Failure("The capture came back empty.");

        // The analysers are pure and synchronous: they turn the captured samples
        // into measurements and protocol candidates without touching hardware.
        var trace = new LogicTrace(
            capture.Samples.Select(sample => sample.PinStates[0]).ToArray(),
            capture.SampleRateHz);
        var analysis = SignalInvestigator.Analyze(trace);
        var summary = analysis.Summary;

        var source = _controller is MockRp2040Controller ? MockSource : InstrumentSource;
        var windowMs = capture.Duration.TotalMilliseconds;

        var data = analysis.ToEvidenceData();
        data["pin"] = SignalPin.ToString(CultureInfo.InvariantCulture);
        data["samples"] = capture.Samples.Count.ToString(CultureInfo.InvariantCulture);
        data["rate_hz"] = capture.SampleRateHz.ToString(CultureInfo.InvariantCulture);
        data["window_ms"] = windowMs.ToString("0.###", CultureInfo.InvariantCulture);
        data["transitions"] = summary.EdgeCount.ToString(CultureInfo.InvariantCulture);
        data["high_fraction"] = summary.HighFraction.ToString("0.###", CultureInfo.InvariantCulture);
        data["shortest_run_samples"] = summary.ShortestRunSamples.ToString(CultureInfo.InvariantCulture);
        data["voltage"] = volts.ToString("0.###", CultureInfo.InvariantCulture);

        _session.Evidence.Add(
            EvidenceKind.LogicCapture,
            $"Logic activity on GP{SignalPin}",
            $"{capture.Samples.Count} samples at {capture.SampleRateHz} Hz ({windowMs.ToString("0.0", CultureInfo.InvariantCulture)} ms): " +
            $"{summary.EdgeCount} edge(s), {summary.HighFraction:P0} of the window high, shortest run {summary.ShortestRunSamples} sample(s).",
            source,
            EvidenceStanding.Observed,
            data,
            new[] { "electrical", "signal" });

        if (!summary.IsIdle)
        {
            // Interpretation is recorded separately from the observation so a
            // candidate protocol is never mistaken for something measured.
            _session.Evidence.Add(
                EvidenceKind.SignalAnalysis,
                $"Signal analysis on GP{SignalPin}",
                analysis.Verdict,
                source,
                EvidenceStanding.Inferred,
                analysis.ToEvidenceData(),
                new[] { "electrical", "signal", "analysis" });
        }

        if (summary.IsIdle)
        {
            _session.Evidence.Add(
                EvidenceKind.Note,
                $"GP{SignalPin} was idle",
                $"The line held a constant {(summary.IdleLevel ? "high" : "low")} level for the whole window" +
                (summary.GlitchesRemoved > 0 ? $" apart from {summary.GlitchesRemoved} single-sample glitch(es) ignored by analysis" : string.Empty) +
                ". Either nothing is driving it, the device is asleep or waiting for a trigger, " +
                "or this is the wrong point to watch. Observing a second candidate point is the next useful step.",
                source,
                EvidenceStanding.Inferred,
                tags: new[] { "signal", "gap" });
        }

        return StepOutcome.Success(
            $"{summary.EdgeCount} edge(s) in {windowMs.ToString("0.0", CultureInfo.InvariantCulture)} ms on GP{SignalPin}. {analysis.Verdict}");
    }

    // ------------------------------------------------------------ helpers

    private void AddDeviceEvidence(UsbDeviceInfo device)
    {
        _session.Evidence.Add(
            EvidenceKind.Fingerprint,
            "USB: " + device.DisplayName,
            $"{device.VidPid} · class {device.UsbClass ?? "unknown"} · manufacturer {device.Manufacturer ?? "unknown"}.",
            "usb-enumeration",
            EvidenceStanding.Observed,
            new Dictionary<string, string>
            {
                ["vid_pid"] = device.VidPid,
                ["class"] = device.UsbClass ?? string.Empty,
                ["subclass"] = device.UsbSubclass ?? string.Empty,
                ["protocol"] = device.UsbProtocol ?? string.Empty,
                ["manufacturer"] = device.Manufacturer ?? string.Empty,
                ["driver"] = device.DriverProvider ?? string.Empty,
                ["location"] = device.LocationInfo ?? string.Empty
            },
            new[] { "usb", "candidate" });
    }

    private static IReadOnlyList<string> TargetTerms(string description)
    {
        if (string.IsNullOrWhiteSpace(description))
            return Array.Empty<string>();

        return description
            .Split(new[] { ' ', ',', '.', ';', ':', '/', '\\', '(', ')', '"', '\'' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(term => term.Trim())
            .Where(term => term.Length >= 3)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool Matches(UsbDeviceInfo device, string term)
    {
        foreach (var field in new[] { device.Name, device.Description, device.Manufacturer, device.DeviceId })
        {
            if (!string.IsNullOrWhiteSpace(field) && field.Contains(term, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private readonly record struct StepOutcome(bool Ok, bool Executed, string Message)
    {
        public static StepOutcome Success(string message) => new(true, true, message);

        public static StepOutcome Failure(string message) => new(false, true, message);

        public static StepOutcome Blocked(string message) => new(false, false, message);
    }
}
