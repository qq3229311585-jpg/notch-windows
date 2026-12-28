public class ICloudTests : IDisposable
{
    const string Chosen = FakeCloud.Home + "home/";
    readonly string folder = Directory.CreateTempSubdirectory().FullName;
    readonly FakeCloud cloud = new();
    Settings settings = new();
    string? secret;
    Agenda agenda;
    CalendarSync sync;

    static readonly DateTime Soon = DateTime.Today.AddDays(2).AddHours(15);

    public ICloudTests()
    {
        agenda = new Agenda(EventsFile);
        sync = Open();
    }

    string EventsFile => Path.Combine(folder, "events.json");
    CalendarSync Open() => new(agenda, () => secret, s => secret = s, () => settings, s => settings = s, cloud);
    public void Dispose() => Directory.Delete(folder, true);

    async Task Connect(bool choose = true)
    {
        Assert.Null(await sync.ConnectAsync("example@icloud.com", FakeCloud.Password));
        if (choose) await sync.ChooseAsync(Chosen);
    }

    Event Add(string id, string title, Kind kind = Kind.Todo, DateTime? start = null)
    {
        var e = new Event(id, title, start ?? Soon) { Kind = kind };
        agenda.Set([new(id, e)]);
        return e;
    }

    void Change(string id, Func<Event, Event> change) => agenda.Set([new(id, change(agenda.Find(id)!))]);

    static string Ics(string uid, string title, DateTime start, string more = "") =>
        $"BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Apple Inc.//iOS 18.0//EN\r\nBEGIN:VEVENT\r\nUID:{uid}\r\nDTSTAMP:20260101T000000Z\r\n"
        + $"DTSTART:{start.ToUniversalTime():yyyyMMdd'T'HHmmss'Z'}\r\nDTEND:{start.AddHours(2).ToUniversalTime():yyyyMMdd'T'HHmmss'Z'}\r\n"
        + $"SUMMARY:{title}\r\n{more}END:VEVENT\r\nEND:VCALENDAR\r\n";

    string Only(string box = "home") => Assert.Single(cloud.Files(box)).Value.Text;

    [Fact] public async Task 连上后能列出日历认得颜色和能不能写()
    {
        cloud.Boxes[FakeCloud.Home + "work/"].CanWrite = false;
        cloud.Boxes[FakeCloud.Home + "tasks/"] = new("提醒事项") { Component = "VTODO" };
        await Connect(choose: false);
        Assert.Equal(["家庭", "工作"], sync.Calendars.Select(c => c.Name));
        Assert.Equal("#1BADF8", sync.Calendars[0].Color);
        Assert.False(sync.Calendars[1].CanWrite);
        Assert.All(cloud.Log, l => Assert.Equal("https", l.Url.Scheme));
        Assert.Equal("p42-caldav.icloud.com", cloud.Log[^1].Url.Host);
    }

    [Fact] public async Task 没选日历之前什么都不写()
    {
        Add("a", "取快递");
        await Connect(choose: false);
        await sync.RunAsync();
        Assert.Equal(0, cloud.Count("PUT") + cloud.Count("DELETE") + cloud.Count("MKCALENDAR"));
    }

    [Fact] public async Task 选好日历把没做完的传上去做完的不传()
    {
        Add("a", "取快递");
        Add("b", "交材料");
        Change("b", e => e with { IsDone = true });
        await Connect();
        var ics = Only();
        Assert.Contains("UID:a", ics);
        Assert.Contains("SUMMARY:取快递", ics);
        Assert.Contains("X-NOTCH-KIND:TODO", ics);
        Assert.Contains($"DTSTART;TZID=", ics);
        Assert.Contains("BEGIN:VTIMEZONE", ics);
        Assert.Contains("BEGIN:VALARM", ics);
        Assert.False(agenda.Find("a")!.IsDirty);
        Assert.NotNull(agenda.Find("a")!.Etag);
    }

    [Fact] public async Task 新建测试日历并选上()
    {
        Add("a", "取快递");
        await Connect(choose: false);
        Assert.Null(await sync.CreateAsync());
        Assert.Equal("测试", sync.Chosen?.Name);
        var box = Assert.Single(cloud.Boxes.Values, b => b.Name == "测试");
        Assert.Single(box.Items);
        Assert.Equal(1, cloud.Count("MKCALENDAR"));
    }

    [Fact] public async Task 本机改了删了那边跟着变()
    {
        await Connect();
        Add("a", "取快递");
        await sync.RunAsync();
        Change("a", e => e with { IsDone = true });
        await sync.RunAsync();
        Assert.Contains("X-NOTCH-DONE:1", Only());
        Assert.DoesNotContain("VALARM", Only());
        agenda.Set([new("a", null)]);
        Assert.Null(agenda.Find("a"));
        Assert.Empty(agenda.Open(DateTime.Now));
        await sync.RunAsync();
        Assert.Empty(cloud.Files("home"));
        Assert.DoesNotContain("\"a\"", File.ReadAllText(EventsFile));
    }

    [Fact] public async Task 删了又撤销照样在()
    {
        await Connect();
        var e = Add("a", "取快递");
        await sync.RunAsync();
        var before = agenda.Set([new("a", null)]);
        agenda.Set(before);
        await sync.RunAsync();
        Assert.Single(cloud.Files("home"));
        Assert.Equal(e.Title, agenda.Find("a")?.Title);
    }

    [Fact] public async Task 删掉传完以后撤销会重新传()
    {
        await Connect();
        Add("a", "取快递");
        await sync.RunAsync();
        var before = agenda.Set([new("a", null)]);
        await sync.RunAsync();
        agenda.Set(before);
        await sync.RunAsync();
        Assert.Single(cloud.Files("home"));
    }

    [Fact] public async Task 手机上改了时间本机跟着变()
    {
        await Connect();
        Add("a", "取快递");
        await sync.RunAsync();
        var later = Soon.AddDays(1);
        cloud.Phone("home", "a.ics", Ics("a", "取大件", later));
        await sync.RunAsync();
        var e = agenda.Find("a")!;
        Assert.Equal(("取大件", later, Kind.Todo), (e.Title, e.Start, e.Kind));
        Assert.Equal(later, agenda.Reminders(DateTime.Now).Single().Start.DateTime);
    }

    [Fact] public async Task 手机上新加的当日程手机上删了本机也没了()
    {
        await Connect();
        cloud.Phone("home", "X%20Y.ics", Ics("PHONE-1", "看牙医", Soon, "LOCATION:口腔医院\r\n"));
        await sync.RunAsync();
        var e = agenda.Find("PHONE-1")!;
        Assert.Equal((Kind.Event, "口腔医院", false), (e.Kind, e.Location, e.IsReadOnly));
        cloud.PhoneDelete("home", "X%20Y.ics");
        await sync.RunAsync();
        Assert.Null(agenda.Find("PHONE-1"));
    }

    [Fact] public async Task 挪到读的范围外面不当删了()
    {
        await Connect();
        Add("a", "取快递");
        await sync.RunAsync();
        // 假服务器照样会列出来，所以让它从查询里消失、单独拿还在。
        var far = DateTime.Today.AddDays(400);
        var moved = false;
        cloud.Before = (method, path) =>
        {
            if (method == "REPORT" && path == Chosen) cloud.Boxes[Chosen].Items.Remove("a.ics");
            if (method == "GET" && !moved) { moved = true; cloud.Phone("home", "a.ics", Ics("a", "取快递", far)); }
        };
        cloud.Boxes[Chosen].Version++;
        await sync.RunAsync();
        Assert.Equal(far, agenda.Find("a")?.Start);
    }

    [Fact] public async Task 两边都改了本机说了算()
    {
        await Connect();
        Add("a", "取快递");
        await sync.RunAsync();
        cloud.Phone("home", "a.ics", Ics("a", "手机改的", Soon));
        Change("a", e => e with { Title = "本机改的" });
        await sync.RunAsync();
        Assert.Contains("SUMMARY:本机改的", Only());
        Assert.Equal("本机改的", agenda.Find("a")!.Title);
    }

    [Fact] public async Task 传的时候被手机抢先就重读再试()
    {
        await Connect();
        Add("a", "取快递");
        await sync.RunAsync();
        Change("a", e => e with { Title = "本机改的" });
        var once = false;
        cloud.Before = (method, _) =>
        {
            if (method == "PUT" && !once) { once = true; cloud.Phone("home", "a.ics", Ics("a", "手机改的", Soon, "X-PHONE:1\r\n")); }
        };
        var puts = cloud.Count("PUT");
        await sync.RunAsync();
        Assert.Equal(puts + 2, cloud.Count("PUT"));
        Assert.Contains("SUMMARY:本机改的", Only());
        Assert.Contains("X-PHONE:1", Only());
        Assert.Null(sync.Trouble);
    }

    [Fact] public async Task 传到一半又改了下一轮补上()
    {
        await Connect();
        Add("a", "取快递");
        var once = false;
        cloud.Before = (method, _) => { if (method == "PUT" && !once) { once = true; Change("a", e => e with { Title = "又改了" }); } };
        await sync.RunAsync();
        Assert.True(agenda.Find("a")!.IsDirty);
        await sync.RunAsync();
        Assert.Contains("SUMMARY:又改了", Only());
    }

    [Fact] public async Task 传到一半删掉了下一轮去删()
    {
        await Connect();
        Add("a", "取快递");
        cloud.Before = (method, _) => { if (method == "PUT") agenda.Set([new("a", null)]); };
        await sync.RunAsync();
        await sync.RunAsync();
        Assert.Empty(cloud.Files("home"));
    }

    [Fact] public async Task 回话里没有ETag就再读一次()
    {
        cloud.IsSilent = true;
        await Connect();
        Add("a", "取快递");
        await sync.RunAsync();
        Assert.NotNull(agenda.Find("a")!.Etag);
        Assert.False(agenda.Find("a")!.IsDirty);
    }

    [Fact] public async Task 没网照样记有网了补上()
    {
        await Connect();
        cloud.IsOffline = true;
        Add("a", "取快递");
        await sync.RunAsync();
        Assert.Equal(SyncTrouble.Offline, sync.Trouble);
        agenda = new Agenda(EventsFile);
        sync = Open();
        cloud.IsOffline = false;
        await sync.RunAsync();
        Assert.Null(sync.Trouble);
        Assert.Single(cloud.Files("home"));
    }

    [Fact] public async Task 专用密码不对什么都不记下()
    {
        Assert.Equal(SyncTrouble.BadPassword, await sync.ConnectAsync("example@icloud.com", "wrong"));
        Assert.Equal(SyncTrouble.BadPassword, await sync.ConnectAsync("nobody@icloud.com", FakeCloud.Password));
        Assert.Null(secret);
        Assert.Null(settings.Account);
    }

    [Fact] public async Task 密码失效以后不再一直试()
    {
        await Connect();
        secret = "expired";
        await sync.RunAsync();
        Assert.Equal(SyncTrouble.BadPassword, sync.Trouble);
        var count = cloud.Log.Count;
        await sync.RunAsync();
        Assert.Equal(count, cloud.Log.Count);
        Assert.Null(await sync.ConnectAsync("example@icloud.com", FakeCloud.Password));
        Assert.Null(sync.Trouble);
    }

    [Fact] public async Task 日历没动就不读()
    {
        await Connect();
        Add("a", "取快递");
        await sync.RunAsync();
        await sync.RunAsync();
        var reads = cloud.Count("REPORT") + cloud.Count("GET");
        await sync.RunAsync();
        await sync.RunAsync();
        Assert.Equal(reads, cloud.Count("REPORT") + cloud.Count("GET"));
    }

    [Fact] public async Task 别的日历只读能提醒绝不写()
    {
        cloud.Phone("work", "m.ics", Ics("M", "开周会", Soon));
        await Connect();
        var e = Assert.Single(agenda.Open(DateTime.Now));
        Assert.Equal(("开周会", true, Kind.Event), (e.Title, e.IsReadOnly, e.Kind));
        Assert.Single(agenda.Reminders(DateTime.Now));
        agenda.Set([new(e.Id, null)]);
        agenda.Set([new(e.Id, e with { Title = "改" })]);
        await sync.RunAsync();
        Assert.Equal("开周会", agenda.Find(e.Id)?.Title);
        Assert.DoesNotContain(cloud.Log, l => l.Method is "PUT" or "DELETE" && l.Url.AbsolutePath.Contains("/work/"));
    }

    [Fact] public async Task 关掉的日历不提醒打开又回来()
    {
        cloud.Phone("work", "m.ics", Ics("M", "开周会", Soon));
        await Connect();
        await sync.Listen(FakeCloud.Home + "work/", false);
        Assert.Empty(agenda.Open(DateTime.Now));
        await sync.Listen(FakeCloud.Home + "work/", true);
        Assert.Single(agenda.Open(DateTime.Now));
    }

    [Fact] public async Task 重复的只读日程一次一次展开()
    {
        cloud.Phone("work", "r.ics", Ics("R", "例会", Soon, "RRULE:FREQ=DAILY;COUNT=3\r\n"));
        await Connect();
        Assert.Equal([Soon, Soon.AddDays(1), Soon.AddDays(2)], agenda.Open(DateTime.Now).Select(e => e.Start));
    }

    [Fact] public async Task 选中日历里表达不了的重复只看不写()
    {
        cloud.Phone("home", "r.ics", Ics("R", "隔周会", Soon, "RRULE:FREQ=WEEKLY;INTERVAL=2;COUNT=2\r\n"));
        await Connect();
        var all = agenda.Open(DateTime.Now);
        Assert.Equal([Soon, Soon.AddDays(14)], all.Select(e => e.Start));
        Assert.All(all, e => Assert.True(e.IsReadOnly));
        Assert.Equal(0, cloud.Count("PUT"));
    }

    [Fact] public async Task 重复提醒做完一次记得住()
    {
        await Connect();
        var start = DateTime.Today.AddHours(9);
        agenda.Set([new("a", new Event("a", "吃药", start) { Repeat = Repeat.Weekdays, DoneUntil = start })]);
        await sync.RunAsync();
        Assert.Contains("RRULE:FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR", Only());
        // 换一台没见过它的电脑读回来。
        File.Delete(EventsFile);
        agenda = new Agenda(EventsFile);
        sync = Open();
        await sync.RunAsync();
        var e = agenda.Find("a")!;
        Assert.Equal((Repeat.Weekdays, start, start), (e.Repeat, e.Start, e.DoneUntil!.Value));
    }

    [Fact] public async Task 改已有的事时不认识的行原样留着()
    {
        await Connect();
        const string map = "X-APPLE-STRUCTURED-LOCATION;VALUE=URI;X-TITLE=\"a:b;c\":geo:31.2,121.4";
        cloud.Phone("home", "p.ics", Ics("P", "看牙医", Soon,
            $"LOCATION:医院\r\n{map}\r\nATTENDEE;CN=x:mailto:a@example.com\r\nBEGIN:VALARM\r\nACTION:AUDIO\r\nTRIGGER:-PT30M\r\nEND:VALARM\r\n"));
        await sync.RunAsync();
        var was = Only();
        Assert.Equal(30, agenda.Find("P")!.RemindBefore);
        Change("P", e => e with { Title = "复查牙齿" });
        await sync.RunAsync();
        var now = Only();
        foreach (var line in was.Split("\r\n").Where(l => l.Length > 0 && !l.StartsWith("SUMMARY") && !l.StartsWith("DTSTAMP")))
            Assert.Contains(line + "\r\n", now);
        Assert.Contains("SUMMARY:复查牙齿", now);
        // 改时间：长短照旧，手机上设的闹钟也照旧，它是从开始往前数的，自己会跟着走。
        Change("P", e => e with { Start = Soon.AddHours(1) });
        await sync.RunAsync();
        now = Only();
        Assert.Contains(map, now);
        Assert.Contains("TRIGGER:-PT30M", now);
        Assert.Contains("ACTION:AUDIO", now);
        Assert.Equal(Soon.AddHours(1), agenda.Find("P")!.Start);
        // 换一台没见过它的电脑读回来，提前几分钟还认得。
        File.Delete(EventsFile);
        agenda = new Agenda(EventsFile);
        sync = Open();
        await sync.RunAsync();
        var read = agenda.Find("P")!;
        Assert.Equal((Soon.AddHours(1), 30, "医院"), (read.Start, read.RemindBefore, read.Location));
    }

    [Fact] public async Task 换日历时没做完的换个编号传过去()
    {
        Add("a", "取快递");
        await Connect();
        await sync.ChooseAsync(FakeCloud.Home + "work/");
        Assert.Single(cloud.Files("work"));
        Assert.Empty(cloud.Files("home"));
        Assert.Null(sync.Trouble);
        Assert.Single(agenda.Open(DateTime.Now));
    }

    [Fact] public async Task 带闹钟的事改名字属性还在闹钟前面()
    {
        await Connect();
        Add("a", "取快递");
        await sync.RunAsync();
        Change("a", e => e with { Title = "取大件" });
        await sync.RunAsync();
        Assert.Null(sync.Trouble);
        var ics = Only();
        Assert.True(ics.IndexOf("SUMMARY:取大件", StringComparison.Ordinal) < ics.IndexOf("BEGIN:VALARM", StringComparison.Ordinal));
        Assert.True(ics.IndexOf("X-NOTCH-KIND", StringComparison.Ordinal) < ics.IndexOf("BEGIN:VALARM", StringComparison.Ordinal));
    }

    [Fact] public async Task 换日历时手机上建的不抄过去()
    {
        await Connect();
        cloud.Phone("home", "p.ics", Ics("P", "看牙医", Soon));
        cloud.Phone("home", "q.ics", Ics("Q", "开家长会", Soon.AddHours(2)));
        await sync.RunAsync();
        // 在软件里改过的手机日程，换走以后也还要提醒。
        Change("Q", e => e with { Title = "开会" });
        await sync.RunAsync();
        await sync.ChooseAsync(FakeCloud.Home + "work/");
        Assert.Empty(cloud.Files("work"));
        Assert.Equal(["看牙医", "开会"], agenda.Open(DateTime.Now).Select(e => e.Title));
        Assert.All(agenda.Open(DateTime.Now), e => Assert.True(e.IsReadOnly));
    }

    [Fact] public async Task 早就过去的日程不往上传()
    {
        Add("a", "开过的会", Kind.Event, DateTime.Today.AddDays(-9));
        await Connect();
        Assert.Empty(cloud.Files("home"));
        Assert.NotNull(agenda.Find("a"));
    }

    [Fact] public async Task 一件总传不上不耽误别的日历()
    {
        cloud.Phone("work", "m.ics", Ics("M", "开周会", Soon));
        cloud.Refused = body => body.Contains("传不上");
        Add("a", "传不上");
        Add("b", "取快递");
        await Connect();
        Assert.Equal(SyncTrouble.Server, sync.Trouble);
        Assert.Single(cloud.Files("home"));
        Assert.Contains(agenda.Open(DateTime.Now), e => e.Title == "开周会");
    }

    [Fact] public async Task 建日历的时候断开不出错()
    {
        await Connect(choose: false);
        cloud.Before = (method, _) => { if (method == "MKCALENDAR") sync.Disconnect(); };
        Assert.Null(await sync.CreateAsync());
        Assert.Null(settings.Account);
    }

    [Fact] public void 每周的日程过了这次就看下一次()
    {
        var next = DateTime.Today.AddDays(1).AddHours(10);
        agenda.Set([new("w", new Event("w", "上课", next.AddDays(-14)) { Kind = Kind.Event, Repeat = Repeat.Weekly, Location = "教室" })]);
        var now = next.AddMinutes(-15);
        Assert.Equal(next, Assert.Single(agenda.Open(now)).Current(now));
        Assert.Contains(agenda.Reminders(now), r => r.Due.DateTime == next.AddMinutes(-10));
        Assert.Equal(next, agenda.Find("w")!.Current(next.AddMinutes(30)));
    }

    [Fact] public async Task 断开忘掉密码和只读日程本机记的留着()
    {
        cloud.Phone("work", "m.ics", Ics("M", "开周会", Soon));
        Add("a", "取快递");
        await Connect();
        sync.Disconnect();
        Assert.Null(secret);
        Assert.Null(settings.Account);
        Assert.Null(settings.Calendar);
        Assert.Equal("取快递", Assert.Single(agenda.Open(DateTime.Now)).Title);
    }

    [Fact] public async Task 手机上设的几次提醒都认得改时间不会丢()
    {
        const string bells = "BEGIN:VALARM\r\nACTION:DISPLAY\r\nTRIGGER:-P1D\r\nEND:VALARM\r\nBEGIN:VALARM\r\nACTION:DISPLAY\r\nTRIGGER:-PT15M\r\nEND:VALARM\r\n"
            + "BEGIN:VALARM\r\nACTION:NONE\r\nTRIGGER;VALUE=DATE-TIME:19760401T005545Z\r\nEND:VALARM\r\n";
        await Connect();
        cloud.Phone("home", "p.ics", Ics("P", "看牙医", Soon, bells));
        await sync.RunAsync();
        Assert.Equal(("1440,15", 120), (agenda.Find("P")!.Alerts, agenda.Find("P")!.Minutes));
        Change("P", e => e with { Start = Soon.AddDays(1) });
        await sync.RunAsync();
        Assert.Equal(Soon.AddDays(1), agenda.Find("P")!.Start);
        foreach (var part in new[] { "TRIGGER:-P1D", "TRIGGER:-PT15M", "19760401T005545Z" }) Assert.Contains(part, Only());
        // 真改了提醒才换，不认识的那个还在。
        Change("P", e => e with { Alerts = "60,10" });
        await sync.RunAsync();
        Assert.DoesNotContain("TRIGGER:-P1D", Only());
        Assert.Contains("19760401T005545Z", Only());
        Assert.Equal("60,10", (await Elsewhere("P")).Alerts);
    }

    [Theory]
    [InlineData("RRULE:FREQ=DAILY;INTERVAL=2")]
    [InlineData("RRULE:FREQ=WEEKLY;BYDAY=")]
    [InlineData("RRULE:FREQ=WEEKLY;INTERVAL=2;BYDAY=")]
    [InlineData("RRULE:FREQ=MONTHLY;INTERVAL=3")]
    [InlineData("RRULE:FREQ=YEARLY")]
    public async Task 细一点的重复传上去读回来都一样(string rule)
    {
        await Connect();
        var days = Event.Of(Soon.DayOfWeek) | Event.Of(Soon.AddDays(2).DayOfWeek);
        var e = new Event("a", "上课", Soon) { Kind = Kind.Event, Minutes = 90, Alerts = "1440,10", Until = Soon.Date.AddDays(100) };
        e = rule switch
        {
            _ when rule.Contains("DAILY") => e with { Repeat = Repeat.Daily, Every = 2 },
            _ when rule.Contains("WEEKLY;B") => e with { Repeat = Repeat.Weekly, Days = days },
            _ when rule.Contains("WEEKLY") => e with { Repeat = Repeat.Weekly, Days = days, Every = 2 },
            _ when rule.Contains("MONTHLY") => e with { Repeat = Repeat.Monthly, Every = 3 },
            _ => e with { Repeat = Repeat.Monthly, Every = 12, Until = Soon.Date.AddYears(3) },
        };
        agenda.Set([new("a", e)]);
        await sync.RunAsync();
        // 几项的先后不一定，只看都在不在。
        foreach (var part in rule[6..].Split(';')) Assert.Contains(part, Only());
        Assert.True(rule.Contains("INTERVAL") == Only().Contains("INTERVAL"), Only());
        var read = await Elsewhere("a");
        Assert.False(read.IsReadOnly);
        Assert.Equal((e.Repeat, e.Every, e.Days, e.Until, e.Minutes, e.Alerts, e.Start), (read.Repeat, read.Every, read.Days, read.Until, read.Minutes, read.Alerts, read.Start));
    }

    [Fact] public async Task 我们记的全天传上去读回来一样手机上的节日还是不管()
    {
        await Connect();
        agenda.Set([new("a", new Event("a", "出差", Soon.Date) { Kind = Kind.Event, IsAllDay = true, Minutes = 3 * 1440, Alerts = "1440" })]);
        cloud.Phone("home", "n.ics", $"BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nUID:N\r\nDTSTART;VALUE=DATE:{Soon:yyyyMMdd}\r\nDTEND;VALUE=DATE:{Soon.AddDays(1):yyyyMMdd}\r\nSUMMARY:元旦\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n");
        await sync.RunAsync();
        var ics = cloud.Files("home")["a.ics"].Text;
        Assert.Contains($"DTSTART;VALUE=DATE:{Soon:yyyyMMdd}", ics);
        Assert.Contains($"DTEND;VALUE=DATE:{Soon.AddDays(3):yyyyMMdd}", ics);
        // 前一天早上九点，和当天早上九点。
        Assert.True(ics.Contains("TRIGGER:-PT15H") || ics.Contains("TRIGGER:-PT900M"), ics);
        Assert.True(ics.Contains("TRIGGER:PT9H") || ics.Contains("TRIGGER:PT540M"), ics);
        var read = await Elsewhere("a");
        Assert.Equal((true, 3 * 1440, "1440", Soon.Date), (read.IsAllDay, read.Minutes, read.Alerts, read.Start));
        Assert.Equal("出差", Assert.Single(agenda.Open(DateTime.Now)).Title);
    }

    /// 换一台没见过它的电脑读回来。
    async Task<Event> Elsewhere(string id)
    {
        File.Delete(EventsFile);
        agenda = new Agenda(EventsFile);
        sync = Open();
        await sync.RunAsync();
        Assert.Null(sync.Trouble);
        return agenda.Find(id)!;
    }

    [Fact] public async Task 点名的日历只碰我们自己记的()
    {
        const string work = FakeCloud.Home + "work/";
        cloud.Boxes[FakeCloud.Home + "third/"] = new("运动");
        cloud.Phone("work", "m.ics", Ics("M", "开周会", Soon));
        await Connect(choose: false);
        Assert.Equal(work, sync.Named("工作日历")?.Path);
        Assert.Null(sync.Named("学习"));
        agenda.Set([new("a", new Event("a", "交周报", Soon) { Into = work })]);
        // 还没选记到哪，点了名也先不传。
        await sync.RunAsync();
        Assert.Equal(0, cloud.Count("PUT"));
        await sync.ChooseAsync(Chosen);
        Add("b", "取快递");
        await sync.RunAsync();
        Assert.Equal(["a.ics", "m.ics"], cloud.Files("work").Keys.Order());
        Assert.Equal("b.ics", Assert.Single(cloud.Files("home")).Key);
        // 手机上改了、这边改了，都对得上，还在那个日历里。
        cloud.Phone("work", "a.ics", Ics("a", "交月报", Soon.AddDays(1)));
        await sync.RunAsync();
        Assert.Equal(("交月报", Soon.AddDays(1), work, false), (agenda.Find("a")!.Title, agenda.Find("a")!.Start, agenda.Find("a")!.Into, agenda.Find("a")!.IsReadOnly));
        Change("a", e => e with { Title = "交年报" });
        await sync.RunAsync();
        Assert.Contains("SUMMARY:交年报", cloud.Files("work")["a.ics"].Text);
        Assert.Contains(agenda.Open(DateTime.Now), e => e.Title == "开周会" && e.IsReadOnly);
        // 换了平常记的日历，点过名的不搬。
        await sync.ChooseAsync(FakeCloud.Home + "third/");
        Assert.Equal(["a.ics", "m.ics"], cloud.Files("work").Keys.Order());
        Assert.Single(cloud.Files("third"));
        agenda.Set([new("a", null)]);
        await sync.RunAsync();
        Assert.Equal("m.ics", Assert.Single(cloud.Files("work")).Key);
        Assert.Contains("SUMMARY:开周会", cloud.Files("work")["m.ics"].Text);
        Assert.DoesNotContain(cloud.Log, l => l.Method is "PUT" or "DELETE" && l.Url.AbsolutePath.EndsWith("m.ics"));
        Assert.Null(sync.Trouble);
    }

    [Fact] public async Task 点名的日历里手机上删了这边也没了()
    {
        await Connect();
        agenda.Set([new("a", new Event("a", "交周报", Soon) { Into = FakeCloud.Home + "work/" })]);
        await sync.RunAsync();
        cloud.PhoneDelete("work", "a.ics");
        await sync.RunAsync();
        Assert.Null(agenda.Find("a"));
        Assert.Empty(agenda.Open(DateTime.Now));
    }

    [Fact] public async Task 断开时文件被占着也不会崩()
    {
        await Connect();
        File.Delete(EventsFile);
        Directory.CreateDirectory(EventsFile);
        sync.Disconnect();
        Assert.Null(settings.Account);
        Assert.Empty(sync.Calendars);
    }

    [Fact] public void 老的记事文件照样能读()
    {
        File.WriteAllText(EventsFile, """[{"Id":"a","Title":"取快递","Start":"2026-12-29T17:00:00","Kind":"Todo","IsDone":false}]""");
        var e = new Agenda(EventsFile).Find("a")!;
        Assert.Equal((false, false, false), (e.IsDirty, e.IsReadOnly, e.IsDeleted));
    }

    [Fact] public void 删掉了还没同步的不在清单里()
    {
        var now = DateTime.Now;
        var agenda = new Agenda(EventsFile);
        agenda.Keep("a", new Event("a", "取快递", now) { Kind = Kind.Todo, Href = "/x/a.ics" });
        agenda.Keep("b", new Event("b", "交水费", now) { Kind = Kind.Todo, Href = "/x/b.ics", IsShelved = true });
        agenda.Set([new("a", null), new("b", null)]);
        Assert.Empty(agenda.Day(now, now));
        Assert.Empty(agenda.Shelved);
        Assert.Equal(2, agenda.All.Count());
    }

    [Fact] public async Task 日历换过去又换回来不会多出一份()
    {
        await Connect();
        agenda.Set([new("a", new Event("a", "取快递", Soon) { Kind = Kind.Todo })]);
        foreach (var box in new[] { "home", "work", "home", "work", "home" }) await sync.ChooseAsync(FakeCloud.Home + box + "/");
        Assert.Single(agenda.Open(DateTime.Now));
        Assert.Single(cloud.Files("home"));
        Assert.Empty(cloud.Files("work"));
    }

    [Fact] public async Task 换日历时旧的没拿成也不提醒两遍换回来还认得()
    {
        await Connect();
        Add("a", "取快递");
        await sync.RunAsync();
        // 手机上正好也动了，版本对不上，就留着不删。
        cloud.Phone("home", cloud.Files("home").Keys.Single(), cloud.Files("home").Values.Single().Text);
        await sync.ChooseAsync(FakeCloud.Home + "work/");
        Assert.Single(cloud.Files("home"));
        Assert.Single(agenda.Open(DateTime.Now));
        await sync.ChooseAsync(FakeCloud.Home + "home/");
        Assert.Single(cloud.Files("home"));
        Assert.Empty(cloud.Files("work"));
        Assert.Single(agenda.Open(DateTime.Now));
    }
}
