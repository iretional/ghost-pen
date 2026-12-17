using System;
using System.IO;
using System.Text.Json;

namespace GhostPen;

/// <summary>User-adjustable settings, persisted as settings.json in <see cref="Os.DataDir"/> (next to the exe on Windows).</summary>
sealed class Settings
{
    public double Opacity { get; set; } = 0.93;          // 0..1
    public double Scale { get; set; } = 1.3;             // pen size multiplier
    public double CameraElevation { get; set; } = 80;    // degrees above the surface (90 = straight down)
    public double Smoothness { get; set; } = 0.8;        // 0..1, 1 = smoothest, 0 = raw tilt applied immediately
    public double HoverLift { get; set; } = 0;           // DIPs the pen floats while hovering (0 = on the surface)
    public double HoldMs { get; set; } = 60;             // keep showing after proximity is lost
    public double PredictionMs { get; set; } = 3;        // draw the pen where the cursor will be this far ahead (0..10)
    public bool AlwaysShow { get; set; }                 // keep the pen visible even with the pen away
    public bool ShowShadow { get; set; } = true;
    public bool ShowPressureRing { get; set; }
    public bool ShowTrace { get; set; }                  // PEN TRACE: a yellow line along the tip's path, kept 0.5 s (Windows)
    public bool FlipTiltX { get; set; }
    public bool FlipTiltY { get; set; }
    public string PenStyle { get; set; } = "digital";    // digital | sharp | flat (PenShape); chosen under the preview
    // Pen colours, "#RRGGBB" with a separate opacity (0..1); chosen with the circles at the preview's top right.
    public const string DefaultPenFill = "#2D3036", DefaultPenStroke = "#F5F5F5";
    public const double DefaultPenFillOpacity = 1, DefaultPenStrokeOpacity = 0.86;
    public string PenFill { get; set; } = DefaultPenFill;
    public double PenFillOpacity { get; set; } = DefaultPenFillOpacity;
    public string PenStroke { get; set; } = DefaultPenStroke;
    public double PenStrokeOpacity { get; set; } = DefaultPenStrokeOpacity;
    // MANUAL TILTING (next to VIEW ANGLE): ignore the pen's tilt and draw it at a fixed angle from the surface.
    // 0 and 180 lie flat (leaning one way or the other), 90 and 270 stand straight up. Kept apart from CameraElevation.
    public bool ManualTilt { get; set; }
    public double ManualTiltAngle { get; set; } = 70;

    // Advanced page. RESET leaves these alone.
    public string Startup { get; set; } = "none";     // none | settings | tray (HKCU Run entry)
    public bool CheckUpdates { get; set; } = true;      // look for a new GitHub release at start and once a day
    public bool LogPerformance { get; set; }            // write frame timing to the log once a second
    public string ColorTheme { get; set; } = "dark";    // dark | light: settings window and tray icon

    // Shortcuts page. RESET leaves this alone; the page has its own RESET TO DEFAULT.
    public const string DefaultToggleShortcut = "Ctrl+Shift+Alt+P";
    public string ToggleShortcut { get; set; } = DefaultToggleShortcut; // show / hide the pen; "" = not set

    /// <summary>Set by the show / hide shortcut. Not saved: the pen is always shown again after a restart.</summary>
    public static bool PenHidden { get; private set; }
    public static void TogglePen()
    {
        PenHidden = !PenHidden;
        Log.Write(PenHidden ? "Pen hidden (shortcut)" : "Pen shown (shortcut)");
        Changed?.Invoke();
    }

    public static Settings Current { get; private set; } = new();
    public static event Action? Changed;

    static readonly string FilePath = Path.Combine(Os.DataDir, "settings.json");
    static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
                Current = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch (Exception e) { Log.Write("Settings load failed: " + e.Message); }
    }

    public static void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(Current, JsonOpts)); }
        catch (Exception e) { Log.Write("Settings save failed: " + e.Message); }
    }

    public static void Reset()
    {
        var old = Current;
        Current = new Settings { Startup = old.Startup, CheckUpdates = old.CheckUpdates, LogPerformance = old.LogPerformance, ColorTheme = old.ColorTheme, ToggleShortcut = old.ToggleShortcut };
        Changed?.Invoke();
    }
    public static void NotifyChanged() => Changed?.Invoke();
}
