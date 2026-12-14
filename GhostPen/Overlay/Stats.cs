using System;

namespace GhostPen;

/// <summary>--stats / --bench: once a second, log frame pacing, redraws, pen reports and tilt changes.</summary>
static class Stats
{
    public static bool On;
    public static int Redraws, TiltChanges;
    static int _frames;
    static long _t0, _last, _reports0;
    static double _maxGap, _minTx = 1e9, _maxTx = -1e9;

    public static void Frame(PenState s, double shownTiltX)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        double f = System.Diagnostics.Stopwatch.Frequency;
        if (_t0 == 0 || (now - _last) / f > 0.5) { _t0 = _last = now; _reports0 = s.ReportCount; _frames = 0; _maxGap = 0; Redraws = 0; TiltChanges = 0; }
        _maxGap = Math.Max(_maxGap, (now - _last) / f * 1000);
        _last = now; _frames++;
        _minTx = Math.Min(_minTx, shownTiltX); _maxTx = Math.Max(_maxTx, shownTiltX);
        if ((now - _t0) / f < 1) return;
        Log.Write($"stats: frames {_frames}, redraws {Redraws}, max frame gap {_maxGap:F0} ms, reports {s.ReportCount - _reports0}, raw tilt changes {TiltChanges}, shown tiltX {_minTx:F1}..{_maxTx:F1}, inRange {s.InRange}");
        _t0 = now; _frames = 0; Redraws = 0; TiltChanges = 0; _maxGap = 0; _reports0 = s.ReportCount; _minTx = 1e9; _maxTx = -1e9;
    }
}
