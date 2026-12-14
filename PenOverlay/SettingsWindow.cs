using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace PenOverlay;

/// <summary>Colours, fonts and icons of the settings window (Figma: "Settings window / Mono dark").</summary>
static class Theme
{
    public static readonly Brush Bg = B("#0D0D0D"), Ink = B("#F2F0E6"), Muted = B("#8A8880"), Line = B("#8A8880"), Faint = B("#2A2A28");
    public static readonly Brush LineSoft = B("#598A8880"); // line at 35 %
    public static readonly FontFamily Sans = new("SUIT, Segoe UI");
    public static readonly FontFamily Mono = new("JetBrains Mono, Consolas");

    static Brush B(string hex) { var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }

    public static TextBlock Text(string s, double size, Brush fg, FontWeight weight, FontFamily? family = null) => new()
    {
        Text = s, FontSize = size, Foreground = fg, FontWeight = weight, FontFamily = family ?? Sans,
        VerticalAlignment = VerticalAlignment.Center,
    };

    // 16 x 16 line icons, same drawings as the Figma components "Mono / Icon / …".
    const string Circle = "M2.5,8 A5.5,5.5 0 1 0 13.5,8 A5.5,5.5 0 1 0 2.5,8 Z";
    public static readonly (string Stroke, string? Fill) Opacity = (Circle, "M8,2.5 A5.5,5.5 0 0 1 8,13.5 Z");
    public static readonly (string, string?) PenSize = ("M3,6 V3 H6 M10,3 H13 V6 M13,10 V13 H10 M6,13 H3 V10 M6.2,9.8 L9.8,6.2", null);
    public static readonly (string, string?) ViewAngle = ("M3,13 H13 M3,13 L9.5,5.5 M7.5,13 A4.5,4.5 0 0 0 5.95,9.6", null);
    public static readonly (string, string?) Smoothness = ("M2,10 C4,10 4,5 6,5 S8,11 10,11 S12,6 14,6", null);
    public static readonly (string, string?) HoldTime = (Circle + " M8,5.2 V8.2 L10,9.5", null);
    public static readonly (string, string?) Prediction = ("M3,2.5 L9.5,5.3 L6.7,6.4 L5.6,9.2 Z M9.5,10 L11.5,12 L9.5,14 M12.3,10 L14.3,12 L12.3,14", null);
    public static readonly (string, string?) Display = ("M1.5,8 C1.5,8 3.9,3.5 8,3.5 C12.1,3.5 14.5,8 14.5,8 C14.5,8 12.1,12.5 8,12.5 C3.9,12.5 1.5,8 1.5,8 Z M6,8 A2,2 0 1 0 10,8 A2,2 0 1 0 6,8 Z", null);

    public static FrameworkElement Icon((string Stroke, string? Fill) icon, Brush brush, double size = 16, double stroke = 1.5)
    {
        var g = new Grid { Width = size, Height = size };
        var scale = new ScaleTransform(size / 16, size / 16);
        var p = new Path
        {
            Data = Geometry.Parse(icon.Stroke), Stroke = brush, StrokeThickness = stroke, RenderTransform = scale,
            StrokeStartLineCap = PenLineCap.Square, StrokeEndLineCap = PenLineCap.Square, StrokeLineJoin = PenLineJoin.Miter,
        };
        g.Children.Add(p);
        if (icon.Fill != null) g.Children.Add(new Path { Data = Geometry.Parse(icon.Fill), Fill = brush, RenderTransform = scale });
        return g;
    }
}

/// <summary>Outlined pill with a solid bar that fills to the value; the value is printed inside on the right.</summary>
sealed class PillSlider : FrameworkElement
{
    const double Pad = 5, ValueWidth = 78;
    readonly double _min, _max;
    readonly Func<double, string> _format;
    double _value;
    public event Action<double>? ValueChanged;

    public PillSlider(double min, double max, double value, Func<double, string> format)
    {
        _min = min; _max = max; _value = Math.Clamp(value, min, max); _format = format;
        Height = 40; Cursor = Cursors.Hand; Focusable = false;
    }

    double Fraction => _max > _min ? (_value - _min) / (_max - _min) : 0;

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRoundedRectangle(Brushes.Transparent, new Pen(Theme.Line, 1), new Rect(0.5, 0.5, w - 1, h - 1), (h - 1) / 2, (h - 1) / 2);
        double inner = h - 2 * Pad, maxW = w - 2 * Pad - ValueWidth;
        double barW = Math.Max(inner, maxW * Fraction);
        dc.DrawRoundedRectangle(Theme.Ink, null, new Rect(Pad, Pad, barW, inner), inner / 2, inner / 2);
        var ft = new FormattedText(_format(_value), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(Theme.Mono, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal), 13, Theme.Ink,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(ft, new Point(w - 16 - ft.Width, (h - ft.Height) / 2));
    }

    void SetFromX(double x)
    {
        double maxW = ActualWidth - 2 * Pad - ValueWidth;
        double t = Math.Clamp((x - Pad) / maxW, 0, 1);
        double v = _min + t * (_max - _min);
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
    readonly Border _root;
    readonly StackPanel _panel = new() { Margin = new Thickness(44, 44, 44, 48) };

    // live status
    TextBlock? _live, _tiltX, _tiltY, _pressure, _contact, _hover, _eraser;
    Ellipse? _liveDot;
    Border? _meterFill;
    FrameworkElement? _meter;

    public SettingsWindow()
    {
        Title = "Pen Overlay Settings";
        Width = 500;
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
        _root = new Border { Background = Theme.Bg, BorderBrush = Theme.Faint, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(22), Child = scroll };
        Content = _root;
        Build();

        var statusTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        statusTimer.Tick += (_, _) => { if (WindowState != WindowState.Minimized) UpdateStatus(); };
        statusTimer.Start();

        // Save shortly after the last change, so nothing is lost if the process is killed.
        var saveTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); Settings.Save(); };
        Settings.Changed += () => { saveTimer.Stop(); saveTimer.Start(); };

        Closing += (_, e) =>
        {
            Settings.Save();
            e.Cancel = true; WindowState = WindowState.Minimized; // closing just minimizes to the taskbar (ignored on app shutdown)
        };
    }

    void Build()
    {
        _panel.Children.Clear();
        var s = Settings.Current;

        _panel.Children.Add(Header());

        var pen = Group(22);
        Slider(pen, Theme.Opacity, "OPACITY", "How see-through the drawn pen is. Lower lets more of your canvas show through.",
            5, 100, s.Opacity * 100, v => s.Opacity = v / 100, v => $"{v:F0}%");
        Slider(pen, Theme.PenSize, "PEN SIZE", "Scales the drawn pen. 1.0X is the base length of 300 px.",
            0.5, 4, s.Scale, v => s.Scale = v, v => $"{v:F1}X");
        Slider(pen, Theme.ViewAngle, "VIEW ANGLE  /  90° = STRAIGHT DOWN", "The angle you look at the tablet from. 90° is straight down, so an upright pen becomes a dot.",
            20, 90, s.CameraElevation, v => s.CameraElevation = v, v => $"{v:F0}°");

        var track = Group(22);
        Slider(track, Theme.Smoothness, "SMOOTHNESS  /  HIGHER = SMOOTHER", "How much the drawn tilt is smoothed. Closer to 1 is smoother but slower; 0 applies the raw tilt immediately.",
            0, 1, s.Smoothness, v => s.Smoothness = v, v => $"{v:F2}");
        Slider(track, Theme.HoldTime, "HOLD TIME AFTER SIGNAL LOSS", "Keeps the pen visible this long (50-500 ms) after the signal drops, so it does not flicker at the edge of range.",
            50, 500, s.HoldMs, v => s.HoldMs = v, v => $"{v:F0} MS");
        Slider(track, Theme.Prediction, "CURSOR PREDICTION TIME", "Draws the pen where a moving cursor will be this many ms ahead (0-10). Raise it if the pen trails behind.",
            0, 10, s.PredictionMs, v => s.PredictionMs = v, v => $"{v:F1} MS");

        var display = Group(14);
        AddSpaced(display, TitleRow(Theme.Display, "DISPLAY", "Extra marks drawn with the pen, and fixes for tilt that leans the wrong way."));
        var chips = new WrapPanel();
        Chip(chips, "ALWAYS SHOW", s.AlwaysShow, v => s.AlwaysShow = v);
        Chip(chips, "SHADOW", s.ShowShadow, v => s.ShowShadow = v);
        Chip(chips, "PRESSURE RING", s.ShowPressureRing, v => s.ShowPressureRing = v);
        Chip(chips, "FLIP L/R", s.FlipTiltX, v => s.FlipTiltX = v);
        Chip(chips, "FLIP F/B", s.FlipTiltY, v => s.FlipTiltY = v);
        AddSpaced(display, chips);

        _panel.Children.Add(StatusBox());
        UpdateStatus();
    }

    StackPanel Group(double gap)
    {
        var g = new StackPanel { Margin = new Thickness(0, _panel.Children.Count == 0 ? 0 : 36, 0, 0) };
        g.Tag = gap;
        _panel.Children.Add(g);
        return g;
    }

    static void AddSpaced(StackPanel parent, UIElement child)
    {
        if (parent.Children.Count > 0 && child is FrameworkElement fe) fe.Margin = new Thickness(0, (double)(parent.Tag ?? 0.0), 0, 0);
        parent.Children.Add(child);
    }

    // ---- header -----------------------------------------------------------------------------

    FrameworkElement Header()
    {
        var d = new DockPanel { LastChildFill = true, Background = Brushes.Transparent };
        d.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };

        var close = WindowButton(("M4.5,4.5 L11.5,11.5 M11.5,4.5 L4.5,11.5", null), () => Close());
        var min = WindowButton(("M4,8 H12", null), () => WindowState = WindowState.Minimized);
        var reset = PillButton("RESET", () => { Settings.Reset(); Build(); Settings.Save(); });
        DockPanel.SetDock(close, Dock.Right); DockPanel.SetDock(min, Dock.Right); DockPanel.SetDock(reset, Dock.Right);
        min.Margin = new Thickness(20, 0, 10, 0);
        d.Children.Add(close); d.Children.Add(min); d.Children.Add(reset);
        d.Children.Add(Theme.Text("PEN OVERLAY", 13, Theme.Ink, FontWeights.SemiBold));
        return d;
    }

    static FrameworkElement WindowButton((string, string?) icon, Action click)
    {
        var b = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = Theme.Icon(icon, Theme.Ink, 18, 1.3), VerticalAlignment = VerticalAlignment.Center };
        b.MouseLeftButtonDown += (_, e) => e.Handled = true;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return b;
    }

    static FrameworkElement PillButton(string label, Action click)
    {
        var b = new Border
        {
            Background = Theme.Ink, Padding = new Thickness(18, 9, 18, 9), Cursor = Cursors.Hand,
            Child = Theme.Text(label, 13, Theme.Bg, FontWeights.SemiBold), VerticalAlignment = VerticalAlignment.Center,
        };
        Pill(b);
        b.MouseLeftButtonDown += (_, e) => e.Handled = true;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return b;
    }

    /// <summary>Fully rounded ends; WPF draws an ellipse if the radius exceeds half the height.</summary>
    static void Pill(Border b) => b.SizeChanged += (_, e) => b.CornerRadius = new CornerRadius(e.NewSize.Height / 2);

    // ---- rows -------------------------------------------------------------------------------

    static FrameworkElement TitleRow((string, string?) icon, string label, string tip)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Theme.Icon(icon, Theme.Ink));
        var t = Theme.Text(label, 12, Theme.Muted, FontWeights.Medium); t.Margin = new Thickness(10, 0, 10, 0);
        row.Children.Add(t);
        row.Children.Add(Info(tip));
        return row;
    }

    static FrameworkElement Info(string tip)
    {
        var icon = new Grid { Width = 16, Height = 16, Background = Brushes.Transparent, Cursor = Cursors.Help };
        var ring = new Path { Data = Geometry.Parse("M1.3,8 A6.7,6.7 0 1 0 14.7,8 A6.7,6.7 0 1 0 1.3,8 Z"), Stroke = Theme.Muted, StrokeThickness = 1.3 };
        var bar = new Path { Data = Geometry.Parse("M8,7.1 V11.2"), Stroke = Theme.Muted, StrokeThickness = 1.4, StrokeStartLineCap = PenLineCap.Square, StrokeEndLineCap = PenLineCap.Square };
        var dot = new Ellipse { Width = 1.8, Height = 1.8, Fill = Theme.Muted, Margin = new Thickness(7.1, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        icon.Children.Add(ring); icon.Children.Add(bar); icon.Children.Add(dot);
        icon.MouseEnter += (_, _) => { ring.Stroke = bar.Stroke = dot.Fill = Theme.Ink; };
        icon.MouseLeave += (_, _) => { ring.Stroke = bar.Stroke = dot.Fill = Theme.Muted; };

        var text = Theme.Text(tip, 12, Theme.Bg, FontWeights.Medium);
        text.TextWrapping = TextWrapping.Wrap; text.MaxWidth = 276; text.LineHeight = 18;
        icon.ToolTip = new ToolTip
        {
            Content = new Border { Background = Theme.Ink, CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10, 12, 10), Child = text },
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), HasDropShadow = false,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Top, VerticalOffset = -6,
        };
        ToolTipService.SetInitialShowDelay(icon, 0);
        ToolTipService.SetShowDuration(icon, int.MaxValue);
        return icon;
    }

    void Slider(StackPanel group, (string, string?) icon, string label, string tip, double min, double max, double value, Action<double> set, Func<double, string> fmt)
    {
        var item = new StackPanel();
        item.Children.Add(TitleRow(icon, label, tip));
        var slider = new PillSlider(min, max, value, fmt) { Margin = new Thickness(0, 12, 0, 0) };
        slider.ValueChanged += v => { set(v); Settings.NotifyChanged(); };
        item.Children.Add(slider);
        AddSpaced(group, item);
    }

    static void Chip(WrapPanel parent, string label, bool on, Action<bool> set)
    {
        var text = Theme.Text(label, 12, Theme.Ink, FontWeights.Medium);
        var b = new Border { Padding = new Thickness(20, 12, 20, 12), Margin = new Thickness(0, 0, 10, 10), Cursor = Cursors.Hand, Child = text };
        void Paint()
        {
            b.Background = on ? Theme.Ink : Brushes.Transparent;
            b.BorderBrush = on ? Theme.Ink : Theme.Line; b.BorderThickness = new Thickness(1);
            text.Foreground = on ? Theme.Bg : Theme.Ink; text.FontWeight = on ? FontWeights.SemiBold : FontWeights.Medium;
        }
        Paint();
        Pill(b);
        b.MouseLeftButtonUp += (_, _) => { on = !on; Paint(); set(on); Settings.NotifyChanged(); };
        parent.Children.Add(b);
    }

    // ---- pen status ---------------------------------------------------------------------------

    FrameworkElement StatusBox()
    {
        var box = new StackPanel { Margin = new Thickness(0, 36, 0, 0) };
        box.Tag = 16.0;

        var head = new DockPanel();
        _liveDot = new Ellipse { Width = 8, Height = 8, Fill = Theme.Ink, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        _live = Theme.Text("LIVE", 12, Theme.Muted, FontWeights.Medium);
        DockPanel.SetDock(_live, Dock.Right);
        head.Children.Add(_live); head.Children.Add(_liveDot);
        head.Children.Add(Theme.Text("PEN STATUS", 12, Theme.Ink, FontWeights.Bold));
        box.Children.Add(head);
        AddSpaced(box, new Border { Height = 1, Background = Theme.LineSoft });

        _tiltX = StatusRow(box, "TILT X", true);
        _tiltY = StatusRow(box, "TILT Y", true);
        _pressure = StatusRow(box, "PRESSURE", true);
        var meter = new Grid { Height = 4 };
        meter.Children.Add(new Border { Background = Theme.LineSoft, CornerRadius = new CornerRadius(2) });
        _meterFill = new Border { Background = Theme.Ink, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        meter.Children.Add(_meterFill);
        _meter = meter;
        AddSpaced(box, meter);
        _contact = StatusRow(box, "CONTACT", false);
        _hover = StatusRow(box, "HOVER DISTANCE", true);
        _eraser = StatusRow(box, "ERASER", false);
        return box;
    }

    static TextBlock StatusRow(StackPanel box, string label, bool numeric)
    {
        var row = new DockPanel();
        var value = numeric ? Theme.Text("0", 13, Theme.Ink, FontWeights.Medium, Theme.Mono) : Theme.Text("-", 13, Theme.Ink, FontWeights.SemiBold);
        DockPanel.SetDock(value, Dock.Right);
        row.Children.Add(value);
        row.Children.Add(Theme.Text(label, 12, Theme.Muted, FontWeights.Medium));
        AddSpaced(box, row);
        return value;
    }

    void UpdateStatus()
    {
        if (_tiltX == null) return;
        var p = PenState.Shared;
        bool live = p.InRange && Environment.TickCount64 - p.LastReportTick < 500;
        _live!.Text = live ? "LIVE" : "NO PEN";
        _liveDot!.Fill = live ? Theme.Ink : Theme.Faint;
        _tiltX.Text = live ? $"{p.TiltX:F0}°" : "-";
        _tiltY!.Text = live ? $"{p.TiltY:F0}°" : "-";
        double pr = live && p.Tip ? p.Pressure : 0;
        _pressure!.Text = $"{pr:F2}";
        if (_meter != null && _meterFill != null) _meterFill.Width = Math.Max(0, _meter.ActualWidth * pr);
        _contact!.Text = !live ? "OUT OF RANGE" : p.Tip ? "TOUCHING" : "HOVERING";
        _hover!.Text = live && !p.Tip ? $"{p.Hover:F2}" : "0";
        _eraser!.Text = live && p.Eraser ? "ON" : "OFF";
    }

    /// <summary>Renders the window off-screen to a PNG (for checking the look without a screen capture).</summary>
    public static void Snapshot(string file)
    {
        var w = new SettingsWindow { Left = -5000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
        w.Show();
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
