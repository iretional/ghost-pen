using System;

namespace GhostPen;

/// <summary>Latest pen state, updated from raw HID digitizer reports (Windows) or tablet events (macOS).</summary>
sealed class PenState
{
    public static readonly PenState Shared = new();

    public bool InRange;
    public bool Tip;
    public bool Eraser;
    public double Pressure;   // 0..1
    public double TiltX;      // degrees, + = leaning right
    public double TiltY;      // degrees, + = leaning toward the user
    public bool HasTilt;
    public double Hover = 0.25; // 0..1 height above the surface while hovering
    public long LastReportTick;
    public long ReportCount;
    public IntPtr DeviceHandle; // raw input handle of the device that sent the last pen data

    /// <summary>
    /// X and Y from the last report, when the device sends them: HID Generic Desktop X/Y in the device's logical
    /// units, or the tablet units of Wacom's own report. Placed on screen by PenPosition, so the overlay follows the
    /// pen even where the cursor stays put.
    /// </summary>
    public bool HasPosition;
    public IntPtr PositionDevice; // the device those X and Y came from
    public int RawX, RawY, XMin, XMax, YMin, YMax;

    /// <summary>
    /// True when the system only sends events while the pen moves (macOS). Then a pause in reports does not
    /// mean the pen left: only a proximity event does.
    /// </summary>
    public bool EventsOnlyOnMove;

    /// <summary>The pen is in range and (where reports stream continuously) reported within <paramref name="windowMs"/>.</summary>
    public bool IsLive(long nowTick, double windowMs) => InRange && (EventsOnlyOnMove || nowTick - LastReportTick < windowMs);
}
