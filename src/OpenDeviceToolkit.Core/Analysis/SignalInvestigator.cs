using System.Globalization;

namespace OpenDeviceToolkit.Core.Analysis;

/// <summary>One protocol or signal type that could explain a trace, with the reasoning behind it.</summary>
public sealed record ProtocolCandidate(
    string Name,
    double Confidence,
    string Reasoning,
    IReadOnlyDictionary<string, string> Evidence);

/// <summary>Everything analysis established about one trace: measurements, attempts and candidates.</summary>
public sealed record SignalAnalysisResult(
    LogicTrace Original,
    LogicTrace Clean,
    SignalSummary Summary,
    BaudEstimate? UartBaud,
    UartDecodeResult? UartDecode,
    IReadOnlyList<ProtocolCandidate> Candidates)
{
    /// <summary>
    /// One sentence the operator can read. Candidates are hypotheses, so the
    /// wording says "matches" or "could be", never "is".
    /// </summary>
    public string Verdict
    {
        get
        {
            if (Summary.IsIdle)
            {
                return $"The line held {(Summary.IdleLevel ? "high" : "low")} for the whole " +
                       $"{Format(Summary.DurationSeconds * 1000)} ms window: nothing was driving it.";
            }

            if (Candidates.Count == 0)
                return "Edges were present, but no known protocol matched them.";

            var top = Candidates[0];
            var tail = Candidates.Count > 1
                ? " Also possible: " + string.Join("; ", Candidates.Skip(1).Select(candidate => candidate.Name)) + "."
                : string.Empty;

            return top.Reasoning + tail;
        }
    }

    /// <summary>Structured values for the evidence ledger, so later steps reason over numbers, not prose.</summary>
    public Dictionary<string, string> ToEvidenceData()
    {
        var data = new Dictionary<string, string>
        {
            ["edge_count"] = Summary.EdgeCount.ToString(CultureInfo.InvariantCulture),
            ["rising_edges"] = Summary.RisingEdges.ToString(CultureInfo.InvariantCulture),
            ["falling_edges"] = Summary.FallingEdges.ToString(CultureInfo.InvariantCulture),
            ["glitches_removed"] = Summary.GlitchesRemoved.ToString(CultureInfo.InvariantCulture),
            ["high_fraction"] = Summary.HighFraction.ToString("0.###", CultureInfo.InvariantCulture),
            ["shortest_run_samples"] = Summary.ShortestRunSamples.ToString(CultureInfo.InvariantCulture),
            ["longest_run_samples"] = Summary.LongestRunSamples.ToString(CultureInfo.InvariantCulture),
            ["shortest_run_us"] = Format(Summary.ShortestRunSeconds * 1_000_000),
            ["longest_run_us"] = Format(Summary.LongestRunSeconds * 1_000_000),
            ["idle"] = Summary.IsIdle ? "true" : "false"
        };

        if (Summary.FrequencyHz.HasValue)
        {
            data["frequency_hz"] = Format(Summary.FrequencyHz.Value);
            data["period_ms"] = Format((Summary.PeriodSeconds ?? 0) * 1000);
        }

        if (Summary.DutyCycle.HasValue)
            data["duty_cycle"] = Format(Summary.DutyCycle.Value);

        if (Summary.JitterFraction.HasValue)
            data["jitter"] = Format(Summary.JitterFraction.Value);

        if (Summary.IsPeriodic)
            data["periodic"] = "true";

        // UART numbers are recorded only when UART is an actual candidate: a
        // coincidental framing match on a plain square wave is not reported as a
        // baud rate.
        if (UartBaud is not null && UartDecode is not null &&
            Candidates.Any(candidate => candidate.Name == "UART"))
        {
            data["uart_baud"] = Format(UartBaud.Baud);
            data["uart_standard"] = UartBaud.IsStandard ? "true" : "false";
            data["uart_samples_per_bit"] = Format(UartBaud.SamplesPerBit);
            data["uart_valid_frames"] = UartDecode.ValidFrames.ToString(CultureInfo.InvariantCulture);
            data["uart_total_frames"] = UartDecode.TotalFrames.ToString(CultureInfo.InvariantCulture);
            data["uart_framing_errors"] = UartDecode.FramingErrors.ToString(CultureInfo.InvariantCulture);
            data["uart_parity_errors"] = UartDecode.ParityErrors.ToString(CultureInfo.InvariantCulture);
            data["uart_validity"] = Format(UartDecode.Validity);
            data["uart_text"] = UartDecode.Text;
        }

        if (Candidates.Count > 0)
        {
            data["top_candidate"] = Candidates[0].Name;
            data["top_confidence"] = Format(Candidates[0].Confidence);
            data["candidates"] = string.Join(", ", Candidates.Select(candidate =>
                $"{candidate.Name} ({Format(candidate.Confidence)})"));
        }

        return data;
    }

    private static string Format(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}

/// <summary>
/// Turns a raw trace into measurements and protocol candidates. Pure and
/// synchronous: it never touches hardware or the network, so it gives the same
/// answer on a live capture, a saved capture or a synthetic test waveform.
/// </summary>
public static class SignalInvestigator
{
    /// <summary>Single-sample spikes are treated as glitches before analysis.</summary>
    public const int DefaultGlitchSamples = 1;

    public static SignalAnalysisResult Analyze(LogicTrace trace)
    {
        ArgumentNullException.ThrowIfNull(trace);

        var clean = trace.WithoutGlitches(DefaultGlitchSamples, out var removed);
        var summary = SignalAnalyzer.Summarize(clean, removed);

        BaudEstimate? baud = null;
        if (summary.EdgeCount > 0 && clean.SampleCount > 0)
            baud = BaudEstimator.Estimate(clean);

        var decode = baud?.Decode;
        var candidates = BuildCandidates(summary, baud, decode);

        return new SignalAnalysisResult(trace, clean, summary, baud, decode, candidates);
    }

    private static IReadOnlyList<ProtocolCandidate> BuildCandidates(
        SignalSummary summary,
        BaudEstimate? baud,
        UartDecodeResult? decode)
    {
        if (summary.IsIdle)
            return Array.Empty<ProtocolCandidate>();

        var candidates = new List<ProtocolCandidate>();

        // A plain square wave can coincidentally satisfy UART stop-bit checks at
        // some baud rate while decoding to nothing but unprintable bytes. Real
        // serial text is mostly printable (CR, LF and TAB included), so a
        // mostly-binary decode is not reported as a UART candidate.
        var printableFraction = decode?.PrintableFraction ?? 0;

        if (baud is not null && decode is not null && decode.ValidFrames >= 1 && decode.Validity >= 0.75 && printableFraction >= 0.5)
        {
            var confidence = Math.Clamp(
                0.35 + 0.6 * decode.Validity * Math.Min(1.0, decode.ValidFrames / 4.0),
                0,
                0.95);

            var text = string.IsNullOrEmpty(decode.Text) ? "(no printable bytes)" : $"\"{decode.Text}\"";
            var reasoning =
                $"Matches UART at {baud.BaudLabel}: {decode.ValidFrames} valid frame(s), " +
                $"{decode.FramingErrors} framing error(s), text {text}.";

            if (decode.ValidFrames < 2 || decode.Validity < 0.9)
                reasoning += " Weak evidence: treat as a hypothesis until more captures agree.";

            candidates.Add(new ProtocolCandidate(
                "UART",
                confidence,
                reasoning,
                new Dictionary<string, string>
                {
                    ["protocol"] = "UART",
                    ["baud"] = baud.Baud.ToString("0.###", CultureInfo.InvariantCulture),
                    ["standard_baud"] = baud.IsStandard ? "true" : "false",
                    ["samples_per_bit"] = baud.SamplesPerBit.ToString("0.###", CultureInfo.InvariantCulture),
                    ["valid_frames"] = decode.ValidFrames.ToString(CultureInfo.InvariantCulture),
                    ["total_frames"] = decode.TotalFrames.ToString(CultureInfo.InvariantCulture),
                    ["framing_errors"] = decode.FramingErrors.ToString(CultureInfo.InvariantCulture),
                    ["parity_errors"] = decode.ParityErrors.ToString(CultureInfo.InvariantCulture),
                    ["validity"] = decode.Validity.ToString("0.###", CultureInfo.InvariantCulture),
                    ["text"] = decode.Text
                }));
        }

        if (summary.IsPeriodic)
        {
            var jitter = summary.JitterFraction ?? 1;
            var frequency = summary.FrequencyHz ?? 0;
            var duty = (summary.DutyCycle ?? 0) * 100;
            var confidence = jitter <= 0.05 && summary.RisingEdges >= 3 ? 0.75 : 0.5;
            if (candidates.Count > 0)
                confidence = Math.Min(confidence, candidates[0].Confidence - 0.05);

            candidates.Add(new ProtocolCandidate(
                "Periodic digital signal (clock or PWM)",
                confidence,
                $"Periodic timing: looks like a clock or PWM at about {frequency.ToString("0.###", CultureInfo.InvariantCulture)} Hz " +
                $"(jitter {jitter.ToString("P1", CultureInfo.InvariantCulture)}), duty cycle " +
                $"{duty.ToString("0", CultureInfo.InvariantCulture)} %.",
                new Dictionary<string, string>
                {
                    ["protocol"] = "periodic",
                    ["frequency_hz"] = frequency.ToString("0.###", CultureInfo.InvariantCulture),
                    ["duty_cycle"] = (summary.DutyCycle ?? 0).ToString("0.###", CultureInfo.InvariantCulture),
                    ["jitter"] = jitter.ToString("0.###", CultureInfo.InvariantCulture)
                }));
        }

        if (candidates.Count == 0)
        {
            var shortestUs = summary.ShortestRunSeconds * 1_000_000;
            var longestUs = summary.LongestRunSeconds * 1_000_000;

            candidates.Add(new ProtocolCandidate(
                "Unclassified digital activity",
                0.25,
                $"Unclassified digital activity: {summary.EdgeCount} edge(s) with irregular timing; no known protocol matched. " +
                $"Pulse widths run from {shortestUs.ToString("0.###", CultureInfo.InvariantCulture)} us to " +
                $"{longestUs.ToString("0.###", CultureInfo.InvariantCulture)} us.",
                new Dictionary<string, string>
                {
                    ["protocol"] = "unknown",
                    ["shortest_run_us"] = shortestUs.ToString("0.###", CultureInfo.InvariantCulture),
                    ["longest_run_us"] = longestUs.ToString("0.###", CultureInfo.InvariantCulture)
                }));
        }

        return candidates.OrderByDescending(candidate => candidate.Confidence).ToList().AsReadOnly();
    }
}
