using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace GhostPen;

/// <summary>
/// About → REPORT A PROBLEM: opens GitHub's bug report form with the version, OS, tablet and log already
/// filled in, so a report takes one click. Nothing is sent by the app itself: the form opens in the browser
/// and the user reviews it before submitting. The full text is also put on the clipboard, because a very
/// long log is cut to fit in the link.
/// </summary>
static class ProblemReport
{
    const int MaxLogInUrl = 4000; // characters; GitHub links stop working somewhere past 8 KB

    /// <summary>Version, OS, runtime, display, tablet and pen input, one per line.</summary>
    public static string Summary(string? display)
    {
        var s = PenState.Shared;
        var tablet = Tablet();
        var b = new StringBuilder();
        b.AppendLine($"Ghost Pen {UpdateChecker.CurrentText}");
        b.AppendLine($"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        b.AppendLine($"Runtime: .NET {Environment.Version}");
        if (display != null) b.AppendLine($"Display: {display}");
        b.AppendLine($"Tablet: {tablet ?? "not found"}");
        b.AppendLine($"Pen reports so far: {s.ReportCount}{(s.ReportCount > 0 && !s.HasTilt ? " (no tilt reported)" : "")}");
        return b.ToString();
    }

    static string ReadLog()
    {
        try
        {
            using var f = new FileStream(Log.PathName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return new StreamReader(f, Encoding.UTF8).ReadToEnd();
        }
        catch { return "(no log)"; }
    }

    /// <summary>The device list is at the top of the log and matters most, so keep the start, then the end.</summary>
    static string Shorten(string log)
    {
        if (log.Length <= MaxLogInUrl) return log;
        int head = MaxLogInUrl * 3 / 4, tail = MaxLogInUrl - head;
        return log[..head] + "\n... (cut here; the full log is on your clipboard) ...\n" + log[^tail..];
    }

    public static string Url(string summary, string log)
    {
        string q(string v) => Uri.EscapeDataString(v);
        return UpdateChecker.RepoUrl + "/issues/new?template=bug_report.yml"
            + "&tablet=" + q(Tablet() ?? "")
            + "&version=" + q($"Ghost Pen {UpdateChecker.CurrentText}, {RuntimeInformation.OSDescription}")
            + "&log=" + q(summary + "\n" + Shorten(log));
    }

    static string? Tablet() { try { return TabletInfo.Find(PenState.Shared); } catch { return null; } }

    /// <summary>Puts the full report on the clipboard (if given one) and opens the prefilled form.</summary>
    public static async void Open(Avalonia.Input.Platform.IClipboard? clipboard, string? display)
    {
        var summary = Summary(display);
        var log = ReadLog();
        try { if (clipboard != null) await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, summary + "\n" + log); }
        catch (Exception e) { Log.Write("Clipboard failed: " + e.Message); }
        Shell.Open(Url(summary, log));
    }
}
