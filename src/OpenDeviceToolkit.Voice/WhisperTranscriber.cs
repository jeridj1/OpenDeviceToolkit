using System.Diagnostics;
using System.Text;
using OpenDeviceToolkit.Core.Audio;

namespace OpenDeviceToolkit.Voice;

public enum TranscriptionStatus
{
    Ok,
    ModelMissing,
    BadAudio,
    NoSpeech,
    EngineFailed
}

public sealed class TranscriptionResult
{
    public TranscriptionStatus Status { get; init; }
    public string Text { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public WavInfo? Audio { get; init; }
}

/// <summary>
/// Offline speech-to-text through Whisper (whisper.cpp) via Whisper.net.
/// The model file is supplied by the operator, so this works with no account,
/// no key and no network once the model is on disk.
/// </summary>
public sealed class WhisperTranscriber
{
    private readonly string _modelPath;
    private readonly string _language;
    private readonly int _threads;

    public WhisperTranscriber(string modelPath, string language = "en", int? threads = null)
    {
        _modelPath = modelPath;
        _language = string.IsNullOrWhiteSpace(language) ? "en" : language;
        _threads = threads ?? Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2));
    }

    public static string DefaultModelPath(SpeechModel? model = null) =>
        Path.Combine(SpeechModelCatalog.ModelsDirectory, (model ?? SpeechModelCatalog.Default).FileName);

    /// <summary>Finds the first model already present on disk, if any.</summary>
    public static string? FindInstalledModel()
    {
        foreach (var model in SpeechModelCatalog.All)
        {
            var path = DefaultModelPath(model);
            if (File.Exists(path)) return path;
        }
        return null;
    }

    public bool IsReady => File.Exists(_modelPath);

    public async Task<TranscriptionResult> TranscribeAsync(string wavPath, CancellationToken ct = default)
    {
        var audio = WavInfo.Read(wavPath);
        if (!audio.IsRiffWave)
            return new TranscriptionResult { Status = TranscriptionStatus.BadAudio, Message = audio.Problem(), Audio = audio };

        if (!audio.IsSpeechReady)
            return new TranscriptionResult { Status = TranscriptionStatus.BadAudio, Message = audio.Problem(), Audio = audio };

        if (!File.Exists(_modelPath))
            return new TranscriptionResult
            {
                Status = TranscriptionStatus.ModelMissing,
                Audio = audio,
                Message =
                    $"No speech model at {_modelPath}. Run 'odt voice --setup' (downloads " +
                    $"{SpeechModelCatalog.Default.Megabytes:0} MB once) or pass --model with an existing ggml-*.bin."
            };

        try
        {
            using var factory = global::Whisper.net.WhisperFactory.FromPath(_modelPath);
            using var processor = factory.CreateBuilder()
                .WithLanguage(_language)
                .WithThreads(_threads)
                .Build();

            var builder = new StringBuilder();
            await using var stream = File.OpenRead(wavPath);
            await foreach (var segment in processor.ProcessAsync(stream, ct).ConfigureAwait(false))
            {
                var text = segment.Text.Trim();
                if (text.Length > 0) builder.Append(text).Append(' ');
            }

            var transcript = builder.ToString().Trim();
            return transcript.Length == 0
                ? new TranscriptionResult
                {
                    Status = TranscriptionStatus.NoSpeech,
                    Audio = audio,
                    Message = "The audio contained no recognisable speech. Check the microphone level and try again."
                }
                : new TranscriptionResult { Status = TranscriptionStatus.Ok, Text = transcript, Audio = audio };
        }
        catch (Exception ex)
        {
            return new TranscriptionResult
            {
                Status = TranscriptionStatus.EngineFailed,
                Audio = audio,
                Message = "Speech engine failed: " + ex.Message
            };
        }
    }

    /// <summary>
    /// Downloads a model once, into the user data directory, and reports
    /// progress so a slow connection on old hardware is visible.
    /// </summary>
    public static async Task<string> DownloadModelAsync(
        SpeechModel model,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(SpeechModelCatalog.ModelsDirectory);
        var target = Path.Combine(SpeechModelCatalog.ModelsDirectory, model.FileName);
        if (File.Exists(target) && new FileInfo(target).Length > 1024 * 1024)
            return target;

        var temp = target + ".part";
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        using var response = await http.GetAsync(model.Url, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"Download failed with HTTP {(int)response.StatusCode}. " +
                $"Fetch {model.Url} manually and place it at {target}.");

        var total = response.Content.Headers.ContentLength ?? model.Bytes;
        await using (var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var destination = File.Create(temp))
        {
            var buffer = new byte[81920];
            long copied = 0;
            int read;
            var lastReport = 0;
            while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                copied += read;
                var percent = total > 0 ? (int)(copied * 100 / total) : 0;
                if (progress is not null && percent >= lastReport + 10)
                {
                    lastReport = percent;
                    progress.Report($"{percent}% of {model.Megabytes:0} MB");
                }
            }
        }

        File.Move(temp, target, overwrite: true);
        return target;
    }
}

/// <summary>
/// Records a short clip with whatever the OS already provides. ODT shells out
/// instead of bundling capture libraries, so the binary stays small and the
/// operator can see exactly which command was run.
/// </summary>
public static class AudioRecorder
{
    public sealed record RecordResult(bool Ok, string Path, string Message);

    public static bool CanRecord => FindRecorder() is not null;

    private static string? FindRecorder()
    {
        if (OperatingSystem.IsLinux() && Exists("arecord")) return "arecord";
        if (Exists("ffmpeg")) return "ffmpeg";
        return null;
    }

    private static bool Exists(string command)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        return path.Split(Path.PathSeparator)
            .Where(p => p.Length > 0)
            .Any(p => File.Exists(Path.Combine(p, command)) || File.Exists(Path.Combine(p, command + ".exe")));
    }

    public static async Task<RecordResult> RecordAsync(int seconds, string outputPath, string? device = null, CancellationToken ct = default)
    {
        var recorder = FindRecorder();
        if (recorder is null)
        {
            return new RecordResult(false, outputPath,
                "No recorder found. Install 'arecord' (alsa-utils) on Linux, or ffmpeg on either platform, or pass --file with an existing recording.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);

        var (fileName, arguments) = recorder == "arecord"
            ? ("arecord", $"-q -f S16_LE -r 16000 -c 1 -d {seconds} \"{outputPath}\"")
            : ("ffmpeg", $"-hide_banner -loglevel error -y -f dshow -i audio=\"{device ?? "default"}\" -ar 16000 -ac 1 -t {seconds} \"{outputPath}\"");

        var startInfo = new ProcessStartInfo(fileName, arguments)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false
        };

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
                return new RecordResult(false, outputPath, $"Could not start {fileName}.");

            var errorTask = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            var error = await errorTask.ConfigureAwait(false);

            if (process.ExitCode != 0 || !File.Exists(outputPath) || new FileInfo(outputPath).Length < 1024)
            {
                return new RecordResult(false, outputPath,
                    $"{fileName} exited with {process.ExitCode}. {error.Trim()} " +
                    "On Windows, pass --device with your microphone name (ffmpeg -list_devices true -f dshow -i dummy).");
            }

            return new RecordResult(true, outputPath, $"Recorded {seconds}s to {outputPath}");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            return new RecordResult(false, outputPath, $"Could not record: {ex.Message}");
        }
    }
}
