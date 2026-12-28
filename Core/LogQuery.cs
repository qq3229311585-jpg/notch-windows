using System.Globalization;

namespace Notch.Core;

/// 从日志里取一段。用法写在 Help 里，WorkBuddy 照着敲。
public sealed record LogQuery(DateTime From, DateTime To, string? Find, bool OnlyMarks)
{
    public const string Mark = "★ 刚才不对劲";
    private const string Format = "yyyy-MM-dd HH:mm:ss.fff";
    /// 点「刚才不对劲」总要晚几秒，多看前面。
    private static readonly TimeSpan Before = TimeSpan.FromSeconds(40), After = TimeSpan.FromSeconds(5);

    public const string Help = """
        取日志：Notch.exe --log 后面加下面这些，可以一起用。什么都不加是最近 10 分钟。
          --last 5          最近 5 分钟
          --from 22:10      从今天 22:10 开始，也可以写 "2026-12-28 22:10:30"
          --to 22:15        到 22:15 为止
          --find 全屏        只要带这两个字的
          --marks           只要点过「刚才不对劲」的前 40 秒、后 5 秒；不写时间就是整份日志里的
        """;

    public static string Stamp(DateTime now) => now.ToString(Format, CultureInfo.InvariantCulture);

    /// 看不懂就抛 FormatException，里面写着哪里不对。
    public static LogQuery Parse(IReadOnlyList<string> args, DateTime now)
    {
        DateTime? from = null, to = null;
        string? find = null;
        var onlyMarks = false;
        for (var i = 0; i < args.Count; i++)
        {
            string Next() => ++i < args.Count ? args[i] : throw new FormatException($"{args[i - 1]} 后面少了东西");
            switch (args[i])
            {
                case "--last":
                    var minutes = Next();
                    if (!double.TryParse(minutes, CultureInfo.InvariantCulture, out var count) || count is not (> 0 and < 1_000_000))
                        throw new FormatException($"--last 后面要写几分钟，看不懂「{minutes}」");
                    from = now.AddMinutes(-count);
                    break;
                case "--from": from = Time(Next()); break;
                // 写到分钟的，那一分钟也要。
                case "--to": var end = Next(); to = Time(end) + (end.Count(c => c == ':') == 1 ? TimeSpan.FromSeconds(59.999) : TimeSpan.FromSeconds(0.999)); break;
                case "--find": find = Next(); break;
                case "--marks": onlyMarks = true; break;
                default: throw new FormatException($"看不懂「{args[i]}」");
            }
        }
        from ??= onlyMarks || find is not null || to is not null ? DateTime.MinValue : now.AddMinutes(-10);
        return new(from.Value, to ?? DateTime.MaxValue, find, onlyMarks);

        DateTime Time(string text) => DateTime.TryParseExact(text, ["H:mm", "H:mm:ss", "yyyy-MM-dd H:mm", "yyyy-MM-dd H:mm:ss"],
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            ? text.Contains('-') ? at : now.Date + at.TimeOfDay
            : throw new FormatException($"时间看不懂「{text}」，要写成 22:10 或者 \"2026-12-28 22:10\"");
    }

    public IEnumerable<string> Pick(IEnumerable<string> lines)
    {
        // 报错会有好几行，后面几行没写时间，跟着第一行走。
        var notes = new List<(DateTime At, List<string> Lines)>();
        foreach (var line in lines)
            if (line.Length >= Format.Length && DateTime.TryParseExact(line[..Format.Length], Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
                notes.Add((at, [line]));
            else if (notes.Count > 0) notes[^1].Lines.Add(line);
        var marks = notes.Where(n => n.Lines[0].Contains(Mark)).Select(n => n.At).ToList();
        return notes
            .Where(n => n.At >= From && n.At <= To)
            .Where(n => !OnlyMarks || marks.Any(m => n.At >= m - Before && n.At <= m + After))
            .Where(n => Find is null || n.Lines.Any(l => l.Contains(Find, StringComparison.OrdinalIgnoreCase)))
            .SelectMany(n => n.Lines);
    }
}
