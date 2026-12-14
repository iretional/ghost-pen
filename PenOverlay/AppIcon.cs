using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace PenOverlay;

/// <summary>
/// The app icon, drawn from the embedded Assets/icon.svg (the user's design). Only what that file uses is
/// understood: a viewBox, &lt;rect&gt; (with rx/ry), &lt;path d&gt; and &lt;polygon points&gt; with an optional
/// transform (translate, rotate, scale, matrix), filled through
/// CSS classes with a colour or a linear gradient (drawn in its first stop colour, as the file's gradient is
/// a single colour). The Windows exe icon is Assets/icon.ico, made from the same SVG with --export-icon.
/// </summary>
static class AppIcon
{
    record Shape(SKPath Path, SKColor Fill);

    static readonly Lazy<(float W, float H, List<Shape> Shapes)> Doc = new(Load);

    /// <summary>The icon at <paramref name="size"/> x <paramref name="size"/> pixels.</summary>
    public static SKBitmap Render(int size)
    {
        var (w, h, shapes) = Doc.Value;
        var bmp = new SKBitmap(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var g = new SKCanvas(bmp);
        g.Clear(SKColors.Transparent);
        g.Scale(size / w, size / h);
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        foreach (var s in shapes) { paint.Color = s.Fill; g.DrawPath(s.Path, paint); }
        return bmp;
    }

    public static byte[] Png(int size)
    {
        using var bmp = Render(size);
        using var data = bmp.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>
    /// Writes a Windows .ico (--export-icon &lt;file.ico&gt;): classic 32-bit bitmaps up to 128 px, PNG at 256 px,
    /// which is what every Windows icon reader understands.
    /// </summary>
    public static void WriteIco(string file)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
        var images = Array.ConvertAll(sizes, s => s >= 256 ? Png(s) : Dib(s));
        using var w = new BinaryWriter(File.Create(file));
        w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length); // ICONDIR
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)                              // ICONDIRENTRY
        {
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
            w.Write(images[i].Length); w.Write(offset);
            offset += images[i].Length;
        }
        foreach (var img in images) w.Write(img);
    }

    /// <summary>Icon image as BITMAPINFOHEADER + bottom-up BGRA rows (straight alpha) + an empty AND mask.</summary>
    static byte[] Dib(int size)
    {
        using var bmp = Render(size);
        using var straight = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Unpremul));
        bmp.CopyTo(straight, SKColorType.Bgra8888);
        var px = straight.GetPixelSpan();
        int maskRow = (size + 31) / 32 * 4;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(40); w.Write(size); w.Write(size * 2); w.Write((short)1); w.Write((short)32);
        w.Write(0); w.Write(size * size * 4 + maskRow * size); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
        for (int y = size - 1; y >= 0; y--) w.Write(px.Slice(y * size * 4, size * 4));
        w.Write(new byte[maskRow * size]);
        w.Flush();
        return ms.ToArray();
    }

    static (float, float, List<Shape>) Load()
    {
        using var res = typeof(AppIcon).Assembly.GetManifestResourceStream("PenOverlay.Assets.icon.svg")!;
        string svg = new StreamReader(res).ReadToEnd();
        static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
        static string? Attr(string tag, string name) { var m = Regex.Match(tag, "\\s" + name + "=\"([^\"]*)\""); return m.Success ? m.Groups[1].Value : null; }

        var vb = (Attr(Regex.Match(svg, "<svg[^>]*>").Value, "viewBox") ?? "0 0 256 256").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        float w = F(vb[2]), h = F(vb[3]);

        // Gradient id -> its first stop colour; CSS class -> fill colour.
        var gradients = new Dictionary<string, SKColor>();
        foreach (Match m in Regex.Matches(svg, "<linearGradient[^>]*id=\"([^\"]+)\"[\\s\\S]*?stop-color=\"([^\"]+)\""))
            gradients[m.Groups[1].Value] = SKColor.Parse(m.Groups[2].Value);
        var classes = new Dictionary<string, SKColor>();
        foreach (Match m in Regex.Matches(svg, "\\.([\\w-]+)\\s*\\{[^}]*fill:\\s*([^;}\\s]+)"))
        {
            string v = m.Groups[2].Value;
            var url = Regex.Match(v, "url\\(#([^)]+)\\)");
            classes[m.Groups[1].Value] = url.Success ? (gradients.TryGetValue(url.Groups[1].Value, out var c) ? c : SKColors.Black) : SKColor.Parse(v);
        }
        SKColor FillOf(string tag)
        {
            if (Attr(tag, "fill") is string f && f.StartsWith('#')) return SKColor.Parse(f);
            return Attr(tag, "class") is string cls && classes.TryGetValue(cls, out var c) ? c : SKColors.Black;
        }

        var shapes = new List<Shape>();
        foreach (Match m in Regex.Matches(svg, "<(rect|path|polygon)\\b[^>]*>"))
        {
            string tag = m.Value;
            var path = new SKPath();
            switch (m.Groups[1].Value)
            {
                case "rect":
                    var r = SKRect.Create(F(Attr(tag, "x") ?? "0"), F(Attr(tag, "y") ?? "0"), F(Attr(tag, "width")!), F(Attr(tag, "height")!));
                    float rx = F(Attr(tag, "rx") ?? Attr(tag, "ry") ?? "0"), ry = F(Attr(tag, "ry") ?? Attr(tag, "rx") ?? "0");
                    path.AddRoundRect(r, rx, ry);
                    break;
                case "path":
                    path.Dispose();
                    path = SKPath.ParseSvgPathData(Attr(tag, "d")!) ?? new SKPath();
                    break;
                case "polygon":
                    var n = Array.ConvertAll((Attr(tag, "points") ?? "").Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries), F);
                    var pts = new SKPoint[n.Length / 2];
                    for (int i = 0; i < pts.Length; i++) pts[i] = new SKPoint(n[2 * i], n[2 * i + 1]);
                    path.AddPoly(pts, true);
                    break;
            }
            if (Attr(tag, "transform") is string tf) path.Transform(ParseTransform(tf));
            shapes.Add(new Shape(path, FillOf(tag)));
        }
        return (w, h, shapes);
    }

    /// <summary>SVG transform list, applied right to left as in SVG ("translate(..) rotate(..)" rotates first).</summary>
    static SKMatrix ParseTransform(string list)
    {
        var m = SKMatrix.Identity;
        foreach (Match t in Regex.Matches(list, "(\\w+)\\s*\\(([^)]*)\\)"))
        {
            var a = Array.ConvertAll(t.Groups[2].Value.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries),
                v => float.Parse(v, CultureInfo.InvariantCulture));
            SKMatrix step = t.Groups[1].Value switch
            {
                "translate" => SKMatrix.CreateTranslation(a[0], a.Length > 1 ? a[1] : 0),
                "rotate" => a.Length >= 3 ? SKMatrix.CreateRotationDegrees(a[0], a[1], a[2]) : SKMatrix.CreateRotationDegrees(a[0]),
                "scale" => SKMatrix.CreateScale(a[0], a.Length > 1 ? a[1] : a[0]),
                "matrix" => new SKMatrix(a[0], a[2], a[4], a[1], a[3], a[5], 0, 0, 1),
                _ => SKMatrix.Identity,
            };
            m = m.PreConcat(step);
        }
        return m;
    }
}
