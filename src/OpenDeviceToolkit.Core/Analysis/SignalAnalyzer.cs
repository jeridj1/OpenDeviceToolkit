namespace OpenDeviceToolkit.Core.Analysis;

/// <summary>
/// Measurements taken directly from a logic trace, without interpreting them.
/// The same facts are what a protocol identifier and, later, a hypothesis
/// engine reason from.
/// </summary>
public sealed record SignalSummary(
    int SampleCount,
    int SampleRateHz,
    double DurationSeconds,
    int GlitchesRemoved,
    int EdgeCount,
    int RisingEdges,
    int FallingEdges,
    double HighFraction,
    bool IsIdle,
    bool IdleLevel,
    int ShortestRunSamples,
    int LongestRunSamples,
    double ShortestRunSeconds,
    double LongestRunSeconds,
    bool IsPeriodic,
    double? PeriodSeconds,
    double? FrequencyHz,
    double? JitterFraction,
    double? DutyCycle);

/// <summary>Edge and timing statistics for one logic trace.</summary>
public static class SignalAnalyzer
{
    /// <summary>
    /// Relative spread of rising-edge intervals above which a signal is not
    /// treated as periodic. Ten percent tolerates sampling quantisation at high
    /// baud without accepting a stream of data bytes as a clock.
    /// </summary>
    public const double PeriodicJitterLimit = 0.10;

    public static SignalSummary Summarize(LogicTrace trace)
    {
        ArgumentNullException.ThrowIfNull(trace);
        return Summarize(trace, 0);
    }

    internal static SignalSummary Summarize(LogicTrace trace, int glitchesRemoved)
    {
        var samples = trace.Samples;
        var count = samples.Count;
        var rate = trace.SampleRateHz;
        var duration = count / (double)rate;

        if (count == 0)
        {
            return new SignalSummary(
                0, rate, 0, glitchesRemoved, 0, 0, 0, 0, IsIdle: true, IdleLevel: false,
                0, 0, 0, 0, IsPeriodic: false, null, null, null, null);
        }

        var runs = LogicTrace.BuildRuns(samples);

        var high = 0;
        for (var i = 0; i < count; i++)
        {
            if (samples[i])
                high++;
        }

        var edges = 0;
        var rising = 0;
        var falling = 0;
        var risingIndices = new List<int>();

        for (var r = 1; r < runs.Count; r++)
        {
            edges++;
            if (runs[r].Level)
            {
                rising++;
                risingIndices.Add(runs[r].Start);
            }
            else
            {
                falling++;
            }
        }

        var shortest = int.MaxValue;
        var longest = 0;
        foreach (var run in runs)
        {
            if (run.Length < shortest)
                shortest = run.Length;
            if (run.Length > longest)
                longest = run.Length;
        }

        var periodic = false;
        double? period = null;
        double? frequency = null;
        double? jitter = null;
        double? duty = null;

        if (risingIndices.Count >= 3)
        {
            var intervals = new double[risingIndices.Count - 1];
            var mean = 0.0;
            for (var i = 0; i < intervals.Length; i++)
            {
                intervals[i] = risingIndices[i + 1] - risingIndices[i];
                mean += intervals[i];
            }

            mean /= intervals.Length;

            var variance = 0.0;
            foreach (var interval in intervals)
                variance += (interval - mean) * (interval - mean);
            variance /= intervals.Length;

            var deviation = Math.Sqrt(variance);
            jitter = mean > 0 ? deviation / mean : double.NaN;

            if (mean > 0)
            {
                period = mean / rate;
                frequency = rate / mean;

                var spanStart = risingIndices[0];
                var spanEnd = risingIndices[^1];
                var highInSpan = 0;
                for (var i = spanStart; i < spanEnd; i++)
                {
                    if (samples[i])
                        highInSpan++;
                }

                duty = spanEnd > spanStart ? highInSpan / (double)(spanEnd - spanStart) : 0;
                periodic = jitter.Value <= PeriodicJitterLimit;
            }
        }

        return new SignalSummary(
            count,
            rate,
            duration,
            glitchesRemoved,
            edges,
            rising,
            falling,
            high / (double)count,
            IsIdle: edges == 0,
            IdleLevel: samples[0],
            ShortestRunSamples: shortest,
            LongestRunSamples: longest,
            ShortestRunSeconds: shortest / (double)rate,
            LongestRunSeconds: longest / (double)rate,
            IsPeriodic: periodic,
            PeriodSeconds: period,
            FrequencyHz: frequency,
            JitterFraction: jitter,
            DutyCycle: duty);
    }
}
