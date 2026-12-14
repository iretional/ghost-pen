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
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) => Log.Write("Unhandled: " + e.Exception);

        using var tray = new System.Windows.Forms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            Text = "Pen Overlay",
            Visible = true,
        };
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("종료 (Exit)", null, (_, _) => app.Shutdown());
        tray.ContextMenuStrip = menu;

        new OverlayWindow().Show();
        app.Run();
    }
}

/// <summary>
/// Small transparent, topmost, click-through window that follows the cursor.
/// The pen tip sits at the window centre, i.e. exactly on the system cursor.
/// </summary>
sealed class OverlayWindow : Window
{
    const double SizeDip = 720;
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
        Width = Height = SizeDip;
        Left = Top = -10000;
        Content = _visual = new PenVisual(_input.State);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        long ex = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE,
            new IntPtr(ex | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));

        HwndSource.FromHwnd(_hwnd)!.AddHook(WndProc);
        _input.Register(_hwnd);
        _input.LogDevices();
        CompositionTarget.Rendering += OnFrame;
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_INPUT) _input.HandleRawInput(lParam);
        return IntPtr.Zero;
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

    const int GWL_EXSTYLE = -20, WM_INPUT = 0x00FF;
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

/// <summary>Draws the virtual pen from the current <see cref="PenState"/>.</summary>
sealed class PenVisual : FrameworkElement
{
    // ---- look & feel (tweak here) ----
    const double PenLength = 300;        // DIPs, on-screen length of an un-foreshortened pen
    const double PenWidth = 13;
    const double ConeLength = 30;
    const double CameraElevationDeg = 55; // viewing angle above the tablet surface (90 = straight down)
    const double HoverLift = 44;          // DIPs the pen floats above its shadow at maximum hover height
    const double Smoothing = 0.35;        // 0..1, higher = snappier
    const int TimeoutMs = 250;            // hide if no report for this long

    const int HoldMs = 600;               // keep showing this long after proximity is lost

    readonly PenState _s;
    long _lastActiveTick = -100000;
    double _tx, _ty, _pressure, _alpha, _lift;

    static readonly Brush Body = Frozen(Color.FromArgb(225, 45, 48, 54));
    static readonly Brush BodyEraser = Frozen(Color.FromArgb(225, 200, 110, 120));
    static readonly Brush Outline = Frozen(Color.FromArgb(200, 245, 245, 245));
    static readonly Brush Shadow = Frozen(Color.FromArgb(60, 0, 0, 0));
    static readonly Brush Accent = Frozen(Color.FromArgb(230, 60, 160, 255));

    public PenVisual(PenState s) { _s = s; IsHitTestVisible = false; }

    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    /// <summary>Advances smoothing; returns true while the pen is visible.</summary>
    public bool Step()
    {
        long now = Environment.TickCount64;
        bool active = _s.InRange && now - _s.LastReportTick < TimeoutMs;
        if (active) _lastActiveTick = now;
        // Near the edge of hover range the tablet drops in and out of proximity many times a
        // second; hold the pen through short dropouts and fade out slowly instead of blinking.
        bool show = now - _lastActiveTick < HoldMs;
        bool wasVisible = _alpha > 0.01;
        _alpha += ((show ? 1 : 0) - _alpha) * (show ? 0.4 : 0.08);
        if (active)
        {
            _tx += (_s.TiltX - _tx) * Smoothing;
            _ty += (_s.TiltY - _ty) * Smoothing;
            _pressure += ((_s.Tip ? _s.Pressure : 0) - _pressure) * 0.5;
            _lift += ((_s.Tip ? 0 : 4 + _s.Hover * HoverLift) - _lift) * 0.4;
        }
        bool visible = _alpha > 0.01;
        if (visible || wasVisible) InvalidateVisual();
        return visible;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_alpha <= 0.01) return;
        dc.PushOpacity(_alpha);

        var tip = new Point(ActualWidth / 2, ActualHeight / 2);

        // Pen axis in tablet space (x right, y toward user, z up), from tip to tail.
        double ax = Math.Tan(Math.Clamp(_tx, -80, 80) * Math.PI / 180);
        double ay = Math.Tan(Math.Clamp(_ty, -80, 80) * Math.PI / 180);
        double len = Math.Sqrt(ax * ax + ay * ay + 1);
        double dx = ax / len, dy = ay / len, dz = 1 / len;

        // Oblique projection: looking down at the surface from CameraElevationDeg.
        double el = CameraElevationDeg * Math.PI / 180;
        var axis = new Vector(dx, dy * Math.Sin(el) - dz * Math.Cos(el)) * PenLength;
        var ground = new Vector(dx, dy * Math.Sin(el)) * PenLength; // shadow = footprint on the surface

        // Shadow stays on the surface at the cursor; the pen floats above it while hovering.
        var shadowPen = new Pen(Shadow, PenWidth) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawLine(shadowPen, tip + new Vector(3, 3), tip + ground + new Vector(3, 3));

        var penTip = tip + new Vector(0, -_lift);
        double axisLen = axis.Length;
        if (axisLen > 1)
        {
            var dir = axis / axisLen;
            var perp = new Vector(-dir.Y, dir.X);
            double cone = Math.Min(ConeLength, axisLen * 0.4);
            var neck = penTip + dir * cone;
            var tail = penTip + axis;
            var body = _s.Eraser ? BodyEraser : Body;

            var outline = new Pen(Outline, PenWidth + 3) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Round };
            var fill = new Pen(body, PenWidth) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Round };
            dc.DrawLine(outline, neck, tail);

            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(penTip, true, true);
                c.LineTo(neck + perp * (PenWidth / 2), true, true);
                c.LineTo(neck - perp * (PenWidth / 2), true, true);
            }
            g.Freeze();
            dc.DrawGeometry(body, new Pen(Outline, 1.5), g);
            dc.DrawLine(fill, neck, tail);
        }

        // Contact / pressure indicator.
        if (_pressure > 0.005)
            dc.DrawEllipse(null, new Pen(Accent, 2), tip, 4 + _pressure * 18, (4 + _pressure * 18) * Math.Sin(el));
        dc.DrawEllipse(Accent, null, tip, 2, 2);

        dc.Pop();
    }
}
