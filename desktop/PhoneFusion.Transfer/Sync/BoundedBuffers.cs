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

    public MonitorBoundedBuffer(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _ring = new T[capacity];
    }

    public int Capacity => _ring.Length;
    public int Count { get { lock (_lock) return _count; } }

    public bool Put(T item, CancellationToken token = default)
    {
        using var wake = token.Register(PulseAll);
        lock (_lock)
        {
            while (_count == _ring.Length && !_completed)
            {
                token.ThrowIfCancellationRequested();
                Monitor.Wait(_lock);
            }
            token.ThrowIfCancellationRequested();
            if (_completed) return false;

            _ring[(_head + _count) % _ring.Length] = item;
            _count++;
            Monitor.PulseAll(_lock); // a consumer may be waiting for "not empty"
            return true;
        }
    }

    public bool Take(out T item, CancellationToken token = default)
    {
        using var wake = token.Register(PulseAll);
        lock (_lock)
        {
            while (_count == 0 && !_completed)
            {
                token.ThrowIfCancellationRequested();
                Monitor.Wait(_lock);
            }
            if (_count == 0) { item = default!; return false; } // completed and drained
            token.ThrowIfCancellationRequested();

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

    public SemaphoreBoundedBuffer(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        Capacity = capacity;
        _slots = new SemaphoreSlim(capacity, capacity);
        _items = new SemaphoreSlim(0, capacity);
    }

    public int Capacity { get; }
    public int Count { get { lock (_mutex) return _queue.Count; } }

    public bool Put(T item, CancellationToken token = default)
    {
        if (_completed.IsCancellationRequested) return false;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _completed.Token);
        try { _slots.Wait(linked.Token); }                       // P(slots)
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return false; }

        lock (_mutex)
        {
            if (_completed.IsCancellationRequested) { _slots.Release(); return false; }
            _queue.Enqueue(item);
        }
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
                try { _items.Wait(linked.Token); acquired = true; }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { continue; }
            }
            lock (_mutex) item = _queue.Dequeue();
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
