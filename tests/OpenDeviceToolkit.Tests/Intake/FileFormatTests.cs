using OpenDeviceToolkit.Core.Audio;
using OpenDeviceToolkit.Hardware.Rp2040;

namespace OpenDeviceToolkit.Tests.Intake;

public class FileFormatTests
{
    private static string WriteWav(int sampleRate, short channels, short bits, int dataBytes)
    {
        var path = Path.Combine(Path.GetTempPath(), $"odt-wav-{Guid.NewGuid():N}.wav");
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);

        writer.Write("RIFF".ToCharArray());
        writer.Write(36 + dataBytes);
        writer.Write("WAVE".ToCharArray());
        writer.Write("fmt ".ToCharArray());
        writer.Write(16);
        writer.Write((short)1);          // PCM
        writer.Write(channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channels * bits / 8);
        writer.Write((short)(channels * bits / 8));
        writer.Write(bits);
        writer.Write("data".ToCharArray());
        writer.Write(dataBytes);
        writer.Write(new byte[dataBytes]);

        return path;
    }

    [Fact]
    public void WavInfo_16kMonoPcm_IsSpeechReady()
    {
        var path = WriteWav(16000, 1, 16, 3200);
        try
        {
            var info = WavInfo.Read(path);

            Assert.True(info.IsRiffWave);
            Assert.True(info.IsSpeechReady);
            Assert.Equal(16000, info.SampleRate);
            Assert.Equal(string.Empty, info.Problem());
            Assert.True(info.DurationSeconds > 0.09 && info.DurationSeconds < 0.11);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void WavInfo_44kStereo_ExplainsHowToConvert()
    {
        var path = WriteWav(44100, 2, 16, 4410);
        try
        {
            var info = WavInfo.Read(path);

            Assert.False(info.IsSpeechReady);
            Assert.Contains("ffmpeg", info.Problem(), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void WavInfo_NonWavFile_IsReportedNotThrown()
    {
        var path = Path.Combine(Path.GetTempPath(), $"odt-junk-{Guid.NewGuid():N}.wav");
        File.WriteAllText(path, "this is not audio at all, just text pretending to be a recording");
        try
        {
            var info = WavInfo.Read(path);

            Assert.False(info.IsRiffWave);
            Assert.NotEqual(string.Empty, info.Problem());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Uf2_ValidImage_IsAccepted()
    {
        var path = WriteUf2(valid: true);
        try
        {
            var info = PicoBootloader.Inspect(path);

            Assert.True(info.IsValid);
            Assert.Equal(2, info.Blocks);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Uf2_WrongMagic_IsRejected()
    {
        var path = WriteUf2(valid: false);
        try
        {
            var info = PicoBootloader.Inspect(path);

            Assert.False(info.IsValid);
            Assert.Contains("magic", info.Reason, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Uf2_TruncatedFile_IsRejected()
    {
        var path = Path.Combine(Path.GetTempPath(), $"odt-uf2-{Guid.NewGuid():N}.uf2");
        File.WriteAllBytes(path, new byte[700]); // not a multiple of 512
        try
        {
            var info = PicoBootloader.Inspect(path);

            Assert.False(info.IsValid);
            Assert.Contains("512", info.Reason, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string WriteUf2(bool valid)
    {
        var path = Path.Combine(Path.GetTempPath(), $"odt-uf2-{Guid.NewGuid():N}.uf2");
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);

        for (var block = 0; block < 2; block++)
        {
            writer.Write(valid ? 0x0A324655u : 0u);
            writer.Write(valid ? 0x9E5D5157u : 0u);
            writer.Write(0u);            // flags
            writer.Write(0x10000000u);   // target address
            writer.Write(256u);          // payload size
            writer.Write((uint)block);   // block number
            writer.Write(2u);            // total blocks
            writer.Write(0xE48BFF56u);   // RP2040 family id
            writer.Write(new byte[512 - 32 - 4]);
            writer.Write(valid ? 0x0F216658u : 0u);
        }

        return path;
    }
}
