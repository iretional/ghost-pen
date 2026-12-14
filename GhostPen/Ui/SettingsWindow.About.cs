using System.Globalization;
using System;
using Avalonia.Controls.Primitives;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Immutable;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia;

namespace GhostPen;

/// <summary>The About page (☰ → ABOUT): version, update status, this computer, links.</summary>
sealed partial class SettingsWindow
{
    void BuildAbout()
    {
        _panel.Children.Add(Header("ABOUT"));
        var (left, right) = Body();
        var intro = new StackPanel { Tag = 14.0, Margin = new Thickness(0, 24, 0, 0) };
        var title = Ui.Text("Ghost Pen", 28, Ui.Ink, FontWeight.SemiBold); title.LetterSpacing = 0; title.LineHeight = 35;
        intro.Children.Add(title);
        AddSpaced(intro, Ui.Caption("VERSION " + UpdateChecker.CurrentText));
        _aboutStatus = Ui.Para("", Ui.Muted);
        AddSpaced(intro, _aboutStatus);
        _aboutUpdate = UpdateButton(out _aboutUpdateLabel);
        AddSpaced(intro, _aboutUpdate);
        AddSpaced(intro, Ui.Para("Shows a virtual pen at the cursor that follows your pen’s tilt and pressure, for pen tablets without a screen.", Ui.Muted));
        left.Children.Add(intro);

        var pc = Section(right, 0, top: false);
        var head = Ui.Text("THIS COMPUTER", 12, Ui.Ink, FontWeight.Bold); head.Margin = new Thickness(0, 0, 0, 2);
        pc.Children.Add(head);
        _aboutTablet = StatusRow(pc, "TABLET");
        StatusRow(pc, "PEN INPUT").Text = "RAW INPUT (HID)";
        var display = StatusRow(pc, "DISPLAY");
        string? displayText = Screens.Primary is { } scr ? $"{scr.Bounds.Width} × {scr.Bounds.Height} @ {scr.Scaling * 100:F0}%" : null;
        display.Text = displayText ?? "";
        StatusRow(pc, "RUNTIME").Text = $".NET {Environment.Version.Major}";

        var links = TextSection(right, "LINKS", null, top: true);
        var linkChips = Chips();
        ActionChip(linkChips, "GITHUB", () => Shell.Open(UpdateChecker.RepoUrl));
        ActionChip(linkChips, "OPEN LOG", () => Shell.Open(Log.PathName));
        // Opens the bug form with version, OS, tablet and log filled in (and copies them, see ProblemReport).
        ActionChip(linkChips, "REPORT A PROBLEM", () => ProblemReport.Open(Clipboard, displayText));
        AddSpaced(links, linkChips);

        TextSection(right, "FONTS", "SUIT and JetBrains Mono (both SIL OFL 1.1) when installed; otherwise Segoe UI and Consolas.", top: true);
    }
}
