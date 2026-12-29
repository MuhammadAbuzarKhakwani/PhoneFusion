using System.Security.Cryptography;
using PhoneFusion.Transfer.Memory;
using PhoneFusion.Transfer.Pipeline;
using PhoneFusion.Transfer.Scheduling;
using PhoneFusion.Transfer.Sync;

namespace PhoneFusion.Tests;

/// <summary>
/// Runs a blocking body on its own thread. These tests block on purpose; doing that on the shared
/// thread pool would delay unrelated tests that depend on timers.
/// </summary>
internal static class Blocking
{
    public static Task Run(Action body) =>
        Task.Factory.StartNew(body, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    public static Task<T> Run<T>(Func<T> body) =>
        Task.Factory.StartNew(body, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
}

public class BoundedBufferTests
{
    public static TheoryData<string> Kinds => ["monitor", "semaphore"];

    private static IBoundedBuffer<int> Create(string kind, int capacity) => kind == "monitor"
        ? new MonitorBoundedBuffer<int>(capacity)
        : new SemaphoreBoundedBuffer<int>(capacity);

    [Theory, MemberData(nameof(Kinds))]
    public void Items_come_out_in_the_order_they_went_in(string kind)
    {
        var buffer = Create(kind, 4);
        for (var i = 0; i < 4; i++) Assert.True(buffer.Put(i));
        Assert.Equal(4, buffer.Count);
        for (var i = 0; i < 4; i++) { Assert.True(buffer.Take(out var v)); Assert.Equal(i, v); }
    }

    [Theory, MemberData(nameof(Kinds))]
    public async Task A_producer_blocks_while_the_buffer_is_full(string kind)
    {
        var buffer = Create(kind, 2);
        buffer.Put(1); buffer.Put(2);
        var third = Blocking.Run(() => buffer.Put(3));

        await Task.Delay(150);
        Assert.False(third.IsCompleted);          // back-pressure: no space, so the producer waits

        Assert.True(buffer.Take(out _));
        Assert.True(await third.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Theory, MemberData(nameof(Kinds))]
    public async Task A_consumer_blocks_while_the_buffer_is_empty(string kind)
    {
        var buffer = Create(kind, 2);
        var take = Blocking.Run(() => { buffer.Take(out var v); return v; });
        await Task.Delay(150);
        Assert.False(take.IsCompleted);
        buffer.Put(42);
        Assert.Equal(42, await take.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Theory, MemberData(nameof(Kinds))]
    public async Task Many_producers_and_consumers_lose_and_duplicate_nothing(string kind)
    {
        const int producers = 4, consumers = 4, each = 20_000;
        var buffer = Create(kind, 8);
        var seen = new int[producers * each];

        var produce = Enumerable.Range(0, producers).Select(p => Blocking.Run(() =>
        {
            for (var i = 0; i < each; i++) Assert.True(buffer.Put(p * each + i));
        })).ToArray();
        var consume = Enumerable.Range(0, consumers).Select(_ => Blocking.Run(() =>
        {
            while (buffer.Take(out var v)) Interlocked.Increment(ref seen[v]);
        })).ToArray();

        await Task.WhenAll(produce).WaitAsync(TimeSpan.FromSeconds(30));
        buffer.Complete();
        await Task.WhenAll(consume).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.All(seen, count => Assert.Equal(1, count));
    }

    [Theory, MemberData(nameof(Kinds))]
    public async Task Completing_wakes_waiting_threads_and_drains_what_is_left(string kind)
    {
        var empty = Create(kind, 2);
        var blockedTake = Blocking.Run(() => empty.Take(out _));
        var full = Create(kind, 1);
        full.Put(1);
        var blockedPut = Blocking.Run(() => full.Put(2));
        await Task.Delay(100);

        empty.Complete();
        full.Complete();

        Assert.False(await blockedTake.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(await blockedPut.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(full.Put(3));                // no more items accepted
        Assert.True(full.Take(out var left));     // but the one already inside is still delivered
        Assert.Equal(1, left);
        Assert.False(full.Take(out _));
    }

    [Theory, MemberData(nameof(Kinds))]
    public async Task Cancellation_wakes_a_waiting_thread(string kind)
    {
        var buffer = Create(kind, 1);
        using var cancel = new CancellationTokenSource();
        var take = Blocking.Run(() => buffer.Take(out _, cancel.Token));
        await Task.Delay(100);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => take.WaitAsync(TimeSpan.FromSeconds(5)));
    }
}

public class BufferPoolTests
{
    [Fact]
    public async Task Renting_from_an_empty_pool_waits_for_a_return()
    {
        var pool = new BufferPool(2, 16);
        var a = pool.Rent();
        var b = pool.Rent();
        var third = Blocking.Run(() => pool.Rent());
        await Task.Delay(150);
        Assert.False(third.IsCompleted);

        a.Dispose();
        var c = await third.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Same(a.Array, c.Array);            // the very same memory is reused
        Assert.Equal(1, pool.Waits);
        Assert.Equal(3, pool.Rents);
        Assert.Equal(2, pool.PeakInUse);

        a.Dispose();                              // returning twice must not corrupt the pool
        b.Dispose(); c.Dispose();
        Assert.Equal(0, pool.InUse);
    }
}

public class PipelineTests
{
    private static byte[] RandomBytes(int length)
    {
        var data = new byte[length];
        new Random(7).NextBytes(data);
        return data;
    }

    public static TheoryData<string> Kinds => ["monitor", "semaphore"];

    [Theory, MemberData(nameof(Kinds))]
    public void Data_arrives_complete_in_order_and_hashed(string kind)
    {
        const int chunkSize = 4096;
        var data = RandomBytes(chunkSize * 25 + 123); // last chunk is partial
        var pool = new BufferPool(6, chunkSize);
        var pipeline = new ChunkPipeline(pool, () => kind == "monitor"
            ? new MonitorBoundedBuffer<Chunk>(2) : new SemaphoreBoundedBuffer<Chunk>(2));
        var received = new MemoryStream();
        var chunkHashes = new List<byte[]>();
        var indices = new List<int>();

        var result = pipeline.Run(new MemoryStream(data), chunk =>
        {
            Assert.Equal(SHA256.HashData(chunk.Data.Span), chunk.Sha256);
            received.Write(chunk.Data.Span);
            chunkHashes.Add(chunk.Sha256!);
            indices.Add(chunk.Index);
        });

        Assert.Equal(data, received.ToArray());
        Assert.Equal(Enumerable.Range(0, 26), indices);
        Assert.Equal(data.Length, result.Bytes);
        Assert.Equal(26, result.Chunks);
        Assert.Equal(SHA256.HashData(chunkHashes.SelectMany(h => h).ToArray()), result.FileHash);
        Assert.Equal(0, pool.InUse);              // every buffer went back to the pool
    }

    [Fact]
    public void A_slow_link_holds_memory_use_at_the_pool_size()
    {
        const int chunkSize = 1024;
        var pool = new BufferPool(5, chunkSize);
        var pipeline = new ChunkPipeline(pool, stageCapacity: 2);

        pipeline.Run(new MemoryStream(RandomBytes(chunkSize * 200)), _ => Thread.Sleep(1));

        Assert.True(pool.PeakInUse <= 5);
        Assert.True(pool.Waits > 0, "the reader should have been made to wait by back-pressure");
        Assert.Equal(201, pool.Rents);            // 200 chunks, plus the buffer the reader held when it met end of file
        Assert.Equal(0, pool.InUse);
    }

    [Fact]
    public void Cancelling_stops_every_stage_and_returns_every_buffer()
    {
        var pool = new BufferPool(4, 1024);
        var pipeline = new ChunkPipeline(pool, stageCapacity: 2);
        using var cancel = new CancellationTokenSource();
        var sent = 0;

        Assert.ThrowsAny<OperationCanceledException>(() =>
            pipeline.Run(new MemoryStream(RandomBytes(1024 * 500)), _ => { if (++sent == 10) cancel.Cancel(); }, cancel.Token));

        Assert.True(sent < 500);
        Assert.Equal(0, pool.InUse);
    }

    [Fact]
    public void A_failing_link_surfaces_as_an_error_and_leaks_nothing()
    {
        var pool = new BufferPool(4, 1024);
        var pipeline = new ChunkPipeline(pool, stageCapacity: 2);

        var e = Assert.Throws<IOException>(() =>
            pipeline.Run(new MemoryStream(RandomBytes(1024 * 100)), c => { if (c.Index == 5) throw new IOException("cable pulled"); }));

        Assert.Contains("cable pulled", e.Message);
        Assert.Equal(0, pool.InUse);
    }
}

public class SchedulerTests
{
    private const int Chunk = 1_000_000;
    private const double Link = 1_000_000; // one chunk per second: times below read as chunk counts

    // The textbook example: three jobs arrive together with bursts of 24, 3 and 3.
    private static TransferJob[] Classic =>
    [
        new(0, "P1", 24 * Chunk), new(1, "P2", 3 * Chunk), new(2, "P3", 3 * Chunk),
    ];

    private static double[] Waiting(RunSummary run) => run.Jobs.Select(j => Math.Round(j.Waiting, 6)).ToArray();

    [Fact]
    public void Fcfs_matches_the_textbook_waiting_times()
    {
        var run = ReplaySimulator.Run(Classic, new FirstComeFirstServed(), 1, Link, Chunk);
        Assert.Equal([0, 24, 27], Waiting(run));
        Assert.Equal(17, run.MeanWaiting, 6);
    }

    [Fact]
    public void Sjf_runs_the_short_jobs_first_and_minimises_mean_waiting()
    {
        var run = ReplaySimulator.Run(Classic, new ShortestJobFirst(), 1, Link, Chunk);
        Assert.Equal([6, 0, 3], Waiting(run));
        Assert.Equal(3, run.MeanWaiting, 6);
    }

    [Fact]
    public void Round_robin_with_quantum_4_matches_the_textbook_waiting_times()
    {
        var run = ReplaySimulator.Run(Classic, new RoundRobin(4), 1, Link, Chunk);
        Assert.Equal([6, 4, 7], Waiting(run));
        Assert.Equal([0, 4, 7], run.Jobs.Select(j => Math.Round(j.Response, 6)));
    }

    [Fact]
    public void An_urgent_job_pre_empts_at_the_next_chunk_boundary()
    {
        TransferJob[] jobs = [new(0, "big", 20 * Chunk), new(1, "urgent", 2 * Chunk, Priority: 10, Arrival: 3.5)];
        var run = ReplaySimulator.Run(jobs, new PriorityWithAgeing(double.PositiveInfinity), 1, Link, Chunk);
        var urgent = run.Jobs[1];
        Assert.Equal(0.5, urgent.Response, 6);    // waits only for the chunk already on the wire
        Assert.Equal(2.5, urgent.Turnaround, 6);
        Assert.Equal(22, run.Jobs[0].Turnaround, 6);
    }

    [Fact]
    public void Ageing_prevents_the_starvation_that_plain_priority_causes()
    {
        // A steady stream of high-priority files, and one low-priority file that arrives first.
        var jobs = new List<TransferJob> { new(0, "low", 5 * Chunk, Priority: 0) };
        for (var i = 0; i < 60; i++) jobs.Add(new TransferJob(i + 1, $"high{i}", Chunk, Priority: 5, Arrival: i * 0.9));

        var starved = ReplaySimulator.Run(jobs, new PriorityWithAgeing(double.PositiveInfinity), 1, Link, Chunk).Jobs[0];
        var aged = ReplaySimulator.Run(jobs, new PriorityWithAgeing(0.5), 1, Link, Chunk).Jobs[0];

        Assert.True(starved.Turnaround > 55, $"expected starvation, got {starved.Turnaround}");
        // Ageing applies to the waiting high-priority files too, so the low one is not served at once;
        // it is served steadily instead of only after every urgent file has gone.
        Assert.True(aged.Turnaround < starved.Turnaround * 0.6, $"ageing should help: {aged.Turnaround} vs {starved.Turnaround}");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void Every_policy_delivers_every_chunk_exactly_once_and_wastes_no_link_time(int workers)
    {
        var workload = Workloads.Mixed(seed: 3, smallFiles: 15);
        ISchedulingPolicy[] policies = [new FirstComeFirstServed(), new ShortestJobFirst(), new RoundRobin(2), new PriorityWithAgeing(3)];
        foreach (var policy in policies)
        {
            var run = ReplaySimulator.Run(workload, policy, workers, 20e6);
            Assert.Equal(workload.Count, run.Jobs.Count);
            Assert.All(run.Jobs, j =>
            {
                Assert.True(j.Response >= 0 && j.Waiting >= -1e-9 && j.Turnaround > 0, $"{policy.Name}: {j}");
                Assert.True(j.Response <= j.Turnaround);
            });
            Assert.InRange(run.Fairness, 0, 1 + 1e-9);
        }
        // With one worker the link is never idle while work exists, so every policy finishes at the same moment.
        if (workers == 1)
        {
            var ends = policies.Select(p => Math.Round(ReplaySimulator.Run(workload, p, 1, 20e6).Makespan, 6)).Distinct();
            Assert.Single(ends);
        }
    }

    [Fact]
    public async Task Concurrent_workers_never_receive_the_same_chunk()
    {
        var scheduler = new TransferScheduler(new RoundRobin(2), chunkSize: 1000);
        for (var i = 0; i < 20; i++) scheduler.Submit(new TransferJob(i, $"f{i}", 50_000));
        var seen = new System.Collections.Concurrent.ConcurrentDictionary<(int Job, int Chunk), int>();

        await Task.WhenAll(Enumerable.Range(0, 8).Select(worker => Blocking.Run(() =>
        {
            while (scheduler.TryDispatch(worker, 0, out var grant))
            {
                seen.AddOrUpdate((grant.Job.Id, grant.ChunkIndex), 1, (_, n) => n + 1);
                scheduler.Complete(grant, 0);
            }
        })));

        Assert.Equal(20 * 50, seen.Count);
        Assert.All(seen.Values, n => Assert.Equal(1, n));
        Assert.True(scheduler.AllDone);
    }
}
