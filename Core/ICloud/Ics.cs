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
    public sealed record Item(string Uid, bool IsOurs, Event? Simple, TimeSpan Length, IReadOnlyList<Event> Times);

    public static Item? Read(string text, DateTime from, DateTime to)
    {
        var calendar = Calendar.Load(text)!;
        var all = calendar.Events.ToList();
        // 全天的事没有钟点，半夜弹出来不对，不管它。
        if (all.FirstOrDefault(e => e.RecurrenceIdentifier is null) is not { DtStart.HasTime: true, Uid: { } uid } main) return null;
        var first = From(main, uid);
        var repeat = all.Count == 1 && !main.ExceptionDates.GetAllDates().Any() && !main.RecurrenceDates.GetAllPeriods().Any()
            ? Sort(main.RecurrenceRule, first.Start) : null;
        var times = calendar.GetOccurrences<CalendarEvent>(new CalDateTime(from.ToUniversalTime()))
            .TakeWhileBefore(new CalDateTime(to.ToUniversalTime()))
            .Select(o => (Event: (CalendarEvent)o.Source, At: Local(o.Period.StartTime)))
            .Where(o => o.Event.DtStart!.HasTime && o.Event.Status != "CANCELLED")
            .Select(o => From(o.Event, uid) with { Start = o.At }).ToList();
        var length = main.DtEnd is { } end ? end.AsUtc - main.DtStart!.AsUtc
            : main.Duration?.ToTimeSpanUnspecified() ?? Length(first.Kind);
        return new(uid, main.Properties.ContainsKey(Kind_),
            repeat is { } r && main.Status != "CANCELLED" ? first with { Repeat = r } : null, length, times);
    }

    private static Event From(CalendarEvent e, string uid)
    {
        string? X(string name) => e.Properties.Get<string>(name);
        static string? Text(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
        var start = Local(e.DtStart!);
        var kind = X(Kind_) == "TODO" ? Kind.Todo : Kind.Event;
        var before = e.Alarms.Select(a => a.Trigger?.Duration is { } d ? (int)-d.ToTimeSpanUnspecified().TotalMinutes : 0)
            .DefaultIfEmpty(0).Max();
        // 有地点的日程本来就提前这么久，不算用户另外说的。
        if (kind == Kind.Event && before == Agenda.Travel && Text(e.Location) is not null) before = 0;
        return new Event(uid, Text(e.Summary) ?? "日程", start)
        {
            Kind = kind, Location = Text(e.Location), Note = Text(e.Description), RemindBefore = Math.Max(before, 0),
            IsFromPhone = X(Kind_) is null || X(Phone) == "1", IsDone = X(Done) == "1", IsShelved = X(Shelved) == "1", Approx = X(Approx) == "1",
            DoneUntil = DateTime.TryParseExact(X(DoneUntil), Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null,
        };
    }

    /// 这台电脑上的钟点。没带时区的照原样。
    private static DateTime Local(CalDateTime time) => DateTime.SpecifyKind(
        time.TzId is null ? time.Value : TimeZoneInfo.ConvertTimeFromUtc(time.AsUtc, TimeZoneInfo.Local), DateTimeKind.Unspecified);

    private static Repeat? Sort(RecurrenceRule? rule, DateTime start)
    {
        if (rule is null) return Repeat.None;
        if (rule.Interval > 1 || rule.Count is not null || rule.Until is not null || rule.ByMonth.Count > 0
            || rule.BySetPosition.Count > 0 || rule.ByYearDay.Count > 0 || rule.ByWeekNo.Count > 0
            || rule.ByHour.Count > 0 || rule.ByMinute.Count > 0) return null;
        var days = rule.ByDay.Select(d => d.DayOfWeek).Order().ToList();
        var isWorkdays = days.SequenceEqual(new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday });
        var dates = rule.ByMonthDay;
        return rule.Frequency switch
        {
            FrequencyType.Daily or FrequencyType.Weekly when isWorkdays && dates.Count == 0 => Repeat.Weekdays,
            FrequencyType.Daily when days.Count == 0 && dates.Count == 0 => Repeat.Daily,
            FrequencyType.Weekly when dates.Count == 0 && (days.Count == 0 || days.SequenceEqual(new[] { start.DayOfWeek })) => Repeat.Weekly,
            FrequencyType.Monthly when days.Count == 0 && (dates.Count == 0 || dates.SequenceEqual(new[] { start.Day })) => Repeat.Monthly,
            _ => null,
        };
    }

    private static TimeSpan Length(Kind kind) => TimeSpan.FromMinutes(kind == Kind.Event ? 60 : 15);

    private static string Zone =>
        TimeZoneInfo.TryConvertWindowsIdToIanaId(TimeZoneInfo.Local.Id, out var iana) ? iana : TimeZoneInfo.Local.Id;

    /// old 是那边现在的原文，没有就整份新写。没改的地方一个字都不动。
    public static string Write(Event e, string? old)
    {
        var was = old is null ? null : Read(old, e.Start.AddDays(-1), e.Start.AddDays(1));
        var before = was?.Simple;
        var fresh = Fresh(e, before is null ? Length(e.Kind) : was!.Length);
        if (old is null) return fresh;

        var isMoved = before is null || before.Start != e.Start || before.Repeat != e.Repeat;
        var isAlarmed = isMoved || before!.Kind != e.Kind || before.RemindBefore != e.RemindBefore
            || before.IsDone != e.IsDone || before.IsShelved != e.IsShelved || (before.Location is null) != (e.Location is null);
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
        var kept = master.Where(i => i.Depth == 0 ? !names.Contains(Name(lines[i.Index])) : !isAlarmed).Select(i => lines[i.Index]);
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
        CalDateTime At(DateTime time) => new(DateTime.SpecifyKind(time, DateTimeKind.Unspecified), Zone);
        var item = new CalendarEvent
        {
            Uid = e.Id, Summary = e.Title, Location = e.Location, Description = e.Note,
            DtStart = At(e.Start), DtEnd = At(e.Start + length),
        };
        if (e.Repeat != Repeat.None)
            item.RecurrenceRule = new RecurrenceRule(e.Repeat switch
            {
                Repeat.Daily => "FREQ=DAILY",
                Repeat.Weekdays => "FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR",
                Repeat.Weekly => "FREQ=WEEKLY",
                _ => "FREQ=MONTHLY",
            });
        item.Properties.Set(Kind_, e.Kind == Kind.Todo ? "TODO" : "EVENT");
        if (e.IsFromPhone) item.Properties.Set(Phone, "1");
        if (e.IsDone) item.Properties.Set(Done, "1");
        if (e.IsShelved) item.Properties.Set(Shelved, "1");
        if (e.Approx) item.Properties.Set(Approx, "1");
        if (e.DoneUntil is { } until) item.Properties.Set(DoneUntil, until.ToString(Stamp, CultureInfo.InvariantCulture));
        if (!e.IsDone && !e.IsShelved)
        {
            // 跟 Agenda.Reminders 一个规矩。
            var early = e.RemindBefore > 0 ? e.RemindBefore : e.Location is null ? 0 : Agenda.Travel;
            int[] minutes = e.Kind == Kind.Todo ? [e.RemindBefore] : early > 0 ? [0, early] : [0];
            foreach (var m in minutes)
                item.Alarms.Add(new Alarm { Action = "DISPLAY", Description = e.Title, Trigger = new Trigger(Duration.FromMinutes(-m)) });
        }
        var calendar = new Calendar();
        calendar.AddTimeZone(Zone);
        calendar.Events.Add(item);
        return new CalendarSerializer().SerializeToString(calendar)!;
    }
}
