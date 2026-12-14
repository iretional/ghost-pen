using System;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia;

namespace GhostPen;

/// <summary>
/// Start-up: reads the command-line flags (see CONTRIBUTING.md), loads settings, starts pen input and the
/// overlay, and runs the Avalonia app with the tray icon and the settings window.
/// </summary>
static class Program
{
    public static string[] Args = Array.Empty<string>();
    public static bool Has(string flag) => Array.IndexOf(Args, flag) >= 0;
    public static string? After(string flag) { int i = Array.IndexOf(Args, flag); return i >= 0 && i + 1 < Args.Length ? Args[i + 1] : null; }

    [STAThread]
    static void Main(string[] args)
    {
        Args = args;
        Log.Reset();
        Settings.Load();
        Stats.On = Has("--bench") || Has("--stats") || Settings.Current.LogPerformance;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("Unhandled: " + e.ExceptionObject);

        // --export-icon <file.ico>: write the exe icon from Assets/icon.png (used to make Assets/icon.ico).
        if (After("--export-icon") is string ico) { AppIcon.WriteIco(ico); return; }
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
        _window = new SettingsWindow { Icon = MakeIcon() };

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
        if (!bench)
        {
            // Keep the sign-in entry pointing at this exe, in case it was moved since the option was set.
            if (Settings.Current.Startup != "none") StartupEntry.Apply(Settings.Current.Startup);
            UpdateChecker.Start();
            if (!Program.Has("--tray")) ShowSettings(); // --tray: started at sign-in with RUN IN TRAY
        }
        base.OnFrameworkInitializationCompleted();
    }

    void ShowSettings()
    {
        if (_window == null) return;
        _window.Show();
        _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    /// <summary>Tray / window icon from the user's Assets/icon.png.</summary>
    public static WindowIcon MakeIcon()
    {
        using var ms = new System.IO.MemoryStream(AppIcon.Png(256));
        return new WindowIcon(new Bitmap(ms));
    }
}
