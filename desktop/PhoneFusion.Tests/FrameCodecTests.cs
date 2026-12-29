using PhoneFusion.Protocol;

namespace PhoneFusion.Tests;

public class FrameCodecTests
{
    [Fact]
    public async Task A_frame_survives_a_round_trip()
    {
        var stream = new MemoryStream();
        var sent = new Frame(Channel.Control, 7, 0xDEADBEEF, new byte[] { 1, 2, 3, 4, 5 });
        await FrameCodec.WriteAsync(stream, sent);
        stream.Position = 0;

        var received = (await FrameCodec.ReadAsync(stream))!.Value;
        Assert.Equal(sent.Channel, received.Channel);
        Assert.Equal(sent.Type, received.Type);
        Assert.Equal(sent.Sequence, received.Sequence);
        Assert.Equal(sent.Payload.ToArray(), received.Payload.ToArray());
        Assert.Null(await FrameCodec.ReadAsync(stream)); // clean end of stream
    }

    // Shared test vector: the Android implementation must produce exactly these bytes.
    [Fact]
    public async Task The_wire_format_matches_the_specification_vector()
    {
        var stream = new MemoryStream();
        await FrameCodec.WriteAsync(stream, new Frame(Channel.File, 0x02, 0x01020304, new byte[] { 0xAA, 0xBB }));
        Assert.Equal("00000002" + "02" + "02" + "01020304" + "AABB", Convert.ToHexString(stream.ToArray()));
    }

    [Fact]
    public async Task Several_frames_are_read_back_in_order_even_one_byte_at_a_time()
    {
        var buffer = new MemoryStream();
        for (uint i = 0; i < 5; i++)
            await FrameCodec.WriteAsync(buffer, new Frame(Channel.Control, 1, i, new byte[i * 100]));
        var trickle = new TrickleStream(buffer.ToArray());

        for (uint i = 0; i < 5; i++)
        {
            var frame = (await FrameCodec.ReadAsync(trickle))!.Value;
            Assert.Equal(i, frame.Sequence);
            Assert.Equal((int)i * 100, frame.Payload.Length);
        }
    }

    [Fact]
    public async Task An_oversized_length_is_rejected_before_the_payload_is_read()
    {
        var header = new byte[Frame.HeaderSize];
        FrameCodec.WriteHeader(header, Channel.Control, 1, 0, Frame.MaxControlPayload + 1);
        var e = await Assert.ThrowsAsync<ProtocolException>(async () => await FrameCodec.ReadAsync(new MemoryStream(header)));
        Assert.Contains("exceeds", e.Message);
    }

    [Fact]
    public async Task A_length_of_four_gigabytes_cannot_cause_an_allocation()
    {
        byte[] header = [0xFF, 0xFF, 0xFF, 0xFF, (byte)Channel.File, 1, 0, 0, 0, 0];
        await Assert.ThrowsAsync<ProtocolException>(async () => await FrameCodec.ReadAsync(new MemoryStream(header)));
    }

    [Fact]
    public async Task An_unknown_channel_is_rejected()
    {
        byte[] header = [0, 0, 0, 0, 99, 1, 0, 0, 0, 0];
        await Assert.ThrowsAsync<ProtocolException>(async () => await FrameCodec.ReadAsync(new MemoryStream(header)));
        await Assert.ThrowsAsync<ProtocolException>(async () =>
            await FrameCodec.WriteAsync(new MemoryStream(), new Frame((Channel)99, 1, 0, default)));
    }

    [Theory]
    [InlineData(3)]   // inside the header
    [InlineData(12)]  // inside the payload
    public async Task A_stream_that_ends_inside_a_frame_is_an_error(int keep)
    {
        var stream = new MemoryStream();
        await FrameCodec.WriteAsync(stream, new Frame(Channel.Control, 1, 1, new byte[8]));
        var cut = stream.ToArray()[..keep];
        await Assert.ThrowsAsync<ProtocolException>(async () => await FrameCodec.ReadAsync(new MemoryStream(cut)));
    }

    [Fact]
    public async Task Random_bytes_never_cause_anything_but_a_protocol_error()
    {
        var random = new Random(20270101);
        for (var i = 0; i < 2000; i++)
        {
            var junk = new byte[random.Next(0, 64)];
            random.NextBytes(junk);
            var stream = new MemoryStream(junk);
            try { while (await FrameCodec.ReadAsync(stream) is not null) { } }
            catch (ProtocolException) { }
        }
    }

    /// <summary>Returns one byte per read, as a slow network connection might.</summary>
    private sealed class TrickleStream(byte[] data) : MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) =>
            base.ReadAsync(buffer[..Math.Min(1, buffer.Length)], token);
    }
}
