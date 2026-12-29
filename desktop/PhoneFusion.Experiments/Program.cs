using System.Globalization;
using PhoneFusion.Transfer.Scheduling;
using PhoneFusion.Transfer.Sync;

// Experiment runner. Results are written as CSV under /experiments so charts are generated from data.
//   dotnet run --project desktop/PhoneFusion.Experiments -- e10     scheduling policies (simulated link)
//   dotnet run --project desktop/PhoneFusion.Experiments -- race    race condition with and without the guard

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

switch (args.FirstOrDefault())
{
    case "e10": RunE10(); break;
    case "race": RunRace(); break;
    default: Console.WriteLine("usage: e10 | race"); break;
}

static string OutputDirectory(string experiment)
{
    for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        if (Directory.Exists(Path.Combine(dir.FullName, "experiments")) && Directory.Exists(Path.Combine(dir.FullName, "desktop")))
            return Directory.CreateDirectory(Path.Combine(dir.FullName, "experiments", experiment)).FullName;
    return Directory.CreateDirectory(experiment).FullName;
}

static void RunE10()
{
    const double link = 20e6; // 20 MB/s, the spec's Wi-Fi Direct target
    ISchedulingPolicy[] policies =
    [
        new FirstComeFirstServed(), new ShortestJobFirst(),
        new RoundRobin(1), new RoundRobin(4), new RoundRobin(16),
        new PriorityWithAgeing(5), new PriorityWithAgeing(double.PositiveInfinity),
    ];
    var workload = Workloads.Mixed(seed: 1);
    var dir = OutputDirectory("e10");
    using var summary = new StreamWriter(Path.Combine(dir, "summary.csv"));
    using var perJob = new StreamWriter(Path.Combine(dir, "jobs.csv"));
    summary.WriteLine("workers,policy,mean_response_s,mean_turnaround_s,mean_waiting_s,max_waiting_s,max_slowdown,fairness,urgent_turnaround_s,largest_turnaround_s,makespan_s");
    perJob.WriteLine("workers,policy,job,size_bytes,priority,arrival_s,response_s,turnaround_s,waiting_s,slowdown");

    Console.WriteLine($"E10: {workload.Count} files, {workload.Sum(j => j.SizeBytes) / 1e6:0} MB, simulated link {link / 1e6:0} MB/s\n");
    foreach (var workers in new[] { 1, 4 })
    {
        Console.WriteLine($"workers = {workers}");
        Console.WriteLine($"  {"policy",-22}{"response",10}{"turnaround",12}{"waiting",10}{"max wait",10}{"fairness",10}{"urgent",9}{"largest",9}");
        foreach (var policy in policies)
        {
            var run = ReplaySimulator.Run(workload, policy, workers, link);
            var urgent = run.Jobs.Single(j => j.Job.Name == "urgent.pdf").Turnaround;
            var largest = run.Jobs.MaxBy(j => j.Job.SizeBytes)!.Turnaround;
            Console.WriteLine($"  {run.Policy,-22}{run.MeanResponse,10:0.00}{run.MeanTurnaround,12:0.00}{run.MeanWaiting,10:0.00}{run.MaxWaiting,10:0.00}{run.Fairness,10:0.000}{urgent,9:0.00}{largest,9:0.00}");
            summary.WriteLine($"{workers},{run.Policy},{run.MeanResponse:0.###},{run.MeanTurnaround:0.###},{run.MeanWaiting:0.###},{run.MaxWaiting:0.###},{run.MaxSlowdown:0.###},{run.Fairness:0.####},{urgent:0.###},{largest:0.###},{run.Makespan:0.###}");
            foreach (var j in run.Jobs)
                perJob.WriteLine($"{workers},{run.Policy},{j.Job.Name},{j.Job.SizeBytes},{j.Job.Priority},{j.Job.Arrival:0.###},{j.Response:0.###},{j.Turnaround:0.###},{j.Waiting:0.###},{j.Slowdown:0.###}");
        }
        Console.WriteLine();
    }
    Console.WriteLine($"Times in seconds. CSV written to {dir}");
}

// Four producers and four consumers push 400,000 numbers through a buffer of 8.
// With the guard every number arrives exactly once. Without it the ring's head and count are
// updated by several threads at once, and items are lost, duplicated or corrupted.
static void RunRace()
{
    const int producers = 4, consumers = 4, perProducer = 100_000;
    long expected = (long)producers * perProducer;

    (long Taken, long Sum, long Corrupted) Drive(Func<int, bool> put, Func<(bool Ok, int Value)> take)
    {
        long taken = 0, sum = 0, produced = 0, corrupted = 0;
        var threads = new List<Thread>();
        for (var p = 0; p < producers; p++)
            threads.Add(new Thread(() =>
            {
                var stuck = System.Diagnostics.Stopwatch.StartNew();
                for (var i = 1; i <= perProducer && stuck.ElapsedMilliseconds < 3000; i++)
                {
                    try { while (!put(i) && stuck.ElapsedMilliseconds < 3000) Thread.Yield(); }
                    catch (IndexOutOfRangeException) { Interlocked.Increment(ref corrupted); }
                }
                Interlocked.Increment(ref produced);
            }));
        for (var c = 0; c < consumers; c++)
            threads.Add(new Thread(() =>
            {
                var idle = System.Diagnostics.Stopwatch.StartNew();
                while (Interlocked.Read(ref taken) < expected && idle.ElapsedMilliseconds < 1000)
                {
                    try
                    {
                        var (ok, value) = take();
                        if (!ok) { Thread.Yield(); continue; }
                        Interlocked.Increment(ref taken);
                        Interlocked.Add(ref sum, value);
                        idle.Restart();
                    }
                    catch (IndexOutOfRangeException) { Interlocked.Increment(ref corrupted); }
                }
            }));
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());
        return (Interlocked.Read(ref taken), Interlocked.Read(ref sum), Interlocked.Read(ref corrupted));
    }

    var expectedSum = producers * ((long)perProducer * (perProducer + 1) / 2);
    Console.WriteLine($"expected: {expected} items, sum {expectedSum}\n");

    var unguarded = new UnguardedBuffer<int>(8);
    var gate = new object();
    var r1 = Drive(v => unguarded.TryPut(v), () => (unguarded.TryTake(out var v), v));
    Console.WriteLine($"guard OFF  items {r1.Taken,8}  sum {r1.Sum,14}  index errors {r1.Corrupted,6}  {(r1.Taken == expected && r1.Sum == expectedSum && r1.Corrupted == 0 ? "correct (rerun: the race is timing-dependent)" : "WRONG: items lost, duplicated or corrupted")}");

    var guarded = new MonitorBoundedBuffer<int>(8);
    var r2 = Drive(v => guarded.Put(v), () =>
    {
        using var limit = new CancellationTokenSource(1000);
        try { return (guarded.Take(out var v, limit.Token), v); }
        catch (OperationCanceledException) { return (false, 0); }
    });
    Console.WriteLine($"guard ON   items {r2.Taken,8}  sum {r2.Sum,14}  index errors {r2.Corrupted,6}  {(r2.Taken == expected && r2.Sum == expectedSum ? "correct" : "WRONG")}");
}
