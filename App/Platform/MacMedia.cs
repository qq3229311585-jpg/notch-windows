using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Notch.Core;

namespace Notch.Platform;

/// 在 Mac 上试用时问现在在放什么。系统不让普通软件直接问，借用户装着的 Boring Notch 里那个小帮手；没装就什么都不显示。
public sealed class MacMedia : IMediaWatcher
{
    private const string Boring = "/Applications/Boring Notch.app/Contents/";
    private const string Script = Boring + "Resources/mediaremote-adapter.pl";
    private const string Framework = Boring + "Frameworks/MediaRemoteAdapter.framework";

    private Process? stream;
    private MediaSession? current;
    /// 播放器上次自己量的位置和时间。
    private (double Elapsed, string? Timestamp) measured;
    private volatile bool isDisposed;

    public event Action<MediaSession?>? Changed;

    public Task StartAsync()
    {
        if (!File.Exists(Script) || !Directory.Exists(Framework)) return Task.CompletedTask;
        // --no-diff：每一行都是完整的现状，不用自己拼。
        var started = stream = Run("stream", "--no-diff");
        _ = Task.Run(async () =>
        {
            while (await started.StandardOutput.ReadLineAsync() is { } line && !isDisposed) Take(line);
            Publish(null);
        });
        return Task.CompletedTask;
    }

    private static Process Run(params string[] what)
    {
        var start = new ProcessStartInfo("/usr/bin/perl", [Script, Framework, .. what])
        {
            RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        return Process.Start(start)!;
    }

    private void Take(string line)
    {
        try
        {
            using var json = JsonDocument.Parse(line);
            var payload = json.RootElement.GetProperty("payload");
            JsonElement? Field(string key, JsonValueKind kind) => payload.TryGetProperty(key, out var v) && v.ValueKind == kind ? v : null;
            string? Text(string key) => Field(key, JsonValueKind.String)?.GetString();
            double Number(string key) => Field(key, JsonValueKind.Number)?.GetDouble() ?? 0;

            // 浏览器放东西时报的是它的子进程，父软件才是用户认得的那个。
            var app = Text("parentApplicationBundleIdentifier") ?? Text("bundleIdentifier");
            var title = Text("title");
            if (app is null || string.IsNullOrEmpty(title))
            {
                Publish(null);
                return;
            }
            var isPlaying = Field("playing", JsonValueKind.True) is not null;
            var last = current?.App == app && current.Title == title ? current : null;
            var reading = (Number("elapsedTime"), Text("timestamp"));
            var now = DateTimeOffset.Now;
            TimeSpan position;
            DateTimeOffset at;
            if (last is not null && reading == measured)
                // 播放器没重新量。暂停或接着放了，要自己算停在哪，不然进度会跳回去。
                (position, at) = isPlaying == last.IsPlaying ? (last.Position, last.At) : (last.Now(now), now);
            else
            {
                position = TimeSpan.FromSeconds(reading.Item1);
                at = DateTimeOffset.TryParse(reading.Item2, CultureInfo.InvariantCulture, out var stamp) ? stamp : now;
            }
            measured = reading;

            var cover = Text("artworkData") is { } art ? Convert.FromBase64String(art.Trim()) : last?.Cover;
            // 图没变就还用原来那份，比较时才不会当成换了。
            if (cover is not null && current?.Cover is { } old && old.AsSpan().SequenceEqual(cover)) cover = old;

            Publish(new MediaSession(app, title, Text("artist") ?? "", isPlaying, position, TimeSpan.FromSeconds(Number("duration")))
            // 帮手不说能不能跳，有时长的就当能。
            { Cover = cover, At = at, CanSeek = Number("duration") > 0 });
        }
        catch (Exception e) when (e is JsonException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            // 认不出的一行就跳过。
        }
    }

    private void Publish(MediaSession? next)
    {
        if (isDisposed || next == current) return;
        current = next;
        Changed?.Invoke(next);
    }

    public async Task SendAsync(MediaCommand command)
    {
        if (current is null) return;
        var id = command switch { MediaCommand.Next => "4", MediaCommand.Previous => "5", _ => "2" };
        using var send = Run("send", id);
        await send.WaitForExitAsync();
    }

    public async Task SeekAsync(TimeSpan position)
    {
        if (current is not { } media) return;
        // 帮手收的是微秒。
        using var seek = Run("seek", ((long)position.TotalMicroseconds).ToString(CultureInfo.InvariantCulture));
        // 播放器重新量要等一会儿，先按跳过去的算，进度条不往回闪。
        Publish(media with { Position = position, At = DateTimeOffset.Now });
        await seek.WaitForExitAsync();
    }

    public void Dispose()
    {
        isDisposed = true;
        stream?.Kill();
    }
}
