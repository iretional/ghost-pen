# Contributing to Ghost Pen

Thanks for wanting to help! This page gets you from zero to your first change in a few minutes. Questions are
welcome as [issues](../../issues/new/choose).

## 1. Run it

You need Windows 10/11 and the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0).

```powershell
git clone https://github.com/iretional/ghost-pen
cd ghost-pen
dotnet run --project GhostPen
```

Or open `GhostPen.sln` in Visual Studio or Rider and press Run. The settings window opens, and a tray icon
appears. Logs go to `ghost-pen.log` next to the built exe (`GhostPen/bin/Debug/net9.0-windows/`).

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
| `GHOSTPEN_PAGE=advanced`, `about` or `menu` | Shows that page, or the open ☰ menu |
| `GHOSTPEN_FAKE_VERSION=0.0.1` | Pretends to be an old version, so the UPDATE button appears |

## 3. Find your way around

Everything is in the `GhostPen` folder. Each file starts with a short comment saying what it does.

```
GhostPen/
  Program.cs              start-up, command-line flags, tray icon
  Settings.cs             every setting and its default, settings.json
  Log.cs                  ghost-pen.log
  Input/                  reading the pen (Raw Input, read-only)
    PenInput.Reports.cs     decoding tablet reports  ← support for new tablets goes here
  Drawing/                drawing the pen (SkiaSharp, no Windows code)
  Overlay/                the always-on-top window at the cursor (Win32)
  Services/               update check, start with Windows, opening links, problem reports
  Ui/                     the settings window (Avalonia, built in code, no XAML)
    SettingsWindow.Main.cs  the main page; .Advanced.cs and .About.cs are the other pages
    Ui.cs                   colors, fonts, icons
  Assets/                 pen.svg (the pen's silhouette), app icon
```

How data flows: **Input** reads the tablet into a `PenState` → **Overlay** reads `PenState` every frame,
smooths it, and asks **Drawing** to paint the pen → the settings window (**Ui**) changes `Settings`, which
everything reads live.

## 4. Where to make common changes

| I want to... | Look at |
|---|---|
| Make my tablet work | `Input/PenInput.Reports.cs`, and [NOTES.md section 3](docs/NOTES.md#3-pen-input-the-most-important-part) for how the Wacom report was decoded. Attach your `ghost-pen.log` to the PR |
| Change how the pen looks | `Drawing/PenPainter.cs`, `Drawing/PenShape.cs`, `Assets/pen.svg`. Check with `--snapshot` |
| Change how it follows the pen (smoothing, prediction) | `Overlay/Overlay.cs` (`Step`, `Lead`) |
| Add a setting | `Settings.cs` (field and default), then a slider or chip in `Ui/SettingsWindow.Main.cs` or `.Advanced.cs` |
| Change colors or fonts | `Ui/Ui.cs` |
| Port to macOS or Linux | `Input/` and `Overlay/` are the Windows parts; `Drawing/` and most of `Ui/` already work cross-platform. Please open an issue first so we can plan it |

## 5. A few rules

- **Never take pen input away from the drawing app.** Ghost Pen only observes. No Wintab contexts, no hooks
  that swallow input. ([why](docs/NOTES.md#31-why-not-wintab))
- **Measure performance changes.** Run `--bench` before and after and put both numbers in the PR.
- **English everywhere:** code, comments, UI text, docs, commit messages.
- The settings window follows a Figma design. Small fixes are fine; for bigger visual changes, open an issue
  with a screenshot first.
- Keep PRs small and focused. One fix or feature per PR is easiest to review.

## 6. Send it

1. Fork the repo and create a branch.
2. Make your change and run it. Check that `dotnet build` shows no warnings.
3. Open a pull request saying what you changed, how you tested it, and on which tablet if it matters.

The background for most decisions (and what was tried and didn't work) is in [docs/NOTES.md](docs/NOTES.md).
