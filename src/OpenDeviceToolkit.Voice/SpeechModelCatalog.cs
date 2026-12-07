namespace OpenDeviceToolkit.Voice;

/// <summary>
/// A speech-to-text model ODT can use. Sizes are the downloaded file sizes:
/// the whole point is that a 75 MB model runs on an old CPU, while 1.5 GB
/// models do not.
/// </summary>
public sealed record SpeechModel(string Id, string FileName, long Bytes, string Note, string Url)
{
    public double Megabytes => Math.Round(Bytes / 1024.0 / 1024.0, 0);

    public string Describe() => $"{Id} ({Megabytes:0} MB) - {Note}";
}

/// <summary>
/// Known-good Whisper ggml models, smallest first. ODT never bundles a model:
/// the self-contained binary stays small and the operator chooses the trade-off.
/// </summary>
public static class SpeechModelCatalog
{
    private const string BaseUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/";

    public static IReadOnlyList<SpeechModel> All { get; } = new[]
    {
        new SpeechModel("tiny.en", "ggml-tiny.en.bin", 75L * 1024 * 1024,
            "English only, fastest; the right default for an old CPU", BaseUrl + "ggml-tiny.en.bin"),
        new SpeechModel("tiny", "ggml-tiny.bin", 75L * 1024 * 1024,
            "Multilingual, same speed as tiny.en", BaseUrl + "ggml-tiny.bin"),
        new SpeechModel("base.en", "ggml-base.en.bin", 142L * 1024 * 1024,
            "English, noticeably more accurate, about twice the CPU cost", BaseUrl + "ggml-base.en.bin"),
        new SpeechModel("base", "ggml-base.bin", 142L * 1024 * 1024,
            "Multilingual, about twice the CPU cost of tiny", BaseUrl + "ggml-base.bin")
    };

    public static SpeechModel Default => All[0];

    public static SpeechModel? Find(string id) =>
        All.FirstOrDefault(m => m.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Model directory inside the user's data directory.</summary>
    public static string ModelsDirectory =>
        Path.Combine(Core.PlatformPaths.DataDirectory, "models");
}
