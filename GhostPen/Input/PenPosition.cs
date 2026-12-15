using System;
using System.Runtime.InteropServices;

namespace GhostPen;

/// <summary>
/// Windows: where the pen is on screen, from the X and Y in its own reports, for the overlay to use instead of the
/// cursor. Windows only moves the cursor for a pen when the window under it leaves the pen input to Windows; apps
/// that take pen input themselves (Chrome and other Chromium apps, OneNote) keep the cursor where it was, so an
/// overlay at the cursor freezes there (GitHub issue 4).
/// The report's X and Y are mapped with the screen area Windows itself maps that pen device to
/// (<c>GetPointerDeviceRects</c>), so the result is where Windows puts the pen. Wacom's own reports, which Windows
/// doesn't map, use the mapping of Wacom's driver (PenPosition.Wacom.cs), or else one learned from the cursor
/// (PenPosition.Learned.cs). Falls back to the cursor when the report has no X and Y, the display is rotated, or no
/// mapping is known.
/// </summary>
static unsafe partial class PenPosition
{
    sealed class Map
    {
        public IntPtr Device;
        public bool Ok;
        public RECT Display;
        public long CheckedAt;
    }

    static Map? _map;
    static IntPtr _loggedFor;

    /// <summary>Screen position (physical pixels) of the pen while it is live, or false to use the cursor.</summary>
    public static bool TryGet(PenState s, out int x, out int y)
    {
        x = y = 0;
        if (!OperatingSystem.IsWindows() || !s.HasPosition || !s.InRange) return false;
        long now = Environment.TickCount64;
        if (now - s.LastReportTick > 200) return false;
        IntPtr dev = s.PositionDevice;
        if (dev != s.DeviceHandle) return false; // another device has the pen now
        var m = MapFor(dev, now);
        if (!m.Ok) return TryWacom(s, out x, out y) || TryLearned(s, out x, out y);

        int xMin = s.XMin, xMax = s.XMax, yMin = s.YMin, yMax = s.YMax;
        if (xMax <= xMin || yMax <= yMin) return false;
        double fx = Math.Clamp((s.RawX - xMin) / (double)(xMax - xMin), 0, 1);
        double fy = Math.Clamp((s.RawY - yMin) / (double)(yMax - yMin), 0, 1);
        var d = m.Display;
        x = d.Left + (int)Math.Round(fx * (d.Right - d.Left - 1));
        y = d.Top + (int)Math.Round(fy * (d.Bottom - d.Top - 1));
        return true;
    }

    /// <summary>Windows' own mapping for the device; looked up again every 2 s, which also catches display changes.</summary>
    static Map MapFor(IntPtr dev, long now)
    {
        var m = _map;
        if (m == null || m.Device != dev || now - m.CheckedAt > 2000) _map = m = Lookup(dev, now);
        return m;
    }

    static Map Lookup(IntPtr dev, long now)
    {
        var m = new Map { Device = dev, CheckedAt = now };
        try
        {
            if (Find(dev, out var info))
            {
                // 0 or 1 (DISPLAYCONFIG_ROTATION_IDENTITY): not rotated. A rotated display would need the report's
                // X and Y turned too; rare for a tablet without a screen, so the cursor is used there.
                bool rotated = info.displayOrientation > 1;
                RECT display = default;
                bool hasArea = !rotated && GetPointerDeviceRects(info.device, out _, out display) && display.Right > display.Left && display.Bottom > display.Top;
                // Windows maps a pen to one monitor or to the whole desktop. Anything else would mean the area isn't
                // in the pixels the overlay uses (only checked at 100% scaling so far), so the cursor is safer.
                string? screens = hasArea ? MatchScreens(display) : null;
                if (hasArea && screens == null)
                {
                    m.Ok = true;
                    m.Display = display;
                }
                if (_loggedFor != dev)
                {
                    _loggedFor = dev;
                    string area = $"{display.Left},{display.Top} to {display.Right},{display.Bottom}";
                    Log.Write(m.Ok
                        ? $"Pen position from its reports: \"{info.productString}\" is mapped to screen {area}"
                        : $"Pen position: \"{info.productString}\" " + (rotated ? $"is on a rotated display ({info.displayOrientation})"
                            : !hasArea ? "has no screen area" : $"is mapped to {area}, which isn't a monitor or the whole desktop ({screens})") + "; using the mapping of the tablet's driver or one learned from the cursor");
                }
            }
            else if (_loggedFor != dev)
            {
                _loggedFor = dev;
                Log.Write("Pen position: the reporting device isn't a Windows pointer device (Wacom's own reports, for one); using the mapping of Wacom's driver or one learned from the cursor");
            }
        }
        catch (Exception e) { Log.Write("Pen position lookup failed: " + e.Message); }
        return m;
    }

    /// <summary>Null when the area is the whole desktop or one monitor, else a list of them for the log.</summary>
    static string? MatchScreens(RECT area)
    {
        var all = new System.Collections.Generic.List<RECT>
        {
            new() { Left = GetSystemMetrics(76), Top = GetSystemMetrics(77), Right = GetSystemMetrics(76) + GetSystemMetrics(78), Bottom = GetSystemMetrics(77) + GetSystemMetrics(79) },
        };
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr dc, ref RECT r, IntPtr d) => { all.Add(r); return true; }, IntPtr.Zero);
        foreach (var r in all)
            if (r.Left == area.Left && r.Top == area.Top && r.Right == area.Right && r.Bottom == area.Bottom) return null;
        return "desktop and monitors: " + string.Join(", ", all.ConvertAll(r => $"{r.Left},{r.Top} to {r.Right},{r.Bottom}"));
    }

    /// <summary>
    /// The Windows pointer device for a Raw Input device. The handles are the same (checked on Windows 11 with a
    /// Wacom tablet); the device path is compared too, in case some Windows version differs.
    /// </summary>
    static bool Find(IntPtr rawDevice, out POINTER_DEVICE_INFO found)
    {
        found = default;
        uint count = 0;
        if (!GetPointerDevices(ref count, null) || count == 0) return false;
        var list = new POINTER_DEVICE_INFO[count];
        if (!GetPointerDevices(ref count, list)) return false;
        for (int i = 0; i < count; i++)
            if (list[i].device == rawDevice) { found = list[i]; return true; }
        string? path = DevicePath(rawDevice);
        if (path == null) return false;
        for (int i = 0; i < count; i++)
            if (string.Equals(DevicePath(list[i].device), path, StringComparison.OrdinalIgnoreCase)) { found = list[i]; return true; }
        return false;
    }

    static string? DevicePath(IntPtr h)
    {
        uint len = 0;
        GetRawInputDeviceInfo(h, RIDI_DEVICENAME, IntPtr.Zero, ref len);
        if (len == 0) return null;
        var buf = new char[len + 1];
        fixed (char* p = buf)
            return (int)GetRawInputDeviceInfo(h, RIDI_DEVICENAME, (IntPtr)p, ref len) > 0 ? new string(p) : null;
    }

    /// <summary>Diagnostics at start: every Windows pointer device of the pen type, with its screen area.</summary>
    public static void LogDevices()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            uint count = 0;
            if (!GetPointerDevices(ref count, null) || count == 0) { Log.Write("Pointer devices: none"); return; }
            var list = new POINTER_DEVICE_INFO[count];
            if (!GetPointerDevices(ref count, list)) return;
            for (int i = 0; i < count; i++)
            {
                var d = list[i];
                if (d.pointerDeviceType is not (1 or 2)) continue; // integrated or external pen
                GetPointerDeviceRects(d.device, out var dev, out var disp);
                Log.Write($"Pointer device \"{d.productString}\" ({(d.pointerDeviceType == 1 ? "integrated" : "external")} pen, rotation {d.displayOrientation}): " +
                          $"screen {disp.Left},{disp.Top} to {disp.Right},{disp.Bottom}, tablet {dev.Right - dev.Left} × {dev.Bottom - dev.Top} himetric ({DevicePath(d.device)})");
            }
        }
        catch (Exception e) { Log.Write("Pointer device list failed: " + e.Message); }
    }

    const uint RIDI_DEVICENAME = 0x20000007;

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct POINTER_DEVICE_INFO
    {
        public uint displayOrientation;
        public IntPtr device;
        public int pointerDeviceType; // 1 integrated pen, 2 external pen, 3 touch, 4 touchpad
        public IntPtr monitor;
        public uint startingCursorId;
        public ushort maxActiveContacts;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 520)] public string productString;
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool GetPointerDevices(ref uint count, [Out] POINTER_DEVICE_INFO[]? devices);
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool GetPointerDeviceRects(IntPtr device, out RECT pointerDeviceRect, out RECT displayRect);
    delegate bool MonitorProc(IntPtr monitor, IntPtr dc, ref RECT rect, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc proc, IntPtr data);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetRawInputDeviceInfoW")]
    static extern uint GetRawInputDeviceInfo(IntPtr hDevice, uint cmd, IntPtr data, ref uint size);
}
