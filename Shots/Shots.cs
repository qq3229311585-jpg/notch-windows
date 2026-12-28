// 不开窗口，把弹窗每一步画成图，改了界面先看这个。用法：dotnet run --project Shots -- 输出文件夹。后面加「只 9j 9k」就只画名字这样开头的，不做检查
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
var only = args is [_, "只", .. var names] ? names : null;
bool IsSkipped(string name) => only?.Any(name.StartsWith) == false;
if (args.Length > 1 && only is null) { Film.Record(folder, args.ElementAtOrDefault(2)); return; }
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
var lesson = new Event("n", "上英语课", clock.Date.AddDays(1).AddHours(19)) { Kind = Kind.Event, Minutes = 90, Location = "新东方", Alerts = "1440,60,10" };
Card("3k-提醒好几次", Pages.Saved([lesson], [], null, clock, _ => { }));
Card("3k2-每周两天", Pages.Saved([lesson with { Repeat = Repeat.Weekly, Days = Days.Tuesday | Days.Thursday, Location = null, Alerts = "30", Until = clock.Date.AddDays(60) }], [], null, clock, _ => { }));
Card("3k3-连着几天", Pages.Saved([new Event("o", "去上海出差", clock.Date.AddDays(2)) { Kind = Kind.Event, IsAllDay = true, Minutes = 3 * 1440 }], [], null, clock, _ => { }));
Card("3k4-改提醒", new ConfirmPage([new(lesson, lesson with { Alerts = "120,30", Minutes = 120 })], clock));
Card("3k5-改成全天", new ConfirmPage([new(lesson, lesson with { Start = lesson.Start.Date, IsAllDay = true, Minutes = 0, Alerts = null })], clock));
Card("3k6-提前一天弹", new DuePage(new Reminder("q", "上英语课", now, "新东方") { Kind = Kind.Event, Start = now.AddDays(1), HasMore = true }, now));
Card("3k7-全天的弹", new DuePage(new Reminder("q", "去上海出差", now) { Kind = Kind.Event, Start = now.Date.AddDays(1), IsAllDay = true }, now));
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
List("7b-清单-鼠标停在一行", Sample.Full, (window, page) => window.MouseMove(Row(window, page, "下楼吃饭", 400)));
List("7c-清单-勾掉一件", Sample.Full, (window, page) =>
{
    var at = Row(window, page, "下楼吃饭", 329);
    window.MouseDown(at, MouseButton.Left);
    window.MouseUp(at, MouseButton.Left);
}, after: 500);
List("7c2-清单-收走以后", Sample.Full, (window, page) =>
{
    var at = Row(window, page, "下楼吃饭", 329);
    window.MouseDown(at, MouseButton.Left);
    window.MouseUp(at, MouseButton.Left);
}, after: 1600);
List("7d-清单-超过6件", Sample.Many);
List("7e-清单-没事", []);
List("7f-清单-明天", Sample.Full, (_, page) => page.Turn(0.84, default, default));
List("7g-清单-别的天没事", Sample.Full, (_, page) => page.Jump(3));
// 点得对不对：撤销、点数字、点日子的点。
List("检查-撤销", Sample.Full, (window, page) =>
{
    var at = Row(window, page, "下楼吃饭", 329);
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
    // 停太久就算松手，刻度会收回去。
    Run(200);
    var line = clicked.GetVisualDescendants().OfType<Ruler>().First();
    // 四格里的第三格是 10 分钟。
    Click(window, line.TranslatePoint(new(line.Bounds.Width * 0.64, 18), window)!.Value);
});
if (only is null) Check("点数字", chosen.SequenceEqual([10]) && clicked.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "10 分钟后"));
List("检查-点日子", Sample.Full, (window, _) => Click(window, new(22 + 38 * 5.5, 104)),
    check: (page, _) => Check("点日子", page.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "12月30日")));

// 下面这些用真的窗口画：浮着的药丸和播放器。
var song = Sample.Song();
Desk("8a-药丸-音乐", w => w.Pill = new(PillState.Playing, song));
Desk("8b-药丸-视频", w => w.Pill = new(PillState.Playing, Sample.Video()));
Desk("8c-药丸-视频没时长", w => w.Pill = new(PillState.Playing, Sample.Video(duration: 0)));
Desk("8d-药丸-没封面", w => w.Pill = new(PillState.Playing, Sample.Song(cover: false)));
Desk("8e-药丸-暂停", w => w.Pill = new(PillState.Paused, song with { IsPlaying = false }));
Desk("8e2-药丸-视频暂停", w => w.Pill = new(PillState.Paused, Sample.Video(isPlaying: false)));
Desk("8i-药丸-空", w => w.Pill = new(PillState.Empty));

Desk("8f-药丸-深色封面", w => w.Pill = new(PillState.Playing, Sample.Song(art: Sample.Art.Night)));
Desk("8g-药丸-黑白封面", w => w.Pill = new(PillState.Playing, Sample.Song(art: Sample.Art.Mono)));

PlayerPage Playing(MediaSession media) => new(media, _ => { }, _ => { });
Desk("9a-播放器-音乐", w => w.Open(Playing(song)));
Desk("9b-播放器-视频", w => w.Open(Playing(Sample.Video())));
Desk("9c-播放器-不能跳", w => w.Open(Playing(Sample.Video(canSeek: false))));
Desk("9d-播放器-拖进度", w =>
{
    var page = Playing(song);
    w.Open(page);
    Run(700);
    var line = page.GetVisualDescendants().OfType<Control>().First(c => c.GetType().Name == "Scrubber");
    var from = line.TranslatePoint(new(80, 8), w)!.Value;
    w.MouseMove(from);
    w.MouseDown(from, MouseButton.Left);
    w.MouseMove(from + new Point(100, 0), RawInputModifiers.LeftMouseButton);
    Check("拖进度时认得出", w.IsDragging);
});
Desk("9e-播放器-没时长", w => w.Open(Playing(Sample.Video(canSeek: false, duration: 0))));
Desk("9f-播放器-没歌手没封面", w => w.Open(Playing(Sample.Song(artist: "", cover: false))));
Desk("9g-播放器-歌名很长", w => w.Open(Playing(Sample.Song("把这首特别长的歌名从头到尾一个字一个字地念一遍给你听 (2004 北京演唱会 Live 版)"))));
Desk("9h-播放器-深色封面", w => w.Open(Playing(Sample.Song("夜曲", art: Sample.Art.Night))));
Desk("9i-播放器-黑白封面", w => w.Open(Playing(Sample.Song(art: Sample.Art.Mono))));

PlayerPage Singing(MediaSession media, string line = "这里是正在唱的这一句") => new(media, _ => { }, _ => { }) { Lyrics = Sample.Words(line) };
var paused = song with { IsPlaying = false };
Desk("9j-播放器-歌词", w => w.Open(Singing(paused)));
Desk("9k-播放器-歌词-歌名长", w => w.Open(Singing(paused with { Title = "一个名字特别长的歌（现场版）" })));
Desk("9l-播放器-歌词-句子长", w => w.Open(Singing(paused, "这一句特别特别长长到一行怎么也写不下只好分成两行来写完它")));
Desk("9m-播放器-歌词-歌名歌词都长", w => w.Open(Singing(paused with { Title = "把这首特别长的歌名从头到尾一个字一个字地念一遍给你听 (2004 北京演唱会)", Artist = "好几位歌手 / 另一位歌手 / 还有一位" }, "这一句特别特别长长到一行怎么也写不下只好分成两行")));

// 系统没有播放信息，只知道哪个软件在出声。
Desk("9n-药丸-哪个软件在放", w => w.Pill = new(PillState.Playing, Sample.Noisy()));
Desk("9o-哪个软件在放", w => w.Open(new LoudPage(Sample.Noisy(), () => { })));
Desk("9p-哪个软件在放-名字长没图标", w => w.Open(new LoudPage(Sample.Noisy("360chrome.exe", false), () => { })));
var fronts = 0;
Desk("检查-回到那个窗口", w =>
{
    var page = new LoudPage(Sample.Noisy(), () => fronts++);
    w.Open(page);
    Run(700);
    var button = page.GetVisualDescendants().OfType<Control>().Last(c => c.Bounds is { Width: 34, Height: 34 });
    Click(w, button.TranslatePoint(new(17, 17), w)!.Value);
});
if (only is null) Check("点了回到那个窗口", fronts == 1);

if (only is not null && only is not ["窗口"]) return;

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
Fits("药丸", () => exact.Pill = new(PillState.Playing, song));
Fits("空的小块", () => exact.Pill = new(PillState.Empty));
Fits("变回放歌", () => exact.Pill = new(PillState.Playing, song));
Fits("播放器", () => exact.Open(Playing(song)));
Fits("收回药丸", exact.Retract);
Fits("提醒", () => exact.Open(new DuePage(package, now)));
exact.Hide();

// Windows 上窗口固定大小：动的时候窗口一点不挪，画出来跟会变大小的一模一样，只留黑块那一块。
{
    var place = new Nowhere(default, isFixed: true);
    var (still, loose) = (new NotchWindow(place), new NotchWindow(new Nowhere(default)));
    var (isSteady, isSame, step) = (true, true, 0);
    var home = default((PixelPoint, double, double)?);
    void Both(Action<NotchWindow> act)
    {
        act(still);
        act(loose);
        for (var i = 0; i < 40; i++)
        {
            Run(40);
            if (!still.IsVisible) continue;
            home ??= (still.Position, still.Width, still.Height);
            isSteady &= home == (still.Position, still.Width, still.Height);
        }
        using var a = Film.Desk(still);
        using var b = Film.Desk(loose);
        step++;
        if (Bytes(a).AsSpan().SequenceEqual(Bytes(b))) return;
        isSame = false;
        File.WriteAllBytes(Path.Combine(folder, $"不一样-{step}-固定.png"), Bytes(a));
        File.WriteAllBytes(Path.Combine(folder, $"不一样-{step}-变大小.png"), Bytes(b));
    }
    static byte[] Bytes(RenderTargetBitmap image)
    {
        var stream = new MemoryStream();
        image.Save(stream, new PngBitmapEncoderOptions());
        return stream.ToArray();
    }
    Both(w => w.Pill = new(PillState.Empty));
    var hold = still.Width / 2;
    bool Trimmed() => place.Kept is { } k && k.X == hold - still.Black.Width / 2 && k.Width == still.Black.Width && (k.Y, k.Height) == (0, still.Black.Height);
    Check("裁得只剩小块", Trimmed());
    Both(w =>
    {
        var held = new DuePage(package, now);
        // 倒计时的线两边走得不会一样快，停住再比。
        held.Fuse.IsHeld = true;
        w.Open(held);
    });
    Check("长大以后跟着放大", Trimmed());
    Both(w => w.Retract());
    Check("缩回去以后又裁小", Trimmed());
    Both(w => w.Open(Pages.Message("没听清", "再说一次")));
    Both(w => { w.Pill = new(PillState.Hidden); w.Retract(); });
    Check("固定大小时收走会藏起来", !still.IsVisible);
    Check("固定大小时窗口一点不挪", isSteady);
    Check("固定大小时画得一模一样", isSame);
    loose.Hide();
}

// Windows 上缩放常是 125%、150%。封面飞的路上要一直是完整的一张。
foreach (var scale in new[] { 1.25, 1.5 })
{
    var window = new NotchWindow(new Nowhere(default, isFixed: true)) { Background = Brushes.Black };
    window.SetRenderScaling(scale);
    window.Pill = new(PillState.Playing, song);
    Run(600);
    window.Open(new PlayerPage(song, _ => { }, _ => { }));
    var isWhole = true;
    // 再晚字就浮上来了，会跟封面量到一起。
    var since = System.Diagnostics.Stopwatch.StartNew();
    while (since.ElapsedMilliseconds < 130)
    {
        Run(20);
        using var frame = window.CaptureRenderedFrame()!;
        var (w, h) = (frame.PixelSize.Width, frame.PixelSize.Height);
        var raw = new byte[w * h * 4];
        var pin = System.Runtime.InteropServices.GCHandle.Alloc(raw, System.Runtime.InteropServices.GCHandleType.Pinned);
        frame.CopyPixels(new PixelRect(0, 0, w, h), pin.AddrOfPinnedObject(), raw.Length, w * 4);
        pin.Free();
        // 只看左半边：封面在那边，右边是音浪。
        var lit = Enumerable.Range(0, h).SelectMany(y => Enumerable.Range(0, w / 2).Where(x => raw[(y * w + x) * 4 + 1] > 24).Select(x => (x, y))).ToList();
        isWhole &= lit.Count > 0 && Math.Abs(lit.Max(p => p.x) - lit.Min(p => p.x) - (lit.Max(p => p.y) - lit.Min(p => p.y))) <= 2;
    }
    Check($"缩放 {scale * 100:0}% 时封面飞着是完整的", isWhole);
    window.Hide();
}

// 有的电脑上固定大小的画不出来：看两次屏幕都不黑，就退回老办法，东西还在。
{
    var place = new Nowhere(default, isFixed: true) { Black = false };
    var window = new NotchWindow(place);
    window.Pill = new(PillState.Playing, song);
    Run(2500);
    Check("画不出来会换回老办法", window.IsVisible && place.Kept is null && new Size(window.Width, window.Height) == window.Black);
    window.Hide();
}

// 藏起来、暂停以后不能再按时重画。
var quiet = new NotchWindow(new Nowhere(default));
quiet.Pill = new(PillState.Playing, song);
Run(700);
Check("在放时在画", quiet.IsTicking);
quiet.Pill = new(PillState.Paused, song with { IsPlaying = false });
Run(700);
Check("暂停后不画", !quiet.IsTicking);
quiet.Pill = new(PillState.Playing, song);
quiet.Pill = new(PillState.Hidden);
Run(700);
Check("藏起后不画", !quiet.IsTicking && !quiet.IsVisible);
quiet.Pill = new(PillState.Playing, song);
Run(700);
quiet.Open(Pages.Message("取快递"));
Run(700);
Check("卡片盖住时不画", !quiet.IsTicking);
quiet.Retract();
Run(1200);
Check("收回药丸接着画", quiet.IsTicking && quiet.IsVisible);

void Desk(string name, Action<NotchWindow> act, int after = 900)
{
    if (IsSkipped(name)) return;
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
    if (IsSkipped(name)) return;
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

void List(string name, Event[] events, Action<Window, TodayPage>? act = null, int after = 700,
    Action<TodayPage, Agenda>? check = null)
{
    if (IsSkipped(name)) return;
    var agenda = Sample.Agenda(Path.Combine(folder, "数据-" + name), events);
    TodayPage page = null!;
    page = new TodayPage(agenda, () => Sample.Now, (e, at) =>
    {
        var before = agenda.Set([new(e.Id, e.Finish(at > Sample.Now ? at : Sample.Now))]);
        page.Update();
        return () => { agenda.Set(before); page.Update(); };
    });
    Card(name, page, act is null ? null : window => act(window, page), after);
    check?.Invoke(page, agenda);
}

/// 名字是这个的那一行，横着第 x 个像素。
static Point Row(Window window, Control page, string title, double x)
{
    var name = page.GetVisualDescendants().OfType<StrikeText>().First(t => t.Title == title);
    return new(x, name.TranslatePoint(new(0, name.Bounds.Height / 2), window)!.Value.Y);
}
