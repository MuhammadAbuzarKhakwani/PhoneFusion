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
    case "e5-loopback": await RunE5LoopbackAsync(args.Skip(1).Select(int.Parse).FirstOrDefault(1024)); break;
    case "e11": RunE11(); break;
    case "deadlock": RunDeadlock(); break;
    case "agent": await PhoneChecks.AgentAsync(args[1], int.Parse(args[2]), args[3], args.Length > 4 ? int.Parse(args[4]) : 4); break;
    case "call": await CallProbe.RunAsync(args[1], int.Parse(args[2]), args[3], args.Length > 4 ? int.Parse(args[4]) : 20, args.Length > 5 ? int.Parse(args[5]) : 300, args.Length > 6 ? args[6] : "/data/local/tmp/pf-agent.apk"); break;
    case "call-loop": await CallProbe.LoopAsync(args[1], int.Parse(args[2]), args[3], args.Length > 4 ? int.Parse(args[4]) : 10, args.Length > 5 ? args[5] : "/data/local/tmp/pf-agent-call.apk"); break;
    case "link": await PhoneChecks.LinkAsync(int.Parse(args[1])); break;
    case "swipe": SwipeProbe.Run(args[1], args[2], args.Length > 3 ? int.Parse(args[3]) : 500, args.Length > 4 ? int.Parse(args[4]) : 350); break;
    case "latency":LatencyProbe.Run(args[1], args.Length > 2 ? int.Parse(args[2]) : 25, args.Length > 3 ? args[3] : args[1]); break;
    default: Console.WriteLine("usage: e10 | e11 | race | deadlock | e5-loopback [megabytes]"); break;
}

// E11, part 1: replay access traces through the cache under each replacement policy at several sizes.
// E11, part 2: the fixed buffer pool against allocating a new buffer for every chunk.
// The traces here are SYNTHETIC models of three usage patterns. Real traces are recorded from the
// phone drive with AccessTrace once that exists, and replayed through this same code.
static void RunE11()
{
    var dir = OutputDirectory("e11");
    var traces = new (string Name, string What, PhoneFusion.Transfer.Memory.BlockKey[] Trace)[]
    {
        ("gallery", "browsing thumbnails: a few popular, many rare", SyntheticTraces.Gallery(seed: 1)),
        ("video", "playing one large file start to finish, twice", SyntheticTraces.Video()),
        ("mixed", "browsing interrupted by sequential scans of cold files", SyntheticTraces.Mixed(seed: 1)),
    };
    int[] sizes = [32, 64, 128, 256, 512];

    using (var csv = new StreamWriter(Path.Combine(dir, "hit_ratio.csv")))
    {
        csv.WriteLine("trace,policy,cache_blocks,hits,misses,hit_ratio");
        foreach (var (name, what, trace) in traces)
        {
            Console.WriteLine($"{name}: {what} ({trace.Length} accesses, {trace.Distinct().Count()} distinct blocks)");
            Console.WriteLine($"  {"policy",-10}" + string.Concat(sizes.Select(s => $"{s,8}")));
            Func<PhoneFusion.Transfer.Memory.IReplacementPolicy?>[] policies =
            [
                () => new PhoneFusion.Transfer.Memory.FifoPolicy(), () => new PhoneFusion.Transfer.Memory.LruPolicy(),
                () => new PhoneFusion.Transfer.Memory.ClockPolicy(), () => null,
            ];
            foreach (var make in policies)
            {
                var row = "";
                var label = "";
                foreach (var size in sizes)
                {
                    var policy = make();
                    var run = policy is null
                        ? PhoneFusion.Transfer.Memory.CacheSimulator.RunOptimal(trace, size)
                        : PhoneFusion.Transfer.Memory.CacheSimulator.Run(trace, policy, size);
                    label = run.Policy;
                    row += $"{run.HitRatio,8:P1}";
                    csv.WriteLine($"{name},{run.Policy},{size},{run.Hits},{run.Misses},{run.HitRatio:0.####}");
                }
                Console.WriteLine($"  {label,-10}{row}");
            }
            Console.WriteLine();
        }
    }

    // Part 2. Same work both ways: take a 1 MiB buffer, touch it, give it back, 4000 times.
    const int chunks = 4000, size1 = 1024 * 1024;
    (long Allocated, int Gen0, int Gen2, double PauseMs, double Seconds) Measure(Action body)
    {
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var allocated = GC.GetTotalAllocatedBytes(true);
        int g0 = GC.CollectionCount(0), g2 = GC.CollectionCount(2);
        var pause = GC.GetTotalPauseDuration();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        body();
        return (GC.GetTotalAllocatedBytes(true) - allocated, GC.CollectionCount(0) - g0, GC.CollectionCount(2) - g2,
            (GC.GetTotalPauseDuration() - pause).TotalMilliseconds, watch.Elapsed.TotalSeconds);
    }
    var perChunk = Measure(() =>
    {
        for (var i = 0; i < chunks; i++) { var buffer = new byte[size1]; buffer[i % size1] = 1; }
    });
    var pool = new PhoneFusion.Transfer.Memory.BufferPool(8, size1);
    var pooled = Measure(() =>
    {
        for (var i = 0; i < chunks; i++) { using var buffer = pool.Rent(); buffer.Array[i % size1] = 1; }
    });
    Console.WriteLine($"buffers for {chunks} chunks of 1 MiB");
    Console.WriteLine($"  {"strategy",-22}{"allocated MB",14}{"gen0 GCs",10}{"gen2 GCs",10}{"GC pause ms",13}{"seconds",9}");
    Console.WriteLine($"  {"new buffer per chunk",-22}{perChunk.Allocated / 1e6,14:0.0}{perChunk.Gen0,10}{perChunk.Gen2,10}{perChunk.PauseMs,13:0.0}{perChunk.Seconds,9:0.000}");
    Console.WriteLine($"  {"fixed pool of 8",-22}{pooled.Allocated / 1e6,14:0.0}{pooled.Gen0,10}{pooled.Gen2,10}{pooled.PauseMs,13:0.0}{pooled.Seconds,9:0.000}");
    File.WriteAllLines(Path.Combine(dir, "buffers.csv"),
    [
        "strategy,chunks,allocated_bytes,gen0_collections,gen2_collections,gc_pause_ms,seconds",
        $"per_chunk,{chunks},{perChunk.Allocated},{perChunk.Gen0},{perChunk.Gen2},{perChunk.PauseMs:0.###},{perChunk.Seconds:0.####}",
        $"pool,{chunks},{pooled.Allocated},{pooled.Gen0},{pooled.Gen2},{pooled.PauseMs:0.###},{pooled.Seconds:0.####}",
    ]);
    Console.WriteLine($"\nCSV written to {dir}");
}

// Two threads take two locks in opposite orders. First with lock ordering off, so the deadlock really
// forms and the wait-for-graph detector has to break it; then with ordering on, where the second
// thread is refused before any deadlock can form.
static void RunDeadlock()
{
    void Attempt(bool enforceOrder)
    {
        var manager = new LockManager { EnforceOrder = enforceOrder };
        var a = manager.Create("device registry", 10);
        var b = manager.Create("transfer table", 20);
        var ready = new Barrier(2);
        manager.DeadlockDetected += cycle => Console.WriteLine("  DETECTED  wait-for cycle: " + string.Join(" -> ", cycle));

        Thread Run(string name, RankedLock first, RankedLock second) => new(() =>
        {
            try
            {
                using (first.Acquire())
                {
                    Console.WriteLine($"  {name} holds '{first.Name}', wants '{second.Name}'");
                    ready.SignalAndWait(2000);
                    using (second.Acquire()) Console.WriteLine($"  {name} got both locks and finished");
                }
            }
            catch (DeadlockException) { Console.WriteLine($"  {name} chosen as victim: releases its lock and backs off"); }
            catch (LockOrderException e) { Console.WriteLine($"  {name} REFUSED  {e.Message}"); }
        }) { Name = name };

        var t1 = Run("T1", a, b);
        var t2 = Run("T2", b, a);
        t1.Start(); t2.Start();
        var ended = t1.Join(5000) & t2.Join(5000);
        Console.WriteLine(ended ? "  both threads ended\n" : "  THREADS HUNG\n");
    }

    Console.WriteLine("lock ordering OFF (detection only)");
    Attempt(enforceOrder: false);
    Console.WriteLine("lock ordering ON (prevention)");
    Attempt(enforceOrder: true);
}

// Sends one large file through the real file channel over loopback TCP with 1, 2, 4 and 8 connections
// and two chunk sizes. No phone and no radio: this measures the pipeline itself (read, hash, frame,
// verify, write) and proves integrity at size. The USB and Wi-Fi runs of E5 reuse this harness.
static async Task RunE5LoopbackAsync(int megabytes)
{
    var dir = OutputDirectory("e5");
    var work = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "pf-e5-" + Guid.NewGuid().ToString("N"))).FullName;
    var source = Path.Combine(work, "payload.bin");
    try
    {
        Console.WriteLine($"creating {megabytes} MB of random data...");
        using (var file = File.Create(source))
        {
            var block = new byte[1024 * 1024];
            var random = new Random(5);
            for (var i = 0; i < megabytes; i++) { random.NextBytes(block); file.Write(block); }
        }
        string sourceHash;
        using (var file = File.OpenRead(source)) sourceHash = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(file));

        using var csv = new StreamWriter(Path.Combine(dir, "loopback.csv"));
        csv.WriteLine("megabytes,connections,chunk_kib,seconds,mb_per_s,pool_waits,intact");
        Console.WriteLine($"\n  {"connections",12}{"chunk KiB",11}{"seconds",9}{"MB/s",9}{"intact",8}");
        foreach (var chunkKib in new[] { 256, 1024 })
        foreach (var connections in new[] { 1, 2, 4, 8 })
        {
            var options = new PhoneFusion.Transfer.Files.TransferOptions { ChunkSize = chunkKib * 1024 };
            var pool = new PhoneFusion.Transfer.Memory.BufferPool(options.StageCapacity * 2 + connections + 2, options.ChunkSize);
            var destination = Path.Combine(work, $"out-{chunkKib}-{connections}");

            var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start();
            var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            var send = new Stream[connections];
            var receive = new Stream[connections];
            for (var i = 0; i < connections; i++)
            {
                var client = new System.Net.Sockets.TcpClient { NoDelay = true };
                var connecting = client.ConnectAsync(System.Net.IPAddress.Loopback, port);
                var accepted = await listener.AcceptTcpClientAsync();
                await connecting;
                send[i] = client.GetStream();
                receive[i] = accepted.GetStream();
            }
            listener.Stop();

            var watch = System.Diagnostics.Stopwatch.StartNew();
            var receiving = PhoneFusion.Transfer.Files.FileReceiver.ReceiveAsync(receive, destination, _ => true, options);
            await PhoneFusion.Transfer.Files.FileSender.SendAsync(send, [new PhoneFusion.Transfer.Files.OutgoingFile(source)], options, pool);
            var received = await receiving;
            var seconds = watch.Elapsed.TotalSeconds;
            foreach (var stream in send.Concat(receive)) stream.Dispose();

            string arrivedHash;
            using (var file = File.OpenRead(received.Files[0].Path)) arrivedHash = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(file));
            var intact = arrivedHash == sourceHash;
            Console.WriteLine($"  {connections,12}{chunkKib,11}{seconds,9:0.00}{megabytes / seconds,9:0.0}{(intact ? "yes" : "NO"),8}");
            csv.WriteLine($"{megabytes},{connections},{chunkKib},{seconds:0.###},{megabytes / seconds:0.#},{pool.Waits},{intact}");
            Directory.Delete(destination, recursive: true);
        }
        Console.WriteLine($"\nCSV written to {dir}");
    }
    finally { Directory.Delete(work, recursive: true); }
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
