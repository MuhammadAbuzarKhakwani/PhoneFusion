using System.IO;
using System.Text;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using PhoneFusion.Core.Supervision;

namespace PhoneFusion.App;

/// <summary>
/// Phone calls through the laptop: the user speaks into the laptop's microphone and hears the caller on
/// the laptop's speakers, with the phone lying anywhere within reach of the connection.
///
/// The problem: Android lets no ordinary app read a call's sound or play sound into it, and Windows
/// reserves the Bluetooth hands-free role for approved apps (refused to this program: "denied by system").
///
/// How it is solved: the agent on the phone runs as the debugging user, which holds the system's
/// call-audio permission. During a call it hands the caller's voice to the laptop and plays the laptop's
/// microphone into the call (see CallAudio on the phone side for which method the phone actually honours).
/// This class is the laptop half: it watches for a connected call, then runs microphone, speaker and the
/// agent for as long as the call lasts.
///
/// Echo: the caller's voice comes out of the laptop's speakers and back into its microphone, so the
/// caller would hear themselves. While the caller is speaking the microphone is therefore closed, and it
/// opens again a moment after they stop. With headphones this is unnecessary and can be switched off.
///
/// Limits: ordinary SIM calls only (the Android function covers those, not internet calls), and only on
/// phones whose audio hardware exposes the telephony paths.
/// </summary>
public sealed class CallBridge(SessionSupervisor supervisor, Func<string?> serial, Action<string> log) : IDisposable
{
    private const int Rate = 16_000;
    private static readonly WaveFormat Voice = new(Rate, 16, 1);

    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private SupervisedProcess? _agent;
    private Thread? _microphoneThread;
    private volatile bool _capturing;
    private bool _windowsEchoCancelling;
    private WaveOutEvent? _speaker;
    private BufferedWaveProvider? _incoming;
    private long _closedUntil;      // the microphone stays closed until this tick (echo gate)
    private long _fromCall, _intoCall, _gated;
    private long _startedAt;

    /// <summary>Close the microphone while the caller is speaking. Switch off when using headphones.</summary>
    public bool EchoGate { get; set; } = true;
    /// <summary>How far above the line's own noise the caller must be before the microphone is closed (16-bit scale).</summary>
    public int GateLevel { get; set; } = 90;
    /// <summary>How long the microphone stays closed after the caller's last sound, in milliseconds.</summary>
    public int HoldMs { get; set; } = 450;
    /// <summary>
    /// Switch the phone's own microphone off for the call, so the far end hears the user once (through the
    /// laptop) and not the room a second time through the phone. Confirmed in a real call on the
    /// test phone: with it off, the laptop's voice still reached the far end clearly.
    /// </summary>
    public bool MutePhoneMicrophone { get; set; } = true;
    /// <summary>Strength at which the caller is played on the laptop (1 = as delivered by the phone).</summary>
    public double PlaybackGain { get; set; } = 0.55;

    /// <summary>The phone started ringing.</summary>
    public event Action? Ringing;
    public bool InCall { get { lock (_gate) return _agent is not null; } }
    /// <summary>
    /// Whether the phone-side program file is in place. Starting before that ran a half-replaced file
    /// once (it died with exit code 134 and had to be restarted).
    /// </summary>
    public Func<bool> Ready { get; set; } = () => true;
    private int _carry = -1;        // a lone byte left over when a piece of sound ended mid-sample
    private bool _primed;           // playback starts once a little sound has gathered, to ride out uneven arrival
    private long _underruns, _skips;
    private long _lastPieceAt, _worstGap, _windowBytes, _windowClipped, _windowStart, _micBytes, _micGated;
    private double _windowSum, _micSum;
    private double _floor = 20000;  // the line's own noise level, learnt during the call

    public void Start() => _ = Task.Run(WatchAsync);

    private async Task WatchAsync()
    {
        var last = 0;
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var state = 0;
                if (serial() is { } device)
                {
                    var (_, text) = await supervisor.Adb.ShellAsync(device, "dumpsys telephony.registry | grep -m1 mCallState", TimeSpan.FromSeconds(5));
                    var at = text.IndexOf("mCallState=", StringComparison.Ordinal);
                    if (at >= 0 && at + 11 < text.Length && char.IsDigit(text[at + 11])) state = text[at + 11] - '0';
                    if (state == 2 && !InCall && Ready())
                    {
                        // A phone-side program left over from an earlier call (its laptop end died) would
                        // record and play alongside the new one. Found during testing: two were running at
                        // once and the sound on the laptop crackled.
                        await supervisor.Adb.ShellAsync(device, "pkill -f 'agent.Main call'", TimeSpan.FromSeconds(5));
                        Begin(device);
                    }
                }
                if (state != 2 && InCall) End();
                if (state == 1 && last != 1) Ringing?.Invoke();
                last = state;
            }
            catch (Exception e) when (e is not OperationCanceledException) { /* the phone is away; ask again */ }
            try { await Task.Delay(InCall ? 1500 : 1200, _stop.Token); } catch (OperationCanceledException) { break; }
        }
    }

    private void Begin(string device)
    {
        lock (_gate)
        {
            if (_agent is not null) return;
            _fromCall = _intoCall = _gated = 0;
            _startedAt = Environment.TickCount64;
            try
            {
                _incoming = new BufferedWaveProvider(Voice, TimeSpan.FromMilliseconds(1000)) { DiscardOnBufferOverflow = true };
                _speaker = new WaveOutEvent { BufferMilliseconds = 30, NumberOfBuffers = 3 };
                _speaker.Init(_incoming);
                _primed = false; _carry = -1; _underruns = 0; _skips = 0; _floor = 20000;
                _lastPieceAt = 0; _windowStart = 0; _windowBytes = 0; _windowClipped = 0; _windowSum = 0; _worstGap = 0; _micSum = 0; _micBytes = 0; _micGated = 0;

                // Both directions travel as text, one Base64 line per 20 ms. Raw sound cannot pass through
                // the debugging tool on Windows unharmed: going in, the byte 0x1A ends the input; coming
                // out, an extra byte is inserted after every line-feed byte, which shifts every later
                // sample and turns speech into noise. That second fault was the crackling heard in the
                // first real calls; a loop test (send a known signal, get it back, compare) showed 0.67%
                // extra bytes and almost no sample intact, and 320,000 of 320,000 intact as text.
                _agent = supervisor.StartInteractive("call", device,
                    $"CLASSPATH={PhoneFusion.Core.Engine.PhonePackages.AgentOnPhone} app_process / com.phonefusion.agent.Main call{(MutePhoneMicrophone ? " mute-mic" : "")}",
                    line =>
                    {
                        try { OnFromCall(Convert.FromBase64String(line.Trim())); }
                        catch (FormatException) { /* a line of text that is not sound */ }
                    });

                _capturing = true;
                _microphoneThread = new Thread(CaptureMicrophone) { IsBackground = true, Name = "call-microphone", Priority = ThreadPriority.AboveNormal };
                _microphoneThread.Start();
                log("call connected: using the laptop's microphone and speakers" + (MutePhoneMicrophone ? ", phone's own microphone off" : "") + (EchoGate ? " (microphone closes while the caller speaks)" : ""));
            }
            catch (Exception e)
            {
                log($"call audio could not start: {e.Message}");
                Release();
            }
        }
    }

    private void OnFromCall(ReadOnlyMemory<byte> bytes)
    {
        // Sound arrives in pieces of any length. A sample is two bytes; a piece that ends mid-sample must
        // not shift every later sample by one byte (that turns speech into noise), so the odd byte waits
        // for its partner.
        var raw = bytes.Span;
        var whole = new byte[raw.Length + 1];
        var length = 0;
        if (_carry >= 0) { whole[length++] = (byte)_carry; _carry = -1; }
        raw.CopyTo(whole.AsSpan(length));
        length += raw.Length;
        if ((length & 1) == 1) _carry = whole[--length];
        var span = whole.AsSpan(0, length);
        // Measurements for the log (figures only; no sound is kept): how evenly the caller's voice
        // arrives, how much of it there is, and how much of it is at the limit of the scale.
        var now = Environment.TickCount64;
        if (_lastPieceAt != 0) _worstGap = Math.Max(_worstGap, now - _lastPieceAt);
        _lastPieceAt = now;
        _windowBytes += length;
        for (var i = 0; i + 1 < length; i += 2)
        {
            var s = (short)(whole[i] | whole[i + 1] << 8);
            if (s > 32000 || s < -32000) _windowClipped++;
            _windowSum += (double)s * s;
        }
        // The phone hands the caller over very loud: 263 samples in 14 s were at the limit of the scale
        // in a test capture, which is heard as crackling. Played back at a little over half strength.
        for (var i = 0; i + 1 < length; i += 2)
        {
            var quieter = (short)((short)(whole[i] | whole[i + 1] << 8) * PlaybackGain);
            whole[i] = (byte)quieter; whole[i + 1] = (byte)(quieter >> 8);
        }
        var incoming = _incoming;
        if (incoming is null) return;
        incoming.AddSamples(whole, 0, length);
        Interlocked.Add(ref _fromCall, length);
        // Play once 120 ms has gathered; if the store runs dry, gather again instead of stuttering.
        // The store must stay small. Measured in a real call: it sat at 580 ms of its 600 for the whole
        // call (a burst at the start filled it and, with sound arriving exactly as fast as it is played,
        // it never emptied). That is over half a second of delay, and every further piece pushed older
        // sound out, which clicks. When it holds more than 300 ms, the oldest is skipped down to 150 ms:
        // one small jump instead of a standing delay.
        if (incoming.BufferedDuration.TotalMilliseconds > 300)
        {
            var skip = (int)((incoming.BufferedDuration.TotalMilliseconds - 150) * Rate * 2 / 1000) & ~1;
            var scrap = new byte[skip];
            incoming.Read(scrap.AsSpan());
            _skips++;
        }
        Report();
        if (!_primed && incoming.BufferedDuration.TotalMilliseconds >= 100) { _primed = true; try { _speaker?.Play(); } catch (Exception) { } }
        else if (_primed && incoming.BufferedDuration.TotalMilliseconds < 5) { _primed = false; _underruns++; try { _speaker?.Pause(); } catch (Exception) { } }
        if (!EchoGate) return;
        double sum = 0;
        var count = 0;
        for (var i = 0; i + 1 < span.Length; i += 2) { var sample = (short)(span[i] | span[i + 1] << 8); sum += (double)sample * sample; count++; }
        if (count == 0) return;
        // "The caller is speaking" cannot be a fixed loudness: the line is never silent (a steady 1000-2000
        // was measured with nobody talking), and a fixed level kept the microphone closed 88% of a call.
        // The quietest level heard recently is taken as the line's own noise; speech is well above it.
        var level = Math.Sqrt(sum / count);
        _floor = level < _floor ? level : Math.Min(_floor * 1.01 + 1, 20000); // drops at once, creeps up slowly
        // The microphone must stay closed until the caller's words have left the speakers and died away
        // in the room: about 100 ms waiting to be played, the sound card's own delay, and the room. With
        // a hold of 250 ms the microphone reopened while the words were still coming out (measured in a
        // real call: closed only 11-38% of the time while the caller spoke, and the caller heard an echo).
        if (level > _floor * 2 + GateLevel) Volatile.Write(ref _closedUntil, Environment.TickCount64 + HoldMs);
    }

    /// <summary>Every five seconds of a call, one line of figures about the sound in both directions.</summary>
    private void Report()
    {
        var now = Environment.TickCount64;
        if (_windowStart == 0) { _windowStart = now; return; }
        var ms = now - _windowStart;
        if (ms < 5000) return;
        var samples = Math.Max(1, _windowBytes / 2);
        var micSamples = Math.Max(1, Interlocked.Read(ref _micBytes) / 2);
        log($"call sound, last {ms / 1000.0:0.0} s: from caller {_windowBytes * 1000.0 / ms / (Rate * 2):P0} of real time, worst gap {_worstGap} ms, " +
            $"loudness {Math.Sqrt(_windowSum / samples):0}, at the limit {_windowClipped * 100.0 / samples:0.00}%, line noise {_floor:0}, store {_incoming?.BufferedDuration.TotalMilliseconds:0} ms, {_underruns} dry runs, {_skips} catch-ups; " +
            $"microphone {Interlocked.Read(ref _micBytes) * 1000.0 / ms / (Rate * 2):P0} of real time, loudness {Math.Sqrt(_micSum / micSamples):0}, closed {Interlocked.Read(ref _micGated) * 100.0 / Math.Max(1, Interlocked.Read(ref _micBytes)):0}%");
        _windowStart = now; _windowBytes = 0; _windowClipped = 0; _windowSum = 0; _worstGap = 0; _micSum = 0;
        Interlocked.Exchange(ref _micBytes, 0); Interlocked.Exchange(ref _micGated, 0);
    }

    /// <summary>
    /// Reads the microphone as a "communications" stream. That category is what tells Windows this is a
    /// call: on Windows 11 it switches on the system's own echo cancellation and noise suppression for
    /// the stream (with what is playing on the speakers as the reference), which is the proper cure for
    /// the caller hearing themselves. The simple closing of the microphone while the caller speaks is
    /// kept as a second line, because how well the system's cancellation works depends on the sound driver.
    ///
    /// The sound card delivers its own format (usually 48 kHz, two channels, floating point); it is
    /// brought to 16 kHz mono here and sent on in 20 ms pieces.
    /// </summary>
    private void CaptureMicrophone()
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            using var device = devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            using var client = device.CreateAudioClient();
            try { client.SetClientProperties(AudioStreamCategory.Communications); } catch (Exception e) { log($"call microphone: communications mode not available ({e.Message})"); }
            var format = client.MixFormat;
            client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.None, 1_000_000, 0, format, Guid.Empty); // 100 ms of room
            try
            {
                using var cancellation = client.TryGetAcousticEchoCancellationControl();
                if (cancellation is not null) { cancellation.UseDefaultReferenceEndpoint(); _windowsEchoCancelling = true; }
            }
            catch (Exception) { /* older Windows: no such control */ }
            log($"call microphone: {device.FriendlyName}, {format.SampleRate} Hz, {format.Channels} channel(s), {format.BitsPerSample}-bit; Windows echo cancellation control: {(_windowsEchoCancelling ? "yes" : "not offered")}");

            var capture = client.AudioCaptureClient;
            var channels = format.Channels;
            var bytesPerSample = format.BitsPerSample / 8;
            var isFloat = format.BitsPerSample == 32;
            var step = (double)Rate / format.SampleRate; // output samples per input frame
            double position = 0, sum = 0;
            var count = 0;
            var frame = new byte[Rate / 50 * 2];
            var filled = 0;
            var raw = new byte[format.SampleRate * channels * bytesPerSample / 5];
            client.Start();
            while (_capturing)
            {
                Thread.Sleep(5);
                while (_capturing && capture.GetNextPacketSize() > 0)
                {
                    var pointer = capture.GetBuffer(out var frames, out var flags);
                    var bytes = frames * channels * bytesPerSample;
                    if (bytes > raw.Length) raw = new byte[bytes];
                    if ((flags & AudioClientBufferFlags.Silent) != 0) Array.Clear(raw, 0, bytes);
                    else System.Runtime.InteropServices.Marshal.Copy(pointer, raw, 0, bytes);
                    capture.ReleaseBuffer(frames);
                    for (var i = 0; i < frames; i++)
                    {
                        // One value for the frame: the channels averaged.
                        double value = 0;
                        for (var c = 0; c < channels; c++)
                        {
                            var at = (i * channels + c) * bytesPerSample;
                            value += isFloat ? BitConverter.ToSingle(raw, at) : BitConverter.ToInt16(raw, at) / 32768.0;
                        }
                        // Averaging the frames that fall into one 16 kHz sample also removes the pitches too high for it.
                        sum += value / channels; count++;
                        position += step;
                        if (position < 1) continue;
                        position -= 1;
                        var sample = (short)Math.Clamp(sum / count * 32767, short.MinValue, short.MaxValue);
                        sum = 0; count = 0;
                        frame[filled++] = (byte)sample; frame[filled++] = (byte)(sample >> 8);
                        if (filled == frame.Length) { SendMicrophone(frame, filled); filled = 0; }
                    }
                }
            }
            client.Stop();
        }
        catch (Exception e) { log($"call microphone stopped: {e.Message}"); }
    }

    private void SendMicrophone(byte[] buffer, int length)
    {
        var input = _agent?.Input;
        if (input is null || length == 0) return;
        var e = (BytesRecorded: length, Buffer: buffer);
        var frame = e.Buffer.AsSpan(0, e.BytesRecorded);
        double micSum = 0;
        for (var i = 0; i + 1 < frame.Length; i += 2) { var s = (short)(frame[i] | frame[i + 1] << 8); micSum += (double)s * s; }
        _micSum += micSum;
        Interlocked.Add(ref _micBytes, e.BytesRecorded);
        if (EchoGate && Environment.TickCount64 < Volatile.Read(ref _closedUntil))
        {
            frame.Clear(); // silence keeps the stream's timing; only the content is withheld
            Interlocked.Add(ref _gated, e.BytesRecorded);
            Interlocked.Add(ref _micGated, e.BytesRecorded);
        }
        // Text, one line per 20 ms: the debugging tool reads its input as text on Windows and would take
        // the byte 0x1A in raw sound as the end of input (measured: a tone was cut off after 11 bytes).
        var line = Encoding.ASCII.GetBytes(Convert.ToBase64String(frame) + "\n");
        try { lock (_gate) { input.Write(line); input.Flush(); } Interlocked.Add(ref _intoCall, e.BytesRecorded); }
        catch (Exception error) when (error is IOException or ObjectDisposedException) { /* the agent is restarting or the call ended */ }
    }

    private void End()
    {
        lock (_gate)
        {
            if (_agent is null) return;
            var seconds = (Environment.TickCount64 - _startedAt) / 1000.0;
            log($"call ended after {seconds:0} s ({_underruns} pauses for late sound): heard {_fromCall / 2.0 / Rate:0} s from the caller, sent {_intoCall / 2.0 / Rate:0} s from the microphone" +
                (EchoGate ? $" ({_gated * 100.0 / Math.Max(1, _intoCall):0}% of it closed while the caller spoke)" : ""));
            Release();
        }
    }

    private void Release()
    {
        _capturing = false;
        _microphoneThread = null;
        try { _speaker?.Stop(); _speaker?.Dispose(); } catch (Exception) { }
        _speaker = null; _incoming = null;
        var agent = _agent;
        _agent = null;
        if (agent is not null) _ = supervisor.CloseWindowAsync(agent);
    }

    public void Dispose()
    {
        _stop.Cancel();
        lock (_gate) Release();
    }
}
