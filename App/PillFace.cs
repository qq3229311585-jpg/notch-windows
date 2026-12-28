using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Notch.Core;

namespace Notch;

/// 歇着时那一小块里的东西：左边封面，右边在动的记号。黑底是 Blob 画的。
public sealed class PillFace : Panel
{
    public const double Tall = 30, Narrow = 120;
    public static readonly Size Blank = new(64, 22);
    private const double Art = 19, Top = 5, Side = 14;

    private readonly Border art = new() { Width = Art, Height = Art, CornerRadius = new CornerRadius(5), ClipToBounds = true };
    private readonly Waves waves = new();
    private readonly Progress progress = new();
    private readonly Ellipse dot = new();
    private PillLook look;
    private byte[]? cover;
    private Bitmap? picture;
    private MediaKind? kind;
    private bool isLive;

    public PillFace()
    {
        ClipToBounds = true;
        VerticalAlignment = VerticalAlignment.Top;
        Children.AddRange([art, waves, progress, dot]);
    }

    /// 药丸正露着。藏起来、被卡片盖住时一次都不重画。
    public bool IsLive
    {
        set
        {
            isLive = value;
            Run();
        }
    }

    /// 现在露着的封面。
    public Border? Cover => art.IsVisible ? art : null;

    /// 在按时重画。查的时候用。
    public bool IsTicking => waves.IsTicking || progress.IsTicking;

    /// 现在这一块该多大、下面的角多圆。
    public Size Wanted => look.State == PillState.Empty ? Blank : new Size(Narrow, Tall);
    public double Radius => look.State == PillState.Empty ? 8 : 14;

    public void Show(PillLook next)
    {
        look = next;
        var media = next.Session;
        var isEmpty = next.State == PillState.Empty;
        dot.IsVisible = isEmpty;
        art.IsVisible = !isEmpty && media is not null;
        waves.IsVisible = media?.Kind == MediaKind.Music && !isEmpty;
        progress.IsVisible = media?.Kind == MediaKind.Video && !isEmpty;
        if (media is not null && !isEmpty)
        {
            var isSameCover = (media.Cover ?? []).AsSpan().SequenceEqual(cover ?? []);
            if (!isSameCover || kind != media.Kind)
            {
                (cover, kind) = (media.Cover, media.Kind);
                picture?.Dispose();
                picture = cover is null ? null : new Bitmap(new MemoryStream(cover));
                art.Background = picture is null ? Look.Glass : new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
                art.Child = picture is null ? Look.Picture(media.Kind == MediaKind.Music ? Icon.Note : Icon.Play, Look.Dim) : null;
            }
            waves.Tint = progress.Tint = CoverColor.Of(media.Cover);
            progress.Session = media;
        }
        InvalidateArrange();
        Run();
    }

    private void Run()
    {
        var isPlaying = look.State == PillState.Playing;
        waves.Set(isPlaying, isLive && waves.IsVisible);
        progress.Set(isPlaying, isLive && progress.IsVisible);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var (w, h) = (final.Width, final.Height);
        art.Arrange(new Rect(Side, Top, Art, Art));
        waves.Arrange(new Rect(w - Side - waves.Width, (h - waves.Height) / 2, waves.Width, waves.Height));
        progress.Arrange(new Rect(w - Side - progress.Width, (h - progress.Height) / 2, progress.Width, progress.Height));
        dot.Arrange(new Rect((w - 6) / 2, (h - 6) / 2, 6, 6));
        return final;
    }

    private sealed class Ellipse : Control
    {
        public override void Render(DrawingContext c) => c.DrawEllipse(Look.Tint, null, new Point(3, 3), 3, 3);
    }

    /// 四根音浪，各走各的。一秒二十下就够，单独一个控件，只重画这一小块。
    private sealed class Waves : Control
    {
        private const double Thick = 2.5, Apart = 4.5, Low = 4, High = 13, Settle = 0.25;
        private static readonly (double Speed, double Phase)[] Bars = [(7.3, 0), (9.7, 1.9), (6.1, 4.1), (8.4, 2.8)];
        private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
        private double time, level;
        private bool isPlaying;

        public IBrush Tint { get; set { field = value; InvalidateVisual(); } } = CoverColor.Of(null);

        public Waves()
        {
            (Width, Height) = (16, 14);
            timer.Tick += (_, _) => Step();
        }

        public bool IsTicking => timer.IsEnabled;

        /// 暂停了缩成四个点，缩完就停。
        public void Set(bool playing, bool isShown)
        {
            isPlaying = playing;
            if (isShown && (playing || level > 0)) timer.Start();
            else
            {
                timer.Stop();
                // 没露着的时候直接到位，下次出来不补动画。
                if (!isShown && !playing) level = 0;
                InvalidateVisual();
            }
        }

        private void Step()
        {
            time += 0.05;
            level = Math.Clamp(level + (isPlaying ? 0.05 : -0.05) / Settle, 0, 1);
            if (!isPlaying && level <= 0) timer.Stop();
            InvalidateVisual();
        }

        public override void Render(DrawingContext c)
        {
            for (var i = 0; i < Bars.Length; i++)
            {
                var wave = 0.5 + 0.5 * Math.Sin(time * Bars[i].Speed + Bars[i].Phase);
                var height = Thick + level * (Low - Thick + (High - Low) * wave);
                c.DrawRectangle(Tint, null, new Rect(i * Apart, (Height - height) / 2, Thick, height), Thick / 2, Thick / 2);
            }
        }
    }

    /// 视频的进度圈。没有时长就画个三角。一秒走一下。
    private sealed class Progress : Control
    {
        private static readonly IBrush Track = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255));
        private readonly DispatcherTimer second = new() { Interval = TimeSpan.FromSeconds(1) };
        private MediaSession? session;
        private bool isPlaying;

        public Progress()
        {
            (Width, Height) = (16, 16);
            second.Tick += (_, _) => InvalidateVisual();
        }

        public bool IsTicking => second.IsEnabled;

        public IBrush Tint { get; set { field = value; InvalidateVisual(); } } = CoverColor.Of(null);

        public MediaSession Session
        {
            set
            {
                var was = session;
                session = value;
                if (was is null || (was.Position, was.At, was.Duration) != (value.Position, value.At, value.Duration)) InvalidateVisual();
            }
        }

        public void Set(bool playing, bool isShown)
        {
            if (isPlaying != playing)
            {
                isPlaying = playing;
                Opacity = playing ? 1 : 0.4;
            }
            if (playing && isShown && session is { Duration.Ticks: > 0 }) second.Start();
            else second.Stop();
        }

        public override void Render(DrawingContext c)
        {
            if (session is not { } s) return;
            if (s.Duration <= TimeSpan.Zero)
            {
                var triangle = Geometry.Parse("M4.5,3 L13,8 L4.5,13 Z");
                c.DrawGeometry(Tint, null, triangle);
                return;
            }
            var center = new Point(8, 8);
            c.DrawEllipse(null, new Pen(Track, 2), center, 7, 7);
            Ring.Draw(c, center, 7, s.Now(DateTimeOffset.Now) / s.Duration, Tint);
        }
    }
}

/// 从 12 点方向顺时针的一段弧。
public static class Ring
{
    public static void Draw(DrawingContext c, Point center, double radius, double part, IBrush color)
    {
        part = Math.Clamp(part, 0, 0.999);
        if (part <= 0) return;
        Point On(double turn) => center + new Point(Math.Sin(turn * 2 * Math.PI) * radius, -Math.Cos(turn * 2 * Math.PI) * radius);
        var arc = new StreamGeometry();
        using (var g = arc.Open())
        {
            g.BeginFigure(On(0), false);
            g.ArcTo(On(part), new Size(radius, radius), 0, part > 0.5, SweepDirection.Clockwise);
        }
        c.DrawGeometry(null, new Pen(color, 2, lineCap: PenLineCap.Round), arc);
    }
}
