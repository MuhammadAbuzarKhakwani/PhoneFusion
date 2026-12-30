using Google.Protobuf;
using PhoneFusion.Protocol.V1;

namespace PhoneFusion.Protocol;

public sealed record ReceivedMessage(MessageType Type, uint Sequence, ReadOnlyMemory<byte> Payload)
{
    public T Parse<T>(MessageParser<T> parser) where T : IMessage<T> => parser.ParseFrom(Payload.Span);
}

/// <summary>
/// One control connection over any stream (an ADB port forward or a TLS socket).
/// Handshake: each side sends Hello first and accepts nothing else until the peer's Hello validates.
/// Liveness: a heartbeat every <see cref="HeartbeatInterval"/>; when nothing at all has arrived for
/// <see cref="MissedHeartbeatLimit"/> intervals the connection is declared dead and closed.
/// </summary>
public sealed class ControlConnection : IAsyncDisposable
{
    public const uint ProtocolVersion = 1;

    public TimeSpan HeartbeatInterval { get; init; } = TimeSpan.FromSeconds(2);
    public int MissedHeartbeatLimit { get; init; } = 3;

    private readonly Stream _stream;
    private readonly Hello _localHello;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource<string> _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private uint _sequence;
    private long _lastReceivedTicks;
    private Task? _reader, _heart;

    public Hello? Peer { get; private set; }
    /// <summary>Most recent heartbeat round trip; feeds the dashboard's latency estimate.</summary>
    public TimeSpan? RoundTrip { get; private set; }
    /// <summary>Completes with the reason when the connection ends for any cause.</summary>
    public Task<string> Closed => _closed.Task;

    private long _beatsSent, _beatsAnswered, _framesReceived;
    /// <summary>Heartbeats this side has sent on this connection.</summary>
    public long HeartbeatsSent => Interlocked.Read(ref _beatsSent);
    /// <summary>Of those, how many the peer has answered.</summary>
    public long HeartbeatsAnswered => Interlocked.Read(ref _beatsAnswered);
    /// <summary>Frames of any kind received on this connection.</summary>
    public long FramesReceived => Interlocked.Read(ref _framesReceived);
    /// <summary>Time since anything at all arrived from the peer. The connection is closed when this passes the limit.</summary>
    public TimeSpan Silence => TimeSpan.FromMilliseconds(Math.Max(0, Environment.TickCount64 - Interlocked.Read(ref _lastReceivedTicks) / TimeSpan.TicksPerMillisecond));

    public event Action<ReceivedMessage>? MessageReceived;

    public ControlConnection(Stream stream, Hello localHello)
    {
        _stream = stream;
        _localHello = localHello.Clone();
        _localHello.ProtocolVersion = ProtocolVersion;
    }

    /// <summary>Exchanges Hello messages, then starts the read and heartbeat loops.</summary>
    public async Task<Hello> StartAsync(TimeSpan handshakeTimeout, CancellationToken token = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token, _stop.Token);
        timeout.CancelAfter(handshakeTimeout);
        try
        {
            await SendAsync(MessageType.Hello, _localHello, timeout.Token).ConfigureAwait(false);
            var frame = await FrameCodec.ReadAsync(_stream, timeout.Token).ConfigureAwait(false)
                        ?? throw new ProtocolException("peer closed before sending Hello");
            if (frame.Channel != Channel.Control || frame.Type != (byte)MessageType.Hello)
                throw new ProtocolException("first message was not Hello");
            var hello = Hello.Parser.ParseFrom(frame.Payload.Span);
            if (hello.ProtocolVersion != ProtocolVersion)
                throw new ProtocolException($"peer speaks protocol version {hello.ProtocolVersion}, expected {ProtocolVersion}");
            if (string.IsNullOrEmpty(hello.DeviceId)) throw new ProtocolException("Hello has no device identifier");
            Peer = hello;
        }
        catch (Exception e) when (e is OperationCanceledException or InvalidProtocolBufferException or IOException)
        {
            Close("handshake failed");
            throw new ProtocolException($"handshake failed: {e.Message}");
        }
        catch (ProtocolException e) { Close(e.Message); throw; }

        Touch();
        _reader = Task.Run(ReadLoop);
        _heart = Task.Run(HeartbeatLoop);
        return Peer;
    }

    public async Task SendAsync(MessageType type, IMessage message, CancellationToken token = default)
    {
        var payload = message.ToByteArray();
        await _writeLock.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var frame = new Frame(Channel.Control, (byte)type, unchecked(++_sequence), payload);
            await FrameCodec.WriteAsync(_stream, frame, token).ConfigureAwait(false);
            await _stream.FlushAsync(token).ConfigureAwait(false);
        }
        finally { _writeLock.Release(); }
    }

    private async Task ReadLoop()
    {
        var reason = "peer closed the connection";
        try
        {
            while (await FrameCodec.ReadAsync(_stream, _stop.Token).ConfigureAwait(false) is { } frame)
            {
                Touch();
                Interlocked.Increment(ref _framesReceived);
                if (frame.Channel != Channel.Control) throw new ProtocolException("file frame on a control connection");
                switch ((MessageType)frame.Type)
                {
                    case MessageType.Heartbeat:
                        var beat = Heartbeat.Parser.ParseFrom(frame.Payload.Span);
                        await SendAsync(MessageType.HeartbeatAck, new HeartbeatAck { EchoSentAtMs = beat.SentAtMs }, _stop.Token).ConfigureAwait(false);
                        break;
                    case MessageType.HeartbeatAck:
                        var ack = HeartbeatAck.Parser.ParseFrom(frame.Payload.Span);
                        Interlocked.Increment(ref _beatsAnswered);
                        var elapsed = NowMs() - (long)ack.EchoSentAtMs;
                        if (elapsed is >= 0 and < 60_000) RoundTrip = TimeSpan.FromMilliseconds(elapsed);
                        break;
                    case MessageType.Goodbye:
                        reason = "peer said goodbye: " + Goodbye.Parser.ParseFrom(frame.Payload.Span).Reason;
                        return;
                    case MessageType.Hello:
                        throw new ProtocolException("unexpected second Hello");
                    default:
                        try { MessageReceived?.Invoke(new ReceivedMessage((MessageType)frame.Type, frame.Sequence, frame.Payload)); }
                        catch { /* a handler must never end the connection */ }
                        break;
                }
            }
        }
        catch (OperationCanceledException) { reason = "closed locally"; }
        catch (Exception e) when (e is ProtocolException or InvalidProtocolBufferException) { reason = "protocol error: " + e.Message; }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { reason = "link lost: " + e.Message; }
        finally { Close(reason); }
    }

    private async Task HeartbeatLoop()
    {
        var limit = HeartbeatInterval * MissedHeartbeatLimit;
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                await Task.Delay(HeartbeatInterval, _stop.Token).ConfigureAwait(false);
                var silent = TimeSpan.FromTicks(Environment.TickCount64 * TimeSpan.TicksPerMillisecond - Interlocked.Read(ref _lastReceivedTicks));
                if (silent > limit) { Close($"no message for {silent.TotalSeconds:0.0} s ({MissedHeartbeatLimit} heartbeats missed)"); return; }
                await SendAsync(MessageType.Heartbeat, new Heartbeat { SentAtMs = (ulong)NowMs() }, _stop.Token).ConfigureAwait(false);
                Interlocked.Increment(ref _beatsSent);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { Close("link lost: " + e.Message); }
    }

    private void Touch() => Interlocked.Exchange(ref _lastReceivedTicks, Environment.TickCount64 * TimeSpan.TicksPerMillisecond);
    private static long NowMs() => Environment.TickCount64;

    private void Close(string reason)
    {
        if (!_closed.TrySetResult(reason)) return;
        _stop.Cancel();
        try { _stream.Dispose(); } catch { /* already gone */ }
    }

    public async ValueTask DisposeAsync()
    {
        if (!_closed.Task.IsCompleted)
        {
            try
            {
                using var brief = new CancellationTokenSource(500);
                await SendAsync(MessageType.Goodbye, new Goodbye { Reason = "closing" }, brief.Token).ConfigureAwait(false);
            }
            catch { /* best effort */ }
        }
        Close("closed locally");
        if (_reader is not null) await _reader.ConfigureAwait(false);
        if (_heart is not null) await _heart.ConfigureAwait(false);
    }
}
