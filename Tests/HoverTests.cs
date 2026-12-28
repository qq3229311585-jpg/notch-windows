public class HoverTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 28, 17, 0, 0, TimeSpan.FromHours(8));
    private readonly Hover hover = new();

    private bool Open(double seconds, bool isPointed = true, bool hasPill = true) => hover.ShouldOpen(isPointed, hasPill, Start.AddSeconds(seconds));
    private bool Close(double seconds, bool isPointed) => hover.ShouldClose(isPointed, Start.AddSeconds(seconds));

    [Fact]
    public void A_pill_opens_sooner_than_the_bare_edge()
    {
        Assert.False(Open(0));
        Assert.False(Open(0.29));
        Assert.True(Open(0.31));
        Assert.False(Open(1, isPointed: false));
        Assert.False(Open(2, hasPill: false));
        Assert.False(Open(2.35, hasPill: false));
        Assert.True(Open(2.41, hasPill: false));
    }

    [Fact]
    public void Passing_by_does_not_open()
    {
        Open(0);
        Open(0.2, isPointed: false);
        Assert.False(Open(0.4));
    }

    [Fact]
    public void Closes_after_the_mouse_has_been_gone_a_moment()
    {
        Assert.False(Close(0, false));
        Assert.False(Close(0.3, false));
        Assert.False(Close(0.35, true));
        Assert.False(Close(0.5, false));
        Assert.True(Close(0.91, false));
    }

    [Fact]
    public void After_being_put_away_the_mouse_has_to_leave_first()
    {
        hover.Block();
        Assert.False(Open(0));
        Assert.False(Open(5));
        Open(6, isPointed: false);
        Assert.False(Open(7));
        Assert.True(Open(7.4));
    }

    [Fact]
    public void A_reminder_waits_until_the_mouse_rests()
    {
        bool Still(double seconds, double x, bool isBusy = false) => hover.IsStill((x, 0), isBusy, Start.AddSeconds(seconds));
        Assert.False(Still(0, 10));
        Assert.False(Still(1.4, 10));
        Assert.True(Still(1.5, 10));
        // 动一下、滑一下、拖一下都重新算。
        Assert.False(Still(1.6, 11));
        Assert.False(Still(3, 11, isBusy: true));
        Assert.False(Still(4.4, 11));
        Assert.True(Still(4.5, 11));
    }
}
