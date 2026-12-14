using System;

namespace GhostPen;

/// <summary>Latest pen state, updated from raw HID digitizer reports.</summary>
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
    public IntPtr DeviceHandle; // raw input handle of the device that sent the last report
}
