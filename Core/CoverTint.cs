namespace Notch.Core;

/// 从封面里挑一个颜色，给音浪、歌手、进度条用。
public static class CoverTint
{
    /// 封面没颜色、没封面时用的浅灰。
    public static readonly (byte R, byte G, byte B) Gray = (214, 214, 218);

    /// 像素是没预乘透明度的。
    public static (byte R, byte G, byte B) Pick(ReadOnlySpan<(byte R, byte G, byte B, byte A)> pixels)
    {
        double r = 0, g = 0, b = 0, weight = 0;
        // 越透明的越不算数，全透明的里面是什么颜色都看不见。
        foreach (var p in pixels) (r, g, b, weight) = (r + p.R * p.A, g + p.G * p.A, b + p.B * p.A, weight + p.A);
        if (weight == 0) return Gray;
        (r, g, b) = (r / weight / 255, g / weight / 255, b / weight / 255);

        var value = Math.Max(r, Math.Max(g, b));
        var spread = value - Math.Min(r, Math.Min(g, b));
        var saturation = value > 0 ? spread / value : 0;
        if (saturation < 0.08) return Gray;
        var hue = value == r ? (g - b) / spread : value == g ? (b - r) / spread + 2 : (r - g) / spread + 4;
        hue = (hue + 6) % 6;
        // 黑底上要看得清，又不能艳得扎眼。
        (value, saturation) = (Math.Max(value, 0.75), Math.Min(saturation, 0.55));

        byte Part(double n)
        {
            var k = (n + hue) % 6;
            return (byte)Math.Round(255 * value * (1 - saturation * Math.Clamp(Math.Min(k, 4 - k), 0, 1)));
        }
        return (Part(5), Part(3), Part(1));
    }
}
