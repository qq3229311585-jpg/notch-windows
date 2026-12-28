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
        if (only is null) CheckSwipe();
        var now = DateTime.Now;
        var tomorrow = now.Date.AddDays(1);
        var parcel = new Event("a", "取快递", tomorrow.AddHours(15)) { Location = "菜鸟驿站" };
        var meeting = new Event("b", "去科技馆开会", tomorrow.AddHours(33)) { Kind = Kind.Event, Location = "科技馆" };
        Spoken("下坠", Motion.Drop, Pages.Saved([meeting], [], "交材料要几点提醒你？", now, _ => { }));
        Spoken("Mac-提醒", Motion.Dot, Pages.Saved([parcel], [], null, now, _ => { }), new(179, 32));
        Spoken("Mac-两件", Motion.Dot, Pages.Saved([parcel, meeting], [], null, now, _ => { }), new(179, 32));

        foreach (var (name, notch) in new[] { ("刻度", new Avalonia.Size(179, 32)), ("刻度-Windows", default) })
        {
            var due = new DuePage(new("a", "取快递", DateTimeOffset.Now, "菜鸟驿站"), DateTimeOffset.Now);
            // 鼠标进来，往右滑两格带一点惯性，松手。
            var script = new List<(double, Action<NotchWindow>)> { (0.8, _ => due.IsPointed = true) };
            double[] swipe = [0.1, 0.15, 0.2, 0.2, 0.2, 0.2, 0.18, 0.16, 0.15, 0.14, 0.08, 0.05, 0.03];
            for (var i = 0; i < swipe.Length; i++)
            {
                var x = swipe[i];
                script.Add((1.5 + i * 0.06, w => w.MouseWheel(new(180, 60), new(x, 0))));
            }
            Take(name, notch, 3.8, w => w.Open(due), script);
        }

        var agenda = Sample.Agenda(folder + "-数据-" + Guid.NewGuid().ToString("N"), Sample.Full);
        foreach (var (name, notch) in new[] { ("换天", new Avalonia.Size(179, 32)), ("换天-Windows", default) })
        {
            var list = new TodayPage(agenda, () => Sample.Now, "Ctrl + L", (_, _) => () => { }, _ => { });
            var script = new List<(double, Action<NotchWindow>)>();
            // 手指往左两下到后天，再往右回一天。
            foreach (var (start, x) in new[] { (1.0, -0.3), (2.0, -0.3), (3.0, 0.3) })
                for (var i = 0; i < 4; i++) script.Add((start + i * 0.04, w => w.MouseWheel(new(180, 80), new(x, 0))));
            Take(name, notch, 4.0, w => w.Open(list), script);
        }

        // 一口气滑得很猛，也只翻一天。
        {
            var list = new TodayPage(agenda, () => Sample.Now, "Ctrl + L", (_, _) => () => { }, _ => { });
            var script = new List<(double, Action<NotchWindow>)>();
            for (var i = 0; i < 9; i++) script.Add((1.0 + i * 0.05, w => w.MouseWheel(new(180, 80), new(-0.29, 0))));
            Take("滑得很猛", new(179, 32), 2.4, w => w.Open(list), script);
        }

        // 今天已经是头一天，还往前滑：碰一下弹回来，不能卡住。
        {
            var list = new TodayPage(agenda, () => Sample.Now, "Ctrl + L", (_, _) => () => { }, _ => { });
            var script = new List<(double, Action<NotchWindow>)>();
            for (var i = 0; i < 30; i++) { var d = 0.6 * Math.Pow(0.93, i); script.Add((1.0 + i * 0.03, w => w.MouseWheel(new(180, 80), new(d, 0)))); }
            Take("到头", new(179, 32), 2.4, w => w.Open(list), script);
        }

        // 勾掉一件以后清单怎么变高变矮：超过 6 件的、只有一件的。
        foreach (var (name, events) in new[] { ("勾掉-很多", Sample.Many), ("勾掉-唯一", [Sample.Full[2]]) })
        {
            var mine = Sample.Agenda(folder + "-数据-" + Guid.NewGuid().ToString("N"), events);
            TodayPage list = null!;
            list = new TodayPage(mine, () => Sample.Now, "Ctrl + L", (e, at) =>
            {
                var before = mine.Set([new(e.Id, e.Finish(at > Sample.Now ? at : Sample.Now))]);
                list.Update();
                return () => { };
            }, _ => { });
            Take(name, default, 2.8, w => w.Open(list),
            [
                (0.8, w =>
                {
                    var title = list.GetVisualDescendants().OfType<StrikeText>().First(t => t.Title == (name == "勾掉-唯一" ? "去洗澡" : "取快递"));
                    var at = new Avalonia.Point(90, title.TranslatePoint(new(0, title.Bounds.Height / 2), w)!.Value.Y);
                    w.MouseDown(at, MouseButton.Left);
                    w.MouseUp(at, MouseButton.Left);
                }),
            ]);
        }

        // 真的往弹窗上发滚动：往上滑够了才收，往下、横着、碰一下都不算；提醒和清单横着滑归页面。
        static void CheckSwipe()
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
            Check("提醒上滚轮", (After(0, -1, 1), After(0, -1, 1), After(0, 1, 1)), ((0, 1), (0, 1), (0, 1)));
            Due(Kind.Event);
            Check("日程不理横滑", After(0.3, 0, 6), (0, 0));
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

        void Take(string name, Avalonia.Size notch, double seconds, Action<NotchWindow> open, List<(double At, Action<NotchWindow> Do)> script)
        {
            if (only is not null && only != name) return;
            var to = Directory.CreateDirectory(Path.Combine(folder, name)).FullName;
            var window = new NotchWindow(new Nowhere(notch)) { Background = new SolidColorBrush(Avalonia.Media.Color.FromRgb(120, 150, 180)) };
            open(window);
            var clock = Stopwatch.StartNew();
            var step = 0;
            for (var i = 0; clock.Elapsed.TotalSeconds < seconds; i++)
            {
                while (step < script.Count && clock.Elapsed.TotalSeconds > script[step].At) script[step++].Do(window);
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();
                using (var frame = window.CaptureRenderedFrame())
                using (var file = File.Create(Path.Combine(to, $"{i:0000}.png"))) frame?.Save(file, new PngBitmapEncoderOptions());
                var left = (i + 1) * 40 - clock.ElapsedMilliseconds;
                if (left > 0) Thread.Sleep((int)left);
            }
            window.Hide();
        }
    }

    private sealed class Nowhere(Avalonia.Size notch) : IDesktop
    {
        public (double X, double Y) Cursor => (-1, -1);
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
}
