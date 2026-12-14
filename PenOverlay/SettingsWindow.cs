using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;

namespace PenOverlay;

/// <summary>Colours, fonts and icons of the settings window (Figma: "Settings window / Mono dark").</summary>
static class Ui
{
    public static readonly IBrush Bg = B("#141414"), Ink = B("#F4F4F4"), Line = B("#333333"), Muted = B("#7A7A7A"), Faint = B("#262626"), Error = B("#E8544A");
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

    static readonly IPen KnobPen = new ImmutablePen((IImmutableBrush)Ui.Ink, 1.5);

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

/// <summary>Settings window in the "Mono dark" style; every change is applied to the overlay immediately.</summary>
sealed class SettingsWindow : Window
{
    const double LeftW = 360, Gap = 40, RightW = 438, PadX = 30, PadY = 24, CanvasH = 340, TipY = 250, MenuW = 222;
    readonly Border _root;
    readonly Panel _overlay; // holds the hamburger menu above the page; a click outside the menu closes it

    enum Page { Main, Advanced, About }
    Page _page = Page.Main;
    double _mainHeight;
    Border? _menuButton;
    Control? _updateButton, _aboutUpdate;
    TextBlock? _updateLabel, _aboutUpdateLabel, _aboutStatus, _checkStatus, _aboutTablet;
    readonly StackPanel _panel = new() { Margin = new Thickness(PadX, PadY, PadX, PadY) };

    // live status
    TextBlock? _live, _tiltX, _tiltY, _pressure, _contact, _hover, _eraser, _previewTilt;
    Ellipse? _liveDot;
    Border? _meterFill;
    Control? _meter;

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
        CanResize = false;
        WindowDecorations = WindowDecorations.None;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var scroll = new ScrollViewer { Content = _panel, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        _root = new Border { Background = Ui.Bg, BorderBrush = Ui.Faint, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Child = scroll, ClipToBounds = true };
        _overlay = new Panel { IsVisible = false, Background = Brushes.Transparent, Cursor = Ui.Arrow };
        _overlay.PointerPressed += (_, e) => { if (e.Source == _overlay) { CloseMenu(); e.Handled = true; } };
        var layers = new Panel();
        layers.Children.Add(_root); layers.Children.Add(_overlay);
        Content = layers;
        Opened += (_, _) => { if (Screens.ScreenFromWindow(this) is { } sc) scroll.MaxHeight = sc.WorkingArea.Height / sc.Scaling - 40; };

        // Drag the window from any empty spot. Every interactive control sets its own Cursor, so a press
        // whose source has a Cursor somewhere up the tree is left alone.
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            for (var n = e.Source as Visual; n != null && n != this; n = n.GetVisualParent())
                if (n is InputElement ie && ie.Cursor != null) return;
            Focus(); // takes focus off a number being typed, which applies it
            BeginMoveDrag(e);
        }, RoutingStrategies.Tunnel);

        Build();

        // Status and preview follow the pen at about 30 fps while the window is on screen.
        var liveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        liveTimer.Tick += (_, _) => { if (IsVisible && WindowState != WindowState.Minimized) UpdateLive(); };
        liveTimer.Start();

        // Save shortly after the last change, so nothing is lost if the process is killed.
        var saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); Settings.Save(); };
        Settings.Changed += () => Dispatcher.UIThread.Post(() => { saveTimer.Stop(); saveTimer.Start(); });

        // Esc closes the menu, then leaves a sub-page, then hides the window (the app keeps running in the tray).
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || e.Handled) return;
            e.Handled = true;
            if (_overlay.IsVisible) CloseMenu();
            else if (_page != Page.Main) ShowPage(Page.Main);
            else { Settings.Save(); Hide(); }
        };

        UpdateChecker.Changed += () => Dispatcher.UIThread.Post(RefreshUpdate);

        Closing += (_, e) =>
        {
            Settings.Save();
            if (e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown) return;
            // X (or Alt+F4) sends the window to the tray like Esc: gone from the taskbar, the pen keeps
            // running. Quit is in the tray menu.
            e.Cancel = true; Hide();
        };
    }

    void ShowPage(Page page)
    {
        if (_page == Page.Main) _mainHeight = _panel.Bounds.Height; // sub-pages keep the window this tall
        _page = page;
        Build();
    }

    void Build()
    {
        CloseMenu();
        _panel.Children.Clear();
        _previewKey = "";
        _live = _tiltX = _tiltY = _pressure = _contact = _hover = _eraser = _previewTilt = null;
        _liveDot = null; _meterFill = null; _meter = null; _preview = null;
        _menuButton = null; _updateButton = _aboutUpdate = null;
        _updateLabel = _aboutUpdateLabel = _aboutStatus = _checkStatus = _aboutTablet = null;
        _panel.MinHeight = _page == Page.Main ? 0 : _mainHeight;

        if (_page == Page.Advanced) BuildAdvanced();
        else if (_page == Page.About) BuildAbout();
        else BuildMain();
        RefreshUpdate();
        UpdateLive();
    }

    (StackPanel Left, StackPanel Right) Body()
    {
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions($"{LeftW},{Gap},{RightW}") };
        var left = new StackPanel(); var right = new StackPanel();
        Grid.SetColumn(right, 2);
        body.Children.Add(left); body.Children.Add(right);
        _panel.Children.Add(body);
        return (left, right);
    }

    void BuildMain()
    {
        var s = Settings.Current;
        _panel.Children.Add(Header());

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions($"{LeftW},{Gap},{RightW}") };
        var left = new StackPanel(); var right = new StackPanel();
        Grid.SetColumn(right, 2);
        body.Children.Add(left); body.Children.Add(right);
        _panel.Children.Add(body);

        // ---- left: preview and pen status
        left.Children.Add(PreviewSection());
        left.Children.Add(StatusSection());

        // ---- right: sliders and display options
        var pen = Section(right, 22, top: false);
        Slider(pen, Ui.Opacity, "OPACITY", "How see-through the drawn pen is. Lower lets more of your canvas show through.",
            5, 100, 1, s.Opacity * 100, v => s.Opacity = v / 100, v => $"{v:F0}%", v => $"{v:F0}");
        Slider(pen, Ui.PenSize, "PEN SIZE", "Scales the drawn pen. 1.0X is the base length of 300 px.",
            0.5, 4, 0.1, s.Scale, v => s.Scale = v, v => $"{v:F1}X", v => $"{v:F1}");
        Slider(pen, Ui.ViewAngle, "VIEW ANGLE  /  90° = STRAIGHT DOWN", "The angle you look at the tablet from. 90° is straight down, so an upright pen becomes a dot.",
            20, 90, 1, s.CameraElevation, v => s.CameraElevation = v, v => $"{v:F0}°", v => $"{v:F0}");

        var track = Section(right, 22, top: true);
        Slider(track, Ui.Smoothness, "SMOOTHNESS", "How much the drawn tilt is smoothed. Closer to 1 is smoother but slower; 0 applies the raw tilt immediately.",
            0, 1, 0.01, s.Smoothness, v => s.Smoothness = v, v => $"{v:F2}", v => $"{v:F2}");
        Slider(track, Ui.HoldTime, "HOLD TIME AFTER SIGNAL LOSS", "Keeps the pen visible this long (50-500 ms) after the signal drops, so it does not flicker at the edge of range.",
            50, 500, 10, s.HoldMs, v => s.HoldMs = v, v => $"{v:F0} MS", v => $"{v:F0}");
        Slider(track, Ui.Prediction, "CURSOR PREDICTION TIME", "Draws the pen where a moving cursor will be this many ms ahead (0-10). Raise it if the pen trails behind.",
            0, 10, 0.1, s.PredictionMs, v => s.PredictionMs = v, v => $"{v:F1} MS", v => $"{v:F1}", v => $"{v:F0} MS");

        var display = Section(right, 14, top: false);
        AddSpaced(display, TitleRow(Ui.Display, "DISPLAY", "Extra marks drawn with the pen, and fixes for tilt that leans the wrong way."));
        var chips = new WrapPanel { Margin = new Thickness(0, 0, -10, -10) };
        Chip(chips, "ALWAYS SHOW", s.AlwaysShow, v => s.AlwaysShow = v);
        Chip(chips, "SHADOW", s.ShowShadow, v => s.ShowShadow = v);
        Chip(chips, "PRESSURE RING", s.ShowPressureRing, v => s.ShowPressureRing = v);
        Chip(chips, "FLIP L/R", s.FlipTiltX, v => s.FlipTiltX = v);
        Chip(chips, "FLIP F/B", s.FlipTiltY, v => s.FlipTiltY = v);
        AddSpaced(display, chips);
    }

    /// <summary>A settings group: 24 px above, 28 px below, optional hairline on top; children <paramref name="gap"/> apart.</summary>
    static StackPanel Section(Panel parent, double gap, bool top)
    {
        var g = new StackPanel { Tag = gap };
        parent.Children.Add(Ui.Hairline(g, top: top, padding: new Thickness(0, 24, 0, 28)));
        return g;
    }

    static void AddSpaced(StackPanel parent, Control child)
    {
        if (parent.Children.Count > 0) child.Margin = new Thickness(child.Margin.Left, (double)(parent.Tag ?? 0.0), child.Margin.Right, child.Margin.Bottom);
        parent.Children.Add(child);
    }

    // ---- header -----------------------------------------------------------------------------

    /// <summary>Main page: title, [UPDATE x.y.z], menu, minimize, close. Sub-pages: back + page name instead.</summary>
    Control Header(string? subPage = null)
    {
        var d = new DockPanel { LastChildFill = true, Background = Brushes.Transparent, Height = 34 };

        var close = WindowButton(("M5,5 L13,13 M13,5 L5,13", null), () => Close());
        var min = WindowButton(("M4.5,9 H13.5", null), () => WindowState = WindowState.Minimized);
        DockPanel.SetDock(close, Dock.Right); DockPanel.SetDock(min, Dock.Right);
        min.Margin = new Thickness(24, 0, 10, 0);
        d.Children.Add(close); d.Children.Add(min);
        if (subPage == null)
        {
            _menuButton = MenuButton();
            _updateButton = UpdateButton(out _updateLabel);
            _updateButton.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(_menuButton, Dock.Right); DockPanel.SetDock(_updateButton, Dock.Right);
            d.Children.Add(_menuButton); d.Children.Add(_updateButton);
            d.Children.Add(Ui.Text("GHOST PEN", 16, Ui.Ink, FontWeight.Medium));
        }
        else
        {
            var back = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Background = Brushes.Transparent };
            back.Children.Add(Ui.Icon(Ui.Back, Ui.Ink, 18, 1.35));
            back.Children.Add(Ui.Text(subPage, 16, Ui.Ink, FontWeight.Medium));
            var hit = new Border { Child = back, Cursor = Ui.Hand, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Left };
            d.Children.Add(Clickable(hit, () => ShowPage(Page.Main)));
        }
        return Ui.Hairline(d, bottom: true, padding: new Thickness(0, 0, 0, 17)); // Figma: 16 + the line
    }

    Border MenuButton()
    {
        var b = new Border { Width = 34, Height = 34, BorderThickness = new Thickness(1), Cursor = Ui.Hand, VerticalAlignment = VerticalAlignment.Center };
        Clickable(b, () => { if (_overlay.IsVisible) CloseMenu(); else OpenMenu(); });
        PaintMenuButton(b, false);
        return b;
    }

    static void PaintMenuButton(Border b, bool open)
    {
        b.Background = open ? Ui.Ink : Brushes.Transparent;
        b.BorderBrush = open ? Ui.Ink : Ui.Line;
        var icon = Ui.Icon(Ui.Menu, open ? Ui.Bg : Ui.Ink, 18, 1.35);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        b.Child = icon;
    }

    /// <summary>"● UPDATE 0.2.0 ↗" (Figma: Mono / Update button). Shown only when GitHub has a newer release.</summary>
    static Control UpdateButton(out TextBlock label)
    {
        var dot = new Ellipse { Width = 6, Height = 6, VerticalAlignment = VerticalAlignment.Center };
        var text = Ui.Text("UPDATE", 12, Ui.Ink, FontWeight.SemiBold);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        var b = new Border
        {
            Height = 34, Padding = new Thickness(12, 0, 12, 0), BorderThickness = new Thickness(1), Cursor = Ui.Hand,
            Child = row, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, IsVisible = false,
        };
        void Paint(bool hover)
        {
            var fg = hover ? Ui.Bg : Ui.Ink;
            b.Background = hover ? Ui.Ink : Brushes.Transparent; b.BorderBrush = hover ? Ui.Ink : Ui.Line;
            dot.Fill = fg; text.Foreground = fg;
            row.Children.Clear(); row.Children.Add(dot); row.Children.Add(text); row.Children.Add(Ui.Icon(Ui.External, fg, 12, 1.8));
        }
        Paint(false);
        b.PointerEntered += (_, _) => Paint(true);
        b.PointerExited += (_, _) => Paint(false);
        Clickable(b, () => Shell.Open(UpdateChecker.ReleasesUrl));
        label = text;
        return b;
    }

    // ---- menu ---------------------------------------------------------------------------------

    void OpenMenu()
    {
        if (_menuButton == null) return;
        var corner = _menuButton.TranslatePoint(new Point(_menuButton.Bounds.Width, _menuButton.Bounds.Height), _root) ?? default;
        var items = new StackPanel();
        items.Children.Add(MenuItem("RESET", "DEFAULTS", false, () => { Settings.Reset(); Build(); Settings.Save(); }));
        items.Children.Add(MenuItem("ADVANCED", null, true, () => ShowPage(Page.Advanced)));
        items.Children.Add(MenuItem("ABOUT", null, true, () => ShowPage(Page.About)));
        items.Children.Add(new Border { Height = 1, Background = Ui.Line, Margin = new Thickness(0, 6, 0, 6) });
        items.Children.Add(MenuItem("QUIT", "CLOSES THE APP", false, () => (Application.Current as App)?.Quit()));
        var menu = new Border
        {
            Width = MenuW, Background = Ui.Bg, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), Padding = new Thickness(6),
            BoxShadow = BoxShadows.Parse("0 12 32 0 #99000000"), Child = items,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(corner.X - MenuW, corner.Y + 8, 0, 0),
        };
        _overlay.Children.Clear();
        _overlay.Children.Add(menu);
        _overlay.IsVisible = true;
        PaintMenuButton(_menuButton, true);
    }

    void CloseMenu()
    {
        if (!_overlay.IsVisible) return;
        _overlay.IsVisible = false;
        _overlay.Children.Clear();
        if (_menuButton != null) PaintMenuButton(_menuButton, false);
    }

    /// <summary>Figma: Mono / Menu item. 36 tall, hint text or a chevron on the right, grey on hover.</summary>
    Control MenuItem(string label, string? hint, bool opensPage, Action click)
    {
        var d = new DockPanel();
        if (opensPage) { var c = Ui.Icon(Ui.Chevron, Ui.Muted, 16, 1.35); DockPanel.SetDock(c, Dock.Right); d.Children.Add(c); }
        else if (hint != null) { var h = Ui.Caption(hint); DockPanel.SetDock(h, Dock.Right); d.Children.Add(h); }
        d.Children.Add(Ui.Label(label));
        var b = new Border { Height = 36, Padding = new Thickness(12, 0, 10, 0), Background = Brushes.Transparent, Cursor = Ui.Hand, Child = d };
        b.PointerEntered += (_, _) => b.Background = Ui.Faint;
        b.PointerExited += (_, _) => b.Background = Brushes.Transparent;
        return Clickable(b, () => { CloseMenu(); click(); });
    }

    static Control Clickable(Border b, Action click)
    {
        b.PointerPressed += (_, e) => e.Handled = true;
        b.PointerReleased += (_, e) => { e.Handled = true; if (b.IsPointerOver) click(); };
        return b;
    }

    static Control WindowButton((string, string?) icon, Action click) =>
        Clickable(new Border { Background = Brushes.Transparent, Cursor = Ui.Hand, Child = Ui.Icon(icon, Ui.Ink, 18, 1.35), VerticalAlignment = VerticalAlignment.Center }, click);

    static Control SolidButton(string label, Action click) =>
        Clickable(new Border
        {
            Background = Ui.Ink, Padding = new Thickness(18, 9, 18, 9), Cursor = Ui.Hand,
            Child = Ui.Button(label, Ui.Bg), VerticalAlignment = VerticalAlignment.Center,
        }, click);

    // ---- rows -------------------------------------------------------------------------------

    static Control TitleRow((string, string?) icon, string label, string tip)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        row.Children.Add(Ui.Icon(icon, Ui.Ink));
        var t = Ui.Label(label); t.Margin = new Thickness(10, 0, 10, 0);
        row.Children.Add(t);
        row.Children.Add(Info(tip));
        return row;
    }

    static Control Info(string tip)
    {
        var icon = new Panel { Width = 16, Height = 16, Background = Brushes.Transparent, Cursor = Ui.Help, VerticalAlignment = VerticalAlignment.Center };
        var ring = new Path { Data = Geometry.Parse("M1.3,8 A6.7,6.7 0 1 0 14.7,8 A6.7,6.7 0 1 0 1.3,8 Z"), Stroke = Ui.Muted, StrokeThickness = 1.37 };
        var bar = new Path { Data = Geometry.Parse("M8,7.1 V11.2"), Stroke = Ui.Muted, StrokeThickness = 1.49, StrokeLineCap = PenLineCap.Square };
        var dot = new Ellipse { Width = 1.8, Height = 1.8, Fill = Ui.Muted, Margin = new Thickness(7.1, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        icon.Children.Add(ring); icon.Children.Add(bar); icon.Children.Add(dot);
        icon.PointerPressed += (_, e) => e.Handled = true;
        icon.PointerEntered += (_, _) => { ring.Stroke = bar.Stroke = dot.Fill = Ui.Ink; };
        icon.PointerExited += (_, _) => { ring.Stroke = bar.Stroke = dot.Fill = Ui.Muted; };

        var text = new TextBlock
        {
            Text = tip, FontFamily = Ui.Sans, FontSize = 12, FontWeight = FontWeight.Medium, Foreground = Ui.Bg, // Mono/Tooltip
            TextWrapping = TextWrapping.Wrap, MaxWidth = 276, LineHeight = 18,
        };
        var tt = new ToolTip
        {
            Content = new Border { Background = Ui.Ink, CornerRadius = new CornerRadius(2), Padding = new Thickness(12, 10, 12, 10), Child = text },
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), MaxWidth = 400,
        };
        ToolTip.SetTip(icon, tt);
        ToolTip.SetPlacement(icon, PlacementMode.Top);
        ToolTip.SetVerticalOffset(icon, -8);
        ToolTip.SetShowDelay(icon, 0);
        return icon;
    }

    void Slider(StackPanel group, (string, string?) icon, string label, string tip, double min, double max, double step, double value,
        Action<double> set, Func<double, string> show, Func<double, string> edit, Func<double, string>? rangeFmt = null)
    {
        var item = new StackPanel();
        item.Children.Add(TitleRow(icon, label, tip));

        // Track row: rail on the left, number box on the right, 8 px apart.
        var row = new Grid { Margin = new Thickness(0, 8, 0, 0), ColumnDefinitions = new ColumnDefinitions("*,8,Auto") };
        var rail = new LineSlider(min, max, value);
        var input = new NumberInput(min, max, step, value, show, edit);
        Grid.SetColumn(input, 2);
        row.Children.Add(rail); row.Children.Add(input);
        rail.ValueChanged += v => { input.Set(v); set(v); Settings.NotifyChanged(); };
        input.Committed += v => { rail.Set(v); set(v); Settings.NotifyChanged(); };
        item.Children.Add(row);

        // Range under the rail (Figma: the range row is 318 wide).
        var range = new DockPanel { Margin = new Thickness(0, 8, 120, 0) };
        rangeFmt ??= show;
        var maxText = Ui.Caption(rangeFmt(max)); DockPanel.SetDock(maxText, Dock.Right);
        range.Children.Add(maxText);
        range.Children.Add(Ui.Caption(rangeFmt(min)));
        item.Children.Add(range);
        AddSpaced(group, item);
    }

    /// <summary>Figma: Mono / Toggle chip. Returns the box and a painter for the on/off look.</summary>
    static (Border Box, Action<bool> Paint) ChipBox(string label)
    {
        var text = Ui.Label(label);
        var b = new Border { Padding = new Thickness(16, 10, 16, 10), Margin = new Thickness(0, 0, 10, 10), Cursor = Ui.Hand, Child = text, BorderThickness = new Thickness(1) };
        void Paint(bool on)
        {
            b.Background = on ? Ui.Ink : Brushes.Transparent;
            b.BorderBrush = on ? Ui.Ink : Ui.Line;
            text.Foreground = on ? Ui.Bg : Ui.Ink; text.FontWeight = on ? FontWeight.SemiBold : FontWeight.Medium;
        }
        return (b, Paint);
    }

    static WrapPanel Chips() => new() { Margin = new Thickness(0, 0, -10, -10) };

    static void Chip(WrapPanel parent, string label, bool on, Action<bool> set)
    {
        var (b, paint) = ChipBox(label);
        paint(on);
        Clickable(b, () => { on = !on; paint(on); set(on); Settings.NotifyChanged(); });
        parent.Children.Add(b);
    }

    /// <summary>Chips where exactly one is on.</summary>
    static void Choice(WrapPanel parent, (string Label, string Value)[] options, string current, Action<string> set)
    {
        var painters = new System.Collections.Generic.List<(string Value, Action<bool> Paint)>();
        foreach (var (label, value) in options)
        {
            var (b, paint) = ChipBox(label);
            painters.Add((value, paint));
            Clickable(b, () => { foreach (var p in painters) p.Paint(p.Value == value); set(value); Settings.NotifyChanged(); });
            parent.Children.Add(b);
        }
        foreach (var p in painters) p.Paint(p.Value == current);
    }

    /// <summary>An outlined chip that does something instead of toggling (OPEN LOG, CHECK NOW, ...).</summary>
    static void ActionChip(WrapPanel parent, string label, Action click)
    {
        var (b, paint) = ChipBox(label);
        paint(false);
        b.PointerEntered += (_, _) => b.BorderBrush = Ui.Ink;
        b.PointerExited += (_, _) => b.BorderBrush = Ui.Line;
        Clickable(b, click);
        parent.Children.Add(b);
    }

    // ---- advanced and about -------------------------------------------------------------------

    /// <summary>Left column of a sub-page: big title and a paragraph, 14 px apart (Figma: "Left").</summary>
    static StackPanel PageIntro(StackPanel left, string title, string text)
    {
        var col = new StackPanel { Tag = 14.0, Margin = new Thickness(0, 24, 0, 0) };
        var t = Ui.Text(title, 28, Ui.Ink, FontWeight.SemiBold); t.LetterSpacing = 0; t.LineHeight = 35;
        col.Children.Add(t);
        AddSpaced(col, Ui.Para(text, Ui.Muted));
        left.Children.Add(col);
        return col;
    }

    static StackPanel TextSection(StackPanel right, string label, string? caption, bool top)
    {
        var sec = Section(right, 14, top);
        AddSpaced(sec, Ui.Label(label));
        if (caption != null) AddSpaced(sec, Ui.Para(caption, Ui.Muted, 18));
        return sec;
    }

    void BuildAdvanced()
    {
        var s = Settings.Current;
        _panel.Children.Add(Header("ADVANCED"));
        var (left, right) = Body();
        PageIntro(left, "Advanced", "Settings most people never need. Changes apply right away and are kept in settings.json next to the app.");

        var startup = TextSection(right, "STARTUP", "What Ghost Pen does when you sign in to Windows. Pick one.", top: false);
        var startChips = Chips();
        Choice(startChips, new[] { ("DO NOTHING", "none"), ("OPEN SETTINGS", "settings"), ("RUN IN TRAY", "tray") }, s.Startup,
            v => { s.Startup = v; StartupEntry.Apply(v); });
        AddSpaced(startup, startChips);

        var updates = TextSection(right, "UPDATES", "Looks for a new release on GitHub when Ghost Pen starts and once a day. It only reads the latest version number; nothing about you is sent.", top: true);
        var updChips = Chips();
        Chip(updChips, "CHECK FOR UPDATES", s.CheckUpdates, v => { s.CheckUpdates = v; if (v) _ = UpdateChecker.CheckAsync(); });
        ActionChip(updChips, "CHECK NOW", () => _ = UpdateChecker.CheckAsync());
        AddSpaced(updates, updChips);
        _checkStatus = Ui.Para("", Ui.Muted, 18);
        AddSpaced(updates, _checkStatus);

        var diag = TextSection(right, "DIAGNOSTICS", "Writes frame timing and pen report rates to the log once a second.", top: true);
        var diagChips = Chips();
        Chip(diagChips, "LOG PERFORMANCE", s.LogPerformance, v => { s.LogPerformance = v; Stats.On = v; });
        ActionChip(diagChips, "OPEN LOG", () => Shell.Open(Log.PathName));
        ActionChip(diagChips, "OPEN SETTINGS FOLDER", () => Shell.Open(AppContext.BaseDirectory));
        AddSpaced(diag, diagChips);
    }

    void BuildAbout()
    {
        _panel.Children.Add(Header("ABOUT"));
        var (left, right) = Body();
        var intro = new StackPanel { Tag = 14.0, Margin = new Thickness(0, 24, 0, 0) };
        var title = Ui.Text("Ghost Pen", 28, Ui.Ink, FontWeight.SemiBold); title.LetterSpacing = 0; title.LineHeight = 35;
        intro.Children.Add(title);
        AddSpaced(intro, Ui.Caption("VERSION " + UpdateChecker.CurrentText));
        _aboutStatus = Ui.Para("", Ui.Muted);
        AddSpaced(intro, _aboutStatus);
        _aboutUpdate = UpdateButton(out _aboutUpdateLabel);
        AddSpaced(intro, _aboutUpdate);
        AddSpaced(intro, Ui.Para("Shows a virtual pen at the cursor that follows your pen’s tilt and pressure, for pen tablets without a screen.", Ui.Muted));
        left.Children.Add(intro);

        var pc = Section(right, 0, top: false);
        var head = Ui.Text("THIS COMPUTER", 12, Ui.Ink, FontWeight.Bold); head.Margin = new Thickness(0, 0, 0, 2);
        pc.Children.Add(head);
        _aboutTablet = StatusRow(pc, "TABLET");
        StatusRow(pc, "PEN INPUT").Text = "RAW INPUT (HID)";
        var display = StatusRow(pc, "DISPLAY");
        if (Screens.Primary is { } scr) display.Text = $"{scr.Bounds.Width} × {scr.Bounds.Height} @ {scr.Scaling * 100:F0}%";
        StatusRow(pc, "RUNTIME").Text = $".NET {Environment.Version.Major}";

        var links = TextSection(right, "LINKS", null, top: true);
        var linkChips = Chips();
        ActionChip(linkChips, "GITHUB", () => Shell.Open(UpdateChecker.RepoUrl));
        ActionChip(linkChips, "OPEN LOG", () => Shell.Open(Log.PathName));
        ActionChip(linkChips, "REPORT A PROBLEM", () => Shell.Open(UpdateChecker.IssuesUrl));
        AddSpaced(links, linkChips);

        TextSection(right, "FONTS", "SUIT and JetBrains Mono (both SIL OFL 1.1) when installed; otherwise Segoe UI and Consolas.", top: true);
    }

    /// <summary>Puts the update state into whatever page is showing.</summary>
    void RefreshUpdate()
    {
        bool avail = UpdateChecker.UpdateAvailable;
        string label = "UPDATE " + UpdateChecker.LatestText;
        if (_updateButton != null) { _updateButton.IsVisible = avail; _updateLabel!.Text = label; }
        if (_aboutUpdate != null) { _aboutUpdate.IsVisible = avail; _aboutUpdateLabel!.Text = label; }
        if (_aboutStatus != null)
            _aboutStatus.Text = avail ? $"Version {UpdateChecker.LatestText} is out. The button opens the download page."
                : UpdateChecker.LastChecked != null ? "You have the latest version."
                : UpdateChecker.Checking ? "Checking for updates…"
                : UpdateChecker.Failed ? "Couldn't reach GitHub to check for updates."
                : !Settings.Current.CheckUpdates ? "Update checks are off (Advanced)."
                : "Checking for updates…";
        if (_checkStatus != null)
        {
            string t = UpdateChecker.Checking ? "Checking…"
                : UpdateChecker.Failed ? "Couldn't reach GitHub. Try again later."
                : avail ? $"Version {UpdateChecker.LatestText} is available. Use the UPDATE button at the top of the main page."
                : UpdateChecker.LastChecked is DateTime at ? $"You have the latest version. Checked at {at:HH:mm}."
                : "";
            _checkStatus.Text = t; _checkStatus.IsVisible = t != "";
        }
    }

    // ---- preview ------------------------------------------------------------------------------

    Control PreviewSection()
    {
        var sec = new StackPanel { Tag = 14.0 };
        sec.Children.Add(TitleRow(Ui.Preview, "PREVIEW", "Live view of the pen as it will be drawn, using your current tilt and settings."));

        var canvas = new Panel { Width = LeftW, Height = CanvasH, ClipToBounds = true, Background = Ui.Bg };
        canvas.Children.Add(new Border { Height = 1, Background = Ui.Faint, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, TipY, 0, 0) });
        canvas.Children.Add(new Border { Width = 1, Background = Ui.Faint, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(LeftW / 2, 0, 0, 0) });
        _preview = new Image { Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        canvas.Children.Add(_preview);
        _previewTilt = Ui.Value("");
        _previewTilt.HorizontalAlignment = HorizontalAlignment.Left; _previewTilt.VerticalAlignment = VerticalAlignment.Bottom;
        _previewTilt.Margin = new Thickness(14, 0, 0, 14);
        canvas.Children.Add(_previewTilt);
        canvas.Children.Add(new Border { BorderBrush = Ui.Line, BorderThickness = new Thickness(1) });
        AddSpaced(sec, canvas);
        return new Border { Padding = new Thickness(0, 24, 0, 28), Child = sec };
    }

    /// <summary>Draws the pen with the overlay's own renderer, so the preview matches what appears at the cursor.</summary>
    void RenderPreview(double tx, double ty, double pressure, bool eraser)
    {
        if (_preview == null) return;
        var cfg = Settings.Current;
        double k = RenderScaling;
        int w = (int)Math.Round(LeftW * k), h = (int)Math.Round(CanvasH * k);
        double len = Math.Min(230, 150 * cfg.Scale) * k, scale = len / Overlay.PenLength;
        string key = $"{tx:F2}|{ty:F2}|{pressure:F2}|{eraser}|{cfg.Scale}|{cfg.CameraElevation}|{cfg.ShowShadow}|{cfg.ShowPressureRing}|{cfg.Opacity}|{w}";
        if (key == _previewKey && _preview.Source == _previewBmp) return;
        _previewKey = key;

        if (_previewBmp == null || _previewBmp.PixelSize.Width != w || _previewBmp.PixelSize.Height != h)
            _previewBmp = new WriteableBitmap(new PixelSize(w, h), new Vector(96 * k, 96 * k), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var fb = _previewBmp.Lock())
        using (var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul), fb.Address, fb.RowBytes))
        {
            surface.Canvas.Clear(SKColors.Transparent);
            PenPainter.Paint(surface.Canvas, w / 2f, (float)(TipY * k), tx, ty, pressure, 0, eraser, cfg, scale, len, k);
            surface.Canvas.Flush();
        }
        // Build() (e.g. after RESET) makes a new Image, so always (re)attach the bitmap; a new Source also redraws it.
        _preview.Source = null;
        _preview.Source = _previewBmp;
        _preview.Opacity = Math.Clamp(cfg.Opacity, 0, 1);
    }

    // ---- pen status ---------------------------------------------------------------------------

    Control StatusSection()
    {
        var box = new StackPanel();

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        _liveDot = new Ellipse { Width = 8, Height = 8, Fill = Ui.Ink, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        _live = Ui.Label("NO CONNECTION");
        DockPanel.SetDock(_live, Dock.Right); DockPanel.SetDock(_liveDot, Dock.Left);
        head.Children.Add(_live); head.Children.Add(_liveDot);
        head.Children.Add(Ui.Text("PEN STATUS", 12, Ui.Ink, FontWeight.Bold));
        box.Children.Add(head);

        _tiltX = StatusRow(box, "TILT X");
        _tiltY = StatusRow(box, "TILT Y");
        _pressure = StatusRow(box, "PRESSURE", bottomPad: 6);
        var meter = new Panel { Height = 2, Margin = new Thickness(0, 0, 0, 12) };
        meter.Children.Add(new Border { Background = Ui.Line });
        _meterFill = new Border { Background = Ui.Ink, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        meter.Children.Add(_meterFill);
        _meter = meter;
        box.Children.Add(meter);
        _contact = StatusRow(box, "CONTACT");
        _hover = StatusRow(box, "HOVER DISTANCE");
        _eraser = StatusRow(box, "ERASER");
        return Ui.Hairline(box, top: true, padding: new Thickness(0, 24, 0, 0));
    }

    static TextBlock StatusRow(StackPanel box, string label, double bottomPad = 10)
    {
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, bottomPad) };
        var value = Ui.Button("-", Ui.Ink);
        DockPanel.SetDock(value, Dock.Right);
        row.Children.Add(value);
        row.Children.Add(Ui.Label(label));
        box.Children.Add(row);
        return value;
    }

    void UpdateLive()
    {
        var p = PenState.Shared;
        var cfg = Settings.Current;
        if (_tiltX == null)
        {
            if (_aboutTablet == null) return;
            if (Environment.TickCount64 >= _nextDeviceCheck)
            {
                _nextDeviceCheck = Environment.TickCount64 + 2000;
                try { _deviceName = TabletInfo.Find(p); } catch { _deviceName = null; }
            }
            _aboutTablet.Text = (_deviceName ?? "Not found").ToUpperInvariant();
            return;
        }
        // Same rule as the overlay: the pen counts as gone once reports stop for the hold time.
        bool live = p.InRange && Environment.TickCount64 - p.LastReportTick < Math.Clamp(cfg.HoldMs, 50, 500);
        // Tablet name on the right of the header; looked up every 2 s (cheap, names are cached).
        if (Environment.TickCount64 >= _nextDeviceCheck)
        {
            _nextDeviceCheck = Environment.TickCount64 + 2000;
            try { _deviceName = TabletInfo.Find(p); } catch (Exception e) { _deviceName = null; Log.Write("Tablet lookup failed: " + e.Message); }
        }
        _live!.Text = (_deviceName ?? "No Connection").ToUpperInvariant();
        _liveDot!.Fill = live ? Ui.Ink : Ui.Faint;
        _tiltX.Text = live ? $"{p.TiltX:F0}°" : "-";
        _tiltY!.Text = live ? $"{p.TiltY:F0}°" : "-";
        double pr = live && p.Tip ? p.Pressure : 0;
        _pressure!.Text = $"{pr:F2}";
        if (_meter != null && _meterFill != null) _meterFill.Width = Math.Max(0, _meter.Bounds.Width * pr);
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

    /// <summary>
    /// Shows the window in the top-right corner for about 1.5 s (so live timers run), saves it as a PNG, then
    /// calls <paramref name="done"/>. Diagnostics: GHOSTPEN_FAKEPEN=1 (a pen hovering with changing tilt),
    /// GHOSTPEN_RESET=1 (the same rebuild RESET does), GHOSTPEN_PAGE=advanced|about|menu (what to show),
    /// GHOSTPEN_FAKE_VERSION=0.0.1 (check GitHub as if this were an old version, to show the update button).
    /// </summary>
    public static void Snapshot(string file, Action done)
    {
        var w = new SettingsWindow { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
        DispatcherTimer? fake = null;
        if (Environment.GetEnvironmentVariable("GHOSTPEN_FAKEPEN") == "1")
        {
            var ps = PenState.Shared; var t0 = Environment.TickCount64;
            fake = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(5) };
            fake.Tick += (_, _) =>
            {
                double t = (Environment.TickCount64 - t0) / 1000.0;
                ps.InRange = true; ps.HasTilt = true; ps.TiltX = 30 * Math.Sin(t); ps.TiltY = -15; ps.LastReportTick = Environment.TickCount64;
            };
            fake.Start();
        }
        w.Opened += (_, _) =>
        {
            if (w.Screens.ScreenFromWindow(w) is { } sc)
                w.Position = new PixelPoint(sc.WorkingArea.Right - (int)(w.Width * sc.Scaling) - 10, sc.WorkingArea.Y + 10);
            if (Environment.GetEnvironmentVariable("GHOSTPEN_RESET") == "1") w.Build();
            string page = Environment.GetEnvironmentVariable("GHOSTPEN_PAGE") ?? "";
            bool slow = Environment.GetEnvironmentVariable("GHOSTPEN_FAKE_VERSION") != null;
            if (slow) _ = UpdateChecker.CheckAsync();
            DispatcherTimer.RunOnce(() =>
            {
                if (page == "advanced") w.ShowPage(Page.Advanced);
                else if (page == "about") w.ShowPage(Page.About);
                else if (page == "menu") w.OpenMenu();
            }, TimeSpan.FromMilliseconds(300));
            DispatcherTimer.RunOnce(() =>
            {
                try
                {
                    var root = (Control)w.Content!; // page and menu layer
                    double k = w.RenderScaling;
                    var size = new PixelSize((int)Math.Ceiling(root.Bounds.Width * k), (int)Math.Ceiling(root.Bounds.Height * k));
                    using var bmp = new RenderTargetBitmap(size, new Vector(96 * k, 96 * k));
                    bmp.Render(root);
#pragma warning disable CS0618 // the options overload adds nothing for a PNG
                    bmp.Save(file);
#pragma warning restore CS0618
                    Log.Write($"uisnapshot: {size.Width}x{size.Height} at scale {k:F2}");
                }
                catch (Exception e) { Log.Write("uisnapshot failed: " + e); }
                fake?.Stop();
                w.Hide();
                done();
            }, TimeSpan.FromMilliseconds(slow ? 4000 : 1500));
        };
        w.Show();
    }
}
