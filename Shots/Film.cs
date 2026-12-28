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
        var now = DateTime.Now;
        var tomorrow = now.Date.AddDays(1);
        var parcel = new Event("a", "取快递", tomorrow.AddHours(15)) { Location = "菜鸟驿站" };
        var meeting = new Event("b", "去科技馆开会", tomorrow.AddHours(33)) { Kind = Kind.Event, Location = "科技馆" };
        foreach (var style in Enum.GetValues<Waiting>())
        {
            Take($"{style}-提醒", style, Pages.Saved([parcel], [], null, now, () => { }));
            Take($"{style}-日程", style, Pages.Saved([meeting], [], "交材料要几点提醒你？", now, () => { }));
        }

        void Take(string name, Waiting style, Control result)
        {
            var to = Directory.CreateDirectory(Path.Combine(folder, name)).FullName;
            var window = new NotchWindow(new Nowhere()) { Background = new SolidColorBrush(Avalonia.Media.Color.FromRgb(120, 150, 180)) };
            window.Open(Pages.Listening(out var voice, style));
            var clock = Stopwatch.StartNew();
            var step = 0;
            for (var i = 0; clock.Elapsed.TotalSeconds < 6.2; i++)
            {
                var t = clock.Elapsed.TotalSeconds;
                voice.Level = t is > 0.5 and < 1.9 ? 0.35 + 0.6 * Math.Abs(Math.Sin(t * 5) * Math.Cos(t * 2.3)) : 0.05;
                if (step == 0 && t > 2) { step++; voice.Gather(); }
                if (step == 1 && t > 3.7) { step++; _ = voice.FinishAsync(); }
                if (step == 2 && t > 3.98) { step++; window.Open(result); }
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

    private sealed class Nowhere : IDesktop
    {
        public (double X, double Y) Cursor => (-1, -1);
        public TimeSpan Idle => default;
        public bool IsFullscreen => false;
        public double TopInset => 0;
        public string TalkKey => "Ctrl + L";
        public Microphone Microphone() => new FakeMicrophone([]);
        public event Action? TalkStarted { add { } remove { } }
        public event Action? TalkEnded { add { } remove { } }
        public event Action? TalkCancelled { add { } remove { } }
        public void Prepare(Window window) { }
        public void Dispose() { }
    }
}
