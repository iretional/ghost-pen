using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace PenOverlay;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        bool bench = Array.IndexOf(args, "--bench") >= 0;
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
        menu.Items.Add("Settings…", null, (_, _) => ShowSettings());
        menu.Items.Add("Quit", null, (_, _) => app.Shutdown());
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => ShowSettings();

        new OverlayWindow(bench).Show();
        if (!bench) ShowSettings();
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

    readonly bool _bench;
    readonly System.Diagnostics.Stopwatch _benchClock = new();
    int _benchFrames;
    TimeSpan _benchCpu0;

    public OverlayWindow(bool bench = false)
    {
        _bench = bench;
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
        Settings.Changed += () => { ApplySize(); _visual.Dirty = true; if (_hwnd != IntPtr.Zero) HookFrames(); };
    }

    // The tip stays fixed at the window centre and the pen can point any way, so the window is twice its reach.
    void ApplySize() => Width = Height = PenVisual.WindowSize(Settings.Current);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        long ex = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE,
            new IntPtr(ex | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));

        // Never compete with the drawing app for CPU.
        try { System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal; } catch { }

        _input.Wake = () => Dispatcher.BeginInvoke(new Action(HookFrames));
        // Runs on the input thread. The window belongs to the UI thread, so moving it from here would
        // only queue the move; queued moves pile up while a frame renders and are then replayed with
        // stale positions (the pen visibly jumps back). Instead ask the UI thread, at most one request
        // pending, and let it read the cursor position at the moment it actually moves the window.
        _input.Moved = () =>
        {
            if (!_visible || System.Threading.Interlocked.Exchange(ref _movePending, 1) == 1) return;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, new Action(() =>
            {
                System.Threading.Volatile.Write(ref _movePending, 0);
                if (_visible) MoveToCursor(raise: false);
            }));
        };
        _input.Start();
        HookFrames();
    }

    bool _hooked;
    int _idleFrames, _frame;

    void HookFrames()
    {
        if (_hooked) return;
        _hooked = true; _idleFrames = 0;
        CompositionTarget.Rendering += OnFrame;
    }

    // With the pen away there is nothing to animate: stop the per-frame callback entirely
    // (WPF then stops rendering) until the input thread sees the pen again.
    void UnhookFrames()
    {
        _hooked = false;
        CompositionTarget.Rendering -= OnFrame;
        _input.WakeRequested = true;
    }

    // --bench: drive the pen with synthetic tilt and pressure and log what it costs.
    // The first 2 s are warm-up (JIT, first render) and are not counted.
    void BenchStep()
    {
        if (!_benchClock.IsRunning) _benchClock.Start();
        double t = _benchClock.Elapsed.TotalSeconds;
        var s = _input.State;
        s.InRange = true; s.HasTilt = true; s.LastReportTick = Environment.TickCount64;
        s.TiltX = 45 * Math.Sin(t * 3); s.TiltY = 35 * Math.Cos(t * 2);
        s.Tip = true; s.Pressure = 0.5 + 0.5 * Math.Sin(t * 5);
        if (t < 2) return;
        var cpuNow = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
        if (_benchFrames++ == 0) { _benchCpu0 = cpuNow; _benchT0 = t; return; }
        if (t >= 8)
        {
            double dt = t - _benchT0, cpu = (cpuNow - _benchCpu0).TotalSeconds / dt * 100;
            Log.Write($"bench: {(_benchFrames - 1) / dt:F1} fps, {cpu:F1}% of one core, window {ActualWidth:F0} DIP, scale {Settings.Current.Scale:F1}");
            Application.Current.Shutdown();
        }
    }
    double _benchT0;
    void OnFrame(object? sender, EventArgs e)
    {
        if (_bench) BenchStep();
        if (!_visual.Step())
        {
            _visible = false;
            if (!_bench && ++_idleFrames > 90) UnhookFrames();
            return;
        }
        _idleFrames = 0;
        _visible = true;
        // Re-asserting topmost every frame fights with menus/tooltips; do it once a second.
        MoveToCursor(raise: _frame++ % 60 == 0);
    }

    volatile bool _visible;
    int _movePending;
    double _vx, _vy;          // cursor velocity, px/s (smoothed)
    int _lastX, _lastY;
    long _lastMoveTicks;

    /// <summary>
    /// Puts the window centre (= pen tip) on the system cursor. UI thread only. Called once per
    /// rendered frame and again whenever the input thread reports pen movement, so the position
    /// DWM composes is fresher than one frame. Always uses the cursor position read right now.
    /// </summary>
    void MoveToCursor(bool raise)
    {
        if (!GetCursorPos(out POINT p) || !GetWindowRect(_hwnd, out RECT r)) return;
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            double dt = (now - _lastMoveTicks) / (double)System.Diagnostics.Stopwatch.Frequency;
            if (dt >= 0.1 || Math.Abs(p.X - _lastX) + Math.Abs(p.Y - _lastY) > 400) { _vx = _vy = 0; }
            else if (dt > 0.001)
            {
                _vx += ((p.X - _lastX) / dt - _vx) * 0.4;
                _vy += ((p.Y - _lastY) / dt - _vy) * 0.4;
            }
            if (dt > 0.001) { _lastX = p.X; _lastY = p.Y; _lastMoveTicks = now; }

            // Optional lead: the hardware cursor is always ahead of anything composed by DWM,
            // so extrapolate along the current velocity by a user-set number of milliseconds.
            double lead = Math.Clamp(Settings.Current.LeadMs, 0, 60) / 1000.0;
            int x = p.X + (int)Math.Round(_vx * lead), y = p.Y + (int)Math.Round(_vy * lead);
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            SetWindowPos(_hwnd, HWND_TOPMOST, x - w / 2, y - h / 2, 0, 0,
                SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER | (raise ? 0 : SWP_NOZORDER));
        }
    }

    const int GWL_EXSTYLE = -20;
    const long WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    const uint SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200;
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

    static double Pad(Settings s) => 24 * s.Scale + 10; // pressure ring / stroke width around the box

    /// <summary>Window side in DIPs: the pen can reach its full length in any direction from the centre.</summary>
    public static double WindowSize(Settings s) => 2 * (PenLength * s.Scale + s.HoverLift + Pad(s));

    /// <summary>Where the tip is drawn, relative to the window centre (DIPs).</summary>
    public Vector TipOffset { get; private set; }

    Vector _axis, _ground; // tip-to-tail and shadow vectors of the last redraw

    // Projects the smoothed tilt into screen space.
    void UpdateGeometry(Settings cfg)
    {
        // Pen axis in tablet space (x right, y toward user, z up), from tip to tail.
        double ax = Math.Tan(Math.Clamp(_tx, -80, 80) * Math.PI / 180);
        double ay = Math.Tan(Math.Clamp(_ty, -80, 80) * Math.PI / 180);
        double len = Math.Sqrt(ax * ax + ay * ay + 1);
        double dx = ax / len, dy = ay / len, dz = 1 / len;

        // Oblique projection: looking down at the surface from the camera elevation.
        double el = Math.Clamp(cfg.CameraElevation, 5, 90) * Math.PI / 180, l = PenLength * cfg.Scale;
        _axis = new Vector(dx, dy * Math.Sin(el) - dz * Math.Cos(el)) * l;
        _ground = new Vector(dx, dy * Math.Sin(el)) * l; // shadow = footprint on the surface

        // The tip is deliberately kept at a fixed spot in the window. Re-centring the window on
        // the pen's bounding box (a smaller window) made the pen shimmer: the window move and the
        // redraw land on different frames, so the tip wobbles whenever the tilt changes.
        TipOffset = default;
    }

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

    bool _wasActive;
    long _lastStepTs;
    double _dtx, _dty; // filtered tilt speed, deg/s

    static double OneEuro(double prev, double raw, ref double dPrev, double dt, double minCutoff, double beta)
    {
        static double Alpha(double cutoff, double dt) { double tau = 1 / (2 * Math.PI * cutoff); return dt / (dt + tau); }
        double d = (raw - prev) / dt;
        dPrev += (d - dPrev) * Alpha(1.0, dt);
        return prev + (raw - prev) * Alpha(minCutoff + beta * Math.Abs(dPrev), dt);
    }

    /// <summary>Advances smoothing; returns true while the pen is visible.</summary>
    public bool Step()
    {
        var cfg = Settings.Current;
        long now = Environment.TickCount64;
        bool active = _s.InRange && now - _s.LastReportTick < TimeoutMs;
        if (active) _lastActiveTick = now;
        long nowTs = System.Diagnostics.Stopwatch.GetTimestamp();
        // Near the edge of hover range the tablet drops in and out of proximity many times a
        // second; hold the pen through short dropouts and fade out slowly instead of blinking.
        bool show = cfg.AlwaysShow || now - _lastActiveTick < Math.Max(cfg.HoldMs, 50);
        _alpha += ((show ? 1 : 0) - _alpha) * (show ? 0.4 : 0.08);
        if (_alpha < 0.005) _alpha = 0;
        if (active)
        {
            // The tablet reports tilt in whole degrees, and one degree moves the far end of the pen
            // by ~10 px, so following the raw value shows every step. A plain low-pass hides the
            // steps only by adding lag, so use a speed-adaptive ("1 euro") filter: heavy smoothing
            // while the tilt changes slowly (where the steps show), almost none while it changes fast.
            double dt = Math.Clamp((nowTs - _lastStepTs) / (double)System.Diagnostics.Stopwatch.Frequency, 0.001, 0.1);
            double rx = _s.TiltX - cfg.TiltOffsetX, ry = _s.TiltY - cfg.TiltOffsetY;
            if (cfg.FlipTiltX) rx = -rx;
            if (cfg.FlipTiltY) ry = -ry;
            if (!_wasActive) { _tx = rx; _ty = ry; _dtx = _dty = 0; } // pen just arrived: no glide from the old pose
            else
            {
                double r = Math.Clamp(cfg.Smoothing, 0, 1);
                double minCut = 0.4 + 2.6 * r, beta = 0.04 + 0.26 * r;   // Hz, Hz per deg/s
                _tx = OneEuro(_tx, rx, ref _dtx, dt, minCut, beta);
                _ty = OneEuro(_ty, ry, ref _dty, dt, minCut, beta);
            }
            _pressure += ((_s.Tip ? _s.Pressure : 0) - _pressure) * 0.5;
            _lift += ((_s.Tip ? 0 : _s.Hover * cfg.HoverLift) - _lift) * 0.4;
        }

        _wasActive = active;
        _lastStepTs = nowTs;

        // Redrawing the layered window is the expensive part, so only do it when something
        // visible actually changed; following the cursor just moves the window.
        if (Dirty || Math.Abs(_tx - _dTx) > 0.02 || Math.Abs(_ty - _dTy) > 0.02 ||
            Math.Abs(_pressure - _dPressure) > 0.002 || Math.Abs(_alpha - _dAlpha) > 0.002 ||
            Math.Abs(_lift - _dLift) > 0.1 || _s.Eraser != _dEraser)
        {
            Dirty = false;
            (_dTx, _dTy, _dPressure, _dAlpha, _dLift, _dEraser) = (_tx, _ty, _pressure, _alpha, _lift, _s.Eraser);
            UpdateGeometry(cfg);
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

        var tip = new Point(ActualWidth / 2, ActualHeight / 2) + TipOffset;
        Vector axis = _axis, ground = _ground;
        double el = Math.Clamp(cfg.CameraElevation, 5, 90) * Math.PI / 180;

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
