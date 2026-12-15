using System.Globalization;
using System;
using Avalonia.Controls.Primitives;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia;

namespace GhostPen;

/// <summary>Developer tool: saves a picture of the settings window (--uisnapshot).</summary>
sealed partial class SettingsWindow
{
    /// <summary>
    /// Shows the window in the top-right corner for about 1.5 s (so live timers run), saves it as a PNG, then
    /// calls <paramref name="done"/>. Diagnostics: GHOSTPEN_FAKEPEN=1 (a pen hovering with changing tilt),
    /// GHOSTPEN_RESET=1 (the same rebuild RESET does), GHOSTPEN_PAGE=shortcuts|recording|advanced|about|menu|penstyle|fill|stroke (what to show),
    /// GHOSTPEN_FAKE_VERSION=0.0.1 (check GitHub as if this were an old version, to show the update button).
    /// </summary>
    public static void Snapshot(string file, Action done)
    {
        var w = new SettingsWindow { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
        DispatcherTimer? fake = null;
        if (Environment.GetEnvironmentVariable("GHOSTPEN_FAKEPEN") == "1")
        {
            var ps = PenState.Shared; var t0 = Environment.TickCount64;
            fake = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(5) };
            fake.Tick += (_, _) =>
            {
                double t = (Environment.TickCount64 - t0) / 1000.0;
                ps.InRange = true; ps.HasTilt = true; ps.TiltX = 30 * Math.Sin(t); ps.TiltY = -15; ps.LastReportTick = Environment.TickCount64;
            };
            fake.Start();
        }
        w.Opened += (_, _) =>
        {
            if (w.Screens.ScreenFromWindow(w) is { } sc)
                w.Position = new PixelPoint(sc.WorkingArea.Right - (int)(w.Width * sc.Scaling) - 10, sc.WorkingArea.Y + 10);
            if (Environment.GetEnvironmentVariable("GHOSTPEN_RESET") == "1") w.Build();
            string page = Environment.GetEnvironmentVariable("GHOSTPEN_PAGE") ?? "";
            bool slow = Environment.GetEnvironmentVariable("GHOSTPEN_FAKE_VERSION") != null;
            if (slow) _ = UpdateChecker.CheckAsync();
            DispatcherTimer.RunOnce(() =>
            {
                if (page is "shortcuts" or "recording") { w.ShowPage(Page.Shortcuts); if (page == "recording") { w._recording = true; w.PaintKeyBox(); } }
                else if (page == "advanced") w.ShowPage(Page.Advanced);
                else if (page == "about") w.ShowPage(Page.About);
                else if (page == "menu") w.OpenMenu();
                else if (page == "penstyle") w.OpenPenStyle();
                else if (page is "fill" or "stroke") w.OpenPenColor(page == "stroke");
            }, TimeSpan.FromMilliseconds(300));
            DispatcherTimer.RunOnce(() =>
            {
                try
                {
                    var root = (Control)w.Content!; // page and menu layer
                    double k = w.RenderScaling;
                    var size = new PixelSize((int)Math.Ceiling(root.Bounds.Width * k), (int)Math.Ceiling(root.Bounds.Height * k));
                    using var bmp = new RenderTargetBitmap(size, new Vector(96 * k, 96 * k));
                    bmp.Render(root);
#pragma warning disable CS0618 // the options overload adds nothing for a PNG
                    bmp.Save(file);
#pragma warning restore CS0618
                    Log.Write($"uisnapshot: {size.Width}x{size.Height} at scale {k:F2}");
                }
                catch (Exception e) { Log.Write("uisnapshot failed: " + e); }
                fake?.Stop();
                w.Hide();
                done();
            }, TimeSpan.FromMilliseconds(slow ? 4000 : 1500));
        };
        w.Show();
    }
}
