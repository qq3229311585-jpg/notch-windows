using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Notch.Core;

namespace Notch;

public sealed record EventItem(Event Event, DateTime At, string Time, bool IsShelved);
public sealed record EventEntry(EventItem Item, bool IsPast, bool IsNext);

/// 清单里的一行：上面是三列，鼠标停上去在下面展开地点和备注。清单和播放器都用。
/// finish 勾掉一件，返回怎么撤销；gone 某一行状态变了，页面要重摆，带名字的是那行收走了。
public sealed class EventRows(Func<DateTime> clock, Func<Event, DateTime, Action?> finish, Action<(string, DateTime)?> changed)
{
    /// 鼠标停着的那行，底色往两边多出这么宽。
    public const double Bleed = 8;
    /// 三列：钟点、记号、名字。
    public const double TimeWidth = 46, MarkWidth = 16, Gap = 14, NameLeft = TimeWidth + MarkWidth + Gap * 2;
    private static readonly IBrush Highlight = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255));

    /// 刚勾掉、还没收走的，数据里已经没有了，页面先留着。
    public Dictionary<(string, DateTime), EventItem> Completing { get; } = [];

    public static Grid Columns(double height, Control? time, Control? mark, Control? name)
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

    public sealed class Row : Panel
    {
        public required Control Mark { get; init; }
    }

    public Row Build(EventEntry entry)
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
                // 收的时候底色和串着它的线先撤掉，不然会剩半截。
                back.Background = null;
                tick.IsLeaving = true;
                row.Height = row.Bounds.Height;
                row.ClipToBounds = true;
                row.Transitions = [Look.Glide(Layoutable.HeightProperty, 200), Look.Glide(Visual.OpacityProperty, 200)];
                (row.Height, row.Opacity, row.Margin) = (0, 0, default);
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
}
