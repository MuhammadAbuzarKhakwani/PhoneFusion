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

/// <summary>Round robin: every ready job in turn gets a quantum of chunks. Fair and responsive; more interleaving.</summary>
public sealed class RoundRobin(int quantumChunks) : ISchedulingPolicy
{
    public string Name => $"RR(q={QuantumChunks})";
    public int QuantumChunks { get; } = quantumChunks >= 1 ? quantumChunks : throw new ArgumentOutOfRangeException(nameof(quantumChunks));
    // The job served least recently goes next; a job never yet served counts as oldest, in arrival order.
    public JobState Select(IReadOnlyList<JobState> ready, double now) =>
        ready.MinBy(j => (j.LastServedTick, j.Job.Arrival, j.Job.Id))!;
}

/// <summary>
/// Priority scheduling, pre-emptive at chunk boundaries. With ageing, a job gains one priority level for
/// every <see cref="AgeingSeconds"/> it has gone unserved, so a low-priority job cannot starve.
/// Without ageing (infinite interval) a steady supply of urgent work starves everything else.
/// </summary>
public sealed class PriorityWithAgeing(double ageingSeconds = 5) : ISchedulingPolicy
{
    public double AgeingSeconds { get; } = ageingSeconds;
    public string Name => double.IsPositiveInfinity(AgeingSeconds) ? "Priority(no ageing)" : $"Priority(age={AgeingSeconds:0.#}s)";
    public int QuantumChunks => 1;

    public double EffectivePriority(JobState job, double now) =>
        job.Job.Priority + (double.IsPositiveInfinity(AgeingSeconds) ? 0 : Math.Max(0, now - job.LastServedTime) / AgeingSeconds);

    public JobState Select(IReadOnlyList<JobState> ready, double now) =>
        ready.MinBy(j => (-EffectivePriority(j, now), j.Job.Arrival, j.Job.Id))!;
}
