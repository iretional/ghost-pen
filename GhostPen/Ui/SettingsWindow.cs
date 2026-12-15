using System.Globalization;
using System;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia;

namespace GhostPen;

/// <summary>
/// Settings window in the "Mono" style, dark or light (Advanced → COLOR THEME); every change is applied to the overlay immediately.
/// This file: the window itself, switching pages, the header, the ☰ menu and the update button.
/// The pages are in SettingsWindow.Main.cs (with .PenStyle.cs, the select under the preview, and .PenColors.cs, the colour circles in it), .Shortcuts.cs, .Advanced.cs and .About.cs; shared building blocks (sections,
/// sliders, chips) are in SettingsWindow.Parts.cs.
/// </summary>
sealed partial class SettingsWindow : Window
{
    const double LeftW = 360, Gap = 40, RightW = 438, PadX = 30, PadY = 24, CanvasH = 340, TipY = 250, MenuW = 222;
    readonly Border _root;
    string _theme; // COLOR THEME the page was built with
    readonly Panel _overlay; // holds the hamburger menu above the page; a click outside the menu closes it

    enum Page { Main, Shortcuts, Advanced, About }
    Page _page = Page.Main;
    double _mainHeight;
    Border? _menuButton;
    Control? _updateButton, _aboutUpdate;
    TextBlock? _updateLabel, _aboutUpdateLabel, _aboutStatus, _checkStatus, _aboutTablet;
    readonly StackPanel _panel = new() { Margin = new Thickness(PadX, PadY, PadX, PadY) };

    // live status
    TextBlock? _live, _tiltX, _tiltY, _pressure, _contact, _hover, _eraser, _previewTilt;
    Ellipse? _liveDot;
    Border? _meterFill;
    Control? _meter;

    // preview
    Image? _preview;
    WriteableBitmap? _previewBmp;
    string _previewKey = "";
    long _nextDeviceCheck;
    string? _deviceName;

    public SettingsWindow()
    {
        Title = "Ghost Pen";
        Width = PadX + LeftW + Gap + RightW + PadX + 2;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowDecorations = WindowDecorations.None;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _theme = Settings.Current.ColorTheme;
        Ui.SetTheme(_theme == "light");
        var scroll = new ScrollViewer { Content = _panel, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        _root = new Border { Background = Ui.Bg, BorderBrush = Ui.Faint, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Child = scroll, ClipToBounds = true };
        _overlay = new Panel { IsVisible = false, Background = Brushes.Transparent, Cursor = Ui.Arrow };
        _overlay.PointerPressed += (_, e) => { if (e.Source == _overlay) { CloseMenu(); e.Handled = true; } };
        var layers = new Panel();
        layers.Children.Add(_root); layers.Children.Add(_overlay);
        Content = layers;
        Opened += (_, _) => { if (Screens.ScreenFromWindow(this) is { } sc) scroll.MaxHeight = sc.WorkingArea.Height / sc.Scaling - 40; };

        // Drag the window from any empty spot. Every interactive control sets its own Cursor, so a press
        // whose source has a Cursor somewhere up the tree is left alone.
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            for (var n = e.Source as Visual; n != null && n != this; n = n.GetVisualParent())
                if (n is InputElement ie && ie.Cursor != null) return;
            Focus(); // takes focus off a number being typed, which applies it
            BeginMoveDrag(e);
        }, RoutingStrategies.Tunnel);

        Build();

        // Status and preview follow the pen at about 30 fps while the window is on screen.
        var liveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        liveTimer.Tick += (_, _) => { if (IsVisible && WindowState != WindowState.Minimized) UpdateLive(); };
        liveTimer.Start();

        // Save shortly after the last change, so nothing is lost if the process is killed.
        var saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); Settings.Save(); };
        Settings.Changed += () => Dispatcher.UIThread.Post(() => { saveTimer.Stop(); saveTimer.Start(); });
        // Advanced → COLOR THEME: new colours, then the page is built again with them.
        Settings.Changed += () => Dispatcher.UIThread.Post(() => { if (Settings.Current.ColorTheme != _theme) ApplyTheme(); });

        // Esc closes the menu, then leaves a sub-page, then hides the window (the app keeps running in the tray).
        // While the Shortcuts page is recording, every key press belongs to it (before Esc and Alt+F4 act).
        AddHandler(KeyDownEvent, (_, e) => { if (RecordKey(e)) e.Handled = true; }, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => { if (_recording) StopRecording(Settings.Current.ToggleShortcut); };

        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || e.Handled) return;
            e.Handled = true;
            if (_overlay.IsVisible) CloseMenu();
            else if (_page != Page.Main) ShowPage(Page.Main);
            else { Settings.Save(); Hide(); }
        };

        UpdateChecker.Changed += () => Dispatcher.UIThread.Post(RefreshUpdate);

        Closing += (_, e) =>
        {
            Settings.Save();
            if (e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown) return;
            // X (or Alt+F4) sends the window to the tray like Esc: gone from the taskbar, the pen keeps
            // running. Quit is in the tray menu.
            e.Cancel = true; Hide();
        };
    }

    void ApplyTheme()
    {
        _theme = Settings.Current.ColorTheme;
        Ui.SetTheme(_theme == "light");
        Log.Write("Color theme: " + _theme);
        _root.Background = Ui.Bg; _root.BorderBrush = Ui.Faint;
        Build();
    }

    void ShowPage(Page page)
    {
        if (_page == Page.Main) _mainHeight = _panel.Bounds.Height; // sub-pages keep the window this tall
        _page = page;
        Build();
    }

    void Build()
    {
        CloseMenu();
        if (_recording) StopRecording(Settings.Current.ToggleShortcut); // leaving the page cancels recording
        _keyBox = null; _keyText = _keyStatus = null;
        _panel.Children.Clear();
        _previewKey = "";
        _live = _tiltX = _tiltY = _pressure = _contact = _hover = _eraser = _previewTilt = null;
        _liveDot = null; _meterFill = null; _meter = null; _preview = null;
        _menuButton = null; _penSelect = null; _updateButton = _aboutUpdate = null;
        _penColors = null; _fillCircle = _strokeCircle = null; _colorOpen = null;
        _updateLabel = _aboutUpdateLabel = _aboutStatus = _checkStatus = _aboutTablet = null;
        _panel.MinHeight = _page == Page.Main ? 0 : _mainHeight;

        if (_page == Page.Shortcuts) BuildShortcuts();
        else if (_page == Page.Advanced) BuildAdvanced();
        else if (_page == Page.About) BuildAbout();
        else BuildMain();
        RefreshUpdate();
        UpdateLive();
    }

    (StackPanel Left, StackPanel Right) Body()
    {
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions($"{LeftW},{Gap},{RightW}") };
        var left = new StackPanel(); var right = new StackPanel();
        Grid.SetColumn(right, 2);
        body.Children.Add(left); body.Children.Add(right);
        _panel.Children.Add(body);
        return (left, right);
    }

    // ---- header -----------------------------------------------------------------------------

    /// <summary>Main page: title, [UPDATE x.y.z], menu, minimize, close. Sub-pages: back + page name instead.</summary>
    Control Header(string? subPage = null)
    {
        var d = new DockPanel { LastChildFill = true, Background = Brushes.Transparent, Height = 34 };

        var close = WindowButton(("M5,5 L13,13 M13,5 L5,13", null), () => Close());
        var min = WindowButton(("M4.5,9 H13.5", null), () => WindowState = WindowState.Minimized);
        DockPanel.SetDock(close, Dock.Right); DockPanel.SetDock(min, Dock.Right);
        min.Margin = new Thickness(24, 0, 10, 0);
        d.Children.Add(close); d.Children.Add(min);
        if (subPage == null)
        {
            _menuButton = MenuButton();
            _updateButton = UpdateButton(out _updateLabel);
            _updateButton.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(_menuButton, Dock.Right); DockPanel.SetDock(_updateButton, Dock.Right);
            d.Children.Add(_menuButton); d.Children.Add(_updateButton);
            d.Children.Add(Ui.Text("GHOST PEN", 16, Ui.Ink, FontWeight.Medium));
        }
        else
        {
            var back = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Background = Brushes.Transparent };
            back.Children.Add(Ui.Icon(Ui.Back, Ui.Ink, 18, 1.35));
            back.Children.Add(Ui.Text(subPage, 16, Ui.Ink, FontWeight.Medium));
            var hit = new Border { Child = back, Cursor = Ui.Hand, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Left };
            d.Children.Add(Clickable(hit, () => ShowPage(Page.Main)));
        }
        return Ui.Hairline(d, bottom: true, padding: new Thickness(0, 0, 0, 17)); // Figma: 16 + the line
    }

    Border MenuButton()
    {
        var b = new Border { Width = 34, Height = 34, BorderThickness = new Thickness(1), Cursor = Ui.Hand, VerticalAlignment = VerticalAlignment.Center };
        Clickable(b, () => { if (_overlay.IsVisible) CloseMenu(); else OpenMenu(); });
        PaintMenuButton(b, false);
        return b;
    }

    static void PaintMenuButton(Border b, bool open)
    {
        b.Background = open ? Ui.Ink : Brushes.Transparent;
        b.BorderBrush = open ? Ui.Ink : Ui.Line;
        var icon = Ui.Icon(Ui.Menu, open ? Ui.Bg : Ui.Ink, 18, 1.35);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        b.Child = icon;
    }

    /// <summary>"● UPDATE 0.2.0 ↗" (Figma: Mono / Update button). Shown only when GitHub has a newer release.</summary>
    static Control UpdateButton(out TextBlock label)
    {
        var dot = new Ellipse { Width = 6, Height = 6, VerticalAlignment = VerticalAlignment.Center };
        var text = Ui.Text("UPDATE", 12, Ui.Ink, FontWeight.SemiBold);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        var b = new Border
        {
            Height = 34, Padding = new Thickness(12, 0, 12, 0), BorderThickness = new Thickness(1), Cursor = Ui.Hand,
            Child = row, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, IsVisible = false,
        };
        void Paint(bool hover)
        {
            var fg = hover ? Ui.Bg : Ui.Ink;
            b.Background = hover ? Ui.Ink : Brushes.Transparent; b.BorderBrush = hover ? Ui.Ink : Ui.Line;
            dot.Fill = fg; text.Foreground = fg;
            row.Children.Clear(); row.Children.Add(dot); row.Children.Add(text); row.Children.Add(Ui.Icon(Ui.External, fg, 12, 1.8));
        }
        Paint(false);
        b.PointerEntered += (_, _) => Paint(true);
        b.PointerExited += (_, _) => Paint(false);
        Clickable(b, () => Shell.Open(UpdateChecker.ReleasesUrl));
        label = text;
        return b;
    }

    // ---- menu ---------------------------------------------------------------------------------

    void OpenMenu()
    {
        if (_menuButton == null) return;
        var corner = _menuButton.TranslatePoint(new Point(_menuButton.Bounds.Width, _menuButton.Bounds.Height), _root) ?? default;
        var items = new StackPanel();
        items.Children.Add(MenuItem("RESET", "DEFAULTS", false, () => { Settings.Reset(); Build(); Settings.Save(); }));
        items.Children.Add(MenuItem("SHORTCUTS", null, true, () => ShowPage(Page.Shortcuts)));
        items.Children.Add(MenuItem("ADVANCED", null, true, () => ShowPage(Page.Advanced)));
        // Opens the bug form with version, OS, tablet and log filled in (and copies them, see ProblemReport).
        items.Children.Add(MenuItem("REPORT A PROBLEM", "GITHUB", false, () => ProblemReport.Open(Clipboard, DisplayText())));
        items.Children.Add(MenuItem("ABOUT", null, true, () => ShowPage(Page.About)));
        items.Children.Add(new Border { Height = 1, Background = Ui.Line, Margin = new Thickness(0, 6, 0, 6) });
        items.Children.Add(MenuItem("QUIT", "CLOSES THE APP", false, () => (Application.Current as App)?.Quit()));
        var menu = new Border
        {
            Width = MenuW, Background = Ui.Bg, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), Padding = new Thickness(6),
            BoxShadow = Ui.MenuShadow, Child = items,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(corner.X - MenuW, corner.Y + 8, 0, 0),
        };
        _overlay.Children.Clear();
        _overlay.Children.Add(menu);
        _overlay.IsVisible = true;
        PaintMenuButton(_menuButton, true);
    }

    /// <summary>"3840 × 2160 @ 150%" for the primary screen (About page and problem reports).</summary>
    string? DisplayText() => Screens.Primary is { } scr ? $"{scr.Bounds.Width} × {scr.Bounds.Height} @ {scr.Scaling * 100:F0}%" : null;

    void CloseMenu()
    {
        if (!_overlay.IsVisible) return;
        _overlay.IsVisible = false;
        _overlay.Children.Clear();
        if (_menuButton != null) PaintMenuButton(_menuButton, false);
        PaintPenSelect(false);
        if (_colorOpen != null) { _colorOpen = null; PaintColorCircles(); }
    }

    /// <summary>Figma: Mono / Menu item. 36 tall, hint text or a chevron on the right, grey on hover.</summary>
    Control MenuItem(string label, string? hint, bool opensPage, Action click)
    {
        var d = new DockPanel();
        if (opensPage) { var c = Ui.Icon(Ui.Chevron, Ui.Muted, 16, 1.35); DockPanel.SetDock(c, Dock.Right); d.Children.Add(c); }
        else if (hint != null) { var h = Ui.Caption(hint); DockPanel.SetDock(h, Dock.Right); d.Children.Add(h); }
        d.Children.Add(Ui.Label(label));
        var b = new Border { Height = 36, Padding = new Thickness(12, 0, 10, 0), Background = Brushes.Transparent, Cursor = Ui.Hand, Child = d };
        b.PointerEntered += (_, _) => b.Background = Ui.Faint;
        b.PointerExited += (_, _) => b.Background = Brushes.Transparent;
        return Clickable(b, () => { CloseMenu(); click(); });
    }

    /// <summary>Puts the update state into whatever page is showing.</summary>
    void RefreshUpdate()
    {
        bool avail = UpdateChecker.UpdateAvailable;
        string label = "UPDATE " + UpdateChecker.LatestText;
        if (_updateButton != null) { _updateButton.IsVisible = avail; _updateLabel!.Text = label; }
        if (_aboutUpdate != null) { _aboutUpdate.IsVisible = avail; _aboutUpdateLabel!.Text = label; }
        if (_aboutStatus != null)
            _aboutStatus.Text = avail ? $"Version {UpdateChecker.LatestText} is out. The button opens the download page."
                : UpdateChecker.LastChecked != null ? "You have the latest version."
                : UpdateChecker.Checking ? "Checking for updates…"
                : UpdateChecker.Failed ? "Couldn't reach GitHub to check for updates."
                : !Settings.Current.CheckUpdates ? "Update checks are off (Advanced)."
                : "Checking for updates…";
        if (_checkStatus != null)
        {
            string t = UpdateChecker.Checking ? "Checking…"
                : UpdateChecker.Failed ? "Couldn't reach GitHub. Try again later."
                : avail ? $"Version {UpdateChecker.LatestText} is available. Use the UPDATE button at the top of the main page."
                : UpdateChecker.LastChecked is DateTime at ? $"You have the latest version. Checked at {at:HH:mm}."
                : "";
            _checkStatus.Text = t; _checkStatus.IsVisible = t != "";
        }
    }
}
