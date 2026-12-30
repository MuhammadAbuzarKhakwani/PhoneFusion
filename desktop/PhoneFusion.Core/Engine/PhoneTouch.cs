using System.Globalization;
using System.Text;
using PhoneFusion.Core.Supervision;

namespace PhoneFusion.Core.Engine;

/// <summary>
/// Sends finger touches to the phone through the agent's touch injector, which runs on the phone as the
/// shell user. Used for two-finger touchpad swipes: nothing on the laptop's own pointer is moved.
/// </summary>
public sealed class PhoneTouch(SessionSupervisor supervisor, PhonePackages packages)
{
    private SupervisedProcess? _process;
    private readonly object _write = new();

    /// <summary>The phone's screen size as last reported by the injector; null until it is ready.</summary>
    public (int Width, int Height)? Screen { get; private set; }
    public bool Ready => Screen is not null && _process?.Input is not null;

    public event Action<string>? Log;

    /// <summary>Ask the injector to report every stroke it receives (for testing).</summary>
    public bool Verbose { get; set; }

    public async Task StartAsync(string serial)
    {
        if (_process is not null) return;
        await AgentFile.EnsureAsync(supervisor.Adb, serial, packages).ConfigureAwait(false);
        _process = supervisor.StartInteractive("touch", serial,
            $"CLASSPATH={PhonePackages.AgentOnPhone} app_process / com.phonefusion.agent.Main touch{(Verbose ? " verbose" : "")}",
            line =>
            {
                var parts = line.Trim().Split(' ');
                if (parts.Length == 2 && parts[0] == "PONG" && int.TryParse(parts[1], out var id))
                {
                    if (_pings.TryRemove(id, out var waiting)) waiting.TrySetResult(System.Diagnostics.Stopwatch.GetTimestamp());
                    return;
                }
                if (parts.Length == 3 && parts[0] == "READY" && int.TryParse(parts[1], out var w) && int.TryParse(parts[2], out var h))
                {
                    Screen = (w, h);
                    Log?.Invoke($"touch injector ready, screen {w}x{h}");
                }
                else if (line.Length > 0) Log?.Invoke("touch injector: " + line.Trim());
            });
        _process.StateChanged += (_, state) => { if (state != SupervisedState.Running) Screen = null; };
    }

    private int _warming;

    /// <summary>
    /// Over Wi-Fi a phone that has nothing to send lets its radio doze, and the first command after a quiet
    /// moment waits for it to wake. While this is on, a tiny question is sent to the phone many times a
    /// second and answered, which keeps the radio awake, so the first touch is as quick as the rest.
    /// Meant to be on only while the pointer is over the phone window.
    /// </summary>
    public bool KeepWarm
    {
        get => Volatile.Read(ref _warming) == 1;
        set
        {
            if (!value) { Volatile.Write(ref _warming, 0); return; }
            if (Interlocked.Exchange(ref _warming, 1) == 1) return;
            _ = Task.Run(async () =>
            {
                while (Volatile.Read(ref _warming) == 1)
                {
                    if (Ready) await PingAsync().ConfigureAwait(false);
                    await Task.Delay(WarmIntervalMs).ConfigureAwait(false);
                }
            });
        }
    }
    public int WarmIntervalMs { get; set; } = 30;

    /// <summary>Stops the injector, for example before starting it again over a different connection.</summary>
    public async Task StopAsync()
    {
        Screen = null;
        var process = Interlocked.Exchange(ref _process, null);
        if (process is not null) await supervisor.CloseWindowAsync(process).ConfigureAwait(false);
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, TaskCompletionSource<long>> _pings = new();
    private int _nextPing;
    private long _downAt;

    /// <summary>
    /// Times one command to the injector and its answer: laptop, ADB, USB, the phone's shell and back.
    /// Returns milliseconds, or null if there was no answer within a second.
    /// </summary>
    public async Task<double?> PingAsync()
    {
        var stream = _process?.Input;
        if (stream is null) return null;
        var id = Interlocked.Increment(ref _nextPing);
        var waiting = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pings[id] = waiting;
        var sent = System.Diagnostics.Stopwatch.GetTimestamp();
        try { lock (_write) { stream.Write(Encoding.ASCII.GetBytes($"P {id}\n")); stream.Flush(); } }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { _pings.TryRemove(id, out _); return null; }
        if (await Task.WhenAny(waiting.Task, Task.Delay(1000)).ConfigureAwait(false) != waiting.Task) { _pings.TryRemove(id, out _); return null; }
        return (waiting.Task.Result - sent) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
    }

    /// <summary>Presses and releases one Android key (key code) on the phone.</summary>
    public void Key(int code)
    {
        var stream = _process?.Input;
        if (stream is null) return;
        try { lock (_write) { stream.Write(Encoding.ASCII.GetBytes($"K {code}\n")); stream.Flush(); } }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { /* the injector is restarting */ }
    }

    /// <summary>One straight finger stroke between two points (screen fractions), paced in real time.</summary>
    public async Task SwipeAsync(double x1, double y1, double x2, double y2, int milliseconds)
    {
        const int steps = 8;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Send('D', x1, y1, 0);
        for (var i = 1; i <= steps; i++)
        {
            var at = milliseconds * i / steps;
            var wait = at - (int)watch.ElapsedMilliseconds;
            if (wait > 0) await Task.Delay(wait).ConfigureAwait(false);
            Send('M', x1 + (x2 - x1) * i / steps, y1 + (y2 - y1) * i / steps, at);
        }
        Send('U', x2, y2, milliseconds + 2);
    }

    /// <summary>Finger down, moved or lifted at a point given as fractions of the screen (0 to 1).</summary>
    public void Send(char action, double x, double y, double? sinceDownMs = null)
    {
        // Each command carries its own time since the finger went down, so the phone can stamp the
        // touch with when it happened on the laptop, not when the command happened to arrive.
        if (action == 'D') _downAt = System.Diagnostics.Stopwatch.GetTimestamp();
        var since = sinceDownMs is { } given ? (long)Math.Round(given) : (System.Diagnostics.Stopwatch.GetTimestamp() - _downAt) * 1000 / System.Diagnostics.Stopwatch.Frequency;
        var stream = _process?.Input;
        if (stream is null) return;
        var line = string.Create(CultureInfo.InvariantCulture, $"{action} {Math.Clamp(x, 0, 1):0.####} {Math.Clamp(y, 0, 1):0.####} {since}\n");
        try
        {
            lock (_write)
            {
                stream.Write(Encoding.ASCII.GetBytes(line));
                stream.Flush();
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { /* the injector is restarting */ }
    }
}

/// <summary>Keeps the agent package on the phone up to date without replacing a copy that is in use.</summary>
public static class AgentFile
{
    public static async Task EnsureAsync(Adb adb, string serial, PhonePackages packages)
    {
        // Pushing over a file that a running agent has loaded could break it, so push only when the
        // phone's copy really differs. Compared by SHA-256: comparing sizes was tried and failed, because
        // two different builds came out exactly the same size.
        if (await SameOnPhoneAsync(adb, serial, packages.Agent, PhonePackages.AgentOnPhone).ConfigureAwait(false)) return;
        var (code, pushed) = await adb.RunAsync(TimeSpan.FromSeconds(30), "-s", serial, "push", packages.Agent, PhonePackages.AgentOnPhone).ConfigureAwait(false);
        if (code != 0) throw new IOException("could not copy the agent to the phone: " + pushed.Trim());
    }

    /// <summary>Whether a file on the phone has the same contents as a file on the laptop.</summary>
    public static async Task<bool> SameOnPhoneAsync(Adb adb, string serial, string localPath, string phonePath)
    {
        if (string.IsNullOrEmpty(phonePath)) return false;
        var (_, output) = await adb.ShellAsync(serial, $"sha256sum \"{phonePath}\" 2>/dev/null").ConfigureAwait(false);
        var onPhone = output.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        await using var file = File.OpenRead(localPath);
        var local = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(file).ConfigureAwait(false));
        return onPhone.Length == 64 && onPhone.Equals(local, StringComparison.OrdinalIgnoreCase);
    }
}
