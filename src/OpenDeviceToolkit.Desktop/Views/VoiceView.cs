using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using OpenDeviceToolkit.Core.Intake;
using OpenDeviceToolkit.Voice;

namespace OpenDeviceToolkit.Desktop.Views;

/// <summary>
/// Voice and objective intake: record eight seconds, transcribe on this machine
/// with the downloaded Whisper model, then show what ODT understood.
/// </summary>
internal sealed class VoiceView : UserControl
{
    private readonly TextBlock _transcript;
    private readonly TextBlock _parsed;
    private readonly TextBlock _status;
    private readonly TextBlock _modelLine;
    private readonly Button _record;

    public VoiceView(MainWindow window)
    {
        _ = window;

        var header = new StackPanel { Spacing = 3 };
        header.Children.Add(Palette.Label("Voice & intake", 20, Palette.Text, FontWeight.SemiBold));
        header.Children.Add(Palette.Label("Talk, and ODT turns it into a goal and a plan — transcribed on this machine.", 13, Palette.Muted));

        _modelLine = Palette.Label(ModelStatus(), 12, Palette.Muted);

        _record = Palette.PrimaryButton("Start recording — 8 seconds");
        _record.HorizontalAlignment = HorizontalAlignment.Stretch;
        _record.Click += async (_, _) => await RecordAsync();

        var chooseWav = Palette.SecondaryButton("Transcribe a WAV file…");
        chooseWav.Click += async (_, _) => await TranscribeFileAsync(window);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(chooseWav);

        _transcript = Palette.Label("Nothing recorded yet.", 14);
        _parsed = Palette.Label("The parsed goal appears here after a transcript.", 13, Palette.Muted);
        _status = Palette.Label(string.Empty, 12, Palette.Muted);

        var recordCard = Palette.Card(Palette.Stack(14));
        var recordStack = (StackPanel)recordCard.Child!;
        recordStack.Children.Add(Palette.Caption("Step 1 · speak", Palette.Primary));
        recordStack.Children.Add(Palette.Label("Say what you want to do", 14, Palette.Text, FontWeight.SemiBold));
        recordStack.Children.Add(Palette.Label(
            "For example: “flash the RP2040 bridge firmware and check the wiring on my ESP32 board”.", 12, Palette.Muted));
        recordStack.Children.Add(_record);
        recordStack.Children.Add(buttons);
        recordStack.Children.Add(_modelLine);
        recordStack.Children.Add(new Border { Height = 1, Background = Palette.Border });
        recordStack.Children.Add(Palette.Caption("Step 2 · transcript", Palette.Primary));
        recordStack.Children.Add(new ScrollViewer
        {
            Content = _transcript,
            Height = 160,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        });

        var parsedCard = Palette.Card(Palette.Stack(12));
        var parsedStack = (StackPanel)parsedCard.Child!;
        parsedStack.Children.Add(Palette.Label("Parsed goal", 14, Palette.Text, FontWeight.SemiBold));
        parsedStack.Children.Add(new ScrollViewer
        {
            Content = _parsed,
            Height = 300,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        });

        var cards = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("3*,2*"),
            ColumnSpacing = 20,
            VerticalAlignment = VerticalAlignment.Top
        };
        cards.Children.Add(recordCard);
        Grid.SetColumn(parsedCard, 1);
        cards.Children.Add(parsedCard);

        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 16, Margin = new Thickness(28, 24, 28, 24) };
        layout.Children.Add(header);
        Grid.SetRow(cards, 1);
        layout.Children.Add(cards);
        Grid.SetRow(_status, 2);
        layout.Children.Add(_status);

        Content = layout;
    }

    private static string ModelStatus()
    {
        var installed = WhisperTranscriber.FindInstalledModel();
        return installed is null
            ? "No speech model installed yet. Run “odt voice --setup” once (about 75 MB), then reopen this screen."
            : "Speech model: " + Path.GetFileName(installed) + " · runs offline" +
              (AudioRecorder.CanRecord ? " · microphone available" : " · no recorder found (arecord/ffmpeg)");
    }

    private async Task RecordAsync()
    {
        var model = WhisperTranscriber.FindInstalledModel();
        if (model is null)
        {
            _status.Text = "No speech model yet. Run: odt voice --setup";
            return;
        }

        if (!AudioRecorder.CanRecord)
        {
            _status.Text = "No recorder found. Install arecord (alsa-utils) or ffmpeg, or transcribe a WAV file instead.";
            return;
        }

        _record.IsEnabled = false;
        _status.Text = "Recording for 8 seconds… say what you want to do.";

        var wav = Path.Combine(Path.GetTempPath(), $"odt-gui-{Guid.NewGuid():N}.wav");
        try
        {
            var recorded = await AudioRecorder.RecordAsync(8, wav);
            if (!recorded.Ok)
            {
                _status.Text = "Recording failed: " + recorded.Message;
                return;
            }

            await TranscribeAsync(model, wav);
        }
        catch (Exception ex)
        {
            _status.Text = "Recording failed: " + ex.Message;
        }
        finally
        {
            _record.IsEnabled = true;
            TryDelete(wav);
        }
    }

    private async Task TranscribeFileAsync(MainWindow window)
    {
        var model = WhisperTranscriber.FindInstalledModel();
        if (model is null)
        {
            _status.Text = "No speech model yet. Run: odt voice --setup";
            return;
        }

        var files = await window.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = "Choose a 16 kHz mono WAV",
            AllowMultiple = false,
            FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("WAV audio") { Patterns = new[] { "*.wav" } } }
        });

        var path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (string.IsNullOrWhiteSpace(path))
            return;

        _status.Text = "Transcribing…";
        await TranscribeAsync(model, path!);
    }

    private async Task TranscribeAsync(string modelPath, string wavPath)
    {
        _status.Text = "Transcribing on this machine…";
        var transcribed = await new WhisperTranscriber(modelPath).TranscribeAsync(wavPath);

        if (transcribed.Status != TranscriptionStatus.Ok)
        {
            _transcript.Text = transcribed.Message;
            _status.Text = "Transcription did not produce text (" + transcribed.Status + ").";
            return;
        }

        _transcript.Text = transcribed.Text;

        var goal = ObjectiveParser.Parse(transcribed.Text);
        _parsed.Text = string.Join(Environment.NewLine, new[]
        {
            $"Kind        {goal.Kind}",
            $"Target      {(string.IsNullOrWhiteSpace(goal.TargetHint) ? "not stated" : goal.TargetHint)}",
            $"Safety      {goal.SafetyClass}",
            $"Confidence  {goal.Confidence:P0}",
            $"Constraints {(goal.Constraints.Count == 0 ? "none stated" : string.Join("; ", goal.Constraints))}",
            $"Missing     {(goal.MissingInformation.Count == 0 ? "nothing obvious" : string.Join("; ", goal.MissingInformation))}"
        });

        _status.Text = "Transcribed locally. Nothing was sent anywhere.";
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
            // A leftover temp file is harmless.
        }
    }
}
