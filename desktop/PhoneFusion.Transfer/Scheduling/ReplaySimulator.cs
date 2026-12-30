namespace PhoneFusion.Transfer.Scheduling;

public sealed record JobResult(TransferJob Job, double Response, double Turnaround, double Waiting)
{
    /// <summary>Turnaround divided by the time the job would need with the whole link to itself.</summary>
    public double Slowdown { get; init; }
}

/// <summary>One block of a Gantt chart: a job on the link from Start to End.</summary>
public sealed record GanttBlock(TransferJob Job, double Start, double End);

public sealed record RunSummary(string Policy, IReadOnlyList<JobResult> Jobs, double Makespan)
{
    /// <summary>The schedule as a Gantt chart (first worker only). Gaps between blocks are idle time.</summary>
    public IReadOnlyList<GanttBlock> Gantt { get; init; } = [];

    /// <summary>Changes from one job straight to another, with no idle time between them.</summary>
    public int ContextSwitches => Gantt.Zip(Gantt.Skip(1)).Count(pair => pair.First.Job.Id != pair.Second.Job.Id && pair.Second.Start - pair.First.End < 1e-9);

    /// <summary>Share of the elapsed time in which the link was carrying a job.</summary>
    public double Utilization => Makespan <= 0 ? 0 : Gantt.Sum(b => b.End - b.Start) / Makespan;

    /// <summary>Jobs completed per unit of elapsed time, idle time included.</summary>
    public double Throughput => Makespan <= 0 ? 0 : Jobs.Count / Makespan;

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
        var startedAt = new double[workers];
        var gantt = new List<GanttBlock>();
        var now = 0.0;

        while (true)
        {
            while (pending.Count > 0 && pending.Peek().Arrival <= now) scheduler.Submit(pending.Dequeue());

            // Finish chunks whose time has come, earliest first, before handing out new ones.
            foreach (var w in Enumerable.Range(0, workers).Where(w => grants[w] is not null && busyUntil[w] <= now).OrderBy(w => busyUntil[w]))
            {
                scheduler.Complete(grants[w]!.Value, busyUntil[w]);
                if (w == 0)
                {
                    // Consecutive chunks of the same job with no gap are one block of the chart.
                    var job = grants[w]!.Value.Job;
                    if (gantt.Count > 0 && gantt[^1].Job.Id == job.Id && Math.Abs(gantt[^1].End - startedAt[w]) < 1e-9)
                        gantt[^1] = gantt[^1] with { End = busyUntil[w] };
                    else gantt.Add(new GanttBlock(job, startedAt[w], busyUntil[w]));
                }
                grants[w] = null;
            }

            for (var w = 0; w < workers; w++)
            {
                if (grants[w] is not null || !scheduler.TryDispatch(w, now, out var grant)) continue;
                grants[w] = grant;
                startedAt[w] = now;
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
        return new RunSummary(policy.Name, results, now) { Gantt = gantt };
    }

    /// <summary>
    /// Runs a classroom process table (arrival time, burst time, priority in whole time units) through the
    /// real scheduler: one chunk is one time unit and the link carries one chunk per unit.
    /// </summary>
    public static RunSummary RunTimeUnits(IEnumerable<TransferJob> processes, ISchedulingPolicy policy)
    {
        var originals = processes.ToDictionary(p => p.Id);
        var run = Run(originals.Values.Select(p => p with { SizeBytes = p.SizeBytes * 1000 }), policy, workers: 1, linkBytesPerSecond: 1000, chunkSize: 1000);
        // Report against the table as it was given: burst times in time units, not the scaled sizes.
        return run with
        {
            Jobs = run.Jobs.Select(j => j with { Job = originals[j.Job.Id] }).ToList(),
            Gantt = run.Gantt.Select(b => b with { Job = originals[b.Job.Id] }).ToList(),
        };
    }
}

/// <summary>Reproducible workloads for the scheduling experiment.</summary>
public static class Workloads
{
    // The two process tables used in the course's scheduling labs (Labs 5 and 6). Sizes are burst times in
    // time units. The labs write priority with 1 as the most urgent; the scheduler treats a larger number
    // as more urgent, so the lab's priority p is stored as -p.
    private static TransferJob Process(int number, double arrival, int burst, int labPriority) =>
        new(number, $"P{number}", burst, -labPriority, arrival);

    /// <summary>Workload A: P1(0,8,3) P2(1,4,1) P3(2,9,4) P4(3,5,2) P5(4,2,5) as (arrival, burst, priority).</summary>
    public static IReadOnlyList<TransferJob> LabA =>
        [Process(1, 0, 8, 3), Process(2, 1, 4, 1), Process(3, 2, 9, 4), Process(4, 3, 5, 2), Process(5, 4, 2, 5)];

    /// <summary>
    /// The product's own case in the same units: one long video already queued, photos arriving behind
    /// it, and an urgent document last. This is the convoy effect the transfer scheduler exists to avoid.
    /// </summary>
    public static IReadOnlyList<TransferJob> FileTransfers =>
    [
        new(1, "video.mp4", 20, -3, 0), new(2, "photo1.jpg", 2, -2, 1), new(3, "photo2.jpg", 2, -2, 2),
        new(4, "photo3.jpg", 3, -2, 3), new(5, "urgent.pdf", 1, -1, 6), new(6, "notes.txt", 1, -2, 8),
    ];

    /// <summary>Workload B: P1(2,6,3) P2(2,3,2) P3(2,3,1) P4(5,1,4) P5(20,2,1). It contains idle time.</summary>
    public static IReadOnlyList<TransferJob> LabB =>
        [Process(1, 2, 6, 3), Process(2, 2, 3, 2), Process(3, 2, 3, 1), Process(4, 5, 1, 4), Process(5, 20, 2, 1)];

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
