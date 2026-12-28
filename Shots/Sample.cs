// 画图和录动画用的一天：周一 17:30。
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Notch;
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

    public static MediaSession Song(string title = "晴天", string artist = "周杰伦", bool isPlaying = true, bool cover = true, Art art = Art.Sunset) =>
        new("cloudmusic.exe", title, artist, isPlaying, TimeSpan.FromSeconds(83), TimeSpan.FromSeconds(245))
        { Cover = cover ? Cover(art) : null, CanSeek = true };

    /// 编的，不是真歌词。
    public static IReadOnlyList<LyricLine> Words(string now = "这里是正在唱的这一句") =>
    [
        new(TimeSpan.FromSeconds(60), "上一句已经唱过了"), new(TimeSpan.FromSeconds(80), now),
        new(TimeSpan.FromSeconds(85), "下一句先在这里等着"), new(TimeSpan.FromSeconds(87), "再下一句也不长"), new(TimeSpan.FromSeconds(120), "最后一句"),
    ];

    public static MediaSession Video(bool canSeek = true, int duration = 700, bool isPlaying = true) =>
        new("bilibili.exe", "一口气看完故宫六百年", "", isPlaying, TimeSpan.FromSeconds(500), TimeSpan.FromSeconds(duration))
        { CanSeek = canSeek };

    /// 只听得出是哪个软件在放。图标是画的地球，不是谁家的。
    public static MediaSession Noisy(string app = "msedge.exe", bool hasIcon = true) => Loud.Session(app, hasIcon ? Globe() : null);

    private static byte[] Globe()
    {
        using var image = new RenderTargetBitmap(new PixelSize(64, 64));
        using (var c = image.CreateDrawingContext())
        {
            var line = new Pen(Brush.Parse("#F4F6FC"), 3);
            c.DrawEllipse(Brush.Parse("#2F7DE1"), null, new Point(32, 32), 30, 30);
            c.DrawEllipse(null, line, new Point(32, 32), 13, 30);
            foreach (var y in new[] { 18, 32, 46 }) c.DrawLine(line, new Point(4, y), new Point(60, y));
        }
        // 跟 Windows 上取到的一样交过去：蓝绿红、预乘过。
        var pixels = new uint[64 * 64];
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try { image.CopyPixels(new PixelRect(image.PixelSize), pin.AddrOfPinnedObject(), pixels.Length * 4, 64 * 4); }
        finally { pin.Free(); }
        if (image.Format == PixelFormat.Rgba8888)
            foreach (ref var p in pixels.AsSpan()) p = p & 0xFF00FF00 | (p & 0xFF) << 16 | p >> 16 & 0xFF;
        return AppIcon.Png(pixels, 64);
    }

    /// 样例封面：傍晚的山、深蓝的夜、黑白的。
    public enum Art { Sunset, Night, Mono }

    private static readonly Dictionary<Art, byte[]> covers = [];

    private static byte[] Cover(Art art) => covers.TryGetValue(art, out var made) ? made : covers[art] = Draw(art);

    private static byte[] Draw(Art art)
    {
        var (sky, sun, hill, near) = art switch
        {
            Art.Night => ("#0E1A4A", "#6F86C9", "#0A1233", "#05091C"),
            Art.Mono => ("#A8A8A8", "#F2F2F2", "#5A5A5A", "#222222"),
            _ => ("#E9A06B", "#FBE3B4", "#B65A45", "#6B2F3A"),
        };
        using var image = new RenderTargetBitmap(new PixelSize(264, 264));
        using (var c = image.CreateDrawingContext())
        using (c.PushTransform(Matrix.CreateScale(2, 2)))
        {
            c.FillRectangle(Brush.Parse(sky), new Rect(0, 0, 132, 132));
            c.DrawEllipse(Brush.Parse(sun), null, new Point(84, 54), 24, 24);
            c.DrawGeometry(Brush.Parse(hill), null, Geometry.Parse("M0,92 Q34,70 66,88 T132,80 V132 H0 Z"));
            c.DrawGeometry(Brush.Parse(near), null, Geometry.Parse("M0,112 Q40,94 78,110 T132,104 V132 H0 Z"));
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
