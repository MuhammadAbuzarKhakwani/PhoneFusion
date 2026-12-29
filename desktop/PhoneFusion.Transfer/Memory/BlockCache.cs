namespace PhoneFusion.Transfer.Memory;

/// <summary>One fixed-size block of a remote file: the cache's "page".</summary>
public readonly record struct BlockKey(string File, long Block);

/// <summary>
/// A page-replacement policy. It sees only keys, never data, so exactly the same code runs inside the
/// live cache and inside the trace simulator used for experiment E11.
/// </summary>
public interface IReplacementPolicy
{
    string Name { get; }
    void Inserted(BlockKey key);
    void Accessed(BlockKey key);
    BlockKey ChooseVictim();
    void Removed(BlockKey key);
}

/// <summary>First in, first out: evict the block that has been resident longest, however often it is used.</summary>
public sealed class FifoPolicy : IReplacementPolicy
{
    private readonly LinkedList<BlockKey> _order = new();
    private readonly Dictionary<BlockKey, LinkedListNode<BlockKey>> _nodes = [];
    public string Name => "FIFO";
    public void Inserted(BlockKey key) => _nodes[key] = _order.AddLast(key);
    public void Accessed(BlockKey key) { }
    public BlockKey ChooseVictim() => _order.First!.Value;
    public void Removed(BlockKey key) { if (_nodes.Remove(key, out var node)) _order.Remove(node); }
}

/// <summary>Least recently used: evict the block whose last use is furthest in the past. Exact, but every hit updates the list.</summary>
public sealed class LruPolicy : IReplacementPolicy
{
    private readonly LinkedList<BlockKey> _order = new();
    private readonly Dictionary<BlockKey, LinkedListNode<BlockKey>> _nodes = [];
    public string Name => "LRU";
    public void Inserted(BlockKey key) => _nodes[key] = _order.AddLast(key);
    public void Accessed(BlockKey key)
    {
        var node = _nodes[key];
        _order.Remove(node);
        _order.AddLast(node);
    }
    public BlockKey ChooseVictim() => _order.First!.Value;
    public void Removed(BlockKey key) { if (_nodes.Remove(key, out var node)) _order.Remove(node); }
}

/// <summary>
/// Clock (second chance): blocks sit on a ring with one reference bit each. A hit only sets the bit.
/// The hand sweeps the ring; a block with its bit set has the bit cleared and is passed over once.
/// Approximates LRU while making a hit as cheap as setting a flag.
/// </summary>
public sealed class ClockPolicy : IReplacementPolicy
{
    private sealed class Frame(BlockKey key) { public BlockKey Key = key; public bool Referenced; }
    private readonly LinkedList<Frame> _ring = new();
    private readonly Dictionary<BlockKey, LinkedListNode<Frame>> _nodes = [];
    private LinkedListNode<Frame>? _hand;

    public string Name => "Clock";

    public void Inserted(BlockKey key)
    {
        // A new block goes just behind the hand, so it is the last to be examined.
        var node = _hand is null ? _ring.AddLast(new Frame(key)) : _ring.AddBefore(_hand, new Frame(key));
        _nodes[key] = node;
        _hand ??= node;
    }

    public void Accessed(BlockKey key) => _nodes[key].Value.Referenced = true;

    public BlockKey ChooseVictim()
    {
        while (_hand!.Value.Referenced)
        {
            _hand.Value.Referenced = false; // second chance
            _hand = _hand.Next ?? _ring.First;
        }
        return _hand.Value.Key;
    }

    public void Removed(BlockKey key)
    {
        if (!_nodes.Remove(key, out var node)) return;
        if (_hand == node) _hand = node.Next ?? _ring.First;
        _ring.Remove(node);
        if (_ring.Count == 0) _hand = null;
    }
}

/// <summary>Which blocks are resident, and the hit and miss counts. Holds no data. Not thread-safe by itself.</summary>
public sealed class CacheIndex(int capacity, IReplacementPolicy policy)
{
    private readonly HashSet<BlockKey> _resident = [];

    public int Capacity { get; } = capacity >= 1 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity));
    public IReplacementPolicy Policy { get; } = policy;
    public int Count => _resident.Count;
    public long Hits { get; private set; }
    public long Misses { get; private set; }
    public long Evictions { get; private set; }
    public double HitRatio => Hits + Misses == 0 ? 0 : (double)Hits / (Hits + Misses);

    public bool Contains(BlockKey key) => _resident.Contains(key);

    /// <summary>Records an access. Returns true on a hit. On a miss the block becomes resident, evicting one if full.</summary>
    public bool Touch(BlockKey key, out BlockKey? evicted)
    {
        evicted = null;
        if (_resident.Contains(key))
        {
            Hits++;
            Policy.Accessed(key);
            return true;
        }
        Misses++;
        if (_resident.Count == Capacity)
        {
            var victim = Policy.ChooseVictim();
            Policy.Removed(victim);
            _resident.Remove(victim);
            Evictions++;
            evicted = victim;
        }
        _resident.Add(key);
        Policy.Inserted(key);
        return false;
    }

    public void Remove(BlockKey key)
    {
        if (_resident.Remove(key)) Policy.Removed(key);
    }
}

/// <summary>
/// The block cache (OS5): keeps recently read blocks of remote files so the phone drive and thumbnails
/// do not fetch the same data twice. Thread-safe. Every access can be recorded as a trace for E11.
/// </summary>
public sealed class BlockCache(int capacityBlocks, IReplacementPolicy policy)
{
    private readonly CacheIndex _index = new(capacityBlocks, policy);
    private readonly Dictionary<BlockKey, byte[]> _data = [];
    private readonly object _lock = new();

    /// <summary>Called for every access, hit or miss. Attach an <see cref="AccessTrace"/> to record real workloads.</summary>
    public Action<BlockKey>? AccessObserver { get; set; }

    public long Hits { get { lock (_lock) return _index.Hits; } }
    public long Misses { get { lock (_lock) return _index.Misses; } }
    public long Evictions { get { lock (_lock) return _index.Evictions; } }
    public int Count { get { lock (_lock) return _index.Count; } }

    /// <summary>Returns the block, calling <paramref name="load"/> (a fetch from the phone) only on a miss.</summary>
    public byte[] GetOrLoad(BlockKey key, Func<BlockKey, byte[]> load)
    {
        AccessObserver?.Invoke(key);
        lock (_lock)
        {
            if (_index.Contains(key))
            {
                _index.Touch(key, out _);
                return _data[key];
            }
        }
        // Fetch outside the lock: a slow link must not stop other threads reading blocks already cached.
        var loaded = load(key);
        lock (_lock)
        {
            if (_index.Touch(key, out var evicted)) return _data[key]; // another thread loaded it meanwhile
            if (evicted is { } victim) _data.Remove(victim);
            _data[key] = loaded;
            return loaded;
        }
    }

    /// <summary>Drops every block of a file, for example when the file changes on the phone.</summary>
    public void Invalidate(string file)
    {
        lock (_lock)
            foreach (var key in _data.Keys.Where(k => k.File == file).ToArray())
            {
                _index.Remove(key);
                _data.Remove(key);
            }
    }
}

/// <summary>A recorded sequence of block accesses that can be saved, loaded and replayed.</summary>
public sealed class AccessTrace
{
    private readonly List<BlockKey> _accesses = [];
    public IReadOnlyList<BlockKey> Accesses { get { lock (_accesses) return _accesses.ToArray(); } }
    public void Record(BlockKey key) { lock (_accesses) _accesses.Add(key); }

    public void Save(string path) => File.WriteAllLines(path, Accesses.Select(a => $"{a.Block}\t{a.File}"));

    public static AccessTrace Load(string path)
    {
        var trace = new AccessTrace();
        foreach (var line in File.ReadLines(path))
        {
            var tab = line.IndexOf('\t');
            if (tab > 0 && long.TryParse(line.AsSpan(0, tab), out var block)) trace.Record(new BlockKey(line[(tab + 1)..], block));
        }
        return trace;
    }
}

public sealed record CacheRun(string Policy, int Capacity, long Hits, long Misses)
{
    public double HitRatio => Hits + Misses == 0 ? 0 : (double)Hits / (Hits + Misses);
}

/// <summary>Replays a trace through a policy at a given cache size (experiment E11).</summary>
public static class CacheSimulator
{
    public static CacheRun Run(IReadOnlyList<BlockKey> trace, IReplacementPolicy policy, int capacity)
    {
        var index = new CacheIndex(capacity, policy);
        foreach (var key in trace) index.Touch(key, out _);
        return new CacheRun(policy.Name, capacity, index.Hits, index.Misses);
    }

    /// <summary>
    /// Belady's optimal policy: evict the block whose next use is furthest away. It needs the future, so
    /// it cannot be built into a real cache; it is the upper bound the real policies are judged against.
    /// </summary>
    public static CacheRun RunOptimal(IReadOnlyList<BlockKey> trace, int capacity)
    {
        var nextUse = new int[trace.Count];
        var lastSeen = new Dictionary<BlockKey, int>();
        for (var i = trace.Count - 1; i >= 0; i--)
        {
            nextUse[i] = lastSeen.GetValueOrDefault(trace[i], int.MaxValue);
            lastSeen[trace[i]] = i;
        }

        var resident = new Dictionary<BlockKey, int>();              // block -> position of its next use
        var byNextUse = new SortedSet<(int Next, int Tie, BlockKey Key)>(
            Comparer<(int Next, int Tie, BlockKey Key)>.Create((a, b) => a.Next != b.Next ? a.Next.CompareTo(b.Next) : a.Tie.CompareTo(b.Tie)));
        var ties = new Dictionary<BlockKey, int>();
        long hits = 0, misses = 0;
        for (var i = 0; i < trace.Count; i++)
        {
            var key = trace[i];
            if (resident.TryGetValue(key, out var old))
            {
                hits++;
                byNextUse.Remove((old, ties[key], key));
            }
            else
            {
                misses++;
                if (resident.Count == capacity)
                {
                    var victim = byNextUse.Max;
                    byNextUse.Remove(victim);
                    resident.Remove(victim.Key);
                }
            }
            ties[key] = i;
            resident[key] = nextUse[i];
            byNextUse.Add((nextUse[i], i, key));
        }
        return new CacheRun("Optimal", capacity, hits, misses);
    }
}
