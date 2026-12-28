using Notch.Core;

namespace Notch.Tests;

public class LogQueryTests
{
    private static readonly DateTime Now = new(2026, 12, 28, 22, 30, 0);
    private static readonly string[] Lines =
    [
        "2026-12-28 22:05:00.000 打开了",
        "2026-12-28 22:15:10.100 主屏幕被全屏占着",
        "2026-12-28 22:15:59.900 崩了：某个错",
        "   at 第二行",
        "2026-12-28 22:16:00.000 收起",
        "2026-12-28 22:29:00.000 " + LogQuery.Mark,
        "2026-12-28 22:29:06.000 之后",
    ];

    private static string[] Pick(params string[] args) => [.. LogQuery.Parse(args, Now).Pick(Lines).Select(l => l.Length > 24 && l[4] == '-' ? l[24..] : l)];

    [Fact]
    public void Nothing_said_means_the_last_ten_minutes() => Assert.Equal([LogQuery.Mark, "之后"], Pick());

    [Fact]
    public void A_stretch_of_time_includes_its_last_minute_and_every_line_of_an_error() =>
        Assert.Equal(["主屏幕被全屏占着", "崩了：某个错", "   at 第二行"], Pick("--from", "22:10", "--to", "22:15"));

    [Fact]
    public void Words_are_looked_for_in_the_whole_log() => Assert.Equal(["主屏幕被全屏占着"], Pick("--find", "全屏"));

    [Fact]
    public void Marks_bring_what_happened_just_before() => Assert.Equal([LogQuery.Mark], Pick("--marks"));

    [Fact]
    public void The_last_few_minutes() => Assert.Equal(6, Pick("--last", "15").Length);

    [Theory]
    [InlineData("--from", "昨天")]
    [InlineData("--last")]
    [InlineData("--last", "-3")]
    [InlineData("--what")]
    public void Says_what_it_cannot_read(params string[] args) => Assert.Throws<FormatException>(() => LogQuery.Parse(args, Now));
}
