using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Notch.Core;

/// 改一件事，After 是 null 就是删掉。
public sealed record Change(Event Before, Event? After);

/// AI 听完以后想做什么。这里只是打算，动不动由外面决定。
public sealed class Plan
{
    public List<Event> Added { get; } = [];
    public List<Event> Finished { get; } = [];
    /// 改和删，要用户点一下才算。
    public List<Change> Changes { get; } = [];
    /// 说的跟已经记下的一样，不用动。
    public List<Event> Known { get; } = [];
    public string? Question { get; internal set; }
    public bool IsEmpty => Added.Count + Finished.Count + Changes.Count + Known.Count == 0 && Question is null;

    /// 反问以后，接着说要用到前面聊的。
    internal JsonArray Messages { get; init; } = [];
    internal Dictionary<string, Event> Names { get; init; } = [];
    internal List<(string Call, string Result)> Results { get; } = [];
    internal string? Asking { get; set; }
}

/// 把一句话变成要做的事。提示词和工具是考过试的原文。
public sealed class Assistant(Cloud cloud)
{
    private const int TitleLimit = 20;
    private static readonly string Prompt = Resource("prompt.txt");
    private static readonly JsonArray Tools = (JsonArray)JsonNode.Parse(Resource("tools.json"))!;

    /// before 是刚反问过的那一轮，这句就是回答。
    public async Task<Plan> HearAsync(string say, DateTime now, IReadOnlyList<Event> open, Plan? before, CancellationToken stop, IReadOnlyList<string>? boxes = null)
    {
        Dictionary<string, Event> names;
        JsonArray messages;
        if (before?.Asking is { } asking)
        {
            names = new(before.Names);
            messages = (JsonArray)before.Messages.DeepClone();
            foreach (var (call, result) in before.Results)
                messages.Add(new JsonObject
                {
                    ["role"] = "tool", ["tool_call_id"] = call,
                    ["content"] = call == asking ? $"{result}用户回答：{say}" : result,
                });
        }
        else
        {
            // 手机日历里别的事不发给 AI，反正也不能在这边改。
            names = open.Where(e => !e.IsReadOnly).Take(40).Select((e, i) => ($"e{i + 1}", e)).ToDictionary(p => p.Item1, p => p.e);
            messages =
            [
                new JsonObject { ["role"] = "system", ["content"] = Prompt },
                new JsonObject { ["role"] = "user", ["content"] = Describe(say, now, names, boxes) },
            ];
        }
        var reply = await cloud.AskAsync(messages, Tools, stop);
        return Read(reply, messages, names, now);
    }

    /// 给 AI 看的：现在几点、日期表、已经记下的、用户说的。日期不让它自己算。
    internal static string Describe(string say, DateTime now, IReadOnlyDictionary<string, Event> names, IReadOnlyList<string>? boxes = null)
    {
        var text = new StringBuilder($"现在：{now:yyyy-MM-dd HH:mm} 周{Event.Week(now)}\n\n日期表：\n");
        var monday = now.Date.AddDays(-(((int)now.DayOfWeek + 6) % 7));
        string[] near = ["今天", "明天", "后天", "大后天"], weeks = ["本周", "下周", "下下周"];
        for (var i = 0; i < 14; i++)
        {
            var day = now.Date.AddDays(i);
            text.Append($"{day:yyyy-MM-dd} 周{Event.Week(day)} {weeks[(day - monday).Days / 7]}");
            text.Append(i < near.Length ? $" {near[i]}\n" : "\n");
        }
        text.Append("\n已有日程（编号 | 时间 | 标题 | 地点）：\n");
        foreach (var (name, e) in names)
        {
            text.Append($"{name} | {e.Current(now):yyyy-MM-dd HH:mm} | {OneLine(e.Title)}");
            if (e.Location is { } place) text.Append($" | {OneLine(place)}");
            // 用到了细一点的设置才多写一截，别的跟考试时一字不差。
            var extra = Extra(e);
            text.Append(extra.Length > 0 ? $"（{extra}）\n" : "\n");
        }
        if (names.Count == 0) text.Append("（没有）\n");
        // 只给名字，日历里别的事不给。
        if (boxes is not null) text.Append($"\n现有的日历：{(boxes.Count > 0 ? string.Join("、", boxes.Take(30).Select(OneLine)) : "（没有）")}\n");
        return text.Append($"\n用户说的话：\n{say}").ToString();
    }

    private static string Extra(Event e)
    {
        var said = new List<string>();
        if (e.IsAllDay || e.Minutes > 0) said.Add(e.IsAllDay ? $"全天，到 {e.Start.AddDays(e.Lasts.TotalDays - 1):yyyy-MM-dd}" : $"到 {e.Start.AddMinutes(e.Minutes):HH:mm} 结束");
        if (e.Repeat != Repeat.None) said.Add(e.Often + (e.Until is { } last ? $"，到 {last:yyyy-MM-dd} 为止" : ""));
        if (e.Alerts is not null) said.Add($"提前 [{e.Alerts.Replace(",", ", ")}] 分钟提醒");
        return string.Join("；", said);
    }

    /// AI 填的不能全信：时间、编号都查过才算数，不对就回头问用户。
    internal static Plan Read(JsonObject reply, JsonArray messages, Dictionary<string, Event> names, DateTime now)
    {
        var said = new JsonObject { ["role"] = "assistant", ["content"] = (string?)reply["content"] ?? "" };
        var calls = reply["tool_calls"] as JsonArray ?? [];
        if (calls.Count > 0) said["tool_calls"] = calls.DeepClone();
        messages.Add(said);
        var plan = new Plan { Messages = messages, Names = names };
        foreach (var call in calls)
        {
            var id = (string?)call?["id"] ?? "";
            JsonObject? args = null;
            try { args = JsonNode.Parse((string?)call?["function"]?["arguments"] ?? "{}") as JsonObject; }
            catch (JsonException) { }
            string result;
            try { result = args is null ? Ask("没听明白，再说一次？") : Run((string?)call?["function"]?["name"], args); }
            catch (Exception e) when (e is InvalidOperationException or FormatException) { result = Ask("没听明白，再说一次？"); }
            plan.Results.Add((id, result));

            string Ask(string question)
            {
                // 一次只问一句，后面的等这句答完再说。
                if (plan.Question is not null) return "还没办，先问了别的。";
                plan.Question = question;
                plan.Asking = id;
                return $"问了用户：{question}";
            }

            string Run(string? tool, JsonObject a)
            {
                switch (tool)
                {
                    case "add_events":
                        var results = new List<string>();
                        foreach (var item in a["events"] as JsonArray ?? [])
                        {
                            if (item is not JsonObject one) continue;
                            var title = Title(one) ?? "提醒";
                            var isAllDay = Flag(one, "all_day") == true;
                            // 「十秒后」「过一分钟」由这里加，AI 只看得到几点几分，加不准。
                            var after = one["after_seconds"] is JsonValue s && s.TryGetValue<int>(out var seconds) && seconds is > 0 and < 7 * 24 * 3600 ? seconds : 0;
                            if ((after > 0 && !isAllDay ? now.AddSeconds(after) : Time(one, "start", isAllDay)) is not { } start) { results.Add(Ask($"{title}，要几点？")); continue; }
                            var fresh = Detail(Fill(new Event(Guid.NewGuid().ToString("N"), title, start)
                            {
                                Kind = isAllDay ? Kind.Event : Sort(one) ?? Kind.Todo,
                                Approx = !isAllDay && Flag(one, "approx") == true, IsAllDay = isAllDay, Box = Box(one),
                            }, one), one);
                            if (Settle(fresh) is not { } ok) { results.Add(Ask($"{title}，{start:HH:mm} 已经过了，改到几点？")); continue; }
                            plan.Added.Add(ok);
                            var name = $"e{names.Count + 1}";
                            names[name] = ok;
                            results.Add($"「{title}」已记下，编号 {name}。");
                        }
                        return results.Count > 0 ? string.Join("", results) : Ask("没听明白，再说一次？");
                    case "update_event":
                        if (Which(a) is not { } old) return Ask("要改哪一条？");
                        var next = Fill(old with { Title = Title(a) ?? old.Title, Kind = Sort(a) ?? old.Kind }, a);
                        var whole = Flag(a, "all_day") ?? (old.IsAllDay && Time(a, "start") is null);
                        // 改成全天的，长短从头算；改回有钟点的，要说几点。
                        if (whole != old.IsAllDay)
                        {
                            if (!whole && Time(a, "start") is null) return Ask($"{old.Title}，改到几点？");
                            next = next with { IsAllDay = whole, Minutes = 0, Approx = false, Kind = whole ? Kind.Event : next.Kind, Start = whole ? next.Start.Date : next.Start };
                        }
                        if (a["start"] is not null)
                        {
                            if (Time(a, "start", whole) is not { } moved) return Ask($"{old.Title}，改到几点？");
                            next = next with { Start = moved, Approx = false, DoneUntil = null, IsShelved = false };
                        }
                        next = Detail(next, a);
                        // 已经传到手机上的，记着要搬家。
                        if (Box(a) is { } to && to != old.Box) next = next with { Box = to, MoveTo = old.Href is null ? null : to };
                        // 时间、重复动过的，重新找下一次是哪天。
                        if (a["start"] is not null || (next.Repeat, next.Every, next.Days, next.Until) != (old.Repeat, old.Every, old.Days, old.Until))
                        {
                            // 不再重复了，留下的是这会儿该管的那一次。
                            if (a["start"] is null && next.Repeat == Repeat.None && old.Repeat != Repeat.None) next = next with { Start = old.Current(now), DoneUntil = null };
                            else if (Settle(next) is { } settled) next = settled;
                            else return Ask($"{old.Title} 那个时间已经过了，改到什么时候？");
                        }
                        // 同一句说了两遍，AI 会当成改，其实没变。
                        if (next == old) { plan.Known.Add(old); return "本来就是这样，没动。"; }
                        plan.Changes.Add(new(old, next));
                        return "等用户点头。";
                    case "delete_event":
                        if (Which(a) is not { } gone) return Ask("要取消哪一条？");
                        plan.Changes.Add(new(gone, null));
                        return "等用户点头。";
                    case "complete_event":
                        if (Which(a) is not { } done) return Ask("哪一条做完了？");
                        plan.Finished.Add(done);
                        return "已标为做完。";
                    case "ask_user":
                        return Ask((string?)a["question"] is { Length: > 0 } q ? q : "再说一次？");
                    default:
                        return "好。";
                }
            }
        }
        return plan;

        Event? Which(JsonObject a) => names.GetValueOrDefault((string?)a["id"] ?? "");
        static Event Fill(Event e, JsonObject a) => e with
        {
            Location = Text(a, "location") ?? e.Location, Note = Text(a, "note") ?? e.Note,
        };
        // 过去的时间不记。重复的挪到下一次，已经到头了也算过去。
        Event? Settle(Event e)
        {
            if (e.Repeat != Repeat.None) return (e with { DoneUntil = now }).Turn(now) is { } at ? e with { Start = at, DoneUntil = null } : null;
            if (e.IsAllDay ? e.Start + e.Lasts <= now : e.Start < now.AddMinutes(-1)) return null;
            // 已经来不及的那几次提醒就不要了，不然一记下就弹。
            return e.Alerts is null ? e : e with { Alerts = Event.Lead(e.Alerts.Split(',').Select(int.Parse).Where(m => e.RingAt(e.Start, m) > now)) };
        }
    }

    private static string? Text(JsonObject a, string name) => (string?)a[name] is { } s && s.Trim().Length > 0 ? OneLine(s.Trim()) : null;
    /// 日历的名字，「工作日历」就是「工作」。
    private static string? Box(JsonObject a) =>
        Text(a, "calendar")?.Replace("日历", "").Trim() is { Length: > 0 } t ? t[..Math.Min(t.Length, 20)] : null;
    private static string? Title(JsonObject a) => Text(a, "title") is { } t ? t[..Math.Min(t.Length, TitleLimit)] : null;
    private static Kind? Sort(JsonObject a) => (string?)a["kind"] switch { "event" => Kind.Event, "todo" => Kind.Todo, _ => null };
    private static bool? Flag(JsonObject a, string name) => a[name] is JsonValue v && v.TryGetValue<bool>(out var yes) ? yes : null;

    /// 几点结束、怎么重复、提前几次。没填的照旧，填得不像话的不理。
    private static Event Detail(Event e, JsonObject a)
    {
        if (a["end"] is not null && Time(a, "end", e.IsAllDay) is { } end)
        {
            // 只说了「十点到一点」，结束会落在前面，那是第二天。
            if (!e.IsAllDay && end <= e.Start) end = e.Start.Date + end.TimeOfDay is var same && same > e.Start ? same : same.AddDays(1);
            var minutes = (int)(end - e.Start).TotalMinutes + (e.IsAllDay ? 24 * 60 : 0);
            if (minutes > 0 && minutes <= 60 * 24 * 60) e = e with { Minutes = minutes == Event.Usual(e.Kind, e.IsAllDay) ? 0 : minutes };
        }
        var said = (string?)a["repeat"];
        var isYearly = string.Equals(said, "yearly", StringComparison.OrdinalIgnoreCase);
        if (isYearly || (Enum.TryParse<Repeat>(said, true, out var repeat) && Enum.IsDefined(repeat)))
            e = e with { Repeat = isYearly ? Repeat.Monthly : Enum.Parse<Repeat>(said!, true), Every = isYearly ? 12 : 0, Days = Days.None, Until = null };
        if (e.Repeat == Repeat.None) e = e with { Every = 0, Days = Days.None, Until = null };
        else
        {
            var unit = e.Repeat == Repeat.Monthly && e.Every > 0 && e.Every % 12 == 0 ? 12 : 1;
            if (a["every"] is JsonValue n && n.TryGetValue<int>(out var every) && every is >= 1 and <= 99) e = e with { Every = every * unit > 1 ? every * unit : 0 };
            if (e.Repeat == Repeat.Weekly && a["days"] is JsonArray { Count: > 0 } list)
            {
                var days = Enum.GetValues<DayOfWeek>().Where(d => list.Any(x => $"{x}".StartsWith($"{d}"[..3], StringComparison.OrdinalIgnoreCase))).ToList();
                // 就是开始那天的话，跟没写一样。
                e = e with { Days = days.Count == 0 || (days.Count == 1 && days[0] == e.Start.DayOfWeek) ? Days.None : days.Aggregate(Days.None, (all, d) => all | Event.Of(d)) };
            }
            if (a["until"] is not null && Time(a, "until", true) is { } until) e = e with { Until = until };
            else if (a["times"] is JsonValue c && c.TryGetValue<int>(out var times) && times is >= 1 and <= 999) e = e with { Until = (e with { Until = null }).Last(times) };
        }
        var leads = a["remind_before"] switch
        {
            JsonArray many => many.Select(x => x is JsonValue v && v.TryGetValue<int>(out var m) ? m : -1).ToList(),
            JsonValue one when one.TryGetValue<int>(out var m) => [m],
            _ => null,
        };
        return leads is null ? e : e with { Alerts = Event.Lead(leads) };
    }

    private static string OneLine(string s) => s.ReplaceLineEndings(" ").Replace('|', ' ');
    private static readonly string[] Clocks = ["yyyy-MM-dd HH:mm", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss"];
    /// onlyDay 是只要哪一天，带了钟点也不看。
    private static DateTime? Time(JsonObject a, string name, bool onlyDay = false) => DateTime.TryParseExact((string?)a[name],
        onlyDay ? [.. Clocks, "yyyy-MM-dd"] : Clocks, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? onlyDay ? t.Date : t : null;

    private static string Resource(string name)
    {
        using var stream = typeof(Assistant).Assembly.GetManifestResourceStream(name)!;
        return new StreamReader(stream).ReadToEnd();
    }
}
