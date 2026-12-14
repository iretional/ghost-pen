using System;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PenOverlay;

/// <summary>User-adjustable settings, persisted as settings.json next to the executable.</summary>
sealed class Settings
{
    public double Opacity { get; set; } = 0.75;          // 0..1
    public double Scale { get; set; } = 2.0;             // pen size multiplier
    public double CameraElevation { get; set; } = 55;    // degrees above the surface (90 = straight down)
    public double Smoothing { get; set; } = 0.6;         // 0..1, higher = snappier
    public double HoverLift { get; set; } = 0;           // DIPs the pen floats while hovering (0 = on the surface)
    public double HoldMs { get; set; } = 600;            // keep showing after proximity is lost
    public double LeadMs { get; set; } = 0;              // extrapolate the cursor this far ahead
    public double MotionTrail { get; set; } = 0;         // 0..1 strength of the ghost trail during fast moves (0 = off)
    public bool AlwaysShow { get; set; }                 // keep the pen visible even with the pen away
    public bool ShowShadow { get; set; } = true;
    public bool ShowPressureRing { get; set; } = true;
    public bool FlipTiltX { get; set; }
    public bool FlipTiltY { get; set; }
    public double TiltOffsetX { get; set; }             // raw tilt the tablet reports when the pen is vertical
    public double TiltOffsetY { get; set; }

    public static Settings Current { get; private set; } = new();
    public static event Action? Changed;

    static readonly string FilePath = Path.Combine(AppContext.BaseDirectory, "settings.json");
    static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
                Current = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch (Exception e) { Log.Write("Settings load failed: " + e.Message); }
    }

    public static void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(Current, JsonOpts)); }
        catch (Exception e) { Log.Write("Settings save failed: " + e.Message); }
    }

    public static void Reset() { Current = new Settings(); Changed?.Invoke(); }
    public static void NotifyChanged() => Changed?.Invoke();
}

/// <summary>Settings window; every change is applied to the overlay immediately.</summary>
sealed class SettingsWindow : Window
{
    readonly StackPanel _panel = new() { Margin = new Thickness(18) };
    TextBlock? _readout;

    public SettingsWindow()
    {
        Title = "Pen Overlay Settings";
        Width = 440;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Content = _panel;
        Build();

        var readoutTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        readoutTimer.Tick += (_, _) =>
        {
            if (_readout == null || WindowState == WindowState.Minimized) return;
            var p = PenState.Shared; var c = Settings.Current;
            bool live = p.InRange && Environment.TickCount64 - p.LastReportTick < 500;
            _readout.Text = live
                ? $"Raw tilt  X {p.TiltX,4:F0}째  Y {p.TiltY,4:F0}째   (offset X {c.TiltOffsetX:F0}째  Y {c.TiltOffsetY:F0}째)"
                : $"Raw tilt  (pen not in range)   (offset X {c.TiltOffsetX:F0}째  Y {c.TiltOffsetY:F0}째)";
        };
        readoutTimer.Start();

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
        Slider("Opacity", 5, 100, s.Opacity * 100, v => s.Opacity = v / 100, v => $"{v:F0}%");
        Slider("Pen size", 0.5, 4, s.Scale, v => s.Scale = v, v => $"{v:F1}x");
        Slider("View angle (90째 = straight down)", 20, 90, s.CameraElevation, v => s.CameraElevation = v, v => $"{v:F0}째");
        Slider("Responsiveness (lower = smoother)", 0.05, 1, s.Smoothing, v => s.Smoothing = v, v => $"{v:F2}");
        Slider("Hover lift height", 0, 100, s.HoverLift, v => s.HoverLift = v, v => $"{v:F0}");
        Slider("Hold time after signal loss", 0, 2000, s.HoldMs, v => s.HoldMs = v, v => $"{v:F0} ms");
        Slider("Cursor lead (raise if the pen trails the cursor)", 0, 40, s.LeadMs, v => s.LeadMs = v, v => $"{v:F0} ms");
        Slider("Motion trail on fast moves (0 = off)", 0, 1, s.MotionTrail, v => s.MotionTrail = v, v => v < 0.005 ? "off" : $"{v * 100:F0}%");
        Check("Always show pen (also while using the mouse)", s.AlwaysShow, v => s.AlwaysShow = v);
        Check("Show shadow", s.ShowShadow, v => s.ShowShadow = v);
        Check("Show pressure ring", s.ShowPressureRing, v => s.ShowPressureRing = v);
        Check("Flip tilt left/right", s.FlipTiltX, v => s.FlipTiltX = v);
        Check("Flip tilt forward/back", s.FlipTiltY, v => s.FlipTiltY = v);

        // Live tilt readout + vertical calibration.
        _readout = new TextBlock { Margin = new Thickness(0, 14, 0, 0), FontFamily = new FontFamily("Consolas") };
        _panel.Children.Add(_readout);
        var calib = new Button { Content = "Calibrate: hold pen vertical (3 s)", Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 6, 0, 0) };
        var clear = new Button { Content = "Clear calibration", Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(8, 6, 0, 0) };
        calib.Click += (_, _) =>
        {
            int left = 3;
            calib.IsEnabled = false;
            calib.Content = $"Hold the pen vertical??{left}";
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            t.Tick += (_, _) =>
            {
                if (--left > 0) { calib.Content = $"Hold the pen vertical??{left}"; return; }
                t.Stop();
                var p = PenState.Shared;
                bool ok = p.InRange && p.HasTilt && Environment.TickCount64 - p.LastReportTick < 500;
                if (ok) { s.TiltOffsetX = p.TiltX; s.TiltOffsetY = p.TiltY; Settings.NotifyChanged(); }
                calib.Content = ok ? "Calibrated. Run again: hold pen vertical (3 s)" : "Pen not detected. Try again (3 s)";
                calib.IsEnabled = true;
            };
            t.Start();
        };
        clear.Click += (_, _) => { s.TiltOffsetX = s.TiltOffsetY = 0; Settings.NotifyChanged(); };
        var calibRow = new StackPanel { Orientation = Orientation.Horizontal };
        calibRow.Children.Add(calib);
        calibRow.Children.Add(clear);
        _panel.Children.Add(calibRow);

        var reset = new Button { Content = "Reset to defaults", Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        reset.Click += (_, _) => { Settings.Reset(); Build(); Settings.Save(); };
        var quit = new Button { Content = "Quit app", Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(8, 14, 0, 0) };
        quit.Click += (_, _) => Application.Current.Shutdown();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(reset);
        buttons.Children.Add(quit);
        _panel.Children.Add(buttons);
        _panel.Children.Add(new TextBlock
        {
            Text = "Changes apply immediately and are saved automatically. Closing this window minimizes it to the taskbar; the app keeps running.",
            TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, Margin = new Thickness(0, 12, 0, 0),
        });
    }

    void Slider(string label, double min, double max, double value, Action<double> set, Func<double, string> fmt)
    {
        var head = new DockPanel { Margin = new Thickness(0, 8, 0, 2) };
        var val = new TextBlock { Text = fmt(value), FontWeight = FontWeights.SemiBold };
        DockPanel.SetDock(val, Dock.Right);
        head.Children.Add(val);
        head.Children.Add(new TextBlock { Text = label });
        var slider = new Slider { Minimum = min, Maximum = max, Value = value };
        slider.ValueChanged += (_, e) =>
        {
            set(e.NewValue);
            val.Text = fmt(e.NewValue);
            Settings.NotifyChanged();
        };
        _panel.Children.Add(head);
        _panel.Children.Add(slider);
    }

    void Check(string label, bool value, Action<bool> set)
    {
        var cb = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0, 10, 0, 0) };
        cb.Checked += (_, _) => { set(true); Settings.NotifyChanged(); };
        cb.Unchecked += (_, _) => { set(false); Settings.NotifyChanged(); };
        _panel.Children.Add(cb);
    }
}
