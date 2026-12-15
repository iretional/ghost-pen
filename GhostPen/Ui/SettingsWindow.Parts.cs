using System.Globalization;
using System;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Immutable;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia;

namespace GhostPen;

/// <summary>Building blocks shared by the pages: sections, buttons, title rows, sliders and chips.</summary>
sealed partial class SettingsWindow
{
    /// <summary>A settings group: 24 px above, 28 px below, optional hairline on top; children <paramref name="gap"/> apart.</summary>
    static StackPanel Section(Panel parent, double gap, bool top)
    {
        var g = new StackPanel { Tag = gap };
        parent.Children.Add(Ui.Hairline(g, top: top, padding: new Thickness(0, 24, 0, 28)));
        return g;
    }

    static void AddSpaced(StackPanel parent, Control child)
    {
        if (parent.Children.Count > 0) child.Margin = new Thickness(child.Margin.Left, (double)(parent.Tag ?? 0.0), child.Margin.Right, child.Margin.Bottom);
        parent.Children.Add(child);
    }

    static Control Clickable(Border b, Action click)
    {
        b.PointerPressed += (_, e) => e.Handled = true;
        b.PointerReleased += (_, e) => { e.Handled = true; if (b.IsPointerOver) click(); };
        return b;
    }

    static Control WindowButton((string, string?) icon, Action click) =>
        Clickable(new Border { Background = Brushes.Transparent, Cursor = Ui.Hand, Child = Ui.Icon(icon, Ui.Ink, 18, 1.35), VerticalAlignment = VerticalAlignment.Center }, click);

    static Control SolidButton(string label, Action click) =>
        Clickable(new Border
        {
            Background = Ui.Ink, Padding = new Thickness(18, 9, 18, 9), Cursor = Ui.Hand,
            Child = Ui.Button(label, Ui.Bg), VerticalAlignment = VerticalAlignment.Center,
        }, click);

    // ---- rows -------------------------------------------------------------------------------

    static Control TitleRow((string, string?) icon, string label, string tip)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        row.Children.Add(Ui.Icon(icon, Ui.Ink));
        var t = Ui.Label(label); t.Margin = new Thickness(10, 0, 10, 0);
        row.Children.Add(t);
        row.Children.Add(Info(tip));
        return row;
    }

    static Control Info(string tip)
    {
        var icon = new Panel { Width = 16, Height = 16, Background = Brushes.Transparent, Cursor = Ui.Help, VerticalAlignment = VerticalAlignment.Center };
        var ring = new Path { Data = Geometry.Parse("M1.3,8 A6.7,6.7 0 1 0 14.7,8 A6.7,6.7 0 1 0 1.3,8 Z"), Stroke = Ui.Muted, StrokeThickness = 1.37 };
        var bar = new Path { Data = Geometry.Parse("M8,7.1 V11.2"), Stroke = Ui.Muted, StrokeThickness = 1.49, StrokeLineCap = PenLineCap.Square };
        var dot = new Ellipse { Width = 1.8, Height = 1.8, Fill = Ui.Muted, Margin = new Thickness(7.1, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        icon.Children.Add(ring); icon.Children.Add(bar); icon.Children.Add(dot);
        icon.PointerPressed += (_, e) => e.Handled = true;
        icon.PointerEntered += (_, _) => { ring.Stroke = bar.Stroke = dot.Fill = Ui.Ink; };
        icon.PointerExited += (_, _) => { ring.Stroke = bar.Stroke = dot.Fill = Ui.Muted; };

        var text = new TextBlock
        {
            Text = tip, FontFamily = Ui.Sans, FontSize = 12, FontWeight = FontWeight.Medium, Foreground = Ui.Bg, // Mono/Tooltip
            TextWrapping = TextWrapping.Wrap, MaxWidth = 276, LineHeight = 18,
        };
        var tt = new ToolTip
        {
            Content = new Border { Background = Ui.Ink, CornerRadius = new CornerRadius(2), Padding = new Thickness(12, 10, 12, 10), Child = text },
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), MaxWidth = 400,
        };
        ToolTip.SetTip(icon, tt);
        ToolTip.SetPlacement(icon, PlacementMode.Top);
        ToolTip.SetVerticalOffset(icon, -8);
        ToolTip.SetShowDelay(icon, 0);
        return icon;
    }

    void Slider(StackPanel group, (string, string?) icon, string label, string tip, double min, double max, double step, double value,
        Action<double> set, Func<double, string> show, Func<double, string> edit, Func<double, string>? rangeFmt = null) =>
        AddSpaced(group, SliderItem(icon, label, tip, min, max, step, value, set, show, edit, rangeFmt));

    /// <summary>Title row (with <paramref name="titleRight"/> at its right end), rail and number box, and the range under them.</summary>
    static Control SliderItem((string, string?) icon, string label, string tip, double min, double max, double step, double value,
        Action<double> set, Func<double, string> show, Func<double, string> edit, Func<double, string>? rangeFmt = null, Control? titleRight = null)
    {
        var item = new StackPanel();
        var title = TitleRow(icon, label, tip);
        if (titleRight == null) item.Children.Add(title);
        else
        {
            var d = new DockPanel();
            DockPanel.SetDock(titleRight, Dock.Right);
            d.Children.Add(titleRight); d.Children.Add(title);
            item.Children.Add(d);
        }

        // Track row: rail on the left, number box on the right, 8 px apart.
        var row = new Grid { Margin = new Thickness(0, 8, 0, 0), ColumnDefinitions = new ColumnDefinitions("*,8,Auto") };
        var rail = new LineSlider(min, max, value);
        var input = new NumberInput(min, max, step, value, show, edit);
        Grid.SetColumn(input, 2);
        row.Children.Add(rail); row.Children.Add(input);
        rail.ValueChanged += v => { input.Set(v); set(v); Settings.NotifyChanged(); };
        input.Committed += v => { rail.Set(v); set(v); Settings.NotifyChanged(); };
        item.Children.Add(row);

        // Range under the rail (Figma: the range row is 318 wide).
        var range = new DockPanel { Margin = new Thickness(0, 8, 120, 0) };
        rangeFmt ??= show;
        var maxText = Ui.Caption(rangeFmt(max)); DockPanel.SetDock(maxText, Dock.Right);
        range.Children.Add(maxText);
        range.Children.Add(Ui.Caption(rangeFmt(min)));
        item.Children.Add(range);
        return item;
    }

    /// <summary>Figma: Mono / Checkbox. A 14 px box, filled with a check mark when on, and its label 8 px to the right.</summary>
    static Control Checkbox(string label, bool on, Action<bool> set)
    {
        var box = new Border
        {
            Width = 14, Height = 14, BorderBrush = Ui.Ink, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center,
            Background = on ? Ui.Ink : Brushes.Transparent,
            Child = on ? new Path { Data = Geometry.Parse("M2.6,6.2 L4.9,8.5 L9.4,3.7"), Stroke = Ui.Bg, StrokeThickness = 1.5, StrokeJoin = PenLineJoin.Round } : null,
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(box); row.Children.Add(Ui.Label(label));
        var hit = new Border { Child = row, Background = Brushes.Transparent, Cursor = Ui.Hand, VerticalAlignment = VerticalAlignment.Center };
        return Clickable(hit, () => set(!on));
    }

    /// <summary>Figma: Mono / Toggle chip. Returns the box and a painter for the on/off look.</summary>
    static (Border Box, Action<bool> Paint) ChipBox(string label)
    {
        var text = Ui.Label(label);
        var b = new Border { Padding = new Thickness(16, 10, 16, 10), Margin = new Thickness(0, 0, 10, 10), Cursor = Ui.Hand, Child = text, BorderThickness = new Thickness(1) };
        void Paint(bool on)
        {
            b.Background = on ? Ui.Ink : Brushes.Transparent;
            b.BorderBrush = on ? Ui.Ink : Ui.Line;
            text.Foreground = on ? Ui.Bg : Ui.Ink; text.FontWeight = on ? FontWeight.SemiBold : FontWeight.Medium;
        }
        return (b, Paint);
    }

    static WrapPanel Chips() => new() { Margin = new Thickness(0, 0, -10, -10) };

    static void Chip(WrapPanel parent, string label, bool on, Action<bool> set)
    {
        var (b, paint) = ChipBox(label);
        paint(on);
        Clickable(b, () => { on = !on; paint(on); set(on); Settings.NotifyChanged(); });
        parent.Children.Add(b);
    }

    /// <summary>Chips where exactly one is on.</summary>
    static void Choice(WrapPanel parent, (string Label, string Value)[] options, string current, Action<string> set)
    {
        var painters = new System.Collections.Generic.List<(string Value, Action<bool> Paint)>();
        foreach (var (label, value) in options)
        {
            var (b, paint) = ChipBox(label);
            painters.Add((value, paint));
            Clickable(b, () => { foreach (var p in painters) p.Paint(p.Value == value); set(value); Settings.NotifyChanged(); });
            parent.Children.Add(b);
        }
        foreach (var p in painters) p.Paint(p.Value == current);
    }

    /// <summary>An outlined chip that does something instead of toggling (OPEN LOG, CHECK NOW, ...).</summary>
    static void ActionChip(WrapPanel parent, string label, Action click)
    {
        var (b, paint) = ChipBox(label);
        paint(false);
        b.PointerEntered += (_, _) => b.BorderBrush = Ui.Ink;
        b.PointerExited += (_, _) => b.BorderBrush = Ui.Line;
        Clickable(b, click);
        parent.Children.Add(b);
    }

    /// <summary>Left column of a sub-page: big title and a paragraph, 14 px apart (Figma: "Left").</summary>
    static StackPanel PageIntro(StackPanel left, string title, string text)
    {
        var col = new StackPanel { Tag = 14.0, Margin = new Thickness(0, 24, 0, 0) };
        var t = Ui.Text(title, 28, Ui.Ink, FontWeight.SemiBold); t.LetterSpacing = 0; t.LineHeight = 35;
        col.Children.Add(t);
        AddSpaced(col, Ui.Para(text, Ui.Muted));
        left.Children.Add(col);
        return col;
    }

    static StackPanel TextSection(StackPanel right, string label, string? caption, bool top)
    {
        var sec = Section(right, 14, top);
        AddSpaced(sec, Ui.Label(label));
        if (caption != null) AddSpaced(sec, Ui.Para(caption, Ui.Muted, 18));
        return sec;
    }
}
