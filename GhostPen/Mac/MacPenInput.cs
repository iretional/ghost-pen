using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace GhostPen;

/// <summary>
/// macOS (untested alpha): reads the pen from the tablet data the system attaches to mouse events.
/// The tablet driver (e.g. Wacom's) turns pen reports into NSEvents; an NSEvent monitor receives a copy of
/// them without taking anything away from the drawing app, and mouse/tablet events need no permission.
///
/// What is not known yet, because nobody has run this with a real tablet: how many degrees a tilt of 1.0
/// is (60 is assumed, as other apps do), whether front/back is the right way round (FLIP F/B fixes it),
/// and whether hovering sends tilt. The first events are written to the log so a tester's log answers this.
/// </summary>
static unsafe class MacPenInput
{
    static readonly PenState State = PenState.Shared;
    const double TiltDegreesAtFull = 60;
    static int _logged;

    /// <summary>Name shown as the tablet, from the vendor id in the proximity event; null until a pen is seen.</summary>
    public static string? TabletName { get; private set; }

    /// <summary>Call once on the main thread after the app has started.</summary>
    public static void Start()
    {
        State.EventsOnlyOnMove = true; // no stream of reports while the pen is held still
        // NSEventMask bits = 1 << NSEventType: mouse down/up/moved/dragged (1-7, 25-27), tablet point (23), tablet proximity (24).
        ulong mask = 0;
        foreach (int t in new[] { 1, 2, 3, 4, 5, 6, 7, 23, 24, 25, 26, 27 }) mask |= 1UL << t;
        try { MacNative.AddEventMonitors(mask, &OnGlobal, &OnLocal); }
        catch (Exception e) { Log.Write("macOS event monitors failed: " + e); }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void OnGlobal(IntPtr block, IntPtr ev) => Handle(ev);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static IntPtr OnLocal(IntPtr block, IntPtr ev) { Handle(ev); return ev; }

    static void Handle(IntPtr ev)
    {
        try
        {
            if (ev == IntPtr.Zero) return;
            long type = MacNative.Long(ev, "type");
            bool mouse = type is >= 1 and <= 7 or >= 25 and <= 27;
            // Asking a non-mouse event for its subtype raises an Objective-C exception, so check the type first.
            long subtype = mouse ? MacNative.Short(ev, "subtype") : 0; // 1 = tablet point, 2 = tablet proximity
            if (type == 24 || subtype == 2) Proximity(ev, type);
            else if (type == 23 || subtype == 1) Point(ev, type);
        }
        catch (Exception e) { if (_logged++ < 40) Log.Write("macOS pen event failed: " + e.Message); }
    }

    static void Proximity(IntPtr ev, long type)
    {
        bool entering = MacNative.Bool(ev, "isEnteringProximity");
        long device = MacNative.Long(ev, "pointingDeviceType"); // 1 pen, 2 cursor (puck), 3 eraser
        long vendor = MacNative.Long(ev, "vendorID");
        State.InRange = entering;
        State.Eraser = entering && device == 3;
        if (!entering) State.Tip = false;
        State.LastReportTick = Environment.TickCount64;
        TabletName = vendor == 0x056A ? "Wacom tablet" : $"Tablet (vendor {vendor:X4})";
        if (_logged++ < 40) Log.Write($"mac proximity: type {type}, entering {entering}, deviceType {device}, vendor 0x{vendor:X4}");
        MacOverlayWake?.Invoke();
    }

    static void Point(IntPtr ev, long type)
    {
        var tilt = MacNative.Point(ev, "tilt");       // each axis -1..1
        float pressure = MacNative.Float(ev, "pressure"); // 0..1
        State.TiltX = tilt.X * TiltDegreesAtFull;
        State.TiltY = -tilt.Y * TiltDegreesAtFull;    // assumed: +y is away from the user, Ghost Pen wants + toward
        State.HasTilt = true;
        State.Pressure = pressure;
        State.Tip = pressure > 0;
        State.InRange = true;                         // in case the proximity event came before the app started
        State.LastReportTick = Environment.TickCount64;
        State.ReportCount++;
        TabletName ??= "Tablet";
        if (_logged++ < 40) Log.Write($"mac tablet point: type {type}, raw tilt ({tilt.X:F3}, {tilt.Y:F3}), pressure {pressure:F3}");
        MacOverlayWake?.Invoke();
    }

    /// <summary>Set by the overlay: called (on the main thread) whenever a pen event arrives.</summary>
    public static Action? MacOverlayWake;
}
