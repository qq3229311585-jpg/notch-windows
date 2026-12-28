namespace Notch.Core;

/// 本机说了算，iCloud 是另一份。一轮：每个日历都读一遍 → 传本机的改动，放进 AI 分好的日历，没有就建。
/// 只写、只删软件自己记的那几件，手机上原有的事只看不动。
/// 跟界面在同一个线程上用：里面的 await 之后直接改 Agenda，不加锁。
public sealed class CalendarSync(
    Agenda agenda, Func<string?> password, Action<string?> keepPassword,
    Func<Settings> settings, Action<Settings> save, HttpMessageHandler? handler = null)
{
    /// 拿不准放哪的都在这。
    public const string Fallback = "生活";
    private static readonly TimeSpan Past = TimeSpan.FromDays(31), Ahead = TimeSpan.FromDays(180);

    private readonly HttpMessageHandler handler = handler
        ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(8) };
    /// 每个日历上次读到的样子。过了一天也重读，因为读的那段时间往后挪了。
    private readonly Dictionary<string, (string Tag, DateTime Day)> seen = [];
    private CancellationTokenSource stop = new();
    private Task running = Task.CompletedTask;
    private Uri? home;
    private bool isWanted;

    /// 数据或者状态可能变了：提醒要重新算，设置窗口要重画。
    public event Action? Changed;
    public IReadOnlyList<DavCalendar> Calendars { get; private set; } = [];
    /// 上一轮出的错，好了就是 null。
    public SyncTrouble? Trouble { get; private set; }
    /// 能往里记的日历叫什么，说话时给 AI 挑。
    public IReadOnlyList<string> Names => [.. Calendars.Where(c => c.CanWrite).Select(c => c.Name).Distinct()];

    /// 已经有这个日历了。
    public bool Has(string name) => Seat(name) is not null;

    /// 本机改了、每 3 分钟、清单打开时叫一下。同时只跑一轮，跑着时又叫就再补一轮。
    public Task RunAsync()
    {
        // 密码失效了就别一直撞，等用户重新填。
        if (Trouble == SyncTrouble.BadPassword) return Task.CompletedTask;
        isWanted = true;
        return running.IsCompleted ? running = LoopAsync() : running;
    }

    private async Task LoopAsync()
    {
        while (isWanted)
        {
            isWanted = false;
            var token = stop.Token;
            try
            {
                await RoundAsync(token);
                Trouble = null;
            }
            catch (OperationCanceledException) { continue; }
            // 中途换了日历、断开了，这一轮出什么错都不算数。
            catch (Exception) when (token.IsCancellationRequested) { continue; }
            catch (SyncException e) { Trouble = e.Trouble; }
            // 存不上、读到怪东西：不能让它带着软件一起倒。
            catch (Exception) { Trouble = SyncTrouble.Server; }
            Changed?.Invoke();
        }
    }

    /// 连上了返回 null，账户和密码记下来；不行就什么都不记。
    public async Task<SyncTrouble?> ConnectAsync(string account, string secret)
    {
        Halt();
        try
        {
            using var dav = new Dav(account, secret, handler);
            var found = await dav.FindHomeAsync(stop.Token);
            Calendars = await dav.ListAsync(found, stop.Token);
            home = found;
        }
        catch (SyncException e) { return e.Trouble; }
        catch (OperationCanceledException) { return null; }
        keepPassword(secret);
        save(settings() with { Account = account });
        Adopt();
        Trouble = null;
        await RunAsync();
        return null;
    }

    public void Disconnect()
    {
        Halt();
        keepPassword(null);
        save(settings() with { Account = null, SkippedCalendars = null });
        foreach (var e in agenda.All.Where(e => e.IsReadOnly).ToList()) agenda.Keep(e.Id, null);
        // 没存上也算断开了，下次存别的时候会一起存。
        try { agenda.Commit(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"断开时没存上：{e.Message}"); }
        (Calendars, home, Trouble) = ([], null, null);
        Changed?.Invoke();
    }

    /// 刚连上：没连的时候记的、在这个账户里找不着地方的，还没过去的都等着传。
    private void Adopt()
    {
        var open = agenda.Open(DateTime.Now).Select(e => e.Id).ToHashSet();
        foreach (var e in agenda.All.Where(e => !e.IsReadOnly && Where(e) is null).ToList())
        {
            agenda.Keep(e.Id, null);
            if (e.IsDeleted) continue;
            // 传过的换一个编号，别处用过的 iCloud 不让再用。
            var id = e.Href is null ? e.Id : Guid.NewGuid().ToString("N");
            agenda.Keep(id, e with { Id = id, Href = null, Etag = null, IsDirty = open.Contains(e.Id) && !e.IsFromPhone });
        }
        agenda.Commit();
    }

    /// 传上去的那份现在在哪个日历里。
    private DavCalendar? Where(Event e) => e.Href is { } href ? Calendars.FirstOrDefault(c => IsUnder(href, c.Path)) : null;

    /// 这个名字该放进哪个日历。意思一样的先用已有的，真没有才建一个。
    private async Task<DavCalendar?> SeatAsync(Dav dav, string? box, CancellationToken token)
    {
        var name = string.IsNullOrWhiteSpace(box) ? Fallback : box;
        if (Seat(name) is { } found) return found;
        // 有这个日历，但只能看不能写。
        if (Calendars.Any(c => Bare(c.Name) == Bare(name))) name = Fallback;
        if (Seat(name) is { } life) return life;
        await dav.CreateCalendarAsync(home!, name, token);
        Calendars = await dav.ListAsync(home!, token);
        token.ThrowIfCancellationRequested();
        return Seat(name);
    }

    private static string Bare(string name) => name.Replace("日历", "").Replace(" ", "").ToLowerInvariant();

    private DavCalendar? Seat(string wanted)
    {
        var able = Calendars.Where(c => c.CanWrite).ToList();
        if (able.FirstOrDefault(c => Bare(c.Name) == Bare(wanted)) is { } same) return same;
        // 说的是「工作会议」，已经有「工作」。
        return able.Where(c => Bare(c.Name).Length >= 2 && Bare(wanted).Contains(Bare(c.Name))).ToList() is [var near] ? near : null;
    }

    /// 要不要提醒某个别的日历里的事。
    public Task Listen(string path, bool isOn)
    {
        Halt();
        string[] skipped = [.. (settings().SkippedCalendars ?? []).Where(p => p != path), .. isOn ? Array.Empty<string>() : [path]];
        save(settings() with { SkippedCalendars = skipped.Length > 0 ? skipped : null });
        seen.Remove(path);
        if (!isOn) Replace(path, []);
        Changed?.Invoke();
        return RunAsync();
    }

    /// 正跑着的那一轮作废。
    private void Halt()
    {
        stop.Cancel();
        stop = new();
        seen.Clear();
    }

    private async Task RoundAsync(CancellationToken token)
    {
        if (settings().Account is not { } account || password() is not { } secret) return;
        using var dav = new Dav(account, secret, handler);
        home ??= await dav.FindHomeAsync(token);
        Calendars = await dav.ListAsync(home, token);
        token.ThrowIfCancellationRequested();
        // 一件、一个日历出错，别的照做，最后再报。
        var isStuck = false;
        foreach (var calendar in Calendars.ToList())
            // 关掉提醒的日历，里面有我们记的才看。
            if (settings().SkippedCalendars?.Contains(calendar.Path) != true || agenda.All.Any(e => !e.IsReadOnly && Where(e) == calendar))
                isStuck |= !await Alone(PullAsync(dav, calendar, token));
        // 日历在手机上删了：本机这份留着，不再往上传。一个日历都没读到多半是出了错，不能当真。
        if (Calendars.Count > 0)
            foreach (var e in agenda.All.Where(e => e is { IsReadOnly: false, Href: not null } && Where(e) is null).ToList())
                agenda.Keep(e.Id, e.IsDeleted ? null : e with { Href = null, Etag = null, IsDirty = false });
        isStuck |= !await PushAsync(dav, token);
        // 那边已经删掉的日历。
        foreach (var path in agenda.All.Where(e => e.IsReadOnly).Select(e => e.Calendar!).Distinct().ToList())
            if (Calendars.All(c => c.Path != path)) Replace(path, []);
        if (isStuck) throw new SyncException(SyncTrouble.Server);
    }

    /// false 是只有这一个没办成。密码不对、没网、这一轮作废，往外抛。
    private static async Task<bool> Alone(Task work)
    {
        try { await work; return true; }
        catch (Exception e) when (e is not (OperationCanceledException or SyncException { Trouble: not SyncTrouble.Server }))
        {
            return false;
        }
    }

    private async Task PullAsync(Dav dav, DavCalendar calendar, CancellationToken token)
    {
        var today = DateTime.Today;
        if (calendar.Tag.Length > 0 && seen.GetValueOrDefault(calendar.Path) == (calendar.Tag, today)) return;
        DateTime from = today - Past, to = today + Ahead;
        var found = await dav.QueryAsync(calendar.Url, from, to, token);
        token.ThrowIfCancellationRequested();
        var instances = new List<Event>();
        var present = new HashSet<string>();
        foreach (var (url, etag, text) in found)
        {
            present.Add(Plain(url.AbsolutePath));
            Take(url.AbsolutePath, etag, text);
        }
        // 查不到不一定是删了，也可能挪到了这段时间外面，一件一件问清楚。
        var missing = agenda.All.Where(e => e is { IsReadOnly: false, IsDirty: false, Href: not null }
            && IsUnder(e.Href, calendar.Path) && !present.Contains(Plain(e.Href))
            && (e.Repeat != Repeat.None || (e.Start >= from && e.Start < to) || e is { Kind: Kind.Todo, IsDone: false })).ToList();
        foreach (var e in missing)
        {
            var now = await dav.GetAsync(new Uri(calendar.Url, e.Href!), token);
            token.ThrowIfCancellationRequested();
            if (now is { } there) Take(e.Href!, there.Etag, there.Text);
            else if (agenda.Raw(e.Id) == e) agenda.Keep(e.Id, null);
        }
        // 关掉提醒的，里面别的事不看。
        Replace(calendar.Path, settings().SkippedCalendars?.Contains(calendar.Path) == true ? [] : instances);
        seen[calendar.Path] = (calendar.Tag, today);

        void Take(string path, string etag, string text)
        {
            Ics.Item? item;
            // 别人写的怪东西读不了就跳过，不当成删了。
            try { item = Ics.Read(text, from, to); }
            catch (Exception) { return; }
            if (item is null) return;
            var local = agenda.All.FirstOrDefault(e => !e.IsReadOnly && e.Href is not null && Plain(e.Href) == Plain(path))
                ?? (agenda.Raw(item.Uid) is { IsReadOnly: false } same ? same : null)
                // 编号换过，还是那一件。
                ?? (item is { IsOurs: true, Simple: { } was } ? agenda.All.FirstOrDefault(e => e is { IsReadOnly: false, IsDeleted: false, Href: null }
                    && (e.Title, e.Start, e.Kind) == (was.Title, was.Start, was.Kind)) : null);
            // 以前的版本会把手机上建的也当成能改的，现在都只看不动。
            if (local is { IsFromPhone: true, IsDirty: false })
            {
                agenda.Keep(local.Id, null);
                local = null;
            }
            if (local is null && (!item.IsOurs || item.IsFromPhone)) { See(path, item); return; }
            if (local is { IsDirty: true })
            {
                if (local.Href is null || Plain(local.Href) != Plain(path)) agenda.Keep(local.Id, local with { Href = path });
                return;
            }
            if (item.Simple is not { } remote)
            {
                if (local is not null) agenda.Keep(local.Id, null);
                See(path, item);
                return;
            }
            var next = remote with { Id = local?.Id ?? item.Uid, Href = path, Etag = etag, Box = calendar.Name, IsFromPhone = false };
            if (local is not null)
            {
                // 那边没带我们的记号，不代表这些没了。
                if (!item.IsOurs)
                    next = next with
                    {
                        Kind = local.Kind, Approx = local.Approx, IsDone = local.IsDone,
                        IsShelved = local.IsShelved, DoneUntil = local.DoneUntil,
                    };
                // 做完和放着的不带闹钟，提前几分钟只有本机记得。
                if ((next.IsDone || next.IsShelved) && next.Alerts is null) next = next with { Alerts = local.Alerts };
                // 手机上改了时间，就是又要管了。
                if (next.Start != local.Start && (next.IsDone || next.IsShelved))
                    next = next with { IsDone = false, IsShelved = false, DoneUntil = null, IsDirty = true };
            }
            agenda.Keep(next.Id, next);
        }

        void See(string path, Ics.Item item) => instances.AddRange(item.Times.Select(e => e with
        {
            Id = $"{path}#{e.Start:yyyyMMddHHmm}", Kind = Kind.Event, IsReadOnly = true, Calendar = calendar.Path,
        }));
    }

    /// 这个日历里只读的事整批换掉。跟本机自己记的一模一样的不要。
    private void Replace(string path, IReadOnlyList<Event> fresh)
    {
        var own = agenda.All.Where(e => !e.IsReadOnly && !e.IsDeleted).Select(e => (e.Title, e.Start)).ToHashSet();
        var next = fresh.Where(e => !own.Contains((e.Title, e.Start))).DistinctBy(e => e.Id).ToDictionary(e => e.Id);
        foreach (var e in agenda.All.Where(e => e.IsReadOnly && e.Calendar == path && !next.ContainsKey(e.Id)).ToList())
            agenda.Keep(e.Id, null);
        foreach (var e in next.Values) agenda.Keep(e.Id, e);
        agenda.Commit();
    }

    private async Task<bool> PushAsync(Dav dav, CancellationToken token)
    {
        var isAllDone = true;
        foreach (var id in agenda.All.Where(e => e is { IsDirty: true, IsReadOnly: false }).Select(e => e.Id).ToList())
        {
            token.ThrowIfCancellationRequested();
            isAllDone &= await Alone(SendAsync(dav, id, token));
        }
        return isAllDone;
    }

    private async Task SendAsync(Dav dav, string id, CancellationToken token)
    {
        if (agenda.Raw(id) is not { IsDirty: true } e) return;
        if (e is { MoveTo: { } wanted, IsDeleted: false } && Where(e) is { } from)
        {
            var next = await SeatAsync(dav, wanted, token);
            if (agenda.Raw(id) is not { IsDeleted: false } still) return;
            if (next is null || next == from) agenda.Keep(id, e = still with { MoveTo = null, Box = from.Name });
            else
            {
                // 换个编号当成新的传过去，原来那份记着去删。
                var moved = still with { Id = Guid.NewGuid().ToString("N"), Href = null, Etag = null, MoveTo = null, Box = next.Name };
                agenda.Keep(id, still with { IsDeleted = true, MoveTo = null });
                agenda.Keep(moved.Id, moved);
                agenda.Commit();
                await SendAsync(dav, moved.Id, token);
                e = agenda.Raw(id);
                if (e is null) return;
            }
        }
        var calendar = e.Href is null ? await SeatAsync(dav, e.Box, token) : Where(e);
        if (calendar is not { CanWrite: true }) return;
        // 建日历的时候又改了、删了，用最新的。
        if (agenda.Raw(id) is not { IsDirty: true } latest) return;
        dav.Writable = calendar.Url;
        try { await (latest.IsDeleted ? RemoveAsync(dav, calendar, latest, token) : UploadAsync(dav, calendar, latest, token)); }
        finally { dav.Writable = null; }
    }

    private async Task UploadAsync(Dav dav, DavCalendar calendar, Event e, CancellationToken token)
    {
        if (e.Href is null)
        {
            // 地址先记下：传到一半被删掉，也知道要去删哪个。
            e = e with { Href = calendar.Path.TrimEnd('/') + "/" + Uri.EscapeDataString(e.Id) + ".ics", Etag = null, Box = calendar.Name };
            agenda.Keep(e.Id, e);
            agenda.Commit();
        }
        if (!IsUnder(e.Href, calendar.Path)) return;
        var url = new Uri(calendar.Url, e.Href);
        // 412 就重新读一遍，把本机的改动放上去再试一次。
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var old = e.Etag is null && attempt == 0 ? null : await dav.GetAsync(url, token);
            var (isDone, etag) = await dav.PutAsync(url, Ics.Write(e, old?.Text), old?.Etag, token);
            if (!isDone) continue;
            etag ??= (await dav.GetAsync(url, token))?.Etag;
            // 传的时候本机又改了、删了，就还是没传完。
            if (agenda.Raw(e.Id) is { } now) agenda.Keep(e.Id, now with { Etag = etag, IsDirty = now != e });
            agenda.Commit();
            return;
        }
        throw new SyncException(SyncTrouble.Server);
    }

    private async Task RemoveAsync(Dav dav, DavCalendar calendar, Event e, CancellationToken token)
    {
        if (e.Href is null || !IsUnder(e.Href, calendar.Path)) return;
        var url = new Uri(calendar.Url, e.Href);
        var etag = e.Etag;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            etag ??= (await dav.GetAsync(url, token))?.Etag;
            if (etag is not null && !await dav.DeleteAsync(url, etag, token)) { etag = null; continue; }
            // 删的时候用户点了撤销，就当新的再传一次。
            if (agenda.Raw(e.Id) is { } now) agenda.Keep(e.Id, now.IsDeleted ? null : now with { Etag = null });
            agenda.Commit();
            return;
        }
        throw new SyncException(SyncTrouble.Server);
    }

    private static string Plain(string path) => Uri.UnescapeDataString(path);

    private static bool IsUnder(string href, string calendar) =>
        Plain(href).StartsWith(Plain(calendar).TrimEnd('/') + "/", StringComparison.Ordinal);
}
