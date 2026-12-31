namespace PhoneFusion.Transfer.Sync;

/// <summary>
/// The classic bounded buffer (OS4): a fixed-capacity queue shared by producer and consumer threads.
/// A producer blocks while the buffer is full; a consumer blocks while it is empty. That blocking is
/// the back-pressure that stops a fast stage from flooding a slow one.
/// </summary>
public interface IBoundedBuffer<T>
{
    int Capacity { get; }
    int Count { get; }

    /// <summary>Adds an item, waiting for space. Returns false if the buffer was completed.</summary>
    bool Put(T item, CancellationToken token = default);

    /// <summary>Removes the oldest item, waiting for one. Returns false once completed and empty.</summary>
    bool Take(out T item, CancellationToken token = default);

    /// <summary>No more items will be added. Wakes every waiting thread so each can finish.</summary>
    void Complete();
}

/// <summary>
/// What a bounded buffer has done and is doing, for the live views. Several buffers may share one
/// set of counters. A "wait" is counted once for each Put that found the buffer full, or Take that
/// found it empty, and so had to block: producer waits are back-pressure at work.
/// </summary>
public sealed class BufferCounters
{
    private long _puts, _takes, _producerWaits, _consumerWaits;
    private int _producersWaiting, _consumersWaiting;

    public long Puts => Interlocked.Read(ref _puts);
    public long Takes => Interlocked.Read(ref _takes);
    public long ProducerWaits => Interlocked.Read(ref _producerWaits);
    public long ConsumerWaits => Interlocked.Read(ref _consumerWaits);
    /// <summary>Producer threads blocked on a full buffer at this moment.</summary>
    public int ProducersWaiting => Volatile.Read(ref _producersWaiting);
    /// <summary>Consumer threads blocked on an empty buffer at this moment.</summary>
    public int ConsumersWaiting => Volatile.Read(ref _consumersWaiting);

    internal void Put() => Interlocked.Increment(ref _puts);
    internal void Taken() => Interlocked.Increment(ref _takes);
    internal void ProducerBlocks() { Interlocked.Increment(ref _producerWaits); Interlocked.Increment(ref _producersWaiting); }
    internal void ProducerResumes() => Interlocked.Decrement(ref _producersWaiting);
    internal void ConsumerBlocks() { Interlocked.Increment(ref _consumerWaits); Interlocked.Increment(ref _consumersWaiting); }
    internal void ConsumerResumes() => Interlocked.Decrement(ref _consumersWaiting);
}

/// <summary>
/// Bounded buffer built from one mutex and a condition variable (a monitor).
/// Waiters re-check their condition in a loop after every wake-up, as a monitor requires.
/// Deliberately does not use any library queue-with-blocking type.
/// </summary>
public sealed class MonitorBoundedBuffer<T> : IBoundedBuffer<T>
{
    private readonly T[] _ring;
    private readonly object _lock = new();
    private int _head, _count;
    private bool _completed;

    private readonly BufferCounters[] _counters;

    public MonitorBoundedBuffer(int capacity, params BufferCounters[] counters)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _ring = new T[capacity];
        _counters = counters;
    }

    public int Capacity => _ring.Length;
    public int Count { get { lock (_lock) return _count; } }

    public bool Put(T item, CancellationToken token = default)
    {
        using var wake = token.Register(PulseAll);
        lock (_lock)
        {
            if (_count == _ring.Length && !_completed)
            {
                foreach (var c in _counters) c.ProducerBlocks();
                try
                {
                    while (_count == _ring.Length && !_completed)
                    {
                        token.ThrowIfCancellationRequested();
                        Monitor.Wait(_lock);
                    }
                }
                finally { foreach (var c in _counters) c.ProducerResumes(); }
            }
            token.ThrowIfCancellationRequested();
            if (_completed) return false;

            _ring[(_head + _count) % _ring.Length] = item;
            _count++;
            foreach (var c in _counters) c.Put();
            Monitor.PulseAll(_lock); // a consumer may be waiting for "not empty"
            return true;
        }
    }

    public bool Take(out T item, CancellationToken token = default)
    {
        using var wake = token.Register(PulseAll);
        lock (_lock)
        {
            if (_count == 0 && !_completed)
            {
                foreach (var c in _counters) c.ConsumerBlocks();
                try
                {
                    while (_count == 0 && !_completed)
                    {
                        token.ThrowIfCancellationRequested();
                        Monitor.Wait(_lock);
                    }
                }
                finally { foreach (var c in _counters) c.ConsumerResumes(); }
            }
            if (_count == 0) { item = default!; return false; } // completed and drained
            token.ThrowIfCancellationRequested();
            foreach (var c in _counters) c.Taken();

            item = _ring[_head];
            _ring[_head] = default!;
            _head = (_head + 1) % _ring.Length;
            _count--;
            Monitor.PulseAll(_lock); // a producer may be waiting for "not full"
            return true;
        }
    }

    public void Complete()
    {
        lock (_lock) { _completed = true; Monitor.PulseAll(_lock); }
    }

    // The cancellation callback takes the lock before signalling, so a waiter that has just checked
    // the token and is about to wait cannot miss the wake-up.
    private void PulseAll()
    {
        lock (_lock) Monitor.PulseAll(_lock);
    }
}

/// <summary>
/// The same buffer in Dijkstra's formulation: two counting semaphores and a mutex.
/// "slots" counts free places (producers wait on it); "items" counts filled places (consumers wait on it).
/// </summary>
public sealed class SemaphoreBoundedBuffer<T> : IBoundedBuffer<T>
{
    private readonly Queue<T> _queue = new();
    private readonly object _mutex = new();
    private readonly SemaphoreSlim _slots, _items;
    private readonly CancellationTokenSource _completed = new();

    private readonly BufferCounters[] _counters;

    public SemaphoreBoundedBuffer(int capacity, params BufferCounters[] counters)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        Capacity = capacity;
        _counters = counters;
        _slots = new SemaphoreSlim(capacity, capacity);
        _items = new SemaphoreSlim(0, capacity);
    }

    public int Capacity { get; }
    public int Count { get { lock (_mutex) return _queue.Count; } }

    public bool Put(T item, CancellationToken token = default)
    {
        if (_completed.IsCancellationRequested) return false;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _completed.Token);
        if (!_slots.Wait(0))                                     // P(slots); blocks only when the buffer is full
        {
            foreach (var c in _counters) c.ProducerBlocks();
            try { _slots.Wait(linked.Token); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { return false; }
            finally { foreach (var c in _counters) c.ProducerResumes(); }
        }

        lock (_mutex)
        {
            if (_completed.IsCancellationRequested) { _slots.Release(); return false; }
            _queue.Enqueue(item);
        }
        foreach (var c in _counters) c.Put();
        _items.Release();                                        // V(items)
        return true;
    }

    public bool Take(out T item, CancellationToken token = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _completed.Token);
        while (true)
        {
            // After completion, items already in the buffer must still be handed out.
            var acquired = _items.Wait(0);                       // P(items), without blocking
            if (!acquired)
            {
                if (_completed.IsCancellationRequested) { item = default!; return false; }
                foreach (var c in _counters) c.ConsumerBlocks();
                try { _items.Wait(linked.Token); acquired = true; }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { continue; }
                finally { foreach (var c in _counters) c.ConsumerResumes(); }
            }
            lock (_mutex) item = _queue.Dequeue();
            foreach (var c in _counters) c.Taken();
            _slots.Release();                                    // V(slots)
            return true;
        }
    }

    public void Complete() => _completed.Cancel();
}

/// <summary>
/// The same ring with the guard removed. Exists only to demonstrate the race condition the guard
/// prevents (see the "race" command of PhoneFusion.Experiments). Never used by the product.
/// </summary>
public sealed class UnguardedBuffer<T>(int capacity)
{
    private readonly T[] _ring = new T[capacity];
    private int _head, _count;

    public bool TryPut(T item)
    {
        if (_count == _ring.Length) return false;
        _ring[(_head + _count) % _ring.Length] = item; // another thread can run between these lines
        _count++;
        return true;
    }

    public bool TryTake(out T item)
    {
        if (_count == 0) { item = default!; return false; }
        item = _ring[_head];
        _head = (_head + 1) % _ring.Length;
        _count--;
        return true;
    }
}
