using System.Security.Cryptography;
using PhoneFusion.Core.Native;
using PhoneFusion.Core.Supervision;
using PhoneFusion.Transfer;
using PhoneFusion.Transfer.Scheduling;
using PhoneFusion.Transfer.Send;
using PhoneFusion.Transfer.Sync;

namespace PhoneFusion.Tests;

/// <summary>
/// Stands in for the phone: a folder on this computer, written at a limited speed so that the link is
/// the slow stage, as it is in the product. It follows the same rules as the real one: a temporary
/// name first, never overwrite, rename only on commit.
/// </summary>
internal sealed class FolderSink(string folder, int bytesPerSecond = 4_000_000) : IPhoneSink
{
    private readonly object _gate = new();
    public bool Available { get; set; } = true;
    /// <summary>Flips one byte of the next file written, to stand for corruption on the way.</summary>
    public bool CorruptNext { get; set; }
    public string Folder => folder;
    public int WritersOpened;

    public string Reserve(string name)
    {
        lock (_gate)
        {
            var chosen = name;
            for (var n = 1; File.Exists(Path.Combine(folder, chosen)) || File.Exists(Path.Combine(folder, chosen + PhoneShell.PartSuffix)); n++)
                chosen = PhoneShell.Numbered(name, n);
            File.WriteAllBytes(Path.Combine(folder, chosen + PhoneShell.PartSuffix), []);
            return chosen;
        }
    }

    public IPhoneWriter OpenWriter(string remoteName, string label)
    {
        Interlocked.Increment(ref WritersOpened);
        var corrupt = CorruptNext; CorruptNext = false;
        return new Writer(this, Path.Combine(folder, remoteName + PhoneShell.PartSuffix), bytesPerSecond, corrupt);
    }

    public string Hash(string remoteName, long size) =>
        Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, remoteName + PhoneShell.PartSuffix))));

    public void Commit(string remoteName)
    {
        lock (_gate) File.Move(Path.Combine(folder, remoteName + PhoneShell.PartSuffix), Path.Combine(folder, remoteName), overwrite: false);
    }

    public bool Discard(string remoteName)
    {
        if (!Available) return false;
        File.Delete(Path.Combine(folder, remoteName + PhoneShell.PartSuffix));
        return true;
    }

    private sealed class Writer(FolderSink sink, string path, int bytesPerSecond, bool corrupt) : IPhoneWriter
    {
        private readonly FileStream _file = new(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        private volatile bool _aborted;
        public int? ProcessId => null;

        public void Write(ReadOnlySpan<byte> data)
        {
            if (_aborted || !sink.Available) throw new IOException("the pipe has been ended");
            Thread.Sleep((int)(data.Length * 1000L / bytesPerSecond));
            if (_aborted || !sink.Available) throw new IOException("the pipe has been ended");
            if (corrupt && data.Length > 0) { var copy = data.ToArray(); copy[0] ^= 0xFF; _file.Write(copy); corrupt = false; }
            else _file.Write(data);
        }

        public void Finish() => _file.Dispose();
        public void Abort() { _aborted = true; try { _file.Dispose(); } catch (IOException) { } }
    }
}

public class SendEngineTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pf-send-" + Guid.NewGuid().ToString("N"));
    private readonly string _local, _phone;

    public SendEngineTests()
    {
        _local = Directory.CreateDirectory(Path.Combine(_root, "local")).FullName;
        _phone = Directory.CreateDirectory(Path.Combine(_root, "phone")).FullName;
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    private string Make(string name, int bytes, int seed = 1)
    {
        var data = new byte[bytes];
        new Random(seed + bytes).NextBytes(data);
        var path = Path.Combine(_local, name);
        File.WriteAllBytes(path, data);
        return path;
    }

    private static SendSnapshot WaitUntilIdle(SendEngine engine, int seconds = 30)
    {
        for (var i = 0; i < seconds * 20; i++)
        {
            var snapshot = engine.Snapshot();
            if (snapshot.Items.Count > 0 && snapshot.Items.All(x => x.Finished)) return snapshot;
            Thread.Sleep(50);
        }
        throw new TimeoutException("the queue did not empty: " + string.Join(", ", engine.Snapshot().Items.Select(i => $"{i.Name}={i.State}")));
    }

    private void AssertSame(string localPath, string remoteName) =>
        Assert.Equal(File.ReadAllBytes(localPath), File.ReadAllBytes(Path.Combine(_phone, remoteName)));

    [Fact]
    public void Files_arrive_whole_checked_and_under_their_own_names()
    {
        var sink = new FolderSink(_phone);
        using var engine = new SendEngine(sink);
        var a = Make("a.bin", 700_000);
        var b = Make("b with space 'quote' ünï.txt", 10);
        var empty = Make("empty.dat", 0);
        Assert.Empty(engine.Enqueue([a, b, empty]));

        var done = WaitUntilIdle(engine);
        Assert.All(done.Items, i => { Assert.Equal(SendState.Done, i.State); Assert.True(i.HashMatched); Assert.Equal(i.Size, i.BytesSent); });
        AssertSame(a, "a.bin"); AssertSame(b, "b with space 'quote' ünï.txt"); AssertSame(empty, "empty.dat");
        Assert.Empty(Directory.GetFiles(_phone, "*" + PhoneShell.PartSuffix));
        Assert.Equal(3, sink.WritersOpened);
        Assert.Equal(0, done.Pool.InUse);            // every buffer went back
        Assert.InRange(done.Pool.Peak, 1, SendEngine.PoolBuffers);
    }

    [Fact]
    public void The_measured_figures_obey_the_definitions_from_the_course()
    {
        using var engine = new SendEngine(new FolderSink(_phone, 2_000_000), "fcfs");
        engine.Enqueue([Make("first.bin", 1_000_000), Make("second.bin", 500_000)]);
        var done = WaitUntilIdle(engine);
        var first = done.Items[0]; var second = done.Items[1];

        foreach (var i in done.Items)
        {
            Assert.Equal(i.Delivered!.Value - i.Arrival, i.Turnaround!.Value, 6);
            Assert.Equal(i.Turnaround!.Value - i.Active, i.Waiting!.Value, 6);
            Assert.Equal(i.FirstRun!.Value - i.Arrival, i.Response!.Value, 6);
            Assert.True(i.Waiting >= -0.001 && i.Response >= 0);
            Assert.InRange(i.Throughput!.Value, 1_000_000, 2_200_000); // limited by the 2 MB/s link
        }
        // First come, first served: the second file waited for the whole of the first.
        Assert.True(second.FirstRun >= first.Delivered);
        Assert.True(second.Waiting!.Value >= first.Active * 0.9);
        Assert.Equal(0, done.Preemptions);
        // The chart is one block per file, in order, and its blocks do not overlap.
        Assert.Equal([first.Id, second.Id], done.Gantt.Select(g => g.JobId));
        Assert.True(done.Gantt[0].End <= done.Gantt[1].Start + 1e-6);
        Assert.Equal(1, done.ContextSwitches);
    }

    [Fact]
    public void Under_SRTF_a_small_file_overtakes_a_large_one_in_progress()
    {
        using var engine = new SendEngine(new FolderSink(_phone, 2_000_000), "srtf");
        engine.Enqueue([Make("large.bin", 3_000_000)]);
        Thread.Sleep(400); // the large file is under way
        engine.Enqueue([Make("small.bin", 300_000)]);
        var done = WaitUntilIdle(engine);
        var large = done.Items.Single(i => i.Name == "large.bin"); var small = done.Items.Single(i => i.Name == "small.bin");

        Assert.True(small.Delivered < large.Delivered, "the small file should finish first");
        Assert.True(small.Waiting < 0.5, $"small waited {small.Waiting:0.00} s");
        Assert.Equal(1, large.Preemptions);
        Assert.Contains(done.Gantt, g => g.JobId == large.Id && g.Preempted);
        Assert.Equal([large.Id, small.Id, large.Id], done.Gantt.Select(g => g.JobId));
        AssertSame(Path.Combine(_local, "large.bin"), "large.bin"); // interleaving did not mix the two files
        AssertSame(Path.Combine(_local, "small.bin"), "small.bin");
    }

    [Fact]
    public void Round_robin_interleaves_files_and_each_keeps_its_own_bytes()
    {
        var sink = new FolderSink(_phone, 8_000_000);
        using var engine = new SendEngine(sink, "rr");
        var paths = Enumerable.Range(1, 3).Select(n => Make($"file{n}.bin", 2_500_000, n)).ToArray();
        engine.Enqueue(paths);
        var done = WaitUntilIdle(engine);

        Assert.All(done.Items, i => Assert.Equal(SendState.Done, i.State));
        foreach (var path in paths) AssertSame(path, Path.GetFileName(path));
        // 2.5 MB is 10 chunks; with a quantum of 4 each file needs three turns.
        Assert.True(done.Gantt.Count >= 7, $"{done.Gantt.Count} blocks");
        Assert.True(done.ContextSwitches >= 6);
        Assert.True(done.Buffers.ProducerWaits > 0, "a reader should have been made to wait while its file was off the link");
    }

    [Fact]
    public void While_the_link_is_wanted_for_interactive_use_sending_takes_at_most_a_third_of_it()
    {
        var path = Make("same.bin", 1_300_000);
        double Send(bool interactive)
        {
            using var engine = new SendEngine(new FolderSink(Directory.CreateDirectory(Path.Combine(_phone, interactive ? "y" : "n")).FullName, 4_000_000)) { YieldToInteractive = () => interactive };
            engine.Enqueue([path]);
            var done = WaitUntilIdle(engine);
            Assert.Equal(SendState.Done, done.Items[0].State);
            Assert.Equal(interactive, done.Yields > 0);
            return done.Items[0].Turnaround!.Value;
        }
        double free = Send(false), yielding = Send(true);
        Assert.True(yielding > free * 2, $"{yielding:0.00} s while yielding against {free:0.00} s");
    }

    [Fact]
    public void The_policy_can_be_changed_while_files_are_queued()
    {
        using var engine = new SendEngine(new FolderSink(_phone, 2_000_000), "fcfs");
        engine.Enqueue([Make("big.bin", 2_000_000), Make("tiny.bin", 100_000)]);
        Thread.Sleep(300);
        engine.SetPolicy("srtf");
        Assert.Equal("srtf", engine.Snapshot().PolicyKey);
        var done = WaitUntilIdle(engine);
        Assert.True(done.Items.Single(i => i.Name == "tiny.bin").Delivered < done.Items.Single(i => i.Name == "big.bin").Delivered);
    }

    [Fact]
    public void A_name_already_on_the_phone_is_not_overwritten()
    {
        File.WriteAllText(Path.Combine(_phone, "notes.txt"), "already here");
        using var engine = new SendEngine(new FolderSink(_phone));
        var path = Make("notes.txt", 5000);
        engine.Enqueue([path, path]);
        var done = WaitUntilIdle(engine);
        Assert.Equal(["notes (1).txt", "notes (2).txt"], done.Items.Select(i => i.RemoteName).Order());
        Assert.Equal("already here", File.ReadAllText(Path.Combine(_phone, "notes.txt")));
        AssertSame(path, "notes (1).txt");
    }

    [Fact]
    public void A_copy_that_differs_is_reported_and_removed()
    {
        var sink = new FolderSink(_phone) { CorruptNext = true };
        using var engine = new SendEngine(sink);
        engine.Enqueue([Make("damaged.bin", 400_000)]);
        var item = WaitUntilIdle(engine).Items.Single();
        Assert.Equal(SendState.Failed, item.State);
        Assert.False(item.HashMatched);
        Assert.Contains("SHA-256", item.Error);
        Assert.Empty(Directory.GetFiles(_phone)); // neither the final name nor the temporary one
    }

    [Fact]
    public void Cancelling_stops_a_file_in_progress_and_leaves_nothing_behind()
    {
        using var engine = new SendEngine(new FolderSink(_phone, 500_000));
        engine.Enqueue([Make("slow.bin", 3_000_000), Make("waiting.bin", 100_000)]);
        Thread.Sleep(500);
        var before = engine.Snapshot();
        engine.Cancel(before.Items.Single(i => i.Name == "slow.bin").Id);
        var done = WaitUntilIdle(engine);
        Assert.Equal(SendState.Cancelled, done.Items.Single(i => i.Name == "slow.bin").State);
        Assert.Equal(SendState.Done, done.Items.Single(i => i.Name == "waiting.bin").State);
        Assert.Equal(["waiting.bin"], Directory.GetFiles(_phone).Select(Path.GetFileName));
        Assert.Equal(0, done.Pool.InUse);
    }

    [Fact]
    public void A_phone_that_disconnects_fails_the_file_cleanly_and_the_rest_wait_for_it()
    {
        var sink = new FolderSink(_phone, 500_000);
        using var engine = new SendEngine(sink, "fcfs");
        engine.Enqueue([Make("cut.bin", 2_000_000), Make("later.bin", 50_000)]);
        Thread.Sleep(600);
        sink.Available = false;
        Thread.Sleep(1500);
        var during = engine.Snapshot();
        Assert.Equal(SendState.Failed, during.Items.Single(i => i.Name == "cut.bin").State);
        Assert.Equal(SendState.Queued, during.Items.Single(i => i.Name == "later.bin").State);
        Assert.False(File.Exists(Path.Combine(_phone, "cut.bin"))); // never under the final name

        sink.Available = true; // back again: the queue moves on and the leftover temporary file is removed
        var done = WaitUntilIdle(engine);
        Assert.Equal(SendState.Done, done.Items.Single(i => i.Name == "later.bin").State);
        for (var i = 0; i < 40 && Directory.GetFiles(_phone).Length > 1; i++) Thread.Sleep(50);
        Assert.Equal(["later.bin"], Directory.GetFiles(_phone).Select(Path.GetFileName));
    }

    [Fact]
    public void What_cannot_be_sent_is_refused_with_a_reason_and_the_rest_is_queued()
    {
        using var engine = new SendEngine(new FolderSink(_phone));
        var refused = engine.Enqueue([_local, Path.Combine(_local, "missing.bin"), Make("x" + PhoneShell.PartSuffix, 1), Make("fine.bin", 1)]);
        Assert.Equal(3, refused.Count);
        Assert.Contains(refused, r => r.Contains("not a file"));
        Assert.Contains(refused, r => r.Contains("kept for transfers"));
        Assert.Equal("fine.bin", WaitUntilIdle(engine).Items.Single().Name);
    }

    [Fact]
    public void No_more_than_the_admitted_number_of_files_are_in_progress_at_once()
    {
        var sink = new FolderSink(_phone, 6_000_000);
        using var engine = new SendEngine(sink, "rr");
        engine.SemaphoreBuffers = true; // the other construction of the buffer carries real data just the same
        var paths = Enumerable.Range(1, 7).Select(n => Make($"f{n}.bin", 1_300_000, n)).ToArray();
        engine.Enqueue(paths);
        var mostOpen = 0;
        SendSnapshot snapshot;
        do
        {
            snapshot = engine.Snapshot();
            mostOpen = Math.Max(mostOpen, snapshot.Open.Count);
            Assert.InRange(snapshot.Pool.InUse, 0, SendEngine.PoolBuffers);
            Thread.Sleep(20);
        } while (!snapshot.Items.All(i => i.Finished));
        Assert.InRange(mostOpen, 2, SendEngine.MaxOpen);
        foreach (var path in paths) AssertSame(path, Path.GetFileName(path));
        Assert.Equal(0, snapshot.Pool.Waits); // the pool is sized so that it is never the reason nothing moves
    }

    [Fact]
    public void The_transfer_paths_two_locks_are_taken_in_rank_order()
    {
        using var engine = new SendEngine(new FolderSink(_phone));
        engine.Enqueue([Make("one.bin", 300_000), Make("two.bin", 300_000)]);
        WaitUntilIdle(engine);
        var graph = engine.Locks.Snapshot();
        Assert.Equal(["transfer table", "phone folder"], graph.Locks.Select(l => l.Name));
        Assert.True(graph.Locks[0].Rank < graph.Locks[1].Rank);
        Assert.True(graph.Locks[1].Acquisitions >= 4); // a reservation and a rename for each file
        Assert.Equal(0, engine.Locks.OrderRefusals);
        Assert.Equal(0, engine.Locks.DeadlocksDetected);
        Assert.All(graph.Locks, l => Assert.Null(l.Holder));
    }
}

public class PhoneShellTests
{
    [Theory]
    [InlineData("plain.txt", "'plain.txt'")]
    [InlineData("two words.txt", "'two words.txt'")]
    [InlineData("it's.txt", @"'it'\''s.txt'")]
    [InlineData("$(reboot) `id` \"x\" ; & | > *.txt", "'$(reboot) `id` \"x\" ; & | > *.txt'")]
    [InlineData("ünï 文件.txt", "'ünï 文件.txt'")]
    [InlineData("", "''")]
    public void Quoting_leaves_no_character_for_the_shell_to_act_on(string text, string expected) =>
        Assert.Equal(expected, PhoneShell.Quote(text));

    [Theory]
    [InlineData("line\nbreak")]
    [InlineData("tab\there")]
    [InlineData("nul\0")]
    public void Control_characters_cannot_be_quoted(string text) => Assert.Throws<ArgumentException>(() => PhoneShell.Quote(text));

    [Theory]
    [InlineData("ok.txt", true)]
    [InlineData("-rf", true)]                 // harmless: every path is written with its folder in front
    [InlineData("it's $HOME.txt", true)]
    [InlineData("", false)]
    [InlineData("..", false)]
    [InlineData("a/b", false)]
    [InlineData("a\\b", false)]
    [InlineData("a\nb", false)]
    [InlineData("half.pfpart", false)]
    public void Names_are_accepted_or_refused(string name, bool accepted) => Assert.Equal(accepted, PhoneShell.WhyRefused(name) is null);

    [Fact]
    public void Half_of_a_two_part_character_is_refused() => Assert.NotNull(PhoneShell.WhyRefused("broken" + (char)0xD800));

    [Fact]
    public void A_name_too_long_for_the_phone_is_refused() => Assert.NotNull(PhoneShell.WhyRefused(new string('é', 130) + ".txt"));

    [Theory]
    [InlineData("photo.jpg", 1, "photo (1).jpg")]
    [InlineData("archive.tar.gz", 2, "archive.tar (2).gz")]
    [InlineData("README", 3, "README (3)")]
    [InlineData(".profile", 1, ".profile (1)")]
    public void A_taken_name_gets_a_number_before_its_extension(string name, int n, string expected) =>
        Assert.Equal(expected, PhoneShell.Numbered(name, n));

    [Fact]
    public void Commands_carry_the_name_only_inside_quotes()
    {
        const string name = "it's $(x).txt";
        var quotedFinal = PhoneShell.Quote(PhoneShell.Folder + "/" + name);
        var quotedPart = PhoneShell.Quote(PhoneShell.Folder + "/" + name + PhoneShell.PartSuffix);
        Assert.Equal($"cat > {quotedPart}", PhoneShell.WriteCommand(name));
        Assert.Contains(quotedPart, PhoneShell.HashCommand(name, 12));
        Assert.Contains("\"12\"", PhoneShell.HashCommand(name, 12));
        Assert.Contains($"mv {quotedPart} {quotedFinal}", PhoneShell.CommitCommand(name));
        Assert.StartsWith($"[ -e {quotedFinal} ] && exit 9;", PhoneShell.CommitCommand(name)); // never overwrite
        Assert.Equal($"rm -f {quotedPart}", PhoneShell.DiscardCommand(name));
        Assert.Contains("b='it'\\''s $(x)'; e='.txt';", PhoneShell.ReserveCommand(name));
    }

    [Fact]
    public void Answers_from_the_phone_are_parsed()
    {
        Assert.Equal("photo (1).jpg", PhoneShell.ParseReserved("warning\r\nPFNAME:photo (1).jpg\r\n"));
        Assert.Null(PhoneShell.ParseReserved("mkdir: permission denied\n"));
        var hash = new string('a', 63) + "F";
        Assert.Equal(hash.ToLowerInvariant(), PhoneShell.ParseHash($"{hash}  -\r\n"));
        Assert.Null(PhoneShell.ParseHash("PFSIZE:10\n"));
    }
}

public class PolicyAdvisorTests
{
    // One large file first, small ones just behind it: the convoy.
    private static readonly TransferJob[] Convoy =
    [
        new(1, "video", 40_000_000, 1, 0), new(2, "doc", 500_000, 1, 0.5), new(3, "photo", 2_000_000, 1, 1), new(4, "note", 100_000, 1, 1.5),
    ];

    [Fact]
    public void The_recommendation_is_the_lowest_average_wait_and_says_by_how_much()
    {
        var advice = PolicyAdvisor.Compare(Convoy, 4_000_000, "fcfs")!;
        Assert.Equal(SendPolicies.All.Count, advice.Rows.Count);
        Assert.Equal(advice.Rows.Min(r => r.AvgWaiting), advice.Recommended.AvgWaiting, 3);
        Assert.Equal("srtf", advice.Recommended.Key);
        var fcfs = advice.Rows.Single(r => r.Key == "fcfs");
        Assert.True(fcfs.AvgWaiting > advice.Recommended.AvgWaiting * 3);
        Assert.Contains("SRTF", advice.Verdict);
        Assert.Contains("% less than FCFS", advice.Verdict);
        Assert.Contains("replayed", advice.Verdict); // the figures in the sentence are simulated, and it says so
        Assert.Equal("FCFS", advice.FewestSwitches);
    }

    [Fact]
    public void When_every_policy_ties_the_one_with_fewest_switches_is_named()
    {
        // Files that never overlap: each is finished before the next arrives, so no policy can differ.
        TransferJob[] apart = [new(1, "a", 1_000_000, 1, 0), new(2, "b", 1_000_000, 1, 10), new(3, "c", 1_000_000, 1, 20)];
        var advice = PolicyAdvisor.Compare(apart, 4_000_000, "srtf")!;
        Assert.All(advice.Rows, r => Assert.Equal(0, r.AvgWaiting, 3));
        Assert.Equal(advice.Rows.Min(r => r.ContextSwitches), advice.Recommended.ContextSwitches);
        Assert.Contains("the same as FCFS", advice.Verdict);
    }

    [Fact]
    public void A_cost_for_starting_each_file_is_counted_as_extra_time_on_the_link()
    {
        var without = PolicyAdvisor.Compare(Convoy, 4_000_000, "fcfs")!.Rows.Single(r => r.Key == "fcfs");
        var with = PolicyAdvisor.Compare(Convoy, 4_000_000, "fcfs", secondsPerFile: 0.5)!.Rows.Single(r => r.Key == "fcfs");
        // Under FCFS the second file waits for one start-up more, the third for two, the fourth for three: 0.5 * (1+2+3) / 4.
        Assert.Equal(without.AvgWaiting + 0.75, with.AvgWaiting, 1);
    }

    [Fact]
    public void The_links_speed_and_start_up_cost_are_fitted_to_the_delivered_files()
    {
        static SendView Delivered(int id, long size, double active) =>
            new(id, "f", "f", size, 1, SendState.Done, size, null, 0, 0, active, active, DateTimeOffset.Now, 0, 0.1, true, null);
        SendSnapshot Snapshot(params SendView[] items) => new(100, "srtf", "SRTF", items, [], null, [], new PoolView(1, 1, 0, 0, 0, 0), new BufferCounters(), true, false, 0);

        // Exactly 0.4 s + size / 5 MB/s.
        var fit = Snapshot(Delivered(1, 10_000_000, 2.4), Delivered(2, 1_000_000, 0.6), Delivered(3, 100_000, 0.42)).LinkFit!.Value;
        Assert.Equal(5_000_000, fit.BytesPerSecond, 0);
        Assert.Equal(0.4, fit.SecondsPerFile, 6);
        // Two files cannot separate the two: the plain average, no fixed cost.
        var two = Snapshot(Delivered(1, 10_000_000, 2.4), Delivered(2, 1_000_000, 0.6)).LinkFit!.Value;
        Assert.Equal(0, two.SecondsPerFile);
        Assert.Equal(11_000_000 / 3.0, two.BytesPerSecond, 0);
        Assert.Null(Snapshot().LinkFit);
    }

    [Fact]
    public void One_file_or_an_unknown_link_speed_gives_no_recommendation()
    {
        Assert.Null(PolicyAdvisor.Compare([Convoy[0]], 4_000_000, "fcfs"));
        Assert.Null(PolicyAdvisor.Compare(Convoy, 0, "fcfs"));
    }

    [Fact]
    public void Arrival_times_are_taken_relative_to_the_first_file()
    {
        var late = Convoy.Select(j => j with { Arrival = j.Arrival + 500 }).ToArray();
        var a = PolicyAdvisor.Compare(Convoy, 4_000_000, "fcfs")!; var b = PolicyAdvisor.Compare(late, 4_000_000, "fcfs")!;
        Assert.Equal(a.Rows.Select(r => Math.Round(r.AvgWaiting, 6)), b.Rows.Select(r => Math.Round(r.AvgWaiting, 6)));
    }
}

public class SchedulerControlTests
{
    [Fact]
    public void A_cancelled_job_is_never_chosen_again_and_does_not_block_the_end()
    {
        var scheduler = new TransferScheduler(new FirstComeFirstServed(), chunkSize: 10);
        var a = scheduler.Submit(new TransferJob(1, "a", 30)); var b = scheduler.Submit(new TransferJob(2, "b", 10));
        Assert.True(scheduler.TryDispatch(0, 0, out var first));
        scheduler.Cancel(a, 1);
        scheduler.Complete(first, 1); // arrives late: ignored
        Assert.True(scheduler.TryDispatch(0, 1, out var next));
        Assert.Same(b, next.State);
        scheduler.Complete(next, 2);
        Assert.True(scheduler.AllDone);
        Assert.Null(a.Completion);
        Assert.Equal(1, a.ActiveTime, 6);
    }

    [Fact]
    public void Changing_the_policy_takes_effect_at_the_next_chunk()
    {
        var scheduler = new TransferScheduler(new FirstComeFirstServed(), chunkSize: 10);
        var big = scheduler.Submit(new TransferJob(1, "big", 100)); var small = scheduler.Submit(new TransferJob(2, "small", 10));
        Assert.True(scheduler.TryDispatch(0, 0, out var g1)); scheduler.Complete(g1, 1);
        Assert.Same(big, g1.State);
        scheduler.SetPolicy(new ShortestRemainingTimeFirst());
        Assert.True(scheduler.TryDispatch(0, 1, out var g2));
        Assert.Same(small, g2.State);
        Assert.True(g2.Selected);
        Assert.Same(big, g2.Preempted);
        Assert.Equal(1, big.Preemptions);
        Assert.Equal(1, scheduler.Preemptions);
    }

    [Fact]
    public void Admission_control_keeps_a_job_out_until_it_is_let_in()
    {
        var scheduler = new TransferScheduler(new ShortestJobFirst(), chunkSize: 10);
        var small = scheduler.Submit(new TransferJob(1, "small", 10)); var large = scheduler.Submit(new TransferJob(2, "large", 20));
        Assert.True(scheduler.TryDispatch(0, 0, out var grant, job => job != small));
        Assert.Same(large, grant.State);
        Assert.False(scheduler.TryDispatch(1, 0, out _, _ => false));
    }
}

public class BufferCounterTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_producer_that_meets_a_full_buffer_is_counted_while_it_waits(bool semaphores)
    {
        var counters = new BufferCounters();
        IBoundedBuffer<int> buffer = semaphores ? new SemaphoreBoundedBuffer<int>(1, counters) : new MonitorBoundedBuffer<int>(1, counters);
        buffer.Put(1);
        var producer = new Thread(() => buffer.Put(2)); producer.Start();
        for (var i = 0; i < 200 && counters.ProducersWaiting == 0; i++) Thread.Sleep(5);
        Assert.Equal(1, counters.ProducersWaiting);
        Assert.True(buffer.Take(out _));
        producer.Join();
        Assert.Equal(0, counters.ProducersWaiting);
        Assert.Equal(1, counters.ProducerWaits);
        Assert.Equal(2, counters.Puts);

        Assert.True(buffer.Take(out _));
        var consumer = new Thread(() => buffer.Take(out _)); consumer.Start();
        for (var i = 0; i < 200 && counters.ConsumersWaiting == 0; i++) Thread.Sleep(5);
        Assert.Equal(1, counters.ConsumersWaiting);
        buffer.Put(3);
        consumer.Join();
        Assert.Equal(1, counters.ConsumerWaits);
        Assert.Equal(3, counters.Takes);
    }
}

public class DeadlockTimelineTests
{
    [Fact]
    public void With_ordering_off_the_cycle_forms_is_found_and_is_broken()
    {
        var steps = Demos.DeadlockTimeline(enforceOrder: false);
        var detected = Assert.Single(steps, s => s.Cycle is not null);
        Assert.Equal(["send 2", "transfer table", "send 1", "phone folder", "send 2"], detected.Cycle);
        // The graph recorded at that moment holds the whole cycle: each thread holds one lock and waits for the other.
        Assert.Equal(2, detected.Graph.Waits.Count);
        Assert.All(detected.Graph.Locks, l => Assert.NotNull(l.Holder));
        Assert.Contains(steps, s => s.Text.StartsWith("Recovery"));
        Assert.Contains("found and broken", steps[^1].Text);
        Assert.All(steps[^1].Graph.Locks, l => Assert.Null(l.Holder));
        Assert.True(steps.Zip(steps.Skip(1)).All(p => p.First.Milliseconds <= p.Second.Milliseconds));
    }

    [Fact]
    public void With_ordering_on_no_thread_ever_waits_in_a_cycle()
    {
        var steps = Demos.DeadlockTimeline(enforceOrder: true);
        Assert.DoesNotContain(steps, s => s.Cycle is not null);
        Assert.Contains(steps, s => s.Text.StartsWith("Prevention"));
        Assert.Contains("No cycle ever formed", steps[^1].Text);
    }
}

public class RunOnceAndRecoveryTests
{
    private static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
    private static readonly string Ping = Path.Combine(Environment.SystemDirectory, "ping.exe");

    private static async Task Until(Func<bool> condition, int milliseconds = 10_000)
    {
        for (var waited = 0; waited < milliseconds && !condition(); waited += 25) await Task.Delay(25);
        Assert.True(condition(), "condition not reached in time");
    }

    [Theory]
    [InlineData(0, true, 1, 0)]
    [InlineData(7, false, 0, 1)]
    public async Task A_run_once_child_is_not_restarted_whatever_its_exit_code(int code, bool clean, int completed, int unexpected)
    {
        using var job = new JobObject();
        var journal = new ProcessJournal();
        var ended = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var child = new SupervisedProcess("once", () => new ProcessSpec(Cmd, ["/c", $"exit {code}"]), job, ExitHandling.RunOnce);
        journal.Watch(child);
        child.Ended += (_, wasClean) => ended.TrySetResult(wasClean);
        child.Start();
        Assert.Equal(clean, await ended.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        await Task.Delay(300);
        Assert.Equal(1, child.StartCount);
        Assert.Equal(0, child.RestartCount);
        Assert.Equal(code, child.LastExitCode);
        Assert.Equal(completed, journal.Completed);
        Assert.Equal(unexpected, journal.UnexpectedExits);
        Assert.Equal(0, journal.GaveUp);
    }

    [Fact]
    public async Task Killing_a_child_is_timed_from_the_kill_to_the_new_process()
    {
        using var job = new JobObject();
        await using var child = new SupervisedProcess("sleeper", () => new ProcessSpec(Ping, ["-n", "60", "127.0.0.1"]), job,
            policy: new RestartPolicy { InitialDelay = TimeSpan.FromMilliseconds(200) });
        child.Start();
        await Until(() => child.ProcessId is not null);
        var before = child.ProcessId!.Value;

        var watch = RecoveryWatch.Kill(child)!;
        await Until(() => watch.Finished);
        Assert.Equal(before, watch.KilledPid);
        Assert.Equal(1, watch.ExitCode);                       // TerminateProcess(handle, 1)
        Assert.Equal(TimeSpan.FromMilliseconds(200), watch.BackoffDelay);
        Assert.NotEqual(before, watch.NewPid);
        Assert.Equal(child.ProcessId, watch.NewPid);
        Assert.InRange(watch.RecoveryTime!.Value.TotalMilliseconds, 200, 5000); // at least the delay chosen
        Assert.Equal(4, watch.Steps.Count);
        Assert.False(watch.GaveUp);
    }

    [Fact]
    public async Task There_is_nothing_to_kill_before_a_child_has_started()
    {
        using var job = new JobObject();
        await using var child = new SupervisedProcess("idle", () => new ProcessSpec(Cmd, ["/c", "exit 0"]), job);
        Assert.Null(RecoveryWatch.Kill(child));
    }

    [Fact]
    public async Task Priority_class_and_affinity_can_be_changed_on_a_running_child()
    {
        using var job = new JobObject();
        await using var child = new SupervisedProcess("sleeper", () => new ProcessSpec(Ping, ["-n", "60", "127.0.0.1"]), job);
        child.Start();
        await Until(() => child.ProcessId is not null);
        using var process = System.Diagnostics.Process.GetProcessById(child.ProcessId!.Value);

        Assert.True(child.SetPriorityNow(ProcessPriority.BelowNormal));
        process.Refresh();
        Assert.Equal(System.Diagnostics.ProcessPriorityClass.BelowNormal, process.PriorityClass); // read back from Windows

        Assert.True(child.SetAffinityNow(1));
        process.Refresh();
        Assert.Equal((IntPtr)1, process.ProcessorAffinity);
        Assert.False(child.SetAffinityNow(0)); // no core at all: Windows refuses, and nothing changes
        Assert.Equal(1UL, child.AffinityMask);
    }
}
