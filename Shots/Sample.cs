// 画图和录动画用的一天：周一 17:30。
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Notch.Core;

static class Sample
{
    public static readonly DateTime Now = new(2026, 12, 28, 17, 30, 0);

    private static Event At(string title, int days, int hour, int minute = 0) =>
        new(title, title, Now.Date.AddDays(days).AddHours(hour).AddMinutes(minute));

    public static Event[] Full =>
    [
        At("去洗鼻子", 0, 17, 8) with { Kind = Kind.Event },
        At("下楼吃饭", 0, 17, 54) with { Location = "一楼食堂", Note = "带饭卡" },
        At("去洗澡", 0, 19, 30),
        At("还书", -9, 10) with { IsShelved = true, Note = "图书馆二楼" },
        At("取快递", 1, 17) with { Location = "菜鸟驿站" },
        At("去科技馆开会", 1, 9) with { Kind = Kind.Event, Location = "科技馆 519" },
        At("交材料", 4, 10),
    ];

    public static Event[] Many =>
    [
        At("交房租", -1, 10), At("吃药", 0, 8), At("晨会", 0, 9) with { Kind = Kind.Event }, At("取快递", 0, 18),
        At("下楼吃饭", 0, 18, 30), At("去洗澡", 0, 19, 30), At("给妈打电话", 0, 20),
        At("把这个月的报销单和发票一起交到三楼财务", 0, 21), At("睡觉", 0, 23),
    ];

    public static MediaSession Song(string title = "晴天", string artist = "周杰伦", bool isPlaying = true, bool cover = true) =>
        new("cloudmusic.exe", title, artist, isPlaying, TimeSpan.FromSeconds(83), TimeSpan.FromSeconds(245))
        { Cover = cover ? Cover : null, CanSeek = true };

    public static MediaSession Video(bool canSeek = true, int duration = 700, bool isPlaying = true) =>
        new("bilibili.exe", "一口气看完故宫六百年", "", isPlaying, TimeSpan.FromSeconds(500), TimeSpan.FromSeconds(duration))
        { CanSeek = canSeek };

    private static byte[]? cover;

    private static byte[] Cover => cover ??= Draw();

    private static byte[] Draw()
    {
        using var image = new RenderTargetBitmap(new PixelSize(80, 80));
        using (var c = image.CreateDrawingContext())
        {
            c.FillRectangle(new SolidColorBrush(Color.FromRgb(90, 140, 190)), new Rect(0, 0, 80, 80));
            c.DrawEllipse(Brushes.Khaki, null, new Point(52, 28), 14, 14);
        }
        var stream = new MemoryStream();
        image.Save(stream, new PngBitmapEncoderOptions());
        return stream.ToArray();
    }

    public static Agenda Agenda(string folder, Event[] events)
    {
        var path = Path.Combine(folder, "events.json");
        Directory.CreateDirectory(folder);
        File.Delete(path);
        var agenda = new Agenda(path);
        agenda.Set(events.Select(e => new KeyValuePair<string, Event?>(e.Id, e)));
        return agenda;
    }
}
