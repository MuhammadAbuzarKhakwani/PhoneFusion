using System.Net;
using System.Net.Sockets;
using System.Text;
using PhoneFusion.Core.Concepts;
using PhoneFusion.Core.Native;
using PhoneFusion.Core.Supervision;
using PhoneFusion.Protocol;
using PhoneFusion.Protocol.V1;

namespace PhoneFusion.Tests;

/// <summary>
/// The table behind the "OS concepts" window. These tests are what keeps it honest: a file it names
/// must exist, a concept it calls live must not point into code the running app never calls, and every
/// lab must be accounted for, including the ones the product does not use.
/// </summary>
public class OsCatalogueTests
{
    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "desktop", "PhoneFusion.Core")) && Directory.Exists(Path.Combine(dir.FullName, "android")))
                return dir.FullName;
        throw new InvalidOperationException("repository root not found above " + AppContext.BaseDirectory);
    }

    [Fact]
    public void Every_file_a_concept_names_exists()
    {
        var root = RepoRoot();
        var missing = OsCatalogue.All.SelectMany(c => c.Files.Select(f => (c.Id, File: f)))
            .Where(x => !File.Exists(Path.Combine(root, x.File.Replace('/', Path.DirectorySeparatorChar))))
            .Select(x => $"{x.Id}: {x.File}");
        Assert.Empty(missing);
    }

    [Fact]
    public void Every_concept_is_complete_and_has_a_unique_id()
    {
        Assert.Equal(OsCatalogue.All.Count, OsCatalogue.All.Select(c => c.Id).Distinct().Count());
        foreach (var c in OsCatalogue.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Title), c.Id);
            Assert.True(c.Problem.Length > 60, $"{c.Id}: the problem must be stated, not named");
            Assert.True(c.Idea.Length > 60, c.Id);
            Assert.True(c.Solution.Length > 60, c.Id);
            Assert.NotEmpty(c.Files);
            Assert.False(string.IsNullOrWhiteSpace(c.LabNote), $"{c.Id}: say what matches, or say that nothing does");
            Assert.All(c.Labs, lab => Assert.InRange(lab, 1, 12));
            Assert.NotEqual(ConceptStatus.NotUsed, c.Status); // unused topics belong in the lab table, not on a page of their own
        }
    }

    // The parts of the transfer library the running app reaches now that files can be sent: the send
    // engine and what it calls. The block cache and the two-way file protocol (Files/) are reached by
    // tests only.
    private static readonly string[] ReachedByTheApp =
    [
        "PhoneFusion.Transfer/Send/", "PhoneFusion.Transfer/Scheduling/", "PhoneFusion.Transfer/Pipeline/", "PhoneFusion.Transfer/Memory/BufferPool.cs",
        "PhoneFusion.Transfer/Sync/BoundedBuffers.cs", "PhoneFusion.Transfer/Sync/LockManager.cs", "PhoneFusion.Transfer/Demos.cs",
    ];

    [Fact]
    public void A_concept_marked_live_names_only_code_the_running_app_reaches()
    {
        foreach (var c in OsCatalogue.All.Where(c => c.Status == ConceptStatus.Live))
            foreach (var file in c.Files.Where(f => f.Contains("PhoneFusion.Transfer/")))
                Assert.True(ReachedByTheApp.Any(file.Contains), $"{c.Id} is marked live but names {file}, which the app does not use");
        foreach (var c in OsCatalogue.All.Where(c => c.Status == ConceptStatus.ReplayOnly))
            Assert.StartsWith("For a planned", c.Problem); // a replay's problem belongs to a feature that does not exist, and must say so
    }

    [Fact]
    public void The_send_engine_really_uses_the_scheduler_the_buffers_the_pool_and_the_lock_manager()
    {
        // The catalogue calls these live because of this one file. If it stopped using one of them, the
        // matching concept would have to go back to "replay only".
        var engine = File.ReadAllText(Path.Combine(RepoRoot(), "desktop", "PhoneFusion.Transfer", "Send", "SendEngine.cs"));
        foreach (var used in new[] { "new TransferScheduler(", "_scheduler.TryDispatch(", "new ChunkPipeline(_pool", "new MonitorBoundedBuffer<Chunk>(", "new SemaphoreBoundedBuffer<Chunk>(", "BufferPool _pool = new(", "Locks.Create(" })
            Assert.Contains(used, engine);
        // And the app really creates the engine and gives it a way to the phone.
        var app = File.ReadAllText(Path.Combine(RepoRoot(), "desktop", "PhoneFusion.App", "App.xaml.cs"));
        Assert.Contains("new PhoneFusion.Transfer.Send.SendEngine(", app);
        Assert.Contains("new AdbFileSink(", app);
    }

    [Fact]
    public void What_the_app_still_does_not_use_is_not_called_from_it()
    {
        // The block cache and the two-way file protocol: if the app starts using one, its concept can be
        // marked live and this list shortened.
        var root = RepoRoot();
        string[] folders = ["desktop/PhoneFusion.App", "desktop/PhoneFusion.Core", "desktop/PhoneFusion.Protocol", "desktop/PhoneFusion.Transfer/Send"];
        var sources = folders
            .SelectMany(f => Directory.EnumerateFiles(Path.Combine(root, f), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => Path.GetFileName(f) is not ("OsCatalogue.cs" or "ConceptsWindow.xaml.cs")) // the catalogue names them in text; the concepts window runs the cache replay
            .Select(File.ReadAllText).ToList();
        foreach (var unused in new[] { "BlockCache", "CacheSimulator", "FileSender", "FileReceiver", "FileChannel", "new TrustStore(" })
            Assert.DoesNotContain(sources, text => text.Contains(unused));
        Assert.Equal(ConceptStatus.ReplayOnly, OsCatalogue.Find("cache").Status);
    }

    [Fact]
    public void The_concepts_that_file_sending_made_live_are_marked_live()
    {
        foreach (var id in new[] { "transfer-scheduler", "bounded-buffer", "deadlock", "memory" })
            Assert.Equal(ConceptStatus.Live, OsCatalogue.Find(id).Status);
    }

    [Fact]
    public void The_lab_table_covers_labs_1_to_12_once_each()
    {
        Assert.Equal(Enumerable.Range(1, 12), OsCatalogue.Labs.SelectMany(r => r.Labs).Order());
        foreach (var row in OsCatalogue.Labs)
        {
            Assert.All(row.ConceptIds, id => Assert.Contains(OsCatalogue.All, c => c.Id == id));
            if (row.Status == ConceptStatus.Live)
                Assert.Contains(row.ConceptIds, id => OsCatalogue.Find(id).Status == ConceptStatus.Live);
        }
    }

    [Fact]
    public void A_lab_named_on_a_concept_page_points_back_to_that_page()
    {
        foreach (var c in OsCatalogue.All)
            foreach (var lab in c.Labs)
                Assert.True(OsCatalogue.Labs.Single(r => r.Labs.Contains(lab)).ConceptIds.Contains(c.Id), $"lab {lab} does not list '{c.Id}'");
    }

    [Fact]
    public void There_is_a_concept_with_no_lab_and_it_says_so()
    {
        var none = OsCatalogue.All.Where(c => c.Labs.Count == 0).ToList();
        Assert.NotEmpty(none);
        Assert.All(none, c => Assert.Equal("No lab equivalent", c.LabLabel));
    }

    [Theory]
    [InlineData(new int[0], "No lab equivalent")]
    [InlineData(new[] { 4 }, "Lab 4")]
    [InlineData(new[] { 5, 6 }, "Labs 5 and 6")]
    [InlineData(new[] { 1, 2, 3 }, "Labs 1, 2 and 3")]
    public void Lab_labels_read_as_a_person_would_write_them(int[] labs, string expected) =>
        Assert.Equal(expected, OsCatalogue.LabLabel(labs));
}

public class FiguresTests
{
    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(-5, "0 B")]
    [InlineData(999, "999 B")]
    [InlineData(1000, "1.00 KB")]
    [InlineData(4210, "4.21 KB")]
    [InlineData(42_100, "42.1 KB")]
    [InlineData(421_000, "421 KB")]
    [InlineData(31_000_000, "31.0 MB")]
    [InlineData(1_250_000_000, "1.25 GB")]
    public void Bytes_keep_three_figures(long bytes, string expected) => Assert.Equal(expected, Figures.Bytes(bytes));

    [Theory]
    [InlineData(0, "0 s")]
    [InlineData(59.9, "59 s")]
    [InlineData(245, "4 min 05 s")]
    [InlineData(7980, "2 h 13 min")]
    public void Durations_use_the_two_largest_units(double seconds, string expected) =>
        Assert.Equal(expected, Figures.Duration(TimeSpan.FromSeconds(seconds)));
}

public class SchedulingGroupsTests
{
    private static ProcessInfo P(string group, float cpu) => new() { Name = "p", SchedulingGroup = group, CpuPercent = cpu };

    [Fact]
    public void Processes_are_added_up_by_group_in_a_fixed_order()
    {
        var shares = SchedulingGroups.Summarise([P("background", 2), P("top-app", 40), P("foreground", 10), P("background", 1), P("vendor-thing", 5), P("", 3), P(" foreground ", 5)]);
        Assert.Equal(["top-app", "foreground", "background", "vendor-thing", SchedulingGroups.Unknown], shares.Select(s => s.Group));
        Assert.Equal([40, 15, 3, 5, 3], shares.Select(s => s.CpuPercent));
        Assert.Equal([1, 2, 2, 1, 1], shares.Select(s => s.Processes));
    }

    [Fact]
    public void The_order_does_not_depend_on_which_group_is_busiest()
    {
        var quiet = SchedulingGroups.Summarise([P("top-app", 1), P("background", 90)]);
        Assert.Equal(["top-app", "background"], quiet.Select(s => s.Group));
    }

    [Fact]
    public void No_processes_gives_no_bars()
    {
        Assert.Empty(SchedulingGroups.Summarise([]));
        Assert.Equal(25, SchedulingGroups.AxisMax([]));
    }

    [Theory]
    [InlineData(3, 25)]
    [InlineData(25, 25)]
    [InlineData(40, 50)]
    [InlineData(101, 200)]
    [InlineData(790, 800)]
    [InlineData(1234, 1300)]
    public void The_axis_ends_on_a_round_figure_that_holds_the_longest_bar(double largest, double expected) =>
        Assert.Equal(expected, SchedulingGroups.AxisMax([new GroupShare("top-app", 1, largest), new GroupShare("background", 1, 1)]));
}

/// <summary>The counters the dashboard reads. Each is checked against real child processes and a real pipe.</summary>
public class OsCounterTests
{
    private static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
    private static readonly string Findstr = Path.Combine(Environment.SystemDirectory, "findstr.exe");

    private static async Task Until(Func<bool> condition, int milliseconds = 10_000)
    {
        for (var waited = 0; waited < milliseconds && !condition(); waited += 25) await Task.Delay(25);
        Assert.True(condition(), "condition not reached in time");
    }

    [Fact]
    public async Task Bytes_read_from_a_childs_pipe_are_counted()
    {
        using var job = new JobObject();
        using var child = ChildProcess.Start(new ProcessSpec(Cmd, ["/c", "echo 1234567890"]), job, _ => { });
        Assert.Equal(0, await child.Exited);
        await Until(() => child.OutputBytes == 12); // ten digits, carriage return, line feed
        Assert.Equal(0, child.InputBytes);          // it was given no input pipe
    }

    [Fact]
    public async Task Bytes_written_to_a_childs_pipe_are_counted_and_arrive()
    {
        using var job = new JobObject();
        var lines = new List<string>();
        using var child = ChildProcess.Start(new ProcessSpec(Findstr, ["/r", "^"]) { StdinPipe = true }, job, line => { lock (lines) lines.Add(line); });
        var text = Encoding.ASCII.GetBytes("first\r\nsecond\r\n");
        child.Input!.Write(text);
        child.Input.Flush();
        Assert.Equal(text.Length, child.InputBytes);
        child.Input.Dispose(); // end of input: findstr prints what it has and exits
        await child.Exited.WaitAsync(TimeSpan.FromSeconds(10));
        await Until(() => { lock (lines) return lines.Count == 2; });
        Assert.Equal(["first", "second"], lines);
        Assert.Equal(text.Length, child.OutputBytes);
    }

    [Fact]
    public void The_counting_stream_changes_nothing_it_carries()
    {
        var inner = new MemoryStream();
        var read = 0;
        using var counted = new CountingStream(inner, n => read += n);
        counted.Write([1, 2, 3], 0, 3);
        counted.Write(new byte[] { 4, 5 }.AsSpan());
        counted.Flush();
        Assert.Equal(5, counted.Written);
        Assert.Equal([1, 2, 3, 4, 5], inner.ToArray());

        inner.Position = 0;
        var buffer = new byte[4];
        Assert.Equal(4, counted.Read(buffer, 0, 4));
        Assert.Equal(1, counted.Read(buffer.AsSpan()));
        Assert.Equal(0, counted.Read(buffer, 0, 4));
        Assert.Equal(5, read);
    }

    [Fact]
    public async Task The_job_reports_how_many_processes_it_has_held()
    {
        using var job = new JobObject();
        Assert.Equal(new JobAccounting(0, 0, TimeSpan.Zero, TimeSpan.Zero), job.Query());
        for (var i = 0; i < 3; i++)
            await ChildProcess.RunAsync(new ProcessSpec(Cmd, ["/c", "exit 0"]), job, TimeSpan.FromSeconds(10));
        // At least the three commands. Windows also places the hidden console host it starts for a
        // console program in the job, so the count is larger than the number of commands (six here).
        await Until(() => job.Query()!.Alive == 0);
        var after = job.Query()!;
        Assert.InRange(after.Created, 3, 6);
        Assert.Equal(after.Created, after.Ended);
    }

    [Fact]
    public void A_closed_job_reports_nothing()
    {
        var job = new JobObject();
        job.Dispose();
        Assert.Null(job.Query());
    }

    [Fact]
    public async Task The_journal_records_a_child_that_fails_until_the_supervisor_gives_up()
    {
        using var job = new JobObject();
        var journal = new ProcessJournal();
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var child = new SupervisedProcess("failing", () => new ProcessSpec(Cmd, ["/c", "echo out& exit 3"]), job,
            policy: new RestartPolicy { InitialDelay = TimeSpan.FromMilliseconds(50), MaxDelay = TimeSpan.FromMilliseconds(50), MaxFailures = 2 });
        journal.Watch(child); // before the test's own handler, so the journal has the last event when the wait below ends
        child.Ended += (_, _) => ended.TrySetResult();
        child.Start();
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(20));

        // Three runs: two failures are allowed, the third is one too many.
        Assert.Equal(3, journal.Starts);
        Assert.Equal(3, journal.UnexpectedExits);
        Assert.Equal(2, journal.Restarts);
        Assert.Equal(1, journal.GaveUp);
        Assert.Equal(0, journal.StoppedByParent);
        Assert.Equal(3, child.StartCount);
        Assert.Equal(TimeSpan.FromMilliseconds(50), child.LastRestartDelay);
        Assert.False(child.HasInputPipe);
        Assert.Equal(3 * 5, child.OutputBytes); // "out", carriage return, line feed, from each of the three runs

        var kinds = journal.Recent.Select(e => e.Kind).ToList();
        Assert.Equal(ProcessEventKind.Started, kinds[0]);
        Assert.Equal(ProcessEventKind.Exited, kinds[1]);
        Assert.Equal(ProcessEventKind.RestartScheduled, kinds[2]);
        Assert.Equal(ProcessEventKind.GaveUp, kinds[^1]);
        Assert.All(journal.Recent.Where(e => e.Kind == ProcessEventKind.Exited), e => Assert.Equal(3, e.ExitCode));
    }

    [Fact]
    public async Task A_child_ended_by_its_parent_is_not_recorded_as_a_failure()
    {
        using var job = new JobObject();
        var journal = new ProcessJournal();
        var child = new SupervisedProcess("sleeper", () => new ProcessSpec(Path.Combine(Environment.SystemDirectory, "ping.exe"), ["-n", "60", "127.0.0.1"]), job);
        journal.Watch(child);
        child.Start();
        await Until(() => child.ProcessId is not null);
        Assert.NotNull(child.LastStartedAt);
        await child.DisposeAsync();

        Assert.Equal(1, journal.StoppedByParent);
        Assert.Equal(0, journal.UnexpectedExits);
        Assert.Equal(0, journal.Restarts);
    }

    [Fact]
    public void The_journal_keeps_only_its_newest_events_but_all_of_its_totals()
    {
        var journal = new ProcessJournal(capacity: 3);
        for (var i = 1; i <= 5; i++) journal.Add(new ProcessEvent(DateTimeOffset.Now, "x", ProcessEventKind.Started, i));
        Assert.Equal(5, journal.Starts);
        Assert.Equal([3, 4, 5], journal.Recent.Select(e => e.ProcessId!.Value));
    }

    [Fact]
    public void Events_are_described_in_plain_words()
    {
        var at = DateTimeOffset.Now;
        Assert.Equal("started, PID 4120", new ProcessEvent(at, "mirror", ProcessEventKind.Started, 4120).Describe());
        Assert.Equal("PID 4120 exited with code 134 after 2.10 s", new ProcessEvent(at, "call", ProcessEventKind.Exited, 4120, 134, TimeSpan.FromSeconds(2.1)).Describe());
        Assert.Equal("PID 4120 ended by PhoneFusion after 95 s", new ProcessEvent(at, "agent", ProcessEventKind.StoppedByParent, 4120, 1, TimeSpan.FromSeconds(95)).Describe());
        Assert.Equal("restart in 0.25 s", new ProcessEvent(at, "mirror", ProcessEventKind.RestartScheduled, Duration: TimeSpan.FromMilliseconds(250)).Describe());
        Assert.Contains("not restarted again", new ProcessEvent(at, "mirror", ProcessEventKind.GaveUp).Describe());
    }

    [Fact]
    public void A_thread_this_process_names_and_raises_is_listed_as_such()
    {
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var thread = new Thread(() => { started.Set(); release.Wait(); }) { Name = "pf-test-thread", Priority = ThreadPriority.AboveNormal, IsBackground = true };
        thread.Start();
        try
        {
            Assert.True(started.Wait(5000));
            var found = Assert.Single(ThreadList.Current(), t => t.Name == "pf-test-thread");
            Assert.Equal("above normal", found.Priority);
        }
        finally { release.Set(); thread.Join(); }
    }

    [Fact]
    public async Task Heartbeats_sent_and_answered_are_counted()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var client = new TcpClient { NoDelay = true };
        var connect = client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        var server = await listener.AcceptTcpClientAsync();
        await connect;
        listener.Stop();
        static Hello HelloFor(string id) => new() { DeviceId = id, DeviceName = id, AppVersion = "0.1" };
        var interval = TimeSpan.FromMilliseconds(200);
        await using var laptop = new ControlConnection(client.GetStream(), HelloFor("laptop")) { HeartbeatInterval = interval };
        await using var phone = new ControlConnection(server.GetStream(), HelloFor("phone")) { HeartbeatInterval = interval };
        await Task.WhenAll(laptop.StartAsync(TimeSpan.FromSeconds(5)), phone.StartAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(0, laptop.HeartbeatsSent);

        await Until(() => laptop.HeartbeatsAnswered >= 2);
        Assert.InRange(laptop.HeartbeatsSent, laptop.HeartbeatsAnswered, laptop.HeartbeatsAnswered + 1);
        Assert.True(laptop.FramesReceived >= laptop.HeartbeatsAnswered * 2); // the peer's own heartbeats, and its answers to ours
        Assert.InRange(laptop.Silence, TimeSpan.Zero, interval * 3);
    }
}

public class OsReportTests
{
    private static OsReportData Data(params (string Id, string[] Lines)[] evidence) =>
        new(new DateTimeOffset(2026, 12, 31, 14, 5, 9, TimeSpan.Zero), evidence.ToDictionary(e => e.Id, e => (IReadOnlyList<string>)e.Lines));

    [Fact]
    public void The_report_covers_every_concept_every_lab_and_what_is_not_used()
    {
        var html = OsReport.Build(Data());
        Assert.StartsWith("<!DOCTYPE html>", html);
        foreach (var c in OsCatalogue.All)
        {
            Assert.Contains(System.Net.WebUtility.HtmlEncode(c.Title), html);
            Assert.Contains(System.Net.WebUtility.HtmlEncode(c.Files[0]), html);
        }
        foreach (var row in OsCatalogue.Labs) Assert.Contains(System.Net.WebUtility.HtmlEncode(row.Topic), html);
        Assert.Contains("Not used, or not yet reached by the running app", html);
        Assert.Contains("Banker", html);
        Assert.Contains("Phone Link", html);            // opens with the problem
        Assert.DoesNotContain("impossible", html);      // and does not overstate it
    }

    [Fact]
    public void Evidence_is_printed_with_its_time_and_absent_evidence_is_said_to_be_absent()
    {
        var html = OsReport.Build(Data(("transfer-scheduler", ["File 1 (2.00 MB): Done; waiting 0.42 s."])));
        Assert.Contains("Live, read from the running app at 14:05:09", html);
        Assert.Contains("File 1 (2.00 MB): Done; waiting 0.42 s.", html);
        Assert.Contains("No figures were read for this report", html);   // the live concepts given no lines
        Assert.Contains("Replay only: the app's concept page runs this code on prepared input", html); // the cache
    }

    [Fact]
    public void Nothing_that_looks_like_a_network_address_reaches_the_report()
    {
        var html = OsReport.Build(Data(("processes", ["child of 192.168.1.23:5555 and 10.0.0.7 <b>bold</b>"])));
        Assert.DoesNotContain("192.168", html);
        Assert.DoesNotContain("10.0.0.7", html);
        Assert.Contains("[address removed]", html);
        Assert.Contains("&lt;b&gt;bold&lt;/b&gt;", html); // text is escaped, never treated as markup
        Assert.Equal("v1.2 took 3.5 s", OsReport.Scrub("v1.2 took 3.5 s")); // ordinary figures are left alone
    }

    [Fact]
    public void The_tour_names_only_views_that_exist_and_opens_with_the_problem()
    {
        Assert.All(OsTour.Steps, step => Assert.Contains(step.Tab, new[] { "scheduling", "parallel", "deadlock", "processes" }));
        Assert.Contains("no built-in equivalent", OsTour.Problem);
        Assert.Contains("scrcpy", OsTour.Problem);
        Assert.All(OsTour.Steps, step => { Assert.NotEmpty(step.Say); Assert.NotEmpty(step.Do); });
    }
}
