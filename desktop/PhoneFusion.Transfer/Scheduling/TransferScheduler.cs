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

    public bool HasUndispatched => NextChunk < ChunkCount;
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

    public ISchedulingPolicy Policy { get; }

    public TransferScheduler(ISchedulingPolicy policy, int chunkSize = 1024 * 1024)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(chunkSize, 1);
        Policy = policy;
        _chunkSize = chunkSize;
    }

    public IReadOnlyList<JobState> Jobs { get { lock (_lock) return _jobs.ToArray(); } }
    public bool AllDone { get { lock (_lock) return _jobs.All(j => j.IsDone); } }

    /// <param name="alreadyDone">For a resumed transfer: one flag per chunk the receiver already holds.</param>
    public JobState Submit(TransferJob job, IReadOnlyList<bool>? alreadyDone = null)
    {
        var state = new JobState(job, _chunkSize, alreadyDone);
        lock (_lock) _jobs.Add(state);
        return state;
    }

    /// <summary>Gives <paramref name="worker"/> its next chunk, or returns false when nothing is ready.</summary>
    public bool TryDispatch(int worker, double now, out ChunkGrant grant)
    {
        lock (_lock)
        {
            JobState? job = null;
            var quantum = 0;
            if (_running.TryGetValue(worker, out var current) && current.Job.HasUndispatched && current.QuantumLeft > 0)
                (job, quantum) = current;

            if (job is null)
            {
                var ready = _jobs.Where(j => j.HasUndispatched).ToList();
                if (ready.Count == 0) { _running.Remove(worker); grant = default; return false; }
                job = Policy.Select(ready, now);
                quantum = Policy.QuantumChunks;
            }

            var index = job.NextChunk++;
            job.SkipDone();
            _running[worker] = (job, quantum - 1);
            job.FirstDispatch ??= now;
            if (job.InFlight++ == 0) job.ActiveSince = now;
            job.LastServedTick = ++_tick;
            job.LastServedTime = now;
            grant = new ChunkGrant(job, index, job.ChunkLength(index));
            return true;
        }
    }

    /// <summary>Reports that a granted chunk has been delivered and verified.</summary>
    public void Complete(ChunkGrant grant, double now)
    {
        lock (_lock)
        {
            var job = grant.State;
            job.CompletedChunks++;
            job.QueuedAt = now;
            if (--job.InFlight == 0) job.ActiveTime += now - job.ActiveSince;
            if (job.IsDone) job.Completion = now;
        }
    }
}
