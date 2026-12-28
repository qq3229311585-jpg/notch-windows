using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Notch.Core;

public sealed record LyricLine(TimeSpan At, string Text);

/// 带时间的歌词。
public static partial class Lyrics
{
    [GeneratedRegex(@"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]")] private static partial Regex Stamp();
    [GeneratedRegex(@"[\u3040-\u30FF]")] private static partial Regex Kana();
    [GeneratedRegex(@"[(（\[【][^)）\]】]*[)）\]】]")] private static partial Regex Bracketed();
    [GeneratedRegex(@"\s+(?:-|–|—|\|)\s+.*(?:live|mv|official|remaster|version|现场|現場|官方|完整版|高清).*$|\s+(?:feat|ft)\.?\s.*$", RegexOptions.IgnoreCase)] private static partial Regex Tail();

    /// 一行可以有好几个时间，副歌常这么写。没字的行不要。日文歌不转，里面的汉字转了就错了。
    public static IReadOnlyList<LyricLine> Parse(string lrc, Func<string, string> simplify)
    {
        var lines = new List<LyricLine>();
        foreach (var line in lrc.Split('\n', '\r'))
        {
            var stamps = Stamp().Matches(line);
            if (stamps.Count == 0) continue;
            var text = Stamp().Replace(line, "").Trim();
            if (text.Length == 0) continue;
            foreach (Match m in stamps)
            {
                var part = m.Groups[3].Success ? double.Parse("0." + m.Groups[3].Value, CultureInfo.InvariantCulture) : 0;
                lines.Add(new(TimeSpan.FromSeconds(int.Parse(m.Groups[1].Value) * 60 + int.Parse(m.Groups[2].Value) + part), text));
            }
        }
        var isJapanese = lines.Any(l => Kana().IsMatch(l.Text));
        return [.. lines.OrderBy(l => l.At).Select(l => isJapanese ? l : l with { Text = simplify(l.Text) })];
    }

    /// 放到这里时是第几句。还没开口时先亮第一句。
    public static int At(IReadOnlyList<LyricLine> lines, TimeSpan now)
    {
        int low = 0, high = lines.Count;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (lines[middle].At <= now) low = middle + 1;
            else high = middle;
        }
        return Math.Max(0, low - 1);
    }

    /// 歌名后面常跟着「（现场版）」「- Official MV」，带着去查就查不到。全去掉就不剩字的，原样留着。
    public static string Clean(string title)
    {
        var clean = Tail().Replace(Bracketed().Replace(title.Replace("《", "").Replace("》", ""), " "), "").Trim();
        return clean.Length > 0 ? clean : title.Trim();
    }
}

/// 去 LRCLIB 查歌词。只把歌名和歌手发过去。查过的都存在本机，查不到的也记着，不反复问。
public sealed class LyricFinder(string folder, Func<string, string> simplify, Func<string, string> traditional, HttpMessageHandler? handler = null) : IDisposable
{
    private const string Host = "https://lrclib.net/api/search";
    private const int Most = 500;
    /// 查不到的过这么久再问一次，说不定有人补上了。
    private static readonly TimeSpan Retry = TimeSpan.FromDays(7), Patience = TimeSpan.FromSeconds(12);
    private readonly HttpClient http = new(handler ?? new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(8) }) { Timeout = Timeout.InfiniteTimeSpan };
    private DateTimeOffset pausedUntil;

    private sealed record Found(string? TrackName, string? ArtistName, double? Duration, string? SyncedLyrics);
    private sealed record Kept(DateTimeOffset At, string? Lrc);

    /// 像不像一首歌。浏览器里的视频也会报成在放歌，那些标题不拿去查。
    public static bool IsSong(MediaSession media) =>
        media.Kind == MediaKind.Music && media.Artist.Length > 0 && media.Title.Length is > 0 and <= 60
        && (media.Duration == default || media.Duration > TimeSpan.FromSeconds(45) && media.Duration < TimeSpan.FromMinutes(12));

    /// 没有就是空的；没连上是 null，下次放到再查。
    public async Task<IReadOnlyList<LyricLine>?> FindAsync(string title, string artist, TimeSpan duration, CancellationToken stop)
    {
        var path = Path.Combine(folder, Name(title, artist, duration));
        if (Store.Load<Kept>(path) is { } kept && (kept.Lrc is not null || DateTimeOffset.Now - kept.At < Retry)) return Read(kept.Lrc);
        if (DateTimeOffset.Now < pausedUntil) return null;
        string? lrc = null;
        try
        {
            var clean = Lyrics.Clean(title);
            // 有的歌只有繁体的，最后再只用歌名找一次：歌手写成英文名的常这样才找得到。
            (string, string?)[] asks = [(clean, artist), (traditional(clean), traditional(artist)), (clean, null)];
            foreach (var (name, who) in asks.Distinct())
                if ((lrc = Best(await AskAsync(name, who, stop), title, artist, duration)) is not null) break;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or IOException || (e is OperationCanceledException && !stop.IsCancellationRequested))
        {
            Console.Error.WriteLine($"查歌词没成：{e.GetType().Name}");
            return null;
        }
        Keep(path, new(DateTimeOffset.Now, lrc));
        return Read(lrc);
    }

    private IReadOnlyList<LyricLine> Read(string? lrc) => lrc is null ? [] : Lyrics.Parse(lrc, simplify);

    private async Task<Found[]> AskAsync(string title, string? artist, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(Patience);
        var url = $"{Host}?track_name={Uri.EscapeDataString(title)}" + (artist is null ? "" : $"&artist_name={Uri.EscapeDataString(artist)}");
        using var ask = new HttpRequestMessage(HttpMethod.Get, url);
        ask.Headers.UserAgent.ParseAdd("Notch");
        using var answer = await http.SendAsync(ask, limit.Token);
        if (answer.StatusCode == HttpStatusCode.TooManyRequests)
        {
            // 嫌我们问得太勤，照它说的等。
            var wait = answer.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(1);
            pausedUntil = DateTimeOffset.Now + (wait < TimeSpan.FromHours(1) ? wait : TimeSpan.FromHours(1));
        }
        answer.EnsureSuccessStatusCode();
        return await answer.Content.ReadFromJsonAsync<Found[]>(limit.Token) ?? [];
    }

    /// 宁可没有也不要错的：歌名要对，歌手要对或者长度几乎一样。长度差太多的是另一个版本，对不上嘴。
    private string? Best(Found[] found, string title, string artist, TimeSpan duration)
    {
        var (name, singers) = (Plain(Lyrics.Clean(title)), artist.Split('/', ',', '&', '、', ';', '，').Select(Plain).Where(s => s.Length > 0).ToList());
        return found.Select(f => (Lrc: f.SyncedLyrics, Score: Score(f))).Where(x => x.Score > 0).OrderByDescending(x => x.Score).FirstOrDefault().Lrc;

        double Score(Found f)
        {
            if (string.IsNullOrWhiteSpace(f.SyncedLyrics)) return 0;
            var other = Plain(Lyrics.Clean(f.TrackName ?? ""));
            var isSame = other == name;
            if (other.Length == 0 || (!isSame && !other.Contains(name) && !name.Contains(other))) return 0;
            var who = Plain(f.ArtistName ?? "");
            var isSinger = who.Length > 0 && singers.Any(s => who.Contains(s) || s.Contains(who));
            double? apart = duration > TimeSpan.Zero && f.Duration is > 0 ? Math.Abs(f.Duration.Value - duration.TotalSeconds) : null;
            if (apart > 8) return 0;
            if (!isSinger && !(isSame && apart <= 2)) return 0;
            return (isSame ? 20 : 5) + (isSinger ? 10 : 0) + (apart is { } a ? 8 - a : 0);
        }
    }

    /// 比较时不管繁简、大小写、空格和标点。
    private string Plain(string text) => string.Concat(simplify(text).Normalize(NormalizationForm.FormKC).ToLowerInvariant().Where(char.IsLetterOrDigit));

    private static string Name(string title, string artist, TimeSpan duration) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{title}\n{artist}\n{duration.TotalSeconds:0}")))[..24] + ".json";

    private void Keep(string path, Kept kept)
    {
        try
        {
            Store.Save(path, kept);
            foreach (var old in new DirectoryInfo(folder).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).Skip(Most)) old.Delete();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"歌词没存上：{e.GetType().Name}"); }
    }

    public void Dispose() => http.Dispose();
}
