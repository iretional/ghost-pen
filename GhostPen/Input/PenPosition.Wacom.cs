using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace GhostPen;

/// <summary>
/// Where Wacom's driver puts the pen on screen, for Wacom's own reports: their X and Y are tablet units, and only the
/// driver knows which screen area the tablet covers right now.
/// The tablet area comes from the driver's Wintab system context (<c>WTInfo</c> from wintab32.dll, which the driver
/// installs; no Wintab context is opened, so no app's tablet input changes). Its screen area there is not enough:
/// with a tablet button set to switch displays, or per-app mappings, the driver maps the tablet to one monitor and
/// then another, while the context keeps saying the whole desktop. So the screen area is picked from the candidates
/// (each monitor, the whole desktop, the context's area, each also turned around for a left-handed tablet) by the
/// cursor: on frames where Windows moves the cursor, it is where the driver put the pen, and the candidate that puts
/// the pen there is the one in use. The position itself always comes from the pen's reports, so it keeps following
/// where the cursor stops (apps that take pen input themselves, such as Photoshop or ibis Paint); the cursor only
/// says which screen. Wintab and the monitors are read every 2 s on a thread-pool thread (a read takes about 0.6 ms).
/// </summary>
static unsafe partial class PenPosition
{
    const double MatchPx = 20;      // the cursor within this of a candidate's position: that candidate fits
    const double OffPx = 60;        // the one in use this far off: it no longer fits
    const int SwitchAfter = 3;      // frames in a row (2 for the first pick)

    sealed class TabletArea
    {
        public double X, Y, W, H; // in report units, Y from the top as in the reports
        public int MaxX, MaxY;
    }

    sealed class ScreenArea
    {
        public string Name = "";
        public RECT R;
        public bool TurnedAround;
    }

    static volatile TabletArea? _tablet;   // null: Wintab not read yet, missing, or in mouse mode
    static volatile bool _mouseMode, _wintabMissing;
    static volatile ScreenArea[] _screens = Array.Empty<ScreenArea>();
    static RECT? _sysArea;
    static Timer? _wacomTimer;
    static delegate* unmanaged<uint, uint, void*, uint> _wtInfo;
    static string? _wintabLogged;

    // Overlay thread only.
    static ScreenArea? _screen, _switchTo;
    static ScreenArea[]? _screensSeen;
    static int _streak, _switchesLogged, _lastCx = int.MinValue, _lastCy;

    static void StartWacom() => _wacomTimer ??= new Timer(_ => ReadWacom(), null, 0, 2000);

    /// <summary>The tablet area, or, without Wintab, the whole tablet as the reports give it. Null in mouse mode.</summary>
    static TabletArea? Tablet(PenState s)
    {
        StartWacom();
        if (_mouseMode) return null;
        var t = _tablet;
        if (t != null || !_wintabMissing) return t;
        return new TabletArea { X = s.XMin, Y = s.YMin, W = s.XMax - s.XMin, H = s.YMax - s.YMin, MaxX = s.XMax, MaxY = s.YMax };
    }

    static bool TryWacom(PenState s, out int x, out int y)
    {
        x = y = 0;
        var t = Tablet(s);
        var a = _screen;
        if (t == null || a == null || s.RawX > t.MaxX + 16 || s.RawY > t.MaxY + 16) return false;
        var (px, py) = Place(t, a, s.RawX, s.RawY);
        x = (int)Math.Round(px);
        y = (int)Math.Round(py);
        return true;
    }

    /// <summary>Like the cursor, the pen stops at the edge of the screen area when it leaves the tablet area.</summary>
    static (double X, double Y) Place(TabletArea t, ScreenArea a, double rx, double ry)
    {
        double fx = Math.Clamp((rx - t.X) / t.W, 0, 1), fy = Math.Clamp((ry - t.Y) / t.H, 0, 1);
        if (a.TurnedAround) { fx = 1 - fx; fy = 1 - fy; }
        return (a.R.Left + fx * (a.R.Right - a.R.Left - 1), a.R.Top + fy * (a.R.Bottom - a.R.Top - 1));
    }

    /// <summary>
    /// Called by the overlay once a frame with the cursor (physical pixels): picks the screen area the driver maps the
    /// tablet to. Only for devices Windows itself doesn't map.
    /// </summary>
    public static void Watch(PenState s, int cx, int cy)
    {
        if (!OperatingSystem.IsWindows() || !s.HasPosition || !s.InRange) return;
        long now = Environment.TickCount64;
        if (now - s.LastReportTick > 100 || s.PositionDevice != s.DeviceHandle) return;
        if (MapFor(s.PositionDevice, now).Ok) return; // Windows maps it
        var t = Tablet(s);
        var screens = _screens;
        if (!ReferenceEquals(screens, _screensSeen))
        {
            // Read again (monitors changed): keep the one in use if it is still there.
            _screensSeen = screens;
            var name = _screen?.Name;
            _screen = name == null ? null : Array.Find(screens, a => a.Name == name);
            _switchTo = null; _streak = 0;
        }
        bool moved = cx != _lastCx || cy != _lastCy;
        _lastCx = cx; _lastCy = cy;
        // Only frames where Windows moved the cursor say anything: with the pen in range, the driver put it there (or
        // an app let go of it, which also puts it at the pen). A cursor an app holds still says nothing.
        if (!moved || t == null || screens.Length == 0) return;

        ScreenArea? best = null;
        double bestErr = double.MaxValue, nowErr = double.MaxValue;
        foreach (var a in screens)
        {
            var (px, py) = Place(t, a, s.RawX, s.RawY);
            double e = Math.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy));
            if (e < bestErr) { best = a; bestErr = e; }
            if (a == _screen) nowErr = e;
        }
        // Another area fits and the one in use doesn't (where two areas overlap, both fit: nothing to decide).
        if (best == null || best == _screen || bestErr > MatchPx || (_screen != null && nowErr <= OffPx)) { _streak = 0; _switchTo = null; return; }
        if (best != _switchTo) { _switchTo = best; _streak = 0; }
        if (++_streak < (_screen == null ? SwitchAfter - 1 : SwitchAfter)) return;
        _screen = best; _switchTo = null; _streak = 0;
        if (_switchesLogged++ < 20)
            Log.Write($"Pen position: Wacom's driver maps the tablet to {best.Name} (the cursor is {bestErr:F0} px from there)" +
                      (_switchesLogged == 20 ? "; further changes aren't logged" : ""));
    }

    static void ReadWacom()
    {
        try
        {
            ReadWintab();
            _screens = Screens(_tablet == null ? null : _sysArea);
        }
        catch (Exception e) { Log.Write("Pen position: reading Wacom's mapping failed: " + e.Message); }
    }

    static void ReadWintab()
    {
        if (_wintabMissing) return;
        if (_wtInfo == null)
        {
            if (!NativeLibrary.TryLoad("wintab32.dll", out var lib) || !NativeLibrary.TryGetExport(lib, "WTInfoW", out var fn))
            {
                _wintabMissing = true;
                Log.Write("Pen position: Wacom's Wintab driver (wintab32.dll) isn't installed; taking the whole tablet as the area");
                return;
            }
            _wtInfo = (delegate* unmanaged<uint, uint, void*, uint>)fn;
        }
        // Larger than any of the structures read, in case a driver writes more than the documented size.
        byte* buf = stackalloc byte[2048];
        uint devices = 0;
        if (_wtInfo(WTI_INTERFACE, IFC_NDEVICES, buf) >= 4) devices = *(uint*)buf;
        // The tablet in use. Wacom also lists tablets it knows but that aren't plugged in; those have no hardware ID.
        int best = -1; bool bestPlugged = false; WtAxis bx = default, by = default;
        for (uint d = 0; d < Math.Min(devices, 32u); d++)
        {
            if (_wtInfo(WTI_DEVICES + d, DVC_X, buf) < sizeof(WtAxis)) continue;
            var ax = *(WtAxis*)buf;
            if (_wtInfo(WTI_DEVICES + d, DVC_Y, buf) < sizeof(WtAxis)) continue;
            var ay = *(WtAxis*)buf;
            if (ax.Max <= ax.Min || ay.Max <= ay.Min) continue;
            // Only whether it is empty is looked at: it's the serial number. (An empty one comes back as 512 bytes.)
            *(char*)buf = '\0';
            bool plugged = _wtInfo(WTI_DEVICES + d, DVC_PNPID, buf) >= 2 && *(char*)buf != '\0';
            if (best < 0 || (plugged && !bestPlugged)) (best, bestPlugged, bx, by) = ((int)d, plugged, ax, ay);
        }
        TabletArea? t = null;
        RECT? sys = null;
        string text;
        bool mouse = false;
        if (best < 0) text = "no tablet";
        else if (_wtInfo(WTI_DSCTXS + (uint)best, 0, buf) < sizeof(WtContext) && _wtInfo(WTI_DEFSYSCTX, 0, buf) < sizeof(WtContext)) text = "no system context";
        else
        {
            var c = *(WtContext*)buf;
            int maxX = bx.Max + 1, maxY = by.Max + 1, inH = Math.Abs(c.InExtY);
            if (c.SysMode != 0) { mouse = true; text = "the pen is in mouse mode: following the cursor"; }
            else if (c.InExtX == 0 || inH == 0) text = "the tablet area is empty";
            else
            {
                // Wintab counts tablet Y from the bottom; the reports count it from the top.
                t = new TabletArea { X = c.InOrgX, Y = maxY - c.InOrgY - inH, W = c.InExtX, H = inH, MaxX = maxX, MaxY = maxY };
                sys = new RECT { Left = c.SysOrgX, Top = c.SysOrgY, Right = c.SysOrgX + c.SysExtX, Bottom = c.SysOrgY + c.SysExtY };
                text = $"tablet area {t.X},{t.Y} size {t.W} × {t.H} of {maxX} × {maxY}; its screen area says {c.SysOrgX},{c.SysOrgY} size {c.SysExtX} × {c.SysExtY}";
            }
        }
        _mouseMode = mouse;
        _sysArea = sys;
        var old = _tablet;
        if (t == null || old == null || t.X != old.X || t.Y != old.Y || t.W != old.W || t.H != old.H || t.MaxX != old.MaxX) _tablet = t;
        if (text != _wintabLogged)
        {
            _wintabLogged = text;
            Log.Write("Pen position, Wacom's driver: " + text);
        }
    }

    /// <summary>The screen areas the driver may map the tablet to; the same array while nothing changed.</summary>
    static ScreenArea[] Screens(RECT? sys)
    {
        var rects = new List<(string Name, RECT R)>
        {
            ("the whole desktop", new RECT { Left = GetSystemMetrics(76), Top = GetSystemMetrics(77), Right = GetSystemMetrics(76) + GetSystemMetrics(78), Bottom = GetSystemMetrics(77) + GetSystemMetrics(79) }),
        };
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr dc, ref RECT r, IntPtr d) => { rects.Add(("the monitor", r)); return true; }, IntPtr.Zero);
        if (sys is RECT s && s.Right > s.Left && s.Bottom > s.Top) rects.Add(("Wacom's screen area", s));
        var list = new List<ScreenArea>();
        foreach (var turned in new[] { false, true })
            foreach (var (name, r) in rects)
            {
                if (r.Right <= r.Left || r.Bottom <= r.Top || list.Exists(a => Same(a.R, r) && a.TurnedAround == turned)) continue;
                list.Add(new ScreenArea { Name = $"{name} {r.Left},{r.Top} to {r.Right},{r.Bottom}" + (turned ? ", turned around" : ""), R = r, TurnedAround = turned });
            }
        var old = _screens;
        if (old.Length == list.Count && list.TrueForAll(a => Array.Exists(old, o => o.Name == a.Name))) return old;
        return list.ToArray();
    }

    static bool Same(RECT a, RECT b) => a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

    const uint WTI_INTERFACE = 1, IFC_NDEVICES = 7, WTI_DEFSYSCTX = 4, WTI_DEVICES = 100, WTI_DSCTXS = 500;
    const uint DVC_X = 12, DVC_Y = 13, DVC_PNPID = 19;

    [StructLayout(LayoutKind.Sequential)] struct WtAxis { public int Min, Max; public uint Units; public int Resolution; }

    /// <summary>LOGCONTEXTW, 212 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct WtContext
    {
        public fixed char Name[40];
        public uint Options, Status, Locks, MsgBase, Device, PktRate, PktData, PktMode, MoveMask, BtnDnMask, BtnUpMask;
        public int InOrgX, InOrgY, InOrgZ, InExtX, InExtY, InExtZ, OutOrgX, OutOrgY, OutOrgZ, OutExtX, OutExtY, OutExtZ;
        public int SensX, SensY, SensZ;
        public int SysMode, SysOrgX, SysOrgY, SysExtX, SysExtY, SysSensX, SysSensY;
    }
}
