namespace PhoneFusion.Transfer.Scheduling;

/// <summary>A scheduling policy: which ready job a free worker serves next, and for how many chunks.</summary>
public interface ISchedulingPolicy
{
    string Name { get; }
    /// <summary>Chunks a worker sends before the policy is asked again. int.MaxValue means run to completion.</summary>
    int QuantumChunks { get; }
    /// <param name="ready">Jobs that still have chunks to hand out. Never empty.</param>
    JobState Select(IReadOnlyList<JobState> ready, double now);
}

/// <summary>First come, first served: earliest arrival runs to completion. Simple; long jobs delay everything behind them.</summary>
public sealed class FirstComeFirstServed : ISchedulingPolicy
{
    public string Name => "FCFS";
    public int QuantumChunks => int.MaxValue;
    public JobState Select(IReadOnlyList<JobState> ready, double now) =>
        ready.MinBy(j => (j.Job.Arrival, j.Job.Id))!;
}

/// <summary>Shortest job first (non-pre-emptive): least remaining data runs to completion. Best mean turnaround; can starve large files.</summary>
public sealed class ShortestJobFirst : ISchedulingPolicy
{
    public string Name => "SJF";
    public int QuantumChunks => int.MaxValue;
    public JobState Select(IReadOnlyList<JobState> ready, double now) =>
        ready.MinBy(j => (j.RemainingBytes, j.Job.Arrival, j.Job.Id))!;
}

/// <summary>Shortest remaining time first: pre-emptive SJF, re-decided after every chunk.</summary>
public sealed class ShortestRemainingTimeFirst : ISchedulingPolicy
{
    public string Name => "SRTF";
    public int QuantumChunks => 1;
    public JobState Select(IReadOnlyList<JobState> ready, double now) =>
        ready.MinBy(j => (j.RemainingBytes, j.Job.Arrival, j.Job.Id))!;
}

/// <summary>Longest job first (non-pre-emptive). Studied as the opposite of SJF: it starves short jobs.</summary>
public sealed class LongestJobFirst : ISchedulingPolicy
{
    public string Name => "LJF";
    public int QuantumChunks => int.MaxValue;
    public JobState Select(IReadOnlyList<JobState> ready, double now) =>
        ready.MinBy(j => (-j.RemainingBytes, j.Job.Arrival, j.Job.Id))!;
}

/// <summary>
/// Longest remaining time first: pre-emptive LJF, re-decided after every chunk. On a tie the job
/// already running keeps the link (no needless context switch); otherwise the earliest arrival wins.
/// </summary>
public sealed class LongestRemainingTimeFirst : ISchedulingPolicy
{
    public string Name => "LRTF";
    public int QuantumChunks => 1;
    public JobState Select(IReadOnlyList<JobState> ready, double now)
    {
        var running = ready.Where(j => j.LastServedTick > 0).MaxBy(j => j.LastServedTick);
        return ready.MinBy(j => (-j.RemainingBytes, ReferenceEquals(j, running) ? 0 : 1, j.Job.Arrival, j.Job.Id))!;
    }
}

/// <summary>Round robin: every ready job in turn gets a quantum of chunks. Fair and responsive; more interleaving.</summary>
public sealed class RoundRobin(int quantumChunks) : ISchedulingPolicy
{
    public string Name => $"RR(q={QuantumChunks})";
    public int QuantumChunks { get; } = quantumChunks >= 1 ? quantumChunks : throw new ArgumentOutOfRangeException(nameof(quantumChunks));
    // A true FIFO ready queue: a job joins the back when it arrives, and again each time its quantum
    // ends. A job that arrives at the very moment another is pre-empted goes in front of it, which is
    // the textbook convention (and the one the course labs use).
    public JobState Select(IReadOnlyList<JobState> ready, double now) =>
        ready.MinBy(j => (j.QueuedAt, j.FirstDispatch is null ? 0 : 1, j.Job.Arrival, j.Job.Id))!;
}

/// <summary>
/// Priority scheduling, pre-emptive at chunk boundaries. With ageing, a job gains one priority level for
/// every <see cref="AgeingSeconds"/> it has gone unserved, so a low-priority job cannot starve.
/// Without ageing (infinite interval) a steady supply of urgent work starves everything else.
/// </summary>
/// <param name="preemptive">
/// True: re-decided after every chunk, so an urgent file overtakes one in progress (what the product uses).
/// False: the chosen job runs to completion, as in the textbook non-pre-emptive priority algorithm.
/// </param>
public sealed class PriorityWithAgeing(double ageingSeconds = 5, bool preemptive = true) : ISchedulingPolicy
{
    public double AgeingSeconds { get; } = ageingSeconds;
    public string Name => (double.IsPositiveInfinity(AgeingSeconds) ? "Priority(no ageing" : $"Priority(age={AgeingSeconds:0.#}s")
                          + (preemptive ? ")" : ", non-pre-emptive)");
    public int QuantumChunks => preemptive ? 1 : int.MaxValue;

    public double EffectivePriority(JobState job, double now) =>
        job.Job.Priority + (double.IsPositiveInfinity(AgeingSeconds) ? 0 : Math.Max(0, now - job.LastServedTime) / AgeingSeconds);

    public JobState Select(IReadOnlyList<JobState> ready, double now) =>
        ready.MinBy(j => (-EffectivePriority(j, now), j.Job.Arrival, j.Job.Id))!;
}
