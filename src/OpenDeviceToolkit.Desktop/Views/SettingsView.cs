using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpenDeviceToolkit.Core;
using OpenDeviceToolkit.Core.Ai.Web;

namespace OpenDeviceToolkit.Desktop.Views;

/// <summary>
/// Settings: where things live, how to sign in to a free web AI once, and the
/// same read-only environment checks the CLI runs.
/// </summary>
internal sealed class SettingsView : UserControl
{
    private readonly ComboBox _site = new()
    {
        Width = 240,
        ItemsSource = BrowserCatalog.All.Select(target => target.DisplayName).ToList(),
        SelectedIndex = 0
    };

    private readonly TextBlock _browserStatus = Palette.Label(string.Empty, 12, Palette.Muted);
    private readonly TextBlock _environment = Palette.Label("Not run yet.", 12);
    private readonly Button _check;

    public SettingsView(MainWindow window)
    {
        _ = window;

        var header = new StackPanel { Spacing = 3 };
        header.Children.Add(Palette.Label("Settings", 20, Palette.Text, FontWeight.SemiBold));
        header.Children.Add(Palette.Label("Paths, the free-AI sign-in and read-only checks.", 13, Palette.Muted));

        var paths = Palette.Card(Palette.Stack(8));
        var pathsStack = (StackPanel)paths.Child!;
        pathsStack.Children.Add(Palette.Label("Where things live", 14, Palette.Text, FontWeight.SemiBold));
        pathsStack.Children.Add(Line("Workspace", ReportStore.Current.Root));
        pathsStack.Children.Add(Line("Reports", ReportStore.ReportsDirectory));
        pathsStack.Children.Add(Line("Browser profile", BrowserSession.DefaultProfileDirectory));
        pathsStack.Children.Add(Line("Speech model", WhisperModelLine()));

        var openWorkspace = Palette.SecondaryButton("Open workspace folder");
        openWorkspace.Click += (_, _) => ReportStore.OpenWithShell(ReportStore.Current.Root);
        pathsStack.Children.Add(openWorkspace);

        var signIn = Palette.PrimaryButton("Open the browser to sign in");
        signIn.Click += async (_, _) => await OpenBrowserAsync();
        var siteRow = new StackPanel { Spacing = 6 };
        siteRow.Children.Add(Palette.Label("Free AI site", 11, Palette.Muted, FontWeight.SemiBold));
        siteRow.Children.Add(_site);

        var browserCard = Palette.Card(Palette.Stack(12));
        var browserStack = (StackPanel)browserCard.Child!;
        browserStack.Children.Add(Palette.Label("Free web AI", 14, Palette.Text, FontWeight.SemiBold));
        browserStack.Children.Add(Palette.Label(
            "ODT drives its own Chrome/Chromium profile. Sign in once in that window; every later photo request reuses it. No API key is involved.",
            12, Palette.Muted));
        browserStack.Children.Add(siteRow);
        browserStack.Children.Add(signIn);
        browserStack.Children.Add(_browserStatus);

        var topCards = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 20 };
        topCards.Children.Add(paths);
        Grid.SetColumn(browserCard, 1);
        topCards.Children.Add(browserCard);

        _check = Palette.SecondaryButton("Run environment check");
        _check.Click += async (_, _) => await CheckEnvironmentAsync();

        var environmentCard = Palette.Card(Palette.Stack(12));
        var environmentStack = (StackPanel)environmentCard.Child!;
        environmentStack.Children.Add(Palette.Label("Environment", 14, Palette.Text, FontWeight.SemiBold));
        environmentStack.Children.Add(_check);
        environmentStack.Children.Add(new ScrollViewer
        {
            Content = _environment,
            Height = 230,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        });

        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"), RowSpacing = 20, Margin = new Thickness(28, 24, 28, 24) };
        layout.Children.Add(header);
        Grid.SetRow(topCards, 1);
        layout.Children.Add(topCards);
        Grid.SetRow(environmentCard, 2);
        layout.Children.Add(environmentCard);

        Content = layout;
    }

    private static Control Line(string label, string value)
    {
        var stack = new StackPanel { Spacing = 2 };
        stack.Children.Add(Palette.Label(label, 11, Palette.Muted, FontWeight.SemiBold));
        stack.Children.Add(Palette.Label(value, 12));
        return stack;
    }

    private static string WhisperModelLine()
    {
        var installed = OpenDeviceToolkit.Voice.WhisperTranscriber.FindInstalledModel();
        return installed ?? "not installed yet — run: odt voice --setup";
    }

    private async Task OpenBrowserAsync()
    {
        var target = BrowserCatalog.All[Math.Max(0, _site.SelectedIndex)];
        _browserStatus.Text = "Opening " + target.DisplayName + " in the ODT browser…";

        try
        {
            using var session = await BrowserSession.LaunchOrConnectAsync(
                log: message => Avalonia.Threading.Dispatcher.UIThread.Post(() => _browserStatus.Text = message));
            var tab = await session.GetPageAsync();
            await using var cdp = await CdpClient.ConnectAsync(new Uri(tab.WebSocketUrl), TimeSpan.FromSeconds(20));
            await cdp.SendAsync("Page.navigate", new { url = target.Url });

            _browserStatus.Text = "Sign in once in that window. Close it when you are done; ODT remembers the sign-in.";
        }
        catch (Exception ex)
        {
            _browserStatus.Text = "Could not open the browser: " + ex.Message +
                                  "  Install Chrome or Chromium, then try again.";
        }
    }

    private async Task CheckEnvironmentAsync()
    {
        _check.IsEnabled = false;
        _environment.Text = "Checking…";

        try
        {
            var runner = new CommandRunner();
            var workspace = ReportStore.Current;
            workspace.EnsureDirectories();
            var checks = await new EnvironmentDiagnostics(workspace, runner).RunAsync();

            _environment.Text = string.Join(Environment.NewLine,
                checks.Select(check => $"{check.Status,-7} {check.Name,-26} {check.Value}"));
        }
        catch (Exception ex)
        {
            _environment.Text = ex.Message;
        }
        finally
        {
            _check.IsEnabled = true;
        }
    }
}
