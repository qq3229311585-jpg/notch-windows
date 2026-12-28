using Notch.Core;

public class FlipTests
{
    static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    /// 一下一下喂进去，每下隔 16 毫秒。返回最后一下的时间。
    static double Feed(Flip flip, double from, params double[] deltas)
    {
        var t = from;
        foreach (var d in deltas) flip.Feed(d, Ms(t += 16));
        return t;
    }

    [Theory, InlineData(0.5), InlineData(2), InlineData(6)] public void 只翻一页时用多大力都只翻一页(double force)
    {
        var flip = new Flip(7);
        // 手指越滑越快，抬起以后一长串惯性。
        double[] hand = [0.2, 0.5, 0.9, 1, 1], tail = [.. Enumerable.Range(0, 60).Select(i => Math.Pow(0.93, i))];
        var t = Feed(flip, 0, [.. hand.Concat(tail).Select(d => d * force)]);
        Assert.Equal(1, flip.Index);
        Feed(flip, t + 200, [.. hand.Select(d => d * force)]);
        Assert.Equal(2, flip.Index);
        Feed(flip, t + 600, [.. hand.Select(d => -d * force)]);
        Assert.Equal(1, flip.Index);
    }

    [Fact] public void 惯性没停又滑一次也算()
    {
        var flip = new Flip(7);
        Feed(flip, 0, [0.5, 1.1, 1.1, .. Enumerable.Range(0, 24).Select(i => Math.Pow(0.9, i)), 0.3, 0.6, 1.1]);
        Assert.Equal(2, flip.Index);
    }

    [Fact] public void 翻页卡一下惯性挤成一堆也只翻一页()
    {
        // 真触摸板：手指 6 下，抬起后惯性慢慢没。第 7 下起软件卡了 100 毫秒，几下同时到。
        foreach (var stall in new[] { 40, 80, 100, 130, 200 })
        {
            var flip = new Flip(7);
            double[] all = [0.2, 0.5, 0.9, 1.1, 1.2, 1.1, .. Enumerable.Range(0, 60).Select(i => Math.Pow(0.94, i))];
            for (var i = 0; i < all.Length; i++)
            {
                var t = i * 16.0;
                if (t is >= 100 && t < 100 + stall) t = 100 + stall;
                flip.Feed(all[i], Ms(t));
            }
            Assert.True(flip.Index == 1, $"卡 {stall} 毫秒，翻了 {flip.Index} 页");
        }
    }

    [Fact] public void 惯性里两下并成一下也只翻一页()
    {
        foreach (var at in Enumerable.Range(8, 25))
        {
            var flip = new Flip(7);
            List<double> all = [0.2, 0.5, 0.9, 1.1, 1.2, 1.1, .. Enumerable.Range(0, 60).Select(i => 1.6 * Math.Pow(0.94, i))];
            all[at] += all[at + 1];
            var t = 0.0;
            for (var i = 0; i < all.Count; i++) { t += 16; if (i != at + 1) flip.Feed(all[i], Ms(t)); }
            Assert.True(flip.Index == 1, $"第 {at} 下并了，翻了 {flip.Index} 页");
        }
    }

    [Fact] public void 连着快滑五次就是五页()
    {
        // 惯性还在走，手指又上去了：惯性断掉，停一小下，再滑。
        foreach (var rest in new[] { 32, 64, 96, 200 })
        {
            var flip = new Flip(7);
            var t = 0.0;
            for (var n = 0; n < 5; n++) t = Feed(flip, t + rest, [0.2, 0.5, 0.9, 1.1, 1.2, 1.1, .. Enumerable.Range(0, 14).Select(i => Math.Pow(0.94, i))]);
            Assert.True(flip.Index == 5, $"隔 {rest} 毫秒，翻了 {flip.Index} 页");
        }
    }

    [Fact] public void 手指忽快忽慢也只翻一页()
    {
        var random = new Random(1);
        for (var n = 0; n < 300; n++)
        {
            var flip = new Flip(7);
            var force = 0.4 + random.NextDouble() * 4;
            double[] hand = [0.2, 0.5, 0.9, 1.1, 1.2, 1.1], tail = [.. Enumerable.Range(0, 70).Select(i => Math.Pow(0.94, i))];
            Feed(flip, 0, [.. hand.Concat(tail).Select(d => d * force * (0.7 + random.NextDouble() * 0.6))]);
            Assert.True(flip.Index == 1, $"第 {n} 回，力气 {force:0.0}，翻了 {flip.Index} 页");
        }
    }

    [Fact] public void 没滑够不翻到头了只拉一点()
    {
        var flip = new Flip(3);
        Feed(flip, 0, 0.3, 0.3);
        Assert.Equal(0, flip.Index);
        Assert.Equal(0.6 / 0.84, flip.Pull, 3);
        Feed(flip, 600, -0.3, -0.3);
        Assert.InRange(flip.Pull, -0.8, -0.5);
    }

    [Fact] public void 到头了手指拉着就跟着松手才放()
    {
        var flip = new Flip(3);
        var t = 0.0;
        flip.Feed(-0.2, Ms(t), Touch.Began);
        var pull = 0.0;
        for (var i = 0; i < 40; i++)
        {
            flip.Feed(-0.15, Ms(t += 16), Touch.Moving);
            Assert.True(flip.Pull < pull, "越拉越远，不会自己回去");
            pull = flip.Pull;
        }
        Assert.InRange(pull, -3.75, -1.5);
        // 手停在那不动，也不松。
        flip.Feed(-0.02, Ms(t += 900), Touch.Moving);
        Assert.True(flip.Pull < 0);
        Assert.True(flip.Release());
        Assert.Equal(0, flip.Pull);
        for (var i = 0; i < 40; i++) flip.Feed(-Math.Pow(0.94, i), Ms(t += 16), Touch.Coasting);
        Assert.Equal((0, 0.0), (flip.Index, flip.Pull));
    }

    [Fact] public void 到头了没说松手的惯性一慢下来就放马上往回滑照样翻()
    {
        var flip = new Flip(3);
        var t = Feed(flip, 0, [-0.2, -0.5, -0.9, -1.1, .. Enumerable.Range(0, 60).Select(i => -Math.Pow(0.94, i))]);
        Assert.Equal((0, 0.0), (flip.Index, flip.Pull));
        Feed(flip, t + 200, 0.3, 0.5, 0.5);
        Assert.Equal(1, flip.Index);
    }

    [Fact] public void 滚轮一下一页触摸板头一下碰巧整也不乱跳()
    {
        var flip = new Flip(7);
        foreach (var at in new[] { 0, 90, 300, 900 }) flip.Feed(1, Ms(at));
        Assert.Equal(4, flip.Index);
        flip = new Flip(7);
        Feed(flip, 0, [1, 1.1, 1.3, 2, .. Enumerable.Range(0, 60).Select(i => 1.5 * Math.Pow(0.94, i))]);
        Assert.Equal(1, flip.Index);
    }

    [Fact] public void 惯性断了一小下接着来不算新的()
    {
        foreach (var pause in new[] { 30, 60, 80, 100 })
            foreach (var after in new[] { 10, 16, 24, 32 })
            {
                var flip = new Flip(7);
                double[] tail = [.. Enumerable.Range(0, 60).Select(i => 2.5 * Math.Pow(0.94, i))];
                var t = Feed(flip, 0, [0.5, 1.25, 2.25, 2.75, 3, 2.75, .. tail[..after]]);
                Feed(flip, t + pause, tail[after..]);
                Assert.True(flip.Index == 1, $"第 {after} 下断 {pause} 毫秒，翻了 {flip.Index} 页");
            }
    }

    [Fact] public void 系统说了手指和惯性就照它的()
    {
        var flip = new Flip(7);
        var t = 0.0;
        // 一下紧接一下，中间不停，惯性里还忽快忽慢，全听系统的。
        for (var n = 0; n < 4; n++)
        {
            flip.Feed(0.3, Ms(t += 16), Touch.Began);
            foreach (var d in new[] { 0.5, 1, 1.2 }) flip.Feed(d, Ms(t += 16), Touch.Moving);
            foreach (var d in new[] { 1.5, 0.2, 2, 0.1, 1.5 }) flip.Feed(d, Ms(t += 16), Touch.Coasting);
        }
        Assert.Equal(4, flip.Index);
    }
}
