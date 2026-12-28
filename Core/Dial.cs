namespace Notch.Core;

/// 两根手指左右滑，一格一格地跳。系统不说手指什么时候抬起，也分不清惯性，所以自己判断。
/// isSingle：滑一次最多跳一格，用多大力都一样。
public sealed class Dial(int count, bool isSingle = false)
{
    /// 滑多远跳一格，跟 Mac 上 42 点一个手感。
    public const double Distance = 0.84;
    private static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan Release = TimeSpan.FromMilliseconds(450);
    private static readonly TimeSpan WheelRelease = TimeSpan.FromMilliseconds(800);

    private double moved, peak, previous;
    private int flat;
    private bool isWheel, isCoasting;
    /// 这一次滑动已经跳过了。
    private bool isSpent;
    /// 上一下是什么时候，不要的那些也算：用来分出新的一次滑动。
    private TimeSpan? last;
    /// 过了这个点还没动，就算松手。
    private TimeSpan? settleAt;

    public int Index { get; private set; }
    /// 离下一格还差多少，-1 到 1。
    public double Pull => moved / Distance;
    /// 动过了，还没定。
    public bool IsPending => settleAt is not null;
    public event Action<int>? Stepped;
    public event Action? Settled;

    /// delta 正是往后一格的方向。
    public void Feed(double delta, TimeSpan now)
    {
        var size = Math.Abs(delta);
        if (size == 0) return;
        if (last is not { } before || now - before > Gap)
        {
            isWheel = size >= 1 && size == Math.Floor(size);
            isCoasting = isSpent = false;
            (peak, previous, flat) = (0, 0, 0);
        }
        last = now;
        if (isWheel) { Step(Math.Sign(delta), now); return; }

        var was = previous;
        previous = size;
        if (isCoasting)
        {
            if (size <= was * 1.5) return;
            isCoasting = isSpent = false;
            (peak, flat) = (0, 0);
        }
        flat = size > was ? 0 : flat + 1;
        peak = Math.Max(peak, size);
        if (flat >= 3 && size < peak * 0.6) { isCoasting = true; return; }
        if (isSpent) return;

        // 到头了又往回滑，马上跟手。
        if ((Index == 0 && moved < 0 && delta > 0) || (Index == count - 1 && moved > 0 && delta < 0)) moved = 0;
        moved += delta;
        if (isSingle && Math.Abs(moved) >= Distance && Index + Math.Sign(moved) is var next && next >= 0 && next < count)
        {
            isSpent = true;
            Move(next);
            settleAt = now + Release;
            return;
        }
        while (moved >= Distance && Index < count - 1) { moved -= Distance; Stepped?.Invoke(++Index); }
        while (moved <= -Distance && Index > 0) { moved += Distance; Stepped?.Invoke(--Index); }
        // 到头了只留一点被拉住的感觉。
        if (Index == 0) moved = Math.Max(moved, -Distance * 0.4);
        if (Index == count - 1) moved = Math.Min(moved, Distance * 0.4);
        settleAt = now + Release;
    }

    /// 滚轮一下一格。
    public void Step(int by, TimeSpan now)
    {
        Move(Index + by);
        settleAt = now + WheelRelease;
    }

    /// 点了哪格就是哪格，当场定。
    public void Jump(int index)
    {
        Move(index);
        Settle();
    }

    public void Tick(TimeSpan now)
    {
        if (now >= settleAt) Settle();
    }

    private void Move(int index)
    {
        moved = 0;
        index = Math.Clamp(index, 0, count - 1);
        if (index == Index) return;
        Index = index;
        Stepped?.Invoke(index);
    }

    private void Settle()
    {
        moved = 0;
        settleAt = null;
        Settled?.Invoke();
    }
}
