using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Notch;

/// 软件图标当封面用。大多数图标是镂空的，直接放在黑底上，深色的就看不见了，所以垫一块浅色的方块。
public static class AppIcon
{
    private const uint Paper = 0xFFF4F6FC;

    /// pixels 是蓝绿红、预乘过透明度的，一行挨一行，正方形。
    public static byte[] Png(ReadOnlySpan<uint> pixels, int side)
    {
        // 四个角都填满的图标本来就是一整块，不用垫。
        var isFull = (pixels[0] & pixels[side - 1] & pixels[side * (side - 1)] & pixels[^1]) >> 24 == 255;
        var edge = isFull ? 0 : side * 3 / 16;
        var wide = side + edge * 2;
        var made = new uint[wide * wide];
        Array.Fill(made, Paper);
        for (var y = 0; y < side; y++)
            for (var x = 0; x < side; x++)
            {
                var top = pixels[y * side + x];
                ref var under = ref made[(y + edge) * wide + x + edge];
                under = Over(top, under);
            }
        var pin = GCHandle.Alloc(made, GCHandleType.Pinned);
        try
        {
            using var bitmap = new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, pin.AddrOfPinnedObject(), new PixelSize(wide, wide), new Vector(96, 96), wide * 4);
            var stream = new MemoryStream();
            bitmap.Save(stream, new PngBitmapEncoderOptions());
            return stream.ToArray();
        }
        finally { pin.Free(); }
    }

    private static uint Over(uint top, uint under)
    {
        var rest = 255 - (top >> 24);
        var made = 0u;
        for (var shift = 0; shift < 32; shift += 8)
            made |= Math.Min(255, (top >> shift & 255) + ((under >> shift & 255) * rest + 127) / 255) << shift;
        return made;
    }
}
