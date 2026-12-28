using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

/// 假的 iCloud，照开源客户端记下的脾气来：账户在 pNN 主机上、地址带百分号、
/// 别处用过的编号不让再用、有时 PUT 不给 ETag、没有的属性放在 404 那组里。
public sealed class FakeCloud : HttpMessageHandler
{
    public const string Password = "abcd-efgh-ijkl-mnop", Home = "/123/calendars/", Partition = "https://p42-caldav.icloud.com";

    public sealed class Box(string name)
    {
        public string Name = name;
        public string Color = "#1BADF8FF";
        public bool CanWrite = true;
        public string Component = "VEVENT";
        public int Version = 1;
        public readonly Dictionary<string, (string Text, int Etag)> Items = [];
    }

    public readonly Dictionary<string, Box> Boxes = new() { [Home + "home/"] = new("家庭"), [Home + "work/"] = new("工作") };
    public readonly List<(string Method, Uri Url, bool HasAuth)> Log = [];
    public bool IsOffline, IsSilent;
    /// 下一个请求先改道到这里。
    public string? RedirectTo;
    /// 处理某个请求以前先插一脚，模拟手机或界面同时在动。
    public Action<string, string>? Before;
    /// 这样的内容怎么传都不收。
    public Func<string, bool>? Refused;
    private int etags;

    public void Phone(string box, string file, string ics)
    {
        Boxes[Home + box + "/"].Items[file] = (ics, ++etags);
        Boxes[Home + box + "/"].Version++;
    }

    public void PhoneDelete(string box, string file)
    {
        Boxes[Home + box + "/"].Items.Remove(file);
        Boxes[Home + box + "/"].Version++;
    }

    public IReadOnlyDictionary<string, (string Text, int Etag)> Files(string box) => Boxes[Home + box + "/"].Items;
    public int Count(string method) => Log.Count(l => l.Method == method);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
    {
        var (method, url) = (request.Method.Method, request.RequestUri!);
        Log.Add((method, url, request.Headers.Authorization is not null));
        if (IsOffline) throw new HttpRequestException("offline");
        if (RedirectTo is { } to)
        {
            RedirectTo = null;
            var moved = new HttpResponseMessage(HttpStatusCode.TemporaryRedirect);
            moved.Headers.Location = new Uri(to, UriKind.RelativeOrAbsolute);
            return moved;
        }
        var expected = Convert.ToBase64String(Encoding.UTF8.GetBytes($"example@icloud.com:{Password}"));
        if (request.Headers.Authorization?.Parameter != expected)
        {
            var who = Encoding.UTF8.GetString(Convert.FromBase64String(request.Headers.Authorization?.Parameter ?? "")).Split(':')[0];
            return new(who == "example@icloud.com" ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden);
        }
        var path = Uri.UnescapeDataString(url.AbsolutePath);
        Before?.Invoke(method, path);
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(stop);
        var depth = request.Headers.TryGetValues("Depth", out var d) ? d.First() : null;
        var folder = path[..(path.LastIndexOf('/') + 1)];
        var file = path[folder.Length..];
        switch (method)
        {
            case "PROPFIND" when path == "/":
                return depth != "0" ? new(HttpStatusCode.BadRequest)
                    : Multi(Answer("/", "<current-user-principal><href>/123/principal/</href></current-user-principal>"));
            case "PROPFIND" when path == "/123/principal/":
                return depth != "0" ? new(HttpStatusCode.BadRequest)
                    : Multi(Answer(path, $"<c:calendar-home-set><href>{Partition}:443{Home}</href></c:calendar-home-set>"));
            case "PROPFIND" when path == Home:
                return Multi([Answer(Home, "<resourcetype><collection/></resourcetype>"), .. Boxes.Select(b => Answer(b.Key,
                    $"<resourcetype><collection/><c:calendar/></resourcetype><displayname>{b.Value.Name}</displayname>"
                    + $"<a:calendar-color>{b.Value.Color}</a:calendar-color><s:getctag>\"c{b.Value.Version}\"</s:getctag>"
                    + $"<c:supported-calendar-component-set><c:comp name=\"{b.Value.Component}\"/></c:supported-calendar-component-set>"
                    + "<current-user-privilege-set><privilege><read/></privilege>"
                    + (b.Value.CanWrite ? "<privilege><write/></privilege>" : "") + "</current-user-privilege-set>"))]);
            case "REPORT":
                return !Boxes.TryGetValue(path, out var found) ? new(HttpStatusCode.NotFound)
                    : Multi([.. found.Items.Select(i => Answer(Escape(path + i.Key),
                        $"<getetag>\"{i.Value.Etag}\"</getetag><c:calendar-data>{new XText(i.Value.Text)}</c:calendar-data>"))]);
            case "MKCALENDAR":
                Boxes[path] = new(XDocument.Parse(body).Descendants("{DAV:}displayname").First().Value);
                return new(HttpStatusCode.Created);
        }
        if (!Boxes.TryGetValue(folder, out var box)) return new(HttpStatusCode.NotFound);
        var has = box.Items.TryGetValue(file, out var item);
        var match = request.Headers.TryGetValues("If-Match", out var m) ? m.First() : null;
        if (method == "GET")
        {
            if (!has) return new(HttpStatusCode.NotFound);
            var reply = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(item.Text) };
            reply.Headers.TryAddWithoutValidation("ETag", $"\"{item.Etag}\"");
            return reply;
        }
        if (!box.CanWrite) return new(HttpStatusCode.Forbidden);
        if (method == "DELETE")
        {
            if (!has) return new(HttpStatusCode.NotFound);
            if (match != $"\"{item.Etag}\"") return new(HttpStatusCode.PreconditionFailed);
            box.Items.Remove(file);
            box.Version++;
            return new(HttpStatusCode.NoContent);
        }
        // RFC 5545：属性要写在闹钟前面。
        if (body.Split("BEGIN:VEVENT").Skip(1).Any(v => Regex.IsMatch(v.Split("END:VEVENT")[0], "END:VALARM\r?\n(?!BEGIN:VALARM|$)")))
            return new(HttpStatusCode.Forbidden);
        if (Refused?.Invoke(body) == true) return new(HttpStatusCode.Forbidden);
        var isCreate = request.Headers.Contains("If-None-Match");
        if (isCreate ? has : !has || match != $"\"{item.Etag}\"") return new(HttpStatusCode.PreconditionFailed);
        static string Uid(string ics) => Regex.Match(ics, "^UID:(.*?)\r?$", RegexOptions.Multiline).Groups[1].Value;
        if (Boxes.Any(b => b.Value.Items.Any(i => (b.Value != box || i.Key != file) && Uid(i.Value.Text) == Uid(body))))
            return new(HttpStatusCode.PreconditionFailed);
        box.Items[file] = (body, ++etags);
        box.Version++;
        var done = new HttpResponseMessage(has ? HttpStatusCode.NoContent : HttpStatusCode.Created);
        if (!IsSilent) done.Headers.TryAddWithoutValidation("ETag", $"\"{etags}\"");
        return done;
    }

    private static string Escape(string path) => string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    private static string Answer(string href, string props) =>
        $"<response><href>{href}</href><propstat><prop>{props}</prop><status>HTTP/1.1 200 OK</status></propstat>"
        + "<propstat><prop><s:nothing/></prop><status>HTTP/1.1 404 Not Found</status></propstat></response>";

    private static HttpResponseMessage Multi(params string[] responses) => new(HttpStatusCode.MultiStatus)
    {
        Content = new StringContent("<?xml version=\"1.0\" encoding=\"UTF-8\"?><multistatus xmlns=\"DAV:\" xmlns:c=\"urn:ietf:params:xml:ns:caldav\""
            + " xmlns:a=\"http://apple.com/ns/ical/\" xmlns:s=\"http://calendarserver.org/ns/\">" + string.Concat(responses) + "</multistatus>"),
    };
}
