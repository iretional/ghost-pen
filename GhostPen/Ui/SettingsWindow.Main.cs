using System.Globalization;
using System;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia;
using SkiaSharp;

namespace GhostPen;

/// <summary>The main page: live preview and pen status on the left, sliders and display toggles on the right.</summary>
sealed partial class SettingsWindow
{
    void BuildMain()
    {
        var s = Settings.Current;
        _panel.Children.Add(Header());

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions($"{LeftW},{Gap},{RightW}") };
        var left = new StackPanel(); var right = new StackPanel();
        Grid.SetColumn(right, 2);
        body.Children.Add(left); body.Children.Add(right);
        _panel.Children.Add(body);

        // ---- left: preview and pen status
        left.Children.Add(PreviewSection());
        left.Children.Add(StatusSection());

        // ---- right: sliders and display options
        var pen = Section(right, 22, top: false);
        Slider(pen, Ui.Opacity, "OPACITY", "How see-through the drawn pen is. Lower lets more of your canvas show through.",
            5, 100, 1, s.Opacity * 100, v => s.Opacity = v / 100, v => $"{v:F0}%", v => $"{v:F0}");
        Slider(pen, Ui.PenSize, "PEN SIZE", "Scales the drawn pen. 1.0X is the base length of 300 px.",
            0.5, 4, 0.1, s.Scale, v => s.Scale = v, v => $"{v:F1}X", v => $"{v:F1}");
        AddSpaced(pen, ViewAngle());

        var track = Section(right, 22, top: true);
        Slider(track, Ui.Smoothness, "SMOOTHNESS", "How much the drawn tilt is smoothed. Closer to 1 is smoother but slower; 0 applies the raw tilt immediately.",
            0, 1, 0.01, s.Smoothness, v => s.Smoothness = v, v => $"{v:F2}", v => $"{v:F2}");
        Slider(track, Ui.HoldTime, "HOLD TIME AFTER SIGNAL LOSS", "Keeps the pen visible this long (50-500 ms) after the signal drops, so it does not flicker at the edge of range.",
            50, 500, 10, s.HoldMs, v => s.HoldMs = v, v => $"{v:F0} MS", v => $"{v:F0}");
        Slider(track, Ui.Prediction, "CURSOR PREDICTION TIME", "Draws the pen where a moving cursor will be this many ms ahead (0-10). Raise it if the pen trails behind.",
            0, 10, 0.1, s.PredictionMs, v => s.PredictionMs = v, v => $"{v:F1} MS", v => $"{v:F1}", v => $"{v:F0} MS");

        var display = Section(right, 14, top: false);
        AddSpaced(display, TitleRow(Ui.Display, "DISPLAY", Os.IsMac ? "Extra marks drawn with the pen, and fixes for tilt that leans the wrong way."
            : "Extra marks drawn with the pen (PEN TRACE: a yellow line along the tip's path for half a second), and fixes for tilt that leans the wrong way."));
        var chips = new WrapPanel { Margin = new Thickness(0, 0, -10, -10) };
        Chip(chips, "ALWAYS SHOW", s.AlwaysShow, v => s.AlwaysShow = v);
        Chip(chips, "SHADOW", s.ShowShadow, v => s.ShowShadow = v);
        Chip(chips, "PRESSURE RING", s.ShowPressureRing, v => s.ShowPressureRing = v);
        if (!Os.IsMac) Chip(chips, "PEN TRACE", s.ShowTrace, v => s.ShowTrace = v); // the Mac overlay can't draw it yet
        Chip(chips, "FLIP L/R", s.FlipTiltX, v => s.FlipTiltX = v);
        Chip(chips, "FLIP F/B", s.FlipTiltY, v => s.FlipTiltY = v);
        AddSpaced(display, chips);
    }

    /// <summary>
    /// VIEW ANGLE, with MANUAL TILTING at the right end of its title. Ticked, the slider sets the fixed angle of the pen
    /// (0-360°) instead of the view angle (20-90°); each keeps its own value, so ticking and unticking changes neither.
    /// </summary>
    Control ViewAngle()
    {
        var s = Settings.Current;
        var host = new Border();
        void Build()
        {
            var box = Checkbox("MANUAL TILTING", s.ManualTilt, on =>
            {
                s.ManualTilt = on;
                Log.Write("Manual tilting: " + (on ? $"on, {s.ManualTiltAngle:F0}°" : "off"));
                Settings.NotifyChanged();
                Build();
            });
            host.Child = s.ManualTilt
                ? SliderItem(Ui.ViewAngle, "VIEW ANGLE", "MANUAL TILTING is on: the pen's own tilt is ignored and the pen is drawn at this angle from the tablet. " +
                    "0° and 180° lie flat, 90° and 270° stand straight up. Untick it to use the pen's tilt and set the view angle again.",
                    0, 360, 1, s.ManualTiltAngle, v => s.ManualTiltAngle = v, v => $"{v:F0}°", v => $"{v:F0}", titleRight: box)
                : SliderItem(Ui.ViewAngle, "VIEW ANGLE", "The angle you look at the tablet from. 90° is straight down, so an upright pen becomes a dot. " +
                    "Tick MANUAL TILTING to ignore the pen's tilt and draw it at a fixed angle instead.",
                    20, 90, 1, s.CameraElevation, v => s.CameraElevation = v, v => $"{v:F0}°", v => $"{v:F0}", titleRight: box);
        }
        Build();
        return host;
    }

    // ---- preview ------------------------------------------------------------------------------

    Control PreviewSection()
    {
        var sec = new StackPanel { Tag = 14.0 };
        sec.Children.Add(TitleRow(Ui.Preview, "PREVIEW", "Live view of the pen as it will be drawn, using your current tilt and settings."));

        var canvas = new Panel { Width = LeftW, Height = CanvasH, ClipToBounds = true, Background = Ui.Bg };
        canvas.Children.Add(new Border { Height = 1, Background = Ui.Faint, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, TipY, 0, 0) });
        canvas.Children.Add(new Border { Width = 1, Background = Ui.Faint, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(LeftW / 2, 0, 0, 0) });
        _preview = new Image { Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        canvas.Children.Add(_preview);
        _previewTilt = Ui.Value("");
        _previewTilt.HorizontalAlignment = HorizontalAlignment.Left; _previewTilt.VerticalAlignment = VerticalAlignment.Bottom;
        _previewTilt.Margin = new Thickness(14, 0, 0, 14);
        canvas.Children.Add(_previewTilt);
        canvas.Children.Add(new Border { BorderBrush = Ui.Line, BorderThickness = new Thickness(1) });
        canvas.Children.Add(PenColors());
        AddSpaced(sec, canvas);
        AddSpaced(sec, PenStyleSelect());
        return new Border { Padding = new Thickness(0, 24, 0, 28), Child = sec };
    }

    /// <summary>Draws the pen with the overlay's own renderer, so the preview matches what appears at the cursor.</summary>
    void RenderPreview(double tx, double ty, double pressure, bool eraser)
    {
        if (_preview == null) return;
        var cfg = Settings.Current;
        double k = RenderScaling;
        int w = (int)Math.Round(LeftW * k), h = (int)Math.Round(CanvasH * k);
        double len = Math.Min(230, 150 * cfg.Scale) * k, scale = len / Overlay.PenLength;
        string key = $"{tx:F2}|{ty:F2}|{pressure:F2}|{eraser}|{cfg.Scale}|{cfg.CameraElevation}|{cfg.ShowShadow}|{cfg.ShowPressureRing}|{cfg.Opacity}|{cfg.PenStyle}|{w}|" +
            $"{cfg.PenFill}|{cfg.PenFillOpacity}|{cfg.PenStroke}|{cfg.PenStrokeOpacity}|{cfg.ManualTilt}|{cfg.ManualTiltAngle}|{cfg.FlipTiltX}|{cfg.FlipTiltY}";
        if (key == _previewKey && _preview.Source == _previewBmp) return;
        _previewKey = key;

        if (_previewBmp == null || _previewBmp.PixelSize.Width != w || _previewBmp.PixelSize.Height != h)
            _previewBmp = new WriteableBitmap(new PixelSize(w, h), new Vector(96 * k, 96 * k), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var fb = _previewBmp.Lock())
        using (var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul), fb.Address, fb.RowBytes))
        {
            surface.Canvas.Clear(SKColors.Transparent);
            PenPainter.Paint(surface.Canvas, w / 2f, (float)(TipY * k), tx, ty, pressure, 0, eraser, cfg, scale, len, k);
            surface.Canvas.Flush();
        }
        // Build() (e.g. after RESET) makes a new Image, so always (re)attach the bitmap; a new Source also redraws it.
        _preview.Source = null;
        _preview.Source = _previewBmp;
        _preview.Opacity = Math.Clamp(cfg.Opacity, 0, 1);
    }

    // ---- pen status ---------------------------------------------------------------------------

    Control StatusSection()
    {
        var box = new StackPanel();

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        _liveDot = new Ellipse { Width = 8, Height = 8, Fill = Ui.Ink, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        _live = Ui.Label("NO CONNECTION");
        DockPanel.SetDock(_live, Dock.Right); DockPanel.SetDock(_liveDot, Dock.Left);
        head.Children.Add(_live); head.Children.Add(_liveDot);
        head.Children.Add(Ui.Text("PEN STATUS", 12, Ui.Ink, FontWeight.Bold));
        box.Children.Add(head);

        _tiltX = StatusRow(box, "TILT X");
        _tiltY = StatusRow(box, "TILT Y");
        _pressure = StatusRow(box, "PRESSURE", bottomPad: 6);
        var meter = new Panel { Height = 2, Margin = new Thickness(0, 0, 0, 12) };
        meter.Children.Add(new Border { Background = Ui.Line });
        _meterFill = new Border { Background = Ui.Ink, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        meter.Children.Add(_meterFill);
        _meter = meter;
        box.Children.Add(meter);
        _contact = StatusRow(box, "CONTACT");
        _hover = StatusRow(box, "HOVER DISTANCE");
        _eraser = StatusRow(box, "ERASER");
        return Ui.Hairline(box, top: true, padding: new Thickness(0, 24, 0, 0));
    }

    static TextBlock StatusRow(StackPanel box, string label, double bottomPad = 10)
    {
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, bottomPad) };
        var value = Ui.Button("-", Ui.Ink);
        DockPanel.SetDock(value, Dock.Right);
        row.Children.Add(value);
        row.Children.Add(Ui.Label(label));
        box.Children.Add(row);
        return value;
    }

    void UpdateLive()
    {
        var p = PenState.Shared;
        var cfg = Settings.Current;
        if (_tiltX == null)
        {
            if (_aboutTablet == null) return;
            if (Environment.TickCount64 >= _nextDeviceCheck)
            {
                _nextDeviceCheck = Environment.TickCount64 + 2000;
                try { _deviceName = TabletInfo.Find(p); } catch { _deviceName = null; }
            }
            _aboutTablet.Text = (_deviceName ?? "Not found").ToUpperInvariant();
            return;
        }
        // Same rule as the overlay: the pen counts as gone once reports stop for the hold time.
        bool live = p.IsLive(Environment.TickCount64, Math.Clamp(cfg.HoldMs, 50, 500));
        // Tablet name on the right of the header; looked up every 2 s (cheap, names are cached).
        if (Environment.TickCount64 >= _nextDeviceCheck)
        {
            _nextDeviceCheck = Environment.TickCount64 + 2000;
            try { _deviceName = TabletInfo.Find(p); } catch (Exception e) { _deviceName = null; Log.Write("Tablet lookup failed: " + e.Message); }
        }
        _live!.Text = Settings.PenHidden ? "PEN HIDDEN (SHORTCUT)" : (_deviceName ?? "No Connection").ToUpperInvariant();
        _liveDot!.Fill = live ? Ui.Ink : Ui.Faint;
        _tiltX.Text = live ? $"{p.TiltX:F0}°" : "-";
        _tiltY!.Text = live ? $"{p.TiltY:F0}°" : "-";
        double pr = live && p.Tip ? p.Pressure : 0;
        _pressure!.Text = $"{pr:F2}";
        if (_meter != null && _meterFill != null) _meterFill.Width = Math.Max(0, _meter.Bounds.Width * pr);
        _contact!.Text = !live ? "OUT OF RANGE" : p.Tip ? "TOUCHING" : "HOVERING";
        _hover!.Text = live && !p.Tip ? $"{p.Hover:F2}" : "0";
        _eraser!.Text = live && p.Eraser ? "ON" : "OFF";

        // Preview: live tilt; back to the default pose as soon as the pen signal is lost. MANUAL TILTING: its fixed angle.
        bool hasTilt = live && p.HasTilt;
        double rx = hasTilt ? p.TiltX : PenPainter.DefaultTiltX, ry = hasTilt ? p.TiltY : PenPainter.DefaultTiltY;
        double tx = cfg.FlipTiltX ? -rx : rx, ty = cfg.FlipTiltY ? -ry : ry;
        _previewTilt!.Text = cfg.ManualTilt ? $"MANUAL {cfg.ManualTiltAngle:F0}°" : $"X {rx:F0}°   Y {ry:F0}°";
        RenderPreview(tx, ty, pr, live && p.Eraser);
    }
}
