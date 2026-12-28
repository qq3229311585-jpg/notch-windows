using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Notch;

/// 颜色、字，和几个小零件，照着 Mac 版来。
public static class Look
{
    public static readonly IBrush Tint = new SolidColorBrush(Color.FromRgb(176, 204, 255));
    public static readonly IBrush White = new SolidColorBrush(Color.FromArgb(245, 255, 255, 255));
    public static readonly IBrush Dim = new SolidColorBrush(Color.FromArgb(160, 255, 255, 255));
    public static readonly IBrush Line = new SolidColorBrush(Color.FromRgb(74, 74, 74));

    public static TextBlock Text(string text, double size = 14, bool bold = false, IBrush? color = null) => new()
    {
        Text = text, FontSize = size, Foreground = color ?? White, TextWrapping = TextWrapping.Wrap,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center,
    };

    /// 只有字的按钮，鼠标放上去变亮。
    public static Control Link(string text, Action action, double size = 13)
    {
        var label = Text(text, size, color: Tint);
        var hit = new Border
        {
            Child = label, Padding = new Thickness(7, 4), CornerRadius = new CornerRadius(6),
            Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand),
        };
        hit.PointerEntered += (_, _) => hit.Background = new SolidColorBrush(Color.FromArgb(34, 255, 255, 255));
        hit.PointerExited += (_, _) => hit.Background = Brushes.Transparent;
        hit.PointerReleased += (_, e) => { e.Handled = true; action(); };
        return hit;
    }

    /// 左边一块、中间占满、右边一块。
    public static Grid Row(Control? left, Control middle, Control? right = null)
    {
        var grid = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 10 };
        Grid.SetColumn(middle, 1);
        if (left is not null) grid.Children.Add(left);
        // 左边没东西时，把那道空隙补回来，标题才顶到头。
        else middle.Margin = new Thickness(-10, 0, 0, 0);
        grid.Children.Add(middle);
        if (right is null) return grid;
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        return grid;
    }

    public static double Ease(double t) => 1 - Math.Pow(1 - Math.Clamp(t, 0, 1), 3);
}

/// 自己会动的画布：没在动就不画，省电。
public abstract class Moving : Control
{
    private TimeSpan? last;
    private bool isAttached;
    protected abstract bool IsMoving { get; }
    protected abstract void Advance(double seconds);

    protected void Wake()
    {
        InvalidateVisual();
        if (last is not null || !isAttached || !IsMoving || TopLevel.GetTopLevel(this) is not { } top) return;
        last = TimeSpan.Zero;
        top.RequestAnimationFrame(Frame);
    }

    private void Frame(TimeSpan now)
    {
        if (!isAttached || !IsMoving || TopLevel.GetTopLevel(this) is not { } top) { last = null; return; }
        if (last is { } before && before > TimeSpan.Zero) Advance(Math.Min((now - before).TotalSeconds, 0.1));
        last = now;
        InvalidateVisual();
        top.RequestAnimationFrame(Frame);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        isAttached = true;
        Wake();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        isAttached = false;
        last = null;
        base.OnDetachedFromVisualTree(e);
    }
}

/// 长方块右下角挂着一个圆圈，勾掉时两个都填满，颜色从圆圈那边推过去。
public sealed class CheckTile : Moving
{
    private static readonly Rect Box = new(0.5, 0.5, 35, 25);
    private double time = -1;

    public CheckTile()
    {
        Width = 43;
        Height = 33;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    protected override bool IsMoving => time is >= 0 and < 0.4;
    protected override void Advance(double seconds) => time += seconds;
    public void Fill() { time = 0; Wake(); }

    public override void Render(DrawingContext c)
    {
        c.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var fill = time < 0 ? 0 : Look.Ease((time - 0.1) / 0.3);
        using (c.PushClip(new RoundedRect(Box, 6)))
            c.FillRectangle(Look.Tint, new Rect(Box.Right - Box.Width * fill, 0, Box.Width * fill, 26));
        c.DrawRectangle(null, new Pen(fill > 0 ? Look.Tint : Look.Line), Box, 6, 6);
        var center = new Point(34, 24);
        c.DrawEllipse(Brushes.Black, null, center, 11, 11);
        c.DrawEllipse(time < 0 ? null : Look.Tint, new Pen(Look.Tint, 2), center, 8, 8);
    }
}

/// 名字，勾掉时一条横线从左往右划过去，两行的先划完第一行。
public sealed class StrikeText : Moving
{
    private readonly string text;
    private double time = -1;

    public StrikeText(string text)
    {
        this.text = text;
        VerticalAlignment = VerticalAlignment.Center;
    }

    protected override bool IsMoving => time is >= 0 and < 0.4;
    protected override void Advance(double seconds) => time += seconds;
    public void Strike() { time = 0; Wake(); }

    private Avalonia.Media.TextFormatting.TextLayout Layout(double width) => new(
        text, new Typeface(this.GetValue(Avalonia.Controls.Documents.TextElement.FontFamilyProperty), weight: FontWeight.SemiBold), 14,
        time < 0 ? Look.White : Look.Dim, textWrapping: TextWrapping.Wrap, maxWidth: width);

    protected override Size MeasureOverride(Size available)
    {
        using var layout = Layout(available.Width);
        return new Size(Math.Ceiling(layout.WidthIncludingTrailingWhitespace), Math.Ceiling(layout.Height));
    }

    public override void Render(DrawingContext c)
    {
        using var layout = Layout(Bounds.Width + 0.5);
        layout.Draw(c, default);
        if (time < 0) return;
        var progress = Look.Ease((time - 0.1) / 0.3) * layout.TextLines.Count;
        double y = 0;
        for (var i = 0; i < layout.TextLines.Count; i++)
        {
            var line = layout.TextLines[i];
            var part = Math.Clamp(progress - i, 0, 1);
            c.FillRectangle(Look.Dim, new Rect(0, y + line.Height * 0.54, line.Width * part, 1));
            y += line.Height;
        }
    }
}

/// 慢慢收完的线。鼠标放上去就停住。
public sealed class FuseLine : Moving
{
    private readonly double length;
    private double left;
    private bool isHeld;
    public event Action? Finished;

    public FuseLine(TimeSpan length)
    {
        this.length = left = length.TotalSeconds;
        Height = 2;
    }

    public bool IsHeld
    {
        get => isHeld;
        set { isHeld = value; Wake(); }
    }

    protected override bool IsMoving => !isHeld && left > 0;

    protected override void Advance(double seconds)
    {
        left -= seconds;
        if (left <= 0) Dispatcher.UIThread.Post(() => Finished?.Invoke());
    }

    public override void Render(DrawingContext c)
    {
        var width = Bounds.Width * Math.Max(left, 0) / length;
        if (width > 0.5) c.DrawRectangle(Look.Tint, null, new Rect(0, 0, width, 2), 1, 1);
    }
}

/// 说话时的声波。Level 是现在的音量，0 到 1。
public sealed class Wave : Moving
{
    private const int Count = 9;
    private double time, shown;
    public double Level { get; set; } = 0.6;

    public Wave() { Width = Count * 6 - 3; Height = 24; }
    protected override bool IsMoving => true;
    protected override void Advance(double seconds)
    {
        time += seconds;
        shown += (Level - shown) * Math.Min(1, seconds * 14);
    }

    public override void Render(DrawingContext c)
    {
        for (var i = 0; i < Count; i++)
        {
            var sway = 0.5 + 0.5 * Math.Sin(time * (7 + i % 3 * 2.3) + i * 1.9);
            var height = 3 + 20 * shown * (0.25 + 0.75 * sway);
            c.DrawRectangle(Look.Tint, null, new Rect(i * 6, 12 - height / 2, 3, height), 1.5, 1.5);
        }
    }
}
