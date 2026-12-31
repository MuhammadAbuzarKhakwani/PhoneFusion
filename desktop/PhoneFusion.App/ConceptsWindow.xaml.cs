using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using PhoneFusion.Core.Concepts;
using PhoneFusion.Core.Native;
using PhoneFusion.Core.Supervision;
using PhoneFusion.Transfer;
using PhoneFusion.Transfer.Scheduling;
using Brush = System.Windows.Media.Brush;
using C = System.Windows.Controls;

namespace PhoneFusion.App;

/// <summary>
/// Shows which operating-system concepts PhoneFusion uses, and how far each one reaches.
///
/// Every page is told in the same order: the problem, the concept, what PhoneFusion does about it,
/// where that code is, the evidence, and the lab it matches. The text comes from
/// <see cref="OsCatalogue"/>; this class only adds the evidence.
///
/// The rule for evidence: a block is headed "Live" only if its figures are read from the running
/// product at that moment. Since files can be sent to the phone, the scheduler, the bounded buffers,
/// the buffer pool and the lock manager carry real data, and their pages show it; the same pages keep
/// the lab's own tables as a replay, headed so. The block cache is still reached by nothing in the
/// running app and is shown only as a replay. The moving pictures are in <see cref="OsLiveWindow"/>;
/// these pages are the written record behind them.
/// </summary>
public partial class ConceptsWindow : Window
{
    public sealed record Entry(string Id, string Title, string Sub);

    private const string Overview = "overview";

    private OsLive _live;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(1) };
    private Action? _onTick;

    public ConceptsWindow(SessionSupervisor? supervisor) : this(OsLive.From(supervisor)) { }

    public ConceptsWindow(OsLive live)
    {
        Theme.Apply(this);
        InitializeComponent();
        _live = live;
        _refresh.Tick += (_, _) => _onTick?.Invoke();
        // Asked of the content, not the window, so the timer also stops when this is a hidden page of the main window.
        Root = (FrameworkElement)Content;
        Root.IsVisibleChanged += (_, e) => { if ((bool)e.NewValue) _refresh.Start(); else _refresh.Stop(); };

        var entries = new List<Entry> { new(Overview, "Overview: every lab, and where it appears", "Start here") };
        entries.AddRange(OsCatalogue.All.Select(c => new Entry(c.Id, c.Title, $"{c.StatusLabel} · {c.LabLabel}")));
        ConceptList.ItemsSource = entries;
        ShowPreviewNotice();
        ConceptList.SelectedIndex = 0;
    }

    /// <summary>Everything the window shows, so the main window can show it as a page.</summary>
    public FrameworkElement Root { get; }

    /// <summary>Gives the window fuller sources once the app has them (the link, the agent's samples). Redraws the open page.</summary>
    public void Use(OsLive live)
    {
        if (ReferenceEquals(_live, live)) return;
        _live = live;
        ShowPreviewNotice();
        OnConceptChosen(this, null);
    }

    /// <summary>Opens the page for one concept; used by the links on the dashboard.</summary>
    public void ShowConcept(string id)
    {
        var entry = ((List<Entry>)ConceptList.ItemsSource).FirstOrDefault(e => e.Id == id);
        if (entry is not null) ConceptList.SelectedItem = entry;
    }

    private void ShowPreviewNotice()
    {
        PreviewBanner.Visibility = _live.PreviewNotice is null ? Visibility.Collapsed : Visibility.Visible;
        PreviewText.Text = _live.PreviewNotice ?? "";
    }

    // ---------- page layout ----------

    private void OnConceptChosen(object sender, C.SelectionChangedEventArgs? e)
    {
        if (ConceptList.SelectedItem is not Entry entry) return;
        _onTick = null;
        Body.Children.Clear();
        if (entry.Id == Overview) { BuildOverview(); return; }

        var c = OsCatalogue.Find(entry.Id);
        Body.Children.Add(new C.TextBlock { Text = c.Title, FontSize = 22, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        Body.Children.Add(StatusLine(c));
        Body.Children.Add(Section("The problem", c.Problem));
        Body.Children.Add(Section("The operating-system concept", c.Idea));
        Body.Children.Add(Section(c.Status == ConceptStatus.Live ? "What PhoneFusion does" : "What has been built, and how far it reaches", c.Solution));
        Body.Children.Add(FilesSection(c.Files));
        Body.Children.Add(new C.TextBlock { Text = "Evidence", FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
        Body.Children.Add(EvidenceFor(c.Id));
        Body.Children.Add(Section("The lab it matches: " + c.LabLabel, c.LabNote, top: 8));
    }

    private Brush Ink2 => (Brush)FindResource("Ink2");
    private Brush Res(string key) => (Brush)FindResource(key);

    private UIElement StatusLine(OsConcept c)
    {
        var text = c.Status == ConceptStatus.Live
            ? "In use now: the running app depends on this."
            : "Replay only: written and tested, but nothing in the running app calls it.";
        var row = new C.StackPanel { Orientation = C.Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 14) };
        row.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 9, Height = 9, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 7, 0),
            Fill = c.Status == ConceptStatus.Live ? Res("Good") : System.Windows.Media.Brushes.Transparent,
            Stroke = c.Status == ConceptStatus.Live ? null : Ink2, StrokeThickness = 1.5,
        });
        row.Children.Add(new C.TextBlock { Text = text, FontSize = 12.5 });
        row.Children.Add(new C.TextBlock { Text = "   " + c.LabLabel, FontSize = 12.5, Foreground = Ink2 });
        return row;
    }

    private UIElement Section(string heading, string text, double top = 0)
    {
        var panel = new C.StackPanel { Margin = new Thickness(0, top, 0, 10) };
        panel.Children.Add(new C.TextBlock { Text = heading, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ink2 });
        panel.Children.Add(new C.TextBlock { Text = text, FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0), LineHeight = 20 });
        return panel;
    }

    private UIElement FilesSection(IReadOnlyList<string> files)
    {
        var panel = new C.StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        panel.Children.Add(new C.TextBlock { Text = "Where it is in the code", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ink2 });
        panel.Children.Add(new C.TextBlock
        {
            Text = string.Join("\n", files), FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 12.5,
            Margin = new Thickness(0, 3, 0, 0), LineHeight = 18, TextWrapping = TextWrapping.Wrap,
        });
        return panel;
    }

    private static C.Button Action(string text, RoutedEventHandler onClick)
    {
        var button = new C.Button { Content = text, Padding = new Thickness(14, 6, 14, 6), HorizontalAlignment = System.Windows.HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 10) };
        button.Click += onClick;
        return button;
    }

    private UIElement Table(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows, int highlightRow = -1, int leftColumns = 1, double wrapWidth = 0, IReadOnlyList<double>? wrapWidths = null) =>
        OsViews.Table(this, headers, rows, highlightRow, leftColumns, wrapWidth, wrapWidths);
    private C.TextBlock Note(string text) => OsViews.Note(this, text);
    private C.TextBlock Line(string text) => OsViews.Line(this, text);
    private UIElement Kind(EvidenceKind kind, string what) => OsViews.KindHeader(this, kind, what);

    private UIElement EvidenceFor(string id) => id switch
    {
        "processes" => ProcessEvidence(),
        "pipes" => PipeEvidence(),
        "threads" => ThreadEvidence(),
        "locks" => LockEvidence(),
        "liveness" => LivenessEvidence(),
        "kernel" => KernelEvidence(),
        "phone-scheduler" => PhoneSchedulerEvidence(),
        "transfer-scheduler" => Both(SchedulingLive(), SchedulingReplay()),
        "bounded-buffer" => Both(BufferLive(), BufferReplay()),
        "deadlock" => Both(DeadlockLive(), DeadlockReplay()),
        "memory" => Both(PoolLive(), PoolDemonstration()),
        "cache" => CacheReplay(),
        _ => Note("No evidence has been written for this entry."),
    };

    private static UIElement Both(UIElement first, UIElement second)
    {
        var panel = new C.StackPanel();
        panel.Children.Add(first);
        panel.Children.Add(second);
        return panel;
    }

    /// <summary>A button that opens one of the live views, where the same thing is drawn as it happens.</summary>
    private UIElement LiveViewLink(string tab, string text) =>
        _live.OpenLiveView is { } open ? Action(text, (_, _) => open(tab)) : new C.StackPanel();

    private static string Sec(double? s) => s is null ? "–" : $"{s:0.00} s";

    // ---------- file sending: the live halves of four pages ----------

    private UIElement SchedulingLive()
    {
        var holder = new C.StackPanel();
        holder.Children.Add(Kind(EvidenceKind.Live, "files sent to the phone in this run, measured"));
        holder.Children.Add(Refreshing(() =>
        {
            if (_live.Send() is not { } engine) return Note("Files cannot be sent in this run (no supervisor).");
            var s = engine.Snapshot();
            if (s.Items.Count == 0) return Note($"No file has been sent yet in this run. Policy in use: {s.PolicyName}. Open the live view and add two or three files.");
            var panel = new C.StackPanel();
            panel.Children.Add(Table(["File", "Size", "State", "Response", "Waiting", "Turnaround", "Pre-empted", "Check"],
                s.Items.Select(i => (IReadOnlyList<string>)[i.Name, Figures.Bytes(i.Size), i.State.ToString(), Sec(i.Response), Sec(i.WaitingAt(s.Now)), Sec(i.Turnaround), $"{i.Preemptions}", i.HashMatched switch { true => "SHA-256 matches", false => "differs", _ => "–" }])));
            var d = s.Delivered;
            if (d.Count > 0) panel.Children.Add(Line($"Policy {s.PolicyName}. Over {d.Count} delivered: average waiting {Sec(d.Average(i => i.Waiting!.Value))}, average turnaround {Sec(d.Average(i => i.Turnaround!.Value))}, context switches {s.ContextSwitches}, pre-emptions {s.Preemptions}."));
            return panel;
        }));
        holder.Children.Add(LiveViewLink("scheduling", "Open the live Gantt chart and the policy comparison"));
        return holder;
    }

    private UIElement BufferLive()
    {
        var holder = new C.StackPanel();
        holder.Children.Add(Kind(EvidenceKind.Live, "the stage buffers of every file sent in this run"));
        holder.Children.Add(Refreshing(() =>
        {
            if (_live.Send() is not { } engine) return Note("Files cannot be sent in this run (no supervisor).");
            var s = engine.Snapshot(); var b = s.Buffers;
            if (b.Puts == 0) return Note("No file has been sent yet in this run, so no buffer has been created.");
            return Table(["Bounded buffers (two chunks each, two per file)", ""],
            [
                ["Built from", s.SemaphoreBuffers ? "two semaphores and a mutex" : "a monitor (mutex and condition variable)"],
                ["Chunks put in / taken out", $"{b.Puts:N0} / {b.Takes:N0}"],
                ["Times a producer found a buffer full and blocked", $"{b.ProducerWaits:N0}"],
                ["Times a consumer found a buffer empty and blocked", $"{b.ConsumerWaits:N0}"],
                ["Files in progress now, chunks waiting in their buffers", $"{s.Open.Count}, {s.Open.Sum(o => o.ReadToHash + o.HashToSend)}"],
            ], leftColumns: 1);
        }));
        holder.Children.Add(LiveViewLink("parallel", "Watch the buffers fill and the reader block"));
        return holder;
    }

    private UIElement DeadlockLive()
    {
        var holder = new C.StackPanel();
        holder.Children.Add(Kind(EvidenceKind.Live, "the transfer path's two ranked locks"));
        holder.Children.Add(Refreshing(() =>
        {
            if (_live.Send() is not { } engine) return Note("Files cannot be sent in this run (no supervisor).");
            var graph = engine.Locks.Snapshot();
            var panel = new C.StackPanel();
            panel.Children.Add(Table(["Lock", "Rank", "Times taken", "Times a thread had to wait"],
                graph.Locks.Select(l => (IReadOnlyList<string>)[l.Name, $"{l.Rank}", $"{l.Acquisitions:N0}", $"{l.Contended:N0}"])));
            panel.Children.Add(Line($"Requests refused for breaking rank order: {engine.Locks.OrderRefusals}. Cycles found in the wait-for graph: {engine.Locks.DeadlocksDetected}. Both are expected to stay at 0: the order rule makes a cycle impossible."));
            return panel;
        }));
        holder.Children.Add(LiveViewLink("deadlock", "Open the wait-for graph and provoke a deadlock"));
        return holder;
    }

    private UIElement PoolLive()
    {
        var holder = new C.StackPanel();
        holder.Children.Add(Kind(EvidenceKind.Live, "the pool that every chunk sent in this run came from"));
        holder.Children.Add(Refreshing(() =>
        {
            if (_live.Send() is not { } engine) return Note("Files cannot be sent in this run (no supervisor).");
            var pool = engine.Snapshot().Pool;
            return Table(["Buffer pool", ""],
            [
                ["Blocks, created once", $"{pool.Buffers} × {Figures.Bytes(pool.BufferBytes)} = {Figures.Bytes((long)pool.Buffers * pool.BufferBytes)}"],
                ["Rented and returned", $"{pool.Rents:N0} times ({Figures.Bytes(pool.Rents * pool.BufferBytes)} carried)"],
                ["In use now / most at once", $"{pool.InUse} / {pool.Peak}"],
                ["Rents that had to wait for a free block", $"{pool.Waits:N0}"],
            ], leftColumns: 1);
        }));
        holder.Children.Add(LiveViewLink("parallel", "See the pool's blocks in use while a file is sent"));
        return holder;
    }

    /// <summary>A part of a page that is rebuilt every second while the page is open.</summary>
    private C.ContentControl Refreshing(Func<UIElement> build)
    {
        var holder = new C.ContentControl { Content = build() };
        var previous = _onTick;
        _onTick = () => { previous?.Invoke(); holder.Content = build(); };
        return holder;
    }

    // ---------- overview ----------

    private void BuildOverview()
    {
        Body.Children.Add(new C.TextBlock { Text = "Operating-system concepts in PhoneFusion", FontSize = 22, FontWeight = FontWeights.SemiBold });
        Body.Children.Add(new C.TextBlock
        {
            Text = "PhoneFusion shows an Android phone in a window on a Windows laptop. To do that it runs other programs, talks to them through pipes, " +
                   "shares work between threads and reads the phone's kernel. This window lists the operating-system concepts involved and says, for each, " +
                   "how far it reaches into the app as it runs today.",
            FontSize = 13.5, TextWrapping = TextWrapping.Wrap, LineHeight = 20, Margin = new Thickness(0, 6, 0, 12),
        });

        var live = OsCatalogue.All.Count(c => c.Status == ConceptStatus.Live);
        var replay = OsCatalogue.All.Count(c => c.Status == ConceptStatus.ReplayOnly);
        Body.Children.Add(Section("How to read the status",
            $"In use now ({live} concepts): the running app depends on it, and its page shows figures read from this run.\n" +
            $"Replay only ({replay} {(replay == 1 ? "concept" : "concepts")}): the code is written and tested, but belongs to a feature that does not exist yet. Its page runs that code on prepared input and says so above every table.\n" +
            "Not used: a course topic PhoneFusion has no use for. It is listed so that nobody has to wonder."));

        Body.Children.Add(LiveViewLink("scheduling", "Open the live views: scheduling, threads and buffers, deadlock, processes"));
        Body.Children.Add(new C.TextBlock { Text = "Lab by lab", FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 6) });
        Body.Children.Add(Table(["Lab", "Topic", "Status", "In PhoneFusion"],
            OsCatalogue.Labs.Select(r => (IReadOnlyList<string>)
            [
                OsCatalogue.LabLabel(r.Labs).Replace("Labs ", "").Replace("Lab ", ""), r.Topic, OsCatalogue.StatusLabel(r.Status), r.InPhoneFusion,
            ]), leftColumns: 4, wrapWidths: [0, 215, 0, 330]));
        Body.Children.Add(Note("Choose a concept on the left for its problem, its code and its evidence. " +
                               "The phone's own figures (processor, memory, processes) are on the dashboard, which links back to these pages."));
    }

    // ---------- processes ----------

    private UIElement ProcessEvidence()
    {
        var holder = new C.StackPanel();
        holder.Children.Add(Kind(EvidenceKind.Live, "refreshed every second"));
        holder.Children.Add(Refreshing(() =>
        {
            var panel = new C.StackPanel();
            var children = _live.Children();
            panel.Children.Add(OsViews.ChildrenTable(this, children, withPipes: false));
            if (children.Count == 0) panel.Children.Add(Note("No child is running: the engine files were not found, so the supervisor did not start."));
            panel.Children.Add(Line(OsViews.JobText(_live.Job())));
            if (_live.AdbCommands() is { } adb)
                panel.Children.Add(Line($"Short ADB commands (each one a child process created, waited for and collected): {adb.Run:N0} run, {adb.TimedOut:N0} ended for passing their time limit."));
            if (_live.Journal is { } journal)
            {
                panel.Children.Add(Line($"Supervised children this run: {journal.Starts} started, {journal.UnexpectedExits} ended unexpectedly, {journal.Restarts} restarts scheduled, " +
                                        $"{journal.StoppedByParent} ended by PhoneFusion on purpose, {journal.GaveUp} given up on."));
                var recent = journal.Recent.Reverse().Take(10).ToList();
                if (recent.Count > 0)
                {
                    panel.Children.Add(new C.TextBlock { Text = "Latest events, newest first", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ink2, Margin = new Thickness(0, 4, 0, 2) });
                    panel.Children.Add(Table(["Time", "Process", "What happened"],
                        recent.Select(ev => (IReadOnlyList<string>)[ev.At.ToString("HH:mm:ss"), ev.Name, ev.Describe()]), leftColumns: 3));
                }
            }
            return panel;
        }));
        holder.Children.Add(LiveViewLink("processes", "End a child and time the recovery; change a priority class"));
        holder.Children.Add(Note("Each child was created by PhoneFusion, so its parent PID is PhoneFusion's PID. End a child and its PID changes, its restart count rises and its exit code appears, " +
                                 "with the event listed above. The job's count is larger than this table because it includes every short ADB command, the helpers the engine starts itself and the console hosts Windows adds; " +
                                 "they are in the job too, which is why closing PhoneFusion leaves none of them behind."));
        return holder;
    }

    // ---------- pipes ----------

    private readonly Dictionary<string, (long Out, long In, long At)> _pipeBefore = [];

    private UIElement PipeEvidence()
    {
        _pipeBefore.Clear();
        var holder = new C.StackPanel();
        holder.Children.Add(Kind(EvidenceKind.Live, "bytes counted where PhoneFusion reads and writes each pipe"));
        holder.Children.Add(Refreshing(() =>
        {
            var children = _live.Children();
            if (children.Count == 0) return Note("No child is running, so there are no pipes to show.");
            var now = Environment.TickCount64;
            var rows = new List<IReadOnlyList<string>>();
            foreach (var c in children)
            {
                long read = c.OutputBytes, written = c.InputBytes;
                string inRate = "–", outRate = "–";
                if (_pipeBefore.TryGetValue(c.Name, out var before) && now > before.At)
                {
                    var seconds = (now - before.At) / 1000.0;
                    inRate = Figures.Bytes((long)((read - before.Out) / seconds)) + "/s";
                    outRate = Figures.Bytes((long)((written - before.In) / seconds)) + "/s";
                }
                _pipeBefore[c.Name] = (read, written, now);
                var hasInput = c.HasInputPipe || written > 0;
                rows.Add([c.Name, PipeUse(c.Name), Figures.Bytes(read), inRate, hasInput ? Figures.Bytes(written) : "no pipe", hasInput ? outRate : "–"]);
            }
            return Table(["Child", "What its pipes carry", "Read from child", "now", "Written to child", "now"], rows, leftColumns: 2);
        }));
        holder.Children.Add(Note("Totals since PhoneFusion started, over every restart of that child. 'Read from child' is its standard output and error, merged into one pipe. " +
                                 "'Written to child' is its standard input, which only the touch injector and the call agent have."));
        return holder;
    }

    private static string PipeUse(string name) => name switch
    {
        "adb" => "the ADB server's log lines",
        "mirror" => "the engine's log, with its frame rate each second",
        "camera" => "the engine's log",
        "agent" => "binary samples from the phone's kernel, one a second",
        "touch" => "touch and key commands down; answers and timing replies up",
        "call" => "the caller's voice up (raw sound); the microphone down (Base64 lines)",
        _ => "output lines",
    };

    // ---------- threads ----------

    private UIElement ThreadEvidence()
    {
        var holder = new C.StackPanel();
        holder.Children.Add(Kind(EvidenceKind.Live, "PhoneFusion's own threads, as Windows lists them"));
        holder.Children.Add(Refreshing(() =>
        {
            var panel = new C.StackPanel();
            var threads = ThreadList.Current();
            // PhoneFusion's own threads first, then the runtime's, then the ones nobody named.
            var named = threads
                .GroupBy(t => (Name: t.Name.Length == 0 ? "(not named)" : t.Name, t.Priority))
                .OrderBy(g => ThreadRole(g.Key.Name).Order).ThenBy(g => g.Key.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => (IReadOnlyList<string>)[g.Key.Name, ThreadRole(g.Key.Name).Role, $"{g.Count()}", g.Key.Priority, $"{g.Sum(t => t.CpuTime.TotalSeconds):0.00} s"]);
            panel.Children.Add(Line($"{threads.Count} threads in this process now."));
            panel.Children.Add(Table(["Thread name", "What it does", "Threads", "Priority", "Processor time used"], named, leftColumns: 2, wrapWidths: [0, 300, 0, 0, 0]));

            var running = _live.Children().Count(c => c.ProcessId is not null);
            panel.Children.Add(Line($"Supervised children running: {running}, which accounts for {running * 2} of the long-running threads above. They spend their time blocked in a read or a wait, which is why they have threads of their own."));
            panel.Children.Add(Line(_live.SwipeGestures() is { } gestures
                ? $"Touchpad gestures passed from the hook thread through the queue to the swipe worker this run: {gestures}."
                : "Touchpad swipes are not running in this window's process."));
            if (_live.InCall() is { } inCall)
                panel.Children.Add(Line(inCall
                    ? "A call is being carried now: the microphone thread writes to the call agent's pipe, and the pipe reader fills the playback buffer."
                    : "No call at the moment: the microphone and speaker threads exist only while a call is connected."));
            return panel;
        }));
        holder.Children.Add(Note("'mouse-hook' and 'touchpad-swipe' are the two threads PhoneFusion creates and names for the touchpad. " +
                                 "The priority column is where the scheduling choice shows: those two run above normal so that the pointer never waits behind drawing. Names and priorities are read from Windows, not from PhoneFusion's own records."));
        return holder;
    }

    /// <summary>What a thread is for, by the name Windows reports. Only names whose purpose is certain are described.</summary>
    private static (int Order, string Role) ThreadRole(string name) => name switch
    {
        "mouse-hook" => (0, "the producer: receives every mouse event from Windows, decides and queues"),
        "touchpad-swipe" => (0, "the consumer: takes events from the queue and sends touches to the phone"),
        ".NET Long Running Task" => (1, "two per child process, short ADB commands included: one reads its pipe, one waits for it to exit"),
        ".NET TP Worker" => (2, "shared pool: timers, network replies, heartbeats"),
        "(not named)" => (4, "the user-interface thread, and threads Windows and libraries start"),
        _ => (3, name.StartsWith(".NET", StringComparison.Ordinal) ? "the .NET runtime's own" : ""),
    };

    // ---------- locks ----------

    private UIElement LockEvidence()
    {
        var holder = new C.StackPanel();
        holder.Children.Add(new C.TextBlock { Text = "The locks the running app takes (from the code, not a measurement)", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ink2, Margin = new Thickness(0, 8, 0, 2) });
        holder.Children.Add(Table(["What is protected", "How", "Who would collide"],
        [
            ["The pipe to the touch injector", "lock, one whole line per hold", "swipe worker, unlock key presses, keep-awake pings"],
            ["Frames on the control connection", "semaphore of 1 around each write", "heartbeat loop and the reader's replies"],
            ["Starting an engine process", "semaphore of 1, then 1.2 s spacing", "two windows opened at the same moment"],
            ["Moving the session to another link", "semaphore of 1", "cable and Wi-Fi changes arriving together"],
            ["The Windows Hello prompt", "atomic test-and-set flag", "a click and a swipe both asking to unlock"],
            ["One copy of PhoneFusion per user", "named mutex, shared between processes", "a second PhoneFusion started by mistake"],
        ], leftColumns: 3));
        holder.Children.Add(Kind(EvidenceKind.Live, "the two of them that keep a count or have a state to read"));
        holder.Children.Add(Refreshing(() =>
        {
            var panel = new C.StackPanel();
            if (_live.EngineStartsHeldBack() is { } held)
                panel.Children.Add(Line($"Engine starts made to wait their turn this run: {held}."));
            panel.Children.Add(Line(_live.HoldsSingleInstanceLock()
                ? $"The one-copy mutex is held by this process (PID {Environment.ProcessId}). A second copy started now finds it taken and exits."
                : "The one-copy mutex is not held by this process."));
            return panel;
        }));

        holder.Children.Add(Kind(EvidenceKind.Demonstration, "the experiment from Lab 7, run here"));
        var result = new C.ContentControl();
        holder.Children.Add(Action("Run: 4 threads, 1,000,000 increments each", async (sender, _) =>
        {
            var button = (C.Button)sender; button.IsEnabled = false;
            var (without, with) = await Task.Run(() => (Demos.SharedCounter(false), Demos.SharedCounter(true)));
            result.Content = Table(["", "Expected", "Actual", "Lost updates", "Time (ms)"],
            [
                ["Without a lock", $"{without.Expected:N0}", $"{without.Actual:N0}", $"{without.LostUpdates:N0}", $"{without.Milliseconds:0}"],
                ["With a lock", $"{with.Expected:N0}", $"{with.Actual:N0}", $"{with.LostUpdates:N0}", $"{with.Milliseconds:0}"],
            ]);
            button.IsEnabled = true;
        }));
        holder.Children.Add(result);
        holder.Children.Add(Note("A counter shared by four threads, not anything from the product. Without the lock the result changes on every run, because it depends on how the threads interleave. " +
                                 "With it the result is exact and the run takes longer: that difference is what mutual exclusion costs."));
        return holder;
    }

    // ---------- liveness ----------

    private UIElement LivenessEvidence()
    {
        var holder = new C.StackPanel();
        holder.Children.Add(Kind(EvidenceKind.Live, "the control connection to the phone app, and the supervisor's restarts"));
        holder.Children.Add(Refreshing(() =>
        {
            var panel = new C.StackPanel();
            var link = _live.Link();
            if (link is null) panel.Children.Add(Note("The control link is not running (no phone-side packages, or this is the layout preview)."));
            else
            {
                var rows = new List<IReadOnlyList<string>>
                {
                    new[] { "State", link.State },
                    new[] { "Handshakes completed this run", $"{link.Connects}" },
                    new[] { "Connections lost", link.Drops == 0 ? "0" : $"{link.Drops}; the last one: {link.LastDropReason}" },
                    new[] { "Wait before the next attempt, if this one fails", Figures.Duration(link.RetryDelay) },
                };
                if (link.Connection is { } connection)
                {
                    rows.Add(["Heartbeats sent on this connection", $"{connection.HeartbeatsSent:N0}"]);
                    rows.Add(["Heartbeats answered", $"{connection.HeartbeatsAnswered:N0}"]);
                    rows.Add(["Latest round trip", connection.RoundTrip is { } trip ? $"{Math.Max(1, trip.TotalMilliseconds):0} ms (the clock used steps in about 16 ms)" : "–"]);
                    rows.Add(["Silence from the phone right now", $"{connection.Silence.TotalSeconds:0.0} s (the connection is closed at {(connection.HeartbeatInterval * connection.MissedHeartbeatLimit).TotalSeconds:0} s)"]);
                }
                panel.Children.Add(Table(["Control connection", ""], rows, leftColumns: 2, wrapWidth: 420));
            }
            if (_live.AdbCommands() is { } adb)
                panel.Children.Add(Line($"ADB commands ended for passing their time limit: {adb.TimedOut:N0} of {adb.Run:N0}."));
            var children = _live.Children();
            if (children.Count > 0)
                panel.Children.Add(Table(["Child", "State", "Restarts", "Delay before the latest restart"],
                    children.Select(c => (IReadOnlyList<string>)[c.Name, OsViews.StateText(c.State), $"{c.RestartCount}", c.LastRestartDelay is { } d ? $"{d.TotalSeconds:0.00} s" : "–"]), leftColumns: 2));
            return panel;
        }));
        holder.Children.Add(Note("To see detection happen, pull the cable (with Wi-Fi off): silence climbs to 6 s, the connection is closed and listed as lost, and the children wait in 'Starting' for the phone instead of failing."));
        return holder;
    }

    // ---------- protection and kernel interfaces ----------

    private UIElement NeedsDashboard(string what)
    {
        var panel = new C.StackPanel();
        panel.Children.Add(Note($"{what} come from the agent on the phone, which runs only while the dashboard is open, so that an unwatched phone pays nothing."));
        if (_live.OpenDashboard is { } open) panel.Children.Add(Action("Open the dashboard", (_, _) => open()));
        return panel;
    }

    private UIElement KernelEvidence()
    {
        var holder = new C.StackPanel();
        holder.Children.Add(Kind(EvidenceKind.Live, "what the agent read from the phone's kernel in its latest sample"));
        holder.Children.Add(Refreshing(() =>
        {
            if (_live.LatestSample() is not { } s) return NeedsDashboard("These figures");
            static string Pressure(float value) => value < 0 ? "refused by the kernel (permission denied)" : $"read: {value:0.0}%";
            return Table(["File under /proc", "Result for the shell user, just now"],
            [
                ["/proc/stat", $"read: {s.Cores.Count} cores, {(s.Cores.Count == 0 ? 0 : s.Cores.Average(c => c.BusyPercent)):0}% busy on average"],
                ["/proc/meminfo", $"read: {s.MemTotalKb / 1024:N0} MB in total, {s.MemFreeKb / 1024:N0} MB free"],
                ["/proc/<pid>/stat and cpuset, other users' processes", $"read: {s.Processes.Count} processes with state, priority and scheduling group"],
                ["/proc/pressure/cpu", Pressure(s.PressureCpuAvg10)],
                ["/proc/pressure/memory", Pressure(s.PressureMemoryAvg10)],
                ["/proc/pressure/io", Pressure(s.PressureIoAvg10)],
            ], leftColumns: 2);
        }));

        holder.Children.Add(Kind(EvidenceKind.Reference, "what Android allows an ordinary app"));
        holder.Children.Add(Table(["What is read", "An ordinary app", "The agent, as the shell user"],
        [
            ["Per-core processor time (/proc/stat)", "Refused since Android 8", "Allowed"],
            ["Other processes' state and priority", "Refused since Android 7", "Allowed"],
            ["Memory totals (/proc/meminfo)", "Allowed", "Allowed"],
            ["The sound of a phone call", "Refused", "Allowed (system call-audio permission)"],
        ], leftColumns: 3));
        holder.Children.Add(Note("The middle column is Android's documented behaviour, not something this window measures. To see it measured, open the PhoneFusion app on the phone and press its button: " +
                                 "it tries the same reads as an ordinary app and prints each refusal."));
        return holder;
    }

    // ---------- scheduling, observed ----------

    private UIElement PhoneSchedulerEvidence()
    {
        var holder = new C.StackPanel();
        holder.Children.Add(Kind(EvidenceKind.Live, "the phone's scheduler, from the agent's latest sample"));
        holder.Children.Add(Refreshing(() =>
        {
            if (_live.LatestSample() is not { } s) return NeedsDashboard("The phone's scheduling figures");
            var shares = SchedulingGroups.Summarise(s.Processes);
            var panel = new C.StackPanel();
            panel.Children.Add(new C.TextBlock
            {
                Text = $"Processor time by Android scheduling group, among the {s.Processes.Count} busiest processes", FontSize = 12, FontWeight = FontWeights.SemiBold,
                Foreground = Ink2, Margin = new Thickness(0, 0, 0, 6),
            });
            panel.Children.Add(OsViews.GroupChart(this, shares, 640));
            panel.Children.Add(Table(["Group", "Processes", "Nice values", "Busiest process in it"],
                shares.Select(g =>
                {
                    var members = s.Processes.Where(p => (string.IsNullOrWhiteSpace(p.SchedulingGroup) ? SchedulingGroups.Unknown : p.SchedulingGroup.Trim()) == g.Group).ToList();
                    var busiest = members.MaxBy(p => p.CpuPercent);
                    int low = members.Min(p => p.Nice), high = members.Max(p => p.Nice);
                    return (IReadOnlyList<string>)[g.Group, $"{g.Processes}", low == high ? $"{low}" : $"{low} to {high}", busiest is null ? "–" : $"{busiest.Name} ({busiest.CpuPercent:0.0}%)"];
                }), leftColumns: 1));
            return panel;
        }));
        holder.Children.Add(Note("Start a game or a video on the phone and watch 'top-app' grow while 'background' stays small: that is the scheduler favouring what is on screen. " +
                                 "A lower nice value means a higher priority."));

        holder.Children.Add(Kind(EvidenceKind.Live, "priorities PhoneFusion sets for its own threads on the laptop"));
        holder.Children.Add(Refreshing(() =>
        {
            // Only the two threads PhoneFusion names and raises itself; the runtime raises some of its own, which are not our doing.
            var raised = ThreadList.Current().Where(t => t.Name is "mouse-hook" or "touchpad-swipe").ToList();
            return raised.Count == 0
                ? Note("Neither the mouse-hook thread nor the swipe worker exists in this process at the moment (touchpad swipes are off, or this is the layout preview).")
                : Table(["Thread", "Priority, as Windows reports it", "Processor time used"],
                    raised.Select(t => (IReadOnlyList<string>)[t.Name, t.Priority, $"{t.CpuTime.TotalSeconds:0.00} s"]), leftColumns: 2);
        }));
        return holder;
    }

    // ---------- scheduling algorithms: replay ----------

    private UIElement SchedulingReplay()
    {
        var workloads = new (string Name, IReadOnlyList<TransferJob> Jobs)[]
        {
            ("Workload A from Labs 5 and 6", Workloads.LabA),
            ("Workload B from Labs 5 and 6 (has idle time)", Workloads.LabB),
            ("An invented set of file transfers (video, photos, an urgent document)", Workloads.FileTransfers),
        };
        (string Name, Func<int, ISchedulingPolicy> Make)[] algorithms =
        [
            ("FCFS", _ => new FirstComeFirstServed()),
            ("SJF", _ => new ShortestJobFirst()),
            ("SRTF", _ => new ShortestRemainingTimeFirst()),
            ("Priority", _ => new PriorityWithAgeing(double.PositiveInfinity, preemptive: false)),
            ("Priority with ageing", _ => new PriorityWithAgeing(2)),
            ("Round Robin", q => new RoundRobin(q)),
            ("LJF", _ => new LongestJobFirst()),
            ("LRTF", _ => new LongestRemainingTimeFirst()),
        ];

        var workloadBox = new C.ComboBox { Width = 400, ItemsSource = workloads.Select(w => w.Name).ToList(), SelectedIndex = 0 };
        var algorithmBox = new C.ComboBox { Width = 180, ItemsSource = algorithms.Select(a => a.Name).ToList(), SelectedIndex = 0, Margin = new Thickness(10, 0, 0, 0) };
        var quantumBox = new C.ComboBox { Width = 60, ItemsSource = Enumerable.Range(1, 10).ToList(), SelectedIndex = 2, Margin = new Thickness(6, 0, 0, 0) };
        var quantumLabel = new C.TextBlock { Text = "Time quantum", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Foreground = Ink2 };
        var pickers = new C.WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        pickers.Children.Add(workloadBox); pickers.Children.Add(algorithmBox); pickers.Children.Add(quantumLabel); pickers.Children.Add(quantumBox);

        var output = new C.StackPanel();
        var root = new C.StackPanel();
        root.Children.Add(Kind(EvidenceKind.Replay, "the same scheduler on the lab's process tables, with a clock that is not real time"));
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

            output.Children.Add(new C.TextBlock { Text = "Gantt chart (time units)", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ink2, Margin = new Thickness(0, 0, 0, 4) });
            output.Children.Add(Gantt(run, jobs));

            var starts = run.Gantt.GroupBy(b => b.Job.Id).ToDictionary(g => g.Key, g => g.First().Start);
            output.Children.Add(Table(["Process", "AT", "BT", "Priority", "Start", "CT", "TAT", "WT", "RT"],
                run.Jobs.Select(j => (IReadOnlyList<string>)
                [
                    j.Job.Name, $"{j.Job.Arrival:0}", $"{j.Job.SizeBytes}", $"{-j.Job.Priority}", $"{starts.GetValueOrDefault(j.Job.Id):0}",
                    $"{j.Job.Arrival + j.Turnaround:0}", $"{j.Turnaround:0}", $"{j.Waiting:0}", $"{j.Response:0}",
                ])));

            output.Children.Add(Note(
                $"Average waiting time {run.MeanWaiting:0.00}   Average turnaround time {run.MeanTurnaround:0.00}   Average response time {run.MeanResponse:0.00}   " +
                $"Context switches {run.ContextSwitches}   CPU utilisation {run.Utilization:P2}   Throughput {run.Throughput:0.00} per time unit"));

            output.Children.Add(new C.TextBlock { Text = "Every algorithm on this workload", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ink2, Margin = new Thickness(0, 6, 0, 2) });
            var all = algorithms.Select(a => (a.Name, Run: ReplaySimulator.RunTimeUnits(jobs, a.Make(quantum)))).ToList();
            output.Children.Add(Table(["Algorithm", "Avg WT", "Avg TAT", "Avg RT", "Max WT", "Context switches"],
                all.Select(a => (IReadOnlyList<string>)
                [
                    a.Name == "Round Robin" ? $"Round Robin (quantum {quantum})" : a.Name,
                    $"{a.Run.MeanWaiting:0.00}", $"{a.Run.MeanTurnaround:0.00}", $"{a.Run.MeanResponse:0.00}", $"{a.Run.MaxWaiting:0}", $"{a.Run.ContextSwitches}",
                ]), highlightRow: algorithmBox.SelectedIndex));
            output.Children.Add(Note(
                "TAT = CT − AT.  WT = TAT − BT.  RT = first start − AT.  Priority 1 is the most urgent, as in the lab. " +
                "This part is the lab's tables on a clock that is not real time; the files really sent are above. The figures for the two lab workloads are the ones the automated tests compare with the lab results."));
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
        const double width = 700, height = 34;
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

    // ---------- bounded buffer: replay ----------

    private UIElement BufferReplay()
    {
        var holder = new C.StackPanel();
        holder.Children.Add(Kind(EvidenceKind.Replay, "the transfer pipeline on 150 chunks of zeros held in memory, with a sender slowed on purpose"));
        var result = new C.ContentControl();
        holder.Children.Add(Action("Run: fast reader, slow sender, buffer of 3", async (sender, _) =>
        {
            var button = (C.Button)sender; button.IsEnabled = false;
            var (monitor, semaphore) = await Task.Run(() => (Demos.ProducerConsumer(false), Demos.ProducerConsumer(true)));
            result.Content = Table(["Buffer built from", "Chunks delivered", "Buffer capacity", "Buffers in the pool", "Most in use at once", "Times the reader waited"],
            [
                ["Monitor (mutex and condition variables)", $"{monitor.Chunks}", $"{monitor.BufferCapacity}", $"{monitor.PoolSize}", $"{monitor.PeakBuffersInUse}", $"{monitor.ProducerWaits}"],
                ["Two semaphores and a mutex", $"{semaphore.Chunks}", $"{semaphore.BufferCapacity}", $"{semaphore.PoolSize}", $"{semaphore.PeakBuffersInUse}", $"{semaphore.ProducerWaits}"],
            ]);
            button.IsEnabled = true;
        }));
        holder.Children.Add(result);
        holder.Children.Add(Note("All 150 chunks arrive, yet memory in use never passes the size of the pool, because the reader was made to wait. Both constructions behave the same. " +
                                 "This run uses zeros held in memory; the buffers carrying real files are above. The readers-writer lock around the trust list has no run to show: nothing in the running app creates that list yet; its tests are in SecurityTests.cs."));
        return holder;
    }

    // ---------- deadlock: replay ----------

    private UIElement DeadlockReplay()
    {
        var holder = new C.StackPanel();
        holder.Children.Add(Kind(EvidenceKind.Demonstration, "two threads made for this run, taking two locks from a lock manager in opposite orders"));
        var output = new C.TextBlock { FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        holder.Children.Add(Action("Run: two threads, two locks, opposite order", async (sender, _) =>
        {
            var button = (C.Button)sender; button.IsEnabled = false;
            var (detected, prevented) = await Task.Run(() => (Demos.OppositeLockOrder(false), Demos.OppositeLockOrder(true)));
            output.Text = "Lock ordering off: detection and recovery\n  " + string.Join("\n  ", detected) +
                          "\n\nLock ordering on: prevention\n  " + string.Join("\n  ", prevented);
            button.IsEnabled = true;
        }));
        holder.Children.Add(output);
        holder.Children.Add(Note("First run: the circular wait really forms; the lock manager finds the cycle in its wait-for graph and one thread gives way, so the other finishes. " +
                                 "Second run: the fixed order refuses the out-of-order request, so a circular wait cannot form. The live view draws the same run as a graph. The transfer path itself never takes its locks out of order, so it cannot be made to do this."));
        return holder;
    }

    // ---------- memory: replay ----------

    private UIElement CacheReplay()
    {
        var holder = new C.StackPanel();
        holder.Children.Add(Kind(EvidenceKind.Replay, "an invented access pattern through the cache's replacement code"));
        var (sizes, rows) = Demos.CacheComparison();
        holder.Children.Add(new C.TextBlock { Text = "Hit ratio by cache size (blocks)", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ink2, Margin = new Thickness(0, 0, 0, 2) });
        holder.Children.Add(Table(["Replacement policy", .. sizes.Select(s => s.ToString())],
            rows.Select(r => (IReadOnlyList<string>)[r.Policy, .. r.HitRatios.Select(h => $"{h:P1}")])));
        holder.Children.Add(Note("The pattern is made up: a few popular blocks, many rare ones, and a sequential scan now and then. No real access pattern has been recorded, because the feature that would produce one does not exist. " +
                                 "'Optimal' needs to know the future and is shown only as the limit."));

        return holder;
    }

    private UIElement PoolDemonstration()
    {
        var holder = new C.StackPanel();
        holder.Children.Add(Kind(EvidenceKind.Demonstration, "the buffer pool against allocating afresh, measured on this laptop now"));
        var pool = new C.ContentControl();
        holder.Children.Add(Action("Run: 2,000 chunks of 1 MB, a new buffer each time against a pool of 8", async (sender, _) =>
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
        holder.Children.Add(Note("The same pool class, compared with allocating a new buffer for every chunk. The phone's own memory (in use, cached, free, swapped) is live on the dashboard; it is read from the phone's kernel and is not managed by PhoneFusion."));
        return holder;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
    }
}
