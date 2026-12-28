// 用真的窗口代码把「说话 → 转圈 → 出卡片」录成一张张图。用法：dotnet run --project Shots -- 输出文件夹 动效
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Notch;
using Notch.Core;
using Notch.Platform;

static class Film
{
    public static void Record(string folder)
    {
        CheckSwipe();
        var now = DateTime.Now;
        var tomorrow = now.Date.AddDays(1);
        var parcel = new Event("a", "取快递", tomorrow.AddHours(15)) { Location = "菜鸟驿站" };
        var meeting = new Event("b", "去科技馆开会", tomorrow.AddHours(33)) { Kind = Kind.Event, Location = "科技馆" };
        Take("下坠", Motion.Drop, Pages.Saved([meeting], [], "交材料要几点提醒你？", now, _ => { }));

        Take("Mac-提醒", Motion.Dot, Pages.Saved([parcel], [], null, now, _ => { }), new(179, 32));

        // 真的往弹窗上发滚动：往上滑够了才收，往下、横着、碰一下都不算。
        static void CheckSwipe()
        {
            var window = new NotchWindow(new Nowhere(new(179, 32)));
            var count = 0;
            window.SwipedUp += () => count++;
            window.Open(Pages.Message("取快递", "现在"));
            int After(double x, double y, int times)
            {
                count = 0;
                Thread.Sleep(300);
                for (var i = 0; i < times; i++) window.MouseWheel(new(180, 50), new(x, y));
                Dispatcher.UIThread.RunJobs();
                return count;
            }
            var seen = (Up: After(0, -0.16, 6), Down: After(0, 0.16, 6), Side: After(0.3, -0.05, 12), Touch: After(0, -0.16, 2));
            Console.WriteLine(seen == (1, 0, 0, 0) ? "上滑：对" : $"上滑：不对 {seen}");
            window.Hide();
        }

        Take("Mac-两件", Motion.Dot, Pages.Saved([parcel, meeting], [], null, now, _ => { }), new(179, 32));

        void Take(string name, Motion style, Control result, Avalonia.Size notch = default)
        {
            var to = Directory.CreateDirectory(Path.Combine(folder, name)).FullName;
            var window = new NotchWindow(new Nowhere(notch)) { Background = new SolidColorBrush(Avalonia.Media.Color.FromRgb(120, 150, 180)) };
            window.Open(Pages.Listening(out var voice, style));
            var clock = Stopwatch.StartNew();
            var step = 0;
            for (var i = 0; clock.Elapsed.TotalSeconds < 7.4; i++)
            {
                var t = clock.Elapsed.TotalSeconds;
                if (step == 0 && t > 2.7) { step++; voice.Gather(); }
                if (step == 1 && t > 4.7) { step++; _ = voice.FinishAsync(); }
                if (step == 2 && t > 4.88) { step++; window.Open(result); }
                if (step == 3 && t > 6.7) { step++; window.Retract(); }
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
        public bool? StartsWithSystem { get => null; set { } }
        public event Action? TalkStarted { add { } remove { } }
        public event Action? TalkEnded { add { } remove { } }
        public event Action? TalkCancelled { add { } remove { } }
        public void Prepare(Window window) { }
        public void Dispose() { }
    }
}
