// 不开窗口，把弹窗每一步画成图，改了界面先看这个。用法：dotnet run --project Shots -- 输出文件夹
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Notch;
using Notch.Core;

var folder = args[0];
Directory.CreateDirectory(folder);
AppBuilder.Configure<Application>().UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
if (args is [_, "settings"]) { SettingsShots.Draw(folder); return; }
if (args.Length > 1) { Film.Record(folder, args.ElementAtOrDefault(2)); return; }
var now = DateTimeOffset.Now;
var package = new Reminder("a", "取快递", now, "菜鸟驿站");
Shoot("1-在听", Pages.Listening(out _));
var clock = Sample.Now;
var bank = new Event("x", "去银行", clock.Date.AddDays(9).AddHours(15)) { Kind = Kind.Event, Approx = true, Location = "建设银行", Note = "带身份证" };
var parcel = new Event("y", "取快递", clock.Date.AddDays(1).AddHours(17));
Shoot("3a-记好了", Pages.Saved([parcel with { Location = "菜鸟驿站" }], [], null, clock, _ => { }));
Shoot("3b-两件", Pages.Saved([parcel, bank], [parcel with { Id = "w", Title = "把这个月的报销单和发票一起交到三楼财务" }], null, clock, _ => { }));
Shoot("3c-记了还要问", Pages.Saved([parcel], [], "交材料要几点提醒你？", clock, _ => { }));
var today = new Event("z", "去洗鼻子", clock.Date.AddHours(17).AddMinutes(8)) { Kind = Kind.Event };
Shoot("3d-要改", new ConfirmPage([new(today, today with { Start = today.Start.AddMinutes(15) })], clock));
Shoot("3d2-改名改天", new ConfirmPage([new(parcel, parcel with { Title = "取两个快递", Start = parcel.Start.AddDays(3), Location = "菜鸟驿站" })], clock));
Shoot("3e-要删", new ConfirmPage([new(bank, null)], clock));
Shoot("3f-反问", Pages.Message("明天几点提醒你买牛奶？", "按住 Ctrl + L 接着说"));
Shoot("3g-没网", Pages.Message("没连上网", "刚才那句还留着", Look.Button(Icon.Again, "再试", () => { })));

DuePage Due() => new(package, now);
Shoot("4-到点", Due());
Shoot("4e-推迟过", new DuePage(new Reminder("a", "下楼吃饭", now.AddMinutes(-20)), now));
var hovered = Due();
Shoot("4a-到点-刻度", hovered, _ => hovered.IsPointed = true);
var swiped = Due();
Shoot("4b-到点-滑到一半", swiped, _ => swiped.Turn(0.84 + 0.6, default, default), 200);
var far = Due();
Shoot("4c-到点-最后一格", far, _ => far.Turn(2.6, default, default), 400);
Shoot("4d-日程快到了", new DuePage(new("b", "去科技馆开会", now, "科技馆 519") { Start = now.AddMinutes(10), Kind = Kind.Event }, now));
Shoot("5-名字很长", new DuePage(new("b", "把这个月的报销单和发票一起交到三楼财务", now.AddMinutes(-12), "带上发票原件\n三楼 302 找王会计\n第三行放不下"), now));
var done = Due();
Shoot("6-勾掉", done, _ => done.Complete());

List("7a-清单", Sample.Full);
List("7b-清单-鼠标停在一行", Sample.Full, (window, page) => window.MouseMove(Row(window, page, "下楼吃饭", 180)));
List("7c-清单-勾掉一件", Sample.Full, (window, page) =>
{
    var at = Row(window, page, "下楼吃饭", 110);
    window.MouseDown(at, MouseButton.Left);
    window.MouseUp(at, MouseButton.Left);
}, after: 500);
List("7c2-清单-收走以后", Sample.Full, (window, page) =>
{
    var at = Row(window, page, "下楼吃饭", 110);
    window.MouseDown(at, MouseButton.Left);
    window.MouseUp(at, MouseButton.Left);
}, after: 1600);
List("7d-清单-超过6件", Sample.Many);
List("7e-清单-没事", []);
List("7f-清单-明天", Sample.Full, (_, page) => page.Turn(0.84, default, default));
List("7g-清单-别的天没事", Sample.Full, (_, page) => page.Jump(3));
List("7h-清单-音乐", Sample.Full, media: new MediaSession("cloudmusic.exe", "晴天", "周杰伦", true,
    TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(269)) { Cover = Sample.Song().Cover });
List("7i-清单-视频", [], media: new MediaSession("bilibili.exe", "【4K】一口气看完故宫建成的六百年历史全纪录", "", false,
    TimeSpan.FromSeconds(500), TimeSpan.FromSeconds(700)));

// 点得对不对：撤销、点数字、点日子的点。
List("检查-撤销", Sample.Full, (window, page) =>
{
    var at = Row(window, page, "下楼吃饭", 110);
    Click(window, at);
    Run(300);
    Click(window, at);
}, after: 1600, check: (page, agenda) =>
    Check("撤销", agenda.Find("下楼吃饭") is { } back && back with { IsDirty = false } == Sample.Full[1] && page.GetVisualDescendants().OfType<StrikeText>().Any(t => t.Title == "下楼吃饭")));
var clicked = Due();
var chosen = new List<int>();
clicked.Snoozed += chosen.Add;
Shoot("检查-点数字", clicked, window =>
{
    clicked.IsPointed = true;
    Run(600);
    var line = clicked.GetVisualDescendants().OfType<Ruler>().First();
    Click(window, line.TranslatePoint(new(line.Bounds.Width * 0.57, 18), window)!.Value);
});
Check("点数字", chosen.SequenceEqual([10]) && clicked.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "10 分钟后"));
List("检查-点日子", Sample.Full, (window, _) => Click(window, new(323, 34)),
    check: (page, _) => Check("点日子", page.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "周五")));

// 下面这些用真的窗口画：浮着的药丸和播放器。
var song = Sample.Song();
Desk("8a-药丸-音乐", w => w.Pill = new(PillState.Playing, false, song));
Desk("8b-药丸-视频", w => w.Pill = new(PillState.Playing, false, Sample.Video()));
Desk("8c-药丸-视频没时长", w => w.Pill = new(PillState.Playing, false, Sample.Video(duration: 0)));
Desk("8d-药丸-没封面", w => w.Pill = new(PillState.Playing, false, Sample.Song(cover: false)));
Desk("8e-药丸-暂停", w => w.Pill = new(PillState.Paused, false, song with { IsPlaying = false }));
Desk("8e2-药丸-视频暂停", w => w.Pill = new(PillState.Paused, false, Sample.Video(isPlaying: false)));
Desk("8f-药丸-露歌名", w => w.Pill = new(PillState.Playing, true, song));
Desk("8g-药丸-歌名很长", w => w.Pill = new(PillState.Playing, true, Sample.Song("把这首特别长的歌名从头到尾念一遍给你听 (Live 版)")));
Desk("8h-药丸-视频露名字", w => w.Pill = new(PillState.Playing, true, Sample.Video()));
Desk("8i-药丸-空", w => w.Pill = new(PillState.Empty));

var full = Sample.Agenda(Path.Combine(folder, "数据-播放器"), Sample.Full);
var nothing = Sample.Agenda(Path.Combine(folder, "数据-播放器-没事"), []);
PlayerPage Playing(MediaSession media, Agenda? agenda = null) => new(agenda ?? full, () => Sample.Now, media, (_, _) => () => { }, _ => { }, _ => { });
Desk("9a-播放器-音乐", w => w.Open(Playing(song)));
Desk("9b-播放器-视频", w => w.Open(Playing(Sample.Video())));
Desk("9c-播放器-不能跳", w => w.Open(Playing(Sample.Video(canSeek: false))));
Desk("9d-播放器-拖进度", w =>
{
    var page = Playing(song);
    w.Open(page);
    Run(700);
    var line = page.Children[1];
    var from = line.TranslatePoint(new(80, 8), w)!.Value;
    w.MouseMove(from);
    w.MouseDown(from, MouseButton.Left);
    w.MouseMove(from + new Point(100, 0), RawInputModifiers.LeftMouseButton);
    Check("拖进度时认得出", w.IsDragging);
});
Desk("9e-播放器-没时长", w => w.Open(Playing(Sample.Video(canSeek: false, duration: 0))));
Desk("9f-播放器-没歌手没封面", w => w.Open(Playing(Sample.Song(artist: "", cover: false))));
Desk("9g-播放器-没别的事", w => w.Open(Playing(song, nothing)));

// 藏起来、暂停以后不能再按时重画。
var quiet = new NotchWindow(new Nowhere(default));
quiet.Pill = new(PillState.Playing, false, song);
Run(700);
Check("在放时在画", quiet.IsTicking);
quiet.Pill = new(PillState.Paused, false, song with { IsPlaying = false });
Run(700);
Check("暂停后不画", !quiet.IsTicking);
quiet.Pill = new(PillState.Playing, false, song);
quiet.Pill = new(PillState.Hidden);
Run(700);
Check("藏起后不画", !quiet.IsTicking && !quiet.IsVisible);
quiet.Pill = new(PillState.Playing, false, song);
Run(700);
quiet.Open(Pages.Message("取快递"));
Run(700);
Check("卡片盖住时不画", !quiet.IsTicking);
quiet.Retract();
Run(1200);
Check("收回药丸接着画", quiet.IsTicking && quiet.IsVisible);

void Desk(string name, Action<NotchWindow> act, int after = 900)
{
    var window = new NotchWindow(new Nowhere(default));
    act(window);
    Run(after);
    using var image = Film.Desk(window);
    using var file = File.Create(Path.Combine(folder, name + ".png"));
    image.Save(file, new PngBitmapEncoderOptions());
    window.Hide();
}

static void Check(string name, bool isRight) => Console.WriteLine($"{name}：{(isRight ? "对" : "不对")}");

static void Click(Window window, Point at)
{
    window.MouseDown(at, MouseButton.Left);
    window.MouseUp(at, MouseButton.Left);
}

static void Run(int milliseconds)
{
    for (var i = 0; i < milliseconds / 40; i++) { Thread.Sleep(40); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Avalonia.Threading.Dispatcher.UIThread.RunJobs(); }
}

void List(string name, Event[] events, Action<Window, TodayPage>? act = null, MediaSession? media = null, int after = 700,
    Action<TodayPage, Agenda>? check = null)
{
    var agenda = Sample.Agenda(Path.Combine(folder, "数据-" + name), events);
    TodayPage page = null!;
    page = new TodayPage(agenda, () => Sample.Now, "Ctrl + L", (e, at) =>
    {
        var before = agenda.Set([new(e.Id, e.Finish(at > Sample.Now ? at : Sample.Now))]);
        page.Update();
        return () => { agenda.Set(before); page.Update(); };
    }, _ => { }) { Media = media };
    Shoot(name, page, act is null ? null : window => act(window, page), after);
    check?.Invoke(page, agenda);
}

/// 名字是这个的那一行，横着第 x 个像素。
static Point Row(Window window, Control page, string title, double x)
{
    var name = page.GetVisualDescendants().OfType<StrikeText>().First(t => t.Title == title);
    return new(x, name.TranslatePoint(new(0, name.Bounds.Height / 2), window)!.Value.Y);
}

void Shoot(string name, Control page, Action<Window>? act = null, int after = 700)
{
    var window = new Window
    {
        Width = 404, Height = 440, Background = new SolidColorBrush(Color.FromRgb(120, 150, 180)),
        FontFamily = new FontFamily("PingFang SC"),
        Content = new Border
        {
            Width = NotchWindow.OpenWidth, Background = Brushes.Black, CornerRadius = new CornerRadius(26),
            Padding = new Thickness(NotchWindow.Side, 20), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top, Child = page,
        },
    };
    window.Show();
    Run(200);
    act?.Invoke(window);
    Run(after);
    using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("没画出来");
    using var file = File.Create(Path.Combine(folder, name + ".png"));
    frame.Save(file, new PngBitmapEncoderOptions());
    window.Close();
}
