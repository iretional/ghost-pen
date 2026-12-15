# Contributing to Ghost Pen

Thanks for wanting to help! This page gets you from zero to your first change in a few minutes. Questions are
welcome as [issues](../../issues/new/choose).

## 1. Run it

You need Windows 10/11 and the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0). It also builds
and runs on macOS, but the Mac version is an untested alpha (see section 4).

```powershell
git clone https://github.com/iretional/ghost-pen
cd ghost-pen
dotnet run --project GhostPen
```

Or open `GhostPen.sln` in Visual Studio or Rider and press Run. The settings window opens, and a tray icon
appears. Logs go to `ghost-pen.log` next to the built exe (`GhostPen/bin/Debug/net9.0/`; on macOS in
`~/Library/Application Support/Ghost Pen/`).

## 2. No tablet? You can still work on most of it

| Command | What you get |
|---|---|
| `dotnet run --project GhostPen -- --bench` | The overlay pen moves around on its own for 8 seconds, then CPU use and fps go to the log |
| `dotnet run --project GhostPen -- --snapshot pens.png` | A picture of the pen at several tilts. Use it when you change how the pen looks |
| `dotnet run --project GhostPen -- --uisnapshot ui.png` | A picture of the settings window |

Environment variables for `--uisnapshot` (set them before running):

| Variable | Effect |
|---|---|
| `GHOSTPEN_FAKEPEN=1` | A fake pen hovers in the preview, tilting back and forth |
| `GHOSTPEN_PAGE=shortcuts`, `recording`, `advanced`, `about`, `menu` or `penstyle` | Shows that page (`recording`: the Shortcuts page waiting for keys), the open ☰ menu, or the open pen style list |
| `GHOSTPEN_FAKE_VERSION=0.0.1` | Pretends to be an old version, so the UPDATE button appears |

`GHOSTPEN_WINDOW_OVERLAY=1` (with a normal run or `--bench`) uses the overlay the Mac version uses, on Windows,
so you can work on it without a Mac.

## 3. Find your way around

Everything is in the `GhostPen` folder. Each file starts with a short comment saying what it does.

```
GhostPen/
  Program.cs              start-up, command-line flags, tray icon, shortcut
  Settings.cs             every setting and its default, settings.json
  Os.cs                   Windows or macOS, and where settings and the log are kept
  Log.cs                  ghost-pen.log
  Input/                  reading the pen on Windows (Raw Input, read-only)
    PenInput.Reports.cs     decoding tablet reports  ← support for new tablets goes here
  Drawing/                drawing the pen (SkiaSharp, no platform code)
  Overlay/                the always-on-top pen at the cursor
    PenMotion.cs            smoothing and fading, shared by both systems
    Overlay.cs              Windows: a layered Win32 window on its own thread
    WindowOverlay.cs        macOS: a transparent Avalonia window
  Mac/                    macOS alpha: pen events, AppKit calls, Info.plist
  Services/               update check, start at sign-in, shortcut, opening links, problem reports
  Ui/                     the settings window (Avalonia, built in code, no XAML)
    SettingsWindow.Main.cs  the main page (.PenStyle.cs: the select under the preview); .Shortcuts.cs, .Advanced.cs and .About.cs are the other pages
    Ui.cs                   colors, fonts, icons
  Assets/                 pen.svg, pen-sharp.svg, pen-flat.svg (the pen styles' silhouettes), app icon
scripts/                  building and checking the Mac app
```

How data flows: **Input** (or `Mac/MacPenInput.cs`) reads the tablet into a `PenState` → **Overlay** reads `PenState` every frame,
smooths it, and asks **Drawing** to paint the pen → the settings window (**Ui**) changes `Settings`, which
everything reads live.

## 4. Where to make common changes

| I want to... | Look at |
|---|---|
| Make my tablet work | `Input/PenInput.Reports.cs`, and [NOTES.md section 3](docs/NOTES.md#3-pen-input-the-most-important-part) for how the Wacom report was decoded. Attach your `ghost-pen.log` to the PR |
| Change how the pen looks | `Drawing/PenPainter.cs`, `Drawing/PenShape.cs`, `Assets/pen*.svg`. Check with `--snapshot` (one row per style) |
| Change how it follows the pen (smoothing, prediction) | `Overlay/PenMotion.cs` (smoothing, fading), `Lead` in `Overlay/Overlay.cs` and `Follow` in `Overlay/WindowOverlay.cs` (prediction) |
| Add a setting | `Settings.cs` (field and default), then a slider or chip in `Ui/SettingsWindow.Main.cs` or `.Advanced.cs` |
| Change the show / hide shortcut | `Services/Hotkey.cs` (registering it), `Ui/SettingsWindow.Shortcuts.cs` (the page) |
| Change colors or fonts | `Ui/Ui.cs` |
| Fix the Mac version | `Mac/MacPenInput.cs` (pen events), `Overlay/WindowOverlay.cs`, `Mac/MacNative.cs`. Read [NOTES.md section 16](docs/NOTES.md#16-macos-alpha-021) first; a tester's log is the best guide |
| Port to Linux | `Input/` and `Overlay/` are the platform parts; `Drawing/` and `Ui/` already work cross-platform. Please open an issue first so we can plan it |

## 5. A few rules

- **Never take pen input away from the drawing app.** Ghost Pen only observes. No Wintab contexts, no hooks
  that swallow input. ([why](docs/NOTES.md#31-why-not-wintab))
- **Measure performance changes.** Run `--bench` before and after and put both numbers in the PR.
- **English everywhere:** code, comments, UI text, docs, commit messages.
- The settings window follows a Figma design. Small fixes are fine; for bigger visual changes, open an issue
  with a screenshot first.
- Keep PRs small and focused. One fix or feature per PR is easiest to review.
- Every release gets an entry in [CHANGELOG.md](CHANGELOG.md), and its release notes use the same text.

## 6. Send it

1. Fork the repo and create a branch.
2. Make your change and run it. Check that `dotnet build` shows no warnings.
3. Open a pull request saying what you changed, how you tested it, and on which tablet if it matters.

The background for most decisions (and what was tried and didn't work) is in [docs/NOTES.md](docs/NOTES.md).
