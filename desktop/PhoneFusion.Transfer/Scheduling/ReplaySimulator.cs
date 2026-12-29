namespace PhoneFusion.Transfer.Scheduling;

public sealed record JobResult(TransferJob Job, double Response, double Turnaround, double Waiting)
{
    /// <summary>Turnaround divided by the time the job would need with the whole link to itself.</summary>
    public double Slowdown { get; init; }
}

public sealed record RunSummary(string Policy, IReadOnlyList<JobResult> Jobs, double Makespan)
{
    public double MeanResponse => Jobs.Average(j => j.Response);
    public double MeanTurnaround => Jobs.Average(j => j.Turnaround);
    public double MeanWaiting => Jobs.Average(j => j.Waiting);
    public double MaxWaiting => Jobs.Max(j => j.Waiting);
    public double MaxSlowdown => Jobs.Max(j => j.Slowdown);

    /// <summary>
    /// Jain's fairness index over 1/slowdown. 1.0 means every job was slowed by the same factor;
    /// 1/n means one job received all the service.
    /// </summary>
    public double Fairness
    {
        get
        {
            var x = Jobs.Select(j => 1 / j.Slowdown).ToArray();
            return x.Sum() * x.Sum() / (x.Length * x.Sum(v => v * v));
        }
    }
}

/// <summary>
/// Replays a workload through the real <see cref="TransferScheduler"/> on a virtual clock with a
/// simulated link, so the policies can be compared repeatably and without a phone (experiment E10).
/// The link's capacity is divided equally between the worker connections.
/// </summary>
public static class ReplaySimulator
{
    public static RunSummary Run(IEnumerable<TransferJob> workload, ISchedulingPolicy policy,
        int workers = 1, double linkBytesPerSecond = 20e6, int chunkSize = 1024 * 1024)
    {
        var pending = new Queue<TransferJob>(workload.OrderBy(j => j.Arrival).ThenBy(j => j.Id));
        var scheduler = new TransferScheduler(policy, chunkSize);
        var workerRate = linkBytesPerSecond / workers;
        var busyUntil = new double[workers];
        var grants = new ChunkGrant?[workers];
        var now = 0.0;

        while (true)
        {
            while (pending.Count > 0 && pending.Peek().Arrival <= now) scheduler.Submit(pending.Dequeue());

            // Finish chunks whose time has come, earliest first, before handing out new ones.
            foreach (var w in Enumerable.Range(0, workers).Where(w => grants[w] is not null && busyUntil[w] <= now).OrderBy(w => busyUntil[w]))
            {
                scheduler.Complete(grants[w]!.Value, busyUntil[w]);
                grants[w] = null;
            }

            for (var w = 0; w < workers; w++)
            {
                if (grants[w] is not null || !scheduler.TryDispatch(w, now, out var grant)) continue;
                grants[w] = grant;
                busyUntil[w] = now + grant.Length / workerRate;
            }

            var nextCompletion = Enumerable.Range(0, workers).Where(w => grants[w] is not null).Select(w => busyUntil[w]).DefaultIfEmpty(double.PositiveInfinity).Min();
            var nextArrival = pending.Count > 0 ? pending.Peek().Arrival : double.PositiveInfinity;
            var next = Math.Min(nextCompletion, nextArrival);
            if (double.IsPositiveInfinity(next)) break;
            now = next;
        }

        var results = scheduler.Jobs
            .Select(s => new JobResult(s.Job, s.ResponseTime, s.TurnaroundTime, s.WaitingTime)
            {
                Slowdown = s.TurnaroundTime / Math.Max(s.Job.SizeBytes / linkBytesPerSecond, 1e-9),
            })
            .OrderBy(r => r.Job.Id).ToList();
        return new RunSummary(policy.Name, results, now);
    }
}

/// <summary>Reproducible workloads for the scheduling experiment.</summary>
public static class Workloads
{
    /// <summary>
    /// The mix named in the specification for E10: many small files, a few very large ones and one
    /// urgent file that arrives while the large ones are in progress.
    /// </summary>
    public static IReadOnlyList<TransferJob> Mixed(int seed = 1, int smallFiles = 40)
    {
        var random = new Random(seed);
        var jobs = new List<TransferJob>();
        var id = 0;
        long[] large = [1_000_000_000, 600_000_000, 300_000_000];
        for (var i = 0; i < large.Length; i++)
            jobs.Add(new TransferJob(id++, $"video{i + 1}.mp4", large[i], Priority: 0, Arrival: i));
        for (var i = 0; i < smallFiles; i++)
            jobs.Add(new TransferJob(id++, $"photo{i + 1}.jpg", random.Next(50_000, 4_000_000), Priority: 1,
                Arrival: Math.Round(random.NextDouble() * 20, 3)));
        jobs.Add(new TransferJob(id, "urgent.pdf", 20_000_000, Priority: 10, Arrival: 5));
        return jobs;
    }
}
