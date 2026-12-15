using System;
using System.Globalization;
using System.Linq;
using Avalonia.Controls.Shapes;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Immutable;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia;

namespace GhostPen;

/// <summary>
/// Pen colours (Figma: Mono / Pen colors and Mono / Color picker): two circles at the preview's top right, FILL above
/// STROKE. A circle opens the colour picker to its right, in the menu layer like the ☰ menu, so a click outside it
/// or Esc closes it. Every change is applied at once, as with the sliders.
/// </summary>
sealed partial class SettingsWindow
{
    const double PickerW = 320, PickerPad = 16, PickerGap = 14, Swatch = 24;
    static readonly string[] Presets = { "#FFFFFF", "#141414", "#E8544A", "#F8C33A", "#4CD964", "#3CA0FF", "#A67CFF" };

    Control? _penColors;
    Border? _fillCircle, _strokeCircle;
    bool? _colorOpen; // null: closed; false: FILL is open; true: STROKE is open

    Control PenColors()
    {
        _fillCircle = ColorCircle(false);
        _strokeCircle = ColorCircle(true);
        var stack = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 10, 10, 0) };
        stack.Children.Add(_fillCircle); stack.Children.Add(_strokeCircle);
        PaintColorCircles();
        return _penColors = stack;
    }

    Border ColorCircle(bool stroke)
    {
        var b = new Border { Width = 26, Height = 26, Background = Brushes.Transparent, Cursor = Ui.Hand };
        Clickable(b, () => OpenPenColor(stroke));
        ToolTip.SetTip(b, stroke ? "Outline colour" : "Body colour");
        return b;
    }

    static (string Hex, double Opacity, string DefaultHex, double DefaultOpacity) PenColor(bool stroke)
    {
        var s = Settings.Current;
        return stroke ? (s.PenStroke, s.PenStrokeOpacity, Settings.DefaultPenStroke, Settings.DefaultPenStrokeOpacity)
                      : (s.PenFill, s.PenFillOpacity, Settings.DefaultPenFill, Settings.DefaultPenFillOpacity);
    }

    static IBrush Brush(string hex, double opacity)
    {
        var c = ColorArea.ParseHex(hex) ?? Colors.Gray;
        return new ImmutableSolidColorBrush(Color.FromArgb((byte)Math.Round(255 * Math.Clamp(opacity, 0, 1)), c.R, c.G, c.B));
    }

    /// <summary>FILL: a dot of the body colour. STROKE: a ring of the outline colour. A ring around the one whose picker is open.</summary>
    void PaintColorCircles()
    {
        foreach (var stroke in new[] { false, true })
        {
            var b = stroke ? _strokeCircle : _fillCircle;
            if (b == null) continue;
            var (hex, opacity, _, _) = PenColor(stroke);
            var brush = Brush(hex, opacity);
            var p = new Panel();
            if (_colorOpen == stroke) p.Children.Add(new Ellipse { Width = 26, Height = 26, Stroke = Ui.Ink, StrokeThickness = 1 });
            p.Children.Add(new Ellipse { Width = 20, Height = 20, Stroke = Ui.Line, StrokeThickness = 1 });
            if (!stroke) p.Children.Add(new Ellipse { Width = 18, Height = 18, Fill = brush });
            else
            {
                p.Children.Add(new Ellipse { Width = 18, Height = 18, Stroke = brush, StrokeThickness = 4 });
                p.Children.Add(new Ellipse { Width = 10, Height = 10, Stroke = Ui.Line, StrokeThickness = 1 });
            }
            b.Child = p;
        }
    }

    void OpenPenColor(bool stroke)
    {
        var circle = stroke ? _strokeCircle : _fillCircle;
        if (circle == null || _penColors == null) return;
        var top = circle.TranslatePoint(default, _root) ?? default;
        var right = _penColors.TranslatePoint(new Point(_penColors.Bounds.Width, 0), _root) ?? default;
        var picker = ColorPicker(stroke);
        picker.Margin = new Thickness(right.X + 8, top.Y, 0, 0);
        _overlay.Children.Clear();
        _overlay.Children.Add(picker);
        _overlay.IsVisible = true;
        _colorOpen = stroke;
        PaintColorCircles();
    }

    /// <summary>The picker: header with DEFAULT, saturation / brightness field, hue bar, opacity bar, HEX and %, presets.</summary>
    Border ColorPicker(bool stroke)
    {
        var s = Settings.Current;
        var (hex, opacity, defHex, defOpacity) = PenColor(stroke);
        var c = new PickedColor { A = Math.Clamp(opacity, 0, 1) };
        c.SetRgb(ColorArea.ParseHex(hex) ?? ColorArea.ParseHex(defHex)!.Value);

        double w = PickerW - 2 * PickerPad;
        var field = new ColorArea(ColorArea.Kind.Field, c) { Width = w, Height = 180 };
        double barMargin = -(ColorArea.Knob - ColorArea.BarHeight) / 2; // the bars take 12 px in the layout, the knob sticks out
        var hue = new ColorArea(ColorArea.Kind.Hue, c) { Width = w, Height = ColorArea.Knob, Margin = new Thickness(0, barMargin, 0, barMargin) };
        var alpha = new ColorArea(ColorArea.Kind.Opacity, c) { Width = w, Height = ColorArea.Knob, Margin = new Thickness(0, barMargin, 0, barMargin) };

        // HEX field with a chip of the colour, and the opacity in %.
        var chip = new Border { Width = 12, Height = 12, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        var hexBox = Ui.BareTextBox(11, TextAlignment.Left);
        hexBox.MaxLength = 7;
        var hexDock = new DockPanel();
        DockPanel.SetDock(chip, Dock.Left);
        hexDock.Children.Add(chip); hexDock.Children.Add(hexBox);
        var hexField = Field(hexDock);
        var pctBox = Ui.BareTextBox(11, TextAlignment.Right);
        pctBox.MaxLength = 4;
        var pctField = Field(pctBox);
        pctField.Width = 64;

        var swatches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = (w - 8 * Swatch) / 7 };
        bool syncing = false;

        void Apply(bool fromHex = false, bool fromPct = false)
        {
            string now = c.Hex;
            double a = Math.Round(c.A, 2);
            if (stroke) { s.PenStroke = now; s.PenStrokeOpacity = a; } else { s.PenFill = now; s.PenFillOpacity = a; }
            field.InvalidateVisual(); hue.InvalidateVisual(); alpha.InvalidateVisual();
            syncing = true;
            if (!fromHex) hexBox.Text = now;
            if (!fromPct) pctBox.Text = $"{a * 100:F0}%";
            syncing = false;
            chip.Background = new ImmutableSolidColorBrush(c.Rgb);
            PaintSwatches();
            PaintColorCircles();
            Settings.NotifyChanged();
        }

        void PaintSwatches()
        {
            swatches.Children.Clear();
            foreach (var h in new[] { defHex }.Concat(Presets))
            {
                string swatch = h;
                bool on = string.Equals(swatch, c.Hex, StringComparison.OrdinalIgnoreCase);
                var p = new Panel { Width = Swatch, Height = Swatch };
                var fill = new ImmutableSolidColorBrush(ColorArea.ParseHex(swatch)!.Value);
                // Figma: the chosen one has a 1.5 px ink ring outside it, the others a 1 px line inside.
                if (on) p.Children.Add(new Ellipse { Width = Swatch + 3, Height = Swatch + 3, Margin = new Thickness(-1.5), Stroke = Ui.Ink, StrokeThickness = 1.5 });
                p.Children.Add(new Ellipse { Fill = fill, Stroke = on ? null : Ui.Line, StrokeThickness = 1 });
                var b = new Border { Child = p, Background = Brushes.Transparent, Cursor = Ui.Hand };
                ToolTip.SetTip(b, swatch == defHex ? $"Default {swatch}" : swatch);
                Clickable(b, () => { c.SetRgb(ColorArea.ParseHex(swatch)!.Value); Apply(); });
                swatches.Children.Add(b);
            }
        }

        field.Changed += () => Apply();
        hue.Changed += () => Apply();
        alpha.Changed += () => Apply();

        // Typing applies a full colour or number at once; Enter or leaving the field tidies the text (or puts back the last good value).
        hexBox.TextChanged += (_, _) =>
        {
            if (syncing) return;
            var t = (hexBox.Text ?? "").Trim().TrimStart('#');
            if (t.Length == 6 && ColorArea.ParseHex(t) is Color typed) { c.SetRgb(typed); Apply(fromHex: true); }
        };
        void CommitHex()
        {
            if (ColorArea.ParseHex(hexBox.Text) is Color typed) { c.SetRgb(typed); Apply(); }
            else { Flash(hexField); syncing = true; hexBox.Text = c.Hex; syncing = false; }
        }
        double? Pct() => double.TryParse((pctBox.Text ?? "").Replace("%", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;
        pctBox.TextChanged += (_, _) =>
        {
            if (syncing) return;
            if (Pct() is double v && v >= 0 && v <= 100) { c.A = v / 100; Apply(fromPct: true); }
        };
        void CommitPct()
        {
            if (Pct() is double v) { if (v < 0 || v > 100) Flash(pctField); c.A = Math.Clamp(v, 0, 100) / 100; }
            else Flash(pctField);
            Apply();
        }
        hexBox.AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.Enter) { CommitHex(); e.Handled = true; } }, RoutingStrategies.Tunnel);
        pctBox.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter) { CommitPct(); e.Handled = true; }
            else if (e.Key is Key.Up or Key.Down)
            {
                double step = (e.Key == Key.Up ? 1 : -1) * (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1);
                c.A = Math.Clamp(Math.Round(c.A * 100) + step, 0, 100) / 100;
                Apply(); pctBox.CaretIndex = pctBox.Text?.Length ?? 0;
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        hexBox.LostFocus += (_, _) => CommitHex();
        pctBox.LostFocus += (_, _) => CommitPct();

        // Header: FILL or STROKE, and DEFAULT, which puts back the default colour and opacity.
        var head = new DockPanel();
        var reset = Ui.Caption("DEFAULT");
        var resetHit = new Border { Child = reset, Background = Brushes.Transparent, Cursor = Ui.Hand };
        resetHit.PointerEntered += (_, _) => reset.Foreground = Ui.Ink;
        resetHit.PointerExited += (_, _) => reset.Foreground = Ui.Muted;
        Clickable(resetHit, () => { c.SetRgb(ColorArea.ParseHex(defHex)!.Value); c.A = defOpacity; Apply(); });
        ToolTip.SetTip(resetHit, $"{defHex}, {defOpacity * 100:F0}%");
        DockPanel.SetDock(resetHit, Dock.Right);
        head.Children.Add(resetHit);
        head.Children.Add(Ui.Label(stroke ? "STROKE" : "FILL"));

        var hexRow = new DockPanel();
        var hexLabel = Ui.Caption("HEX"); hexLabel.Margin = new Thickness(0, 0, 10, 0);
        pctField.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(hexLabel, Dock.Left); DockPanel.SetDock(pctField, Dock.Right);
        hexRow.Children.Add(hexLabel); hexRow.Children.Add(pctField); hexRow.Children.Add(hexField);

        var col = new StackPanel { Spacing = PickerGap };
        col.Children.Add(head); col.Children.Add(field); col.Children.Add(hue); col.Children.Add(alpha);
        col.Children.Add(hexRow); col.Children.Add(swatches);
        Apply();
        return new Border
        {
            Width = PickerW, Background = Ui.Bg, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), Padding = new Thickness(PickerPad),
            BoxShadow = Ui.MenuShadow, Child = col, Focusable = true,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        };
    }

    /// <summary>An outlined input, 32 tall (Figma: the picker's HEX and % fields).</summary>
    static Border Field(Control content) => new()
    {
        Height = 32, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), Padding = new Thickness(10, 0, 10, 0),
        Background = Brushes.Transparent, Cursor = Ui.IBeam, Child = content,
    };

    /// <summary>A red outline for a moment: the text was not a colour or the number was out of range.</summary>
    static void Flash(Border field)
    {
        field.BorderBrush = Ui.Error;
        DispatcherTimer.RunOnce(() => field.BorderBrush = Ui.Line, TimeSpan.FromMilliseconds(700));
    }
}
