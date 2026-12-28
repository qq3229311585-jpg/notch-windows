// 不开窗口，把弹窗每一步画成图，改了界面先看这个。用法：dotnet run --project Shots -- 输出文件夹
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Notch;
using Notch.Core;

var folder = args[0];
Directory.CreateDirectory(folder);
AppBuilder.Configure<Application>().UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
var now = DateTimeOffset.Now;
var package = new Reminder("a", "取快递", now, "菜鸟驿站");
var song = new MediaSession("cloudmusic.exe", "晴天", "周杰伦", true);
DuePage done = new(package, now);
Shoot("1-在听", Pages.Listening(null, out _));
Shoot("2-听到的字", Pages.Listening("下午五点提醒我取快递", out _));
Shoot("3-记好了", Pages.Message("取快递", "今天 17:00", ("撤销", () => { })));
Shoot("4-到点", new DuePage(package, now));
Shoot("5-名字很长", new DuePage(new("b", "把这个月的报销单和发票一起交到三楼财务", now.AddMinutes(-12)), now));
Shoot("6-勾掉", done, () => done.Complete());
Shoot("7-今天", Pages.Today([package, new("c", "给妈打电话", now.AddHours(2))], song, _ => { }));
Shoot("8-今天没有", Pages.Today([], null, _ => { }));

void Shoot(string name, Control page, Action? act = null)
{
    var window = new Window
    {
        Width = 360, Height = 190, Background = new SolidColorBrush(Color.FromRgb(120, 150, 180)),
        FontFamily = new FontFamily("PingFang SC"),
        Content = new Border
        {
            Width = NotchWindow.OpenWidth, Background = Brushes.Black, CornerRadius = new CornerRadius(0, 0, 20, 20),
            Padding = new Thickness(18, 15), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top, Child = page,
        },
    };
    window.Show();
    act?.Invoke();
    for (var i = 0; i < 12; i++) { Thread.Sleep(40); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Avalonia.Threading.Dispatcher.UIThread.RunJobs(); }
    using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("没画出来");
    using var file = File.Create(Path.Combine(folder, name + ".png"));
    frame.Save(file, new PngBitmapEncoderOptions());
    window.Close();
}
