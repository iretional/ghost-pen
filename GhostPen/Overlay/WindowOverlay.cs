using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;

namespace GhostPen;

/// <summary>
/// The virtual pen as an ordinary transparent Avalonia window that follows the cursor. This is the overlay
/// on macOS (untested alpha), where the Win32 layered window of <see cref="Overlay"/> does not exist.
/// Simpler than the Windows one: the window is moved and repainted separately, on the UI thread, once per
/// screen refresh while the pen shows (and 20 times a second otherwise, to notice the pen coming back).
/// GHOSTPEN_WINDOW_OVERLAY=1 uses it on Windows too, to try this code without a Mac.
/// </summary>
sealed class WindowOverlay
{
    readonly PenState _s = PenState.Shared;
    readonly PenMotion _m;
    readonly bool _bench;
    readonly Bench _benchRun = new();
    readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    readonly DispatcherTimer _timer = new();
    readonly PenView _view = new();
    Window? _win;
    IntPtr _ns;          // NSWindow on macOS
    bool _shown, _dirty = true, _framePending, _done;
    double _side;
    int _frame;
    long _lastTick;

    /// <summary>Called when --bench has finished.</summary>
    public Action? BenchDone;

    public WindowOverlay(bool bench) { _bench = bench; _m = new PenMotion(_s); }

    public void Start()
    {
        Settings.Changed += () => _dirty = true;
        if (Os.IsMac) { MacPenInput.Start(); MacPenInput.MacOverlayWake = () => { if (!_shown) Tick(); }; }

        _win = new Window
        {
            Title = "Ghost Pen overlay", Width = 64, Height = 64, CanResize = false, ShowInTaskbar = false, ShowActivated = false,
            Topmost = true, WindowDecorations = WindowDecorations.None, WindowStartupLocation = WindowStartupLocation.Manual,
            TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent }, Background = Brushes.Transparent,
            Focusable = false, IsHitTestVisible = false, Content = _view,
        };
        _win.Opened += (_, _) =>
        {
            if (Os.IsMac)
            {
                var handle = _win.TryGetPlatformHandle();
                _ns = handle is IMacOSTopLevelPlatformHandle mac ? mac.NSWindow : handle?.Handle ?? IntPtr.Zero;
                Log.Write($"macOS overlay window: handle {(_ns != IntPtr.Zero ? "ok" : "MISSING")} ({handle?.HandleDescriptor})");
                if (_ns != IntPtr.Zero) { MacNative.MakeOverlay(_ns); MacNative.Hide(_ns); }
            }
            else { _shown = true; } // the Windows try-out simply starts shown
            // The slow timer keeps things going while the pen is hidden, and if animation frames ever stop coming.
            _timer.Interval = TimeSpan.FromMilliseconds(50);
            _timer.Tick += (_, _) => { if (Environment.TickCount64 - _lastTick >= 40) Tick(); };
            _timer.Start();
        };
        _win.Show();
    }

    void Tick()
    {
        try
        {
            if (_win == null || _done) return;
            _lastTick = Environment.TickCount64;
            if (_bench && _benchRun.Step(_s, _clock.Elapsed.TotalSeconds, $"window {_side:F0} pt")) { _done = true; _timer.Stop(); BenchDone?.Invoke(); return; }

            bool visible = _m.Step(1);
            if (!visible)
            {
                if (_shown) Show(false);
                return;
            }

            var cfg = Settings.Current;
            double scale = cfg.Scale, len = Overlay.PenLength * scale;
            double margin = PenShape.Margin(PenShape.For(cfg.PenStyle), scale, len);
            double side = Math.Ceiling(2 * (len + cfg.HoverLift + margin + 3 * scale));
            if (side != _side) { _side = side; _win.Width = _win.Height = side; _dirty = true; }

            Follow();
            if (!_shown) { Show(true); _dirty = true; }
            else if (Os.IsMac && _ns != IntPtr.Zero && _frame++ % 120 == 0) MacNative.SetLevelTop(_ns);

            _view.Opacity = _m.Alpha * Math.Clamp(cfg.Opacity, 0, 1);
            if (_dirty || _view.Differs(_m, _s.Eraser))
            {
                _dirty = false;
                Stats.Redraws++;
                _view.Set(_m, _s.Eraser, scale, len);
            }
            if (Stats.On) Stats.Frame(_s, _m.Tx);
            // Next step with the next screen refresh.
            if (!_framePending) { _framePending = true; _win.RequestAnimationFrame(_ => { _framePending = false; Tick(); }); }
        }
        catch (Exception e) { Log.Write("Overlay tick failed: " + e.Message); }
    }

    void Show(bool show)
    {
        _shown = show;
        if (Os.IsMac && _ns != IntPtr.Zero) { if (show) MacNative.ShowWithoutActivating(_ns); else MacNative.Hide(_ns); }
        else if (show) _win!.Show(); else _win!.Hide();
    }

    // ---- following the cursor -------------------------------------------------------------------

    double _vx, _vy, _lastX, _lastY;
    long _lastMoveTs;

    /// <summary>Puts the window's centre (the pen tip) on the cursor, a little ahead of it when prediction is on.</summary>
    void Follow()
    {
        double x, y;
        if (Os.IsMac) { var p = MacNative.MouseLocation(); x = p.X; y = p.Y; }
        else
        {
            bool cursor = GetCursorPos(out POINT p);
            if (cursor) PenPosition.Watch(_s, p.X, p.Y); // see Overlay.Present
            if (PenPosition.TryGet(_s, out int px, out int py)) { x = px; y = py; Stats.FromPen++; }
            else if (cursor) { x = p.X; y = p.Y; }
            else return;
        }

        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        double dt = (now - _lastMoveTs) / (double)System.Diagnostics.Stopwatch.Frequency;
        if (dt >= 0.1 || Math.Abs(x - _lastX) + Math.Abs(y - _lastY) > 400) { _vx = _vy = 0; }
        else if (dt > 0.001) { _vx += ((x - _lastX) / dt - _vx) * 0.4; _vy += ((y - _lastY) / dt - _vy) * 0.4; }
        if (dt > 0.001) { _lastX = x; _lastY = y; _lastMoveTs = now; }
        double lead = Math.Clamp(Settings.Current.PredictionMs, 0, 10) / 1000.0;
        x += _vx * lead; y += _vy * lead;

        if (Os.IsMac) { if (_ns != IntPtr.Zero) MacNative.MoveTo(_ns, Math.Round(x - _side / 2), Math.Round(y - _side / 2)); }
        else
        {
            double k = _win!.RenderScaling;
            _win.Position = new PixelPoint((int)Math.Round(x - _side * k / 2), (int)Math.Round(y - _side * k / 2));
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);

    // ---- drawing ------------------------------------------------------------------------------

    /// <summary>Fills the window; draws the pen with its tip at the centre using the same painter as Windows.</summary>
    sealed class PenView : Control
    {
        double _tx, _ty, _pressure, _lift, _scale, _len;
        bool _eraser;

        public bool Differs(PenMotion m, bool eraser) =>
            (!Settings.Current.ManualTilt && (Math.Abs(m.Tx - _tx) > 0.02 || Math.Abs(m.Ty - _ty) > 0.02)) || Math.Abs(m.Pressure - _pressure) > 0.002 ||
            Math.Abs(m.Lift - _lift) > 0.1 || eraser != _eraser;

        public void Set(PenMotion m, bool eraser, double scale, double len)
        {
            (_tx, _ty, _pressure, _lift, _eraser, _scale, _len) = (m.Tx, m.Ty, m.Pressure, m.Lift, eraser, scale, len);
            InvalidateVisual();
        }

        public override void Render(DrawingContext context) =>
            context.Custom(new Op(new Rect(Bounds.Size), _tx, _ty, _pressure, _lift, _eraser, _scale, _len, Settings.Current));

        static bool _warned, _drew;

        sealed record Op(Rect Bounds, double Tx, double Ty, double Pressure, double Lift, bool Eraser, double Scale, double Len, Settings Cfg) : ICustomDrawOperation
        {
            public void Dispose() { }
            public bool HitTest(Point p) => false;
            public bool Equals(ICustomDrawOperation? other) => false;
            public void Render(ImmediateDrawingContext context)
            {
                if (Len <= 0) return;
                if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature)
                {
                    if (!_warned) { _warned = true; Log.Write("Overlay: no Skia canvas from the renderer, the pen cannot be drawn"); }
                    return;
                }
                if (!_drew) { _drew = true; Log.Write("Overlay: first pen frame drawn"); }
                using var lease = feature.Lease();
                float c = (float)(Bounds.Width / 2);
                PenPainter.Paint(lease.SkCanvas, c, c, Tx, Ty, Pressure, Lift, Eraser, Cfg, Scale, Len, 1);
            }
        }
    }
}
