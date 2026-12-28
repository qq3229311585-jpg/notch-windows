using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Notch.Core;
using Notch.Platform;

namespace Notch;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // 取日志不用开软件，已经开着的也不打扰。
        if (args is ["--log", .. var asked]) { Console.WriteLine(Log.Extract(asked)); return; }
#if WINDOWS
        Log.Start(Log.File);
#if TRIAL
        Log.IsDetailed = true;
#endif
        WindowsAlive.Wait(args);
        if (!WindowsSetup.Settle(args) || !WindowsOnce.Claim()) return;
        WindowsAlive.Watch();
        Console.Error.WriteLine($"打开了，{NotchApp.Version}，Windows {Environment.OSVersion.Version}，在 {Path.GetDirectoryName(Environment.ProcessPath)}");
#endif
        AppBuilder.Configure<NotchApp>()
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions { ShowInDock = false, DisableDefaultApplicationMenuItems = true })
            .StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }
}

public sealed class NotchApp : Application
{
    /// 这么久没碰键盘鼠标，也没在放东西，就当人不在。
    private static readonly TimeSpan Away = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan Dwell = TimeSpan.FromMilliseconds(400);

    public NotchApp() => Name = "Notch";

    /// 写在 App.csproj 里，设置最底下看得到。
    public static string Version { get; } = "版本 " + typeof(NotchApp).Assembly.GetName().Version!.ToString(2)
#if TRIAL
        + " 测试版"
#endif
        ;

    private Settings settings = new();
    private ReminderQueue queue = null!;
    /// 推迟到几点、弹过几次，重开以后接着算。
    private static readonly string QueueFile = Path.Combine(Store.Folder, "queue.json");
    private IDesktop desktop = null!;
    private NotchWindow window = null!;
#if WINDOWS
    private readonly IMediaWatcher watcher = new WindowsMedia();
#else
    private readonly IMediaWatcher watcher = new MacMedia();
#endif
    private MediaSession? media;
    /// 系统没报播放信息，但听得出在放的那个软件。
    private MediaSession? noisy = null;
#if WINDOWS
    private WindowsEars? ears;
#endif
    /// 该给药丸看的那一份：有正经播放信息的优先。
    private MediaSession? OnShow => media is { IsPlaying: true } ? media : noisy ?? media;
    private DuePage? due;
    private ConfirmPage? confirm;
    /// 鼠标停出来的那一页：清单或者播放器。
    private TodayPage? list;
    private PlayerPage? player;
    private readonly Pill pill = new();
    private DispatcherTimer? leaving;
    private bool isPeeking, isListening, wasOpen;
    private readonly Hover hover = new();
    /// 正在听懂的这一句。又按一次就作废，不会两句都记上。
    private CancellationTokenSource thinking = new();
    private Agenda agenda = null!;
#if WINDOWS
    private readonly ISecrets secrets = new WindowsSecrets();
#else
    private readonly ISecrets secrets = new MacSecrets();
#endif
    private CalendarSync calendars = null!;
    private bool isLapsed;
    private readonly LyricFinder finder = new(Path.Combine(Store.Folder, "lyrics"), Hanzi.Simplify, Hanzi.Traditional);
    /// 正在放的这首的歌词，和它是哪首。
    private IReadOnlyList<LyricLine> lyrics = [];
    private (string, string)? sung;
    private CancellationTokenSource looking = new();
    // 每次说话都重新读，填好密钥不用重开。
    private Cloud? cloud;
    private Microphone microphone = null!;
    private Voice? voice;
    /// 刚反问过，下一句就是回答。
    private Plan? asked;
    private DateTime lastSync, talkedAt;
    // 写日志用。
    private DateTime lastBeat, lastState;
    private bool wasRefused;
    private string? wasPlaying;
    private readonly List<Reminder> demos = [];

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime life) return;
        // 哪一处出了错，就那一下没办成，不能带着整个软件一起退。
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            e.Handled = true;
            Trip(e.Exception);
        };
        life.Exit += (_, _) => Console.Error.WriteLine($"退出了：{leftBy ?? "系统要关机或注销"}");
        settings = Settings.Load(Settings.DefaultPath);
        queue = new ReminderQueue(settings) { Memory = Store.Load<List<Seen>>(QueueFile) ?? [] };
        queue.Changed += () =>
        {
            // 没存上最多是重开后再弹一次，不值得打断他。
            try { Store.Save(QueueFile, queue.Memory); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"推迟没存上：{e.Message}"); }
        };
#if WINDOWS
        desktop = new WindowsDesktop(isOld: life.Args?.Contains("--old-window") == true);
#else
        // 平时就是 Windows 上的样子；--notch 贴着真刘海。
        var mac = new MacDesktop(likeMac: life.Args?.Contains("--notch") == true);
        mac.Start();
        desktop = mac;
#endif
        agenda = new Agenda(Path.Combine(Store.Folder, "events.json"));
        calendars = new CalendarSync(agenda, () => secrets.Read("icloud"), v => secrets.Write("icloud", v), () => settings, Change);
        calendars.Changed += Synced;
        var every = new DispatcherTimer { Interval = TimeSpan.FromMinutes(3) };
        every.Tick += (_, _) => _ = calendars.RunAsync();
        every.Start();
        // 自己试的时候：--hear a.wav b.wav，拿现成的录音当麦克风；前面加 --auto 就自己按、自己松。
        var files = life.Args?.SkipWhile(a => a != "--hear").Skip(1).ToList() ?? [];
        microphone = files.Count > 0 ? new FakeMicrophone(files) : desktop.Microphone();
        window = new NotchWindow(desktop);
        window.SwipedUp += PutAway;
        window.PillSwiped += () =>
        {
            pill.Dismiss();
            hover.Block();
            UpdatePill();
        };
        window.PillOpened += () =>
        {
            if (due is not null || leaving is not null) return;
            isPeeking = true;
            Peek();
        };
        desktop.Answered += yes => confirm?.Answer(yes);
        desktop.TalkStarted += Listen;
        desktop.TalkEnded += () => _ = HeardAsync();
        desktop.TalkCancelled += () => _ = CancelAsync();
        watcher.Changed += now => Dispatcher.UIThread.Post(() =>
        {
            media = now;
            _ = SingAsync();
            if (!isPeeking) return;
            if (player is not null) player.Media = now;
        });
        _ = watcher.StartAsync();
#if WINDOWS
        ears = new WindowsEars();
        ears.Changed += now => Dispatcher.UIThread.Post(() => noisy = now);
        life.Exit += (_, _) => ears.Dispose();
#endif
        AddTray(life);
#if WINDOWS
        // 头一次打开就设成开机自己启动，一直在后台。用户在设置里关掉以后不再动它。
        if (!settings.IsResident)
        {
            desktop.StartsWithSystem = true;
            Change(settings with { IsResident = true });
        }
#endif
        var clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        clock.Tick += (_, _) => Beat();
        clock.Start();
        life.Exit += (_, _) => { watcher.Dispose(); finder.Dispose(); microphone.Dispose(); cloud?.Dispose(); desktop.Dispose(); };
        if (life.Args?.Contains("--demo") == true) Demo();
        // 等窗口都备好再连，第一轮就能报出密码失效。
        Dispatcher.UIThread.Post(() => _ = calendars.RunAsync());
#if WINDOWS
        // 放在旁边的密钥存进系统，以后换文件夹、换新版都不会丢。
        if (secrets.Read("qianwen") is null && Cloud.SavedKey() is { } key)
            try { secrets.Write("qianwen", key); }
            catch (IOException e) { Console.Error.WriteLine(e.Message); }
#endif
        // 没填密钥要去填；刚换上新版，给看一眼版本号。
        if (Key is null || life.Args?.Contains("--installed") == true) OpenSettings();
        // 已经开着又双击一次图标，就是想看看设置。
#if WINDOWS
        WindowsOnce.OnAgain(OpenSettings);
        WindowsOnce.OnQuit(() => Leave("换新版"));
#endif
        if (this.TryGetFeature<IActivatableLifetime>() is { } again)
            again.Activated += (_, e) => { if (e.Kind == ActivationKind.Reopen) OpenSettings(); };
        if (life.Args?.Contains("--auto") == true) _ = RehearseAsync(files.Count);
        Dispatcher.UIThread.Post(() => window.Warm(Pages.Saved(
            [new Event("", "取快递", DateTime.Now) { Location = "驿站" }], [], "几点？", DateTime.Now, _ => { })), DispatcherPriority.Background);
        base.OnFrameworkInitializationCompleted();
    }

    /// 设置里填的优先，没有再看以前的密钥文件。
    private string? Key => secrets.Read("qianwen") ?? Cloud.SavedKey();

    private void OpenSettings() => SettingsWindow.Open(calendars, secrets, () => settings, Change, desktop, () => Leave("设置里点的"));

    /// 是谁让退的，写进日志，免得又说不清。
    private string? leftBy;

    private void Leave(string by)
    {
        leftBy = by;
        (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }

    private string? tripped;
    private DateTime trippedAt;

    /// 同一个错会一遍一遍地来，隔一会儿记一次就够了。
    private void Trip(Exception e)
    {
        var what = e.ToString();
        if (what == tripped && DateTime.UtcNow - trippedAt < TimeSpan.FromSeconds(30)) return;
        (tripped, trippedAt) = (what, DateTime.UtcNow);
        Console.Error.WriteLine($"出错了，接着用：{what}");
    }

    /// 跟 iCloud 对完一轮。密码失效了打开设置，只开一次。
    private void Synced()
    {
        foreach (var calendar in calendars.Calendars)
            if (Color.TryParse(calendar.Color, out var color)) Look.Calendars[calendar.Path] = Look.Calendars[calendar.Name] = new SolidColorBrush(color);
        Sync();
        var was = isLapsed;
        isLapsed = calendars.Trouble == SyncTrouble.BadPassword;
        if (isLapsed && !was) OpenSettings();
    }

    /// 问一下药丸该是什么样。
    private void UpdatePill()
    {
#if WINDOWS
        ears?.IsWanted = settings.ShowsPlaying && media is not { IsPlaying: true };
#endif
        window.Pill = pill.Update(OnShow, desktop.IsFullscreen, settings, DateTimeOffset.Now);
    }

    private void Beat()
    {
        UpdatePill();
        var isPointed = window.IsPointed(desktop.Cursor) || window.IsDragging;
        if (Log.IsDetailed) Watch(isPointed);
        // 提醒收走、上滑收起以后，鼠标还停在那不能接着弹一个出来。
        if (wasOpen && !window.IsOpen) hover.Block();
        wasOpen = window.IsOpen;
        // 重复的事要自己翻到下一次。
        if (DateTime.UtcNow - lastSync > TimeSpan.FromSeconds(20)) Sync();
        if (isListening && DateTime.Now - talkedAt > Longest) _ = HeardAsync();
        if (confirm is not null && confirm.Fuse.IsHeld != isPointed) confirm.Fuse.IsHeld = isPointed;
        if (due is not null && leaving is null && due.Fuse.IsHeld != isPointed) due.Fuse.IsHeld = isPointed;
        // 提醒比清单和播放器要紧。鼠标可能一直忘在顶上，不能等它挪开。
        var isStill = hover.IsStill(desktop.Cursor, window.IsDragging || window.IsSwiping, DateTimeOffset.Now);
        var around = new Surroundings(desktop.IsFullscreen, desktop.Idle > Away && OnShow?.IsPlaying != true);
        if (leaving is null && (!window.IsOpen || (isPeeking && isStill)) && queue.Tick(DateTimeOffset.Now, around) is { } reminder)
        {
            ShowDue(reminder);
            return;
        }
        if (!window.IsOpen && leaving is null)
        {
            // 停一下才下来，路过不算。
            if (hover.ShouldOpen(isPointed, window.HasPill, DateTimeOffset.Now) && !around.IsFullscreen) { Log.Note($"鼠标停够了，打开；鼠标 {desktop.Cursor}"); isPeeking = true; Peek(); }
        }
        else if (isPeeking && hover.ShouldClose(isPointed, DateTimeOffset.Now))
        {
            isPeeking = false;
            Log.Note($"鼠标离开了，收起；鼠标 {desktop.Cursor}");
            window.Retract();
            // 自己离开才收的，正缩着鼠标回来就接着长。
            wasOpen = false;
        }
    }

    /// 测试版记下现在什么样，出了毛病好查。不记歌名和日程。
    private void Watch(bool isPointed)
    {
        var now = DateTime.UtcNow;
        if (lastBeat != default && now - lastBeat > TimeSpan.FromMilliseconds(500)) Log.Note($"卡了 {(now - lastBeat).TotalMilliseconds:0} 毫秒");
        lastBeat = now;
        var playing = media is null ? "没在放" : $"{media.App} {(media.IsPlaying ? "在放" : "停着")}";
        if (playing != wasPlaying) Log.Note($"播放：{wasPlaying = playing}");
        // 鼠标顶到了，却因为全屏不打开。
        var isRefused = isPointed && !window.IsOpen && desktop.IsFullscreen;
        if (isRefused && !wasRefused) Log.Note("鼠标顶到了，但主屏幕全屏着，不打开");
        wasRefused = isRefused;
        if (now - lastState < TimeSpan.FromSeconds(30)) return;
        lastState = now;
        Log.Note($"现状：平常{(settings.Rest == RestMode.Visible ? "露一小块" : "藏着")}，播放时{(settings.ShowsPlaying ? "露" : "不露")}，全屏 {desktop.IsFullscreen}，" +
            $"窗口{(window.IsVisible ? "露着" : "藏着")}，页面{(window.IsOpen ? "开着" : "没开")}，黑块 {window.Black}，鼠标 {desktop.Cursor}{(isPointed ? " 顶到了" : "")}；{desktop.Describe(window)}");
    }

    private void Sync()
    {
        lastSync = DateTime.UtcNow;
        queue.Update(agenda.Reminders(DateTime.Now).Concat(demos));
        if (!isPeeking) return;
        list?.Update();
    }

    /// 放着东西先给播放器，不然是清单。
    private void Peek()
    {
        if (OnShow is { IsLoudOnly: true } one && pill.HasPlayer(DateTimeOffset.Now))
        {
            (list, player) = (null, null);
            var page = new LoudPage(one, () =>
            {
                Log.Note("点了回到那个窗口");
                PutAway();
#if WINDOWS
                WindowsEars.Front(one.App);
#endif
            });
            page.ListWanted += ShowList;
            window.Open(page);
        }
        else if (media is not null && pill.HasPlayer(DateTimeOffset.Now))
        {
            list = null;
            player = new PlayerPage(media, Send, to => _ = watcher.SeekAsync(to)) { Lyrics = lyrics };
            player.ListWanted += ShowList;
            window.Open(player);
        }
        else ShowList();
        _ = calendars.RunAsync();
    }

    private void ShowList()
    {
        player = null;
        list = new TodayPage(agenda, () => DateTime.Now, Finish);
        list.Ticked += day => Ring(Chime.Tick, Math.Min(day, 3));
        window.Open(list);
    }

    /// 换歌了就去找歌词。找到之前、找不到，都跟没有歌词一样。
    private async Task SingAsync(bool isForced = false)
    {
        var song = settings.ShowsLyrics && media is not null && LyricFinder.IsSong(media) ? (media.Title, media.Artist) : default((string, string)?);
        // 放着东西的软件关了又开、暂停，都还是那一首，歌词留着。
        if (!isForced && (song == sung || (media is null && settings.ShowsLyrics))) return;
        sung = song;
        looking.Cancel();
        var stop = (looking = new()).Token;
        Show([]);
        if (song is not { } wanted) return;
        try
        {
            // 连着切歌的时候不用每首都查；时长也常晚一步才报上来。
            await Task.Delay(1200, stop);
            for (var i = 0; i < 3 && media?.Duration == default(TimeSpan); i++) await Task.Delay(1000, stop);
            if (media is null || (media.Title, media.Artist) != wanted || !LyricFinder.IsSong(media)) return;
            var found = await finder.FindAsync(wanted.Item1, wanted.Item2, media.Duration, stop);
            stop.ThrowIfCancellationRequested();
            Log.Note(found is null ? "歌词：没连上" : found.Count == 0 ? "歌词：没有" : $"歌词：有 {found.Count} 句");
            Show(found ?? []);
        }
        catch (OperationCanceledException) { }

        void Show(IReadOnlyList<LyricLine> next)
        {
            lyrics = next;
            if (isPeeking && player is not null) player.Lyrics = next;
        }
    }

    private void Send(MediaCommand command) => _ = watcher.SendAsync(command);

    /// 清单里勾掉一件，返回怎么撤销。
    private Action? Finish(Event e, DateTime at)
    {
        var now = DateTime.Now;
        var before = Save([new(e.Id, e.Finish(at > now ? at : now))]);
        if (before is null) return null;
        Ring(Chime.Done);
        return () => Save([new(e.Id, before[e.Id])]);
    }

    private void Ring(Chime chime, int step = 0)
    {
        if (settings.Sounds) desktop.Speaker.Play(chime, step);
    }

    private void ShowDue(Reminder reminder)
    {
        isPeeking = false;
        var page = due = new DuePage(reminder, DateTimeOffset.Now);
        due.Completed += () =>
        {
            Ring(Chime.Done);
            queue.Complete();
            demos.RemoveAll(d => d.Id == reminder.Id);
            // 提前一天就做完了的，算的是那一次。
            if (agenda.Find(reminder.Of) is { } e) Save([new(e.Id, e.Finish(reminder.HasMore ? reminder.Start.DateTime : DateTime.Now))]);
            LeaveAfter(1.6);
        };
        due.Dismissed += () => { queue.Ignore(DateTimeOffset.Now); due = null; window.Retract(); };
        due.Ticked += step => Ring(Chime.Tick, step);
        due.Snoozed += minutes =>
        {
            // 刚滑完又往上收走了，就别再推迟、出声。
            if (due != page) return;
            Ring(Chime.Set);
            queue.Snooze(DateTimeOffset.Now, minutes);
            // 「20 分钟后提醒」要来得及看清。
            LeaveAfter(1.6);
        };
        due.Fuse.Finished += () => { queue.Ignore(DateTimeOffset.Now); due = null; window.Retract(); };
        window.Open(due);
        Ring(reminder.Kind == Kind.Event ? Chime.Event : Chime.Todo);
    }

    /// 往上一滑：现在不想管。到点的不再弹，留在清单里放着；要改要删的就是不动。
    private void PutAway()
    {
        if (window.IsBusy) return;
        if (confirm is not null) { confirm.Answer(false); return; }
        // 已经勾掉、推迟了，正等着自己收，那就直接收。
        if (due is not null && leaving is null && queue.Current is { } current)
        {
            queue.Drop();
            demos.RemoveAll(d => d.Id == current.Id);
            // 后面还有离得更近的提醒，就只收这一次。
            if (!current.HasMore && agenda.Find(current.Of) is { Kind: Kind.Todo } e) Save([new(e.Id, e.Shelve(DateTime.Now))]);
        }
        leaving?.Stop();
        leaving = null;
        due = null;
        asked = null;
        isPeeking = false;
        window.Retract();
    }

    /// waits：鼠标还停在上面就先不收，等人看完、点完。
    private void LeaveAfter(double seconds, bool waits = false)
    {
        leaving?.Stop();
        leaving = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        leaving.Tick += (_, _) =>
        {
            if (waits && window.IsPointed(desktop.Cursor)) { leaving!.Interval = TimeSpan.FromSeconds(1); return; }
            leaving?.Stop();
            leaving = null;
            due = null;
            asked = null;
            window.Retract();
        };
        leaving.Start();
    }

    /// 按得比这短，是碰了一下。
    private static readonly TimeSpan Shortest = TimeSpan.FromMilliseconds(400);
    /// 一句话最长说这么久，忘了松手也不会一直录。
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(60);

    /// 松手到看得清卡片，连同收尾大约三秒。平时查一遍也差不多要这么久，不会白等。
    private static readonly TimeSpan AtLeast = TimeSpan.FromSeconds(1.6);

    private void Listen()
    {
        // 正弹着提醒时先不打断它。
        if (due is not null || isListening) return;
        // 还没点头又说了一句，前面那个就不改了。
        Unask();
        thinking.Cancel();
        thinking = new();
        leaving?.Stop();
        leaving = null;
        isPeeking = false;
        isListening = true;
        talkedAt = DateTime.Now;
        window.Open(Pages.Listening(out voice));
        if (Key is not { } key)
        {
            isListening = false;
            Tell("还没填密钥", "在菜单里点「设置」");
            return;
        }
        if (cloud?.Key != key) { cloud?.Dispose(); cloud = new Cloud(key); }
        _ = cloud.WarmAsync();
        _ = StartAsync();

        async Task StartAsync()
        {
            try { await microphone.StartAsync(); }
            catch (IOException e)
            {
                Console.Error.WriteLine(e.Message);
                isListening = false;
                Tell("麦克风打不开", "看看有没有插好，或者被别的软件占着");
            }
        }
    }

    private async Task CancelAsync()
    {
        if (!isListening) return;
        isListening = false;
        asked = null;
        window.Retract();
        await microphone.StopAsync();
    }

    private async Task HeardAsync()
    {
        if (!isListening) return;
        isListening = false;
        var now = DateTime.Now;
        var stop = thinking.Token;
        voice?.Gather();
        byte[] pcm;
        try { pcm = await microphone.StopAsync(); }
        catch (IOException) { return; } // 没打开的事上面已经说过了
        if (stop.IsCancellationRequested) return;
        if (now - talkedAt < Shortest) { Tell("按住别松", "说完再松手"); return; }
        if (Sound.IsDead(pcm)) { Tell("收不到声音", "在系统设置里允许 Notch 用麦克风，再说一次"); return; }
        if (Sound.IsQuiet(pcm)) { Tell("没听到说话", "离近一点再说一次"); return; }
        await UnderstandAsync(pcm, null, now, stop);
    }

    /// heard 是已经转好的字，重试时不用再转一遍。
    private async Task UnderstandAsync(byte[] pcm, string? heard, DateTime now, CancellationToken stop)
    {
        if (cloud is null) return;
        var turning = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            if (heard is null)
            {
                heard = await cloud.TranscribeAsync(Sound.Wav(pcm), stop);
                stop.ThrowIfCancellationRequested();
                if (heard.Length == 0) { Tell("没听清", "再说一次"); return; }
            }
            var plan = await new Assistant(cloud).HearAsync(heard, now, agenda.Open(now), asked, stop, calendars.Names);
            // 快的时候也让它转完，不然一闪就过去了。
            if (AtLeast - turning.Elapsed is { Ticks: > 0 } rest) await Task.Delay(rest, stop);
            stop.ThrowIfCancellationRequested();
            if (voice is not null) await voice.FinishAsync();
            // 等的时候又按了一次，这句就不算了。
            stop.ThrowIfCancellationRequested();
            Act(plan, heard);
        }
        catch (OperationCanceledException) { }
        catch (CloudException e)
        {
            if (stop.IsCancellationRequested) return;
            var (title, detail) = e.Trouble switch
            {
                Trouble.BadKey => ("密钥不能用", "在菜单里点「设置」看看"),
                Trouble.NoMoney => ("千问账户没钱了", "充值以后再试"),
                Trouble.Offline => ("没连上网", "刚才那句还留着"),
                Trouble.Slow => ("等太久了", "刚才那句还留着"),
                Trouble.Busy => ("那边太忙了", "过几秒再试"),
                _ => ("出了点问题", "刚才那句还留着"),
            };
            var again = heard;
            window.Open(Pages.Message(title, detail, Look.Button(Icon.Again, "再试", () =>
            {
                leaving?.Stop();
                leaving = null;
                window.Open(Pages.Listening(out voice));
                voice.Gather();
                _ = UnderstandAsync(pcm, again, now, stop);
            })));
            LeaveAfter(12, waits: true);
        }
    }

    private void Act(Plan plan, string heard)
    {
        var now = DateTime.Now;
        asked = plan.Question is null ? null : plan;
        // 新记的、做完的直接算数，留几秒能撤销。
        var changes = plan.Added.Select(e => new KeyValuePair<string, Event?>(e.Id, e))
            .Concat(plan.Finished.Select(e => new KeyValuePair<string, Event?>(e.Id, e.Finish(now)))).ToList();
        IReadOnlyDictionary<string, Event?>? before = null;
        if (changes.Count > 0 && (before = Save(changes)) is null) return;

        if (plan.Changes.Count > 0)
        {
            confirm = new ConfirmPage(plan.Changes, now);
            confirm.Answered += yes =>
            {
                Unask();
                if (yes && Save(plan.Changes.Select(c => new KeyValuePair<string, Event?>(c.Before.Id, c.After))) is null) return;
                // 同一句里新记的、要问的接着说。
                if (before is not null || plan.Question is not null) Rest();
                else if (yes) Wrap(plan.Changes.All(c => c.After is null) ? DoneKind.Removed : DoneKind.Changed, 0.36);
                else window.Retract();
            };
            window.Open(confirm);
            desktop.WaitsForAnswer = true;
        }
        else Rest();

        void Rest()
        {
            if (before is not null) ShowSaved(plan.Added, plan.Finished);
            else if (plan.Question is { } question) Show(Pages.Message(question, $"按住 {desktop.TalkKey} 接着说"), 20);
            else if (plan.Known.Count > 0) Tell("已经记过了", string.Join("\n", plan.Known.Select(e => $"{e.Title}，{e.When(now)}")));
            else Tell("没听出要记什么", heard);
        }

        void ShowSaved(IReadOnlyList<Event> added, IReadOnlyList<Event> finished)
        {
            var count = added.Count + finished.Count;
            Control? page = null;
            Show(page = Pages.Saved(added, finished, plan.Question, now, e =>
            {
                if (count == 1) asked = null;
                if (Save([new(e.Id, before![e.Id])]) is null) return;
                // 撤了一件，剩下的还留着给他看。
                if (count == 1)
                {
                    (page as Capsule)?.Unwind();
                    Wrap(DoneKind.Undone, 0.32);
                }
                else ShowSaved([.. added.Where(x => x.Id != e.Id)], [.. finished.Where(x => x.Id != e.Id)]);
            }, Where), plan.Question is not null ? 20 : 4 + 2 * count);
        }
    }

    /// 放进了哪个日历，分错了一眼看得出来。没连手机就不写。
    private string? Where(Event e)
    {
        if (calendars.Calendars.Count == 0) return null;
        var box = e.Box ?? CalendarSync.Fallback;
        return calendars.Has(box) ? box : $"新建「{box}」";
    }

    /// 做完了不写字：等上一页的动作走一下，缩成小药丸打个勾或者缩没，然后收走。鼠标停着也不等。
    private void Wrap(DoneKind kind, double after)
    {
        leaving?.Stop();
        leaving = new DispatcherTimer { Interval = TimeSpan.FromSeconds(after) };
        leaving.Tick += (_, _) =>
        {
            leaving?.Stop();
            leaving = null;
            var done = new DonePage(kind);
            done.Checked += () => { if (window.Page == done) Ring(Chime.Done); };
            done.Finished += () => { if (window.Page == done) window.Retract(); };
            window.Open(done);
        };
        leaving.Start();
    }

    /// 不等了，马上把回车和 Esc 还给别的软件。
    private void Unask()
    {
        confirm = null;
        desktop.WaitsForAnswer = false;
    }

    private void Show(Control page, double seconds)
    {
        isPeeking = false;
        window.Open(page);
        LeaveAfter(seconds, waits: true);
    }

    private void Tell(string title, string? detail = null) => Show(Pages.Message(title, detail), detail is null ? 1.4 : 3);

    /// 没存上就是 null，已经告诉过用户了。
    private IReadOnlyDictionary<string, Event?>? Save(IEnumerable<KeyValuePair<string, Event?>> changes)
    {
        try
        {
            var before = agenda.Set(changes);
            Sync();
            _ = calendars.RunAsync();
            return before;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"没存上：{e.Message}");
            asked = null;
            Tell("没存上", "看看硬盘是不是满了");
            return null;
        }
    }

    /// 按顺序把录音当成一句句说的话。
    private async Task RehearseAsync(int count)
    {
        for (var i = 0; i < count; i++)
        {
            await Task.Delay(1500);
            Listen();
            await Task.Delay(1200);
            await HeardAsync();
            await Task.Delay(1500);
        }
    }

    /// 弹一条假的，不碰日历。
    private void Demo()
    {
        demos.Add(new Reminder($"demo-{DateTime.UtcNow.Ticks}", "取快递", DateTimeOffset.Now.AddSeconds(2), "菜鸟驿站"));
        Sync();
    }

    private void Change(Settings next)
    {
        settings = queue.Settings = next;
        // 歌词刚打开、刚关掉，马上照着来。
        _ = SingAsync(isForced: true);
        try { next.Save(Settings.DefaultPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"设置没存上：{e.Message}"); }
    }

    private void AddTray(IClassicDesktopStyleApplicationLifetime life)
    {
        // null 是分隔线，没有要做的事的是灰字。
        (string Text, Action? Run)?[] items =
        [
            ("设置", OpenSettings),
            ("弹一条假的看看", Demo),
            ($"按住 {desktop.TalkKey} 说话", null),
#if TRIAL
            ("刚才不对劲", () => Log.Note(LogQuery.Mark)),
            ("打开日志", () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{Log.File}\""))),
#endif
            null,
            ("退出 Notch", () => Leave("右下角图标点的")),
        ];
#if WINDOWS
        var tray = new WindowsTray(items);
        life.Exit += (_, _) => tray.Dispose();
#else
        var menu = new NativeMenu();
        foreach (var item in items)
        {
            if (item is not { } one) { menu.Add(new NativeMenuItemSeparator()); continue; }
            var made = new NativeMenuItem(one.Text) { IsEnabled = one.Run is not null };
            made.Click += (_, _) => one.Run?.Invoke();
            menu.Add(made);
        }
        TrayIcon.SetIcons(this, [new TrayIcon { Icon = Mark(), ToolTipText = "Notch", Menu = menu }]);
#endif
    }

#if !WINDOWS
    /// 一小块刘海，当图标。
    private static WindowIcon Mark()
    {
        using var image = new RenderTargetBitmap(new PixelSize(32, 32));
        using (var c = image.CreateDrawingContext())
        {
            c.DrawRectangle(Look.Tint, null, new Rect(1, 5, 30, 22), 5, 5);
            c.DrawRectangle(Brushes.Black, null, new Rect(9, 5, 14, 8), 2, 2);
        }
        var stream = new MemoryStream();
        image.Save(stream, new PngBitmapEncoderOptions());
        stream.Position = 0;
        return new WindowIcon(stream);
    }
#endif
}
