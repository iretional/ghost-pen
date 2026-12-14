using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace GhostPen;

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
        if (!Os.IsWindows) return MacPenInput.TabletName; // macOS: from the pen's proximity event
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
