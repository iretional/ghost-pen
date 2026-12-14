# Ghost Pen

Ghost Pen draws a virtual pen on your screen, right at the cursor, that follows the real pen on your drawing
tablet: its **tilt**, **pressure** and **hover height**. It's made for drawing tutorials, streams and screen
recordings, so viewers can see how the pen is held, not just where the cursor goes.

https://github.com/user-attachments/assets/428bab69-a8b3-4edf-b39b-b0a01a9e324f

> **Status: early preview (0.2.0).** It works well on the one tablet it was built with. I'm looking for
> people to **test it on other tablets** and help **expand compatibility**. See [How you can help](#how-you-can-help).

## Download

Get `GhostPen-<version>-win-x64.exe` from [Releases](../../releases). It's a single file with everything
included: no installer, no .NET to install. Put it in a folder you can write to (it saves `settings.json` and
`ghost-pen.log` next to itself) and run it.

Windows SmartScreen may warn that the app is from an unknown publisher, because the exe isn't code-signed.
Choose **More info → Run anyway**, or build it yourself from source (below).

## Features

- **Lightweight:** smooth 60 fps on about 4% of a single CPU core while the pen moves, and next to
  nothing when it's away. No GPU needed, so your drawing app and stream encoder keep the machine. See
  [Performance](#performance).
- A 3D-looking pen that leans with the real pen's tilt and lifts off the cursor as you hover above the tablet
- A pressure ring at the tip, a shadow, and a different look when you flip to the eraser
- Click-through, always-on-top overlay: it never gets in the way of your drawing app
- **Doesn't steal pen input.** It only *observes* the tablet's HID reports (Raw Input), so pressure keeps
  working in Photoshop, Krita, Clip Studio, etc.
- Settings with a live preview: opacity, pen size, viewing angle, smoothness, how long to keep the pen after
  the signal drops, cursor prediction, and toggles for always show, shadow, pressure ring and flipping
  left/right or front/back tilt
- Lives in the system tray. Close (X) or Esc hides the window; the pen keeps working. Quit from the ☰ menu or
  the tray menu.
- **Advanced** (☰ menu): start with Windows (open the settings or just sit in the tray), update checks,
  performance logging. **About** shows the version and links.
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
| Non-Wacom tablets (Huion, XP-Pen, Xencelabs, …) | ❓ Untested. Uses the standard HID digitizer path, which may or may not report tilt |
| Windows Ink / Surface pens | ❓ Untested |
| macOS, Linux | ❌ Not yet. The settings window uses a cross-platform UI (Avalonia), but pen input and the overlay use Windows APIs, so this needs a real port, not just testing |

If you try it on anything not marked ✅, please [open a compatibility report](../../issues/new/choose),
whether it works or not. Both are useful.

## How you can help

- **Test it on your tablet** and file a compatibility report. Attach `ghost-pen.log` from the app folder:
  it lists the pen devices the app found, what each one reports (pressure and tilt ranges), and whether pen
  reports arrived. It contains no personal data, just device IDs.
- **Non-Wacom tablets:** if the pen shows but doesn't tilt, the log helps me see what your tablet reports.
- **macOS / Linux port:** pen input and the overlay window need platform code. Issues labeled
  `macOS support` and `Linux support` are open for discussion.
- Issues labeled `good first issue` are small, well-scoped tasks.

## How it works

- **Input:** Raw Input with `RIDEV_INPUTSINK` on HID digitizers (usage page 0x0D). It only listens, and never
  opens a Wintab context, so it can't take pressure away from your drawing app.
- **Wacom vendor reports:** with the Wacom driver installed, the tablet sends its own report (page 0xFF00,
  report 0xDC) instead of the standard one. Ghost Pen parses it for tilt, pressure and hover height. The byte
  layout was measured on an Intuos Pro (056A:03F7), so other models may differ (`PenInput.ParseWacomVendor`).
- **Position:** the system cursor (`GetCursorPos`), so it always matches your tablet mapping.
- **Drawing:** SkiaSharp, into a transparent, click-through, layered Win32 window.
- **Settings window:** Avalonia 12.

## Build from source

Needs the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) on Windows. Open `GhostPen.sln` in Visual Studio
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

Want to change something? [CONTRIBUTING.md](CONTRIBUTING.md) walks you through the code in a few minutes.
Developer notes (why things are done the way they are, the Wacom report layout, measurements, known issues)
are in [docs/NOTES.md](docs/NOTES.md). Read them before changing the code.

## License

[MIT](LICENSE) © 2026 Ireh Choi
