using PhoneFusion.Transfer.Scheduling;

namespace PhoneFusion.Transfer.Send;

/// <summary>One policy's result on a workload. Times in seconds.</summary>
public sealed record PolicyRow(string Key, string Label, double AvgWaiting, double AvgTurnaround, double AvgResponse, double MaxWaiting, int ContextSwitches);

/// <summary>The comparison behind the recommendation, and the recommendation in words.</summary>
public sealed record PolicyAdvice(IReadOnlyList<PolicyRow> Rows, PolicyRow Recommended, PolicyRow Baseline,
    string LeastWaiting, string LeastWorstWait, string FewestSwitches, string Verdict, double LinkBytesPerSecond, int Files)
{
    /// <summary>The fixed cost per file the replay was given, in seconds (see <see cref="SendSnapshot.LinkFit"/>).</summary>
    public double SecondsPerFile { get; init; }
}

/// <summary>
/// "Which policy suits these files?" answered the plain way: run the recorded workload (the real
/// arrival times and sizes of the files queued or just sent) through the scheduler once per policy, on
/// a simulated link of the speed that was measured, and compare.
///
/// It is a table and one rule, not anything cleverer. The rule: recommend the policy with the lowest
/// average waiting time; among policies within 1% of that, the one with fewest context switches. The
/// worst single wait is reported beside it, because the policy that is best on average is the one that
/// can make a large file wait longest.
/// </summary>
public static class PolicyAdvisor
{
    /// <param name="secondsPerFile">
    /// The fixed cost of sending any file (starting its process, closing it). The replay knows only
    /// sizes, so the cost is given to it as extra bytes on every file: the time they take at the link's
    /// speed is the cost.
    /// </param>
    public static PolicyAdvice? Compare(IReadOnlyList<TransferJob> workload, double linkBytesPerSecond, string currentKey, double secondsPerFile = 0, int chunkBytes = SendEngine.ChunkBytes)
    {
        if (workload.Count < 2 || linkBytesPerSecond <= 0) return null;
        // The replay starts its clock at the first arrival.
        var origin = workload.Min(j => j.Arrival);
        var extra = (long)(Math.Max(0, secondsPerFile) * linkBytesPerSecond);
        var shifted = workload.Select(j => j with { Arrival = j.Arrival - origin, SizeBytes = j.SizeBytes + extra }).ToList();
        var rows = SendPolicies.All.Select(p =>
        {
            var run = ReplaySimulator.Run(shifted, p.Make(), workers: 1, linkBytesPerSecond: linkBytesPerSecond, chunkSize: chunkBytes);
            return new PolicyRow(p.Key, p.Label, run.MeanWaiting, run.MeanTurnaround, run.MeanResponse, run.MaxWaiting, run.ContextSwitches);
        }).ToList();

        var least = rows.Min(r => r.AvgWaiting);
        var recommended = rows.Where(r => r.AvgWaiting <= least * 1.01 + 1e-9).OrderBy(r => r.ContextSwitches).ThenBy(r => r.AvgWaiting).First();
        var baseline = rows.First(r => r.Key == "fcfs");
        var current = rows.FirstOrDefault(r => r.Key == currentKey) ?? baseline;

        static string Seconds(double s) => s < 10 ? $"{s:0.00} s" : $"{s:0.0} s";
        string Against(PolicyRow other) => other.AvgWaiting <= recommended.AvgWaiting * 1.01 + 1e-9
            ? $"the same as {other.Label}"
            : $"{(1 - recommended.AvgWaiting / other.AvgWaiting) * 100:0}% less than {other.Label} ({Seconds(other.AvgWaiting)})";

        var verdict = $"For these {workload.Count} files, replayed under every policy, {recommended.Label} gives the lowest average wait: {Seconds(recommended.AvgWaiting)}, {Against(baseline)}";
        if (current.Key != baseline.Key && current.Key != recommended.Key) verdict += $" and {Against(current)}";
        verdict += $". Its longest single wait is {Seconds(recommended.MaxWaiting)} and it switches files {recommended.ContextSwitches} times.";
        if (current.Key == recommended.Key) verdict += " That is the policy in use.";

        return new PolicyAdvice(rows, recommended, baseline,
            rows.MinBy(r => r.AvgWaiting)!.Label, rows.MinBy(r => r.MaxWaiting)!.Label, rows.MinBy(r => r.ContextSwitches)!.Label,
            verdict, linkBytesPerSecond, workload.Count) { SecondsPerFile = Math.Max(0, secondsPerFile) };
    }

    /// <summary>The workload a snapshot records: every file that was not refused or cancelled before it started, with its real arrival time and size.</summary>
    public static IReadOnlyList<TransferJob> WorkloadOf(SendSnapshot snapshot) =>
        snapshot.Items.Where(i => i.State is not (SendState.Cancelled or SendState.Failed) && i.Size > 0)
            .Select(i => new TransferJob(i.Id, i.Name, i.Size, i.Priority, i.Arrival)).ToList();
}
