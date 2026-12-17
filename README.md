# Ghost Pen

Ghost Pen draws a virtual pen on your screen, right at the cursor, that follows the real pen on your drawing
tablet: its **tilt**, **pressure** and **hover height**. It's made for drawing tutorials, streams and screen
recordings, so viewers can see how the pen is held, not just where the cursor goes.

https://github.com/user-attachments/assets/428bab69-a8b3-4edf-b39b-b0a01a9e324f

> **Status: early preview (0.2.5).** It works well on the one tablet it was built with, on Windows. I'm
> looking for people to **test it on other tablets** and help **expand compatibility**. There is also a
> **macOS alpha that has never been tested on a real Mac**. See [How you can help](#how-you-can-help).
> What changed in each version: [CHANGELOG.md](CHANGELOG.md).

## Download

Get `GhostPen-<version>-win-x64.exe` from [Releases](../../releases). It's a single file with everything
included: no installer, no .NET to install. Put it in a folder you can write to (it saves `settings.json` and
`ghost-pen.log` next to itself) and run it.

Windows SmartScreen may warn that the app is from an unknown publisher, because the exe isn't code-signed.
Choose **More info → Run anyway**, or build it yourself from source (below).

### macOS (alpha, untested)

> ⚠️ **The Mac version has never been run with a tablet on a real Mac.** It was only built and started on
> one of GitHub's Intel Mac test machines, without a tablet (the Apple Silicon build hasn't been started at
> all). Tilt may be wrong or missing, the pen may lag, or the app may
> not start at all. Try it only if you'd like to help test, and please
> [report what happens](../../issues/new/choose), good or bad.

1. From [Releases](../../releases), get `GhostPen-<version>-macos-arm64-alpha-untested.zip` for Apple Silicon
   (M1 and later) or `...-macos-x64-alpha-untested.zip` for Intel Macs.
2. Unzip it and move **Ghost Pen.app** to Applications.
3. The app isn't notarized by Apple, so macOS blocks it the first time. Open **System Settings → Privacy &
   Security**, scroll down to the message about Ghost Pen and choose **Open Anyway**. (Or in Terminal:
   `xattr -dr com.apple.quarantine "/Applications/Ghost Pen.app"`.)

Settings and the log are kept in `~/Library/Application Support/Ghost Pen`. The first pen events are written
to the log with their raw values, which is exactly what's needed to fix the Mac version.

## Features

- **Lightweight:** smooth 60 fps on about 4% of a single CPU core while the pen moves, and next to
  nothing when it's away. No GPU needed, so your drawing app and stream encoder keep the machine. See
  [Performance](#performance).
- A 3D-looking pen that leans with the real pen's tilt and lifts off the cursor as you hover above the tablet
- A pressure ring at the tip, a shadow, and a different look when you flip to the eraser
- **Pen trace** (Windows): a yellow line that follows the pen tip and disappears after half a second
- Click-through, always-on-top overlay: it never gets in the way of your drawing app
- **Doesn't steal pen input.** It only *observes* the tablet's HID reports (Raw Input), so pressure keeps
  working in Photoshop, Krita, Clip Studio, etc. (On macOS it watches copies of the system's tablet events.)
- **Pen style:** pick DIGITAL or SHARP (both 3D) or FLAT (2D: a rectangle and a triangle) under the preview.
- **Show / hide shortcut:** `Ctrl+Shift+Alt+P` turns the pen off and on from any app. Change it on the
  **Shortcuts** page (☰ menu).
- Settings with a live preview: opacity, pen size, viewing angle, smoothness, how long to keep the pen after
  the signal drops, cursor prediction, and toggles for always show, shadow, pressure ring, pen trace and flipping
  left/right or front/back tilt
- Lives in the system tray. Close (X) or Esc hides the window; the pen keeps working. Quit from the ☰ menu or
  the tray menu.
- **Advanced** (☰ menu): what to do when you sign in (open the settings or just sit in the tray), a dark or
  light color theme for the settings window and the tray icon, update checks, performance logging. **About** shows the version and
  links.
- **Report a problem** (☰ menu) opens a GitHub bug report with your tablet, version, OS and log already
  filled in. You read it and submit it yourself; the app sends nothing.
- **Update notice:** once a day it asks GitHub for the latest release's version number, and shows an
  **UPDATE** button next to the menu when there's a newer one. Nothing else is sent; turn it off in Advanced.

### Tilt tests

Two short recordings of the pen leaning and turning while drawing on a Wacom Intuos Pro M.

**Circles**

https://github.com/user-attachments/assets/c4fbd8d3-6d0f-4ec5-a98d-2bf38221d6e6

**Pencil hatching**

https://github.com/user-attachments/assets/48a68e85-b6be-489e-b1e4-b008d2813693

![Settings window](docs/images/settings.png)

## Performance

Ghost Pen is built to stay out of the way of your drawing app and your stream encoder.

| | CPU |
|---|---|
| Pen moving nonstop (worst case, `--bench`) | **~4% of one core** at 60 fps (about 0.2% of the whole CPU) |
| Waiting in the tray, pen away | **under 1% of one core** |

- It redraws the pen only when its shape changes, and only the area around the pen, not the whole screen.
- When the pen leaves the tablet, the overlay hides and its drawing thread sleeps.
- It reads the tablet passively. No mouse hooks, nothing that slows down system input.

Measured with 0.2.0 on a Ryzen 9 5900X, 2560 × 1440 at 60 Hz, Windows 11, default settings; about 110 MB of
memory in the tray. The frame rate follows your monitor, so a 144 Hz screen draws more often and uses
proportionally more. To measure your own machine, run `GhostPen.exe --bench` and check `ghost-pen.log`.

## Compatibility

| | Status |
|---|---|
| Wacom Intuos Pro M (PTH-660), Windows 11, Wacom driver installed | ✅ Tested |
| Other Wacom tablets | ❓ Untested. Should work if the driver sends the same report format; may need small fixes |
| Non-Wacom tablets (Huion, XP-Pen, Xencelabs, …), OpenTabletDriver | ❓ Barely tested (one user report). Uses the standard HID digitizer path. Tilt shows only if the driver sends it; OpenTabletDriver doesn't for some tablets |
| Windows Ink / Surface pens | ❓ Untested |
| macOS 12 or later | ⚠️ Alpha, **never tested** with a tablet on a real Mac. Only started, without a tablet, on a GitHub Intel Mac test machine |
| Linux | ❌ Not yet. Pen input and the overlay need Linux code |

If you try it on anything not marked ✅, please [open a compatibility report](../../issues/new/choose),
whether it works or not. Both are useful.

## How you can help

- **Test it on your tablet** and file a compatibility report. Attach `ghost-pen.log` from the app folder:
  it lists the pen devices the app found, what each one reports (pressure and tilt ranges), and whether pen
  reports arrived. It contains no personal data, just device IDs.
- **Non-Wacom tablets:** if the pen shows but doesn't tilt, the log helps me see what your tablet reports.
- **Mac testers wanted:** if you have a Mac and a pen tablet, try the alpha and file a compatibility report
  with your log, even if nothing works. Tell us whether the pen leans the right way and whether macOS asked
  for any permission.
- **Linux port:** pen input and the overlay window need platform code. Issues labeled `Linux support` are
  open for discussion.
- Issues labeled `good first issue` are small, well-scoped tasks.

## How it works

- **Input:** Raw Input with `RIDEV_INPUTSINK` on HID digitizers (usage page 0x0D). It only listens, and never
  opens a Wintab context (it only reads Wacom's mapping through Wintab), so it can't take pressure away from
  your drawing app. It doesn't go through Windows Ink.
- **Wacom vendor reports:** with the Wacom driver installed, the tablet sends its own report (page 0xFF00,
  report 0xDC) instead of the standard one. Ghost Pen parses it for position, tilt, pressure and hover height. The byte
  layout was measured on an Intuos Pro (056A:03F7), so other models may differ (`PenInput.ParseWacomVendor`).
- **Position:** the pen's own position from its reports, mapped to the screen the way Windows maps the pen;
  for Wacom's own report, with the tablet area from Wacom's Wintab driver and the monitor the cursor shows the
  tablet is mapped to. Otherwise the system cursor (`GetCursorPos`). Windows doesn't move the cursor for a pen
  over apps that take pen input themselves (Photoshop while dragging out of it, Chrome, OneNote), so the
  cursor alone isn't enough.
- **Drawing:** SkiaSharp, into a transparent, click-through, layered Win32 window.
- **Settings window:** Avalonia 12.
- **macOS (alpha):** pen data from the tablet fields of mouse and tablet events (`NSEvent` monitors, which
  only observe), cursor from `NSEvent.mouseLocation`, and a transparent, click-through Avalonia window above
  everything as the overlay.

## Build from source

Needs the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) on Windows (or macOS). Open `GhostPen.sln` in Visual Studio
or Rider, or use the command line:

```powershell
dotnet run --project GhostPen -c Release
```

Single exe with .NET included (what the releases are):

```powershell
dotnet publish GhostPen -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o publish
```

Smaller exe that needs the .NET 9 runtime installed:

```powershell
dotnet publish GhostPen -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist
```

The Mac app is built on a Mac with `scripts/package-macos.sh osx-arm64 <version> out` (or `osx-x64`), which
makes `Ghost Pen.app`, signs it ad hoc and zips it. Without a Mac, run the **macOS alpha build** workflow in
GitHub Actions; it builds both and starts the app once without a tablet (`scripts/smoke-macos.sh`).

Want to change something? [CONTRIBUTING.md](CONTRIBUTING.md) walks you through the code in a few minutes.
Developer notes (why things are done the way they are, the Wacom report layout, measurements, known issues)
are in [docs/NOTES.md](docs/NOTES.md). Read them before changing the code.

## License

[MIT](LICENSE) © 2026 Ireh Choi
