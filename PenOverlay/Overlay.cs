using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;

namespace PenOverlay;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        bool bench = Array.IndexOf(args, "--bench") >= 0;
        Stats.On = bench || Array.IndexOf(args, "--stats") >= 0;
        Log.Reset();
        Settings.Load();
        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) => Log.Write("Unhandled: " + e.Exception);

        var settingsWindow = new SettingsWindow();
        void ShowSettings() { settingsWindow.Show(); settingsWindow.WindowState = System.Windows.WindowState.Normal; settingsWindow.Activate(); }

        using var tray = new System.Windows.Forms.NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "Pen Overlay",
            Visible = true,
        };
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Settings…", null, (_, _) => ShowSettings());
        menu.Items.Add("Quit", null, (_, _) => app.Shutdown());
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => ShowSettings();

        int snap = Array.IndexOf(args, "--snapshot"); // --snapshot <file.png>: render sample poses and exit
        if (snap >= 0 && snap + 1 < args.Length) { new Overlay(false).Snapshot(args[snap + 1]); return; }

        new Overlay(bench).Start();
        if (!bench) ShowSettings();
        app.Run();
        Settings.Save();
    }
}

/// <summary>
/// The virtual pen: a transparent, topmost, click-through layered window drawn on its own thread.
///
/// Each frame the pen is drawn (GDI+) into an off-screen buffer and handed to the window with one
/// UpdateLayeredWindow call that sets position, size and pixels together. Only the pen's bounding
/// box is sent, and because position and picture change atomically the tip cannot wobble against
/// the cursor. (The earlier WPF window had to re-render a 1300 px square through WPF's render
/// thread and dropped frames; moving it and redrawing it were also two separate, unsynchronised steps.)
/// </summary>
sealed unsafe class Overlay
{
    // Base dimensions in pixels at scale 1.0 and 96 dpi.
    const double PenLength = 300;
    const int TimeoutMs = 250; // treat the pen as gone if no report for this long

    readonly PenInput _input = new();
    readonly PenState _s;
    readonly bool _bench;
    readonly AutoResetEvent _wake = new(false);
    volatile bool _dirty = true;

    IntPtr _hwnd, _memDc, _dib, _oldBmp, _bits;
    int _side;                 // buffer is _side x _side pixels, tip at its centre
    Bitmap? _bmp;
    Graphics? _g;
    Rectangle _drawn;          // what the buffer currently holds
    bool _shown;
    double _dpi = 1;

    public Overlay(bool bench) { _bench = bench; _s = _input.State; }

    public void Start()
    {
        Settings.Changed += () => { _dirty = true; _wake.Set(); };
        _input.Wake = () => _wake.Set();
        _input.Start();
        new Thread(Run) { IsBackground = true, Name = "PenOverlay render" }.Start();
    }

    void Run()
    {
        try
        {
            _dpi = Math.Max(1, GetDpiForSystem() / 96.0);
            _hwnd = CreateWindowExW(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
                "Static", "PenOverlay", WS_POPUP, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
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
            _lift += ((_s.Tip ? 0 : _s.Hover * cfg.HoverLift * _dpi) - _lift) * 0.4;
        }
        _wasActive = active;
        _lastStepTs = nowTs;

        redraw = _dirty || Math.Abs(_tx - _dTx) > 0.02 || Math.Abs(_ty - _dTy) > 0.02 ||
                 Math.Abs(_pressure - _dPressure) > 0.002 || Math.Abs(_lift - _dLift) > 0.1 || _s.Eraser != _dEraser;
        return _alpha > 0;
    }

    // ---- drawing -----------------------------------------------------------------------------

    static readonly Color Body = Color.FromArgb(255, 45, 48, 54), BodyEraser = Color.FromArgb(255, 200, 110, 120),
        Cap = Color.FromArgb(255, 84, 88, 98), CapEraser = Color.FromArgb(255, 225, 150, 158),
        Outline = Color.FromArgb(220, 245, 245, 245), Shadow = Color.FromArgb(70, 0, 0, 0), Accent = Color.FromArgb(240, 60, 160, 255);

    void EnsureBuffer(int side)
    {
        if (side == _side && _g != null) return;
        _g?.Dispose(); _bmp?.Dispose();
        if (_dib != IntPtr.Zero) { SelectObject(_memDc, _oldBmp); DeleteObject(_dib); }
        var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = side, biHeight = -side, biPlanes = 1, biBitCount = 32 };
        _dib = CreateDIBSection(_memDc, ref bi, 0, out _bits, IntPtr.Zero, 0);
        _oldBmp = SelectObject(_memDc, _dib);
        _bmp = new Bitmap(side, side, side * 4, System.Drawing.Imaging.PixelFormat.Format32bppPArgb, _bits);
        _g = Graphics.FromImage(_bmp);
        _g.SmoothingMode = SmoothingMode.AntiAlias;
        _g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        _side = side;
        _drawn = new Rectangle(0, 0, side, side);
        new Span<byte>((void*)_bits, side * side * 4).Clear();
    }

    void Present(bool redraw, bool raise)
    {
        var cfg = Settings.Current;
        double scale = cfg.Scale * _dpi, len = PenLength * scale;
        double margin = Math.Max(24 * scale, len * PenShape.HalfWidth) + 10;
        double trailMax = cfg.MotionTrail > 0.005 ? len : 0;
        EnsureBuffer((int)Math.Ceiling(2 * (len + cfg.HoverLift * _dpi + margin + 3 * scale + trailMax)));

        if (!GetCursorPos(out POINT p)) return;
        Lead(ref p);
        bool hadTrail = _trailCount > 0;
        UpdateTrail(p, cfg, scale, trailMax);
        if (redraw || _drawn.IsEmpty || hadTrail || _trailCount > 0) Draw(cfg, scale, len, margin);
        int c = _side / 2;
        var dst = new POINT { X = p.X + _drawn.X - c, Y = p.Y + _drawn.Y - c };
        var size = new SIZE { cx = _drawn.Width, cy = _drawn.Height };
        var src = new POINT { X = _drawn.X, Y = _drawn.Y };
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
        var g = _g!;

        // Pen axis in tablet space (x right, y toward user, z up), from tip to tail.
        double ax = Math.Tan(Math.Clamp(_tx, -80, 80) * Math.PI / 180);
        double ay = Math.Tan(Math.Clamp(_ty, -80, 80) * Math.PI / 180);
        double n = Math.Sqrt(ax * ax + ay * ay + 1);
        double dx = ax / n, dy = ay / n, dz = 1 / n;
        // Oblique projection: looking down at the surface from the camera elevation.
        double el = Math.Clamp(cfg.CameraElevation, 5, 90) * Math.PI / 180;
        double axX = dx * len, axY = (dy * Math.Sin(el) - dz * Math.Cos(el)) * len;   // tip -> tail on screen
        double grX = dx * len, grY = dy * Math.Sin(el) * len;                         // shadow = footprint

        float c = _side / 2f;
        var tip = new PointF(c, c);
        var penTip = new PointF(c, c - (float)_lift);
        var tail = new PointF(penTip.X + (float)axX, penTip.Y + (float)axY);
        float off = (float)(3 * scale);
        var shadowEnd = new PointF(c + (float)grX + off, c + (float)grY + off);

        // Bounding box of everything drawn this frame.
        float minX = Math.Min(Math.Min(tip.X, tail.X), shadowEnd.X), maxX = Math.Max(Math.Max(tip.X, tail.X), shadowEnd.X);
        float minY = Math.Min(Math.Min(penTip.Y, tail.Y), Math.Min(tip.Y, shadowEnd.Y)), maxY = Math.Max(Math.Max(tip.Y, tail.Y), shadowEnd.Y);
        float bx0 = minX, by0 = minY, bx1 = maxX, by1 = maxY;
        for (int i = 0; i < _trailCount; i++)
        {
            minX = Math.Min(minX, bx0 + _trail[i].X); maxX = Math.Max(maxX, bx1 + _trail[i].X);
            minY = Math.Min(minY, by0 + _trail[i].Y); maxY = Math.Max(maxY, by1 + _trail[i].Y);
        }
        var box = Rectangle.FromLTRB((int)Math.Floor(minX - margin), (int)Math.Floor(minY - margin),
                                     (int)Math.Ceiling(maxX + margin), (int)Math.Ceiling(maxY + margin));
        box.Intersect(new Rectangle(0, 0, _side, _side));

        g.ResetClip();
        g.SetClip(Rectangle.Union(_drawn, box));
        g.Clear(Color.Transparent);
        g.SetClip(box);
        _drawn = box;

        // Fake 3D: the silhouette is the profile of a solid of revolution. Seen at an angle, each
        // circular cross-section becomes an ellipse, so an upright pen looks like a short, full-bodied
        // pen with its end face showing, not like a squashed picture.
        double towardCamera = dy * Math.Cos(el) + dz * Math.Sin(el); // axis . view direction
        if (cfg.ShowShadow)
        {
            // Shadow: the same solid lit from straight above, lying on the surface, then seen from the camera.
            using var shadow = PenShape.Solid(grX, dy * len, len, dz, out _);
            using var sm = new Matrix(1, 0, 0, (float)Math.Sin(el), c + off, c + off);
            shadow.Transform(sm);
            using var sb = new SolidBrush(Shadow);
            g.FillPath(sb, shadow);
        }
        using (var pen = PenShape.Solid(axX, axY, len, Math.Abs(towardCamera), out GraphicsPath cap))
        using (cap)
        using (var place = new Matrix(1, 0, 0, 1, penTip.X, penTip.Y))
        using (var bodyBrush = new SolidBrush(_s.Eraser ? BodyEraser : Body))
        using (var capBrush = new SolidBrush(_s.Eraser ? CapEraser : Cap))
        using (var edge = new Pen(Outline, (float)Math.Max(3, 2.4 * scale)) { LineJoin = LineJoin.Round })
        using (var thin = new Pen(Outline, (float)Math.Max(1, 0.6 * scale)))
        {
            pen.Transform(place); cap.Transform(place);
            // Motion trail: faint copies behind the pen, farthest first.
            var bodyColor = _s.Eraser ? BodyEraser : Body;
            for (int i = _trailCount - 1; i >= 0; i--)
            {
                using var ghost = new SolidBrush(Color.FromArgb((int)(255 * _trailAlpha[i]), bodyColor));
                var state = g.Save();
                g.TranslateTransform(_trail[i].X, _trail[i].Y);
                g.FillPath(ghost, pen);
                g.Restore(state);
            }
            g.DrawPath(edge, pen);
            g.FillPath(bodyBrush, pen);
            if (towardCamera > 0.02) { g.FillPath(capBrush, cap); g.DrawPath(thin, cap); } // end face of the tail
        }

        // Contact / pressure indicator.
        using var accentBrush = new SolidBrush(Accent);
        if (cfg.ShowPressureRing && _pressure > 0.005)
        {
            float r = (float)((4 + _pressure * 18) * scale), ry = (float)(r * Math.Sin(el));
            using var ring = new Pen(Accent, 2);
            g.DrawEllipse(ring, c - r, c - ry, 2 * r, 2 * ry);
        }
        float d = (float)(2 * _dpi);
        g.FillEllipse(accentBrush, c - d, c - d, 2 * d, 2 * d);
        g.Flush();
    }

    // ---- motion trail -----------------------------------------------------------------------

    const int TrailGhosts = 12, TrailFrames = 6;
    readonly PointF[] _trail = new PointF[TrailGhosts];   // ghost offsets from the current tip, px
    readonly float[] _trailAlpha = new float[TrailGhosts];
    int _trailCount;
    readonly POINT[] _hist = new POINT[TrailFrames + 1];  // cursor position 0..TrailFrames frames ago
    long _trailTs;

    // During fast moves the pen jumps tens of pixels per frame and reads as separate pens. Faint
    // copies along the path it travelled over the last few frames bridge the gap and fade out.
    // The pen itself always stays sharp, and there is no trail while the tip is down (drawing
    // needs a clear tip). Slow moves get no trail simply because the copies sit under the pen.
    void UpdateTrail(POINT p, Settings cfg, double scale, double trailMax)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_bench) // synthetic fast circular motion so --bench includes the trail's cost
        {
            double t = now / (double)System.Diagnostics.Stopwatch.Frequency;
            p.X = (int)(800 * Math.Cos(t * 6)); p.Y = (int)(500 * Math.Sin(t * 6));
        }
        bool stale = (now - _trailTs) > System.Diagnostics.Stopwatch.Frequency / 10; // history is from an earlier visit
        _trailTs = now;
        for (int i = TrailFrames; i > 0; i--) _hist[i] = stale ? p : _hist[i - 1];
        _hist[0] = p;

        _trailCount = 0;
        double strength = Math.Clamp(cfg.MotionTrail, 0, 1);
        if (strength < 0.005 || trailMax <= 0 || _s.Tip) return;
        for (int j = 1; j <= TrailGhosts; j++)
        {
            double t = j * (double)TrailFrames / TrailGhosts; // frames back
            int i0 = Math.Min((int)t, TrailFrames - 1);
            double f = t - i0;
            double x = _hist[i0].X + (_hist[i0 + 1].X - _hist[i0].X) * f - p.X;
            double y = _hist[i0].Y + (_hist[i0 + 1].Y - _hist[i0].Y) * f - p.Y;
            double dist = Math.Sqrt(x * x + y * y);
            if (dist > trailMax) break;
            double a = strength * 0.5 * (1 - t / (TrailFrames + 1.0)) * Math.Clamp(dist / (20 * scale), 0, 1);
            if (a < 0.01) continue;
            _trail[_trailCount] = new PointF((float)x, (float)y);
            _trailAlpha[_trailCount++] = (float)a;
        }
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
        double lead = Math.Clamp(Settings.Current.LeadMs, 0, 60) / 1000.0;
        p.X += (int)Math.Round(_vx * lead);
        p.Y += (int)Math.Round(_vy * lead);
    }

    /// <summary>Renders the pen at a row of sample tilts into a PNG, to check its look without a tablet.</summary>
    public void Snapshot(string file)
    {
        _memDc = CreateCompatibleDC(IntPtr.Zero);
        var cfg = Settings.Current;
        double scale = cfg.Scale * _dpi, len = PenLength * scale, margin = Math.Max(24 * scale, len * PenShape.HalfWidth) + 10;
        EnsureBuffer((int)Math.Ceiling(2 * (len + margin + 3 * scale + len)));
        (double, double)[] poses = { (0, 0), (20, 0), (45, 0), (60, 0), (-40, 0), (0, 40), (0, -40), (35, 35), (-35, -35), (60, -30) };
        using var sheet = new Bitmap(_side / 2 * poses.Length, _side);
        using (var sg = Graphics.FromImage(sheet))
        {
            sg.Clear(Color.FromArgb(150, 160, 150));
            for (int i = 0; i < poses.Length; i++)
            {
                (_tx, _ty) = poses[i]; _pressure = i % 2 == 0 ? 0.6 : 0;
                _trailCount = 0;
                if (i >= 7) // last poses: as if moving fast to the right, trail at full strength
                    for (int j = 1; j <= TrailGhosts; j++)
                    {
                        _trail[_trailCount] = new PointF(-j * 30f, j * 5f);
                        _trailAlpha[_trailCount++] = (float)(0.5 * (1 - j / (TrailGhosts + 1.0)));
                    }
                Draw(cfg, scale, len, margin);
                sg.DrawImage(_bmp!, i * _side / 2 - _side / 4, 0);
            }
        }
        sheet.Save(file, System.Drawing.Imaging.ImageFormat.Png);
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
        System.Windows.Application.Current.Dispatcher.BeginInvoke(new Action(() => System.Windows.Application.Current.Shutdown()));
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

/// <summary>
/// The pen silhouette. Loaded from "pen.svg" next to the exe if present, otherwise from the built-in
/// copy (Assets/pen.svg). The SVG must hold one path drawn with the tip at the bottom centre and the
/// pen pointing straight up; only M L H V C S Z commands are understood.
/// </summary>
static class PenShape
{
    static PenShape() { using var unit = Load(); }

    /// <summary>Half the pen's width as a fraction of its length.</summary>
    public static double HalfWidth { get; private set; }

    const int Slices = 64;
    static float[] _radius = Array.Empty<float>(); // profile: radius at each slice, in units of the length

    /// <summary>
    /// Outline of the pen as a solid of revolution, tip at the origin. (ax, ay) is the projected axis
    /// (tip to tail, pixels), <paramref name="len"/> the true length, and <paramref name="k"/> = |axis . view
    /// direction|: 0 seen from the side, 1 seen end-on. The result is the union (winding fill) of the
    /// projected cross-sections; <paramref name="cap"/> is the tail's end face.
    /// </summary>
    public static GraphicsPath Solid(double ax, double ay, double len, double k, out GraphicsPath cap)
    {
        double l = Math.Sqrt(ax * ax + ay * ay);
        double ux = l > 1e-6 ? ax / l : 0, uy = l > 1e-6 ? ay / l : -1;
        var path = new GraphicsPath(FillMode.Winding);
        // Local frame: x across the pen, y along the projected axis. Slice i is an ellipse centred on
        // (0, cy[i]) with radii (rx[i], ry[i]). Their union is symmetric and has one half-width per
        // height, so trace that directly as a single polygon instead of drawing every ellipse:
        // halfWidth(y) = max over slices of rx * sqrt(1 - ((y - cy) / ry)^2).
        Span<float> cy = stackalloc float[Slices + 1], rx = stackalloc float[Slices + 1], ry = stackalloc float[Slices + 1];
        float lo = 0, hi = (float)l;
        for (int i = 0; i <= Slices; i++)
        {
            cy[i] = (float)(l * i / Slices); rx[i] = (float)(_radius[i] * len); ry[i] = (float)Math.Max(rx[i] * k, 0.05);
            lo = Math.Min(lo, cy[i] - ry[i]); hi = Math.Max(hi, cy[i] + ry[i]);
        }
        const int Rows = 72;
        var side = new PointF[2 * (Rows + 1)];
        for (int j = 0; j <= Rows; j++)
        {
            // Cosine spacing: more rows near both ends, where the outline turns fastest.
            float y = lo + (hi - lo) * (float)((1 - Math.Cos(Math.PI * j / Rows)) / 2), w = 0;
            for (int i = 0; i <= Slices; i++)
            {
                float t = (y - cy[i]) / ry[i];
                if (t > -1 && t < 1) w = Math.Max(w, rx[i] * MathF.Sqrt(1 - t * t));
            }
            // Between slices the thin ellipses of a side-on view leave dips; the straight profile fills them.
            if (l > 0.5 && y >= 0 && y <= l)
            {
                float f = (float)(y / l * Slices); int i0 = Math.Min((int)f, Slices - 1);
                w = Math.Max(w, rx[i0] + (rx[i0 + 1] - rx[i0]) * (f - i0));
            }
            side[j] = new PointF(w, y);
            side[side.Length - 1 - j] = new PointF(-w, y);
        }
        path.AddPolygon(side);
        cap = new GraphicsPath();
        float cr = (float)(_radius[Slices] * len), cry = (float)Math.Max(cr * k, 0.01);
        cap.AddEllipse(-cr, (float)l - cry, 2 * cr, 2 * cry);
        using var m = new Matrix((float)-uy, (float)ux, (float)ux, (float)uy, 0, 0);
        path.Transform(m); cap.Transform(m);
        return path;
    }

    static GraphicsPath Load()
    {
        try
        {
            string file = System.IO.Path.Combine(AppContext.BaseDirectory, "pen.svg");
            if (System.IO.File.Exists(file))
            {
                var custom = Parse(System.IO.File.ReadAllText(file));
                Log.Write("Pen shape: pen.svg next to the exe");
                return custom;
            }
        }
        catch (Exception e) { Log.Write("pen.svg could not be used (" + e.Message + "); using the built-in shape"); }
        using var res = typeof(PenShape).Assembly.GetManifestResourceStream("PenOverlay.Assets.pen.svg")!;
        using var reader = new System.IO.StreamReader(res);
        return Parse(reader.ReadToEnd());
    }

    static GraphicsPath Parse(string svg)
    {
        var dm = System.Text.RegularExpressions.Regex.Match(svg, "<path[^>]*?\\sd=\"([^\"]+)\"");
        if (!dm.Success) throw new FormatException("no <path d=...> found");
        var path = new GraphicsPath(FillMode.Winding);
        var tokens = System.Text.RegularExpressions.Regex.Matches(dm.Groups[1].Value,
            "[A-Za-z]|[-+]?(?:\\d*\\.\\d+|\\d+)(?:[eE][-+]?\\d+)?");
        int i = 0;
        char cmd = ' ';
        float cx = 0, cy = 0, sx = 0, sy = 0, lx = 0, ly = 0; // current point, subpath start, last control point
        bool lastCurve = false;
        float Num() => float.Parse(tokens[i++].Value, System.Globalization.CultureInfo.InvariantCulture);
        while (i < tokens.Count)
        {
            if (char.IsLetter(tokens[i].Value[0])) cmd = tokens[i++].Value[0];
            bool rel = char.IsLower(cmd);
            float ox = rel ? cx : 0, oy = rel ? cy : 0;
            bool curve = false;
            switch (char.ToUpperInvariant(cmd))
            {
                case 'M': cx = ox + Num(); cy = oy + Num(); sx = cx; sy = cy; path.StartFigure(); cmd = rel ? 'l' : 'L'; break;
                case 'L': { float x = ox + Num(), y = oy + Num(); path.AddLine(cx, cy, x, y); cx = x; cy = y; break; }
                case 'H': { float x = ox + Num(); path.AddLine(cx, cy, x, cy); cx = x; break; }
                case 'V': { float y = oy + Num(); path.AddLine(cx, cy, cx, y); cy = y; break; }
                case 'C':
                case 'S':
                {
                    float x1, y1;
                    if (char.ToUpperInvariant(cmd) == 'C') { x1 = ox + Num(); y1 = oy + Num(); }
                    else { x1 = lastCurve ? 2 * cx - lx : cx; y1 = lastCurve ? 2 * cy - ly : cy; }
                    float x2 = ox + Num(), y2 = oy + Num(), x = ox + Num(), y = oy + Num();
                    path.AddBezier(cx, cy, x1, y1, x2, y2, x, y);
                    lx = x2; ly = y2; cx = x; cy = y; curve = true;
                    break;
                }
                case 'Z': path.CloseFigure(); cx = sx; cy = sy; break;
                default: throw new FormatException("unsupported path command '" + cmd + "'");
            }
            lastCurve = curve;
        }
        path.CloseAllFigures();

        // Normalise: tip (bottom centre) at the origin, tail at y = 1, x in units of the length.
        var b = path.GetBounds();
        if (b.Height <= 0) throw new FormatException("empty path");
        using var m = new Matrix(1 / b.Height, 0, 0, -1 / b.Height, -(b.Left + b.Width / 2) / b.Height, b.Bottom / b.Height);
        path.Transform(m);
        HalfWidth = b.Width / 2 / b.Height;

        // Radius profile: half the silhouette's width at each height.
        using var flat = (GraphicsPath)path.Clone();
        flat.Flatten(null, 0.0005f);
        var pts = flat.PathPoints;
        var radius = new float[Slices + 1];
        for (int s = 0; s <= Slices; s++)
        {
            float y = Math.Clamp((float)s / Slices, 0.0005f, 0.9995f), min = 0, max = 0;
            for (int j = 0; j < pts.Length; j++)
            {
                PointF p = pts[j], q = pts[(j + 1) % pts.Length];
                if ((p.Y - y) * (q.Y - y) > 0 || p.Y == q.Y) continue;
                float x = p.X + (q.X - p.X) * (y - p.Y) / (q.Y - p.Y);
                min = Math.Min(min, x); max = Math.Max(max, x);
            }
            radius[s] = (max - min) / 2;
        }
        radius[0] = 0;
        _radius = radius;
        Log.Write($"Pen shape: half width {HalfWidth:F4} of length, tail radius {radius[Slices]:F4}, mid {radius[Slices / 2]:F4}, points {pts.Length}");
        return path;
    }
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
