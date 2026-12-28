// 用真的窗口代码把几段动画录成一张张图。用法：dotnet run --project Shots -- 输出文件夹 动效 [名字]
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Notch;
using Notch.Core;
using Notch.Platform;

static class Film
{
    /// only 有的话只录名字一样的那一段，几段可以同时录。
    public static void Record(string folder, string? only)
    {
        if (only?.StartsWith("飞") == true) { Flying(folder, double.Parse(only[1..], System.Globalization.CultureInfo.InvariantCulture)); return; }
        if (only is null) CheckSwipe();
        var now = DateTime.Now;
        var tomorrow = now.Date.AddDays(1);
        var parcel = new Event("a", "取快递", tomorrow.AddHours(15)) { Location = "菜鸟驿站" };
        var meeting = new Event("b", "去科技馆开会", tomorrow.AddHours(33)) { Kind = Kind.Event, Location = "科技馆" };
        Spoken("说话", Motion.Dot, Pages.Saved([parcel], [], null, now, _ => { }));
        Spoken("下坠", Motion.Drop, Pages.Saved([meeting], [], "交材料要几点提醒你？", now, _ => { }));
        Spoken("Mac-提醒", Motion.Dot, Pages.Saved([parcel], [], null, now, _ => { }), new(179, 32));
        Spoken("Mac-两件", Motion.Dot, Pages.Saved([parcel, meeting], [], null, now, _ => { }), new(179, 32));

        foreach (var (name, notch) in new[] { ("刻度", new Avalonia.Size(179, 32)), ("刻度-Windows", default) })
        {
            var due = new DuePage(new("a", "取快递", DateTimeOffset.Now, "菜鸟驿站"), DateTimeOffset.Now);
            // 鼠标进来，往右滑两格带一点惯性，松手。
            var script = new List<(double, Action<NotchWindow>)> { (0.8, _ => due.Turn(0.2, default, default)) };
            double[] swipe = [0.1, 0.15, 0.2, 0.2, 0.2, 0.2, 0.18, 0.16, 0.15, 0.14, 0.08, 0.05, 0.03];
            for (var i = 0; i < swipe.Length; i++)
            {
                var x = swipe[i];
                script.Add((1.5 + i * 0.06, w => w.MouseWheel(new(180, 60), new(x, 0))));
            }
            Take(name, notch, 3.8, w => w.Open(due), script);
        }

        // 鼠标滚轮：碰一下只亮刻度，再滚两格，往回一格，停住。
        {
            var due = new DuePage(new("a", "取快递", DateTimeOffset.Now, "菜鸟驿站"), DateTimeOffset.Now);
            due.Snoozed += minutes => Console.WriteLine($"滚轮推迟了 {minutes} 分钟");
            Take("刻度-滚轮", default, 4.6, w => w.Open(due),
                [.. new[] { (0.8, -1), (1.5, -1), (1.8, -1), (2.2, 1) }.Select(x => (x.Item1, (Action<NotchWindow>)(w => w.MouseWheel(new(180, 60), new(0, x.Item2)))))]);
        }

        var agenda = Sample.Agenda(folder + "-数据-" + Guid.NewGuid().ToString("N"), Sample.Full);
        foreach (var (name, notch) in new[] { ("换天", new Avalonia.Size(179, 32)), ("换天-Windows", default) })
        {
            var list = new TodayPage(agenda, () => Sample.Now, (_, _) => () => { });
            var script = new List<(double, Action<NotchWindow>)>();
            // 手指往左两下到后天，再往右回一天。
            foreach (var (start, x) in new[] { (1.0, -0.3), (2.0, -0.3), (3.0, 0.3) })
                for (var i = 0; i < 4; i++) script.Add((start + i * 0.04, w => w.MouseWheel(new(180, 80), new(x, 0))));
            Take(name, notch, 4.0, w => w.Open(list), script);
        }

        // 一口气滑得很猛，也只翻一天。
        {
            var list = new TodayPage(agenda, () => Sample.Now, (_, _) => () => { });
            var script = new List<(double, Action<NotchWindow>)>();
            for (var i = 0; i < 9; i++) script.Add((1.0 + i * 0.05, w => w.MouseWheel(new(180, 80), new(-0.29, 0))));
            Take("滑得很猛", new(179, 32), 2.4, w => w.Open(list), script);
        }

        // 今天已经是头一天，还往前滑：碰一下弹回来，不能卡住。
        {
            var list = new TodayPage(agenda, () => Sample.Now, (_, _) => () => { });
            var script = new List<(double, Action<NotchWindow>)>();
            for (var i = 0; i < 30; i++) { var d = 0.6 * Math.Pow(0.93, i); script.Add((1.0 + i * 0.03, w => w.MouseWheel(new(180, 80), new(d, 0)))); }
            Take("到头", new(179, 32), 2.4, w => w.Open(list), script);
        }

        // 勾掉一件以后清单怎么变高变矮：超过 6 件的、只有一件的。
        foreach (var (name, events) in new[] { ("勾掉-很多", Sample.Many), ("勾掉-唯一", [Sample.Full[2]]) })
        {
            var mine = Sample.Agenda(folder + "-数据-" + Guid.NewGuid().ToString("N"), events);
            TodayPage list = null!;
            list = new TodayPage(mine, () => Sample.Now, (e, at) =>
            {
                var before = mine.Set([new(e.Id, e.Finish(at > Sample.Now ? at : Sample.Now))]);
                list.Update();
                return () => { };
            });
            Take(name, default, 2.8, w => w.Open(list),
            [
                (0.8, w =>
                {
                    var title = list.GetVisualDescendants().OfType<StrikeText>().First(t => t.Title == (name == "勾掉-唯一" ? "去洗澡" : "取快递"));
                    var at = new Avalonia.Point(329, title.TranslatePoint(new(0, title.Bounds.Height / 2), w)!.Value.Y);
                    w.MouseDown(at, MouseButton.Left);
                    w.MouseUp(at, MouseButton.Left);
                }),
            ]);
        }

        // 药丸：每一帧照软件里那样问一遍 Pill，放什么由脚本改。
        void Playing(string name, double seconds, MediaSession? first, Func<NotchWindow, Action<MediaSession?>, List<(double, Action<NotchWindow>)>> script)
        {
            var pill = new Pill();
            var media = first;
            void Ask(NotchWindow w) => w.Pill = pill.Update(media, false, new Settings(), DateTimeOffset.Now);
            var steps = new List<(double, Action<NotchWindow>)>();
            Take(name, default, seconds, w =>
            {
                w.PillSwiped += pill.Dismiss;
                steps.AddRange(script(w, next => media = next));
            }, steps, Ask);
        }

        PlayerPage Player() => new(Sample.Song(), _ => { }, _ => { });
        // 外表：开始放长出来、停上去变播放器、离开缩回去。
        Playing("外表-放歌", 4.5, null, (_, play) =>
        [
            (0.4, _ => play(Sample.Song())),
            (1.6, w => w.Open(Player())),
            (3.2, w => w.Retract()),
        ]);
        // 歌词：开着的时候查到了，唱到下一句推上来，换歌又没了。
        {
            var page = Player();
            Take("歌词", default, 5.6, w => w.Open(page), [
                (0.9, _ => page.Lyrics = Sample.Words()),
                (4.8, _ => { page.Media = Sample.Song("夜曲", art: Sample.Art.Night); page.Lyrics = []; }),
            ]);
        }
        // 没在放时提醒出来，再收走。
        Take("外表-提醒收走", default, 2.4, w => { }, [
            (0.3, w => w.Open(new DuePage(new("a", "取快递", DateTimeOffset.Now, "菜鸟驿站"), DateTimeOffset.Now))),
            (1.5, w => w.Retract()),
        ]);
        // 缩到一半又回来。
        Take("外表-缩一半又回来", default, 2.6, w => { }, [
            (0.3, w => w.Open(Player())),
            (1.2, w => w.Retract()),
            (1.33, w => w.Open(Player())),
        ]);
        // 放着歌，缩回小块缩到一半又回来：封面飞到一半折回。
        Playing("外表-放歌时缩一半又回来", 2.6, Sample.Song(), (_, _) =>
        [
            (0.4, w => w.Open(Player())),
            (1.3, w => w.Retract()),
            (1.43, w => w.Open(Player())),
        ]);
        // 一件提醒正收着，下一件到了：字要换得过来。
        {
            DuePage Due(string title) => new(new(title, title, DateTimeOffset.Now, "菜鸟驿站"), DateTimeOffset.Now);
            Take("外表-提醒接提醒", default, 2.4, w => { }, [
                (0.3, w => w.Open(Due("取快递"))),
                (1.2, w => w.Retract()),
                (1.33, w => w.Open(Due("去洗澡"))),
            ]);
        }
        // 放歌时播放器往下滑换清单，再收回小块。
        Playing("外表-换清单", 3.6, Sample.Song(), (window, _) =>
        {
            var day = Sample.Agenda(folder + "-数据-" + Guid.NewGuid().ToString("N"), Sample.Full);
            var page = Player();
            page.ListWanted += () => window.Open(new TodayPage(day, () => Sample.Now, (_, _) => () => { }));
            return [(0.4, w => w.Open(page)), (1.4, _ => page.Pull()), (2.6, w => w.Retract())];
        });
        // 没在放时按着说话又取消：黑块要收干净。
        foreach (var (name, style) in new[] { ("外表-说话取消", Motion.Dot), ("外表-下坠取消", Motion.Drop) })
            Take(name, default, 2.0, w => { }, [
                (0.2, w => w.Open(Pages.Listening(out var voice, style))),
                (1.2, w => w.Retract()),
            ]);

        Playing("药丸-暂停收走", 11, Sample.Song(), (_, play) => [(1.5, _ => play(Sample.Song(isPlaying: false)))]);
        Playing("药丸-提醒", 6, Sample.Song(), (_, _) =>
        [
            (2.0, w => w.Open(new DuePage(new("a", "取快递", DateTimeOffset.Now, "菜鸟驿站"), DateTimeOffset.Now))),
            (4.0, w => w.Retract()),
        ]);
        // 提醒药丸 → 鼠标进来长出刻度 → 离开缩回去 → 走完收走。走完要等二十秒。
        {
            var due = new DuePage(new("a", "取快递", DateTimeOffset.Now, "菜鸟驿站"), DateTimeOffset.Now);
            var window = default(NotchWindow);
            due.Fuse.Finished += () => window!.Retract();
            Take("提醒药丸", default, 23, w => (window = w).Open(due), [(1.5, _ => due.Turn(0.2, default, default))]);
        }
        Playing("药丸-歌停了再收卡片", 5, Sample.Song(), (_, play) =>
        [
            (1.0, w => w.Open(Pages.Message("没听清", "再说一次"))),
            (2.0, _ => play(null)),
            (3.5, w => w.Retract()),
        ]);
        Playing("药丸-上滑", 3, Sample.Song(), (_, _) =>
        [
            (1.5, w => { for (var i = 0; i < 6; i++) w.MouseWheel(new(w.Width / 2, 16), new(0, -0.16)); }),
        ]);

        // 做完了不写字。照 Program 里的节拍演：按下，过一会儿换成小药丸，走完收走。
        {
            var at = new Event("z", "去洗鼻子", Sample.Now.Date.AddHours(17).AddMinutes(8)) { Kind = Kind.Event };
            var other = new Event("y", "取快递", Sample.Now.Date.AddDays(1).AddHours(17));
            void Wrap(NotchWindow w, DoneKind kind)
            {
                var done = new DonePage(kind);
                done.Finished += () => { if (w.Page == done) w.Retract(); };
                w.Open(done);
            }
            foreach (var (name, changes, kind) in new (string, Change[], DoneKind)[]
            {
                ("做完-改好了", [new(at, at with { Start = at.Start.AddMinutes(15) })], DoneKind.Changed),
                ("做完-取消了", [new(at, null), new(other, null)], DoneKind.Removed),
            })
            {
                var confirm = new ConfirmPage(changes, Sample.Now);
                Playing(name, 3.6, Sample.Song(), (_, _) =>
                [
                    (0.4, w => w.Open(confirm)),
                    (1.2, _ => confirm.Answer(true)),
                    (1.56, w => Wrap(w, kind)),
                ]);
            }
            {
                Control page = null!;
                page = Pages.Saved([other with { Location = "菜鸟驿站" }], [], null, Sample.Now, _ => ((Capsule)page).Unwind());
                Playing("做完-撤销了", 3, Sample.Song(), (_, _) =>
                [
                    (0.4, w => w.Open(page)),
                    (1.2, w =>
                    {
                        var button = page.GetVisualDescendants().OfType<Border>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "撤销");
                        var point = button.TranslatePoint(new(16, 16), w)!.Value;
                        w.MouseDown(point, MouseButton.Left);
                        w.MouseUp(point, MouseButton.Left);
                    }),
                    (1.52, w => Wrap(w, DoneKind.Undone)),
                ]);
            }
            {
                var confirm = new ConfirmPage([new(at, at with { Start = at.Start.AddMinutes(15) })], Sample.Now);
                Playing("做完-半路说话", 3.6, Sample.Song(), (_, _) =>
                [
                    (0.4, w => w.Open(confirm)),
                    (1.2, _ => confirm.Answer(true)),
                    (1.56, w => Wrap(w, DoneKind.Changed)),
                    (2.0, w => w.Open(Pages.Listening(out _))),
                ]);
            }
        }

        // 真的往弹窗上发滚动：往上滑够了才收，往下、横着、碰一下都不算；提醒和清单横着滑归页面。
        void CheckSwipe()
        {
            var window = new NotchWindow(new Nowhere(new(179, 32)));
            var count = 0;
            var ticks = 0;
            window.SwipedUp += () => count++;
            DuePage Due(Kind kind)
            {
                var due = new DuePage(new("a", "取快递", DateTimeOffset.Now) { Kind = kind }, DateTimeOffset.Now);
                due.Ticked += _ => ticks++;
                window.Open(due);
                Dispatcher.UIThread.RunJobs();
                return due;
            }
            (int Away, int Steps) After(double x, double y, int times)
            {
                (count, ticks) = (0, 0);
                Thread.Sleep(300);
                for (var i = 0; i < times; i++) window.MouseWheel(new(180, 50), new(x, y));
                Dispatcher.UIThread.RunJobs();
                return (count, ticks);
            }
            void Check(string name, object seen, object right) => Console.WriteLine(seen.Equals(right) ? $"{name}：对" : $"{name}：不对 {seen}");

            window.Open(Pages.Message("取快递", "现在"));
            Check("上滑", (After(0, -0.16, 6).Away, After(0, 0.16, 6).Away, After(0.3, -0.05, 12).Away, After(0, -0.16, 2).Away), (1, 0, 0, 0));
            Check("滚轮往上收起", After(0, 1, 1).Away + After(0, -1, 1).Away, 1);
            Due(Kind.Todo);
            Check("提醒上横滑", After(0.3, -0.05, 4), (0, 1));
            Check("提醒上滑", After(0, -0.16, 6), (1, 0));
            Due(Kind.Todo);
            Check("提醒上滚轮", (After(0, -1, 1), After(0, -1, 1), After(0, 1, 1)), ((0, 0), (0, 1), (0, 1)));
            Due(Kind.Event);
            Check("日程不理横滑", After(0.3, 0, 6), (0, 0));

            var floating = new NotchWindow(new Nowhere(default));
            var (cards, pills) = (0, 0);
            floating.PillSwiped += () => pills++;
            floating.SwipedUp += () => { cards++; floating.Retract(); };
            floating.Pill = new(PillState.Playing, Sample.Song());
            floating.Open(Pages.Message("取快递"));
            void Scroll(double x, double y, int times)
            {
                Thread.Sleep(300);
                for (var i = 0; i < times; i++) floating.MouseWheel(new(floating.Width / 2, 16), new(x, y));
                Dispatcher.UIThread.RunJobs();
            }
            Scroll(0, -0.16, 20);
            Check("长长一下上滑只收一层", (cards, pills), (1, 0));
            Scroll(0, -0.16, 6);
            Check("再滑一下收药丸", (cards, pills), (1, 1));

            foreach (var (name, y) in new[] { ("播放器滚轮往下到清单", -1.0), ("播放器两指下滑到清单", 0.2) })
            {
                var page = new PlayerPage(Sample.Song(), _ => { }, _ => { });
                var lists = 0;
                page.ListWanted += () => lists++;
                floating.Open(page);
                Dispatcher.UIThread.RunJobs();
                Scroll(0.3, -0.01, 8);
                var sideways = lists;
                Scroll(0, y, 8);
                Check(name, (sideways, lists, cards), (0, 1, 1));
            }
            floating.Retract();
            floating.Pill = new(PillState.Playing, Sample.Song());
            for (var i = 0; i < 20; i++) { Thread.Sleep(40); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); }
            var opened = 0;
            floating.PillOpened += () => opened++;
            var middle = new Avalonia.Point(floating.Width / 2, 16);
            floating.MouseDown(middle, MouseButton.Left);
            floating.MouseUp(middle, MouseButton.Left);
            Check("点药丸马上打开", opened, 1);
            Scroll(0, 0.16, 8);
            Check("药丸上往下拉打开", opened, 2);
            floating.Hide();
            window.Hide();
        }

        void Spoken(string name, Motion style, Control result, Avalonia.Size notch = default)
        {
            var listening = Pages.Listening(out var voice, style);
            Take(name, notch, 7.4, w => w.Open(listening),
            [
                (2.7, _ => voice.Gather()),
                (4.7, w => _ = voice.FinishAsync()),
                (4.88, w => w.Open(result)),
                (6.7, w => w.Retract()),
            ]);
        }

        void Take(string name, Avalonia.Size notch, double seconds, Action<NotchWindow> open, List<(double At, Action<NotchWindow> Do)> script,
            Action<NotchWindow>? tick = null)
        {
            if (only is not null && only != name) return;
            var to = Directory.CreateDirectory(Path.Combine(folder, name)).FullName;
            var window = new NotchWindow(new Nowhere(notch));
            open(window);
            var clock = Stopwatch.StartNew();
            var step = 0;
            for (var i = 0; clock.Elapsed.TotalSeconds < seconds; i++)
            {
                while (step < script.Count && clock.Elapsed.TotalSeconds > script[step].At) script[step++].Do(window);
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();
                tick?.Invoke(window);
                using (var frame = Desk(window))
                using (var file = File.Create(Path.Combine(to, $"{i:0000}.png"))) frame.Save(file, new PngBitmapEncoderOptions());
                var left = (i + 1) * 30 - clock.ElapsedMilliseconds;
                if (left > 0) Thread.Sleep((int)left);
            }
            window.Hide();
        }
    }

    /// 封面在药丸和播放器之间飞，照 Windows 的缩放倍数画。用法：… 动效 飞1.5
    private static void Flying(string folder, double scale)
    {
        var window = new NotchWindow(new Nowhere(default, isFixed: true)) { Background = Brushes.SteelBlue };
        window.SetRenderScaling(scale);
        window.Pill = new(PillState.Playing, Sample.Song());
        var clock = Stopwatch.StartNew();
        var step = 0;
        for (var i = 0; clock.Elapsed.TotalSeconds < 3.2; i++)
        {
            if (step == 0 && clock.Elapsed.TotalSeconds > 1) { step++; window.Open(new PlayerPage(Sample.Song(), _ => { }, _ => { })); }
            if (step == 1 && clock.Elapsed.TotalSeconds > 2.1) { step++; window.Retract(); }
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
            using (var frame = window.CaptureRenderedFrame())
            using (var file = File.Create(Path.Combine(folder, $"{(int)clock.ElapsedMilliseconds:00000}.png"))) frame?.Save(file, new PngBitmapEncoderOptions());
            Thread.Sleep(8);
        }
        window.Hide();
    }

    /// 把窗口按它在屏幕上的位置贴到一张固定的桌面上，位置和大小跳没跳才看得出来。
    public static RenderTargetBitmap Desk(Window window)
    {
        const int width = 760, height = 420;
        var desk = new RenderTargetBitmap(new PixelSize(width, height));
        using var c = desk.CreateDrawingContext();
        c.FillRectangle(new SolidColorBrush(Avalonia.Media.Color.FromRgb(120, 150, 180)), new Rect(0, 0, width, height));
        if (!window.IsVisible || window.Screens.Primary is not { } screen) return desk;
        // 无头画的时候透明的地方是白的，垫成桌面的颜色。
        window.Background = new SolidColorBrush(Avalonia.Media.Color.FromRgb(120, 150, 180));
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        if (frame is null) return desk;
        var left = window.Position.X - (screen.Bounds.X + screen.Bounds.Width / 2 - width / 2);
        c.DrawImage(frame, new Rect(left, window.Position.Y - screen.Bounds.Y, frame.Size.Width, frame.Size.Height));
        return desk;
    }
}

/// isFixed 是 Windows 上那样：窗口一直一样大，黑块外面鼠标穿过去。
sealed class Nowhere(Avalonia.Size notch, bool isFixed = false) : IDesktop
{
    public (double X, double Y) Cursor { get; set; } = (-1, -1);
    /// 裁得剩哪一块。
    public PixelRect? Kept { get; private set; }
    public bool CanTrim(Window window) => isFixed;
    public void Trim(Window window, PixelRect? kept) => Kept = kept;
    /// 屏幕上看到的，测画不出来的时候用。
    public bool? Black { get; set; } = true;
    public bool? IsBlack(int x, int y) => Black;
    public TimeSpan Idle => default;
    public bool IsFullscreen => false;
    public Avalonia.Size Notch => notch;
    public string TalkKey => "Ctrl + L";
    public Microphone Microphone() => new FakeMicrophone([]);
    public double Top => 0;
    public bool WaitsForAnswer { set { } }
    public event Action<bool>? Answered { add { } remove { } }
    public ISpeaker Speaker { get; } = new Mute();
    public bool HasWindow { set { } }
    public Touch Touch => Touch.Unknown;
    public event Action? TouchEnded { add { } remove { } }
    public bool? StartsWithSystem { get => null; set { } }
    public event Action? TalkStarted { add { } remove { } }
    public event Action? TalkEnded { add { } remove { } }
    public event Action? TalkCancelled { add { } remove { } }
    public void Prepare(Window window) { }
    public void Dispose() { }
}
