using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Notch.Core;

public enum SyncTrouble { BadPassword, Offline, Server }

/// 出错只分三类。里面不带账户、密码、标题、地址，谁记下来都没事。
public sealed class SyncException(SyncTrouble trouble) : Exception(trouble.ToString())
{
    public SyncTrouble Trouble { get; } = trouble;
}

/// iCloud 上的一个日历。Tag 变了才说明里面动过。
public sealed record DavCalendar(Uri Url, string Name, string? Color, bool CanWrite, string Tag)
{
    public string Path => Url.AbsolutePath;
}

/// 跟 iCloud 说话的最底下一层。所有请求都从 SendAsync 出去，能发给谁、能改哪里只在 Check 里管。
internal sealed class Dav(string account, string password, HttpMessageHandler handler) : IDisposable
{
    private static readonly XNamespace D = "DAV:", C = "urn:ietf:params:xml:ns:caldav",
        Apple = "http://apple.com/ns/ical/", Server = "http://calendarserver.org/ns/";
    private static readonly Uri Start = new("https://caldav.icloud.com/");
    private readonly HttpClient http = new(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(15) };
    private Uri? creating;

    /// 这一步要写哪个日历，写完就清掉。只有它里面的东西能写、能删。
    public Uri? Writable { get; set; }

    public async Task<Uri> FindHomeAsync(CancellationToken stop)
    {
        // iCloud 对这两步只认 Depth 0。
        var principal = await FindAsync(Start, D + "current-user-principal", stop, isLogin: true);
        return await FindAsync(principal, C + "calendar-home-set", stop);
    }

    private async Task<Uri> FindAsync(Uri at, XName name, CancellationToken stop, bool isLogin = false)
    {
        var reply = await PropfindAsync(at, 0, [name], stop);
        // 账户不存在时苹果回的是 403，不是 401。
        if (isLogin && reply.Status == HttpStatusCode.Forbidden) throw new SyncException(SyncTrouble.BadPassword);
        var (found, from) = Parse(reply);
        var href = found.Select(r => r.Props.Element(name)?.Element(D + "href")?.Value).FirstOrDefault(h => h is not null)
            ?? throw new SyncException(SyncTrouble.Server);
        return new Uri(from, href.Trim());
    }

    public async Task<IReadOnlyList<DavCalendar>> ListAsync(Uri home, CancellationToken stop)
    {
        var (found, from) = Parse(await PropfindAsync(home, 1,
            [D + "resourcetype", D + "displayname", D + "current-user-privilege-set", D + "sync-token",
             Apple + "calendar-color", C + "supported-calendar-component-set", Server + "getctag"], stop));
        var list = new List<DavCalendar>();
        foreach (var (href, p) in found)
        {
            if (p.Element(D + "resourcetype")?.Element(C + "calendar") is null) continue;
            var parts = p.Element(C + "supported-calendar-component-set")?.Elements(C + "comp").ToList();
            if (parts is not null && parts.All(c => (string?)c.Attribute("name") != "VEVENT")) continue;
            var canWrite = p.Element(D + "current-user-privilege-set")?.Descendants()
                .Any(e => e.Name == D + "write" || e.Name == D + "write-content" || e.Name == D + "all") == true;
            // 颜色是 #RRGGBBAA，透明度不要。
            var color = p.Element(Apple + "calendar-color")?.Value.Trim() is { Length: >= 7 } c ? c[..7] : null;
            list.Add(new(new Uri(from, href), p.Element(D + "displayname")?.Value ?? "", color, canWrite,
                p.Element(Server + "getctag")?.Value ?? p.Element(D + "sync-token")?.Value ?? ""));
        }
        return list;
    }

    /// 这段时间里的事，每件是一份 .ics 原文。
    public async Task<IReadOnlyList<(Uri Url, string Etag, string Text)>> QueryAsync(Uri calendar, DateTime from, DateTime to, CancellationToken stop)
    {
        static string Utc(DateTime t) => t.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var body = new XElement(C + "calendar-query",
            new XElement(D + "prop", new XElement(D + "getetag"), new XElement(C + "calendar-data")),
            new XElement(C + "filter", new XElement(C + "comp-filter", new XAttribute("name", "VCALENDAR"),
                new XElement(C + "comp-filter", new XAttribute("name", "VEVENT"),
                    new XElement(C + "time-range", new XAttribute("start", Utc(from)), new XAttribute("end", Utc(to)))))));
        var (found, at) = Parse(await SendAsync("REPORT", calendar, body.ToString(), stop, ("Depth", "1")));
        return [.. from r in found
                   let text = r.Props.Element(C + "calendar-data")?.Value
                   where !string.IsNullOrEmpty(text)
                   select (new Uri(at, r.Href), r.Props.Element(D + "getetag")?.Value ?? "", text)];
    }

    /// 没有这件就是 null。
    public async Task<(string Text, string Etag)?> GetAsync(Uri url, CancellationToken stop)
    {
        var reply = await SendAsync("GET", url, null, stop);
        if (reply.Status is HttpStatusCode.NotFound or HttpStatusCode.Gone) return null;
        if (reply.Status != HttpStatusCode.OK) throw new SyncException(SyncTrouble.Server);
        return (reply.Body, reply.Etag ?? "");
    }

    /// etag 是 null 就只许新建。返回 false 是那边的样子跟想的不一样（412），要重新读。
    public async Task<(bool IsDone, string? Etag)> PutAsync(Uri url, string ics, string? etag, CancellationToken stop)
    {
        var reply = await SendAsync("PUT", url, ics, stop, etag is null ? ("If-None-Match", "*") : ("If-Match", etag));
        if (reply.Status == HttpStatusCode.PreconditionFailed) return (false, null);
        if (!reply.IsSuccess) throw new SyncException(SyncTrouble.Server);
        return (true, reply.Etag);
    }

    /// 本来就没有也算删掉了。返回 false 是 412。
    public async Task<bool> DeleteAsync(Uri url, string etag, CancellationToken stop)
    {
        var reply = await SendAsync("DELETE", url, null, stop, ("If-Match", etag));
        if (reply.Status == HttpStatusCode.PreconditionFailed) return false;
        if (!reply.IsSuccess && reply.Status is not (HttpStatusCode.NotFound or HttpStatusCode.Gone))
            throw new SyncException(SyncTrouble.Server);
        return true;
    }

    /// 只有用户点了「新建」才走到这里。
    public async Task CreateCalendarAsync(Uri home, string name, CancellationToken stop)
    {
        creating = new Uri(home, $"{Guid.NewGuid():D}/");
        var body = new XElement(C + "mkcalendar", new XElement(D + "set", new XElement(D + "prop",
            new XElement(D + "displayname", name),
            new XElement(C + "supported-calendar-component-set", new XElement(C + "comp", new XAttribute("name", "VEVENT"))))));
        var reply = await SendAsync("MKCALENDAR", creating, body.ToString(), stop);
        creating = null;
        if (!reply.IsSuccess) throw new SyncException(SyncTrouble.Server);
    }

    private Task<Reply> PropfindAsync(Uri at, int depth, XName[] names, CancellationToken stop)
    {
        var body = new XElement(D + "propfind", new XElement(D + "prop", names.Select(n => new XElement(n))));
        return SendAsync("PROPFIND", at, body.ToString(), stop, ("Depth", $"{depth}"));
    }

    /// multistatus 里每一件可能分几组属性，只要 200 的那组。
    private static (List<(string Href, XElement Props)>, Uri) Parse(Reply reply)
    {
        if (reply.Status != HttpStatusCode.MultiStatus) throw new SyncException(SyncTrouble.Server);
        XDocument document;
        try
        {
            using var reader = XmlReader.Create(new StringReader(reply.Body), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            document = XDocument.Load(reader);
        }
        catch (XmlException) { throw new SyncException(SyncTrouble.Server); }
        var list = document.Root!.Elements(D + "response").Select(r => (
            r.Element(D + "href")?.Value.Trim() ?? "",
            new XElement(D + "prop", r.Elements(D + "propstat")
                .Where(s => s.Element(D + "status")?.Value.Contains(" 200 ", StringComparison.Ordinal) == true)
                .SelectMany(s => s.Elements(D + "prop").Elements())))).ToList();
        return (list, reply.At);
    }

    private readonly record struct Reply(HttpStatusCode Status, string Body, string? Etag, Uri At)
    {
        public bool IsSuccess => (int)Status is >= 200 and < 300;
    }

    /// 跳转自己跟，每一跳都重新过一遍 Check，验证信息不会跟着跑到别处。
    private async Task<Reply> SendAsync(string method, Uri url, string? body, CancellationToken stop, params (string Name, string Value)[] headers)
    {
        for (var hop = 0; hop < 5; hop++)
        {
            Check(method, url);
            using var request = new HttpRequestMessage(new HttpMethod(method), url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{account}:{password}")));
            foreach (var (name, value) in headers) request.Headers.TryAddWithoutValidation(name, value);
            if (body is not null)
                request.Content = new StringContent(body, Encoding.UTF8, method == "PUT" ? "text/calendar" : "application/xml");
            try
            {
                using var response = await http.SendAsync(request, stop);
                if ((int)response.StatusCode is 301 or 302 or 307 or 308 && response.Headers.Location is { } next)
                {
                    url = new Uri(url, next);
                    continue;
                }
                if (response.StatusCode == HttpStatusCode.Unauthorized) throw new SyncException(SyncTrouble.BadPassword);
                return new(response.StatusCode, await response.Content.ReadAsStringAsync(stop),
                    response.Headers.TryGetValues("ETag", out var tags) ? tags.First() : null, url);
            }
            catch (HttpRequestException) { throw new SyncException(SyncTrouble.Offline); }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new SyncException(SyncTrouble.Server); }
        }
        throw new SyncException(SyncTrouble.Server);
    }

    private void Check(string method, Uri url)
    {
        if (!IsApple(url)) throw new SyncException(SyncTrouble.Server);
        var isAllowed = method switch
        {
            "PROPFIND" or "REPORT" or "GET" => true,
            "PUT" or "DELETE" => Writable is not null && IsInside(url, Writable),
            "MKCALENDAR" => url == creating,
            _ => false,
        };
        if (!isAllowed) throw new InvalidOperationException("这里不许写");
    }

    private static bool IsApple(Uri url) => url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort && url.UserInfo.Length == 0
        && new[] { "icloud.com", "icloud.com.cn" }.Any(d => url.Host == d || url.Host.EndsWith("." + d, StringComparison.Ordinal));

    /// 正好是这个日历下面的一个 .ics。日历本身、隔壁日历、拐出去的写法都不算。
    internal static bool IsInside(Uri url, Uri calendar)
    {
        var folder = calendar.AbsolutePath.TrimEnd('/') + "/";
        if (!url.AbsolutePath.StartsWith(folder, StringComparison.Ordinal) || url.Query.Length > 0) return false;
        var name = Uri.UnescapeDataString(url.AbsolutePath[folder.Length..]);
        return name.EndsWith(".ics", StringComparison.Ordinal) && name.IndexOfAny(['/', '\\']) < 0 && !name.Contains("..", StringComparison.Ordinal);
    }

    public void Dispose() => http.Dispose();
}
