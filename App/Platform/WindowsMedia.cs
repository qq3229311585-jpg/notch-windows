using Notch.Core;
using Windows.Media;
using Windows.Media.Control;

namespace Notch.Platform;

/// 问 Windows 现在谁在放什么。跟按音量键时系统弹出来的那张播放卡片是同一份消息，不用每个软件单独适配。
public sealed class WindowsMedia : IMediaWatcher
{
    private readonly MediaPicker picker = new();
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<GlobalSystemMediaTransportControlsSession> watched = [];
    private GlobalSystemMediaTransportControlsSessionManager? manager;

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

    private static async Task<MediaSession?> ReadAsync(GlobalSystemMediaTransportControlsSession session)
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
            return new MediaSession(
                session.SourceAppUserModelId, about.Title ?? "", about.Artist ?? "",
                info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                line.Position, line.EndTime - line.StartTime, hint);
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
