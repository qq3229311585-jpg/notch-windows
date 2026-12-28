using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Notch.Core;

namespace Notch;

public sealed record EventItem(Event Event, DateTime At, string Time, bool IsShelved);
public sealed record EventEntry(EventItem Item, bool IsPast, bool IsFirst);

/// 日程里的一行：记号、名字、右边钟点，鼠标停上去在下面展开地点和备注。
/// finish 勾掉一件，返回怎么撤销；gone 某一行状态变了，页面要重摆，带名字的是那行收走了。
public sealed class EventRows(Func<DateTime> clock, Func<Event, DateTime, Action?> finish, Action<(string, DateTime)?> changed)
{
    /// 鼠标停着的那行，底色往两边多出这么宽。
    public const double Bleed = 8;
    private const double Tall = 42, MarkWidth = 14, Gap = 10;
    private static readonly IBrush Highlight = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255));
    private static readonly IBrush Rule = new SolidColorBrush(Color.FromRgb(31, 31, 33));

    /// 刚勾掉、还没收走的，数据里已经没有了，页面先留着。
    public Dictionary<(string, DateTime), EventItem> Completing { get; } = [];

    public sealed class Row : Panel;

    public Row Build(EventEntry entry)
    {
        var (item, isPast, isFirst) = entry;
        var e = item.Event;
        var color = Look.Of(e.Calendar);
        var name = new StrikeText(e.Title, isBold: false);
        var tick = e.Kind == Kind.Event ? null : new Tick(color, item.IsShelved);
        Control mark = tick is null ? Look.Bar(color, 22) : tick;
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        mark.VerticalAlignment = VerticalAlignment.Center;
        var time = Look.One(item.Time);
        Grid.SetColumn(name, 1);
        Grid.SetColumn(time, 2);
        var top = new Grid { Height = Tall, ColumnDefinitions = new($"{MarkWidth},*,Auto"), ColumnSpacing = Gap, Children = { mark, name, time } };

        var detail = string.Join(" · ", new[] { e.Location, e.Note }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim().ReplaceLineEndings(" ")));
        var more = Look.One(detail);
        more.Margin = new Thickness(MarkWidth + Gap, 0, 0, 0);
        more.VerticalAlignment = VerticalAlignment.Top;
        var fold = Look.Fold(more, 0);
        // 名字那行下面空着的地方借它一点，靠近些。
        fold.RenderTransform = new TranslateTransform(0, -8);
        var lines = new StackPanel { Children = { top, fold } };
        var back = new Border { CornerRadius = new CornerRadius(10), Margin = new Thickness(-Bleed, 1, -Bleed, 0) };
        var whole = new Border { Child = lines, Opacity = isPast ? 0.45 : 1 };
        var row = new Row { Background = Brushes.Transparent, Children = { back, whole } };
        if (!isFirst) row.Children.Insert(0, new Border { Height = 1, Background = Rule, VerticalAlignment = VerticalAlignment.Top });
        row.PointerEntered += (_, _) =>
        {
            back.Background = Highlight;
            if (detail.Length > 0) (fold.Height, fold.Opacity) = (20, 1);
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
            Width = MarkWidth + 16, Height = Tall, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand),
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top,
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
                Completing.Remove(key);
                changed(null);
                return;
            }
            // 先记下这行要留着，存盘的时候清单马上会刷新。
            Completing[key] = item;
            if ((undo = finish(e, item.At)) is null) { Completing.Remove(key); return; }
            tick.IsDone = true;
            name.Strike();
            leaving = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.9) };
            leaving.Tick += async (_, _) =>
            {
                leaving!.Stop();
                leaving = null;
                hit.IsHitTestVisible = false;
                // 收的时候底色先撤掉，不然会剩半截。
                back.Background = null;
                row.Height = row.Bounds.Height;
                row.ClipToBounds = true;
                row.Transitions = [Look.Glide(Layoutable.HeightProperty, 200), Look.Glide(Visual.OpacityProperty, 200)];
                (row.Height, row.Opacity) = (0, 0);
                await Task.Delay(220);
                Completing.Remove(key);
                changed(key);
            };
            leaving.Start();
        };
        return row;
    }

    /// 能点的圆圈。放着的是虚线。
    public sealed class Tick : Moving
    {
        private readonly IBrush color;
        private readonly bool isDashed;
        private bool isDone;
        private double time = 1;

        public Tick(IBrush color, bool isDashed)
        {
            (this.color, this.isDashed) = (color, isDashed);
            Width = Height = 14;
        }

        public bool IsDone
        {
            set { isDone = value; time = 0; Wake(); }
        }

        protected override bool IsMoving => time < 0.3;
        protected override void Advance(double seconds) => time += seconds;

        public override void Render(DrawingContext c)
        {
            var center = new Point(7, 7);
            var pen = new Pen(color, 1.8, isDashed && !isDone ? new DashStyle([1.8, 1.6], 0) : null);
            c.DrawEllipse(null, pen, center, 6.2, 6.2);
            var fill = isDone ? 7 * Look.Ease(time / 0.3) : 0;
            if (fill > 0) c.DrawEllipse(color, null, center, fill, fill);
        }
    }
}
