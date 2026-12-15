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
/// overlay, and runs the Avalonia app with the tray icon, the show / hide shortcut and the settings window.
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
        // One Ghost Pen at a time (SingleInstance). Developer runs (--snapshot, --uisnapshot, --bench,
        // --export-icon) are exempt, so they work next to an installed copy. Checked before Log.Reset(), so a
        // second start doesn't wipe the running copy's log.
        bool tool = Has("--snapshot") || Has("--uisnapshot") || Has("--bench") || Has("--export-icon");
        if (!tool && !SingleInstance.Claim()) return;
        Log.Reset();
        Settings.Load();
        Stats.On = Has("--bench") || Has("--stats") || Settings.Current.LogPerformance;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("Unhandled: " + e.ExceptionObject);

        // --export-icon <file.ico>: write the exe icon from Assets/icon.png (used to make Assets/icon.ico).
        if (After("--export-icon") is string ico) { AppIcon.WriteIco(ico); return; }
        // --snapshot <file.png>: render sample poses of the pen and exit (no window).
        if (After("--snapshot") is string poses) { new Overlay(false).Snapshot(poses); return; }
        Log.Write($"Ghost Pen {UpdateChecker.CurrentText} on {System.Runtime.InteropServices.RuntimeInformation.OSDescription} ({System.Runtime.InteropServices.RuntimeInformation.OSArchitecture})");
        if (Os.IsAlpha) Log.Write("macOS build: ALPHA, never tested on a real Mac. Please report what happens.");

        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
        Settings.Save();
    }
}

sealed class App : Application
{
    IClassicDesktopStyleApplicationLifetime? _life;
    SettingsWindow? _window;
    TrayIcon? _tray;
    string _trayLook = "";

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
            if (Environment.GetEnvironmentVariable("GHOSTPEN_WITHOVERLAY") == "1") StartOverlay(false);
            SettingsWindow.Snapshot(ui, Quit);
            base.OnFrameworkInitializationCompleted();
            return;
        }

        bool bench = Program.Has("--bench");
        _window = new SettingsWindow { Icon = MakeIcon() };

        var tray = _tray = new TrayIcon { ToolTipText = "Ghost Pen", IsVisible = true };
        ApplyTrayIcon();
        // Follow the TRAY ICON setting, and the system's light/dark mode while it is on AUTO.
        Settings.Changed += () => Dispatcher.UIThread.Post(ApplyTrayIcon);
        if (PlatformSettings is { } ps) ps.ColorValuesChanged += (_, _) => Dispatcher.UIThread.Post(ApplyTrayIcon);
        var menu = new NativeMenu();
        var open = new NativeMenuItem("Settings…"); open.Click += (_, _) => ShowSettings();
        var quit = new NativeMenuItem("Quit"); quit.Click += (_, _) => Quit();
        menu.Items.Add(open); menu.Items.Add(quit);
        tray.Menu = menu;
        tray.Clicked += (_, _) => ShowSettings();
        TrayIcon.SetIcons(this, new TrayIcons { tray });

        StartOverlay(bench);
        if (!bench)
        {
            // The show / hide shortcut (Shortcuts page). If another app has the keys, the page says so.
            GlobalHotkey.Pressed += () => Dispatcher.UIThread.Post(Settings.TogglePen);
            GlobalHotkey.Set(KeyCombo.Parse(Settings.Current.ToggleShortcut));
            // Windows: starting the exe again shows this copy's settings window instead of a second pen.
            SingleInstance.OnShowRequested(() => Dispatcher.UIThread.Post(() => { Log.Write("Started again: showing the settings window"); ShowSettings(); }));
            // macOS: clicking the Dock icon opens the settings again.
            if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activatable)
                activatable.Activated += (_, e) => { if (e.Kind == ActivationKind.Reopen) ShowSettings(); };
            // Keep the sign-in entry pointing at this exe, in case it was moved since the option was set.
            if (Settings.Current.Startup != "none") StartupEntry.Apply(Settings.Current.Startup);
            UpdateChecker.Start();
            if (!Program.Has("--tray")) ShowSettings(); // --tray: started at sign-in with RUN IN TRAY
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Windows: the layered-window overlay on its own thread. macOS: an Avalonia window (see WindowOverlay).</summary>
    void StartOverlay(bool bench)
    {
        if (Os.IsMac || Environment.GetEnvironmentVariable("GHOSTPEN_WINDOW_OVERLAY") == "1")
            new WindowOverlay(bench) { BenchDone = Quit }.Start();
        else
            new Overlay(bench) { BenchDone = Quit }.Start();
    }

    /// <summary>Advanced → TRAY ICON: the dark tile, the light tile, or whichever matches the system's mode.</summary>
    void ApplyTrayIcon()
    {
        if (_tray == null) return;
        string mode = Settings.Current.TrayIcon;
        bool light = mode == "light" || (mode != "dark" && SystemIsLight());
        string look = light ? "light" : "dark";
        if (look == _trayLook) return;
        _trayLook = look;
        _tray.Icon = MakeIcon(light);
    }

    /// <summary>Whether the taskbar (Windows) or the system (elsewhere) is in light mode.</summary>
    bool SystemIsLight()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                if (key?.GetValue("SystemUsesLightTheme") is int v) return v != 0;
            }
            return PlatformSettings?.GetColorValues().ThemeVariant == Avalonia.Platform.PlatformThemeVariant.Light;
        }
        catch { return false; }
    }

    void ShowSettings()
    {
        if (_window == null) return;
        _window.Show();
        _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    /// <summary>Tray / window icon from the user's Assets/icon.png.</summary>
    public static WindowIcon MakeIcon(bool light = false)
    {
        using var ms = new System.IO.MemoryStream(AppIcon.Png(256, light));
        return new WindowIcon(new Bitmap(ms));
    }
}
