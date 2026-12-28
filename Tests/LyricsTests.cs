using System.Net;
using System.Text;
using Notch.Core;

namespace Notch.Tests;

public class LyricsTests
{
    private sealed class FakeSite(Func<Uri, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage ask, CancellationToken stop)
        {
            Asked.Add(Uri.UnescapeDataString(ask.RequestUri!.Query));
            return Task.FromResult(answer(ask.RequestUri));
        }
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    private static string Song(string name, string artist, int seconds, string line) =>
        $$"""{"trackName":"{{name}}","artistName":"{{artist}}","duration":{{seconds}},"syncedLyrics":"[00:01.00]{{line}}"}""";
    private static string Simplify(string text) => text.Replace('愛', '爱').Replace('詞', '词').Replace('倫', '伦');
    private static string Traditional(string text) => text.Replace('爱', '愛').Replace('词', '詞').Replace('伦', '倫');

    private readonly string folder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
    private LyricFinder Finder(FakeSite site) => new(folder, Simplify, Traditional, site);
    private static readonly TimeSpan Length = TimeSpan.FromSeconds(200);

    [Fact]
    public void Reads_stamps_in_any_shape_and_repeats()
    {
        var lines = Lyrics.Parse("[ti:名字]\r\n[00:12.50]第一句\r[01:02.123][00:20]副歌的詞\n[00:30.00]\n没时间的", Simplify);
        Assert.Equal([new(TimeSpan.FromSeconds(12.5), "第一句"), new(TimeSpan.FromSeconds(20), "副歌的词"), new(TimeSpan.FromSeconds(62.123), "副歌的词")], lines);
    }

    [Fact]
    public void Leaves_japanese_as_it_is() => Assert.Equal("愛してる", Lyrics.Parse("[00:01.00]愛してる", Simplify)[0].Text);

    [Fact]
    public void Knows_which_line_is_being_sung()
    {
        LyricLine[] lines = [new(TimeSpan.FromSeconds(5), "一"), new(TimeSpan.FromSeconds(10), "二"), new(TimeSpan.FromSeconds(15), "三")];
        Assert.Equal([0, 0, 0, 1, 2], new[] { 0, 5, 9.9, 10, 99 }.Select(s => Lyrics.At(lines, TimeSpan.FromSeconds(s))));
    }

    [Theory]
    [InlineData("某首歌 (Live)", "某首歌")]
    [InlineData("《某首歌》【官方 MV】", "某首歌")]
    [InlineData("Some Song - 2011 Remaster", "Some Song")]
    [InlineData("Some Song feat. Someone", "Some Song")]
    [InlineData("（序）", "（序）")]
    [InlineData("A - B", "A - B")]
    public void Drops_what_is_not_the_name(string title, string clean) => Assert.Equal(clean, Lyrics.Clean(title));

    [Fact]
    public async Task Picks_the_same_song_with_the_same_length()
    {
        var site = new FakeSite(_ => Json($"[{Song("某首歌", "别人", 260, "别人唱的")},{Song("某首歌", "周杰倫", 230, "现场")},{Song("某首歌", "周杰倫", 201, "对的")}]"));
        Assert.Equal("对的", (await Finder(site).FindAsync("某首歌", "周杰伦", Length, default))![0].Text);
        // 只发歌名和歌手。
        Assert.Equal(["?track_name=某首歌&artist_name=周杰伦"], site.Asked);
    }

    [Fact]
    public async Task Would_rather_have_none_than_a_wrong_one()
    {
        var site = new FakeSite(_ => Json($"[{Song("某首歌", "别人", 195, "翻唱")},{Song("另一首", "周杰伦", 200, "别的歌")},{Song("某首歌", "周杰伦", 240, "加长版")}]"));
        Assert.Empty((await Finder(site).FindAsync("某首歌", "周杰伦", Length, default))!);
    }

    [Fact]
    public async Task Tries_traditional_then_the_name_alone_and_asks_only_once()
    {
        var site = new FakeSite(u => Json(u.Query.Contains("artist") ? "[]" : $"[{Song("愛", "Jay Chou", 199, "找到了")}]"));
        using var finder = Finder(site);
        Assert.Equal("找到了", (await finder.FindAsync("爱", "周杰伦", Length, default))![0].Text);
        Assert.Equal(["?track_name=爱&artist_name=周杰伦", "?track_name=愛&artist_name=周杰倫", "?track_name=爱"], site.Asked);
        await Finder(site).FindAsync("爱", "周杰伦", Length, default);
        Assert.Equal(3, site.Asked.Count);
    }

    [Fact]
    public async Task Remembers_that_there_is_none_but_not_that_the_net_was_down()
    {
        var isDown = true;
        var site = new FakeSite(_ => isDown ? new(HttpStatusCode.BadGateway) : Json("[]"));
        using var finder = Finder(site);
        Assert.Null(await finder.FindAsync("某首歌", "谁", Length, default));
        isDown = false;
        Assert.Empty((await finder.FindAsync("某首歌", "谁", Length, default))!);
        var count = site.Asked.Count;
        Assert.Empty((await finder.FindAsync("某首歌", "谁", Length, default))!);
        Assert.Equal(count, site.Asked.Count);
    }

    [Fact]
    public async Task Stops_asking_when_told_to_wait()
    {
        var site = new FakeSite(_ => { var busy = new HttpResponseMessage(HttpStatusCode.TooManyRequests); busy.Headers.RetryAfter = new(TimeSpan.FromMinutes(5)); return busy; });
        using var finder = Finder(site);
        Assert.Null(await finder.FindAsync("一", "谁", Length, default));
        Assert.Null(await finder.FindAsync("二", "谁", Length, default));
        Assert.Single(site.Asked);
    }

    [Fact]
    public void Only_asks_about_things_that_look_like_songs()
    {
        static MediaSession Playing(string app, string artist, int seconds) => new(app, "名字", artist, true, default, TimeSpan.FromSeconds(seconds), MediaKind.Music);
        Assert.True(LyricFinder.IsSong(Playing("chrome", "谁", 240)));
        Assert.False(LyricFinder.IsSong(Playing("chrome", "", 240)));
        Assert.False(LyricFinder.IsSong(Playing("chrome", "谁", 1800)));
        Assert.False(LyricFinder.IsSong(Playing("bilibili.exe", "谁", 240)));
    }
}
