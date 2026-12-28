namespace Notch.Core;

/// 两根手指左右滑翻页，滑一次只翻一页，用多大力都一样。
/// 难在认出「又滑了一次」：手指抬起后还有一长串惯性，软件卡一下时几下会挤到一起，都不能算。
public sealed class Flip(int count)
{
    /// 滑多远翻一页，跟 Dial 一格一样。
    public const double Distance = Dial.Distance;
    /// 停这么久，再动就是新的一次。
    private static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(120);
    /// 刚翻完这一会儿，什么都不算。人手没有这么快的第二次，卡住时挤到一起的也在这里面。
    private static readonly TimeSpan Hold = TimeSpan.FromMilliseconds(280);
    /// 快慢看这一段里一共滑了多远。只看一下的话，两下并成一下就像忽然变快。
    private static readonly TimeSpan Window = TimeSpan.FromMilliseconds(70);
    /// 这一段里至少滑这么远才算手在动，惯性的尾巴到不了。
    private const double Least = 0.3;

    private readonly Queue<(TimeSpan At, double Delta)> recent = [];
    private double moved, peak, low;
    private bool isWheel, isSpent;
    private TimeSpan? last, flipped;

    public int Index { get; private set; }
    /// 离下一页还差多少，-1 到 1。到头了只留一点被拉住的感觉。翻过以后是 0。
    public double Pull => moved / Distance;
    public event Action<int>? Stepped;

    /// delta 正是往后一页的方向。at 是手指动的那一刻，不是软件收到的那一刻。
    public void Feed(double delta, TimeSpan at)
    {
        if (delta == 0) return;
        var isHeld = at - flipped < Hold;
        var isFresh = last is not { } before || at - before > Gap;
        last = at;
        // 鼠标滚轮每一下都是整整一格，触摸板碰巧整一下，接着就不整了。
        var isWhole = Math.Abs(delta) >= 1 && delta == Math.Floor(delta);
        if (isFresh && !isHeld) Begin();
        isWheel = isWhole && (isWheel || (isFresh && !isHeld));
        if (isWheel)
        {
            Spend(at);
            Jump(Index + Math.Sign(delta));
            return;
        }

        recent.Enqueue((at, delta));
        while (at - recent.Peek().At > Window) recent.Dequeue();
        if (isSpent && !IsAgain(isHeld)) return;

        moved += delta;
        if (Math.Abs(moved) >= Distance && Index + Math.Sign(moved) is var next && next >= 0 && next < count)
        {
            Spend(at);
            Jump(next);
            return;
        }
        if (Index == 0) moved = Math.Max(moved, -Distance * 0.4);
        if (Index == count - 1) moved = Math.Min(moved, Distance * 0.4);
    }

    /// 惯性还没停手指又滑了：慢下来以后明显又快起来。惯性自己只会越来越慢。
    private bool IsAgain(bool isHeld)
    {
        var speed = Math.Abs(recent.Sum(r => r.Delta));
        peak = Math.Max(peak, speed);
        // 刚翻完那一会儿可能正卡着，慢下来也不作数。
        if (isHeld) return false;
        if (speed < peak * 0.6) low = Math.Min(low, speed);
        if (speed < Least || speed < low * 1.8) return false;
        // 认出来时已经滑了一段，那一段也算数，不然连着滑会不跟手。
        var already = recent.Sum(r => r.Delta) - recent.Last().Delta;
        Begin();
        moved = already;
        return true;
    }

    private void Spend(TimeSpan at)
    {
        (flipped, isSpent, peak, low) = (at, true, 0, double.MaxValue);
    }

    private void Begin()
    {
        (moved, isSpent) = (0, false);
        recent.Clear();
    }

    /// 点了哪页就是哪页。
    public void Jump(int index)
    {
        moved = 0;
        index = Math.Clamp(index, 0, count - 1);
        if (index == Index) return;
        Index = index;
        Stepped?.Invoke(index);
    }
}
