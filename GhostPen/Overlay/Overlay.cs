using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using SkiaSharp;

namespace GhostPen;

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

    readonly PenInput _input = new();
    readonly PenState _s;
    readonly PenMotion _m;
    readonly bool _bench;
    readonly Bench _benchRun = new();
    readonly AutoResetEvent _wake = new(false);
    readonly PenTrace _trace = new();
    volatile bool _dirty = true;

    /// <summary>Called on the render thread when --bench has finished.</summary>
    public Action? BenchDone;

    IntPtr _hwnd, _memDc, _dib, _oldBmp, _bits;
    int _side;                 // buffer is _side x _side pixels, tip at its centre
    SKSurface? _surface;
    SKRectI _drawn;            // what the buffer currently holds
    bool _shown;
    double _dpi = 1;

    public Overlay(bool bench) { _bench = bench; _s = _input.State; _m = new PenMotion(_s); }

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
                if (_bench && _benchRun.Step(_s, clock.Elapsed.TotalSeconds, $"buffer {_side} px" + (Settings.Current.ShowTrace ? ", PEN TRACE on (moving in a circle)" : "")))
                { BenchDone?.Invoke(); return; }

                bool visible = Step(out bool redraw);
                if (!visible)
                {
                    if (_shown) { ShowWindow(_hwnd, SW_HIDE); _shown = false; }
                    // The pen is gone but its trace is still going away: keep drawing until it has.
                    if (_trace.Active)
                    {
                        if (Settings.Current.ShowTrace) _trace.Present(NowMs(), TraceWidth(Settings.Current), _hwnd, false);
                        else _trace.Clear();
                        DwmFlush();
                        continue;
                    }
                    // Nothing to draw: sleep until the input thread sees the pen (or a setting changes).
                    _input.WakeRequested = true;
                    _wake.WaitOne(250);
                    continue;
                }

                Present(redraw, raise: frame++ % 60 == 0);
                if (Stats.On) Stats.Frame(_s, _m.Tx);
                DwmFlush(); // wait for the next screen refresh
            }
        }
        catch (Exception e) { Log.Write("Unhandled (render thread): " + e); }
    }

    // ---- state -------------------------------------------------------------------------------

    bool _raster;              // Snapshot(): draw into plain memory instead of a GDI bitmap
    double _dTx, _dTy, _dPressure, _dLift; // values at the last redraw
    bool _dEraser;

    /// <summary>Advances smoothing; returns true while the pen is visible. <paramref name="redraw"/>: the picture changed.</summary>
    bool Step(out bool redraw)
    {
        bool visible = _m.Step(_dpi);
        bool tilt = !Settings.Current.ManualTilt && (Math.Abs(_m.Tx - _dTx) > 0.02 || Math.Abs(_m.Ty - _dTy) > 0.02); // MANUAL TILTING: tilt is not drawn
        redraw = _dirty || tilt || Math.Abs(_m.Pressure - _dPressure) > 0.002 || Math.Abs(_m.Lift - _dLift) > 0.1 || _s.Eraser != _dEraser;
        return visible;
    }

    // ---- drawing -----------------------------------------------------------------------------

    void EnsureBuffer(int side)
    {
        if (side == _side && _surface != null) return;
        _surface?.Dispose();
        _side = side;
        _drawn = new SKRectI(0, 0, side, side);
        if (_raster) { _surface = SKSurface.Create(new SKImageInfo(side, side, SKColorType.Bgra8888, SKAlphaType.Premul)); return; }
        if (_dib != IntPtr.Zero) { SelectObject(_memDc, _oldBmp); DeleteObject(_dib); }
        var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = side, biHeight = -side, biPlanes = 1, biBitCount = 32 };
        _dib = CreateDIBSection(_memDc, ref bi, 0, out _bits, IntPtr.Zero, 0);
        _oldBmp = SelectObject(_memDc, _dib);
        // The DIB is top-down, premultiplied BGRA: exactly what UpdateLayeredWindow wants.
        _surface = SKSurface.Create(new SKImageInfo(side, side, SKColorType.Bgra8888, SKAlphaType.Premul), _bits, side * 4);
        new Span<byte>((void*)_bits, side * side * 4).Clear();
    }

    int _ulwFails;

    void Present(bool redraw, bool raise)
    {
        var cfg = Settings.Current;
        double scale = cfg.Scale * _dpi, len = PenLength * scale;
        double margin = PenShape.Margin(PenShape.For(cfg.PenStyle), scale, len);
        EnsureBuffer((int)Math.Ceiling(2 * (len + cfg.HoverLift * _dpi + margin + 3 * scale)));
        if (redraw || _drawn.IsEmpty) Draw(cfg, scale, len, margin);

        // The pen's own position when its reports carry one and its mapping to the screen is known (the cursor stays
        // put over apps that take pen input themselves), else the cursor. For Wacom's own reports, the cursor tells
        // PenPosition which screen area the driver maps the tablet to.
        bool cursor = GetCursorPos(out POINT cur);
        if (cursor) PenPosition.Watch(_s, cur.X, cur.Y);
        POINT p;
        if (PenPosition.TryGet(_s, out int px, out int py)) { p = new POINT { X = px, Y = py }; Stats.FromPen++; }
        else if (cursor) p = cur;
        else return;
        if (_bench && cfg.ShowTrace)
        {
            // --bench with PEN TRACE: go round a circle at about 800 px/s, so the trace's cost is measured too.
            double a = NowMs() / 1000 * 4;
            p.X += (int)Math.Round(250 * Math.Cos(a));
            p.Y += (int)Math.Round(150 * Math.Sin(a));
        }
        Lead(ref p);
        int c = _side / 2;
        var dst = new POINT { X = p.X + _drawn.Left - c, Y = p.Y + _drawn.Top - c };
        var size = new SIZE { cx = _drawn.Width, cy = _drawn.Height };
        var src = new POINT { X = _drawn.Left, Y = _drawn.Top };
        var blend = new BLENDFUNCTION
        {
            BlendOp = 0, SourceConstantAlpha = (byte)Math.Round(255 * _m.Alpha * Math.Clamp(cfg.Opacity, 0, 1)), AlphaFormat = 1,
        };
        if (!UpdateLayeredWindow(_hwnd, IntPtr.Zero, ref dst, ref size, _memDc, ref src, 0, ref blend, 2))
        {
            // Not expected; if the pen ever freezes on screen, this says whether drawing failed.
            if (_ulwFails++ % 600 == 0) Log.Write($"UpdateLayeredWindow failed (error {Marshal.GetLastWin32Error()}), {_ulwFails} times so far");
        }
        if (!_shown) { ShowWindow(_hwnd, SW_SHOWNOACTIVATE); _shown = true; raise = true; }
        // Re-asserting topmost every frame fights with menus/tooltips; do it once a second.
        if (raise) SetWindowPos(_hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10 | 0x200);

        // PEN TRACE: the tip's path, only while the pen itself is in range (not the mouse with ALWAYS SHOW).
        if (cfg.ShowTrace)
        {
            double now = NowMs();
            if (_s.IsLive(Environment.TickCount64, 100)) _trace.Add(now, p.X, p.Y);
            _trace.Present(now, TraceWidth(cfg), _hwnd, raise);
        }
        else if (_trace.Active) _trace.Clear();
    }

    static double NowMs() => System.Diagnostics.Stopwatch.GetTimestamp() * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

    /// <summary>About 3 px at the default pen size and 100% scaling; thicker with a bigger pen.</summary>
    double TraceWidth(Settings cfg) => Math.Max(1.5, 2.5 * cfg.Scale * _dpi);

    void Draw(Settings cfg, double scale, double len, double margin)
    {
        _dirty = false;
        (_dTx, _dTy, _dPressure, _dLift, _dEraser) = (_m.Tx, _m.Ty, _m.Pressure, _m.Lift, _s.Eraser);
        Stats.Redraws++;
        var g = _surface!.Canvas;

        // Bounding box of everything drawn this frame (same projection as PenPainter.Paint).
        var (dx, dy, dz) = PenPainter.Axis(_m.Tx, _m.Ty, cfg);
        double el = Math.Clamp(cfg.CameraElevation, 5, 90) * Math.PI / 180;
        double axX = dx * len, axY = (dy * Math.Sin(el) - dz * Math.Cos(el)) * len;
        double grX = dx * len, grY = dy * Math.Sin(el) * len;
        float c = _side / 2f, off = (float)(3 * scale);
        float penTipY = c - (float)_m.Lift, tailX = c + (float)axX, tailY = penTipY + (float)axY;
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
        PenPainter.Paint(g, c, c, _m.Tx, _m.Ty, _m.Pressure, _m.Lift, _s.Eraser, cfg, scale, len, _dpi);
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

    /// <summary>Renders the pen at a row of sample tilts into a PNG, to check its look without a tablet (any OS).</summary>
    public void Snapshot(string file)
    {
        _raster = true;
        var cfg = Settings.Current;
        double scale = cfg.Scale * _dpi, len = PenLength * scale, margin = PenShape.All.Max(s => PenShape.Margin(s, scale, len));
        EnsureBuffer((int)Math.Ceiling(2 * (len + margin + 3 * scale)));
        (double, double)[] poses = { (0, 0), (20, 0), (45, 0), (60, 0), (-40, 0), (0, 40), (0, -40), (35, 35), (-35, -35), (60, -30) };
        // One row per pen style, top to bottom: DIGITAL, SHARP, FLAT.
        using var sheet = new SKBitmap(_side / 2 * poses.Length, _side * PenShape.All.Length);
        string style = cfg.PenStyle;
        using (var sg = new SKCanvas(sheet))
        {
            sg.Clear(new SKColor(150, 160, 150));
            for (int r = 0; r < PenShape.All.Length; r++)
            {
                cfg.PenStyle = PenShape.All[r].Id;
                for (int i = 0; i < poses.Length; i++)
                {
                    (_m.Tx, _m.Ty) = poses[i]; _m.Pressure = i % 2 == 0 ? 0.6 : 0;
                    Draw(cfg, scale, len, margin);
                    using var img = _surface!.Snapshot();
                    sg.DrawImage(img, i * _side / 2 - _side / 4, r * _side);
                }
            }
        }
        cfg.PenStyle = style;
        using var data = sheet.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = System.IO.File.Create(file);
        data.SaveTo(fs);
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
    [DllImport("user32.dll", SetLastError = true)] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT dst, ref SIZE size, IntPtr hdcSrc, ref POINT src, uint key, ref BLENDFUNCTION blend, uint flags);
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
