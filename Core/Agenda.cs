using System.Text.Json.Serialization;

namespace Notch.Core;

public enum Repeat { None, Daily, Weekdays, Weekly, Monthly }

/// 过了那个点还要不要做：日程过了就过去了，提醒没做完就一直在。
public enum Kind { Todo, Event }

/// 每周的哪几天。
[Flags] public enum Days { None = 0, Sunday = 1, Monday = 2, Tuesday = 4, Wednesday = 8, Thursday = 16, Friday = 32, Saturday = 64 }

/// 一件事。时间都是这台电脑上的钟点。
public sealed record Event(string Id, string Title, DateTime Start)
{
    /// 一整天的事早上几点提醒，跟手机上一样。
    public static readonly TimeSpan Morning = TimeSpan.FromHours(9);
    private const int Day_ = 24 * 60, HalfDay = 12 * 60;

    public Kind Kind { get; init; }
    /// 只说了大概时段。
    public bool Approx { get; init; }
    public string? Location { get; init; }
    public string? Note { get; init; }
    public Repeat Repeat { get; init; }
    /// 最早的那次提前几分钟。以前只能记一次，旧文件里只有这个，写在 Alerts 前面，读的时候才不会盖掉它。
    public int RemindBefore { get => Said.FirstOrDefault(); init => Alerts = Lead([value]); }
    /// 说好提前几分钟提醒，从早到晚，像「1440,60,10」。没说就是 null。用一串字记，两件事才好直接比。
    public string? Alerts { get; init; }
    /// 占一整天，没有钟点。
    public bool IsAllDay { get; init; }
    /// 一共多少分钟，0 是没说。
    public int Minutes { get; init; }
    /// 隔几天、几周、几个月一次，0 和 1 都是每次。每年是每 12 个月，这样退回旧版也读得懂。
    public int Every { get; init; }
    /// 每周重复时是哪几天，没写就跟开始那天一样。
    public Days Days { get; init; }
    /// 重复到这一天为止，当天也算。
    public DateTime? Until { get; init; }
    public bool IsDone { get; init; }
    /// 往上滑过：现在不想管，先放着。不再弹，也不会过几天就没了，等用户自己说做完或者改时间。
    public bool IsShelved { get; init; }
    /// 重复的事，做完到哪一次了。
    public DateTime? DoneUntil { get; init; }

    /// 本机改了还没传到 iCloud。
    public bool IsDirty { get; init; }
    /// 删掉了，但 iCloud 上那份还没删。留着当记号，哪里都不显示。
    public bool IsDeleted { get; init; }
    /// 手机日历里的，只能看和提醒。Calendar 是哪个日历。
    public bool IsReadOnly { get; init; }
    public string? Calendar { get; init; }
    /// 放进哪个日历，记的是名字：那个日历可能还没建，电脑也可能还没连 iCloud。没说就是 null，算「生活」。
    public string? Box { get; init; }
    /// 传上去以后又说要换个日历。换完就清掉。
    public string? MoveTo { get; init; }
    /// 显示时用哪个日历的颜色。
    [JsonIgnore]
    public string? Place => Calendar ?? Box;
    /// 是在手机上建的。换记事的日历时不抄过去。
    public bool IsFromPhone { get; init; }
    /// 在 iCloud 上的地址和版本。
    public string? Href { get; init; }
    public string? Etag { get; init; }

    /// 把几个提前量理成 Alerts 那样。只有到点那一次就等于没说。
    public static string? Lead(IEnumerable<int> minutes)
    {
        var said = minutes.Where(m => m is >= 0 and <= 60 * Day_).Distinct().OrderDescending().Take(6).ToList();
        return said is [] or [0] ? null : string.Join(',', said);
    }

    private IReadOnlyList<int> Said => Alerts is null ? [] : [.. Alerts.Split(',').Select(int.Parse)];

    /// 这件事一共提醒哪几次，提前几分钟，从早到晚。弹窗和传到手机上的闹钟都照这个。
    [JsonIgnore]
    public IReadOnlyList<int> Rings
    {
        get
        {
            var said = Said;
            if (Kind == Kind.Todo) return said.Count > 0 ? said : [0];
            // 有地点就是要动身，没另外说也提前叫一声。
            if (said.Count == 0 && Location is not null && !IsAllDay) said = [Agenda.Travel];
            return said.Contains(0) ? said : [.. said, 0];
        }
    }

    /// 那一次提前几分钟的提醒，具体是什么时候。
    public DateTime RingAt(DateTime at, int before) => (IsAllDay ? at.Date + Morning : at).AddMinutes(-before);

    /// 占多久。没说的话，日程一小时，提醒一刻钟。
    [JsonIgnore]
    public TimeSpan Lasts => TimeSpan.FromMinutes(Minutes > 0 ? Minutes : Usual(Kind, IsAllDay));
    internal static int Usual(Kind kind, bool isAllDay) => isAllDay ? Day_ : kind == Kind.Event ? 60 : 15;

    /// 开始这么久以后，日程就当过去了。
    private TimeSpan Fades => Lasts > Agenda.Over ? Lasts : Agenda.Over;

    /// 每一次，从头数。
    private IEnumerable<DateTime> Times()
    {
        var every = Math.Max(Every, 1);
        var monday = Start.Date.AddDays(-(((int)Start.DayOfWeek + 6) % 7));
        for (var i = 0; ; i++)
        {
            var at = Repeat switch
            {
                Repeat.Daily => Start.AddDays(every * i),
                Repeat.Weekly when Days == Days.None => Start.AddDays(7 * every * i),
                Repeat.Monthly => Start.AddMonths(every * i),
                _ => Start.AddDays(i),
            };
            // 数不完也得停。
            if (at.Date > Until || at.Year > 2200) yield break;
            if (Repeat == Repeat.Weekdays && at.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) continue;
            if (Repeat == Repeat.Weekly && Days != Days.None && (!Days.HasFlag(Of(at.DayOfWeek)) || (at.Date - monday).Days / 7 % every != 0)) continue;
            yield return at;
            if (Repeat == Repeat.None) yield break;
        }
    }

    internal static Days Of(DayOfWeek day) => (Days)(1 << (int)day);

    /// 说了「一共几次」，算出最后一次是哪天。
    public DateTime? Last(int times) => Times().Take(times).Select(t => (DateTime?)t.Date).LastOrDefault();

    /// 现在该管哪一次：到点还没做的那次，没有就是下一次。
    public DateTime Current(DateTime now) => Turn(now) ?? DoneUntil ?? Start;

    /// 重复到头、全做完了，就是 null。
    internal DateTime? Turn(DateTime now)
    {
        if (Repeat == Repeat.None) return Start;
        // 提前一小会儿的，到了提醒的时候就算轮到这一次；提前一天那种不算，不然今天的还没做就跳到明天了。
        var lead = IsAllDay ? 0 : Said.FirstOrDefault(m => m <= HalfDay);
        DateTime? reached = null;
        foreach (var at in Times())
        {
            if (at <= DoneUntil) continue;
            // 过去了的那次日程就不管了，看下一次。
            if (Kind == Kind.Event && now - at >= Fades) continue;
            if (at.AddMinutes(-lead) > now) return reached ?? at;
            reached = at;
        }
        return reached;
    }

    /// 这一次后面的那次。
    internal DateTime? After(DateTime at) => Repeat == Repeat.None ? null : Times().SkipWhile(t => t <= at).Select(t => (DateTime?)t).FirstOrDefault();

    /// 过去太久，不用再管了。
    internal bool IsGone(DateTime now, TimeSpan late) => Turn(now) is not { } at || (!IsShelved && now - at >= (Kind == Kind.Event ? Fades : late));

    public Event Finish(DateTime now) => 
        Repeat == Repeat.None ? this with { IsDone = true } : this with { DoneUntil = Current(now), IsShelved = false };

    /// 先放着。日程过了就过去了，重复的事明天还会再来，这两种没什么好放的，只是这一次不再弹。
    public Event Shelve(DateTime now) =>
        Kind == Kind.Event ? this : Repeat == Repeat.None ? this with { IsShelved = true } : this with { DoneUntil = Current(now) };

    /// 写给人看的时间，能一眼看出记得对不对。
    public string When(DateTime now) => Ahead is { } ahead ? $"{Moment(now)}，{ahead}提醒" : Moment(now);

    /// 提醒几次，写给人看。
    [JsonIgnore]
    public string Told => Ahead is { } ahead ? $"{ahead}提醒" : "到点提醒";

    /// 只有时间，不说提醒。
    public string Moment(DateTime now)
    {
        var text = $"{(Repeat == Repeat.None ? Span(d => Day(d, now)) : Often)} {Clock}";
        if (Approx) text += " 左右";
        if (Repeat != Repeat.None && Until is { } last) text += $"，到 {last.Month} 月 {last.Day} 日为止";
        return text;
    }

    /// 记好了那一页用的短写法，一行放得下。
    public string Brief(DateTime now)
    {
        var day = Repeat == Repeat.None ? Span(d => DayName(d, now) ?? $"{d.Month}月{d.Day}日") : Often.Replace(" ", "").Replace("、", "");
        // 又有哪天为止、又有提前量的，一行写不下，几点结束就不写了。
        var clock = Until is not null && Ahead is not null && !IsAllDay ? $"{Start:HH:mm}" : Clock;
        var text = Approx ? $"{day}约 {clock}" : $"{day} {clock}";
        if (Repeat != Repeat.None && Until is { } last) text += $"，到{last.Month}月{last.Day}日";
        // 三次以上，或者还写着到哪天为止的，一行写不下，只说几次。
        return Ahead is not { } ahead ? text : Said.Count > 2 || (Repeat != Repeat.None && Until is not null) ? $"{text}，提醒 {Rings.Count} 次" : $"{text}，{ahead}";
    }

    /// 钟点那一截：「15:00」「15:00–16:30」「全天」。
    [JsonIgnore]
    public string Clock
    {
        get
        {
            if (IsAllDay) return "全天";
            if (Minutes <= 0) return $"{Start:HH:mm}";
            var end = Start.AddMinutes(Minutes);
            var days = (end.Date - Start.Date).Days;
            return $"{Start:HH:mm}–{(days == 0 ? "" : days == 1 ? "次日 " : $"{end.Month}月{end.Day}日 ")}{end:HH:mm}";
        }
    }

    /// 一整天的事可能连着几天。
    private string Span(Func<DateTime, string> name) =>
        IsAllDay && Minutes > Day_ ? $"{name(Start)}到{name(Start.AddDays(Minutes / Day_ - 1))}" : name(Start);

    private string? Ahead
    {
        get
        {
            var early = Said.Where(m => m > 0).Select(Amount).ToList();
            if (early.Count == 0) return null;
            // 日程到点总会提醒，不用说；提醒说了才写。
            if (Kind == Kind.Todo && Said.Contains(0)) early.Add("到点");
            return $"提前 {string.Join("、", early)}";
        }
    }

    /// 「1 天」「2 小时」「90 分钟」。
    public static string Amount(int minutes) =>
        minutes >= Day_ && minutes % Day_ == 0 ? $"{minutes / Day_} 天" : minutes >= 60 && minutes % 60 == 0 ? $"{minutes / 60} 小时" : $"{minutes} 分钟";

    [JsonIgnore]
    internal string Often
    {
        get
        {
            var every = Math.Max(Every, 1);
            switch (Repeat)
            {
                case Repeat.Daily: return every == 1 ? "每天" : $"每 {every} 天";
                case Repeat.Weekdays: return "工作日";
                case Repeat.Weekly:
                    var days = Days == Days.None ? $"{Week(Start)}"
                        : string.Join("、", Enumerable.Range(1, 7).Select(i => (DayOfWeek)(i % 7)).Where(d => Days.HasFlag(Of(d))).Select(d => "日一二三四五六"[(int)d]));
                    return every == 1 ? $"每周{days}" : $"每 {every} 周的周{days}";
                default:
                    return every == 1 ? $"每月 {Start.Day} 日" : every % 12 != 0 ? $"每 {every} 个月 {Start.Day} 日"
                        : $"每{(every == 12 ? "" : $" {every / 12} ")}年 {Start.Month} 月 {Start.Day} 日";
            }
        }
    }

    /// 今天、明天、后天、周几、下周几。过去的和再远的没有叫法，是 null。
    public static string? DayName(DateTime day, DateTime now)
    {
        var days = (day.Date - now.Date).Days;
        if (days < 0) return null;
        if (days < 3) return days == 0 ? "今天" : days == 1 ? "明天" : "后天";
        var monday = now.Date.AddDays(-(((int)now.DayOfWeek + 6) % 7));
        return ((day.Date - monday).Days / 7) switch { 0 => $"周{Week(day)}", 1 => $"下周{Week(day)}", _ => null };
    }

    /// 这一天轮到的钟点。那天没有，或者那一次已经做完了，是 null。
    public DateTime? On(DateTime day)
    {
        var date = day.Date;
        // 一整天的事连着几天，每天都算。
        if (Repeat == Repeat.None) return IsAllDay ? date >= Start.Date && date < Start.Date + Lasts ? date : null : Start.Date == date ? Start : null;
        var at = Times().SkipWhile(t => t.Date < date).FirstOrDefault();
        return at.Date == date && at != default && !(at <= DoneUntil) ? at : null;
    }

    internal static char Week(DateTime day) => "日一二三四五六"[(int)day.DayOfWeek];

    private static string Day(DateTime day, DateTime now) => (day.Date - now.Date).Days switch
    {
        0 => "今天",
        1 => "明天",
        2 => "后天",
        _ => $"{day.Month} 月 {day.Day} 日 周{Week(day)}",
    };
}

/// 记下的所有事。存在这台电脑上，接了 iCloud 的话由 CalendarSync 两边对。
public sealed class Agenda
{
    /// 提醒错过了，几天之内还补弹。
    private static readonly TimeSpan Late = TimeSpan.FromDays(3);
    /// 日程开始这么久以后，就当过去了。
    internal static readonly TimeSpan Over = TimeSpan.FromHours(1);
    /// 有地点就是要动身，提前几分钟叫一声。
    internal const int Travel = 10;
    private readonly string path;
    private readonly Dictionary<string, Event> events;

    public Agenda(string path)
    {
        this.path = path;
        events = (Store.Load<List<Event>>(path) ?? []).ToDictionary(e => e.Id);
    }

    public Event? Find(string id) => events.GetValueOrDefault(id) is { IsDeleted: false } e ? e : null;

    /// 加、改、删都走这里，null 是删掉。返回原来的样子，再传进来就是撤销。
    /// 在 iCloud 上的地址和版本以存着的为准，传进来的可能是旧的。
    public IReadOnlyDictionary<string, Event?> Set(IEnumerable<KeyValuePair<string, Event?>> changes)
    {
        var before = new Dictionary<string, Event?>();
        var raw = new Dictionary<string, Event?>();
        foreach (var (id, value) in changes)
        {
            var old = events.GetValueOrDefault(id);
            raw.TryAdd(id, old);
            before.TryAdd(id, Find(id));
            if (old is { IsReadOnly: true }) continue;
            if (value is not null) Keep(id, value with { IsDirty = true, IsDeleted = false, Href = old?.Href, Etag = old?.Etag });
            else Keep(id, old?.Href is null ? null : old with { IsDeleted = true, IsDirty = true });
        }
        try { Commit(); }
        catch
        {
            foreach (var (id, value) in raw) Keep(id, value);
            throw;
        }
        return before;
    }

    /// 下面四个给同步用：连删掉的记号一起看，原样放进去，不当成本机改的。
    internal IEnumerable<Event> All => events.Values;
    internal Event? Raw(string id) => events.GetValueOrDefault(id);

    internal void Keep(string id, Event? value)
    {
        if (value is null) events.Remove(id); else events[id] = value;
    }

    internal void Commit() => Store.Save(path, events.Values.OrderBy(e => e.Start).ToList());

    /// 还没做、还没过去的，按时间排。
    public IReadOnlyList<Event> Open(DateTime now) => [.. events.Values
        .Where(e => !e.IsDeleted && !e.IsDone && !e.IsGone(now, Late))
        .OrderBy(e => e.Current(now)).ThenBy(e => e.Id)];

    /// 清单里某一天排着的。跟 Open 不一样：今天过去了的日程还留着，重复的事哪天有就哪天列。
    /// 今天还带上前几天没做的提醒。
    public IReadOnlyList<(Event Event, DateTime At)> Day(DateTime day, DateTime now)
    {
        var list = new List<(Event Event, DateTime At)>();
        foreach (var e in events.Values.Where(e => !e.IsDeleted && !e.IsDone && !e.IsShelved))
        {
            if (e.On(day) is { } at) list.Add((e, at));
            else if (day.Date == now.Date && e.Kind == Kind.Todo && e.Turn(now) is { } late && late.Date < now.Date && now - late < Late)
                list.Add((e, late));
        }
        return [.. list.OrderBy(x => x.At).ThenBy(x => x.Event.Id)];
    }

    public IReadOnlyList<Event> Shelved => [.. events.Values.Where(e => !e.IsDeleted && e.IsShelved && !e.IsDone).OrderBy(e => e.Start).ThenBy(e => e.Id)];

    /// 提前很久的那种（一天、两天），重复的事要连下一次的也看着。
    private const int Long = 12 * 60;

    public IEnumerable<Reminder> Reminders(DateTime now)
    {
        foreach (var e in Open(now).Where(e => !e.IsShelved))
        {
            var start = e.Current(now);
            foreach (var r in Ring(e, start, e.Rings, "", now)) yield return r;
            // 这一次的还没做，也不能耽误下一次提前一天的提醒。
            if (e.Rings[0] > Long && e.After(start) is { } next)
                foreach (var r in Ring(e, next, [.. e.Rings.Where(m => m > Long && (start <= now || e.RingAt(next, m) < start))], "+", now)) yield return r;
        }
    }

    /// 一次里的几个提醒。关机错过了好几个，只补最近的那个，不一个接一个弹。
    private static IEnumerable<Reminder> Ring(Event e, DateTime start, IReadOnlyList<int> rings, string mark, DateTime now)
    {
        var last = e.Rings[^1];
        var passed = rings.Where(m => e.RingAt(start, m) <= now).Select(m => (int?)m).LastOrDefault();
        var note = string.Join("\n", new[] { e.Location, e.Note }.Where(s => !string.IsNullOrWhiteSpace(s)));
        foreach (var before in rings.Where(m => m == passed || e.RingAt(start, m) > now))
        {
            var due = e.RingAt(start, before);
            // 提前一天的，隔了大半天才开机就算了，不然每开一次机弹一次。
            if (before != last && before > 60 && now - due > TimeSpan.FromMinutes(Math.Min(before / 2, Long))) continue;
            yield return new(before == last ? e.Id + mark : $"{e.Id}@{before}{mark}", e.Title, due, note.Length > 0 ? note : null)
            {
                Start = start, Kind = e.Kind, Calendar = e.Place, Of = e.Id, IsAllDay = e.IsAllDay, HasMore = before != last,
            };
        }
    }
}
