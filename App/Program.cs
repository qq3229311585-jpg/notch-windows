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
    public static void Main(string[] args) => AppBuilder.Configure<NotchApp>()
        .UsePlatformDetect()
        .With(new MacOSPlatformOptions { ShowInDock = false })
        .StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
}

public sealed class NotchApp : Application
{
    /// 这么久没碰键盘鼠标，也没在放东西，就当人不在。
    private static readonly TimeSpan Away = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan Dwell = TimeSpan.FromMilliseconds(400);

    private Settings settings = new();
    private ReminderQueue queue = null!;
    private IDesktop desktop = null!;
    private NotchWindow window = null!;
#if WINDOWS
    private readonly IMediaWatcher? player = new WindowsMedia();
#else
    // Mac 上只试弹窗和语音，识别播放要到 Windows 上试。
    private readonly IMediaWatcher? player = null;
#endif
    private MediaSession? media;
    private DuePage? due;
    private ConfirmPage? confirm;
    /// 最近一次打开的清单。
    private TodayPage? list;
    private DispatcherTimer? leaving;
    private bool isPeeking, isListening, isPutAway;
    private DateTime? pointedSince, leftSince;
    /// 正在听懂的这一句。又按一次就作废，不会两句都记上。
    private CancellationTokenSource thinking = new();
    private Agenda agenda = null!;
    // 每次说话都重新读，填好密钥不用重开。
    private Cloud? cloud;
    private Microphone microphone = null!;
    private Voice? voice;
    /// 刚反问过，下一句就是回答。
    private Plan? asked;
    private DateTime lastSync, talkedAt;
    private readonly List<Reminder> demos = [];

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime life) return;
        settings = Settings.Load(Settings.DefaultPath);
        queue = new ReminderQueue(settings);
#if WINDOWS
        desktop = new WindowsDesktop();
#else
        // 平时贴着真刘海；--windows 摆出 Windows 上的样子。
        var mac = new MacDesktop(likeMac: life.Args?.Contains("--windows") != true);
        mac.Start();
        desktop = mac;
#endif
        agenda = new Agenda(Path.Combine(Store.Folder, "events.json"));
        // 自己试的时候：--hear a.wav b.wav，拿现成的录音当麦克风；前面加 --auto 就自己按、自己松。
        var files = life.Args?.SkipWhile(a => a != "--hear").Skip(1).ToList() ?? [];
        microphone = files.Count > 0 ? new FakeMicrophone(files) : desktop.Microphone();
        window = new NotchWindow(desktop) { StaysVisible = settings.Rest == RestMode.Visible };
        window.SwipedUp += PutAway;
        desktop.Answered += yes => confirm?.Answer(yes);
        desktop.TalkStarted += Listen;
        desktop.TalkEnded += () => _ = HeardAsync();
        desktop.TalkCancelled += () => _ = CancelAsync();
        if (player is not null)
        {
            player.Changed += now => Dispatcher.UIThread.Post(() => { media = now; if (isPeeking) list!.Media = now; });
            _ = player.StartAsync();
        }
        AddTray(life);
        var clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        clock.Tick += (_, _) => Beat();
        clock.Start();
        life.Exit += (_, _) => { player?.Dispose(); microphone.Dispose(); cloud?.Dispose(); desktop.Dispose(); };
        if (life.Args?.Contains("--demo") == true) Demo();
        if (Cloud.FindKey(Cloud.KeyFile) is null) OpenKeyFile();
        if (life.Args?.Contains("--auto") == true) _ = RehearseAsync(files.Count);
        Dispatcher.UIThread.Post(() => window.Warm(Pages.Saved(
            [new Event("", "取快递", DateTime.Now) { Location = "驿站" }], [], "几点？", DateTime.Now, _ => { })), DispatcherPriority.Background);
        base.OnFrameworkInitializationCompleted();
    }

    private void Beat()
    {
        var isPointed = window.IsPointed(desktop.Cursor);
        // 重复的事要自己翻到下一次。
        if (DateTime.UtcNow - lastSync > TimeSpan.FromSeconds(20)) Sync();
        if (isListening && DateTime.Now - talkedAt > Longest) _ = HeardAsync();
        if (confirm is not null && confirm.Fuse.IsHeld != isPointed) confirm.Fuse.IsHeld = isPointed;
        if (due is not null && leaving is null)
        {
            if (due.Fuse.IsHeld != isPointed) due.Fuse.IsHeld = isPointed;
            due.IsPointed = isPointed;
        }
        if (!window.IsOpen && leaving is null)
        {
            var around = new Surroundings(desktop.IsFullscreen, desktop.Idle > Away && media?.IsPlaying != true);
            if (queue.Tick(DateTimeOffset.Now, around) is { } reminder) { ShowDue(reminder); return; }
            // 停一下才下来，路过不算。
            pointedSince = isPointed ? pointedSince ?? DateTime.UtcNow : null;
            // 刚滑上去收起来的，鼠标还在那也不马上又下来。
            if (!isPointed) isPutAway = false;
            if (!isPutAway && DateTime.UtcNow - pointedSince > Dwell && !around.IsFullscreen) { isPeeking = true; Peek(); }
        }
        else if (isPeeking)
        {
            leftSince = isPointed ? null : leftSince ?? DateTime.UtcNow;
            if (DateTime.UtcNow - leftSince > Dwell) { isPeeking = false; pointedSince = leftSince = null; window.Retract(); }
        }
    }

    private void Sync()
    {
        lastSync = DateTime.UtcNow;
        queue.Update(agenda.Reminders(DateTime.Now).Concat(demos));
        if (isPeeking) list!.Update();
    }

    private void Peek()
    {
        list = new TodayPage(agenda, () => DateTime.Now, desktop.TalkKey, Finish, command => _ = player?.SendAsync(command)) { Media = media };
        list.Ticked += day => Ring(Chime.Tick, Math.Min(day, 3));
        window.Open(list);
    }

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
            if (agenda.Find(reminder.Id) is { } e) Save([new(e.Id, e.Finish(DateTime.Now))]);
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
            LeaveAfter(0.9);
        };
        due.Fuse.Finished += () => { queue.Ignore(DateTimeOffset.Now); due = null; window.Retract(); };
        window.Open(due);
        Ring(reminder.Kind == Kind.Event ? Chime.Event : Chime.Todo);
    }

    /// 往上一滑：现在不想管。到点的不再弹，留在清单里放着；要改要删的就是不动。
    private void PutAway()
    {
        if (window.IsBusy) return;
        if (confirm is not null) { isPutAway = true; confirm.Answer(false); return; }
        // 已经勾掉、推迟了，正等着自己收，那就直接收。
        if (due is not null && leaving is null && queue.Current is { } current)
        {
            queue.Drop();
            demos.RemoveAll(d => d.Id == current.Id);
            if (agenda.Find(current.Id) is { Kind: Kind.Todo } e) Save([new(e.Id, e.Shelve(DateTime.Now))]);
        }
        leaving?.Stop();
        leaving = null;
        due = null;
        asked = null;
        isPeeking = false;
        isPutAway = true;
        pointedSince = leftSince = null;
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
        if (Cloud.FindKey(Cloud.KeyFile) is not { } key)
        {
            isListening = false;
            Tell("还没填密钥", "在菜单里点「填密钥」");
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
            var plan = await new Assistant(cloud).HearAsync(heard, now, agenda.Open(now), asked, stop);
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
                Trouble.BadKey => ("密钥不能用", "点菜单里的「填密钥」看看"),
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
                else if (yes) Tell(plan.Changes.All(c => c.After is null) ? "取消了" : "改好了");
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
            Show(Pages.Saved(added, finished, plan.Question, now, e =>
            {
                if (count == 1) asked = null;
                if (Save([new(e.Id, before![e.Id])]) is null) return;
                // 撤了一件，剩下的还留着给他看。
                if (count == 1) Tell("撤销了");
                else ShowSaved([.. added.Where(x => x.Id != e.Id)], [.. finished.Where(x => x.Id != e.Id)]);
            }), plan.Question is not null ? 20 : 4 + 2 * count);
        }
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
        window.StaysVisible = next.Rest == RestMode.Visible;
        try { next.Save(Settings.DefaultPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"设置没存上：{e.Message}"); }
    }

    private void AddTray(IClassicDesktopStyleApplicationLifetime life)
    {
        NativeMenuItem Item(string text, Action run)
        {
            var item = new NativeMenuItem(text);
            item.Click += (_, _) => run();
            return item;
        }
        NativeMenuItem Option(string text, Func<bool> isOn, Action flip)
        {
            var item = new NativeMenuItem(text) { ToggleType = MenuItemToggleType.CheckBox, IsChecked = isOn() };
            item.Click += (_, _) => { flip(); item.IsChecked = isOn(); };
            return item;
        }
        var menu = new NativeMenu
        {
            Option("平常露一小块", () => settings.Rest == RestMode.Visible, () => Change(settings with
                { Rest = settings.Rest == RestMode.Visible ? RestMode.Hidden : RestMode.Visible })),
            Option("全屏时照样弹", () => settings.Fullscreen == FullscreenMode.Show, () => Change(settings with
                { Fullscreen = settings.Fullscreen == FullscreenMode.Show ? FullscreenMode.Wait : FullscreenMode.Show })),
            Option("提示音", () => settings.Sounds, () => Change(settings with { Sounds = !settings.Sounds })),
            new NativeMenuItemSeparator(),
            Item("填密钥", OpenKeyFile),
            Item("弹一条假的看看", Demo),
            new NativeMenuItem($"按住 {desktop.TalkKey} 说话") { IsEnabled = false },
            new NativeMenuItemSeparator(),
            Item("退出", () => life.Shutdown()),
        };
        if (desktop.StartsWithSystem is not null)
            menu.Items.Insert(3, Option("开机自动打开", () => desktop.StartsWithSystem == true, () => desktop.StartsWithSystem = desktop.StartsWithSystem != true));
        TrayIcon.SetIcons(this, [new TrayIcon { Icon = Mark(), ToolTipText = "Notch", Menu = menu }]);
    }

    private static void OpenKeyFile()
    {
        try
        {
            if (!File.Exists(Cloud.KeyFile))
            {
                Directory.CreateDirectory(Store.Folder);
                File.WriteAllText(Cloud.KeyFile, "把千问的密钥贴在下面一行，保存就行。只留在这台电脑上，不要发给别人。\n\n");
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(Cloud.KeyFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Cloud.KeyFile) { UseShellExecute = true });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Console.Error.WriteLine($"密钥文件打不开：{e.Message}");
        }
    }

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
}
