using System;
using System.Runtime.InteropServices;

namespace GhostPen;

/// <summary>
/// macOS (untested alpha): the handful of AppKit calls Ghost Pen needs, made through the Objective-C runtime
/// (objc_msgSend) so the project needs no macOS bindings. Everything here must run on the main thread.
/// </summary>
static unsafe class MacNative
{
    const string ObjC = "/usr/lib/libobjc.A.dylib";

    [StructLayout(LayoutKind.Sequential)]
    public struct NSPoint { public double X, Y; }

    [DllImport(ObjC)] static extern IntPtr objc_getClass(string name);
    [DllImport(ObjC)] static extern IntPtr sel_registerName(string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr Send(IntPtr self, IntPtr sel);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr Send(IntPtr self, IntPtr sel, IntPtr a);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr Send(IntPtr self, IntPtr sel, long a);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr Send(IntPtr self, IntPtr sel, byte a);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr Send(IntPtr self, IntPtr sel, NSPoint a);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr Send(IntPtr self, IntPtr sel, ulong mask, IntPtr block);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern NSPoint SendPoint(IntPtr self, IntPtr sel);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern float SendFloat(IntPtr self, IntPtr sel);

    public static IntPtr Class(string name) => objc_getClass(name);
    public static IntPtr Sel(string name) => sel_registerName(name);
    public static long Long(IntPtr obj, string sel) => (long)Send(obj, Sel(sel));
    /// <summary>For methods that return a 16-bit value (NSEventSubtype): the upper bits of the register are not defined.</summary>
    public static short Short(IntPtr obj, string sel) => unchecked((short)(long)Send(obj, Sel(sel)));
    public static bool Bool(IntPtr obj, string sel) => ((long)Send(obj, Sel(sel)) & 0xFF) != 0;
    public static float Float(IntPtr obj, string sel) => SendFloat(obj, Sel(sel));
    public static NSPoint Point(IntPtr obj, string sel) => SendPoint(obj, Sel(sel));

    // ---- overlay window -----------------------------------------------------------------------

    /// <summary>Cursor position in screen points, origin at the bottom-left of the main screen (same space as window frames).</summary>
    public static NSPoint MouseLocation() => SendPoint(Class("NSEvent"), Sel("mouseLocation"));

    /// <summary>Makes an NSWindow ignore the mouse, float above everything on every Space, and drop its shadow.</summary>
    public static void MakeOverlay(IntPtr window)
    {
        Send(window, Sel("setIgnoresMouseEvents:"), (byte)1);
        Send(window, Sel("setHasShadow:"), (byte)0);
        Send(window, Sel("setLevel:"), 1000L);                // NSScreenSaverWindowLevel: above menus and the Dock
        // canJoinAllSpaces | stationary | ignoresCycle | fullScreenAuxiliary
        Send(window, Sel("setCollectionBehavior:"), (long)((1 << 0) | (1 << 4) | (1 << 6) | (1 << 8)));
    }

    public static void SetLevelTop(IntPtr window) => Send(window, Sel("setLevel:"), 1000L);
    public static void MoveTo(IntPtr window, double x, double y) => Send(window, Sel("setFrameOrigin:"), new NSPoint { X = x, Y = y });
    public static void ShowWithoutActivating(IntPtr window) => Send(window, Sel("orderFrontRegardless"));
    public static void Hide(IntPtr window) => Send(window, Sel("orderOut:"), IntPtr.Zero);

    // ---- event monitors -----------------------------------------------------------------------

    // An Objective-C block that never captures anything ("global block"): a small struct whose invoke field
    // points at a C function. See the Block ABI in the clang documentation.
    [StructLayout(LayoutKind.Sequential)]
    struct BlockLiteral { public IntPtr Isa; public int Flags, Reserved; public IntPtr Invoke; public BlockDescriptor* Descriptor; }
    [StructLayout(LayoutKind.Sequential)]
    struct BlockDescriptor { public nuint Reserved, Size; }

    static IntPtr MakeBlock(IntPtr invoke)
    {
        IntPtr isa = NativeLibrary.GetExport(NativeLibrary.Load("/usr/lib/libSystem.B.dylib"), "_NSConcreteGlobalBlock");
        var desc = (BlockDescriptor*)NativeMemory.AllocZeroed((nuint)sizeof(BlockDescriptor));
        desc->Size = (nuint)sizeof(BlockLiteral);
        var block = (BlockLiteral*)NativeMemory.AllocZeroed((nuint)sizeof(BlockLiteral));
        block->Isa = isa;
        block->Flags = 1 << 28; // BLOCK_IS_GLOBAL
        block->Invoke = invoke;
        block->Descriptor = desc;
        return (IntPtr)block; // never freed: the monitors live as long as the app
    }

    /// <summary>
    /// Watches events going to other apps (global monitor, a copy: nothing is taken away from them) and to
    /// this app (local monitor). <paramref name="global"/> is void(block, NSEvent*), <paramref name="local"/>
    /// is NSEvent*(block, NSEvent*) and must return the event.
    /// </summary>
    public static void AddEventMonitors(ulong mask, delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void> global, delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr> local)
    {
        IntPtr ns = Class("NSEvent");
        IntPtr g = Send(ns, Sel("addGlobalMonitorForEventsMatchingMask:handler:"), mask, MakeBlock((IntPtr)global));
        IntPtr l = Send(ns, Sel("addLocalMonitorForEventsMatchingMask:handler:"), mask, MakeBlock((IntPtr)local));
        Log.Write($"macOS event monitors: global {(g != IntPtr.Zero ? "ok" : "FAILED")}, local {(l != IntPtr.Zero ? "ok" : "FAILED")}");
    }
}
