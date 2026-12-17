# Guide for AI coding assistants

This file is for AI assistants (Claude Code, Codex, Copilot, Cursor and others) that read or change this
repository. People are welcome to read it too. Ghost Pen draws a virtual pen on screen that follows a drawing
tablet's pen, tilt included, for tutorials and streams. It is a C# .NET 9 app: Windows first, with a macOS alpha.

Read these before changing anything:

- [CONTRIBUTING.md](CONTRIBUTING.md): how to run it, the folder layout, how data flows, where common changes go.
- [docs/NOTES.md](docs/NOTES.md): why things are done the way they are, measurements, and what was tried and
  failed. Check section 5 ("Problems met and fixes") before trying an idea again.
- [CHANGELOG.md](CHANGELOG.md): what changed in each release.

README.md is for users. Don't use it as the developer reference.

## Build and check

```powershell
dotnet build GhostPen/GhostPen.csproj
```

The build must show no warnings. There is no unit test project; check a change with the app's own developer
flags. They skip the one-copy check, so they run even while an installed Ghost Pen is running:

| Command | Use it for |
|---|---|
| `dotnet run --project GhostPen -- --snapshot pens.png` | How the pen looks, one row per pen style |
| `dotnet run --project GhostPen -- --uisnapshot ui.png` | The settings window (see CONTRIBUTING.md for the `GHOSTPEN_*` variables that open other pages) |
| `dotnet run --project GhostPen -- --bench` | CPU and fps of the overlay. Run it before and after a performance change |

`ghost-pen.log`, next to the built exe, is the main source of truth: what devices were found, what the tablet
sends and which position source is used. Users attach it to issues.

Code that needs a tablet (report parsing, pen position) was checked with a small console program that loads
`GhostPen.dll`, fills a `PenState` by reflection and calls the internal methods. Simulated checks are not tests
on a real tablet: say which one you did, in commits, the changelog and replies.

The release build (a single exe that needs no .NET install):

```powershell
dotnet publish GhostPen -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o publish
```

## Rules

1. **Only observe the pen.** Input is Raw Input with `RIDEV_INPUTSINK`. Never open a Wintab context
   (`WTOpen`), never install hooks that swallow input, never call `RegisterPointerInputTarget`: each would take
   pen input or pressure away from the drawing app. Reading Wacom's settings with `WTInfo` is fine
   (`Input/PenPosition.Wacom.cs`). Why: [NOTES.md 3.1](docs/NOTES.md#31-why-not-wintab).
2. **Don't rely on the cursor or Windows Ink for the position** when the tablet's reports carry one. Windows
   doesn't move the cursor for a pen over apps that take pen input themselves (Photoshop, ibis Paint, Chrome,
   OneNote), so the overlay would freeze there. The cursor is a fallback, and for Wacom it only tells which
   monitor the tablet is mapped to. See [NOTES.md section 4](docs/NOTES.md#4-drawing-on-screen).
3. **Keep the per-frame path cheap.** The overlay draws every frame on its own thread. No file access, no
   blocking calls and no slow native calls there; do slow reads on a timer (Wintab's mapping is read every 2 s
   on a thread-pool thread). Measure with `--bench`.
4. **English only in the repository:** code, comments, UI text, docs, commit messages and release notes.
5. **One target for Windows and macOS.** Guard platform calls with `OperatingSystem.IsWindows()` or `Os.IsMac`.
   `Drawing/` and `Ui/` contain no platform code.
6. **The settings window follows the maintainer's Figma design.** It is built in code with Avalonia 12 (no
   XAML); colors, fonts and icons are in `Ui/Ui.cs`. Don't restyle or rearrange it on your own; small fixes
   are fine.
7. **The log is public.** Users post it in GitHub issues. Log device names, paths and values, never serial
   numbers or personal data (Wacom's PnP ID is the tablet's serial number, so only whether it is empty is
   checked).
8. **Releases.** The version is `<Version>` in `GhostPen/GhostPen.csproj`. Changes go under `## Unreleased` in
   CHANGELOG.md; each release gets its own section, and its GitHub release notes use the same text. Don't bump
   the version, tag or publish a release unless the maintainer asks.
9. **Don't commit** `bin/`, `obj/`, `dist/`, `publish/`, `out/`, `smoke/` or `*.log`. `settings.json` and the
   log are created next to the exe.

## Threads

| Thread | Does |
|---|---|
| Avalonia UI thread | The settings window and tray. Changes `Settings.Current`, which everything reads live |
| `PenInput` | Receives Raw Input and writes `PenState.Shared` (Windows) |
| `Ghost Pen render` | `Overlay/Overlay.cs`: reads `PenState`, smooths it (`PenMotion`), draws with SkiaSharp and moves the layered window, every frame |
| Thread pool | Slow lookups, such as Wacom's mapping (`PenPosition.Wacom.cs`) |

`PenState` fields are written by the input thread and read by the render thread without locks: each field is
read on its own and the latest value wins. Don't add locks to the per-frame path.

## Facts the code can't tell you

- Wacom's own report (page 0xFF00, report 0xDC) was decoded by hand on one tablet, an Intuos Pro M
  (056A:03F7). Layout: [NOTES.md 3.2](docs/NOTES.md#32-wacoms-vendor-mode-why-nothing-showed-up-at-first).
  Other models may differ.
- Wacom's Wintab context gives the tablet area, but its screen area can be wrong: with a tablet button that
  switches displays it kept saying the whole desktop. So the monitor is picked from the cursor.
- Screen coordinates are physical pixels (per-monitor DPI aware, `app.manifest`). Only 100% scaling was tested.
- The macOS build is an alpha that has never been run with a tablet on a real Mac.
- Non-Wacom tablets have barely been tested (one user report).

## Style

- Each file starts with a comment saying what it does. Comments say why, and record what was measured or tried.
- Large classes are split by topic into partial files: `SettingsWindow.*.cs`, `PenInput.*.cs`,
  `PenPosition.*.cs`.
- Write docs and the changelog in plain, short sentences. Say what was checked and what wasn't.
- Commit messages: a short summary line, then why and how it was checked. Write "issue 4" in commit messages,
  not "#4".
