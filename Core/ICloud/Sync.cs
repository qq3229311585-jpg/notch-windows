namespace Notch.Core;

/// 本机说了算，iCloud 是另一份。一轮：读选中的日历 → 传本机的改动 → 读别的日历。
/// 跟界面在同一个线程上用：里面的 await 之后直接改 Agenda，不加锁。
public sealed class CalendarSync(
    Agenda agenda, Func<string?> password, Action<string?> keepPassword,
    Func<Settings> settings, Action<Settings> save, HttpMessageHandler? handler = null)
{
    public const string NewCalendarName = "测试";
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
    public DavCalendar? Chosen => Calendars.FirstOrDefault(c => c.Path == settings().Calendar && c.CanWrite);

    /// 用户嘴里说的是哪个日历。对不上、好几个都像、不能写的，都是 null。
    public DavCalendar? Named(string name)
    {
        static string Plain(string s) => s.Trim().Replace("日历", "").Replace(" ", "").ToLowerInvariant();
        var said = Plain(name);
        if (said.Length == 0) return null;
        var able = Calendars.Where(c => c.CanWrite).ToList();
        var same = able.Where(c => Plain(c.Name) == said).ToList();
        if (same.Count == 0) same = able.Where(c => Plain(c.Name) is { Length: > 0 } n && (n.Contains(said) || said.Contains(n))).ToList();
        return same.Count == 1 ? same[0] : null;
    }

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
        Trouble = null;
        await RunAsync();
        return null;
    }

    public void Disconnect()
    {
        Halt();
        keepPassword(null);
        save(settings() with { Account = null, Calendar = null, SkippedCalendars = null });
        foreach (var e in agenda.All.Where(e => e.IsReadOnly).ToList()) agenda.Keep(e.Id, null);
        // 没存上也算断开了，下次存别的时候会一起存。
        try { agenda.Commit(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"断开时没存上：{e.Message}"); }
        (Calendars, home, Trouble) = ([], null, null);
        Changed?.Invoke();
    }

    /// 选记到哪个日历。还没过去的搬过去：先从原来的日历里拿走，再传到新的，不然手机上就成两份了。
    public async Task ChooseAsync(string path)
    {
        Halt();
        var old = Chosen;
        var left = new List<(string Href, string Etag)>();
        var open = agenda.Open(DateTime.Now).Select(e => e.Id).ToHashSet();
        foreach (var e in agenda.All.ToList())
        {
            if (e.IsReadOnly) { if (e.Calendar == path) agenda.Keep(e.Id, null); continue; }
            if (e.Href is not null && IsUnder(e.Href, path)) continue;
            // 点名记到别处的不跟着搬。那个日历没了，才当成没点过名。
            if (e.Into is { } into && into != path && Calendars.Any(c => c.CanWrite && c.Path == into)) continue;
            agenda.Keep(e.Id, null);
            // 手机上建的留在原来的日历里，不替用户搬。
            if (e.IsDeleted || e is { IsFromPhone: true, IsDirty: false, Href: not null }) continue;
            if (!e.IsFromPhone && open.Contains(e.Id) && e is { Href: { } href, Etag: { } etag }) left.Add((href, etag));
            // 别的日历里已经有这个编号的，iCloud 不让再用，换一个。
            var id = e.Href is null ? e.Id : Guid.NewGuid().ToString("N");
            agenda.Keep(id, e with { Id = id, Href = null, Etag = null, IsDirty = open.Contains(e.Id), IsFromPhone = false, Into = null });
        }
        agenda.Commit();
        save(settings() with { Calendar = path });
        if (old is not null && old.Path != path) await LeaveAsync(old, left);
        await RunAsync();
    }

    /// 从刚才选着的那个日历里，把自己传上去的拿走。没拿成就留在那，手机上改过的也留着。
    private async Task LeaveAsync(DavCalendar calendar, IReadOnlyList<(string Href, string Etag)> mine)
    {
        if (settings().Account is not { } account || password() is not { } secret) return;
        var token = stop.Token;
        using var dav = new Dav(account, secret, handler) { Writable = calendar.Url };
        try
        {
            foreach (var (href, etag) in mine.Where(m => IsUnder(m.Href, calendar.Path)))
                await dav.DeleteAsync(new Uri(calendar.Url, href), etag, token);
        }
        catch (Exception e) when (e is SyncException or OperationCanceledException) { }
    }

    /// 新建「测试」并选上它。
    public async Task<SyncTrouble?> CreateAsync()
    {
        if (home is null || settings().Account is not { } account || password() is not { } secret) return SyncTrouble.Server;
        Halt();
        try
        {
            using var dav = new Dav(account, secret, handler);
            var had = Calendars.Select(c => c.Path).ToHashSet();
            await dav.CreateCalendarAsync(home, NewCalendarName, stop.Token);
            Calendars = await dav.ListAsync(home, stop.Token);
            if (Calendars.FirstOrDefault(c => !had.Contains(c.Path) && c.Name == NewCalendarName) is not { } made) return SyncTrouble.Server;
            await ChooseAsync(made.Path);
            return null;
        }
        catch (SyncException e) { return e.Trouble; }
        // 建的时候用户点了别的，就算了。
        catch (OperationCanceledException) { return null; }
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
        var chosen = Chosen;
        dav.Writable = chosen?.Url;
        // 一件、一个日历出错，别的照做，最后再报。
        var isStuck = false;
        if (chosen is not null)
        {
            isStuck |= !await Alone(PullAsync(dav, chosen, Role.Chosen, token));
            isStuck |= !await PushAsync(dav, chosen, token);
        }
        // 用户点名记过事的日历。那里面只碰我们自己记的，别的照旧只读。没选过记到哪就先不传。
        var named = chosen is null ? [] : Calendars.Where(c => c != chosen && c.CanWrite
            && agenda.All.Any(e => !e.IsReadOnly && e.Into == c.Path)).ToList();
        foreach (var calendar in named)
        {
            dav.Writable = calendar.Url;
            isStuck |= !await Alone(PullAsync(dav, calendar, Role.Named, token));
            isStuck |= !await PushAsync(dav, calendar, token);
        }
        dav.Writable = null;
        var others = Calendars.Where(c => c != chosen && !named.Contains(c) && settings().SkippedCalendars?.Contains(c.Path) != true).ToList();
        foreach (var calendar in others) isStuck |= !await Alone(PullAsync(dav, calendar, Role.Other, token));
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

    /// 设置里选的、用户点名记过事的、只是看看的。
    private enum Role { Chosen, Named, Other }

    private async Task PullAsync(Dav dav, DavCalendar calendar, Role role, CancellationToken token)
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
        if (role != Role.Other)
        {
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
        }
        // 点名记过、但设置里关掉提醒的，里面别的事照样不看。
        Replace(calendar.Path, settings().SkippedCalendars?.Contains(calendar.Path) == true ? [] : instances);
        seen[calendar.Path] = (calendar.Tag, today);

        void Take(string path, string etag, string text)
        {
            Ics.Item? item;
            // 别人写的怪东西读不了就跳过，不当成删了。
            try { item = Ics.Read(text, from, to); }
            catch (Exception) { return; }
            if (item is null) return;
            var isMine = role == Role.Chosen || (role == Role.Named && agenda.All.Any(e => !e.IsReadOnly && e.Into == calendar.Path
                && (e.Id == item.Uid || (e.Href is not null && Plain(e.Href) == Plain(path)))));
            if (!isMine)
            {
                // 我们自己写的（换日历以前留下的），本机已经有了，不提醒两遍。
                if (item.Times.Any(e => e.IsFromPhone)) See(path, item);
                return;
            }
            var local = agenda.All.FirstOrDefault(e => !e.IsReadOnly && e.Href is not null && Plain(e.Href) == Plain(path))
                ?? (agenda.Raw(item.Uid) is { IsReadOnly: false } same ? same : null)
                // 换日历以前传过的，编号换了，还是那一件。
                ?? (item is { IsOurs: true, Simple: { } was } ? agenda.All.FirstOrDefault(e => e is { IsReadOnly: false, IsDeleted: false, Href: null }
                    && (e.Title, e.Start, e.Kind) == (was.Title, was.Start, was.Kind)) : null);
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
            var next = remote with { Id = local?.Id ?? item.Uid, Href = path, Etag = etag, Into = local?.Into };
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

    private async Task<bool> PushAsync(Dav dav, DavCalendar calendar, CancellationToken token)
    {
        var isAllDone = true;
        foreach (var id in agenda.All.Where(e => e is { IsDirty: true, IsReadOnly: false }
            && (e.Into == calendar.Path || (e.Into is null && calendar.Path == settings().Calendar))).Select(e => e.Id).ToList())
        {
            token.ThrowIfCancellationRequested();
            if (agenda.Raw(id) is not { IsDirty: true } e) continue;
            isAllDone &= await Alone(e.IsDeleted ? RemoveAsync(dav, calendar, e, token) : UploadAsync(dav, calendar, e, token));
        }
        return isAllDone;
    }

    private async Task UploadAsync(Dav dav, DavCalendar calendar, Event e, CancellationToken token)
    {
        if (e.Href is null)
        {
            // 地址先记下：传到一半被删掉，也知道要去删哪个。
            e = e with { Href = calendar.Path.TrimEnd('/') + "/" + Uri.EscapeDataString(e.Id) + ".ics", Etag = null };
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
