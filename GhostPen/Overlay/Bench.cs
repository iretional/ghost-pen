using System;

namespace GhostPen;

/// <summary>--bench: drives the pen with made-up tilt and pressure for 6 s (after a 2 s warm-up) and logs the cost.</summary>
sealed class Bench
{
    TimeSpan _cpu0;
    double _t0;
    int _frames;

    /// <summary>Call once a frame with the seconds since start; returns true when the run is over.</summary>
    public bool Step(PenState s, double t, string what)
    {
        s.InRange = true; s.HasTilt = true; s.LastReportTick = Environment.TickCount64;
        s.TiltX = 45 * Math.Sin(t * 3); s.TiltY = 35 * Math.Cos(t * 2);
        s.Tip = true; s.Pressure = 0.5 + 0.5 * Math.Sin(t * 5);
        if (t < 2) return false;
        var cpuNow = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
        if (_frames++ == 0) { _cpu0 = cpuNow; _t0 = t; return false; }
        if (t < 8) return false;
        double dt = t - _t0, cpu = (cpuNow - _cpu0).TotalSeconds / dt * 100;
        Log.Write($"bench: {(_frames - 1) / dt:F1} fps, {cpu:F1}% of one core, {what}, scale {Settings.Current.Scale:F1}");
        return true;
    }
}
