using Notch.Core;

public class CoverTintTests
{
    private static (byte, byte, byte) Of(params (byte, byte, byte, byte)[] pixels) => CoverTint.Pick(pixels);

    [Fact]
    public void An_orange_cover_stays_orange_but_softer()
    {
        var (r, g, b) = Of((233, 140, 60, 255), (233, 140, 60, 255));
        Assert.Equal(233, r);
        Assert.Equal(105, b);
        Assert.InRange(g, 160, 175);
    }

    [Fact]
    public void A_deep_blue_cover_is_brightened()
    {
        var (r, g, b) = Of((10, 20, 90, 255));
        // 明度提到 0.75，饱和度压到 0.55。
        Assert.Equal(191, b);
        Assert.Equal(86, r);
        Assert.InRange(g, 95, 105);
    }

    [Fact]
    public void Black_and_white_gives_light_gray() => Assert.Equal(CoverTint.Gray, Of((0, 0, 0, 255), (255, 255, 255, 255), (90, 90, 92, 255)));

    [Fact]
    public void All_black_gives_light_gray() => Assert.Equal(CoverTint.Gray, Of((0, 0, 0, 255)));

    [Fact]
    public void Transparent_pixels_do_not_count()
    {
        Assert.Equal(CoverTint.Gray, Of((255, 0, 0, 0)));
        Assert.Equal(Of((10, 20, 90, 255)), Of((10, 20, 90, 255), (255, 200, 0, 0)));
    }
}
