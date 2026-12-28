public class PlaybackTests
{
    static readonly DateTimeOffset T = new(2026, 12, 28, 17, 0, 0, TimeSpan.FromHours(8));
    static MediaSession Song(bool playing, int position = 30, int duration = 200) =>
        new("app", "歌", "", playing, TimeSpan.FromSeconds(position), TimeSpan.FromSeconds(duration)) { At = T };

    [Fact] public void 正在放的要加上过去的时间() => Assert.Equal(TimeSpan.FromSeconds(40), Song(true).Now(T.AddSeconds(10)));

    [Fact] public void 停着的位置不动() => Assert.Equal(TimeSpan.FromSeconds(30), Song(false).Now(T.AddHours(1)));

    [Fact] public void 不超过总长也不小于零()
    {
        Assert.Equal(TimeSpan.FromSeconds(200), Song(true).Now(T.AddHours(1)));
        Assert.Equal(TimeSpan.Zero, Song(true).Now(T.AddSeconds(-60)));
    }

    [Fact] public void 没有总长就一直往后走() => Assert.Equal(TimeSpan.FromSeconds(3630), Song(true, duration: 0).Now(T.AddHours(1)));

    [Fact] public void 同一份封面的两次读数算没变()
    {
        byte[] cover = [1, 2, 3];
        Assert.Equal(Song(true) with { Cover = cover }, Song(true) with { Cover = cover });
        Assert.NotEqual(Song(true) with { Cover = cover }, Song(true) with { Cover = [1, 2, 3] });
    }

    [Theory]
    [InlineData("com.apple.Music", "Apple Music", MediaKind.Music)]
    [InlineData("com.netease.163music", "网易云音乐", MediaKind.Music)]
    [InlineData("com.tencent.QQMusicMac", "QQ 音乐", MediaKind.Music)]
    [InlineData("com.spotify.client", "Spotify", MediaKind.Music)]
    [InlineData("tv.danmaku.bilianime", "哔哩哔哩", MediaKind.Video)]
    [InlineData("com.bilibili.bilibiliPC", "哔哩哔哩", MediaKind.Video)]
    [InlineData("com.apple.Safari", "Safari", null)]
    [InlineData("com.google.Chrome", "Chrome", null)]
    [InlineData("com.microsoft.edgemac", "Edge", null)]
    public void 认得Mac上的软件(string app, string name, MediaKind? kind)
    {
        Assert.Equal(name, MediaApps.NameOf(app));
        Assert.Equal(kind, MediaApps.KindOf(app));
    }
}
