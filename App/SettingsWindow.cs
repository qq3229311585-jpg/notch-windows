using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Notch.Core;
using Notch.Platform;

namespace Notch;

/// 设置窗口要显示的东西。
public sealed record SettingsState(
    Settings Settings, IReadOnlyList<DavCalendar> Calendars, SyncTrouble? Trouble,
    bool HasKey, bool? StartsWithSystem, bool HasNotch);

/// 设置。只管显示和收集，改什么都交给外面；接线在 Open 里。
public sealed class SettingsWindow : Window
{
    private static readonly IBrush Ground = Brush(28, 28, 30), Card = Brush(40, 40, 43), Field = Brush(58, 58, 62),
        Over = Brush(72, 72, 77), Ink = Brush(16, 24, 40), Bright = Brush(208, 224, 255), Wrong = Brush(255, 150, 140);
    private static SettingsWindow? shown;

    private readonly StackPanel cards = new() { Spacing = 14, Margin = new Thickness(22) };
    private readonly TextBox account = Input("完整的邮箱，带 @ 的"), password = Input("xxxx-xxxx-xxxx-xxxx", true),
        key = Input("sk- 开头的那一串", true);
    private SettingsState state = null!;
    private bool isHelpOpen, isListOpen, isBusy, isKeyOpen, isLeaving;
    private string? noAccount, noPassword, trouble;

    public event Action<string, string>? Connect;
    public event Action? Disconnect;
    /// null 是新建「测试」。
    public event Action<string?>? Choose;
    public event Action<string, bool>? Listen;
    public event Action<string>? KeyTyped;
    public event Action<Settings>? Change;
    public event Action<bool>? Startup;
    public event Action? Quit;

    public SettingsWindow()
    {
        Title = "设置";
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        Background = Ground;
        FontFamily = new FontFamily("Microsoft YaHei UI, PingFang SC, sans-serif");
        RequestedThemeVariant = ThemeVariant.Dark;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Content = cards;
        Activated += (_, _) => Topmost = false;
        // 习惯按这两个键关窗口的，别把整个软件关了。
        KeyDown += (_, e) => { if (e.KeyModifiers == KeyModifiers.Meta && e.Key is Key.W or Key.Q) Close(); };
        account.KeyDown += (_, e) => { if (e.Key == Key.Enter) Submit(); };
        password.KeyDown += (_, e) => { if (e.Key == Key.Enter) Submit(); };
        key.KeyDown += (_, e) => { if (e.Key == Key.Enter) SaveKey(); };
    }

    /// 打开设置。已经开着就拿到前面来。
    public static void Open(CalendarSync sync, ISecrets secrets, Func<Settings> settings, Action<Settings> save, IDesktop desktop, Action quit)
    {
        if (shown is not null) { Raise(shown, desktop); return; }
        var window = shown = new SettingsWindow();
        void Refresh() => window.Show(new(settings(), sync.Calendars, sync.Trouble,
            secrets.Read("qianwen") is not null || Cloud.SavedKey() is not null,
            desktop.StartsWithSystem, desktop.Notch != default));
        window.Connect += async (who, secret) =>
        {
            window.Wait();
            SyncTrouble? failed;
            try { failed = await sync.ConnectAsync(who, secret); }
            catch (IOException) { failed = SyncTrouble.Server; }
            window.Done(failed);
            Refresh();
        };
        window.Disconnect += () => { sync.Disconnect(); Refresh(); };
        window.Choose += async path =>
        {
            if (path is not null) { _ = sync.ChooseAsync(path); Refresh(); return; }
            window.Wait();
            SyncTrouble? failed;
            try { failed = await sync.CreateAsync(); }
            catch (IOException) { failed = SyncTrouble.Server; }
            window.Done(failed);
            Refresh();
        };
        window.Listen += (path, isOn) => { _ = sync.Listen(path, isOn); Refresh(); };
        window.KeyTyped += typed =>
        {
            // 没存上的话，下面还是显示没填。
            try { secrets.Write("qianwen", typed); }
            catch (IOException e) { Console.Error.WriteLine(e.Message); }
            Refresh();
        };
        window.Change += next => { save(next); Refresh(); };
        window.Quit += quit;
        window.Startup += isOn => { desktop.StartsWithSystem = isOn; Refresh(); };
        sync.Changed += Refresh;
        window.Closed += (_, _) => { sync.Changed -= Refresh; shown = null; desktop.HasWindow = false; };
        Refresh();
        window.Show();
        Raise(window, desktop);
        _ = sync.RunAsync();
    }

    /// 系统不一定让它抢到前面，先浮在最上面，轮到它了再放下来。
    private static void Raise(SettingsWindow window, IDesktop desktop)
    {
        window.WindowState = WindowState.Normal;
        window.Topmost = !window.IsActive;
        desktop.HasWindow = true;
        window.Activate();
    }

    public void Show(SettingsState next)
    {
        state = next;
        Build();
    }

    /// 正在连，按钮变成晃着的圆点。
    public void Wait()
    {
        (isBusy, trouble) = (true, null);
        Build();
    }

    public void Done(SyncTrouble? failed)
    {
        isBusy = false;
        trouble = failed switch
        {
            null => null,
            // 拿手机号、QQ 号当账户，苹果日历不认。
            SyncTrouble.BadPassword when account.Text?.Contains('@') != true => "没通过，账户换成完整的邮箱试试",
            _ => Words(failed.Value),
        };
        if (failed is null) password.Text = "";
        Build();
    }

    /// 画图和自己试的时候用：点开帮助、下拉。
    public void Unfold(bool help = false, bool list = false, bool leaving = false)
    {
        (isHelpOpen, isListOpen, isLeaving) = (help, list, leaving);
        Build();
    }

    public void Submit()
    {
        if (isBusy) return;
        var who = account.Text?.Trim() ?? "";
        var secret = password.Text?.Trim() ?? "";
        noAccount = who.Length == 0 ? "填一下苹果账户" : null;
        noPassword = secret.Length == 0 ? "填一下专用密码" : null;
        trouble = null;
        if (noAccount is null && noPassword is null) Connect?.Invoke(who, secret);
        else Build();
    }

    private void SaveKey()
    {
        if (key.Text?.Trim() is not { Length: > 0 } typed) return;
        isKeyOpen = false;
        key.Text = "";
        KeyTyped?.Invoke(typed);
    }

    private static string Words(SyncTrouble trouble) => trouble switch
    {
        SyncTrouble.BadPassword => "账户或专用密码不对",
        SyncTrouble.Offline => "没连上网",
        _ => "苹果那边没回应，过会儿再试",
    };

    private void Build()
    {
        // 后台同步完也会重画，正在打字的框要把光标还给它。
        var typing = new[] { account, password, key }.FirstOrDefault(box => box.IsFocused);
        // 输入框要从旧的架子上摘下来才能放到新的上。
        foreach (var box in new[] { account, password, key }) (box.Parent as Panel)?.Children.Remove(box);
        cards.Children.Clear();
        cards.Children.Add(Boxed("苹果日历", Calendar()));
        cards.Children.Add(Boxed("听懂说话", Hearing()));
        cards.Children.Add(Boxed("提醒", Options()));
        cards.Children.Add(new Border { Padding = new Thickness(18, 0), Child = Bottom() });
        typing?.Focus();
    }

    /// 退出要点两下，免得碰到了到点没人叫。第二下换了地方，连着点也不会退。
    private Control Bottom()
    {
        if (!isLeaving) return Row(Line(NotchApp.Version), Link("退出 Notch", () => { isLeaving = true; Build(); }));
        var pick = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 22,
            Children = { Link("退出", () => Quit?.Invoke()), Link("先不退", () => { isLeaving = false; Build(); }) },
        };
        return Row(Line("退出后到点不会提醒", Look.White), pick);
    }

    private IEnumerable<Control> Calendar()
    {
        var settings = state.Settings;
        var isLapsed = state.Trouble == SyncTrouble.BadPassword;
        if (settings.Account is not { } who || isLapsed)
        {
            if (isLapsed && string.IsNullOrEmpty(account.Text)) account.Text = settings.Account;
            yield return Labeled("苹果账户", account, noAccount);
            yield return Labeled("App 专用密码", password, noPassword);
            yield return Row(Line("不是平时的密码，要在苹果网站上生成一个"), Link("怎么弄", () => Unfold(!isHelpOpen)));
            if (isHelpOpen) yield return Help();
            var said = trouble ?? (isLapsed ? Words(SyncTrouble.BadPassword) : null);
            var button = isBusy ? new Panel { Width = 88, Height = 34, Children = { new Swing() } } : Pill("连接", Submit, true);
            yield return Row(Line(said ?? "", Wrong), button);
            yield break;
        }
        yield return Row(Line($"已连接  {Masked(who)}", Look.White), Link("断开", () => Disconnect?.Invoke()));
        // 还没读到日历：正在读，或者没读成。
        if (state.Calendars.Count == 0)
        {
            yield return Line(state.Trouble is { } failed ? Words(failed) : "正在读日历");
            yield break;
        }
        var chosen = state.Calendars.FirstOrDefault(c => c.Path == settings.Calendar && c.CanWrite);
        yield return Line("记到哪个日历", Look.White);
        yield return Drop(chosen);
        if (isListOpen) yield return Choices(chosen);
        if (chosen is null) yield return Line("选一个，才会同步到手机", Look.Tint);
        if (isBusy) yield return new Panel { Height = 20, Children = { new Swing() } };
        if (trouble is not null || state.Trouble is not null) yield return Line(trouble ?? Words(state.Trouble!.Value), Wrong);
        var others = state.Calendars.Where(c => c != chosen).ToList();
        if (others.Count == 0) yield break;
        var also = Line("也提醒这些日历里的事", Look.White);
        also.Margin = new Thickness(0, 8, 0, 0);
        yield return also;
        foreach (var c in others)
        {
            var isOn = settings.SkippedCalendars?.Contains(c.Path) != true;
            yield return Row(Named(c), Switch(isOn, () => Listen?.Invoke(c.Path, !isOn)));
        }
    }

    private Control Help()
    {
        var steps = new StackPanel { Spacing = 8 };
        steps.Children.Add(Step(1, Link("打开苹果网站并登录", () =>
            _ = Launcher.LaunchUriAsync(new Uri("https://account.apple.com")))));
        steps.Children.Add(Step(2, Line("点「登录与安全」，再点「App 专用密码」", Look.White)));
        steps.Children.Add(Step(3, Line("生成一个，名字随便写，把那串字母贴到上面", Look.White)));
        return new Border { Background = Field, CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 12), Child = steps };

        static Control Step(int number, Control what)
        {
            var row = new Grid { ColumnDefinitions = new("22,*") };
            var index = Line($"{number}");
            index.VerticalAlignment = what.VerticalAlignment = VerticalAlignment.Top;
            what.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumn(what, 1);
            row.Children.AddRange([index, what]);
            return row;
        }
    }

    private Control Drop(DavCalendar? chosen)
    {
        var arrow = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(isListOpen ? "M1,6 L6,1 L11,6" : "M1,1 L6,6 L11,1"), Stroke = Look.Dim, StrokeThickness = 1.6,
            StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center,
        };
        return Clickable(Row(chosen is null ? Line("还没选") : Named(chosen), arrow), Field, () => Unfold(list: !isListOpen), new Thickness(12, 0), 36);
    }

    private Control Choices(DavCalendar? chosen)
    {
        var list = new StackPanel();
        foreach (var c in state.Calendars.Where(c => c.CanWrite))
            list.Children.Add(Clickable(Named(c), c == chosen ? Over : Brushes.Transparent, () => Pick(c.Path), new Thickness(8, 0), 32));
        list.Children.Add(Clickable(Line($"新建「{CalendarSync.NewCalendarName}」", Look.Tint), Brushes.Transparent,
            () => Pick(null), new Thickness(8, 0), 32));
        return new Border { Background = Field, CornerRadius = new CornerRadius(8), Padding = new Thickness(4), Child = list };

        void Pick(string? path)
        {
            (isListOpen, trouble) = (false, null);
            if (!isBusy) Choose?.Invoke(path);
        }
    }

    private IEnumerable<Control> Hearing()
    {
        if (state.HasKey && !isKeyOpen)
            yield return Row(Line("千问密钥已填好", Look.White), Link("换一个", () => { isKeyOpen = true; Build(); }));
        else
        {
            yield return Line("千问密钥", Look.White);
            var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 10 };
            var save = Pill("保存", SaveKey, false);
            Grid.SetColumn(save, 1);
            row.Children.AddRange([key, save]);
            yield return row;
        }
        yield return Line("说的话会发到阿里云转成文字");
    }

    private IEnumerable<Control> Options()
    {
        var s = state.Settings;
        yield return Option("提示音", s.Sounds, () => Change?.Invoke(s with { Sounds = !s.Sounds }));
        if (state.StartsWithSystem is { } starts) yield return Option("开机自动打开", starts, () => Startup?.Invoke(!starts));
        if (!state.HasNotch)
            yield return Option("播放时露出药丸", s.ShowsPlaying, () => Change?.Invoke(s with { ShowsPlaying = !s.ShowsPlaying }));
        yield return Option("显示歌词（上网查）", s.ShowsLyrics, () => Change?.Invoke(s with { ShowsLyrics = !s.ShowsLyrics }));
        if (!state.HasNotch)
            yield return Option("平常露一小块", s.Rest == RestMode.Visible,
                () => Change?.Invoke(s with { Rest = s.Rest == RestMode.Visible ? RestMode.Hidden : RestMode.Visible }));
        yield return Option("全屏时照样弹", s.Fullscreen == FullscreenMode.Show,
            () => Change?.Invoke(s with { Fullscreen = s.Fullscreen == FullscreenMode.Show ? FullscreenMode.Wait : FullscreenMode.Show }));

        static Control Option(string name, bool isOn, Action flip) => Row(Line(name, Look.White), Switch(isOn, flip));
    }

    private static string Masked(string who)
    {
        var at = who.IndexOf('@');
        var head = who[..Math.Min(2, who.Length)];
        return at >= 0 ? $"{head}…{who[at..]}" : $"{head}…{who[Math.Max(who.Length - 2, 0)..]}";
    }

    private static SolidColorBrush Brush(byte r, byte g, byte b) => new(Color.FromRgb(r, g, b));

    private static Border Boxed(string title, IEnumerable<Control> rows)
    {
        var stack = new StackPanel { Spacing = 10, Children = { Look.Text(title, 16, true) } };
        stack.Children.AddRange(rows);
        return new Border { Background = Card, CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 16), Child = stack };
    }

    private static TextBlock Line(string text, IBrush? color = null) => Look.Text(text, 14, color: color ?? Look.Dim);

    private static Grid Row(Control left, Control right)
    {
        var grid = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 14, MinHeight = 26 };
        Grid.SetColumn(right, 1);
        right.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.AddRange([left, right]);
        return grid;
    }

    private static Control Labeled(string name, TextBox box, string? missing)
    {
        var stack = new StackPanel { Spacing = 6, Children = { Line(name, Look.White), box } };
        if (missing is not null) stack.Children.Add(Line(missing, Wrong));
        return stack;
    }

    /// 日历自己颜色的圆点加名字。
    private static Control Named(DavCalendar calendar)
    {
        var name = Line(calendar.Name, Look.White);
        name.TextWrapping = TextWrapping.NoWrap;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var dot = new Avalonia.Controls.Shapes.Ellipse
        {
            Width = 10, Height = 10, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
            Fill = Color.TryParse(calendar.Color, out var color) ? new SolidColorBrush(color) : Look.Dim,
        };
        DockPanel.SetDock(dot, Dock.Left);
        return new DockPanel { Children = { dot, name } };
    }

    private static Border Clickable(Control inside, IBrush rest, Action action, Thickness padding, double height)
    {
        inside.VerticalAlignment = VerticalAlignment.Center;
        var box = new Border
        {
            Child = inside, Background = rest, Padding = padding, Height = height, CornerRadius = new CornerRadius(8),
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        box.PointerEntered += (_, _) => box.Background = Over;
        box.PointerExited += (_, _) => box.Background = rest;
        box.PointerReleased += (_, _) => action();
        return box;
    }

    /// 能点的字。
    private static Control Link(string text, Action action)
    {
        var line = Line(text, Look.Tint);
        line.TextDecorations = TextDecorations.Underline;
        line.Cursor = new Cursor(StandardCursorType.Hand);
        line.Background = Brushes.Transparent;
        line.PointerReleased += (_, _) => action();
        return line;
    }

    private static Control Pill(string text, Action action, bool isMain)
    {
        var label = Look.Text(text, 14, true, isMain ? Ink : Look.White);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        var (rest, over) = isMain ? (Look.Tint, Bright) : (Field, Over);
        var button = Clickable(label, rest, action, new Thickness(12, 0), 34);
        button.Width = isMain ? 88 : 72;
        button.CornerRadius = new CornerRadius(17);
        button.PointerEntered += (_, _) => button.Background = over;
        return button;
    }

    private static Control Switch(bool isOn, Action flip)
    {
        var knob = new Border
        {
            Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = isOn ? Ink : Look.White,
            HorizontalAlignment = isOn ? HorizontalAlignment.Right : HorizontalAlignment.Left,
        };
        var track = new Border
        {
            Width = 40, Height = 24, CornerRadius = new CornerRadius(12), Padding = new Thickness(3),
            Background = isOn ? Look.Tint : Over, Child = knob, Cursor = new Cursor(StandardCursorType.Hand),
        };
        track.PointerReleased += (_, _) => flip();
        return track;
    }

    /// 软件里没装主题，输入框长什么样在这里写。
    private static TextBox Input(string hint, bool isSecret = false) => new()
    {
        PasswordChar = isSecret ? '•' : default, FontSize = 14, Foreground = Look.White, CaretBrush = Look.Tint,
        SelectionBrush = new SolidColorBrush(Color.FromArgb(90, 176, 204, 255)), Height = 36,
        Cursor = new Cursor(StandardCursorType.Ibeam), Focusable = true,
        Template = new FuncControlTemplate<TextBox>((box, scope) =>
        {
            var text = new TextPresenter { Name = "PART_TextPresenter", VerticalAlignment = VerticalAlignment.Center };
            text[!!TextPresenter.TextProperty] = box[!!TextBox.TextProperty];
            text[!!TextPresenter.CaretIndexProperty] = box[!!TextBox.CaretIndexProperty];
            text[!TextPresenter.SelectionStartProperty] = box[!TextBox.SelectionStartProperty];
            text[!TextPresenter.SelectionEndProperty] = box[!TextBox.SelectionEndProperty];
            text[!TextPresenter.PasswordCharProperty] = box[!TextBox.PasswordCharProperty];
            text[!TextPresenter.CaretBrushProperty] = box[!TextBox.CaretBrushProperty];
            text[!TextPresenter.SelectionBrushProperty] = box[!TextBox.SelectionBrushProperty];
            scope.Register(text.Name, text);
            var placeholder = Line(hint);
            placeholder.IsHitTestVisible = false;
            placeholder[!IsVisibleProperty] = new Avalonia.Data.Binding(nameof(TextBox.Text))
            {
                Source = box, Converter = Avalonia.Data.Converters.StringConverters.IsNullOrEmpty,
            };
            return new Border
            {
                Background = Field, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 0),
                Child = new Panel { Children = { placeholder, text } },
            };
        }),
    };

    /// 跟查的时候一个动法，小一号。
    private sealed class Swing : Moving
    {
        private double time;
        protected override bool IsMoving => true;
        protected override void Advance(double seconds) => time += seconds;

        public override void Render(DrawingContext c) =>
            c.DrawEllipse(Look.Tint, null, new Point(Bounds.Width / 2 + Math.Sin(time * 5.2) * 28, Bounds.Height / 2), 4, 4);
    }
}
