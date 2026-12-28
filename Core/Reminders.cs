namespace Notch.Core;

public sealed record Reminder(string Id, string Title, DateTimeOffset Due, string? Note = null)
{
    /// 事情本身几点。说了「提前二十分钟提醒」时，它比 Due 晚。
    public DateTimeOffset Start { get; init; } = Due;
    public Kind Kind { get; init; }
    /// 是哪件事的。一件事可能有好几次提醒，各有各的 Id。
    public string Of { get; init; } = Id;
    /// 后面还有离得更近的提醒，这一次只是先打个招呼。
    public bool HasMore { get; init; }
    public bool IsAllDay { get; init; }
    /// 手机上哪个日历的，显示时用它的颜色。
    public string? Calendar { get; init; }
}

/// 弹出来那一刻，外面是什么情况。
public readonly record struct Surroundings(bool IsFullscreen, bool IsAway);

/// 一条提醒弹到哪一步了，存在电脑上，重开以后接着算。Due 对得上才算同一次。
public sealed record Seen(string Id, DateTimeOffset Due, DateTimeOffset Next, int Shows, bool IsDone);

/// 决定什么时候弹哪一条。只管规矩，不碰界面，也不自己看表，所以好测。
public sealed class ReminderQueue(Settings settings)
{
    /// 弹出后停多久。
    public static readonly TimeSpan Stay = TimeSpan.FromSeconds(20);
    /// 没人理，过多久再弹一次。
    public static readonly TimeSpan Again = TimeSpan.FromMinutes(10);
    /// 一条提醒最多自己弹几次。推迟是用户要的，不算在里面。日程过了就过去了，只弹一次。
    public const int MaxShows = 2;
    /// 能推迟几分钟。
    public static readonly int[] SnoozeMinutes = [5, 10, 20];

    private sealed class Entry(Reminder reminder)
    {
        public Reminder Reminder = reminder;
        public DateTimeOffset Next = reminder.Due;
        public int Shows;
        public bool IsDone;
    }

    private readonly Dictionary<string, Entry> entries = [];
    /// 上次关掉以前的，等提醒读进来再对上。
    private Dictionary<string, Seen> remembered = [];

    /// 弹过的、推迟过的。没动过的不用记。
    public IReadOnlyList<Seen> Memory
    {
        get => [.. entries.Values.Where(e => e.Shows > 0 || e.IsDone || e.Next != e.Reminder.Due)
            .Select(e => new Seen(e.Reminder.Id, e.Reminder.Due, e.Next, e.Shows, e.IsDone))];
        init => remembered = value.DistinctBy(s => s.Id).ToDictionary(s => s.Id);
    }

    /// Memory 变了，该存了。
    public event Action? Changed;

    public Settings Settings { get; set; } = settings;
    public Reminder? Current { get; private set; }

    /// 日历重新读了一遍。勾掉、推迟过的都记着；改了时间的当成新的。
    public void Update(IEnumerable<Reminder> reminders)
    {
        var fresh = reminders.ToDictionary(r => r.Id);
        foreach (var gone in entries.Keys.Except(fresh.Keys).ToList()) entries.Remove(gone);
        foreach (var r in fresh.Values)
        {
            if (entries.TryGetValue(r.Id, out var entry) && entry.Reminder.Due == r.Due) entry.Reminder = r;
            else entries[r.Id] = remembered.GetValueOrDefault(r.Id) is { } was && was.Due == r.Due
                ? new Entry(r) { Next = was.Next, Shows = was.Shows, IsDone = was.IsDone } : new Entry(r);
        }
        // 只在刚打开时对一次。
        remembered = [];
        if (Current is null) return;
        // 正弹着的那条在别处删了或改了时间，就收走。
        Current = entries.TryGetValue(Current.Id, out var now) && now.Reminder.Due == Current.Due ? now.Reminder : null;
    }

    public void Add(Reminder reminder) => entries[reminder.Id] = new Entry(reminder);

    /// 该弹的那条，没有就是 null。一次只弹一条，先到点的先弹。
    public Reminder? Tick(DateTimeOffset now, Surroundings around)
    {
        if (Current is not null) return null;
        // 人不在就等回来；全屏听设置的。都只是晚点弹，不会漏掉。
        if (around.IsAway || (around.IsFullscreen && Settings.Fullscreen == FullscreenMode.Wait)) return null;
        var entry = entries.Values
            .Where(e => !e.IsDone && e.Shows < (e.Reminder.Kind == Kind.Event || e.Reminder.HasMore ? 1 : MaxShows) && e.Next <= now)
            .MinBy(e => (e.Next, e.Reminder.Id));
        if (entry is null) return null;
        entry.Shows++;
        // 弹着的时候关掉软件，也算弹过一次了，过一会儿才再弹。
        entry.Next = now + Again;
        Current = entry.Reminder;
        Changed?.Invoke();
        return Current;
    }

    /// 停够了没人理。
    public void Ignore(DateTimeOffset now) => Close(e => e.Next = now + Again);

    /// 这一次不再弹了。
    public void Drop() => Close(e => e.Shows = MaxShows);

    public void Complete() => Close(e => e.IsDone = true);

    public void Snooze(DateTimeOffset now, int minutes) => Close(e =>
    {
        e.Next = now.AddMinutes(minutes);
        e.Shows = 0;
    });

    /// 还没勾掉的，给「今天的安排」用。
    public IReadOnlyList<Reminder> Pending =>
        [.. entries.Values.Where(e => !e.IsDone).Select(e => e.Reminder).OrderBy(r => r.Due)];

    private void Close(Action<Entry> change)
    {
        if (Current is null) return;
        if (entries.TryGetValue(Current.Id, out var entry)) change(entry);
        Current = null;
        Changed?.Invoke();
    }
}
