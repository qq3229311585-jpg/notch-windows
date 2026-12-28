namespace Notch.Core;

public enum Repeat { None, Daily, Weekdays, Weekly, Monthly }

/// 过了那个点还要不要做：日程过了就过去了，提醒没做完就一直在。
public enum Kind { Todo, Event }

/// 一件事。时间都是这台电脑上的钟点。
public sealed record Event(string Id, string Title, DateTime Start)
{
    public Kind Kind { get; init; }
    /// 只说了大概时段。
    public bool Approx { get; init; }
    public string? Location { get; init; }
    public string? Note { get; init; }
    public Repeat Repeat { get; init; }
    /// 提前几分钟弹。
    public int RemindBefore { get; init; }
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
    /// 是在手机上建的。换记事的日历时不抄过去。
    public bool IsFromPhone { get; init; }
    /// 在 iCloud 上的地址和版本。
    public string? Href { get; init; }
    public string? Etag { get; init; }

    /// 现在该管哪一次：到点还没做的那次，没有就是下一次。
    public DateTime Current(DateTime now)
    {
        if (Repeat == Repeat.None) return Start;
        DateTime? reached = null;
        for (var i = 0; ; i++)
        {
            var at = Repeat switch
            {
                Repeat.Weekly => Start.AddDays(7 * i),
                Repeat.Monthly => Start.AddMonths(i),
                _ => Start.AddDays(i),
            };
            if (Repeat == Repeat.Weekdays && at.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) continue;
            if (at <= DoneUntil) continue;
            // 过去了的那次日程就不管了，看下一次。
            if (Kind == Kind.Event && now - at >= Agenda.Over) continue;
            if (at.AddMinutes(-RemindBefore) > now) return reached ?? at;
            reached = at;
        }
    }

    public Event Finish(DateTime now) => 
        Repeat == Repeat.None ? this with { IsDone = true } : this with { DoneUntil = Current(now), IsShelved = false };

    /// 先放着。日程过了就过去了，重复的事明天还会再来，这两种没什么好放的，只是这一次不再弹。
    public Event Shelve(DateTime now) =>
        Kind == Kind.Event ? this : Repeat == Repeat.None ? this with { IsShelved = true } : this with { DoneUntil = Current(now) };

    /// 写给人看的时间，能一眼看出记得对不对。
    public string When(DateTime now)
    {
        var time = $"{Start:HH:mm}";
        var text = Repeat switch
        {
            Repeat.Daily => $"每天 {time}",
            Repeat.Weekdays => $"工作日 {time}",
            Repeat.Weekly => $"每周{Week(Start)} {time}",
            Repeat.Monthly => $"每月 {Start.Day} 日 {time}",
            _ => $"{Day(Start, now)} {time}",
        };
        if (Approx) text += " 左右";
        return RemindBefore > 0 ? $"{text}，提前 {RemindBefore} 分钟提醒" : text;
    }

    /// 记好了那一页用的短写法，一行放得下。
    public string Brief(DateTime now)
    {
        var day = Repeat switch
        {
            Repeat.Daily => "每天",
            Repeat.Weekdays => "工作日",
            Repeat.Weekly => $"每周{Week(Start)}",
            Repeat.Monthly => $"每月{Start.Day}日",
            _ => DayName(Start, now) ?? $"{Start.Month}月{Start.Day}日",
        };
        var text = Approx ? $"{day}约 {Start:HH:mm}" : $"{day} {Start:HH:mm}";
        return RemindBefore > 0 ? $"{text}，提前 {RemindBefore} 分钟" : text;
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
        if (Repeat == Repeat.None) return Start.Date == date ? Start : null;
        var isDue = date >= Start.Date && Repeat switch
        {
            Repeat.Weekdays => date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday),
            Repeat.Weekly => (date - Start.Date).Days % 7 == 0,
            Repeat.Monthly => Start.AddMonths((date.Year - Start.Year) * 12 + date.Month - Start.Month).Date == date,
            _ => true,
        };
        var at = date + Start.TimeOfDay;
        return isDue && !(at <= DoneUntil) ? at : null;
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
        .Where(e => !e.IsDeleted && !e.IsDone && (e.IsShelved || now - e.Current(now) < (e.Kind == Kind.Event ? Over : Late)))
        .OrderBy(e => e.Current(now)).ThenBy(e => e.Id)];

    /// 清单里某一天排着的。跟 Open 不一样：今天过去了的日程还留着，重复的事哪天有就哪天列。
    /// 今天还带上前几天没做的提醒。
    public IReadOnlyList<(Event Event, DateTime At)> Day(DateTime day, DateTime now)
    {
        var list = new List<(Event Event, DateTime At)>();
        foreach (var e in events.Values.Where(e => !e.IsDeleted && !e.IsDone && !e.IsShelved))
        {
            if (e.On(day) is { } at) list.Add((e, at));
            else if (day.Date == now.Date && e.Kind == Kind.Todo && e.Current(now) is var late && late.Date < now.Date && now - late < Late)
                list.Add((e, late));
        }
        return [.. list.OrderBy(x => x.At).ThenBy(x => x.Event.Id)];
    }

    public IReadOnlyList<Event> Shelved => [.. events.Values.Where(e => !e.IsDeleted && e.IsShelved && !e.IsDone).OrderBy(e => e.Start).ThenBy(e => e.Id)];

    public IEnumerable<Reminder> Reminders(DateTime now)
    {
        foreach (var e in Open(now).Where(e => !e.IsShelved))
        {
            var start = e.Current(now);
            var note = string.Join("\n", new[] { e.Location, e.Note }.Where(s => !string.IsNullOrWhiteSpace(s)));
            Reminder At(string id, int before) => new(id, e.Title, start.AddMinutes(-before), note.Length > 0 ? note : null)
            {
                Start = start, Kind = e.Kind, Calendar = e.Calendar,
            };
            if (e.Kind == Kind.Todo) { yield return At(e.Id, e.RemindBefore); continue; }
            // 日程到点弹；要动身的、说了提前的，前面再弹一次。
            yield return At(e.Id, 0);
            var early = e.RemindBefore > 0 ? e.RemindBefore : e.Location is null ? 0 : Travel;
            if (early > 0 && start > now) yield return At(e.Id + Early, early);
        }
    }

    /// 日程提前弹的那一次，编号后面带这个。
    public const string Early = "@early";
}
