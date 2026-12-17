using System.Globalization;
using System.Text;

namespace OpenDeviceToolkit.Core.Analysis;

public enum UartParity
{
    None,
    Even,
    Odd
}

/// <summary>Framing of a decoded UART stream. Defaults to the common 8N1.</summary>
public sealed record UartFormat(int DataBits = 8, UartParity Parity = UartParity.None, int StopBits = 1, bool IdleHigh = true);

/// <summary>One decoded UART frame and whether its stop bit (and parity, if used) checked out.</summary>
public sealed record UartByte(byte Value, double StartTimeSeconds, bool FramingValid, bool ParityValid);

public sealed record UartDecodeResult(
    double Baud,
    UartFormat Format,
    IReadOnlyList<UartByte> Bytes,
    int ValidFrames,
    int FramingErrors,
    int ParityErrors,
    double SamplesPerBit,
    string Text)
{
    public int TotalFrames => Bytes.Count;

    public double Validity => TotalFrames == 0 ? 0 : ValidFrames / (double)TotalFrames;

    /// <summary>Valid frames that decode to a printable character (CR, LF and TAB included).</summary>
    public int PrintableValidFrames
    {
        get
        {
            var count = 0;
            foreach (var item in Bytes)
            {
                if (item.FramingValid && item.ParityValid && item.Value is 0x09 or 0x0A or 0x0D or (>= 0x20 and <= 0x7E))
                    count++;
            }

            return count;
        }
    }

    /// <summary>Share of valid frames that are printable. Text streams are mostly printable; coincidental matches are not.</summary>
    public double PrintableFraction => ValidFrames == 0 ? 0 : PrintableValidFrames / (double)ValidFrames;
}

/// <summary>
/// Decodes a logic trace as asynchronous serial (UART). A start bit is taken as
/// any edge from the idle level to the active level; every bit is sampled at its
/// midpoint, which is where a real receiver samples too. A frame only counts as
/// valid when its stop bit is back at the idle level (and its parity bit, when
/// enabled, is correct).
///
/// The decoder does not know or guess the baud rate: callers pass it in. See
/// <see cref="BaudEstimator"/> for the estimation step.
/// </summary>
public static class UartDecoder
{
    public static UartDecodeResult Decode(LogicTrace trace, double baud, UartFormat? format = null)
    {
        ArgumentNullException.ThrowIfNull(trace);
        if (double.IsNaN(baud) || double.IsInfinity(baud) || baud <= 0)
            throw new ArgumentOutOfRangeException(nameof(baud), "Baud rate must be positive and finite.");

        format ??= new UartFormat();
        if (format.DataBits is < 5 or > 9)
            throw new ArgumentOutOfRangeException(nameof(format), "Data bits must be between 5 and 9.");
        if (format.StopBits is < 1 or > 2)
            throw new ArgumentOutOfRangeException(nameof(format), "Stop bits must be 1 or 2.");

        var samples = trace.Samples;
        var samplesPerBit = trace.SampleRateHz / baud;
        var empty = new UartDecodeResult(baud, format, Array.Empty<UartByte>(), 0, 0, 0, samplesPerBit, string.Empty);

        // Fewer than two samples per bit cannot resolve a bit boundary at all.
        if (samples.Count < 2 || samplesPerBit < 2.0)
            return empty;

        var idle = format.IdleHigh;
        var active = !idle;
        var parityBits = format.Parity == UartParity.None ? 0 : 1;
        var stopBitPosition = 1 + format.DataBits + parityBits;
        var frameBits = stopBitPosition + format.StopBits;

        var bytes = new List<UartByte>();
        var valid = 0;
        var framingErrors = 0;
        var parityErrors = 0;

        var searchFrom = 1;
        while (searchFrom < samples.Count - 1)
        {
            var start = -1;
            for (var i = Math.Max(1, searchFrom); i < samples.Count; i++)
            {
                if (samples[i] == active && samples[i - 1] == idle)
                {
                    start = i;
                    break;
                }
            }

            if (start < 0)
                break;

            // A real start bit holds the active level to its midpoint. A spike
            // that is already back at idle is not a start bit.
            var startMid = SampleAt(start, 0.5, samplesPerBit, samples.Count);
            if (startMid < 0)
                break;
            if (samples[startMid] != active)
            {
                searchFrom = start + 1;
                continue;
            }

            var stopSample = SampleAt(start, stopBitPosition + 0.5, samplesPerBit, samples.Count);
            if (stopSample < 0)
                break; // frame runs past the end of the capture: incomplete, not an error

            var value = 0;
            var ones = 0;
            for (var bit = 0; bit < format.DataBits; bit++)
            {
                var index = SampleAt(start, 1 + bit + 0.5, samplesPerBit, samples.Count);
                if (index < 0)
                    break;

                // A logical 1 is the idle (mark) level, whatever its polarity.
                if (samples[index] == idle)
                {
                    value |= 1 << bit;
                    ones++;
                }
            }

            var parityOk = true;
            if (parityBits == 1)
            {
                var parityIndex = SampleAt(start, 1 + format.DataBits + 0.5, samplesPerBit, samples.Count);
                if (parityIndex < 0)
                    break;

                var evenOnes = ones % 2 == 0;
                var expected = format.Parity == UartParity.Even ? !evenOnes : evenOnes;
                parityOk = samples[parityIndex] == expected;
                if (!parityOk)
                    parityErrors++;
            }

            var stopOk = true;
            for (var stop = 0; stop < format.StopBits; stop++)
            {
                var index = SampleAt(start, stopBitPosition + stop + 0.5, samplesPerBit, samples.Count);
                if (index < 0 || samples[index] != idle)
                    stopOk = false;
            }

            if (!stopOk)
                framingErrors++;

            var frameValid = stopOk && parityOk;
            if (frameValid)
                valid++;

            var mask = (1 << format.DataBits) - 1;
            bytes.Add(new UartByte(
                (byte)(value & mask),
                start / (double)trace.SampleRateHz,
                frameValid,
                parityOk));

            var frameEnd = SampleAt(start, stopOk ? frameBits : stopBitPosition + 1, samplesPerBit, samples.Count);
            if (frameEnd < 0)
                frameEnd = samples.Count;

            // Allow a quarter bit of slack so a slightly early edge is still found.
            var slack = (int)Math.Round(samplesPerBit * 0.25, MidpointRounding.AwayFromZero);
            searchFrom = Math.Max(start + 1, frameEnd - slack);
        }

        return new UartDecodeResult(
            baud,
            format,
            bytes.AsReadOnly(),
            valid,
            framingErrors,
            parityErrors,
            samplesPerBit,
            BuildText(bytes));
    }

    /// <summary>Sample index at a bit position, or -1 when it falls past the end of the capture.</summary>
    private static int SampleAt(int start, double bitPosition, double samplesPerBit, int count)
    {
        var index = start + (int)Math.Round(samplesPerBit * bitPosition, MidpointRounding.AwayFromZero);
        return index >= count ? -1 : index;
    }

    /// <summary>
    /// Printable text of the frames that passed their checks. Carriage return,
    /// line feed and tab are shown as escapes so the text stays on one line.
    /// A frame that failed a check is shown as '?'.
    /// </summary>
    private static string BuildText(IReadOnlyList<UartByte> bytes)
    {
        var builder = new StringBuilder(bytes.Count);
        foreach (var item in bytes)
        {
            if (!item.FramingValid || !item.ParityValid)
            {
                builder.Append('?');
                continue;
            }

            var value = item.Value;
            switch (value)
            {
                case 0x0D:
                    builder.Append("\\r");
                    break;
                case 0x0A:
                    builder.Append("\\n");
                    break;
                case 0x09:
                    builder.Append("\\t");
                    break;
                case 0x5C:
                    builder.Append("\\\\");
                    break;
                default:
                    builder.Append(value is >= 0x20 and <= 0x7E ? (char)value : '.');
                    break;
            }
        }

        return builder.ToString();
    }

    internal static string DescribeBaud(double baud) =>
        baud.ToString("0.##", CultureInfo.InvariantCulture) + " baud";
}
