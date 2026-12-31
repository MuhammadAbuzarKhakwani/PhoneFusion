using System.Diagnostics;
using System.Security.Cryptography;
using PhoneFusion.Transfer.Memory;
using PhoneFusion.Transfer.Pipeline;
using PhoneFusion.Transfer.Scheduling;
using PhoneFusion.Transfer.Sync;

namespace PhoneFusion.Transfer.Send;

public enum SendState { Queued, Sending, Paused, Verifying, Done, Failed, Cancelled }

/// <summary>
/// One file in the send queue, as the live views show it. Times are seconds on the engine's clock.
/// The scheduling figures are the ones from the course, measured:
///   response   = first time on the link - arrival
///   turnaround = delivered - arrival
///   waiting    = turnaround - time spent on the link
/// For a file that has not finished, "now" stands in for "delivered", so the figures keep running.
/// </summary>
public sealed record SendView(int Id, string Name, string? RemoteName, long Size, int Priority, SendState State, long BytesSent, string? Error,
    double Arrival, double? FirstRun, double? Delivered, double Active, DateTimeOffset ArrivedAt, int Preemptions, double? VerifySeconds, bool? HashMatched, int? ChildPid)
{
    /// <summary>The policy in force when the last byte of this file was delivered; null before that.</summary>
    public string? PolicyAtDelivery { get; init; }
    public bool Finished => State is SendState.Done or SendState.Failed or SendState.Cancelled;
    public double? Response => FirstRun - Arrival;
    public double? Turnaround => Delivered - Arrival;
    public double? Waiting => Delivered is null ? null : Delivered - Arrival - Active;
    /// <summary>Waiting so far, for a file still in the queue or in progress.</summary>
    public double WaitingAt(double now) => Waiting ?? Math.Max(0, now - Arrival - Active);
    /// <summary>Bytes per second while this file had the link.</summary>
    public double? Throughput => Active > 0.001 && BytesSent > 0 ? BytesSent / Active : null;
}

/// <summary>One block of the measured Gantt chart: a file on the link from Start to End.</summary>
/// <param name="Preempted">The block ended because the scheduler gave the link to another file while this one had data left.</param>
public sealed record GanttSlice(int JobId, double Start, double End, bool Preempted);

/// <summary>The two stage buffers of one file in progress, with who is blocked on them at this moment.</summary>
public sealed record OpenView(int JobId, string Name, int Capacity, int ReadToHash, int HashToSend,
    bool ReaderBlockedOnFull, bool HasherBlockedOnFull, bool HasherWaitingOnEmpty, bool SenderWaitingOnEmpty, int? ChildPid);

public sealed record PoolView(int Buffers, int BufferBytes, int InUse, int Peak, long Rents, long Waits);

public sealed record SendSnapshot(double Now, string PolicyKey, string PolicyName, IReadOnlyList<SendView> Items, IReadOnlyList<GanttSlice> Gantt,
    int? OnLink, IReadOnlyList<OpenView> Open, PoolView Pool, BufferCounters Buffers, bool PhoneAvailable, bool SemaphoreBuffers, int Preemptions)
{
    /// <summary>True while the link is being rested for interactive use (see SendEngine.YieldToInteractive).</summary>
    public bool Yielding { get; init; }
    public long Yields { get; init; }
    /// <summary>Changes from one file straight to another on the measured chart, counted as the replay counts them.</summary>
    public int ContextSwitches => Gantt.Zip(Gantt.Skip(1)).Count(p => p.First.JobId != p.Second.JobId && p.Second.Start - p.First.End < 0.05);
    public IReadOnlyList<SendView> Delivered => Items.Where(i => i.Delivered is not null).ToList();
    /// <summary>
    /// The link as the delivered files show it: time on the link = a fixed cost for each file + bytes / rate,
    /// fitted by least squares. The fixed cost is real: claiming a name on the phone, starting the ADB
    /// process and waiting for it to end took a few tenths of a second per file over Wi-Fi. With fewer
    /// than three files, or files too alike to tell the two apart, the cost is taken as zero and the
    /// rate is the plain average.
    /// </summary>
    public (double BytesPerSecond, double SecondsPerFile)? LinkFit
    {
        get
        {
            if (LinkRate is not { } plain) return null;
            var done = Delivered.Where(i => i.Size > 0).ToList();
            if (done.Count < 3) return (plain, 0);
            double n = done.Count, sx = done.Sum(i => (double)i.Size), sy = done.Sum(i => i.Active);
            double sxx = done.Sum(i => (double)i.Size * i.Size), sxy = done.Sum(i => i.Size * i.Active);
            var spread = n * sxx - sx * sx;
            if (spread <= 0) return (plain, 0);
            var slope = (n * sxy - sx * sy) / spread;        // seconds per byte
            var fixedCost = (sy - slope * sx) / n;           // seconds per file
            return slope > 0 && fixedCost >= 0 ? (1 / slope, fixedCost) : (plain, 0);
        }
    }

    /// <summary>Bytes per second over the time the link was busy, for every delivered file together.</summary>
    public double? LinkRate
    {
        get
        {
            var done = Delivered.Where(i => i.Size > 0).ToList();
            var active = done.Sum(i => i.Active);
            return active > 0.01 ? done.Sum(i => (double)i.Size) / active : null;
        }
    }
}

/// <summary>A policy the user can choose in the Transfers view.</summary>
public sealed record SendPolicy(string Key, string Label, string Meaning, Func<ISchedulingPolicy> Make);

public static class SendPolicies
{
    public const int RoundRobinQuantum = 4;   // chunks: 1 MiB with 256 KiB chunks
    public const double AgeingSeconds = 10;
    public const string Default = "srtf";

    public static IReadOnlyList<SendPolicy> All { get; } =
    [
        new("fcfs", "FCFS", "First come, first served: files go in the order they were added. A large file holds up everything behind it.", () => new FirstComeFirstServed()),
        new("sjf", "SJF", "Shortest job first: the smallest waiting file goes next and runs to the end.", () => new ShortestJobFirst()),
        new("srtf", "SRTF", "Shortest remaining time first: after every chunk the file with least left goes on. A small file overtakes a large one in progress.", () => new ShortestRemainingTimeFirst()),
        new("rr", $"Round Robin (q={RoundRobinQuantum})", $"Each file in turn gets {RoundRobinQuantum} chunks (1 MiB). Every file makes progress; more switching.", () => new RoundRobin(RoundRobinQuantum)),
        new("priority", "Priority with ageing", $"The most urgent file goes on after every chunk. A waiting file gains one level every {AgeingSeconds:0} s, so it cannot starve.", () => new PriorityWithAgeing(AgeingSeconds)),
        new("ljf", "LJF", "Longest job first: studied as the opposite of SJF. Small files wait behind large ones.", () => new LongestJobFirst()),
        new("lrtf", "LRTF", "Longest remaining time first: pre-emptive LJF.", () => new LongestRemainingTimeFirst()),
    ];

    public static SendPolicy Find(string key) => All.FirstOrDefault(p => p.Key == key) ?? All.First(p => p.Key == Default);
}

/// <summary>
/// Sends files to the phone through the transfer library. This is where the scheduler, the bounded
/// buffers and the buffer pool stop being exercises and carry real data.
///
/// The problem: the phone is reached through one link that is much slower than the disk. Several files
/// queued together must share it, a small file should not wait behind a 2 GB video, and memory must
/// not grow with file size.
///
/// How it is shaped:
///   - The link is the processor and each queued file a process. One thread, "transfer-link", asks the
///     <see cref="TransferScheduler"/> which file gets the next chunk, under the policy chosen, and
///     writes that chunk. Decisions are made at chunk boundaries only.
///   - Each file in progress has its own <see cref="ChunkPipeline"/>: a reader thread and a hash thread
///     joined by bounded buffers. While the file is not on the link its buffers fill and the reader
///     blocks; that is back-pressure. Chunk memory comes from one <see cref="BufferPool"/>.
///   - Each file in progress has its own "adb exec-in" child process, so files can be interleaved.
///     At most <see cref="MaxOpen"/> files are in progress at once (admission control): each one costs
///     a process, four threads and up to seven buffers.
///   - Two ranked locks from the <see cref="LockManager"/> guard the two things threads share: the
///     table of transfers, and the folder on the phone (choosing a free name and renaming a finished
///     file must not interleave). They are always taken in rank order.
///   - A finished file's SHA-256 is compared with the phone's before it is renamed from ".pfpart".
/// </summary>
public sealed class SendEngine : IDisposable
{
    public const int ChunkBytes = 256 * 1024;
    public const int StageCapacity = 2;
    public const int MaxOpen = 4;
    // Enough for every file in progress to fill both of its buffers and have one chunk in each of its
    // three stages, plus one: the pool can then never be the reason nothing moves.
    public const int PoolBuffers = MaxOpen * (2 * StageCapacity + 3) + 1;

    private sealed class Item
    {
        public required int Id; public required string Path, Name; public required long Size; public required int Priority;
        public required JobState Job; public required DateTimeOffset ArrivedAt;
        public SendState State = SendState.Queued;
        public string? RemoteName, Error;
        public long BytesSent;
        public volatile bool CancelRequested;
        public readonly CancellationTokenSource Cancel = new();
        public OpenFile? Open;
        public double? VerifySeconds;
        public bool? HashMatched;
        public string? LocalHash, PolicyAtDelivery;
    }

    private sealed class OpenFile
    {
        public required IPhoneWriter Writer;
        public FileStream? Stream;
        public Thread? Pipeline;
        public readonly Handoff Handoff = new();
        public IBoundedBuffer<Chunk>? ReadToHash, HashToSend;
        public readonly BufferCounters ReadToHashCounters = new(), HashToSendCounters = new();
        public PipelineResult? Result;
    }

    /// <summary>
    /// Where the pipeline's last stage hands one chunk to the link thread and waits until it has been
    /// written. The chunk's buffer goes back to the pool when the pipeline's stage returns, so it must
    /// not return before the link thread has finished with the bytes.
    /// </summary>
    private sealed class Handoff
    {
        private readonly object _gate = new();
        private Chunk? _offered;
        private bool _ended;
        public Exception? Failure { get; private set; }

        public void Offer(Chunk chunk, CancellationToken token)
        {
            lock (_gate)
            {
                _offered = chunk;
                Monitor.PulseAll(_gate);
                while (_offered is not null) { token.ThrowIfCancellationRequested(); Monitor.Wait(_gate, 100); }
            }
        }

        /// <summary>The next chunk, or null once the pipeline has ended.</summary>
        public Chunk? Take(CancellationToken token)
        {
            lock (_gate)
            {
                while (_offered is null && !_ended) { token.ThrowIfCancellationRequested(); Monitor.Wait(_gate, 100); }
                return _offered;
            }
        }

        public void Release() { lock (_gate) { _offered = null; Monitor.PulseAll(_gate); } }
        public void End(Exception? failure) { lock (_gate) { _ended = true; Failure = failure; Monitor.PulseAll(_gate); } }
    }

    private readonly IPhoneSink _sink;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly TransferScheduler _scheduler;
    private readonly BufferPool _pool = new(PoolBuffers, ChunkBytes);
    private readonly RankedLock _table, _folder;
    private readonly List<Item> _items = [];
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, Item> _byId = new();
    private readonly List<GanttSlice> _gantt = [];
    private readonly List<string> _orphans = [];
    private readonly AutoResetEvent _wake = new(false);
    private Thread? _link;
    private volatile bool _stop;
    private int _nextId, _openCount;
    private Item? _onLink;
    private string _policyKey;

    /// <summary>The locks of the transfer path, with their wait-for graph. Order is enforced and cycles are looked for.</summary>
    public LockManager Locks { get; } = new();
    /// <summary>Totals over every stage buffer of every file sent in this run.</summary>
    public BufferCounters Buffers { get; } = new();
    /// <summary>Build the stage buffers from two semaphores and a mutex instead of a monitor. Applies to files opened from now on.</summary>
    public bool SemaphoreBuffers { get; set; }
    /// <summary>
    /// Asked after every chunk: is the link wanted for something interactive right now? In the product:
    /// is the pointer over the phone window. Found on the phone: a large file sent at full speed over
    /// Wi-Fi made the mirrored screen lag, because touches and video share that link. While this
    /// answers true, the link thread rests after each chunk for twice as long as the chunk took, so
    /// file sending uses at most a third of the link and the person using the phone comes first.
    /// </summary>
    public Func<bool>? YieldToInteractive { get; set; }
    private long _yields;
    private volatile bool _yielding;
    /// <summary>Chunks after which the link was rested for interactive use.</summary>
    public long Yields => Interlocked.Read(ref _yields);

    /// <summary>One line for the app's log: what was sent, what failed and why.</summary>
    public event Action<string>? Log;
    /// <summary>Raised (on a worker thread) when a file reaches Done, Failed or Cancelled.</summary>
    public event Action<SendView>? Finished;

    public SendEngine(IPhoneSink sink, string policyKey = SendPolicies.Default)
    {
        _sink = sink;
        var policy = SendPolicies.Find(policyKey);
        _policyKey = policy.Key;
        _scheduler = new TransferScheduler(policy.Make(), ChunkBytes);
        _table = Locks.Create("transfer table", 10);
        _folder = Locks.Create("phone folder", 20);
    }

    public double Now => _clock.Elapsed.TotalSeconds;
    public string PolicyKey { get { using (_table.Acquire()) return _policyKey; } }

    /// <summary>Changes the policy. Takes effect at the next chunk boundary, for files already queued too.</summary>
    public void SetPolicy(string key)
    {
        var policy = SendPolicies.Find(key);
        using (_table.Acquire()) _policyKey = policy.Key;
        _scheduler.SetPolicy(policy.Make());
        Log?.Invoke($"transfer policy: {policy.Label}");
        _wake.Set();
    }

    /// <summary>
    /// Adds files to the queue. Returns one message for each path that was refused (not a file, or a
    /// name that cannot be sent safely); the others are queued.
    /// </summary>
    /// <param name="priority">Larger is more urgent. Used by the priority policy only.</param>
    public IReadOnlyList<string> Enqueue(IEnumerable<string> paths, int priority = 1)
    {
        var refused = new List<string>();
        foreach (var path in paths)
        {
            var name = Path.GetFileName(path);
            long size;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) { refused.Add($"{name}: not a file (folders are not sent)"); continue; }
                size = info.Length;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                refused.Add($"{name}: {e.Message}"); continue;
            }
            if (PhoneShell.WhyRefused(name) is { } why) { refused.Add($"{name}: {why}"); continue; }

            using (_table.Acquire())
            {
                var id = ++_nextId;
                var job = _scheduler.Submit(new TransferJob(id, name, size, priority, Now));
                var item = new Item { Id = id, Path = path, Name = name, Size = size, Priority = priority, Job = job, ArrivedAt = DateTimeOffset.Now };
                _items.Add(item);
                _byId[id] = item;
            }
        }
        if (_link is null)
        {
            lock (_wake)
                _link ??= StartThread(LinkLoop, "transfer-link");
        }
        _wake.Set();
        return refused;
    }

    private static Thread StartThread(ThreadStart body, string name)
    {
        var thread = new Thread(body) { IsBackground = true, Name = name };
        thread.Start();
        return thread;
    }

    public void Cancel(int id)
    {
        Item? item;
        using (_table.Acquire()) item = _items.FirstOrDefault(i => i.Id == id);
        if (item is null) return;
        item.CancelRequested = true;
        item.Cancel.Cancel();
        // If the link thread is inside a write for this file, only ending the far end makes the write return.
        item.Open?.Writer.Abort();
        _wake.Set();
    }

    public void CancelAll()
    {
        List<int> ids;
        using (_table.Acquire()) ids = _items.Where(i => i.State is SendState.Queued or SendState.Sending).Select(i => i.Id).ToList();
        foreach (var id in ids) Cancel(id);
    }

    /// <summary>Forgets files that are done, failed or cancelled, and the chart with them, once nothing is in progress.</summary>
    public void ClearFinished()
    {
        using (_table.Acquire())
        {
            foreach (var gone in _items.Where(i => i.State is SendState.Done or SendState.Failed or SendState.Cancelled)) _byId.TryRemove(gone.Id, out _);
            _items.RemoveAll(i => i.State is SendState.Done or SendState.Failed or SendState.Cancelled);
            if (_items.Count == 0) _gantt.Clear();
        }
    }

    public SendSnapshot Snapshot()
    {
        var now = Now;
        using (_table.Acquire())
        {
            var onLink = _onLink;
            var items = _items.Select(i => View(i, onLink, now)).ToList();
            var open = _items.Where(i => i.Open is not null).Select(i =>
            {
                var o = i.Open!;
                return new OpenView(i.Id, i.Name, StageCapacity, o.ReadToHash?.Count ?? 0, o.HashToSend?.Count ?? 0,
                    o.ReadToHashCounters.ProducersWaiting > 0, o.HashToSendCounters.ProducersWaiting > 0,
                    o.ReadToHashCounters.ConsumersWaiting > 0, o.HashToSendCounters.ConsumersWaiting > 0, o.Writer.ProcessId);
            }).ToList();
            var policy = SendPolicies.Find(_policyKey);
            return new SendSnapshot(now, policy.Key, policy.Label, items, _gantt.ToList(), onLink?.Id, open,
                new PoolView(_pool.BufferCount, _pool.BufferSize, _pool.InUse, _pool.PeakInUse, _pool.Rents, _pool.Waits),
                Buffers, _sink.Available, SemaphoreBuffers, items.Sum(i => i.Preemptions)) { Yielding = _yielding, Yields = Yields };
        }
    }

    private static SendView View(Item i, Item? onLink, double now)
    {
        var job = i.Job;
        // Time on the link so far: what the scheduler has added up, plus the chunk in flight.
        var active = job.ActiveTime + (job.InFlight > 0 ? Math.Max(0, now - job.ActiveSince) : 0);
        var state = i.State == SendState.Sending && !ReferenceEquals(i, onLink) ? SendState.Paused : i.State;
        return new SendView(i.Id, i.Name, i.RemoteName, i.Size, i.Priority, state, i.BytesSent, i.Error,
            job.Job.Arrival, job.FirstDispatch, job.Completion, active, i.ArrivedAt, job.Preemptions, i.VerifySeconds, i.HashMatched, i.Open?.Writer.ProcessId)
            { PolicyAtDelivery = i.PolicyAtDelivery };
    }

    // ---------- the link thread ----------

    private void LinkLoop()
    {
        while (!_stop)
        {
            try
            {
                HandleCancellations();
                if (!_sink.Available)
                {
                    FailOpenFiles("the phone disconnected");
                    SetOnLink(null);
                    _wake.WaitOne(500);
                    continue;
                }
                RetryOrphans();
                if (!_scheduler.TryDispatch(0, Now, out var grant, Eligible))
                {
                    SetOnLink(null);
                    _wake.WaitOne(500);
                    continue;
                }
                Serve(grant);
            }
            catch (Exception e) when (!_stop)
            {
                // Nothing in the loop should reach here; if something does, it is logged and the queue keeps moving.
                Log?.Invoke($"transfer link: {e.GetType().Name}: {e.Message}");
                Thread.Sleep(200);
            }
        }
    }

    // Admission control: a file not yet in progress may only be chosen while there is room for another one.
    private bool Eligible(JobState job) => ItemOf(job) is { } item && (item.Open is not null || Volatile.Read(ref _openCount) < MaxOpen);

    // Called from inside the scheduler's own lock, so it must not take the table lock: Enqueue holds the
    // table lock while it calls the scheduler, and the two orders together could deadlock.
    private Item? ItemOf(JobState job) => _byId.TryGetValue(job.Job.Id, out var item) ? item : null;

    private Item[] ItemsUnlocked() { using (_table.Acquire()) return _items.ToArray(); }

    private void SetOnLink(Item? item)
    {
        if (ReferenceEquals(_onLink, item)) return;
        using (_table.Acquire()) _onLink = item;
    }

    private void Serve(ChunkGrant grant)
    {
        var dispatched = Now;
        var item = ItemOf(grant.State);
        using (_table.Acquire())
        {
            if (grant.Preempted is not null && _gantt.Count > 0) _gantt[^1] = _gantt[^1] with { Preempted = true };
            _onLink = item;
        }
        if (item is null) { _scheduler.Cancel(grant.State, Now); return; } // cleared while queued

        try
        {
            if (item.Open is null) OpenFileOnPhone(item);
            var open = item.Open!;
            if (grant.Length > 0)
            {
                var chunk = open.Handoff.Take(item.Cancel.Token)
                            ?? throw new IOException(open.Handoff.Failure?.Message ?? "the file is shorter than when it was added");
                try
                {
                    if (chunk.Length != grant.Length) throw new IOException("the file changed while it was being sent");
                    open.Writer.Write(chunk.Data.Span);
                }
                finally { open.Handoff.Release(); }
            }

            var last = grant.ChunkIndex == grant.State.ChunkCount - 1;
            if (last)
            {
                if (open.Pipeline is not null)
                {
                    // The reader must now be at the end of the file. A further chunk means the file grew.
                    if (open.Handoff.Take(item.Cancel.Token) is not null) throw new IOException("the file grew while it was being sent");
                    if (open.Handoff.Failure is { } failure) throw new IOException(failure.Message, failure);
                    open.Pipeline.Join();
                }
                open.Writer.Finish();
            }

            var end = Now;
            _scheduler.Complete(grant, end);
            using (_table.Acquire())
            {
                item.BytesSent += grant.Length;
                AddToChart(item.Id, dispatched, end);
                if (last)
                {
                    item.LocalHash = Convert.ToHexStringLower(open.Result?.ContentHash ?? SHA256.HashData([]));
                    item.State = SendState.Verifying;
                    item.PolicyAtDelivery = SendPolicies.Find(_policyKey).Label;
                    item.Open = null;
                    _onLink = null;
                }
            }
            if (last)
            {
                open.Stream?.Dispose();
                Interlocked.Decrement(ref _openCount);
                var finished = item;
                StartThread(() => Verify(finished), "transfer-verify");
            }
            else if (grant.Length > 0 && YieldToInteractive?.Invoke() == true)
            {
                // The rest is taken after the chunk was reported complete, so it shows on the chart as
                // idle link and is counted as waiting, not as service.
                Interlocked.Increment(ref _yields);
                _yielding = true;
                try { item.Cancel.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(Math.Clamp((end - dispatched) * 2, 0.02, 1.0))); }
                finally { _yielding = false; }
            }
        }
        catch (Exception e)
        {
            using (_table.Acquire()) AddToChart(item.Id, dispatched, Now);
            Fail(item, e is OperationCanceledException || item.CancelRequested ? null : e.Message);
        }
    }

    // Called with the table lock held. Consecutive chunks of one file are one block of the chart.
    private void AddToChart(int id, double start, double end)
    {
        if (_gantt.Count > 0 && _gantt[^1].JobId == id && !_gantt[^1].Preempted && start - _gantt[^1].End < 0.05)
            _gantt[^1] = _gantt[^1] with { End = end };
        else _gantt.Add(new GanttSlice(id, start, end, false));
        if (_gantt.Count > 4000) _gantt.RemoveRange(0, 1000);
    }

    private void OpenFileOnPhone(Item item)
    {
        string remote;
        // Choosing a free name must not interleave with a finished file being renamed (see Verify).
        using (_folder.Acquire()) remote = _sink.Reserve(item.Name);
        using (_table.Acquire()) { item.RemoteName = remote; item.State = SendState.Sending; }

        var open = new OpenFile { Writer = _sink.OpenWriter(remote, $"send {item.Id}") };
        using (_table.Acquire()) item.Open = open;
        Interlocked.Increment(ref _openCount);
        if (item.Size == 0) return; // nothing to read: closing the writer's input leaves an empty file

        open.Stream = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
        if (open.Stream.Length != item.Size) throw new IOException("the file changed after it was added");
        var first = true;
        var pipeline = new ChunkPipeline(_pool, () =>
        {
            // The pipeline asks for its read-to-hash buffer first, then hash-to-send.
            var counters = first ? open.ReadToHashCounters : open.HashToSendCounters;
            first = false;
            return SemaphoreBuffers
                ? new SemaphoreBoundedBuffer<Chunk>(StageCapacity, Buffers, counters)
                : new MonitorBoundedBuffer<Chunk>(StageCapacity, Buffers, counters);
        })
        {
            HashContent = true,
            ThreadPrefix = $"transfer-{item.Id}-",
            BuffersCreated = (a, b) => { open.ReadToHash = a; open.HashToSend = b; },
        };
        var token = item.Cancel.Token;
        open.Pipeline = StartThread(() =>
        {
            try
            {
                open.Result = pipeline.Run(open.Stream, chunk => open.Handoff.Offer(chunk, token), token);
                open.Handoff.End(null);
            }
            catch (Exception e) { open.Handoff.End(e); }
        }, $"transfer-{item.Id}-pipeline");
    }

    private void HandleCancellations()
    {
        foreach (var item in ItemsUnlocked())
            if (item.CancelRequested && item.State is SendState.Queued or SendState.Sending) Fail(item, null);
    }

    private void FailOpenFiles(string reason)
    {
        foreach (var item in ItemsUnlocked())
            if (item.Open is not null) Fail(item, reason);
    }

    /// <summary>Ends a file that will not be delivered. A null reason means the user cancelled it.</summary>
    private void Fail(Item item, string? reason)
    {
        _scheduler.Cancel(item.Job, Now);
        OpenFile? open;
        string? remote;
        using (_table.Acquire())
        {
            if (item.State is SendState.Done or SendState.Failed or SendState.Cancelled) return;
            open = item.Open;
            item.Open = null;
            remote = item.RemoteName;
            item.State = reason is null ? SendState.Cancelled : SendState.Failed;
            item.Error = reason;
            if (ReferenceEquals(_onLink, item)) _onLink = null;
        }
        if (open is not null)
        {
            item.Cancel.Cancel();          // stops the pipeline's threads
            open.Writer.Abort();
            open.Pipeline?.Join(5000);
            open.Stream?.Dispose();
            Interlocked.Decrement(ref _openCount);
        }
        // Nothing of an unfinished file may stay on the phone. If the phone has gone, try again when it is back.
        if (remote is not null && !(_sink.Available && _sink.Discard(remote)))
            using (_table.Acquire()) _orphans.Add(remote);
        Log?.Invoke(reason is null ? $"transfer cancelled: {item.Name}" : $"transfer failed: {item.Name}: {reason}");
        Finished?.Invoke(View(item, null, Now));
    }

    private void RetryOrphans()
    {
        string[] orphans;
        using (_table.Acquire()) { if (_orphans.Count == 0) return; orphans = [.. _orphans]; _orphans.Clear(); }
        foreach (var remote in orphans)
            if (!_sink.Discard(remote)) using (_table.Acquire()) _orphans.Add(remote);
            else Log?.Invoke($"removed the unfinished copy of {remote} from the phone");
    }

    // Runs on a thread of its own, so checking one file never holds up sending the next.
    private void Verify(Item item)
    {
        var watch = Stopwatch.StartNew();
        string? failure = null;
        try
        {
            var remote = _sink.Hash(item.RemoteName!, item.Size);
            var matched = string.Equals(remote, item.LocalHash, StringComparison.OrdinalIgnoreCase);
            using (_table.Acquire()) item.HashMatched = matched;
            if (!matched) failure = "the copy on the phone does not match the original (SHA-256 differs); it was removed";
            else using (_folder.Acquire()) _sink.Commit(item.RemoteName!);
        }
        catch (Exception e) { failure = "could not be checked: " + e.Message; }

        if (failure is not null && !_sink.Discard(item.RemoteName!))
            using (_table.Acquire()) _orphans.Add(item.RemoteName!);
        SendView view;
        using (_table.Acquire())
        {
            item.VerifySeconds = watch.Elapsed.TotalSeconds;
            item.State = failure is null ? SendState.Done : SendState.Failed;
            item.Error = failure;
            view = View(item, null, Now);
        }
        Log?.Invoke(failure is null
            ? $"sent {item.Name} as {item.RemoteName}: {item.Size:N0} bytes, SHA-256 matches, waited {view.Waiting:0.00} s, turnaround {view.Turnaround:0.00} s"
            : $"transfer failed: {item.Name}: {failure}");
        Finished?.Invoke(view);
        _wake.Set();
    }

    public void Dispose()
    {
        _stop = true;
        foreach (var item in ItemsUnlocked()) { item.Cancel.Cancel(); item.Open?.Writer.Abort(); }
        _wake.Set();
        _link?.Join(3000);
    }
}
