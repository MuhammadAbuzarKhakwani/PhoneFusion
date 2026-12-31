namespace PhoneFusion.Transfer.Sync;

public sealed class LockOrderException(string message) : InvalidOperationException(message);

public sealed class DeadlockException(IReadOnlyList<string> cycle)
    : InvalidOperationException("deadlock: " + string.Join(" -> ", cycle))
{
    /// <summary>The wait-for cycle, as alternating thread and lock names.</summary>
    public IReadOnlyList<string> Cycle { get; } = cycle;
}

/// <summary>A lock with a fixed rank in the global order. Obtain one from <see cref="LockManager.Create"/>.</summary>
public sealed class RankedLock
{
    internal RankedLock(LockManager manager, string name, int rank)
    {
        Manager = manager;
        Name = name;
        Rank = rank;
    }

    internal LockManager Manager { get; }
    public string Name { get; }
    public int Rank { get; }
    internal Thread? Owner;
    internal long Acquisitions, Contended;

    /// <summary>Acquires the lock; dispose the result to release it.</summary>
    public IDisposable Acquire() => Manager.Acquire(this);
}

/// <summary>
/// The lock manager (OS7). It deals with deadlock in the two classic ways:
///
///   Prevention - every lock has a rank and a thread may only take locks in increasing rank. That makes
///   a circular wait impossible, which removes one of the four necessary conditions for deadlock.
///   With <see cref="EnforceOrder"/> on, a violation is reported at once, on the code path that
///   would only deadlock under unlucky timing.
///
///   Detection - with <see cref="DetectDeadlocks"/> on, the manager maintains the wait-for graph
///   (thread -> lock it waits for -> thread that owns it -> ...). A thread about to wait first checks
///   whether waiting would close a cycle; if so it is chosen as the victim and gets a
///   <see cref="DeadlockException"/> naming the whole cycle, instead of hanging for ever.
///
/// Detection is meant for debug builds and tests; the order rule is what protects release builds.
/// </summary>
public sealed class LockManager
{
    private readonly List<RankedLock> _locks = [];
    private long _orderRefusals, _deadlocks;

    /// <summary>Requests refused because they broke the rank order (prevention at work).</summary>
    public long OrderRefusals => Interlocked.Read(ref _orderRefusals);
    /// <summary>Wait-for cycles found (detection at work).</summary>
    public long DeadlocksDetected => Interlocked.Read(ref _deadlocks);

    /// <summary>
    /// The resource-allocation graph at this moment: every lock with its holder, and every thread that
    /// is waiting with the lock it waits for. A cycle through these edges is a deadlock.
    /// </summary>
    public LockGraph Snapshot()
    {
        lock (_graph)
            return new LockGraph(
                _locks.Select(l => new LockNode(l.Name, l.Rank, l.Owner is null ? null : NameOf(l.Owner), l.Acquisitions, l.Contended)).ToList(),
                _waitingFor.Select(w => new WaitEdge(NameOf(w.Key), w.Value.Name)).ToList());
    }

    private readonly object _graph = new();
    private readonly Dictionary<Thread, RankedLock> _waitingFor = [];
    private readonly Dictionary<Thread, List<RankedLock>> _held = [];

    public bool EnforceOrder { get; set; } = true;
    public bool DetectDeadlocks { get; set; } = true;

    /// <summary>Raised when a wait-for cycle is found, before the victim's exception is thrown.</summary>
    public event Action<IReadOnlyList<string>>? DeadlockDetected;

    public RankedLock Create(string name, int rank)
    {
        var created = new RankedLock(this, name, rank);
        lock (_graph) _locks.Add(created);
        return created;
    }

    internal IDisposable Acquire(RankedLock wanted)
    {
        var me = Thread.CurrentThread;
        lock (_graph)
        {
            if (!_held.TryGetValue(me, out var mine)) _held[me] = mine = [];

            if (mine.Contains(wanted))
                throw new LockOrderException($"'{wanted.Name}' is already held by this thread (locks are not re-entrant)");
            if (EnforceOrder && mine.Count > 0 && mine.Max(l => l.Rank) >= wanted.Rank)
            {
                var highest = mine.MaxBy(l => l.Rank)!;
                Interlocked.Increment(ref _orderRefusals);
                throw new LockOrderException(
                    $"lock order violation: '{wanted.Name}' (rank {wanted.Rank}) requested while holding '{highest.Name}' (rank {highest.Rank}); locks must be taken in increasing rank");
            }

            if (wanted.Owner is not null) wanted.Contended++;
            while (wanted.Owner is not null)
            {
                _waitingFor[me] = wanted;
                if (DetectDeadlocks && FindCycle(me) is { } cycle)
                {
                    // Raised while the closing edge is still in the graph, so a listener that takes a
                    // snapshot sees the whole cycle.
                    Interlocked.Increment(ref _deadlocks);
                    try { DeadlockDetected?.Invoke(cycle); }
                    finally { _waitingFor.Remove(me); }
                    throw new DeadlockException(cycle);
                }
                Monitor.Wait(_graph);
            }
            _waitingFor.Remove(me);
            wanted.Owner = me;
            wanted.Acquisitions++;
            mine.Add(wanted);
        }
        return new Releaser(this, wanted);
    }

    // Follow thread -> wanted lock -> its owner -> the lock that owner wants ... A return to the starting
    // thread is a cycle. Each thread waits for at most one lock, so the walk is a simple chain.
    private List<string>? FindCycle(Thread start)
    {
        var path = new List<string>();
        var thread = start;
        var steps = 0;
        while (_waitingFor.TryGetValue(thread, out var wanted) && steps++ <= _waitingFor.Count)
        {
            path.Add(NameOf(thread));
            path.Add(wanted.Name);
            var owner = wanted.Owner;
            if (owner is null) return null;
            if (owner == start) { path.Add(NameOf(start)); return path; }
            thread = owner;
        }
        return null;
    }

    private static string NameOf(Thread thread) => thread.Name ?? $"thread {thread.ManagedThreadId}";

    private void Release(RankedLock held)
    {
        lock (_graph)
        {
            if (held.Owner != Thread.CurrentThread)
                throw new SynchronizationLockException($"'{held.Name}' released by a thread that does not own it");
            held.Owner = null;
            var mine = _held[Thread.CurrentThread];
            mine.Remove(held);
            if (mine.Count == 0) _held.Remove(Thread.CurrentThread);
            Monitor.PulseAll(_graph);
        }
    }

    private sealed class Releaser(LockManager manager, RankedLock held) : IDisposable
    {
        private int _released;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0) manager.Release(held);
        }
    }
}

/// <summary>One lock in a <see cref="LockGraph"/>: who holds it now (null if free) and how often it was taken and waited for.</summary>
public sealed record LockNode(string Name, int Rank, string? Holder, long Acquisitions, long Contended);

/// <summary>A thread waiting for a lock.</summary>
public sealed record WaitEdge(string Thread, string Lock);

public sealed record LockGraph(IReadOnlyList<LockNode> Locks, IReadOnlyList<WaitEdge> Waits)
{
    /// <summary>Every thread that appears in the graph, holders first, in a stable order.</summary>
    public IReadOnlyList<string> Threads =>
        Locks.Where(l => l.Holder is not null).Select(l => l.Holder!).Concat(Waits.Select(w => w.Thread)).Distinct().ToList();
}

/// <summary>
/// The tie-break rule for operations both devices can start at the same moment (each offers a file to
/// the other, each changes the clipboard). Both sides evaluate the same comparison of the two device
/// identifiers and so reach the same answer without exchanging a message: one proceeds, one yields.
/// </summary>
public static class TieBreak
{
    public static bool LocalGoesFirst(string localDeviceId, string remoteDeviceId)
    {
        var order = string.CompareOrdinal(localDeviceId, remoteDeviceId);
        if (order == 0) throw new ArgumentException("the two devices have the same identifier");
        return order < 0;
    }
}
