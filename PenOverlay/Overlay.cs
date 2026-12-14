using System;
using System.Runtime.InteropServices;
using System.Threading;
using SkiaSharp;

namespace PenOverlay;

/// <summary>
/// The virtual pen on Windows: a transparent, topmost, click-through layered window drawn on its own thread.
///
/// Each frame the pen is drawn (SkiaSharp, straight into a DIB section) and handed to the window with one
/// UpdateLayeredWindow call that sets position, size and pixels together. Only the pen's bounding
/// box is sent, and because position and picture change atomically the tip cannot wobble against
/// the cursor.
/// </summary>
sealed unsafe class Overlay
{
    // Base dimensions in pixels at scale 1.0 and 96 dpi.
    public const double PenLength = 300;
    const int TimeoutMs = 250; // treat the pen as gone if no report for this long

    readonly PenInput _input = new();
    readonly PenState _s;
    readonly bool _bench;
    readonly AutoResetEvent _wake = new(false);
    volatile bool _dirty = true;

    /// <summary>Called on the render thread when --bench has finished.</summary>
    public Action? BenchDone;

    IntPtr _hwnd, _memDc, _dib, _oldBmp, _bits;
    int _side;                 // buffer is _side x _side pixels, tip at its centre
    SKSurface? _surface;
    SKRectI _drawn;            // what the buffer currently holds
    bool _shown;
    double _dpi = 1;

    public Overlay(bool bench) { _bench = bench; _s = _input.State; }

    public void Start()
    {
        Settings.Changed += () => { _dirty = true; _wake.Set(); };
        _input.Wake = () => _wake.Set();
        _input.Start();
        new Thread(Run) { IsBackground = true, Name = "Ghost Pen render" }.Start();
    }

    void Run()
    {
        try
        {
            _dpi = Math.Max(1, GetDpiForSystem() / 96.0);
            _hwnd = CreateWindowExW(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
                "Static", "Ghost Pen overlay", WS_POPUP, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (_hwnd == IntPtr.Zero) { Log.Write("Overlay window creation failed: " + Marshal.GetLastWin32Error()); return; }
            _memDc = CreateCompatibleDC(IntPtr.Zero);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            int frame = 0;

            while (true)
            {
                while (PeekMessageW(out MSG m, IntPtr.Zero, 0, 0, 1)) { TranslateMessage(ref m); DispatchMessageW(ref m); }
                if (_bench && BenchStep(clock.Elapsed.TotalSeconds)) return;

                bool visible = Step(out bool redraw);
                if (!visible)
                {
                    if (_shown) { ShowWindow(_hwnd, SW_HIDE); _shown = false; }
                    // Nothing to draw: sleep until the input thread sees the pen (or a setting changes).
                    _input.WakeRequested = true;
                    _wake.WaitOne(250);
                    continue;
                }

                Present(redraw, raise: frame++ % 60 == 0);
                if (Stats.On) Stats.Frame(_s, _tx);
                DwmFlush(); // wait for the next screen refresh
            }
        }
        catch (Exception e) { Log.Write("Unhandled (render thread): " + e); }
    }

    // ---- state -------------------------------------------------------------------------------

    long _lastActiveTick = -100000, _lastStepTs;
    bool _wasActive;
    double _tx, _ty, _dtx, _dty, _pressure, _alpha, _lift;
    double _dTx, _dTy, _dPressure, _dLift; // values at the last redraw
    bool _dEraser;

    static double OneEuro(double prev, double raw, ref double dPrev, double dt, double minCutoff, double beta)
    {
        static double Alpha(double cutoff, double dt) { double tau = 1 / (2 * Math.PI * cutoff); return dt / (dt + tau); }
        double d = (raw - prev) / dt;
        dPrev += (d - dPrev) * Alpha(1.0, dt);
        return prev + (raw - prev) * Alpha(minCutoff + beta * Math.Abs(dPrev), dt);
    }

    /// <summary>Advances smoothing; returns true while the pen is visible. <paramref name="redraw"/>: the picture changed.</summary>
    bool Step(out bool redraw)
    {
        var cfg = Settings.Current;
        long now = Environment.TickCount64;
        long nowTs = System.Diagnostics.Stopwatch.GetTimestamp();
        bool active = _s.InRange && now - _s.LastReportTick < TimeoutMs;
        if (active) _lastActiveTick = now;
        // Near the edge of hover range the tablet drops in and out of proximity many times a
        // second; hold the pen through short dropouts and fade out slowly instead of blinking.
        bool show = cfg.AlwaysShow || now - _lastActiveTick < Math.Clamp(cfg.HoldMs, 50, 500);
        _alpha += ((show ? 1 : 0) - _alpha) * (show ? 0.4 : 0.08);
        if (_alpha < 0.005) _alpha = 0;
        if (active)
        {
            // The tablet reports tilt in whole degrees, and one degree moves the far end of the pen
            // by ~10 px, so following the raw value shows every step. A plain low-pass hides the
            // steps only by adding lag, so use a speed-adaptive ("1 euro") filter: heavy smoothing
            // while the tilt changes slowly (where the steps show), almost none while it changes fast.
            double dt = Math.Clamp((nowTs - _lastStepTs) / (double)System.Diagnostics.Stopwatch.Frequency, 0.001, 0.1);
            double rx = _s.TiltX, ry = _s.TiltY;
            if (cfg.FlipTiltX) rx = -rx;
            if (cfg.FlipTiltY) ry = -ry;
            double smooth = Math.Clamp(cfg.Smoothness, 0, 1);
            if (!_wasActive || smooth < 0.005) { _tx = rx; _ty = ry; _dtx = _dty = 0; } // pen just arrived, or smoothing off: raw tilt
            else
            {
                // Smoothness 1 = 0.4 Hz minimum cutoff (very smooth), approaching 0 = 30 Hz (practically raw).
                double r = 1 - smooth;
                double minCut = 0.4 * Math.Pow(75, r), beta = 0.04 + 0.26 * r;   // Hz, Hz per deg/s
                _tx = OneEuro(_tx, rx, ref _dtx, dt, minCut, beta);
                _ty = OneEuro(_ty, ry, ref _dty, dt, minCut, beta);
            }
            _pressure += ((_s.Tip ? _s.Pressure : 0) - _pressure) * 0.5;
            _lift += ((_s.Tip ? 0 : _s.Hover * cfg.HoverLift * _dpi) - _lift) * 0.4;
        }
        _wasActive = active;
        _lastStepTs = nowTs;

        redraw = _dirty || Math.Abs(_tx - _dTx) > 0.02 || Math.Abs(_ty - _dTy) > 0.02 ||
                 Math.Abs(_pressure - _dPressure) > 0.002 || Math.Abs(_lift - _dLift) > 0.1 || _s.Eraser != _dEraser;
        return _alpha > 0;
    }

    // ---- drawing -----------------------------------------------------------------------------

    void EnsureBuffer(int side)
    {
        if (side == _side && _surface != null) return;
        _surface?.Dispose();
        if (_dib != IntPtr.Zero) { SelectObject(_memDc, _oldBmp); DeleteObject(_dib); }
        var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = side, biHeight = -side, biPlanes = 1, biBitCount = 32 };
        _dib = CreateDIBSection(_memDc, ref bi, 0, out _bits, IntPtr.Zero, 0);
        _oldBmp = SelectObject(_memDc, _dib);
        // The DIB is top-down, premultiplied BGRA: exactly what UpdateLayeredWindow wants.
        _surface = SKSurface.Create(new SKImageInfo(side, side, SKColorType.Bgra8888, SKAlphaType.Premul), _bits, side * 4);
        _side = side;
        _drawn = new SKRectI(0, 0, side, side);
        new Span<byte>((void*)_bits, side * side * 4).Clear();
    }

    void Present(bool redraw, bool raise)
    {
        var cfg = Settings.Current;
        double scale = cfg.Scale * _dpi, len = PenLength * scale;
        double margin = Math.Max(24 * scale, len * PenShape.HalfWidth) + 10;
        EnsureBuffer((int)Math.Ceiling(2 * (len + cfg.HoverLift * _dpi + margin + 3 * scale)));
        if (redraw || _drawn.IsEmpty) Draw(cfg, scale, len, margin);

        if (!GetCursorPos(out POINT p)) return;
        Lead(ref p);
        int c = _side / 2;
        var dst = new POINT { X = p.X + _drawn.Left - c, Y = p.Y + _drawn.Top - c };
        var size = new SIZE { cx = _drawn.Width, cy = _drawn.Height };
        var src = new POINT { X = _drawn.Left, Y = _drawn.Top };
        var blend = new BLENDFUNCTION
        {
            BlendOp = 0, SourceConstantAlpha = (byte)Math.Round(255 * _alpha * Math.Clamp(cfg.Opacity, 0, 1)), AlphaFormat = 1,
        };
        UpdateLayeredWindow(_hwnd, IntPtr.Zero, ref dst, ref size, _memDc, ref src, 0, ref blend, 2);
        if (!_shown) { ShowWindow(_hwnd, SW_SHOWNOACTIVATE); _shown = true; raise = true; }
        // Re-asserting topmost every frame fights with menus/tooltips; do it once a second.
        if (raise) SetWindowPos(_hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10 | 0x200);
    }

    void Draw(Settings cfg, double scale, double len, double margin)
    {
        _dirty = false;
        (_dTx, _dTy, _dPressure, _dLift, _dEraser) = (_tx, _ty, _pressure, _lift, _s.Eraser);
        Stats.Redraws++;
        var g = _surface!.Canvas;

        // Bounding box of everything drawn this frame (same projection as PenPainter.Paint).
        double ax = Math.Tan(Math.Clamp(_tx, -80, 80) * Math.PI / 180);
        double ay = Math.Tan(Math.Clamp(_ty, -80, 80) * Math.PI / 180);
        double n = Math.Sqrt(ax * ax + ay * ay + 1);
        double dx = ax / n, dy = ay / n, dz = 1 / n;
        double el = Math.Clamp(cfg.CameraElevation, 5, 90) * Math.PI / 180;
        double axX = dx * len, axY = (dy * Math.Sin(el) - dz * Math.Cos(el)) * len;
        double grX = dx * len, grY = dy * Math.Sin(el) * len;
        float c = _side / 2f, off = (float)(3 * scale);
        float penTipY = c - (float)_lift, tailX = c + (float)axX, tailY = penTipY + (float)axY;
        float shX = c + (float)grX + off, shY = c + (float)grY + off;
        float minX = Math.Min(Math.Min(c, tailX), shX), maxX = Math.Max(Math.Max(c, tailX), shX);
        float minY = Math.Min(Math.Min(penTipY, tailY), Math.Min(c, shY)), maxY = Math.Max(Math.Max(c, tailY), shY);
        var box = new SKRectI((int)Math.Floor(minX - margin), (int)Math.Floor(minY - margin), (int)Math.Ceiling(maxX + margin), (int)Math.Ceiling(maxY + margin));
        box = new SKRectI(Math.Max(box.Left, 0), Math.Max(box.Top, 0), Math.Min(box.Right, _side), Math.Min(box.Bottom, _side));

        // Clear what the last frame drew plus the new area, then draw clipped to the new area.
        var union = new SKRectI(Math.Min(_drawn.Left, box.Left), Math.Min(_drawn.Top, box.Top), Math.Max(_drawn.Right, box.Right), Math.Max(_drawn.Bottom, box.Bottom));
        g.Save(); g.ClipRect(SKRect.Create(union.Left, union.Top, union.Width, union.Height)); g.Clear(SKColors.Transparent); g.Restore();
        g.Save(); g.ClipRect(SKRect.Create(box.Left, box.Top, box.Width, box.Height));
        _drawn = box;
        PenPainter.Paint(g, c, c, _tx, _ty, _pressure, _lift, _s.Eraser, cfg, scale, len, _dpi);
        g.Restore();
        g.Flush();
    }

    // ---- cursor lead -------------------------------------------------------------------------

    double _vx, _vy;          // cursor velocity, px/s (smoothed)
    int _lastX, _lastY;
    long _lastMoveTs;

    // Optional: the hardware cursor is always ahead of anything composed by DWM, so extrapolate
    // along the current velocity by a user-set number of milliseconds.
    void Lead(ref POINT p)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        double dt = (now - _lastMoveTs) / (double)System.Diagnostics.Stopwatch.Frequency;
        if (dt >= 0.1 || Math.Abs(p.X - _lastX) + Math.Abs(p.Y - _lastY) > 400) { _vx = _vy = 0; }
        else if (dt > 0.001)
        {
            _vx += ((p.X - _lastX) / dt - _vx) * 0.4;
            _vy += ((p.Y - _lastY) / dt - _vy) * 0.4;
        }
        if (dt > 0.001) { _lastX = p.X; _lastY = p.Y; _lastMoveTs = now; }
        double lead = Math.Clamp(Settings.Current.PredictionMs, 0, 10) / 1000.0;
        p.X += (int)Math.Round(_vx * lead);
        p.Y += (int)Math.Round(_vy * lead);
    }

    /// <summary>Renders the pen at a row of sample tilts into a PNG, to check its look without a tablet.</summary>
    public void Snapshot(string file)
    {
        _memDc = CreateCompatibleDC(IntPtr.Zero);
        var cfg = Settings.Current;
        double scale = cfg.Scale * _dpi, len = PenLength * scale, margin = Math.Max(24 * scale, len * PenShape.HalfWidth) + 10;
        EnsureBuffer((int)Math.Ceiling(2 * (len + margin + 3 * scale)));
        (double, double)[] poses = { (0, 0), (20, 0), (45, 0), (60, 0), (-40, 0), (0, 40), (0, -40), (35, 35), (-35, -35), (60, -30) };
        using var sheet = new SKBitmap(_side / 2 * poses.Length, _side);
        using (var sg = new SKCanvas(sheet))
        {
            sg.Clear(new SKColor(150, 160, 150));
            for (int i = 0; i < poses.Length; i++)
            {
                (_tx, _ty) = poses[i]; _pressure = i % 2 == 0 ? 0.6 : 0;
                Draw(cfg, scale, len, margin);
                using var img = _surface!.Snapshot();
                sg.DrawImage(img, i * _side / 2 - _side / 4, 0);
            }
        }
        using var data = sheet.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = System.IO.File.Create(file);
        data.SaveTo(fs);
    }

    // ---- bench -------------------------------------------------------------------------------

    TimeSpan _benchCpu0;
    double _benchT0;
    int _benchFrames;

    // --bench: drive the pen with synthetic tilt and pressure for 6 s (after 2 s warm-up) and log the cost.
    bool BenchStep(double t)
    {
        _s.InRange = true; _s.HasTilt = true; _s.LastReportTick = Environment.TickCount64;
        _s.TiltX = 45 * Math.Sin(t * 3); _s.TiltY = 35 * Math.Cos(t * 2);
        _s.Tip = true; _s.Pressure = 0.5 + 0.5 * Math.Sin(t * 5);
        if (t < 2) return false;
        var cpuNow = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
        if (_benchFrames++ == 0) { _benchCpu0 = cpuNow; _benchT0 = t; return false; }
        if (t < 8) return false;
        double dt = t - _benchT0, cpu = (cpuNow - _benchCpu0).TotalSeconds / dt * 100;
        Log.Write($"bench: {(_benchFrames - 1) / dt:F1} fps, {cpu:F1}% of one core, buffer {_side} px, scale {Settings.Current.Scale:F1}");
        BenchDone?.Invoke();
        return true;
    }

    // ---- interop -----------------------------------------------------------------------------

    const uint WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOPMOST = 0x8;
    const uint WS_POPUP = 0x80000000;
    const int SW_HIDE = 0, SW_SHOWNOACTIVATE = 4;

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; public uint lPrivate; }
    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight; public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowExW(uint ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT dst, ref SIZE size, IntPtr hdcSrc, ref POINT src, uint key, ref BLENDFUNCTION blend, uint flags);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] static extern bool PeekMessageW(out MSG m, IntPtr h, uint min, uint max, uint remove);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessageW(ref MSG m);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
}

/// <summary>--stats / --bench: once a second, log frame pacing, redraws, pen reports and tilt changes.</summary>
static class Stats
{
    public static bool On;
    public static int Redraws, TiltChanges;
    static int _frames;
    static long _t0, _last, _reports0;
    static double _maxGap, _minTx = 1e9, _maxTx = -1e9;

    public static void Frame(PenState s, double shownTiltX)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        double f = System.Diagnostics.Stopwatch.Frequency;
        if (_t0 == 0 || (now - _last) / f > 0.5) { _t0 = _last = now; _reports0 = s.ReportCount; _frames = 0; _maxGap = 0; Redraws = 0; TiltChanges = 0; }
        _maxGap = Math.Max(_maxGap, (now - _last) / f * 1000);
        _last = now; _frames++;
        _minTx = Math.Min(_minTx, shownTiltX); _maxTx = Math.Max(_maxTx, shownTiltX);
        if ((now - _t0) / f < 1) return;
        Log.Write($"stats: frames {_frames}, redraws {Redraws}, max frame gap {_maxGap:F0} ms, reports {s.ReportCount - _reports0}, raw tilt changes {TiltChanges}, shown tiltX {_minTx:F1}..{_maxTx:F1}, inRange {s.InRange}");
        _t0 = now; _frames = 0; Redraws = 0; TiltChanges = 0; _maxGap = 0; _reports0 = s.ReportCount; _minTx = 1e9; _maxTx = -1e9;
    }
}
