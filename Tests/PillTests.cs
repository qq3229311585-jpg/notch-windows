public class PillTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 28, 17, 0, 0, TimeSpan.FromHours(8));

    private readonly Pill pill = new();
    private Settings settings = new();
    private bool isFullscreen;

    private static MediaSession Song(string title = "晴天", bool isPlaying = true, string app = "cloudmusic.exe") => new(app, title, "周杰伦", isPlaying);

    private PillLook At(double seconds, MediaSession? media) => pill.Update(media, isFullscreen, settings, Start.AddSeconds(seconds));

    private bool HasPlayer(double seconds) => pill.HasPlayer(Start.AddSeconds(seconds));

    [Fact]
    public void Starting_to_play_brings_it_out()
    {
        Assert.Equal(PillState.Hidden, At(0, null).State);
        Assert.Equal((PillState.Playing, "晴天"), (At(1, Song()).State, At(1, Song()).Session!.Title));
    }

    [Fact]
    public void Paused_leaves_after_eight_seconds()
    {
        At(0, Song());
        Assert.Equal(PillState.Paused, At(10, Song(isPlaying: false)).State);
        Assert.True(HasPlayer(17));
        Assert.Equal(PillState.Paused, At(17.9, Song(isPlaying: false)).State);
        Assert.Equal(PillState.Hidden, At(18.1, Song(isPlaying: false)).State);
        Assert.False(HasPlayer(18.1));
    }

    [Fact]
    public void Playing_again_within_eight_seconds_just_carries_on()
    {
        At(0, Song());
        At(10, Song(isPlaying: false));
        Assert.Equal(PillState.Playing, At(15, Song()).State);
    }

    [Fact]
    public void Something_already_paused_never_comes_out()
    {
        Assert.Equal(PillState.Hidden, At(0, Song(isPlaying: false)).State);
        Assert.False(HasPlayer(0));
        At(1, Song());
        // 挑到了另一个本来就停着的软件。
        Assert.Equal(PillState.Hidden, At(2, Song(isPlaying: false, app: "chrome.exe")).State);
    }

    [Fact]
    public void A_closed_player_goes_away_after_a_blink()
    {
        At(0, Song());
        Assert.Equal((PillState.Playing, "晴天"), (At(10, null).State, At(10, null).Session!.Title));
        Assert.Equal(PillState.Hidden, At(12, null).State);
    }

    [Fact]
    public void Swiped_away_stays_away_through_songs_of_the_same_app()
    {
        At(0, Song());
        pill.Dismiss();
        Assert.Equal(PillState.Hidden, At(1, Song()).State);
        Assert.Equal(PillState.Hidden, At(2, Song("稻香")).State);
        // 换歌时闪一下不算停过。
        At(3, null);
        At(3.5, Song("七里香", isPlaying: false));
        Assert.Equal(PillState.Hidden, At(4, Song("七里香")).State);
        Assert.True(HasPlayer(4));
    }

    [Fact]
    public void Swiped_away_comes_back_after_stop_and_play()
    {
        At(0, Song());
        pill.Dismiss();
        Assert.Equal(PillState.Hidden, At(1, Song(isPlaying: false)).State);
        Assert.Equal(PillState.Playing, At(4, Song()).State);
    }

    [Fact]
    public void Swiped_away_comes_back_for_another_app()
    {
        At(0, Song());
        pill.Dismiss();
        Assert.Equal(PillState.Playing, At(1, Song("纪录片", app: "bilibili.exe")).State);
    }

    [Fact]
    public void Fullscreen_hides_it_until_you_leave()
    {
        At(0, Song());
        At(10, Song());
        isFullscreen = true;
        Assert.Equal(PillState.Hidden, At(11, Song()).State);
        At(12, Song("稻香"));
        isFullscreen = false;
        Assert.Equal(PillState.Playing, At(13, Song("稻香")).State);
    }

    [Fact]
    public void Switched_off_shows_nothing_but_the_player_is_still_there()
    {
        settings = new() { ShowsPlaying = false };
        Assert.Equal(PillState.Hidden, At(0, Song()).State);
        Assert.Equal(PillState.Hidden, At(2, Song()).State);
        Assert.True(HasPlayer(2));
    }

    [Fact]
    public void The_small_block_shows_when_nothing_plays()
    {
        settings = new() { Rest = RestMode.Visible };
        Assert.Equal(PillState.Empty, At(0, null).State);
        Assert.Equal(PillState.Playing, At(1, Song()).State);
        At(2, Song(isPlaying: false));
        Assert.Equal(PillState.Empty, At(11, Song(isPlaying: false)).State);
        isFullscreen = true;
        Assert.Equal(PillState.Hidden, At(12, null).State);
    }
}
