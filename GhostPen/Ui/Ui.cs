using System.Globalization;
using System;
using Avalonia.Controls.Shapes;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Immutable;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia;

namespace GhostPen;

/// <summary>
/// Colours, fonts and icons of the settings window. The colours follow Advanced → COLOR THEME (Figma: variable
/// collection "Settings UI / Mono", modes Dark and Light); <see cref="SetTheme"/> swaps them and the window
/// rebuilds its page, so read them when building, never keep them in a static field.
/// </summary>
static class Ui
{
    public static IBrush Bg { get; private set; } = null!;
    public static IBrush Ink { get; private set; } = null!;
    public static IBrush Line { get; private set; } = null!;
    public static IBrush Muted { get; private set; } = null!;
    public static IBrush Faint { get; private set; } = null!;
    /// <summary>Under the ☰ menu and the pen style list (Figma: mono/shadow).</summary>
    public static BoxShadows MenuShadow { get; private set; }
    public static readonly IBrush Error = B("#E8544A");
    public static bool IsLight { get; private set; }

    static Ui() => SetTheme(false);

    public static void SetTheme(bool light)
    {
        IsLight = light;
        Bg = B(light ? "#F4F4F4" : "#141414");
        Ink = B(light ? "#141414" : "#F4F4F4");
        Line = B(light ? "#CCCCCC" : "#333333");
        Muted = B(light ? "#858585" : "#7A7A7A");
        Faint = B(light ? "#D9D9D9" : "#262626");
        MenuShadow = BoxShadows.Parse(light ? "0 12 32 0 #29000000" : "0 12 32 0 #99000000");
    }
    public static readonly FontFamily Sans = new("SUIT, Segoe UI, Apple SD Gothic Neo, Helvetica Neue");
    public static readonly FontFamily Mono = new("JetBrains Mono, Consolas, Menlo");

    static IBrush B(string hex) => new ImmutableSolidColorBrush(Color.Parse(hex));

    /// <summary>One line of text with Figma's letter spacing (+4 %) and its "auto" line height.</summary>
    public static TextBlock Text(string s, double size, IBrush fg, FontWeight weight, FontFamily? family = null)
    {
        family ??= Sans;
        bool mono = ReferenceEquals(family, Mono);
        // Line box heights Figma gives these fonts with line height "auto".
        double lh = mono ? (size <= 11 ? 15 : Math.Round(size * 1.32)) : Math.Round(size * 1.25);
        return new TextBlock
        {
            Text = s, FontFamily = family, FontSize = size, FontWeight = weight, Foreground = fg,
            LetterSpacing = size * 0.04, LineHeight = lh, VerticalAlignment = VerticalAlignment.Center,
        };
    }

    /// <summary>
    /// A text box in the Mono value font without the Fluent theme's own backgrounds and borders on hover and focus
    /// (the slider number box, the colour picker's HEX and % fields): the caller draws the outline.
    /// </summary>
    public static TextBox BareTextBox(double size, TextAlignment align)
    {
        var box = new TextBox
        {
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), MinHeight = 0, MinWidth = 0,
            Foreground = Ink, CaretBrush = Ink, SelectionBrush = Muted, SelectionForegroundBrush = Bg,
            FontFamily = Mono, FontSize = size, FontWeight = FontWeight.Medium, LetterSpacing = size * 0.04,
            TextAlignment = align, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(0),
        };
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused",
                                     "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused" })
            box.Resources[key] = Brushes.Transparent;
        box.Resources["TextControlForeground"] = Ink;
        box.Resources["TextControlForegroundPointerOver"] = Ink;
        box.Resources["TextControlForegroundFocused"] = Ink;
        box.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
        return box;
    }

    // Text styles from the Figma file.
    public static TextBlock Label(string s) => Text(s, 12, Ink, FontWeight.Medium);            // Mono/Label
    public static TextBlock Value(string s) => Text(s, 13, Ink, FontWeight.Medium, Mono);      // Mono/Value
    public static TextBlock Caption(string s) => Text(s, 11, Muted, FontWeight.Medium, Mono);  // Mono/Caption
    public static TextBlock Button(string s, IBrush fg) => Text(s, 13, fg, FontWeight.SemiBold); // Mono/Button

    // 16 x 16 line icons, same drawings as the Figma components "Mono / Icon / ...".
    const string Circle = "M2.5,8 A5.5,5.5 0 1 0 13.5,8 A5.5,5.5 0 1 0 2.5,8 Z";
    public static readonly (string Stroke, string? Fill) Opacity = (Circle, "M8,2.5 A5.5,5.5 0 0 1 8,13.5 Z");
    public static readonly (string, string?) PenSize = ("M3,6 V3 H6 M10,3 H13 V6 M13,10 V13 H10 M6,13 H3 V10 M6.2,9.8 L9.8,6.2", null);
    public static readonly (string, string?) ViewAngle = ("M3,13 H13 M3,13 L9.5,5.5 M7.5,13 A4.5,4.5 0 0 0 5.95,9.6", null);
    public static readonly (string, string?) Smoothness = ("M2,10 C4,10 4,5 6,5 S8,11 10,11 S12,6 14,6", null);
    public static readonly (string, string?) HoldTime = (Circle + " M8,5.2 V8.2 L10,9.5", null);
    public static readonly (string, string?) Prediction = ("M3,2.5 L9.5,5.3 L6.7,6.4 L5.6,9.2 Z M9.5,10 L11.5,12 L9.5,14 M12.3,10 L14.3,12 L12.3,14", null);
    public static readonly (string, string?) Display = ("M1.5,8 C1.5,8 3.9,3.5 8,3.5 C12.1,3.5 14.5,8 14.5,8 C14.5,8 12.1,12.5 8,12.5 C3.9,12.5 1.5,8 1.5,8 Z M6,8 A2,2 0 1 0 10,8 A2,2 0 1 0 6,8 Z", null);
    public static readonly (string, string?) Preview = ("M10.5,2.5 L13.5,5.5 L6,13 L2.5,13.5 L3,10 Z M9,4 L12,7", null);
    public static readonly (string, string?) Menu = ("M3,4.5 H13 M3,8 H13 M3,11.5 H13", null);
    public static readonly (string, string?) Chevron = ("M6.5,4.5 L10,8 L6.5,11.5", null);
    public static readonly (string, string?) ChevronDown = ("M4.5,6.5 L8,10 L11.5,6.5", null);
    public static readonly (string, string?) ChevronUp = ("M4.5,10 L8,6.5 L11.5,10", null);
    public static readonly (string, string?) Back = ("M13,8 H3.5 M7,4.5 L3.5,8 L7,11.5", null);
    public static readonly (string, string?) External = ("M4,12 L12,4 M6,4 H12 V10", null); // drawn at 12 px

    public static Control Icon((string Stroke, string? Fill) icon, IBrush brush, double size = 16, double stroke = 1.5)
    {
        var g = new Panel { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        var scale = new ScaleTransform(size / 16, size / 16);
        g.Children.Add(new Path
        {
            Data = Geometry.Parse(icon.Stroke), Stroke = brush, StrokeThickness = stroke, RenderTransform = scale,
            RenderTransformOrigin = RelativePoint.TopLeft, StrokeLineCap = PenLineCap.Square, StrokeJoin = PenLineJoin.Miter,
        });
        if (icon.Fill != null) g.Children.Add(new Path { Data = Geometry.Parse(icon.Fill), Fill = brush, RenderTransform = scale, RenderTransformOrigin = RelativePoint.TopLeft });
        return g;
    }

    /// <summary>Wraps <paramref name="child"/> with a hairline on top and/or bottom (Figma: strokes on one side only).
    /// The line sits inside the padding (Figma "inside" stroke), so it does not add to the height.</summary>
    public static Border Hairline(Control child, bool top = false, bool bottom = false, Thickness padding = default) => new()
    {
        BorderBrush = Line, BorderThickness = new Thickness(0, top ? 1 : 0, 0, bottom ? 1 : 0), Child = child,
        Padding = new Thickness(padding.Left, Math.Max(0, padding.Top - (top ? 1 : 0)), padding.Right, Math.Max(0, padding.Bottom - (bottom ? 1 : 0))),
    };

    public static readonly Cursor Hand = new(StandardCursorType.Hand), IBeam = new(StandardCursorType.Ibeam), Help = new(StandardCursorType.Help),
        Arrow = new(StandardCursorType.Arrow);

    /// <summary>Wrapped body text (Figma: SUIT Medium 12, no letter spacing).</summary>
    public static TextBlock Para(string s, IBrush fg, double lineHeight = 19) => new()
    {
        Text = s, FontFamily = Sans, FontSize = 12, FontWeight = FontWeight.Medium, Foreground = fg,
        LineHeight = lineHeight, TextWrapping = TextWrapping.Wrap,
    };
}
