using System.Net;
using System.Net.Sockets;
using Google.Protobuf;
using PhoneFusion.Protocol;
using PhoneFusion.Protocol.V1;

namespace PhoneFusion.Tests;

public class ControlConnectionTests
{
    private static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(100);

    private static async Task<(NetworkStream A, NetworkStream B)> SocketPairAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var client = new TcpClient { NoDelay = true };
        var connect = client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        var server = await listener.AcceptTcpClientAsync();
        await connect;
        listener.Stop();
        server.NoDelay = true;
        return (client.GetStream(), server.GetStream());
    }

    private static Hello HelloFor(string id) => new() { DeviceId = id, DeviceName = id, AppVersion = "0.1" };

    [Fact]
    public async Task Both_sides_learn_who_the_peer_is_and_exchange_a_message()
    {
        var (a, b) = await SocketPairAsync();
        await using var laptop = new ControlConnection(a, HelloFor("laptop")) { HeartbeatInterval = Fast };
        await using var phone = new ControlConnection(b, HelloFor("phone")) { HeartbeatInterval = Fast };
        var got = new TaskCompletionSource<ReceivedMessage>();
        laptop.MessageReceived += m => got.TrySetResult(m);

        var hellos = await Task.WhenAll(laptop.StartAsync(TimeSpan.FromSeconds(5)), phone.StartAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("phone", hellos[0].DeviceId);
        Assert.Equal("laptop", hellos[1].DeviceId);

        await phone.SendAsync(MessageType.ClipboardUpdate, new ClipboardUpdate { OriginDeviceId = "phone", Sequence = 7, Text = "سلام" });
        var message = await got.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(MessageType.ClipboardUpdate, message.Type);
        Assert.Equal("سلام", message.Parse(ClipboardUpdate.Parser).Text);
    }

    [Fact]
    public async Task Heartbeats_keep_an_idle_connection_open_and_measure_the_round_trip()
    {
        var (a, b) = await SocketPairAsync();
        // A longer interval than the other tests: this one asserts the connection stays open, so it must
        // not be sensitive to scheduling delays while the process tests run in parallel.
        var interval = TimeSpan.FromMilliseconds(400);
        await using var laptop = new ControlConnection(a, HelloFor("laptop")) { HeartbeatInterval = interval };
        await using var phone = new ControlConnection(b, HelloFor("phone")) { HeartbeatInterval = interval };
        await Task.WhenAll(laptop.StartAsync(TimeSpan.FromSeconds(5)), phone.StartAsync(TimeSpan.FromSeconds(5)));

        await Task.Delay(interval * 6); // well past the three-miss limit
        Assert.False(laptop.Closed.IsCompleted);
        Assert.False(phone.Closed.IsCompleted);
        Assert.NotNull(laptop.RoundTrip);
    }

    [Fact]
    public async Task A_peer_that_goes_silent_is_detected_after_three_missed_heartbeats()
    {
        var (a, b) = await SocketPairAsync();
        await using var laptop = new ControlConnection(a, HelloFor("laptop")) { HeartbeatInterval = Fast };
        // The "phone" answers the handshake by hand and then never speaks again, like a frozen device.
        await FrameCodec.WriteAsync(b, new Frame(Channel.Control, (byte)MessageType.Hello, 1,
            new Hello { ProtocolVersion = 1, DeviceId = "frozen" }.ToByteArray()));
        await laptop.StartAsync(TimeSpan.FromSeconds(5));

        var reason = await laptop.Closed.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains("heartbeats missed", reason);
        b.Dispose();
    }

    [Fact]
    public async Task A_dropped_link_is_reported()
    {
        var (a, b) = await SocketPairAsync();
        await using var laptop = new ControlConnection(a, HelloFor("laptop")) { HeartbeatInterval = Fast };
        var phone = new ControlConnection(b, HelloFor("phone")) { HeartbeatInterval = Fast };
        await Task.WhenAll(laptop.StartAsync(TimeSpan.FromSeconds(5)), phone.StartAsync(TimeSpan.FromSeconds(5)));

        b.Socket.Close(0); // abrupt, like a pulled cable
        var reason = await laptop.Closed.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotEqual("closed locally", reason);
        await phone.DisposeAsync();
    }

    [Fact]
    public async Task A_polite_close_reaches_the_peer_as_goodbye()
    {
        var (a, b) = await SocketPairAsync();
        await using var laptop = new ControlConnection(a, HelloFor("laptop")) { HeartbeatInterval = Fast };
        var phone = new ControlConnection(b, HelloFor("phone")) { HeartbeatInterval = Fast };
        await Task.WhenAll(laptop.StartAsync(TimeSpan.FromSeconds(5)), phone.StartAsync(TimeSpan.FromSeconds(5)));

        await phone.DisposeAsync();
        Assert.Contains("goodbye", await laptop.Closed.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Theory]
    [InlineData(2u, "peer", "version")]        // wrong protocol version
    [InlineData(1u, "", "identifier")]         // no device identifier
    public async Task An_invalid_hello_is_refused(uint version, string deviceId, string expected)
    {
        var (a, b) = await SocketPairAsync();
        await using var laptop = new ControlConnection(a, HelloFor("laptop"));
        await FrameCodec.WriteAsync(b, new Frame(Channel.Control, (byte)MessageType.Hello, 1,
            new Hello { ProtocolVersion = version, DeviceId = deviceId }.ToByteArray()));

        var e = await Assert.ThrowsAsync<ProtocolException>(() => laptop.StartAsync(TimeSpan.FromSeconds(5)));
        Assert.Contains(expected, e.Message);
        b.Dispose();
    }

    [Fact]
    public async Task Anything_before_hello_is_refused()
    {
        var (a, b) = await SocketPairAsync();
        await using var laptop = new ControlConnection(a, HelloFor("laptop"));
        await FrameCodec.WriteAsync(b, new Frame(Channel.Control, (byte)MessageType.ClipboardUpdate, 1,
            new ClipboardUpdate { Text = "too early" }.ToByteArray()));

        await Assert.ThrowsAsync<ProtocolException>(() => laptop.StartAsync(TimeSpan.FromSeconds(5)));
        b.Dispose();
    }

    [Fact]
    public async Task A_peer_that_never_sends_hello_times_out()
    {
        var (a, b) = await SocketPairAsync();
        await using var laptop = new ControlConnection(a, HelloFor("laptop"));
        await Assert.ThrowsAsync<ProtocolException>(() => laptop.StartAsync(TimeSpan.FromMilliseconds(200)));
        b.Dispose();
    }
}
