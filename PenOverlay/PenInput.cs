using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace PenOverlay;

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

/// <summary>
/// Reads the pen through Raw Input (HID digitizer page 0x0D) with RIDEV_INPUTSINK.
/// This only observes reports, so it never takes pen data away from the drawing app
/// (unlike opening a second Wintab context).
/// </summary>
sealed unsafe class PenInput
{
    const ushort PageDigitizer = 0x0D;
    const ushort UsagePressure = 0x30, UsageInRange = 0x32, UsageInvert = 0x3C, UsageXTilt = 0x3D,
                 UsageYTilt = 0x3E, UsageTip = 0x42, UsageEraser = 0x45;
    const int HidpSuccess = 0x00110000;

    sealed class ValueCap { public int LogMin, LogMax, BitSize; }

    sealed class Device
    {
        public IntPtr Preparsed;
        public string Name = "";
        public bool IsDigitizer;
        public Dictionary<ushort, ValueCap> Caps = new();
    }

    readonly Dictionary<IntPtr, Device?> _devices = new();
    byte[] _buf = new byte[1024];
    readonly ushort[] _usages = new ushort[32];

    public PenState State { get; } = PenState.Shared;

    /// <summary>Set by the UI when it goes idle; the next in-range report calls <see cref="Wake"/> once.</summary>
    public volatile bool WakeRequested;
    public Action? Wake;

    void WakeIfNeeded()
    {
        if (WakeRequested && State.InRange) { WakeRequested = false; Wake?.Invoke(); }
    }

    WndProcDelegate? _proc; // kept alive for the lifetime of the input window

    /// <summary>
    /// Starts a dedicated thread with its own message-only window for raw input, so the
    /// several-hundred-Hz report stream never queues up behind UI rendering.
    /// </summary>
    public void Start()
    {
        var t = new System.Threading.Thread(() =>
        {
            IntPtr hwnd = CreateWindowExW(0, "Static", "Ghost Pen input", 0, 0, 0, 0, 0, new IntPtr(-3) /*HWND_MESSAGE*/, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (hwnd == IntPtr.Zero) { Log.Write($"CreateWindowEx failed: {Marshal.GetLastWin32Error()}"); return; }
            _proc = (h, msg, w, l) =>
            {
                if (msg == 0x00FF /*WM_INPUT*/) HandleRawInput(l);
                return DefWindowProcW(h, msg, w, l);
            };
            SetWindowLongPtrW(hwnd, -4 /*GWLP_WNDPROC*/, Marshal.GetFunctionPointerForDelegate(_proc));
            Register(hwnd);
            LogDevices();
            Log.Write("Tablet name: " + (TabletInfo.Find(State) ?? "(none)"));
            while (GetMessageW(out MSG m, IntPtr.Zero, 0, 0) > 0) DispatchMessageW(ref m);
        })
        { IsBackground = true, Name = "PenInput" };
        t.Start();
    }

    void Register(IntPtr hwnd)
    {
        var rid = new RAWINPUTDEVICE[]
        {
            new() { usUsagePage = PageDigitizer, usUsage = 0x02, dwFlags = RIDEV_INPUTSINK, hwndTarget = hwnd }, // Pen
            new() { usUsagePage = PageDigitizer, usUsage = 0x01, dwFlags = RIDEV_INPUTSINK, hwndTarget = hwnd }, // Digitizer
            new() { usUsagePage = 0xFF00, usUsage = 0, dwFlags = RIDEV_INPUTSINK | RIDEV_PAGEONLY, hwndTarget = hwnd }, // Wacom vendor-mode reports
        };
        if (!RegisterRawInputDevices(rid, (uint)rid.Length, (uint)sizeof(RAWINPUTDEVICE)))
            Log.Write($"RegisterRawInputDevices failed: {Marshal.GetLastWin32Error()}");
        else
            Log.Write("Raw input registered for HID digitizer page 0x0D");
    }

    /// <summary>Logs every HID digitizer device and its value caps (diagnostics).</summary>
    void LogDevices()
    {
        uint count = 0;
        GetRawInputDeviceList(null, ref count, (uint)sizeof(RAWINPUTDEVICELIST));
        var list = new RAWINPUTDEVICELIST[count];
        GetRawInputDeviceList(list, ref count, (uint)sizeof(RAWINPUTDEVICELIST));
        var info = stackalloc byte[32];
        foreach (var d in list)
        {
            if (d.dwType != 2) continue; // RIM_TYPEHID
            *(uint*)info = 32;
            uint size = 32;
            if ((int)GetRawInputDeviceInfo(d.hDevice, RIDI_DEVICEINFO, (IntPtr)info, ref size) <= 0) continue;
            ushort page = *(ushort*)(info + 20), usage = *(ushort*)(info + 22);
            if (page != PageDigitizer) continue;
            var dev = GetDevice(d.hDevice);
            Log.Write($"Digitizer device usage=0x{usage:X2} vid={*(uint*)(info + 8):X4} pid={*(uint*)(info + 12):X4} {dev?.Name}");
            if (dev == null) continue;
            foreach (var kv in dev.Caps)
                Log.Write($"   value usage 0x{kv.Key:X2}: logical {kv.Value.LogMin}..{kv.Value.LogMax}, {kv.Value.BitSize} bits");
        }
    }

    void HandleRawInput(IntPtr lParam)
    {
        const int headerSize = 24; // RAWINPUTHEADER on x64
        uint size = 0;
        GetRawInputData(lParam, RID_INPUT, IntPtr.Zero, ref size, headerSize);
        if (size == 0) return;
        if (size > _buf.Length) _buf = new byte[size];
        fixed (byte* p = _buf)
        {
            if (GetRawInputData(lParam, RID_INPUT, (IntPtr)p, ref size, headerSize) != size) return;
            if (*(uint*)p != 2) return; // RIM_TYPEHID
            IntPtr hDevice = *(IntPtr*)(p + 8);
            var dev = GetDevice(hDevice);
            uint sizeHid = *(uint*)(p + headerSize), n = *(uint*)(p + headerSize + 4);
            byte* data = p + headerSize + 8;
            if (dev == null) return;
            State.DeviceHandle = hDevice;
            for (uint i = 0; i < n; i++)
            {
                byte* r = data + i * sizeHid;
                if (dev.IsDigitizer) ParseReport(dev, r, sizeHid);
                else if (sizeHid >= 21 && r[0] == 0xDC && r[1] == 0x1E) ParseWacomVendor(r, sizeHid);
            }
        }
    }

    /// <summary>
    /// Wacom vendor-mode pen report (collection page 0xFF00, report 0xDC, sub-type 0x1E).
    /// With the Wacom driver installed the tablet stops sending standard HID pen reports and
    /// sends these instead. Layout reverse-engineered on an Intuos Pro (056A:03F7):
    ///   [3] status: 0x80 = entering proximity, 0x40 = in range with valid data, 0x01 = tip down
    ///   [4..6] X  [7..9] Y  [10..11] pressure 0..8191
    ///   [12..13] tilt X (deg, signed)  [14..15] tilt Y (deg, signed)
    ///   [20] hover distance (~0x18 touching .. ~0x78 at the edge of range, 0xFF = unknown)
    /// </summary>
    void ParseWacomVendor(byte* r, uint len)
    {
        var s = State;
        byte status = r[3];
        s.InRange = (status & 0x40) != 0;
        if (s.InRange)
        {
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
    void ParseReport(Device dev, byte* report, uint len)
    {
        var s = State;
        bool any = false;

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

        if (TryValue(dev, UsagePressure, report, len, out int pr, out var pc))
        {
            s.Pressure = pc.LogMax > 0 ? Math.Clamp(pr / (double)pc.LogMax, 0, 1) : 0;
            any = true;
        }
        if (TryValue(dev, UsageXTilt, report, len, out int tx, out var txc) &&
            TryValue(dev, UsageYTilt, report, len, out int ty, out var tyc))
        {
            s.TiltX = ToDegrees(tx, txc);
            s.TiltY = ToDegrees(ty, tyc);
            s.HasTilt = true;
            any = true;
        }

        if (any)
        {
            WakeIfNeeded();
            s.LastReportTick = Environment.TickCount64;
            if (s.ReportCount++ == 0)
                Log.Write($"First pen report: tilt={(s.HasTilt ? $"{s.TiltX:F1},{s.TiltY:F1}" : "n/a")} pressure={s.Pressure:F2} from {dev.Name}");
        }
    }

    static double ToDegrees(int v, ValueCap c)
    {
        int maxAbs = Math.Max(Math.Abs(c.LogMin), Math.Abs(c.LogMax));
        return maxAbs > 360 ? v / 100.0 : v; // hundredths of a degree vs. plain degrees
    }

    bool TryValue(Device dev, ushort usage, byte* report, uint len, out int value, out ValueCap cap)
    {
        value = 0;
        if (!dev.Caps.TryGetValue(usage, out cap!)) return false;
        if (HidP_GetUsageValue(0, PageDigitizer, 0, usage, out uint raw, dev.Preparsed, report, len) != HidpSuccess)
            return false;
        if (cap.LogMin < 0 && cap.BitSize is > 0 and < 32 && (raw & (1u << (cap.BitSize - 1))) != 0)
            raw |= ~0u << cap.BitSize; // sign-extend
        value = (int)raw;
        return true;
    }

    Device? GetDevice(IntPtr h)
    {
        if (_devices.TryGetValue(h, out var cached)) return cached;
        Device? dev = null;
        uint size = 0;
        GetRawInputDeviceInfo(h, RIDI_PREPARSEDDATA, IntPtr.Zero, ref size);
        if (size > 0)
        {
            IntPtr pp = Marshal.AllocHGlobal((int)size);
            if ((int)GetRawInputDeviceInfo(h, RIDI_PREPARSEDDATA, pp, ref size) > 0)
            {
                dev = new Device { Preparsed = pp };
                ReadValueCaps(dev);
                uint nameLen = 0;
                GetRawInputDeviceInfo(h, RIDI_DEVICENAME, IntPtr.Zero, ref nameLen);
                if (nameLen > 0)
                {
                    var sb = new char[nameLen + 1];
                    fixed (char* np = sb)
                        if ((int)GetRawInputDeviceInfo(h, RIDI_DEVICENAME, (IntPtr)np, ref nameLen) > 0)
                            dev.Name = new string(np);
                }
            }
            else Marshal.FreeHGlobal(pp);
        }
        _devices[h] = dev;
        return dev;
    }

    static void ReadValueCaps(Device dev)
    {
        const int capSize = 72; // sizeof(HIDP_VALUE_CAPS)
        var caps = stackalloc byte[64]; // HIDP_CAPS
        if (HidP_GetCaps(dev.Preparsed, caps) != HidpSuccess) return;
        dev.IsDigitizer = *(ushort*)(caps + 2) == PageDigitizer;
        ushort nVal = *(ushort*)(caps + 48); // NumberInputValueCaps
        if (nVal == 0) return;
        var vc = new byte[nVal * capSize];
        fixed (byte* v = vc)
        {
            ushort cnt = nVal;
            if (HidP_GetValueCaps(0, v, ref cnt, dev.Preparsed) != HidpSuccess) return;
            for (int i = 0; i < cnt; i++)
            {
                byte* c = v + i * capSize;
                if (*(ushort*)c != PageDigitizer) continue;
                var cap = new ValueCap
                {
                    BitSize = *(ushort*)(c + 18),
                    LogMin = *(int*)(c + 40),
                    LogMax = *(int*)(c + 44),
                };
                bool isRange = c[12] != 0;
                int uMin = *(ushort*)(c + 56), uMax = isRange ? *(ushort*)(c + 58) : uMin;
                for (int us = uMin; us <= uMax; us++) dev.Caps[(ushort)us] = cap;
            }
        }
    }

    // ---- P/Invoke ----
    const uint RIDEV_INPUTSINK = 0x00000100, RIDEV_PAGEONLY = 0x00000020;
    const uint RID_INPUT = 0x10000003;
    const uint RIDI_PREPARSEDDATA = 0x20000005, RIDI_DEVICENAME = 0x20000007, RIDI_DEVICEINFO = 0x2000000b;

    [StructLayout(LayoutKind.Sequential)]
    struct RAWINPUTDEVICE { public ushort usUsagePage, usUsage; public uint dwFlags; public IntPtr hwndTarget; }

    [StructLayout(LayoutKind.Sequential)]
    struct RAWINPUTDEVICELIST { public IntPtr hDevice; public uint dwType; }

    delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; public uint lPrivate; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowExW(uint exStyle, string className, string windowName, uint style,
        int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] static extern IntPtr SetWindowLongPtrW(IntPtr h, int index, IntPtr value);
    [DllImport("user32.dll")] static extern IntPtr DefWindowProcW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern int GetMessageW(out MSG msg, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessageW(ref MSG msg);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
    [DllImport("user32.dll")]
    static extern uint GetRawInputData(IntPtr hRawInput, uint cmd, IntPtr data, ref uint size, uint headerSize);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetRawInputDeviceInfoW")]
    static extern uint GetRawInputDeviceInfo(IntPtr hDevice, uint cmd, IntPtr data, ref uint size);
    [DllImport("user32.dll")]
    static extern uint GetRawInputDeviceList([Out] RAWINPUTDEVICELIST[]? list, ref uint count, uint size);

    [DllImport("hid.dll")]
    static extern int HidP_GetCaps(IntPtr preparsed, byte* caps);
    [DllImport("hid.dll")]
    static extern int HidP_GetValueCaps(int reportType, byte* valueCaps, ref ushort length, IntPtr preparsed);
    [DllImport("hid.dll")]
    static extern int HidP_GetUsageValue(int reportType, ushort usagePage, ushort linkCollection, ushort usage,
        out uint value, IntPtr preparsed, byte* report, uint reportLength);
    [DllImport("hid.dll")]
    static extern int HidP_GetUsages(int reportType, ushort usagePage, ushort linkCollection, ushort* usageList,
        ref uint usageLength, IntPtr preparsed, byte* report, uint reportLength);
}

/// <summary>
/// Finds the product name of the connected tablet (HID product string, e.g. as Windows shows it in
/// Device Manager). Prefers the device that sent the last pen report, then any Wacom digitizer, then
/// any HID pen digitizer. Names are read once per device and cached.
/// </summary>
static unsafe class TabletInfo
{
    static readonly Dictionary<string, string?> NameByPath = new();

    public static string? Find(PenState s)
    {
        uint count = 0;
        GetRawInputDeviceList(null, ref count, (uint)sizeof(RAWINPUTDEVICELIST));
        if (count == 0) return null;
        var list = new RAWINPUTDEVICELIST[count];
        if ((int)GetRawInputDeviceList(list, ref count, (uint)sizeof(RAWINPUTDEVICELIST)) <= 0) return null;

        string? reporting = null, wacom = null, pen = null;
        var info = stackalloc byte[32];
        foreach (var d in list)
        {
            if (d.dwType != 2) continue; // RIM_TYPEHID
            *(uint*)info = 32; uint size = 32;
            if ((int)GetRawInputDeviceInfo(d.hDevice, RIDI_DEVICEINFO, (IntPtr)info, ref size) <= 0) continue;
            uint vid = *(uint*)(info + 8);
            ushort page = *(ushort*)(info + 20), usage = *(ushort*)(info + 22);
            bool isPen = page == 0x0D && (usage == 0x01 || usage == 0x02);
            if (d.hDevice != s.DeviceHandle && !isPen) continue;
            string? name = NameOf(d.hDevice, vid);
            if (name == null) continue;
            if (d.hDevice == s.DeviceHandle) reporting = name;
            else if (vid == 0x056A) wacom ??= name;
            else if (usage == 0x02) pen ??= name;
        }
        return reporting ?? wacom ?? pen;
    }

    static string? NameOf(IntPtr h, uint vid)
    {
        uint len = 0;
        GetRawInputDeviceInfo(h, RIDI_DEVICENAME, IntPtr.Zero, ref len);
        if (len == 0) return null;
        var buf = new char[len + 1];
        string path;
        fixed (char* p = buf)
        {
            if ((int)GetRawInputDeviceInfo(h, RIDI_DEVICENAME, (IntPtr)p, ref len) <= 0) return null;
            path = new string(p);
        }
        if (NameByPath.TryGetValue(path, out var cached)) return cached;

        string? name = null;
        IntPtr f = CreateFileW(path, 0, 3 /*share read|write*/, IntPtr.Zero, 3 /*OPEN_EXISTING*/, 0, IntPtr.Zero);
        if (f != new IntPtr(-1))
        {
            var sb = new char[128];
            fixed (char* p = sb)
            {
                if (HidD_GetProductString(f, p, 256)) name = new string(p).Trim();
                if (!string.IsNullOrEmpty(name) && HidD_GetManufacturerString(f, p, 256))
                {
                    string maker = new string(p).Trim();
                    string brand = maker.Split(' ', ',', '.')[0];
                    if (brand.Length > 0 && !name!.Contains(brand, StringComparison.OrdinalIgnoreCase)) name = brand + " " + name;
                }
            }
            CloseHandle(f);
        }
        if (string.IsNullOrEmpty(name))
        {
            // No product string: fall back to the vendor and product id from the device path.
            int i = path.IndexOf("PID_", StringComparison.OrdinalIgnoreCase);
            string pid = i >= 0 && i + 8 <= path.Length ? path.Substring(i + 4, 4).ToUpperInvariant() : "?";
            name = vid == 0x056A ? $"Wacom tablet ({pid})" : null;
        }
        NameByPath[path] = name;
        return name;
    }

    const uint RIDI_DEVICENAME = 0x20000007, RIDI_DEVICEINFO = 0x2000000b;
    [StructLayout(LayoutKind.Sequential)]
    struct RAWINPUTDEVICELIST { public IntPtr hDevice; public uint dwType; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetRawInputDeviceInfoW")]
    static extern uint GetRawInputDeviceInfo(IntPtr hDevice, uint cmd, IntPtr data, ref uint size);
    [DllImport("user32.dll")]
    static extern uint GetRawInputDeviceList([Out] RAWINPUTDEVICELIST[]? list, ref uint count, uint size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("hid.dll")] static extern bool HidD_GetProductString(IntPtr h, char* buffer, int bufferBytes);
    [DllImport("hid.dll")] static extern bool HidD_GetManufacturerString(IntPtr h, char* buffer, int bufferBytes);
}

static class Log
{
    public static readonly string PathName = System.IO.Path.Combine(AppContext.BaseDirectory, "ghost-pen.log");
    static readonly object Gate = new();
    public static void Reset() { try { System.IO.File.WriteAllText(PathName, ""); } catch { } }
    public static void Write(string msg)
    {
        try { lock (Gate) System.IO.File.AppendAllText(PathName, $"{DateTime.Now:HH:mm:ss.fff} {msg}\r\n", Encoding.UTF8); }
        catch { }
    }
}
