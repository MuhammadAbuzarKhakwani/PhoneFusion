using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using Google.Protobuf;
using Microsoft.Win32.SafeHandles;
using PhoneFusion.Protocol;
using PhoneFusion.Protocol.V1;
using PhoneFusion.Transfer.Memory;
using PhoneFusion.Transfer.Scheduling;
using PhoneFusion.Transfer.Sync;

namespace PhoneFusion.Transfer.Files;

/// <summary>
/// Sending end of the file channel. One transfer uses one or more connections:
///
///   scheduler (OS3) -> read thread -> [bounded buffer] -> hash thread -> [bounded buffer] -> one send thread per connection
///
/// The scheduler decides which file the next chunk comes from. The bounded buffers (OS4) hold only a
/// few chunks, so that decision is always recent. Chunk memory comes from the fixed pool (OS5).
/// A send thread may only transmit while it holds credit from the receiver; a slow receiver therefore
/// stalls the send threads, the buffers fill, and the reader stops reading: back-pressure end to end.
/// </summary>
public static class FileSender
{
    private sealed record Outgoing(PooledBuffer Buffer, ChunkGrant Grant, uint FileId)
    {
        public byte[]? Hash { get; set; }
    }

    public static async Task<SendReport> SendAsync(IReadOnlyList<Stream> connections, IReadOnlyList<OutgoingFile> files,
        TransferOptions? options = null, BufferPool? pool = null, IProgress<long>? progress = null,
        CancellationToken token = default)
    {
        options ??= new TransferOptions();
        ArgumentOutOfRangeException.ThrowIfZero(connections.Count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.ChunkSize, Frame.MaxFilePayload);
        pool ??= new BufferPool(options.StageCapacity * 2 + connections.Count + 2, options.ChunkSize);
        if (pool.BufferSize < options.ChunkSize) throw new ArgumentException("pool buffers are smaller than a chunk", nameof(pool));

        // ---- offer ----
        var transferId = BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8));
        var infos = files.Select(f => new FileInfo(f.Path)).ToArray();
        var offer = new FileOffer { TransferId = transferId };
        for (var i = 0; i < files.Count; i++)
            offer.Files.Add(new FileEntry
            {
                FileId = (uint)i,
                Name = infos[i].Name,
                Size = (ulong)infos[i].Length,
                ChunkSize = (uint)options.ChunkSize,
                Priority = files[i].Priority,
                ModifiedAtMs = (ulong)new DateTimeOffset(infos[i].LastWriteTimeUtc).ToUnixTimeMilliseconds(),
            });

        var writeLock = new SemaphoreSlim(1, 1);
        await FileChannel.WriteMessageAsync(connections[0], writeLock, MessageType.FileOffer, offer, token).ConfigureAwait(false);

        FileAnswer answer;
        using (var wait = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            wait.CancelAfter(options.AnswerTimeout);
            answer = FileAnswer.Parser.ParseFrom(
                (await FileChannel.ExpectAsync(connections[0], MessageType.FileAnswer, wait.Token).ConfigureAwait(false)).Payload.Span);
        }
        if (answer.TransferId != transferId) throw new ProtocolException("answer is for a different transfer");
        if (!answer.Accepted) return new SendReport(false, [], 0, 0, []);

        // ---- schedule ----
        var clock = Stopwatch.StartNew();
        var scheduler = new TransferScheduler(options.Policy(), options.ChunkSize);
        long skipped = 0;
        for (var i = 0; i < files.Count; i++)
        {
            var count = FileChannel.ChunkCount(infos[i].Length, options.ChunkSize);
            bool[]? held = answer.VerifiedChunks.TryGetValue((uint)i, out var bitmap) ? FileChannel.Unpack(bitmap.Span, count) : null;
            if (held is not null)
                for (var c = 0; c < count; c++)
                    if (held[c]) skipped += FileChannel.ChunkLength(infos[i].Length, options.ChunkSize, c);
            scheduler.Submit(new TransferJob(i, infos[i].Name, infos[i].Length, files[i].Priority, clock.Elapsed.TotalSeconds), held);
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var handles = new SafeFileHandle?[files.Count];
        var credits = connections.Select(_ => new SemaphoreSlim(0)).ToArray();
        var outcomes = new ConcurrentDictionary<uint, FileOutcome>();
        var allDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Exception? failure = null;
        long sent = 0;

        void Fail(Exception e)
        {
            if (e is OperationCanceledException && stop.IsCancellationRequested) return;
            Interlocked.CompareExchange(ref failure, e, null);
            stop.Cancel();
        }

        // Reads what the receiver sends back on one connection: credit, and results for finished files.
        async Task ListenAsync(int index)
        {
            try
            {
                while (await FrameCodec.ReadAsync(connections[index], stop.Token).ConfigureAwait(false) is { } frame)
                {
                    if (frame.Channel != Channel.File) throw new ProtocolException("control frame on a file connection");
                    switch ((MessageType)frame.Type)
                    {
                        case MessageType.Credit:
                            var credit = Credit.Parser.ParseFrom(frame.Payload.Span);
                            if (credit.Chunks is 0 or > 1024) throw new ProtocolException("invalid credit");
                            credits[index].Release((int)credit.Chunks);
                            break;
                        case MessageType.FileDone:
                            var done = FileDone.Parser.ParseFrom(frame.Payload.Span);
                            if (done.FileId >= files.Count) throw new ProtocolException("result for an unknown file");
                            outcomes[done.FileId] = new FileOutcome(infos[done.FileId].Name, infos[done.FileId].Length, done.Ok,
                                done.Ok ? Convert.ToHexString(done.FileSha256.Span) : null, done.Ok ? null : done.Error);
                            if (!done.Ok) throw new IOException($"receiver rejected '{infos[done.FileId].Name}': {done.Error}");
                            if (outcomes.Count == files.Count) allDone.TrySetResult();
                            break;
                        default:
                            throw new ProtocolException($"unexpected message type {frame.Type} from the receiver");
                    }
                }
                if (!allDone.Task.IsCompleted) throw new IOException("the receiver closed the connection before the transfer finished");
            }
            catch (Exception e) { Fail(e); }
        }

        var toHash = new MonitorBoundedBuffer<Outgoing>(options.StageCapacity);
        var toSend = new MonitorBoundedBuffer<Outgoing>(options.StageCapacity);

        bool Hand(IBoundedBuffer<Outgoing> next, Outgoing item)
        {
            try
            {
                if (next.Put(item, stop.Token)) return true;
                item.Buffer.Dispose();
                return false;
            }
            catch { item.Buffer.Dispose(); throw; }
        }

        void ReadStage()
        {
            try
            {
                while (scheduler.TryDispatch(0, clock.Elapsed.TotalSeconds, out var grant))
                {
                    var buffer = pool.Rent(stop.Token);
                    try
                    {
                        var fileId = grant.Job.Id;
                        var handle = handles[fileId] ??= File.OpenHandle(files[fileId].Path, FileMode.Open, FileAccess.Read,
                            FileShare.Read, FileOptions.SequentialScan);
                        var offset = (long)grant.ChunkIndex * options.ChunkSize;
                        var total = 0;
                        while (total < grant.Length)
                        {
                            var n = RandomAccess.Read(handle, buffer.Array.AsSpan(total, grant.Length - total), offset + total);
                            if (n == 0) throw new IOException($"'{infos[fileId].Name}' became shorter while it was being sent");
                            total += n;
                        }
                    }
                    catch { buffer.Dispose(); throw; }
                    if (!Hand(toHash, new Outgoing(buffer, grant, (uint)grant.Job.Id))) break;
                }
            }
            catch (Exception e) { Fail(e); }
            finally { toHash.Complete(); }
        }

        void HashStage()
        {
            try
            {
                while (toHash.Take(out var item, stop.Token))
                {
                    item.Hash = SHA256.HashData(item.Buffer.Array.AsSpan(0, item.Grant.Length));
                    if (!Hand(toSend, item)) break;
                }
            }
            catch (Exception e) { Fail(e); }
            finally { toSend.Complete(); }
        }

        void SendStage(int index)
        {
            try
            {
                var stream = connections[index];
                uint sequence = 0;
                while (toSend.Take(out var item, stop.Token))
                {
                    using (item.Buffer)
                    {
                        credits[index].Wait(stop.Token); // flow control: no credit, no send
                        var header = new ChunkHeader
                        {
                            TransferId = transferId, FileId = item.FileId, ChunkIndex = (uint)item.Grant.ChunkIndex,
                            Length = (uint)item.Grant.Length, Sha256 = ByteString.CopyFrom(item.Hash),
                        };
                        FrameCodec.Write(stream, Channel.File, (byte)MessageType.ChunkHeader, ++sequence, header.ToByteArray());
                        FrameCodec.Write(stream, Channel.File, (byte)MessageType.ChunkData, sequence, item.Buffer.Array.AsSpan(0, item.Grant.Length));
                        stream.Flush();
                        scheduler.Complete(item.Grant, clock.Elapsed.TotalSeconds);
                        // Count first: with "progress?.Report(Add(...))" the addition would be skipped
                        // whenever nobody is listening for progress.
                        var total = Interlocked.Add(ref sent, item.Grant.Length);
                        progress?.Report(total);
                    }
                }
            }
            catch (Exception e) { Fail(e); }
        }

        static Task OnOwnThread(Action body) =>
            Task.Factory.StartNew(body, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        var listeners = Enumerable.Range(0, connections.Count).Select(ListenAsync).ToArray();
        try
        {
            var stages = new List<Task> { OnOwnThread(ReadStage), OnOwnThread(HashStage) };
            stages.AddRange(Enumerable.Range(0, connections.Count).Select(i => OnOwnThread(() => SendStage(i))));
            await Task.WhenAll(stages).ConfigureAwait(false);

            // Everything is on the wire; wait for the receiver to verify and confirm each file.
            if (failure is null)
                await Task.WhenAny(allDone.Task, Task.Delay(Timeout.Infinite, stop.Token)).ConfigureAwait(false);
        }
        finally
        {
            stop.Cancel();
            try { await Task.WhenAll(listeners).ConfigureAwait(false); } catch { /* reported through failure */ }
            while (toHash.Take(out var left)) left.Buffer.Dispose();
            while (toSend.Take(out var left)) left.Buffer.Dispose();
            foreach (var handle in handles) handle?.Dispose();
        }

        token.ThrowIfCancellationRequested();
        if (failure is not null) throw new IOException($"transfer failed: {failure.Message}", failure);
        return new SendReport(true, Enumerable.Range(0, files.Count).Select(i => outcomes[(uint)i]).ToList(),
            Interlocked.Read(ref sent), skipped, scheduler.Jobs);
    }
}
