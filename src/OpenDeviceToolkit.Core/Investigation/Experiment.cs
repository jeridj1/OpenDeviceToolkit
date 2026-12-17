using OpenDeviceToolkit.Core.Research;

namespace OpenDeviceToolkit.Core.Investigation;

/// <summary>The kinds of experiment ODT can actually run today.</summary>
public enum ExperimentKind
{
    /// <summary>Confirm which instrument is present and what it reports about itself.</summary>
    InstrumentCheck,

    /// <summary>Read USB descriptors from the host. No electrical contact.</summary>
    FingerprintUsb,

    /// <summary>Search existing public knowledge. Produces reported, not verified, findings.</summary>
    ResearchObjective,

    /// <summary>Read the target supply voltage through the instrument's single ADC channel.</summary>
    MeasureTargetVoltage,

    /// <summary>Observe one signal line with high-impedance inputs.</summary>
    CaptureLogic
}

public enum ExperimentState
{
    Proposed,
    Running,
    Succeeded,
    Failed,

    /// <summary>Not run, with a reason: missing prerequisite, unsafe condition, or above the envelope.</summary>
    Blocked,

    Skipped
}

/// <summary>One target test point connected to one instrument pin, and why.</summary>
public sealed record ExperimentWiring(string TargetPoint, string InstrumentPin, string Purpose, string? Note = null);

/// <summary>
/// One experiment as data rather than code: what it does, what it needs wired,
/// what it must check first, what it expects to observe, and the result. Making
/// this serialisable is what lets a later planner propose, reorder or reject an
/// experiment without a new class per idea.
/// </summary>
public sealed class Experiment
{
    public string Id { get; set; } = Guid.NewGuid().ToString("n");
    public string Title { get; set; } = string.Empty;

    /// <summary>Why this experiment is worth running, in the operator's language.</summary>
    public string Rationale { get; set; } = string.Empty;

    public ExperimentKind Kind { get; set; }
    public RiskLevel Risk { get; set; } = RiskLevel.ReadOnly;

    /// <summary>"host", "research", "odt-rp2040", or "operator".</summary>
    public string Instrument { get; set; } = "host";

    public List<ExperimentWiring> Wiring { get; set; } = new();

    /// <summary>Conditions that must hold before running. Each is checked and reported, not assumed.</summary>
    public List<string> Preflight { get; set; } = new();

    /// <summary>The observation this experiment should produce, stated before it runs.</summary>
    public List<string> Expects { get; set; } = new();

    /// <summary>Ids of the hypotheses this experiment was selected to test, empty for opening-plan steps.</summary>
    public List<string> TestsHypotheses { get; set; } = new();

    public ExperimentState State { get; set; } = ExperimentState.Proposed;
    public string? Outcome { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }

    public bool IsFinished => State is ExperimentState.Succeeded or ExperimentState.Failed
        or ExperimentState.Blocked or ExperimentState.Skipped;

    public string WiringLine(ExperimentWiring wiring) =>
        $"{wiring.TargetPoint} -> {wiring.InstrumentPin} ({wiring.Purpose})" +
        (string.IsNullOrWhiteSpace(wiring.Note) ? string.Empty : $" — {wiring.Note}");
}
