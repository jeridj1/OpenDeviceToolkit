namespace OpenDeviceToolkit.Core.Analysis;

/// <summary>One run of equal samples: a level held from Start for Length samples.</summary>
internal readonly record struct SignalRun(bool Level, int Start, int Length)
{
    public int EndExclusive => Start + Length;
}

/// <summary>
/// A captured digital waveform for one signal line: one boolean per sample and
/// the rate the samples were taken at. Pure data with no hardware types, so
/// every analyser in this namespace can be tested with synthetic waveforms.
/// </summary>
public sealed class LogicTrace
{
    public LogicTrace(IReadOnlyList<bool> samples, int sampleRateHz)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (sampleRateHz <= 0)
            throw new ArgumentOutOfRangeException(nameof(sampleRateHz), "Sample rate must be positive.");

        Samples = samples;
        SampleRateHz = sampleRateHz;
    }

    public IReadOnlyList<bool> Samples { get; }

    public int SampleRateHz { get; }

    public int SampleCount => Samples.Count;

    public double SamplePeriodSeconds => 1.0 / SampleRateHz;

    public double DurationSeconds => SampleCount / (double)SampleRateHz;

    /// <summary>
    /// Returns a copy with internal runs no longer than <paramref name="maxGlitchSamples"/>
    /// absorbed into the level that precedes them. The first and last runs are
    /// never changed: a short run at the boundary may be a clipped real signal,
    /// not a glitch. <paramref name="removed"/> reports how many runs were absorbed.
    /// </summary>
    public LogicTrace WithoutGlitches(int maxGlitchSamples, out int removed)
    {
        removed = 0;
        if (maxGlitchSamples <= 0 || Samples.Count < 3)
            return this;

        var runs = BuildRuns(Samples);
        if (runs.Count < 3)
            return this;

        var copy = Samples.ToArray();
        var changed = false;
        var previousLevel = runs[0].Level;

        for (var r = 1; r < runs.Count - 1; r++)
        {
            var run = runs[r];
            if (run.Length <= maxGlitchSamples)
            {
                for (var i = run.Start; i < run.EndExclusive; i++)
                    copy[i] = previousLevel;
                removed++;
                changed = true;
            }
            else
            {
                previousLevel = run.Level;
            }
        }

        return changed ? new LogicTrace(copy, SampleRateHz) : this;
    }

    internal static List<SignalRun> BuildRuns(IReadOnlyList<bool> samples)
    {
        var runs = new List<SignalRun>();
        if (samples.Count == 0)
            return runs;

        var level = samples[0];
        var start = 0;
        for (var i = 1; i < samples.Count; i++)
        {
            if (samples[i] == level)
                continue;

            runs.Add(new SignalRun(level, start, i - start));
            level = samples[i];
            start = i;
        }

        runs.Add(new SignalRun(level, start, samples.Count - start));
        return runs;
    }
}
