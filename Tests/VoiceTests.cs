using System.Net;
using System.Text;
using System.Text.Json.Nodes;

public class VoiceTests
{
    static readonly DateTime Now = new(2026, 12, 29, 14, 20, 0);
    static readonly Event[] Known =
    [
        new("a", "取包裹", new(2026, 12, 29, 17, 30, 0)),
        new("b", "看牙医", new(2026, 12, 30, 10, 0, 0)) { Location = "市口腔医院" },
    ];

    static JsonObject Says(params (string Tool, string Args)[] calls) => new()
    {
        ["content"] = "", ["tool_calls"] = new JsonArray([.. calls.Select((c, i) => (JsonNode)new JsonObject
        {
            ["id"] = $"c{i}", ["type"] = "function", ["function"] = new JsonObject { ["name"] = c.Tool, ["arguments"] = c.Args },
        })]),
    };
    static Plan Read(params (string, string)[] calls) =>
        Assistant.Read(Says(calls), [], Known.Select((e, i) => ($"e{i + 1}", e)).ToDictionary(p => p.Item1, p => p.e), Now);

    /// 跟选模型时考试用的那份一字不差，成绩才算数。
    [Fact] public void 发给AI的话跟考试时一样()
    {
        var text = Assistant.Describe("五点取快递", Now, Known.Select((e, i) => ($"e{i + 1}", e)).ToDictionary(p => p.Item1, p => p.e));
        Assert.Equal("""
            现在：2026-12-29 14:20 周二

            日期表：
            2026-12-29 周二 本周 今天
            2026-12-30 周三 本周 明天
            2026-12-31 周四 本周 后天
            2027-01-01 周五 本周 大后天
            2027-01-02 周六 本周
            2027-01-03 周日 本周
            2027-01-04 周一 下周
            2027-01-05 周二 下周
            2027-01-06 周三 下周
            2027-01-07 周四 下周
            2027-01-08 周五 下周
            2027-01-09 周六 下周
            2027-01-10 周日 下周
            2027-01-11 周一 下下周

            已有日程（编号 | 时间 | 标题 | 地点）：
            e1 | 2026-12-29 17:30 | 取包裹
            e2 | 2026-12-30 10:00 | 看牙医 | 市口腔医院

            用户说的话：
            五点取快递
            """, text);
    }

    [Fact] public void 星期天也算在本周()
    {
        var text = Assistant.Describe("", new(2027, 1, 3, 9, 0, 0), new Dictionary<string, Event>());
        Assert.Contains("2027-01-03 周日 本周 今天\n2027-01-04 周一 下周 明天", text);
        Assert.Contains("（没有）", text);
    }

    [Fact] public void 清楚的先记缺的再问()
    {
        var p = Read(("add_events", """{"events":[{"kind":"todo","title":"取快递","start":"2026-12-29 17:00"}]}"""), ("ask_user", """{"question":"交材料几点？"}"""));
        Assert.Equal(("取快递", new DateTime(2026, 12, 29, 17, 0, 0), Kind.Todo), (p.Added[0].Title, p.Added[0].Start, p.Added[0].Kind));
        Assert.Equal("交材料几点？", p.Question);
    }

    [Theory]
    [InlineData("""{"events":[{"title":"开会","start":"2026-12-29 09:00"}]}""")]
    [InlineData("""{"events":[{"title":"开会","start":"明天"}]}""")]
    [InlineData("""{"events":[{"title":"开会"}]}""")]
    [InlineData("""{"events":"开会"}""")]
    [InlineData("坏了")]
    public void 时间不对就问不乱记(string args)
    {
        var p = Read(("add_events", args));
        Assert.Empty(p.Added);
        Assert.NotNull(p.Question);
    }

    [Fact] public void 改和删只是打算编号不对就问()
    {
        var p = Read(("update_event", """{"id":"e1","start":"2026-12-29 18:00"}"""), ("delete_event", """{"id":"e2"}"""));
        Assert.Equal(new DateTime(2026, 12, 29, 18, 0, 0), p.Changes[0].After?.Start);
        Assert.Null(p.Changes[1].After);
        Assert.Equal("b", p.Changes[1].Before.Id);
        Assert.NotNull(Read(("delete_event", """{"id":"e9"}""")).Question);
        Assert.True(Read(("no_action", "{}")).IsEmpty);
    }

    [Fact] public void 放着的改了时间就重新提醒()
    {
        var names = new Dictionary<string, Event> { ["e1"] = new Event("a", "取快递", Now.AddDays(-1)) { IsShelved = true } };
        var p = Assistant.Read(Says(("update_event", """{"id":"e1","start":"2026-12-30 17:00"}""")), [], names, Now);
        Assert.False(p.Changes[0].After!.IsShelved);
    }

    [Fact] public void 说了两遍就是已经记过()
    {
        var p = Read(("update_event", """{"id":"e1","start":"2026-12-29 17:30"}"""));
        Assert.Equal("a", Assert.Single(p.Known).Id);
        Assert.Empty(p.Changes);
        Assert.Null(p.Question);
    }

    [Fact] public void 重复的从下一次算起()
    {
        var p = Read(("add_events", """{"events":[{"title":"吃药","start":"2026-12-29 08:00","repeat":"daily"}]}"""));
        Assert.Equal(new DateTime(2026, 12, 30, 8, 0, 0), p.Added[0].Start);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "", Trouble.BadKey)]
    [InlineData(HttpStatusCode.TooManyRequests, "", Trouble.Busy)]
    [InlineData(HttpStatusCode.BadRequest, """{"code":"Arrearage"}""", Trouble.NoMoney)]
    [InlineData(HttpStatusCode.OK, "<html>", Trouble.Odd)]
    [InlineData(HttpStatusCode.OK, "{}", Trouble.Odd)]
    public async Task 出错说得清是哪种(HttpStatusCode code, string body, Trouble trouble)
    {
        using var cloud = new Cloud("sk-x", new Stub(_ => (code, body)));
        Assert.Equal(trouble, (await Assert.ThrowsAsync<CloudException>(() => cloud.TranscribeAsync([], default))).Trouble);
    }

    [Fact] public async Task 回答反问时每个工具都有交代()
    {
        JsonNode? sent = null;
        using var cloud = new Cloud("sk-x", new Stub(b => { sent = JsonNode.Parse(b); return (HttpStatusCode.OK, """{"choices":[{"message":{"content":"好"}}]}"""); }));
        var first = Read(("add_events", """{"events":[{"title":"取快递","start":"2026-12-29 17:00"}]}"""), ("ask_user", """{"question":"几点？"}"""));
        await new Assistant(cloud).HearAsync("明天三点", Now, Known, first, default);
        var tools = sent!["messages"]!.AsArray().Where(m => (string?)m!["role"] == "tool").ToList();
        Assert.Equal(["c0", "c1"], tools.Select(t => (string?)t!["tool_call_id"]));
        Assert.Contains("已记下", (string?)tools[0]!["content"]);
        Assert.EndsWith("用户回答：明天三点", (string?)tools[1]!["content"]);
    }

    [Fact] public void 找得到密钥也认得光秃秃的一行()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, "# 说明\nkey= sk-abc \nurl=https://x\n");
        Assert.Equal("sk-abc", Cloud.FindKey(path));
        Assert.Null(Cloud.FindKey(path + "没有"));
        File.WriteAllText(path, "sk-def");
        Assert.Equal("sk-def", Cloud.FindKey(path));
        File.WriteAllText(path, "把密钥贴在这里");
        Assert.Null(Cloud.FindKey(path));
        File.Delete(path);
    }

    [Fact] public void 分得清没权限没说话和说话()
    {
        static byte[] Tone(double size) => [.. Enumerable.Range(0, 8000).SelectMany(i => BitConverter.GetBytes((short)(size * Math.Sin(i * 0.2))))];
        Assert.True(Sound.IsDead(new byte[3200]));
        Assert.False(Sound.IsDead(Tone(20)));
        Assert.True(Sound.IsQuiet(Tone(20)));
        Assert.False(Sound.IsQuiet(Tone(2000)));
        Assert.Equal(TimeSpan.FromSeconds(0.5), Sound.Length(Tone(20)));
        Assert.Equal(16044, Sound.Wav(Tone(20)).Length);
    }

    sealed class Stub(Func<string, (HttpStatusCode, string)> answer) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken stop)
        {
            var (code, body) = answer(await r.Content!.ReadAsStringAsync(stop));
            return new(code) { Content = new StringContent(body, Encoding.UTF8) };
        }
    }
}

public class AgendaTests : IDisposable
{
    static readonly DateTime Now = new(2026, 12, 29, 14, 20, 0); // 周二
    readonly string folder = Directory.CreateTempSubdirectory().FullName;
    string Path_ => Path.Combine(folder, "events.json");
    public void Dispose() => Directory.Delete(folder, true);

    Agenda With(params Event[] events)
    {
        var a = new Agenda(Path_);
        a.Set(events.Select(e => new KeyValuePair<string, Event?>(e.Id, e)));
        return a;
    }
    static Event E(string title, DateTime start, Kind kind = Kind.Todo) => new(title, title, start) { Kind = kind };

    [Fact] public void 存得下撤得回()
    {
        var a = With(E("取快递", Now.AddHours(1)));
        var before = a.Set([new("取快递", null), new("新的", E("新的", Now.AddHours(2)))]);
        Assert.Equal("新的", Assert.Single(new Agenda(Path_).Open(Now)).Title);
        a.Set(before);
        Assert.Equal("取快递", Assert.Single(new Agenda(Path_).Open(Now)).Title);
    }

    [Fact] public void 提醒只弹一次点日程有地点的提前十分钟()
    {
        double[] Before(Event e) => [.. With(e).Reminders(Now).Select(r => (e.Start - r.Due.DateTime).TotalMinutes).Order()];
        var at = Now.AddHours(2);
        Assert.Equal([0], Before(E("a", at) with { Location = "驿站" }));
        Assert.Equal([20], Before(E("a", at) with { RemindBefore = 20 }));
        File.Delete(Path_);
        Assert.Equal([0], Before(E("a", at, Kind.Event)));
        Assert.Equal([0, 10], Before(E("a", at, Kind.Event) with { Location = "科技馆" }));
        Assert.Equal([0, 30], Before(E("a", at, Kind.Event) with { Location = "科技馆", RemindBefore = 30 }));
    }

    [Fact] public void 先放着的不再弹但一直在()
    {
        var a = With(E("取快递", Now));
        a.Set([new("取快递", a.Find("取快递")!.Shelve(Now))]);
        Assert.Empty(a.Reminders(Now.AddDays(1)));
        Assert.Equal("取快递", Assert.Single(new Agenda(Path_).Open(Now.AddDays(30))).Title);
        // 每天的事只放过这一次，明天照样来。
        var daily = E("吃药", Now) with { Repeat = Repeat.Daily };
        Assert.Equal(Now.AddDays(1), daily.Shelve(Now).Current(Now));
        Assert.False(daily.Shelve(Now).IsShelved);
    }

    [Fact] public void 日程过了就过去提醒还在()
    {
        var a = With(E("开会", Now, Kind.Event), E("还钱", Now));
        Assert.Equal(2, a.Open(Now.AddMinutes(30)).Count);
        Assert.Equal("还钱", Assert.Single(a.Open(Now.AddHours(5))).Title);
    }

    [Fact] public void 重复的做完一次还有下一次()
    {
        var e = E("吃药", Now.AddHours(-1)) with { Repeat = Repeat.Daily };
        Assert.Equal(Now.AddHours(-1), e.Current(Now));
        Assert.Equal(Now.AddHours(23), e.Finish(Now).Current(Now));
        // 没理的，到了明天就换成明天那次。
        Assert.Equal(Now.AddHours(23), e.Current(Now.AddDays(1)));
    }

    [Fact] public void 工作日跳过周末每月按号数()
    {
        var friday = new DateTime(2027, 1, 1, 9, 0, 0);
        var work = E("打卡", friday) with { Repeat = Repeat.Weekdays };
        Assert.Equal(new DateTime(2027, 1, 4, 9, 0, 0), work.Finish(friday).Current(friday));
        var month = E("交房租", new(2027, 1, 31, 9, 0, 0)) with { Repeat = Repeat.Monthly };
        Assert.Equal(new DateTime(2027, 2, 28, 9, 0, 0), month.Finish(month.Start).Current(month.Start));
    }

    [Fact] public void 时间写得让人一眼看懂()
    {
        Assert.Equal("今天 17:00", E("a", Now.Date.AddHours(17)).When(Now));
        Assert.Equal("明天 20:00 左右", (E("a", Now.Date.AddHours(44)) with { Approx = true }).When(Now));
        Assert.Equal("1 月 6 日 周三 15:00", E("a", new(2027, 1, 6, 15, 0, 0)).When(Now));
        Assert.Equal("每周一 09:00，提前 20 分钟提醒", (E("a", new(2027, 1, 4, 9, 0, 0)) with { Repeat = Repeat.Weekly, RemindBefore = 20 }).When(Now));
    }

    [Fact] public void 一件事提醒好几次()
    {
        string[] Due(Event e, DateTime now) => [.. With(e).Reminders(now).OrderBy(r => r.Due).Select(r => $"{r.Due:dd HH:mm} {r.Of} {r.HasMore}")];
        var at = new DateTime(2026, 12, 31, 15, 0, 0);
        var todo = E("a", at) with { Alerts = "1440,60,10" };
        Assert.Equal(["30 15:00 a True", "31 14:00 a True", "31 14:50 a False"], Due(todo, Now));
        // 提前一天那次弹过了，到了提前一小时就换成这一次。
        Assert.Equal(["31 14:00 a True", "31 14:50 a False"], Due(todo, at.AddMinutes(-50)));
        // 电脑关着全错过了，只补最近的一次。
        Assert.Equal(["31 14:50 a False"], Due(todo, at.AddMinutes(30)));
        // 隔了大半天才开机，提前一天的就算了。
        Assert.Equal(["31 14:00 a True", "31 14:50 a False"], Due(todo, at.AddHours(-10)));
        // 日程到点总会再提醒。
        Assert.Equal(["31 14:00 a True", "31 15:00 a False"], Due(E("a", at, Kind.Event) with { Alerts = "60" }, Now));
        // 一整天的早上九点。
        Assert.Equal(["30 09:00 a True", "31 09:00 a False"], Due(E("a", at.Date, Kind.Event) with { IsAllDay = true, Alerts = "1440" }, Now));
    }

    [Fact] public void 每天的事提前一天提醒今天的没做也不跳过()
    {
        var a = With(E("a", Now.AddHours(-2)) with { Repeat = Repeat.Daily, Alerts = "1440,0" });
        Assert.Equal(Now.AddHours(-2), a.Find("a")!.Current(Now));
        var list = a.Reminders(Now).ToList();
        Assert.Equal(2, list.Select(r => r.Id).Distinct().Count());
        Assert.Contains(list, r => r.Start.DateTime == Now.AddHours(-2) && !r.HasMore);
        Assert.Contains(list, r => r.Start.DateTime == Now.AddHours(22) && r.HasMore);
    }

    [Fact] public void 提前弹的只弹一遍收走不耽误后面的()
    {
        var q = new ReminderQueue(new());
        var agenda = With(E("a", Now.AddMinutes(60)) with { Alerts = "60,10" });
        q.Update(agenda.Reminders(Now));
        Assert.True(q.Tick(new(Now), default)!.HasMore);
        q.Ignore(new(Now));
        Assert.Null(q.Tick(new(Now.AddMinutes(20)), default));
        q.Update(agenda.Reminders(Now.AddMinutes(50)));
        Assert.False(q.Tick(new(Now.AddMinutes(50)), default)!.HasMore);
    }

    [Fact] public void 重复到头就没了不会卡住()
    {
        var e = E("上课", new(2026, 12, 29, 19, 0, 0), Kind.Event) with { Repeat = Repeat.Weekly, Days = Days.Tuesday | Days.Thursday, Until = new(2027, 1, 7) };
        Assert.Equal(new(2027, 1, 7), e.Last(4));
        Assert.Equal(new(2026, 12, 31, 19, 0, 0), e.On(new(2026, 12, 31)));
        Assert.Null(e.On(new(2027, 1, 1)));
        Assert.Null(e.On(new(2027, 1, 12)));
        var a = With(e, E("吃药", new(2026, 12, 28, 8, 0, 0)) with { Repeat = Repeat.Daily, Until = new(2026, 12, 29), DoneUntil = new(2026, 12, 29, 8, 0, 0) });
        Assert.Equal("上课", Assert.Single(a.Open(Now)).Title);
        Assert.Empty(a.Open(new(2027, 2, 1)));
        Assert.Empty(a.Reminders(new(2027, 2, 1)));
        Assert.Empty(a.Day(new(2027, 2, 1), new(2027, 2, 1)));
        var fortnight = e with { Every = 2, Until = null };
        Assert.Equal([true, false, true], new[] { 31, 38, 45 }.Select(d => fortnight.On(new DateTime(2026, 12, 1).AddDays(d - 1)) is not null));
    }

    [Fact] public void 三小时的会开到一半还在()
    {
        var e = E("开会", Now.AddHours(-2), Kind.Event) with { Minutes = 180 };
        Assert.Single(With(e).Open(Now));
        Assert.Empty(With(e).Open(Now.AddMinutes(61)));
    }

    [Fact] public void 新的几样也写得让人看懂()
    {
        var at = new DateTime(2026, 12, 30, 15, 0, 0);
        Assert.Equal("明天 15:00–16:30，提前 1 天、1 小时、10 分钟提醒", (E("a", at, Kind.Event) with { Minutes = 90, Alerts = "1440,60,10" }).When(Now));
        Assert.Equal("明天 15:00–16:30，提醒 4 次", (E("a", at, Kind.Event) with { Minutes = 90, Alerts = "1440,60,10" }).Brief(Now));
        Assert.Equal("明天 15:00，提前 30 分钟、到点", (E("a", at) with { Alerts = "30,0" }).Brief(Now));
        Assert.Equal("明天到周五 全天", (E("a", at.Date, Kind.Event) with { IsAllDay = true, Minutes = 3 * 1440 }).Brief(Now));
        Assert.Equal("每周二、四 19:00，到1月7日", (E("a", new(2026, 12, 29, 19, 0, 0)) with { Repeat = Repeat.Weekly, Days = Days.Tuesday | Days.Thursday, Until = new(2027, 1, 7) }).Brief(Now));
        Assert.Equal("每 2 周的周三 15:00", (E("a", at) with { Repeat = Repeat.Weekly, Every = 2 }).When(Now));
        Assert.Equal("每年 12 月 30 日 全天", (E("a", at.Date) with { Repeat = Repeat.Monthly, Every = 12, IsAllDay = true }).When(Now));
    }

    [Fact] public void 存一遍读回来一样旧文件里的提前量还认得()
    {
        var e = E("a", Now.AddHours(3)) with { Alerts = "60,10", Every = 2, Repeat = Repeat.Weekly, Days = Days.Tuesday | Days.Friday, Until = new(2027, 3, 1), Minutes = 30 };
        With(e);
        Assert.Equal(e with { IsDirty = true }, new Agenda(Path_).Find("a"));
        File.WriteAllText(Path_, """[{"Id":"a","Title":"开会","Start":"2026-12-29T17:00:00","RemindBefore":20}]""");
        Assert.Equal([20], new Agenda(Path_).Find("a")!.Rings);
    }

    [Fact] public void 日程没人理也不再弹第二次()
    {
        var q = new ReminderQueue(new());
        q.Update(With(E("开会", Now, Kind.Event)).Reminders(Now));
        var at = new DateTimeOffset(Now);
        Assert.NotNull(q.Tick(at, default));
        q.Ignore(at);
        Assert.Null(q.Tick(at.AddMinutes(30), default));
    }
}
