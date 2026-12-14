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

/// <summary>
/// Number box of a slider (Figma: "Mono / Number input"). Plain text until double-clicked; then an
/// outlined text box. Enter or leaving applies, Esc cancels, arrows step (Shift x10). Values outside the
/// range are clamped to min/max and the outline turns red briefly.
/// </summary>
sealed class NumberInput : Panel
{
    readonly double _min, _max, _step;
    readonly Func<double, string> _show, _edit;
    readonly TextBlock _text = Ui.Value("");
    readonly TextBox _box;
    readonly Border _frame;
    double _value;
    public event Action<double>? Committed;

    public NumberInput(double min, double max, double step, double value, Func<double, string> show, Func<double, string> edit)
    {
        _min = min; _max = max; _step = step; _show = show; _edit = edit;
        Width = 86; Height = 28; Cursor = Ui.IBeam; Background = Brushes.Transparent;
        _frame = new Border { BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, Background = Brushes.Transparent };
        _text.HorizontalAlignment = HorizontalAlignment.Right; _text.Margin = new Thickness(0, 0, 10, 0);
        _box = new TextBox
        {
            IsVisible = false, Background = Brushes.Transparent, BorderThickness = new Thickness(0), MinHeight = 0, MinWidth = 0,
            Foreground = Ui.Ink, CaretBrush = Ui.Ink, SelectionBrush = Ui.Muted, SelectionForegroundBrush = Ui.Bg,
            FontFamily = Ui.Mono, FontSize = 13, FontWeight = FontWeight.Medium, LetterSpacing = 13 * 0.04,
            TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0), Margin = new Thickness(8, 0, 9, 0),
        };
        // The Fluent theme paints its own backgrounds and borders on hover/focus; keep the box bare.
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused",
                                     "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused" })
            _box.Resources[key] = Brushes.Transparent;
        _box.Resources["TextControlForeground"] = Ui.Ink;
        _box.Resources["TextControlForegroundPointerOver"] = Ui.Ink;
        _box.Resources["TextControlForegroundFocused"] = Ui.Ink;
        _box.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
        Children.Add(_frame); Children.Add(_text); Children.Add(_box);
        Set(value);

        PointerPressed += (_, e) =>
        {
            if (_box.IsVisible) return;
            e.Handled = true;
            if (e.ClickCount == 2) BeginEdit();
        };
        _box.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
            else if (e.Key == Key.Escape) { EndEdit(); e.Handled = true; }
            else if (e.Key is Key.Up or Key.Down)
            {
                double v = Parse() ?? _value;
                v += (e.Key == Key.Up ? 1 : -1) * _step * (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1);
                v = Math.Clamp(v, _min, _max);
                _box.Text = _edit(v); _box.CaretIndex = _box.Text.Length;
                _value = v; Committed?.Invoke(v);
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        _box.LostFocus += (_, _) => { if (_box.IsVisible) Commit(); };
    }

    public void Set(double v) { _value = v; _text.Text = _show(v); }

    void BeginEdit()
    {
        _text.Opacity = 0;
        _box.IsVisible = true; _box.Text = _edit(_value);
        _frame.BorderBrush = Ui.Ink; _frame.Background = Ui.Bg;
        Dispatcher.UIThread.Post(() => { _box.Focus(); _box.SelectAll(); }, DispatcherPriority.Input);
    }

    void EndEdit()
    {
        _box.IsVisible = false; _text.Opacity = 1;
        _frame.BorderBrush = Brushes.Transparent; _frame.Background = Brushes.Transparent;
    }

    double? Parse()
    {
        var s = new string(Array.FindAll((_box.Text ?? "").Trim().ToCharArray(), ch => char.IsDigit(ch) || ch == '.' || ch == '-' || ch == ','));
        return double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;
    }

    void Commit()
    {
        if (Parse() is not double v) { EndEdit(); return; }   // not a number: keep the old value
        double c = Math.Clamp(v, _min, _max);
        Set(c); Committed?.Invoke(c);
        if (c != v)
        {
            // Out of range: show the clamped value in the red outline for a moment.
            _box.Text = _edit(c); _frame.BorderBrush = Ui.Error;
            DispatcherTimer.RunOnce(EndEdit, TimeSpan.FromMilliseconds(700));
            return;
        }
        EndEdit();
    }
}
