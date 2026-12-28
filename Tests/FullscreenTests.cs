using Notch.Core;

namespace Notch.Tests;

public class FullscreenTests
{
    private static readonly Area Screen = new(0, 0, 1920, 1080), Work = new(0, 0, 1920, 1040), Other = new(1920, 0, 3840, 1080);
    private static readonly Pane Movie = new(Screen, false, false), Maximized = new(new(-8, -8, 1928, 1048), true, true), Small = new(new(300, 200, 900, 700), true, false);

    private static int Find(params Pane[] panes) => Fullscreen.Find(Screen, Work, panes);

    [Fact]
    public void Another_screen_going_fullscreen_does_not_count() => Assert.Equal(-1, Find(new(Other, false, false), Small));

    [Fact]
    public void A_movie_counts_even_under_a_small_window() => Assert.Equal(1, Find(Small, Movie));

    [Fact]
    public void A_maximized_window_is_not_fullscreen()
    {
        Assert.Equal(-1, Find(Maximized));
        // 切出来以后，全屏的游戏还在底下。
        Assert.Equal(-1, Find(Maximized, Movie));
        // 任务栏自己藏起来时。
        Assert.Equal(-1, Find(new Pane(new(-8, -8, 1928, 1088), true, true)));
    }

    [Fact]
    public void A_maximized_browser_that_goes_fullscreen_counts() => Assert.Equal(0, Find(new Pane(Screen, false, true)));

    [Fact]
    public void An_empty_desktop_is_not_fullscreen() => Assert.Equal(-1, Find());
}
