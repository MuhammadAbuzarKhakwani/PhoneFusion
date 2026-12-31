using PhoneFusion.Core.Engine;
using PhoneFusion.Core.Native;

namespace PhoneFusion.Core.Supervision;

/// <summary>
/// The session supervisor (OS1). Owns the job object, the private ADB server and every engine process.
/// It creates them as children, reads their output through pipes, records exit codes, restarts them by
/// policy, and guarantees none of them outlives PhoneFusion.
/// </summary>
public sealed class SessionSupervisor : IAsyncDisposable
{
    private readonly EnginePaths _paths;
    private readonly JobObject _job = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private readonly List<SupervisedProcess> _engines = [];
    private SupervisedProcess? _adbServer;
    private Task? _deviceLoop;
    private IReadOnlyList<AdbDevice> _devices = [];

    public Adb Adb { get; }

    /// <summary>Source name and one line of text, from the supervisor or any child's output pipe.</summary>
    public event Action<string, string>? Log;
    public event Action<IReadOnlyList<AdbDevice>>? DevicesChanged;

    /// <summary>
    /// Sees every fresh device list before anyone else and returns the list to publish. Used by the
    /// wireless link to connect over Wi-Fi and to show one entry per phone.
    /// </summary>
    public Func<IReadOnlyList<AdbDevice>, Task<IReadOnlyList<AdbDevice>>>? DeviceHook { get; set; }

    public SessionSupervisor(EnginePaths paths)
    {
        _paths = paths;
        Adb = new Adb(paths, _job);
    }

    public IReadOnlyList<AdbDevice> Devices { get { lock (_gate) return _devices; } }

    public IReadOnlyList<SupervisedProcess> Engines { get { lock (_gate) return _engines.ToArray(); } }

    public SupervisedProcess? AdbServer => _adbServer;

    /// <summary>What happened to every child during this run (starts, exit codes, restarts). Read by the dashboard.</summary>
    public ProcessJournal Journal { get; } = new();

    /// <summary>Windows' own count of the processes in the job: created, alive now, processor time used.</summary>
    public JobAccounting? JobAccounting => _job.Query();

    private int _startsHeldBack;
    /// <summary>Engine starts that were made to wait for their turn (see <see cref="WaitForDeviceAsync"/>).</summary>
    public int EngineStartsHeldBack => Volatile.Read(ref _startsHeldBack);

    public void Start()
    {
        if (_adbServer is not null) return;
        _adbServer = new SupervisedProcess("adb", () => Adb.ServerSpec, _job);
        _adbServer.OutputLine += (p, line) => Log?.Invoke(p.Name, line);
        _adbServer.StateChanged += (p, state) => Log?.Invoke(p.Name, $"[supervisor] {state}");
        Journal.Watch(_adbServer);
        _adbServer.Start();
        Log?.Invoke("supervisor", $"private ADB server on port {Adb.Port}");
        _deviceLoop = Task.Run(DeviceLoop);
    }

    /// <summary>
    /// Opens one engine window. The process is restarted if it fails, and each restart first waits
    /// until the phone is connected and authorised again, so a pulled cable heals by itself.
    /// A clean exit (the user closed the window) ends the session.
    /// </summary>
    public SupervisedProcess OpenWindow(EngineOptions options)
    {
        var name = options.CameraFacing is not null ? "camera" : options.AppPackage ?? "mirror";
        var engine = new SupervisedProcess(name,
            () => new ProcessSpec(_paths.Client, options.ToArguments())
            {
                Environment = Adb.Environment,
                WorkingDirectory = _paths.Directory,
            },
            // A window the user is looking at should come back fast: first retry after a quarter second,
            // still doubling and still giving up on a crash loop.
            _job, ExitHandling.RestartOnFailure, new RestartPolicy { InitialDelay = TimeSpan.FromMilliseconds(250) })
        {
            ReadyGate = token => WaitForDeviceAsync(options.Serial, token),
        };
        engine.OutputLine += (p, line) => Log?.Invoke(p.Name, line);
        engine.StateChanged += (p, state) => Log?.Invoke(p.Name, $"[supervisor] {state}");
        engine.Ended += (p, clean) =>
        {
            lock (_gate) _engines.Remove(p);
            Log?.Invoke(p.Name, clean ? "[supervisor] closed by user" : "[supervisor] crash loop: giving up");
        };
        lock (_gate) _engines.Add(engine);
        Journal.Watch(engine);
        engine.Start();
        return engine;
    }

    /// <summary>
    /// Runs an ADB command that streams binary data from the phone (the statistics agent), kept alive
    /// like an engine process: restarted if it dies, and only once the phone is connected again.
    /// </summary>
    public SupervisedProcess StartStream(string name, string serial, IReadOnlyList<string> adbArguments,
        Action<ReadOnlyMemory<byte>> onBytes)
    {
        var stream = new SupervisedProcess(name,
            () => new ProcessSpec(_paths.Adb, ["-s", serial, .. adbArguments]) { Environment = Adb.Environment },
            _job, ExitHandling.AlwaysRestart, new RestartPolicy { MaxFailures = 20 })
        {
            BinaryOutput = onBytes,
            ReadyGate = async token =>
            {
                while (!Devices.Any(d => d.Serial == serial && d.State == DeviceState.Device))
                    await Task.Delay(250, token).ConfigureAwait(false);
            },
        };
        stream.OutputLine += (p, line) => Log?.Invoke(p.Name, line);
        lock (_gate) _engines.Add(stream);
        Journal.Watch(stream);
        stream.Start();
        return stream;
    }

    /// <summary>
    /// Runs a program on the phone through "adb shell" with a pipe to its standard input, so the laptop
    /// can send it commands (the touch injector). Supervised like every other child.
    /// </summary>
    public SupervisedProcess StartInteractive(string name, string serial, string shellCommand, Action<string> onLine)
    {
        var child = new SupervisedProcess(name,
            () => new ProcessSpec(_paths.Adb, ["-s", serial, "shell", shellCommand]) { Environment = Adb.Environment, StdinPipe = true },
            _job, ExitHandling.AlwaysRestart, new RestartPolicy { MaxFailures = 20 })
        {
            ReadyGate = async token =>
            {
                while (!Devices.Any(d => d.Serial == serial && d.State == DeviceState.Device))
                    await Task.Delay(250, token).ConfigureAwait(false);
            },
        };
        child.OutputLine += (p, line) => { if (line.StartsWith("[supervisor]")) Log?.Invoke(p.Name, line); else onLine(line); };
        lock (_gate) _engines.Add(child);
        Journal.Watch(child);
        child.Start();
        return child;
    }

    /// <summary>
    /// Runs a program on the phone with raw bytes coming back and a pipe for sending to it (call audio:
    /// sound in both directions). Supervised like every other child.
    /// </summary>
    public SupervisedProcess StartDuplex(string name, string serial, string shellCommand, Action<ReadOnlyMemory<byte>> onBytes)
    {
        var child = new SupervisedProcess(name,
            () => new ProcessSpec(_paths.Adb, ["-s", serial, "shell", shellCommand]) { Environment = Adb.Environment, StdinPipe = true },
            _job, ExitHandling.AlwaysRestart, new RestartPolicy { MaxFailures = 20 })
        {
            BinaryOutput = onBytes,
            ReadyGate = async token =>
            {
                while (!Devices.Any(d => d.Serial == serial && d.State == DeviceState.Device))
                    await Task.Delay(250, token).ConfigureAwait(false);
            },
        };
        child.OutputLine += (p, line) => Log?.Invoke(p.Name, line);
        lock (_gate) _engines.Add(child);
        Journal.Watch(child);
        child.Start();
        return child;
    }

    /// <summary>
    /// Runs one ADB command once, with a pipe to its standard input, and does not restart it: the
    /// process that carries one file to the phone ("adb exec-in"). It is created like every other child,
    /// inside the job object, so a file being sent when PhoneFusion dies does not leave an ADB process
    /// behind. It is listed with the other children while it runs and recorded in the journal.
    /// </summary>
    public SupervisedProcess StartOnce(string name, string serial, IReadOnlyList<string> adbArguments, Action<string> onLine)
    {
        var child = new SupervisedProcess(name,
            () => new ProcessSpec(_paths.Adb, ["-s", serial, .. adbArguments]) { Environment = Adb.Environment, StdinPipe = true },
            _job, ExitHandling.RunOnce);
        child.OutputLine += (_, line) => onLine(line);
        // Off the list as soon as it has stopped, whether it finished, failed or was ended on purpose.
        child.StateChanged += (p, state) => { if (state == SupervisedState.Stopped) lock (_gate) _engines.Remove(p); };
        lock (_gate) _engines.Add(child);
        Journal.Watch(child);
        child.Start();
        return child;
    }

    /// <summary>Closes one window on purpose (for example to reopen it with different settings).</summary>
    public async Task CloseWindowAsync(SupervisedProcess engine)
    {
        lock (_gate) _engines.Remove(engine);
        await engine.DisposeAsync().ConfigureAwait(false);
        Log?.Invoke(engine.Name, "[supervisor] closed");
    }

    private readonly SemaphoreSlim _startTurn = new(1, 1);
    private long? _lastEngineStart;

    /// <summary>Minimum time between two engine starts. See <see cref="WaitForDeviceAsync"/>.</summary>
    public static readonly TimeSpan EngineStartSpacing = TimeSpan.FromMilliseconds(1200);

    // Runs before every engine start. Two things must hold:
    //   1. the phone is connected and authorised;
    //   2. no other engine process was started in the last 1.2 seconds. Found on a real phone: two
    //      engines started in the same instant choose the same session identifier, connect to each
    //      other's server and both fail. Taking turns removes the race.
    private async Task WaitForDeviceAsync(string serial, CancellationToken token)
    {
        while (!Devices.Any(d => d.Serial == serial && d.State == DeviceState.Device))
            await Task.Delay(250, token).ConfigureAwait(false);

        await _startTurn.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_lastEngineStart is { } last)
            {
                var wait = EngineStartSpacing - TimeSpan.FromMilliseconds(Environment.TickCount64 - last);
                if (wait > TimeSpan.Zero) Interlocked.Increment(ref _startsHeldBack);
                if (wait > TimeSpan.Zero) await Task.Delay(wait, token).ConfigureAwait(false);
            }
            _lastEngineStart = Environment.TickCount64;
        }
        finally { _startTurn.Release(); }
    }

    private async Task DeviceLoop()
    {
        var token = _stop.Token;
        while (!token.IsCancellationRequested)
        {
            try
            {
                var devices = await Adb.ListDevicesAsync().ConfigureAwait(false);
                if (DeviceHook is { } hook) devices = await hook(devices).ConfigureAwait(false);
                bool changed;
                lock (_gate)
                {
                    changed = !devices.SequenceEqual(_devices);
                    _devices = devices;
                }
                if (changed)
                {
                    Log?.Invoke("supervisor", devices.Count == 0
                        ? "no phone connected"
                        : string.Join(", ", devices.Select(d => $"{d.Serial} ({d.State})")));
                    DevicesChanged?.Invoke(devices);
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Log?.Invoke("supervisor", $"device check failed: {e.Message}");
            }
            try { await Task.Delay(1000, token).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        if (_deviceLoop is not null) await _deviceLoop.ConfigureAwait(false);
        foreach (var engine in Engines) await engine.DisposeAsync().ConfigureAwait(false);
        if (_adbServer is not null) await _adbServer.DisposeAsync().ConfigureAwait(false);
        _job.Dispose(); // anything still alive is terminated by the kernel here
        _stop.Dispose();
    }
}
