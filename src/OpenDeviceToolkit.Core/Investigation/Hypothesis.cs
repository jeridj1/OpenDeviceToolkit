namespace OpenDeviceToolkit.Core.Investigation;

/// <summary>
/// What a hypothesis predicts about the target. The kind decides which evidence
/// can test it and which experiment can produce that evidence.
/// </summary>
public enum HypothesisKind
{
    /// <summary>The measured target supply is at or below the RP2040 input limit.</summary>
    SupplyWithinInputDomain,

    /// <summary>The target appears in the host's USB inventory as a matching device.</summary>
    TargetEnumeratesOnUsb,

    /// <summary>The observed signal line carries an asynchronous serial stream.</summary>
    SignalLineCarriesUart,

    /// <summary>The observed signal line carries a periodic clock or PWM signal.</summary>
    SignalLineCarriesClockOrPwm
}

/// <summary>
/// Lifecycle of a hypothesis. A hypothesis starts <see cref="Proposed"/>, is
/// evaluated against the ledger, and becomes <see cref="Supported"/>,
/// <see cref="Contradicted"/> or <see cref="Inconclusive"/>. Evaluation runs
/// again after every new piece of evidence, so a later observation can overturn
/// an earlier verdict.
/// </summary>
public enum HypothesisState
{
    Proposed,
    Supported,
    Contradicted,
    Inconclusive
}

/// <summary>
/// One claim about the target, with the verdict the recorded evidence supports.
/// The claim is ODT's own, not an AI service's, and its verdict can always be
/// traced back to ledger entries by id.
/// </summary>
public sealed class Hypothesis
{
    public string Id { get; set; } = Guid.NewGuid().ToString("n");
    public HypothesisKind Kind { get; set; }
    public string Claim { get; set; } = string.Empty;

    /// <summary>Why the claim is worth testing, in the operator's language.</summary>
    public string Rationale { get; set; } = string.Empty;

    public HypothesisState State { get; set; } = HypothesisState.Proposed;

    /// <summary>
    /// True when the evidence agrees but is weak enough that a repeat
    /// observation should confirm it before it is treated as settled.
    /// </summary>
    public bool NeedsConfirmation { get; set; }

    public List<string> SupportingEvidence { get; set; } = new();
    public List<string> ContradictingEvidence { get; set; } = new();
    public string Reasoning { get; set; } = string.Empty;
    public DateTimeOffset? EvaluatedAt { get; set; }

    /// <summary>Supported or contradicted without needing a confirming repeat.</summary>
    public bool IsResolved =>
        !NeedsConfirmation && State is HypothesisState.Supported or HypothesisState.Contradicted;
}

/// <summary>
/// The claims ODT starts an investigation with, before any evidence exists.
/// They are read-only assumptions every passive investigation has to settle,
/// so nothing here needs an AI service or a network connection.
/// </summary>
public static class HypothesisCatalog
{
    public static IReadOnlyList<Hypothesis> Form(string targetDescription)
    {
        var target = string.IsNullOrWhiteSpace(targetDescription) ? null : targetDescription.Trim();

        var hypotheses = new List<Hypothesis>
        {
            new()
            {
                Kind = HypothesisKind.SupplyWithinInputDomain,
                Claim = "The target supply is at or below 3.3 V",
                Rationale = "Above 3.3 V the RP2040 inputs cannot touch the target without level shifting, so every electrical observation depends on this."
            }
        };

        if (target is not null)
        {
            hypotheses.Add(new Hypothesis
            {
                Kind = HypothesisKind.TargetEnumeratesOnUsb,
                Claim = $"The target ({target}) is present on the USB bus",
                Rationale = "If the device enumerates, its descriptors are free evidence; if it does not, the investigation has to move to electrical observation."
            });
        }

        hypotheses.Add(new Hypothesis
        {
            Kind = HypothesisKind.SignalLineCarriesUart,
            Claim = "The observed signal line carries a UART serial stream",
            Rationale = "Serial text at a recognisable baud rate would identify a console or data link."
        });

        hypotheses.Add(new Hypothesis
        {
            Kind = HypothesisKind.SignalLineCarriesClockOrPwm,
            Claim = "The observed signal line carries a periodic clock or PWM signal",
            Rationale = "A steady period points to a clock, a PWM output or a repeating frame rather than a data stream."
        });

        return hypotheses.AsReadOnly();
    }
}
