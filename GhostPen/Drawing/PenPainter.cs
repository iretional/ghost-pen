using System;
using SkiaSharp;

namespace GhostPen;

/// <summary>
/// Draws the virtual pen with SkiaSharp. Platform-neutral: used by the Windows overlay and by the
/// settings window's preview (and later by a macOS overlay).
/// </summary>
static class PenPainter
{
    static readonly SKColor BodyEraser = new(200, 110, 120), CapEraser = new(225, 150, 158),
        Shadow = new(0, 0, 0, 70), Accent = new(60, 160, 255, 240);

    /// <summary>The slightly tilted pose of the preview while there is no pen, and the lean of MANUAL TILTING.</summary>
    public const double DefaultTiltX = 20, DefaultTiltY = -10;

    /// <summary>
    /// The pen's axis from tip to tail as a unit vector in tablet space (x right, y toward the user, z up).
    /// From the tilt, or with MANUAL TILTING from the fixed angle: the pen turns about its tip in the upright plane
    /// that holds the default pose, so 0° and 180° lie flat and 90° and 270° stand up. FLIP L/R and F/B mirror it too.
    /// </summary>
    public static (double X, double Y, double Z) Axis(double tiltX, double tiltY, Settings cfg)
    {
        if (cfg.ManualTilt)
        {
            double ux = Math.Tan(DefaultTiltX * Math.PI / 180) * (cfg.FlipTiltX ? -1 : 1);
            double uy = Math.Tan(DefaultTiltY * Math.PI / 180) * (cfg.FlipTiltY ? -1 : 1);
            double ul = Math.Sqrt(ux * ux + uy * uy);
            double a = cfg.ManualTiltAngle * Math.PI / 180;
            return (Math.Cos(a) * ux / ul, Math.Cos(a) * uy / ul, Math.Sin(a));
        }
        double ax = Math.Tan(Math.Clamp(tiltX, -80, 80) * Math.PI / 180);
        double ay = Math.Tan(Math.Clamp(tiltY, -80, 80) * Math.PI / 180);
        double n = Math.Sqrt(ax * ax + ay * ay + 1);
        return (ax / n, ay / n, 1 / n);
    }

    /// <summary>"#RRGGBB" with an opacity of 0..1; <paramref name="fallback"/> when the text is not a colour.</summary>
    public static SKColor Color(string? hex, double opacity, string fallback)
    {
        if (!SKColor.TryParse(hex, out var c)) c = SKColor.Parse(fallback);
        return c.WithAlpha((byte)Math.Round(255 * Math.Clamp(opacity, 0, 1)));
    }

    /// <summary>The tail's end face: the body colour a little lighter (a little darker for a very light body).</summary>
    static SKColor CapOf(SKColor body)
    {
        double lum = (0.2126 * body.Red + 0.7152 * body.Green + 0.0722 * body.Blue) / 255;
        byte Mix(byte v) => (byte)Math.Round(lum > 0.75 ? v * 0.88 : v + (255 - v) * 0.2);
        return new SKColor(Mix(body.Red), Mix(body.Green), Mix(body.Blue), body.Alpha);
    }

    /// <summary>
    /// Draws the pen with its tip at (cx, cy): shadow, body, end face and pressure ring.
    /// <paramref name="len"/> is the pen length and <paramref name="scale"/> the size factor, both in pixels;
    /// <paramref name="dpi"/> is the pixel scale of the target (1 = 96 dpi).
    /// </summary>
    public static void Paint(SKCanvas g, float cx, float cy, double tiltX, double tiltY, double pressure, double lift, bool eraser,
        Settings cfg, double scale, double len, double dpi)
    {
        var (dx, dy, dz) = Axis(tiltX, tiltY, cfg);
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
            using var shadow = shape.Body(grX, dy * len, len, Math.Abs(dz), out var unused);
            unused?.Dispose();
            shadow.Transform(new SKMatrix(1, 0, cx + off, 0, (float)Math.Sin(el), cy + off, 0, 0, 1));
            fill.Color = Shadow;
            g.DrawPath(shadow, fill);
        }

        var body = Color(cfg.PenFill, cfg.PenFillOpacity, Settings.DefaultPenFill);
        var outline = Color(cfg.PenStroke, cfg.PenStrokeOpacity, Settings.DefaultPenStroke);
        using (var pen = shape.Body(axX, axY, len, Math.Abs(towardCamera), out SKPath? cap))
        using (cap)
        {
            var place = SKMatrix.CreateTranslation(tipX, tipY);
            pen.Transform(place); cap?.Transform(place);
            // The body covers the inner half of the outline. A see-through body would show that half, so it is
            // drawn in a layer where the body replaces what is under it; the layer then blends over the shadow.
            bool seeThrough = body.Alpha < 255;
            if (seeThrough) { g.SaveLayer(); fill.BlendMode = SKBlendMode.Src; }
            stroke.Color = outline; stroke.StrokeWidth = (float)Math.Max(3, 2.4 * scale); stroke.StrokeJoin = SKStrokeJoin.Round;
            g.DrawPath(pen, stroke);
            fill.Color = eraser ? BodyEraser.WithAlpha(body.Alpha) : body;
            g.DrawPath(pen, fill);
            if (cap != null && towardCamera > 0.02) // end face of the tail
            {
                fill.Color = eraser ? CapEraser.WithAlpha(body.Alpha) : CapOf(body);
                g.DrawPath(cap, fill);
                stroke.StrokeWidth = (float)Math.Max(1, 0.6 * scale); stroke.StrokeJoin = SKStrokeJoin.Miter;
                g.DrawPath(cap, stroke);
            }
            if (seeThrough) { g.Restore(); fill.BlendMode = SKBlendMode.SrcOver; }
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
