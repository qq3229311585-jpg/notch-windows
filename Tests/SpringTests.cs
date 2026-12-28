public class SpringTests
{
    private const double Frame = 1.0 / 60;

    private static List<double> Run(Spring spring, double seconds)
    {
        var seen = new List<double>();
        for (var t = 0.0; t < seconds; t += Frame)
        {
            spring.Step(Frame);
            seen.Add(spring.Value);
        }
        return seen;
    }

    [Fact]
    public void Arrives_and_rests()
    {
        var spring = new Spring(92);
        spring.Aim(364, 0.45, 0.15);
        var seen = Run(spring, 1.2);
        Assert.True(spring.IsResting);
        Assert.Equal(364, spring.Value);
        // 弹一点点，不过头太多。
        Assert.InRange(seen.Max(), 364, 368);
        // 停稳以后再走也不动，不会再要重画。
        spring.Step(1);
        Assert.Equal((364.0, 0.0), (spring.Value, spring.Velocity));
    }

    [Fact]
    public void Without_bounce_never_overshoots()
    {
        var spring = new Spring(364);
        spring.Aim(92, 0.38, 0);
        var seen = Run(spring, 1.2);
        Assert.True(seen.Min() >= 92);
        Assert.True(spring.IsResting);
    }

    [Fact]
    public void Changing_its_mind_halfway_is_seamless()
    {
        var spring = new Spring(364);
        spring.Aim(92, 0.38, 0);
        Run(spring, 0.12);
        var (value, velocity) = (spring.Value, spring.Velocity);
        Assert.True(velocity < 0);
        spring.Aim(364, 0.45, 0.15);
        Assert.Equal((value, velocity), (spring.Value, spring.Velocity));
        // 马上的下一小步：位置和速度都接着原来的走。
        spring.Step(0.001);
        Assert.InRange(spring.Value, value + velocity * 0.001 - 0.1, value + velocity * 0.001 + 0.1);
        Assert.InRange(spring.Velocity, velocity, velocity + 100);
        Run(spring, 1.2);
        Assert.Equal(364, spring.Value);
    }

    [Fact]
    public void Uneven_frames_end_up_the_same()
    {
        var (one, many) = (new Spring(0), new Spring(0));
        one.Aim(100, 0.4, 0.1);
        many.Aim(100, 0.4, 0.1);
        one.Step(0.1);
        for (var i = 0; i < 10; i++) many.Step(0.01);
        Assert.Equal(one.Value, many.Value, 6);
        Assert.Equal(one.Velocity, many.Velocity, 4);
    }
}
