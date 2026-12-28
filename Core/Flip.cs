namespace Notch.Core;

/// 触摸板上是手指在动，还是手指走了剩下的惯性。Windows 不说，就是 Unknown。
public enum Touch { Unknown, Began, Moving, Coasting }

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
    /// 正滑着，两下之间隔这么久就算断了一下。
    private static readonly TimeSpan Skip = TimeSpan.FromMilliseconds(40);
    /// 快慢看这一段里一共滑了多远。只看一下的话，两下并成一下就像忽然变快。
    private static readonly TimeSpan Window = TimeSpan.FromMilliseconds(70);
    /// 这一段里至少滑这么远才算手在动，惯性的尾巴到不了。
    private const double Least = 0.3;

    private readonly Queue<(TimeSpan At, double Delta)> recent = [];
    private double moved, peak, low;
    private bool isWheel, isSpent;
    private TimeSpan? last, flipped;
    private double before;
    private Touch was;

    public int Index { get; private set; }
    /// 离下一页还差多少，-1 到 1。到头了还能拉，越拉越费劲，能超过 1。翻过、松手以后是 0。
    public double Pull => HasNext(Math.Sign(moved)) ? moved / Distance
        : Math.Sign(moved) * 3.75 * (1 - 1 / (Math.Abs(moved) / Distance * 0.3 + 1));
    public event Action<int>? Stepped;

    /// delta 正是往后一页的方向。at 是手指动的那一刻，不是软件收到的那一刻。
    public void Feed(double delta, TimeSpan at, Touch touch = Touch.Unknown)
    {
        if (delta == 0) return;
        // 系统说得准就听系统的：手指放上来才是新的一次。
        var isTold = touch != Touch.Unknown;
        var isHeld = !isTold && at - flipped < Hold;
        var since = at - last;
        var isFresh = since is not { } gap || gap > Gap || touch == Touch.Began || (touch == Touch.Moving && was == Touch.Coasting);
        // 惯性断了一小下接着来，快慢没变，不是新的一次。把前面的挪过来接上，快慢才看得准。
        if (since > Skip && Math.Abs(delta) / before is > 0.5 and < 1.5) Bridge(since.Value - TimeSpan.FromMilliseconds(16));
        (last, was, before) = (at, touch, Math.Abs(delta));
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
        if (isSpent && (isTold || !IsAgain(isHeld))) return;

        moved += delta;
        var way = Math.Sign(moved);
        if (!HasNext(way))
        {
            // 到头了跟着手指走，松手才放。系统不说什么时候松手的，明显慢下来就当松了。
            var speed = Math.Abs(recent.Sum(r => r.Delta));
            peak = Math.Max(peak, speed);
            if (touch == Touch.Coasting || (!isTold && speed < peak * 0.5)) Release();
            return;
        }
        if (Math.Abs(moved) < Distance) return;
        Spend(at);
        Jump(Index + way);
    }

    /// 手指离开了。到头还拉着的就放掉，后面的惯性不要，不然会一直卡在那等它走完。
    public bool Release()
    {
        if (moved == 0 || HasNext(Math.Sign(moved))) return false;
        Spend(last ?? default);
        moved = 0;
        return true;
    }

    private bool HasNext(int way) => Index + way >= 0 && Index + way < count;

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

    private void Bridge(TimeSpan by)
    {
        for (var i = recent.Count; i > 0; i--)
        {
            var (at, delta) = recent.Dequeue();
            recent.Enqueue((at + by, delta));
        }
    }

    private void Spend(TimeSpan at)
    {
        (flipped, isSpent, peak, low) = (at, true, 0, double.MaxValue);
    }

    private void Begin()
    {
        (moved, isSpent, peak) = (0, false, 0);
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
