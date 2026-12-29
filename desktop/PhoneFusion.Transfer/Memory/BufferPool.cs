namespace PhoneFusion.Transfer.Memory;

/// <summary>
/// A fixed pool of equally sized buffers (OS5). Chunks borrow a buffer and return it, so a transfer of
/// any size uses a bounded amount of memory and puts no load on the garbage collector. When every
/// buffer is in use the caller waits; with the bounded buffers this is what turns a slow disk or a
/// slow link into back-pressure instead of memory growth.
/// </summary>
public sealed class BufferPool
{
    private readonly Stack<byte[]> _free;
    private readonly object _lock = new();
    private long _rents, _waits;
    private int _inUse, _peak;

    public int BufferSize { get; }
    public int BufferCount { get; }

    public BufferPool(int bufferCount, int bufferSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(bufferCount, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(bufferSize, 1);
        BufferCount = bufferCount;
        BufferSize = bufferSize;
        _free = new Stack<byte[]>(bufferCount);
        for (var i = 0; i < bufferCount; i++) _free.Push(new byte[bufferSize]);
    }

    /// <summary>Total successful rents.</summary>
    public long Rents => Interlocked.Read(ref _rents);
    /// <summary>How many rents had to wait because the pool was empty.</summary>
    public long Waits => Interlocked.Read(ref _waits);
    public int InUse { get { lock (_lock) return _inUse; } }
    /// <summary>The largest number of buffers in use at once. Can never exceed <see cref="BufferCount"/>.</summary>
    public int PeakInUse { get { lock (_lock) return _peak; } }

    public PooledBuffer Rent(CancellationToken token = default)
    {
        using var wake = token.Register(() => { lock (_lock) Monitor.PulseAll(_lock); });
        lock (_lock)
        {
            if (_free.Count == 0) _waits++;
            while (_free.Count == 0)
            {
                token.ThrowIfCancellationRequested();
                Monitor.Wait(_lock);
            }
            token.ThrowIfCancellationRequested();
            _rents++;
            _inUse++;
            if (_inUse > _peak) _peak = _inUse;
            return new PooledBuffer(this, _free.Pop());
        }
    }

    internal void Return(byte[] buffer)
    {
        lock (_lock)
        {
            _free.Push(buffer);
            _inUse--;
            Monitor.Pulse(_lock);
        }
    }
}

/// <summary>A buffer on loan from a <see cref="BufferPool"/>. Disposing it returns it; double return is harmless.</summary>
public sealed class PooledBuffer : IDisposable
{
    private BufferPool? _pool;
    public byte[] Array { get; }

    internal PooledBuffer(BufferPool pool, byte[] array)
    {
        _pool = pool;
        Array = array;
    }

    public void Dispose() => Interlocked.Exchange(ref _pool, null)?.Return(Array);
}
