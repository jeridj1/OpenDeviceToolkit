using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace OpenDeviceToolkit.Desktop;

/// <summary>
/// The palette from the approved mockup. One place so every screen agrees.
/// </summary>
internal static class Palette
{
    public static readonly IBrush Background = Brush("#f6f7f9");
    public static readonly IBrush Surface = Brush("#ffffff");
    public static readonly IBrush SurfaceAlt = Brush("#eef2f6");
    public static readonly IBrush Border = Brush("#e2e7ee");
    public static readonly IBrush Text = Brush("#0f172a");
    public static readonly IBrush Muted = Brush("#5b6472");
    public static readonly IBrush Primary = Brush("#0f766e");
    public static readonly IBrush OnPrimary = Brush("#ffffff");
    public static readonly IBrush NavActive = Brush("#e8f4f2");
    public static readonly IBrush Ok = Brush("#15803d");
    public static readonly IBrush Warn = Brush("#b45309");

    public static SolidColorBrush Brush(string hex) => new(Color.Parse(hex));

    public static TextBlock Label(string text, double size = 13, IBrush? colour = null, FontWeight? weight = null) =>
        new()
        {
            Text = text,
            FontSize = size,
            Foreground = colour ?? Text,
            FontWeight = weight ?? FontWeight.Normal,
            TextWrapping = TextWrapping.Wrap
        };

    public static TextBlock Caption(string text, IBrush? colour = null) =>
        Label(text.ToUpperInvariant(), 11, colour ?? Muted, FontWeight.SemiBold);

    public static Border Card(Control content, int padding = 20) => new()
    {
        Background = Surface,
        BorderBrush = Border,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(12),
        Padding = new Thickness(padding),
        Child = content
    };

    public static StackPanel Stack(double gap = 12, Orientation orientation = Orientation.Vertical) =>
        new() { Spacing = gap, Orientation = orientation };

    public static Button PrimaryButton(string text) => new()
    {
        Content = text,
        Background = Primary,
        Foreground = OnPrimary,
        BorderThickness = new Thickness(0),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(18, 11),
        FontWeight = FontWeight.SemiBold,
        HorizontalContentAlignment = HorizontalAlignment.Center
    };

    public static Button SecondaryButton(string text) => new()
    {
        Content = text,
        Background = Surface,
        Foreground = Text,
        BorderBrush = Border,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(14, 8)
    };

    public static Button GhostButton(string text) => new()
    {
        Content = text,
        Background = Brushes.Transparent,
        Foreground = Muted,
        BorderThickness = new Thickness(0),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(10, 8)
    };

    public static Border Chip(string text, IBrush? background = null, IBrush? foreground = null) => new()
    {
        Background = background ?? SurfaceAlt,
        CornerRadius = new CornerRadius(999),
        Padding = new Thickness(10, 5),
        Child = Label(text, 11, foreground ?? Text, FontWeight.Medium)
    };

    public static Border Dot(IBrush colour) => new()
    {
        Width = 8,
        Height = 8,
        CornerRadius = new CornerRadius(4),
        Background = colour,
        VerticalAlignment = VerticalAlignment.Center
    };
}
