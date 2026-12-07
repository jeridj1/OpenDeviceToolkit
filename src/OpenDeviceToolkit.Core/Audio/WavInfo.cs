namespace OpenDeviceToolkit.Core.Audio;

/// <summary>
/// Minimal RIFF/WAVE header reader. Speech engines require 16 kHz mono PCM,
/// so ODT checks the format before handing a file to an engine instead of
/// producing silently wrong transcripts.
/// </summary>
public sealed record WavInfo(
    string Path,
    bool IsRiffWave,
    int FormatTag,
    int Channels,
    int SampleRate,
    int BitsPerSample,
    long DataBytes)
{
    /// <summary>Format tag 1 is uncompressed PCM; 0xFFFE is extensible PCM.</summary>
    public bool IsPcm => FormatTag == 1 || FormatTag == 0xFFFE;

    public bool IsSpeechReady => IsRiffWave && IsPcm && Channels == 1 && SampleRate == 16000 && BitsPerSample == 16;

    public double DurationSeconds => SampleRate > 0 && Channels > 0 && BitsPerSample > 0
        ? (double)DataBytes / (SampleRate * Channels * (BitsPerSample / 8.0))
        : 0;

    public string Describe() => IsRiffWave
        ? $"{SampleRate} Hz, {Channels} channel(s), {BitsPerSample}-bit, {DurationSeconds:0.0}s"
        : "not a RIFF/WAVE file";

    public string Problem() => IsRiffWave
        ? IsSpeechReady
            ? string.Empty
            : "Speech engines need 16 kHz mono 16-bit PCM. Convert with: ffmpeg -i input -ar 16000 -ac 1 -c:a pcm_s16le output.wav"
        : "The file does not start with a RIFF/WAVE header. Convert it to WAV first (ffmpeg -i input -ar 16000 -ac 1 -c:a pcm_s16le output.wav).";

    /// <summary>
    /// Reads the header of an existing file. Returns a descriptive result for
    /// unreadable or non-WAV files instead of throwing.
    /// </summary>
    public static WavInfo Read(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);

            if (stream.Length < 44) return Invalid(path, "The file is too small to be a WAV file.");

            var riff = new string(reader.ReadChars(4));
            reader.ReadInt32(); // RIFF chunk size
            var wave = new string(reader.ReadChars(4));
            if (!riff.Equals("RIFF", StringComparison.Ordinal) || !wave.Equals("WAVE", StringComparison.Ordinal))
                return Invalid(path, "Missing RIFF/WAVE header.");

            var formatTag = 0;
            var channels = 0;
            var sampleRate = 0;
            var bits = 0;
            long dataBytes = 0;

            while (stream.Position + 8 <= stream.Length)
            {
                var chunkId = new string(reader.ReadChars(4));
                var chunkSize = reader.ReadInt32();
                if (chunkSize < 0) break;

                if (chunkId == "fmt ")
                {
                    formatTag = reader.ReadInt16();
                    channels = reader.ReadInt16();
                    sampleRate = reader.ReadInt32();
                    reader.ReadInt32(); // byte rate
                    reader.ReadInt16(); // block align
                    bits = reader.ReadInt16();
                    var remaining = chunkSize - 16;
                    if (remaining > 0) reader.ReadBytes(remaining);
                }
                else if (chunkId == "data")
                {
                    dataBytes = Math.Max(0, Math.Min(chunkSize, stream.Length - stream.Position));
                    break;
                }
                else
                {
                    stream.Position += chunkSize;
                }

                if (chunkSize % 2 == 1) stream.Position += 1;
            }

            return new WavInfo(path, true, formatTag, channels, sampleRate, bits, dataBytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EndOfStreamException)
        {
            return Invalid(path, ex.Message);
        }
    }

    private static WavInfo Invalid(string path, string _) => new(path, false, 0, 0, 0, 0, 0);
}
