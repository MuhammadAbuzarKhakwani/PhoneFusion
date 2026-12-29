using System.Buffers.Binary;

namespace PhoneFusion.Protocol;

/// <summary>Logical channels of the PhoneFusion Protocol. Control and file data never share a connection.</summary>
public enum Channel : byte
{
    Control = 1,
    File = 2,
}

/// <summary>
/// One protocol frame. Wire format, all integers big-endian:
/// <code>
///   offset 0  u32  payload length in bytes (header not included)
///   offset 4  u8   channel
///   offset 5  u8   message type
///   offset 6  u32  sequence number
///   offset 10 ...  payload
/// </code>
/// </summary>
public readonly record struct Frame(Channel Channel, byte Type, uint Sequence, ReadOnlyMemory<byte> Payload)
{
    public const int HeaderSize = 10;
    public const int MaxControlPayload = 64 * 1024;
    public const int MaxFilePayload = 1024 * 1024;

    /// <summary>The largest payload a channel accepts, or -1 for an unknown channel.</summary>
    public static int MaxPayload(Channel channel) => channel switch
    {
        Channel.Control => MaxControlPayload,
        Channel.File => MaxFilePayload,
        _ => -1,
    };
}

public readonly record struct FrameHeader(Channel Channel, byte Type, uint Sequence, int Length);

public sealed class ProtocolException(string message) : Exception(message);

public static class FrameCodec
{
    public static void WriteHeader(Span<byte> destination, Channel channel, byte type, uint sequence, int length)
    {
        BinaryPrimitives.WriteUInt32BigEndian(destination, (uint)length);
        destination[4] = (byte)channel;
        destination[5] = type;
        BinaryPrimitives.WriteUInt32BigEndian(destination[6..], sequence);
    }

    public static async ValueTask WriteAsync(Stream stream, Frame frame, CancellationToken token = default)
    {
        var limit = Frame.MaxPayload(frame.Channel);
        if (limit < 0) throw new ProtocolException($"unknown channel {(byte)frame.Channel}");
        if (frame.Payload.Length > limit)
            throw new ProtocolException($"payload of {frame.Payload.Length} bytes exceeds the {limit} byte limit");

        var header = new byte[Frame.HeaderSize];
        WriteHeader(header, frame.Channel, frame.Type, frame.Sequence, frame.Payload.Length);
        await stream.WriteAsync(header, token).ConfigureAwait(false);
        if (!frame.Payload.IsEmpty) await stream.WriteAsync(frame.Payload, token).ConfigureAwait(false);
    }

    /// <summary>Blocking write of one frame, for the transfer pipeline's dedicated send threads.</summary>
    public static void Write(Stream stream, Channel channel, byte type, uint sequence, ReadOnlySpan<byte> payload)
    {
        var limit = Frame.MaxPayload(channel);
        if (limit < 0) throw new ProtocolException($"unknown channel {(byte)channel}");
        if (payload.Length > limit)
            throw new ProtocolException($"payload of {payload.Length} bytes exceeds the {limit} byte limit");
        Span<byte> header = stackalloc byte[Frame.HeaderSize];
        WriteHeader(header, channel, type, sequence, payload.Length);
        stream.Write(header);
        if (!payload.IsEmpty) stream.Write(payload);
    }

    /// <summary>
    /// Reads one frame. Returns null on a clean end of stream between frames.
    /// The header is validated before any payload memory is allocated, so a peer cannot make the
    /// receiver allocate more than the channel's limit by sending a large length field.
    /// </summary>
    public static async ValueTask<Frame?> ReadAsync(Stream stream, CancellationToken token = default)
    {
        if (await ReadHeaderAsync(stream, token).ConfigureAwait(false) is not { } header) return null;
        var payload = new byte[header.Length];
        await ReadPayloadAsync(stream, payload, token).ConfigureAwait(false);
        return new Frame(header.Channel, header.Type, header.Sequence, payload);
    }

    /// <summary>
    /// Reads and validates only the header, so the caller can receive the payload into a buffer it
    /// already owns (the receiver takes chunk data straight into a pooled buffer).
    /// Returns null on a clean end of stream.
    /// </summary>
    public static async ValueTask<FrameHeader?> ReadHeaderAsync(Stream stream, CancellationToken token = default)
    {
        var header = new byte[Frame.HeaderSize];
        var read = await ReadUpToAsync(stream, header, token).ConfigureAwait(false);
        if (read == 0) return null;
        if (read < header.Length) throw new ProtocolException("stream ended inside a frame header");

        var length = BinaryPrimitives.ReadUInt32BigEndian(header);
        var channel = (Channel)header[4];
        var limit = Frame.MaxPayload(channel);
        if (limit < 0) throw new ProtocolException($"unknown channel {header[4]}");
        if (length > (uint)limit)
            throw new ProtocolException($"frame of {length} bytes exceeds the {limit} byte limit");
        return new FrameHeader(channel, header[5], BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(6)), (int)length);
    }

    /// <summary>Fills <paramref name="destination"/> completely or fails.</summary>
    public static async ValueTask ReadPayloadAsync(Stream stream, Memory<byte> destination, CancellationToken token = default)
    {
        if (await ReadUpToAsync(stream, destination, token).ConfigureAwait(false) < destination.Length)
            throw new ProtocolException("stream ended inside a frame payload");
    }

    private static async ValueTask<int> ReadUpToAsync(Stream stream, Memory<byte> buffer, CancellationToken token)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer[total..], token).ConfigureAwait(false);
            if (n == 0) break;
            total += n;
        }
        return total;
    }
}
