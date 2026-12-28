using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Notch.Core;

namespace Notch;

public enum Icon { Undo, Enter, Cross, Again, Play, Pause, Next, Previous, Back, Forward, Note }

/// 能左右滑的页面。
public interface ITurnable
{
    /// 手指往右算往后是 1，往左是 -1。
    int Rightward { get; }
    /// delta 正是往后一格。at 是手指动的那一刻。false 是这页没什么可滑的。
    bool Turn(double delta, TimeSpan at, Touch touch);
    /// 手指离开了触摸板。
    void Release() { }
}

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

    /// 量滑动用的钟，只往前走。
    public static TimeSpan Clock => TimeSpan.FromMilliseconds(Environment.TickCount64);

    /// 只占一行，放不下就省略号。
    public static TextBlock One(string text, double size = 14, bool bold = false, IBrush? color = null)
    {
        var block = Text(text, size, bold, color ?? (bold ? White : Dim));
        block.TextWrapping = TextWrapping.NoWrap;
        block.TextTrimming = TextTrimming.CharacterEllipsis;
        return block;
    }

    /// 能收起展开的一块，高度和浓淡自己慢慢变。
    public static Border Fold(Control? inside, double height) => new()
    {
        Child = inside, Height = height, Opacity = height > 0 ? 1 : 0, ClipToBounds = true,
        Transitions = [Glide(Layoutable.HeightProperty, 180), Glide(Visual.OpacityProperty, 180)],
    };

    public static Avalonia.Animation.DoubleTransition Glide(AvaloniaProperty<double> property, double milliseconds) => new()
    {
        Property = property, Duration = TimeSpan.FromMilliseconds(milliseconds), Easing = new Avalonia.Animation.Easings.CubicEaseOut(),
    };

    public static Control Picture(Icon icon, IBrush color) => new Avalonia.Controls.Shapes.Path
    {
        Data = Geometry.Parse(icon switch
        {
            Icon.Undo => "M6.2,3.2 L3,6.4 L6.2,9.6 M3.2,6.4 H9.6 A3.4,3.4 0 0 1 9.6,13.2 H6.6",
            Icon.Enter => "M13,3.6 V6.6 A2.8,2.8 0 0 1 10.2,9.4 H3.4 M6.4,6.2 L3.2,9.4 L6.4,12.6",
            Icon.Cross => "M4.2,4.2 L11.8,11.8 M11.8,4.2 L4.2,11.8",
            Icon.Again => "M12.9,8.4 A4.9,4.9 0 1 1 11.3,4.4 M11.5,1.9 V4.8 H8.6",
            Icon.Play => "M5.6,3.6 L12.4,8 L5.6,12.4 Z",
            Icon.Next => "M3.8,4 L10,8 L3.8,12 Z M12.4,4 V12",
            Icon.Previous => "M12.2,4 L6,8 L12.2,12 Z M3.6,4 V12",
            // 退 10 秒、进 10 秒：两个尖，不写数字。
            Icon.Back => "M8,4 L2.4,8 L8,12 Z M14,4 L8.4,8 L14,12 Z",
            Icon.Forward => "M8,4 L13.6,8 L8,12 Z M2,4 L7.6,8 L2,12 Z",
            Icon.Note => "M6.4,11.6 V3.6 L12.6,2.4 V10.4 M6.4,11.6 A1.8,1.5 0 1 1 2.8,11.6 A1.8,1.5 0 1 1 6.4,11.6 M12.6,10.4 A1.8,1.5 0 1 1 9,10.4 A1.8,1.5 0 1 1 12.6,10.4",
            _ => "M5.8,3.8 V12.2 M10.2,3.8 V12.2",
        }),
        Stroke = color, Fill = icon is Icon.Play or Icon.Next or Icon.Previous or Icon.Back or Icon.Forward ? White : null, StrokeThickness = 1.6,
        StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round, Width = 16, Height = 16, Stretch = Stretch.None,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    /// 圆的图标按钮。main 是最主要的那个，填满颜色。
    public static Control Button(Icon icon, string name, Action action, bool main = false)
    {
        var picture = Picture(icon, main ? Ink : White);
        var button = Pressable(picture, action, main ? Tint : Glass, main ? Bright : GlassBright);
        (button.Width, button.Height, button.CornerRadius) = (32, 32, new CornerRadius(16));
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        return button;
    }

    private static readonly IBrush Ink = new SolidColorBrush(Color.FromRgb(16, 24, 40));
    private static readonly IBrush Bright = new SolidColorBrush(Color.FromRgb(208, 224, 255));
    public static readonly IBrush Glass = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255));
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

    /// 圆圈自己就是倒计时：还剩几成。
    public double Remaining
    {
        set { remaining = value; InvalidateVisual(); }
    }

    private double remaining = 1;
    private static readonly IBrush Faint = new SolidColorBrush(Color.FromArgb(64, 176, 204, 255));

    public override void Render(DrawingContext c)
    {
        c.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var fill = time < 0 ? 0 : Look.Ease((time - 0.1) / 0.3);
        using (c.PushClip(new RoundedRect(Box, 6)))
            c.FillRectangle(Look.Tint, new Rect(Box.Right - Box.Width * fill, 0, Box.Width * fill, 26));
        c.DrawRectangle(null, new Pen(fill > 0 ? Look.Tint : Look.Line), Box, 6, 6);
        var center = new Point(34, 24);
        c.DrawEllipse(Brushes.Black, null, center, 11, 11);
        if (time >= 0) { c.DrawEllipse(Look.Tint, new Pen(Look.Tint, 2), center, 8, 8); return; }
        c.DrawEllipse(null, new Pen(Faint, 2), center, 8, 8);
        Ring.Draw(c, center, 8, remaining);
    }
}

/// 名字，勾掉时一条横线从左往右划过去。
public sealed class StrikeText : Moving
{
    private readonly string text;
    private readonly double size;
    private readonly FontWeight weight;
    private double time = -1;

    public StrikeText(string text, double size = 16, bool isBold = true)
    {
        (this.text, this.size, weight) = (text, size, isBold ? FontWeight.SemiBold : FontWeight.Normal);
        VerticalAlignment = VerticalAlignment.Center;
    }

    public string Title => text;
    protected override bool IsMoving => time is >= 0 and < 0.4;
    protected override void Advance(double seconds) => time += seconds;
    public void Strike() { time = 0; Wake(); }
    public void Restore() { time = -1; Wake(); }

    private Avalonia.Media.TextFormatting.TextLayout Layout(double width) => new(
        text, new Typeface(this.GetValue(Avalonia.Controls.Documents.TextElement.FontFamilyProperty), weight: weight), size,
        time < 0 ? Look.White : Look.Dim, textTrimming: TextTrimming.CharacterEllipsis, maxWidth: width, maxLines: 1);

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
        var line = layout.TextLines[0];
        c.FillRectangle(Look.Dim, new Rect(0, line.Height * 0.54, line.Width * Look.Ease((time - 0.1) / 0.3), 1));
    }
}

/// 慢慢收完的线。鼠标放上去就停住。提醒那边只用它数时间，画在圆圈上。
public class FuseLine : Moving
{
    private readonly double length;
    private double left;
    private bool isHeld;
    public event Action? Finished;
    /// 每走一点说一声还剩几成。
    public event Action<double>? Moved;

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

    /// 还剩几成。
    protected double Remaining => Math.Max(left, 0) / length;
    protected override bool IsMoving => !isHeld && left > 0;

    protected override void Advance(double seconds)
    {
        if (isHeld || left <= 0) return;
        left -= seconds;
        Moved?.Invoke(Remaining);
        if (left <= 0) Dispatcher.UIThread.Post(() => Finished?.Invoke());
    }

    public override void Render(DrawingContext c)
    {
        var width = Bounds.Width * Remaining;
        if (width > 0.5) c.DrawRectangle(Look.Tint, null, new Rect(0, 0, width, 2), 1, 1);
    }
}

/// 提醒的刻度：鼠标进来才露出来，两指左右滑选推迟多久。倒计时也在这里数，画在圆圈上。
public sealed class Ruler : FuseLine
{
    private const double Morph = 0.18, Hop = 0.26, Glow = 0.32;
    private static readonly IBrush Track = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255));
    private static readonly IBrush Knob = new SolidColorBrush(Color.FromRgb(223, 235, 255));

    private readonly Dial dial = new(ReminderQueue.SnoozeMinutes.Length + 1);
    private double shown, pull, from, to, hop = Hop, glow = Glow;
    private bool isRuler;
    /// 各格在哪，画的时候量出来，点数字也照这个。
    private readonly double[] stops = new double[ReminderQueue.SnoozeMinutes.Length + 1];
    /// 滑到了第几格，0 是不推迟。
    public event Action<int>? Stepped;
    /// 松手了，定在第几格。
    public event Action<int>? Chosen;

    public Ruler() : base(ReminderQueue.Stay)
    {
        Height = 30;
        IsHitTestVisible = false;
        dial.Stepped += index =>
        {
            (from, to, hop, glow, pull) = (Position, index, 0, 0, 0);
            Wake();
            Stepped?.Invoke(index);
        };
        dial.Settled += () =>
        {
            if (dial.Index > 0) glow = 0;
            Wake();
            Chosen?.Invoke(dial.Index);
        };
    }

    public bool IsPending => dial.IsPending;
    /// 刻度露出来了、收回去了。
    public event Action? Morphed;

    public bool IsRuler
    {
        get => isRuler;
        set
        {
            if (isRuler == value) return;
            isRuler = value;
            IsHitTestVisible = value;
            Morphed?.Invoke();
            Cursor = value ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
            Wake();
        }
    }

    public void Turn(double delta)
    {
        var now = Look.Clock;
        dial.Tick(now);
        dial.Feed(delta, now);
        Wake();
    }

    /// 弹过去时稍微冲过一点再回来。
    private double Position
    {
        get
        {
            var t = Math.Min(hop / Hop, 1) - 1;
            return from + (to - from) * (1 + 2.4 * t * t * t + 1.4 * t * t);
        }
    }

    protected override bool IsMoving =>
        base.IsMoving || dial.IsPending || hop < Hop || glow < Glow || pull != dial.Pull || shown != (isRuler ? 1 : 0);

    protected override void Advance(double seconds)
    {
        base.Advance(seconds);
        hop += seconds;
        glow += seconds;
        // 拉的时候跟手，松开了慢慢弹回去。
        pull = Math.Abs(dial.Pull) >= Math.Abs(pull) ? dial.Pull : pull + (dial.Pull - pull) * Math.Min(1, seconds * 14);
        if (Math.Abs(pull - dial.Pull) < 0.01) pull = dial.Pull;
        shown = Math.Clamp(shown + (isRuler ? seconds : -seconds) / Morph, 0, 1);
        dial.Tick(Look.Clock);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!isRuler) return;
        var x = e.GetPosition(this).X;
        var nearest = Enumerable.Range(0, stops.Length).MinBy(i => Math.Abs(stops[i] - x));
        if (nearest == 0) return;
        e.Handled = true;
        dial.Jump(nearest);
    }

    private Avalonia.Media.TextFormatting.TextLayout Words(string text, IBrush color) => new(
        text, new Typeface(this.GetValue(Avalonia.Controls.Documents.TextElement.FontFamilyProperty)), 14, color);

    public override void Render(DrawingContext c)
    {
        c.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var t = Look.Ease(shown);
        if (t <= 0) return;

        using var unit = Words(" 分钟", Look.Dim);
        using var widest = Words($"{ReminderQueue.SnoozeMinutes[^1]}", Look.Dim);
        // 最后一格往里让一点，「分钟」正好写到线原来的右头。
        var end = Bounds.Width - widest.Width / 2 - unit.WidthIncludingTrailingWhitespace;
        var gap = (end - 2.5) / (stops.Length - 1);
        for (var i = 0; i < stops.Length; i++) stops[i] = 2.5 + i * gap;

        var at = 2.5 + Position * gap;
        var stretch = 15 * Math.Pow(Math.Min(Math.Abs(pull), 1), 1.6) * Math.Sign(pull);
        using (c.PushOpacity(t))
        {
            c.FillRectangle(Track, new Rect(0, 0.25, Bounds.Width + (end + 2.5 - Bounds.Width) * t, 1.5));
            if (at > 3) c.FillRectangle(Look.Tint, new Rect(2.5, 0, at - 2.5, 2));
            for (var i = 0; i < stops.Length; i++)
                c.DrawEllipse(stops[i] <= at + 1 ? Look.Tint : Look.Line, null, new Point(stops[i], 1), 2.5, 2.5);

            var lit = 1 - Math.Clamp(glow / Glow, 0, 1);
            var halo = 14 * (1 + 0.4 * lit);
            Bar(c, new SolidColorBrush(Color.FromArgb((byte)(255 * (0.28 + 0.22 * lit)), 176, 204, 255)), at, stretch, halo);
            Bar(c, Knob, at, stretch, 8 * (1 - 0.16 * Math.Min(Math.Abs(pull), 1)));

            for (var i = 1; i < stops.Length; i++)
            {
                using var number = Words($"{ReminderQueue.SnoozeMinutes[i - 1]}", i == dial.Index ? Look.Tint : Look.Dim);
                number.Draw(c, new Point(stops[i] - number.Width / 2, 10));
            }
            unit.Draw(c, new Point(end + widest.Width / 2, 10));
        }

        static void Bar(DrawingContext c, IBrush brush, double x, double stretch, double height) => c.DrawRectangle(
            brush, null, new Rect(x + Math.Min(stretch, 0) - height / 2, 1 - height / 2, height + Math.Abs(stretch), height), height / 2, height / 2);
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
    private const double Length = 1.3;
    private double time = Length;
    private Motion motion;
    private Point from;
    private double radius, line, floor;

    public Handover() => IsHitTestVisible = false;

    protected override bool IsMoving => time < Length;
    protected override void Advance(double seconds) => time += seconds;

    private double length, fade, fading;

    /// line 是横线最后停的高度，length 是横线拉多长，floor 是卡片的底。
    public void Play(Motion motion, Point from, double radius, double line, double length, double floor, bool isPill)
    {
        // 落在药丸正中间的要早点淡掉，字马上就浮上来。
        (fade, fading) = isPill ? (0.55, 0.3) : (0.75, 0.45);
        (this.motion, this.from, this.radius, this.line, this.length, this.floor) = (motion, from, radius, line, length, floor);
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
        var wide = Smooth(time / 0.55);
        var width = radius * 2 + (length - radius * 2) * wide;
        var height = radius * 2 + (2 - radius * 2) * wide;
        var up = from.Y + (line - from.Y) * Smooth((time - 0.18) / 0.42);
        using (c.PushOpacity(1 - Smooth((time - fade) / fading)))
            c.DrawRectangle(Look.Tint, null, new Rect(from.X - width / 2, up - height / 2, width, height), height / 2, height / 2);
    }
}

/// 那块黑的本身。浮着时四个角都是圆的；贴着真刘海时上面是直的。宽、高、圆角、上边各挂一根弹簧。
public sealed class Blob : Moving
{
    /// 圆点交给卡片那一下长得慢一点，照定好的时间走，不用弹簧。
    public static readonly TimeSpan Handed = TimeSpan.FromSeconds(0.62);
    /// 掉下来之前在上面多高。
    public const double Above = 40;
    /// 弹的那一下会超出一点，四周多要这么几个像素。
    private const double Spare = 4;
    private readonly Spring width = new(0), height = new(0), corner = new(16), top = new(0);
    private Size from;
    private double fromCorner, time = 1;
    private bool wasMoving;
    private double moreWidth, moreHeight, bump, bumpX;
    /// 会往下坠的时候，地方提前留够，不用一下一下改窗口。
    private bool isSagging;

    public Blob() => IsHitTestVisible = false;

    /// 上面两边往外撇多少，像从真刘海里长出来。没有真刘海就是 0。
    public double Flare { get; init; }
    /// 窗口要多大才装得下。
    public event Action? Reframed;
    /// 每一帧。
    public event Action? Stepped;
    /// 停稳了。
    public event Action? Rested;

    protected override bool IsMoving => time < 1 || !width.IsResting || !height.IsResting || !corner.IsResting || !top.IsResting;

    protected override void Advance(double seconds)
    {
        if (time < 1) Timed(seconds);
        else
        {
            width.Step(seconds);
            height.Step(seconds);
            corner.Step(seconds);
        }
        top.Step(seconds);
        Stepped?.Invoke();
        if (IsMoving || !wasMoving) return;
        wasMoving = false;
        // 变小时窗口要等黑块收完才跟着变小，不然会切掉一截。
        Reframed?.Invoke();
        Rested?.Invoke();
    }

    private void Timed(double seconds)
    {
        time += seconds / Handed.TotalSeconds;
        var to = Target;
        var t = Math.Min(time, 1);
        var p = t >= 1 ? 1 : 1 - Math.Exp(-7.5 * t) * (Math.Cos(5.2 * t) + 7.5 / 5.2 * Math.Sin(5.2 * t));
        Carry(width, from.Width + (to.Width - from.Width) * p, seconds);
        Carry(height, from.Height + (to.Height - from.Height) * p, seconds);
        Carry(corner, fromCorner + (corner.Target - fromCorner) * t, seconds);
        if (time < 1) return;
        width.Snap(to.Width);
        height.Snap(to.Height);
        corner.Snap(corner.Target);

        // 记着速度，半路改主意时接得上。
        static void Carry(Spring spring, double value, double seconds) => spring.Carry(value, (value - spring.Value) / seconds);
    }

    public Size Now => new(Math.Max(0, width.Value), Math.Max(0, height.Value));
    /// 长成之后的大小。
    public Size Target => new(width.Target, height.Target);
    /// 离该在的地方往上多少，0 到 -40。
    public double Top => top.Value;

    public Size Room
    {
        get
        {
            var room = IsMoving
                ? new Size(Math.Max(Math.Max(from.Width, width.Target), width.Value) + Spare * 2, Math.Max(Math.Max(from.Height, height.Target), height.Value) + Spare)
                : Target;
            return isSagging ? room + new Size(32, 52) : room;
        }
    }

    /// isTweak 是露歌名、长刻度这种小变化。
    public void Resize(Size size, double radius, bool animated, bool isTweak = false, bool isHanded = false)
    {
        if (size == Target && radius == corner.Target && animated) return;
        isSagging = false;
        from = animated ? Now + new Size(moreWidth, moreHeight) : size;
        var isShrinking = size.Height < height.Target || (size.Height == height.Target && size.Width < width.Target);
        // 缩回去不弹。
        var (duration, bounce) = isShrinking ? (0.38, 0.0) : isTweak ? (0.4, 0.1) : (0.45, 0.15);
        if (!animated)
        {
            width.Snap(size.Width);
            height.Snap(size.Height);
            corner.Snap(radius);
            (time, bump) = (1, 0);
        }
        else
        {
            if (moreWidth != 0 || moreHeight != 0)
            {
                width.Carry(from.Width, width.Velocity);
                height.Carry(from.Height, height.Velocity);
            }
            (fromCorner, time) = (corner.Value, isHanded ? 0 : 1);
            width.Aim(size.Width, duration, bounce);
            height.Aim(size.Height, duration, bounce);
            corner.Aim(radius, duration, bounce);
        }
        moreWidth = moreHeight = 0;
        Start();
    }

    /// 掉下来（away 是收上去）。
    public void Fall(bool away)
    {
        var (duration, bounce) = away ? (0.38, 0.0) : (0.45, 0.15);
        top.Aim(away ? -Above : 0, duration, bounce);
        Start();
    }

    /// 出场前先摆到上面。
    public void Lift()
    {
        top.Snap(-Above);
        Stepped?.Invoke();
    }

    private void Start()
    {
        wasMoving = IsMoving;
        Reframed?.Invoke();
        Stepped?.Invoke();
        InvalidateVisual();
        Wake();
    }

    /// 页面自己在慢慢变高，黑块贴着它走，不另起一段动画。
    public void Follow(double to)
    {
        if (Math.Abs(to - height.Target) < 0.5) return;
        if (height.IsResting && time >= 1) height.Snap(to);
        else height.Follow(to);
        Reframed?.Invoke();
        Stepped?.Invoke();
        InvalidateVisual();
    }

    /// 比原来宽多少、高多少，往下坠多少、坠在离中间多远。
    public void Sag(double width, double height, double bump, double x)
    {
        (moreWidth, moreHeight, this.bump, bumpX) = (width, height, bump, x);
        if (!isSagging) { isSagging = true; Reframed?.Invoke(); }
        Stepped?.Invoke();
        InvalidateVisual();
    }

    /// 黑块的轮廓。里面的东西也照它裁，不露到外面。room 是画布多宽。
    public Geometry Outline(double room)
    {
        var size = Now;
        var across = size.Width + moreWidth;
        var bottom = size.Height + moreHeight;
        // 换成卡片时，坠着的那块跟着落平。
        var sag = time < 1 ? bump * (1 - Look.Ease(time)) : bump;
        var left = (room - across) / 2;
        var right = left + across;
        var r = Math.Max(0, Math.Min(corner.Value, Math.Min(bottom, across) / 2));
        var shape = new StreamGeometry();
        using var g = shape.Open();
        if (Flare > 0)
        {
            g.BeginFigure(new Point(left - Flare, 0), true);
            g.LineTo(new Point(right + Flare, 0));
            g.QuadraticBezierTo(new Point(right, 0), new Point(right, Flare));
        }
        else
        {
            g.BeginFigure(new Point(left + r, 0), true);
            g.LineTo(new Point(right - r, 0));
            g.ArcTo(new Point(right, r), new Size(r, r), 0, false, SweepDirection.Clockwise);
        }
        g.LineTo(new Point(right, bottom - r));
        g.ArcTo(new Point(right - r, bottom), new Size(r, r), 0, false, SweepDirection.Clockwise);
        if (sag > 0.3)
        {
            const double half = 46;
            var x = room / 2 + bumpX;
            var (a, b) = (Math.Max(x - half, left + r), Math.Min(x + half, right - r));
            g.LineTo(new Point(b, bottom));
            g.CubicBezierTo(new Point(x + half * 0.42, bottom), new Point(x + half * 0.48, bottom + sag), new Point(x, bottom + sag));
            g.CubicBezierTo(new Point(x - half * 0.48, bottom + sag), new Point(x - half * 0.42, bottom), new Point(a, bottom));
        }
        g.LineTo(new Point(left + r, bottom));
        g.ArcTo(new Point(left, bottom - r), new Size(r, r), 0, false, SweepDirection.Clockwise);
        if (Flare > 0)
        {
            g.LineTo(new Point(left, Flare));
            g.QuadraticBezierTo(new Point(left, 0), new Point(left - Flare, 0));
        }
        else
        {
            g.LineTo(new Point(left, r));
            g.ArcTo(new Point(left + r, 0), new Size(r, r), 0, false, SweepDirection.Clockwise);
        }
        g.EndFigure(true);
        return shape;
    }

    public override void Render(DrawingContext c) => c.DrawGeometry(Brushes.Black, null, Outline(Bounds.Width));
}
