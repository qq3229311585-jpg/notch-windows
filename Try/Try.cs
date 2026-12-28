// 真的连网考一遍，花的是真钱（一遍大约一毛五）。换模型、改提示词以后跑。
// 用法：dotnet run --project Try -- 密钥文件 Try/考题.json [几遍]   考一遍题，把 AI 的回答写到 答卷.json
//       dotnet run --project Try -- 密钥文件 说 一句 [接着说的一句]
using System.Diagnostics;
using System.Text.Json.Nodes;
using Notch.Core;

using var cloud = new Cloud(Cloud.FindKey(args[0]) ?? throw new InvalidOperationException("文件里没有密钥"));
var assistant = new Assistant(cloud);
var now = new DateTime(2026, 12, 29, 14, 20, 0); // 考题按这个时间出的
Event[] open =
[
    new("a", "取包裹", new(2026, 12, 29, 17, 30, 0)),
    new("b", "看牙医", new(2026, 12, 30, 10, 0, 0)) { Location = "市口腔医院" },
    new("c", "开会", new(2026, 12, 30, 14, 0, 0)) { Location = "三楼会议室" },
    new("d", "开会", new(2026, 12, 31, 9, 30, 0)) { Location = "线上" },
];

// 有几道题要一件设得细的事。
Event[] more = [.. open, new("e", "上英语课", new(2026, 12, 29, 19, 0, 0)) { Kind = Kind.Event, Minutes = 90, Repeat = Repeat.Weekly, Days = Days.Tuesday | Days.Thursday, Alerts = "60,10" }];

if (args[1] == "说")
{
    Plan? plan = null;
    foreach (var say in args[2..])
    {
        plan = await assistant.HearAsync(say, now, open, plan, default, ["生活", "工作", "家庭"]);
        Console.WriteLine($"「{say}」");
        foreach (var e in plan.Added) Console.WriteLine($"  记 {e.Title} | {e.When(now)} | {e.Location} | {e.Note}");
        foreach (var e in plan.Finished) Console.WriteLine($"  做完 {e.Title}");
        foreach (var c in plan.Changes) Console.WriteLine($"  {c.Before.Title} {c.Before.When(now)} → {c.After?.When(now) ?? "删掉"}");
        if (plan.Question is { } q) Console.WriteLine($"  问 {q}");
        if (plan.IsEmpty) Console.WriteLine("  不用记");
    }
    return;
}

var rounds = args.Length > 2 ? int.Parse(args[2]) : 1;
var paper = Enumerable.Repeat(((JsonArray)JsonNode.Parse(File.ReadAllText(args[1]))!).ToList(), rounds).SelectMany(x => x).ToList();
var sheet = new JsonObject?[paper.Count];
// 几句一起考，不然要等很久。
await Parallel.ForAsync(0, paper.Count, new ParallelOptions { MaxDegreeOfParallelism = 6 }, async (i, stop) =>
{
    var item = paper[i]!;
    var clock = Stopwatch.StartNew();
    var plan = await assistant.HearAsync((string)item["say"]!, now, item["more"] is null ? open : more, null, stop,
        item["boxes"] is JsonArray own ? [.. own.Select(b => (string)b!)] : ["生活", "工作", "家庭"]);
    sheet[i] = new JsonObject
    {
        ["no"] = item["no"]!.DeepClone(), ["seconds"] = clock.Elapsed.TotalSeconds,
        ["calls"] = plan.Messages[^1]!["tool_calls"]?.DeepClone() ?? new JsonArray(),
        ["question"] = plan.Question, ["added"] = plan.Added.Count, ["changes"] = plan.Changes.Count, ["finished"] = plan.Finished.Count,
    };
});
File.WriteAllText("答卷.json", new JsonArray(sheet).ToJsonString());
