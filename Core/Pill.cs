namespace Notch.Core;

public enum PillState { Hidden, Empty, Playing, Paused }

/// 药丸现在该是什么样。Session 是要画的那一份。
public readonly record struct PillLook(PillState State, bool ShowsTitle = false, MediaSession? Session = null);

/// 药丸该不该露、露什么。不碰界面、不看表，时间从外面给；过一会儿要再问一次。
public sealed class Pill
{
    /// 暂停以后还留多久。
    public static readonly TimeSpan Linger = TimeSpan.FromSeconds(8);
    /// 换了歌等一下再露歌名，封面常常晚到一步。
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(0.5);
    public static readonly TimeSpan Shown = TimeSpan.FromSeconds(4);
    /// 换歌当中常会闪一下没了或者停了，这么短的不算停过。
    public static readonly TimeSpan Blink = TimeSpan.FromSeconds(1.5);

    private MediaSession? current, kept;
    /// 最后在放的是哪个软件、哪一首。
    private string? app, title;
    private bool wasPlaying;
    private DateTimeOffset? stoppedAt, titleFrom;
    /// 往上滑收走的是哪个软件。
    private string? dismissed;

    public PillLook Update(MediaSession? media, bool isFullscreen, Settings settings, DateTimeOffset now)
    {
        current = media;
        if (media is { IsPlaying: true }) Heard(media, now);
        else if (wasPlaying) stoppedAt = now;
        wasPlaying = media is { IsPlaying: true };

        var rest = new PillLook(settings.Rest == RestMode.Visible ? PillState.Empty : PillState.Hidden);
        // 全屏和关着的时候换的歌，过后不补露歌名。
        if (isFullscreen || !settings.ShowsPlaying) titleFrom = null;
        if (isFullscreen) return new(PillState.Hidden);
        if (!settings.ShowsPlaying) return rest;

        var isBlinking = media is null && now - stoppedAt < Blink;
        if (!isBlinking && !HasPlayer(now)) return rest;
        if (dismissed is not null) return new(PillState.Hidden);
        var session = kept = media ?? kept;
        if (session is null) return rest;
        var isPlaying = isBlinking || session.IsPlaying;
        return new(isPlaying ? PillState.Playing : PillState.Paused, isPlaying && IsTitleUp(now), session);
    }

    /// 在放，或者刚暂停还没到时候：鼠标停上去先给播放器。跟药丸露不露无关。
    public bool HasPlayer(DateTimeOffset now) =>
        current is { } media && (media.IsPlaying || (media.App == app && now - stoppedAt < Linger));

    /// 往上滑了一下：收走，到停下来重新放、或者换个软件在放为止。
    public void Dismiss() => dismissed = app;

    private bool IsTitleUp(DateTimeOffset now) => now >= titleFrom && now < titleFrom + Shown;

    private void Heard(MediaSession media, DateTimeOffset now)
    {
        var pause = stoppedAt is { } at ? now - at : TimeSpan.Zero;
        var isBack = dismissed is not null && (media.App != dismissed || pause > Blink);
        if (isBack) dismissed = null;
        // 刚开始放也算换歌。
        if (isBack || media.App != app || media.Title != title || pause > Linger)
            // 歌名正露着就直接换字，缩回去再出来会一抽一抽的。
            titleFrom = IsTitleUp(now) ? now : now + Wait;
        (app, title, stoppedAt) = (media.App, media.Title, null);
    }
}
