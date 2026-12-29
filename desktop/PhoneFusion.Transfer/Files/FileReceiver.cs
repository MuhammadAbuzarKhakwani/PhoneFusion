using System.Security.Cryptography;
using System.Text.Json;
using Google.Protobuf;
using Microsoft.Win32.SafeHandles;
using PhoneFusion.Protocol;
using PhoneFusion.Protocol.V1;
using PhoneFusion.Transfer.Memory;

namespace PhoneFusion.Transfer.Files;

/// <summary>
/// Receiving end of the file channel.
///   * Nothing is created on disk until the offer has been accepted.
///   * Data is written to "name.part"; the real name appears only after every chunk has passed its
///     SHA-256 check, by an atomic rename. A reader never sees a half-written or corrupt file.
///   * A small record beside the partial file lists the verified chunks, so an interrupted transfer
///     resumes where it stopped. The record is only ever written after the data it describes has been
///     flushed to disk, so it can lag behind the file but never run ahead of it.
/// </summary>
public static class FileReceiver
{
    private const int MaxFilesPerOffer = 10_000;

    private sealed record ResumeRecord(long Size, ulong ModifiedAtMs, int ChunkSize, string Have, string Hashes);

    private sealed class Incoming(FileEntry entry, string directory)
    {
        public FileEntry Entry { get; } = entry;
        public string SafeName { get; } = Sanitise(entry.Name);
        public int ChunkSize => (int)Entry.ChunkSize;
        public long Size => (long)Entry.Size;
        public int ChunkCount { get; } = FileChannel.ChunkCount((long)entry.Size, (int)entry.ChunkSize);
        public string PartPath => Path.Combine(directory, SafeName + ".part");
        public string RecordPath => PartPath + ".resume";
        public bool[] Have = [];
        public byte[] Hashes = [];
        public int Remaining;
        public int SinceCheckpoint;
        public SafeFileHandle? Handle;
        public bool Finished;
        public readonly object Lock = new();

        public void Open()
        {
            Have = new bool[ChunkCount];
            Hashes = new byte[ChunkCount * 32];
            if (File.Exists(PartPath) && File.Exists(RecordPath))
            {
                try
                {
                    var record = JsonSerializer.Deserialize<ResumeRecord>(File.ReadAllText(RecordPath))!;
                    var hashes = Convert.FromBase64String(record.Hashes);
                    if (record.Size == Size && record.ModifiedAtMs == Entry.ModifiedAtMs && record.ChunkSize == ChunkSize
                        && new FileInfo(PartPath).Length == Size && hashes.Length == Hashes.Length)
                    {
                        Have = FileChannel.Unpack(Convert.FromBase64String(record.Have), ChunkCount);
                        Hashes = hashes;
                    }
                }
                catch (Exception e) when (e is JsonException or FormatException or NullReferenceException or IOException)
                {
                    // An unreadable record just means starting this file again.
                }
            }
            Remaining = Have.Count(h => !h);
            Handle = File.OpenHandle(PartPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            if (RandomAccess.GetLength(Handle) != Size) RandomAccess.SetLength(Handle, Size);
        }

        /// <summary>Flushes the data, then records which chunks are safely on disk.</summary>
        public void Checkpoint()
        {
            if (Handle is null || Finished) return;
            RandomAccess.FlushToDisk(Handle);
            var record = new ResumeRecord(Size, Entry.ModifiedAtMs, ChunkSize,
                Convert.ToBase64String(FileChannel.Pack(Have)), Convert.ToBase64String(Hashes));
            var temp = RecordPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(record));
            File.Move(temp, RecordPath, overwrite: true);
            SinceCheckpoint = 0;
        }

        /// <summary>All chunks verified: publish the file under its real name.</summary>
        public ReceivedFile Publish()
        {
            RandomAccess.FlushToDisk(Handle!);
            Handle!.Dispose();
            Handle = null;
            var final = UniquePath(Path.Combine(directory, SafeName));
            File.Move(PartPath, final);
            if (Entry.ModifiedAtMs > 0)
                File.SetLastWriteTimeUtc(final, DateTimeOffset.FromUnixTimeMilliseconds((long)Entry.ModifiedAtMs).UtcDateTime);
            File.Delete(RecordPath);
            Finished = true;
            return new ReceivedFile(Entry.Name, final, Size, Convert.ToHexString(SHA256.HashData(Hashes)));
        }
    }

    /// <summary>The sender's file name is untrusted: keep only its last component and no reserved characters.</summary>
    internal static string Sanitise(string name)
    {
        var last = name.Replace('\\', '/').Split('/').LastOrDefault(part => part.Length > 0) ?? "";
        var clean = new string(last.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');
        return clean.Length == 0 ? "file" : clean.Length > 200 ? clean[..200] : clean;
    }

    private static string UniquePath(string path)
    {
        if (!File.Exists(path)) return path;
        var directory = Path.GetDirectoryName(path)!;
        var stem = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);
        for (var n = 1; ; n++)
        {
            var candidate = Path.Combine(directory, $"{stem} ({n}){extension}");
            if (!File.Exists(candidate)) return candidate;
        }
    }

    /// <param name="accept">Shown the offer (names, sizes, thumbnail); returns the user's decision.</param>
    public static async Task<ReceiveReport> ReceiveAsync(IReadOnlyList<Stream> connections, string destination,
        Func<FileOffer, bool> accept, TransferOptions? options = null, BufferPool? pool = null,
        IProgress<long>? progress = null, CancellationToken token = default)
    {
        options ??= new TransferOptions();
        ArgumentOutOfRangeException.ThrowIfZero(connections.Count);
        var writeLocks = connections.Select(_ => new SemaphoreSlim(1, 1)).ToArray();

        // ---- offer and consent ----
        var offer = FileOffer.Parser.ParseFrom(
            (await FileChannel.ExpectAsync(connections[0], MessageType.FileOffer, token).ConfigureAwait(false)).Payload.Span);
        if (offer.Files.Count is 0 or > MaxFilesPerOffer) throw new ProtocolException("offer has an invalid number of files");
        if (offer.Files.Select(f => f.FileId).Distinct().Count() != offer.Files.Count) throw new ProtocolException("offer repeats a file identifier");
        if (offer.Files.Any(f => f.ChunkSize is 0 or > Frame.MaxFilePayload || f.Size > long.MaxValue / 2))
            throw new ProtocolException("offer has an invalid chunk size or file size");

        var answer = new FileAnswer { TransferId = offer.TransferId, Accepted = accept(offer) };
        if (!answer.Accepted)
        {
            await FileChannel.WriteMessageAsync(connections[0], writeLocks[0], MessageType.FileAnswer, answer, token).ConfigureAwait(false);
            return new ReceiveReport(false, []);
        }

        Directory.CreateDirectory(destination);
        var maxChunk = (int)offer.Files.Max(f => f.ChunkSize);
        pool ??= new BufferPool(connections.Count + 1, maxChunk);
        if (pool.BufferSize < maxChunk) throw new ArgumentException("pool buffers are smaller than a chunk", nameof(pool));

        var incoming = new Dictionary<uint, Incoming>();
        var published = new List<ReceivedFile>();
        var allDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        Exception? failure = null;
        long received = 0;

        async Task PublishAsync(Incoming file)
        {
            ReceivedFile result;
            lock (file.Lock) result = file.Publish();
            bool finished;
            lock (published) { published.Add(result); finished = published.Count == incoming.Count; }
            await FileChannel.WriteMessageAsync(connections[0], writeLocks[0], MessageType.FileDone, new FileDone
            {
                TransferId = offer.TransferId, FileId = file.Entry.FileId, Ok = true,
                FileSha256 = ByteString.CopyFrom(Convert.FromHexString(result.FileHashHex)),
            }, stop.Token).ConfigureAwait(false);
            if (finished) allDone.TrySetResult();
        }

        async Task ListenAsync(int index)
        {
            var stream = connections[index];
            try
            {
                await FileChannel.WriteMessageAsync(stream, writeLocks[index], MessageType.Credit,
                    new Credit { TransferId = offer.TransferId, Chunks = (uint)options.CreditWindow }, stop.Token).ConfigureAwait(false);

                while (await FrameCodec.ReadHeaderAsync(stream, stop.Token).ConfigureAwait(false) is { } first)
                {
                    if (first.Channel != Channel.File || first.Type != (byte)MessageType.ChunkHeader || first.Length > Frame.MaxControlPayload)
                        throw new ProtocolException("expected a chunk header");
                    var headerBytes = new byte[first.Length];
                    await FrameCodec.ReadPayloadAsync(stream, headerBytes, stop.Token).ConfigureAwait(false);
                    var header = ChunkHeader.Parser.ParseFrom(headerBytes);

                    // Validate everything the header claims before accepting a single byte of data.
                    if (header.TransferId != offer.TransferId || !incoming.TryGetValue(header.FileId, out var file))
                        throw new ProtocolException("chunk for an unknown transfer or file");
                    if (header.ChunkIndex >= file.ChunkCount) throw new ProtocolException("chunk index out of range");
                    var expected = FileChannel.ChunkLength(file.Size, file.ChunkSize, (int)header.ChunkIndex);
                    if (header.Length != expected || header.Sha256.Length != 32) throw new ProtocolException("chunk header is inconsistent");

                    var data = await FrameCodec.ReadHeaderAsync(stream, stop.Token).ConfigureAwait(false)
                               ?? throw new ProtocolException("connection closed between a chunk header and its data");
                    if (data.Channel != Channel.File || data.Type != (byte)MessageType.ChunkData || data.Length != expected)
                        throw new ProtocolException("chunk data does not match its header");

                    var complete = false;
                    using (var buffer = pool.Rent(stop.Token))
                    {
                        var memory = buffer.Array.AsMemory(0, expected);
                        await FrameCodec.ReadPayloadAsync(stream, memory, stop.Token).ConfigureAwait(false);
                        if (!SHA256.HashData(memory.Span).AsSpan().SequenceEqual(header.Sha256.Span))
                            throw new InvalidDataException($"chunk {header.ChunkIndex} of '{file.SafeName}' failed its checksum");

                        lock (file.Lock)
                        {
                            var i = (int)header.ChunkIndex;
                            if (!file.Finished && !file.Have[i]) // a duplicate after a resume is simply ignored
                            {
                                RandomAccess.Write(file.Handle!, memory.Span, (long)i * file.ChunkSize);
                                header.Sha256.Span.CopyTo(file.Hashes.AsSpan(i * 32));
                                file.Have[i] = true;
                                complete = --file.Remaining == 0;
                                if (!complete && ++file.SinceCheckpoint >= options.CheckpointEveryChunks) file.Checkpoint();
                            }
                        }
                    }
                    var total = Interlocked.Add(ref received, expected);
                    progress?.Report(total);
                    if (complete) await PublishAsync(file).ConfigureAwait(false);

                    await FileChannel.WriteMessageAsync(stream, writeLocks[index], MessageType.Credit,
                        new Credit { TransferId = offer.TransferId, Chunks = 1 }, stop.Token).ConfigureAwait(false);
                }
                if (!allDone.Task.IsCompleted) throw new IOException("the sender closed the connection before the transfer finished");
            }
            catch (Exception e)
            {
                if (e is OperationCanceledException && stop.IsCancellationRequested) return;
                Interlocked.CompareExchange(ref failure, e, null);
                stop.Cancel();
            }
        }

        try
        {
            foreach (var entry in offer.Files)
            {
                var file = new Incoming(entry, destination);
                if (incoming.Values.Any(other => other.SafeName.Equals(file.SafeName, StringComparison.OrdinalIgnoreCase)))
                    throw new ProtocolException($"offer contains two files named '{file.SafeName}'");
                file.Open();
                incoming[entry.FileId] = file;
                if (file.Remaining < file.ChunkCount) answer.VerifiedChunks[entry.FileId] = ByteString.CopyFrom(FileChannel.Pack(file.Have));
            }
            await FileChannel.WriteMessageAsync(connections[0], writeLocks[0], MessageType.FileAnswer, answer, token).ConfigureAwait(false);

            // A file that was complete but not yet renamed when a previous attempt stopped.
            foreach (var file in incoming.Values.Where(f => f.Remaining == 0).ToArray()) await PublishAsync(file).ConfigureAwait(false);

            var listeners = Enumerable.Range(0, connections.Count).Select(ListenAsync).ToArray();
            await Task.WhenAny(allDone.Task, Task.WhenAll(listeners)).ConfigureAwait(false);
            stop.Cancel();
            await Task.WhenAll(listeners).ConfigureAwait(false);
        }
        finally
        {
            // Keep what was verified so the next attempt can resume.
            foreach (var file in incoming.Values)
                lock (file.Lock)
                {
                    try { file.Checkpoint(); } catch (IOException) { /* resume record is best effort */ }
                    file.Handle?.Dispose();
                    file.Handle = null;
                }
        }

        if (failure is InvalidDataException or ProtocolException)
        {
            try
            {
                using var brief = new CancellationTokenSource(1000);
                await FileChannel.WriteMessageAsync(connections[0], writeLocks[0], MessageType.FileDone,
                    new FileDone { TransferId = offer.TransferId, Ok = false, Error = failure.Message }, brief.Token).ConfigureAwait(false);
            }
            catch { /* the connection may already be gone */ }
        }
        token.ThrowIfCancellationRequested();
        if (failure is not null) throw new IOException($"transfer failed: {failure.Message}", failure);
        return new ReceiveReport(true, published.OrderBy(f => f.Name, StringComparer.Ordinal).ToList());
    }
}
