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
if (args is [_, "settings"]) { SettingsShots.Draw(folder); return; }
if (args.Length > 1) { Film.Record(folder); return; }
var now = DateTimeOffset.Now;
var package = new Reminder("a", "取快递", now, "菜鸟驿站");
var song = new MediaSession("cloudmusic.exe", "晴天", "周杰伦", true);
DuePage done = new(package, now);
Shoot("1-在听", Pages.Listening(out _));
var clock = now.LocalDateTime;
var bank = new Event("x", "去银行", clock.Date.AddDays(9).AddHours(15)) { Kind = Kind.Event, Approx = true, Location = "建设银行", Note = "带身份证" };
var parcel = new Event("y", "取快递", clock.Date.AddDays(1).AddHours(17));
Shoot("3a-记好了", Pages.Saved([parcel with { Location = "菜鸟驿站" }], [], null, clock, _ => { }));
Shoot("3b-两件", Pages.Saved([parcel, bank], [], null, clock, _ => { }));
Shoot("3c-记了还要问", Pages.Saved([parcel], [], "交材料要几点提醒你？", clock, _ => { }));
var today = new Event("z", "去洗鼻子", clock.Date.AddHours(17).AddMinutes(8)) { Kind = Kind.Event };
Shoot("3d-要改", new ConfirmPage([new(today, today with { Start = today.Start.AddMinutes(15) })], clock));
Shoot("3d2-改名改天", new ConfirmPage([new(parcel, parcel with { Title = "取两个快递", Start = parcel.Start.AddDays(3), Location = "菜鸟驿站" })], clock));
Shoot("3e-要删", new ConfirmPage([new(bank, null)], clock));
Shoot("3f-反问", Pages.Message("明天几点提醒你买牛奶？", "按住 Ctrl + L 接着说"));
Shoot("3g-没网", Pages.Message("没连上网", "刚才那句还留着", Look.Button(Icon.Again, "再试", () => { })));
Shoot("4b-日程快到了", new DuePage(new("b", "去科技馆开会", now, "科技馆 519") { Start = now.AddMinutes(10), Kind = Kind.Event }, now));
Shoot("4-到点", new DuePage(package, now));
Shoot("5-名字很长", new DuePage(new("b", "把这个月的报销单和发票一起交到三楼财务", now.AddMinutes(-12)), now));
Shoot("6-勾掉", done, () => done.Complete());
Shoot("7-今天", Pages.Today([("17:00", "取快递"), ("20:00", "给妈打电话")], song, _ => { }));
Shoot("8-今天没有", Pages.Today([], null, _ => { }));

void Shoot(string name, Control page, Action? act = null)
{
    var window = new Window
    {
        Width = 404, Height = 220, Background = new SolidColorBrush(Color.FromRgb(120, 150, 180)),
        FontFamily = new FontFamily("PingFang SC"),
        Content = new Border
        {
            Width = NotchWindow.OpenWidth, Background = Brushes.Black, CornerRadius = new CornerRadius(0, 0, 24, 24),
            Padding = new Thickness(NotchWindow.Side, 20), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top, Child = page,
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
