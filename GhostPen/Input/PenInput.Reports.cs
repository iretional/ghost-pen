using System.Text;
using System;

namespace GhostPen;

/// <summary>
/// Decoding pen reports: the place to look when adding support for another tablet.
/// <see cref="ParseWacomVendor"/> handles Wacom's vendor report (driver installed); <see cref="ParseReport"/>
/// handles standard HID digitizer reports. The byte layout is documented in docs/NOTES.md, section 3.
/// </summary>
sealed unsafe partial class PenInput
{
    /// <summary>
    /// Wacom vendor-mode pen report (collection page 0xFF00, report 0xDC, sub-type 0x1E).
    /// With the Wacom driver installed the tablet stops sending standard HID pen reports and
    /// sends these instead. Layout reverse-engineered on an Intuos Pro (056A:03F7):
    ///   [3] status: 0x80 = entering proximity, 0x40 = in range with valid data, 0x01 = tip down
    ///   [4..6] X 0..~52600  [7..9] Y 0..~29600 (24-bit, tablet units)  [10..11] pressure 0..8191
    ///   [12..13] tilt X (deg, signed)  [14..15] tilt Y (deg, signed)
    ///   [20] hover distance (~0x18 touching .. ~0x78 at the edge of range, 0xFF = unknown)
    /// </summary>
    void ParseWacomVendor(IntPtr device, byte* r, uint len)
    {
        var s = State;
        byte status = r[3];
        s.InRange = (status & 0x40) != 0;
        s.HasPosition = false;
        if (s.InRange)
        {
            // Tablet units, placed on the screen by Wacom's driver: PenPosition.Wacom.cs finds that mapping. The
            // ranges are the Intuos Pro M's; Wintab gives the real ones (they're only used without it).
            s.RawX = r[4] | (r[5] << 8) | (r[6] << 16);
            s.RawY = r[7] | (r[8] << 8) | (r[9] << 16);
            (s.XMin, s.XMax, s.YMin, s.YMax) = (0, 52600, 0, 29600);
            s.PositionDevice = device;
            s.HasPosition = true;
            double ntx = (short)(r[12] | (r[13] << 8)), nty = (short)(r[14] | (r[15] << 8));
            if (Stats.On && (ntx != s.TiltX || nty != s.TiltY)) Stats.TiltChanges++;
            s.TiltX = ntx;
            s.TiltY = nty;
            s.HasTilt = true;
            s.Tip = (status & 0x01) != 0;
            s.Pressure = Math.Clamp((r[10] | (r[11] << 8)) / 8191.0, 0, 1);
            s.Hover = s.Tip ? 0 : Math.Clamp((r[20] - 0x18) / 96.0, 0, 1);
        }
        else s.Tip = false;
        s.LastReportTick = Environment.TickCount64;
        if (s.ReportCount++ == 0) Log.Write("First pen report (Wacom vendor mode)");
        WakeIfNeeded();
    }
    /// <summary>Reads one standard HID digitizer report into <see cref="State"/>; false when it held no pen data.</summary>
    bool ParseReport(Device dev, byte* report, uint len)
    {
        var s = State;
        bool any = false, hasTilt = false;
        int tx = 0, ty = 0;

        fixed (ushort* u = _usages)
        {
            uint ulen = (uint)_usages.Length;
            if (HidP_GetUsages(0, PageDigitizer, 0, u, ref ulen, dev.Preparsed, report, len) == HidpSuccess)
            {
                bool tip = false, inRange = false, invert = false, eraserTip = false;
                for (int i = 0; i < ulen; i++)
                {
                    if (u[i] == UsageTip) tip = true;
                    else if (u[i] == UsageInRange) inRange = true;
                    else if (u[i] == UsageInvert) invert = true;
                    else if (u[i] == UsageEraser) eraserTip = true;
                }
                s.Tip = tip || eraserTip;
                s.Eraser = invert || eraserTip;
                s.InRange = inRange || s.Tip;
                any = true;
            }
        }

        if (TryValue(dev, PageDigitizer, UsagePressure, report, len, out int pr, out var pc))
        {
            s.Pressure = pc.LogMax > 0 ? Math.Clamp(pr / (double)pc.LogMax, 0, 1) : 0;
            any = true;
        }
        if (TryValue(dev, PageDigitizer, UsageXTilt, report, len, out tx, out var txc) &&
            TryValue(dev, PageDigitizer, UsageYTilt, report, len, out ty, out var tyc))
        {
            double ntx = ToDegrees(tx, txc), nty = ToDegrees(ty, tyc);
            if (Stats.On && (ntx != s.TiltX || nty != s.TiltY)) Stats.TiltChanges++;
            s.TiltX = ntx;
            s.TiltY = nty;
            s.HasTilt = true;
            hasTilt = any = true;
        }
        if (any)
        {
            if (TryValue(dev, PageDesktop, UsageX, report, len, out int x, out var xc) &&
                TryValue(dev, PageDesktop, UsageY, report, len, out int y, out var yc))
            {
                s.RawX = x; s.RawY = y; s.PositionDevice = dev.Handle;
                s.XMin = xc.LogMin; s.XMax = xc.LogMax; s.YMin = yc.LogMin; s.YMax = yc.LogMax;
                s.HasPosition = true;
            }
            else s.HasPosition = false;
        }

        if (any)
        {
            WakeIfNeeded();
            s.LastReportTick = Environment.TickCount64;
            if (s.ReportCount++ == 0)
                Log.Write($"First pen report: tilt={(s.HasTilt ? $"{s.TiltX:F1},{s.TiltY:F1}" : "n/a")} pressure={s.Pressure:F2} from {dev.Name}");
            CountReport(dev, hasTilt, tx, ty);
        }
        return any;
    }

    /// <summary>
    /// Diagnostics per device: its first pen report always goes to the log; with LOG PERFORMANCE on, reports,
    /// "in range" and raw tilt are counted for <see cref="DeviceStats"/>. Raw values, before any scaling, so a
    /// tablet that never sends tilt can be told apart from one whose tilt Ghost Pen reads wrongly.
    /// </summary>
    void CountReport(Device dev, bool hasTilt, int tx, int ty)
    {
        var s = State;
        if (!dev.Logged)
        {
            dev.Logged = true;
            lock (StatsLock) Reporting.Add(dev);
            Log.Write($"Pen reports from {dev.Label}: in range {s.InRange}, tip {s.Tip}, pressure {s.Pressure:F2}, " +
                      $"{(hasTilt ? $"raw tilt {tx},{ty}" : "no tilt in this report")} ({dev.Name})");
        }
        if (!Stats.On) return;
        lock (StatsLock)
        {
            dev.Reports++;
            if (s.InRange) dev.InRange++;
            if (!hasTilt) return;
            if (dev.SawTilt && (tx != dev.LastTx || ty != dev.LastTy)) dev.TiltChanges++;
            dev.SawTilt = true; dev.LastTx = tx; dev.LastTy = ty;
            dev.TxMin = Math.Min(dev.TxMin, tx); dev.TxMax = Math.Max(dev.TxMax, tx);
            dev.TyMin = Math.Min(dev.TyMin, ty); dev.TyMax = Math.Max(dev.TyMax, ty);
        }
    }

    static double ToDegrees(int v, ValueCap c)
    {
        int maxAbs = Math.Max(Math.Abs(c.LogMin), Math.Abs(c.LogMax));
        return maxAbs > 360 ? v / 100.0 : v; // hundredths of a degree vs. plain degrees
    }

    bool TryValue(Device dev, ushort page, ushort usage, byte* report, uint len, out int value, out ValueCap cap)
    {
        value = 0;
        if (!(page == PageDigitizer ? dev.Caps : dev.Desktop).TryGetValue(usage, out cap!)) return false;
        if (HidP_GetUsageValue(0, page, 0, usage, out uint raw, dev.Preparsed, report, len) != HidpSuccess)
            return false;
        if (cap.LogMin < 0 && cap.BitSize is > 0 and < 32 && (raw & (1u << (cap.BitSize - 1))) != 0)
            raw |= ~0u << cap.BitSize; // sign-extend
        value = (int)raw;
        return true;
    }
}
