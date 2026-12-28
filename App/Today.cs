using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Notch.Core;

namespace Notch;

/// 鼠标停在顶上出来的日程：左边一排日子，右边是那天的事，左右滑换天。
public sealed class TodayPage : Panel, ITurnable, IWide
{
    private const int Days = 7, Plenty = 6;
    /// 一排露出 7 天，看着的那天一直在中间的白圆里。
    private const int Around = 3;
    private const double DayWidth = 38, StripLeft = 22, Middle = 300, ListLeft = 322, Right = 26, ListTop = 26, Bleed = EventRows.Bleed;
    private static readonly IBrush Rule = new SolidColorBrush(Color.FromRgb(38, 38, 40));
    private static readonly IBrush Number = new SolidColorBrush(Color.FromRgb(214, 214, 218));

    private readonly Agenda agenda;
    private readonly Func<DateTime> clock;
    private readonly EventRows lines;
    private readonly Flip flip = new(Days);
    private readonly TextBlock title = new()
    {
        FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = Look.White, Margin = new Thickness(26, 20, 0, 0),
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
    };
    private readonly Canvas strip = new() { Height = 56, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly (TextBlock Name, TextBlock Number)[] cells = new (TextBlock, TextBlock)[Days + Around * 2];
    /// body 自己在管高度的动画，左右偏放在它外面。
    private readonly Panel mover = new()
    {
        Margin = new Thickness(ListLeft - Bleed, ListTop, Right - Bleed, 28), VerticalAlignment = VerticalAlignment.Top,
    };
    private readonly Gliding body = new();
    private bool isPulled;
    /// 手停了以后，把拉偏的一点弹回去。
    private readonly DispatcherTimer loosen = new() { Interval = TimeSpan.FromMilliseconds(130) };
    private Control? current;
    private object[] shownRows = [];
    private readonly Dictionary<(string, DateTime), (EventEntry Entry, EventRows.Row Row)> rows = [];

    /// 换了一天。
    public event Action<int>? Ticked;

    public Size Card => new(640, 180);

    /// finish 勾掉一件，返回怎么撤销；没存上是 null。
    public TodayPage(Agenda agenda, Func<DateTime> clock, Func<Event, DateTime, Action?> finish)
    {
        (this.agenda, this.clock) = (agenda, clock);
        // 事多了往下长。
        (Width, MinHeight, ClipToBounds) = (Card.Width, Card.Height, true);
        lines = new EventRows(clock, finish, gone =>
        {
            if (gone is { } key) rows!.Remove(key);
            Refresh(0);
        });
        for (var i = 0; i < cells.Length; i++)
        {
            var day = i - Around;
            var name = Look.Text("", 13, color: Look.Dim);
            var number = Look.Text("", 16, color: Number);
            foreach (var (text, top, height) in new[] { (name, 0.0, 18.0), (number, 24, 28) })
            {
                text.HorizontalAlignment = HorizontalAlignment.Center;
                var cell = new Panel { Width = DayWidth, Height = height, Children = { text } };
                Canvas.SetLeft(cell, i * DayWidth);
                Canvas.SetTop(cell, top);
                strip.Children.Add(cell);
            }
            cells[i] = (name, number);
            // 过去的日子只是摆着看。
            if (day is < 0 or >= Days) continue;
            var hit = new Border { Width = DayWidth, Height = 56, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand) };
            Canvas.SetLeft(hit, i * DayWidth);
            hit.PointerReleased += (_, e) => { e.Handled = true; flip.Jump(day); };
            strip.Children.Add(hit);
        }
        strip.Width = cells.Length * DayWidth;
        Children.Add(title);
        Children.Add(new Panel
        {
            Width = DayWidth * (Around * 2 + 1), Height = 56, Margin = new Thickness(StripLeft, 66, 0, 0), ClipToBounds = true,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Children =
            {
                new Border
                {
                    Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = Brushes.White,
                    Margin = new Thickness(0, 24, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                },
                strip,
            },
        });
        Children.Add(new Border { Width = 1, Background = Rule, Margin = new Thickness(Middle, 22, 0, 22), HorizontalAlignment = HorizontalAlignment.Left });
        mover.Children.Add(body);
        Children.Add(mover);
        Slide(0, isSmooth: false);
        loosen.Tick += (_, _) => SpringBack();
        var viewed = 0;
        flip.Stepped += day =>
        {
            var direction = Math.Sign(day - viewed);
            viewed = day;
            Refresh(direction);
            Slide(0, isSmooth: true);
            Ticked?.Invoke(day);
        };
        Refresh(0);
    }

    public int Rightward => -1;

    public bool Turn(double delta, TimeSpan at, Touch touch)
    {
        flip.Feed(delta, at, touch);
        loosen.Stop();
        if (flip.Pull == 0) { SpringBack(); return true; }
        // 手指拉着就一直跟着，不自己回去。
        Slide(-Pulled * flip.Pull, isSmooth: false);
        isPulled = true;
        if (touch is not (Touch.Began or Touch.Moving)) loosen.Start();
        return true;
    }

    /// 手指离开了：到头的马上弹回去；还没到头的等一下，惯性可能会把它带过去。
    public void Release()
    {
        if (flip.Release()) SpringBack();
        else if (isPulled) loosen.Start();
    }

    private void SpringBack()
    {
        loosen.Stop();
        if (!isPulled) return;
        Slide(0, isSmooth: true);
    }

    /// 直接翻到第几天。
    public void Jump(int day) => flip.Jump(day);

    private const double Pulled = 16;

    /// 日子和右边的事一起偏一点；看着的那天挪到白圆里。
    private void Slide(double pull, bool isSmooth)
    {
        if (pull == 0) isPulled = false;
        foreach (var (part, x) in new[] { ((Control)strip, pull - DayWidth * flip.Index), (mover, pull) })
        {
            part.Transitions = !isSmooth ? null :
                [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(300), Easing = new CubicEaseOut() }];
            part.RenderTransform = TransformOperations.Parse(FormattableString.Invariant($"translateX({x:0.##}px)"));
        }
    }

    /// 事情或者时间变了。看着的那天、鼠标停的那行、没放完的动画都不动。
    public void Update() => Refresh(0);

    /// 一整天的事，今天一整天都不算过去。
    private static bool IsPast(EventItem item, DateTime now) => item.At + (item.Event.IsAllDay ? TimeSpan.FromDays(1) : default) <= now;

    private List<EventItem> Items(DateTime day, DateTime now)
    {
        var isToday = day == now.Date;
        var items = agenda.Day(day, now).Select(x => new EventItem(x.Event, x.At, x.At.Date == day ? x.Event.IsAllDay ? "全天" : $"{x.At:HH:mm}" : "之前的", false)).ToList();
        if (isToday) items.AddRange(agenda.Shelved.Select(e => new EventItem(e, e.Start, "放着", true)));
        foreach (var (key, item) in lines.Completing)
            if ((item.IsShelved || item.Time == "之前的" ? isToday : item.At.Date == day) && !items.Any(i => (i.Event.Id, i.At) == key))
                items.Add(item);
        return [.. items.OrderBy(i => i.IsShelved).ThenBy(i => i.At).ThenBy(i => i.Event.Id)];
    }

    private void Refresh(int direction)
    {
        var now = clock();
        var day = now.Date.AddDays(flip.Index);
        title.Text = $"{day:M月d日}";
        for (var i = 0; i < cells.Length; i++)
        {
            var date = now.Date.AddDays(i - Around);
            var isShown = date == day;
            cells[i].Name.Text = $"{"日一二三四五六"[(int)date.DayOfWeek]}";
            var number = cells[i].Number;
            number.Text = $"{date.Day}";
            number.Foreground = isShown ? Brushes.Black : date < now.Date ? Look.Dim : Number;
            number.FontWeight = isShown ? FontWeight.SemiBold : FontWeight.Normal;
        }

        var items = Items(day, now);
        // 事多时省掉过去了的日程，它们没什么要做的了。还要做的全列出来。
        var gone = items.Where(i => !i.IsShelved && i.Event.Kind == Kind.Event && IsPast(i, now)).Take(Math.Max(0, items.Count - Plenty)).ToHashSet();
        var entries = items.Where(i => !gone.Contains(i))
            .Select((i, at) => new EventEntry(i, !i.IsShelved && i.Event.Kind == Kind.Event && IsPast(i, now), at == 0)).ToList();

        object[] signature = [day, .. entries];
        if (direction == 0 && signature.SequenceEqual(shownRows)) return;
        shownRows = signature;
        // 换了一天，行都重新做，免得带着上回鼠标停过的样子；正在收走的那行留着。
        if (direction != 0) foreach (var key in rows.Keys.Except(lines.Completing.Keys).ToList()) rows.Remove(key);
        var height = body.Bounds.Height;
        var page = Page(day, entries);
        if (direction == 0 || current is null)
        {
            body.Children.Clear();
            body.Children.Add(page);
        }
        else _ = SlideAsync(current, page, direction);
        current = page;
        body.Glide(height, page);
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

    private Control Page(DateTime day, List<EventEntry> entries)
    {
        if (entries.Count == 0)
        {
            var nothing = Look.One(day == clock().Date ? "今天没别的事" : "没有安排", 15);
            nothing.HorizontalAlignment = HorizontalAlignment.Center;
            return new Panel { Height = 126, VerticalAlignment = VerticalAlignment.Top, Children = { nothing } };
        }
        var stack = new StackPanel { Margin = new Thickness(Bleed, 0), VerticalAlignment = VerticalAlignment.Top };
        foreach (var entry in entries)
        {
            var key = (entry.Item.Event.Id, entry.Item.At);
            // 同一件事原样留着那一行，鼠标停着的和划到一半的都不重来。
            var row = rows.TryGetValue(key, out var old) && old.Entry == entry ? old.Row : lines.Build(entry);
            rows[key] = (entry, row);
            (row.Parent as Panel)?.Children.Remove(row);
            stack.Children.Add(row);
        }
        return stack;
    }

    /// 里面的东西换了，高度从原来的慢慢变到新的，黑块才跟得顺。
    private sealed class Gliding : Panel
    {
        private int turn;

        public Gliding() => ClipToBounds = true;

        public async void Glide(double from, Control next)
        {
            var mine = ++turn;
            Transitions = null;
            Height = double.NaN;
            // 还没摆出来过，没什么好过渡的。
            if (Bounds.Width == 0) return;
            next.Measure(new Size(Bounds.Width, double.PositiveInfinity));
            var to = next.DesiredSize.Height;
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
}
