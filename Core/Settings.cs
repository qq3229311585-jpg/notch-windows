namespace Notch.Core;

/// 平常的样子。
public enum RestMode { Hidden, Visible }

/// 全屏时有提醒怎么办。
public enum FullscreenMode { Wait, Show }

public sealed record Settings
{
    public RestMode Rest { get; init; } = RestMode.Hidden;
    public FullscreenMode Fullscreen { get; init; } = FullscreenMode.Wait;
    /// 提示音。
    public bool Sounds { get; init; } = true;
    /// 放着东西时露出药丸。
    public bool ShowsPlaying { get; init; } = true;
    /// 播放器里显示歌词。要把歌名和歌手发到网上去查。
    public bool ShowsLyrics { get; init; } = true;
    /// 已经替用户打开过一次开机自启了，以后听设置里的。
    public bool IsResident { get; init; }
    /// iCloud 账户。专用密码不在这里，在系统的钥匙串里。
    public string? Account { get; init; }
    /// 记到哪个日历。没选就什么都不往 iCloud 写。
    public string? Calendar { get; init; }
    /// 这些日历里的事不用提醒。
    public string[]? SkippedCalendars { get; init; }

    public static string DefaultPath => Path.Combine(Store.Folder, "settings.json");

    public static Settings Load(string path) => Store.Load<Settings>(path) ?? new();
    public void Save(string path) => Store.Save(path, this);
}
