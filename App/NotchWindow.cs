using Notch.Core;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Notch.Platform;

namespace Notch;

/// 那块黑的。有真刘海就从刘海里长出来、缩回去；没有就平常藏在屏幕上边外面，有事滑下来。
public sealed class NotchWindow : Window
{
    public const double OpenWidth = 364, Side = 22, RestWidth = 180, RestHeight = 26;
    private static readonly TimeSpan Slide = TimeSpan.FromMilliseconds(380);

    private const double ListenWidth = 200;

    // 黑块和里面的字分开放：黑块自己变大变小，字不跟着挤。
    private readonly Blob shape;
    private readonly Border host = new() { Width = OpenWidth, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
    private readonly Handover handover = new();
    private readonly Panel all = new();
    private readonly IDesktop desktop;
    private DispatcherTimer? closing;
    /// 真刘海的大小，每次打开时量。
    private Size notch;
    /// 两边多留一点：往外撇的角和弹的那一下都要地方。
    private readonly double margin;
    private bool isPrepared;
    private bool staysVisible;

    public bool IsOpen { get; private set; }
    /// 正在听或者正在查。
    public bool IsBusy => host.Child is Voice;
    /// 两根手指在弹窗上往上滑，意思是先收起来。
    public event Action? SwipedUp;
    private double swiped;
    private Vector moved;
    /// 这一次滑动认的是哪个方向，开头定了就不变。
    private bool? isSideways;
    private bool isWheel, hasBegun;
    private DateTime lastSwipe;
    /// 鼠标算到多高。清单换到没事的一天会变矮，鼠标不能因此算离开了，所以清单只往高了算。
    private double reach;

    public NotchWindow(IDesktop desktop)
    {
        this.desktop = desktop;
        notch = desktop.Notch;
        margin = notch.Height > 0 ? 24 : 0;
        shape = new Blob { Flare = notch.Height > 0 ? 7 : 0 };
        Title = "Notch";
        WindowDecorations = WindowDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        CanResize = false;
        SizeToContent = SizeToContent.Height;
        Width = OpenWidth + margin * 2;
        FontFamily = new FontFamily("Microsoft YaHei UI, PingFang SC, sans-serif");
        all.Transitions = [new TransformOperationsTransition
        {
            Property = RenderTransformProperty, Duration = Slide, Easing = new CubicEaseOut(),
        }];
        all.Children.Add(shape);
        all.Children.Add(host);
        all.Children.Add(handover);
        // 字换行变高了，黑块跟着变。
        host.SizeChanged += (_, e) => { if (IsOpen && host.Child is not Voice) shape.Follow(e.NewSize.Height); };
        Content = all;
        PointerWheelChanged += (_, e) =>
        {
            e.Handled = true;
            // 用系统记的时间：软件卡一下时几下会一起到，照收到的时间算会认错。
            Wheel(e.Delta, TimeSpan.FromMilliseconds(e.Timestamp), desktop.Touch);
        };
        desktop.TouchEnded += () => (host.Child as ITurnable)?.Release();
        SizeChanged += (_, _) => Place();
    }

    private void Wheel(Vector delta, TimeSpan at, Touch touch)
    {
        var now = DateTime.UtcNow;
        // 停过一下就是新的一次。滑过头带出来的惯性不会又算一次，因为那时已经收起来了。
        if (now - lastSwipe > TimeSpan.FromMilliseconds(250) || touch == Touch.Began)
        {
            hasBegun = touch == Touch.Began;
            (swiped, moved, isSideways) = (0, default, null);
            // 鼠标滚轮一下是整整一格，触摸板是一点一点的。
            isWheel = delta.X == 0 && Math.Abs(delta.Y) >= 1 && delta.Y == Math.Floor(delta.Y);
        }
        lastSwipe = now;
        var page = host.Child as ITurnable;
        // 滚轮往下是往后。
        if (isWheel && page?.Turn(-delta.Y, at, touch) == true) return;
        if (isSideways is null)
        {
            moved += delta;
            if (Math.Abs(moved.X) + Math.Abs(moved.Y) < 0.1) return;
            isSideways = Math.Abs(moved.X) > Math.Abs(moved.Y);
            delta = moved;
            // 头几下攒着认方向，手指放上来那一下要补给页面。
            if (hasBegun) touch = Touch.Began;
        }
        if (isSideways == true) { page?.Turn(delta.X * page.Rightward, at, touch); return; }
        // 手指往上，内容跟着往上，这个数是负的。
        swiped = Math.Min(0, swiped + delta.Y);
        if (swiped > -SwipeLength || !IsOpen) return;
        swiped = 0;
        SwipedUp?.Invoke();
    }

    /// 平常露不露一小块。
    public bool StaysVisible
    {
        get => staysVisible;
        set
        {
            staysVisible = value;
            if (!IsOpen) Rest();
        }
    }

    public void Open(Control page)
    {
        closing?.Stop();
        closing = null;
        var wasOpen = IsOpen;
        var before = host.Child as Voice;
        IsOpen = true;
        if (!wasOpen) (notch, reach) = (desktop.Notch, 0);
        var grows = notch.Height > 0;
        Width = OpenWidth + margin * 2;
        var top = grows ? notch.Height + 10 : 20;
        host.Padding = new Thickness(Side, top, Side, page is Voice ? 16 : 20);
        host.Child = page;
        host.Measure(new Size(OpenWidth, double.PositiveInfinity));
        var size = new Size(OpenWidth, host.DesiredSize.Height);
        if (page is Voice voice)
        {
            var width = grows ? notch.Width + 36 : ListenWidth;
            size = new Size(width, voice.Motion == Motion.Dot ? size.Height : grows ? notch.Height + 14 : 34);
            voice.Floor = size.Height - top;
            voice.Shaped += shape.Sag;
        }
        // 从真刘海那么大开始长。正往回缩的时候又打开，就从缩到的地方接着长。
        if (grows && !IsVisible) shape.Resize(notch, NotchRadius, animated: false);
        var isHanded = before?.IsFinished == true && page is not Voice;
        // 本来就开着，就从现在的大小长过去；刚滑下来的，直接是该有的大小。
        shape.Resize(size, 24, animated: wasOpen || grows, isHanded ? Blob.Handed : null);
        handover.Stop();
        if (wasOpen || grows)
        {
            if (isHanded) handover.Play(before!.Motion, before.Bead.Center + new Point(margin + (OpenWidth - before.Width) / 2, top),
                before.Bead.Radius, line: page is ConfirmPage ? size.Height - host.Padding.Bottom - 1 : top - 8, floor: size.Height);
            if (page is not Voice || !wasOpen) _ = Appear(page, TimeSpan.FromMilliseconds(isHanded ? 560 : 190));
        }
        if (wasOpen) return;
        if (!staysVisible) Move(grows ? "translateY(0px)" : "translateY(-240px)", animated: false);
        Reveal();
        if (!grows) Dispatcher.UIThread.Post(() => Move("translateY(0px)", animated: true), DispatcherPriority.Background);
    }

    private const double NotchRadius = 10;
    /// 滑多长才算，碰到一点不算。
    private const double SwipeLength = 0.7;

    /// 黑块先长开，字再从下面一点浮上来。刚收尾时多等一下，让横线先升上去，不压着字。
    private static async Task Appear(Control part, TimeSpan delay)
    {
        KeyFrame At(double cue, double opacity, double y) => new()
        {
            Cue = new Cue(cue),
            Setters = { new Avalonia.Styling.Setter(OpacityProperty, opacity), new Avalonia.Styling.Setter(TranslateTransform.YProperty, y) },
        };
        part.Opacity = 0;
        await new Animation
        {
            Delay = delay, Duration = TimeSpan.FromMilliseconds(320), FillMode = FillMode.Both, Easing = new CubicEaseOut(),
            Children = { At(0, 0, 8), At(1, 1, 0) },
        }.RunAsync(part);
        part.Opacity = 1;
    }

    /// 刚打开时先在看不见的地方画一遍。不然第一张卡片出来时才去找字体，会卡小半秒。
    public void Warm(Control page)
    {
        if (IsOpen || host.Child is not null) return;
        host.Child = page;
        host.Measure(new Size(OpenWidth, double.PositiveInfinity));
        host.Arrange(new Rect(host.DesiredSize));
        using (var nowhere = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)OpenWidth, 200))) nowhere.Render(host);
        host.Child = null;
    }

    public void Retract()
    {
        if (!IsOpen) return;
        IsOpen = false;
        if (notch.Height > 0)
        {
            handover.Stop();
            _ = ShrinkAsync(host.Child);
        }
        else Move("translateY(-240px)", animated: true);
        closing = new DispatcherTimer { Interval = notch.Height > 0 ? Fade + Blob.Length : Slide };
        closing.Tick += (_, _) =>
        {
            closing?.Stop();
            closing = null;
            Rest();
        };
        closing.Start();
    }

    private static readonly TimeSpan Fade = TimeSpan.FromMilliseconds(90);

    /// 字先没，黑块再缩回刘海里，不然字会露在外面。
    private async Task ShrinkAsync(Control? page)
    {
        if (page is not null) await Vanish(page);
        // 等的这一下又打开了，就不缩了。
        if (!IsOpen) shape.Resize(notch, NotchRadius, animated: true);
    }

    private static Task Vanish(Control page) => new Animation
    {
        Duration = Fade, FillMode = FillMode.Forward,
        Children =
        {
            new KeyFrame { Cue = new Cue(0), Setters = { new Avalonia.Styling.Setter(OpacityProperty, 1.0) } },
            new KeyFrame { Cue = new Cue(1), Setters = { new Avalonia.Styling.Setter(OpacityProperty, 0.0) } },
        },
    }.RunAsync(page);

    private void Rest()
    {
        host.Child = null;
        host.Padding = default;
        handover.Stop();
        // 真刘海本来就在那，不用再露一块。
        if (!staysVisible || notch.Height > 0) { Hide(); return; }
        Width = RestWidth;
        shape.Resize(new Size(RestWidth, RestHeight), 12, animated: false);
        Move("translateY(0px)", animated: true);
        Reveal();
    }

    private void Reveal()
    {
        if (!IsVisible) Show();
        if (!isPrepared) desktop.Prepare(this);
        isPrepared = true;
        Place();
    }

    private void Move(string where, bool animated)
    {
        var transitions = all.Transitions;
        if (!animated) all.Transitions = null;
        all.RenderTransform = TransformOperations.Parse(where);
        if (!animated) all.Transitions = transitions;
    }

    /// 主屏幕最上面正中间。
    private void Place()
    {
        if (Screens.Primary is not { } screen) return;
        var width = (int)(Width * (OperatingSystem.IsMacOS() ? 1 : screen.Scaling));
        Position = new PixelPoint(screen.Bounds.X + (ScreenWidth(screen) - width) / 2, screen.Bounds.Y + (int)desktop.Top);
    }

    private static int ScreenWidth(Avalonia.Platform.Screen screen) => screen.Bounds.Width;

    /// 鼠标是不是顶到了最上面正中间，或者就在弹窗上。
    public bool IsPointed((double X, double Y) cursor)
    {
        if (Screens.Primary is not { } screen) return false;
        var scale = OperatingSystem.IsMacOS() ? 1 : screen.Scaling;
        var x = Math.Abs(cursor.X - (screen.Bounds.X + ScreenWidth(screen) / 2.0));
        var y = cursor.Y - screen.Bounds.Y - desktop.Top;
        reach = host.Child is TodayPage ? Math.Max(reach, Bounds.Height) : Bounds.Height;
        if (IsOpen) return x <= OpenWidth / 2 * scale && y >= 0 && y <= reach * scale;
        if (notch.Height > 0) return x <= notch.Width / 2 && y >= 0 && y <= notch.Height;
        var height = staysVisible ? RestHeight * scale : 1;
        // Mac 上试的时候，顶到菜单栏里也算顶到头了。
        return x <= RestWidth / 2 * scale && y >= -desktop.Top && y <= height;
    }
}
