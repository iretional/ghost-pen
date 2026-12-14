using System;
using System.IO;
using SkiaSharp;

namespace GhostPen;

/// <summary>
/// The app icon: the user's Assets/icon.png (257 x 257), scaled down with mipmaps for the tray, the window and
/// the Windows exe icon (Assets/icon.ico, made from the same PNG with --export-icon).
/// </summary>
static class AppIcon
{
    static readonly Lazy<SKImage> Source = new(() =>
    {
        using var res = typeof(AppIcon).Assembly.GetManifestResourceStream("GhostPen.Assets.icon.png")!;
        return SKImage.FromEncodedData(res).ToRasterImage(true);
    });

    /// <summary>
    /// The icon at <paramref name="size"/> x <paramref name="size"/> pixels. <paramref name="light"/> swaps
    /// dark and light (a light tile with a dark pen), for the tray on a light taskbar or menu bar.
    /// </summary>
    public static SKBitmap Render(int size, bool light = false)
    {
        var bmp = new SKBitmap(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var g = new SKCanvas(bmp);
        g.Clear(SKColors.Transparent);
        using var paint = new SKPaint { IsAntialias = true };
        // Inverts red, green and blue and leaves alpha alone.
        using var invert = SKColorFilter.CreateColorMatrix(new float[] { -1, 0, 0, 0, 1,  0, -1, 0, 0, 1,  0, 0, -1, 0, 1,  0, 0, 0, 1, 0 });
        if (light) paint.ColorFilter = invert;
        g.DrawImage(Source.Value, SKRect.Create(size, size), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
        return bmp;
    }

    public static byte[] Png(int size, bool light = false)
    {
        using var bmp = Render(size, light);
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
}
