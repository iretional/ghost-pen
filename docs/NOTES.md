# Developer notes

What was learned while building Ghost Pen, the decisions made and why, and what still isn't verified. Read this before changing the code.

## 1. Purpose

With a pen tablet (no screen), your hand and the screen are apart, so it's less intuitive than a pen display.
Ghost Pen reads the pen's tilt and pressure and draws a virtual pen at the cursor to close that gap, and to
show viewers of tutorials and streams how the pen is held.

## 2. Development and test setup

| Item | Value |
|---|---|
| OS | Windows 11 Pro |
| Tablet | Wacom Intuos Pro M (USB VID `056A`, PID `03F7`), Wacom driver installed |
| Build | .NET 9 SDK, C#. Settings window and tray: Avalonia 12.2.1. Pen drawing: SkiaSharp. Overlay window and pen input: Win32. (Moved from WPF, WinForms and GDI+ on 2026-12-14.) |

Every measurement below was made on this one machine. Other models and driver versions may behave
differently.

## 3. Pen input: the most important part

### 3.1 Why not Wintab

Wintab delivers packets to one context. If the overlay opened a Wintab context, it could take the pressure
and coordinates the drawing app needs. So Ghost Pen **only observes HID reports through Raw Input
(`RIDEV_INPUTSINK`)**. This doesn't affect other programs' input.

> Guideline: whatever you change about input, keep it read-only observation. Don't use a Wintab context,
> input hooks that swallow messages, or `RIDEV_NOLEGACY`.

### 3.2 Wacom's vendor mode (why nothing showed up at first)

The tablet exposes a standard HID digitizer collection (usage page `0x0D`, with tilt and pressure). But
**with the Wacom driver installed, the tablet is switched to a vendor mode and no reports arrive on the
standard collection.** Instead, 193-byte reports with ID `0xDC` arrive on a vendor collection (`Col02`,
usage page `0xFF00`, usage `0x0A`). That collection's HID descriptor is an opaque array that doesn't
describe its contents, so the reports have to be decoded by hand.

The second byte of a `0xDC` report is its kind:

- `0x13`: a status heartbeat about once a second (not pen data). Ignored.
- `0x1E`: pen data, laid out as below.

| Offset | Content | Notes |
|---|---|---|
| 0 | Report ID `0xDC` | |
| 1 | Kind `0x1E` | |
| 3 | Status bits | `0x80` entering proximity (data not valid yet), `0x40` in range and valid, `0x01` tip touching |
| 4..6 | X (24-bit LE) | Max 52600. Tablet units; the screen mapping is learned (section 4) |
| 7..9 | Y (24-bit LE) | Max 29600. Tablet units; the screen mapping is learned (section 4) |
| 10..11 | Pressure (LE) | 0..8191 |
| 12..13 | Tilt X (signed 16-bit, degrees) | + = right |
| 14..15 | Tilt Y (signed 16-bit, degrees) | + = toward the user |
| 20 | Hover distance | About `0x18` when touching, about `0x78` at the edge of range, `0xFF` when invalid |

Observed state transitions: enter `0x80` → `0xC0`, touch `0xC1`, leave `0x80` → `0x00`.

**This table was reverse-engineered from measurements.** It isn't official documentation and was checked on
the one model above only.

Not decoded yet:

- Eraser (the back of the pen). Bytes 21..30 look like a tool ID but this isn't confirmed, so the eraser look
  doesn't work in vendor mode.
- Pen side buttons.
- Bytes 16..19 (possibly rotation).
- Whether the tilt signs match the real hand direction hasn't been confirmed by a user. If they're reversed,
  use Flip L/R or Flip F/B in the settings.

### 3.3 Standard HID path

`PenInput.ParseReport` handles standard digitizer reports (no Wacom driver, other makers). **This path has
never been tested with real data on the development machine**, because no standard reports arrive there.
Issue #4 (a VEIKK A15 V2 with OpenTabletDriver 0.6.8.1) is the first report of it in use:

- The reports came through OpenTabletDriver's virtual pen device (VMulti, `00FF:BACC`), not the tablet
  itself. Its Windows Ink output (the VoiDPlugins "Windows Ink" plugin) writes X and Y (0..32767 over the
  whole desktop), pressure and tilt there, but fills the tilt only when OpenTabletDriver's parser for the
  tablet reads tilt. Its configuration for the A15 V2 (`VEIKK/A15 V2.json`, `VeikkReportParser`) reads
  position, pressure and buttons only, so the tilt is always 0 (read in its source at v0.6.8.1; the A15 Pro
  configuration uses `VeikkTiltReportParser` and has tilt; `master` is the same). Ghost Pen can't show a tilt
  the driver doesn't send. The tablet itself has tilt: its own pen device (`2FEB:0004 MI_01 Col01`) lists
  tilt X/Y. Untested ideas: an OpenTabletDriver configuration override (a JSON file with the same `Name` in
  `%LOCALAPPDATA%\OpenTabletDriver\Configurations` replaces the built-in one) with `VeikkTiltReportParser`,
  which reads the same 13-byte report plus tilt in bytes 11 and 12; or no OpenTabletDriver, so the tablet's
  own standard reports reach Ghost Pen.
- The overlay froze over some apps: section 4.
- The stats then counted tilt changes only on the Wacom path. Now every device's first pen report is logged
  with its raw tilt (`Pen reports from [n] VID:PID ColNN: ...`), and LOG PERFORMANCE adds a line per device
  each second.
- More than one device can send pen reports (VMulti has two instances, and a tablet may also report on its
  own). While one device has the pen in range, reports from the others are ignored until 100 ms after its
  last report (`ActiveHoldMs`), and the first ignored one is logged.

### 3.3.1 Other makers' drivers (from public sources, not tested)

- Huion/Gaomon (`256C`), XP-Pen/UGEE (`28BD`) and VEIKK (`2FEB`) drivers switch the tablet to a vendor mode,
  after which its standard pen interface goes quiet, and give Windows Ink a virtual HID pen device of their
  own (a VMulti-like driver). Ghost Pen reads that device's standard reports like any other, so it doesn't
  need to know the driver. Tilt, again, only if the driver writes it.
- The vendor report layouts are in Linux (`drivers/hid/hid-uclogic-*.c`) and OpenTabletDriver
  (`OpenTabletDriver.Configurations/Parsers`). Reading them would only help with no virtual device (Windows
  Ink off in the driver), and some drivers bind an interface to WinUSB, which hides it from Raw Input.
- `\\?\Microsoft HID RID\000D_0002` (VID/PID 0) on the development machine isn't a USB device (no
  VID/PID, no interface GUID in its path). Windows lists it as a pen device too; nothing public says what
  makes it.

### 3.4 Supporting another tablet

1. Run the app and open `ghost-pen.log` next to the exe. It lists the digitizer devices found and their value
   ranges.
2. If there's no `First pen report` line, reports aren't reaching the app. It's not a drawing problem.
   With LOG PERFORMANCE on, the per-device lines show which device sends, how many of its reports say "in
   range", and whether its raw tilt changes at all.
3. To decode a vendor report, temporarily add a hex dump per report ID in `HandleRawInput` (`Input/PenInput.cs`), then hover,
   touch, tilt and leave one at a time and watch which bytes change. That's how the table above was found.
4. When waiting for a condition, don't be fooled by the once-a-second heartbeat (it happened once).

## 4. Drawing on screen

- The position is the **pen's own position from its reports** when they carry X and Y, else the **system
  cursor (`GetCursorPos`)**. The cursor alone isn't enough: Windows moves it for a pen only when the window
  under the pen leaves pen input to Windows (`DefWindowProc` turns unhandled `WM_POINTER` messages into mouse
  input). Apps that take pen input themselves (Chrome and Chromium apps such as Discord and Obsidian,
  OneNote) keep the cursor where it was, so the overlay froze there (issue #4; Krita and others hit the same).
  `Input/PenPosition.cs` maps the report's X and Y to the screen area Windows maps that pen device to
  (`GetPointerDevices` / `GetPointerDeviceRects`; the pointer device handle is the Raw Input handle), which
  is where Windows puts the pen, so it still matches the tablet mapping. It uses the cursor for a rotated
  display, and a screen area that isn't one monitor or the whole desktop (only tested at 100% scaling, where
  they match). No API gives another process the pen position: `WH_MOUSE_LL` sees only mouse input that
  Windows made, and `RegisterPointerInputTarget` needs UI Access and takes the input away from apps.
- **Wacom's vendor reports** carry X and Y in tablet units, and only Wacom's driver knows which part of the
  screen the tablet covers (its own settings: screen area, tablet area, rotation, per-app mappings). Windows'
  rectangles for the tablet's standard collections don't say, because the driver places the cursor itself.
  Over Photoshop and other apps that take pen input themselves the cursor stops (reported while dragging out
  of Photoshop and in ibis Paint), so following the cursor froze the pen there while its tilt kept changing.
  - The **tablet area** comes from the driver's **Wintab** system context (`Input/PenPosition.Wacom.cs`):
    `WTInfo` from wintab32.dll (installed with the driver), per device `WTI_DSCTXS + n`, `lcInOrg/lcInExt`
    (tablet units; Wintab counts Y from the bottom). No context is opened, so no app's tablet input changes.
    The driver also lists tablets it has seen before: the one plugged in has a non-empty `DVC_PNPID` (its
    serial number; an empty one comes back as 512 bytes of zeros), and `DVC_X`/`DVC_Y` give its size
    (Intuos Pro M 056A:03F7: 52600 × 29600; an older entry here was 44800 × 29600). `lcSysMode` 1 is mouse
    mode (then the cursor is used). A read takes about 0.6 ms, so it runs on a thread-pool thread every 2 s.
  - The **screen area** can't be read: the context's `lcSysOrg/lcSysExt` said the whole desktop (0,0 2560 ×
    2880) while the driver mapped the tablet to one 2560 × 1440 monitor, then to the other when a tablet button
    switched displays. So it is picked by the cursor from candidates: each monitor, the whole desktop and the
    context's area, each also turned around (left-handed). On frames where Windows moved the cursor, the
    driver put it at the pen (or an app let go of it, which also puts it there); a candidate that puts the pen
    within 20 px of it, while the one in use is more than 60 px off, takes over after 3 such frames in a row (2
    for the first pick). A cursor an app holds doesn't move, so it says nothing. Measured: the cursor was
    within 1 px of the matching monitor's position, at tilts up to 45°.
  - The first two builds learned a straight-line fit from the cursor at rests (kept in `pen-position.txt`).
    With the display switching, it learned one monitor and drew the pen there while the driver used the other,
    then dropped it and followed the cursor while learning again: the pen jumped, stuttered and stopped.
- The window is transparent, topmost and click-through (`WS_EX_TRANSPARENT | WS_EX_LAYERED |
  WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`). It never takes focus; pen and mouse input pass through to the window
  below.
- **Drawing is a Win32 layered window on its own thread (`Overlay` class), not WPF.** Each frame, the pen is
  drawn with SkiaSharp into an off-screen buffer (an `SKSurface` on DIB section memory), and one
  `UpdateLayeredWindow` call sets the window's position, size and pixels together. Only the pen's bounding
  box is sent, so it's cheap, and position and image change atomically, so the tip never wobbles against the
  cursor. Frames are paced to the display with `DwmFlush()`.
- Don't go back to the old approach (a WPF `AllowsTransparency` window). Problems it had: (1) the WPF render
  thread redrew a 1300 px square window and dropped frames (frame gaps up to 47 ms, tilt looked choppy).
  (2) Moving the window (`SetWindowPos`) and redrawing were separate steps, so a bounding-box window jittered.
  (3) Moving the window on every pen report made WPF render 190 times a second, and moving it asynchronously
  from the input thread replayed stale positions later, so the pen jumped away and came back. The hardware
  cursor is always ahead of DWM composition, so they can't match exactly; `PredictionMs` (cursor prediction,
  a speed-based lead) closes most of the gap. Low-level mouse hooks are not used because they can slow down
  system input.
- **PEN TRACE** (`ShowTrace`, a DISPLAY chip, Windows only; `Overlay/PenTrace.cs`): a solid yellow line
  (#FFD400, 2.5 px × pen size × DPI scale, round ends) along the tip's path while the pen is in range, hovering
  or drawing. Each part of it stays 0.5 s. It has its own layered window just below the pen's: the pen's
  window is only as big as the pen, while the line can cross the screen. Each frame the line's bounding box is
  drawn and sent with one `UpdateLayeredWindow`, like the pen; with no line left the window is hidden and
  nothing is drawn. The points are the drawn tip positions (after `Lead`), joined with curves through their
  midpoints. Rather than fading, the end is cut where the pen was exactly 0.5 s ago, so the line shrinks
  from its end. A resting pen keeps two points (when it got there, and now): the line shrinks into the tip
  with no dot left, and when the pen moves on, the end waits at the resting place as long as the pen did. A
  gap over 100 ms (pen away) or a jump over 600 px starts a new line. The mouse with ALWAYS SHOW draws no
  trace. Checked with a console program that feeds `PenTrace` a path and saves what it draws; not yet looked
  at on screen with a tablet. The macOS overlay doesn't have it, so the chip is hidden there.
- **Pen styles** (`PenStyle`, the select under the preview, `Ui/SettingsWindow.PenStyle.cs`): DIGITAL
  (`Assets/pen.svg`), SHARP (`pen-sharp.svg`) and FLAT (`pen-flat.svg`), all drawn on the same 91.42 × 700.44
  artboard, so the view box sets the length and the centre line. `<path>`, `<polygon>` and `<rect>` are read.
  DIGITAL and SHARP are solids of revolution (below). FLAT is 2D: its `<rect>` is the body and the rest the
  tip. The triangle keeps its size and turns around the pen tip to the pen's projected direction; the
  rectangle's length is (1 - tip) × the projected length, so tilt only shortens it. Because the triangle
  keeps its length even when the pen points at the viewer, the overlays' drawing margin includes it
  (`PenShape.Margin`). The select's icons are the same outlines lying down, tip to the left.
- **Pen shape:** the silhouette `GhostPen/Assets/pen.svg` (one path, tip at bottom center, standing
  straight up) is embedded. Path commands are parsed by Skia (`SKPath.ParseSvgPathData`). Replacing it with a `pen.svg`
  next to the exe was removed on 2026-12-14 (a solid of revolution can't show clips, buttons or angular
  sections). The silhouette isn't simply squashed: a standing pen should look like a standing pen, not a
  flattened drawing. The radius at each height is taken from the silhouette and treated as a **solid of
  revolution**; 64 cross-section circles are projected as ellipses for the viewing angle and combined into the
  outline (`PenShape.Solid`). The tail end is drawn separately as a lighter ellipse. The outline is not drawn
  ellipse by ellipse: for 72 rows, half-width = max(each ellipse's half-width at that height, straight
  interpolation of the silhouette), giving **one polygon**. Stroking and filling 64 ellipses used about 21% of
  a core (the polygon about 7.5%), and without the straight interpolation the outline looks bumpy from the
  side. The shadow is the same solid lit from above.
- Checking the shape: `GhostPen.exe --snapshot <file.png>` draws the pen at several tilts on one image. Use it
  to look at the shape without a tablet.
- Projection: the tablet surface is drawn as seen from `CameraElevation` degrees. At 90° you look straight
  down and a standing pen is a dot.
- PerMonitorV2 DPI awareness. The overlay works in physical pixels and multiplies sizes by the system DPI
  scale. Only the settings window is Avalonia (DIPs).

## 5. Problems met and fixes

| Symptom | Cause | Fix |
|---|---|---|
| Nothing shows | Wacom vendor mode, no standard reports | Decode vendor report `0xDC` directly (3.2) |
| Pen flickers when hovering slightly above the tablet | At the edge of range, the proximity signal drops and returns every few tens of ms | Keep the pen for `HoldMs` (then 600 ms by default, now 60 ms) after it drops, and fade slowly |
| Tilt shows up about a second late | Hundreds of reports a second piled up in the UI thread's message queue behind drawing (presumed) | Separate input thread with a message-only window |
| Pen jitters | Shrinking the window to the bounding box moved the tip inside the window every frame | First pinned the tip to the window center; later fixed properly with `UpdateLayeredWindow` (section 4) |
| Pen jumps somewhere else and comes back to the cursor | Asynchronous window moves from the input thread queued up and replayed stale positions | Move the window only from the drawing thread |
| Tilt is choppy (regardless of smoothing) | Input was fine at 200 reports/s; the WPF layered window dropped frames (`--stats`: frame gaps up to 47 ms) | Rewrote drawing as its own thread + `UpdateLayeredWindow`; frame gaps a steady 18–19 ms |
| `git clone` fails (Filename too long) | Long working folder path | `core.longpaths true` for the repo |
| Pen stops over Chrome, Discord, OneNote (issue #4) | Those apps take pen input themselves, so Windows doesn't move the cursor | Pen position from its own reports (section 4) |
| Tilt stays 0 with OpenTabletDriver (issue #4) | Its configuration for that tablet doesn't read tilt | Nothing in Ghost Pen (3.3) |

The flicker and delay causes were inferred from logs and symptoms. After the fix the flicker was confirmed
to be less; that the delay is gone wasn't confirmed.

## 6. Performance and interference

### 6.1 Measurements

`GhostPen.exe --bench` moves the pen nonstop with simulated tilt and pressure for 8 seconds and writes the
result to the log (the first 2 seconds are warm-up and excluded). It's the worst case: the pen never rests.

| Condition | CPU (of one core) |
|---|---|
| Pen not on the tablet | Close to 0% (wakes every 250 ms only to check) |
| Pen size 2×, current approach (solid silhouette) | About 7.5%, 59.9 fps, max frame gap 18–19 ms |
| Pen size 2×, old WPF approach | About 15%, max frame gap 47 ms |
| 0.2.0, default settings (pen size 1.3×), 2026-12-14 | 3.7–4.2%, 60 fps (three runs). Under 1% waiting in the tray, about 110 MB of memory |
| PEN TRACE on, pen size 1.0×, 2026-12-17 (`--bench` then also moves the pen round a circle at about 800 px/s, so the line is always there) | 5.5–9.7% (four runs), against 5.2–7.0% with it off (three runs): about 1 point more, within the noise |

Measured on: Ryzen 9 5900X (12 cores, 24 threads), 64 GB RAM, RTX 3070 Ti, 2560 × 1440 at 60 Hz, Windows 11
Pro. The README's Performance section uses these numbers; if you change drawing, measure again and update
both.

Results vary by a few percentage points between runs. Running with `--stats` logs, once a second during real
use: frames per second, redraws, max frame gap, pen reports and tilt changes, then one line per device that
sent pen reports (reports, how many said "in range", raw tilt range). **For stutter or lag, measure
with this first instead of guessing** (it tells input problems from drawing problems right away).

### 6.2 Principles

- With no pen, the window hides and the drawing thread sleeps. The input thread wakes it when a pen appears.
- Redraw only when the pen's shape actually changes (tilt threshold 0.02°). Otherwise reuse the buffer and
  only move the window. Fading uses whole-window alpha, not redraws.
- Process priority is normal. It used to be `BelowNormal`, but when the drawing app was busy the overlay's
  frames got pushed back and stuttered more; the per-frame work is now small, so there's no reason to lower it.
- Topmost is re-asserted once a second. Doing it every frame fights other programs' menus and tooltips.

> Guideline: for any change that might affect performance, run `--bench` before and after and compare. Watch
> out for measurement overhead inside the benchmark, such as calling `Process.GetCurrentProcess()` every frame
> (it happened once).

### 6.3 Known limits

- Over exclusive full-screen programs, the topmost window can add one frame of display latency.
- Drawing is on the CPU (SkiaSharp raster). After moving from GDI+, `--bench`: 60 fps, 3.6–5.2% of one core
  (4.2–5.2% before). Going lower would need GPU composition, which isn't worth it at this cost.

## 7. Settings

Saved in `settings.json` next to the exe (on macOS in `~/Library/Application Support/Ghost Pen`); changes in
the settings window apply immediately and are saved within 0.4 s.

| Key | Default | Meaning |
|---|---|---|
| `Opacity` | 0.93 | Opacity of the whole pen |
| `Scale` | 1.3 | Pen size multiplier (base length 300 DIP) |
| `CameraElevation` | 80 | View angle (degrees) |
| `Smoothness` | 0.8 | Tilt smoothing (0–1). Closer to 1 is smoother and slower; 0 applies raw tilt immediately. (The old `Smoothing` went the other way; renamed and reversed on 2026-12-14.) The tablet sends tilt in whole degrees and 1° is about 10 px at the end of the pen, so following it raw looks choppy. A speed-adaptive (1 euro) filter is used: strong smoothing when tilting slowly, weak when fast. Min cutoff = 0.4 × 75^(1−value) Hz (0.4 Hz at 1, near 30 Hz at 0), speed coefficient = 0.04 + 0.26 × (1−value). Redraw threshold 0.02° |
| `HoverLift` | 0 | How high the pen lifts while hovering. 0 keeps it on the surface. (Its slider was removed from the window, per the design.) |
| `HoldMs` | 60 | How long to keep the pen after the proximity signal drops. 50–500 ms |
| `PredictionMs` | 3 | Cursor prediction time (0–10 ms, "Cursor prediction time" in the window). Drawn position = cursor position + cursor velocity × this. Raise it if the pen trails the cursor; too high overshoots when stopping. Old name `LeadMs` (0–40) |
| `AlwaysShow` | false | Keep showing the pen when it leaves the tablet (even while using the mouse). Disables idle sleep |
| `ShowShadow` | true | Shadow |
| `ShowPressureRing` | false | Pressure ring |
| `ShowTrace` | false | PEN TRACE: a yellow line along the tip's path, each part kept 0.5 s (Windows; see section 4) |
| `FlipTiltX`, `FlipTiltY` | false | Reverse tilt |
| `PenStyle` | `digital` | `digital`, `sharp` (3D) or `flat` (2D); RESET sets it back |
| `Startup` | `none` | At sign-in: `none`, `settings` (open the window), `tray` (start in the tray) |
| `ColorTheme` | `dark` | `dark` or `light`: colors of the settings window and the tray icon |
| `ToggleShortcut` | `Ctrl+Shift+Alt+P` | System-wide shortcut that shows or hides the pen; `""` = none. Modifiers `Ctrl`, `Shift`, `Alt`, `Meta` (Win / Cmd) plus a letter, digit or F1–F12 |
| `CheckUpdates` | true | Check GitHub for a newer release |
| `LogPerformance` | false | Same as `--stats`: log performance once a second |
| (removed) `TiltOffsetX/Y` | - | Upright calibration. Removed on 2026-12-14 together with the Calibrate button. The window only shows the live pen tilt |

RESET (in the ☰ menu) restores the main page's values only; the Advanced and Shortcuts settings are kept.
Hiding the pen with the shortcut (`Settings.PenHidden`) is not saved: the pen is shown again after a restart.

> A motion trail feature (faded copies of the pen along its path) was built and then removed completely at
> the author's request (commits 3529083–73e5e88). Don't add it back. PEN TRACE (`ShowTrace`, a thin line, no
> pen copies) is a separate feature the author asked for on 2026-12-17.

The defaults are the values the author actually used day to day, adopted on 2026-12-14.

There was a report that a standing pen looks tilted. Two possible causes: (1) below a 90° view angle, a
vertical pen is drawn as a bar reaching up the screen (intended; at 90° it's a dot). (2) The tablet reports a
non-zero tilt when the pen is vertical (check the live tilt in the settings window). Which one it was wasn't
confirmed.

Closing the settings window (X, Alt+F4, Esc) doesn't quit; it hides to the tray and leaves the taskbar.
Quit from the ☰ menu or by right-clicking the tray icon → Quit.

Only one Ghost Pen runs per Windows session (`Services/SingleInstance.cs`, since 0.2.3): the first start holds
the mutex `Local\GhostPen.Running` for its whole life and waits on the event `Local\GhostPen.ShowSettings`.
A later start (any copy of the exe) sets the event, which makes the running copy show its settings window,
writes one line to the log and exits before `Log.Reset()`, so the running copy's log is kept. A `--tray`
start (sign-in) only exits. Developer runs (`--snapshot`, `--uisnapshot`, `--bench`, `--export-icon`) skip
the check, so they work next to an installed copy. Before this, a user who closed the window and started the
exe again got a second copy and two pens.

## 8. Code map

Start with [CONTRIBUTING.md](../CONTRIBUTING.md) for a guided tour. Everything is in the `GhostPen` folder:

| File | Role |
|---|---|
| `Program.cs` | Entry point, command-line flags, Avalonia app, tray icon and menu, the show / hide shortcut, which overlay to start |
| `Settings.cs` | All settings, loading and saving `settings.json` |
| `Os.cs` | Windows or macOS, and the folder for settings and the log |
| `Log.cs` | `ghost-pen.log` |
| `Input/PenState.cs` | The latest pen state (tilt, pressure, contact, ...) shared by input and drawing |
| `Input/PenInput.cs` | Input thread, Raw Input registration, finding devices |
| `Input/PenInput.Reports.cs` | Decoding reports: Wacom vendor report and standard HID digitizer. **Start here to support another tablet** |
| `Input/TabletInfo.cs` | The connected tablet's name |
| `Input/PenPosition.cs` | The pen's screen position from its own reports, for apps where the cursor doesn't follow the pen |
| `Input/PenPosition.Wacom.cs` | The same for Wacom's own reports: tablet area from Wacom's Wintab driver, screen area picked by the cursor |
| `Drawing/PenPainter.cs` | Draws the pen with SkiaSharp. Platform-independent: the overlay and the preview share it |
| `Drawing/PenShape.cs` | One object per pen style: the 3D outline (DIGITAL, SHARP) or the 2D one (FLAT), from `Assets/pen*.svg` |
| `Overlay/PenMotion.cs` | Smoothing filter, pressure, hover lift and fade; shared by both overlays |
| `Overlay/Overlay.cs` | Windows overlay: layered window, drawing thread, cursor prediction, `--snapshot` |
| `Overlay/PenTrace.cs` | PEN TRACE (Windows): the yellow line along the tip's path, in its own layered window |
| `Overlay/WindowOverlay.cs` | macOS overlay (and Windows with `GHOSTPEN_WINDOW_OVERLAY=1`): a transparent Avalonia window that follows the cursor |
| `Overlay/Bench.cs` | `--bench` |
| `Mac/MacPenInput.cs` | macOS: pen data from `NSEvent` monitors |
| `Mac/MacNative.cs` | macOS: the AppKit calls, through the Objective-C runtime |
| `Mac/Info.plist` | macOS: the app bundle's Info.plist (version filled in by `scripts/package-macos.sh`) |
| `Overlay/Stats.cs` | `--stats` and the Log performance option |
| `Services/UpdateChecker.cs` | Checks GitHub for a newer release |
| `Services/StartupEntry.cs` | Start at sign-in (Windows Run key, macOS launch agent) |
| `Services/Hotkey.cs` | `KeyCombo` (a shortcut, parsing and display) and `GlobalHotkey` (registering it with the system) |
| `Services/Shell.cs` | Opens links, files and folders |
| `Services/ProblemReport.cs` | ☰ → REPORT A PROBLEM: the prefilled bug report |
| `Services/SingleInstance.cs` | One Ghost Pen at a time: a second start shows the running copy's settings window and exits |
| `Ui/Ui.cs` | Colors, fonts, icons and text styles of the settings window |
| `Ui/SettingsWindow.cs` | The window, page switching, header, ☰ menu, update button |
| `Ui/SettingsWindow.Main.cs`, `.Shortcuts.cs`, `.Advanced.cs`, `.About.cs` | One file per page |
| `Ui/SettingsWindow.PenStyle.cs` | The pen style select under the preview and its list |
| `Ui/SettingsWindow.Parts.cs` | Shared building blocks: sections, sliders, chips, buttons |
| `Ui/SettingsWindow.Snapshot.cs` | `--uisnapshot` |
| `Ui/NumberInput.cs`, `Ui/LineSlider.cs` | The slider's number box and track |
| `Ui/AppIcon.cs` | App icon for the tray, window and exe |

`PenState` is written by the input thread and read by the UI thread. Fields are read individually without
locks, so be careful when adding logic that needs several fields from the same moment.

## 9. Repository rules

- Commits go straight to `main`.
- Everything in the repo is in English: UI strings, code comments, docs.
- Don't commit `bin/`, `obj/`, `dist/`, `publish/`, `out/`, `smoke/` or `*.log`. `settings.json` and the log
  are created next to the exe.
- `AGENTS.md` sums up these rules and the main decisions for AI coding assistants (`CLAUDE.md` loads it for
  Claude Code). When a rule here changes, change it there too.
- **Every release is recorded.** Before releasing, add the version's section to `CHANGELOG.md` (new,
  changed, for developers, what was checked), including everything committed since the last release, and
  use the same text for the GitHub release notes.
- Releases: bump `<Version>` in the csproj, then attach to a GitHub release tagged like `v0.2.1` (the update
  check compares that tag with the exe's `<Version>`):
  - Windows: the self-contained single exe from the `dotnet publish` command in the README, renamed
    `GhostPen-<version>-win-x64.exe`.
  - macOS: run the **macOS alpha build** workflow with `release_tag` set; it attaches
    `GhostPen-<version>-macos-arm64-alpha-untested.zip` and the `x64` one. Keep the alpha warning in the
    release notes until someone has tested it on a real Mac.
  SkiaSharp and HarfBuzz native DLLs are packed into the exe and extracted on first run
  (`IncludeNativeLibrariesForSelfExtract`). The `libSkiaSharp.pdb` etc. that publish also writes (about
  100 MB) are for debugging and can be deleted.

## 10. Ideas for next

- Decode the eraser and side buttons (3.2)
- Confirm the tilt direction matches the hand; check perceived lag and jitter
- Check multiple monitors with different scale factors
- Confirm that start with Windows really starts at sign-in
- A GPU renderer if the load ever needs to go down further (6.3)

## 11. Settings window

- Follows the Figma design "Settings window / Mono dark" and its light copies "Light / ..."
  (`Ui/SettingsWindow*.cs`). The design is changed in Figma first and then ported to the app.
- Window: width 900, padding 24 top/bottom and 30 left/right, corner radius 8, a borderless transparent
  Avalonia window (`WindowDecorations.None`, `TransparencyLevelHint = Transparent`). Left column 360 (PREVIEW,
  PEN STATUS), gap 40, right column 438 (sliders, DISPLAY). 1 px horizontal rules between sections.
- Colors: background #141414, text #F4F4F4, lines #333333, dim text #7A7A7A (min/max labels and ⓘ icons
  only), window border #262626, error #E8544A. Light (Advanced → COLOR THEME): #F4F4F4, #141414, #CCCCCC,
  #858585, #D9D9D9; menu shadow 16 % black instead of 60 %. In Figma these are the Dark and Light modes of the
  variable collection "Settings UI / Mono". `Ui.SetTheme` swaps the brushes and the window builds its page
  again, so code reads `Ui.Bg` and the rest when building and never keeps them. The preview pen keeps its
  colors in both themes, like the real overlay.
- Type: SUIT 12 (labels), 13 (buttons, status values), 16 (window title). Numbers in JetBrains Mono 13,
  ranges 11. Fonts aren't bundled (without them Windows falls back to Segoe UI and Consolas). Figma's +4%
  letter spacing maps to `TextBlock.LetterSpacing`, line height to `LineHeight`.
- Sliders: 1 px track and 12 px thumb, a number field on the right (86 px), min and max below the track. The
  number field gets a border and accepts input after a double-click. Enter or clicking outside applies, Esc
  cancels, ↑↓ step once (Shift: 10 steps). Out-of-range values are clamped and the border flashes red for
  0.7 s.
- PREVIEW: drawn with the same function as the overlay (`PenPainter.Paint`, Skia drawing straight into
  `WriteableBitmap` memory), so it matches the real pen. Length 150 × pen size (max 230 px). When the pen
  signal drops (after the hold time), it returns to a resting pose of X 20°, Y −10°. About 30 fps, redrawn only
  when values change.
- PEN STATUS, right side: the connected tablet's name (HID product string, `TabletInfo.Find`). Looks at the
  device that last sent pen data, then any Wacom digitizer, then a digitizer from a known tablet maker (by USB
  vendor id), then any pen digitizer; otherwise NO CONNECTION. When the pen data comes from a virtual pen
  device (VMulti `00FF:BACC`, e.g. OpenTabletDriver), its own name is never shown (issue #4 showed a long
  uninstalled driver's name): the real tablet is, or "Virtual pen". Checked every 2 seconds.
- Drag the window by any empty spot that isn't a control. Close (X) and Esc hide to the tray, ─ minimizes.
- `--uisnapshot <png>`: shows the settings window at the top right for about 1.5 s with live updates, saves a
  PNG and exits. Diagnostic environment variables: `GHOSTPEN_FAKEPEN=1` (a fake pen hovers with changing
  tilt), `GHOSTPEN_RESET=1` (rebuild as RESET does), `GHOSTPEN_WITHOVERLAY=1` (run the overlay too),
  `GHOSTPEN_DEBUG=1` (log preview rendering), `GHOSTPEN_PAGE=shortcuts|recording|advanced|about|menu|penstyle` (open
  that page or the menu; `recording` is the Shortcuts page waiting for keys), `GHOSTPEN_FAKE_VERSION=0.0.9` (pretend to be an old version so the UPDATE button appears).
- Problems met (in the WPF days; the Avalonia version guards against them the same way): the preview
  disappeared after RESET (a new Image wasn't reconnected to the bitmap). Window dragging didn't work (a
  ScrollViewer ate the mouse press). So dragging is handled in the tunneling PointerPressed phase, skipping
  any control with a Cursor set (all interactive elements), then `BeginMoveDrag`.
- Avalonia notes: a class named `Theme` collides with the `StyledElement.Theme` property, hence `Ui`. The
  Fluent TextBox draws a background and border on hover and focus, so the `TextControl*` resources are
  overridden with transparent. Check Avalonia APIs against the XML docs of the installed 12.2.1 package, not
  memory (it differs from 11: for example `SystemDecorations` became `WindowDecorations`, and there's no
  `FocusManager.ClearFocus`).
- Editing source files with `Get-Content`/`Set-Content` in Windows PowerShell 5.1 corrupts non-ASCII
  characters such as `°`. Use tools that read and write UTF-8.

## 12. App icon

- `GhostPen/Assets/icon.png` (257 × 257, a light gray pen on a dark gradient rounded square) is the exe,
  tray and window icon. There's also a variant for light backgrounds that isn't used yet.
- It started as an SVG drawn by a small SVG parser in the app; when it switched to PNG the parser and
  `icon.svg` were removed (they're in commit 0a63050).
- The tray and window icons scale the PNG down with mipmapped linear sampling, so large reductions don't get
  jagged.
- The exe icon can't be generated at build time, so `Assets/icon.ico` is committed. If the PNG changes,
  rebuild it: run the built exe with `--export-icon GhostPen/Assets/icon.ico`, then build again. The .ico
  holds 32-bit BMP frames for 16–128 px and a PNG frame for 256 px (some programs can't read PNG frames at
  small sizes).

## 13. Menu, Advanced and About, update check (0.2.0)

- The ☰ menu (RESET, ADVANCED, ABOUT, QUIT) and the Advanced and About pages follow the Figma design. The
  menu isn't a popup window; it's drawn on a top layer inside the settings window (`_overlay`). Clicking
  outside closes it, and Esc closes the menu, then the sub-page, then hides the window. Sub-pages keep the
  main page's height (`_mainHeight`).
- Update check (`UpdateChecker`): when enabled, 5 seconds after start and every 24 hours it reads only
  `tag_name` from `api.github.com/repos/iretional/ghost-pen/releases/latest` and compares it with the exe's
  version (csproj `<Version>`). If it's newer, an `UPDATE x.y.z` button appears in the main header and on
  About, opening releases/latest in the browser. Failures are silent apart from a log line.
- Start with Windows (`StartupEntry`): the "Ghost Pen" value under
  `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. OPEN SETTINGS writes just the exe path; RUN IN TRAY
  adds `--tray` to start without the window. It's rewritten with the current exe path every time the app
  starts, so it follows the exe if it moves. DO NOTHING deletes the value. Starting at sign-in hasn't been
  tested yet. On macOS the same choice writes `~/Library/LaunchAgents/io.github.iretional.ghostpen.plist`
  (untested).
- About's FONTS text differs from Figma because the app doesn't bundle fonts: "SUIT and JetBrains Mono (both
  SIL OFL 1.1) when installed; otherwise Segoe UI and Consolas."

## 14. REPORT A PROBLEM (0.2.1)

- ☰ → REPORT A PROBLEM (under ADVANCED; it was on About until the design moved it) opens the bug report form (`issues/new?template=bug_report.yml`) with fields
  filled through the link: `tablet` (tablet name), `version` (Ghost Pen version and OS) and `log` (a summary:
  version, OS, .NET, display, tablet, pen report count, then `ghost-pen.log`). These query names are the
  field `id`s in `.github/ISSUE_TEMPLATE/bug_report.yml`; rename one and the prefill silently stops working.
- The log in the link is cut to 4,000 characters (keeping the start, where the device list is, and the end),
  because long links break. The full text is also copied to the clipboard.
- The app sends nothing itself. The form opens in the browser and the user reviews it before submitting.

## 15. Shortcuts page and tray icon (0.2.1)

- Designed in Figma first ("Settings window / SHORTCUTS", "SHORTCUTS (recording)", component
  "Mono / Shortcut row"), then ported. There is one shortcut on purpose: SHOW / HIDE PEN.
- `GlobalHotkey` (`Services/Hotkey.cs`) registers it with the system so it works while another app has the
  keyboard. Windows: `RegisterHotKey` on a small thread with its own message queue (`MOD_NOREPEAT`, so holding
  the keys toggles once). macOS: Carbon `RegisterEventHotKey`, which needs no Accessibility permission.
  `Set` returns false when the system refuses (normally because another app has the keys); then the old
  shortcut stays and the page shows why.
- Recording: clicking the keys unregisters the current shortcut first (otherwise pressing it again would fire
  it instead of reaching the window), then the window's tunneling KeyDown handler takes the next combination.
  A letter or digit needs Ctrl, Alt or Win/Cmd, so plain typing can never trigger it; F1–F12 may be used
  alone. Esc cancels, Backspace clears, leaving the page or the window losing focus cancels.
- The shortcut flips `Settings.PenHidden`, which `PenMotion` treats like "don't show" (the pen fades out the
  normal way). It isn't saved.
- Checked on Windows: registration (another process can no longer register the same keys) and the toggle
  (by posting `WM_HOTKEY` to the hotkey thread). Real key presses couldn't be sent from the test shell, so
  pressing the keys by hand is still to be confirmed.
- Tray icon: the light one is `Assets/icon.png` with red, green and blue inverted (`AppIcon.Render(light:
  true)`), so no second image is needed. It now follows COLOR THEME (Advanced) instead of its own
  TRAY ICON setting; that setting's AUTO (follow the system) is gone.

## 16. macOS alpha (0.2.1)

Nobody has run this with a tablet on a real Mac. What's below is from Apple's documentation, not
measurement; treat every point as a guess until a tester's log confirms it.

- **Input** (`Mac/MacPenInput.cs`): `NSEvent` global and local monitors for mouse events (1–7, 25–27),
  `tabletPoint` (23) and `tabletProximity` (24). A global monitor gets copies of events sent to other apps
  and can't change or block them, so pen input in drawing apps is untouched; Apple says only key events need
  Accessibility permission. Tablet data also arrives as mouse events with subtype 1 (tablet point) or 2
  (tablet proximity); `subtype` is only asked of mouse events, because asking other events throws an
  Objective-C exception, which would crash the app from inside a callback.
- `tilt` is −1..1 per axis; −x is left, −y is toward the top (Apple). It's converted with an assumed 60° at
  1.0, and y is flipped so + leans toward the user like on Windows. Both are unverified: FLIP L/R and FLIP F/B
  fix a wrong direction, the 60° may need changing. `pressure` 0..1. Proximity gives `pointingDeviceType`
  (3 = eraser) and `vendorID` (0x056A = Wacom); the tablet's name comes from that, since there is no HID
  product string here. The first 40 events are logged with raw values.
- macOS only sends events while the pen moves, so a pause in reports doesn't mean the pen left.
  `PenState.EventsOnlyOnMove` makes "live" depend on proximity only. If a driver never sends proximity
  events, the pen would stay visible after leaving; check the log for `mac proximity` lines.
- **Overlay** (`Overlay/WindowOverlay.cs`): a borderless, transparent Avalonia window with the pen drawn
  through `ICustomDrawOperation` and the Skia lease, by the same `PenPainter`. After it opens, the NSWindow
  gets `ignoresMouseEvents`, level 1000 (screen saver, above menus and the Dock), no shadow and
  `canJoinAllSpaces | stationary | ignoresCycle | fullScreenAuxiliary`. It's moved with `setFrameOrigin:` to
  `NSEvent.mouseLocation` (bottom-left origin, points), shown with `orderFrontRegardless` (never activates)
  and hidden with `orderOut:`. One step per screen refresh (`RequestAnimationFrame`) while the pen shows, a
  50 ms timer otherwise. On Windows (`GHOSTPEN_WINDOW_OVERLAY=1`) `--bench` measured 60 fps at about 10% of
  one core, versus 3.4% for the layered window, because the whole window is redrawn each frame.
- **AppKit from C#** (`Mac/MacNative.cs`): `objc_msgSend` with typed P/Invoke signatures; blocks for the
  monitors are built by hand as global blocks (`_NSConcreteGlobalBlock`, flag `BLOCK_IS_GLOBAL`) whose
  invoke pointer is an `UnmanagedCallersOnly` function. Methods returning a 16-bit value (`subtype`) are
  read as `short`, because the upper register bits aren't defined.
- **Packaging** (`scripts/package-macos.sh`, run by `.github/workflows/macos.yml` on `macos-latest`): a
  plain self-contained publish into `Ghost Pen.app/Contents/MacOS` (not single-file, so `codesign` signs
  each native library), Info.plist from `Mac/Info.plist`, an `.icns` made with `sips` and `iconutil`, an ad
  hoc signature (Apple Silicon refuses unsigned code) and a zip made with `ditto`. Not notarized: users have
  to allow it once in Privacy & Security. `scripts/smoke-macos.sh` then starts the arm64 app without a tablet:
  `--snapshot`, `--uisnapshot` (main and About), `--bench`, and a 12-second tray run that checks the log for
  the event monitors, the overlay window and the shortcut.
- First smoke test (0.2.1, GitHub `macos-15-intel`, no tablet): every check passed (pen snapshot, settings
  and About pages at 900 × 909, event monitors "global ok, local ok", NSWindow handle found, shortcut
  registered, no exceptions). `--bench`: 29.8 fps at 49% of one core, on a virtual Mac with software
  rendering, so not a real measurement. The Apple Silicon runner was too busy to start (the job waited 15
  minutes and was cancelled), so the arm64 app has been built and signed but never started. The workflow's
  `runner` input picks the machine (`macos-latest` is Apple Silicon, `macos-15-intel` is Intel).
- Settings and the log live in `~/Library/Application Support/Ghost Pen`, because writing inside the app
  bundle would break its signature.
- Open questions for testers: degrees per tilt unit and direction, whether hovering sends tilt and
  proximity, whether macOS asks for Input Monitoring, how the pen keeps up with the cursor, Retina and
  multiple displays, full-screen apps.
