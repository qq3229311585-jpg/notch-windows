public class DialTests
{
    static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);
    static (Dial Dial, List<int> Steps, Func<int> Settled) Make(int count = 4)
    {
        var dial = new Dial(count);
        var steps = new List<int>();
        var settled = 0;
        dial.Stepped += steps.Add;
        dial.Settled += () => settled++;
        return (dial, steps, () => settled);
    }

    /// 一下一下喂进去，每下隔 16 毫秒。返回最后一下的时间。
    static double Feed(Dial dial, double from, params double[] deltas)
    {
        var t = from;
        foreach (var d in deltas) dial.Feed(d, Ms(t += 16));
        return t;
    }

    [Fact] public void 滑够一段跳一格剩下的接着累计()
    {
        var (dial, steps, _) = Make();
        Feed(dial, 0, 0.3, 0.3);
        Assert.Empty(steps);
        Assert.Equal(0.6 / 0.84, dial.Pull, 3);
        Feed(dial, 32, 0.3);
        Assert.Equal([1], steps);
        Assert.Equal(0.06 / 0.84, dial.Pull, 3);
    }

    [Fact] public void 一下很大能连跳几格()
    {
        var (dial, steps, _) = Make();
        dial.Feed(1.8, Ms(0));
        Assert.Equal([1, 2], steps);
    }

    [Fact] public void 到头就停住往回马上跟手()
    {
        var (dial, steps, _) = Make();
        Feed(dial, 0, 1.5, 1.5, 1.5, 1.5);
        Assert.Equal(3, dial.Index);
        Assert.True(dial.Pull is > 0 and <= 0.41);
        Feed(dial, 64, -0.9);
        Assert.Equal(2, dial.Index);
        Feed(dial, 500, -1.7, -1.7, -1.7);
        Assert.Equal(0, dial.Index);
        Assert.True(dial.Pull is < 0 and >= -0.41);
    }

    [Fact] public void 惯性的尾巴不要()
    {
        var (dial, _, _) = Make(7);
        var t = Feed(dial, 0, 0.3, 0.5, 0.6);
        Feed(dial, t, 0.5, 0.4, 0.3, 0.3, 0.3, 0.3, 0.3, 0.3, 0.3, 0.3, 0.3);
        // 0.3+0.5+0.6+0.5+0.4 = 2.3，后面的小尾巴一概不算。
        Assert.Equal(2, dial.Index);
        Assert.Equal((2.3 - 2 * 0.84) / 0.84, dial.Pull, 3);
    }

    [Fact] public void 手指又快起来就接着算()
    {
        var (dial, _, _) = Make(7);
        var t = Feed(dial, 0, 0.6, 0.4, 0.3, 0.2);
        var held = dial.Pull + dial.Index;
        t = Feed(dial, t, 0.1);
        Assert.Equal(held, dial.Pull + dial.Index, 6);
        Feed(dial, t, 0.5);
        Assert.Equal(held + 0.5 / 0.84, dial.Pull + dial.Index, 6);
    }

    [Fact] public void 慢慢匀速滑不当惯性()
    {
        var (dial, _, _) = Make();
        Feed(dial, 0, [.. Enumerable.Repeat(0.1, 10)]);
        Assert.Equal(1, dial.Index);
    }

    [Fact] public void 停一下再滑是新的一次()
    {
        var (dial, _, _) = Make(7);
        var t = Feed(dial, 0, 0.9, 0.5, 0.4, 0.2, 0.2);
        var before = dial.Index;
        Feed(dial, t + 150, 0.2, 0.2, 0.9);
        Assert.Equal(before + 1, dial.Index);
    }

    [Fact] public void 停够450毫秒才算松手只算一次()
    {
        var (dial, _, settled) = Make();
        var t = Feed(dial, 0, 0.5, 0.5);
        dial.Tick(Ms(t + 449));
        Assert.Equal(0, settled());
        Assert.True(dial.IsPending);
        dial.Tick(Ms(t + 450));
        dial.Tick(Ms(t + 900));
        Assert.Equal(1, settled());
        Assert.Equal(0, dial.Pull);
        Assert.Equal(1, dial.Index);
    }

    [Fact] public void 惯性不拖住松手()
    {
        var (dial, _, settled) = Make();
        var t = Feed(dial, 0, 0.6, 0.6);
        for (var i = 0; i < 40; i++) { t = Feed(dial, t, 0.05); dial.Tick(Ms(t)); }
        Assert.Equal(1, settled());
    }

    [Fact] public void 滚轮一下一格停800毫秒定()
    {
        var (dial, steps, settled) = Make();
        dial.Feed(1, Ms(0));
        dial.Feed(1, Ms(300));
        dial.Feed(-1, Ms(500));
        Assert.Equal([1, 2, 1], steps);
        dial.Tick(Ms(1299));
        Assert.Equal(0, settled());
        dial.Tick(Ms(1300));
        Assert.Equal(1, settled());
    }

    [Fact] public void 点哪格当场定()
    {
        var (dial, steps, settled) = Make();
        dial.Jump(3);
        Assert.Equal([3], steps);
        Assert.Equal(1, settled());
        Assert.False(dial.IsPending);
    }

    [Theory, InlineData(0.5), InlineData(2), InlineData(6)] public void 只翻一页时用多大力都只翻一页(double force)
    {
        var dial = new Dial(7, isSingle: true);
        // 手指越滑越快，抬起以后一长串惯性。
        double[] hand = [0.2, 0.5, 0.9, 1, 1], tail = [.. Enumerable.Range(0, 60).Select(i => Math.Pow(0.93, i))];
        var t = Feed(dial, 0, [.. hand.Concat(tail).Select(d => d * force)]);
        Assert.Equal(1, dial.Index);
        Feed(dial, t + 200, [.. hand.Select(d => d * force)]);
        Assert.Equal(2, dial.Index);
        Feed(dial, t + 600, [.. hand.Select(d => -d * force)]);
        Assert.Equal(1, dial.Index);
    }

    [Fact] public void 惯性没停又滑一次也算()
    {
        var dial = new Dial(7, isSingle: true);
        Feed(dial, 0, 0.5, 1, 1, 0.8, 0.6, 0.5, 0.4, 0.3, 0.2, 0.5, 0.9);
        Assert.Equal(2, dial.Index);
    }
}
