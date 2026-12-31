using System.Security.Cryptography;
using PhoneFusion.Transfer.Memory;
using PhoneFusion.Transfer.Sync;

namespace PhoneFusion.Transfer.Pipeline;

/// <summary>One chunk travelling through the pipeline. The buffer goes back to the pool when disposed.</summary>
public sealed class Chunk(PooledBuffer buffer, int index, int length) : IDisposable
{
    public int Index { get; } = index;
    public int Length { get; } = length;
    public byte[]? Sha256 { get; internal set; }
    public ReadOnlyMemory<byte> Data => buffer.Array.AsMemory(0, Length);
    public void Dispose() => buffer.Dispose();
}

public sealed record PipelineResult(long Bytes, int Chunks, byte[] FileHash)
{
    /// <summary>
    /// The plain SHA-256 of the bytes in order, as "sha256sum" prints it; null unless
    /// <see cref="ChunkPipeline.HashContent"/> was set.
    /// </summary>
    public byte[]? ContentHash { get; init; }
}

/// <summary>
/// The sender's three-stage pipeline (OS4): read, hash, send. Each stage is its own thread; the stages
/// are joined by bounded buffers, and chunk memory comes from a fixed pool. If the sink (the link) is
/// slow, the second buffer fills, the hasher blocks, the first buffer fills, the reader blocks: the
/// slowest stage sets the pace and memory use stays constant whatever the file size.
/// The file's hash is the SHA-256 of the chunk hashes in order, so a receiver can verify chunks that
/// arrive out of order and still check the whole file.
/// </summary>
public sealed class ChunkPipeline(BufferPool pool, Func<IBoundedBuffer<Chunk>> newBuffer)
{
    public ChunkPipeline(BufferPool pool, int stageCapacity = 4)
        : this(pool, () => new MonitorBoundedBuffer<Chunk>(stageCapacity)) { }

    /// <summary>
    /// Also compute the ordinary SHA-256 of the whole stream in the hash stage. Sending to a phone needs
    /// it: the far end can only run "sha256sum", which knows nothing about chunk hashes.
    /// </summary>
    public bool HashContent { get; init; }

    /// <summary>Start of the three stage threads' names, as Windows will list them.</summary>
    public string ThreadPrefix { get; init; } = "pipeline-";

    /// <summary>Called with each pair of stage buffers a run creates (read to hash, hash to send), so a live view can watch them fill.</summary>
    public Action<IBoundedBuffer<Chunk>, IBoundedBuffer<Chunk>>? BuffersCreated { get; init; }

    /// <summary>Runs the pipeline to the end of <paramref name="source"/>. Blocks the calling thread.</summary>
    /// <param name="sink">Called on the send thread for each chunk, in order. May block (that is back-pressure).</param>
    public PipelineResult Run(Stream source, Action<Chunk> sink, CancellationToken token = default)
    {
        var toHash = newBuffer();
        var toSend = newBuffer();
        BuffersCreated?.Invoke(toHash, toSend);
        using var contentHash = HashContent ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        Exception? failure = null;
        long bytes = 0;
        var chunks = 0;
        using var fileHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        void Stage(Action body)
        {
            try { body(); }
            catch (Exception e)
            {
                Interlocked.CompareExchange(ref failure, e, null);
                stop.Cancel(); // wake the other stages so every thread exits
            }
        }

        // Passes a chunk to the next stage. A chunk that cannot be handed on, because the buffer was
        // completed or the run was cancelled while waiting, goes straight back to the pool.
        bool Hand(IBoundedBuffer<Chunk> next, Chunk chunk)
        {
            try
            {
                if (next.Put(chunk, stop.Token)) return true;
                chunk.Dispose();
                return false;
            }
            catch
            {
                chunk.Dispose();
                throw;
            }
        }

        var reader = new Thread(() => Stage(() =>
        {
            try
            {
                for (var index = 0; ; index++)
                {
                    var buffer = pool.Rent(stop.Token);
                    var length = ReadFull(source, buffer.Array);
                    if (length == 0) { buffer.Dispose(); break; }
                    var chunk = new Chunk(buffer, index, length);
                    if (!Hand(toHash, chunk)) break;
                }
            }
            finally { toHash.Complete(); }
        })) { IsBackground = true, Name = ThreadPrefix + "read" };

        var hasher = new Thread(() => Stage(() =>
        {
            try
            {
                while (toHash.Take(out var chunk, stop.Token))
                {
                    chunk.Sha256 = SHA256.HashData(chunk.Data.Span);
                    contentHash?.AppendData(chunk.Data.Span);
                    if (!Hand(toSend, chunk)) break;
                }
            }
            finally { toSend.Complete(); }
        })) { IsBackground = true, Name = ThreadPrefix + "hash" };

        var sender = new Thread(() => Stage(() =>
        {
            while (toSend.Take(out var chunk, stop.Token))
            {
                using (chunk)
                {
                    sink(chunk);
                    fileHash.AppendData(chunk.Sha256!);
                    bytes += chunk.Length;
                    chunks++;
                }
            }
        })) { IsBackground = true, Name = ThreadPrefix + "send" };

        reader.Start(); hasher.Start(); sender.Start();
        reader.Join(); hasher.Join(); sender.Join();

        // Return any chunks stranded in the buffers by a cancellation or failure.
        while (toHash.Take(out var left)) left.Dispose();
        while (toSend.Take(out var left)) left.Dispose();

        token.ThrowIfCancellationRequested();
        if (failure is not null and not OperationCanceledException)
            throw new IOException($"transfer pipeline failed: {failure.Message}", failure);
        return new PipelineResult(bytes, chunks, fileHash.GetHashAndReset()) { ContentHash = contentHash?.GetHashAndReset() };
    }

    private static int ReadFull(Stream source, byte[] buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var n = source.Read(buffer, total, buffer.Length - total);
            if (n == 0) break;
            total += n;
        }
        return total;
    }
}
