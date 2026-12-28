public class ReminderTests
{
    static readonly DateTimeOffset T = new(2026, 12, 28, 17, 0, 0, TimeSpan.FromHours(8));
    static readonly Surroundings Here = new(false, false);
    static ReminderQueue Queue(Settings? s = null, params Reminder[] items)
    {
        var q = new ReminderQueue(s ?? new());
        q.Update(items.Length > 0 ? items : [new("a", "取快递", T)]);
        return q;
    }

    [Fact] public void 到点才弹()
    {
        var q = Queue();
        Assert.Null(q.Tick(T.AddSeconds(-1), Here));
        Assert.Equal("a", q.Tick(T, Here)?.Id);
        Assert.Null(q.Tick(T, Here));
    }

    [Fact] public void 没人理十分钟后再弹一次就不弹了()
    {
        var q = Queue();
        q.Tick(T, Here); q.Ignore(T);
        Assert.Null(q.Tick(T.AddMinutes(9), Here));
        Assert.NotNull(q.Tick(T.AddMinutes(10), Here));
        q.Ignore(T.AddMinutes(10));
        Assert.Null(q.Tick(T.AddHours(2), Here));
        Assert.Single(q.Pending);
    }

    [Fact] public void 推迟以后照样能再弹两次()
    {
        var q = Queue();
        q.Tick(T, Here); q.Ignore(T);
        q.Tick(T.AddMinutes(10), Here); q.Snooze(T.AddMinutes(10), 5);
        Assert.Null(q.Tick(T.AddMinutes(14), Here));
        Assert.NotNull(q.Tick(T.AddMinutes(15), Here));
        q.Ignore(T.AddMinutes(15));
        Assert.NotNull(q.Tick(T.AddMinutes(25), Here));
    }

    [Fact] public void 勾掉就不再弹日历重读也不回来()
    {
        var q = Queue();
        q.Tick(T, Here); q.Complete();
        q.Update([new("a", "取快递", T)]);
        Assert.Null(q.Tick(T.AddDays(1), Here));
        Assert.Empty(q.Pending);
    }

    [Fact] public void 改了时间就当新的()
    {
        var q = Queue();
        q.Tick(T, Here); q.Complete();
        q.Update([new("a", "取快递", T.AddHours(1))]);
        Assert.NotNull(q.Tick(T.AddHours(1), Here));
    }

    [Fact] public void 正弹着的在手机上删了就收走()
    {
        var q = Queue();
        q.Tick(T, Here); q.Update([]);
        Assert.Null(q.Current);
    }

    [Fact] public void 全屏听设置的()
    {
        var full = new Surroundings(true, false);
        var q = Queue();
        Assert.Null(q.Tick(T, full));
        Assert.NotNull(q.Tick(T.AddMinutes(30), Here));
        Assert.NotNull(Queue(new() { Fullscreen = FullscreenMode.Show }).Tick(T, full));
    }

    [Fact] public void 人不在等回来再弹()
    {
        var q = Queue(new() { Fullscreen = FullscreenMode.Show });
        Assert.Null(q.Tick(T, new(false, true)));
        Assert.NotNull(q.Tick(T.AddHours(1), Here));
    }

    [Fact] public void 同时到点一条完了再下一条()
    {
        var q = Queue(null, new Reminder("b", "交材料", T), new Reminder("a", "取快递", T));
        Assert.Equal("a", q.Tick(T, Here)?.Id);
        q.Complete();
        Assert.Equal("b", q.Tick(T, Here)?.Id);
    }

    [Fact] public void 设置存得下坏了用默认()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var path = Path.Combine(dir, "x", "settings.json");
        Assert.Equal(new Settings(), Settings.Load(path));
        var s = new Settings { Rest = RestMode.Visible, Fullscreen = FullscreenMode.Show };
        s.Save(path);
        Assert.Equal(s, Settings.Load(path));
        File.WriteAllText(path, "{坏了");
        Assert.Equal(new Settings(), Settings.Load(path));
        Directory.Delete(dir, true);
    }
}

public class MediaTests
{
    static MediaSession S(string app, bool playing, string title = "标题", MediaKind? hint = null) =>
        new(app, title, "", playing, Hint: hint);

    [Theory]
    [InlineData("cloudmusic.exe", null, MediaKind.Music, "网易云音乐")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", null, MediaKind.Music, "Spotify")]
    [InlineData("QQMusic.exe", MediaKind.Video, MediaKind.Music, "QQ 音乐")]
    [InlineData("Chrome", MediaKind.Music, MediaKind.Music, "Chrome")]
    [InlineData("MSEdge", null, MediaKind.Video, "Edge")]
    [InlineData("C:\\x\\SomePlayer.exe", null, MediaKind.Video, "SomePlayer")]
    public void 认得出软件(string app, MediaKind? hint, MediaKind kind, string name)
    {
        var s = S(app, true, hint: hint);
        Assert.Equal((kind, name), (s.Kind, s.AppName));
    }

    [Fact] public void 正在放的优先()
    {
        var p = new MediaPicker();
        Assert.Equal("b", p.Update([S("a", false), S("b", true)])?.App);
    }

    [Fact] public void 刚暂停谁就留着谁()
    {
        var p = new MediaPicker();
        p.Update([S("a", true), S("b", false)]);
        p.Update([S("a", true), S("b", true)]);
        p.Update([S("a", true), S("b", false)]);
        Assert.Equal("a", p.Update([S("a", false), S("b", false)])?.App);
    }

    [Fact] public void 没标题的不要关掉就没了()
    {
        var p = new MediaPicker();
        Assert.Null(p.Update([S("a", true, "")]));
        p.Update([S("a", true)]);
        Assert.Null(p.Update([]));
    }
}
