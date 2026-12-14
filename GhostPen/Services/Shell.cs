using System.Diagnostics;
using System.Net;
using System;

namespace GhostPen;

/// <summary>Opens links, files and folders (About links, OPEN LOG, OPEN SETTINGS FOLDER).</summary>
static class Shell
{
    /// <summary>Opens a URL, file or folder with its default program.</summary>
    public static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception e) { Log.Write($"Open {target} failed: {e.Message}"); }
    }
}
