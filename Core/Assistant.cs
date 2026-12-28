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
    public async Task<Plan> HearAsync(string say, DateTime now, IReadOnlyList<Event> open, Plan? before, CancellationToken stop)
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
            names = open.Take(40).Select((e, i) => ($"e{i + 1}", e)).ToDictionary(p => p.Item1, p => p.e);
            messages =
            [
                new JsonObject { ["role"] = "system", ["content"] = Prompt },
                new JsonObject { ["role"] = "user", ["content"] = Describe(say, now, names) },
            ];
        }
        var reply = await cloud.AskAsync(messages, Tools, stop);
        return Read(reply, messages, names, now);
    }

    /// 给 AI 看的：现在几点、日期表、已经记下的、用户说的。日期不让它自己算。
    internal static string Describe(string say, DateTime now, IReadOnlyDictionary<string, Event> names)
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
            text.Append(e.Location is { } place ? $" | {OneLine(place)}\n" : "\n");
        }
        if (names.Count == 0) text.Append("（没有）\n");
        return text.Append($"\n用户说的话：\n{say}").ToString();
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
                            if (Time(one) is not { } start) { results.Add(Ask($"{title}，要几点？")); continue; }
                            var fresh = Fill(new Event(Guid.NewGuid().ToString("N"), title, start)
                            {
                                Kind = Sort(one) ?? Kind.Todo,
                                Approx = (bool?)one["approx"] ?? false,
                                Repeat = Enum.TryParse<Repeat>((string?)one["repeat"], true, out var r) ? r : Repeat.None,
                                RemindBefore = Math.Clamp((int?)one["remind_before"] ?? 0, 0, 7 * 24 * 60),
                            }, one);
                            if (Settle(fresh) is not { } ok) { results.Add(Ask($"{title}，{start:HH:mm} 已经过了，改到几点？")); continue; }
                            plan.Added.Add(ok);
                            var name = $"e{names.Count + 1}";
                            names[name] = ok;
                            results.Add($"「{title}」已记下，编号 {name}。");
                        }
                        return results.Count > 0 ? string.Join("", results) : Ask("没听明白，再说一次？");
                    case "update_event":
                        if (Which(a) is not { } old) return Ask("要改哪一条？");
                        if (old.IsReadOnly) return Ask(OnPhone(old));
                        var next = Fill(old with { Title = Title(a) ?? old.Title, Kind = Sort(a) ?? old.Kind }, a);
                        if (a["start"] is not null)
                        {
                            if (Time(a) is not { } moved) return Ask($"{old.Title}，改到几点？");
                            next = next with { Start = moved, Approx = false, DoneUntil = null, IsShelved = false };
                            if (Settle(next) is not { } settled) return Ask($"{moved:HH:mm} 已经过了，改到几点？");
                            next = settled;
                        }
                        // 同一句说了两遍，AI 会当成改，其实没变。
                        if (next == old) { plan.Known.Add(old); return "本来就是这样，没动。"; }
                        plan.Changes.Add(new(old, next));
                        return "等用户点头。";
                    case "delete_event":
                        if (Which(a) is not { } gone) return Ask("要取消哪一条？");
                        if (gone.IsReadOnly) return Ask(OnPhone(gone));
                        plan.Changes.Add(new(gone, null));
                        return "等用户点头。";
                    case "complete_event":
                        if (Which(a) is not { } done) return Ask("哪一条做完了？");
                        if (done.IsReadOnly) return Ask(OnPhone(done));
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

        static string OnPhone(Event e) => $"「{e.Title}」是手机日历里的，要在手机上改";
        Event? Which(JsonObject a) => names.GetValueOrDefault((string?)a["id"] ?? "");
        static Event Fill(Event e, JsonObject a) => e with
        {
            Location = Text(a, "location") ?? e.Location, Note = Text(a, "note") ?? e.Note,
        };
        // 过去的时间不记。重复的挪到下一次。
        Event? Settle(Event e) => e.Repeat != Repeat.None
            ? e with { Start = (e with { DoneUntil = now }).Current(now) }
            : e.Start < now.AddMinutes(-1) ? null : e;
    }

    private static string? Text(JsonObject a, string name) => (string?)a[name] is { } s && s.Trim().Length > 0 ? OneLine(s.Trim()) : null;
    private static string? Title(JsonObject a) => Text(a, "title") is { } t ? t[..Math.Min(t.Length, TitleLimit)] : null;
    private static Kind? Sort(JsonObject a) => (string?)a["kind"] switch { "event" => Kind.Event, "todo" => Kind.Todo, _ => null };
    private static string OneLine(string s) => s.ReplaceLineEndings(" ").Replace('|', ' ');
    private static DateTime? Time(JsonObject a) => DateTime.TryParseExact((string?)a["start"],
        ["yyyy-MM-dd HH:mm", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss"],
        CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;

    private static string Resource(string name)
    {
        using var stream = typeof(Assistant).Assembly.GetManifestResourceStream(name)!;
        return new StreamReader(stream).ReadToEnd();
    }
}
