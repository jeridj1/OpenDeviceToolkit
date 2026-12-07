using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace OpenDeviceToolkit.Desktop.Views;

/// <summary>
/// Reports: whatever the GUI and the CLI have written into the workspace,
/// newest first, with one click to open.
/// </summary>
internal sealed class ReportsView : UserControl
{
    private readonly StackPanel _list = new() { Spacing = 0 };
    private readonly TextBlock _status = Palette.Label(string.Empty, 12, Palette.Muted);

    public ReportsView(MainWindow window)
    {
        _ = window;

        var header = new StackPanel { Spacing = 3 };
        header.Children.Add(Palette.Label("Reports", 20, Palette.Text, FontWeight.SemiBold));
        header.Children.Add(Palette.Label(ReportStore.ReportsDirectory, 12, Palette.Muted));

        var refresh = Palette.SecondaryButton("Refresh");
        refresh.Click += (_, _) => Refresh();

        var folder = Palette.PrimaryButton("Open Reports folder");
        folder.Click += (_, _) => ReportStore.OpenWithShell(ReportStore.ReportsDirectory);

        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        toolbar.Children.Add(refresh);
        toolbar.Children.Add(folder);
        toolbar.Children.Add(_status);

        var card = Palette.Card(new ScrollViewer
        {
            Content = _list,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        });

        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 16, Margin = new Thickness(28, 24, 28, 24) };
        layout.Children.Add(header);
        Grid.SetRow(toolbar, 1);
        layout.Children.Add(toolbar);
        Grid.SetRow(card, 2);
        layout.Children.Add(card);

        Content = layout;
        Refresh();
    }

    private void Refresh()
    {
        _list.Children.Clear();
        var files = ReportStore.Recent();

        if (files.Count == 0)
        {
            _list.Children.Add(Palette.Label("No reports yet. Analyse a photo and one appears here.", 13, Palette.Muted));
            _status.Text = "Nothing to show.";
            return;
        }

        foreach (var file in files)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 16 };
            row.Children.Add(Palette.Label(file.Name, 13, Palette.Text));
            var when = Palette.Label(file.LastWriteTime.ToString("yyyy-MM-dd HH:mm"), 11, Palette.Muted);
            Grid.SetColumn(when, 1);
            row.Children.Add(when);

            var open = Palette.GhostButton("Open");
            open.Click += (_, _) => ReportStore.OpenWithShell(file.FullName);
            Grid.SetColumn(open, 2);
            row.Children.Add(open);

            _list.Children.Add(new Border
            {
                Child = row,
                Padding = new Thickness(0, 10),
                BorderBrush = Palette.Border,
                BorderThickness = new Thickness(0, 0, 0, 1)
            });
        }

        _status.Text = $"{files.Count} report(s).";
    }
}
