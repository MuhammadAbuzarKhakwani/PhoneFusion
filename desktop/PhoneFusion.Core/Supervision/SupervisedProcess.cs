using PhoneFusion.Core.Native;

namespace PhoneFusion.Core.Supervision;

public enum SupervisedState { Stopped, Starting, Running, Backoff, CrashLoop }

/// <summary>How a child should be treated when it exits by itself.</summary>
public enum ExitHandling
{
    /// <summary>Restart on any exit (services such as the ADB server).</summary>
    AlwaysRestart,
    /// <summary>Restart only on a non-zero exit code; exit code 0 means the user closed it.</summary>
    RestartOnFailure,
    /// <summary>Never restart: a command that runs once and ends (sending one file to the phone).</summary>
    RunOnce,
}

/// <summary>
/// One instance of a child has ended. <paramref name="StoppedByParent"/> is true when PhoneFusion ended it
/// on purpose (a window closed, the app exiting), so its exit code says nothing about a fault.
/// </summary>
public sealed record ProcessExit(int ProcessId, int ExitCode, TimeSpan RanFor, bool StoppedByParent)
{
    /// <summary>True for a run-once child that ended with exit code 0: it did its work, nothing failed.</summary>
    public bool Completed { get; init; }
}

/// <summary>
/// One child process kept alive by the supervisor (OS1): started inside the job object, its output
/// read through a pipe, its exit code recorded, and restarted according to a <see cref="RestartPolicy"/>.
/// </summary>
public sealed class SupervisedProcess : IAsyncDisposable
{
    private readonly Func<ProcessSpec> _spec;
    private readonly JobObject _job;
    private readonly RestartPolicy _policy;
    private readonly ExitHandling _handling;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private ChildProcess? _current;
    private Task? _loop;

    public string Name { get; }
    public SupervisedState State { get; private set; } = SupervisedState.Stopped;
    public int RestartCount { get; private set; }
    public int? LastExitCode { get; private set; }

    // Figures for the dashboard. They are only ever added to, by the one loop that runs this child.
    private long _earlierOutput, _earlierInput;
    /// <summary>How many process instances have been started under this name (1 + restarts that got as far as starting).</summary>
    public int StartCount { get; private set; }
    /// <summary>When the current or latest instance started; null before the first start.</summary>
    public DateTimeOffset? LastStartedAt { get; private set; }
    /// <summary>The delay chosen before the most recent restart; null if it has never been restarted.</summary>
    public TimeSpan? LastRestartDelay { get; private set; }
    /// <summary>True when the parent holds a pipe to the child's standard input (commands or sound go down it).</summary>
    public bool HasInputPipe { get; private set; }
    /// <summary>Bytes read from the child's output pipe, over every instance.</summary>
    public long OutputBytes { get { lock (_gate) return _earlierOutput + (_current?.OutputBytes ?? 0); } }
    /// <summary>Bytes written to the child's input pipe, over every instance.</summary>
    public long InputBytes { get { lock (_gate) return _earlierInput + (_current?.InputBytes ?? 0); } }
    /// <summary>
    /// Awaited before every start. Lets a restart wait for a precondition (for an engine process: the
    /// phone being connected again) instead of failing repeatedly and being judged a crash loop.
    /// </summary>
    public Func<CancellationToken, Task>? ReadyGate { get; set; }
    /// <summary>
    /// If set, the child's output is delivered here as raw bytes and <see cref="OutputLine"/> carries only
    /// the supervisor's own messages. For children that write binary data, such as the statistics agent.
    /// </summary>
    public Action<ReadOnlyMemory<byte>>? BinaryOutput { get; set; }
    public ProcessPriority Priority { get; set; } = ProcessPriority.Normal;
    public ulong? AffinityMask { get; set; }

    /// <summary>
    /// Sets the Windows priority class of the running instance now, and of every later instance.
    /// Returns false if Windows refused (the reason is reported on <see cref="OutputLine"/>).
    /// </summary>
    public bool SetPriorityNow(ProcessPriority priority)
    {
        Priority = priority;
        try { lock (_gate) _current?.SetPriority(priority); return true; }
        catch (System.ComponentModel.Win32Exception e) { OutputLine?.Invoke(this, $"[supervisor] priority not changed: {e.Message}"); return false; }
    }

    /// <summary>Pins the running instance, and every later one, to the cores whose bits are set. The mask must name at least one core this computer has.</summary>
    public bool SetAffinityNow(ulong mask)
    {
        try { lock (_gate) _current?.SetAffinity(mask); AffinityMask = mask; return true; }
        catch (System.ComponentModel.Win32Exception e) { OutputLine?.Invoke(this, $"[supervisor] affinity not changed: {e.Message}"); return false; }
    }

    public event Action<SupervisedProcess, string>? OutputLine;
    public event Action<SupervisedProcess, SupervisedState>? StateChanged;
    /// <summary>Raised each time a new process instance is running; argument is its process ID.</summary>
    public event Action<SupervisedProcess, int>? Started;
    /// <summary>Raised when the process ended and will not be restarted. True means a clean exit.</summary>
    public event Action<SupervisedProcess, bool>? Ended;
    /// <summary>Raised each time an instance has exited, whatever happens next.</summary>
    public event Action<SupervisedProcess, ProcessExit>? Exited;
    /// <summary>Raised when a restart has been scheduled, with the delay before it.</summary>
    public event Action<SupervisedProcess, TimeSpan>? RestartScheduled;

    /// <param name="spec">Called before every start, so a restart can pick up changed arguments.</param>
    public SupervisedProcess(string name, Func<ProcessSpec> spec, JobObject job,
        ExitHandling handling = ExitHandling.AlwaysRestart, RestartPolicy? policy = null)
    {
        Name = name;
        _spec = spec;
        _job = job;
        _handling = handling;
        _policy = policy ?? new RestartPolicy();
    }

    public int? ProcessId { get { lock (_gate) return _current?.Id; } }

    /// <summary>The running instance's standard input, if its specification asked for a pipe; otherwise null.</summary>
    public Stream? Input { get { lock (_gate) return _current?.Input; } }

    public (ulong Read, ulong Written) GetIoBytes()
    {
        lock (_gate) return _current?.GetIoBytes() ?? (0, 0);
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_loop is not null) return;
            _loop = Task.Run(RunLoop);
        }
    }

    /// <summary>Terminates the running instance; the supervisor then treats it like any other failure.</summary>
    public void KillCurrent()
    {
        lock (_gate) _current?.Kill();
    }

    private async Task RunLoop()
    {
        var token = _stop.Token;
        while (!token.IsCancellationRequested)
        {
            SetState(SupervisedState.Starting);
            if (ReadyGate is { } gate)
            {
                try { await gate(token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
                catch (Exception e)
                {
                    // A failing gate must be visible and retried, never a silently dead supervisor loop.
                    OutputLine?.Invoke(this, $"[supervisor] start condition failed: {e.Message}");
                    if (!await BackoffAsync(TimeSpan.Zero, token).ConfigureAwait(false)) return;
                    continue;
                }
            }
            ChildProcess child;
            try
            {
                child = ChildProcess.Start(_spec(), _job, line => OutputLine?.Invoke(this, line), BinaryOutput);
                if (Priority != ProcessPriority.Normal) child.SetPriority(Priority);
                if (AffinityMask is { } mask) child.SetAffinity(mask);
            }
            catch (Exception e)
            {
                OutputLine?.Invoke(this, $"[supervisor] start failed: {e.Message}");
                if (_handling == ExitHandling.RunOnce) { SetState(SupervisedState.Stopped); Ended?.Invoke(this, false); return; }
                if (!await BackoffAsync(TimeSpan.Zero, token).ConfigureAwait(false)) return;
                continue;
            }

            lock (_gate) _current = child;
            StartCount++;
            LastStartedAt = child.StartedAt;
            HasInputPipe = child.Input is not null;
            SetState(SupervisedState.Running);
            Started?.Invoke(this, child.Id);

            var exitCode = await child.Exited.ConfigureAwait(false);
            var ranFor = DateTimeOffset.UtcNow - child.StartedAt;
            lock (_gate)
            {
                _current = null;
                _earlierOutput += child.OutputBytes;
                _earlierInput += child.InputBytes;
            }
            child.Dispose();
            LastExitCode = exitCode;
            Exited?.Invoke(this, new ProcessExit(child.Id, exitCode, ranFor, token.IsCancellationRequested)
            {
                Completed = _handling == ExitHandling.RunOnce && exitCode == 0,
            });
            OutputLine?.Invoke(this, $"[supervisor] exited with code {exitCode} after {ranFor.TotalSeconds:0.0} s");

            if (token.IsCancellationRequested) break;
            if (_handling == ExitHandling.RunOnce || (_handling == ExitHandling.RestartOnFailure && exitCode == 0))
            {
                SetState(SupervisedState.Stopped);
                Ended?.Invoke(this, exitCode == 0);
                return;
            }
            if (!await BackoffAsync(ranFor, token).ConfigureAwait(false)) return;
        }
        SetState(SupervisedState.Stopped);
    }

    private async Task<bool> BackoffAsync(TimeSpan ranFor, CancellationToken token)
    {
        var delay = _policy.OnExit(DateTimeOffset.UtcNow, ranFor);
        if (delay is null)
        {
            SetState(SupervisedState.CrashLoop);
            Ended?.Invoke(this, false);
            return false;
        }
        RestartCount++;
        LastRestartDelay = delay.Value;
        RestartScheduled?.Invoke(this, delay.Value);
        SetState(SupervisedState.Backoff);
        try { await Task.Delay(delay.Value, token).ConfigureAwait(false); }
        catch (OperationCanceledException) { SetState(SupervisedState.Stopped); return false; }
        return true;
    }

    private void SetState(SupervisedState state)
    {
        if (State == state) return;
        State = state;
        StateChanged?.Invoke(this, state);
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        KillCurrent();
        if (_loop is not null) await _loop.ConfigureAwait(false);
        _stop.Dispose();
    }
}
