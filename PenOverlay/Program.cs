using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using SkiaSharp;

namespace PenOverlay;

static class Program
{
    public static string[] Args = Array.Empty<string>();
    public static bool Has(string flag) => Array.IndexOf(Args, flag) >= 0;
    public static string? After(string flag) { int i = Array.IndexOf(Args, flag); return i >= 0 && i + 1 < Args.Length ? Args[i + 1] : null; }

    [STAThread]
    static void Main(string[] args)
    {
        Args = args;
        Stats.On = Has("--bench") || Has("--stats");
        Log.Reset();
        Settings.Load();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("Unhandled: " + e.ExceptionObject);

        // --snapshot <file.png>: render sample poses of the pen and exit (no window).
        if (After("--snapshot") is string poses) { new Overlay(false).Snapshot(poses); return; }

        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
        Settings.Save();
    }
}

sealed class App : Application
{
    IClassicDesktopStyleApplicationLifetime? _life;
    SettingsWindow? _window;

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;
    }

    public void Quit() => Dispatcher.UIThread.Post(() => _life?.Shutdown());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime life) { base.OnFrameworkInitializationCompleted(); return; }
        _life = life;
        Dispatcher.UIThread.UnhandledException += (_, e) => { Log.Write("Unhandled: " + e.Exception); e.Handled = true; };

        // --uisnapshot <file.png>: show the settings window for a moment, save it as a PNG and exit.
        if (Program.After("--uisnapshot") is string ui)
        {
            if (Environment.GetEnvironmentVariable("GHOSTPEN_WITHOVERLAY") == "1") new Overlay(false).Start();
            SettingsWindow.Snapshot(ui, Quit);
            base.OnFrameworkInitializationCompleted();
            return;
        }

        bool bench = Program.Has("--bench");
        _window = new SettingsWindow();

        var tray = new TrayIcon { Icon = MakeIcon(), ToolTipText = "Ghost Pen", IsVisible = true };
        var menu = new NativeMenu();
        var open = new NativeMenuItem("Settings…"); open.Click += (_, _) => ShowSettings();
        var quit = new NativeMenuItem("Quit"); quit.Click += (_, _) => Quit();
        menu.Items.Add(open); menu.Items.Add(quit);
        tray.Menu = menu;
        tray.Clicked += (_, _) => ShowSettings();
        TrayIcon.SetIcons(this, new TrayIcons { tray });

        var overlay = new Overlay(bench) { BenchDone = Quit };
        overlay.Start();
        if (!bench) ShowSettings();
        base.OnFrameworkInitializationCompleted();
    }

    void ShowSettings()
    {
        if (_window == null) return;
        _window.Show();
        _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    /// <summary>Tray / window icon: a small pen drawn with the app's own renderer.</summary>
    static WindowIcon MakeIcon()
    {
        using var bmp = new SKBitmap(64, 64, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var g = new SKCanvas(bmp))
        {
            g.Clear(SKColors.Transparent);
            var cfg = new Settings { ShowShadow = false, CameraElevation = 60 };
            PenPainter.Paint(g, 22, 54, 30, -10, 0, 0, false, cfg, 0.2, 52, 1);
        }
        using var data = bmp.Encode(SKEncodedImageFormat.Png, 100);
        return new WindowIcon(new Bitmap(data.AsStream()));
    }
}
