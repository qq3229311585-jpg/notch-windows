// 多次提醒、到几点、全天、细一点的重复：先写好的测试，功能做好以前会红。
// 平时不编译，这样跑：dotnet test Tests -p:NewSettings=true --filter NewSettingsTests
// 只从外面看：给 AI 填的参数，看弹几次、写给手机的是什么、卡片上怎么写。里面怎么存不管。
// 参数的名字：remind_before（一个数或几个数）、end、all_day、every、days（mon…sun）、until、times。
#if NEW_SETTINGS
using System.Text.Json.Nodes;

public class NewSettingsTests : IDisposable
{
    const string Chosen = FakeCloud.Home + "home/";
    static readonly DateTime Soon = DateTime.Today.AddDays(2).AddHours(15);
    readonly string folder = Directory.CreateTempSubdirectory().FullName;
    readonly FakeCloud cloud = new();
    Settings settings = new();
    string? secret;
    Agenda agenda;
    CalendarSync sync;

    public NewSettingsTests() => (agenda, sync) = Fresh();
    public void Dispose() => Directory.Delete(folder, true);

    string EventsFile => Path.Combine(folder, "events.json");

    (Agenda, CalendarSync) Fresh()
    {
        var a = new Agenda(EventsFile);
        return (a, new(a, () => secret, s => secret = s, () => settings, s => settings = s, cloud));
    }

    /// 换一台没见过这些事的电脑。
    async Task AnotherComputer()
    {
        File.Delete(EventsFile);
        (agenda, sync) = Fresh();
        await sync.RunAsync();
    }

    async Task Connect()
    {
        Assert.Null(await sync.ConnectAsync("example@icloud.com", FakeCloud.Password));
        await sync.ChooseAsync(Chosen);
    }

    static Plan Hear(string tool, string args, params Event[] known) => Assistant.Read(new JsonObject
    {
        ["content"] = "", ["tool_calls"] = new JsonArray(new JsonObject
        {
            ["id"] = "c0", ["type"] = "function", ["function"] = new JsonObject { ["name"] = tool, ["arguments"] = args },
        }),
    }, [], known.Select((e, i) => ($"e{i + 1}", e)).ToDictionary(p => p.Item1, p => p.e), DateTime.Now);

    static string At(DateTime t) => $"{t:yyyy-MM-dd HH:mm}";
    static string DayCode(DateTime t) => t.DayOfWeek.ToString()[..3].ToLowerInvariant();

    static Event New(string more, string kind = "event", DateTime? start = null)
    {
        var plan = Hear("add_events", $$"""{"events":[{"kind":"{{kind}}","title":"开会","start":"{{At(start ?? Soon)}}",{{more}}}]}""");
        Assert.Null(plan.Question);
        return Assert.Single(plan.Added);
    }

    Event Keep(Event e)
    {
        agenda.Set([new(e.Id, e)]);
        return e;
    }

    Event Change(Event old, string more)
    {
        var plan = Hear("update_event", $$"""{"id":"e1",{{more}}}""", old);
        Assert.Null(plan.Question);
        return Keep(Assert.Single(plan.Changes).After!);
    }

    /// 提前几分钟弹，从早到晚。
    int[] Before(DateTime? now = null) =>
        [.. agenda.Reminders(now ?? DateTime.Now).Select(r => (int)(r.Start - r.Due).TotalMinutes).OrderDescending()];

    DateTime[] Days(int count) =>
        [.. Enumerable.Range(0, count).Select(i => Soon.Date.AddDays(i)).Where(d => agenda.Day(d, DateTime.Now).Count > 0)];

    string Only() => Assert.Single(cloud.Files("home")).Value.Text;
    string[] Lines(string start) => [.. Only().Split("\r\n").Where(l => l.StartsWith(start, StringComparison.Ordinal))];

    static string Phone(string more, string alarms) =>
        "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Apple Inc.//iOS 18.0//EN\r\nBEGIN:VEVENT\r\nUID:P\r\nDTSTAMP:20260101T000000Z\r\n"
        + $"DTSTART:{Soon.ToUniversalTime():yyyyMMdd'T'HHmmss'Z'}\r\nDTEND:{Soon.AddHours(2).ToUniversalTime():yyyyMMdd'T'HHmmss'Z'}\r\nSUMMARY:看牙医\r\n{more}"
        + string.Concat(alarms.Split(' ').Select(t => $"BEGIN:VALARM\r\nACTION:DISPLAY\r\nDESCRIPTION:x\r\nTRIGGER:{t}\r\nEND:VALARM\r\n"))
        + "END:VEVENT\r\nEND:VCALENDAR\r\n";

    // —— 提醒几次 ——

    [Fact] public void 日程说了几次就弹几次到点还有一次()
    {
        Keep(New("\"remind_before\":[1440,60,10]"));
        Assert.Equal([1440, 60, 10, 0], Before());
    }

    [Fact] public void 提醒说了几次就只弹那几次()
    {
        Keep(New("\"remind_before\":[1440,60]", "todo"));
        Assert.Equal([1440, 60], Before());
    }

    [Fact] public void 只填一个数照旧认()
    {
        Keep(New("\"remind_before\":20", "todo"));
        Assert.Equal([20], Before());
    }

    [Fact] public void 重样的乱序的只算一次()
    {
        Keep(New("\"remind_before\":[10,60,10,0]"));
        Assert.Equal([60, 10, 0], Before());
    }

    [Fact] public void 已经来不及的那次不会马上弹出来()
    {
        var start = DateTime.Now.AddHours(2);
        Keep(New("\"remind_before\":[1440,30]", start: start));
        Assert.Equal([30, 0], Before());
    }

    [Fact] public void 做完了后面几次都不弹()
    {
        var e = Keep(New("\"remind_before\":[1440,60]", "todo"));
        Keep(e.Finish(DateTime.Now));
        Assert.Empty(Before());
    }

    [Fact] public void 关了再开几次提醒都还在()
    {
        Keep(New("\"remind_before\":[1440,60,10]"));
        (agenda, sync) = Fresh();
        Assert.Equal([1440, 60, 10, 0], Before());
    }

    [Fact] public void 旧版存的提前几分钟照样认()
    {
        File.WriteAllText(EventsFile, $$"""[{"Id":"a","Title":"开会","Start":"{{Soon:yyyy-MM-dd'T'HH:mm:ss}}","Kind":"Event","RemindBefore":20}]""");
        (agenda, sync) = Fresh();
        Assert.Equal([20, 0], Before());
    }

    // —— 跟手机对得上 ——

    [Fact] public async Task 几次提醒都写给手机换台电脑读得回来()
    {
        await Connect();
        Keep(New("\"remind_before\":[1440,60,10]"));
        await sync.RunAsync();
        Assert.Equal(4, Lines("TRIGGER").Length);
        await AnotherComputer();
        Assert.Equal([1440, 60, 10, 0], Before());
    }

    [Fact] public async Task 手机上设的几次电脑都弹()
    {
        cloud.Phone("home", "p.ics", Phone("", "-P1D -PT1H -PT10M"));
        await Connect();
        Assert.Equal([1440, 60, 10, 0], Before());
    }

    [Theory]
    [InlineData("改名")]
    [InlineData("改时间")]
    [InlineData("改备注")]
    public async Task 改别的不盖掉手机上的几次提醒(string what)
    {
        cloud.Phone("home", "p.ics", Phone("", "-P1D -PT1H -PT10M"));
        await Connect();
        Change(agenda.Find("P")!, what switch
        {
            "改名" => "\"title\":\"复查\"", "改时间" => $"\"start\":\"{At(Soon.AddHours(1))}\"", _ => "\"note\":\"带病历\"",
        });
        await sync.RunAsync();
        Assert.Equal(["TRIGGER:-P1D", "TRIGGER:-PT1H", "TRIGGER:-PT10M"], Lines("TRIGGER"));
        Assert.Equal([1440, 60, 10, 0], Before());
    }

    [Fact] public async Task 真说了改提醒才换掉手机上的()
    {
        cloud.Phone("home", "p.ics", Phone("", "-P1D -PT1H"));
        await Connect();
        Change(agenda.Find("P")!, "\"remind_before\":[30]");
        await sync.RunAsync();
        Assert.Equal([30, 0], Before());
        Assert.DoesNotContain("TRIGGER:-P1D", Only());
        Assert.Contains("PT30M", Only());
    }

    [Fact] public async Task 别的日历里的几次提醒也弹但绝不写()
    {
        cloud.Phone("work", "p.ics", Phone("", "-P1D -PT1H"));
        await Connect();
        Assert.Equal([1440, 60, 0], Before());
        Assert.DoesNotContain(cloud.Log, l => l.Method is "PUT" or "DELETE" && l.Url.AbsolutePath.Contains("/work/"));
    }

    [Fact] public async Task 到几点写给手机也读得回来()
    {
        await Connect();
        Keep(New($"\"end\":\"{At(Soon.AddMinutes(90))}\""));
        await sync.RunAsync();
        Assert.EndsWith($"{Soon.AddMinutes(90):yyyyMMdd'T'HHmmss}", Assert.Single(Lines("DTEND")));
        await AnotherComputer();
        Assert.Contains("16:30", Assert.Single(agenda.Open(DateTime.Now)).When(DateTime.Now));
    }

    [Fact] public async Task 全天的只写日期()
    {
        await Connect();
        Keep(New("\"all_day\":true", start: Soon.Date));
        await sync.RunAsync();
        Assert.Contains($"DTSTART;VALUE=DATE:{Soon:yyyyMMdd}", Only());
        await AnotherComputer();
        Assert.Equal([Soon.Date], Days(5));
    }

    // —— AI 自己选日历，设置里不用选（参数 calendar，填日历的名字）——

    async Task ConnectOnly() => Assert.Null(await sync.ConnectAsync("example@icloud.com", FakeCloud.Password));
    int CountIn(string name) => cloud.Boxes.Values.Where(b => b.Name == name).Sum(b => b.Items.Count);

    [Fact] public async Task 放进AI选的日历不用先在设置里选()
    {
        await ConnectOnly();
        Keep(New("\"calendar\":\"工作\""));
        await sync.RunAsync();
        Assert.Equal((1, 0), (CountIn("工作"), CountIn("家庭")));
        Assert.Equal(0, cloud.Count("MKCALENDAR"));
    }

    [Fact] public async Task 没有这个日历就新建只建一个()
    {
        await ConnectOnly();
        Keep(New("\"calendar\":\"课程\""));
        Keep(New("\"calendar\":\"课程\"", start: Soon.AddHours(3)));
        await sync.RunAsync();
        await sync.RunAsync();
        Assert.Single(cloud.Boxes.Values, b => b.Name == "课程");
        Assert.Equal((2, 1), (CountIn("课程"), cloud.Count("MKCALENDAR")));
    }

    [Fact] public async Task 没说哪个就放生活()
    {
        await ConnectOnly();
        Keep(New("\"note\":\"x\""));
        await sync.RunAsync();
        Assert.Equal((1, 0, 0), (CountIn("生活"), CountIn("家庭"), CountIn("工作")));
    }

    [Fact] public async Task 只能看的日历不写()
    {
        cloud.Boxes[FakeCloud.Home + "work/"].CanWrite = false;
        await ConnectOnly();
        Keep(New("\"calendar\":\"工作\""));
        await sync.RunAsync();
        Assert.Empty(cloud.Files("work"));
        Assert.Equal((1, 1), (CountIn("生活"), agenda.Open(DateTime.Now).Count));
    }

    [Fact] public async Task 手机上本来就有的事绝不动()
    {
        cloud.Phone("work", "p.ics", Phone("", "-PT1H"));
        var was = cloud.Files("work")["p.ics"];
        await ConnectOnly();
        Keep(New("\"calendar\":\"工作\"", start: Soon.AddHours(5)));
        await sync.RunAsync();
        Assert.Equal((2, was), (cloud.Files("work").Count, cloud.Files("work")["p.ics"]));
    }

    [Fact] public async Task 没连手机时只记在电脑上连上再传()
    {
        Keep(New("\"calendar\":\"工作\""));
        await sync.RunAsync();
        Assert.Empty(cloud.Log);
        await ConnectOnly();
        await sync.RunAsync();
        Assert.Equal(1, CountIn("工作"));
    }

    [Fact] public async Task 删掉只删自己记的那件()
    {
        await ConnectOnly();
        var e = Keep(New("\"calendar\":\"工作\""));
        await sync.RunAsync();
        Assert.Equal(1, CountIn("工作"));
        agenda.Set([new(e.Id, null)]);
        await sync.RunAsync();
        Assert.Equal((0, 1), (CountIn("工作"), cloud.Count("DELETE")));
    }

    // —— 重复 ——

    [Fact] public async Task 每周两天的重复()
    {
        await Connect();
        Keep(New($"\"repeat\":\"weekly\",\"days\":[\"{DayCode(Soon)}\",\"{DayCode(Soon.AddDays(2))}\"]"));
        DateTime[] expected = [Soon.Date, Soon.Date.AddDays(2), Soon.Date.AddDays(7), Soon.Date.AddDays(9)];
        Assert.Equal(expected, Days(14));
        await sync.RunAsync();
        Assert.Contains("BYDAY=", Lines("RRULE").Single());
        await AnotherComputer();
        Assert.Equal(expected, Days(14));
        Assert.False(agenda.Open(DateTime.Now)[0].IsReadOnly);
    }

    [Fact] public async Task 每两周一次()
    {
        await Connect();
        Keep(New("\"repeat\":\"weekly\",\"every\":2"));
        Assert.Equal([Soon.Date, Soon.Date.AddDays(14)], Days(21));
        await sync.RunAsync();
        Assert.Contains("INTERVAL=2", Lines("RRULE").Single());
        await AnotherComputer();
        Assert.Equal([Soon.Date, Soon.Date.AddDays(14)], Days(21));
    }

    [Fact] public async Task 重复到哪天为止那天还算()
    {
        await Connect();
        Keep(New($"\"repeat\":\"daily\",\"until\":\"{Soon.AddDays(2):yyyy-MM-dd}\""));
        DateTime[] expected = [Soon.Date, Soon.Date.AddDays(1), Soon.Date.AddDays(2)];
        Assert.Equal(expected, Days(8));
        await sync.RunAsync();
        Assert.Contains("UNTIL=", Lines("RRULE").Single());
        await AnotherComputer();
        Assert.Equal(expected, Days(8));
    }

    [Fact] public void 说了几次就重复几次()
    {
        Keep(New("\"repeat\":\"daily\",\"times\":3"));
        Assert.Equal([Soon.Date, Soon.Date.AddDays(1), Soon.Date.AddDays(2)], Days(8));
    }

    [Fact] public void 重复完了就不再提醒()
    {
        Keep(New("\"repeat\":\"daily\",\"times\":2"));
        Assert.Empty(Before(Soon.AddDays(10)));
        Assert.Empty(agenda.Open(Soon.AddDays(10)));
    }

    // —— AI 会改 ——

    [Fact] public void 说一句就能改提醒几次()
    {
        Change(Keep(New("\"note\":\"x\"")), "\"remind_before\":[120,15]");
        Assert.Equal([120, 15, 0], Before());
    }

    [Fact] public void 说一句就能改重复()
    {
        Change(Keep(New("\"note\":\"x\"")), "\"repeat\":\"daily\"");
        Assert.Equal(4, Days(4).Length);
    }

    [Fact] public void 改地点不动提醒和重复()
    {
        Change(Keep(New("\"remind_before\":[1440,60],\"repeat\":\"daily\"")), "\"location\":\"三楼\"");
        Assert.Equal([1440, 60, 0], Before());
        Assert.Equal(4, Days(4).Length);
    }

    [Fact] public void 提醒说得跟原来一样就是没变()
    {
        var plan = Hear("update_event", """{"id":"e1","remind_before":[1440,60]}""", New("\"remind_before\":[1440,60]"));
        Assert.Empty(plan.Changes);
        Assert.Single(plan.Known);
    }

    [Theory]
    [InlineData("\"remind_before\":\"一天\"")]
    [InlineData("\"remind_before\":[-5]")]
    [InlineData("\"repeat\":\"weekly\",\"every\":-1")]
    [InlineData("\"repeat\":\"daily\",\"times\":0")]
    [InlineData("\"repeat\":\"weekly\",\"days\":[\"xyz\"]")]
    [InlineData("\"end\":\"昨天\"")]
    public void AI填错了不会崩也不会记出怪东西(string more)
    {
        var plan = Hear("add_events", $$"""{"events":[{"kind":"event","title":"开会","start":"{{At(Soon)}}",{{more}}}]}""");
        Assert.True(plan.Question is not null || plan.Added.Count == 1);
        foreach (var e in plan.Added) Keep(e);
        Assert.All(Before(), b => Assert.True(b >= 0));
    }

    [Fact] public void 没用到新设置的话发给AI的一字不变用到了才多写()
    {
        string Line(Event e) => Assistant.Describe("x", DateTime.Now, new Dictionary<string, Event> { ["e1"] = e }).Split('\n').Single(l => l.StartsWith("e1 "));
        Assert.Equal($"e1 | {At(Soon)} | 开会", Line(New("\"note\":\"x\"")));
        Assert.Contains("提前", Line(New("\"remind_before\":[1440,60]")));
    }

    // —— 卡片上写清楚 ——

    [Theory]
    [InlineData("\"remind_before\":[1440,60,10]", "提前 1 天、1 小时、10 分钟")]
    [InlineData("\"repeat\":\"weekly\",\"every\":2", "每 2 周")]
    [InlineData("\"repeat\":\"daily\",\"every\":3", "每 3 天")]
    public void 卡片上看得出设了什么(string more, string expected) => Assert.Contains(expected, New(more).Brief(DateTime.Now));

    [Fact] public void 卡片上写到几点()
    {
        var text = New($"\"end\":\"{At(Soon.AddMinutes(90))}\"").Brief(DateTime.Now);
        Assert.Contains("15:00", text);
        Assert.Contains("16:30", text);
    }

    [Fact] public void 全天的不写零点()
    {
        var text = New("\"all_day\":true", start: Soon.Date).Brief(DateTime.Now);
        Assert.Contains("全天", text);
        Assert.DoesNotContain("00:00", text);
    }
}
#endif
