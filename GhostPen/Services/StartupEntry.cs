using System.Diagnostics;
using System.Net;
using System;
using Microsoft.Win32;

namespace GhostPen;

/// <summary>
/// Advanced → STARTUP. Windows: the "Ghost Pen" value under HKCU\...\Run.
/// macOS (untested alpha): a launch agent file in ~/Library/LaunchAgents.
/// </summary>
static class StartupEntry
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "Ghost Pen";

    /// <summary>"none" removes the entry; "settings" starts with the window open; "tray" starts hidden (--tray).</summary>
    public static void Apply(string mode)
    {
        if (OperatingSystem.IsMacOS()) { ApplyMac(mode); return; }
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

    static void ApplyMac(string mode)
    {
        try
        {
            string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents");
            string file = System.IO.Path.Combine(dir, "io.github.iretional.ghostpen.plist");
            if (mode is "settings" or "tray" && Environment.ProcessPath is string exe)
            {
                System.IO.Directory.CreateDirectory(dir);
                string args = $"<string>{WebUtility.HtmlEncode(exe)}</string>" + (mode == "tray" ? "<string>--tray</string>" : "");
                System.IO.File.WriteAllText(file,
                    "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n" +
                    $"<plist version=\"1.0\"><dict><key>Label</key><string>io.github.iretional.ghostpen</string><key>ProgramArguments</key><array>{args}</array><key>RunAtLoad</key><true/></dict></plist>\n");
            }
            else if (System.IO.File.Exists(file)) System.IO.File.Delete(file);
        }
        catch (Exception e) { Log.Write("Startup entry failed: " + e.Message); }
    }
}
