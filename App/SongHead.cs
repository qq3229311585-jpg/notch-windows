using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Notch.Core;

namespace Notch;

/// 播放器右边最上面：没歌词时歌名、歌手占满；有歌词时歌名、歌手缩到左边，细线右边是正在唱的那句和下一句。
public sealed class SongHead : Panel
{
    /// 细线连两边的空。
    private const double Gap = 37, Tall = 55;
    private static readonly IBrush Rule = new SolidColorBrush(Color.FromRgb(58, 58, 60));

    private readonly double width;
    private readonly Func<TimeSpan> where;
    private readonly RollText title = new(23, true), artist = new(16) { Margin = new Thickness(0, 3, 0, 0) };
    private readonly StackPanel plain;
    private readonly StackPanel names = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock shortTitle = Look.Text("", 19, true), shortArtist = Look.One("", 15);
    private readonly Border rule = new() { Width = 1, Height = 46, Background = Rule, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
    private readonly Panel lines = new() { ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly Panel sided;
    /// 换句最多晚这么久，眼睛看不出来。
    private readonly DispatcherTimer singing = new() { Interval = TimeSpan.FromMilliseconds(120) };

    private IReadOnlyList<LyricLine> lyrics = [];
    private bool isPlaying, isAttached;
    private int shown = -1;
    private double lyricSize = 22;

    public SongHead(double width, Func<TimeSpan> where)
    {
        (this.width, this.where) = (width, where);
        plain = new StackPanel { Children = { title, artist } };
        shortTitle.MaxLines = 2;
        shortTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        names.Children.AddRange([shortTitle, shortArtist]);
        sided = new Panel { Height = Tall, Opacity = 0, VerticalAlignment = VerticalAlignment.Top, Children = { names, rule, lines } };
        plain.Transitions = [Look.Glide(OpacityProperty, 300)];
        sided.Transitions = [Look.Glide(OpacityProperty, 300)];
        Children.Add(plain);
        Children.Add(sided);
        singing.Tick += (_, _) => Sing();
    }

    public void Set(string name, string singer, IBrush color, bool isPlaying)
    {
        var isSame = (shortTitle.Text, shortArtist.Text) == (name, singer);
        title.Set(name);
        artist.Set(singer, color);
        (shortTitle.Text, shortArtist.Text, shortArtist.Foreground) = (name, singer, color);
        this.isPlaying = isPlaying;
        if (!isSame) Arrange();
        Sing();
        Run();
    }

    /// 空的就是没有。
    public IReadOnlyList<LyricLine> Lyrics
    {
        set
        {
            if (ReferenceEquals(value, lyrics)) return;
            lyrics = value;
            shown = -1;
            lines.Children.Clear();
            Arrange();
            Sing();
            Run();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        isAttached = true;
        // 到这时才知道用什么字体，重新量一遍。
        Arrange();
        Run();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        isAttached = false;
        Run();
        base.OnDetachedFromVisualTree(e);
    }

    private void Run()
    {
        if (isAttached && isPlaying && lyrics.Count > 0) singing.Start();
        else singing.Stop();
    }

    private double Measure(string text, double size, bool isBold = true)
    {
        using var layout = new Avalonia.Media.TextFormatting.TextLayout(text,
            new Typeface(GetValue(TextElement.FontFamilyProperty), weight: isBold ? FontWeight.SemiBold : FontWeight.Normal), size, null);
        return Math.Ceiling(layout.WidthIncludingTrailingWhitespace) + 1;
    }

    /// 先保证歌名写得完，剩下的全给歌词。按整首歌定一次，唱到哪句都不左右晃。
    private void Arrange()
    {
        var has = lyrics.Count > 0;
        (plain.Opacity, sided.Opacity) = has ? (0, 1) : (1, 0);
        if (!has) return;
        var half = (width - Gap) / 2;
        var needs = Measure(shortTitle.Text ?? "", 19);
        var isLong = needs > half;
        // 歌名长就分两行，字小一点，三行才放得下。
        (shortTitle.FontSize, shortTitle.LineHeight, shortArtist.FontSize) = isLong ? (16, 19, 14) : (19, 25, 15);
        shortArtist.Margin = new Thickness(0, isLong ? 0 : 3, 0, 0);
        // 换行的地方难免参差，按一半多一点留。
        if (isLong) needs = Math.Min(Measure(shortTitle.Text ?? "", 16) * 0.6, half);
        names.Width = Math.Max(needs, Math.Min(Measure(shortArtist.Text ?? "", shortArtist.FontSize, false), half));
        rule.Margin = new Thickness(names.Width + 18, 0, 0, 0);
        lines.Width = width - Gap - names.Width;
        // 十句里九句一行放得下的最大的字，个别特别长的句子不管。
        var wide = lyrics.Select(l => Measure(l.Text, 20)).Order().ElementAt((int)((lyrics.Count - 1) * 0.9));
        lyricSize = new[] { 22.0, 20, 18 }.FirstOrDefault(s => wide * s / 20 <= lines.Width, 18);
    }

    private void Sing()
    {
        if (lyrics.Count == 0) return;
        var at = Core.Lyrics.At(lyrics, where());
        if (at == shown) return;
        var isFirst = shown < 0;
        shown = at;
        var now = Line(lyrics[at].Text, at + 1 < lyrics.Count ? lyrics[at + 1].Text : null);
        // 换得太快时，更早的那句直接拿掉。
        while (lines.Children.Count > 1) lines.Children.RemoveAt(0);
        var old = lines.Children.FirstOrDefault();
        lines.Children.Add(now);
        if (isFirst || !isAttached) { if (old is not null) lines.Children.Remove(old); return; }
        _ = Slide(now, 0, 1, Tall, 0);
        if (old is not null) _ = LeaveAsync(old);
    }

    private async Task LeaveAsync(Control old)
    {
        await Slide(old, 1, 0, 0, -Tall);
        lines.Children.Remove(old);
    }

    /// 一行放不下就占两行，这时不写下一句。
    private StackPanel Line(string text, string? next)
    {
        var isLong = Measure(text, lyricSize) > lines.Width;
        var now = Look.Text(text, isLong ? 18 : lyricSize, true, Brushes.White);
        (now.LineHeight, now.MaxLines, now.TextTrimming) = (isLong ? 24 : 28, 2, TextTrimming.CharacterEllipsis);
        var both = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { now } };
        if (isLong || next is null) return both;
        now.TextWrapping = TextWrapping.NoWrap;
        both.Children.Add(Look.One(next));
        return both;
    }

    private static Task Slide(Control part, double was, double will, double from, double to)
    {
        KeyFrame At(double cue, double opacity, double y) => new()
        {
            Cue = new Cue(cue),
            Setters = { new Avalonia.Styling.Setter(OpacityProperty, opacity), new Avalonia.Styling.Setter(TranslateTransform.YProperty, y) },
        };
        return new Animation
        {
            Duration = TimeSpan.FromMilliseconds(350), Easing = new CubicEaseOut(), FillMode = FillMode.Forward,
            Children = { At(0, was, from), At(1, will, to) },
        }.RunAsync(part);
    }
}
