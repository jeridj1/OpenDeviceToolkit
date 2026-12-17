using System.Globalization;
using OpenDeviceToolkit.Core.Evidence;

namespace OpenDeviceToolkit.Core.Investigation;

/// <summary>
/// Decides each hypothesis from the evidence ledger alone.
///
/// Only entries ODT observed, or conclusions ODT inferred from them, can move a
/// hypothesis. A claim from an outside source (<see cref="EvidenceStanding.Reported"/>)
/// never supports or contradicts anything; it can only suggest what to test.
///
/// Evaluation is a pure recomputation over the append-only ledger, so it gives
/// the same answer after a reload, and newer evidence supersedes older evidence
/// of the same kind.
/// </summary>
public static class HypothesisEvaluator
{
    /// <summary>Highest target voltage the RP2040 inputs may see without level shifting.</summary>
    public const double MaxSafeVolts = 3.3;

    /// <summary>A UART match counts as strong only with good framing and at least this many good frames.</summary>
    public const double StrongUartValidity = 0.9;

    public const int StrongUartFrames = 2;

    /// <summary>A periodic match counts as strong at or above this analyser confidence.</summary>
    public const double StrongPeriodicConfidence = 0.75;

    public static void Evaluate(IList<Hypothesis> hypotheses, EvidenceLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(hypotheses);
        ArgumentNullException.ThrowIfNull(ledger);

        foreach (var hypothesis in hypotheses)
        {
            switch (hypothesis.Kind)
            {
                case HypothesisKind.SupplyWithinInputDomain:
                    EvaluateSupply(hypothesis, ledger);
                    break;
                case HypothesisKind.TargetEnumeratesOnUsb:
                    EvaluateUsb(hypothesis, ledger);
                    break;
                case HypothesisKind.SignalLineCarriesUart:
                    EvaluateSignal(hypothesis, ledger, uart: true);
                    break;
                case HypothesisKind.SignalLineCarriesClockOrPwm:
                    EvaluateSignal(hypothesis, ledger, uart: false);
                    break;
                default:
                    Verdict(hypothesis, HypothesisState.Inconclusive, "No evaluator exists for this hypothesis kind.");
                    break;
            }

            hypothesis.EvaluatedAt = DateTimeOffset.UtcNow;
        }
    }

    private static void EvaluateSupply(Hypothesis hypothesis, EvidenceLedger ledger)
    {
        var entry = ledger.Entries.LastOrDefault(item =>
            item.Kind == EvidenceKind.Voltage && item.Standing == EvidenceStanding.Observed);

        if (entry is null)
        {
            Verdict(hypothesis, HypothesisState.Inconclusive, "No voltage measurement has been recorded yet.");
            return;
        }

        if (!entry.Data.TryGetValue("volts", out var text)
            || !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var volts))
        {
            Verdict(hypothesis, HypothesisState.Inconclusive, "The recorded voltage could not be read back.");
            return;
        }

        var value = volts.ToString("0.00", CultureInfo.InvariantCulture);
        if (volts <= MaxSafeVolts)
        {
            Verdict(
                hypothesis,
                HypothesisState.Supported,
                $"Measured {value} V, at or below the 3.3 V input limit.",
                supporting: new[] { entry });
        }
        else
        {
            Verdict(
                hypothesis,
                HypothesisState.Contradicted,
                $"Measured {value} V, above the 3.3 V input limit: level shifting is needed before observing signals.",
                contradicting: new[] { entry });
        }
    }

    private static void EvaluateUsb(Hypothesis hypothesis, EvidenceLedger ledger)
    {
        var usbEntries = ledger.Entries
            .Where(item => item.Tags.Contains("usb", StringComparer.OrdinalIgnoreCase))
            .ToList();

        if (usbEntries.Count == 0)
        {
            Verdict(hypothesis, HypothesisState.Inconclusive, "USB descriptors have not been read yet.");
            return;
        }

        var candidates = usbEntries
            .Where(item => item.Kind == EvidenceKind.Fingerprint
                && item.Tags.Contains("candidate", StringComparer.OrdinalIgnoreCase))
            .ToList();

        if (candidates.Count > 0)
        {
            var names = string.Join(", ", candidates.Select(item =>
                item.Title.Replace("USB: ", string.Empty, StringComparison.Ordinal)));
            Verdict(
                hypothesis,
                HypothesisState.Supported,
                $"USB inventory matched {candidates.Count} device(s): {names}.",
                supporting: candidates);
            return;
        }

        var gap = ledger.Entries.LastOrDefault(item =>
            item.Kind == EvidenceKind.Note
            && item.Tags.Contains("usb", StringComparer.OrdinalIgnoreCase)
            && item.Tags.Contains("gap", StringComparer.OrdinalIgnoreCase));

        if (gap is not null)
        {
            Verdict(
                hypothesis,
                HypothesisState.Contradicted,
                gap.Summary,
                contradicting: new[] { gap });
            return;
        }

        var inventory = usbEntries.LastOrDefault(item => item.Kind == EvidenceKind.Fingerprint);
        if (inventory is not null
            && inventory.Data.TryGetValue("count", out var count)
            && count == "0")
        {
            Verdict(
                hypothesis,
                HypothesisState.Inconclusive,
                "USB inventory reported no devices at all, so the inventory itself may be unavailable.");
            return;
        }

        Verdict(hypothesis, HypothesisState.Inconclusive, "USB inventory ran but did not test this claim.");
    }

    private static void EvaluateSignal(Hypothesis hypothesis, EvidenceLedger ledger, bool uart)
    {
        var analysisIndex = LastIndex(ledger, item => item.Kind == EvidenceKind.SignalAnalysis);
        var captureIndex = LastIndex(ledger, item =>
            item.Kind == EvidenceKind.LogicCapture && item.Standing == EvidenceStanding.Observed);

        if (analysisIndex < 0 && captureIndex < 0)
        {
            Verdict(hypothesis, HypothesisState.Inconclusive, "No logic capture has been recorded yet.");
            return;
        }

        // A newer capture without its own analysis supersedes an older verdict.
        if (captureIndex > analysisIndex)
        {
            var capture = ledger.Entries[captureIndex];
            if (IsIdleCapture(capture))
            {
                Verdict(
                    hypothesis,
                    HypothesisState.Contradicted,
                    "The latest capture held a constant level for the whole window: nothing was driving the line.",
                    contradicting: new[] { capture });
                return;
            }

            Verdict(hypothesis, HypothesisState.Inconclusive, "The latest capture has edges but has not been analysed yet.");
            return;
        }

        var analysis = ledger.Entries[analysisIndex];
        var top = analysis.Data.TryGetValue("top_candidate", out var candidate) ? candidate : null;
        if (string.IsNullOrEmpty(top))
        {
            Verdict(hypothesis, HypothesisState.Inconclusive, "The latest analysis recorded no protocol candidate.");
            return;
        }

        if (uart)
        {
            if (top == "UART")
                ConfirmUart(hypothesis, analysis);
            else
                Verdict(
                    hypothesis,
                    HypothesisState.Contradicted,
                    $"Analysis of the latest capture matched {top}, not UART.",
                    contradicting: new[] { analysis });
            return;
        }

        if (top.StartsWith("Periodic", StringComparison.Ordinal))
            ConfirmPeriodic(hypothesis, analysis);
        else
            Verdict(
                hypothesis,
                HypothesisState.Contradicted,
                $"Analysis of the latest capture matched {top}, not a periodic signal.",
                contradicting: new[] { analysis });
    }

    private static void ConfirmUart(Hypothesis hypothesis, EvidenceEntry analysis)
    {
        var validity = Number(analysis, "uart_validity");
        var frames = (int)Number(analysis, "uart_valid_frames");
        var baud = analysis.Data.TryGetValue("uart_baud", out var baudText) && baudText.Length > 0 ? baudText : "unknown";
        var text = analysis.Data.TryGetValue("uart_text", out var decoded) ? decoded : string.Empty;
        var strong = validity >= StrongUartValidity && frames >= StrongUartFrames;

        var reasoning =
            $"Analysis of the latest capture matches UART at {baud} baud: {frames} valid frame(s), validity " +
            $"{validity.ToString("0.###", CultureInfo.InvariantCulture)}" +
            (string.IsNullOrEmpty(text) ? string.Empty : $", text \"{text}\"") +
            (strong ? "." : ". Only weak evidence so far; a second capture should confirm it.");

        Verdict(hypothesis, HypothesisState.Supported, reasoning, supporting: new[] { analysis });
        hypothesis.NeedsConfirmation = !strong;
    }

    private static void ConfirmPeriodic(Hypothesis hypothesis, EvidenceEntry analysis)
    {
        var confidence = Number(analysis, "top_confidence");
        var frequency = analysis.Data.TryGetValue("frequency_hz", out var value) && value.Length > 0 ? value : "unknown";
        var strong = confidence >= StrongPeriodicConfidence;

        var reasoning =
            $"Analysis of the latest capture is periodic at about {frequency} Hz, confidence " +
            $"{confidence.ToString("0.###", CultureInfo.InvariantCulture)}" +
            (strong ? "." : ". Only weak evidence so far; a second capture should confirm it.");

        Verdict(hypothesis, HypothesisState.Supported, reasoning, supporting: new[] { analysis });
        hypothesis.NeedsConfirmation = !strong;
    }

    private static void Verdict(
        Hypothesis hypothesis,
        HypothesisState state,
        string reasoning,
        IReadOnlyList<EvidenceEntry>? supporting = null,
        IReadOnlyList<EvidenceEntry>? contradicting = null)
    {
        hypothesis.State = state;
        hypothesis.NeedsConfirmation = false;
        hypothesis.Reasoning = reasoning;
        hypothesis.SupportingEvidence = supporting is null
            ? new List<string>()
            : supporting.Select(entry => entry.Id).ToList();
        hypothesis.ContradictingEvidence = contradicting is null
            ? new List<string>()
            : contradicting.Select(entry => entry.Id).ToList();
    }

    private static bool IsIdleCapture(EvidenceEntry capture) =>
        capture.Data.TryGetValue("transitions", out var transitions)
        && transitions == "0";

    private static double Number(EvidenceEntry entry, string key) =>
        entry.Data.TryGetValue(key, out var text)
        && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0;

    private static int LastIndex(EvidenceLedger ledger, Predicate<EvidenceEntry> match)
    {
        for (var index = ledger.Entries.Count - 1; index >= 0; index--)
        {
            if (match(ledger.Entries[index]))
                return index;
        }

        return -1;
    }
}
