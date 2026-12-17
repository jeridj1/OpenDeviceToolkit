using OpenDeviceToolkit.Core.Analysis;

namespace OpenDeviceToolkit.Tests.Analysis;

/// <summary>Synthetic waveforms, so the analysers are tested without hardware.</summary>
internal static class WaveformFactory
{
    /// <summary>Asynchronous serial 8N1 waveform: two idle bits, the bytes, four idle bits.</summary>
    public static bool[] Uart(string text, double baud, int sampleRateHz, bool idleHigh = true)
    {
        var active = !idleHigh;
        var bits = new List<bool>();
        for (var i = 0; i < 2; i++)
            bits.Add(idleHigh);

        foreach (var ch in text)
        {
            var value = (byte)ch;
            bits.Add(active); // start bit
            for (var bit = 0; bit < 8; bit++)
                bits.Add(((value >> bit) & 1) == 1 ? idleHigh : active);
            bits.Add(idleHigh); // stop bit
        }

        for (var i = 0; i < 4; i++)
            bits.Add(idleHigh);

        var samplesPerBit = sampleRateHz / baud;
        var count = (int)Math.Ceiling(bits.Count * samplesPerBit);
        var samples = new bool[count];
        for (var i = 0; i < count; i++)
        {
            var bit = Math.Min(bits.Count - 1, (int)(i / samplesPerBit));
            samples[i] = bits[bit];
        }

        return samples;
    }

    public static bool[] SquareWave(int sampleRateHz, double frequencyHz, double dutyCycle = 0.5, double seconds = 0.01)
    {
        var count = (int)Math.Round(sampleRateHz * seconds);
        var period = sampleRateHz / frequencyHz;
        var samples = new bool[count];
        for (var i = 0; i < count; i++)
            samples[i] = (i % period) < period * dutyCycle;
        return samples;
    }
}

public sealed class SignalAnalyzerTests
{
    [Fact]
    public void Idle_line_reports_no_edges_and_no_candidates()
    {
        var trace = new LogicTrace(new bool[1000], 1_000_000);

        var result = SignalInvestigator.Analyze(trace);

        Assert.True(result.Summary.IsIdle);
        Assert.False(result.Summary.IdleLevel);
        Assert.Equal(0, result.Summary.EdgeCount);
        Assert.Empty(result.Candidates);
        Assert.Null(result.UartBaud);
        Assert.Contains("held low", result.Verdict);
    }

    [Fact]
    public void Square_wave_is_measured_as_periodic_with_frequency_and_duty()
    {
        var trace = new LogicTrace(WaveformFactory.SquareWave(1_000_000, 1_000), 1_000_000);

        var result = SignalInvestigator.Analyze(trace);

        Assert.True(result.Summary.IsPeriodic);
        Assert.NotNull(result.Summary.FrequencyHz);
        Assert.Equal(1_000, result.Summary.FrequencyHz!.Value, 1);
        Assert.NotNull(result.Summary.DutyCycle);
        Assert.Equal(0.5, result.Summary.DutyCycle!.Value, 2);
        Assert.Equal(0, result.Summary.GlitchesRemoved);

        var candidate = Assert.Single(result.Candidates);
        Assert.Contains("Periodic", candidate.Name);
        Assert.DoesNotContain(result.Candidates, c => c.Name == "UART");
        Assert.Equal("true", result.ToEvidenceData()["periodic"]);
    }

    [Fact]
    public void Single_sample_glitch_is_removed()
    {
        var samples = new bool[100];
        samples[40] = true; // one stray high sample inside a low line

        var trace = new LogicTrace(samples, 1_000_000);
        var clean = trace.WithoutGlitches(1, out var removed);
        var result = SignalInvestigator.Analyze(trace);

        Assert.Equal(1, removed);
        Assert.False(clean.Samples[40]);
        Assert.True(result.Summary.IsIdle);
        Assert.Equal(1, result.Summary.GlitchesRemoved);
        Assert.Equal(0, result.Summary.EdgeCount);
        Assert.Empty(result.Candidates);
    }

    [Fact]
    public void LogicTrace_rejects_invalid_inputs()
    {
        Assert.Throws<ArgumentNullException>(() => new LogicTrace(null!, 1_000_000));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LogicTrace(new bool[10], 0));
    }
}

public sealed class UartDecoderTests
{
    [Fact]
    public void Stream_at_9600_is_decoded_exactly()
    {
        var trace = new LogicTrace(WaveformFactory.Uart("OK\r\n", 9600, 1_000_000), 1_000_000);

        var result = SignalInvestigator.Analyze(trace);

        Assert.NotNull(result.UartBaud);
        Assert.Equal(9600, result.UartBaud!.Baud, 3);
        Assert.True(result.UartBaud.IsStandard);

        Assert.NotNull(result.UartDecode);
        Assert.Equal(4, result.UartDecode!.ValidFrames);
        Assert.Equal(0, result.UartDecode.FramingErrors);
        Assert.Equal("OK\\r\\n", result.UartDecode.Text);

        var uart = Assert.Single(result.Candidates, c => c.Name == "UART");
        Assert.True(uart.Confidence >= 0.8, $"confidence was {uart.Confidence}");
        Assert.Contains("9600 baud", uart.Reasoning);
        Assert.Contains("OK", uart.Reasoning);
    }

    [Fact]
    public void Stream_at_115200_is_identified_despite_few_samples_per_bit()
    {
        // 1 MHz / 115200 is only 8.68 samples per bit.
        var trace = new LogicTrace(WaveformFactory.Uart("AT\r\n", 115200, 1_000_000), 1_000_000);

        var result = SignalInvestigator.Analyze(trace);

        Assert.NotNull(result.UartBaud);
        Assert.Equal(115200, result.UartBaud!.Baud, 1);
        Assert.NotNull(result.UartDecode);
        Assert.Equal(4, result.UartDecode!.ValidFrames);
        Assert.Equal(0, result.UartDecode.FramingErrors);
        Assert.Equal("AT\\r\\n", result.UartDecode.Text);
    }

    [Fact]
    public void Inverted_idle_level_is_decoded_too()
    {
        var trace = new LogicTrace(WaveformFactory.Uart("Hi", 9600, 1_000_000, idleHigh: false), 1_000_000);

        var result = UartDecoder.Decode(trace, 9600, new UartFormat(IdleHigh: false));

        Assert.Equal(2, result.ValidFrames);
        Assert.Equal("Hi", result.Text);
    }

    [Fact]
    public void Decoding_at_the_wrong_baud_reports_framing_errors()
    {
        var trace = new LogicTrace(WaveformFactory.Uart("UUUU", 9600, 1_000_000), 1_000_000);

        var result = UartDecoder.Decode(trace, 19200);

        Assert.True(result.TotalFrames > 0);
        Assert.True(result.FramingErrors > 0 || result.Validity < 1.0,
            $"expected the wrong baud to fail framing: {result.ValidFrames} valid, {result.FramingErrors} errors, {result.TotalFrames} frames");
    }

    [Fact]
    public void Decoding_needs_at_least_two_samples_per_bit()
    {
        var trace = new LogicTrace(WaveformFactory.Uart("A", 1_000_000, 1_000_000), 1_000_000);

        var result = UartDecoder.Decode(trace, 1_000_000);

        Assert.Equal(0, result.TotalFrames);
        Assert.Equal(string.Empty, result.Text);
    }

    [Fact]
    public void Raw_edge_timing_estimate_is_close_to_the_true_baud()
    {
        var trace = new LogicTrace(WaveformFactory.Uart("OK\r\n", 9600, 1_000_000), 1_000_000);

        var raw = BaudEstimator.RawBaud(trace);

        Assert.NotNull(raw);
        Assert.InRange(raw!.Value, 9600 * 0.95, 9600 * 1.05);
    }

    [Fact]
    public void Noise_without_uart_framing_yields_no_baud_estimate()
    {
        // Irregular pulses of random-ish widths: edges exist, but no framing should validate.
        var samples = new List<bool>();
        var widths = new[] { 37, 211, 5, 640, 93, 17, 410, 58, 1200, 29, 77, 330, 14, 505, 61, 250 };
        var level = false;
        foreach (var width in widths)
        {
            for (var i = 0; i < width; i++)
                samples.Add(level);
            level = !level;
        }

        for (var i = 0; i < 500; i++)
            samples.Add(level);

        var trace = new LogicTrace(samples, 1_000_000);
        var result = SignalInvestigator.Analyze(trace);

        Assert.True(result.UartBaud is null || result.UartBaud.ValidFrames < 2,
            $"irregular noise should not look like a UART stream: {result.UartBaud?.Baud} baud, {result.UartBaud?.ValidFrames} frames");
        Assert.DoesNotContain(result.Candidates, c => c.Name == "UART" && c.Confidence >= 0.8);
    }
}
