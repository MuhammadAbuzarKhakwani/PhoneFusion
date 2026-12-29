using PhoneFusion.Transfer.Memory;
using PhoneFusion.Transfer.Sync;

namespace PhoneFusion.Tests;

public class ReplacementPolicyTests
{
    private static BlockKey[] Trace(params int[] pages) => pages.Select(p => new BlockKey("f", p)).ToArray();

    // The reference string used in most operating-systems textbooks, with three frames.
    private static readonly BlockKey[] Classic = Trace(7, 0, 1, 2, 0, 3, 0, 4, 2, 3, 0, 3, 2, 1, 2, 0, 1, 7, 0, 1);

    [Fact]
    public void Fifo_gives_the_textbook_fifteen_faults()
    {
        Assert.Equal(15, CacheSimulator.Run(Classic, new FifoPolicy(), 3).Misses);
    }

    [Fact]
    public void Lru_gives_the_textbook_twelve_faults()
    {
        Assert.Equal(12, CacheSimulator.Run(Classic, new LruPolicy(), 3).Misses);
    }

    [Fact]
    public void Optimal_gives_the_textbook_nine_faults_and_no_policy_beats_it()
    {
        Assert.Equal(9, CacheSimulator.RunOptimal(Classic, 3).Misses);

        var random = new Random(11);
        var trace = Enumerable.Range(0, 5000).Select(_ => new BlockKey("f", random.Next(60))).ToArray();
        foreach (var capacity in new[] { 4, 16, 40 })
        {
            var best = CacheSimulator.RunOptimal(trace, capacity).Misses;
            foreach (var policy in new IReplacementPolicy[] { new FifoPolicy(), new LruPolicy(), new ClockPolicy() })
                Assert.True(CacheSimulator.Run(trace, policy, capacity).Misses >= best, $"{policy.Name} beat optimal at {capacity}");
        }
    }

    [Fact]
    public void Clock_gives_a_referenced_block_a_second_chance()
    {
        // Frames: 1, 2, 3. Block 1 is used again, then 4 arrives.
        // FIFO evicts 1 (oldest). Clock sees 1's reference bit, spares it, and evicts 2.
        var trace = Trace(1, 2, 3, 1, 4, 1);
        Assert.Equal(5, CacheSimulator.Run(trace, new FifoPolicy(), 3).Misses);  // the final access to 1 misses
        Assert.Equal(4, CacheSimulator.Run(trace, new ClockPolicy(), 3).Misses); // the final access to 1 hits
    }

    [Fact]
    public void Fifo_shows_beladys_anomaly_more_frames_more_faults()
    {
        var trace = Trace(1, 2, 3, 4, 1, 2, 5, 1, 2, 3, 4, 5);
        Assert.Equal(9, CacheSimulator.Run(trace, new FifoPolicy(), 3).Misses);
        Assert.Equal(10, CacheSimulator.Run(trace, new FifoPolicy(), 4).Misses);
        // LRU is a stack algorithm and cannot do this.
        Assert.True(CacheSimulator.Run(trace, new LruPolicy(), 4).Misses <= CacheSimulator.Run(trace, new LruPolicy(), 3).Misses);
    }

    [Fact]
    public void A_cache_as_large_as_the_working_set_misses_each_block_exactly_once()
    {
        var random = new Random(3);
        var trace = Enumerable.Range(0, 2000).Select(_ => new BlockKey("f", random.Next(50))).ToArray();
        var distinct = trace.Distinct().Count();
        foreach (var policy in new IReplacementPolicy[] { new FifoPolicy(), new LruPolicy(), new ClockPolicy() })
            Assert.Equal(distinct, CacheSimulator.Run(trace, policy, 50).Misses);
    }
}

public class BlockCacheTests
{
    [Fact]
    public void A_block_is_fetched_once_and_then_served_from_memory()
    {
        var cache = new BlockCache(4, new LruPolicy());
        var fetches = 0;
        byte[] Fetch(BlockKey key) { fetches++; return [(byte)key.Block]; }

        for (var round = 0; round < 3; round++)
            for (var block = 0; block < 4; block++)
                Assert.Equal((byte)block, cache.GetOrLoad(new BlockKey("photo.jpg", block), Fetch)[0]);

        Assert.Equal(4, fetches);
        Assert.Equal(8, cache.Hits);
        Assert.Equal(4, cache.Misses);
    }

    [Fact]
    public void The_cache_never_holds_more_than_its_capacity_and_drops_evicted_data()
    {
        var cache = new BlockCache(3, new FifoPolicy());
        for (var block = 0; block < 10; block++) cache.GetOrLoad(new BlockKey("f", block), k => new byte[8]);
        Assert.Equal(3, cache.Count);
        Assert.Equal(7, cache.Evictions);

        var refetched = false;
        cache.GetOrLoad(new BlockKey("f", 0), _ => { refetched = true; return new byte[8]; });
        Assert.True(refetched);
    }

    [Fact]
    public void Invalidating_a_file_forces_its_blocks_to_be_fetched_again()
    {
        var cache = new BlockCache(8, new ClockPolicy());
        cache.GetOrLoad(new BlockKey("a", 0), _ => [1]);
        cache.GetOrLoad(new BlockKey("b", 0), _ => [2]);
        cache.Invalidate("a");

        Assert.Equal(9, cache.GetOrLoad(new BlockKey("a", 0), _ => [9])[0]); // fresh data
        Assert.Equal(2, cache.GetOrLoad(new BlockKey("b", 0), _ => [7])[0]); // untouched
    }

    [Fact]
    public async Task Concurrent_readers_get_correct_data_and_the_cache_stays_within_bounds()
    {
        var cache = new BlockCache(16, new ClockPolicy());
        await Task.WhenAll(Enumerable.Range(0, 8).Select(t => Blocking.Run(() =>
        {
            var random = new Random(t);
            for (var i = 0; i < 20_000; i++)
            {
                var block = random.Next(64);
                var data = cache.GetOrLoad(new BlockKey("f", block), k => BitConverter.GetBytes(k.Block));
                Assert.Equal(block, BitConverter.ToInt64(data));
            }
        })));
        Assert.True(cache.Count <= 16);
        Assert.Equal(160_000, cache.Hits + cache.Misses);
    }

    [Fact]
    public void A_recorded_trace_replays_to_the_same_hit_count_as_the_live_cache()
    {
        var trace = new AccessTrace();
        var cache = new BlockCache(5, new LruPolicy()) { AccessObserver = trace.Record };
        var random = new Random(9);
        for (var i = 0; i < 500; i++) cache.GetOrLoad(new BlockKey(i % 3 == 0 ? "a.jpg" : "b name.mp4", random.Next(12)), _ => []);

        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".trace");
        try
        {
            trace.Save(path);
            var replay = CacheSimulator.Run(AccessTrace.Load(path).Accesses, new LruPolicy(), 5);
            Assert.Equal(cache.Hits, replay.Hits);
            Assert.Equal(cache.Misses, replay.Misses);
        }
        finally { File.Delete(path); }
    }
}

public class LockManagerTests
{
    private static Thread Start(string name, Action body)
    {
        var thread = new Thread(() => body()) { Name = name, IsBackground = true };
        thread.Start();
        return thread;
    }

    [Fact]
    public void Locks_taken_in_increasing_rank_are_allowed_and_exclude_other_threads()
    {
        var manager = new LockManager();
        var registry = manager.Create("device registry", 10);
        var transfers = manager.Create("transfer table", 20);
        var counter = 0;

        var threads = Enumerable.Range(0, 6).Select(i => Start($"worker {i}", () =>
        {
            for (var n = 0; n < 2000; n++)
                using (registry.Acquire())
                using (transfers.Acquire())
                    counter++; // unsynchronised on purpose: only the locks protect it
        })).ToArray();
        Assert.All(threads, t => Assert.True(t.Join(TimeSpan.FromSeconds(30))));
        Assert.Equal(12_000, counter);
    }

    [Fact]
    public void Taking_locks_out_of_order_is_refused_before_it_can_deadlock()
    {
        var manager = new LockManager();
        var low = manager.Create("device registry", 10);
        var high = manager.Create("transfer table", 20);

        using (high.Acquire())
        {
            var e = Assert.Throws<LockOrderException>(() => low.Acquire());
            Assert.Contains("device registry", e.Message);
            Assert.Contains("transfer table", e.Message);
        }
        using (low.Acquire()) using (high.Acquire()) { } // the legal order still works afterwards
    }

    [Fact]
    public void A_lock_is_not_re_entrant()
    {
        var manager = new LockManager { EnforceOrder = false };
        var a = manager.Create("a", 1);
        using (a.Acquire()) Assert.Throws<LockOrderException>(() => a.Acquire());
    }

    [Fact]
    public void A_provoked_deadlock_is_detected_and_the_cycle_is_reported()
    {
        // Ordering is switched off to let the classic deadlock happen: each thread holds one lock and wants the other.
        var manager = new LockManager { EnforceOrder = false };
        var a = manager.Create("lock A", 1);
        var b = manager.Create("lock B", 2);
        var bothHoldOne = new Barrier(2);
        var reports = new List<IReadOnlyList<string>>();
        manager.DeadlockDetected += cycle => { lock (reports) reports.Add(cycle); };
        var victims = 0;
        var finished = 0;

        void Body(RankedLock first, RankedLock second)
        {
            using (first.Acquire())
            {
                bothHoldOne.SignalAndWait(TimeSpan.FromSeconds(10));
                try
                {
                    using (second.Acquire()) Interlocked.Increment(ref finished);
                }
                catch (DeadlockException) { Interlocked.Increment(ref victims); } // gives up; "first" is released on the way out
            }
        }

        var t1 = Start("T1", () => Body(a, b));
        var t2 = Start("T2", () => Body(b, a));

        Assert.True(t1.Join(TimeSpan.FromSeconds(10)) && t2.Join(TimeSpan.FromSeconds(10)), "the threads hung: the deadlock was not broken");
        Assert.Equal(1, victims);    // exactly one thread is sacrificed
        Assert.Equal(1, finished);   // and the other then completes
        var cycle = Assert.Single(reports);
        Assert.Equal(5, cycle.Count);
        Assert.Equal(cycle[0], cycle[4]);                       // the chain returns to where it started
        Assert.Contains("lock A", cycle);
        Assert.Contains("lock B", cycle);
        Assert.Contains("T1", cycle);
        Assert.Contains("T2", cycle);
    }

    [Fact]
    public void A_three_way_cycle_is_also_found()
    {
        var manager = new LockManager { EnforceOrder = false };
        var locks = new[] { manager.Create("A", 1), manager.Create("B", 2), manager.Create("C", 3) };
        var allHoldOne = new Barrier(3);
        var victims = 0;

        var threads = Enumerable.Range(0, 3).Select(i => Start($"T{i}", () =>
        {
            using (locks[i].Acquire())
            {
                allHoldOne.SignalAndWait(TimeSpan.FromSeconds(10));
                try { using (locks[(i + 1) % 3].Acquire()) { } }
                catch (DeadlockException e) { Interlocked.Increment(ref victims); Assert.Equal(7, e.Cycle.Count); }
            }
        })).ToArray();

        Assert.All(threads, t => Assert.True(t.Join(TimeSpan.FromSeconds(10))));
        Assert.Equal(1, victims);
    }

    [Fact]
    public void Ordinary_waiting_is_not_mistaken_for_deadlock()
    {
        var manager = new LockManager();
        var a = manager.Create("a", 1);
        var holding = new ManualResetEventSlim();
        var release = new ManualResetEventSlim();
        var gotIt = false;

        var holder = Start("holder", () => { using (a.Acquire()) { holding.Set(); release.Wait(TimeSpan.FromSeconds(10)); } });
        holding.Wait(TimeSpan.FromSeconds(10));
        var waiter = Start("waiter", () => { using (a.Acquire()) gotIt = true; });

        Thread.Sleep(150);
        Assert.False(gotIt);
        release.Set();
        Assert.True(holder.Join(TimeSpan.FromSeconds(10)) && waiter.Join(TimeSpan.FromSeconds(10)));
        Assert.True(gotIt);
    }

    [Fact]
    public void The_tie_break_gives_opposite_answers_on_the_two_devices()
    {
        Assert.True(TieBreak.LocalGoesFirst("laptop-01", "phone-77"));
        Assert.False(TieBreak.LocalGoesFirst("phone-77", "laptop-01"));
        Assert.Throws<ArgumentException>(() => TieBreak.LocalGoesFirst("same", "same"));
    }
}
