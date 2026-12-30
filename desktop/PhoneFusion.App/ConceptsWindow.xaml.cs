using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using PhoneFusion.Core.Supervision;
using PhoneFusion.Transfer;
using PhoneFusion.Transfer.Scheduling;
using Brush = System.Windows.Media.Brush;
using C = System.Windows.Controls;

namespace PhoneFusion.App;

/// <summary>
/// Shows where each operating-system concept from the course lives in PhoneFusion. Every page has the
/// same four parts: the problem, the concept, where the product uses it, and evidence produced by the
/// product's own code while you watch (not a description of it).
/// </summary>
public partial class ConceptsWindow : Window
{
    public sealed record Concept(string Title, string Lab, string Problem, string Idea, string Use, Func<UIElement> Evidence);

    private readonly SessionSupervisor? _supervisor;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(1) };
    private Action? _onTick;

    public ConceptsWindow(SessionSupervisor? supervisor)
    {
        Theme.Apply(this);
        InitializeComponent();
        _supervisor = supervisor;
        _refresh.Tick += (_, _) => _onTick?.Invoke();
        IsVisibleChanged += (_, e) => { if ((bool)e.NewValue) _refresh.Start(); else _refresh.Stop(); };

        ConceptList.ItemsSource = new List<Concept>
        {
            new("CPU scheduling", "Labs 5 and 6",
                "Someone drops a 2 GB video on the phone window, then a one-page document they need right now. If files are sent in the order they were dropped, the document waits behind the video: the convoy effect.",
                "A scheduler chooses which waiting job gets the processor next. Different algorithms trade average waiting time against response time, fairness and the number of context switches.",
                "The file channel has a real scheduler. A file is the process, its size is the burst time, the link is the CPU, and one chunk is one time unit. Decisions are made at chunk boundaries, so pre-emption never wastes data already on the wire. The algorithm is interchangeable; the product ships with priority and ageing.",
                SchedulingEvidence),
            new("Process creation and management", "Lab 4",
                "PhoneFusion runs other programs (the mirroring engine and ADB). If PhoneFusion crashed and they kept running, they would be orphans holding the phone; if one of them died quietly, the window would simply freeze.",
                "A parent creates child processes, learns their PIDs, waits for them and reads their exit status. A child whose parent has gone is an orphan; one that has exited but not been collected is a zombie.",
                "The session supervisor creates each child suspended, places it in a Windows job object, then lets it run, so no child can outlive the parent. It waits on every child, records the exit code, and restarts it with a growing delay; after five failures in a minute it stops and reports instead of looping.",
                ProcessEvidence),
            new("Threads, race conditions and mutual exclusion", "Lab 7",
                "Reading, hashing and sending a file happen on different threads that share counters and queues. Two threads updating the same value at once lose updates, exactly as in the lab's bank-balance example.",
                "A critical section is code that only one thread may run at a time. A mutex enforces that. Without it the read-increment-write steps of two threads interleave and one update overwrites the other.",
                "Every shared structure in the transfer engine is guarded: the scheduler's job table, the buffer pool's free list, the bounded buffers. The demonstration below runs the same counter with and without the lock.",
                RaceEvidence),
            new("Semaphores, monitors and the bounded buffer", "Lab 10",
                "The disk can read far faster than Wi-Fi can send. Without a limit, the reader would load the whole file into memory while the sender falls behind.",
                "A bounded buffer makes a producer wait when it is full and a consumer wait when it is empty. It can be built from two counting semaphores and a mutex, or as a monitor with a condition variable. The lab's readers-writers problem uses the same tools.",
                "The transfer pipeline has three stages (read, hash, send) joined by bounded buffers the project implements both ways. A slow link fills the last buffer, which blocks the hasher, which blocks the reader: back-pressure. The list of trusted devices uses a readers-writer lock, since every connection reads it and pairing rarely writes it.",
                BufferEvidence),
            new("Deadlock: prevention, detection and recovery", "Labs 7 and 9",
                "Laptop and phone can each start an operation on the other at the same moment, and each needs two locks. Taken in opposite orders, both wait for ever.",
                "Deadlock needs four conditions at once: mutual exclusion, hold and wait, no pre-emption and circular wait. Break one and it cannot happen. Otherwise it can be detected as a cycle in the wait-for graph and recovered from by choosing a victim.",
                "Prevention: every lock has a rank and may only be taken in increasing rank, which makes circular wait impossible. Detection: in debug builds the lock manager keeps the wait-for graph; a thread about to close a cycle is chosen as the victim and backs off. A tie-break on device identifiers settles simultaneous two-way requests.",
                DeadlockEvidence),
            new("Memory management: fixed pools and replacement", "Lab 11 and course theory",
                "Sending a file in 1 MB chunks by allocating a new buffer each time creates gigabytes of garbage and long pauses. Separately, a cache of remote file blocks is smaller than the files, so something must be evicted.",
                "Lab 11 showed how variable-size allocation leaves holes and external fragmentation. Equal-size blocks avoid it entirely, which is also the idea behind paging. When memory is full a replacement policy decides what to evict: FIFO, least recently used, or Clock (second chance).",
                "Chunk memory comes from a fixed pool of equal buffers that are reused, so there is no fragmentation and a full pool makes the producer wait. The block cache has three replacement policies behind one interface; the same code runs in the live cache and in the comparison below.",
                MemoryEvidence),
            new("Protection, privilege and kernel interfaces", "Labs 1 and 3",
                "A dashboard needs the phone's per-core processor time and process table, and mirroring needs to inject touches into other apps. Android lets an ordinary app do neither.",
                "The kernel protects resources by identity: each app runs under its own user ID, as file permissions did in Lab 3. Kernel information is exposed as files under /proc, and access to them is a permission decision.",
                "PhoneFusion's statistics agent is started as the debugging shell user, which may read what apps may not. Even so, the test phone refuses its pressure files to the shell: the dashboard reports 'not allowed' rather than a false zero. The phone app has a screen that attempts the same reads as an app and shows each refusal.",
                ProtectionEvidence),
        };
        ConceptList.SelectedIndex = 0;
    }

    // ---------- page layout ----------

    private void OnConceptChosen(object sender, C.SelectionChangedEventArgs e)
    {
        if (ConceptList.SelectedItem is not Concept c) return;
        _onTick = null;
        Body.Children.Clear();
        Body.Children.Add(new C.TextBlock { Text = c.Title, FontSize = 22, FontWeight = FontWeights.SemiBold });
        Body.Children.Add(new C.TextBlock { Text = "Covered in " + c.Lab, FontSize = 12, Foreground = Ink2, Margin = new Thickness(0, 2, 0, 12) });
        Body.Children.Add(Section("The problem", c.Problem));
        Body.Children.Add(Section("The operating-system concept", c.Idea));
        Body.Children.Add(Section("Where PhoneFusion uses it", c.Use));
        Body.Children.Add(new C.TextBlock { Text = "See it", FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 8) });
        Body.Children.Add(c.Evidence());
    }

    private Brush Ink2 => (Brush)FindResource("Ink2");
    private Brush Res(string key) => (Brush)FindResource(key);

    private UIElement Section(string heading, string text)
    {
        var panel = new C.StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        panel.Children.Add(new C.TextBlock { Text = heading, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ink2 });
        panel.Children.Add(new C.TextBlock { Text = text, FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0), LineHeight = 20 });
        return panel;
    }

    private static C.Button Action(string text, RoutedEventHandler onClick)
    {
        var button = new C.Button { Content = text, Padding = new Thickness(14, 6, 14, 6), HorizontalAlignment = System.Windows.HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 10) };
        button.Click += onClick;
        return button;
    }

    /// <summary>A plain table: text in the system inks, right-aligned numbers, hairline rules.</summary>
    private UIElement Table(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows, int highlightRow = -1)
    {
        var grid = new C.Grid { Margin = new Thickness(0, 0, 0, 12), HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
        for (var c = 0; c < headers.Count; c++) grid.ColumnDefinitions.Add(new C.ColumnDefinition { Width = GridLength.Auto });
        void Row(IReadOnlyList<string> cells, int r, bool header, bool highlight)
        {
            grid.RowDefinitions.Add(new C.RowDefinition());
            for (var c = 0; c < cells.Count; c++)
            {
                var cell = new C.Border
                {
                    BorderBrush = Res("Grid"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(c == 0 ? 0 : 14, 5, 4, 5),
                    Child = new C.TextBlock
                    {
                        Text = cells[c], FontSize = 12.5, TextAlignment = c == 0 ? TextAlignment.Left : TextAlignment.Right,
                        Foreground = header ? Ink2 : Res("Ink"), FontWeight = highlight ? FontWeights.SemiBold : FontWeights.Normal,
                    },
                };
                C.Grid.SetRow(cell, r); C.Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }
        Row(headers, 0, true, false);
        var index = 0;
        foreach (var row in rows) { Row(row, index + 1, false, index == highlightRow); index++; }
        return grid;
    }

    private C.TextBlock Note(string text) =>
        new() { Text = text, FontSize = 12, Foreground = Ink2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };

    // ---------- CPU scheduling ----------

    private UIElement SchedulingEvidence()
    {
        var workloads = new (string Name, IReadOnlyList<TransferJob> Jobs)[]
        {
            ("File transfers (video, photos, an urgent document)", Workloads.FileTransfers),
            ("Workload A from Labs 5 and 6", Workloads.LabA),
            ("Workload B from Labs 5 and 6 (has idle time)", Workloads.LabB),
        };
        (string Name, Func<int, ISchedulingPolicy> Make)[] algorithms =
        [
            ("FCFS", _ => new FirstComeFirstServed()),
            ("SJF", _ => new ShortestJobFirst()),
            ("SRTF", _ => new ShortestRemainingTimeFirst()),
            ("Priority", _ => new PriorityWithAgeing(double.PositiveInfinity, preemptive: false)),
            ("Priority with ageing (the product's default)", _ => new PriorityWithAgeing(2)),
            ("Round Robin", q => new RoundRobin(q)),
            ("LJF", _ => new LongestJobFirst()),
            ("LRTF", _ => new LongestRemainingTimeFirst()),
        ];

        var workloadBox = new C.ComboBox { Width = 330, ItemsSource = workloads.Select(w => w.Name).ToList(), SelectedIndex = 0 };
        var algorithmBox = new C.ComboBox { Width = 290, ItemsSource = algorithms.Select(a => a.Name).ToList(), SelectedIndex = 0, Margin = new Thickness(10, 0, 0, 0) };
        var quantumBox = new C.ComboBox { Width = 60, ItemsSource = Enumerable.Range(1, 10).ToList(), SelectedIndex = 2, Margin = new Thickness(6, 0, 0, 0) };
        var quantumLabel = new C.TextBlock { Text = "Time quantum", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Foreground = Ink2 };
        var pickers = new C.WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        pickers.Children.Add(workloadBox); pickers.Children.Add(algorithmBox); pickers.Children.Add(quantumLabel); pickers.Children.Add(quantumBox);

        var output = new C.StackPanel();
        var root = new C.StackPanel();
        root.Children.Add(pickers);
        root.Children.Add(output);

        void Render()
        {
            var jobs = workloads[workloadBox.SelectedIndex].Jobs;
            var quantum = (int)quantumBox.SelectedItem;
            var chosen = algorithms[algorithmBox.SelectedIndex];
            quantumBox.IsEnabled = chosen.Name == "Round Robin";
            var run = ReplaySimulator.RunTimeUnits(jobs, chosen.Make(quantum));
            output.Children.Clear();

            output.Children.Add(new C.TextBlock { Text = "Gantt Chart", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ink2, Margin = new Thickness(0, 0, 0, 4) });
            output.Children.Add(Gantt(run, jobs));

            var starts = run.Gantt.GroupBy(b => b.Job.Id).ToDictionary(g => g.Key, g => g.First().Start);
            output.Children.Add(Table(["Process", "AT", "BT", "Priority", "Start", "CT", "TAT", "WT", "RT"],
                run.Jobs.Select(j => (IReadOnlyList<string>)
                [
                    j.Job.Name, $"{j.Job.Arrival:0}", $"{j.Job.SizeBytes}", $"{-j.Job.Priority}", $"{starts.GetValueOrDefault(j.Job.Id):0}",
                    $"{j.Job.Arrival + j.Turnaround:0}", $"{j.Turnaround:0}", $"{j.Waiting:0}", $"{j.Response:0}",
                ])));

            output.Children.Add(Note(
                $"Average Waiting Time {run.MeanWaiting:0.00}   Average Turnaround Time {run.MeanTurnaround:0.00}   Average Response Time {run.MeanResponse:0.00}   " +
                $"Context Switches {run.ContextSwitches}   CPU Utilization {run.Utilization:P2}   Throughput {run.Throughput:0.00} per time unit"));

            output.Children.Add(new C.TextBlock { Text = "Comparison table: every algorithm on this workload", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ink2, Margin = new Thickness(0, 6, 0, 2) });
            var all = algorithms.Select(a => (a.Name, Run: ReplaySimulator.RunTimeUnits(jobs, a.Make(quantum)))).ToList();
            output.Children.Add(Table(["Algorithm", "Avg WT", "Avg TAT", "Avg RT", "Max WT", "Context switches"],
                all.Select(a => (IReadOnlyList<string>)
                [
                    a.Name == "Round Robin" ? $"Round Robin (quantum {quantum})" : a.Name,
                    $"{a.Run.MeanWaiting:0.00}", $"{a.Run.MeanTurnaround:0.00}", $"{a.Run.MeanResponse:0.00}", $"{a.Run.MaxWaiting:0}", $"{a.Run.ContextSwitches}",
                ]), highlightRow: algorithmBox.SelectedIndex));
            output.Children.Add(Note(
                "TAT = CT − AT.  WT = TAT − BT.  RT = first start − AT.  Priority: 1 is the most urgent, as in the lab. " +
                "These figures are computed by the same scheduler that orders real file transfers; the automated tests check it against the results in Labs 5 and 6."));
        }

        workloadBox.SelectionChanged += (_, _) => Render();
        algorithmBox.SelectionChanged += (_, _) => Render();
        quantumBox.SelectionChanged += (_, _) => Render();
        Render();
        return root;
    }

    /// <summary>One bar, one block per run of a process, named on the block, with the time under each boundary. Gaps are idle time.</summary>
    private UIElement Gantt(RunSummary run, IReadOnlyList<TransferJob> jobs)
    {
        const double width = 720, height = 34;
        var order = jobs.Select(j => j.Id).ToList();
        var canvas = new C.Canvas { Width = width, Height = height + 22, HorizontalAlignment = System.Windows.HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6) };
        var scale = run.Makespan <= 0 ? 0 : width / run.Makespan;

        var lastTickX = -100.0;
        void Tick(double time)
        {
            if (time * scale - lastTickX < 18) return; // too close to the previous label to read
            lastTickX = time * scale;
            var label = new C.TextBlock { Text = $"{time:0}", FontSize = 11, Foreground = Ink2 };
            C.Canvas.SetLeft(label, Math.Max(0, Math.Min(width - 16, time * scale - 4)));
            C.Canvas.SetTop(label, height + 3);
            canvas.Children.Add(label);
        }

        var previousEnd = 0.0;
        foreach (var block in run.Gantt)
        {
            if (block.Start - previousEnd > 1e-9)
            {
                var idle = new C.TextBlock { Text = "idle", FontSize = 11, Foreground = Ink2, Width = (block.Start - previousEnd) * scale, TextAlignment = TextAlignment.Center };
                C.Canvas.SetLeft(idle, previousEnd * scale); C.Canvas.SetTop(idle, 9);
                canvas.Children.Add(idle);
            }
            var series = order.IndexOf(block.Job.Id);
            var w = Math.Max(1, (block.End - block.Start) * scale - 2); // 2 px of surface between neighbouring blocks
            var rectangle = new C.Border
            {
                Width = w, Height = height, CornerRadius = new CornerRadius(4), Background = Theme.Series(this, series),
                ToolTip = $"{block.Job.Name}: {block.Start:0} to {block.End:0} ({block.End - block.Start:0} time units)",
                // A name is printed only where the whole of it fits; the legend and the tooltip name the rest.
                Child = w >= block.Job.Name.Length * 6.6 + 10 ? new C.TextBlock
                {
                    Text = block.Job.Name, FontSize = 11.5, Foreground = Theme.InkOn(series),
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                } : null,
            };
            C.Canvas.SetLeft(rectangle, block.Start * scale);
            canvas.Children.Add(rectangle);
            Tick(block.Start);
            previousEnd = block.End;
        }
        Tick(run.Makespan);

        var legend = new C.WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        for (var i = 0; i < jobs.Count; i++)
        {
            legend.Children.Add(new C.Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = Theme.Series(this, i), VerticalAlignment = VerticalAlignment.Center });
            legend.Children.Add(new C.TextBlock { Text = jobs[i].Name, FontSize = 12, Margin = new Thickness(5, 0, 14, 0) });
        }
        var panel = new C.StackPanel();
        panel.Children.Add(canvas);
        panel.Children.Add(legend);
        return panel;
    }

    // ---------- processes ----------

    private UIElement ProcessEvidence()
    {
        var holder = new C.StackPanel();
        var table = new C.ContentControl();
        void Refresh()
        {
            if (_supervisor is null) { table.Content = Note("The supervisor is not running (engine files missing)."); return; }
            var children = new List<SupervisedProcess>();
            if (_supervisor.AdbServer is { } adb) children.Add(adb);
            children.AddRange(_supervisor.Engines);
            var rows = new List<IReadOnlyList<string>> { new[] { "PhoneFusion (parent)", $"{Environment.ProcessId}", "–", "Running", "–", "–" } };
            rows.AddRange(children.Select(c => (IReadOnlyList<string>)
            [
                "   " + c.Name, c.ProcessId?.ToString() ?? "–", $"{Environment.ProcessId}", c.State.ToString(), $"{c.RestartCount}", c.LastExitCode?.ToString() ?? "–",
            ]));
            table.Content = Table(["Process", "PID", "PPID", "State", "Restarts", "Last exit status"], rows);
        }
        holder.Children.Add(Action("End the mirroring engine now (the supervisor should bring it back)", (_, _) =>
        {
            var engine = _supervisor?.Engines.FirstOrDefault(e => e.Name == "mirror");
            if (engine is null) System.Windows.MessageBox.Show(this, "Open the phone window first, then try again.", "PhoneFusion");
            else engine.KillCurrent();
        }));
        holder.Children.Add(table);
        holder.Children.Add(Note("Live, refreshed every second. Each child was created by PhoneFusion, so its PPID is PhoneFusion's PID. " +
                                 "Kill a child and watch its PID change, its restart count rise and its last exit status fill in. " +
                                 "Close PhoneFusion and every child is ended by the kernel: none can become an orphan."));
        Refresh();
        _onTick = Refresh;
        return holder;
    }

    // ---------- race condition ----------

    private UIElement RaceEvidence()
    {
        var holder = new C.StackPanel();
        var result = new C.ContentControl();
        holder.Children.Add(Action("Run: 4 threads, 1,000,000 increments each", async (sender, _) =>
        {
            var button = (C.Button)sender; button.IsEnabled = false;
            var (without, with) = await Task.Run(() => (Demos.SharedCounter(false), Demos.SharedCounter(true)));
            result.Content = Table(["", "Expected Value", "Actual Value", "Lost Updates", "Time (ms)"],
            [
                ["Without Mutex", $"{without.Expected:N0}", $"{without.Actual:N0}", $"{without.LostUpdates:N0}", $"{without.Milliseconds:0}"],
                ["With Mutex", $"{with.Expected:N0}", $"{with.Actual:N0}", $"{with.LostUpdates:N0}", $"{with.Milliseconds:0}"],
            ]);
            button.IsEnabled = true;
        }));
        holder.Children.Add(result);
        holder.Children.Add(Note("Run it more than once: the unprotected result changes every time, because it depends on how the threads happen to interleave. " +
                                 "The protected run is always exact and takes longer: that difference is the cost of synchronisation."));
        return holder;
    }

    // ---------- bounded buffer ----------

    private UIElement BufferEvidence()
    {
        var holder = new C.StackPanel();
        var result = new C.ContentControl();
        holder.Children.Add(Action("Run: fast reader, slow sender, buffer of 3", async (sender, _) =>
        {
            var button = (C.Button)sender; button.IsEnabled = false;
            var (monitor, semaphore) = await Task.Run(() => (Demos.ProducerConsumer(false), Demos.ProducerConsumer(true)));
            result.Content = Table(["Buffer built from", "Chunks delivered", "Buffer capacity", "Buffers in the pool", "Most in use at once", "Times the reader waited"],
            [
                ["Monitor (mutex + condition variable)", $"{monitor.Chunks}", $"{monitor.BufferCapacity}", $"{monitor.PoolSize}", $"{monitor.PeakBuffersInUse}", $"{monitor.ProducerWaits}"],
                ["Two semaphores + mutex", $"{semaphore.Chunks}", $"{semaphore.BufferCapacity}", $"{semaphore.PoolSize}", $"{semaphore.PeakBuffersInUse}", $"{semaphore.ProducerWaits}"],
            ]);
            button.IsEnabled = true;
        }));
        holder.Children.Add(result);
        holder.Children.Add(Note("All 150 chunks arrive, yet memory in use never passes the size of the pool, because the reader was made to wait. " +
                                 "Both constructions give the same behaviour; the project implements both to show they are equivalent."));
        return holder;
    }

    // ---------- deadlock ----------

    private UIElement DeadlockEvidence()
    {
        var holder = new C.StackPanel();
        var output = new C.TextBlock { FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        holder.Children.Add(Action("Run: two threads, two locks, opposite order", async (sender, _) =>
        {
            var button = (C.Button)sender; button.IsEnabled = false;
            var (detected, prevented) = await Task.Run(() => (Demos.OppositeLockOrder(false), Demos.OppositeLockOrder(true)));
            output.Text = "Lock ordering OFF: detection and recovery\n  " + string.Join("\n  ", detected) +
                          "\n\nLock ordering ON: prevention\n  " + string.Join("\n  ", prevented);
            button.IsEnabled = true;
        }));
        holder.Children.Add(output);
        holder.Children.Add(Note("First run: the circular wait really forms; the lock manager finds the cycle in its wait-for graph, picks a victim, and the other thread finishes. " +
                                 "Second run: the fixed lock order refuses the out-of-order request, so circular wait can never occur."));
        return holder;
    }

    // ---------- memory ----------

    private UIElement MemoryEvidence()
    {
        var holder = new C.StackPanel();
        var (sizes, rows) = Demos.CacheComparison();
        holder.Children.Add(new C.TextBlock { Text = "Hit ratio by cache size (blocks)", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ink2, Margin = new Thickness(0, 0, 0, 2) });
        holder.Children.Add(Table(["Replacement policy", .. sizes.Select(s => s.ToString())],
            rows.Select(r => (IReadOnlyList<string>)[r.Policy, .. r.HitRatios.Select(h => $"{h:P1}")])));
        holder.Children.Add(Note("A simulated browsing pattern (a few popular blocks, many rare ones, with cold sequential scans), replayed through the cache's real policy code. " +
                                 "Optimal needs to know the future and is shown only as the limit. The pattern is synthetic until the phone drive exists to record real ones."));
        var pool = new C.ContentControl();
        holder.Children.Add(Action("Run: 2,000 chunks of 1 MB, new buffer each time against a pool of 8", async (sender, _) =>
        {
            var button = (C.Button)sender; button.IsEnabled = false;
            var (fresh, pooled) = await Task.Run(() =>
            {
                (double Mb, int Collections, double Ms) Measure(Action body)
                {
                    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                    var allocated = GC.GetTotalAllocatedBytes(true); var gen2 = GC.CollectionCount(2);
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    body();
                    return ((GC.GetTotalAllocatedBytes(true) - allocated) / 1e6, GC.CollectionCount(2) - gen2, watch.Elapsed.TotalMilliseconds);
                }
                var a = Measure(() => { for (var i = 0; i < 2000; i++) { var b = new byte[1 << 20]; b[i] = 1; } });
                var p = new PhoneFusion.Transfer.Memory.BufferPool(8, 1 << 20);
                var c = Measure(() => { for (var i = 0; i < 2000; i++) { using var b = p.Rent(); b.Array[i] = 1; } });
                return (a, c);
            });
            pool.Content = Table(["Strategy", "Memory allocated (MB)", "Full garbage collections", "Time (ms)"],
            [
                ["New buffer per chunk", $"{fresh.Mb:N0}", $"{fresh.Collections}", $"{fresh.Ms:N0}"],
                ["Fixed pool of 8 buffers", $"{pooled.Mb:N1}", $"{pooled.Collections}", $"{pooled.Ms:N0}"],
            ]);
            button.IsEnabled = true;
        }));
        holder.Children.Add(pool);
        return holder;
    }

    // ---------- protection ----------

    private UIElement ProtectionEvidence()
    {
        var holder = new C.StackPanel();
        holder.Children.Add(Table(["What is read", "An ordinary app", "PhoneFusion's agent (shell user)"],
        [
            ["Per-core processor time (/proc/stat)", "Denied since Android 8", "Allowed"],
            ["Other processes' state and priority (/proc/<pid>/stat)", "Denied since Android 7", "Allowed"],
            ["Memory totals (/proc/meminfo)", "Allowed", "Allowed"],
            ["Pressure stall figures (/proc/pressure)", "Denied", "Denied on the test phone"],
            ["Injecting touches into another app", "Denied", "Allowed (the mirroring engine)"],
        ]));
        holder.Children.Add(Note("The first two rows are why the agent exists. The fourth row was found by running it: on the Motorola test phone even the shell user is refused, " +
                                 "so the live dashboard shows 'not allowed' for pressure. Open the PhoneFusion app on the phone and press its button to watch an ordinary app being refused."));
        return holder;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
    }
}
