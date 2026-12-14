using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace PenOverlay;

/// <summary>Colours, fonts and icons of the settings window (Figma: "Settings window / Mono dark").</summary>
static class Theme
{
    public static readonly Brush Bg = B("#141414"), Ink = B("#F4F4F4"), Line = B("#333333"), Muted = B("#7A7A7A"), Faint = B("#262626"), Error = B("#E8544A");
    public static readonly FontFamily Sans = new("SUIT, Segoe UI");
    public static readonly FontFamily Mono = new("JetBrains Mono, Consolas");

    static Brush B(string hex) { var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }

    /// <summary>One line of text with Figma's letter spacing (+4 %) and its "auto" line height.</summary>
    public static SpacedText Text(string s, double size, Brush fg, FontWeight weight, FontFamily? family = null)
    {
        family ??= Sans;
        bool mono = ReferenceEquals(family, Mono);
        // Line box heights Figma gives these fonts with line height "auto".
        double lh = mono ? (size <= 11 ? 15 : Math.Round(size * 1.32)) : Math.Round(size * 1.25);
        return new SpacedText(s, family, size, weight, fg, 0.04, lh) { VerticalAlignment = VerticalAlignment.Center };
    }

    // Text styles from the Figma file.
    public static SpacedText Label(string s) => Text(s, 12, Ink, FontWeights.Medium);           // Mono/Label
    public static SpacedText Value(string s) => Text(s, 13, Ink, FontWeights.Medium, Mono);     // Mono/Value
    public static SpacedText Caption(string s) => Text(s, 11, Muted, FontWeights.Medium, Mono); // Mono/Caption
    public static SpacedText Button(string s, Brush fg) => Text(s, 13, fg, FontWeights.SemiBold); // Mono/Button

    // 16 x 16 line icons, same drawings as the Figma components "Mono / Icon / ??.
    const string Circle = "M2.5,8 A5.5,5.5 0 1 0 13.5,8 A5.5,5.5 0 1 0 2.5,8 Z";
    public static readonly (string Stroke, string? Fill) Opacity = (Circle, "M8,2.5 A5.5,5.5 0 0 1 8,13.5 Z");
    public static readonly (string, string?) PenSize = ("M3,6 V3 H6 M10,3 H13 V6 M13,10 V13 H10 M6,13 H3 V10 M6.2,9.8 L9.8,6.2", null);
    public static readonly (string, string?) ViewAngle = ("M3,13 H13 M3,13 L9.5,5.5 M7.5,13 A4.5,4.5 0 0 0 5.95,9.6", null);
    public static readonly (string, string?) Smoothness = ("M2,10 C4,10 4,5 6,5 S8,11 10,11 S12,6 14,6", null);
    public static readonly (string, string?) HoldTime = (Circle + " M8,5.2 V8.2 L10,9.5", null);
    public static readonly (string, string?) Prediction = ("M3,2.5 L9.5,5.3 L6.7,6.4 L5.6,9.2 Z M9.5,10 L11.5,12 L9.5,14 M12.3,10 L14.3,12 L12.3,14", null);
    public static readonly (string, string?) Display = ("M1.5,8 C1.5,8 3.9,3.5 8,3.5 C12.1,3.5 14.5,8 14.5,8 C14.5,8 12.1,12.5 8,12.5 C3.9,12.5 1.5,8 1.5,8 Z M6,8 A2,2 0 1 0 10,8 A2,2 0 1 0 6,8 Z", null);
    public static readonly (string, string?) Preview = ("M10.5,2.5 L13.5,5.5 L6,13 L2.5,13.5 L3,10 Z M9,4 L12,7", null);

    public static FrameworkElement Icon((string Stroke, string? Fill) icon, Brush brush, double size = 16, double stroke = 1.5)
    {
        var g = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        var scale = new ScaleTransform(size / 16, size / 16);
        g.Children.Add(new Path
        {
            Data = Geometry.Parse(icon.Stroke), Stroke = brush, StrokeThickness = stroke, RenderTransform = scale,
            StrokeStartLineCap = PenLineCap.Square, StrokeEndLineCap = PenLineCap.Square, StrokeLineJoin = PenLineJoin.Miter,
        });
        if (icon.Fill != null) g.Children.Add(new Path { Data = Geometry.Parse(icon.Fill), Fill = brush, RenderTransform = scale });
        return g;
    }

    /// <summary>Wraps <paramref name="child"/> with a hairline on top and/or bottom (Figma: strokes on one side only).</summary>
    /// The line sits inside the padding (Figma "inside" stroke), so it does not add to the height.
    public static Border Hairline(UIElement child, bool top = false, bool bottom = false, Thickness padding = default) => new()
    {
        BorderBrush = Line, BorderThickness = new Thickness(0, top ? 1 : 0, 0, bottom ? 1 : 0), Child = child,
        Padding = new Thickness(padding.Left, Math.Max(0, padding.Top - (top ? 1 : 0)), padding.Right, Math.Max(0, padding.Bottom - (bottom ? 1 : 0))),
    };
}

/// <summary>
/// A single line of text drawn character by character, so letter spacing can be applied (WPF's TextBlock
/// has no letter spacing). Missing glyphs fall back like normal text.
/// </summary>
sealed class SpacedText : FrameworkElement
{
    string _text;
    Brush _fg;
    FontWeight _weight;
    readonly FontFamily _family;
    readonly double _size, _spacing, _lineHeight;
    FormattedText[]? _glyphs;
    double[] _x = Array.Empty<double>();
    double _width, _baseline;

    public SpacedText(string text, FontFamily family, double size, FontWeight weight, Brush fg, double spacingEm, double lineHeight)
    {
        _text = text; _family = family; _size = size; _weight = weight; _fg = fg; _spacing = spacingEm * size; _lineHeight = lineHeight;
        SnapsToDevicePixels = true;
    }

    public string Text { get => _text; set { if (_text == value) return; _text = value; _glyphs = null; InvalidateMeasure(); InvalidateVisual(); } }
    public Brush Foreground { get => _fg; set { _fg = value; _glyphs = null; InvalidateVisual(); } }
    public FontWeight FontWeight { get => _weight; set { if (_weight == value) return; _weight = value; _glyphs = null; InvalidateMeasure(); InvalidateVisual(); } }

    void Layout()
    {
        if (_glyphs != null) return;
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var face = new Typeface(_family, FontStyles.Normal, _weight, FontStretches.Normal);
        // Ideal mode on purpose: Display mode is a little sharper but snaps each glyph's advance, which makes
        // the spacing uneven at 11-13 px (tried 2026-12-14).
        FormattedText Make(string t) => new(t, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, _size, _fg, dip);
        var main = Make("X");
        _baseline = (_lineHeight - main.Height) / 2 + main.Baseline;
        // Each character sits where it would in the whole (kerned) string, plus the letter spacing so far.
        _glyphs = new FormattedText[_text.Length];
        _x = new double[_text.Length];
        for (int i = 0; i < _text.Length; i++)
        {
            _glyphs[i] = Make(_text[i].ToString());
            // Where the character starts inside the kerned string: the prefix that ends with it, minus its own
            // advance. (Measuring only the prefix before it would miss the kerning pair it forms, e.g. "WA".)
            _x[i] = Make(_text[..(i + 1)]).WidthIncludingTrailingWhitespace - _glyphs[i].WidthIncludingTrailingWhitespace + i * _spacing;
        }
        _width = _text.Length == 0 ? 0 : Make(_text).WidthIncludingTrailingWhitespace + (_text.Length - 1) * _spacing;
    }

    protected override Size MeasureOverride(Size available) { Layout(); return new Size(Math.Ceiling(_width), _lineHeight); }

    protected override void OnRender(DrawingContext dc)
    {
        Layout();
        for (int i = 0; i < _glyphs!.Length; i++)
            dc.DrawText(_glyphs[i], new Point(_x[i], _baseline - _glyphs[i].Baseline));
    }
}

/// <summary>
/// Number box of a slider (Figma: "Mono / Number input"). Plain text until double-clicked; then an
/// outlined text box. Enter or leaving applies, Esc cancels, arrows step (Shift x10). Values outside the
/// range are clamped to min/max and the outline turns red briefly.
/// </summary>
sealed class NumberInput : Grid
{
    readonly double _min, _max, _step;
    readonly Func<double, string> _show, _edit;
    readonly SpacedText _text = Theme.Value("");
    readonly TextBox _box;
    readonly Border _frame;
    double _value;
    public event Action<double>? Committed;

    public NumberInput(double min, double max, double step, double value, Func<double, string> show, Func<double, string> edit)
    {
        _min = min; _max = max; _step = step; _show = show; _edit = edit;
        Width = 86; Height = 28; Cursor = Cursors.IBeam; Background = Brushes.Transparent;
        _frame = new Border { BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, Background = Brushes.Transparent };
        _text.HorizontalAlignment = HorizontalAlignment.Right; _text.Margin = new Thickness(0, 0, 10, 0);
        _box = new TextBox
        {
            Visibility = Visibility.Collapsed, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Foreground = Theme.Ink, CaretBrush = Theme.Ink, SelectionBrush = Theme.Muted, FontFamily = Theme.Mono, FontSize = 13,
            FontWeight = FontWeights.Medium, TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0), Margin = new Thickness(8, 0, 8, 0),
        };
        Children.Add(_frame); Children.Add(_text); Children.Add(_box);
        Set(value);

        MouseLeftButtonDown += (_, e) => { e.Handled = true; if (e.ClickCount == 2 && _box.Visibility != Visibility.Visible) BeginEdit(); };
        _box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
            else if (e.Key == Key.Escape) { EndEdit(); e.Handled = true; }
        };
        _box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Up && e.Key != Key.Down) return;
            double v = Parse() ?? _value;
            v += (e.Key == Key.Up ? 1 : -1) * _step * (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1);
            v = Math.Clamp(v, _min, _max);
            _box.Text = _edit(v); _box.CaretIndex = _box.Text.Length;
            _value = v; Committed?.Invoke(v);
            e.Handled = true;
        };
        _box.LostKeyboardFocus += (_, _) => { if (_box.Visibility == Visibility.Visible) Commit(); };
    }

    public void Set(double v) { _value = v; _text.Text = _show(v); }

    void BeginEdit()
    {
        _text.Visibility = Visibility.Hidden;
        _box.Visibility = Visibility.Visible; _box.Text = _edit(_value);
        _frame.BorderBrush = Theme.Ink; _frame.Background = Theme.Bg;
        _box.Focus(); _box.SelectAll();
    }

    void EndEdit()
    {
        _box.Visibility = Visibility.Collapsed; _text.Visibility = Visibility.Visible;
        _frame.BorderBrush = Brushes.Transparent; _frame.Background = Brushes.Transparent;
    }

    double? Parse()
    {
        var s = new string(Array.FindAll(_box.Text.Trim().ToCharArray(), ch => char.IsDigit(ch) || ch == '.' || ch == '-' || ch == ','));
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
            _box.Text = _edit(c); _frame.BorderBrush = Theme.Error;
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            t.Tick += (_, _) => { t.Stop(); EndEdit(); };
            t.Start();
            return;
        }
        EndEdit();
    }
}

/// <summary>1 px rail with a filled part and a round knob (Figma: "Mono / Slider" track).</summary>
sealed class LineSlider : FrameworkElement
{
    readonly double _min, _max;
    double _value;
    public event Action<double>? ValueChanged;

    public LineSlider(double min, double max, double value)
    {
        _min = min; _max = max; _value = Math.Clamp(value, min, max);
        Height = 28; Cursor = Cursors.Hand;
    }

    public void Set(double v) { _value = Math.Clamp(v, _min, _max); InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, y = Height / 2;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, Height)); // hit area
        double t = _max > _min ? (_value - _min) / (_max - _min) : 0, x = Math.Max(1, w * t);
        dc.DrawRectangle(Theme.Line, null, new Rect(0, y - 0.5, w, 1));
        dc.DrawRectangle(Theme.Ink, null, new Rect(0, y - 0.5, x, 1));
        double kx = Math.Clamp(x, 6, w - 6);
        dc.DrawEllipse(Theme.Bg, new Pen(Theme.Ink, 1.5), new Point(kx, y), 5.25, 5.25);
    }

    void SetFromX(double x)
    {
        double v = _min + Math.Clamp(x / ActualWidth, 0, 1) * (_max - _min);
        if (Math.Abs(v - _value) < 1e-9) return;
        _value = v; InvalidateVisual(); ValueChanged?.Invoke(v);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { CaptureMouse(); SetFromX(e.GetPosition(this).X); e.Handled = true; }
    protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) SetFromX(e.GetPosition(this).X); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); }
}

/// <summary>Settings window in the "Mono dark" style; every change is applied to the overlay immediately.</summary>
sealed class SettingsWindow : Window
{
    const double LeftW = 360, Gap = 40, RightW = 438, PadX = 30, PadY = 24, CanvasH = 340, TipY = 250;
    readonly Border _root;
    readonly StackPanel _panel = new() { Margin = new Thickness(PadX, PadY, PadX, PadY) };

    // live status
    SpacedText? _live, _tiltX, _tiltY, _pressure, _contact, _hover, _eraser, _previewTilt;
    Ellipse? _liveDot;
    Border? _meterFill;
    FrameworkElement? _meter;

    // preview
    Image? _preview;
    WriteableBitmap? _previewBmp;
    string _previewKey = "";
    const double DefaultTiltX = 20, DefaultTiltY = -10; // preview pose while no pen signal
    long _nextDeviceCheck;
    string? _deviceName;

    public SettingsWindow()
    {
        Title = "Ghost Pen";
        Width = PadX + LeftW + Gap + RightW + PadX + 2;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

        var scroll = new ScrollViewer
        {
            Content = _panel, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            MaxHeight = SystemParameters.WorkArea.Height - 40,
        };
        _root = new Border { Background = Theme.Bg, BorderBrush = Theme.Faint, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Child = scroll };
        Content = _root;
        // Drag the window from any empty spot; controls mark their mouse-down as handled so they never start a drag.
        // Drag the window from any empty spot. The ScrollViewer swallows ordinary mouse-down events, so use
        // the preview event and skip anything interactive (every control here sets its own Cursor).
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            for (var n = e.OriginalSource as DependencyObject; n != null && n != this; n = n is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(n) : LogicalTreeHelper.GetParent(n))
                if (n is FrameworkElement fe && fe.Cursor != null) return;
            Keyboard.ClearFocus(); // also applies a number being typed
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        };
        Build();

        // Status and preview follow the pen at about 30 fps while the window is on screen.
        var liveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        liveTimer.Tick += (_, _) => { if (IsVisible && WindowState != WindowState.Minimized) UpdateLive(); };
        liveTimer.Start();

        // Save shortly after the last change, so nothing is lost if the process is killed.
        var saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); Settings.Save(); };
        Settings.Changed += () => { saveTimer.Stop(); saveTimer.Start(); };

        // Esc hides the window; the app keeps running (reopen from the tray icon).
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) { Settings.Save(); Hide(); e.Handled = true; } };

        Closing += (_, e) =>
        {
            Settings.Save();
            e.Cancel = true; WindowState = WindowState.Minimized; // closing just minimizes to the taskbar (ignored on app shutdown)
        };
    }

    void Build()
    {
        _panel.Children.Clear();
        _previewKey = "";
        var s = Settings.Current;

        _panel.Children.Add(Header());

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LeftW) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Gap) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(RightW) });
        var left = new StackPanel(); var right = new StackPanel();
        Grid.SetColumn(right, 2);
        body.Children.Add(left); body.Children.Add(right);
        _panel.Children.Add(body);

        // ---- left: preview and pen status
        left.Children.Add(PreviewSection());
        left.Children.Add(StatusSection());

        // ---- right: sliders and display options
        var pen = Section(right, 22, top: false);
        Slider(pen, Theme.Opacity, "OPACITY", "How see-through the drawn pen is. Lower lets more of your canvas show through.",
            5, 100, 1, s.Opacity * 100, v => s.Opacity = v / 100, v => $"{v:F0}%", v => $"{v:F0}");
        Slider(pen, Theme.PenSize, "PEN SIZE", "Scales the drawn pen. 1.0X is the base length of 300 px.",
            0.5, 4, 0.1, s.Scale, v => s.Scale = v, v => $"{v:F1}X", v => $"{v:F1}");
        Slider(pen, Theme.ViewAngle, "VIEW ANGLE  /  90° = STRAIGHT DOWN", "The angle you look at the tablet from. 90° is straight down, so an upright pen becomes a dot.",
            20, 90, 1, s.CameraElevation, v => s.CameraElevation = v, v => $"{v:F0}°", v => $"{v:F0}");

        var track = Section(right, 22, top: true);
        Slider(track, Theme.Smoothness, "SMOOTHNESS", "How much the drawn tilt is smoothed. Closer to 1 is smoother but slower; 0 applies the raw tilt immediately.",
            0, 1, 0.01, s.Smoothness, v => s.Smoothness = v, v => $"{v:F2}", v => $"{v:F2}");
        Slider(track, Theme.HoldTime, "HOLD TIME AFTER SIGNAL LOSS", "Keeps the pen visible this long (50-500 ms) after the signal drops, so it does not flicker at the edge of range.",
            50, 500, 10, s.HoldMs, v => s.HoldMs = v, v => $"{v:F0} MS", v => $"{v:F0}");
        Slider(track, Theme.Prediction, "CURSOR PREDICTION TIME", "Draws the pen where a moving cursor will be this many ms ahead (0-10). Raise it if the pen trails behind.",
            0, 10, 0.1, s.PredictionMs, v => s.PredictionMs = v, v => $"{v:F1} MS", v => $"{v:F1}", v => $"{v:F0} MS");

        var display = Section(right, 14, top: false);
        AddSpaced(display, TitleRow(Theme.Display, "DISPLAY", "Extra marks drawn with the pen, and fixes for tilt that leans the wrong way."));
        var chips = new WrapPanel { Margin = new Thickness(0, 0, -10, -10) };
        Chip(chips, "ALWAYS SHOW", s.AlwaysShow, v => s.AlwaysShow = v);
        Chip(chips, "SHADOW", s.ShowShadow, v => s.ShowShadow = v);
        Chip(chips, "PRESSURE RING", s.ShowPressureRing, v => s.ShowPressureRing = v);
        Chip(chips, "FLIP L/R", s.FlipTiltX, v => s.FlipTiltX = v);
        Chip(chips, "FLIP F/B", s.FlipTiltY, v => s.FlipTiltY = v);
        AddSpaced(display, chips);

        UpdateLive();
    }

    /// <summary>A settings group: 24 px above, 28 px below, optional hairline on top; children <paramref name="gap"/> apart.</summary>
    static StackPanel Section(Panel parent, double gap, bool top)
    {
        var g = new StackPanel { Tag = gap };
        parent.Children.Add(Theme.Hairline(g, top: top, padding: new Thickness(0, 24, 0, 28)));
        return g;
    }

    static void AddSpaced(StackPanel parent, FrameworkElement child)
    {
        if (parent.Children.Count > 0) child.Margin = new Thickness(child.Margin.Left, (double)(parent.Tag ?? 0.0), child.Margin.Right, child.Margin.Bottom);
        parent.Children.Add(child);
    }

    // ---- header -----------------------------------------------------------------------------

    FrameworkElement Header()
    {
        var d = new DockPanel { LastChildFill = true, Background = Brushes.Transparent };

        var close = WindowButton(("M5,5 L13,13 M13,5 L5,13", null), () => Close());
        var min = WindowButton(("M4.5,9 H13.5", null), () => WindowState = WindowState.Minimized);
        var reset = SolidButton("RESET", () => { Settings.Reset(); Build(); Settings.Save(); });
        DockPanel.SetDock(close, Dock.Right); DockPanel.SetDock(min, Dock.Right); DockPanel.SetDock(reset, Dock.Right);
        min.Margin = new Thickness(24, 0, 10, 0);
        d.Children.Add(close); d.Children.Add(min); d.Children.Add(reset);
        d.Children.Add(Theme.Text("GHOST PEN", 16, Theme.Ink, FontWeights.Medium));
        return Theme.Hairline(d, bottom: true, padding: new Thickness(0, 0, 0, 17)); // Figma: 16 + the line
    }

    static FrameworkElement WindowButton((string, string?) icon, Action click)
    {
        var b = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = Theme.Icon(icon, Theme.Ink, 18, 1.35), VerticalAlignment = VerticalAlignment.Center };
        b.MouseLeftButtonDown += (_, e) => e.Handled = true;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return b;
    }

    static FrameworkElement SolidButton(string label, Action click)
    {
        var b = new Border
        {
            Background = Theme.Ink, Padding = new Thickness(18, 9, 18, 9), Cursor = Cursors.Hand,
            Child = Theme.Button(label, Theme.Bg), VerticalAlignment = VerticalAlignment.Center,
        };
        b.MouseLeftButtonDown += (_, e) => e.Handled = true;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return b;
    }

    // ---- rows -------------------------------------------------------------------------------

    static FrameworkElement TitleRow((string, string?) icon, string label, string tip)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        row.Children.Add(Theme.Icon(icon, Theme.Ink));
        var t = Theme.Label(label); t.Margin = new Thickness(10, 0, 10, 0);
        row.Children.Add(t);
        row.Children.Add(Info(tip));
        return row;
    }

    static FrameworkElement Info(string tip)
    {
        var icon = new Grid { Width = 16, Height = 16, Background = Brushes.Transparent, Cursor = Cursors.Help, VerticalAlignment = VerticalAlignment.Center };
        var ring = new Path { Data = Geometry.Parse("M1.3,8 A6.7,6.7 0 1 0 14.7,8 A6.7,6.7 0 1 0 1.3,8 Z"), Stroke = Theme.Muted, StrokeThickness = 1.37 };
        var bar = new Path { Data = Geometry.Parse("M8,7.1 V11.2"), Stroke = Theme.Muted, StrokeThickness = 1.49, StrokeStartLineCap = PenLineCap.Square, StrokeEndLineCap = PenLineCap.Square };
        var dot = new Ellipse { Width = 1.8, Height = 1.8, Fill = Theme.Muted, Margin = new Thickness(7.1, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        icon.Children.Add(ring); icon.Children.Add(bar); icon.Children.Add(dot);
        icon.MouseLeftButtonDown += (_, e) => e.Handled = true;
        icon.MouseEnter += (_, _) => { ring.Stroke = bar.Stroke = dot.Fill = Theme.Ink; };
        icon.MouseLeave += (_, _) => { ring.Stroke = bar.Stroke = dot.Fill = Theme.Muted; };

        var text = new TextBlock
        {
            Text = tip, FontFamily = Theme.Sans, FontSize = 12, FontWeight = FontWeights.Medium, Foreground = Theme.Bg, // Mono/Tooltip
            TextWrapping = TextWrapping.Wrap, MaxWidth = 276, LineHeight = 18, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        };
        icon.ToolTip = new ToolTip
        {
            Content = new Border { Background = Theme.Ink, CornerRadius = new CornerRadius(2), Padding = new Thickness(12, 10, 12, 10), Child = text },
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), HasDropShadow = false,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Top, VerticalOffset = -8,
        };
        ToolTipService.SetInitialShowDelay(icon, 0);
        ToolTipService.SetShowDuration(icon, int.MaxValue);
        return icon;
    }

    void Slider(StackPanel group, (string, string?) icon, string label, string tip, double min, double max, double step, double value,
        Action<double> set, Func<double, string> show, Func<double, string> edit, Func<double, string>? rangeFmt = null)
    {
        var item = new StackPanel();
        item.Children.Add(TitleRow(icon, label, tip));

        // Track row: rail on the left, number box on the right, 8 px apart.
        var row = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var rail = new LineSlider(min, max, value);
        var input = new NumberInput(min, max, step, value, show, edit);
        Grid.SetColumn(input, 2);
        row.Children.Add(rail); row.Children.Add(input);
        rail.ValueChanged += v => { input.Set(v); set(v); Settings.NotifyChanged(); };
        input.Committed += v => { rail.Set(v); set(v); Settings.NotifyChanged(); };
        item.Children.Add(row);

        // Range under the rail (rail width = row width - 8 - 86).
        var range = new DockPanel { Margin = new Thickness(0, 8, 120, 0) }; // Figma: range is 318 wide
        rangeFmt ??= show;
        var maxText = Theme.Caption(rangeFmt(max)); DockPanel.SetDock(maxText, Dock.Right);
        range.Children.Add(maxText);
        range.Children.Add(Theme.Caption(rangeFmt(min)));
        item.Children.Add(range);
        AddSpaced(group, item);
    }

    static void Chip(WrapPanel parent, string label, bool on, Action<bool> set)
    {
        var text = Theme.Label(label);
        var b = new Border { Padding = new Thickness(16, 10, 16, 10), Margin = new Thickness(0, 0, 10, 10), Cursor = Cursors.Hand, Child = text, BorderThickness = new Thickness(1) };
        void Paint()
        {
            b.Background = on ? Theme.Ink : Brushes.Transparent;
            b.BorderBrush = on ? Theme.Ink : Theme.Line;
            text.Foreground = on ? Theme.Bg : Theme.Ink; text.FontWeight = on ? FontWeights.SemiBold : FontWeights.Medium;
        }
        Paint();
        b.MouseLeftButtonDown += (_, e) => e.Handled = true;
        b.MouseLeftButtonUp += (_, _) => { on = !on; Paint(); set(on); Settings.NotifyChanged(); };
        parent.Children.Add(b);
    }

    // ---- preview ------------------------------------------------------------------------------

    FrameworkElement PreviewSection()
    {
        var sec = new StackPanel { Tag = 14.0 };
        sec.Children.Add(TitleRow(Theme.Preview, "PREVIEW", "Live view of the pen as it will be drawn, using your current tilt and settings."));

        var canvas = new Grid { Width = LeftW, Height = CanvasH, ClipToBounds = true, Background = Theme.Bg };
        canvas.Children.Add(new Border { Height = 1, Background = Theme.Faint, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, TipY, 0, 0) });
        canvas.Children.Add(new Border { Width = 1, Background = Theme.Faint, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(LeftW / 2, 0, 0, 0) });
        _preview = new Image { Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        canvas.Children.Add(_preview);
        _previewTilt = Theme.Value("");
        _previewTilt.HorizontalAlignment = HorizontalAlignment.Left; _previewTilt.VerticalAlignment = VerticalAlignment.Bottom;
        _previewTilt.Margin = new Thickness(14, 0, 0, 14);
        canvas.Children.Add(_previewTilt);
        canvas.Children.Add(new Border { BorderBrush = Theme.Line, BorderThickness = new Thickness(1) });
        AddSpaced(sec, canvas);
        return new Border { Padding = new Thickness(0, 24, 0, 28), Child = sec };
    }

    /// <summary>Draws the pen with the overlay's own renderer, so the preview matches what appears at the cursor.</summary>
    void RenderPreview(double tx, double ty, double pressure, bool eraser)
    {
        if (_preview == null) return;
        var cfg = Settings.Current;
        var dpi = VisualTreeHelper.GetDpi(this);
        int w = (int)Math.Round(LeftW * dpi.DpiScaleX), h = (int)Math.Round(CanvasH * dpi.DpiScaleY);
        double len = Math.Min(230, 150 * cfg.Scale) * dpi.DpiScaleX, scale = len / 300;
        string key = $"{tx:F2}|{ty:F2}|{pressure:F2}|{eraser}|{cfg.Scale}|{cfg.CameraElevation}|{cfg.ShowShadow}|{cfg.ShowPressureRing}|{cfg.Opacity}|{w}";
        if (key == _previewKey) return;
        _previewKey = key;
        if (Stats.On || Environment.GetEnvironmentVariable("GHOSTPEN_DEBUG") == "1") Log.Write($"preview render {key}");

        using var bmp = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.Clear(System.Drawing.Color.Transparent);
            Overlay.Paint(g, w / 2f, (float)(TipY * dpi.DpiScaleY), tx, ty, pressure, 0, eraser, cfg, scale, len, dpi.DpiScaleX);
        }
        if (_previewBmp == null || _previewBmp.PixelWidth != w || _previewBmp.PixelHeight != h)
            _previewBmp = new WriteableBitmap(w, h, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32, null);
        // Build() (e.g. after RESET) makes a new Image, so always (re)attach the bitmap.
        if (_preview.Source != _previewBmp) _preview.Source = _previewBmp;
        var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.ReadOnly, bmp.PixelFormat);
        try { _previewBmp.WritePixels(new Int32Rect(0, 0, w, h), data.Scan0, data.Stride * h, data.Stride); }
        finally { bmp.UnlockBits(data); }
        _preview.Opacity = Math.Clamp(cfg.Opacity, 0, 1);
    }

    // ---- pen status ---------------------------------------------------------------------------

    FrameworkElement StatusSection()
    {
        var box = new StackPanel();

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        _liveDot = new Ellipse { Width = 8, Height = 8, Fill = Theme.Ink, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        _live = Theme.Label("NO CONNECTION");
        DockPanel.SetDock(_live, Dock.Right);
        head.Children.Add(_live); head.Children.Add(_liveDot);
        head.Children.Add(Theme.Text("PEN STATUS", 12, Theme.Ink, FontWeights.Bold));
        box.Children.Add(head);

        _tiltX = StatusRow(box, "TILT X", line: false);
        _tiltY = StatusRow(box, "TILT Y", line: false);
        _pressure = StatusRow(box, "PRESSURE", line: false, bottomPad: 6);
        var meter = new Grid { Height = 2 };
        meter.Children.Add(new Border { Background = Theme.Line });
        _meterFill = new Border { Background = Theme.Ink, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        meter.Children.Add(_meterFill);
        _meter = meter;
        meter.Margin = new Thickness(0, 0, 0, 12);
        box.Children.Add(meter);
        _contact = StatusRow(box, "CONTACT", line: false);
        _hover = StatusRow(box, "HOVER DISTANCE", line: false);
        _eraser = StatusRow(box, "ERASER", line: false);
        return Theme.Hairline(box, top: true, padding: new Thickness(0, 24, 0, 0));
    }

    static SpacedText StatusRow(StackPanel box, string label, bool line = true, double bottomPad = 10)
    {
        var row = new DockPanel();
        var value = Theme.Button("-", Theme.Ink);
        DockPanel.SetDock(value, Dock.Right);
        row.Children.Add(value);
        row.Children.Add(Theme.Label(label));
        box.Children.Add(Theme.Hairline(row, bottom: line, padding: new Thickness(0, 10, 0, bottomPad)));
        return value;
    }

    void UpdateLive()
    {
        if (_tiltX == null) return;
        var p = PenState.Shared;
        var cfg = Settings.Current;
        // Same rule as the overlay: the pen counts as gone once reports stop for the hold time.
        bool live = p.InRange && Environment.TickCount64 - p.LastReportTick < Math.Clamp(cfg.HoldMs, 50, 500);
        // Tablet name on the right of the header; looked up every 2 s (cheap, names are cached).
        if (Environment.TickCount64 >= _nextDeviceCheck)
        {
            _nextDeviceCheck = Environment.TickCount64 + 2000;
            try { _deviceName = TabletInfo.Find(p); } catch (Exception e) { _deviceName = null; Log.Write("Tablet lookup failed: " + e.Message); }
        }
        _live!.Text = (_deviceName ?? "No Connection").ToUpperInvariant();
        _liveDot!.Fill = live ? Theme.Ink : Theme.Faint;
        _tiltX.Text = live ? $"{p.TiltX:F0}°" : "-";
        _tiltY!.Text = live ? $"{p.TiltY:F0}°" : "-";
        double pr = live && p.Tip ? p.Pressure : 0;
        _pressure!.Text = $"{pr:F2}";
        if (_meter != null && _meterFill != null) _meterFill.Width = Math.Max(0, _meter.ActualWidth * pr);
        _contact!.Text = !live ? "OUT OF RANGE" : p.Tip ? "TOUCHING" : "HOVERING";
        _hover!.Text = live && !p.Tip ? $"{p.Hover:F2}" : "0";
        _eraser!.Text = live && p.Eraser ? "ON" : "OFF";

        // Preview: live tilt; back to the default pose as soon as the pen signal is lost.
        bool hasTilt = live && p.HasTilt;
        double rx = hasTilt ? p.TiltX : DefaultTiltX, ry = hasTilt ? p.TiltY : DefaultTiltY;
        double tx = cfg.FlipTiltX ? -rx : rx, ty = cfg.FlipTiltY ? -ry : ry;
        _previewTilt!.Text = $"X {rx:F0}°   Y {ry:F0}°";
        RenderPreview(tx, ty, pr, live && p.Eraser);
    }

    /// <summary>Renders the window off-screen to a PNG (for checking the look without a screen capture).</summary>
    public static void Snapshot(string file)
    {
        // On screen (bottom-right corner) so it gets the real monitor DPI; it is up for about 1.5 s.
        var wa = SystemParameters.WorkArea;
        var w = new SettingsWindow { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
        w.Left = wa.Right - w.Width - 10; w.Top = wa.Top + 10;
        w.Show();
        // Let the live timer run for a while first, so the snapshot shows the steady state, not the first frame.
        DispatcherTimer? fake = null;
        if (Environment.GetEnvironmentVariable("GHOSTPEN_FAKEPEN") == "1")
        {
            // Diagnostics: pretend a pen hovers with changing tilt.
            var ps = PenState.Shared; var t0 = Environment.TickCount64;
            fake = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(5) };
            fake.Tick += (_, _) =>
            {
                double t = (Environment.TickCount64 - t0) / 1000.0;
                ps.InRange = true; ps.HasTilt = true; ps.TiltX = 30 * Math.Sin(t); ps.TiltY = -15; ps.LastReportTick = Environment.TickCount64;
            };
            fake.Start();
        }
        if (Environment.GetEnvironmentVariable("GHOSTPEN_RESET") == "1") w.Build(); // diagnostics: same rebuild RESET does
        var frame = new DispatcherFrame();
        var stop = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        stop.Tick += (_, _) => { stop.Stop(); frame.Continue = false; };
        stop.Start();
        Dispatcher.PushFrame(frame);
        w.UpdateLayout();
        var root = w._root;
        var dpi = VisualTreeHelper.GetDpi(root);
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bmp.Render(root);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using (var fs = System.IO.File.Create(file)) enc.Save(fs);
        w.Hide();
    }
}
