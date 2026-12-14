using System.Diagnostics;
using System.Net;
using System;
using Microsoft.Win32;

namespace GhostPen;

/// <summary>Advanced → STARTUP: the "Ghost Pen" value under HKCU\...\Run.</summary>
static class StartupEntry
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "Ghost Pen";

    /// <summary>"none" removes the entry; "settings" starts with the window open; "tray" starts hidden (--tray).</summary>
    public static void Apply(string mode)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (mode is "settings" or "tray" && Environment.ProcessPath is string exe)
                key.SetValue(Name, $"\"{exe}\"" + (mode == "tray" ? " --tray" : ""));
            else if (key.GetValue(Name) != null)
                key.DeleteValue(Name, false);
        }
        catch (Exception e) { Log.Write("Startup entry failed: " + e.Message); }
    }
}
