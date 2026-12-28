using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;

namespace Notch;

public enum DoneKind { Changed, Removed, Undone }

/// 做完了不写字：一颗小药丸，中间的圆点长大画个勾，或者缩没了。
public sealed class DonePage : Moving
{
    /// 黑块缩到一半圆点才出来。
    private const double Wait = 0.1, Grow = 0.36, Draw = 0.22, Hold = 0.55, Shrink = 0.26;
    private static readonly IBrush Ink = new SolidColorBrush(Color.FromRgb(16, 24, 40));
    private readonly DoneKind kind;
    private readonly double length;
    private double time;
    private bool isChecked, isFinished;

    /// 开始画勾了。
    public event Action? Checked;
    public event Action? Finished;

    public DonePage(DoneKind kind)
    {
        this.kind = kind;
        (Width, Height) = (kind == DoneKind.Changed ? 64 : 46, 32);
        length = Wait + (kind == DoneKind.Changed ? Grow + Draw + Hold : Shrink);
    }

    protected override bool IsMoving => time < length;

    protected override void Advance(double seconds)
    {
        time += seconds;
        if (kind == DoneKind.Changed && !isChecked && time >= Wait + Grow)
        {
            isChecked = true;
            Dispatcher.UIThread.Post(() => Checked?.Invoke());
        }
        if (isFinished || time < length) return;
        isFinished = true;
        Dispatcher.UIThread.Post(() => Finished?.Invoke());
    }

    public override void Render(DrawingContext c)
    {
        var t = time - Wait;
        if (t < 0) return;
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        if (kind != DoneKind.Changed)
        {
            var left = 4 * (1 - Look.Ease(t / Shrink));
            if (left > 0.2) c.DrawEllipse(Look.Tint, null, center, left, left);
            return;
        }
        // 长的时候带一点弹。
        var p = Math.Clamp(t / Grow, 0, 1) - 1;
        var radius = 3.5 + 7.5 * (1 + 2.4 * p * p * p + 1.4 * p * p);
        c.DrawEllipse(Look.Tint, null, center, radius, radius);
        var drawn = Look.Ease((t - Grow) / Draw);
        if (t <= Grow) return;
        var (a, b, d) = (center + new Point(-5, 0.5), center + new Point(-1.5, 4), center + new Point(5.5, -3.5));
        var pen = new Pen(Ink, 2.4, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        // 短的那一笔占三分之一。
        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(a, false);
            var first = Math.Min(drawn * 3, 1);
            g.LineTo(a + (b - a) * first);
            if (drawn > 1.0 / 3) g.LineTo(b + (d - b) * ((drawn - 1.0 / 3) * 1.5));
        }
        c.DrawGeometry(null, pen, line);
    }
}
