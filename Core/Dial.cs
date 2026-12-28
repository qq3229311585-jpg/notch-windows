namespace Notch.Core;

/// 两根手指左右滑，一格一格地跳。系统不说手指什么时候抬起，也分不清惯性，所以自己判断。
public sealed class Dial(int count)
{
    /// 滑多远跳一格，跟 Mac 上 42 点一个手感。
    public const double Distance = 0.84;
    private static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan Release = TimeSpan.FromMilliseconds(450);
    private static readonly TimeSpan WheelRelease = TimeSpan.FromMilliseconds(1200);
    /// 滚轮停在起点上时多等一会儿再收，不然来回滚几下刻度就一闪一闪。
    private static readonly TimeSpan WheelRest = TimeSpan.FromMilliseconds(2500);

    private double moved, peak, previous;
    private int flat;
    private bool isWheel, isCoasting;
    /// 刻度亮着没有。滚轮的第一下只把它亮出来，碰一下不能就选上了。
    private bool isAwake;
    /// 上一下是什么时候，不要的那些也算：用来分出新的一次滑动。
    private TimeSpan? last;
    /// 过了这个点还没动，就算松手。
    private TimeSpan? settleAt;

    /// 鼠标移出去多久才定下，手抖滑出去一下不算。
    private static readonly TimeSpan Leaving = TimeSpan.FromMilliseconds(300);
    private bool isHeld;

    /// 鼠标还在上面：一直等着他调，不管停多久都不定。移出去才按停着的那格定下。
    public void Hold(bool isOver, TimeSpan now)
    {
        if (isOver == isHeld) return;
        isHeld = isOver;
        if (!isOver && settleAt is not null) settleAt = now + Leaving;
    }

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
            isCoasting = false;
            (peak, previous, flat) = (0, 0, 0);
        }
        last = now;
        if (isWheel)
        {
            if (isAwake) Step(Math.Sign(delta), now);
            else (isAwake, settleAt) = (true, now + WheelRest);
            return;
        }
        isAwake = true;

        var was = previous;
        previous = size;
        if (isCoasting)
        {
            if (size <= was * 1.5) return;
            isCoasting = false;
            (peak, flat) = (0, 0);
        }
        flat = size > was ? 0 : flat + 1;
        peak = Math.Max(peak, size);
        if (flat >= 3 && size < peak * 0.6) { isCoasting = true; return; }

        // 到头了又往回滑，马上跟手。
        if ((Index == 0 && moved < 0 && delta > 0) || (Index == count - 1 && moved > 0 && delta < 0)) moved = 0;
        moved += delta;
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
        settleAt = now + (Index == 0 ? WheelRest : WheelRelease);
    }

    /// 点了哪格就是哪格，当场定。
    public void Jump(int index)
    {
        Move(index);
        Settle();
    }

    public void Tick(TimeSpan now)
    {
        if (!(now >= settleAt)) return;
        if (!isHeld) { Settle(); return; }
        // 手停了、鼠标还在：光点回到那一格正中间，接着往哪边滑都一样跟手。
        moved = 0;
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
        isAwake = false;
        Settled?.Invoke();
    }
}
