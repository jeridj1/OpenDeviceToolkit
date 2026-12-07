using System.Speech.Recognition;
using System.Speech.Synthesis;
using OpenDeviceToolkit.Core;
using OpenDeviceToolkit.Core.Speech;

namespace OpenDeviceToolkit.App;

/// <summary>
/// Windows speech recognition/synthesis. This type lives in the Windows-only
/// App project because System.Speech has no Linux/macOS implementation; the
/// platform-neutral intent parsing (VoiceIntentDetector, VoiceCommandParser)
/// stays in Core and is used by the odt CLI.
///
/// If the machine has no speech engine (no en-US recognizer, missing audio
/// device, or the Windows Speech feature is not installed) the service reports
/// <see cref="IsAvailable"/> = false and every call becomes a no-op, so voice
/// support can never stop the workbench from starting.
/// </summary>
public sealed class SpeechService : IDisposable
{
    private readonly SpeechRecognitionEngine? _recognizer;
    private readonly SpeechSynthesizer? _synthesizer;
    private readonly AppLogger? _logger;
    private readonly VoiceContext _context = new();
    private bool _isListening;

    public event Action<string>? TextRecognized;
    public event Action<VoiceCommand>? CommandDetected;
    public event Action<ClarificationRequest>? ClarificationNeeded;
    public event Action? ListeningStarted;
    public event Action? ListeningStopped;
    public event Action? SpeakingStarted;
    public event Action? SpeakingCompleted;

    public bool IsEnabled { get; set; } = true;
    public float ConfidenceThreshold { get; set; } = 0.6f;
    public VoiceContext Context => _context;

    /// <summary>False when no speech engine could be initialised on this machine.</summary>
    public bool IsAvailable { get; }

    /// <summary>Why speech is unavailable, for the UI and logs.</summary>
    public string UnavailableReason { get; private set; } = string.Empty;

    public SpeechService(AppLogger? logger = null)
    {
        _logger = logger;
        try
        {
            _recognizer = new SpeechRecognitionEngine(new System.Globalization.CultureInfo("en-US"));
            _recognizer.SetInputToDefaultAudioDevice();
            _recognizer.SpeechRecognized += OnSpeechRecognized;
            _recognizer.RecognizeCompleted += OnRecognizeCompleted;
            LoadCustomGrammar(_recognizer);

            _synthesizer = new SpeechSynthesizer();
            _synthesizer.SpeakStarted += (_, _) => SpeakingStarted?.Invoke();
            _synthesizer.SpeakCompleted += (_, _) => SpeakingCompleted?.Invoke();
            IsAvailable = true;
            _logger?.Info("Speech service initialized");
        }
        catch (Exception ex)
        {
            IsAvailable = false;
            UnavailableReason = ex.Message;
            _recognizer?.Dispose();
            _synthesizer?.Dispose();
            _recognizer = null;
            _synthesizer = null;
            _logger?.Warning("Speech service unavailable; voice features are disabled for this session: " + ex.Message);
        }
    }

    private void LoadCustomGrammar(SpeechRecognitionEngine recognizer)
    {
        try
        {
            recognizer.LoadGrammar(new DictationGrammar());
            var customWords = new Choices("odt", "adb", "fastboot", "qualcomm", "snapdragon", "edl", "bootloader", "recovery", "rp2040", "pico", "stm32", "esp32");
            recognizer.LoadGrammar(new Grammar(new GrammarBuilder(customWords)));
        }
        catch (Exception ex)
        {
            _logger?.Warning($"Failed to load custom grammar: {ex.Message}");
        }
    }

    public void StartListening()
    {
        if (_recognizer is null || _isListening || !IsEnabled)
            return;

        try
        {
            _recognizer.RecognizeAsync(RecognizeMode.Multiple);
            _isListening = true;
            ListeningStarted?.Invoke();
            _logger?.Info("Speech recognition started");
            Speak("Listening. How can I help?");
        }
        catch (Exception ex)
        {
            _logger?.Error("Failed to start listening", ex);
        }
    }

    public void StopListening()
    {
        if (_recognizer is null || !_isListening)
            return;

        try
        {
            _recognizer.RecognizeAsyncStop();
            _isListening = false;
            ListeningStopped?.Invoke();
            _logger?.Info("Speech recognition stopped");
        }
        catch (Exception ex)
        {
            _logger?.Error("Failed to stop listening", ex);
        }
    }

    public void ToggleListening()
    {
        if (_isListening) StopListening(); else StartListening();
    }

    public void Speak(string text)
    {
        if (!IsEnabled || _synthesizer is null || string.IsNullOrWhiteSpace(text))
            return;

        try
        {
            _synthesizer.SpeakAsync(text);
            _logger?.Info($"Speaking: {text}");
        }
        catch (Exception ex)
        {
            _logger?.Error($"Failed to speak: {ex.Message}", ex);
        }
    }

    public void SpeakSync(string text)
    {
        if (!IsEnabled || _synthesizer is null || string.IsNullOrWhiteSpace(text))
            return;

        try
        {
            _synthesizer.Speak(text);
        }
        catch (Exception ex)
        {
            _logger?.Error($"Failed to speak: {ex.Message}", ex);
        }
    }

    public void CancelSpeech()
    {
        try
        {
            _synthesizer?.SpeakAsyncCancelAll();
        }
        catch (Exception ex)
        {
            _logger?.Warning("Could not cancel speech: " + ex.Message);
        }
    }

    public int Rate
    {
        get => _synthesizer?.Rate ?? 0;
        set
        {
            if (_synthesizer is not null)
                _synthesizer.Rate = Math.Clamp(value, -10, 10);
        }
    }

    public int Volume
    {
        get => _synthesizer?.Volume ?? 0;
        set
        {
            if (_synthesizer is not null)
                _synthesizer.Volume = Math.Clamp(value, 0, 100);
        }
    }

    public bool IsListening => _isListening;
    public bool IsSpeaking => _synthesizer?.State == SynthesizerState.Speaking;

    private void OnSpeechRecognized(object? sender, SpeechRecognizedEventArgs e)
    {
        if (e.Result is null || e.Result.Confidence < ConfidenceThreshold)
            return;

        var text = e.Result.Text;
        _logger?.Info($"Recognized: {text} (Confidence: {e.Result.Confidence:P0})");
        var command = VoiceIntentDetector.DetectIntent(text, _context);
        _context.Update(command);
        if (command.Type == VoiceCommandType.Unknown)
        {
            var possibleCommands = GeneratePossibleCommands(text);
            if (possibleCommands.Count > 0)
            {
                var request = ClarificationDialog.GenerateClarification(text, possibleCommands);
                if (!request.IsResolved)
                {
                    ClarificationNeeded?.Invoke(request);
                    Speak(request.Message);
                    return;
                }
                command = request.ResolvedCommand!;
            }
        }

        TextRecognized?.Invoke(text);
        CommandDetected?.Invoke(command);
    }

    private static IReadOnlyList<VoiceCommand> GeneratePossibleCommands(string text)
    {
        var commands = new List<VoiceCommand>();
        var t = text.ToLowerInvariant();
        if (t.Contains("phone") || t.Contains("device"))
        {
            if (t.Contains("scan") || t.Contains("detect")) commands.Add(new VoiceCommand { Type = VoiceCommandType.ScanDevice, Device = ExtractDeviceName(t) });
            if (t.Contains("unlock") || t.Contains("root")) commands.Add(new VoiceCommand { Type = VoiceCommandType.GainAccess, Device = ExtractDeviceName(t) });
            if (t.Contains("reboot")) commands.Add(new VoiceCommand { Type = VoiceCommandType.RebootDevice, Device = ExtractDeviceName(t) });
        }
        if (t.Contains("report")) commands.Add(new VoiceCommand { Type = VoiceCommandType.GenerateReport });
        if (t.Contains("help")) commands.Add(new VoiceCommand { Type = VoiceCommandType.Help });
        if (t.Contains("exit") || t.Contains("quit")) commands.Add(new VoiceCommand { Type = VoiceCommandType.Exit });
        return commands;
    }

    private static string? ExtractDeviceName(string text)
    {
        var keywords = new[] { "phone", "device", "hardware", "board", "chip" };
        foreach (var keyword in keywords)
        {
            var index = text.IndexOf(keyword, StringComparison.Ordinal);
            if (index >= 0 && index + keyword.Length < text.Length)
            {
                var after = text.Substring(index + keyword.Length).Trim();
                if (!string.IsNullOrEmpty(after))
                    return after.Split(' ', '.', ',')[0];
            }
        }
        return null;
    }

    private void OnRecognizeCompleted(object? sender, RecognizeCompletedEventArgs e)
    {
        if (e.Error != null)
            _logger?.Error($"Recognition error: {e.Error.Message}");
    }

    public void Dispose()
    {
        StopListening();
        _recognizer?.Dispose();
        _synthesizer?.Dispose();
        _logger?.Info("Speech service disposed");
    }
}
