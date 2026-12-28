using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Notch.Core;

namespace Notch;

/// 比别的卡片宽、里面自己摆的页面。
public interface IWide
{
    Size Card { get; }
}

/// 页面上那张封面。换页面时它是同一张，一路挪过去。
public interface IHasCover
{
    Border? Cover { get; }
}

/// 正在路上的封面。从走开的那张的位置出发，跟着要落到的那张走；路上两头都先不画。
public sealed class Flight : Moving
{
    private readonly Spring x = new(0), y = new(0), side = new(0), radius = new(0);
    private Border? to;
    private Control? left;
    private IBrush? brush;
    private double time;

    public Flight() => IsHitTestVisible = false;

    /// 一个封面现在在哪、多大。没摆在屏幕上就是 null。横坐标从中线算，页面换了宽度也对得上。
    public (Point At, double Side, double Radius)? Where(Border cover) =>
        cover.Bounds.Width > 0 && cover.TranslatePoint(default, this) is { } at
            ? (at - new Point(Bounds.Width / 2, 0), cover.Bounds.Width, cover.CornerRadius.TopLeft) : null;

    public void Go((Point At, double Side, double Radius) start, Border old, Border target)
    {
        // 正飞着又改主意：从现在的位置和速度接着走。
        var isFlying = to is not null;
        Show();
        if (!isFlying)
        {
            x.Snap(start.At.X);
            y.Snap(start.At.Y);
            side.Snap(start.Side);
            radius.Snap(start.Radius);
        }
        (left, to, brush, time) = (old, target, target.Background, 0);
        old.Opacity = target.Opacity = 0;
        if (Where(target) is not { } end) { Land(); return; }
        var (duration, bounce) = end.Side < side.Value ? (0.38, 0.0) : (0.45, 0.15);
        x.Aim(end.At.X, duration, bounce);
        y.Aim(end.At.Y, duration, bounce);
        side.Aim(end.Side, duration, bounce);
        radius.Aim(end.Radius, duration, bounce);
        Wake();
    }

    /// 不飞了，两头照常画。
    public void Land()
    {
        Show();
        to = null;
        InvalidateVisual();
    }

    private void Show()
    {
        if (to is not null) to.Opacity = 1;
        if (left is not null) left.Opacity = 1;
    }

    protected override bool IsMoving => to is not null;

    protected override void Advance(double seconds)
    {
        if (to is null) return;
        time += seconds;
        // 落点自己也在动（药丸变宽、字往上浮），一路跟着。
        if (Where(to) is { } end)
        {
            x.Follow(end.At.X);
            y.Follow(end.At.Y);
        }
        x.Step(seconds);
        y.Step(seconds);
        side.Step(seconds);
        radius.Step(seconds);
        if (time > 0.3 && x.IsResting && y.IsResting && side.IsResting) Land();
    }

    public override void Render(DrawingContext c)
    {
        if (to is null) return;
        var r = Math.Clamp(radius.Value, 0, side.Value / 2);
        // 先挪过去再从头画：屏幕缩放不是 100% 时，直接画在别处，图和框会错开，封面缺一块。
        using var _ = c.PushTransform(Matrix.CreateTranslation(Bounds.Width / 2 + x.Value, y.Value));
        c.DrawRectangle(brush, null, new Rect(0, 0, side.Value, side.Value), r, r);
    }
}

/// 一行字，换的时候旧的往上淡掉、新的从下面浮上来。占多大只看新的，旁边的东西不跳。
public sealed class RollText : Panel
{
    private readonly TextBlock front, old;

    public RollText(double size = 14, bool bold = false, IBrush? color = null)
    {
        front = Look.One("", size, bold, color);
        old = Look.One("", size, bold, color);
        old.Opacity = 0;
        Children.Add(old);
        Children.Add(front);
    }

    public string Text => front.Text ?? "";
    public IBrush? Foreground => front.Foreground;

    public TextAlignment TextAlignment
    {
        set => front.TextAlignment = old.TextAlignment = value;
    }

    /// roll 是 false 就直接换，像拖进度时一直在跳的数字。
    public void Set(string text, IBrush? color = null, bool roll = true)
    {
        var isSame = text == front.Text;
        var isRolling = roll && !isSame && !string.IsNullOrEmpty(front.Text) && TopLevel.GetTopLevel(this) is not null;
        if (isRolling) (old.Text, old.Foreground) = (front.Text, front.Foreground);
        if (!isSame) front.Text = text;
        if (color is not null) front.Foreground = color;
        if (!isRolling) return;
        _ = Move(old, 1, 0, 0, -4);
        _ = Move(front, 0, 1, 4, 0);

        static Task Move(Control part, double was, double will, double from, double to)
        {
            KeyFrame At(double cue, double opacity, double y) => new()
            {
                Cue = new Cue(cue),
                Setters = { new Setter(OpacityProperty, opacity), new Setter(TranslateTransform.YProperty, y) },
            };
            return new Animation
            {
                Duration = TimeSpan.FromMilliseconds(160), Easing = new CubicEaseOut(), FillMode = FillMode.Forward,
                Children = { At(0, was, from), At(1, will, to) },
            }.RunAsync(part);
        }
    }

    protected override Size MeasureOverride(Size available)
    {
        front.Measure(available);
        old.Measure(available);
        return front.DesiredSize;
    }
}
