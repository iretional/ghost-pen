using System.Globalization;
using System;

namespace GhostPen;

/// <summary>The Advanced page (☰ → ADVANCED): start at sign-in, color theme, update checks, diagnostics.</summary>
sealed partial class SettingsWindow
{
    void BuildAdvanced()
    {
        var s = Settings.Current;
        _panel.Children.Add(Header("ADVANCED"));
        var (left, right) = Body();
        PageIntro(left, "Advanced", "Settings most people never need. Changes apply right away and are kept in settings.json " + (Os.IsMac ? "in Ghost Pen’s Application Support folder." : "next to the app."));

        var startup = TextSection(right, "STARTUP", $"What Ghost Pen does when you sign in to {Os.Name}. Pick one.", top: false);
        var startChips = Chips();
        Choice(startChips, new[] { ("DO NOTHING", "none"), ("OPEN SETTINGS", "settings"), ("RUN IN TRAY", "tray") }, s.Startup,
            v => { s.Startup = v; StartupEntry.Apply(v); });
        AddSpaced(startup, startChips);

        var theme = TextSection(right, "COLOR THEME",
            $"Colors of the settings window and the {(Os.IsMac ? "menu bar" : "tray")} icon. DARK is the default.", top: true);
        var themeChips = Chips();
        Choice(themeChips, new[] { ("DARK", "dark"), ("LIGHT", "light") }, s.ColorTheme, v => s.ColorTheme = v);
        AddSpaced(theme, themeChips);

        var updates = TextSection(right, "UPDATES", "Looks for a new release on GitHub when Ghost Pen starts and once a day. It only reads the latest version number; nothing about you is sent.", top: true);
        var updChips = Chips();
        Chip(updChips, "CHECK FOR UPDATES", s.CheckUpdates, v => { s.CheckUpdates = v; if (v) _ = UpdateChecker.CheckAsync(); });
        ActionChip(updChips, "CHECK NOW", () => _ = UpdateChecker.CheckAsync());
        AddSpaced(updates, updChips);
        _checkStatus = Ui.Para("", Ui.Muted, 18);
        AddSpaced(updates, _checkStatus);

        var diag = TextSection(right, "DIAGNOSTICS", "Writes frame timing and pen report rates to the log once a second.", top: true);
        var diagChips = Chips();
        Chip(diagChips, "LOG PERFORMANCE", s.LogPerformance, v => { s.LogPerformance = v; Stats.On = v; });
        ActionChip(diagChips, "OPEN LOG", () => Shell.Open(Log.PathName));
        ActionChip(diagChips, "OPEN SETTINGS FOLDER", () => Shell.Open(Os.DataDir));
        AddSpaced(diag, diagChips);
    }
}
