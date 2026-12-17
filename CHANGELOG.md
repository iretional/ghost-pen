# Changelog

Every Ghost Pen release, newest first. Each version gets an entry here before it is released, and the same
text goes into its [GitHub release notes](../../releases). The version is `<Version>` in
`GhostPen/GhostPen.csproj`; release tags look like `v0.2.1`.

## 0.2.5 (2026-12-17)

### New

- **Pen trace** (PEN TRACE under DISPLAY, off by default, Windows only). A solid yellow line follows the pen
  tip while the pen is in range, hovering or drawing, and each part of it stays for half a second, so the
  line shrinks from its end. It gets thicker with the pen size. Checked with a simulated pen path and the
  `--bench` run (about 1 point more CPU, within the noise); not yet checked on screen with a tablet.

### For developers

- **AGENTS.md**, a guide for AI coding assistants: where to read first, how to check a change without a
  tablet, the rules (only observe the pen, don't rely on the cursor, keep the per-frame path cheap, English
  only, a public log), which thread does what, and facts the code can't tell. `CLAUDE.md` loads it for
  Claude Code.

## 0.2.4 (2026-12-15)

### New

- **Pen colors.** Two circles at the top right of the preview: FILL (the pen body) above STROKE (its
  outline). Each opens a color picker beside it, with a color field, hue and opacity bars, a HEX field, an
  opacity field in % and a row of presets. DEFAULT puts back the original colors: #2D3036 for the body and
  #F5F5F5 at 86% for the outline.
- **Manual tilting** (the checkbox at the right of VIEW ANGLE, off by default). When it is on, Ghost Pen
  ignores the pen's own tilt and draws the pen at a fixed angle, set with the same slider: 0° and 180° lie
  flat, 90° and 270° stand straight up. The view angle and the fixed angle are kept apart, so turning the
  checkbox on and off changes neither.

### Changed

- VIEW ANGLE no longer says "90° = STRAIGHT DOWN" in its title; its ⓘ explains it.

### Fixed

- **Pen not following the real pen, with the Wacom driver.** Ghost Pen followed the mouse cursor, and over
  apps that take pen input themselves (dragging out of Photoshop, ibis Paint, Chrome) the cursor stops, so
  the drawn pen froze there while its tilt kept changing. Now Ghost Pen reads the pen's position from the
  tablet's own reports, as it already did for tilt and pressure, and places it on screen itself with the
  tablet area from Wacom's driver (read through Wintab without opening a tablet context, so drawing apps keep
  their input). It doesn't go through Windows Ink, and it no longer depends on where apps leave the cursor:
  the cursor is only used to see which monitor the tablet is mapped to, so switching displays with a tablet
  button works too. Checked on a Wacom Intuos Pro M with two monitors, switching between them with a tablet
  button; not yet with Windows Ink turned off in Wacom's settings.

## 0.2.3 (2026-12-15)

### New

- **Light color theme** (☰ → ADVANCED → COLOR THEME): DARK or LIGHT, for the settings window and the tray
  icon. DARK is the default. It replaces TRAY ICON, and with it the AUTO choice that followed the system.

### Fixed

- **Pen stuck over Chrome, Discord, Obsidian and OneNote** ([#4](../../issues/4)). Ghost Pen followed the
  mouse cursor, but Windows doesn't move the cursor for a pen over apps that take pen input themselves. Now,
  when the tablet's reports carry the pen position (tablets without the Wacom driver, and OpenTabletDriver's
  Windows Ink output), Ghost Pen follows that position, placed on screen the way Windows places the pen.
  Wacom tablets with the Wacom driver still follow the cursor. Checked with simulated reports; not yet with
  such a tablet in hand.
- **Wrong tablet name with OpenTabletDriver** ([#4](../../issues/4)). With OpenTabletDriver's Windows Ink
  output, the pen data comes through a virtual pen device, and Ghost Pen showed that device's own name, which
  can be anything. Now it shows the tablet itself, or "Virtual pen" when it can't find one. Tablets from
  VEIKK, Huion, XP-Pen and a few other makers are now recognized by their USB vendor id.
- **Two pens after starting Ghost Pen again.** Closing the window only hides Ghost Pen to the tray, so
  starting it again started a second copy, and each copy drew its own pen. Now the copy that is already
  running shows its settings window, and the new start exits (a sign-in start just exits). Windows only; on
  macOS the system already keeps one copy of the app.

## 0.2.2 (2026-12-15)

### New

- **Pen style** (the select under the preview): DIGITAL is the pen so far. SHARP is a new 3D pen with a
  pencil-like tip. FLAT is drawn in 2D, with no 3D effect: a rectangle body and a triangle tip. The triangle
  keeps its size and turns around the pen tip to follow the pen's direction; tilt only shortens the rectangle.

### For developers

- `PenShape` is now one object per style, read from `Assets/pen.svg`, `pen-sharp.svg` and `pen-flat.svg`
  (all on the same 91.42 × 700.44 artboard). `--snapshot` draws one row per style.

### Checked

- Windows 11 with the Wacom Intuos Pro M: builds without warnings. Pen pictures of all three styles at ten
  tilts (`--snapshot`) and the settings window with the list open (`--uisnapshot`) look right. `--bench`
  runs at 60 fps on about 5-6% of one core with each style (FLAT draws a slightly larger area). Drawing
  with the pen in hand in each style hasn't been checked yet.
- macOS: the same smoke test as 0.2.1, on a GitHub Actions Intel Mac without a tablet. The Apple Silicon
  build has not been started, and pen input on a Mac is untested.

## 0.2.1 (2026-12-15)

### New

- **Show / hide shortcut** (☰ → SHORTCUTS): one system-wide shortcut turns the pen off and on again,
  `Ctrl+Shift+Alt+P` by default. It works while another app has the keyboard and while Ghost Pen sits in
  the tray. Click the keys to record new ones: Esc cancels, Backspace clears the shortcut, and RESET TO
  DEFAULT brings back `Ctrl+Shift+Alt+P`. If another app already uses the keys, the page says so and the old
  shortcut stays. The pen is always shown again after Ghost Pen restarts. While it is hidden, the main page
  shows PEN HIDDEN (SHORTCUT).
- **Tray icon** (☰ → ADVANCED → TRAY ICON): AUTO, DARK or LIGHT. LIGHT is the same icon with dark and light
  swapped, for a light taskbar. AUTO picks it from the system's light or dark mode and follows changes.
- **macOS alpha, untested.** A first Mac build, for Apple Silicon and for Intel Macs. It has never been run
  with a tablet on a real Mac: it was only built and started on one of GitHub's Intel Mac test machines,
  without a tablet. Expect problems, and please report what you see. See the README for how to open it.
- **About → MY WORKS:** a link to the author's portfolio, next to GITHUB.

### Changed

- **REPORT A PROBLEM** moved from About to the ☰ menu, under ADVANCED. It now opens GitHub's bug report form
  with your tablet, Ghost Pen version, OS and log already filled in, and also copies the full report to the
  clipboard (long logs are cut to fit in the link). Nothing is sent until you submit the form yourself.
- The issue forms ask for the OS version instead of the Windows version.

### For developers

- The project is now called GhostPen everywhere (folder, namespace, `GhostPen.sln`), and the code is split
  into folders by job: `Input`, `Drawing`, `Overlay`, `Services`, `Ui`, `Mac`. New:
  [CONTRIBUTING.md](CONTRIBUTING.md), a short tour for first-time contributors.
- One project builds for both systems (target framework `net9.0`, was `net9.0-windows`); `Os.cs` picks the
  platform code at run time.
- Pen smoothing and `--bench` moved out of the Windows overlay (`Overlay/PenMotion.cs`, `Overlay/Bench.cs`),
  so the Windows and Mac overlays share them. `GHOSTPEN_WINDOW_OVERLAY=1` runs the Mac-style overlay on
  Windows.
- The Mac app is built, signed ad hoc and started without a tablet by `.github/workflows/macos.yml`
  (`scripts/package-macos.sh`, `scripts/smoke-macos.sh`).
- Developer notes are in English. README: test videos play inline, and a Performance section with
  0.2.0 measurements.

### Checked

- Windows 11 with the Wacom Intuos Pro M: builds without warnings, settings pages and pen pictures
  (`--uisnapshot`, `--snapshot`), `--bench` at 60 fps on about 3.4% of one core. The shortcut registers and
  toggles the pen; the key press itself was simulated, not typed.
- macOS, on a GitHub Actions Intel Mac without a tablet (`scripts/smoke-macos.sh`): the app starts, draws the
  pen, shows the settings and About pages, installs the pen event monitors, sets up the overlay window and
  registers the shortcut. `--bench` ran at 30 fps on about half a core there, but that machine is a virtual
  Mac without a graphics card, so real Macs should do better; it hasn't been measured on one. The Apple
  Silicon build was made on the same machine and has not been started at all. Pen input is untested.

## 0.2.0 (2026-12-14)

### New

- **Menu (☰)** next to the window buttons: Reset, Advanced, About, Quit.
- **Advanced**
  - **Startup:** do nothing, open the settings, or run quietly in the tray when you sign in to Windows.
  - **Updates:** checks GitHub for a newer version when Ghost Pen starts and once a day. Can be turned off;
    *Check now* is there too.
  - **Diagnostics:** performance log, open the log, open the settings folder.
- **About:** version, update status, your tablet and display, and links (GitHub, report a problem).
- **Update notice:** when a newer release is out, an **UPDATE** button appears next to the menu and opens the
  download page. From 0.2.0 on, you'll see new versions in the app.

The update check only reads the latest release's version number from GitHub. Nothing about you is sent.

## 0.1.0 (2026-12-14)

First public preview: a virtual pen on your screen that follows your tablet pen's tilt, pressure and hover
height. Windows 10/11, 64-bit, one exe with nothing to install. Tested on a Wacom Intuos Pro M (PTH-660)
with Windows 11 and the Wacom driver.
