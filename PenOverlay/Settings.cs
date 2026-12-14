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
    public double Opacity { get; set; } = 0.93;          // 0..1
    public double Scale { get; set; } = 1.3;             // pen size multiplier
    public double CameraElevation { get; set; } = 80;    // degrees above the surface (90 = straight down)
    public double Smoothness { get; set; } = 0.8;        // 0..1, 1 = smoothest, 0 = raw tilt applied immediately
    public double HoverLift { get; set; } = 0;           // DIPs the pen floats while hovering (0 = on the surface)
    public double HoldMs { get; set; } = 60;             // keep showing after proximity is lost
    public double PredictionMs { get; set; } = 3;        // draw the pen where the cursor will be this far ahead (0..10)
    public bool AlwaysShow { get; set; }                 // keep the pen visible even with the pen away
    public bool ShowShadow { get; set; } = true;
    public bool ShowPressureRing { get; set; }
    public bool FlipTiltX { get; set; }
    public bool FlipTiltY { get; set; }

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
            var p = PenState.Shared;
            bool live = p.InRange && Environment.TickCount64 - p.LastReportTick < 500;
            _readout.Text = live ? $"Pen tilt  X {p.TiltX,4:F0}\u00B0  Y {p.TiltY,4:F0}\u00B0" : "Pen tilt  (pen not in range)";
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
        Slider("View angle (90\u00B0 = straight down)", 20, 90, s.CameraElevation, v => s.CameraElevation = v, v => $"{v:F0}\u00B0");
        Slider("Smoothness (higher = smoother, 0 = immediate)", 0, 1, s.Smoothness, v => s.Smoothness = v, v => $"{v:F2}");
        Slider("Hover lift height", 0, 100, s.HoverLift, v => s.HoverLift = v, v => $"{v:F0}");
        Slider("Hold time after signal loss", 50, 500, s.HoldMs, v => s.HoldMs = v, v => $"{v:F0} ms");
        Slider("Cursor prediction time (raise if the pen trails the cursor)", 0, 10, s.PredictionMs, v => s.PredictionMs = v, v => $"{v:F1} ms");
        Check("Always show pen (also while using the mouse)", s.AlwaysShow, v => s.AlwaysShow = v);
        Check("Show shadow", s.ShowShadow, v => s.ShowShadow = v);
        Check("Show pressure ring", s.ShowPressureRing, v => s.ShowPressureRing = v);
        Check("Flip tilt left/right", s.FlipTiltX, v => s.FlipTiltX = v);
        Check("Flip tilt forward/back", s.FlipTiltY, v => s.FlipTiltY = v);

        // Live tilt readout.
        _readout = new TextBlock { Margin = new Thickness(0, 14, 0, 0), FontFamily = new FontFamily("Consolas") };
        _panel.Children.Add(_readout);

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
