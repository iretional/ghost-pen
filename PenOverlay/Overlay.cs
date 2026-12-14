using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace PenOverlay;

static class Program
{
    [STAThread]
    static void Main()
    {
        Log.Reset();
        Settings.Load();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) => Log.Write("Unhandled: " + e.Exception);

        var settingsWindow = new SettingsWindow();
        void ShowSettings() { settingsWindow.Show(); settingsWindow.WindowState = WindowState.Normal; settingsWindow.Activate(); }

        using var tray = new System.Windows.Forms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            Text = "Pen Overlay",
            Visible = true,
        };
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("설정…", null, (_, _) => ShowSettings());
        menu.Items.Add("종료", null, (_, _) => app.Shutdown());
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => ShowSettings();

        new OverlayWindow().Show();
        ShowSettings();
        app.Run();
        Settings.Save();
    }
}

/// <summary>
/// Transparent, topmost, click-through window that follows the cursor.
/// The pen tip sits at the window centre, i.e. exactly on the system cursor.
/// </summary>
sealed class OverlayWindow : Window
{
    readonly PenInput _input = new();
    readonly PenVisual _visual;
    IntPtr _hwnd;

    public OverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Left = Top = -10000;
        Content = _visual = new PenVisual(_input.State);
        ApplySize();
        Settings.Changed += () => { ApplySize(); _visual.Dirty = true; };
    }

    // The pen can point in any direction from the centre, so the window is twice its reach.
    void ApplySize() => Width = Height = 2 * (PenVisual.Reach(Settings.Current) + 30);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        long ex = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE,
            new IntPtr(ex | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));

        _input.Start();
        CompositionTarget.Rendering += OnFrame;
    }

    void OnFrame(object? sender, EventArgs e)
    {
        if (_visual.Step() && GetCursorPos(out POINT p) && GetWindowRect(_hwnd, out RECT r))
        {
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            SetWindowPos(_hwnd, HWND_TOPMOST, p.X - w / 2, p.Y - h / 2, 0, 0,
                SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        }
    }

    const int GWL_EXSTYLE = -20;
    const long WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    const uint SWP_NOSIZE = 0x1, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200;
    static readonly IntPtr HWND_TOPMOST = new(-1);

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
}

/// <summary>Draws the virtual pen from the current <see cref="PenState"/> and <see cref="Settings"/>.</summary>
sealed class PenVisual : FrameworkElement
{
    // Base dimensions in DIPs at scale 1.0.
    const double PenLength = 300, PenWidth = 13, ConeLength = 30;
    const int TimeoutMs = 250; // treat the pen as gone if no report for this long

    /// <summary>How far from the tip the drawing can extend, in DIPs.</summary>
    public static double Reach(Settings s) => PenLength * s.Scale + s.HoverLift;

    readonly PenState _s;
    long _lastActiveTick = -100000;
    double _tx, _ty, _pressure, _alpha, _lift;
    double _dTx, _dTy, _dPressure, _dAlpha, _dLift; // values at the last redraw
    bool _dEraser;

    /// <summary>Set to force a redraw (e.g. after a settings change).</summary>
    public bool Dirty;

    static readonly Brush Body = Frozen(Color.FromArgb(235, 45, 48, 54));
    static readonly Brush BodyEraser = Frozen(Color.FromArgb(235, 200, 110, 120));
    static readonly Brush Outline = Frozen(Color.FromArgb(220, 245, 245, 245));
    static readonly Brush Shadow = Frozen(Color.FromArgb(70, 0, 0, 0));
    static readonly Brush Accent = Frozen(Color.FromArgb(240, 60, 160, 255));

    public PenVisual(PenState s) { _s = s; IsHitTestVisible = false; }

    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    /// <summary>Advances smoothing; returns true while the pen is visible.</summary>
    public bool Step()
    {
        var cfg = Settings.Current;
        long now = Environment.TickCount64;
        bool active = _s.InRange && now - _s.LastReportTick < TimeoutMs;
        if (active) _lastActiveTick = now;
        // Near the edge of hover range the tablet drops in and out of proximity many times a
        // second; hold the pen through short dropouts and fade out slowly instead of blinking.
        bool show = now - _lastActiveTick < Math.Max(cfg.HoldMs, 50);
        _alpha += ((show ? 1 : 0) - _alpha) * (show ? 0.4 : 0.08);
        if (_alpha < 0.005) _alpha = 0;
        if (active)
        {
            double k = Math.Clamp(cfg.Smoothing, 0.02, 1);
            _tx += ((cfg.FlipTiltX ? -_s.TiltX : _s.TiltX) - _tx) * k;
            _ty += ((cfg.FlipTiltY ? -_s.TiltY : _s.TiltY) - _ty) * k;
            _pressure += ((_s.Tip ? _s.Pressure : 0) - _pressure) * 0.5;
            _lift += ((_s.Tip ? 0 : _s.Hover * cfg.HoverLift) - _lift) * 0.4;
        }

        // Redrawing the layered window is the expensive part, so only do it when something
        // visible actually changed; following the cursor just moves the window.
        if (Dirty || Math.Abs(_tx - _dTx) > 0.05 || Math.Abs(_ty - _dTy) > 0.05 ||
            Math.Abs(_pressure - _dPressure) > 0.002 || Math.Abs(_alpha - _dAlpha) > 0.002 ||
            Math.Abs(_lift - _dLift) > 0.1 || _s.Eraser != _dEraser)
        {
            Dirty = false;
            (_dTx, _dTy, _dPressure, _dAlpha, _dLift, _dEraser) = (_tx, _ty, _pressure, _alpha, _lift, _s.Eraser);
            InvalidateVisual();
        }
        return _alpha > 0;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_alpha <= 0) return;
        var cfg = Settings.Current;
        double scale = cfg.Scale, width = PenWidth * scale;
        dc.PushOpacity(_alpha * Math.Clamp(cfg.Opacity, 0, 1));

        var tip = new Point(ActualWidth / 2, ActualHeight / 2);

        // Pen axis in tablet space (x right, y toward user, z up), from tip to tail.
        double ax = Math.Tan(Math.Clamp(_tx, -80, 80) * Math.PI / 180);
        double ay = Math.Tan(Math.Clamp(_ty, -80, 80) * Math.PI / 180);
        double len = Math.Sqrt(ax * ax + ay * ay + 1);
        double dx = ax / len, dy = ay / len, dz = 1 / len;

        // Oblique projection: looking down at the surface from the camera elevation.
        double el = Math.Clamp(cfg.CameraElevation, 5, 90) * Math.PI / 180;
        var axis = new Vector(dx, dy * Math.Sin(el) - dz * Math.Cos(el)) * (PenLength * scale);
        var ground = new Vector(dx, dy * Math.Sin(el)) * (PenLength * scale); // shadow = footprint on the surface

        if (cfg.ShowShadow)
        {
            var shadowPen = new Pen(Shadow, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var off = new Vector(3, 3) * scale;
            dc.DrawLine(shadowPen, tip + off, tip + ground + off);
        }

        var penTip = tip + new Vector(0, -_lift);
        double axisLen = axis.Length;
        if (axisLen > 1)
        {
            var dir = axis / axisLen;
            var perp = new Vector(-dir.Y, dir.X);
            double cone = Math.Min(ConeLength * scale, axisLen * 0.4);
            var neck = penTip + dir * cone;
            var tail = penTip + axis;
            var body = _s.Eraser ? BodyEraser : Body;

            var outline = new Pen(Outline, width + 3) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Round };
            var fill = new Pen(body, width) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Round };
            dc.DrawLine(outline, neck, tail);

            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(penTip, true, true);
                c.LineTo(neck + perp * (width / 2), true, true);
                c.LineTo(neck - perp * (width / 2), true, true);
            }
            g.Freeze();
            dc.DrawGeometry(body, new Pen(Outline, 1.5), g);
            dc.DrawLine(fill, neck, tail);
        }

        // Contact / pressure indicator.
        if (cfg.ShowPressureRing && _pressure > 0.005)
        {
            double r = (4 + _pressure * 18) * scale;
            dc.DrawEllipse(null, new Pen(Accent, 2), tip, r, r * Math.Sin(el));
        }
        dc.DrawEllipse(Accent, null, tip, 2, 2);

        dc.Pop();
    }
}
