using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia.Input;

namespace GhostPen;

/// <summary>
/// A keyboard shortcut: modifier keys plus one letter, digit or function key.
/// Saved in settings.json as text like "Ctrl+Shift+Alt+P"; "" means not set.
/// </summary>
readonly record struct KeyCombo(bool Ctrl, bool Shift, bool Alt, bool Meta, string Key)
{
    /// <summary>"Ctrl+Shift+Alt+P" → a combo; null for "" or anything that isn't one.</summary>
    public static KeyCombo? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        bool ctrl = false, shift = false, alt = false, meta = false; string key = "";
        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToUpperInvariant())
            {
                case "CTRL": ctrl = true; break;
                case "SHIFT": shift = true; break;
                case "ALT": alt = true; break;
                case "META": meta = true; break;
                default: key = raw.ToUpperInvariant(); break;
            }
        }
        var combo = new KeyCombo(ctrl, shift, alt, meta, key);
        return combo.IsValid ? combo : null;
    }

    /// <summary>From a key press in the settings window; null while only modifiers are down or the key can't be used.</summary>
    public static KeyCombo? From(Key key, KeyModifiers mods)
    {
        string? name = key switch
        {
            >= Avalonia.Input.Key.A and <= Avalonia.Input.Key.Z => key.ToString(),
            >= Avalonia.Input.Key.D0 and <= Avalonia.Input.Key.D9 => ((int)key - (int)Avalonia.Input.Key.D0).ToString(),
            >= Avalonia.Input.Key.F1 and <= Avalonia.Input.Key.F12 => key.ToString(),
            _ => null,
        };
        if (name == null) return null;
        var combo = new KeyCombo(mods.HasFlag(KeyModifiers.Control), mods.HasFlag(KeyModifiers.Shift), mods.HasFlag(KeyModifiers.Alt), mods.HasFlag(KeyModifiers.Meta), name);
        return combo.IsValid ? combo : null;
    }

    bool IsFunctionKey => Key.Length >= 2 && Key[0] == 'F' && int.TryParse(Key.AsSpan(1), out int n) && n is >= 1 and <= 12;
    bool IsLetterOrDigit => Key.Length == 1 && (Key[0] is >= 'A' and <= 'Z' or >= '0' and <= '9');

    /// <summary>A letter or digit needs Ctrl, Alt or the Windows/Command key, so typing never triggers it.</summary>
    public bool IsValid => IsFunctionKey || (IsLetterOrDigit && (Ctrl || Alt || Meta));

    /// <summary>The form kept in settings.json.</summary>
    public override string ToString() => (Ctrl ? "Ctrl+" : "") + (Shift ? "Shift+" : "") + (Alt ? "Alt+" : "") + (Meta ? "Meta+" : "") + Key;

    /// <summary>The form shown on the Shortcuts page: "CTRL + SHIFT + ALT + P" (OPT and CMD on macOS).</summary>
    public string Display()
    {
        var parts = new List<string>();
        if (Ctrl) parts.Add("CTRL");
        if (Shift) parts.Add("SHIFT");
        if (Alt) parts.Add(Os.IsMac ? "OPT" : "ALT");
        if (Meta) parts.Add(Os.IsMac ? "CMD" : "WIN");
        parts.Add(Key);
        return string.Join(" + ", parts);
    }

    /// <summary>Windows virtual-key code.</summary>
    public uint WindowsKey => IsFunctionKey ? (uint)(0x70 + int.Parse(Key.AsSpan(1)) - 1) : Key[0];

    /// <summary>macOS virtual key code (ANSI layout positions).</summary>
    public uint MacKey => MacKeys.TryGetValue(Key, out uint k) ? k : uint.MaxValue;

    static readonly Dictionary<string, uint> MacKeys = new()
    {
        ["A"] = 0, ["S"] = 1, ["D"] = 2, ["F"] = 3, ["H"] = 4, ["G"] = 5, ["Z"] = 6, ["X"] = 7, ["C"] = 8, ["V"] = 9, ["B"] = 11,
        ["Q"] = 12, ["W"] = 13, ["E"] = 14, ["R"] = 15, ["Y"] = 16, ["T"] = 17, ["1"] = 18, ["2"] = 19, ["3"] = 20, ["4"] = 21,
        ["6"] = 22, ["5"] = 23, ["9"] = 25, ["7"] = 26, ["8"] = 28, ["0"] = 29, ["O"] = 31, ["U"] = 32, ["I"] = 34, ["P"] = 35,
        ["L"] = 37, ["J"] = 38, ["K"] = 40, ["N"] = 45, ["M"] = 46,
        ["F1"] = 122, ["F2"] = 120, ["F3"] = 99, ["F4"] = 118, ["F5"] = 96, ["F6"] = 97, ["F7"] = 98, ["F8"] = 100,
        ["F9"] = 101, ["F10"] = 109, ["F11"] = 103, ["F12"] = 111,
    };
}

/// <summary>
/// One system-wide shortcut that works while another app has the keyboard (Shortcuts page: SHOW / HIDE PEN).
/// Windows: RegisterHotKey on a small thread of its own. macOS: Carbon's RegisterEventHotKey, which needs no
/// permission. Both refuse a combination another app already registered.
/// </summary>
static unsafe class GlobalHotkey
{
    /// <summary>Raised when the shortcut is pressed (Windows: on the hotkey thread; macOS: on the main thread).</summary>
    public static event Action? Pressed;

    /// <summary>The combination registered right now, or null.</summary>
    public static KeyCombo? Current { get; private set; }

    /// <summary>The combination the system refused last time, or null if the last <see cref="Set"/> worked.</summary>
    public static KeyCombo? Refused { get; private set; }

    /// <summary>
    /// Replaces the shortcut (null removes it). Returns false if the system refused, which normally means
    /// another app has those keys; nothing is registered then. Call from the UI thread.
    /// </summary>
    public static bool Set(KeyCombo? combo)
    {
        bool ok;
        try { ok = Os.IsMac ? SetMac(combo) : !Os.IsWindows || SetWindows(combo); }
        catch (Exception e) { Log.Write("Shortcut registration failed: " + e.Message); ok = false; }
        Current = ok ? combo : null;
        Refused = ok ? null : combo;
        if (combo != null) Log.Write($"Shortcut {combo}: {(ok ? "registered" : "refused (in use by another app?)")}");
        return ok;
    }

    // ---- Windows ------------------------------------------------------------------------------

    const uint WM_HOTKEY = 0x0312, WM_APP = 0x8000;
    static uint _threadId;
    static KeyCombo? _pending;
    static bool _result;
    static readonly AutoResetEvent Done = new(false);

    static bool SetWindows(KeyCombo? combo)
    {
        if (_threadId == 0)
        {
            var ready = new ManualResetEventSlim();
            new Thread(() =>
            {
                PeekMessageW(out MSG _, IntPtr.Zero, 0, 0, 0); // creates this thread's message queue
                _threadId = GetCurrentThreadId();
                ready.Set();
                while (GetMessageW(out MSG m, IntPtr.Zero, 0, 0) > 0)
                {
                    if (m.message == WM_HOTKEY) Pressed?.Invoke();
                    else if (m.message == WM_APP)
                    {
                        UnregisterHotKey(IntPtr.Zero, 1);
                        var c = _pending;
                        uint mods = c is { } k ? (k.Alt ? 1u : 0) | (k.Ctrl ? 2u : 0) | (k.Shift ? 4u : 0) | (k.Meta ? 8u : 0) | 0x4000 /*no repeat*/ : 0;
                        _result = c == null || RegisterHotKey(IntPtr.Zero, 1, mods, c.Value.WindowsKey);
                        Done.Set();
                    }
                }
            })
            { IsBackground = true, Name = "Ghost Pen shortcut" }.Start();
            ready.Wait(2000);
        }
        _pending = combo;
        if (!PostThreadMessageW(_threadId, WM_APP, IntPtr.Zero, IntPtr.Zero)) return false;
        return Done.WaitOne(2000) && _result;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; public uint lPrivate; }
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("user32.dll")] static extern int GetMessageW(out MSG msg, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PeekMessageW(out MSG m, IntPtr h, uint min, uint max, uint remove);
    [DllImport("user32.dll")] static extern bool PostThreadMessageW(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

    // ---- macOS (untested alpha) ---------------------------------------------------------------

    const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";
    static IntPtr _macHotKey;
    static bool _macHandler;

    static bool SetMac(KeyCombo? combo)
    {
        if (_macHotKey != IntPtr.Zero) { UnregisterEventHotKey(_macHotKey); _macHotKey = IntPtr.Zero; }
        if (combo is not { } c) return true;
        if (c.MacKey == uint.MaxValue) return false;
        if (!_macHandler)
        {
            var spec = new EventTypeSpec { eventClass = 0x6B657962 /*'keyb'*/, eventKind = 5 /*kEventHotKeyPressed*/ };
            delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, int> handler = &OnMacHotKey;
            int err = InstallEventHandler(GetApplicationEventTarget(), (IntPtr)handler, 1, &spec, IntPtr.Zero, IntPtr.Zero);
            if (err != 0) { Log.Write("InstallEventHandler failed: " + err); return false; }
            _macHandler = true;
        }
        uint mods = (c.Meta ? 0x100u : 0) | (c.Shift ? 0x200u : 0) | (c.Alt ? 0x800u : 0) | (c.Ctrl ? 0x1000u : 0);
        var id = new EventHotKeyID { signature = 0x47505354 /*'GPST'*/, id = 1 };
        int status = RegisterEventHotKey(c.MacKey, mods, id, GetApplicationEventTarget(), 0, out _macHotKey);
        if (status != 0) { _macHotKey = IntPtr.Zero; return false; }
        return true;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static int OnMacHotKey(IntPtr call, IntPtr ev, IntPtr user)
    {
        try { Pressed?.Invoke(); } catch (Exception e) { Log.Write("Shortcut handler failed: " + e.Message); }
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)] struct EventTypeSpec { public uint eventClass, eventKind; }
    [StructLayout(LayoutKind.Sequential)] struct EventHotKeyID { public uint signature, id; }
    [DllImport(Carbon)] static extern IntPtr GetApplicationEventTarget();
    [DllImport(Carbon)] static extern int InstallEventHandler(IntPtr target, IntPtr handler, uint count, EventTypeSpec* types, IntPtr userData, IntPtr handlerRef);
    [DllImport(Carbon)] static extern int RegisterEventHotKey(uint keyCode, uint modifiers, EventHotKeyID id, IntPtr target, uint options, out IntPtr hotKeyRef);
    [DllImport(Carbon)] static extern int UnregisterEventHotKey(IntPtr hotKeyRef);
}
