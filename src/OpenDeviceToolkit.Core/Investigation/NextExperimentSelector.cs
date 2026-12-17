using System.Globalization;
using OpenDeviceToolkit.Core.Evidence;
using OpenDeviceToolkit.Core.Research;

namespace OpenDeviceToolkit.Core.Investigation;

/// <summary>An experiment chosen from the open hypotheses, with the score that put it first.</summary>
public sealed record ExperimentProposal(
    Experiment Experiment,
    double Score,
    IReadOnlyList<string> HypothesisIds,
    string Reason);

/// <summary>
/// Chooses the next experiment by discriminating value: how many unresolved
/// hypotheses one run can settle.
///
/// Every input comes from the session and its ledger, so selection works the
/// same way with no AI and no network. Selection never proposes an experiment
/// the machine cannot run, one above the session's risk envelope, or a repeat
/// of an experiment that already ran — except one confirming capture when a
/// signal match was weak.
/// </summary>
public static class NextExperimentSelector
{
    public const double OpenHypothesisWeight = 1.0;
    public const double ConfirmationWeight = 0.75;

    /// <summary>Bonus when an experiment unlocks another that can settle more hypotheses.</summary>
    public const double PrerequisiteBonus = 0.5;

    public const double MaxSafeVolts = 3.3;

    public static ExperimentProposal? Select(InvestigationSession session, InstrumentAvailability availability)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(availability);

        HypothesisEvaluator.Evaluate(session.Hypotheses, session.Evidence);

        var open = session.Hypotheses.Where(hypothesis => !hypothesis.IsResolved).ToList();
        if (open.Count == 0)
            return null;

        var supply = open.Where(hypothesis => hypothesis.Kind == HypothesisKind.SupplyWithinInputDomain).ToList();
        var usb = open.Where(hypothesis => hypothesis.Kind == HypothesisKind.TargetEnumeratesOnUsb).ToList();
        var signal = open
            .Where(hypothesis => hypothesis.Kind is HypothesisKind.SignalLineCarriesUart or HypothesisKind.SignalLineCarriesClockOrPwm)
            .ToList();

        var voltageOk = TryLatestVoltage(session.Evidence, out var volts) && volts <= MaxSafeVolts;
        var proposals = new List<ExperimentProposal>();

        if (supply.Count > 0 && availability.PicoBridge && CanAttempt(session, ExperimentKind.MeasureTargetVoltage))
        {
            var unlocksSignal = signal.Count > 0 && !voltageOk;
            var reason = "Tests " + Describe(supply) + ".";
            if (unlocksSignal)
                reason += " It also unlocks the signal observation that can settle " + Describe(signal) + ".";

            var score = Weight(supply) + (unlocksSignal ? PrerequisiteBonus : 0);
            proposals.Add(Create(InvestigationPlanner.VoltageExperiment(), supply, score, reason));
        }

        if (signal.Count > 0 && availability.PicoBridge && voltageOk && CanAttempt(session, ExperimentKind.CaptureLogic))
        {
            var confirmationOnly = signal.All(hypothesis => hypothesis.NeedsConfirmation);
            var reason = confirmationOnly
                ? "The current signal match is weak (" + Describe(signal) + "); one more capture will confirm or overturn it."
                : "One capture and its analysis discriminate " + Describe(signal) + ".";
            proposals.Add(Create(InvestigationPlanner.CaptureExperiment(), signal, Weight(signal), reason));
        }

        if (usb.Count > 0 && availability.UsbInventory && CanAttempt(session, ExperimentKind.FingerprintUsb))
        {
            var reason = "Reads USB descriptors to test " + Describe(usb) + ".";
            proposals.Add(Create(InvestigationPlanner.FingerprintExperiment(), usb, Weight(usb), reason));
        }

        return proposals
            .Where(proposal => proposal.Experiment.Risk <= session.Envelope)
            .OrderByDescending(proposal => proposal.Score)
            .ThenBy(proposal => TieBreak(proposal.Experiment.Kind))
            .FirstOrDefault();
    }

    private static bool CanAttempt(InvestigationSession session, ExperimentKind kind)
    {
        if (session.Experiments.Any(experiment => experiment.Kind == kind && !experiment.IsFinished))
            return false;

        var finished = session.Experiments.Where(experiment => experiment.Kind == kind && experiment.IsFinished).ToList();
        if (finished.Count == 0)
            return true;

        if (kind != ExperimentKind.CaptureLogic)
            return false;

        // A blocked capture (for example before the rail was measured) does not
        // count as an attempt. An executed capture does, except when the only
        // open signal hypotheses need a confirming repeat.
        var executed = finished.Count(experiment =>
            experiment.State is ExperimentState.Succeeded or ExperimentState.Failed);
        if (executed == 0)
            return true;

        return executed == 1
            && session.Hypotheses
                .Where(hypothesis => hypothesis.Kind is HypothesisKind.SignalLineCarriesUart or HypothesisKind.SignalLineCarriesClockOrPwm)
                .All(hypothesis => hypothesis.IsResolved || hypothesis.NeedsConfirmation);
    }

    private static double Weight(IReadOnlyList<Hypothesis> hypotheses) =>
        hypotheses.Sum(hypothesis => hypothesis.NeedsConfirmation ? ConfirmationWeight : OpenHypothesisWeight);

    private static string Describe(IReadOnlyList<Hypothesis> hypotheses)
    {
        var claims = string.Join("; ", hypotheses.Select(hypothesis => "\"" + hypothesis.Claim + "\""));
        return hypotheses.Count == 1
            ? "the hypothesis " + claims
            : $"{hypotheses.Count} hypotheses: {claims}";
    }

    private static ExperimentProposal Create(
        Experiment experiment,
        IReadOnlyList<Hypothesis> hypotheses,
        double score,
        string reason)
    {
        var ids = hypotheses.Select(hypothesis => hypothesis.Id).ToList();
        experiment.Rationale = reason;
        experiment.TestsHypotheses = ids.ToList();
        return new ExperimentProposal(experiment, score, ids, reason);
    }

    private static bool TryLatestVoltage(EvidenceLedger ledger, out double volts)
    {
        volts = 0;
        var entry = ledger.Entries.LastOrDefault(item =>
            item.Kind == EvidenceKind.Voltage && item.Standing == EvidenceStanding.Observed);

        return entry is not null
            && entry.Data.TryGetValue("volts", out var text)
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out volts);
    }

    private static int TieBreak(ExperimentKind kind) => kind switch
    {
        ExperimentKind.MeasureTargetVoltage => 0,
        ExperimentKind.CaptureLogic => 1,
        ExperimentKind.FingerprintUsb => 2,
        _ => 3
    };
}
