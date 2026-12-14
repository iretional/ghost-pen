using System;
using System.IO;
using System.Text.Json;

namespace PenOverlay;

/// <summary>User-adjustable settings, persisted as settings.json next to the executable.</summary>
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
    public bool FlipTiltX { get; set; }
    public bool FlipTiltY { get; set; }

    public static Settings Current { get; private set; } = new();
    public static event Action? Changed;

    static readonly string FilePath = Path.Combine(AppContext.BaseDirectory, "settings.json");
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

    public static void Reset() { Current = new Settings(); Changed?.Invoke(); }
    public static void NotifyChanged() => Changed?.Invoke();
}
