namespace PhoneFusion.Core.Supervision;

/// <summary>
/// Decides whether and when a failed child is restarted.
/// Back-off doubles from <see cref="InitialDelay"/> up to <see cref="MaxDelay"/>.
/// More than <see cref="MaxFailures"/> failures inside <see cref="Window"/> is a crash loop:
/// the supervisor stops trying and reports it, instead of restarting forever.
/// A run that lasted at least <see cref="StableAfter"/> resets the back-off.
/// </summary>
public sealed class RestartPolicy
{
    public TimeSpan InitialDelay { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan MaxDelay { get; init; } = TimeSpan.FromSeconds(4);
    public int MaxFailures { get; init; } = 5;
    public TimeSpan Window { get; init; } = TimeSpan.FromSeconds(60);
    public TimeSpan StableAfter { get; init; } = TimeSpan.FromSeconds(30);

    private readonly Queue<DateTimeOffset> _failures = new();
    // Null until first use: the properties above are set by an object initializer, which runs after
    // the constructor, so the starting delay must not be captured at construction time.
    private TimeSpan? _next;

    /// <summary>Returns the delay before the next start, or null when the child is in a crash loop.</summary>
    public TimeSpan? OnExit(DateTimeOffset now, TimeSpan ranFor)
    {
        var _nextDelay = _next ?? InitialDelay;
        if (ranFor >= StableAfter) _nextDelay = InitialDelay;

        _failures.Enqueue(now);
        while (_failures.Count > 0 && now - _failures.Peek() > Window) _failures.Dequeue();
        if (_failures.Count > MaxFailures) return null;

        var doubled = TimeSpan.FromTicks(_nextDelay.Ticks * 2);
        _next = doubled < MaxDelay ? doubled : MaxDelay;
        return _nextDelay;
    }

    public void Reset()
    {
        _failures.Clear();
        _next = null;
    }
}
