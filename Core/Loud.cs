namespace Notch.Core;

/// 某一刻，一个软件在不在出声、在不在用麦克风。App 是程序的文件名。
public readonly record struct Noise(string App, bool IsLoud, bool HasMicrophone);

/// 系统没有播放信息的时候，看哪个软件一直在出声。只管看视频和听歌的，电话、会议、游戏都不算。
/// 不碰系统，也不自己看表，所以好测。
public sealed class Loud
{
    /// 连着响这么久才算在放，提示音、消息声都比这短。
    public static readonly TimeSpan Before = TimeSpan.FromSeconds(3);
    /// 安静这么久才算停了，视频里常有一小段没声音。
    public static readonly TimeSpan After = TimeSpan.FromSeconds(4);
    /// 还没露出来时，断这么一下不算断。
    public static readonly TimeSpan Gap = TimeSpan.FromSeconds(1.5);

    private readonly Dictionary<string, (DateTimeOffset Since, DateTimeOffset Last)> heard = new(StringComparer.OrdinalIgnoreCase);

    /// 正在放的那个。
    public string? Current { get; private set; }

    public string? Update(IEnumerable<Noise> noises, DateTimeOffset now)
    {
        foreach (var app in noises.Where(n => MediaApps.IsPlayer(n.App)).GroupBy(n => n.App, StringComparer.OrdinalIgnoreCase))
        {
            // 浏览器在用麦克风，多半是在开会、打电话。
            if (app.Any(n => n.HasMicrophone)) heard.Remove(app.Key);
            else if (app.Any(n => n.IsLoud))
                heard[app.Key] = (heard.TryGetValue(app.Key, out var was) && (IsCurrent(app.Key) || now - was.Last <= Gap) ? was.Since : now, now);
        }
        foreach (var gone in heard.Where(h => now - h.Value.Last >= (IsCurrent(h.Key) ? After : Gap + TimeSpan.FromTicks(1))).Select(h => h.Key).ToList()) heard.Remove(gone);
        // 正露着的没停就不换，免得两个软件来回跳。
        if (Current is not null && heard.ContainsKey(Current)) return Current;
        return Current = heard.Where(h => h.Value.Last - h.Value.Since >= Before).OrderByDescending(h => h.Value.Since).Select(h => h.Key).FirstOrDefault();
    }

    /// 系统有播放信息了，这边从头算。
    public void Reset()
    {
        heard.Clear();
        Current = null;
    }

    private bool IsCurrent(string app) => string.Equals(app, Current, StringComparison.OrdinalIgnoreCase);

    /// 当成一份播放给药丸画：图标当封面，没有歌名、进度，也不能暂停。
    public static MediaSession Session(string app, byte[]? icon) =>
        new(app, MediaApps.NameOf(app), "", true) { Cover = icon, IsLoudOnly = true, CanNext = false, CanPrevious = false, At = default };
}
