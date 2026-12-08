using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpenDeviceToolkit.Desktop.Views;

namespace OpenDeviceToolkit.Desktop;

/// <summary>
/// The one window both platforms get: a section sidebar on the left, the
/// selected screen on the right. Screens are created on first use so start-up
/// stays quick.
/// </summary>
public sealed class MainWindow : Window
{
    private static readonly string[] SectionTitles =
    {
        "Investigate",
        "Photo analysis",
        "Voice & intake",
        "Devices",
        "Reports",
        "Settings"
    };

    private readonly ContentControl _host = new();
    private readonly List<Button> _navButtons = new();
    private readonly Control?[] _screens = new Control?[SectionTitles.Length];
    private int _current = -1;

    public MainWindow()
    {
        Title = "Open Device Toolkit";
        Width = 1280;
        Height = 820;
        MinWidth = 980;
        MinHeight = 640;
        Background = Palette.Background;

        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("240,*") };
        root.Children.Add(BuildSidebar());

        Grid.SetColumn(_host, 1);
        root.Children.Add(_host);
        Content = root;

        ShowSection(0);
    }

    private Control BuildSidebar()
    {
        var layout = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"),
            Background = Palette.Surface
        };

        var brand = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Margin = new Thickness(4, 0, 4, 18)
        };
        brand.Children.Add(new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(6),
            Background = Palette.Primary
        });
        brand.Children.Add(Palette.Label("OpenDeviceToolkit", 13, Palette.Text, FontWeight.Bold));

        var nav = new StackPanel { Spacing = 4 };
        for (var i = 0; i < SectionTitles.Length; i++)
        {
            var index = i;
            var button = new Button
            {
                Content = SectionTitles[i],
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(12, 9),
                CornerRadius = new CornerRadius(8),
                Foreground = Palette.Muted,
                FontSize = 13
            };
            button.Click += (_, _) => ShowSection(index);
            _navButtons.Add(button);
            nav.Children.Add(button);
        }

        var footer = new StackPanel { Spacing = 8, Margin = new Thickness(4, 12, 4, 0) };
        footer.Children.Add(new Border
        {
            Height = 1,
            Background = Palette.Border,
            Margin = new Thickness(0, 0, 0, 4)
        });
        var status = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        status.Children.Add(Palette.Dot(Palette.Ok));
        status.Children.Add(Palette.Label("0.9.0 · " + (OperatingSystem.IsWindows() ? "Windows" : "Linux"), 11, Palette.Muted));
        footer.Children.Add(status);

        var brandBorder = new Border { Child = brand, Padding = new Thickness(20, 20, 16, 0) };
        var navBorder = new Border { Child = nav, Padding = new Thickness(12, 0, 12, 0) };
        var footerBorder = new Border { Child = footer, Padding = new Thickness(16, 0, 16, 18) };

        Grid.SetRow(brandBorder, 0);
        Grid.SetRow(navBorder, 1);
        Grid.SetRow(footerBorder, 3);
        layout.Children.Add(brandBorder);
        layout.Children.Add(navBorder);
        layout.Children.Add(footerBorder);

        return new Border
        {
            Background = Palette.Surface,
            BorderBrush = Palette.Border,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = layout
        };
    }

    /// <summary>Switches to a section by index; also used by preview tooling.</summary>
    public void ShowSection(int index)
    {
        if (index == _current)
            return;

        _current = index;

        for (var i = 0; i < _navButtons.Count; i++)
        {
            var active = i == index;
            var button = _navButtons[i];
            button.Background = active ? Palette.NavActive : Brushes.Transparent;
            button.Foreground = active ? Palette.Primary : Palette.Muted;
            button.FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal;
        }

        _screens[index] ??= index switch
        {
            0 => new InvestigateView(this),
            1 => new PhotoView(this),
            2 => new VoiceView(this),
            3 => new DevicesView(this),
            4 => new ReportsView(this),
            _ => new SettingsView(this)
        };

        _host.Content = _screens[index];
    }
}
