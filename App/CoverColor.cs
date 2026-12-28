using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Notch.Core;

namespace Notch;

/// 封面是别的软件给的，坏图、不认识的格式都可能有。读不了就当没有封面。
public static class CoverPicture
{
    public static Bitmap? Read(byte[]? cover)
    {
        if (cover is null) return null;
        try { return new Bitmap(new MemoryStream(cover)); }
        catch (Exception e) { return Failed(e); }
    }

    internal static Bitmap? Failed(Exception e)
    {
        Console.Error.WriteLine($"封面读不了：{e.GetType().Name}");
        return null;
    }
}

/// 封面色。小块和播放器问的是同一张，只算一次。
public static class CoverColor
{
    private static readonly IBrush None = Brush(CoverTint.Gray);
    private static byte[]? last;
    private static IBrush brush = None;

    public static IBrush Of(byte[]? cover)
    {
        if (cover is null) return None;
        // 重读一次封面会给一份新的数组，要比内容。
        if (last is not null && cover.AsSpan().SequenceEqual(last)) return brush;
        // 先记下来，坏图也只试一次。
        (last, brush) = (cover, None);
        try { brush = Brush(CoverTint.Pick(Pixels(cover))); }
        catch (Exception e) { CoverPicture.Failed(e); }
        return brush;
    }

    private static IBrush Brush((byte R, byte G, byte B) c) => new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));

    /// 缩到 24 宽就够挑颜色了。
    private static (byte, byte, byte, byte)[] Pixels(byte[] cover)
    {
        using var small = Bitmap.DecodeToWidth(new MemoryStream(cover), 24);
        var size = small.PixelSize;
        var raw = new byte[size.Width * size.Height * 4];
        var pin = GCHandle.Alloc(raw, GCHandleType.Pinned);
        try { small.CopyPixels(new PixelRect(size), pin.AddrOfPinnedObject(), raw.Length, size.Width * 4); }
        finally { pin.Free(); }
        // 两个系统解出来的红蓝顺序不一样；预乘过透明度的要除回来。
        var isBlueFirst = small.Format == PixelFormat.Bgra8888;
        var isMultiplied = small.AlphaFormat == AlphaFormat.Premul;
        var pixels = new (byte, byte, byte, byte)[size.Width * size.Height];
        for (var i = 0; i < pixels.Length; i++)
        {
            var at = i * 4;
            var a = raw[at + 3];
            byte Plain(byte v) => isMultiplied && a > 0 ? (byte)Math.Min(255, v * 255 / a) : v;
            var (first, third) = (Plain(raw[at]), Plain(raw[at + 2]));
            pixels[i] = (isBlueFirst ? third : first, Plain(raw[at + 1]), isBlueFirst ? first : third, a);
        }
        return pixels;
    }
}
