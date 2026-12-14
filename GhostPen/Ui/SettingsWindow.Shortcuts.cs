using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace GhostPen;

/// <summary>
/// The Shortcuts page (☰ → SHORTCUTS): one system-wide shortcut that shows or hides the pen.
/// Clicking the keys starts recording; the next key combination becomes the shortcut (see GlobalHotkey).
/// </summary>
sealed partial class SettingsWindow
{
    bool _recording;
    Border? _keyBox;
    TextBlock? _keyText, _keyStatus;

    void BuildShortcuts()
    {
        _panel.Children.Add(Header("SHORTCUTS"));
        var (left, right) = Body();
        PageIntro(left, "Shortcuts", "Turn the pen on and off from anywhere, even while Ghost Pen is in the tray. Click the keys, then press new ones.");

        var pen = Section(right, 4, top: false);
        AddSpaced(pen, Ui.Label("PEN"));
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
        _keyText = Ui.Button("", Ui.Ink);
        _keyBox = new Border { BorderThickness = new Thickness(1), Cursor = Ui.Hand, Child = _keyText, VerticalAlignment = VerticalAlignment.Center };
        Clickable(_keyBox, () => { if (_recording) StopRecording(Settings.Current.ToggleShortcut); else StartRecording(); });
        DockPanel.SetDock(_keyBox, Dock.Right);
        row.Children.Add(_keyBox);
        row.Children.Add(Ui.Label("SHOW / HIDE PEN"));
        AddSpaced(pen, row);
        _keyStatus = Ui.Para("", Ui.Muted, 18);
        _keyStatus.IsVisible = false;
        AddSpaced(pen, _keyStatus);

        var help = TextSection(right, "WHILE RECORDING", "Esc cancels, Backspace clears the shortcut. Keys another app already uses can’t be picked.", top: true);
        var reset = new Border
        {
            BorderThickness = new Thickness(1), BorderBrush = Ui.Line, Padding = new Thickness(22, 10, 22, 10), Cursor = Ui.Hand,
            Child = Ui.Button("RESET TO DEFAULT", Ui.Ink), HorizontalAlignment = HorizontalAlignment.Left,
        };
        reset.PointerEntered += (_, _) => reset.BorderBrush = Ui.Ink;
        reset.PointerExited += (_, _) => reset.BorderBrush = Ui.Line;
        Clickable(reset, () => StopRecording(Settings.DefaultToggleShortcut));
        AddSpaced(help, reset);

        PaintKeyBox();
        // If the saved shortcut could not be registered at start (another app has it), say so.
        if (KeyCombo.Parse(Settings.Current.ToggleShortcut) is { } saved && GlobalHotkey.Refused == saved) ShowKeyStatus(TakenText(saved));
    }

    static string TakenText(KeyCombo combo) => $"{combo.Display()} is already used by another app, so it isn’t active. Pick different keys.";

    void ShowKeyStatus(string? text)
    {
        if (_keyStatus == null) return;
        _keyStatus.Text = text ?? ""; _keyStatus.IsVisible = text != null;
    }

    /// <summary>The keys as an outlined button, or a filled "PRESS KEYS…" while recording (Figma: Mono / Shortcut row).</summary>
    void PaintKeyBox()
    {
        if (_keyBox == null || _keyText == null) return;
        var combo = KeyCombo.Parse(Settings.Current.ToggleShortcut);
        _keyText.Text = _recording ? "PRESS KEYS…" : combo?.Display() ?? "NOT SET";
        _keyText.FontSize = _recording ? 12 : 13;
        _keyText.Foreground = _recording ? Ui.Bg : Ui.Ink;
        _keyBox.Background = _recording ? Ui.Ink : Brushes.Transparent;
        _keyBox.BorderBrush = _recording ? Ui.Ink : Ui.Line;
        _keyBox.Padding = _recording ? new Thickness(16, 10, 16, 10) : new Thickness(22, 10, 22, 10);
    }

    void StartRecording()
    {
        _recording = true;
        GlobalHotkey.Set(null); // otherwise pressing the current shortcut would fire it instead of reaching this window
        ShowKeyStatus(null);
        PaintKeyBox();
        Focus();
    }

    /// <summary>
    /// Ends recording and makes <paramref name="shortcut"/> ("" = none) the shortcut. If the system refuses
    /// it, the previous one stays and the page says why.
    /// </summary>
    void StopRecording(string shortcut)
    {
        _recording = false;
        string previous = Settings.Current.ToggleShortcut;
        var combo = KeyCombo.Parse(shortcut);
        string? status = null;
        if (GlobalHotkey.Set(combo)) Settings.Current.ToggleShortcut = combo?.ToString() ?? "";
        else
        {
            if (combo != null) status = TakenText(combo.Value);
            var old = KeyCombo.Parse(previous);
            if (old != combo && !GlobalHotkey.Set(old) && old != null) status = TakenText(old.Value);
        }
        if (Settings.Current.ToggleShortcut != previous) Settings.NotifyChanged();
        PaintKeyBox();
        ShowKeyStatus(status);
    }

    /// <summary>Key presses while recording. Returns true when the key was used up.</summary>
    bool RecordKey(KeyEventArgs e)
    {
        if (!_recording) return false;
        if (e.Key == Key.Escape) StopRecording(Settings.Current.ToggleShortcut);
        else if (e.Key == Key.Back) StopRecording("");
        else if (KeyCombo.From(e.Key, e.KeyModifiers) is { } combo) StopRecording(combo.ToString());
        else if (e.Key is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin))
            ShowKeyStatus("Use Ctrl, Alt or " + (Os.IsMac ? "Cmd" : "Win") + " with a letter or a number, or a function key (F1 to F12).");
        return true;
    }
}
