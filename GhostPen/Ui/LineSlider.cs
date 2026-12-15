using System.Globalization;
using System;
using Avalonia.Controls.Primitives;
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

/// <summary>1 px rail with a filled part and a round knob (Figma: "Mono / Slider" track).</summary>
sealed class LineSlider : Control
{
    readonly double _min, _max;
    double _value;
    bool _dragging;
    public event Action<double>? ValueChanged;

    public LineSlider(double min, double max, double value)
    {
        _min = min; _max = max; _value = Math.Clamp(value, min, max);
        Height = 28; Cursor = Ui.Hand;
    }

    public void Set(double v) { _value = Math.Clamp(v, _min, _max); InvalidateVisual(); }

    static IPen? _knobPen; // rebuilt when COLOR THEME changes Ui.Ink
    static IPen KnobPen => _knobPen is ImmutablePen p && ReferenceEquals(p.Brush, Ui.Ink) ? p : _knobPen = new ImmutablePen((IImmutableBrush)Ui.Ink, 1.5);

    public override void Render(DrawingContext dc)
    {
        double w = Bounds.Width, y = Bounds.Height / 2;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, Bounds.Height)); // hit area
        double t = _max > _min ? (_value - _min) / (_max - _min) : 0, x = Math.Max(1, w * t);
        dc.DrawRectangle(Ui.Line, null, new Rect(0, y - 0.5, w, 1));
        dc.DrawRectangle(Ui.Ink, null, new Rect(0, y - 0.5, x, 1));
        double kx = Math.Clamp(x, 6, w - 6);
        dc.DrawEllipse(Ui.Bg, KnobPen, new Point(kx, y), 5.25, 5.25);
    }

    void SetFromX(double x)
    {
        double v = _min + Math.Clamp(x / Bounds.Width, 0, 1) * (_max - _min);
        if (Math.Abs(v - _value) < 1e-9) return;
        _value = v; InvalidateVisual(); ValueChanged?.Invoke(v);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragging = true; e.Pointer.Capture(this); SetFromX(e.GetPosition(this).X); e.Handled = true;
    }
    protected override void OnPointerMoved(PointerEventArgs e) { if (_dragging) SetFromX(e.GetPosition(this).X); }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) { _dragging = false; e.Pointer.Capture(null); }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { _dragging = false; }
}
