using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace GhostPen;

/// <summary>The colour being edited in the colour picker: hue 0..360, saturation, brightness and opacity 0..1.</summary>
sealed class PickedColor
{
    public double H, S, V, A;

    public Color Rgb => ColorArea.FromHsv(H, S, V);
    public string Hex => ColorArea.Hex(Rgb);

    /// <summary>Takes the colour's hue, saturation and brightness; a grey keeps the hue it had, so the field does not jump.</summary>
    public void SetRgb(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
        if (d > 1e-9)
        {
            H = max == r ? 60 * ((g - b) / d) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
            if (H < 0) H += 360;
        }
        S = max > 1e-9 ? d / max : 0;
        V = max;
    }
}

/// <summary>
/// The drag areas of the colour picker (Figma: Mono / Color picker): the saturation / brightness field, the hue bar
/// and the opacity bar. Each draws its own knob; dragging changes the shared <see cref="PickedColor"/> and raises
/// <see cref="Changed"/>.
/// </summary>
sealed class ColorArea : Control
{
    public enum Kind { Field, Hue, Opacity }

    /// <summary>Bars are drawn this tall, centred in the control, which is as tall as the knob so the knob can be grabbed.</summary>
    public const double BarHeight = 12, Knob = 16;

    readonly Kind _kind;
    readonly PickedColor _c;
    bool _dragging;
    public event Action? Changed;

    public ColorArea(Kind kind, PickedColor color)
    {
        _kind = kind; _c = color;
        Cursor = Ui.Hand; Focusable = true; // a press takes focus off the HEX and % fields, which applies them
    }

    static readonly IPen KnobRing = new ImmutablePen(Brushes.White, 2), KnobEdge = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(90, 0, 0, 0)), 1);
    static readonly IBrush CheckerGrey = new ImmutableSolidColorBrush(Color.Parse("#CCCCCC"));
    static IBrush? _hue;
    static IBrush HueBrush => _hue ??= Gradient(false, "#FF0000", "#FFFF00", "#00FF00", "#00FFFF", "#0000FF", "#FF00FF", "#FF0000");

    public override void Render(DrawingContext dc)
    {
        double w = Bounds.Width, h = Bounds.Height;
        var rgb = _c.Rgb;
        Point knob; Color fill;
        if (_kind == Kind.Field)
        {
            var r = new Rect(0, 0, w, h);
            dc.DrawRectangle(new ImmutableSolidColorBrush(FromHsv(_c.H, 1, 1)), null, r);
            dc.DrawRectangle(Gradient(false, Colors.White, Color.FromArgb(0, 255, 255, 255)), null, r);
            dc.DrawRectangle(Gradient(true, Color.FromArgb(0, 0, 0, 0), Colors.Black), null, r);
            knob = new Point(_c.S * w, (1 - _c.V) * h); fill = rgb;
        }
        else
        {
            var r = new Rect(0, (h - BarHeight) / 2, w, BarHeight);
            if (_kind == Kind.Hue) { dc.DrawRectangle(HueBrush, null, r); knob = new Point(_c.H / 360 * w, h / 2); fill = FromHsv(_c.H, 1, 1); }
            else
            {
                Checker(dc, r);
                dc.DrawRectangle(Gradient(false, Color.FromArgb(0, rgb.R, rgb.G, rgb.B), rgb), null, r);
                knob = new Point(_c.A * w, h / 2); fill = Color.FromArgb((byte)Math.Round(255 * _c.A), rgb.R, rgb.G, rgb.B);
            }
        }
        // Figma: 16 px knob, 2 px white ring inside, a faint shadow around it.
        dc.DrawEllipse(null, KnobEdge, knob, Knob / 2 + 0.5, Knob / 2 + 0.5);
        dc.DrawEllipse(new ImmutableSolidColorBrush(fill), KnobRing, knob, Knob / 2 - 1, Knob / 2 - 1);
    }

    /// <summary>White and light grey 6 px squares, under the opacity bar (and the see-through swatches).</summary>
    public static void Checker(DrawingContext dc, Rect r, double cell = 6)
    {
        dc.DrawRectangle(Brushes.White, null, r);
        using (dc.PushClip(r))
            for (int i = 0; i * cell < r.Width; i++)
                for (int j = 0; j * cell < r.Height; j++)
                    if ((i + j) % 2 == 1) dc.DrawRectangle(CheckerGrey, null, new Rect(r.X + i * cell, r.Y + j * cell, cell, cell));
    }

    static IBrush Gradient(bool vertical, params Color[] stops)
    {
        var b = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(vertical ? 0 : 1, vertical ? 1 : 0, RelativeUnit.Relative),
        };
        for (int i = 0; i < stops.Length; i++) b.GradientStops.Add(new GradientStop(stops[i], i / (double)(stops.Length - 1)));
        return b;
    }

    static IBrush Gradient(bool vertical, params string[] stops) => Gradient(vertical, Array.ConvertAll(stops, Color.Parse));

    void Pick(Point p)
    {
        double fx = Math.Clamp(p.X / Bounds.Width, 0, 1), fy = Math.Clamp(p.Y / Bounds.Height, 0, 1);
        if (_kind == Kind.Field) { _c.S = fx; _c.V = 1 - fy; }
        else if (_kind == Kind.Hue) _c.H = fx * 360;
        else _c.A = fx;
        Changed?.Invoke();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus();
        _dragging = true; e.Pointer.Capture(this); Pick(e.GetPosition(this)); e.Handled = true;
    }
    protected override void OnPointerMoved(PointerEventArgs e) { if (_dragging) Pick(e.GetPosition(this)); }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) { _dragging = false; e.Pointer.Capture(null); }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { _dragging = false; }

    // ---- colour helpers -----------------------------------------------------------------------

    public static Color FromHsv(double h, double s, double v, byte a = 255)
    {
        h = (h % 360 + 360) % 360 / 60;
        int i = (int)Math.Floor(h); double f = h - i;
        double p = v * (1 - s), q = v * (1 - s * f), t = v * (1 - s * (1 - f));
        var (r, g, b) = i switch { 0 => (v, t, p), 1 => (q, v, p), 2 => (p, v, t), 3 => (p, q, v), 4 => (t, p, v), _ => (v, p, q) };
        static byte B(double x) => (byte)Math.Round(Math.Clamp(x, 0, 1) * 255);
        return Color.FromArgb(a, B(r), B(g), B(b));
    }

    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>"#RRGGBB", "RRGGBB", "#RGB" or "RGB" (spaces ignored); null when it is not one of those.</summary>
    public static Color? ParseHex(string? text)
    {
        var t = (text ?? "").Trim().TrimStart('#').Replace(" ", "");
        if (t.Length == 3) t = string.Concat(t[0], t[0], t[1], t[1], t[2], t[2]);
        if (t.Length != 6 || !int.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v)) return null;
        return Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }
}
