using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Notch;

public enum Icon { Undo, Enter, Cross, Again, Play, Pause }

/// 颜色、字，和几个小零件，照着 Mac 版来。
public static class Look
{
    public static readonly IBrush Tint = new SolidColorBrush(Color.FromRgb(176, 204, 255));
    public static readonly IBrush White = new SolidColorBrush(Color.FromArgb(245, 255, 255, 255));
    public static readonly IBrush Dim = new SolidColorBrush(Color.FromArgb(160, 255, 255, 255));
    public static readonly IBrush Line = new SolidColorBrush(Color.FromRgb(74, 74, 74));

    public static TextBlock Text(string text, double size = 15, bool bold = false, IBrush? color = null) => new()
    {
        Text = text, FontSize = size, Foreground = color ?? White, TextWrapping = TextWrapping.Wrap,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center,
    };

    /// 圆的图标按钮。main 是最主要的那个，填满颜色。
    public static Control Button(Icon icon, string name, Action action, bool main = false)
    {
        var picture = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(icon switch
            {
                Icon.Undo => "M6.2,3.2 L3,6.4 L6.2,9.6 M3.2,6.4 H9.6 A3.4,3.4 0 0 1 9.6,13.2 H6.6",
                Icon.Enter => "M13,3.6 V6.6 A2.8,2.8 0 0 1 10.2,9.4 H3.4 M6.4,6.2 L3.2,9.4 L6.4,12.6",
                Icon.Cross => "M4.2,4.2 L11.8,11.8 M11.8,4.2 L4.2,11.8",
                Icon.Again => "M12.9,8.4 A4.9,4.9 0 1 1 11.3,4.4 M11.5,1.9 V4.8 H8.6",
                Icon.Play => "M5.6,3.6 L12.4,8 L5.6,12.4 Z",
                _ => "M5.8,3.8 V12.2 M10.2,3.8 V12.2",
            }),
            Stroke = main ? Ink : White, Fill = icon == Icon.Play ? White : null, StrokeThickness = 1.6,
            StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round, Width = 16, Height = 16, Stretch = Stretch.None,
        };
        var button = Pressable(picture, action, main ? Tint : Glass, main ? Bright : GlassBright);
        (button.Width, button.Height, button.CornerRadius) = (32, 32, new CornerRadius(16));
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        return button;
    }

    /// 带字的药丸按钮。
    public static Control Pill(string text, Action action)
    {
        var button = Pressable(Text(text, 13), action, Glass, GlassBright);
        (button.Height, button.Padding, button.CornerRadius) = (30, new Thickness(13, 0), new CornerRadius(15));
        return button;
    }

    private static readonly IBrush Ink = new SolidColorBrush(Color.FromRgb(16, 24, 40));
    private static readonly IBrush Bright = new SolidColorBrush(Color.FromRgb(208, 224, 255));
    private static readonly IBrush Glass = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255));
    private static readonly IBrush GlassBright = new SolidColorBrush(Color.FromArgb(56, 255, 255, 255));

    /// 鼠标放上去变亮，按下去缩一点。
    private static Border Pressable(Control inside, Action action, IBrush rest, IBrush over)
    {
        inside.HorizontalAlignment = HorizontalAlignment.Center;
        inside.VerticalAlignment = VerticalAlignment.Center;
        var button = new Border
        {
            Child = inside, Background = rest, Cursor = new Cursor(StandardCursorType.Hand), VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = RelativePoint.Center, RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("scale(1)"),
            Transitions =
            [
                new Avalonia.Animation.BrushTransition { Property = Border.BackgroundProperty, Duration = TimeSpan.FromMilliseconds(120) },
                new Avalonia.Animation.TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(110) },
            ],
        };
        void Scale(string to) => button.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse($"scale({to})");
        button.PointerEntered += (_, _) => button.Background = over;
        button.PointerExited += (_, _) => { button.Background = rest; Scale("1"); };
        button.PointerPressed += (_, _) => Scale("0.9");
        button.PointerReleased += (_, e) => { e.Handled = true; Scale("1"); action(); };
        return button;
    }

    /// 左边一块、中间占满、右边一块。
    public static Grid Row(Control? left, Control middle, Control? right = null)
    {
        var grid = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 14 };
        Grid.SetColumn(middle, 1);
        if (left is not null) grid.Children.Add(left);
        // 左边没东西时，把那道空隙补回来，标题才顶到头。
        else middle.Margin = new Thickness(-14, 0, 0, 0);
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
        text, new Typeface(this.GetValue(Avalonia.Controls.Documents.TextElement.FontFamilyProperty), weight: FontWeight.SemiBold), 16,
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

/// 说话和等结果时怎么动。
public enum Motion
{
    /// 一个圆点：按着的时候一大一小，松手后左右晃，最后拉成一条横线，卡片从下面出来。
    Dot,
    /// 黑块自己往下坠，像被里面那颗圆点压的；松手后来回荡，最后落下来变成卡片。
    Drop,
}

/// 按着的时候一大一小地呼吸，像在听；松手后左右晃着等，有结果了回到中间，交给 Handover 收尾。
public sealed class Voice : Moving
{
    /// 回到中间要多久。
    private const double Back = 0.18;
    private double time, gather = -1, finish = -1, stopped;

    public Motion Motion { get; }
    public bool IsFinished => finish >= 0;
    /// 黑块要多大、往下坠多少、坠在哪边。只有 Drop 用。
    public event Action<double, double, double, double>? Shaped;
    /// 圆点最底下能到哪，从这个控件的顶上算起。黑块没坠的时候的高度，由窗口告诉它。
    public double Floor { get; set; }
    /// 圆点现在在哪、多大，收尾从这里接着动。
    public (Point Center, double Radius) Bead { get; private set; }

    public Voice(Motion motion)
    {
        Motion = motion;
        Width = 160;
        Height = motion == Motion.Drop ? 36 : 24;
        HorizontalAlignment = HorizontalAlignment.Center;
        Place();
    }

    protected override bool IsMoving => true;

    /// 松手了，开始等。
    public void Gather() { if (gather < 0) gather = 0; }

    /// 有结果了。等圆点回到中间才返回。
    public Task FinishAsync()
    {
        stopped = Sway;
        finish = 0;
        return Task.Delay(TimeSpan.FromSeconds(Back));
    }

    /// 一秒多一个来回，每次大小略有不同，不像机器。松手后收成最小。
    private double Breath
    {
        get
        {
            var wave = 0.5 - 0.5 * Math.Cos(time * 2 * Math.PI / 1.1);
            var each = 0.86 + 0.14 * Math.Sin(time * 1.7);
            return wave * each * (gather < 0 ? 1 : 1 - Look.Ease(gather / 0.3));
        }
    }

    private double Sway => gather < 0.15 ? 0
        : Math.Sin((gather - 0.15) * 5.2) * (Motion == Motion.Dot ? 46 : 42) * Math.Min(1, (gather - 0.15) / 0.3);

    protected override void Advance(double seconds)
    {
        time += seconds;
        if (gather >= 0) gather += seconds;
        if (finish >= 0) finish += seconds;
        Place();
    }

    private void Place()
    {
        var x = finish < 0 ? Sway : stopped * (1 - Look.Ease(finish / Back));
        if (Motion == Motion.Dot) { Bead = (new Point(Width / 2 + x, 12), 5 + 7.5 * Breath); return; }
        var waiting = gather < 0 ? 0 : Look.Ease(gather / 0.3);
        var bump = 7 + 17 * Breath + 4 * waiting;
        Shaped?.Invoke(26 * Breath, 4 * Breath, bump, x);
        Bead = (new Point(Width / 2 + x, Floor + 4 * Breath + bump - 12), 4 + 1.5 * Breath);
    }

    public override void Render(DrawingContext c)
    {
        var (center, radius) = Bead;
        c.DrawEllipse(Look.Tint, null, center, radius, radius);
    }
}

/// 从圆点到卡片中间那一下，盖在卡片上面，放完就没了。
public sealed class Handover : Moving
{
    private const double Length = 0.95;
    private double time = Length;
    private Motion motion;
    private Point from;
    private double radius, line, floor;

    public Handover() => IsHitTestVisible = false;

    protected override bool IsMoving => time < Length;
    protected override void Advance(double seconds) => time += seconds;

    /// line 是横线最后停的高度，floor 是卡片的底。
    public void Play(Motion motion, Point from, double radius, double line, double floor)
    {
        (this.motion, this.from, this.radius, this.line, this.floor) = (motion, from, radius, line, floor);
        time = 0;
        Wake();
    }

    public void Stop() { time = Length; InvalidateVisual(); }

    public override void Render(DrawingContext c)
    {
        if (time >= Length) return;
        static double Smooth(double t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }
        if (motion == Motion.Drop)
        {
            // 圆点先落到底，再缩没。
            var y = from.Y + (floor - 16 - from.Y) * Smooth(time / 0.3);
            var size = radius * (1 - Smooth((time - 0.18) / 0.2));
            if (size > 0.2) c.DrawEllipse(Look.Tint, null, new Point(from.X, y), size, size);
            return;
        }
        // 圆点往两边拉成一条线，升上去，再淡掉。
        var wide = Smooth(time / 0.32);
        var width = radius * 2 + (NotchWindow.OpenWidth - NotchWindow.Side * 2 - radius * 2) * wide;
        var height = radius * 2 + (2 - radius * 2) * wide;
        var up = from.Y + (line - from.Y) * Smooth((time - 0.06) / 0.3);
        using (c.PushOpacity(1 - Smooth((time - 0.55) / 0.4)))
            c.DrawRectangle(Look.Tint, null, new Rect(from.X - width / 2, up - height / 2, width, height), height / 2, height / 2);
    }
}

/// 那块黑的本身：下面两个圆角，底边能往下坠一块。大小自己慢慢变。
public sealed class Blob : Moving
{
    public static readonly TimeSpan Length = TimeSpan.FromSeconds(0.5);
    private Size from, to;
    private double time = 1, radius = 20, oldRadius = 20, moreWidth, moreHeight, bump, bumpX;

    /// 上面两边往外撇多少，像从真刘海里长出来。没有真刘海就是 0。
    public double Flare { get; init; }

    public Blob() => IsHitTestVisible = false;

    protected override bool IsMoving => time < 1;

    protected override void Advance(double seconds)
    {
        time += seconds / Length.TotalSeconds;
        // 变小时窗口要等黑块收完才跟着变小，不然会切掉一截。
        if (time >= 1) InvalidateMeasure();
    }

    /// 有真刘海时带一点点弹，跟 Mac 版一个手感；贴着屏幕边滑下来的不弹。
    private double Progress => time >= 1 ? 1
        : Flare > 0 ? 1 - Math.Exp(-7.5 * time) * (Math.Cos(5.2 * time) + 7.5 / 5.2 * Math.Sin(5.2 * time)) : Look.Ease(time);

    private Size Now
    {
        get
        {
            var t = Progress;
            return new Size(from.Width + (to.Width - from.Width) * t, from.Height + (to.Height - from.Height) * t);
        }
    }

    public void Resize(Size size, double radius, bool animated)
    {
        if (size == to && animated) return;
        (oldRadius, this.radius) = (this.radius, radius);
        (from, to) = (animated ? Now + new Size(moreWidth, moreHeight) : size, size);
        moreWidth = moreHeight = 0;
        time = animated ? 0 : 1;
        if (!animated) bump = 0;
        InvalidateMeasure();
        Wake();
    }

    /// 比原来宽多少、高多少，往下坠多少、坠在离中间多远。
    public void Sag(double width, double height, double bump, double x)
    {
        (moreWidth, moreHeight, this.bump, bumpX) = (width, height, bump, x);
        InvalidateVisual();
    }

    // 弹的那一下会超出一点，留点地方。
    protected override Size MeasureOverride(Size available) =>
        new(0, time < 1 ? Math.Max(from.Height, to.Height) + (Flare > 0 ? 4 : 0) : to.Height);

    public override void Render(DrawingContext c)
    {
        var size = Now;
        var width = size.Width + moreWidth;
        var bottom = size.Height + moreHeight;
        // 换成卡片时，坠着的那块跟着落平。
        var sag = time < 1 ? bump * (1 - Look.Ease(time)) : bump;
        var left = (Bounds.Width - width) / 2;
        var right = left + width;
        var r = Math.Min(oldRadius + (radius - oldRadius) * Math.Clamp(time, 0, 1), bottom);
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(new Point(left - Flare, 0), true);
            g.LineTo(new Point(right + Flare, 0));
            g.QuadraticBezierTo(new Point(right, 0), new Point(right, Flare));
            g.LineTo(new Point(right, bottom - r));
            g.ArcTo(new Point(right - r, bottom), new Size(r, r), 0, false, SweepDirection.Clockwise);
            if (sag > 0.3)
            {
                const double half = 46;
                var x = Bounds.Width / 2 + bumpX;
                var (a, b) = (Math.Max(x - half, left + r), Math.Min(x + half, right - r));
                g.LineTo(new Point(b, bottom));
                g.CubicBezierTo(new Point(x + half * 0.42, bottom), new Point(x + half * 0.48, bottom + sag), new Point(x, bottom + sag));
                g.CubicBezierTo(new Point(x - half * 0.48, bottom + sag), new Point(x - half * 0.42, bottom), new Point(a, bottom));
            }
            g.LineTo(new Point(left + r, bottom));
            g.ArcTo(new Point(left, bottom - r), new Size(r, r), 0, false, SweepDirection.Clockwise);
            g.LineTo(new Point(left, Flare));
            g.QuadraticBezierTo(new Point(left, 0), new Point(left - Flare, 0));
            g.EndFigure(true);
        }
        c.DrawGeometry(Brushes.Black, null, shape);
    }
}
