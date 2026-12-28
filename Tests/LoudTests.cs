public class LoudTests
{
    static readonly DateTimeOffset Start = new(2026, 12, 29, 1, 0, 0, TimeSpan.FromHours(8));
    readonly Loud loud = new();

    /// 每半秒看一次，跟真的一样。返回最后露的是谁。
    string? Run(double from, double to, params Noise[] noises)
    {
        for (var t = from; t <= to; t += 0.5) loud.Update(noises, Start.AddSeconds(t));
        return loud.Current;
    }

    static Noise On(string app, bool mic = false) => new(app, true, mic);

    [Fact] public void 连着响三秒才露()
    {
        Assert.Null(Run(0, 2.5, On("msedge.exe")));
        Assert.Equal("msedge.exe", Run(3, 3, On("msedge.exe")));
    }

    [Fact] public void 提示音一声一声的不露()
    {
        for (var t = 0; t < 60; t += 5) Assert.Null(Run(t, t + 1, On("chrome.exe")));
    }

    [Fact] public void 中间断一下不算停安静四秒才收()
    {
        Run(0, 1, On("chrome.exe"));
        Run(1.5, 2);
        Assert.Equal("chrome.exe", Run(2.5, 3, On("chrome.exe")));
        Assert.Equal("chrome.exe", Run(3.5, 6.5));
        Assert.Null(Run(7, 7));
        // 收了以后要重新连着响三秒。
        Assert.Null(Run(7.5, 10, On("chrome.exe")));
        Assert.NotNull(Run(10.5, 10.5, On("chrome.exe")));
    }

    [Theory]
    [InlineData("WeChat.exe")] [InlineData("wemeetapp.exe")] [InlineData("Teams.exe")] [InlineData("Zoom.exe")]
    [InlineData("QQ.exe")] [InlineData("LeagueClient.exe")] [InlineData("steam.exe")] [InlineData("explorer.exe")]
    [InlineData("msedgewebview2.exe")] [InlineData("没见过的.exe")]
    public void 聊天会议游戏和不认识的都不露(string app) => Assert.Null(Run(0, 30, On(app)));

    [Theory]
    [InlineData("msedge.exe", "Edge")] [InlineData("douyin.exe", "抖音")] [InlineData("cloudmusic.exe", "网易云音乐")]
    public void 看视频听歌的露出来名字认得(string app, string name)
    {
        var session = Loud.Session(Run(0, 3, On(app))!, null);
        Assert.Equal((name, MediaKind.Music, true), (session.Title, session.Kind, session.IsPlaying));
    }

    [Theory]
    [InlineData("360chrome.exe", "360 极速浏览器")] [InlineData("360se.exe", "360 浏览器")] [InlineData("chrome.exe", "Chrome")]
    [InlineData("SogouExplorer.exe", "搜狗浏览器")] [InlineData("quark.exe", "夸克")] [InlineData("brave.exe", "Brave")]
    [InlineData("opera.exe", "Opera")] [InlineData("vivaldi.exe", "Vivaldi")] [InlineData("QQBrowser.exe", "QQ 浏览器")] [InlineData("wmplayer.exe", "媒体播放器")]
    public void 名字不认错(string app, string name) => Assert.Equal(name, MediaApps.NameOf(app));

    [Fact] public void 浏览器在开会不露正露着也马上收()
    {
        Assert.Null(Run(0, 30, On("chrome.exe", mic: true)));
        // 声音和麦克风是分开报的两条。
        Assert.Null(Run(31, 60, On("chrome.exe"), new("chrome.exe", false, true)));
        Assert.NotNull(Run(61, 65, On("chrome.exe")));
        Assert.Null(Run(65.5, 65.5, On("chrome.exe"), new("chrome.exe", false, true)));
        // 别的软件用麦克风不碍事。
        Assert.NotNull(Run(66, 70, On("chrome.exe"), new("wemeetapp.exe", false, true)));
    }

    [Fact] public void 两个都在响不来回跳先停了才换()
    {
        Run(0, 3, On("chrome.exe"));
        Assert.Equal("chrome.exe", Run(3.5, 20, On("chrome.exe"), On("douyin.exe")));
        Assert.Equal("chrome.exe", Run(20.5, 23.5, On("douyin.exe")));
        Assert.Equal("douyin.exe", Run(24, 24, On("douyin.exe")));
    }

    [Fact] public void 有了播放信息就从头算()
    {
        Run(0, 3, On("chrome.exe"));
        loud.Reset();
        Assert.Null(Run(3.5, 6, On("chrome.exe")));
    }

    [Fact] public void 药丸一直露着停了才收上滑收走就不再出来()
    {
        var pill = new Pill();
        var session = Loud.Session("msedge.exe", [1]);
        PillLook At(double s, MediaSession? m) => pill.Update(m, false, new(), Start.AddSeconds(s));
        Assert.Equal(At(0, session), At(1, Loud.Session("msedge.exe", session.Cover)));
        Assert.Equal(PillState.Playing, At(60, session).State);
        Assert.True(pill.HasPlayer(Start.AddSeconds(60)));
        pill.Dismiss();
        Assert.Equal(PillState.Hidden, At(70, session).State);
        At(80, null);
        Assert.Equal(PillState.Hidden, At(82, null).State);
        Assert.Equal(PillState.Playing, At(90, session).State);
    }
}
