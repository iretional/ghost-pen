using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace GhostPen;

/// <summary>
/// One pen style (Settings.PenStyle): its silhouette, from a built-in SVG in Assets (tip at the bottom centre,
/// pen pointing straight up, all three drawn on the same 91.42 × 700.44 artboard, so they share one length).
/// DIGITAL and SHARP are drawn in 3D: the outline is read as the profile of a solid of revolution.
/// FLAT is drawn in 2D: its &lt;rect&gt; is the body and the rest (a triangle) is the tip.
/// </summary>
sealed class PenShape
{
    public static readonly PenShape Digital = new("digital", "DIGITAL", "pen.svg", flat: false);
    public static readonly PenShape Sharp = new("sharp", "SHARP", "pen-sharp.svg", flat: false);
    public static readonly PenShape Flat = new("flat", "FLAT", "pen-flat.svg", flat: true);
    public static readonly PenShape[] All = { Digital, Sharp, Flat };

    /// <summary>The shape for a Settings.PenStyle value; anything unknown is DIGITAL.</summary>
    public static PenShape For(string? style) => All.FirstOrDefault(s => s.Id == style) ?? Digital;

    /// <summary>Half the widest pen's width as a fraction of its length.</summary>
    public static readonly double HalfWidth = All.Max(s => s.Half);

    /// <summary>
    /// Room the overlays leave around the line from the tip to the tail (and its shadow), in pixels: the pen's half
    /// width, and for FLAT the triangle tip, which keeps its length even when the pen points at the viewer.
    /// </summary>
    public static double Margin(PenShape shape, double scale, double len) =>
        Math.Max(24 * scale, len * Math.Max(HalfWidth, shape._tip) + 3 * scale) + 10;

    public string Id { get; }      // value saved in settings.json
    public string Name { get; }    // shown in the settings window
    public bool IsFlat { get; }    // drawn in 2D
    /// <summary>The silhouette in SVG units, as drawn in the file (for icons), and the file's view box.</summary>
    public SKPath Outline { get; }
    public SKRect ViewBox { get; }

    readonly double Half;          // half the width, as a fraction of the length
    readonly double _tip;          // FLAT: length of the triangle tip, as a fraction of the length
    const int Slices = 64;
    readonly float[] _radius;      // 3D: radius at each slice from tip to tail, in units of the length

    PenShape(string id, string name, string file, bool flat)
    {
        Id = id; Name = name; IsFlat = flat;
        var res = typeof(PenShape).Assembly.GetManifestResourceNames().First(n => n.EndsWith("." + file, StringComparison.Ordinal));
        using var stream = typeof(PenShape).Assembly.GetManifestResourceStream(res)!;
        string svg = new System.IO.StreamReader(stream).ReadToEnd();
        Outline = Parse(svg, out SKRect body);
        ViewBox = ReadViewBox(svg, Outline);
        float h = ViewBox.Height;
        Half = ViewBox.Width / 2 / h;
        if (flat)
        {
            if (body.IsEmpty) throw new FormatException(file + ": a flat pen needs a <rect> body");
            Half = body.Width / 2 / h;
            _tip = (ViewBox.Bottom - body.Bottom) / h;
        }
        _radius = Profile(Outline, ViewBox);
        Log.Write(flat
            ? $"Pen shape {name}: flat, half width {Half:F4} of length, tip {_tip:F4}"
            : $"Pen shape {name}: half width {Half:F4} of length, tail radius {_radius[Slices]:F4}, mid {_radius[Slices / 2]:F4}");
    }

    /// <summary>
    /// Outline of the pen, tip at the origin. (ax, ay) is the projected axis (tip to tail, pixels), <paramref name="len"/>
    /// the true length, and <paramref name="k"/> = |axis . view direction|: 0 seen from the side, 1 seen end-on.
    /// <paramref name="cap"/> is the tail's end face (3D only; null for FLAT).
    /// </summary>
    public SKPath Body(double ax, double ay, double len, double k, out SKPath? cap)
    {
        if (IsFlat) { cap = null; return FlatBody(ax, ay, len); }
        var path = Solid(ax, ay, len, k, out var c);
        cap = c;
        return path;
    }

    /// <summary>Rotates the local frame (x across the pen, y from tip to tail) so +y runs along (ax, ay).</summary>
    static SKMatrix Along(double ax, double ay)
    {
        double l = Math.Sqrt(ax * ax + ay * ay);
        double ux = l > 1e-6 ? ax / l : 0, uy = l > 1e-6 ? ay / l : -1;
        return new SKMatrix((float)-uy, (float)ux, 0, (float)ux, (float)uy, 0, 0, 0, 1);
    }

    /// <summary>
    /// FLAT: no 3D. The triangle tip keeps its size and turns around the tip point to follow the pen's direction;
    /// tilt only changes the length of the rectangle (its share of the projected length).
    /// </summary>
    SKPath FlatBody(double ax, double ay, double len)
    {
        double l = Math.Sqrt(ax * ax + ay * ay);
        float w = (float)(Half * len), tip = (float)(_tip * len);
        float end = tip + (float)((1 - _tip) * Math.Min(l, len)); // rectangle: full length seen from the side, none end-on
        var path = new SKPath { FillType = SKPathFillType.Winding };
        path.AddPoly(new[] { new SKPoint(0, 0), new SKPoint(w, tip), new SKPoint(w, end), new SKPoint(-w, end), new SKPoint(-w, tip) }, true);
        path.Transform(Along(ax, ay));
        return path;
    }

    /// <summary>3D: the union of the projected circular cross-sections, as one polygon.</summary>
    SKPath Solid(double ax, double ay, double len, double k, out SKPath cap)
    {
        double l = Math.Sqrt(ax * ax + ay * ay);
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
        var m = Along(ax, ay);
        path.Transform(m); cap.Transform(m);
        return path;
    }

    // ---- reading the SVG ---------------------------------------------------------------------

    static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
    static string? Attr(string element, string name)
    {
        var m = Regex.Match(element, "\\s" + name + "=\"([^\"]*)\"");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>Every &lt;path&gt;, &lt;polygon&gt; and &lt;rect&gt; in the file, as one path. <paramref name="body"/>: the &lt;rect&gt;, if any.</summary>
    static SKPath Parse(string svg, out SKRect body)
    {
        var path = new SKPath { FillType = SKPathFillType.Winding };
        body = SKRect.Empty;
        foreach (Match e in Regex.Matches(svg, "<(path|polygon|rect)\\b[^>]*>"))
        {
            string el = e.Value;
            switch (e.Groups[1].Value)
            {
                case "path":
                    using (var p = SKPath.ParseSvgPathData(Attr(el, "d") ?? "") ?? throw new FormatException("bad path data"))
                        path.AddPath(p);
                    break;
                case "polygon":
                    var n = Regex.Matches(Attr(el, "points") ?? "", "-?[0-9]*\\.?[0-9]+(?:e-?[0-9]+)?").Select(m => F(m.Value)).ToArray();
                    path.AddPoly(Enumerable.Range(0, n.Length / 2).Select(i => new SKPoint(n[2 * i], n[2 * i + 1])).ToArray(), true);
                    break;
                case "rect":
                    float x = F(Attr(el, "x") ?? "0"), y = F(Attr(el, "y") ?? "0");
                    body = SKRect.Create(x, y, F(Attr(el, "width") ?? "0"), F(Attr(el, "height") ?? "0"));
                    path.AddRect(body);
                    break;
            }
        }
        if (path.IsEmpty) throw new FormatException("no <path>, <polygon> or <rect> found");
        return path;
    }

    static SKRect ReadViewBox(string svg, SKPath outline)
    {
        var m = Regex.Match(svg, "viewBox=\"([^\"]+)\"");
        if (m.Success)
        {
            var v = m.Groups[1].Value.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(F).ToArray();
            if (v.Length == 4 && v[3] > 0) return SKRect.Create(v[0], v[1], v[2], v[3]);
        }
        return outline.TightBounds;
    }

    /// <summary>Radius profile: half the silhouette's width at each height, slice 0 at the tip.</summary>
    static float[] Profile(SKPath outline, SKRect box)
    {
        // Flatten each closed shape by sampling it along its length.
        var shapes = new List<List<SKPoint>>();
        using (var measure = new SKPathMeasure(outline, true))
        {
            do
            {
                float total = measure.Length;
                if (total <= 0) continue;
                var pts = new List<SKPoint>();
                int count = Math.Max(8, (int)(total / box.Height / 0.0005f));
                for (int s = 0; s < count; s++)
                    if (measure.GetPosition(total * s / count, out SKPoint p)) pts.Add(p);
                shapes.Add(pts);
            } while (measure.NextContour());
        }
        var radius = new float[Slices + 1];
        float cx = box.MidX;
        for (int s = 0; s <= Slices; s++)
        {
            float y = box.Bottom - box.Height * Math.Clamp((float)s / Slices, 0.0005f, 0.9995f), w = 0;
            foreach (var pts in shapes)
                for (int j = 0; j < pts.Count; j++)
                {
                    SKPoint p = pts[j], q = pts[(j + 1) % pts.Count];
                    if ((p.Y - y) * (q.Y - y) > 0 || p.Y == q.Y) continue;
                    float x = p.X + (q.X - p.X) * (y - p.Y) / (q.Y - p.Y);
                    w = Math.Max(w, Math.Abs(x - cx));
                }
            radius[s] = w / box.Height;
        }
        radius[0] = 0;
        return radius;
    }
}
