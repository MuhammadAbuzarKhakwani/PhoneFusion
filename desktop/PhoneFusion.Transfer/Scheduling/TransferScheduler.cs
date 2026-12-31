namespace PhoneFusion.Transfer.Scheduling;

/// <summary>One file to transfer. In scheduling terms this is the process; its size is the burst.</summary>
/// <param name="Priority">Larger is more urgent.</param>
/// <param name="Arrival">Seconds since the start of the run.</param>
public sealed record TransferJob(int Id, string Name, long SizeBytes, int Priority = 0, double Arrival = 0);

/// <summary>Scheduler bookkeeping for one job, including everything needed for the textbook metrics.</summary>
public sealed class JobState
{
    public TransferJob Job { get; }
    public int ChunkCount { get; }
    public int NextChunk { get; internal set; }
    public int CompletedChunks { get; internal set; }
    public int InFlight { get; internal set; }
    public double? FirstDispatch { get; internal set; }
    public double? Completion { get; internal set; }
    /// <summary>Time during which at least one chunk of this job was on the link.</summary>
    public double ActiveTime { get; internal set; }
    /// <summary>When the job last joined the ready queue: its arrival, or the end of its latest chunk.</summary>
    public double QueuedAt { get; internal set; }
    internal double ActiveSince;
    internal long LastServedTick;
    internal double LastServedTime;
    private readonly int _chunkSize;

    private readonly IReadOnlyList<bool>? _alreadyDone;

    internal JobState(TransferJob job, int chunkSize, IReadOnlyList<bool>? alreadyDone = null)
    {
        Job = job;
        _chunkSize = chunkSize;
        ChunkCount = (int)Math.Max(1, (job.SizeBytes + chunkSize - 1) / chunkSize);
        LastServedTime = job.Arrival;
        QueuedAt = job.Arrival;
        if (alreadyDone is not null && alreadyDone.Count == ChunkCount)
        {
            // A resumed transfer: chunks the receiver already holds are never dispatched.
            _alreadyDone = alreadyDone;
            CompletedChunks = alreadyDone.Count(done => done);
            SkipDone();
            if (IsDone) { FirstDispatch = job.Arrival; Completion = job.Arrival; }
        }
    }

    internal void SkipDone()
    {
        while (_alreadyDone is not null && NextChunk < ChunkCount && _alreadyDone[NextChunk]) NextChunk++;
    }

    /// <summary>Withdrawn before it finished (cancelled by the user, or failed). It is never dispatched again.</summary>
    public bool Cancelled { get; internal set; }
    /// <summary>Times the link was given to another job while this one still had chunks to send.</summary>
    public int Preemptions { get; internal set; }

    public bool HasUndispatched => !Cancelled && NextChunk < ChunkCount;
    public bool IsDone => CompletedChunks == ChunkCount;
    public long RemainingBytes => Math.Max(0, Job.SizeBytes - (long)NextChunk * _chunkSize);

    public int ChunkLength(int index) =>
        index < ChunkCount - 1 ? _chunkSize : (int)(Job.SizeBytes - (long)(ChunkCount - 1) * _chunkSize);

    // Metrics, defined as in the course text.
    public double ResponseTime => (FirstDispatch ?? double.NaN) - Job.Arrival;
    public double TurnaroundTime => (Completion ?? double.NaN) - Job.Arrival;
    public double WaitingTime => TurnaroundTime - ActiveTime;
}

/// <summary>Permission for one worker to send one chunk.</summary>
public readonly record struct ChunkGrant(JobState State, int ChunkIndex, int Length)
{
    /// <summary>True when the policy was consulted for this chunk; false when the job is continuing inside its quantum.</summary>
    public bool Selected { get; init; }
    /// <summary>The job that was on this worker before and still had chunks left: it was pre-empted by this grant.</summary>
    public JobState? Preempted { get; init; }
    public TransferJob Job => State.Job;
}

/// <summary>
/// The transfer scheduler (OS3). File chunks are the unit of work and each worker connection is a
/// processor. The policy is consulted whenever a worker needs a job: when it has none, when its job has
/// no chunks left to hand out, or when its quantum has run out. Decisions are only taken at chunk
/// boundaries, so "pre-emption" never abandons a chunk that is already on the wire.
/// Thread-safe: workers call <see cref="TryDispatch"/> and <see cref="Complete"/> concurrently.
/// </summary>
public sealed class TransferScheduler
{
    private readonly object _lock = new();
    private readonly List<JobState> _jobs = [];
    private readonly Dictionary<int, (JobState Job, int QuantumLeft)> _running = [];
    private readonly int _chunkSize;
    private long _tick;

    private ISchedulingPolicy _policy;
    private int _contextSwitches, _preemptions;

    public ISchedulingPolicy Policy { get { lock (_lock) return _policy; } }

    /// <summary>Dispatches that gave a worker a different job from the one it served last.</summary>
    public int ContextSwitches { get { lock (_lock) return _contextSwitches; } }
    /// <summary>Context switches that took the link from a job that still had chunks to send.</summary>
    public int Preemptions { get { lock (_lock) return _preemptions; } }

    /// <summary>
    /// Changes the policy while jobs are queued. Every worker's remaining quantum is dropped, so the new
    /// policy is asked at the next chunk boundary; a chunk already on the link is never abandoned.
    /// </summary>
    public void SetPolicy(ISchedulingPolicy policy)
    {
        lock (_lock)
        {
            _policy = policy;
            foreach (var worker in _running.Keys.ToList()) _running[worker] = (_running[worker].Job, 0);
        }
    }

    /// <summary>
    /// Withdraws a job that has not finished. A chunk of it that is on the link is written off: its
    /// time still counts as service, but the job will not be chosen again and never gets a completion time.
    /// </summary>
    public void Cancel(JobState job, double now)
    {
        lock (_lock)
        {
            if (job.IsDone || job.Cancelled) return;
            job.Cancelled = true;
            if (job.InFlight > 0) { job.ActiveTime += now - job.ActiveSince; job.InFlight = 0; }
        }
    }

    public TransferScheduler(ISchedulingPolicy policy, int chunkSize = 1024 * 1024)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(chunkSize, 1);
        _policy = policy;
        _chunkSize = chunkSize;
    }

    public IReadOnlyList<JobState> Jobs { get { lock (_lock) return _jobs.ToArray(); } }
    public bool AllDone { get { lock (_lock) return _jobs.All(j => j.IsDone || j.Cancelled); } }

    /// <param name="alreadyDone">For a resumed transfer: one flag per chunk the receiver already holds.</param>
    public JobState Submit(TransferJob job, IReadOnlyList<bool>? alreadyDone = null)
    {
        var state = new JobState(job, _chunkSize, alreadyDone);
        lock (_lock) _jobs.Add(state);
        return state;
    }

    /// <summary>Gives <paramref name="worker"/> its next chunk, or returns false when nothing is ready.</summary>
    /// <param name="eligible">
    /// Admission control: if given, only jobs it accepts may be chosen. The caller uses it to limit how
    /// many jobs are in progress at once (the degree of multiprogramming).
    /// </param>
    public bool TryDispatch(int worker, double now, out ChunkGrant grant, Func<JobState, bool>? eligible = null)
    {
        lock (_lock)
        {
            JobState? job = null;
            var quantum = 0;
            var had = _running.TryGetValue(worker, out var current);
            if (had && current.Job.HasUndispatched && current.QuantumLeft > 0)
                (job, quantum) = current;

            var selected = job is null;
            JobState? preempted = null;
            if (job is null)
            {
                var ready = _jobs.Where(j => j.HasUndispatched && (eligible is null || eligible(j))).ToList();
                if (ready.Count == 0) { grant = default; return false; }
                job = _policy.Select(ready, now);
                quantum = _policy.QuantumChunks;
                if (had && !ReferenceEquals(current.Job, job))
                {
                    _contextSwitches++;
                    if (current.Job.HasUndispatched) { preempted = current.Job; preempted.Preemptions++; _preemptions++; }
                }
            }

            var index = job.NextChunk++;
            job.SkipDone();
            _running[worker] = (job, quantum - 1);
            job.FirstDispatch ??= now;
            if (job.InFlight++ == 0) job.ActiveSince = now;
            job.LastServedTick = ++_tick;
            job.LastServedTime = now;
            grant = new ChunkGrant(job, index, job.ChunkLength(index)) { Selected = selected, Preempted = preempted };
            return true;
        }
    }

    /// <summary>Reports that a granted chunk has been delivered and verified.</summary>
    public void Complete(ChunkGrant grant, double now)
    {
        lock (_lock)
        {
            var job = grant.State;
            if (job.Cancelled) return;
            job.CompletedChunks++;
            job.QueuedAt = now;
            if (--job.InFlight == 0) job.ActiveTime += now - job.ActiveSince;
            if (job.IsDone) job.Completion = now;
        }
    }
}
