using Notch.Core;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Notch.Platform;

namespace Notch;

/// 那块黑的。从屏幕顶上长下来：平常是一小块，有事长成卡片；贴着真刘海时从刘海里长出来、缩回去。
public sealed class NotchWindow : Window
{
    public const double OpenWidth = 364, Side = 22;
    /// 屏幕顶上没东西时，鼠标顶到中间这么宽也算。
    private const double StripWidth = 180;
    private const double CardRadius = 24, SmallRadius = 20;
    /// 走的字淡掉要这么久。
    private static readonly TimeSpan Fade = TimeSpan.FromMilliseconds(90);

    private const double ListenWidth = 180;

    // 黑块和里面的字分开放：黑块自己变大变小，字不跟着挤。
    private readonly Blob shape;
    private readonly Border host = new() { Width = OpenWidth };
    private readonly Handover handover = new() { Width = OpenWidth };
    private readonly PillFace face = new() { IsHitTestVisible = false, Opacity = 0 };
    /// 走开的旧页面，淡掉就扔。
    private readonly Border gone = new() { Width = OpenWidth, IsHitTestVisible = false };
    private readonly Flight flight = new() { Width = OpenWidth };
    private readonly Stage stage;
    private readonly Panel all = new();
    private readonly IDesktop desktop;
    /// 整块正在收走。
    private bool isLeaving;
    /// 药丸里的东西是不是跟着黑块的两头走。
    private bool isFollowing;
    private PillLook rest = new(PillState.Hidden);
    /// 真刘海的大小，每次打开时量。
    private Size notch;
    private bool isPrepared;
    /// 开着的是小小一条，不是大卡片。
    private bool isSmall;

    /// 窗口固定这么大时，装得下最宽的页面和十几件事。
    private static readonly Size Canvas = new(680, 800);
    /// 窗口一直一样大，裁得只剩黑块那么大。画不出来时会退回跟着变大小的老办法。
    private bool isFixed;
    private PixelRect? kept;
    /// 停稳以后看过几次屏幕，连着几次该黑的地方不黑。
    private int looks, misses;

    // 写日志用：这一次动了几帧、最慢的一帧等了多久。
    private readonly System.Diagnostics.Stopwatch moving = new();
    private double lastFrame, slowest;
    private int frames;

    public bool IsOpen { get; private set; }
    /// 正在听或者正在查。
    public bool IsBusy => host.Child is Voice;
    /// 正开着的那一页。
    public Control? Page => IsOpen ? host.Child : null;
    /// 药丸正露着，点它、往下拉都能打开。
    public bool HasPill => !IsOpen && !isLeaving && IsVisible && notch.Height == 0 && rest.State != PillState.Hidden;
    /// 在药丸上点了一下，或者往下拉。
    public event Action? PillOpened;
    private bool isPressed;
    /// 手指还在滑。
    public bool IsSwiping => DateTime.UtcNow - lastSwipe < TimeSpan.FromMilliseconds(250);
    /// 进度条拖着的时候鼠标常会滑出去。
    public bool IsDragging => IsOpen && host.Child is PlayerPage { IsDragging: true };
    /// 药丸里的东西正在按时重画。查的时候用。
    public bool IsTicking => face.IsTicking;
    /// 黑块停稳时多大。查的时候用。
    public Size Black => shape.Target;
    /// 两根手指在弹窗上往上滑，意思是先收起来。
    public event Action? SwipedUp;
    /// 在药丸上往上滑。
    public event Action? PillSwiped;
    private double swiped, pulled;
    /// 这一次滑动已经办过事了，剩下的惯性不再算。
    private bool isUsed;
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
        shape = new Blob { Flare = notch.Height > 0 ? 7 : 0 };
        Title = "Notch";
        WindowDecorations = WindowDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        CanResize = false;
        FontFamily = new FontFamily("Microsoft YaHei UI, PingFang SC, sans-serif");
        all.Children.Add(shape);
        // 整块都能点，不只是字那一块。
        host.Background = Brushes.Transparent;
        host.PointerReleased += (_, e) => (host.Child as IShaped)?.Click();
        stage = new Stage { Children = { face, gone, host, handover, flight } };
        all.Children.Add(stage);
        // 字换行变高了，黑块跟着变。高是 0 说明还没开始往下长，这时跟上去就一下子到底了。
        host.SizeChanged += (_, e) => { if (IsOpen && shape.Target.Height > 0 && host.Child is not Voice and not IShaped) shape.Follow(e.NewSize.Height); };
        shape.Reframed += Fit;
        shape.Stepped += Step;
        shape.Rested += Rested;
        Content = all;
        isFixed = notch.Height == 0 && desktop.CanTrim(this);
        if (isFixed) (Width, Height) = (Canvas.Width, Canvas.Height);
        Log.Note($"窗口{(isFixed ? "固定大小" : "跟着黑块变大小")}，屏幕 {string.Join("；", Screens.All.Select(s => $"{s.Bounds} 缩放 {s.Scaling}{(s.IsPrimary ? " 主屏幕" : "")}"))}");
        // 接上、拔掉屏幕，改了分辨率。
        Screens.Changed += (_, _) => { Log.Note("屏幕变了"); Place(); Hold(); kept = null; Fit(); };
        ScalingChanged += (_, _) => { Log.Note($"缩放变成 {RenderScaling}"); Place(); Hold(); kept = null; Fit(); };
        PointerWheelChanged += (_, e) =>
        {
            e.Handled = true;
            // 用系统记的时间：软件卡一下时几下会一起到，照收到的时间算会认错。
            Wheel(e.Delta, TimeSpan.FromMilliseconds(e.Timestamp), desktop.Touch);
        };
        // 按下时还是药丸才算点药丸，免得点掉卡片的那一下接着又打开。
        PointerPressed += (_, _) => isPressed = HasPill;
        PointerReleased += (_, _) => { if (isPressed && HasPill) PillOpened?.Invoke(); isPressed = false; };
        desktop.TouchEnded += () => (host.Child as ITurnable)?.Release();
        SizeChanged += (_, _) => Place();
    }

    /// 里面几层都按自己的宽摆在正中间，窗口比它们窄的时候两边伸出去，不挤。
    private sealed class Stage : Panel
    {
        protected override Size MeasureOverride(Size available)
        {
            foreach (var child in Children) child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return default;
        }

        protected override Size ArrangeOverride(Size final)
        {
            foreach (var child in Children)
                child.Arrange(new Rect((final.Width - child.Width) / 2, 0, child.Width, child is Handover or Flight ? final.Height : child.DesiredSize.Height));
            return final;
        }
    }

    /// 露在屏幕上的只跟黑块一样大，不能有看不见的地方挡住别的软件。
    private void Fit()
    {
        var room = shape.Room;
        if (isFixed)
        {
            // 动的时候先放宽到最大，停稳了再收，里面画的东西一点不挪。
            var scale = Screens.Primary?.Scaling ?? 1;
            var (left, right) = ((Canvas.Width - room.Width) / 2 * scale, (Canvas.Width + room.Width) / 2 * scale);
            var next = new PixelRect((int)left, 0, (int)Math.Ceiling(right) - (int)left, Math.Max(1, (int)Math.Ceiling(room.Height * scale)));
            if (next != kept) desktop.Trim(this, kept = next);
            Trim();
            return;
        }
        // 贴着真刘海时照旧一样宽，两边给往外撇的角留地方。高缩到 0 时窗口也得留 1。
        Width = notch.Height > 0 ? Math.Max(OpenWidth + 48, room.Width + 40) : Math.Max(1, room.Width);
        Height = Math.Max(1, room.Height);
        Trim();
        Place();
    }

    private void Step()
    {
        Count();
        // 里面的东西按自己该有的大小摆，黑块变高变矮只是裁掉它；只有小块变宽变窄时两头跟着走。
        var size = face.Wanted;
        face.Width = isFollowing ? shape.Now.Width : size.Width;
        face.Height = size.Height;
        Trim();
        // 圆点一直在黑块正中间，黑块还没缩完时也是。
        if (host.Child is DonePage done && notch.Height == 0)
            done.RenderTransform = new TranslateTransform(0, Math.Max(0, (shape.Now.Height - done.Height) / 2));
    }

    /// 黑块还没长到的地方，里面的东西不露出来。
    private void Trim() => stage.Clip = shape.Outline(double.IsNaN(Width) ? OpenWidth : Width);

    /// 每动一帧记一下，卡没卡看日志就知道。
    private void Count()
    {
        if (!Log.IsDetailed) return;
        if (!moving.IsRunning) { moving.Restart(); (lastFrame, slowest, frames) = (0, 0, 0); return; }
        var now = moving.Elapsed.TotalMilliseconds;
        slowest = Math.Max(slowest, now - lastFrame);
        (lastFrame, frames) = (now, frames + 1);
    }

    /// 停稳以后真去屏幕上看一眼：该是黑的地方不黑，就是这台电脑上画不出来，换回老办法。
    private void Look()
    {
        if (!isFixed || isLeaving || looks >= 6 || shape.Target.Height < 10) return;
        After(TimeSpan.FromMilliseconds(250), () =>
        {
            if (!isFixed || !IsVisible || !shape.IsSettled || Screens.Primary is not { } screen) return;
            // 左上角往里一点，那里从来没有字和图。
            var x = screen.Bounds.X + (int)(screen.Bounds.Width / 2.0 - (shape.Now.Width / 2 - 4) * screen.Scaling);
            var isBlack = desktop.IsBlack(x, screen.Bounds.Y + (int)(2 * screen.Scaling));
            looks++;
            misses = isBlack == false ? misses + 1 : 0;
            Log.Note($"看屏幕：该黑的地方{(isBlack switch { true => "是黑的", false => "不是黑的", _ => "看不到" })}");
            if (misses == 1) { Look(); return; }
            if (misses < 2) return;
            Console.Error.WriteLine("黑块没画出来，换回老办法");
            isFixed = false;
            desktop.Trim(this, null);
            Fit();
            Hide();
            Reveal();
        });
    }

    private void Rested()
    {
        Log.Note($"停稳了：黑块 {shape.Target}，{moving.Elapsed.TotalSeconds:0.00} 秒 {frames} 帧，最慢一帧 {slowest:0} 毫秒；{desktop.Describe(this)}");
        moving.Reset();
        Look();
        if (isLeaving || (!IsOpen && notch.Height > 0)) Gone();
    }

    private void Wheel(Vector delta, TimeSpan at, Touch touch)
    {
        var now = DateTime.UtcNow;
        // 停过一下就是新的一次。滑过头带出来的惯性不会又算一次，因为那时已经收起来了。
        if (now - lastSwipe > TimeSpan.FromMilliseconds(250) || touch == Touch.Began)
        {
            hasBegun = touch == Touch.Began;
            (swiped, pulled, moved, isSideways, isUsed) = (0, 0, default, null, false);
            // 鼠标滚轮一下是整整一格，触摸板是一点一点的。
            isWheel = delta.X == 0 && Math.Abs(delta.Y) >= 1 && delta.Y == Math.Floor(delta.Y);
            Log.Note($"开始滑：{delta}，{(isWheel ? "滚轮" : "触摸板")}，页面 {(IsOpen ? host.Child?.GetType().Name : "没开")}");
        }
        lastSwipe = now;
        if (isUsed) return;
        var page = IsOpen ? host.Child : null;
        var turnable = page as ITurnable;
        // 滚轮往下是往后。
        if (isWheel && turnable?.Turn(-delta.Y, at, touch) == true) return;
        if (isWheel && delta.Y < 0 && page is IPullable below) { isUsed = true; below.Pull(); return; }
        if (isSideways is null)
        {
            moved += delta;
            if (Math.Abs(moved.X) + Math.Abs(moved.Y) < 0.1) return;
            isSideways = Math.Abs(moved.X) > Math.Abs(moved.Y);
            delta = moved;
            // 头几下攒着认方向，手指放上来那一下要补给页面。
            if (hasBegun) touch = Touch.Began;
        }
        if (isSideways == true) { turnable?.Turn(delta.X * turnable.Rightward, at, touch); return; }
        // 手指往上，内容跟着往上，这个数是负的。
        swiped = Math.Min(0, swiped + delta.Y);
        pulled = Math.Max(0, pulled + delta.Y);
        if (!isWheel && pulled > SwipeLength && page is IPullable pullable) { isUsed = true; pullable.Pull(); return; }
        if (!isWheel && pulled > SwipeLength && HasPill) { isUsed = true; PillOpened?.Invoke(); return; }
        if (swiped > -SwipeLength) return;
        if (IsOpen) { isUsed = true; SwipedUp?.Invoke(); }
        else if (notch.Height == 0 && rest.State is PillState.Playing or PillState.Paused) { isUsed = true; PillSwiped?.Invoke(); }
    }

    /// 歇着的时候该是什么样。弹窗开着时先记下，收的时候按最新的来。
    public PillLook Pill
    {
        set
        {
            if (value == rest) return;
            if (value.State != rest.State) Log.Note($"歇着的样子：{rest.State} → {value.State}{(IsOpen ? "（正开着页面，先记下）" : "")}");
            rest = value;
            if (!IsOpen) Settle();
        }
    }

    public void Open(Control page)
    {
        var wasOpen = IsOpen;
        var old = host.Child;
        var before = old as Voice;
        var beadTop = host.Padding.Top;
        var art = CoverNow();
        var start = art is null ? null : flight.Where(art);
        IsOpen = true;
        if (!wasOpen) (notch, reach) = (desktop.Notch, 0);
        var grows = notch.Height > 0;
        // 屏幕上已经有东西了，就从它现在的大小长过去。
        var isThere = IsVisible;
        var isArriving = !grows && (!isThere || isLeaving);
        // 鼠标走开又回来，打开的还是那一页：里面原样留着，跟黑块一起长回来，不淡掉重来。
        var isReturning = isLeaving && page is PlayerPage or TodayPage && old?.GetType() == page.GetType();
        // 换成别的内容：旧的先淡掉。圆点交给卡片那一下有它自己的动画。
        if (old != page && before is null && isThere && !isReturning) Ghost(page is DonePage ? Fade + TimeSpan.FromMilliseconds(20) : Fade);
        host.Child = page;
        var (size, radius) = Measured(page);
        Log.Note($"打开 {page.GetType().Name}，要 {size}，现在 {shape.Now}，{(isThere ? isLeaving ? "正在收走" : "已经露着" : "从没有开始")}");
        // 这两层跟着当前页面一样宽。
        handover.Width = flight.Width = page is IWide ? host.Width : OpenWidth;
        var top = host.Padding.Top;
        if (page is Voice voice)
        {
            var width = grows ? notch.Width + 36 : ListenWidth;
            size = new Size(width, voice.Motion == Motion.Dot ? size.Height : grows ? notch.Height + 14 : 34);
            voice.Floor = size.Height - top;
            voice.Shaped += shape.Sag;
        }
        if (page is IShaped shaped) shaped.Reshaped += () => Reshape(page);
        HideFace();
        // 从真刘海那么大开始长。正往回缩的时候又打开，就从缩到的地方接着长。
        if (grows && !isThere) shape.Resize(notch, NotchRadius, animated: false);
        var isHanded = before?.IsFinished == true && page is not Voice;
        shape.Resize(size, radius, animated: isThere || grows, isHanded: isHanded);
        handover.Stop();
        if (isThere || grows)
        {
            // 横线：小的一条落在正中间，卡片落在字上面。
            var isPill = isSmall;
            var line = isPill ? size.Height / 2 : top - 8;
            // 横坐标照中线算，跟留白多少无关。
            if (isHanded) handover.Play(before!.Motion, before.Bead.Center + new Point((handover.Width - before.Width) / 2, beadTop),
                before.Bead.Radius, line, isPill ? 150 : size.Width - Side * 2, floor: size.Height, isPill);
            // 圆点和勾自己会动，不用浮上来。
            if (page is DonePage || isReturning) page.Opacity = 1;
            // 换下来的也是圆点时接着画，别的换成圆点照样等黑块长一下，不然会切掉一截。
            else if (page is not Voice || before is null) _ = Appear(page, // 封面正从药丸里长大，会从字上面过去，字等它让开。
                TimeSpan.FromMilliseconds(isHanded ? isPill ? 800 : 560 : start is not null && page is IHasCover ? 190 : 60));
        }
        if (isArriving) Enter();
        else if (grows) Reveal();
        Fly(art, start);
    }

    /// 现在屏幕上的那张封面。
    private Border? CoverNow() => IsOpen ? (host.Child as IHasCover)?.Cover : IsVisible && face.Opacity > 0 ? face.Cover : null;

    /// 新的样子里也有封面，就让它从原来的地方挪过去。
    private void Fly(Border? old, (Point At, double Side, double Radius)? start)
    {
        if (IsVisible) UpdateLayout();
        var target = IsOpen ? (host.Child as IHasCover)?.Cover : face.Cover;
        if (old is null || start is not { } from || target is null || target == old) { flight.Land(); return; }
        flight.Go(from, old, target);
    }

    /// 旧页面原地淡掉。
    private void Ghost(TimeSpan over)
    {
        var old = host.Child;
        if (old is null) return;
        host.Child = null;
        gone.Child = null;
        (gone.Width, gone.Padding, gone.Child) = (host.Width, host.Padding, old);
        gone.Transitions = null;
        gone.Opacity = 1;
        Dim(gone, 0, (int)over.TotalMilliseconds, 0);
        After(over + TimeSpan.FromMilliseconds(30), () => { if (gone.Child == old) gone.Child = null; });
    }

    /// 页面放进去有多大。内容少的是小小一条，宽跟着字走；别的是卡片。
    private (Size, double Radius) Measured(Control page)
    {
        isSmall = false;
        if (page is DonePage done)
        {
            var size = notch.Height > 0 ? new Size(notch.Width + 36, notch.Height + done.Height) : new Size(done.Width, done.Height);
            host.Width = size.Width;
            host.Padding = new Thickness(0, size.Height - done.Height, 0, 0);
            host.Measure(size);
            return (size, notch.Height > 0 ? 24 : size.Height / 2);
        }
        if (page is IWide wide)
        {
            // 自己摆里面的东西，不留边；贴着真刘海时上面让开刘海。
            host.Width = wide.Card.Width;
            host.Padding = new Thickness(0, notch.Height, 0, 0);
            host.Measure(new Size(wide.Card.Width, double.PositiveInfinity));
            return (new Size(wide.Card.Width, host.DesiredSize.Height), CardRadius);
        }
        if (page is IShaped shaped && notch.Height == 0)
        {
            host.Padding = default;
            page.Measure(Size.Infinity);
            var edge = shaped.Edge;
            var natural = Math.Ceiling(page.DesiredSize.Width) + edge.Left + edge.Right;
            // 取双数，居中时两边一样。
            natural += natural % 2;
            if (natural <= OpenWidth || !shaped.Wraps)
            {
                isSmall = true;
                host.Width = Math.Clamp(natural, shaped.LeastWidth, OpenWidth);
                host.Padding = edge;
                host.Measure(new Size(host.Width, double.PositiveInfinity));
                return (new Size(host.Width, Math.Ceiling(host.DesiredSize.Height)), SmallRadius);
            }
        }
        host.Width = OpenWidth;
        var isVoice = page is Voice && notch.Height == 0;
        host.Padding = new Thickness(Side, notch.Height > 0 ? notch.Height + 10 : isVoice ? 14 : 20, Side, isVoice ? 14 : page is Voice ? 16 : 20);
        host.Measure(new Size(OpenWidth, double.PositiveInfinity));
        return (new Size(OpenWidth, host.DesiredSize.Height), isVoice ? SmallRadius : CardRadius);
    }

    /// 长出刻度、缩回去。
    private void Reshape(Control page)
    {
        if (!IsOpen || host.Child != page) return;
        // 里面刚变高，排版还没跟上，量之前先作废旧的。
        page.InvalidateMeasure();
        host.InvalidateMeasure();
        var (size, radius) = Measured(page);
        shape.Resize(size, radius, animated: true, isTweak: true);
    }

    private const double NotchRadius = 10;
    /// 滑多长才算，碰到一点不算。
    private const double SwipeLength = 0.7;

    /// 黑块一动起来，字就从下面一点浮上来。刚收尾时多等一下，让横线先升上去，不压着字。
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
            Delay = delay, Duration = TimeSpan.FromMilliseconds(200), FillMode = FillMode.Both, Easing = new CubicEaseOut(),
            Children = { At(0, 0, 4), At(1, 1, 0) },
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
        Log.Note($"收起 {host.Child?.GetType().Name}，收完是 {rest.State}");
        var art = CoverNow();
        var start = art is null ? null : flight.Where(art);
        IsOpen = false;
        handover.Stop();
        if (notch.Height == 0 && rest.State == PillState.Hidden) { flight.Land(); Leave(); return; }
        // 字先淡掉，黑块同时缩回刘海或者药丸；还没缩到的地方裁掉。
        Ghost(Fade);
        host.Padding = default;
        if (notch.Height > 0) shape.Resize(notch, NotchRadius, animated: true);
        else
        {
            ShowPill();
            Fly(art, start);
        }
    }

    private static DispatcherTimer After(TimeSpan delay, Action run)
    {
        var timer = new DispatcherTimer { Interval = delay };
        timer.Tick += (_, _) => { timer.Stop(); run(); };
        timer.Start();
        return timer;
    }

    /// 没有卡片时的样子。
    private void Settle()
    {
        // 有真刘海时它本来就在那，不用另外露药丸。
        if (notch.Height > 0) return;
        if (rest.State == PillState.Hidden) { if (IsVisible) Leave(); return; }
        var isArriving = !IsVisible || isLeaving;
        ShowPill();
        if (isArriving) Enter();
    }

    private void ShowPill()
    {
        host.Child = null;
        host.Padding = default;
        handover.Stop();
        // 本来就是药丸，里面的东西跟着两头挪；从卡片缩回来的就直接摆在该在的地方。
        isFollowing = face.Opacity > 0 && IsVisible && !isLeaving;
        var isTweak = isFollowing;
        face.Show(rest);
        shape.Resize(face.Wanted, face.Radius, animated: IsVisible, isTweak);
        Step();
        Dim(face, 1, 200, IsVisible ? 60 : 0);
        face.IsLive = true;
    }

    private void HideFace()
    {
        face.IsLive = false;
        // 黑块要长成别的样子了，封面和音浪留在原处淡掉。
        isFollowing = false;
        Dim(face, 0, 90, 0);
    }

    private static void Dim(Control part, double to, int milliseconds, int delay)
    {
        if (part.Opacity == to) return;
        part.Transitions = [new DoubleTransition
        {
            Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(milliseconds), Delay = TimeSpan.FromMilliseconds(delay),
        }];
        part.Opacity = to;
    }

    /// 从屏幕顶上长下来。正收着又回来的，前面已经从现在的高度接着长了。
    private void Enter()
    {
        var (size, radius) = (shape.Target, shape.Radius);
        if (!IsVisible) shape.Resize(new Size(size.Width, 0), radius, animated: false);
        isLeaving = false;
        Reveal();
        shape.Resize(size, radius, animated: true);
    }

    /// 高度缩到 0 再藏起来，里面的东西跟着裁掉。
    private void Leave()
    {
        if (!IsVisible || isLeaving) return;
        face.IsLive = false;
        isLeaving = true;
        // 说话的圆点别再往下坠着黑块。
        if (host.Child is Voice voice) voice.Shaped -= shape.Sag;
        shape.Resize(new Size(shape.Now.Width, 0), shape.Radius, animated: true);
        // 还一点没长出来就要收：弹簧不会动，也就不会喊停稳了。
        if (shape.IsSettled) Gone();
    }

    private void Gone()
    {
        isLeaving = false;
        host.Child = null;
        host.Padding = default;
        handover.Stop();
        flight.Land();
        HideFace();
        Hide();
        Log.Note("藏起窗口");
    }

    private void Reveal()
    {
        // 先挪到位再露出来，不然会在别处闪一下。
        Place();
        Hold();
        if (!IsVisible) { Show(); Log.Note($"露出窗口；{desktop.Describe(this)}"); }
        if (!isPrepared) desktop.Prepare(this);
        isPrepared = true;
        Place();
        Hold();
    }

    /// 主屏幕最上面正中间。
    private void Place()
    {
        if (Screens.Primary is not { } screen) return;
        var scale = OperatingSystem.IsMacOS() ? 1 : screen.Scaling;
        var top = desktop.Top;
        var to = new PixelPoint(screen.Bounds.X + (ScreenWidth(screen) - (int)(Width * scale)) / 2, screen.Bounds.Y + (int)(top * scale));
        if (Position != to) Position = to;
    }

    private void Hold()
    {
        if (!isFixed || Screens.Primary is not { } screen) return;
        var (width, height) = ((int)(Canvas.Width * screen.Scaling), (int)(Canvas.Height * screen.Scaling));
        desktop.Hold(this, new(screen.Bounds.X + (screen.Bounds.Width - width) / 2, screen.Bounds.Y, width, height));
    }

    private static int ScreenWidth(Avalonia.Platform.Screen screen) => screen.Bounds.Width;

    /// 鼠标是不是顶到了最上面正中间，或者就在弹窗上。
    public bool IsPointed((double X, double Y) cursor)
    {
        if (Screens.Primary is not { } screen) return false;
        var scale = OperatingSystem.IsMacOS() ? 1 : screen.Scaling;
        var x = Math.Abs(cursor.X - (screen.Bounds.X + ScreenWidth(screen) / 2.0));
        var y = cursor.Y - screen.Bounds.Y - desktop.Top;
        var size = shape.Target;
        reach = host.Child is TodayPage or PlayerPage ? Math.Max(reach, size.Height) : size.Height;
        if (notch.Height > 0)
            return IsOpen ? x <= size.Width / 2 && y >= 0 && y <= reach : x <= notch.Width / 2 && y >= 0 && y <= notch.Height;
        // 一直到屏幕边都算；Mac 上试的时候菜单栏也算。
        var isAbove = y >= -desktop.Top;
        if (IsOpen) return isAbove && x <= size.Width / 2 * scale && y <= reach * scale;
        if (rest.State != PillState.Hidden && IsVisible) return isAbove && x <= size.Width / 2 * scale && y <= size.Height * scale;
        return isAbove && x <= StripWidth / 2 * scale && y <= 1;
    }
}
