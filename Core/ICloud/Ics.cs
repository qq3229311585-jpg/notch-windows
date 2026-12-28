using System.Globalization;
using System.Text.RegularExpressions;
using Ical.Net;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using Ical.Net.Serialization;
using Calendar = Ical.Net.Calendar;

namespace Notch.Core;

/// 一件事和 .ics 原文互相对应。读和展开重复靠 Ical.Net；改已有的原文时只换我们管的那几行。
internal static class Ics
{
    private const string Kind_ = "X-NOTCH-KIND", Done = "X-NOTCH-DONE", Shelved = "X-NOTCH-SHELVED",
        Approx = "X-NOTCH-APPROX", Phone = "X-NOTCH-PHONE", DoneUntil = "X-NOTCH-DONE-UNTIL", Stamp = "yyyyMMdd'T'HHmmss";

    /// Simple 是 null：这件的重复方式我们表达不了，只能照着一次一次地看。Times 是这段时间里的每一次。
    public sealed record Item(string Uid, bool IsOurs, bool IsFromPhone, Event? Simple, TimeSpan Length, IReadOnlyList<Event> Times);

    public static Item? Read(string text, DateTime from, DateTime to)
    {
        var calendar = Calendar.Load(text)!;
        var all = calendar.Events.ToList();
        if (all.FirstOrDefault(e => e.RecurrenceIdentifier is null) is not { DtStart: { } begins, Uid: { } uid } main) return null;
        // 手机上节日、生日那些全天的事不管，只认我们自己记的。
        if (!begins.HasTime && !main.Properties.ContainsKey(Kind_)) return null;
        var first = From(main, uid);
        var repeat = all.Count == 1 && !main.ExceptionDates.GetAllDates().Any() && !main.RecurrenceDates.GetAllPeriods().Any()
            ? Sort(main.RecurrenceRule, first) : null;
        var times = calendar.GetOccurrences<CalendarEvent>(new CalDateTime(from.ToUniversalTime()))
            .TakeWhileBefore(new CalDateTime(to.ToUniversalTime()))
            .Select(o => (Event: (CalendarEvent)o.Source, At: Local(o.Period.StartTime)))
            .Where(o => o.Event.DtStart!.HasTime && o.Event.Status != "CANCELLED")
            .Select(o => From(o.Event, uid) with { Start = o.At }).ToList();
        return new(uid, main.Properties.ContainsKey(Kind_), first.IsFromPhone, main.Status != "CANCELLED" ? repeat : null, Length(main) ?? first.Lasts, times);
    }

    private static TimeSpan? Length(CalendarEvent e) =>
        e.DtEnd is { } end ? end.HasTime ? end.AsUtc - e.DtStart!.AsUtc : end.Value - e.DtStart!.Value : e.Duration?.ToTimeSpanUnspecified();

    private static Event From(CalendarEvent e, string uid)
    {
        string? X(string name) => e.Properties.Get<string>(name);
        static string? Text(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
        var start = Local(e.DtStart!);
        var kind = X(Kind_) == "TODO" ? Kind.Todo : Kind.Event;
        var isAllDay = !e.DtStart!.HasTime;
        // 从开始往前数的才认；写死钟点的、从结束数的，留在原文里不动。一整天的从早上九点数。
        var before = e.Alarms.Where(a => a.Trigger is { Duration: not null, Related: not "END" })
            .Select(a => (int)-a.Trigger!.Duration!.Value.ToTimeSpanUnspecified().TotalMinutes + (isAllDay ? (int)Event.Morning.TotalMinutes : 0)).ToList();
        // 日程到点总会提醒；有地点的本来就提前这么久。这两个不算用户另外说的。
        if (kind == Kind.Event) before.RemoveAll(m => m == 0);
        if (kind == Kind.Event && before is [Agenda.Travel] && Text(e.Location) is not null) before = [];
        var minutes = (int)(Length(e)?.TotalMinutes ?? 0);
        return new Event(uid, Text(e.Summary) ?? "日程", start)
        {
            Kind = kind, Location = Text(e.Location), Note = Text(e.Description), Alerts = Event.Lead(before),
            IsAllDay = isAllDay, Minutes = minutes > 0 && minutes != Event.Usual(kind, isAllDay) ? minutes : 0,
            IsFromPhone = X(Kind_) is null || X(Phone) == "1", IsDone = X(Done) == "1", IsShelved = X(Shelved) == "1", Approx = X(Approx) == "1",
            DoneUntil = DateTime.TryParseExact(X(DoneUntil), Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null,
        };
    }

    /// 这台电脑上的钟点。没带时区的照原样。
    private static DateTime Local(CalDateTime time) => DateTime.SpecifyKind(
        time.TzId is null ? time.Value : TimeZoneInfo.ConvertTimeFromUtc(time.AsUtc, TimeZoneInfo.Local), DateTimeKind.Unspecified);

    /// 填上怎么重复。我们表达不了的是 null。
    private static Event? Sort(RecurrenceRule? rule, Event first)
    {
        if (rule is null) return first;
        var start = first.Start;
        var isYearly = rule.Frequency == FrequencyType.Yearly;
        if (rule.Count is not null || (rule.ByMonth.Count > 0 && !(isYearly && rule.ByMonth.SequenceEqual([start.Month])))
            || rule.BySetPosition.Count > 0 || rule.ByYearDay.Count > 0 || rule.ByWeekNo.Count > 0
            || rule.ByHour.Count > 0 || rule.ByMinute.Count > 0 || rule.ByDay.Any(d => d.Offset is not (null or 0))) return null;
        var every = Math.Max(rule.Interval, 1);
        var days = rule.ByDay.Select(d => d.DayOfWeek).Order().ToList();
        var isWorkdays = days.SequenceEqual(new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday });
        var dates = rule.ByMonthDay;
        var isSameDate = days.Count == 0 && (dates.Count == 0 || dates.SequenceEqual(new[] { start.Day }));
        // 隔周又分几天的，一周从哪天算起不一样，结果就不一样。
        var isPlainWeek = days.Contains(start.DayOfWeek) && (every == 1 || rule.FirstDayOfWeek == DayOfWeek.Monday);
        var made = rule.Frequency switch
        {
            FrequencyType.Daily or FrequencyType.Weekly when isWorkdays && dates.Count == 0 && every == 1 => first with { Repeat = Repeat.Weekdays },
            FrequencyType.Daily when days.Count == 0 && dates.Count == 0 => first with { Repeat = Repeat.Daily },
            FrequencyType.Weekly when dates.Count == 0 && (days.Count == 0 || days.SequenceEqual(new[] { start.DayOfWeek })) => first with { Repeat = Repeat.Weekly },
            FrequencyType.Weekly when dates.Count == 0 && isPlainWeek => first with { Repeat = Repeat.Weekly, Days = days.Aggregate(Days.None, (all, d) => all | Event.Of(d)) },
            FrequencyType.Monthly when isSameDate => first with { Repeat = Repeat.Monthly },
            FrequencyType.Yearly when isSameDate => first with { Repeat = Repeat.Monthly },
            _ => null,
        };
        if (made is null) return null;
        DateTime? until = null;
        if (rule.Until is { } last)
        {
            var at = Local(last);
            until = !last.HasTime || at.TimeOfDay >= start.TimeOfDay ? at.Date : at.Date.AddDays(-1);
        }
        every *= isYearly ? 12 : 1;
        return made with { Every = every > 1 ? every : 0, Until = until };
    }

    private static string Zone =>
        TimeZoneInfo.TryConvertWindowsIdToIanaId(TimeZoneInfo.Local.Id, out var iana) ? iana : TimeZoneInfo.Local.Id;

    /// old 是那边现在的原文，没有就整份新写。没改的地方一个字都不动。
    public static string Write(Event e, string? old)
    {
        var was = old is null ? null : Read(old, e.Start.AddDays(-1), e.Start.AddDays(1));
        var before = was?.Simple;
        // 长短没说、没改的，照原来那么长。
        var isResized = before is not null && (before.IsAllDay != e.IsAllDay || (e.Minutes != 0 && e.Minutes != before.Minutes));
        var fresh = Fresh(e, before is null || isResized ? e.Lasts : was!.Length);
        if (old is null) return fresh;

        var isMoved = before is null || isResized || before.Start != e.Start
            || (before.Repeat, before.Every, before.Days, before.Until) != (e.Repeat, e.Every, e.Days, e.Until);
        // 闹钟是从开始往前数的，改时间它自己会跟着走。提醒几次没变，就一个字都不动，手机上设的才不会丢。
        var isAlarmed = before is null || Bells(before) != Bells(e);
        var isQuiet = e.IsDone || e.IsShelved;
        var names = new HashSet<string> { "DTSTAMP", Kind_, Done, Shelved, Approx, Phone, DoneUntil };
        if (isMoved) names.UnionWith(["DTSTART", "DTEND", "DURATION", "RRULE"]);
        if (before?.Title != e.Title) names.Add("SUMMARY");
        if (before?.Note != e.Note) names.Add("DESCRIPTION");
        // 换了地方，苹果记的旧地图位置也不能留。
        if (before?.Location != e.Location) names.UnionWith(["LOCATION", "X-APPLE-STRUCTURED-LOCATION"]);

        // 属性要写在闹钟前面：我们的属性插在开头，闹钟插在末尾。
        var ours = Lines(fresh);
        var added = Master(ours).Where(i => i.Depth == 0 ? names.Contains(Name(ours[i.Index])) : isAlarmed).ToList();
        var lines = Lines(old);
        var master = Master(lines).ToList();
        int first = master[0].Index, end = master[^1].Index + 1;
        // 写死钟点的、从结束数的闹钟我们不认识，换别的闹钟时也留着；做完了就都不要。
        var strange = Blocks(lines, master).Where(b => b.Any(i => lines[i].StartsWith("TRIGGER", StringComparison.OrdinalIgnoreCase)
            && (lines[i].Contains("DATE-TIME", StringComparison.OrdinalIgnoreCase) || lines[i].Contains("RELATED=END", StringComparison.OrdinalIgnoreCase)))).SelectMany(b => b).ToHashSet();
        var kept = master.Where(i => i.Depth == 0 ? !names.Contains(Name(lines[i.Index])) : !isAlarmed || (!isQuiet && strange.Contains(i.Index))).Select(i => lines[i.Index]);
        lines =
        [
            .. lines.Take(first),
            .. added.Where(i => i.Depth == 0).Select(i => ours[i.Index]),
            .. kept,
            .. added.Where(i => i.Depth > 0).Select(i => ours[i.Index]),
            .. lines.Skip(end),
        ];
        if (isMoved && !lines.Contains($"TZID:{Zone}"))
        {
            var zone = ours.SkipWhile(l => l != "BEGIN:VTIMEZONE").ToList();
            lines.InsertRange(lines.IndexOf("BEGIN:VEVENT"), zone.Take(zone.IndexOf("END:VTIMEZONE") + 1));
        }
        return string.Join("\r\n", lines) + "\r\n";
    }

    /// 一共响哪几次。
    private static string Bells(Event e) => e.IsDone || e.IsShelved ? "" : $"{e.IsAllDay} {string.Join(',', e.Rings)}";

    /// 每个闹钟占哪几行。
    private static IEnumerable<List<int>> Blocks(List<string> lines, List<(int Index, int Depth)> master)
    {
        var block = new List<int>();
        foreach (var (index, depth) in master)
        {
            if (depth == 0) continue;
            block.Add(index);
            if (depth > 1 || !lines[index].StartsWith("END:", StringComparison.Ordinal)) continue;
            yield return block;
            block = [];
        }
    }

    /// 折开写的几行算一行，原样留着。
    private static List<string> Lines(string text) => [.. Regex.Split(text.TrimEnd('\r', '\n'), "\r?\n(?![ \t])")];

    private static string Name(string line) => line[..Math.Max(line.IndexOfAny([';', ':']), 0)].ToUpperInvariant();

    /// 主要那个 VEVENT 里面的每一行。Depth 1 是闹钟那一小段。
    private static IEnumerable<(int Index, int Depth)> Master(List<string> lines)
    {
        for (var start = lines.IndexOf("BEGIN:VEVENT"); start >= 0; start = lines.IndexOf("BEGIN:VEVENT", start + 1))
        {
            var end = lines.IndexOf("END:VEVENT", start);
            if (lines.Skip(start).Take(end - start).Any(l => Name(l) == "RECURRENCE-ID")) continue;
            var depth = 0;
            for (var i = start + 1; i < end; i++)
            {
                if (lines[i].StartsWith("BEGIN:", StringComparison.Ordinal)) depth++;
                yield return (i, depth);
                if (lines[i].StartsWith("END:", StringComparison.Ordinal)) depth--;
            }
            yield break;
        }
    }

    private static string Fresh(Event e, TimeSpan length)
    {
        CalDateTime At(DateTime time) => e.IsAllDay ? new(DateOnly.FromDateTime(time)) : new(DateTime.SpecifyKind(time, DateTimeKind.Unspecified), Zone);
        var item = new CalendarEvent
        {
            Uid = e.Id, Summary = e.Title, Location = e.Location, Description = e.Note,
            DtStart = At(e.Start), DtEnd = At(e.Start + length),
        };
        if (e.Repeat != Repeat.None)
            item.RecurrenceRule = new RecurrenceRule(Rule(e));
        item.Properties.Set(Kind_, e.Kind == Kind.Todo ? "TODO" : "EVENT");
        if (e.IsFromPhone) item.Properties.Set(Phone, "1");
        if (e.IsDone) item.Properties.Set(Done, "1");
        if (e.IsShelved) item.Properties.Set(Shelved, "1");
        if (e.Approx) item.Properties.Set(Approx, "1");
        if (e.DoneUntil is { } until) item.Properties.Set(DoneUntil, until.ToString(Stamp, CultureInfo.InvariantCulture));
        if (!e.IsDone && !e.IsShelved)
        {
            var morning = e.IsAllDay ? (int)Event.Morning.TotalMinutes : 0;
            foreach (var m in e.Rings)
                item.Alarms.Add(new Alarm { Action = "DISPLAY", Description = e.Title, Trigger = new Trigger(Duration.FromMinutes(morning - m)) });
        }
        var calendar = new Calendar();
        calendar.AddTimeZone(Zone);
        calendar.Events.Add(item);
        return new CalendarSerializer().SerializeToString(calendar)!;
    }

    private static string Rule(Event e)
    {
        string[] names = ["SU", "MO", "TU", "WE", "TH", "FR", "SA"];
        var isYearly = e.Repeat == Repeat.Monthly && e.Every > 0 && e.Every % 12 == 0;
        var text = e.Repeat switch
        {
            Repeat.Daily => "FREQ=DAILY",
            Repeat.Weekdays => "FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR",
            Repeat.Weekly => "FREQ=WEEKLY",
            _ => isYearly ? "FREQ=YEARLY" : "FREQ=MONTHLY",
        };
        var every = isYearly ? e.Every / 12 : e.Every;
        if (every > 1) text += $";INTERVAL={every}";
        if (e.Repeat == Repeat.Weekly && e.Days != Days.None)
            text += $";BYDAY={string.Join(',', Enumerable.Range(1, 7).Select(i => i % 7).Where(i => e.Days.HasFlag((Days)(1 << i))).Select(i => names[i]))}";
        // 那天最后一刻，换成标准时间写。
        if (e.Until is { } last)
            text += e.IsAllDay ? $";UNTIL={last:yyyyMMdd}" : $";UNTIL={DateTime.SpecifyKind(last.Date.AddDays(1).AddSeconds(-1), DateTimeKind.Local).ToUniversalTime():yyyyMMdd'T'HHmmss'Z'}";
        return text;
    }
}
