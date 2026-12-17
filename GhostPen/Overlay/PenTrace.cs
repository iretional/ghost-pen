using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace GhostPen;

/// <summary>
/// PEN TRACE (DISPLAY, Windows): a yellow line along the path of the pen tip while the pen is in range, each part of
/// it kept for half a second. It has its own layered window, just below the pen's: the pen's window is only as big
/// as the pen and moves with it, while the line can cross the screen. Each frame the line's bounding box is drawn
/// into a DIB section and handed over with one UpdateLayeredWindow call, like the pen. With no line left, the window
/// is hidden and nothing is drawn, so it costs nothing while the pen rests or is away.
/// The end of the line goes away smoothly: the oldest point is moved along the line to where the pen was exactly
/// half a second ago. A resting pen keeps two points at its place, when it got there and the latest frame, so the
/// line shrinks into the tip (and leaves no dot), and when the pen moves on, the end waits there for as long as
/// the pen did.
/// (Not the "motion trail" of faded pen copies that was removed on 2026-12-14; see NOTES.md section 7.)
/// </summary>
sealed unsafe class PenTrace
{
    public const double KeepMs = 500;
    public static readonly SKColor Color = new(0xFF, 0xD4, 0x00);

    struct Pt { public double T, X, Y; public bool Starts; } // Starts: the first point after a gap
    readonly List<Pt> _pts = new();
    double _lastSeen = double.MinValue;

    IntPtr _hwnd, _dc, _dib, _oldBmp, _bits;
    int _bw, _bh;
    SKSurface? _surface;
    bool _shown;
    readonly SKPath _path = new();
    readonly SKPaint _paint = new()
    {
        Color = Color, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round,
    };

    /// <summary>True while there is a line to show (or to take away).</summary>
    public bool Active => _pts.Count > 0 || _shown;

    /// <summary>The pen tip is at (x, y) now (physical pixels); called each frame while the pen is in range.</summary>
    public void Add(double nowMs, int x, int y)
    {
        bool gap = nowMs - _lastSeen > 100; // the pen was away
        _lastSeen = nowMs;
        if (_pts.Count > 0)
        {
            var l = _pts[^1];
            if (!gap && l.X == x && l.Y == y)
            {
                // Resting: keep the arrival point and move the second point's time along.
                if (_pts.Count >= 2 && !l.Starts && _pts[^2].X == x && _pts[^2].Y == y) { l.T = nowMs; _pts[^1] = l; return; }
                _pts.Add(new Pt { T = nowMs, X = x, Y = y });
                return;
            }
            if (Math.Abs(x - l.X) + Math.Abs(y - l.Y) > 600) gap = true; // a jump (another screen, a new position source)
        }
        _pts.Add(new Pt { T = nowMs, X = x, Y = y, Starts = gap || _pts.Count == 0 });
    }

    public void Clear() { _pts.Clear(); Hide(); }

    /// <summary>Draws the line as it is now and shows it just below <paramref name="penWindow"/>.</summary>
    public void Present(double nowMs, double width, IntPtr penWindow, bool raise)
    {
        // Drop what is older than half a second, keeping the newest dropped point: the end is cut between it and
        // the next one.
        double cut = nowMs - KeepMs;
        int old = 0;
        while (old < _pts.Count && _pts[old].T < cut) old++;
        if (old > 1) _pts.RemoveRange(0, old - 1);
        if (old > 0 && (_pts.Count == 1 || _pts[1].Starts)) _pts.RemoveAt(0);
        if (_pts.Count < 2) { if (_pts.Count == 1 && _pts[0].T < cut) _pts.Clear(); Hide(); return; }

        var first = _pts[0];
        if (first.T < cut)
        {
            var next = _pts[1];
            double f = (cut - first.T) / Math.Max(1e-6, next.T - first.T);
            first.X += (next.X - first.X) * f;
            first.Y += (next.Y - first.Y) * f;
        }

        double minX = first.X, minY = first.Y, maxX = first.X, maxY = first.Y;
        for (int i = 1; i < _pts.Count; i++)
        {
            var p = _pts[i];
            minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y); maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y);
        }
        int pad = (int)Math.Ceiling(width / 2 + 2);
        int left = (int)Math.Floor(minX) - pad, top = (int)Math.Floor(minY) - pad;
        int w = (int)Math.Ceiling(maxX) + pad - left, h = (int)Math.Ceiling(maxY) + pad - top;
        if (!Ensure(w, h)) return;

        // Each line through the midpoints of its points (smooth at frame-rate samples), drawn in the box's coordinates.
        _path.Reset();
        int start = 0;
        for (int i = 1; i <= _pts.Count; i++)
        {
            if (i < _pts.Count && !_pts[i].Starts) continue;
            AddLine(start == 0 ? first : _pts[start], start, i, left, top);
            start = i;
        }
        if (_path.IsEmpty) { Hide(); return; } // only a resting pen: nothing to show
        var g = _surface!.Canvas;
        g.Save();
        g.ClipRect(SKRect.Create(0, 0, w, h));
        g.Clear(SKColors.Transparent);
        _paint.StrokeWidth = (float)width;
        g.DrawPath(_path, _paint);
        g.Restore();
        g.Flush();

        var dst = new POINT { X = left, Y = top };
        var size = new SIZE { cx = w, cy = h };
        var src = new POINT();
        var blend = new BLENDFUNCTION { SourceConstantAlpha = 255, AlphaFormat = 1 };
        UpdateLayeredWindow(_hwnd, IntPtr.Zero, ref dst, ref size, _dc, ref src, 0, ref blend, 2);
        if (!_shown) { ShowWindow(_hwnd, SW_SHOWNOACTIVATE); _shown = true; raise = true; }
        // Just below the pen, which keeps itself on top.
        if (raise) SetWindowPos(_hwnd, penWindow, 0, 0, 0, 0, 0x1 | 0x2 | 0x10 | 0x200);
    }

    void AddLine(Pt first, int from, int to, int left, int top)
    {
        if (to - from < 2) return;
        bool moves = false;
        for (int i = from + 1; i < to && !moves; i++) moves = Math.Abs(_pts[i].X - first.X) + Math.Abs(_pts[i].Y - first.Y) > 0.5;
        if (!moves) return; // a line of no length would show as a round dot
        _path.MoveTo((float)(first.X - left), (float)(first.Y - top));
        for (int i = from + 1; i < to - 1; i++)
        {
            var a = _pts[i]; var b = _pts[i + 1];
            _path.QuadTo((float)(a.X - left), (float)(a.Y - top), (float)((a.X + b.X) / 2 - left), (float)((a.Y + b.Y) / 2 - top));
        }
        var end = _pts[to - 1];
        _path.LineTo((float)(end.X - left), (float)(end.Y - top));
    }

    /// <summary>The window and a buffer of at least w x h (grown in steps of 256 px).</summary>
    bool Ensure(int w, int h)
    {
        if (_hwnd == IntPtr.Zero)
        {
            _hwnd = CreateWindowExW(0x80000 | 0x20 | 0x8 | 0x80 | 0x08000000, // layered, transparent, topmost, tool window, no activate
                "Static", "Ghost Pen trace", 0x80000000, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (_hwnd == IntPtr.Zero) { Log.Write("Pen trace window creation failed: " + Marshal.GetLastWin32Error()); return false; }
            _dc = CreateCompatibleDC(IntPtr.Zero);
        }
        if (w <= _bw && h <= _bh && _surface != null) return true;
        Release();
        _bw = Math.Max(_bw, (w + 255) / 256 * 256);
        _bh = Math.Max(_bh, (h + 255) / 256 * 256);
        var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = _bw, biHeight = -_bh, biPlanes = 1, biBitCount = 32 };
        _dib = CreateDIBSection(_dc, ref bi, 0, out _bits, IntPtr.Zero, 0);
        if (_dib == IntPtr.Zero) { Log.Write($"Pen trace buffer {_bw} x {_bh} failed"); _bw = _bh = 0; return false; }
        _oldBmp = SelectObject(_dc, _dib);
        _surface = SKSurface.Create(new SKImageInfo(_bw, _bh, SKColorType.Bgra8888, SKAlphaType.Premul), _bits, _bw * 4);
        return true;
    }

    void Hide()
    {
        if (!_shown) return;
        ShowWindow(_hwnd, SW_HIDE);
        _shown = false;
        // A fast stroke across the screen can leave a big buffer: give it back.
        if ((long)_bw * _bh > 1024 * 1024) { Release(); _bw = _bh = 0; }
    }

    void Release()
    {
        _surface?.Dispose();
        _surface = null;
        if (_dib != IntPtr.Zero) { SelectObject(_dc, _oldBmp); DeleteObject(_dib); _dib = IntPtr.Zero; }
    }

    const int SW_HIDE = 0, SW_SHOWNOACTIVATE = 4;

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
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
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
}
