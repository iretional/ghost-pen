using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace GhostPen;

/// <summary>
/// Where Wacom's driver puts the pen on screen, for Wacom's own reports: their X and Y are tablet units, and the
/// driver's mapping (its Mapping settings: screen area, tablet area) is in its Wintab system context. Ghost Pen reads
/// it with <c>WTInfo</c> from wintab32.dll, which the driver installs. No Wintab context is opened, so no app's tablet
/// input changes. A read takes about 0.6 ms, so it is done on a thread-pool thread every 2 s, which also picks up
/// changes made in Wacom's settings.
/// The cursor checks it: each time the pen rests with the cursor following it (see Learn), the two are compared. If
/// they are far apart at most of the last few rests (a rotated tablet, which the context doesn't show, or a mapping
/// for one app only), the mapping learned from the cursor (PenPosition.Learned.cs) or the cursor is used instead,
/// until the driver's mapping changes.
/// </summary>
static unsafe partial class PenPosition
{
    const double WacomWrongBy = 40; // px

    sealed class WacomMap
    {
        public double InX, InY, InW, InH;     // tablet area, in report units (Y from the top, as in the reports)
        public double OutX, OutY, OutW, OutH; // screen area, physical pixels
        public int MaxX, MaxY;                // the tablet, in report units
        public string Text = "";
    }

    static volatile WacomMap? _wacom;
    static Timer? _wacomTimer;
    static delegate* unmanaged<uint, uint, void*, uint> _wtInfo;
    static bool _wintabMissing;
    static string? _wacomLogged, _wacomWrong;
    static readonly Queue<double> _wacomErrors = new();
    static int _wacomChecks;

    /// <summary>Wacom's mapping, or null when there is none or the cursor showed it to be wrong.</summary>
    static WacomMap? Wacom()
    {
        // Started on first use, off the overlay thread: loading wintab32.dll can take a moment.
        _wacomTimer ??= new Timer(_ => ReadWacom(), null, 0, 2000);
        var m = _wacom;
        return m != null && m.Text != _wacomWrong ? m : null;
    }

    static bool TryWacom(PenState s, out int x, out int y)
    {
        x = y = 0;
        var m = Wacom();
        if (m == null || s.RawX > m.MaxX + 16 || s.RawY > m.MaxY + 16) return false; // not this tablet
        var (px, py) = Place(m, s.RawX, s.RawY);
        x = (int)Math.Round(px);
        y = (int)Math.Round(py);
        return true;
    }

    /// <summary>Like the cursor, the pen stops at the edge of the screen area when it leaves the tablet area.</summary>
    static (double X, double Y) Place(WacomMap m, double rx, double ry)
    {
        double fx = Math.Clamp((rx - m.InX) / m.InW, 0, 1), fy = Math.Clamp((ry - m.InY) / m.InH, 0, 1);
        return (m.OutX + fx * (m.OutW - Math.Sign(m.OutW)), m.OutY + fy * (m.OutH - Math.Sign(m.OutH)));
    }

    /// <summary>Called by Learn at each rest where the cursor followed the pen: the cursor is where the driver put it.</summary>
    static void CheckWacom(PenState s, int rx, int ry, int cx, int cy)
    {
        var m = Wacom();
        if (m == null) return;
        var (px, py) = Place(m, rx, ry);
        double err = Math.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy));
        if (_wacomChecks++ < 6)
            Log.Write($"Pen position check: Wacom's mapping puts the pen at {px:F0},{py:F0}, the cursor is at {cx},{cy}: {err:F0} px apart (tilt {s.TiltX:F0},{s.TiltY:F0})");
        _wacomErrors.Enqueue(err);
        if (_wacomErrors.Count > 5) _wacomErrors.Dequeue();
        if (_wacomErrors.Count(e => e > WacomWrongBy) < 3) return;
        _wacomWrong = m.Text;
        _wacomErrors.Clear();
        Log.Write($"Pen position: the cursor is more than {WacomWrongBy} px from where Wacom's mapping puts the pen at 3 of the last 5 rests; " +
                  "not using that mapping (learning one from the cursor instead) until it changes");
    }

    static void ReadWacom()
    {
        try
        {
            if (_wintabMissing) return;
            if (_wtInfo == null)
            {
                if (!NativeLibrary.TryLoad("wintab32.dll", out var lib) || !NativeLibrary.TryGetExport(lib, "WTInfoW", out var fn))
                {
                    _wintabMissing = true;
                    _wacomTimer?.Dispose();
                    Log.Write("Pen position: Wacom's Wintab driver (wintab32.dll) isn't installed; learning the mapping from the cursor");
                    return;
                }
                _wtInfo = (delegate* unmanaged<uint, uint, void*, uint>)fn;
            }
            Publish(Read(out string why), why);
        }
        catch (Exception e) { Publish(null, "reading it failed: " + e.Message); }
    }

    static WacomMap? Read(out string why)
    {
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
        why = "no tablet";
        if (best < 0) return null;
        why = "no system context";
        if (_wtInfo(WTI_DSCTXS + (uint)best, 0, buf) < sizeof(WtContext) && _wtInfo(WTI_DEFSYSCTX, 0, buf) < sizeof(WtContext)) return null;
        var c = *(WtContext*)buf;
        why = "the pen is in mouse mode";
        if (c.SysMode != 0) return null;
        why = "the area is empty";
        if (c.InExtX == 0 || c.InExtY == 0 || c.SysExtX == 0 || c.SysExtY == 0) return null;
        int maxX = bx.Max + 1, maxY = by.Max + 1;
        int inH = Math.Abs(c.InExtY);
        var m = new WacomMap
        {
            // Wintab counts tablet Y from the bottom; the reports count it from the top.
            InX = c.InOrgX, InY = maxY - c.InOrgY - inH, InW = c.InExtX, InH = inH,
            OutX = c.SysOrgX, OutY = c.SysOrgY, OutW = c.SysExtX, OutH = c.SysExtY,
            MaxX = maxX, MaxY = maxY,
        };
        m.Text = $"tablet area {m.InX},{m.InY} size {m.InW} × {m.InH} of {maxX} × {maxY} to screen {m.OutX},{m.OutY} size {m.OutW} × {m.OutH}";
        why = "";
        return m;
    }

    static void Publish(WacomMap? m, string why)
    {
        var old = _wacom;
        if (m != null && old != null && m.Text == old.Text) return; // unchanged: keep the one the checks were made on
        _wacom = m;
        string text = m?.Text ?? why;
        if (text == _wacomLogged) return;
        _wacomLogged = text;
        Log.Write(m != null ? $"Pen position from Wacom's driver: {m.Text}" : $"Pen position: no mapping from Wacom's driver ({why}); learning it from the cursor");
    }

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
