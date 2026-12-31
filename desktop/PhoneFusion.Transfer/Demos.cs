using PhoneFusion.Transfer.Memory;
using PhoneFusion.Transfer.Pipeline;
using PhoneFusion.Transfer.Sync;

namespace PhoneFusion.Transfer;

/// <summary>
/// Short, repeatable runs of the transfer library's synchronisation, deadlock and cache code on
/// prepared input. The "OS concepts" window shows their results under the heading "Replay": the
/// running app does not call this library yet, so these are not figures from the live product.
/// </summary>
public static class Demos
{
    public sealed record RaceResult(long Expected, long Actual, long LostUpdates, double Milliseconds);

    /// <summary>
    /// Several threads add to one shared counter. Without the lock, read-increment-write steps from
    /// different threads overlap and updates are lost; with it, the critical section is exclusive.
    /// </summary>
    public static RaceResult SharedCounter(bool useLock, int threads = 4, int incrementsEach = 1_000_000)
    {
        long counter = 0;
        var gate = new object();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var workers = Enumerable.Range(0, threads).Select(_ => new Thread(() =>
        {
            for (var i = 0; i < incrementsEach; i++)
            {
                if (useLock) lock (gate) counter++;
                else counter++; // not atomic: read, add one, write back
            }
        })).ToList();
        workers.ForEach(t => t.Start());
        workers.ForEach(t => t.Join());
        var expected = (long)threads * incrementsEach;
        return new RaceResult(expected, counter, expected - counter, watch.Elapsed.TotalMilliseconds);
    }

    public sealed record BufferResult(int Chunks, int BufferCapacity, int PoolSize, int PeakBuffersInUse, long ProducerWaits, double Milliseconds);

    /// <summary>
    /// Producer and consumer through the bounded buffer: a fast reader feeds a deliberately slow
    /// sender. The reader is made to wait whenever the buffer is full, so memory use stays at the
    /// pool size however much data there is.
    /// </summary>
    public static BufferResult ProducerConsumer(bool semaphoreVersion, int chunks = 150, int capacity = 3)
    {
        const int chunkSize = 4096;
        var pool = new BufferPool(capacity * 2 + 2, chunkSize);
        var pipeline = new ChunkPipeline(pool, () => semaphoreVersion
            ? new SemaphoreBoundedBuffer<Chunk>(capacity) : new MonitorBoundedBuffer<Chunk>(capacity));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = pipeline.Run(new MemoryStream(new byte[chunkSize * chunks]), _ => Thread.Sleep(1));
        return new BufferResult(result.Chunks, capacity, pool.BufferCount, pool.PeakInUse, pool.Waits, watch.Elapsed.TotalMilliseconds);
    }

    /// <summary>
    /// Two threads take two locks in opposite orders. With lock ordering off the circular wait really
    /// forms and the wait-for-graph detector must find the cycle and pick a victim; with ordering on,
    /// the out-of-order request is refused before any deadlock can exist.
    /// </summary>
    public static IReadOnlyList<string> OppositeLockOrder(bool enforceOrder)
    {
        var lines = new List<string>();
        void Say(string text) { lock (lines) lines.Add(text); }

        var manager = new LockManager { EnforceOrder = enforceOrder };
        var a = manager.Create("device registry", 10);
        var b = manager.Create("transfer table", 20);
        var bothHoldOne = new Barrier(2);
        manager.DeadlockDetected += cycle => Say("Cycle found: " + string.Join(" -> ", cycle));

        Thread Run(string name, RankedLock first, RankedLock second) => new(() =>
        {
            try
            {
                using (first.Acquire())
                {
                    Say($"{name} holds '{first.Name}' and requests '{second.Name}'");
                    bothHoldOne.SignalAndWait(2000);
                    using (second.Acquire()) Say($"{name} got both locks and finished");
                }
            }
            catch (DeadlockException) { Say($"{name} chosen as victim: it releases its lock and backs off"); }
            catch (LockOrderException) { Say($"{name} refused: '{second.Name}' (rank {second.Rank}) may not be requested while holding '{first.Name}' (rank {first.Rank})"); }
        }) { Name = name, IsBackground = true };

        var t1 = Run("T1", a, b);
        var t2 = Run("T2", b, a);
        t1.Start(); t2.Start();
        var ended = t1.Join(5000) & t2.Join(5000);
        Say(ended ? "Both threads ended: no deadlock remains." : "THREADS HUNG");
        return lines;
    }

    /// <summary>One moment of a deadlock run: when it happened, what happened, and the graph as it stood.</summary>
    /// <param name="Cycle">Set on the step where the detector found a cycle: thread, lock, thread, lock, ... back to the first thread.</param>
    public sealed record DeadlockStep(double Milliseconds, string Text, LockGraph Graph, IReadOnlyList<string>? Cycle = null);

    /// <summary>
    /// The same provocation as <see cref="OppositeLockOrder"/>, recorded step by step with the
    /// resource-allocation graph at each step, so it can be drawn. Two real threads and the real
    /// <see cref="LockManager"/>; the two locks have the names and ranks of the ones the transfer path
    /// uses, but this is a separate manager: nothing here touches a transfer.
    ///
    /// Ordering off: the circular wait forms, the detector finds it on the real graph, the thread that
    /// closed the cycle is the victim, releases what it holds, waits, and tries again in rank order.
    /// Ordering on: the out-of-order request is refused before anyone waits, so no cycle can form.
    /// </summary>
    public static IReadOnlyList<DeadlockStep> DeadlockTimeline(bool enforceOrder)
    {
        var manager = new LockManager { EnforceOrder = enforceOrder };
        var table = manager.Create("transfer table", 10);
        var folder = manager.Create("phone folder", 20);
        var steps = new List<DeadlockStep>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        void Say(string text, IReadOnlyList<string>? cycle = null)
        {
            var graph = manager.Snapshot();
            lock (steps) steps.Add(new DeadlockStep(clock.Elapsed.TotalMilliseconds, text, graph, cycle));
        }
        IReadOnlyList<string>? found = null;
        // Raised inside the manager while the closing edge is still in the graph.
        manager.DeadlockDetected += cycle => { found = cycle; Say("Detector: this request would close a cycle in the wait-for graph", cycle); };

        using var bothHoldOne = new Barrier(2);
        using var firstIsWaiting = new ManualResetEventSlim();

        var one = new Thread(() =>
        {
            using (table.Acquire())
            {
                Say("send 1 holds 'transfer table'");
                bothHoldOne.SignalAndWait(3000);
                Say("send 1 requests 'phone folder' (rank 20 after rank 10: in order)");
                firstIsWaiting.Set();
                using (folder.Acquire()) Say("send 1 holds both locks and does its work");
            }
            Say("send 1 released both locks");
        }) { Name = "send 1", IsBackground = true };

        var two = new Thread(() =>
        {
            try
            {
                using (folder.Acquire())
                {
                    Say("send 2 holds 'phone folder'");
                    bothHoldOne.SignalAndWait(3000);
                    firstIsWaiting.Wait(3000);
                    // Let send 1 reach its wait, so that the edge is in the graph when this request arrives.
                    for (var i = 0; i < 200 && manager.Snapshot().Waits.Count == 0 && !enforceOrder; i++) Thread.Sleep(5);
                    if (!enforceOrder) Say("send 1 is now waiting for 'phone folder', which send 2 holds");
                    Say("send 2 requests 'transfer table' (rank 10 after rank 20: out of order)");
                    using (table.Acquire()) Say("send 2 holds both locks");
                }
            }
            catch (DeadlockException) { Say("Recovery: send 2 is the victim. It gives up 'phone folder' and backs off"); }
            catch (LockOrderException) { Say("Prevention: the request is refused at once. send 2 gives up 'phone folder'; nobody waited"); }

            Thread.Sleep(30); // back off, as a retry would
            using (table.Acquire())
            using (folder.Acquire())
                Say("send 2 tries again in rank order and holds both locks");
            Say("send 2 released both locks");
        }) { Name = "send 2", IsBackground = true };

        one.Start(); two.Start();
        var ended = one.Join(8000) & two.Join(8000);
        Say(ended
            ? found is null ? "Both threads finished. No cycle ever formed." : "Both threads finished. The deadlock was found and broken."
            : "THREADS HUNG");
        lock (steps) return steps.ToArray();
    }

    public sealed record CacheRow(string Policy, IReadOnlyList<double> HitRatios);

    /// <summary>Replays one browsing-style access pattern through each replacement policy at several cache sizes.</summary>
    public static (IReadOnlyList<int> Sizes, IReadOnlyList<CacheRow> Rows) CacheComparison()
    {
        // 600 blocks, a few popular and many rare (Zipf), with a cold sequential scan every 400 accesses.
        var random = new Random(1);
        var cumulative = new double[600];
        var sum = 0.0;
        for (var i = 0; i < cumulative.Length; i++) cumulative[i] = sum += 1.0 / (i + 1);
        var trace = new List<BlockKey>();
        for (var n = 0; n < 12_000; n++)
        {
            var pick = Array.BinarySearch(cumulative, random.NextDouble() * sum);
            trace.Add(new BlockKey("thumb", Math.Min(pick < 0 ? ~pick : pick, 599)));
            if (n % 400 == 399) for (var block = 0; block < 100; block++) trace.Add(new BlockKey($"scan{n}", block));
        }
        int[] sizes = [32, 64, 128, 256];
        var rows = new List<CacheRow>
        {
            new("FIFO", sizes.Select(s => CacheSimulator.Run(trace, new FifoPolicy(), s).HitRatio).ToList()),
            new("LRU", sizes.Select(s => CacheSimulator.Run(trace, new LruPolicy(), s).HitRatio).ToList()),
            new("Clock", sizes.Select(s => CacheSimulator.Run(trace, new ClockPolicy(), s).HitRatio).ToList()),
            new("Optimal (needs the future)", sizes.Select(s => CacheSimulator.RunOptimal(trace, s).HitRatio).ToList()),
        };
        return (sizes, rows);
    }
}
