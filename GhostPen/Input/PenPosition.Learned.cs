using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace GhostPen;

/// <summary>
/// The pen position for devices Windows doesn't map to the screen, mainly Wacom's own reports: their X and Y are
/// tablet units, and only Wacom's driver knows which part of the screen the tablet covers. Its own mapping is used
/// first (PenPosition.Wacom.cs); this is for when there is none (no Wintab, mouse mode) or the cursor shows it to be
/// wrong. Ghost Pen learns the mapping by watching the cursor while the cursor follows the pen (over the desktop and
/// most windows): each time the pen rests for a moment, the pen's X and Y and the cursor make one point, and a
/// straight-line fit through the points (<c>screen = a + b·x + c·y</c> for each screen axis, so a rotated tablet works
/// too) gives the mapping. From then on the pen is drawn where its own reports say, so it keeps following where the
/// cursor stops (apps that take pen input themselves, such as Photoshop, Chrome or ibis Paint). The mapping is kept in
/// pen-position.txt next to settings.json, so it works from the start next time; when the cursor shows that it changed
/// (another screen area in the driver's settings), it is learned again and the cursor is used until then.
/// </summary>
static partial class PenPosition
{
    const int MaxPoints = 48;
    const double MaxRms = 2, MaxError = 5;      // px: a fit this good is used
    const double Disagree = 10;                  // px: a new point this far off counts against the fit
    const int DisagreeToReset = 4;               // ...and this many in a row (at different places) mean it changed
    const double MinSpanX = 300, MinSpanY = 200; // px: the points must cover at least this much of the screen

    sealed class Learned
    {
        public IntPtr Device;
        public string Path = "";
        public readonly List<(double Rx, double Ry, double Cx, double Cy)> Points = new();
        public bool Ok;                 // Fit is in use
        public double Mx, My;           // fit centre (raw units)
        public double[] Fx = new double[3], Fy = new double[3];
        public double Rms;
        public int Disagreements;
        public bool FromFile;
        // Watching the cursor and the pen frame by frame.
        public int LastCx = int.MinValue, LastCy;
        public long CursorMovedAt = long.MinValue / 2;
        public int StillRx = int.MinValue, StillRy;
        public long RawStillSince;
        public double PickRx = double.NaN, PickRy;
    }

    static Learned? _learned;
    static string FilePath => Path.Combine(Os.DataDir, "pen-position.txt");

    /// <summary>
    /// Called by the overlay once a frame with the cursor (physical pixels). Takes a point when the cursor has just
    /// followed the pen to a rest, and keeps the mapping up to date. Only for devices Windows itself doesn't map.
    /// </summary>
    public static void Learn(PenState s, int cx, int cy)
    {
        if (!OperatingSystem.IsWindows() || !s.HasPosition || !s.InRange) return;
        long now = Environment.TickCount64;
        if (now - s.LastReportTick > 100 || s.PositionDevice != s.DeviceHandle) return;
        if (MapFor(s.PositionDevice, now).Ok) return; // Windows maps it: nothing to learn
        var l = LearnedFor(s.PositionDevice);

        if (cx != l.LastCx || cy != l.LastCy) { l.LastCx = cx; l.LastCy = cy; l.CursorMovedAt = now; }
        int rx = s.RawX, ry = s.RawY;
        double span = Math.Max(s.XMax - s.XMin, s.YMax - s.YMin);
        double tol = Math.Max(2, 0.0005 * span); // about a pixel
        if (Math.Abs(rx - l.StillRx) > tol || Math.Abs(ry - l.StillRy) > tol) { l.StillRx = rx; l.StillRy = ry; l.RawStillSince = now; }

        // The pen rests (its X and Y hold still) and so does the cursor, which stopped when the pen stopped: Windows
        // moved it with the pen, so it shows where the driver puts the pen. A cursor that stopped before the pen did
        // doesn't count: the app under the pen holds it while the pen moves on.
        bool penStill = now - l.RawStillSince >= 40;
        bool cursorStill = now - l.CursorMovedAt >= 40, cursorFollowed = l.CursorMovedAt >= l.RawStillSince - 40;
        if (!penStill || !cursorStill || !cursorFollowed) return;
        // One point per place: the pen has to move a little before the next one.
        if (!double.IsNaN(l.PickRx) && Math.Abs(rx - l.PickRx) + Math.Abs(ry - l.PickRy) < 0.02 * span) return;
        l.PickRx = rx; l.PickRy = ry;
        CheckWacom(s, rx, ry, cx, cy);

        if (l.Ok)
        {
            var (px, py) = Apply(l, rx, ry);
            double err = Math.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy));
            if (err > Disagree)
            {
                if (++l.Disagreements < DisagreeToReset) return;
                Log.Write($"Pen position: the cursor is {err:F0} px from where the learned mapping puts the pen, {DisagreeToReset} times in a row; " +
                          "learning it again (following the cursor until then)");
                l.Points.Clear(); l.Ok = false; l.FromFile = false; l.Disagreements = 0;
                Save(null);
            }
            else l.Disagreements = 0;
        }
        l.Points.Add((rx, ry, cx, cy));
        if (l.Points.Count > MaxPoints) l.Points.RemoveAt(0);
        Refit(l);
    }

    /// <summary>The learned screen position of the pen, or false while there is no good mapping for its device.</summary>
    static bool TryLearned(PenState s, out int x, out int y)
    {
        x = y = 0;
        var l = LearnedFor(s.PositionDevice);
        if (!l.Ok) return false;
        var (px, py) = Apply(l, s.RawX, s.RawY);
        // Stay on the desktop: the fit is a straight line, and the pen's own area may be a little larger.
        int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77), vw = GetSystemMetrics(78), vh = GetSystemMetrics(79);
        x = (int)Math.Round(Math.Clamp(px, vx, vx + vw - 1));
        y = (int)Math.Round(Math.Clamp(py, vy, vy + vh - 1));
        return true;
    }

    static (double X, double Y) Apply(Learned l, double rx, double ry)
    {
        double dx = rx - l.Mx, dy = ry - l.My;
        return (l.Fx[0] + l.Fx[1] * dx + l.Fx[2] * dy, l.Fy[0] + l.Fy[1] * dx + l.Fy[2] * dy);
    }

    static Learned LearnedFor(IntPtr dev)
    {
        if (_learned != null && _learned.Device == dev) return _learned;
        var l = new Learned { Device = dev, Path = DevicePath(dev) ?? "" };
        Load(l);
        return _learned = l;
    }

    /// <summary>Least squares through the points; dropped points the fit can't explain (one bad sample), then checked.</summary>
    static void Refit(Learned l)
    {
        var pts = l.Points;
        for (int pass = 0; pass < 3 && pts.Count >= 6; pass++)
        {
            if (!Solve(pts, out double mx, out double my, out var fx, out var fy)) return;
            double sum = 0, worst = 0; int worstAt = -1;
            for (int i = 0; i < pts.Count; i++)
            {
                double dx = pts[i].Rx - mx, dy = pts[i].Ry - my;
                double ex = fx[0] + fx[1] * dx + fx[2] * dy - pts[i].Cx, ey = fy[0] + fy[1] * dx + fy[2] * dy - pts[i].Cy;
                double e = Math.Sqrt(ex * ex + ey * ey);
                sum += e * e;
                if (e > worst) { worst = e; worstAt = i; }
            }
            double rms = Math.Sqrt(sum / pts.Count);
            if (worst > MaxError && pts.Count > 6) { pts.RemoveAt(worstAt); continue; }
            if (rms > MaxRms || worst > MaxError || !Spread(pts)) return; // not good enough yet: keep what was in use
            bool first = !l.Ok || l.FromFile;
            double moved = l.Ok ? Math.Abs(fx[0] - l.Fx[0]) + Math.Abs(fy[0] - l.Fy[0]) : 0;
            (l.Mx, l.My, l.Fx, l.Fy, l.Rms, l.Ok, l.FromFile) = (mx, my, fx, fy, rms, true, false);
            if (first)
                Log.Write($"Pen position learned for {l.Path}: {pts.Count} points, {rms:F1} px off on average; " +
                          $"x = {fx[0]:F0} {fx[1]:+0.#####;-0.#####}·dx {fx[2]:+0.#####;-0.#####}·dy, y = {fy[0]:F0} {fy[1]:+0.#####;-0.#####}·dx {fy[2]:+0.#####;-0.#####}·dy");
            if (first || moved > 1 || pts.Count % 12 == 0) Save(l);
            return;
        }
    }

    static bool Spread(List<(double Rx, double Ry, double Cx, double Cy)> pts)
    {
        double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
        foreach (var p in pts) { x0 = Math.Min(x0, p.Cx); x1 = Math.Max(x1, p.Cx); y0 = Math.Min(y0, p.Cy); y1 = Math.Max(y1, p.Cy); }
        return x1 - x0 >= MinSpanX && y1 - y0 >= MinSpanY;
    }

    /// <summary>Fits cx and cy as a + b·(rx − mx) + c·(ry − my); false when the points lie on a line.</summary>
    static bool Solve(List<(double Rx, double Ry, double Cx, double Cy)> pts, out double mx, out double my, out double[] fx, out double[] fy)
    {
        fx = fy = Array.Empty<double>();
        mx = my = 0;
        foreach (var p in pts) { mx += p.Rx; my += p.Ry; }
        mx /= pts.Count; my /= pts.Count;
        double sxx = 0, sxy = 0, syy = 0, cx0 = 0, cxx = 0, cxy = 0, cy0 = 0, cyx = 0, cyy = 0;
        foreach (var p in pts)
        {
            double dx = p.Rx - mx, dy = p.Ry - my;
            sxx += dx * dx; sxy += dx * dy; syy += dy * dy;
            cx0 += p.Cx; cxx += p.Cx * dx; cxy += p.Cx * dy;
            cy0 += p.Cy; cyx += p.Cy * dx; cyy += p.Cy * dy;
        }
        // Centred, the constant term separates: a = mean; b and c from the 2 × 2 system.
        double det = sxx * syy - sxy * sxy;
        if (det <= 1e-9 * Math.Max(1, sxx * syy)) return false;
        fx = new[] { cx0 / pts.Count, (cxx * syy - cxy * sxy) / det, (cxy * sxx - cxx * sxy) / det };
        fy = new[] { cy0 / pts.Count, (cyx * syy - cyy * sxy) / det, (cyy * sxx - cyx * sxy) / det };
        return true;
    }

    // ---- pen-position.txt: device path, then mx my fx0 fx1 fx2 fy0 fy1 fy2 -------------------------------------

    static void Load(Learned l)
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            var lines = File.ReadAllLines(FilePath);
            if (lines.Length < 2 || !string.Equals(lines[0].Trim(), l.Path, StringComparison.OrdinalIgnoreCase)) return;
            var v = Array.ConvertAll(lines[1].Split(' ', StringSplitOptions.RemoveEmptyEntries), t => double.Parse(t, CultureInfo.InvariantCulture));
            if (v.Length != 8) return;
            (l.Mx, l.My, l.Fx, l.Fy) = (v[0], v[1], new[] { v[2], v[3], v[4] }, new[] { v[5], v[6], v[7] });
            l.Ok = l.FromFile = true;
            Log.Write($"Pen position: using the mapping learned before for {l.Path}");
        }
        catch (Exception e) { Log.Write("Pen position: couldn't read pen-position.txt: " + e.Message); }
    }

    /// <summary>Writes the mapping, or deletes the file when it turned out wrong (<paramref name="l"/> null).</summary>
    static void Save(Learned? l)
    {
        try
        {
            if (l == null) { if (File.Exists(FilePath)) File.Delete(FilePath); return; }
            string nums = string.Join(" ", new[] { l.Mx, l.My, l.Fx[0], l.Fx[1], l.Fx[2], l.Fy[0], l.Fy[1], l.Fy[2] }
                .Select(d => d.ToString("R", CultureInfo.InvariantCulture)));
            File.WriteAllText(FilePath, l.Path + "\n" + nums + "\n");
        }
        catch (Exception e) { Log.Write("Pen position: couldn't write pen-position.txt: " + e.Message); }
    }
}
