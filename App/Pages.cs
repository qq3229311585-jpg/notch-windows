using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Notch.Core;

namespace Notch;

/// 内容少的页面：宽跟着字走，高是里面的加上四边留白。
public interface IShaped
{
    double LeastWidth { get; }
    /// 字太长时换行变成大卡片；不然就省略号。
    bool Wraps { get; }
    /// 四边留多少。
    Thickness Edge { get; }
    /// 高度变了，宽不变，上面的东西一点不挪。
    event Action? Reshaped { add { } remove { } }
    /// 整块被点了一下。
    void Click() { }
}

/// 记好了一件、各种小提示。
public sealed class Capsule : Panel, IShaped
{
    public Capsule(Control inside, double minWidth, bool wraps)
    {
        (LeastWidth, Wraps) = (minWidth, wraps);
        Children.Add(inside);
    }

    public double LeastWidth { get; }
    public bool Wraps { get; }
    public Thickness Edge => new(22, 13, button is null ? 22 : 16, 13);

    private Control? button;
    private Control[] leaving = [];

    /// 撤销时要动的两样：按钮和它左边的东西。
    public void Undoable(Control button, params Control[] words) => (this.button, leaving) = (button, words);

    /// 箭头倒转一整圈，字往右退着淡掉。
    public void Unwind()
    {
        if (button is Border { Child: { } arrow })
        {
            arrow.RenderTransformOrigin = RelativePoint.Center;
            _ = Run(arrow, 380, (RotateTransform.AngleProperty, 0, -360));
        }
        foreach (var part in leaving) _ = Run(part, 300, (TranslateTransform.XProperty, 0, 18), (OpacityProperty, 1, 0));
    }

    private static Task Run(Control part, int milliseconds, params (AvaloniaProperty Property, double From, double To)[] changes)
    {
        KeyFrame At(double cue)
        {
            var frame = new KeyFrame { Cue = new Cue(cue) };
            foreach (var (property, from, to) in changes) frame.Setters.Add(new Avalonia.Styling.Setter(property, cue == 0 ? from : to));
            return frame;
        }
        return new Animation
        {
            Duration = TimeSpan.FromMilliseconds(milliseconds), Easing = new CubicEaseOut(), FillMode = FillMode.Forward,
            Children = { At(0), At(1) },
        }.RunAsync(part);
    }
}

/// 弹窗里每一步长什么样。
public static class Pages
{
    /// 记好了和提醒最窄这么宽。
    public const double Narrowest = 320;

    public static Control Message(string title, string? detail = null, Control? side = null) =>
        new Capsule(Line(null, Words(title, detail), side), 0, wraps: true);

    /// 左边一块、中间占满、右边一块，没有的那列连空隙也不留，药丸的宽才量得准。
    public static Grid Line(Control? left, Control middle, Control? right)
    {
        var grid = new Grid { ColumnSpacing = 14 };
        foreach (var (part, width) in new[] { (left, GridLength.Auto), (middle, GridLength.Star), (right, GridLength.Auto) })
        {
            if (part is null) continue;
            Grid.SetColumn(part, grid.ColumnDefinitions.Count);
            grid.ColumnDefinitions.Add(new ColumnDefinition(width));
            grid.Children.Add(part);
        }
        return grid;
    }

    private static StackPanel Words(string title, params string?[] details)
    {
        var words = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { Look.Text(title, bold: true) } };
        foreach (var detail in details) if (!string.IsNullOrWhiteSpace(detail)) words.Children.Add(Look.Text(detail, 14, color: Look.Dim));
        return words;
    }

    /// 在听、在想都只有动效，不打字，最后直接跳出卡片。
    public static Control Listening(out Voice voice, Motion motion = Motion.Dot) => voice = new Voice(motion);

    /// 记好了什么，几秒内能撤销。一次说了几件就一件两行，各撤各的。还缺的那句问在最下面。
    public static Control Saved(IReadOnlyList<Event> added, IReadOnlyList<Event> finished, string? question, DateTime now, Action<Event> undo,
        Func<Event, string?>? box = null)
    {
        var stack = new StackPanel { Spacing = 18 };
        Capsule? capsule = null;
        var all = added.Concat(finished).ToList();
        // 只有一件、没有要问的，就是小小一条。
        var isPill = all.Count == 1 && question is null;
        foreach (var e in all)
        {
            var isDone = finished.Contains(e);
            // 放进了哪个日历也写上，分错了好撤销。
            var detail = isDone ? "做完了" : string.Join(" · ", new[] { e.Brief(now), box?.Invoke(e), e.Location?.Trim() }.Where(s => !string.IsNullOrWhiteSpace(s)));
            var words = new StackPanel
            {
                Spacing = 2, VerticalAlignment = VerticalAlignment.Center,
                Children = { Look.One(e.Title, 15, true), Look.One(detail) },
            };
            var sign = Sign(e, isDone, isPill);
            var button = Look.Button(Icon.Undo, "撤销", () => undo(e));
            stack.Children.Add(isPill ? Line(sign, words, button) : Look.Row(sign, words, button));
            if (isPill) (capsule = new Capsule(stack, Narrowest, wraps: false)).Undoable(button, sign, words);
        }
        if (question is not null)
        {
            var ask = Look.Text(question);
            ask.Margin = new Thickness(SignWidth + 14, 0, 0, 0); // 跟上面的字对齐
            stack.Children.Add(ask);
        }
        return capsule is null ? stack : capsule;
    }

    private const double SignWidth = 26;

    /// 跟到点弹窗一个意思：小方块带圆圈的是提醒，能勾掉；竖杠是日程，到点就过去。
    /// 几件排在一起时（isAlone 是 false）都占一样宽，字才对得齐。
    public static Control Sign(Event e, bool isDone = false, bool isAlone = true) => e.Kind == Kind.Event && !isDone
        ? new Panel { Width = isAlone ? 3 : SignWidth, Children = { Look.Bar(Look.Of(e.Place), 36) } }
        : new CheckTile(Look.Of(e.Place), isDone) { IsHitTestVisible = false };
}

/// 改和删先问一声。回车或点白的那个就是同意；点叉、按 Esc、往上滑，或者等久了，都是不动。
public sealed class ConfirmPage : Panel, IShaped
{
    private bool isOver;
    private readonly Control agree;
    /// 同意以后要划掉的那些旧字。
    private readonly List<Sweep> struck = [];
    /// 只管数时间，不画出来。
    public FuseLine Fuse { get; } = new(TimeSpan.FromSeconds(15)) { Height = 0, Opacity = 0 };
    public event Action<bool>? Answered;
    public double LeastWidth => 340;
    public bool Wraps => true;
    public Thickness Edge => new(22, 13, 18, 13);

    public ConfirmPage(IReadOnlyList<Change> changes, DateTime now)
    {
        var rows = new StackPanel { Spacing = 14, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (before, after) in changes)
        {
            var words = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            if (after is null)
            {
                // 只划名字。
                words.Children.Add(Struck(Look.Text($"取消「{before.Title}」？", bold: true), TimeSpan.FromMilliseconds(240), 3, before.Title.Length));
                words.Children.Add(Look.Text(before.When(now), 14, color: Look.Dim));
            }
            else
            {
                words.Children.Add(before.Title == after.Title ? Look.Text(after.Title, bold: true) : Turn(before.Title, after.Title, 15));
                if (before.Kind != after.Kind) words.Children.Add(Turn(Called(before.Kind), Called(after.Kind), 14));
                var (was, will) = (before.Moment(now), after.Moment(now));
                // 同一天只写新的钟点，一眼看出改了多少。
                var clock = will.IndexOf(after.Clock, StringComparison.Ordinal);
                if (was != will) words.Children.Add(Turn(was, clock > 0 && before.Start.Date == after.Start.Date && was.StartsWith(will[..clock], StringComparison.Ordinal)
                    ? will[clock..] : will, 14));
                if (before.Alerts != after.Alerts) words.Children.Add(Turn(before.Told, after.Told, 14));
                if (before.Location != after.Location) words.Children.Add(Turn(before.Location, after.Location, 14));
                if (before.Box != after.Box) words.Children.Add(Turn(before.Box is { } b ? $"{b}日历" : null, $"{after.Box}日历", 14));
                if (before.Note != after.Note) words.Children.Add(Turn(before.Note, after.Note, 14));
            }
            rows.Children.Add(Pages.Line(Pages.Sign(before, isAlone: changes.All(c => c.Before.Kind == before.Kind)), words, null));
        }
        agree = Look.Button(Icon.Enter, "同意，也可以按回车", () => Answer(true), main: true);
        Children.Add(Pages.Line(null, rows, new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center,
            Children = { Look.Button(Icon.Cross, "不动", () => Answer(false)), agree },
        }));
        Fuse.Finished += () => Answer(false);
        Children.Add(Fuse);
    }

    private static string Called(Kind kind) => kind == Kind.Event ? "日程" : "提醒";

    /// 旧的灰着，箭头，新的白的。旧的等点了头才划掉。
    private WrapPanel Turn(string? was, string? will, double size)
    {
        var line = new WrapPanel();
        // 一行写不下就只写新的，折成好几行反而看不清。
        if (!string.IsNullOrEmpty(was) && was.Length + (will?.Length ?? 0) <= 22)
        {
            var old = Look.Text(was, size, color: Look.Dim);
            line.Children.Add(Struck(old, TimeSpan.FromMilliseconds(200)));
            var arrow = Look.Text("→", size, color: Look.Dim);
            arrow.Margin = new Thickness(8, 0);
            line.Children.Add(arrow);
        }
        line.Children.Add(Look.Text(will ?? "", size, size > 14));
        return line;
    }

    /// start、length 是划哪几个字，不给就整段划。
    private Panel Struck(TextBlock text, TimeSpan over, int start = 0, int? length = null)
    {
        var sweep = new Sweep(text, over, start, length ?? text.Text!.Length);
        struck.Add(sweep);
        return new Panel { HorizontalAlignment = HorizontalAlignment.Left, Children = { text, sweep } };
    }

    /// 旧字上一道横线从左划到右。
    private sealed class Sweep(TextBlock text, TimeSpan over, int start, int length) : Moving
    {
        private double time = -1;

        protected override bool IsMoving => time >= 0 && time < over.TotalSeconds;
        protected override void Advance(double seconds) => time += seconds;
        public void Start() { time = 0; Wake(); }

        public override void Render(Avalonia.Media.DrawingContext c)
        {
            if (time < 0) return;
            // 名字长了会换行，一行一段接着划。
            var parts = text.TextLayout.HitTestTextRange(start, length).ToList();
            var left = parts.Sum(p => p.Width) * Look.Ease(time / over.TotalSeconds);
            foreach (var part in parts)
            {
                if (left <= 0) break;
                c.FillRectangle(Look.White, new Rect(part.X, part.Y + part.Height * 0.54 - 1, Math.Min(left, part.Width), 2));
                left -= part.Width;
            }
        }
    }

    /// 同意了：按钮按下去一下，旧的划掉。
    private async void Press()
    {
        foreach (var sweep in struck) sweep.Start();
        agree.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("scale(0.86)");
        await Task.Delay(100);
        agree.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("scale(1)");
    }

    public void Answer(bool yes)
    {
        if (isOver) return;
        isOver = true;
        Fuse.IsHeld = true;
        if (yes) Press();
        Answered?.Invoke(yes);
    }
}

/// 到点弹出的那一条，底下一根灰线慢慢变短。提醒能勾掉、能推迟；日程是一道竖杠，看过就行，点一下收走。
public sealed class DuePage : StackPanel, ITurnable, IShaped
{
    private const double SignWidth = 26;
    /// 底下那一条多高：只有线的时候、变成刻度的时候。
    private const double LineRoom = 14, RulerRoom = 40;
    private readonly CheckTile? tile;
    private readonly StrikeText name;
    private readonly RollText time = new();
    private readonly Ruler? ruler;
    private readonly Border foot;
    private readonly bool isTall;
    private bool isOver;
    public FuseLine Fuse { get; }
    public event Action? Completed;
    public event Action<int>? Snoozed;
    public event Action? Dismissed;
    public event Action? Reshaped;
    /// 刻度上跳了一格。
    public event Action<int>? Ticked;

    public DuePage(Reminder reminder, DateTimeOffset now)
    {
        name = new StrikeText(reminder.Title);
        var isEvent = reminder.Kind == Kind.Event;
        var tint = Look.Of(reminder.Calendar);
        // 还没到的往上取整，早到的几秒不算少一分钟。
        var late = (int)Math.Floor((now - reminder.Start).TotalMinutes);
        // 右边写这会儿几点。推迟过、晚弹了的提醒都不提晚了多久，日程才说开始多久了。
        var days = (reminder.Start.Date - now.Date).Days;
        if (reminder.IsAllDay) time.Set(days <= 0 ? "今天" : days == 1 ? "明天" : $"{days} 天后");
        else time.Set(late < 0 || (late > 0 && isEvent) ? Span(Math.Abs(late)) + (late > 0 ? "前" : "后") : $"{now:HH:mm}");
        time.VerticalAlignment = VerticalAlignment.Center;
        time.TextAlignment = Avalonia.Media.TextAlignment.Right;
        // 提醒的钟点会换成「20 分钟后」，位置先留够，标题才不跳。
        if (!isEvent) time.MinWidth = 68;

        var words = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { name } };
        isTall = !string.IsNullOrWhiteSpace(reminder.Note);
        if (isTall) words.Children.Add(Look.One(reminder.Note!.Trim().ReplaceLineEndings(" ")));
        Control sign = isEvent ? Look.Bar(tint, isTall ? 36 : 22) : tile = new CheckTile(tint);
        Children.Add(Pages.Line(sign, words, time));

        Fuse = isEvent ? new FuseLine(ReminderQueue.Stay) : ruler = new Ruler();
        // 跟上面的字对齐。靠上摆，变高时线自己不挪。
        Fuse.Margin = new Thickness((isEvent ? 3 : SignWidth) + 14, 12, 0, 0);
        Fuse.VerticalAlignment = VerticalAlignment.Top;
        foot = new Border { Height = LineRoom, Child = Fuse };
        Children.Add(foot);
        if (ruler is null) return;

        ruler.Morphed += () =>
        {
            foot.Height = ruler.IsRuler ? RulerRoom : LineRoom;
            Reshaped?.Invoke();
        };
        tile!.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
        tile.PointerReleased += (_, e) => { e.Handled = true; Complete(); };
        var (rest, color) = (time.Text, time.Foreground);
        ruler.Stepped += index =>
        {
            time.Set(index == 0 ? rest : $"{ReminderQueue.SnoozeMinutes[index - 1]} 分钟后", index == 0 ? color : Look.White);
            Ticked?.Invoke(index);
        };
        ruler.Chosen += index => Dispatcher.UIThread.Post(() =>
        {
            if (isOver) return;
            // 停在起点就是没推迟，变回倒计时。
            if (index == 0) { ruler.IsRuler = false; return; }
            // 定下了：刻度收走，只留一句定在几分钟，一眼看清。
            ruler.IsRuler = false;
            Fuse.Opacity = 0;
            time.Set($"{ReminderQueue.SnoozeMinutes[index - 1]} 分钟后提醒", Look.White);
            isOver = true;
            Fuse.IsHeld = true;
            Snoozed?.Invoke(ReminderQueue.SnoozeMinutes[index - 1]);
        });
    }

    public double LeastWidth => Pages.Narrowest;
    public bool Wraps => false;
    public Thickness Edge => new(22, isTall ? 14 : 19, 22, isTall ? 14 : 11);

    public void Click()
    {
        if (ruler is not null || isOver) return;
        End();
        Dismissed?.Invoke();
    }

    public int Rightward => 1;

    public bool Turn(double delta, TimeSpan at, Touch touch)
    {
        if (ruler is null) return false;
        if (isOver) return true;
        // 真的滑了才出刻度。鼠标移过来多半是要点圆圈，不打岔。
        ruler.IsRuler = true;
        ruler.Turn(delta);
        return true;
    }

    private static string Span(int minutes) => minutes < 60 ? $"{minutes} 分钟" : minutes < 24 * 60 ? $"{minutes / 60} 小时" : $"{minutes / (24 * 60)} 天";

    public void Complete()
    {
        if (isOver) return;
        End();
        tile?.Fill();
        name.Strike();
        Completed?.Invoke();
    }

    private void End()
    {
        isOver = true;
        Fuse.IsHeld = true;
    }
}
