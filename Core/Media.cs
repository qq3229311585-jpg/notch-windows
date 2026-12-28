namespace Notch.Core;

public enum MediaKind { Music, Video }

/// 系统报上来的一个播放：哪个软件、放的什么、放到哪儿。
public sealed record MediaSession(
    string App, string Title, string Artist, bool IsPlaying,
    TimeSpan Position = default, TimeSpan Duration = default, MediaKind? Hint = null)
{
    /// 封面图片的原始内容，png 或 jpg。
    public byte[]? Cover { get; init; }
    /// 软件让不让拖进度、切上一首下一首。
    public bool CanSeek { get; init; }
    public bool CanNext { get; init; } = true;
    public bool CanPrevious { get; init; } = true;
    /// Position 是什么时候量的。正在放的话，现在放到哪要加上过去的时间。
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;

    /// 软件自己说了就信它；没说再看是什么软件。
    public MediaKind Kind => IsLoudOnly ? MediaKind.Music : MediaApps.KindOf(App) ?? Hint ?? MediaKind.Video;
    /// 系统没报播放信息，只听得出这个软件在出声。没有进度，右边一律画音浪。
    public bool IsLoudOnly { get; init; }
    public string AppName => MediaApps.NameOf(App);

    /// 现在放到哪了。停着就是量到的那个位置。
    public TimeSpan Now(DateTimeOffset now)
    {
        var position = IsPlaying ? Position + (now - At) : Position;
        if (position < TimeSpan.Zero) return TimeSpan.Zero;
        return Duration > TimeSpan.Zero && position > Duration ? Duration : position;
    }
}

/// Windows 和 Mac 给的软件编号长短不一（Spotify.exe、SpotifyAB.SpotifyMusic_zpdn…!Spotify），所以只看里面有没有这个词。
public static class MediaApps
{
    private static readonly (string Key, string Name, MediaKind? Kind)[] Known =
    [
        ("cloudmusic", "网易云音乐", MediaKind.Music),
        ("163music", "网易云音乐", MediaKind.Music),
        ("qqmusic", "QQ 音乐", MediaKind.Music),
        ("kugou", "酷狗音乐", MediaKind.Music),
        ("kuwo", "酷我音乐", MediaKind.Music),
        ("kwmusic", "酷我音乐", MediaKind.Music),
        ("spotify", "Spotify", MediaKind.Music),
        ("applemusic", "Apple Music", MediaKind.Music),
        ("com.apple.music", "Apple Music", MediaKind.Music),
        ("applecomputer.itunes", "iTunes", MediaKind.Music),
        ("itunes", "iTunes", MediaKind.Music),
        ("foobar2000", "foobar2000", MediaKind.Music),
        ("bilibili", "哔哩哔哩", MediaKind.Video),
        ("哔哩哔哩", "哔哩哔哩", MediaKind.Video),
        ("danmaku.bili", "哔哩哔哩", MediaKind.Video),
        ("potplayer", "PotPlayer", MediaKind.Video),
        ("vlc", "VLC", MediaKind.Video),
        ("douyin", "抖音", MediaKind.Video),
        ("iqiyi", "爱奇艺", MediaKind.Video),
        ("qqlive", "腾讯视频", MediaKind.Video),
        ("youku", "优酷", MediaKind.Video),
        // 浏览器里什么都可能有，听歌还是看视频要看它自己怎么说。
        ("msedge", "Edge", null),
        ("microsoftedge", "Edge", null),
        ("edgemac", "Edge", null),
        ("chrome", "Chrome", null),
        ("firefox", "Firefox", null),
        ("safari", "Safari", null),
        ("360se", "360 浏览器", null),
        ("360chrome", "360 极速浏览器", null),
        ("qqbrowser", "QQ 浏览器", null),
        ("sogouexplorer", "搜狗浏览器", null),
        ("quark", "夸克", null),
        ("brave", "Brave", null),
        ("opera", "Opera", null),
        ("vivaldi", "Vivaldi", null),
        ("mgtv", "芒果 TV", MediaKind.Video),
        ("wmplayer", "媒体播放器", null),
        // 系统自带的播放器，歌和视频都放。
        ("zunemusic", "媒体播放器", null),
        ("zunevideo", "电影和电视", MediaKind.Video),
    ];

    private static (string Key, string Name, MediaKind? Kind)? Find(string app)
    {
        // 360chrome 里也有 chrome，对上几个时要最长的那个。
        (string Key, string Name, MediaKind? Kind)? best = null;
        foreach (var known in Known)
            if (known.Key.Length > (best?.Key.Length ?? 0) && app.Contains(known.Key, StringComparison.OrdinalIgnoreCase)) best = known;
        return best;
    }

    /// 是看视频、听歌的软件，或者浏览器。不认识的一律不算，游戏、聊天、会议就都挡在外面了。
    /// 很多软件里嵌着 Edge 的网页组件，名字也带 msedge，那是别的软件在出声。
    public static bool IsPlayer(string app) => Find(app) is not null && !app.Contains("webview", StringComparison.OrdinalIgnoreCase);

    public static MediaKind? KindOf(string app) => Find(app)?.Kind;

    public static string NameOf(string app)
    {
        if (Find(app) is { } known) return known.Name;
        var name = app.Split('!')[^1].Split('\\', '/')[^1];
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }
}

/// 几个软件都有东西时，挑一个来显示。
public sealed class MediaPicker
{
    private readonly Dictionary<string, (bool WasPlaying, long Touched)> seen = [];
    private long counter;

    public MediaSession? Current { get; private set; }

    /// 正在放的优先。都停着，就留最后动过的那个：刚暂停谁就还显示谁，不会跳去早就停了的。
    public MediaSession? Update(IReadOnlyList<MediaSession> sessions)
    {
        foreach (var gone in seen.Keys.Except(sessions.Select(s => s.App)).ToList()) seen.Remove(gone);
        foreach (var s in sessions)
        {
            var known = seen.TryGetValue(s.App, out var was);
            if (!known) seen[s.App] = (s.IsPlaying, s.IsPlaying ? ++counter : 0);
            else if (was.WasPlaying != s.IsPlaying) seen[s.App] = (s.IsPlaying, ++counter);
        }
        return Current = sessions
            .Where(s => s.Title.Length > 0)
            .OrderByDescending(s => s.IsPlaying)
            .ThenByDescending(s => seen[s.App].Touched)
            .FirstOrDefault();
    }
}

public enum MediaCommand { PlayPause, Next, Previous }

public interface IMediaWatcher : IDisposable
{
    event Action<MediaSession?>? Changed;
    Task StartAsync();
    Task SendAsync(MediaCommand command);
    Task SeekAsync(TimeSpan position);
}
