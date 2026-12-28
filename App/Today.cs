using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Notch.Core;

namespace Notch;

/// 鼠标停在刘海上出来的清单：一天一页，左右滑换天。
public sealed class TodayPage : StackPanel, ITurnable
{
    private const int Days = 7, Plenty = 6;
    /// 鼠标停着的那行，底色往两边多出这么宽。
    private const double Bleed = 8;
    /// 三列：钟点、记号、名字。
    private const double TimeWidth = 46, MarkWidth = 16, Gap = 14, NameLeft = TimeWidth + MarkWidth + Gap * 2;
    private static readonly IBrush Quiet = new SolidColorBrush(Color.FromArgb(64, 255, 255, 255));
    private static readonly IBrush Highlight = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255));

    private readonly Agenda agenda;
    private readonly Func<DateTime> clock;
    private readonly string talkKey;
    private readonly Func<Event, DateTime, Action?> finish;
    private readonly Action<MediaCommand> send;
    private readonly Flip flip = new(Days);
    /// body 自己在管高度的动画，左右偏放在它外面。
    private readonly Panel mover = new();
    /// 手停了以后，把拉偏的一点弹回去。
    private readonly DispatcherTimer loosen = new() { Interval = TimeSpan.FromMilliseconds(130) };
    private readonly TextBlock title = Look.One("", 20, true);
    private readonly Border[] dots = new Border[Days];
    private readonly Gliding body = new();
    private readonly Gliding music = new();
    private Control? current;
    private object[] shownRows = [];
    /// 刚勾掉、还没收走的，数据里已经没有了，这里先留着。
    private readonly Dictionary<(string, DateTime), Item> completing = [];
    private readonly Dictionary<(string, DateTime), (Entry Entry, Row Row)> rows = [];
    private MediaSession? media;
    private byte[]? cover;
    private Avalonia.Media.Imaging.Bitmap? picture;
    private Ring? ring;
    private object? shownMedia;

    private sealed record Item(Event Event, DateTime At, string Time, bool IsShelved);
    private sealed record Entry(Item Item, bool IsPast, bool IsNext);

    /// 换了一天。
    public event Action<int>? Ticked;

    /// finish 勾掉一件，返回怎么撤销；没存上是 null。
    public TodayPage(Agenda agenda, Func<DateTime> clock, string talkKey, Func<Event, DateTime, Action?> finish, Action<MediaCommand> send)
    {
        (this.agenda, this.clock, this.talkKey, this.finish, this.send) = (agenda, clock, talkKey, finish, send);
        var week = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            // 点的范围比点本身大，让回去，最后一个点才对得齐右边。
            Margin = new Thickness(0, 0, -6, 0),
        };
        for (var i = 0; i < Days; i++)
        {
            var day = i;
            dots[i] = new Border
            {
                Width = 6, Height = 6, CornerRadius = new CornerRadius(3),
                Transitions = [Look.Glide(Layoutable.WidthProperty, 220)],
            };
            var target = new Border { Width = 18, Height = 28, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand), Child = dots[i] };
            target.PointerReleased += (_, e) => { e.Handled = true; flip.Jump(day); };
            week.Children.Add(target);
        }
        Children.Add(new Panel { Height = 28, Children = { title, week } });
        body.Margin = new Thickness(-Bleed, 10, -Bleed, 0);
        mover.Children.Add(body);
        mover.RenderTransform = Shift(0);
        mover.Transitions = [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(140), Easing = new CubicEaseOut() }];
        loosen.Tick += (_, _) => { loosen.Stop(); mover.RenderTransform = Shift(0); };
        Children.Add(mover);
        Children.Add(music);
        var viewed = 0;
        flip.Bumped += way => _ = BumpAsync(way);
        flip.Stepped += day =>
        {
            var direction = Math.Sign(day - viewed);
            viewed = day;
            Refresh(direction);
            Ticked?.Invoke(day);
        };
        Refresh(0);
    }

    public int Rightward => -1;

    public bool Turn(double delta, TimeSpan at, Touch touch)
    {
        flip.Feed(delta, at, touch);
        // 跟着手指偏一点，没滑够就弹回来，翻过去了也归位。
        mover.RenderTransform = Shift(-Pulled * flip.Pull);
        loosen.Stop();
        loosen.Start();
        return true;
    }

    /// 到头了：往外让一点马上回来，一口气走完。
    private Task BumpAsync(int way)
    {
        static KeyFrame At(double cue, double x) => new()
        {
            Cue = new Cue(cue), Setters = { new Avalonia.Styling.Setter(TranslateTransform.XProperty, x) },
            // 出去得快，回来得慢，中间不停。
            KeySpline = new KeySpline(0.2, 0.6, 0.35, 1),
        };
        return new Animation
        {
            Duration = TimeSpan.FromMilliseconds(320), FillMode = FillMode.Forward,
            Children = { At(0, 0), At(0.28, -10 * way), At(1, 0) },
        }.RunAsync(body);
    }

    /// 直接翻到第几天。
    public void Jump(int day) => flip.Jump(day);

    private const double Pulled = 16;
    private static Avalonia.Media.Transformation.TransformOperations Shift(double x) =>
        Avalonia.Media.Transformation.TransformOperations.Parse(FormattableString.Invariant($"translateX({x:0.##}px)"));

    public MediaSession? Media
    {
        set
        {
            media = value;
            ShowMedia();
        }
    }

    /// 事情或者时间变了。看着的那天、鼠标停的那行、没放完的动画都不动。
    public void Update() => Refresh(0);

    private List<Item> Items(DateTime day, DateTime now)
    {
        var isToday = day == now.Date;
        var items = agenda.Day(day, now).Select(x => new Item(x.Event, x.At, x.At.Date == day ? $"{x.At:HH:mm}" : "之前的", false)).ToList();
        if (isToday) items.AddRange(agenda.Shelved.Select(e => new Item(e, e.Start, "放着", true)));
        foreach (var (key, item) in completing)
            if ((item.IsShelved || item.Time == "之前的" ? isToday : item.At.Date == day) && !items.Any(i => (i.Event.Id, i.At) == key))
                items.Add(item);
        return [.. items.OrderBy(i => i.IsShelved).ThenBy(i => i.At).ThenBy(i => i.Event.Id)];
    }

    private void Refresh(int direction)
    {
        var now = clock();
        var day = now.Date.AddDays(flip.Index);
        title.Text = Event.DayName(day, now);
        for (var i = 0; i < Days; i++)
        {
            var date = now.Date.AddDays(i);
            var has = agenda.Day(date, now).Count > 0 || (i == 0 && agenda.Shelved.Count > 0);
            dots[i].Background = has ? Look.Tint : Quiet;
            dots[i].Width = i == flip.Index ? 16 : 6;
        }

        var items = Items(day, now);
        var timed = items.Where(i => !i.IsShelved).ToList();
        // 事多时省掉过去了的日程，它们没什么要做的了。还要做的全列出来。
        var gone = timed.Where(i => i.Event.Kind == Kind.Event && i.At < now).Take(Math.Max(0, items.Count - Plenty)).ToHashSet();
        var kept = items.Where(i => !gone.Contains(i)).ToList();
        var next = timed.FirstOrDefault(i => flip.Index == 0 && i.At >= now);
        var entries = kept.Select(i => new Entry(i, !i.IsShelved && i.Event.Kind == Kind.Event && i.At < now, i == next)).ToList();
        // 圆点插在过去的和没到的中间。
        var bead = flip.Index == 0 ? entries.Count(e => !e.Item.IsShelved && e.Item.At < now) : -1;

        object[] signature = [day, bead, .. entries];
        if (direction == 0 && signature.SequenceEqual(shownRows)) { ShowMedia(); return; }
        shownRows = signature;
        // 换了一天，行都重新做，免得带着上回鼠标停过的样子；正在收走的那行留着。
        if (direction != 0) foreach (var key in rows.Keys.Except(completing.Keys).ToList()) rows.Remove(key);
        var height = body.Bounds.Height;
        var page = Page(day, entries, bead);
        if (direction == 0 || current is null)
        {
            body.Children.Clear();
            body.Children.Add(page);
        }
        else _ = SlideAsync(current, page, direction);
        current = page;
        body.Glide(height, page);
        ShowMedia();
    }

    /// 旧的一天滑出去，新的滑进来。
    private async Task SlideAsync(Control old, Control page, int direction)
    {
        // 滑着的时候鼠标正停在上面，那一行等滑完再展开。
        old.IsHitTestVisible = page.IsHitTestVisible = false;
        // 上一次还没滑完就又滑了，更早的那页直接拿掉。
        foreach (var gone in body.Children.Where(c => c != old).ToList()) body.Children.Remove(gone);
        body.Children.Add(page);
        await Task.WhenAll(Move(old, 0, -24 * direction, old.Opacity, 0), Move(page, 24 * direction, 0, 0, 1));
        body.Children.Remove(old);
        if (current == page) page.IsHitTestVisible = true;

        static Task Move(Control part, double from, double to, double was, double will)
        {
            KeyFrame At(double cue, double x, double opacity) => new()
            {
                Cue = new Cue(cue),
                Setters = { new Avalonia.Styling.Setter(TranslateTransform.XProperty, x), new Avalonia.Styling.Setter(OpacityProperty, opacity) },
            };
            return new Animation
            {
                Duration = TimeSpan.FromMilliseconds(220), Easing = new CubicEaseOut(), FillMode = FillMode.Forward,
                Children = { At(0, from, was), At(1, to, will) },
            }.RunAsync(part);
        }
    }

    private Control Page(DateTime day, List<Entry> entries, int bead)
    {
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        var marks = new List<Control>();
        for (var i = 0; i <= entries.Count; i++)
        {
            if (i == bead && entries.Count > 0)
            {
                var now = new Bead();
                marks.Add(now);
                stack.Children.Add(Columns(20, null, now, null));
            }
            if (i == entries.Count) break;
            var entry = entries[i];
            var key = (entry.Item.Event.Id, entry.Item.At);
            // 同一件事原样留着那一行，鼠标停着的和划到一半的都不重来。
            var row = rows.TryGetValue(key, out var old) && old.Entry == entry ? old.Row : Build(entry);
            rows[key] = (entry, row);
            (row.Parent as Panel)?.Children.Remove(row);
            var isFirstShelved = entry.Item.IsShelved && (i == 0 || !entries[i - 1].Item.IsShelved);
            row.Margin = new Thickness(0, isFirstShelved ? 12 : 0, 0, 0);
            if (!entry.Item.IsShelved) marks.Add(row.Mark);
            stack.Children.Add(row);
        }
        if (entries.Count == 0)
        {
            var isToday = day == clock().Date;
            var nothing = Look.One(isToday ? "今天没别的事" : $"{Event.DayName(day, clock())}没有安排", 15);
            // 别的日子那一页什么记号都没有，字就顶到左边。
            nothing.VerticalAlignment = VerticalAlignment.Center;
            stack.Children.Add(isToday ? Columns(36, null, new Bead(), nothing) : new Panel { Height = 36, Children = { nothing } });
            if (isToday)
            {
                var hint = Look.One($"按住 {talkKey} 说一句");
                hint.Margin = new Thickness(NameLeft, 2, 0, 0);
                stack.Children.Add(hint);
            }
        }
        return new Panel { Margin = new Thickness(Bleed, 0), VerticalAlignment = VerticalAlignment.Top, Children = { stack, new Thread(stack, marks) } };
    }

    private static Grid Columns(double height, Control? time, Control? mark, Control? name)
    {
        var grid = new Grid { Height = height, ColumnDefinitions = new($"{TimeWidth},{MarkWidth},*"), ColumnSpacing = Gap };
        Add(time, 0);
        Add(mark, 1);
        Add(name, 2);
        return grid;

        void Add(Control? part, int column)
        {
            if (part is null) return;
            part.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(part, column);
            grid.Children.Add(part);
        }
    }

    /// 清单里的一行：上面是三列，鼠标停上去在下面展开地点和备注。
    private sealed class Row : Panel
    {
        public required Control Mark { get; init; }
    }

    private Row Build(Entry entry)
    {
        var (item, isPast, isNext) = entry;
        var e = item.Event;
        var name = new StrikeText(e.Title, 15, isNext);
        Tick? tick = null;
        Control mark;
        if (e.Kind == Kind.Event)
            mark = new Border { Width = 4, Height = 16, CornerRadius = new CornerRadius(2), Background = Look.Tint, HorizontalAlignment = HorizontalAlignment.Center };
        else mark = tick = new Tick(item.IsShelved) { HorizontalAlignment = HorizontalAlignment.Center };

        var detail = string.Join(" · ", new[] { e.Location, e.Note }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim().ReplaceLineEndings(" ")));
        var more = Look.One(detail);
        more.Margin = new Thickness(NameLeft, -4, 0, 0);
        more.VerticalAlignment = VerticalAlignment.Top;
        var fold = Look.Fold(more, 0);
        var top = Columns(36, Look.One(item.Time), mark, name);
        var lines = new StackPanel { Children = { top, fold } };
        var back = new Border { CornerRadius = new CornerRadius(10), Margin = new Thickness(-Bleed, 0) };
        var whole = new Border { Child = lines, Opacity = isPast ? 0.45 : 1 };
        var row = new Row { Mark = mark, Background = Brushes.Transparent, Children = { back, whole } };
        row.PointerEntered += (_, _) =>
        {
            back.Background = Highlight;
            if (detail.Length > 0) (fold.Height, fold.Opacity) = (22, 1);
        };
        row.PointerExited += (_, _) =>
        {
            back.Background = null;
            (fold.Height, fold.Opacity) = (0, 0);
        };

        // 重复的事，还没轮到的那次不能勾，不然前面几次会一起算做完。
        var isTappable = e.Repeat == Repeat.None || item.At.Date <= clock().Date || item.At == e.Current(clock());
        if (tick is null || !isTappable) return row;
        var key = (e.Id, item.At);
        Action? undo = null;
        DispatcherTimer? leaving = null;
        // 点的地方比圆圈大。
        var hit = new Border
        {
            Width = 30, Height = 36, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand),
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(TimeWidth + Gap - 7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top,
        };
        row.Children.Add(hit);
        hit.PointerReleased += (_, args) =>
        {
            args.Handled = true;
            if (leaving is not null)
            {
                leaving.Stop();
                leaving = null;
                tick.IsDone = false;
                name.Restore();
                undo?.Invoke();
                completing.Remove(key);
                Refresh(0);
                return;
            }
            // 先记下这行要留着，存盘的时候清单马上会刷新。
            completing[key] = item;
            if ((undo = finish(e, item.At)) is null) { completing.Remove(key); return; }
            tick.IsDone = true;
            name.Strike();
            leaving = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.9) };
            leaving.Tick += async (_, _) =>
            {
                leaving!.Stop();
                leaving = null;
                hit.IsHitTestVisible = false;
                // 收的时候底色和串着它的线先撤掉，不然会剩半截。
                back.Background = null;
                tick.IsLeaving = true;
                row.Height = row.Bounds.Height;
                row.ClipToBounds = true;
                row.Transitions = [Look.Glide(Layoutable.HeightProperty, 200), Look.Glide(Visual.OpacityProperty, 200)];
                (row.Height, row.Opacity, row.Margin) = (0, 0, default);
                await Task.Delay(220);
                completing.Remove(key);
                rows.Remove(key);
                Refresh(0);
            };
            leaving.Start();
        };
        return row;
    }

    private void ShowMedia()
    {
        if (ring is not null) ring.Session = media;
        var now = media is null ? null : (object)(media.Title, media.Artist, media.AppName, media.Kind, media.IsPlaying);
        var isSameCover = (media?.Cover ?? []).AsSpan().SequenceEqual(cover ?? []);
        if (Equals(now, shownMedia) && isSameCover) return;
        shownMedia = now;
        var height = music.Bounds.Height;
        if (!isSameCover)
        {
            cover = media?.Cover;
            picture?.Dispose();
            picture = cover is null ? null : new Avalonia.Media.Imaging.Bitmap(new MemoryStream(cover));
        }
        music.Children.Clear();
        ring = null;
        if (media is null) { music.Glide(height, null); return; }

        var art = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(8), ClipToBounds = true, Background = Look.Glass };
        if (picture is not null) art.Background = new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
        else art.Child = Look.Picture(media.Kind == MediaKind.Music ? Icon.Note : Icon.Play, Look.Dim);
        var words = new StackPanel
        {
            Spacing = 3, VerticalAlignment = VerticalAlignment.Center,
            Children = { Look.One(media.Title, 15, color: Look.White), Look.One(media.Artist.Length > 0 ? media.Artist : media.AppName) },
        };
        var pause = Look.Button(media.IsPlaying ? Icon.Pause : Icon.Play, media.IsPlaying ? "暂停" : "播放", () => send(MediaCommand.PlayPause));
        ring = new Ring { Session = media };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center,
            Children = { new Panel { Width = 38, Height = 38, Children = { ring, pause } } },
        };
        if (media.Kind == MediaKind.Music) buttons.Children.Add(Look.Button(Icon.Next, "下一首", () => send(MediaCommand.Next)));
        var line = Look.Row(art, words, buttons);
        line.Margin = new Thickness(0, 18, 0, 0);
        music.Children.Add(line);
        music.Glide(height, line);
    }

    /// 里面的东西换了，高度从原来的慢慢变到新的，黑块才跟得顺。
    private sealed class Gliding : Panel
    {
        private int turn;

        public Gliding() => ClipToBounds = true;

        public async void Glide(double from, Control? next)
        {
            var mine = ++turn;
            Transitions = null;
            Height = double.NaN;
            // 还没摆出来过，没什么好过渡的。
            if (Bounds.Width == 0) return;
            next?.Measure(new Size(Bounds.Width, double.PositiveInfinity));
            var to = next?.DesiredSize.Height ?? 0;
            if (Math.Abs(to - from) < 0.5) return;
            Height = from;
            Transitions = [Look.Glide(HeightProperty, 220)];
            Height = to;
            await Task.Delay(240);
            if (mine != turn) return;
            Transitions = null;
            Height = double.NaN;
        }
    }

    /// 从第一个记号穿到最后一个的细线，到记号跟前断开，像串起来的珠子。
    private sealed class Thread : Control
    {
        private readonly List<Control> marks;
        private static readonly IBrush Faint = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255));

        public Thread(Control under, List<Control> marks)
        {
            this.marks = marks;
            IsHitTestVisible = false;
            under.LayoutUpdated += (_, _) => InvalidateVisual();
        }

        public override void Render(DrawingContext c)
        {
            (Point Center, double Half)? last = null;
            foreach (var mark in marks)
            {
                if (mark is Tick { IsLeaving: true }) continue;
                if (mark.TranslatePoint(new Point(mark.Bounds.Width / 2, mark.Bounds.Height / 2), this) is not { } center) continue;
                var half = mark.Bounds.Height / 2 + 3;
                if (last is { } from && center.Y - half > from.Center.Y + from.Half)
                    c.FillRectangle(Faint, new Rect(center.X - 0.75, from.Center.Y + from.Half, 1.5, center.Y - half - from.Center.Y - from.Half));
                last = (center, half);
            }
        }
    }

    /// 现在：一颗慢慢呼吸的圆点。
    private sealed class Bead : Moving
    {
        private double time;

        public Bead() => (Width, Height, HorizontalAlignment) = (11, 11, HorizontalAlignment.Center);

        protected override bool IsMoving => true;
        protected override void Advance(double seconds) => time += seconds;

        public override void Render(DrawingContext c)
        {
            var radius = 4 + 0.75 * (1 - Math.Cos(time * 2 * Math.PI / 2.4));
            c.DrawEllipse(Look.Tint, null, new Point(5.5, 5.5), radius, radius);
        }
    }

    /// 能点的圆圈。放着的是虚线。
    private sealed class Tick : Moving
    {
        private readonly bool isDashed;
        private bool isDone;
        private double time = 1;

        public Tick(bool isDashed)
        {
            this.isDashed = isDashed;
            Width = Height = 14;
        }

        public bool IsLeaving { get; set; }

        public bool IsDone
        {
            set { isDone = value; time = 0; Wake(); }
        }

        protected override bool IsMoving => time < 0.3;
        protected override void Advance(double seconds) => time += seconds;

        public override void Render(DrawingContext c)
        {
            var center = new Point(7, 7);
            var pen = new Pen(Look.Tint, 1.6, isDashed && !isDone ? new DashStyle([1.8, 1.6], 0) : null);
            c.DrawEllipse(null, pen, center, 6.2, 6.2);
            var fill = isDone ? 7 * Look.Ease(time / 0.3) : 0;
            if (fill > 0) c.DrawEllipse(Look.Tint, null, center, fill, fill);
        }
    }

    /// 暂停按钮外面那圈进度，一秒走一下就够了。
    private sealed class Ring : Control
    {
        private readonly DispatcherTimer second = new() { Interval = TimeSpan.FromSeconds(1) };
        private MediaSession? session;

        public Ring()
        {
            IsHitTestVisible = false;
            second.Tick += (_, _) => InvalidateVisual();
        }

        public MediaSession? Session
        {
            set { session = value; InvalidateVisual(); }
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            second.Start();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            second.Stop();
            base.OnDetachedFromVisualTree(e);
        }

        public override void Render(DrawingContext c)
        {
            if (session is not { Duration.Ticks: > 0 } s) return;
            var at = s.Position + (s.IsPlaying ? DateTimeOffset.Now - s.At : default);
            var part = Math.Clamp(at / s.Duration, 0, 0.999);
            if (part <= 0) return;
            var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
            const double radius = 18;
            Point On(double turn) => center + new Point(Math.Sin(turn * 2 * Math.PI) * radius, -Math.Cos(turn * 2 * Math.PI) * radius);
            var arc = new StreamGeometry();
            using (var g = arc.Open())
            {
                g.BeginFigure(On(0), false);
                g.ArcTo(On(part), new Size(radius, radius), 0, part > 0.5, SweepDirection.Clockwise);
            }
            c.DrawGeometry(null, new Pen(Look.Tint, 2, lineCap: PenLineCap.Round), arc);
        }
    }
}
