public class AgendaDayTests
{
    // 周一下午。
    static readonly DateTime Now = new(2026, 12, 28, 17, 30, 0);
    static Event At(string id, int days, int hour, int minute = 0) => new(id, id, Now.Date.AddDays(days).AddHours(hour).AddMinutes(minute));

    [Theory]
    [InlineData(0, "今天 15:00")]
    [InlineData(1, "明天 15:00")]
    [InlineData(2, "后天 15:00")]
    [InlineData(4, "周五 15:00")]
    [InlineData(9, "下周三 15:00")]
    [InlineData(23, "1月20日 15:00")]
    [InlineData(-3, "12月25日 15:00")]
    public void 短写法的日子(int days, string text) => Assert.Equal(text, At("a", days, 15).Brief(Now));

    [Fact] public void 短写法的大概重复和提前()
    {
        Assert.Equal("明天约 20:00", (At("a", 1, 20) with { Approx = true }).Brief(Now));
        Assert.Equal("每天 22:00", (At("a", 0, 22) with { Repeat = Repeat.Daily }).Brief(Now));
        Assert.Equal("工作日 09:00", (At("a", 1, 9) with { Repeat = Repeat.Weekdays }).Brief(Now));
        Assert.Equal("每周一 09:00", (At("a", 0, 9) with { Repeat = Repeat.Weekly }).Brief(Now));
        Assert.Equal("每月5日 09:00", (At("a", 8, 9) with { Repeat = Repeat.Monthly }).Brief(Now));
        Assert.Equal("今天 19:00，提前 20 分钟", (At("a", 0, 19) with { RemindBefore = 20 }).Brief(Now));
    }

    static Agenda Make(params Event[] events)
    {
        var agenda = new Agenda(Path.Combine(Directory.CreateTempSubdirectory().FullName, "events.json"));
        agenda.Set(events.Select(e => new KeyValuePair<string, Event?>(e.Id, e)));
        return agenda;
    }

    static string Ids(IEnumerable<(Event Event, DateTime At)> list) => string.Join(" ", list.Select(x => x.Event.Id));

    [Fact] public void 今天过去很久的日程还在前几天没做的提醒也在()
    {
        var agenda = Make(At("洗鼻子", 0, 9) with { Kind = Kind.Event }, At("还书", -1, 10), At("太久", -5, 10),
            At("昨天的会", -1, 10) with { Kind = Kind.Event }, At("做完了", 0, 10) with { IsDone = true }, At("放着", 0, 10) with { IsShelved = true });
        Assert.Equal("还书 洗鼻子", Ids(agenda.Day(Now, Now)));
        Assert.Equal(["放着"], agenda.Shelved.Select(e => e.Id));
        Assert.Empty(agenda.Day(Now.AddDays(1), Now));
    }

    [Fact] public void 重复的事哪天有就哪天列()
    {
        var agenda = Make(At("药", -7, 22) with { Repeat = Repeat.Daily }, At("周会", -7, 9) with { Repeat = Repeat.Weekly },
            At("打卡", 0, 9) with { Repeat = Repeat.Weekdays, DoneUntil = Now.Date.AddHours(9) });
        Assert.Equal("周会 药", Ids(agenda.Day(Now, Now)));
        Assert.Equal("打卡 药", Ids(agenda.Day(Now.AddDays(1), Now)));
        Assert.Equal("药", Ids(agenda.Day(Now.AddDays(5), Now)));
        Assert.Equal(Now.Date.AddHours(22), agenda.Day(Now, Now)[1].At);
    }
}
