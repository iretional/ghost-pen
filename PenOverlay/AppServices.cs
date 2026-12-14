using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace PenOverlay;

/// <summary>
/// Looks for a newer release on GitHub (Advanced → UPDATES). Reads only the latest release's tag through the
/// public API: no account, nothing about the user is sent beyond a normal HTTPS request.
/// GHOSTPEN_FAKE_VERSION=0.0.1 makes the app believe it is that version, to see the update button.
/// </summary>
static class UpdateChecker
{
    public const string RepoUrl = "https://github.com/iretional/ghost-pen";
    public const string ReleasesUrl = RepoUrl + "/releases/latest";
    public const string IssuesUrl = RepoUrl + "/issues/new/choose";
    const string Api = "https://api.github.com/repos/iretional/ghost-pen/releases/latest";

    public static Version Current { get; } = ReadCurrent();
    public static string CurrentText => Text(Current);
    public static Version? Latest { get; private set; }
    public static string LatestText => Latest == null ? "" : Text(Latest);
    public static bool UpdateAvailable => Latest != null && Latest > Current;
    public static bool Checking { get; private set; }
    public static bool Failed { get; private set; }
    public static DateTime? LastChecked { get; private set; }

    /// <summary>Raised on a background thread when any of the above changes.</summary>
    public static event Action? Changed;

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    static Timer? _timer;

    /// <summary>Checks 5 s after start, then once a day, while CHECK FOR UPDATES is on.</summary>
    public static void Start() =>
        _timer = new Timer(_ => { if (Settings.Current.CheckUpdates) _ = CheckAsync(); }, null, TimeSpan.FromSeconds(5), TimeSpan.FromHours(24));

    public static async Task CheckAsync()
    {
        if (Checking) return;
        Checking = true; Changed?.Invoke();
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, Api);
            req.Headers.UserAgent.ParseAdd($"GhostPen/{CurrentText}");
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var res = await Http.SendAsync(req).ConfigureAwait(false);
            string tag = "";
            if (res.StatusCode != HttpStatusCode.NotFound) // 404: no release published yet
            {
                res.EnsureSuccessStatusCode();
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
                tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
            }
            Latest = Parse(tag);
            Failed = false; LastChecked = DateTime.Now;
            Log.Write($"Update check: latest {(tag == "" ? "(none)" : tag)}, this is {CurrentText}");
        }
        catch (Exception e) { Failed = true; Log.Write("Update check failed: " + e.Message); }
        finally { Checking = false; Changed?.Invoke(); }
    }

    static Version ReadCurrent()
    {
        if (Parse(Environment.GetEnvironmentVariable("GHOSTPEN_FAKE_VERSION") ?? "") is Version fake) return fake;
        var v = typeof(UpdateChecker).Assembly.GetName().Version ?? new Version(0, 0, 0);
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
    }

    /// <summary>"v0.2.0", "0.2.0-beta+abc" → 0.2.0; anything else → null.</summary>
    static Version? Parse(string tag)
    {
        var s = tag.Trim().TrimStart('v', 'V');
        int cut = s.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut >= 0) s = s[..cut];
        return Version.TryParse(s, out var v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : null;
    }

    static string Text(Version v) => $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
}

/// <summary>Advanced → STARTUP: the "Ghost Pen" value under HKCU\...\Run.</summary>
static class StartupEntry
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "Ghost Pen";

    /// <summary>"none" removes the entry; "settings" starts with the window open; "tray" starts hidden (--tray).</summary>
    public static void Apply(string mode)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (mode is "settings" or "tray" && Environment.ProcessPath is string exe)
                key.SetValue(Name, $"\"{exe}\"" + (mode == "tray" ? " --tray" : ""));
            else if (key.GetValue(Name) != null)
                key.DeleteValue(Name, false);
        }
        catch (Exception e) { Log.Write("Startup entry failed: " + e.Message); }
    }
}

static class Shell
{
    /// <summary>Opens a URL, file or folder with its default program.</summary>
    public static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception e) { Log.Write($"Open {target} failed: {e.Message}"); }
    }
}
