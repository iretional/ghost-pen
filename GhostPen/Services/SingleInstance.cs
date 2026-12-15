using System;
using System.Threading;

namespace GhostPen;

/// <summary>
/// One Ghost Pen at a time. Closing the settings window only hides it (the app keeps running in the tray), so
/// starting the exe again used to start a second copy that drew a second pen. Now a second start asks the
/// running copy to show its settings window and exits. This covers every copy of the exe, wherever it is.
/// Windows only: on macOS, Launch Services already keeps one copy of the app and sends it Reopen.
/// </summary>
static class SingleInstance
{
    const string RunningName = @"Local\GhostPen.Running", ShowName = @"Local\GhostPen.ShowSettings";
    static Mutex? _running;            // held for the life of the process
    static EventWaitHandle? _show;     // set by a second start

    /// <summary>
    /// True if this is the only Ghost Pen in this Windows session. Otherwise asks the running one to show its
    /// settings window (not for a sign-in start, --tray) and returns false: the caller should exit.
    /// </summary>
    public static bool Claim()
    {
        if (!OperatingSystem.IsWindows()) return true;
        try
        {
            _running = new Mutex(true, RunningName, out bool first);
            if (first)
            {
                _show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName);
                return true;
            }
            _running.Dispose(); _running = null;
            bool signin = Program.Has("--tray");
            if (!signin && EventWaitHandle.TryOpenExisting(ShowName, out var show)) using (show) show.Set();
            Log.Write(signin ? "Started at sign-in, but Ghost Pen is already running: this copy exits"
                             : "Started again: asked the running Ghost Pen to show its settings window, this copy exits");
            return false;
        }
        catch (Exception e)
        {
            Log.Write("Single-instance check failed, starting anyway: " + e.Message);
            return true;
        }
    }

    /// <summary>Calls <paramref name="show"/> (on a background thread) each time a second start asks for the window.</summary>
    public static void OnShowRequested(Action show)
    {
        var ev = _show;
        if (ev == null) return;
        new Thread(() => { while (true) { ev.WaitOne(); show(); } }) { IsBackground = true, Name = "SingleInstance" }.Start();
    }
}
