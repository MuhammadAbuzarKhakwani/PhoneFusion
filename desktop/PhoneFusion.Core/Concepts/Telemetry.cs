using System.Globalization;
using System.Text.RegularExpressions;
using PhoneFusion.Core.Supervision;

namespace PhoneFusion.Core.Concepts;

/// <summary>
/// The last N readings of one figure, for a chart that scrolls.
///
/// The problem: the dashboard keeps about twenty such series and adds to each every second for as long
/// as it is open. A list that drops its first element moves every other element each time; this keeps
/// one array and overwrites the oldest slot, so adding a reading allocates nothing and costs the same
/// however long the dashboard has been open.
/// </summary>
public sealed class History(int capacity)
{
    private readonly double[] _values = new double[capacity > 0 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity))];
    private int _next;

    public int Capacity => _values.Length;
    public int Count { get; private set; }

    public void Add(double value)
    {
        _values[_next] = value;
        _next = (_next + 1) % _values.Length;
        if (Count < _values.Length) Count++;
    }

    /// <summary>Reading number <paramref name="index"/>, 0 being the oldest one still kept.</summary>
    public double this[int index]
    {
        get
        {
            if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
            return _values[(_next - Count + index + 2 * _values.Length) % _values.Length];
        }
    }

    /// <summary>The newest reading; null before the first.</summary>
    public double? Latest => Count == 0 ? null : this[Count - 1];

    /// <summary>The largest reading kept; 0 when there is none.</summary>
    public double Max()
    {
        double max = 0;
        for (var i = 0; i < Count; i++) max = Math.Max(max, this[i]);
        return max;
    }

    public void Clear() { Count = 0; _next = 0; }
}

/// <summary>
/// Turns a counter that only grows (bytes through a pipe) into a rate.
/// A counter that went down belongs to a new process or a new connection: that reading gives no rate
/// and becomes the new starting point, so a restart never shows as a huge or negative figure.
/// </summary>
public sealed class RateMeter
{
    private long _lastTotal;
    private double _lastAt;
    private bool _primed;

    /// <param name="total">The counter now.</param>
    /// <param name="at">The time of this reading in seconds, on any steady clock.</param>
    /// <returns>Units per second since the previous reading; 0 for the first reading or after a reset.</returns>
    public double Update(long total, double at)
    {
        double rate = 0;
        if (_primed && total >= _lastTotal && at > _lastAt) rate = (total - _lastTotal) / (at - _lastAt);
        _lastTotal = total;
        _lastAt = at;
        _primed = true;
        return rate;
    }
}

public enum HealthLevel { Ok, Degraded, Fault, NoPhone }

/// <summary>What the status bar's verdict is worked out from. Every field is read from the running app.</summary>
public sealed record HealthInput(bool PhoneReady, bool ControlLinkKnown, bool ControlLinkUp, int ChildrenRunning,
    IReadOnlyList<string> WaitingToRestart, IReadOnlyList<string> GivenUp);

public sealed record FeedEvent(DateTimeOffset At, string Source, string Text, HealthLevel Level = HealthLevel.Ok);

/// <summary>Small calculations the dashboard's panels share. Kept apart from the drawing so they can be tested.</summary>
public static partial class Telemetry
{
    /// <summary>
    /// The top of a chart's axis: the smallest of 1, 2, 5, 10, 20, 50, ... that holds the largest value,
    /// and never less than <paramref name="floor"/>, so a quiet series is not blown up to fill the chart.
    /// </summary>
    public static double NiceMax(double largest, double floor = 1)
    {
        var need = Math.Max(largest, floor);
        if (!(need > 0) || double.IsInfinity(need)) return floor > 0 ? floor : 1;
        var power = Math.Pow(10, Math.Floor(Math.Log10(need)));
        foreach (var step in new[] { 1.0, 2.0, 5.0, 10.0 })
            if (need <= step * power * (1 + 1e-9)) return step * power;
        return 10 * power;
    }

    /// <summary>
    /// Splits the phone's memory three ways, in kilobytes: used by programs, holding cached files, free.
    /// The kernel's figures are read at slightly different moments and can add up to more than the
    /// total; each part is cut to what is left so the three always add up to the total exactly.
    /// </summary>
    public static (ulong Used, ulong Cached, ulong Free) MemoryParts(ulong totalKb, ulong freeKb, ulong cachedKb)
    {
        var free = Math.Min(freeKb, totalKb);
        var cached = Math.Min(cachedKb, totalKb - free);
        return (totalKb - free - cached, cached, free);
    }

    /// <summary>"0 B/s", "812 B/s", "4.2 KB/s", "1.25 MB/s".</summary>
    public static string Rate(double bytesPerSecond) =>
        Figures.Bytes((long)Math.Round(Math.Max(0, bytesPerSecond))) + "/s";

    /// <summary>"00:04:07", "27:15:02": hours do not wrap at a day, because an uptime is a length of time.</summary>
    public static string Clock(TimeSpan time)
    {
        if (time < TimeSpan.Zero) time = TimeSpan.Zero;
        return string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}");
    }

    /// <summary>
    /// Processor use between two readings of a process's processor time, as a percentage of ONE core
    /// (so a process keeping two cores busy reads 200), the same unit the phone's figures use.
    /// </summary>
    public static double CpuShare(TimeSpan before, TimeSpan after, double seconds) =>
        seconds <= 0 || after < before ? 0 : (after - before).TotalSeconds / seconds * 100;

    /// <summary>
    /// The part of a block of the Gantt chart that falls inside the visible stretch of time, as
    /// fractions of the chart's width. False if none of it is visible.
    /// </summary>
    public static bool ClipToWindow(double start, double end, double from, double to, out double left, out double right)
    {
        left = right = 0;
        if (to <= from || end <= from || start >= to || end < start) return false;
        left = (Math.Max(start, from) - from) / (to - from);
        right = (Math.Min(end, to) - from) / (to - from);
        return true;
    }

    /// <summary>
    /// The one-line verdict in the status bar. It only reports what can be seen from the laptop: whether
    /// a phone is attached, whether the control connection answers, and what the supervisor is doing
    /// with its children. It says nothing about things nobody measured.
    /// </summary>
    public static (HealthLevel Level, string Text) Health(HealthInput input)
    {
        if (!input.PhoneReady) return (HealthLevel.NoPhone, "no phone connected");
        if (input.GivenUp.Count > 0) return (HealthLevel.Fault, $"{string.Join(", ", input.GivenUp)}: given up after repeated failures");
        if (input.WaitingToRestart.Count > 0) return (HealthLevel.Degraded, $"{string.Join(", ", input.WaitingToRestart)}: waiting to restart");
        if (input.ControlLinkKnown && !input.ControlLinkUp) return (HealthLevel.Degraded, "control link down, reconnecting");
        return (HealthLevel.Ok, $"{input.ChildrenRunning} {(input.ChildrenRunning == 1 ? "child" : "children")} running");
    }

    /// <summary>
    /// Removes what identifies the phone or the network from a line before it is shown: the phone's
    /// serial number and any network address. The dashboard is shown on a projector, and the app's own
    /// messages name the device they are about.
    /// </summary>
    public static string Scrub(string text, IEnumerable<string?>? secrets = null)
    {
        if (secrets is not null)
            foreach (var secret in secrets)
                if (!string.IsNullOrEmpty(secret) && secret.Length >= 4) text = text.Replace(secret, "(phone)", StringComparison.OrdinalIgnoreCase);
        return Address().Replace(text, "(address)");
    }

    [GeneratedRegex(@"\b\d{1,3}(?:\.\d{1,3}){3}(?::\d{1,5})?\b")]
    private static partial Regex Address();

    /// <summary>One journal entry as a line of the event log. An exit nobody asked for is marked; giving up is a fault.</summary>
    public static FeedEvent FromJournal(ProcessEvent e) => new(e.At, e.Name, e.Describe(), e.Kind switch
    {
        ProcessEventKind.Exited or ProcessEventKind.RestartScheduled => HealthLevel.Degraded,
        ProcessEventKind.GaveUp => HealthLevel.Fault,
        _ => HealthLevel.Ok,
    });

    /// <summary>The newest <paramref name="max"/> events of the supervisor's journal and the session's own feed together, newest first.</summary>
    public static IReadOnlyList<FeedEvent> MergeEvents(IReadOnlyList<ProcessEvent> journal, IReadOnlyList<FeedEvent> feed, int max)
    {
        var merged = new List<FeedEvent>(Math.Min(max * 2, journal.Count + feed.Count));
        for (var i = Math.Max(0, journal.Count - max); i < journal.Count; i++) merged.Add(FromJournal(journal[i]));
        for (var i = Math.Max(0, feed.Count - max); i < feed.Count; i++) merged.Add(feed[i]);
        // A stable sort: two events in the same instant keep the order they were recorded in.
        var ordered = merged.Select((e, i) => (e, i)).OrderByDescending(p => p.e.At).ThenByDescending(p => p.i).Select(p => p.e);
        return ordered.Take(max).ToList();
    }
}

/// <summary>
/// Things that happened to the session and are not a child process starting or ending: the phone woke
/// or slept, the session moved between the cable and Wi-Fi, a file arrived and its checksum matched.
///
/// The problem: these were only written to the log window, as free text with the phone's serial number
/// in it. The dashboard's event log needs them as short, dated lines that are safe to project, so the
/// places where they happen add a line here as well. It only records; nothing reads it to decide anything.
/// </summary>
public sealed class EventFeed(int capacity = 200)
{
    private readonly object _gate = new();
    private readonly Queue<FeedEvent> _events = new();

    public void Add(string source, string text, HealthLevel level = HealthLevel.Ok)
    {
        lock (_gate)
        {
            _events.Enqueue(new FeedEvent(DateTimeOffset.Now, source, text, level));
            while (_events.Count > capacity) _events.Dequeue();
        }
    }

    /// <summary>The events kept, oldest first.</summary>
    public IReadOnlyList<FeedEvent> Recent { get { lock (_gate) return _events.ToArray(); } }
    public int Count { get { lock (_gate) return _events.Count; } }
}
