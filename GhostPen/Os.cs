using System;
using System.IO;

namespace GhostPen;

/// <summary>
/// The few things that differ between Windows and macOS outside the input and overlay code: the system's
/// name in UI text, and where settings.json and the log are kept.
/// </summary>
static class Os
{
    public static readonly bool IsMac = OperatingSystem.IsMacOS();
    public static readonly bool IsWindows = OperatingSystem.IsWindows();

    /// <summary>"Windows" or "macOS", for sentences in the settings window.</summary>
    public static string Name => IsMac ? "macOS" : "Windows";

    /// <summary>The macOS build is an untested alpha; the app says so in About and in the log.</summary>
    public static bool IsAlpha => IsMac;

    /// <summary>
    /// Folder for settings.json and ghost-pen.log. Windows: next to the exe (the app is one portable file).
    /// macOS: ~/Library/Application Support/Ghost Pen, because writing inside the .app bundle breaks its signature.
    /// </summary>
    public static readonly string DataDir = FindDataDir();

    static string FindDataDir()
    {
        if (!IsMac) return AppContext.BaseDirectory;
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "Ghost Pen");
        try { Directory.CreateDirectory(dir); } catch { return AppContext.BaseDirectory; }
        return dir;
    }
}
