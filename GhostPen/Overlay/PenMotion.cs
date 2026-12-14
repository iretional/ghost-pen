using System;

namespace GhostPen;

/// <summary>
/// What the drawn pen should look like right now: smoothed tilt, pressure, hover lift and fade.
/// Platform-neutral; the Windows overlay and the macOS overlay both call <see cref="Step"/> once a frame.
/// </summary>
sealed class PenMotion
{
    const int TimeoutMs = 250; // treat the pen as gone if no report for this long

    readonly PenState _s;
    long _lastActiveTick = -100000, _lastStepTs;
    bool _wasActive;
    double _dtx, _dty; // tilt speed, for the filter

    /// <summary>Smoothed tilt in degrees, pressure 0..1, fade 0..1 and hover lift in pixels.</summary>
    public double Tx, Ty, Pressure, Alpha, Lift;

    public PenMotion(PenState s) => _s = s;

    static double OneEuro(double prev, double raw, ref double dPrev, double dt, double minCutoff, double beta)
    {
        static double A(double cutoff, double dt) { double tau = 1 / (2 * Math.PI * cutoff); return dt / (dt + tau); }
        double d = (raw - prev) / dt;
        dPrev += (d - dPrev) * A(1.0, dt);
        return prev + (raw - prev) * A(minCutoff + beta * Math.Abs(dPrev), dt);
    }

    /// <summary>Advances smoothing by one frame; returns true while the pen is visible. <paramref name="dpi"/>: pixels per DIP.</summary>
    public bool Step(double dpi)
    {
        var cfg = Settings.Current;
        long now = Environment.TickCount64;
        long nowTs = System.Diagnostics.Stopwatch.GetTimestamp();
        bool active = _s.IsLive(now, TimeoutMs);
        if (active) _lastActiveTick = now;
        // Near the edge of hover range the tablet drops in and out of proximity many times a
        // second; hold the pen through short dropouts and fade out slowly instead of blinking.
        bool show = !Settings.PenHidden && (cfg.AlwaysShow || now - _lastActiveTick < Math.Clamp(cfg.HoldMs, 50, 500));
        Alpha += ((show ? 1 : 0) - Alpha) * (show ? 0.4 : 0.08);
        if (Alpha < 0.005) Alpha = 0;
        if (active)
        {
            // The tablet reports tilt in whole degrees, and one degree moves the far end of the pen
            // by ~10 px, so following the raw value shows every step. A plain low-pass hides the
            // steps only by adding lag, so use a speed-adaptive ("1 euro") filter: heavy smoothing
            // while the tilt changes slowly (where the steps show), almost none while it changes fast.
            double dt = Math.Clamp((nowTs - _lastStepTs) / (double)System.Diagnostics.Stopwatch.Frequency, 0.001, 0.1);
            double rx = _s.TiltX, ry = _s.TiltY;
            if (cfg.FlipTiltX) rx = -rx;
            if (cfg.FlipTiltY) ry = -ry;
            double smooth = Math.Clamp(cfg.Smoothness, 0, 1);
            if (!_wasActive || smooth < 0.005) { Tx = rx; Ty = ry; _dtx = _dty = 0; } // pen just arrived, or smoothing off: raw tilt
            else
            {
                // Smoothness 1 = 0.4 Hz minimum cutoff (very smooth), approaching 0 = 30 Hz (practically raw).
                double r = 1 - smooth;
                double minCut = 0.4 * Math.Pow(75, r), beta = 0.04 + 0.26 * r;   // Hz, Hz per deg/s
                Tx = OneEuro(Tx, rx, ref _dtx, dt, minCut, beta);
                Ty = OneEuro(Ty, ry, ref _dty, dt, minCut, beta);
            }
            Pressure += ((_s.Tip ? _s.Pressure : 0) - Pressure) * 0.5;
            Lift += ((_s.Tip ? 0 : _s.Hover * cfg.HoverLift * dpi) - Lift) * 0.4;
        }
        _wasActive = active;
        _lastStepTs = nowTs;
        return Alpha > 0;
    }
}
