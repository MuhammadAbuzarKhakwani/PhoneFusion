using Google.Protobuf;
using PhoneFusion.Protocol;
using PhoneFusion.Protocol.V1;
using PhoneFusion.Transfer.Scheduling;

namespace PhoneFusion.Transfer.Files;

public sealed record TransferOptions
{
    /// <summary>Chunk size in bytes. Chosen by the sender; at most one file-channel frame.</summary>
    public int ChunkSize { get; init; } = Frame.MaxFilePayload;
    /// <summary>Chunks each connection may have outstanding before the receiver grants more credit.</summary>
    public int CreditWindow { get; init; } = 8;
    /// <summary>Capacity of each bounded buffer between pipeline stages.</summary>
    public int StageCapacity { get; init; } = 4;
    public Func<ISchedulingPolicy> Policy { get; init; } = () => new PriorityWithAgeing(5);
    public TimeSpan AnswerTimeout { get; init; } = TimeSpan.FromSeconds(60);
    /// <summary>The receiver saves its resume record after this many chunks of a file.</summary>
    public int CheckpointEveryChunks { get; init; } = 64;
}

public sealed record OutgoingFile(string Path, int Priority = 0);

public sealed record FileOutcome(string Name, long Size, bool Ok, string? FileHashHex, string? Error);

public sealed record SendReport(bool Accepted, IReadOnlyList<FileOutcome> Files, long BytesSent, long BytesSkipped,
    IReadOnlyList<JobState> Schedule);

public sealed record ReceivedFile(string Name, string Path, long Size, string FileHashHex);

public sealed record ReceiveReport(bool Accepted, IReadOnlyList<ReceivedFile> Files);

/// <summary>Helpers shared by the two ends of the file channel.</summary>
internal static class FileChannel
{
    public static int ChunkCount(long size, int chunkSize) => (int)Math.Max(1, (size + chunkSize - 1) / chunkSize);

    public static int ChunkLength(long size, int chunkSize, int index)
    {
        var count = ChunkCount(size, chunkSize);
        return index < count - 1 ? chunkSize : (int)(size - (long)(count - 1) * chunkSize);
    }

    /// <summary>One bit per chunk, least significant bit first.</summary>
    public static byte[] Pack(IReadOnlyList<bool> flags)
    {
        var bytes = new byte[(flags.Count + 7) / 8];
        for (var i = 0; i < flags.Count; i++) if (flags[i]) bytes[i / 8] |= (byte)(1 << (i % 8));
        return bytes;
    }

    public static bool[] Unpack(ReadOnlySpan<byte> bytes, int count)
    {
        var flags = new bool[count];
        if (bytes.Length != (count + 7) / 8) return flags; // wrong size: treat as nothing held
        for (var i = 0; i < count; i++) flags[i] = (bytes[i / 8] & (1 << (i % 8))) != 0;
        return flags;
    }

    public static async Task WriteMessageAsync(Stream stream, SemaphoreSlim writeLock, MessageType type,
        IMessage message, CancellationToken token)
    {
        var payload = message.ToByteArray();
        await writeLock.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await FrameCodec.WriteAsync(stream, new Frame(Channel.File, (byte)type, 0, payload), token).ConfigureAwait(false);
            await stream.FlushAsync(token).ConfigureAwait(false);
        }
        finally { writeLock.Release(); }
    }

    /// <summary>Reads one frame and requires it to be a file-channel frame of the given type.</summary>
    public static async Task<Frame> ExpectAsync(Stream stream, MessageType type, CancellationToken token)
    {
        var frame = await FrameCodec.ReadAsync(stream, token).ConfigureAwait(false)
                    ?? throw new ProtocolException($"connection closed while waiting for {type}");
        if (frame.Channel != Channel.File || frame.Type != (byte)type)
            throw new ProtocolException($"expected {type}, received type {frame.Type}");
        return frame;
    }
}
