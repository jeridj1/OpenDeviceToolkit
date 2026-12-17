using OpenDeviceToolkit.Core.Research;

namespace OpenDeviceToolkit.Core.Investigation;

/// <summary>What this machine can currently do, established before any plan is built.</summary>
public sealed record InstrumentAvailability(bool UsbInventory, bool PicoBridge)
{
    public static readonly InstrumentAvailability None = new(false, false);
}

/// <summary>
/// Builds the opening plan for an investigation. Every experiment is read-only
/// and states its wiring and preflight up front, so the first thing the operator
/// sees is what ODT needs from them rather than a list of guesses.
///
/// The plan is a starting point: the runner records evidence, marks steps
/// blocked when their preconditions are not met, and the
/// <see cref="NextExperimentSelector"/> adds further experiments from the open
/// hypotheses when the plan is exhausted.
/// </summary>
public static class InvestigationPlanner
{
    public static IReadOnlyList<Experiment> Build(
        string objective,
        string targetDescription,
        InstrumentAvailability availability)
    {
        ArgumentNullException.ThrowIfNull(availability);

        var target = string.IsNullOrWhiteSpace(targetDescription)
            ? "the connected device"
            : targetDescription.Trim();
        var goal = string.IsNullOrWhiteSpace(objective) ? "establish what this device is and what it can do" : objective.Trim();

        var plan = new List<Experiment>
        {
            InstrumentCheckExperiment(),
            FingerprintExperiment(),
            ResearchExperiment(target, goal)
        };

        if (availability.PicoBridge)
        {
            plan.Add(VoltageExperiment());
            plan.Add(CaptureExperiment());
        }

        return plan.AsReadOnly();
    }

    internal static Experiment InstrumentCheckExperiment() => new()
    {
        Title = "Confirm the measuring instrument",
        Rationale = "Everything electrical below depends on knowing whether the RP2040 bridge is present, what firmware it runs and which modes it really implements.",
        Kind = ExperimentKind.InstrumentCheck,
        Instrument = "odt-rp2040",
        Expects = { "firmware version, protocol version and the modes the firmware actually offers" }
    };

    internal static Experiment FingerprintExperiment() => new()
    {
        Title = "Fingerprint over USB",
        Rationale = "Descriptors are free evidence: VID/PID, class, driver and serial number often identify the board family without touching it electrically.",
        Kind = ExperimentKind.FingerprintUsb,
        Instrument = "host",
        Expects = { "a list of connected USB devices, with candidates that match the target" }
    };

    internal static Experiment ResearchExperiment(string target, string goal) => new()
    {
        Title = $"Search existing knowledge for {target}",
        Rationale = $"Public teardowns, pinouts and firmware projects are the cheapest way to learn what others already established. Goal: {goal}.",
        Kind = ExperimentKind.ResearchObjective,
        Instrument = "research",
        Expects = { "ranked public findings, each with its source URL" }
    };

    internal static Experiment VoltageExperiment() => new()
    {
        Title = "Measure the target supply voltage",
        Rationale = "Voltage decides what may be connected at all: the RP2040 is not 5 V tolerant, and an unknown rail must be measured before any observation is interpreted.",
        Kind = ExperimentKind.MeasureTargetVoltage,
        Instrument = "odt-rp2040",
        Wiring =
        {
            new("Target ground", "GND", "Common reference"),
            new("Target supply or Vref", "GPIO26 (ADC0)", "Voltage measurement only", "The firmware has one ADC channel; other pins cannot be measured")
        },
        Preflight = { "Ground connected first", "Target powered by its own supply, not by the Pico" },
        Expects = { "one ADC reading in volts, or an explicit statement that it could not be read" }
    };

    internal static Experiment CaptureExperiment() => new()
    {
        Title = "Observe logic activity on the suspected signal line",
        Rationale = "Edge timing on a candidate line is the first hard evidence about whether anything is communicating, and at what rate.",
        Kind = ExperimentKind.CaptureLogic,
        Instrument = "odt-rp2040",
        Wiring =
        {
            new("Target ground", "GND", "Common reference"),
            new("Suspected signal (data, clock, TX or a test pad)", "GP0", "High-impedance observation only", "No drive: the pin is an input with pulls disabled")
        },
        Preflight =
        {
            "Target voltage measured and at or below 3.3 V",
            "Level shifting in place if the target runs above 3.3 V",
            "Signal point identified; if not, measure candidate points one at a time"
        },
        Expects = { "sample and edge counts over a 10 ms window, pulse widths, estimated baud or frequency, and protocol candidates" }
    };
}
