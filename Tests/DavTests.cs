/// 能发给谁、能改哪里，都在最底下一层拦。
public class DavTests
{
    static readonly CancellationToken None = CancellationToken.None;
    static readonly Uri Home = new(FakeCloud.Partition + FakeCloud.Home);
    readonly FakeCloud cloud = new();

    Dav Open() => new("example@icloud.com", FakeCloud.Password, cloud) { Writable = new Uri(Home, "home/") };

    [Theory]
    [InlineData("home/")]
    [InlineData("home")]
    [InlineData("home/a")]
    [InlineData("home/sub/a.ics")]
    [InlineData("home2/a.ics")]
    [InlineData("work/a.ics")]
    [InlineData("home/../work/a.ics")]
    [InlineData("home/%2e%2e/work/a.ics")]
    [InlineData("home/..%2Fwork%2Fa.ics")]
    [InlineData("home/a.ics?x=1")]
    [InlineData("https://p42-caldav.icloud.com/999/calendars/home/a.ics")]
    public async Task 选中日历以外一律不写不删(string where)
    {
        using var dav = Open();
        var url = new Uri(Home, where);
        await Assert.ThrowsAsync<InvalidOperationException>(() => dav.PutAsync(url, "x", null, None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => dav.DeleteAsync(url, "\"1\"", None));
        Assert.Empty(cloud.Log);
    }

    [Fact] public async Task 没选日历就不能写()
    {
        using var dav = Open();
        dav.Writable = null;
        await Assert.ThrowsAsync<InvalidOperationException>(() => dav.PutAsync(new Uri(Home, "home/a.ics"), "x", null, None));
        Assert.Empty(cloud.Log);
    }

    [Fact] public async Task 写的请求被支到别处也拦住()
    {
        using var dav = Open();
        cloud.RedirectTo = FakeCloud.Partition + FakeCloud.Home + "work/a.ics";
        await Assert.ThrowsAsync<InvalidOperationException>(() => dav.PutAsync(new Uri(Home, "home/a.ics"), "x", null, None));
        Assert.Single(cloud.Log);
    }

    [Theory]
    [InlineData("https://evil.example.com/")]
    [InlineData("https://evilicloud.com/")]
    [InlineData("https://caldav.icloud.com.evil.com/")]
    [InlineData("http://p42-caldav.icloud.com/")]
    [InlineData("https://p42-caldav.icloud.com:8443/")]
    public async Task 验证信息不跟着跳到别处(string to)
    {
        using var dav = Open();
        cloud.RedirectTo = to;
        var e = await Assert.ThrowsAsync<SyncException>(() => dav.FindHomeAsync(None));
        Assert.Equal(SyncTrouble.Server, e.Trouble);
        Assert.All(cloud.Log, l => Assert.Equal("caldav.icloud.com", l.Url.Host));
    }

    [Theory]
    [InlineData("https://p07-caldav.icloud.com/")]
    [InlineData("https://p07-caldav.icloud.com.cn/")]
    public async Task 苹果自己的主机跟着跳(string to)
    {
        using var dav = Open();
        cloud.RedirectTo = to;
        await dav.FindHomeAsync(None);
        Assert.Equal(new Uri(to).Host, cloud.Log[1].Url.Host);
        Assert.True(cloud.Log[1].HasAuth);
    }
}
