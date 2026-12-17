using System.Globalization;

namespace OpenDeviceToolkit.Core.Analysis;

/// <summary>
/// A UART baud estimate together with the decode it produced. The decode is
/// kept because an estimate without valid frames is not evidence of UART.
/// </summary>
public sealed record BaudEstimate(
    double Baud,
    bool IsStandard,
    string? StandardName,
    double SamplesPerBit,
    double? RawEdgeBaud,
    UartDecodeResult Decode,
    double Confidence,
    string Note)
{
    public int ValidFrames => Decode.ValidFrames;

    public int FramingErrors => Decode.FramingErrors;

    public double Validity => Decode.Validity;

    public string BaudLabel => IsStandard
        ? (StandardName ?? Baud.ToString("0", CultureInfo.InvariantCulture)) + " baud"
        : Baud.ToString("0", CultureInfo.InvariantCulture) + " baud (non-standard)";
}

/// <summary>
/// Estimates the baud rate of an asynchronous serial stream in two stages:
///
/// 1. Edge timing. Inside the active region, runs of equal samples are integer
///    multiples of one bit time. Fitting the greatest common step to those run
///    lengths gives a raw estimate without assuming any baud rate.
/// 2. Framing validity. Every standard baud rate that the sample rate can
///    resolve, plus the raw estimate, is decoded as UART; the candidate whose
///    frames pass their stop-bit checks wins. Edge timing alone cannot tell a
///    run of nine zero bits from nine single bits, but framing can.
///
/// If no candidate produces a valid frame, the result is null: ODT does not
/// report a baud rate it could not back with a decoded frame.
/// </summary>
public static class BaudEstimator
{
    /// <summary>Common serial baud rates. Non-standard rates are still considered via the raw estimate.</summary>
    public static readonly IReadOnlyList<int> StandardBauds = new[]
    {
        300, 600, 1200, 2400, 4800, 9600, 14400, 19200, 28800, 38400, 57600, 76800, 115200,
        128000, 153600, 230400, 250000, 256000, 460800, 500000, 921600, 1000000, 1500000,
        2000000, 3000000
    };

    /// <summary>Below this many samples per bit, midpoint sampling is too coarse to trust.</summary>
    public const double MinimumSamplesPerBit = 2.5;

    public static BaudEstimate? Estimate(LogicTrace trace, UartFormat? format = null)
    {
        ArgumentNullException.ThrowIfNull(trace);
        format ??= new UartFormat();

        var clean = trace.WithoutGlitches(1, out _);
        var raw = RawBaud(clean);

        var candidates = new List<(double Baud, bool Standard, string? Name)>();
        foreach (var baud in StandardBauds)
        {
            if (clean.SampleRateHz / (double)baud < MinimumSamplesPerBit)
                continue;
            candidates.Add((baud, true, baud.ToString(CultureInfo.InvariantCulture)));
        }

        if (raw is > 0 && clean.SampleRateHz / raw.Value >= MinimumSamplesPerBit)
            candidates.Add((raw.Value, false, null));

        BaudEstimate? best = null;
        foreach (var candidate in candidates)
        {
            var decode = UartDecoder.Decode(clean, candidate.Baud, format);
            if (decode.ValidFrames == 0 || decode.Validity < 0.5)
                continue;
            if (Score(decode) <= 0)
                continue;

            var confidence = Math.Clamp(
                decode.Validity * Math.Min(1.0, decode.ValidFrames / 3.0) * (candidate.Standard ? 1.0 : 0.8),
                0,
                1);

            var estimate = new BaudEstimate(
                candidate.Baud,
                candidate.Standard,
                candidate.Name,
                decode.SamplesPerBit,
                raw,
                decode,
                confidence,
                $"{decode.ValidFrames} valid frame(s), {decode.FramingErrors} framing error(s) at {UartDecoder.DescribeBaud(candidate.Baud)}.");

            if (IsBetter(estimate, best, raw))
                best = estimate;
        }

        return best;
    }

    /// <summary>
    /// The raw baud rate implied by run lengths alone, before framing is checked.
    /// Returns null when there is no usable run structure.
    /// </summary>
    public static double? RawBaud(LogicTrace trace)
    {
        ArgumentNullException.ThrowIfNull(trace);

        var runs = LogicTrace.BuildRuns(trace.Samples);
        if (runs.Count < 3)
            return null;

        // The first and last run may be clipped by the capture window; the
        // interior runs are complete.
        var active = new List<SignalRun>();
        for (var r = 1; r < runs.Count - 1; r++)
            active.Add(runs[r]);
        if (active.Count == 0)
            return null;

        var shortest = int.MaxValue;
        foreach (var run in active)
        {
            if (run.Length < shortest)
                shortest = run.Length;
        }

        if (shortest <= 0)
            return null;

        // Long runs are idle gaps between bursts, not multiples of a bit the
        // device was sending, so they are left out of the fit.
        var limit = shortest * 16;
        var fit = active.Where(run => run.Length <= limit).ToList();
        if (fit.Count == 0)
            fit = active;

        var bitLength = (double)shortest;
        for (var iteration = 0; iteration < 5; iteration++)
        {
            double total = 0;
            double units = 0;
            foreach (var run in fit)
            {
                var multiple = Math.Max(1, (int)Math.Round(run.Length / bitLength));
                total += run.Length;
                units += multiple;
            }

            if (units <= 0)
                break;

            var next = total / units;
            if (next <= 0)
                break;

            var delta = Math.Abs(next - bitLength);
            bitLength = next;
            if (delta < 0.01)
                break;
        }

        if (bitLength <= 0)
            return null;

        var baud = trace.SampleRateHz / bitLength;
        return double.IsFinite(baud) && baud > 0 ? baud : null;
    }

    // A baud rate twice the true one can yield MORE valid frames than the true
    // rate: its frames land on idle stretches of the waveform but decode to
    // unprintable bytes. So the score scales valid frames by how printable they
    // are (a real binary stream still gets a quarter of the credit) and
    // penalises framing errors heavily.
    private static double Score(UartDecodeResult decode)
    {
        var frames = decode.ValidFrames - decode.FramingErrors * 2.0 - decode.ParityErrors * 2.0;
        if (frames <= 0)
            return 0;
        return frames * (0.25 + 0.75 * decode.PrintableFraction);
    }

    private static bool IsBetter(BaudEstimate candidate, BaudEstimate? current, double? raw)
    {
        if (current is null)
            return true;

        var candidateScore = Score(candidate.Decode);
        var currentScore = Score(current.Decode);
        if (candidateScore != currentScore)
            return candidateScore > currentScore;

        if (candidate.ValidFrames != current.ValidFrames)
            return candidate.ValidFrames > current.ValidFrames;

        if (candidate.FramingErrors != current.FramingErrors)
            return candidate.FramingErrors < current.FramingErrors;

        // Same evidence: prefer the standard rate, then the one nearer the edge-timing estimate.
        if (candidate.IsStandard != current.IsStandard)
            return candidate.IsStandard;

        if (raw is not null)
            return Math.Abs(candidate.Baud - raw.Value) < Math.Abs(current.Baud - raw.Value);

        return false;
    }
}
