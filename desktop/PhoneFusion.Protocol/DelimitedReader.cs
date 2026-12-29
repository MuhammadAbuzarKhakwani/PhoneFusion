using Google.Protobuf;

namespace PhoneFusion.Protocol;

/// <summary>
/// Reassembles length-delimited protobuf messages (a varint length, then the message) from a byte
/// stream that arrives in arbitrary pieces. The statistics agent writes its samples this way to its
/// standard output, which reaches the laptop through an ADB pipe in whatever chunk sizes ADB chooses.
/// </summary>
public sealed class DelimitedReader<T>(MessageParser<T> parser, int maxMessageBytes = 4 * 1024 * 1024) where T : IMessage<T>
{
    private byte[] _buffer = new byte[4096];
    private int _count;

    /// <summary>Adds bytes and returns every message they complete, in order.</summary>
    public IReadOnlyList<T> Feed(ReadOnlySpan<byte> data)
    {
        if (_count + data.Length > _buffer.Length)
            Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, _count + data.Length));
        data.CopyTo(_buffer.AsSpan(_count));
        _count += data.Length;

        var messages = new List<T>();
        var offset = 0;
        while (TryReadVarint(_buffer.AsSpan(offset, _count - offset), out var length, out var prefix))
        {
            if (length > (ulong)maxMessageBytes) throw new ProtocolException($"message of {length} bytes exceeds the {maxMessageBytes} byte limit");
            if (_count - offset - prefix < (int)length) break; // the rest has not arrived yet
            messages.Add(parser.ParseFrom(_buffer, offset + prefix, (int)length));
            offset += prefix + (int)length;
        }
        if (offset > 0)
        {
            Buffer.BlockCopy(_buffer, offset, _buffer, 0, _count - offset);
            _count -= offset;
        }
        return messages;
    }

    private static bool TryReadVarint(ReadOnlySpan<byte> data, out ulong value, out int bytes)
    {
        value = 0;
        for (bytes = 0; bytes < data.Length; bytes++)
        {
            if (bytes == 10) throw new ProtocolException("malformed length prefix");
            value |= (ulong)(data[bytes] & 0x7F) << (7 * bytes);
            if ((data[bytes] & 0x80) == 0) { bytes++; return true; }
        }
        return false; // the prefix itself is incomplete
    }
}
