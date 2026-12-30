using System.IO;
using System.Text;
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
    private WaveInEvent? _microphone;
    private WaveOutEvent? _speaker;
    private BufferedWaveProvider? _incoming;
    private long _closedUntil;      // the microphone stays closed until this tick (echo gate)
    private long _fromCall, _intoCall, _gated;
    private long _startedAt;

    /// <summary>Close the microphone while the caller is speaking. Switch off when using headphones.</summary>
    public bool EchoGate { get; set; } = true;
    /// <summary>How far above the line's own noise the caller must be before the microphone is closed (16-bit scale).</summary>
    public int GateLevel { get; set; } = 250;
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
    private long _underruns;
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
                _incoming = new BufferedWaveProvider(Voice, TimeSpan.FromMilliseconds(600)) { DiscardOnBufferOverflow = true };
                _speaker = new WaveOutEvent { BufferMilliseconds = 40, NumberOfBuffers = 3 };
                _speaker.Init(_incoming);
                _primed = false; _carry = -1; _underruns = 0; _floor = 20000;

                _agent = supervisor.StartDuplex("call", device,
                    $"CLASSPATH={PhoneFusion.Core.Engine.PhonePackages.AgentOnPhone} app_process / com.phonefusion.agent.Main call",
                    OnFromCall);

                _microphone = new WaveInEvent { WaveFormat = Voice, BufferMilliseconds = 20 };
                _microphone.DataAvailable += OnMicrophone;
                _microphone.StartRecording();
                log("call connected: using the laptop's microphone and speakers" + (EchoGate ? " (microphone closes while the caller speaks)" : ""));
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
        if (!_primed && incoming.BufferedDuration.TotalMilliseconds >= 120) { _primed = true; try { _speaker?.Play(); } catch (Exception) { } }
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
        if (level > _floor * 2.5 + GateLevel) Volatile.Write(ref _closedUntil, Environment.TickCount64 + 250);
    }

    private void OnMicrophone(object? sender, WaveInEventArgs e)
    {
        var input = _agent?.Input;
        if (input is null || e.BytesRecorded == 0) return;
        var frame = e.Buffer.AsSpan(0, e.BytesRecorded);
        if (EchoGate && Environment.TickCount64 < Volatile.Read(ref _closedUntil))
        {
            frame.Clear(); // silence keeps the stream's timing; only the content is withheld
            Interlocked.Add(ref _gated, e.BytesRecorded);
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
        try { _microphone?.StopRecording(); _microphone?.Dispose(); } catch (Exception) { }
        try { _speaker?.Stop(); _speaker?.Dispose(); } catch (Exception) { }
        _microphone = null; _speaker = null; _incoming = null;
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
