using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Notch.Core;

namespace Notch;

/// 内容少的页面就是一颗大一点的药丸：宽跟着字走，一行高 48，两行 60。
public interface IShaped
{
    /// 药丸最窄多宽。
    double LeastWidth { get; }
    /// 字太长时换行变成卡片；不然就省略号。
    bool Wraps { get; }
    /// 长成卡片以后多出来的高度。宽不变，上面的东西一点不挪。
    double Extra => 0;
    event Action? Reshaped { add { } remove { } }
    /// 整颗药丸被点了一下。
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
    private const double Big = 16, Small = 14;
    /// 记好了和提醒的药丸最窄这么宽。
    public const double Narrowest = 240;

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
        var words = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center, Children = { Look.Text(title, Big, true) } };
        foreach (var detail in details) if (!string.IsNullOrWhiteSpace(detail)) words.Children.Add(Look.Text(detail, Small, color: Look.Dim));
        return words;
    }

    /// 在听、在想都只有动效，不打字，最后直接跳出卡片。
    public static Control Listening(out Voice voice, Motion motion = Motion.Dot) => voice = new Voice(motion);

    /// 记好了什么，几秒内能撤销。一次说了几件就一件两行，各撤各的。还缺的那句问在最下面。
    public static Control Saved(IReadOnlyList<Event> added, IReadOnlyList<Event> finished, string? question, DateTime now, Action<Event> undo)
    {
        var stack = new StackPanel { Spacing = 18 };
        Capsule? capsule = null;
        var all = added.Concat(finished).ToList();
        // 只有一件、没有要问的，就是一颗两行的药丸。
        var isPill = all.Count == 1 && question is null;
        foreach (var e in all)
        {
            var isDone = finished.Contains(e);
            var detail = isDone ? "做完了" : string.IsNullOrWhiteSpace(e.Location) ? e.Brief(now) : $"{e.Brief(now)} · {e.Location.Trim()}";
            var words = new StackPanel
            {
                Spacing = 5, VerticalAlignment = VerticalAlignment.Center,
                Children = { Look.One(e.Title, Big, true), Look.One(detail) },
            };
            var sign = Sign(e.Kind, isDone);
            var button = Look.Button(Icon.Undo, "撤销", () => undo(e));
            stack.Children.Add(isPill ? Line(sign, words, button) : Look.Row(sign, words, button));
            if (isPill) (capsule = new Capsule(stack, Narrowest, wraps: false)).Undoable(button, sign, words);
        }
        if (question is not null)
        {
            var ask = Look.Text(question, color: Look.Tint);
            ask.Margin = new Thickness(30, 0, 0, 0); // 跟上面的字对齐
            stack.Children.Add(ask);
        }
        return capsule is null ? stack : capsule;
    }

    /// 跟到点弹窗一个意思：圆圈是提醒，能勾掉；竖杠是日程，到点就过去。
    private static Control Sign(Kind kind, bool isDone) => new Panel
    {
        Width = 16, Height = 22, VerticalAlignment = VerticalAlignment.Top,
        Children =
        {
            kind == Kind.Event && !isDone
                ? new Border { Width = 4, Height = 20, CornerRadius = new CornerRadius(2), Background = Look.Tint }
                : new Avalonia.Controls.Shapes.Ellipse { Width = 15, Height = 15, Stroke = Look.Tint, StrokeThickness = 2, Fill = isDone ? Look.Tint : null },
        },
    };
}

/// 改和删先问一声。回车或点亮着的那个就是同意；点叉、按 Esc、往上滑，或者等线走完，都是不动。
public sealed class ConfirmPage : StackPanel
{
    private bool isOver;
    private readonly Control agree;
    /// 同意以后要划掉的那些旧字。
    private readonly List<Sweep> struck = [];
    public FuseLine Fuse { get; } = new(TimeSpan.FromSeconds(15));
    public event Action<bool>? Answered;

    public ConfirmPage(IReadOnlyList<Change> changes, DateTime now)
    {
        var rows = new StackPanel { Spacing = 16, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (before, after) in changes)
        {
            var words = new StackPanel { Spacing = 6 };
            if (after is null)
            {
                // 只划名字。
                words.Children.Add(Struck(Look.Text($"取消「{before.Title}」？", 16, true), TimeSpan.FromMilliseconds(240), 3, before.Title.Length));
                words.Children.Add(Look.Text(before.When(now), 14, color: Look.Dim));
            }
            else
            {
                words.Children.Add(before.Title == after.Title ? Look.Text(after.Title, 16, true) : Turn(before.Title, after.Title, 16));
                if (before.Kind != after.Kind) words.Children.Add(Turn(Called(before.Kind), Called(after.Kind), 14));
                var (was, will) = (before.When(now), after.When(now));
                // 同一天只写新的钟点，一眼看出改了多少。
                if (was != will) words.Children.Add(Turn(was, before.Start.Date == after.Start.Date && will.StartsWith(was.Split(' ')[0], StringComparison.Ordinal)
                    ? will[(will.IndexOf($"{after.Start:HH:mm}", StringComparison.Ordinal))..] : will, 14));
                if (before.Location != after.Location) words.Children.Add(Turn(before.Location, after.Location, 14));
                if (before.Note != after.Note) words.Children.Add(Turn(before.Note, after.Note, 14));
            }
            rows.Children.Add(words);
        }
        agree = Look.Button(Icon.Enter, "同意，也可以按回车", () => Answer(true), main: true);
        Children.Add(Look.Row(null, rows, new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center,
            Children = { Look.Button(Icon.Cross, "不动", () => Answer(false)), agree },
        }));
        Fuse.Margin = new Thickness(0, 16, 0, 0);
        Fuse.Finished += () => Answer(false);
        Children.Add(Fuse);
    }

    private static string Called(Kind kind) => kind == Kind.Event ? "日程" : "提醒";

    /// 旧的划掉，箭头，新的亮着。
    private WrapPanel Turn(string? was, string? will, double size)
    {
        var line = new WrapPanel();
        if (!string.IsNullOrEmpty(was))
        {
            var old = Look.Text(was, size, color: Look.Dim);
            old.TextDecorations = Avalonia.Media.TextDecorations.Strikethrough;
            line.Children.Add(Struck(old, TimeSpan.FromMilliseconds(200)));
            var arrow = Look.Text("→", size, color: Look.Dim);
            arrow.Margin = new Thickness(8, 0);
            line.Children.Add(arrow);
        }
        line.Children.Add(Look.Text(will ?? "", size, true, Look.Tint));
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
                c.FillRectangle(Look.Tint, new Rect(part.X, part.Y + part.Height * 0.54 - 1, Math.Min(left, part.Width), 2));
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

/// 到点弹出的那一条。提醒有圆圈，能勾掉、能推迟；日程是一道竖杠，看过就行，点一下收走。
/// 倒计时就是圆圈自己、竖杠自己在变短。
public sealed class DuePage : StackPanel, ITurnable, IShaped
{
    /// 刻度那一块的高。
    private const double RulerRoom = 42;
    private readonly CheckTile tile = new();
    private readonly StrikeText name;
    private readonly RollText time = new();
    private readonly Ruler? ruler;
    private readonly Border? fold;
    private readonly DispatcherTimer hover = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private bool isPointed, isOver;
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
        // 还没到的往上取整，早到的几秒不算少一分钟。
        var late = (int)Math.Floor((now - reminder.Start).TotalMinutes);
        // 右边写这会儿几点。推迟过、晚弹了的提醒都不提晚了多久，日程才说开始多久了。
        time.Set(late < 0 || (late > 0 && isEvent) ? Span(Math.Abs(late)) + (late > 0 ? "前" : "后") : $"{now:HH:mm}");
        time.VerticalAlignment = VerticalAlignment.Center;
        time.TextAlignment = Avalonia.Media.TextAlignment.Right;
        // 提醒的钟点会换成「20 分钟后」，位置先留够，标题才不跳。
        if (!isEvent) time.MinWidth = 68;

        var words = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center, Children = { name } };
        if (!string.IsNullOrWhiteSpace(reminder.Note)) words.Children.Add(Look.One(reminder.Note.Trim().ReplaceLineEndings(" ")));
        var bar = isEvent ? new EventBar() : null;
        Children.Add(Pages.Line(bar is null ? tile : bar, words, time));

        if (isEvent)
        {
            LeastWidth = Pages.Narrowest;
            // 只管数时间，不画出来。
            Fuse = new FuseLine(ReminderQueue.Stay) { Height = 0, Opacity = 0 };
            Fuse.Moved += left => bar!.Remaining = left;
            Children.Add(Fuse);
            return;
        }
        // 窄了刻度摆不开。
        LeastWidth = 300;
        // 靠上摆：收起来时外面那层高是 0，居中的话刻度会往上跳。
        Fuse = ruler = new Ruler { Margin = new Thickness(57, 12, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        Fuse.Moved += left => tile.Remaining = left;
        fold = new Border { Height = 0, Child = ruler };
        Children.Add(fold);
        ruler.Morphed += () =>
        {
            fold.Height = ruler.IsRuler ? RulerRoom : 0;
            Reshaped?.Invoke();
        };
        tile.PointerReleased += (_, e) => { e.Handled = true; Complete(); };
        hover.Tick += (_, _) => { hover.Stop(); if (!isOver) ruler.IsRuler = true; };
        var (rest, color) = (time.Text, time.Foreground);
        ruler.Stepped += index =>
        {
            time.Set(index == 0 ? rest : $"{ReminderQueue.SnoozeMinutes[index - 1]} 分钟后", index == 0 ? color : Look.Tint);
            Ticked?.Invoke(index);
        };
        ruler.Chosen += index => Dispatcher.UIThread.Post(() =>
        {
            if (isOver) return;
            if (index == 0) { if (!isPointed) ruler.IsRuler = false; return; }
            isOver = true;
            Fuse.IsHeld = true;
            Snoozed?.Invoke(ReminderQueue.SnoozeMinutes[index - 1]);
        });
    }

    public double LeastWidth { get; }
    public bool Wraps => false;
    public double Extra => fold?.Height ?? 0;

    public void Click()
    {
        if (ruler is not null || isOver) return;
        End();
        Dismissed?.Invoke();
    }

    /// 鼠标在不在弹窗上。进来停一下，长出刻度。
    public bool IsPointed
    {
        set
        {
            if (isPointed == value || ruler is null) return;
            isPointed = value;
            if (value) hover.Start();
            else
            {
                hover.Stop();
                if (!ruler.IsPending && !isOver) ruler.IsRuler = false;
            }
        }
    }

    public int Rightward => 1;

    public bool Turn(double delta, TimeSpan at, Touch touch)
    {
        if (ruler is null) return false;
        if (isOver) return true;
        hover.Stop();
        ruler.IsRuler = true;
        ruler.Turn(delta);
        return true;
    }

    /// 日程左边那道杠：从上往下一点点变短，底下留一根淡的。
    private sealed class EventBar : Control
    {
        private static readonly Avalonia.Media.IBrush Faint = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromArgb(64, 176, 204, 255));
        private double remaining = 1;

        public EventBar() => (Width, MinHeight) = (4, 24);

        public double Remaining
        {
            set { remaining = value; InvalidateVisual(); }
        }

        public override void Render(Avalonia.Media.DrawingContext c)
        {
            var (width, height) = (Bounds.Width, Bounds.Height);
            c.DrawRectangle(Faint, null, new Rect(0, 0, width, height), 2, 2);
            var lit = height * remaining;
            if (lit > 0.5) c.DrawRectangle(Look.Tint, null, new Rect(0, height - lit, width, lit), 2, 2);
        }
    }

    private static string Span(int minutes) => minutes < 60 ? $"{minutes} 分钟" : $"{minutes / 60} 小时";

    public void Complete()
    {
        if (isOver) return;
        End();
        tile.Fill();
        name.Strike();
        Completed?.Invoke();
    }

    private void End()
    {
        isOver = true;
        hover.Stop();
        Fuse.IsHeld = true;
    }
}
