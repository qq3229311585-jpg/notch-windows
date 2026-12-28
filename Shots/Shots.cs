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
Card("1-在听", Pages.Listening(out _));
var clock = Sample.Now;
var bank = new Event("x", "去银行", clock.Date.AddDays(9).AddHours(15)) { Kind = Kind.Event, Approx = true, Location = "建设银行", Note = "带身份证" };
var parcel = new Event("y", "取快递", clock.Date.AddDays(1).AddHours(17));
Card("3a-记好了-一件", Pages.Saved([parcel with { Location = "菜鸟驿站" }], [], null, clock, _ => { }));
Card("3a2-记好了-日程", Pages.Saved([bank], [], null, clock, _ => { }));
Card("3b-记好了-两件", Pages.Saved([parcel, bank], [parcel with { Id = "w", Title = "把这个月的报销单和发票一起交到三楼财务" }], null, clock, _ => { }));
Card("3c-记了还要问", Pages.Saved([parcel], [], "交材料要几点提醒你？", clock, _ => { }));
var today = new Event("z", "去洗鼻子", clock.Date.AddHours(17).AddMinutes(8)) { Kind = Kind.Event };
Card("3d-要改", new ConfirmPage([new(today, today with { Start = today.Start.AddMinutes(15) })], clock));
Card("3d2-改名改天", new ConfirmPage([new(parcel, parcel with { Title = "取两个快递", Start = parcel.Start.AddDays(3), Location = "菜鸟驿站" })], clock));
var agreed = new ConfirmPage([new(parcel, parcel with { Title = "取两个快递", Start = parcel.Start.AddHours(1) })], clock);
Card("3d3-同意后划掉", agreed, _ => agreed.Answer(true), 400);
var dropped = new ConfirmPage([new(bank, null)], clock);
Card("3e2-同意删掉", dropped, _ => dropped.Answer(true), 400);
Card("3h-改好了的勾", new DonePage(DoneKind.Changed));
Card("3e-要删", new ConfirmPage([new(bank, null)], clock));
// 各种小提示。
(string, string?)[] tips =
[
    ("按住别松", "说完再松手"), ("没听清", "再说一次"),
    ("还没填密钥", "在菜单里点「设置」"), ("麦克风打不开", "看看有没有插好，或者被别的软件占着"),
    ("收不到声音", "在系统设置里允许 Notch 用麦克风，再说一次"), ("没听到说话", "离近一点再说一次"),
    ("明天几点提醒你买牛奶？", "按住 Ctrl + L 接着说"), ("没听出要记什么", "今天天气真不错啊我们出去走走吧顺便看看那家新开的店到底怎么样，听说排队要排很久，要不还是改天再去"),
    ("已经记过了", "取快递，明天 17:00\n去洗澡，今天 19:30"), ("没存上", "看看硬盘是不是满了"),
];
for (var i = 0; i < tips.Length; i++) Card($"3f{i:00}-提示-{tips[i].Item1}", Pages.Message(tips[i].Item1, tips[i].Item2));
Card("3g-提示-带按钮", Pages.Message("没连上网", "刚才那句还留着", Look.Button(Icon.Again, "再试", () => { })));

DuePage Due() => new(package, now);
Card("4-提醒-两行", Due());
Card("4e-提醒-一行", new DuePage(new Reminder("a", "下楼吃饭", now.AddMinutes(-20)), now));
var hovered = Due();
Card("4a-提醒-刚开始滑", hovered, _ => hovered.Turn(0.2, default, default));
var swiped = Due();
Card("4b-提醒-滑到一半", swiped, _ => swiped.Turn(0.84 + 0.6, default, default), 200);
var far = Due();
Card("4c-提醒-滑到10分钟", far, _ => far.Turn(1.7, default, default), 500);
Card("4d-日程-两行", new DuePage(new("b", "去科技馆开会", now, "科技馆 519") { Start = now.AddMinutes(10), Kind = Kind.Event }, now));
Card("4f-日程-一行", new DuePage(new("b", "开会", now) { Kind = Kind.Event }, now));
Card("5-提醒-标题很长", new DuePage(new("b", "把这个月的报销单和发票一起交到三楼财务", now.AddMinutes(-12), "带上发票原件\n三楼 302 找王会计\n第三行放不下"), now));
var done = Due();
Card("6-提醒-勾掉", done, _ => done.Complete());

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
Card("检查-点数字", clicked, window =>
{
    clicked.Turn(0.2, default, default);
    Run(600);
    var line = clicked.GetVisualDescendants().OfType<Ruler>().First();
    // 四格里的第三格是 10 分钟。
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

// 停稳时窗口只跟黑块一样大。
var exact = new NotchWindow(new Nowhere(default));
void Fits(string name, Action act)
{
    act();
    Run(1600);
    var (seen, black) = (new Size(exact.Width, exact.Height), exact.Black);
    Check($"停稳时窗口正好-{name}", seen == black);
    if (seen != black) Console.WriteLine($"  窗口 {seen}，黑块 {black}");
}
Fits("药丸", () => exact.Pill = new(PillState.Playing, false, song));
Fits("露歌名", () => exact.Pill = new(PillState.Playing, true, song));
Fits("播放器", () => exact.Open(new PlayerPage(Sample.Agenda(Path.Combine(folder, "数据-正好"), Sample.Full), () => Sample.Now, song, (_, _) => () => { }, _ => { }, _ => { })));
Fits("收回药丸", exact.Retract);
Fits("提醒", () => exact.Open(new DuePage(package, now)));
exact.Hide();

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

/// 放进真的窗口里画。
void Card(string name, Control page, Action<Window>? act = null, int after = 900)
{
    var window = new NotchWindow(new Nowhere(default));
    window.Open(page);
    Run(500);
    act?.Invoke(window);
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
