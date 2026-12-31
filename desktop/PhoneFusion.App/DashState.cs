using System.Diagnostics;
using System.Runtime.CompilerServices;
using PhoneFusion.Core.Concepts;
using PhoneFusion.Core.Native;
using PhoneFusion.Core.Supervision;
using PhoneFusion.Protocol.V1;
using PhoneFusion.Transfer.Send;
using PhoneFusion.Transfer.Sync;

namespace PhoneFusion.App;

/// <summary>One child of the supervisor as the dashboard shows it this second.</summary>
internal sealed record ChildRow(string Name, int? Pid, SupervisedState State, int Starts, int Restarts, int? LastExit, TimeSpan? RestartDelay,
    bool HasInput, long OutBytes, long InBytes, double OutRate, double InRate, ProcessReading? Reading, double? CpuPercent);

/// <summary>What the background sampler last read from Windows.</summary>
internal sealed record HostProbe(IReadOnlyDictionary<int, (ProcessReading Reading, double? CpuPercent)> Processes,
    IReadOnlyList<ThreadInfo> Threads, double? TouchRoundTripMs, long TouchPingNumber);

/// <summary>
/// Asks Windows about PhoneFusion's processes and threads, and times a command to the phone, away from
/// the window's thread.
///
/// The problem: listing the threads of a process makes Windows describe every thread on the computer,
/// and a question to the phone can take a second to be answered or never be. Done on the window's
/// thread, either would make the window, and the phone window's pointer feedback with it, stutter.
/// So one background loop does the asking once a second and leaves its newest answer where the window
/// can pick it up without waiting. The loop runs only while the dashboard is visible.
/// </summary>
internal sealed class HostSampler
{
    private CancellationTokenSource? _stop;
    private volatile int[] _watch = [];
    private volatile HostProbe _latest = new(new Dictionary<int, (ProcessReading, double?)>(), [], null, 0);

    public HostProbe Latest => _latest;
    public Func<Task<double?>>? PingTouch { get; set; }

    /// <summary>The process IDs to read next time round: PhoneFusion itself and its children.</summary>
    public void Watch(int[] processIds) => _watch = processIds;

    public void Start()
    {
        if (_stop is not null) return;
        var stop = _stop = new CancellationTokenSource();
        _ = Task.Run(() => Loop(stop.Token));
    }

    public void Stop()
    {
        _stop?.Cancel();
        _stop = null;
    }

    private async Task Loop(CancellationToken token)
    {
        var before = new Dictionary<int, (TimeSpan Cpu, long At)>();
        var threads = _latest.Threads;
        double? ping = null;
        long pingNumber = 0;
        Task<double?>? pinging = null;
        for (var round = 0; !token.IsCancellationRequested; round++)
        {
            try
            {
                var now = Stopwatch.GetTimestamp();
                var processes = new Dictionary<int, (ProcessReading, double?)>();
                foreach (var id in _watch)
                {
                    if (ProcessProbe.Read(id) is not { } reading) continue;
                    double? share = before.TryGetValue(id, out var earlier)
                        ? Telemetry.CpuShare(earlier.Cpu, reading.CpuTime, Stopwatch.GetElapsedTime(earlier.At, now).TotalSeconds) : null;
                    processes[id] = (reading, share);
                    before[id] = (reading.CpuTime, now);
                }
                foreach (var gone in before.Keys.Where(id => !processes.ContainsKey(id)).ToList()) before.Remove(gone);

                // Threads change slowly and are the dearest thing to read: every other second is enough.
                if (round % 2 == 0) threads = ThreadList.Current();

                // One question to the phone every two seconds. It is never waited for here: if the phone
                // is slow the answer is simply picked up on a later round.
                if (pinging is { IsCompleted: true })
                {
                    ping = pinging.IsCompletedSuccessfully ? pinging.Result : null;
                    pingNumber++;
                    pinging = null;
                }
                if (pinging is null && round % 2 == 1 && PingTouch is { } ask) pinging = ask();

                _latest = new HostProbe(processes, threads, ping, pingNumber);
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // A process ended while it was being asked about. The next round reads what is there then.
            }
            try { await Task.Delay(1000, token).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
        }
    }
}

/// <summary>
/// Everything the dashboard's panels draw from, gathered in one place by the window's timers.
/// Panels only read it. Every field is either read from the running app at the last tick or is empty;
/// nothing here is made up to fill a panel.
/// </summary>
internal sealed class DashState
{
    public const int Seconds = 120; // how far back the charts go

    public OsLive Live { get; set; } = new();
    public string? PreviewNotice => Live.PreviewNotice;

    // ---- the phone, from the statistics agent ----
    public StatsSample? Sample { get; private set; }
    public long SampleAtTick { get; private set; }
    public History CpuAll { get; } = new(Seconds);
    public List<History> Cores { get; } = [];
    public double? NetDown { get; private set; }
    public double? NetUp { get; private set; }
    public IReadOnlyList<GroupShare> Groups { get; private set; } = [];
    public List<ProcessInfo> Busiest { get; } = [];
    private StatsSample? _previous;

    // ---- the link ----
    public PhoneView? Phone { get; private set; }
    public string? FallbackDeviceName { get; set; }
    public string LinkState { get; private set; } = "";
    public bool LinkKnown { get; private set; }
    public bool LinkUp { get; private set; }
    public (long Sent, long Answered, double SilenceSeconds, int Connects, int Drops)? Heartbeats { get; private set; }
    public History Fps { get; } = new(Seconds);
    public int? FpsNow { get; private set; }
    public int Skipped { get; private set; }
    private long _fpsAtTick;
    private bool _fpsFresh;
    public History TouchTrip { get; } = new(Seconds / 2);
    public double? TouchTripNow { get; private set; }
    private long _pingSeen;
    public History LinkTrip { get; } = new(Seconds);
    public double? LinkTripNow { get; private set; }

    // ---- the laptop ----
    public List<ChildRow> Children { get; } = [];
    public ChildRow? Host { get; private set; }
    public JobAccounting? Job { get; private set; }
    public (long Run, long TimedOut)? AdbCommands { get; private set; }
    public IReadOnlyList<ThreadInfo> Threads { get; private set; } = [];
    public bool AnyPipeMoving { get; private set; }
    public DateTime StartedAt { get; } = Process.GetCurrentProcess().StartTime;

    // ---- the transfer engine ----
    public SendSnapshot? Send { get; private set; }
    public LockGraph? Locks { get; private set; }
    public (long Refusals, long Cycles)? LockCounters { get; private set; }
    public bool SendBusy { get; private set; }
    public (int Depth, int? Gestures)? SwipeQueue { get; private set; }

    public IReadOnlyList<FeedEvent> Events { get; private set; } = [];
    public (HealthLevel Level, string Text) Health { get; private set; } = (HealthLevel.NoPhone, "no phone connected");

    /// <summary>Advances four times a second while something is moving; the travelling marks on the pipes are placed from it.</summary>
    public int Phase { get; set; }

    private sealed class Meters { public readonly RateMeter Out = new(), In = new(); }
    private readonly ConditionalWeakTable<SupervisedProcess, Meters> _meters = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public bool SampleIsFresh => Sample is not null && Environment.TickCount64 - SampleAtTick < 5000;

    /// <summary>One reading from the phone's agent.</summary>
    public void Take(StatsSample s)
    {
        var overall = s.Cores.Count == 0 ? 0 : s.Cores.Average(c => c.BusyPercent);
        CpuAll.Add(overall);
        while (Cores.Count < s.Cores.Count) Cores.Add(new History(Seconds / 2));
        for (var i = 0; i < s.Cores.Count; i++) Cores[i].Add(s.Cores[i].BusyPercent);

        if (_previous is { } p && s.TakenAtMs > p.TakenAtMs)
        {
            var seconds = (s.TakenAtMs - p.TakenAtMs) / 1000.0;
            NetDown = (s.NetRxBytes - Math.Min(p.NetRxBytes, s.NetRxBytes)) / seconds;
            NetUp = (s.NetTxBytes - Math.Min(p.NetTxBytes, s.NetTxBytes)) / seconds;
        }
        _previous = s;
        Sample = s;
        SampleAtTick = Environment.TickCount64;
        Groups = SchedulingGroups.Summarise(s.Processes);
        Busiest.Clear();
        Busiest.AddRange(s.Processes);
        Busiest.Sort(static (a, b) => b.CpuPercent.CompareTo(a.CpuPercent));
    }

    /// <summary>The agent has stopped (the dashboard was hidden): old figures must not be shown as current when it comes back.</summary>
    public void ForgetPhone()
    {
        Sample = null; _previous = null; NetDown = NetUp = null; Groups = []; Busiest.Clear();
        CpuAll.Clear(); foreach (var core in Cores) core.Clear();
    }

    public void TakeFrameRate(int fps, int skipped) { FpsNow = fps; Skipped = skipped; _fpsAtTick = Environment.TickCount64; _fpsFresh = true; }
    public void ClearFrameRate() { FpsNow = null; Skipped = 0; }

    /// <summary>Reads the laptop's side. Called once a second on the window's thread; nothing in here waits on the phone.</summary>
    public void ReadSlow(HostProbe probe)
    {
        var now = _clock.Elapsed.TotalSeconds;
        var live = Live;

        // Children, with the rate through each pipe since the last tick.
        Children.Clear();
        var moving = false;
        var running = 0;
        List<string> waiting = [], givenUp = [];
        foreach (var child in live.Children())
        {
            var meters = _meters.GetValue(child, static _ => new Meters());
            long outBytes = child.OutputBytes, inBytes = child.InputBytes;
            double outRate = meters.Out.Update(outBytes, now), inRate = meters.In.Update(inBytes, now);
            var pid = child.ProcessId;
            (ProcessReading Reading, double? CpuPercent)? read = pid is { } id && probe.Processes.TryGetValue(id, out var found) ? found : null;
            Children.Add(new ChildRow(child.Name, pid, child.State, child.StartCount, child.RestartCount, child.LastExitCode, child.LastRestartDelay,
                child.HasInputPipe, outBytes, inBytes, outRate, inRate, read?.Reading, read?.CpuPercent));
            moving |= outRate > 0 || inRate > 0;
            if (child.State == SupervisedState.Running) running++;
            else if (child.State == SupervisedState.Backoff) waiting.Add(child.Name);
            else if (child.State == SupervisedState.CrashLoop) givenUp.Add(child.Name);
        }
        AnyPipeMoving = moving;
        var self = Environment.ProcessId;
        (ProcessReading Reading, double? CpuPercent)? own = probe.Processes.TryGetValue(self, out var mine) ? mine : null;
        Host = new ChildRow("PhoneFusion", self, SupervisedState.Running, 1, 0, null, null, false, 0, 0, 0, 0, own?.Reading, own?.CpuPercent);
        Job = live.Job();
        AdbCommands = live.AdbCommands();
        Threads = probe.Threads;

        // The link: the control connection's own heartbeat, the touch path's timed question, the engine's frame rate.
        Phone = live.Phone();
        var link = live.Link();
        LinkKnown = link is not null;
        LinkUp = link?.Connection is not null;
        LinkState = link is null ? "" : Telemetry.Scrub(link.State);
        Heartbeats = link is null ? null : (link.Connection?.HeartbeatsSent ?? 0, link.Connection?.HeartbeatsAnswered ?? 0,
            link.Connection?.Silence.TotalSeconds ?? 0, link.Connects, link.Drops);
        LinkTripNow = link?.RoundTrip?.TotalMilliseconds;
        if (LinkTripNow is { } trip) LinkTrip.Add(trip);
        if (probe.TouchPingNumber != _pingSeen)
        {
            _pingSeen = probe.TouchPingNumber;
            TouchTripNow = probe.TouchRoundTripMs;
            if (TouchTripNow is { } touch) TouchTrip.Add(touch);
        }
        // The engine prints its frame rate once a second while frames arrive. No line for three seconds
        // means no frames were shown, which is a real zero (a still screen sends nothing), so it is charted as one.
        // A phone window that is open and has not printed a line yet has shown no frame yet.
        var mirrorOpen = false;
        foreach (var child in Children) mirrorOpen |= child.Name is "mirror" or "camera" && child.State == SupervisedState.Running;
        if (mirrorOpen && FpsNow is null) { FpsNow = 0; _fpsAtTick = Environment.TickCount64; }
        if (!mirrorOpen && live.PreviewNotice is null) FpsNow = null;
        if (FpsNow is not null)
        {
            if (!_fpsFresh && Environment.TickCount64 - _fpsAtTick > 3000) { FpsNow = 0; Skipped = 0; }
            Fps.Add(FpsNow.Value);
            _fpsFresh = false;
        }

        ReadSend();
        SwipeQueue = live.SwipeQueueDepth() is { } depth ? (depth, live.SwipeGestures()) : null;

        Events = Telemetry.MergeEvents(live.Journal?.Recent ?? [], live.Events?.Recent ?? [], 14);
        Health = Telemetry.Health(new HealthInput(Phone is not null, LinkKnown, LinkUp, running, waiting, givenUp));
    }

    /// <summary>The transfer engine's state. Also called four times a second while a file is moving.</summary>
    public void ReadSend()
    {
        if (Live.Send() is not { } engine) { Send = null; Locks = null; LockCounters = null; SendBusy = false; return; }
        Send = engine.Snapshot();
        Locks = engine.Locks.Snapshot();
        LockCounters = (engine.Locks.OrderRefusals, engine.Locks.DeadlocksDetected);
        SendBusy = Send.Items.Any(static i => !i.Finished);
    }

    /// <summary>The position of a file among the engine's files, which decides its colour and its number everywhere.</summary>
    public int SeriesOf(int jobId)
    {
        if (Send is null) return -1;
        for (var i = 0; i < Send.Items.Count; i++) if (Send.Items[i].Id == jobId) return i;
        return -1;
    }

    public int[] ProcessIds()
    {
        var ids = new List<int>(Children.Count + 1) { Environment.ProcessId };
        foreach (var child in Children) if (child.Pid is { } id) ids.Add(id);
        return [.. ids];
    }
}
