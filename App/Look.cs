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

/// 松手以后等结果时怎么动。
public enum Waiting
{
    /// 收成一个点，转成一圈。
    Ring,
    /// 声波落成一排小点，一颗珠子在上面来回滚。
    Bead,
}

/// 说话时是声波，松手后动着等，有结果了变成一个圆圈，再滑去卡片左边。
public sealed class Voice : Moving
{
    private const int Count = 9;
    private const double Gathering = 0.35;
    /// 最后变成圆圈要多久。
    private const double Shut = 0.28;
    private readonly Waiting style;
    private double time, shown, gather = -1, finish = -1, angle, sweep = 360, stopped;
    /// 现在的音量，0 到 1。
    public double Level { get; set; }

    public Voice(Waiting style)
    {
        this.style = style;
        Width = Count * 6 - 3;
        Height = 24;
        HorizontalAlignment = HorizontalAlignment.Center;
    }

    protected override bool IsMoving => true;

    /// 松手了，开始等。
    public void Gather() { if (gather < 0) gather = 0; }

    /// 有结果了。等变成圆圈才返回。
    public Task FinishAsync()
    {
        stopped = Rolling;
        finish = 0;
        return Task.Delay(TimeSpan.FromSeconds(Shut));
    }

    protected override void Advance(double seconds)
    {
        time += seconds;
        shown += (Level - shown) * Math.Min(1, seconds * 14);
        if (gather >= 0) gather += seconds;
        if (finish >= 0) finish += seconds;
        if (gather < Gathering) return;
        angle += seconds * 400;
        // 一圈里忽长忽短，看得出在忙；合上时不管多长都补满。
        var busy = 170 + 110 * Math.Sin((gather - Gathering) * 5 + 1.6);
        sweep = finish < 0 ? 360 + (busy - 360) * Look.Ease((gather - Gathering) / 0.35) : sweep + (360 - sweep) * Math.Min(1, seconds * 16);
    }

    public override void Render(DrawingContext c)
    {
        if (style == Waiting.Bead) { RenderBead(c); return; }
        var center = new Point(Width / 2, 12);
        if (gather < Gathering) { RenderBars(c, center, together: Look.Ease(gather / Gathering)); return; }
        // 点其实是一个很小很粗的圈，慢慢撑开。
        var grown = Look.Ease((gather - Gathering) / 0.35);
        var radius = 1.5 + 6.5 * grown;
        var pen = new Pen(Look.Tint, 3 - grown, lineCap: PenLineCap.Round);
        if (sweep > 355) { c.DrawEllipse(null, pen, center, radius, radius); return; }
        Point At(double degrees) => center + new Point(Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180)) * radius;
        var arc = new StreamGeometry();
        using (var g = arc.Open())
        {
            g.BeginFigure(At(angle), false);
            g.ArcTo(At(angle + sweep), new Size(radius, radius), 0, sweep > 180, SweepDirection.Clockwise);
            g.EndFigure(false);
        }
        c.DrawGeometry(null, pen, arc);
    }

    /// 声波。together 从 0 到 1，九根往中间收成一个点。
    private void RenderBars(DrawingContext c, Point center, double together)
    {
        for (var i = 0; i < Count; i++)
        {
            var height = Bar(i);
            height += (6 - height) * together;
            var width = 3 + 3 * together;
            var x = center.X + (i - 4) * 6 * (1 - together);
            c.DrawRectangle(Look.Tint, null, new Rect(x - width / 2, 12 - height / 2, width, height), width / 2, width / 2);
        }
    }

    private double Bar(int i) => 3 + 20 * shown * (0.25 + 0.75 * (0.5 + 0.5 * Math.Sin(time * (7 + i % 3 * 2.3) + i * 1.9)));

    /// 珠子离中间多远。从中间出发，两头慢、中间快。
    private double Rolling => gather < Gathering ? 0 : 34 * Math.Sin((gather - Gathering) * 4.6);

    private void RenderBead(DrawingContext c)
    {
        var middle = Width / 2;
        var fallen = gather < 0 ? 0 : Look.Ease(gather / Gathering);
        var done = finish < 0 ? 0 : Look.Ease(finish / Shut);
        var bead = finish < 0 ? Rolling : stopped * (1 - done);
        for (var i = 0; i < Count; i++)
        {
            // 声波落成小点，往两边散开一些；收尾时全被珠子吸进去。
            var x = (i - 4) * (6 + 2.5 * fallen) * (1 - done);
            var height = Bar(i);
            height += (3 - height) * fallen;
            var near = Math.Clamp(1 - Math.Abs(x - bead) / 11, 0, 1) * fallen;
            // 珠子滚到跟前，小点往下让一让。
            var y = 12 + 5 * near * near;
            using (c.PushOpacity((1 - 0.55 * fallen) * (1 - done)))
                c.DrawRectangle(Look.Tint, null, new Rect(middle + x - 1.5, y - height / 2, 3, height), 1.5, 1.5);
        }
        if (fallen <= 0) return;
        // 实心的珠子变成空心的圆圈。
        var radius = 5 * fallen + 3 * done;
        var center = new Point(middle + bead, 12 - 3 * fallen * (1 - done));
        using (c.PushOpacity(1 - done)) c.DrawEllipse(Look.Tint, null, center, radius, radius);
        if (done > 0) c.DrawEllipse(null, new Pen(Look.Tint, 2), center, radius, radius);
    }
}

/// 记好的那一条左边的记号：提醒是圆圈，日程是竖杠，做完了是实心圆。
/// 第一条的从刚才转圈的地方滑过来。
public sealed class Mark : Moving
{
    private const double Length = 0.42;
    private readonly bool isBar, isFull, slides;
    private double time;
    private Point from;

    public Mark(bool isBar, bool isFull, bool slides)
    {
        (this.isBar, this.isFull, this.slides) = (isBar, isFull, slides);
        Width = 18;
        Height = 34;
        VerticalAlignment = VerticalAlignment.Top;
        LayoutUpdated += (_, _) =>
        {
            // 转圈在弹窗正中间、最上面那一行。
            if (slides && TopLevel.GetTopLevel(this) is { } top && this.TranslatePoint(new Point(9, 17), top) is { } here)
                from = new Point(top.Bounds.Width / 2 - here.X, 12 - 17);
        };
    }

    protected override bool IsMoving => time < Length;
    protected override void Advance(double seconds) => time += seconds;

    public override void Render(DrawingContext c)
    {
        var t = Look.Ease(time / Length);
        var center = new Point(9, 17) + (slides ? from * (1 - t) : default);
        // 圆圈和竖杠是同一个圆角方块，只是胖瘦不同。
        var (width, height) = isBar ? (16 - 12 * t, 16 + 14 * t) : (16, 16);
        using var _ = c.PushOpacity(slides ? 1 : t);
        var box = new Rect(center.X - width / 2, center.Y - height / 2, width, height);
        if (isBar || isFull) using (c.PushOpacity(t)) c.DrawRectangle(Look.Tint, null, box, width / 2, width / 2);
        c.DrawRectangle(null, new Pen(Look.Tint, 2), box, width / 2, width / 2);
    }
}
