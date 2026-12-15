using System;
using SkiaSharp;

namespace GhostPen;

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
        // DIGITAL and SHARP are fake 3D: the silhouette is the profile of a solid of revolution. Seen at an
        // angle, each circular cross-section becomes an ellipse, so an upright pen looks like a short,
        // full-bodied pen with its end face showing, not like a squashed picture. FLAT stays 2D (see PenShape).
        var shape = PenShape.For(cfg.PenStyle);
        double towardCamera = dy * Math.Cos(el) + dz * Math.Sin(el); // axis . view direction

        using var fill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        using var stroke = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke };

        if (cfg.ShowShadow)
        {
            // Shadow: the same solid lit from straight above, lying on the surface, then seen from the camera.
            using var shadow = shape.Body(grX, dy * len, len, dz, out var unused);
            unused?.Dispose();
            shadow.Transform(new SKMatrix(1, 0, cx + off, 0, (float)Math.Sin(el), cy + off, 0, 0, 1));
            fill.Color = Shadow;
            g.DrawPath(shadow, fill);
        }

        using (var pen = shape.Body(axX, axY, len, Math.Abs(towardCamera), out SKPath? cap))
        using (cap)
        {
            var place = SKMatrix.CreateTranslation(tipX, tipY);
            pen.Transform(place); cap?.Transform(place);
            stroke.Color = Outline; stroke.StrokeWidth = (float)Math.Max(3, 2.4 * scale); stroke.StrokeJoin = SKStrokeJoin.Round;
            g.DrawPath(pen, stroke);
            fill.Color = eraser ? BodyEraser : Body;
            g.DrawPath(pen, fill);
            if (cap != null && towardCamera > 0.02) // end face of the tail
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
