using OpenDeviceToolkit.Core.Research;

namespace OpenDeviceToolkit.Core.Intake;

/// <summary>
/// What the operator is trying to achieve, in a structured form. This is the
/// hand-off point between "the operator said something in their own words"
/// and "ODT can reason about it".
/// </summary>
public enum ObjectiveKind
{
    Unknown = 0,

    /// <summary>Work out what a device or chip is.</summary>
    Identify,

    /// <summary>Read state/evidence without changing anything.</summary>
    Inspect,

    /// <summary>Create a copy of firmware or a partition for safekeeping.</summary>
    Backup,

    /// <summary>Gain a privilege the device does not grant by default.</summary>
    Unlock,

    /// <summary>Write firmware or reprogram a chip.</summary>
    Program,

    /// <summary>Bring a device back to a working state.</summary>
    Repair,

    /// <summary>Give hardware a new purpose after its original purpose is gone.</summary>
    Repurpose,

    /// <summary>Understand a protocol, bus or behaviour.</summary>
    Analyze
}

/// <summary>
/// Where the objective text came from. Kept explicit so reports can state
/// whether a human typed it, spoke it, or a model proposed it.
/// </summary>
public enum IntakeSource
{
    Text = 0,
    Voice,
    Ai
}

/// <summary>
/// A structured objective plus the honest state of what is still unknown.
/// A low-confidence objective is expected to carry clarification questions
/// rather than a plan.
/// </summary>
public sealed class ObjectiveRequest
{
    public string RawText { get; init; } = string.Empty;
    public ObjectiveKind Kind { get; init; } = ObjectiveKind.Unknown;
    public string TargetHint { get; init; } = string.Empty;
    public IReadOnlyList<string> Constraints { get; init; } = Array.Empty<string>();
    public RiskLevel SafetyClass { get; init; } = RiskLevel.ReadOnly;
    public double Confidence { get; init; }
    public IReadOnlyList<string> MissingInformation { get; init; } = Array.Empty<string>();
    public IntakeSource Source { get; init; } = IntakeSource.Text;

    public bool NeedsClarification => MissingInformation.Count > 0 || Confidence < 0.5;

    /// <summary>True when acting on this objective would change stored state.</summary>
    public bool MayModifyDevice => SafetyClass >= RiskLevel.PersistentWrite;

    public string KindLabel => Kind switch
    {
        ObjectiveKind.Identify => "identify",
        ObjectiveKind.Inspect => "inspect",
        ObjectiveKind.Backup => "back up",
        ObjectiveKind.Unlock => "unlock",
        ObjectiveKind.Program => "program/flash",
        ObjectiveKind.Repair => "repair/recover",
        ObjectiveKind.Repurpose => "repurpose",
        ObjectiveKind.Analyze => "analyze",
        _ => "unclear"
    };

    public override string ToString() =>
        $"{KindLabel}: {(string.IsNullOrWhiteSpace(TargetHint) ? "unidentified target" : TargetHint)}";
}
