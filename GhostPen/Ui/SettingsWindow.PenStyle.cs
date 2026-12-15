using System;
using Avalonia.Controls.Shapes;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia;
using SkiaSharp;

namespace GhostPen;

/// <summary>
/// The pen style select under the preview (Figma: Mono / Select): DIGITAL and SHARP are drawn in 3D, FLAT in 2D.
/// The list opens in the menu layer, like the ☰ menu, so a click outside it or Esc closes it.
/// </summary>
sealed partial class SettingsWindow
{
    Border? _penSelect;

    Control PenStyleSelect()
    {
        _penSelect = new Border { Height = 34, BorderThickness = new Thickness(1), Background = Ui.Bg, Cursor = Ui.Hand, Padding = new Thickness(10, 0, 8, 0) };
        PaintPenSelect(false);
        return Clickable(_penSelect, OpenPenStyle);
    }

    /// <summary>The closed field: current style's icon and name, and a chevron (up while the list is open).</summary>
    void PaintPenSelect(bool open)
    {
        if (_penSelect == null) return;
        var shape = PenShape.For(Settings.Current.PenStyle);
        _penSelect.BorderBrush = open ? Ui.Ink : Ui.Line;
        var d = new DockPanel();
        var icon = PenIcon(shape, Ui.Ink);
        icon.Margin = new Thickness(0, 0, 10, 0);
        var chevron = Ui.Icon(open ? Ui.ChevronUp : Ui.ChevronDown, Ui.Ink, 14, 1.35);
        DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(chevron, Dock.Right);
        d.Children.Add(icon); d.Children.Add(chevron); d.Children.Add(Ui.Label(shape.Name));
        _penSelect.Child = d;
    }

    void OpenPenStyle()
    {
        if (_penSelect == null) return;
        var at = _penSelect.TranslatePoint(new Point(0, _penSelect.Bounds.Height), _root) ?? default;
        var rows = new StackPanel();
        foreach (var shape in PenShape.All) rows.Children.Add(PenStyleRow(shape));
        var list = new Border
        {
            Width = _penSelect.Bounds.Width, Background = Ui.Bg, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), Padding = new Thickness(4),
            BoxShadow = BoxShadows.Parse("0 12 32 0 #99000000"), Child = rows,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(at.X, at.Y + 4, 0, 0),
        };
        _overlay.Children.Clear();
        _overlay.Children.Add(list);
        _overlay.IsVisible = true;
        PaintPenSelect(true);
    }

    /// <summary>One option: icon, name, and 3D / 2D on the right. The current style keeps the hover grey.</summary>
    Control PenStyleRow(PenShape shape)
    {
        bool current = shape == PenShape.For(Settings.Current.PenStyle);
        var d = new DockPanel();
        var icon = PenIcon(shape, Ui.Ink);
        icon.Margin = new Thickness(0, 0, 12, 0);
        var kind = Ui.Caption(shape.IsFlat ? "2D" : "3D");
        kind.Margin = new Thickness(12, 0, 0, 0);
        DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(kind, Dock.Right);
        d.Children.Add(icon); d.Children.Add(kind); d.Children.Add(Ui.Label(shape.Name));
        IBrush rest = current ? Ui.Faint : Brushes.Transparent;
        var b = new Border { Height = 34, Padding = new Thickness(8, 0, 10, 0), Background = rest, Cursor = Ui.Hand, Child = d };
        b.PointerEntered += (_, _) => b.Background = Ui.Faint;
        b.PointerExited += (_, _) => b.Background = rest;
        return Clickable(b, () =>
        {
            CloseMenu();
            if (current) return;
            Settings.Current.PenStyle = shape.Id;
            Log.Write("Pen style: " + shape.Name);
            Settings.NotifyChanged();
            PaintPenSelect(false);
        });
    }

    /// <summary>The style's silhouette lying down, tip to the left, in a 44 × 16 box (Figma: Mono / Pen icon / ...).</summary>
    static Control PenIcon(PenShape shape, IBrush brush)
    {
        const double W = 44, H = 16;
        var vb = shape.ViewBox;
        double s = W / vb.Height, h = vb.Width * s;
        Point P(SKPoint p) => new((vb.Bottom - p.Y) * s, (p.X - vb.Left) * s); // SVG (x, y), tip at the bottom -> tip at the left
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.SetFillRule(FillRule.NonZero);
            using var it = shape.Outline.CreateRawIterator();
            var pts = new SKPoint[4];
            bool open = false;
            SKPathVerb verb;
            while ((verb = it.Next(pts)) != SKPathVerb.Done)
            {
                switch (verb)
                {
                    case SKPathVerb.Move: if (open) ctx.EndFigure(true); ctx.BeginFigure(P(pts[0]), true); open = true; break;
                    case SKPathVerb.Line: ctx.LineTo(P(pts[1])); break;
                    case SKPathVerb.Quad: case SKPathVerb.Conic: ctx.QuadraticBezierTo(P(pts[1]), P(pts[2])); break;
                    case SKPathVerb.Cubic: ctx.CubicBezierTo(P(pts[1]), P(pts[2]), P(pts[3])); break;
                    case SKPathVerb.Close: if (open) ctx.EndFigure(true); open = false; break;
                }
            }
            if (open) ctx.EndFigure(true);
        }
        var box = new Panel { Width = W, Height = H, VerticalAlignment = VerticalAlignment.Center };
        box.Children.Add(new Path { Data = geo, Fill = brush, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, Math.Max(0, (H - h) / 2), 0, 0) });
        return box;
    }
}
