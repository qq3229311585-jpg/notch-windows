using Notch.Core;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Notch.Platform;

/// 问 Windows 现在谁在放什么。跟按音量键时系统弹出来的那张播放卡片是同一份消息，不用每个软件单独适配。
public sealed class WindowsMedia : IMediaWatcher
{
    private readonly MediaPicker picker = new();
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<GlobalSystemMediaTransportControlsSession> watched = [];
    private GlobalSystemMediaTransportControlsSessionManager? manager;
    /// 每个软件上次读到的。同一首的封面不重读，给出去的也就是同一份。
    private readonly Dictionary<string, MediaSession> lastRead = [];

    public event Action<MediaSession?>? Changed;

    public async Task StartAsync()
    {
        manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        manager.SessionsChanged += async (_, _) => await RefreshAsync();
        await RefreshAsync();
    }

    private async void OnSession(GlobalSystemMediaTransportControlsSession session, object args) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        if (manager is null) return;
        await gate.WaitAsync();
        try
        {
            foreach (var old in watched)
            {
                old.PlaybackInfoChanged -= OnSession;
                old.MediaPropertiesChanged -= OnSession;
            }
            watched.Clear();
            var found = new List<MediaSession>();
            foreach (var session in manager.GetSessions())
            {
                session.PlaybackInfoChanged += OnSession;
                session.MediaPropertiesChanged += OnSession;
                watched.Add(session);
                if (await ReadAsync(session) is { } media) found.Add(media);
            }
            // 同一个软件报了几份，留正在放的那份。
            Changed?.Invoke(picker.Update([.. found.GroupBy(m => m.App).Select(g => g.OrderByDescending(m => m.IsPlaying).First())]));
        }
        catch (Exception e)
        {
            // 软件正好在这时候关掉会报错，下一次变化会再读。
            Console.Error.WriteLine($"读播放信息失败：{e.Message}");
        }
        finally { gate.Release(); }
    }

    private async Task<MediaSession?> ReadAsync(GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            var about = await session.TryGetMediaPropertiesAsync();
            var info = session.GetPlaybackInfo();
            var line = session.GetTimelineProperties();
            MediaKind? hint = (info.PlaybackType ?? about.PlaybackType) switch
            {
                MediaPlaybackType.Music => MediaKind.Music,
                MediaPlaybackType.Video => MediaKind.Video,
                _ => null,
            };
            string app = session.SourceAppUserModelId, title = about.Title ?? "", artist = about.Artist ?? "";
            var had = lastRead.GetValueOrDefault(app);
            // 图常常比歌名晚到一步，还没有的下次变化再读。
            var cover = (had?.Title, had?.Artist) == (title, artist) ? had?.Cover : null;
            cover ??= await ReadCoverAsync(about.Thumbnail);
            // 有的软件不填量的时间，拿到的是几百年前。
            var now = DateTimeOffset.Now;
            var at = line.LastUpdatedTime;
            var isTimed = at > now.AddDays(-1) && at <= now.AddSeconds(5);
            var made = new MediaSession(
                app, title, artist,
                info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                line.Position, line.EndTime - line.StartTime, hint)
            { Cover = cover, At = isTimed ? at : now };
            // 没有时间时，别的都没变就沿用上次的，不然每读一次进度都跳回去。
            if (!isTimed && had is not null && made with { At = had.At } == had) return had;
            return lastRead[app] = made;
        }
        catch (Exception) { return null; }
    }

    private static async Task<byte[]?> ReadCoverAsync(IRandomAccessStreamReference? picture)
    {
        const int limit = 4 * 1024 * 1024;
        if (picture is null) return null;
        try
        {
            using var opened = await picture.OpenReadAsync();
            using var stream = opened.AsStreamForRead();
            var whole = new MemoryStream();
            var part = new byte[81920];
            int count;
            while ((count = await stream.ReadAsync(part)) > 0)
            {
                if (whole.Length + count > limit) return null;
                whole.Write(part, 0, count);
            }
            return whole.Length > 0 ? whole.ToArray() : null;
        }
        catch (Exception) { return null; }
    }

    public async Task SendAsync(MediaCommand command)
    {
        if (picker.Current is not { } current) return;
        var session = manager?.GetSessions().FirstOrDefault(s => s.SourceAppUserModelId == current.App);
        if (session is null) return;
        await (command switch
        {
            MediaCommand.Next => session.TrySkipNextAsync(),
            MediaCommand.Previous => session.TrySkipPreviousAsync(),
            _ => session.TryTogglePlayPauseAsync(),
        });
    }

    public void Dispose() => manager = null;
}
