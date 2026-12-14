using System;
using SkiaSharp;

namespace PenOverlay;

/// <summary>
/// Draws the virtual pen with SkiaSharp. Platform-neutral: used by the Windows overlay and by the
/// settings window's preview (and later by a macOS overlay).
/// </summary>
static class PenPainter
{
    static readonly SKColor Body = new(45, 48, 54), BodyEraser = new(200, 110, 120),
        Cap = new(84, 88, 98), CapEraser = new(225, 150, 158),
        Outline = new(245, 245, 245, 220), Shadow = new(0, 0, 0, 70), Accent = new(60, 160, 255, 240);

    /// <summary>
    /// Draws the pen with its tip at (cx, cy): shadow, body, end face and pressure ring.
    /// <paramref name="len"/> is the pen length and <paramref name="scale"/> the size factor, both in pixels;
    /// <paramref name="dpi"/> is the pixel scale of the target (1 = 96 dpi).
    /// </summary>
    public static void Paint(SKCanvas g, float cx, float cy, double tiltX, double tiltY, double pressure, double lift, bool eraser,
        Settings cfg, double scale, double len, double dpi)
    {
        // Pen axis in tablet space (x right, y toward user, z up), from tip to tail.
        double ax = Math.Tan(Math.Clamp(tiltX, -80, 80) * Math.PI / 180);
        double ay = Math.Tan(Math.Clamp(tiltY, -80, 80) * Math.PI / 180);
        double n = Math.Sqrt(ax * ax + ay * ay + 1);
        double dx = ax / n, dy = ay / n, dz = 1 / n;
        // Oblique projection: looking down at the surface from the camera elevation.
        double el = Math.Clamp(cfg.CameraElevation, 5, 90) * Math.PI / 180;
        double axX = dx * len, axY = (dy * Math.Sin(el) - dz * Math.Cos(el)) * len; // tip -> tail on screen
        double grX = dx * len;                                                     // shadow = footprint
        float tipX = cx, tipY = cy - (float)lift;
        float off = (float)(3 * scale);
        // Fake 3D: the silhouette is the profile of a solid of revolution. Seen at an angle, each
        // circular cross-section becomes an ellipse, so an upright pen looks like a short, full-bodied
        // pen with its end face showing, not like a squashed picture.
        double towardCamera = dy * Math.Cos(el) + dz * Math.Sin(el); // axis . view direction

        using var fill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        using var stroke = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke };

        if (cfg.ShowShadow)
        {
            // Shadow: the same solid lit from straight above, lying on the surface, then seen from the camera.
            using var shadow = PenShape.Solid(grX, dy * len, len, dz, out var unused);
            unused.Dispose();
            shadow.Transform(new SKMatrix(1, 0, cx + off, 0, (float)Math.Sin(el), cy + off, 0, 0, 1));
            fill.Color = Shadow;
            g.DrawPath(shadow, fill);
        }

        using (var pen = PenShape.Solid(axX, axY, len, Math.Abs(towardCamera), out SKPath cap))
        using (cap)
        {
            var place = SKMatrix.CreateTranslation(tipX, tipY);
            pen.Transform(place); cap.Transform(place);
            stroke.Color = Outline; stroke.StrokeWidth = (float)Math.Max(3, 2.4 * scale); stroke.StrokeJoin = SKStrokeJoin.Round;
            g.DrawPath(pen, stroke);
            fill.Color = eraser ? BodyEraser : Body;
            g.DrawPath(pen, fill);
            if (towardCamera > 0.02) // end face of the tail
            {
                fill.Color = eraser ? CapEraser : Cap;
                g.DrawPath(cap, fill);
                stroke.StrokeWidth = (float)Math.Max(1, 0.6 * scale); stroke.StrokeJoin = SKStrokeJoin.Miter;
                g.DrawPath(cap, stroke);
            }
        }

        // Contact / pressure indicator.
        if (cfg.ShowPressureRing && pressure > 0.005)
        {
            float r = (float)((4 + pressure * 18) * scale), ry = (float)(r * Math.Sin(el));
            stroke.Color = Accent; stroke.StrokeWidth = 2;
            g.DrawOval(new SKRect(cx - r, cy - ry, cx + r, cy + ry), stroke);
        }
        float d = (float)(2 * dpi);
        fill.Color = Accent;
        g.DrawOval(new SKRect(cx - d, cy - d, cx + d, cy + d), fill);
    }
}

/// <summary>
/// The pen silhouette, from the built-in Assets/pen.svg (one path, tip at the bottom centre, pen pointing
/// straight up). The outline is read as the profile of a solid of revolution.
/// </summary>
static class PenShape
{
    static PenShape() => Load();

    /// <summary>Half the pen's width as a fraction of its length.</summary>
    public static double HalfWidth { get; private set; }

    const int Slices = 64;
    static float[] _radius = Array.Empty<float>(); // profile: radius at each slice, in units of the length

    /// <summary>
    /// Outline of the pen as a solid of revolution, tip at the origin. (ax, ay) is the projected axis
    /// (tip to tail, pixels), <paramref name="len"/> the true length, and <paramref name="k"/> = |axis . view
    /// direction|: 0 seen from the side, 1 seen end-on. The result is the union of the projected
    /// cross-sections; <paramref name="cap"/> is the tail's end face.
    /// </summary>
    public static SKPath Solid(double ax, double ay, double len, double k, out SKPath cap)
    {
        double l = Math.Sqrt(ax * ax + ay * ay);
        double ux = l > 1e-6 ? ax / l : 0, uy = l > 1e-6 ? ay / l : -1;
        // Local frame: x across the pen, y along the projected axis. Slice i is an ellipse centred on
        // (0, cy[i]) with radii (rx[i], ry[i]). Their union is symmetric and has one half-width per
        // height, so trace that directly as a single polygon instead of drawing every ellipse:
        // halfWidth(y) = max over slices of rx * sqrt(1 - ((y - cy) / ry)^2).
        Span<float> cy = stackalloc float[Slices + 1], rx = stackalloc float[Slices + 1], ry = stackalloc float[Slices + 1];
        float lo = 0, hi = (float)l;
        for (int i = 0; i <= Slices; i++)
        {
            cy[i] = (float)(l * i / Slices); rx[i] = (float)(_radius[i] * len); ry[i] = (float)Math.Max(rx[i] * k, 0.05);
            lo = Math.Min(lo, cy[i] - ry[i]); hi = Math.Max(hi, cy[i] + ry[i]);
        }
        const int Rows = 72;
        var side = new SKPoint[2 * (Rows + 1)];
        for (int j = 0; j <= Rows; j++)
        {
            // Cosine spacing: more rows near both ends, where the outline turns fastest.
            float y = lo + (hi - lo) * (float)((1 - Math.Cos(Math.PI * j / Rows)) / 2), w = 0;
            for (int i = 0; i <= Slices; i++)
            {
                float t = (y - cy[i]) / ry[i];
                if (t > -1 && t < 1) w = Math.Max(w, rx[i] * MathF.Sqrt(1 - t * t));
            }
            // Between slices the thin ellipses of a side-on view leave dips; the straight profile fills them.
            if (l > 0.5 && y >= 0 && y <= l)
            {
                float f = (float)(y / l * Slices); int i0 = Math.Min((int)f, Slices - 1);
                w = Math.Max(w, rx[i0] + (rx[i0 + 1] - rx[i0]) * (f - i0));
            }
            side[j] = new SKPoint(w, y);
            side[side.Length - 1 - j] = new SKPoint(-w, y);
        }
        var path = new SKPath { FillType = SKPathFillType.Winding };
        path.AddPoly(side, true);
        cap = new SKPath();
        float cr = (float)(_radius[Slices] * len), cry = (float)Math.Max(cr * k, 0.01);
        cap.AddOval(new SKRect(-cr, (float)l - cry, cr, (float)l + cry));
        // Rotate the local frame so +y runs along the projected axis.
        var m = new SKMatrix((float)-uy, (float)ux, 0, (float)ux, (float)uy, 0, 0, 0, 1);
        path.Transform(m); cap.Transform(m);
        return path;
    }

    static void Load()
    {
        using var res = typeof(PenShape).Assembly.GetManifestResourceStream("PenOverlay.Assets.pen.svg")!;
        using var reader = new System.IO.StreamReader(res);
        Parse(reader.ReadToEnd());
    }

    static void Parse(string svg)
    {
        var dm = System.Text.RegularExpressions.Regex.Match(svg, "<path[^>]*?\\sd=\"([^\"]+)\"");
        if (!dm.Success) throw new FormatException("no <path d=...> found");
        using var path = SKPath.ParseSvgPathData(dm.Groups[1].Value) ?? throw new FormatException("bad path data");

        // Normalise: tip (bottom centre) at the origin, tail at y = 1, x in units of the length.
        var b = path.Bounds; // control-point bounds, as GDI+ used: keeps the pen exactly as tall and wide as before
        if (b.Height <= 0) throw new FormatException("empty path");
        path.Transform(new SKMatrix(1 / b.Height, 0, -(b.Left + b.Width / 2) / b.Height, 0, -1 / b.Height, b.Bottom / b.Height, 0, 0, 1));
        HalfWidth = b.Width / 2 / b.Height;

        // Flatten the outline by sampling it along its length.
        var pts = new System.Collections.Generic.List<SKPoint>();
        using (var measure = new SKPathMeasure(path, true))
        {
            do
            {
                float total = measure.Length;
                int count = Math.Max(8, (int)(total / 0.0005f));
                for (int s = 0; s < count; s++)
                    if (measure.GetPosition(total * s / count, out SKPoint p)) pts.Add(p);
            } while (measure.NextContour());
        }

        // Radius profile: half the silhouette's width at each height.
        var radius = new float[Slices + 1];
        for (int s = 0; s <= Slices; s++)
        {
            float y = Math.Clamp((float)s / Slices, 0.0005f, 0.9995f), min = 0, max = 0;
            for (int j = 0; j < pts.Count; j++)
            {
                SKPoint p = pts[j], q = pts[(j + 1) % pts.Count];
                if ((p.Y - y) * (q.Y - y) > 0 || p.Y == q.Y) continue;
                float x = p.X + (q.X - p.X) * (y - p.Y) / (q.Y - p.Y);
                min = Math.Min(min, x); max = Math.Max(max, x);
            }
            radius[s] = (max - min) / 2;
        }
        radius[0] = 0;
        _radius = radius;
        Log.Write($"Pen shape: half width {HalfWidth:F4} of length, tail radius {radius[Slices]:F4}, mid {radius[Slices / 2]:F4}, points {pts.Count}");
    }
}
