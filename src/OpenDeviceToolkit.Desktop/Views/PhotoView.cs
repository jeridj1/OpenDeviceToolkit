using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using OpenDeviceToolkit.Core.Ai.Web;

namespace OpenDeviceToolkit.Desktop.Views;

/// <summary>
/// Photo analysis: choose photos, ask a question, and drive the free web AI
/// through the ODT browser profile. The result is written to the workspace
/// Reports folder, exactly like <c>odt photo</c>.
/// </summary>
internal sealed class PhotoView : UserControl
{
    private readonly MainWindow _window;
    private readonly List<string> _photos = new();

    private readonly TextBlock _photoSummary;
    private readonly TextBox _question;
    private readonly ComboBox _site;
    private readonly Button _analyze;
    private readonly TextBlock _status = Palette.Label(string.Empty, 12, Palette.Muted);
    private readonly TextBlock _result = Palette.Label("Nothing analysed yet.", 13);
    private readonly TextBlock _elapsed;

    public PhotoView(MainWindow window)
    {
        _window = window;

        var header = new StackPanel { Spacing = 3 };
        header.Children.Add(Palette.Label("Photo analysis", 20, Palette.Text, FontWeight.SemiBold));
        header.Children.Add(Palette.Label("Point a free web AI at a photo of a board — no API key, no paid account.", 13, Palette.Muted));

        _photoSummary = Palette.Label("No photo chosen yet.", 12, Palette.Muted);
        _photoSummary.TextAlignment = TextAlignment.Center;

        var preview = new Border
        {
            Height = 168,
            Background = Palette.SurfaceAlt,
            CornerRadius = new CornerRadius(8),
            Child = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Spacing = 4,
                Children =
                {
                    Palette.Label("Board photo", 13, Palette.Muted, FontWeight.SemiBold),
                    _photoSummary
                }
            }
        };

        var choose = Palette.SecondaryButton("Choose photo…");
        choose.Click += async (_, _) => await ChoosePhotosAsync();

        var clear = Palette.GhostButton("Clear");
        clear.Click += (_, _) =>
        {
            _photos.Clear();
            _status.Text = string.Empty;
            _result.Text = "Nothing analysed yet.";
            _photoSummary.Text = "No photo chosen yet.";
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(choose);
        buttons.Children.Add(clear);

        _question = new TextBox
        {
            Watermark = "What do you want to know? e.g. identify this board and label the pins",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 72
        };

        _site = new ComboBox
        {
            Width = 260,
            ItemsSource = BrowserCatalog.All.Select(target => target.DisplayName).ToList(),
            SelectedIndex = 0
        };

        var siteRow = new StackPanel { Spacing = 4 };
        siteRow.Children.Add(Palette.Label("Free AI site", 11, Palette.Muted, FontWeight.SemiBold));
        siteRow.Children.Add(_site);
        siteRow.Children.Add(Palette.Label("Sign in once in the window ODT opens; later runs reuse it.", 11, Palette.Muted));

        _analyze = Palette.PrimaryButton("Analyze photo");
        _analyze.HorizontalAlignment = HorizontalAlignment.Stretch;
        _analyze.Click += async (_, _) => await AnalyzeAsync();


        var left = Palette.Stack(12);
        left.Children.Add(Palette.Caption("Step 1 · photo", Palette.Primary));
        left.Children.Add(Palette.Label("Board photo", 14, Palette.Text, FontWeight.SemiBold));
        left.Children.Add(preview);
        left.Children.Add(buttons);
        left.Children.Add(new Border { Height = 1, Background = Palette.Border });
        left.Children.Add(Palette.Caption("Step 2 · question", Palette.Primary));
        left.Children.Add(_question);
        left.Children.Add(siteRow);
        left.Children.Add(_analyze);
        left.Children.Add(_status);

        _elapsed = Palette.Label(string.Empty, 11, Palette.Muted);
        _result.TextWrapping = TextWrapping.Wrap;

        var resultHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        resultHeader.Children.Add(Palette.Label("Result", 14, Palette.Text, FontWeight.Bold));
        Grid.SetColumn(_elapsed, 1);
        resultHeader.Children.Add(_elapsed);

        var copy = Palette.SecondaryButton("Copy report");
        copy.Click += async (_, _) =>
        {
            var clipboard = _window.Clipboard;
            if (clipboard is not null && !string.IsNullOrWhiteSpace(_result.Text))
                await clipboard.SetTextAsync(_result.Text);
            _status.Text = "Copied the result to the clipboard.";
        };

        var openFolder = Palette.GhostButton("Open Reports folder");
        openFolder.Click += (_, _) => ReportStore.OpenWithShell(ReportStore.ReportsDirectory);

        var resultButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        resultButtons.Children.Add(copy);
        resultButtons.Children.Add(openFolder);

        var resultBody = new ScrollViewer
        {
            Content = _result,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 12, 0, 12)
        };

        var right = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        Grid.SetRow(resultHeader, 0);
        Grid.SetRow(resultBody, 1);
        Grid.SetRow(resultButtons, 2);
        right.Children.Add(resultHeader);
        right.Children.Add(resultBody);
        right.Children.Add(resultButtons);

        var body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("3*,2*"),
            ColumnSpacing = 20,
            Children =
            {
                new Border { Child = Palette.Card(left), VerticalAlignment = VerticalAlignment.Stretch },
                new Border { Child = Palette.Card(right), VerticalAlignment = VerticalAlignment.Stretch }
            }
        };
        Grid.SetColumn(body.Children[1], 1);

        var layout = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            RowSpacing = 20,
            Margin = new Thickness(28, 24, 28, 24)
        };
        layout.Children.Add(header);
        Grid.SetRow(body, 1);
        layout.Children.Add(body);

        Content = layout;
    }

    private async Task ChoosePhotosAsync()
    {
        var files = await _window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a board photo",
            AllowMultiple = true,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Photos")
                {
                    Patterns = new[] { "*.jpg", "*.jpeg", "*.png", "*.webp", "*.bmp", "*.gif" }
                }
            }
        });

        if (files.Count == 0)
            return;

        _photos.Clear();
        foreach (var file in files.Take(8))
        {
            var path = file.TryGetLocalPath();
            if (!string.IsNullOrWhiteSpace(path))
                _photos.Add(path);
        }

        _photoSummary.Text = _photos.Count == 1
            ? Path.GetFileName(_photos[0])
            : $"{_photos.Count} photos: {string.Join(", ", _photos.Select(Path.GetFileName))}";
    }

    private async Task AnalyzeAsync()
    {
        if (_photos.Count == 0)
        {
            _status.Text = "Choose a photo first.";
            return;
        }

        var target = BrowserCatalog.All[Math.Max(0, _site.SelectedIndex)];
        var question = string.IsNullOrWhiteSpace(_question.Text) ? PhotoPrompt.DefaultQuestion : _question.Text!.Trim();
        var prompt = PhotoPrompt.Build(question, _photos.Select(path => Path.GetFileName(path) ?? path).ToList());

        _analyze.IsEnabled = false;
        _status.Text = "Opening the ODT browser…";
        _result.Text = "Working… this can take up to a minute.";
        _elapsed.Text = string.Empty;

        try
        {
            using var session = await BrowserSession.LaunchOrConnectAsync(
                log: message => Avalonia.Threading.Dispatcher.UIThread.Post(() => _status.Text = message));

            var outcome = await WebAiBridge.AskAsync(
                session,
                new WebAiRequest { Target = target, Prompt = prompt, Images = _photos },
                message => Avalonia.Threading.Dispatcher.UIThread.Post(() => _status.Text = message));

            if (outcome.Ok)
            {
                _result.Text = outcome.Reply;
                _elapsed.Text = $"{outcome.Elapsed.TotalSeconds:0.0} s · {target.DisplayName}";
                var report = ReportStore.SavePhotoReport(target.DisplayName, prompt, _photos, outcome.Reply, outcome.PageUrl, outcome.Elapsed);
                _status.Text = "Saved report: " + report;
            }
            else
            {
                _result.Text = outcome.Error ?? "The site did not answer.";
                _status.Text = outcome.NeedsLogin
                    ? "Sign in once in the browser window, then press Analyze photo again."
                    : "Nothing was sent. The browser is still open; check the window and retry.";
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or FileNotFoundException
                                   or System.Net.WebSockets.WebSocketException or System.Net.Http.HttpRequestException
                                   or OperationCanceledException)
        {
            _result.Text = ex.Message;
            _status.Text = "Could not use the browser. Install Chrome/Chromium, or use the terminal's --manual mode.";
        }
        finally
        {
            _analyze.IsEnabled = true;
        }
    }
}
