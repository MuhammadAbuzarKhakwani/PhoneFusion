using System.Diagnostics;

namespace PhoneFusion.Core.Supervision;

/// <summary>One step of a recovery, with the time since the child was ended.</summary>
public sealed record RecoveryStep(double Milliseconds, string What);

/// <summary>
/// Ends one supervised child on purpose and times what the supervisor does about it.
///
/// The problem: "the supervisor restarts a failed child" is a claim. This makes it a measurement that
/// can be repeated in front of someone: the process is really terminated (TerminateProcess, exit code
/// 1), and each thing the supervisor then does is recorded with the time it happened: the exit it
/// collected, the delay it chose, the new process and its PID. The recovery time is the time from the
/// kill to the new process running.
/// </summary>
public sealed class RecoveryWatch
{
    private readonly object _gate = new();
    private readonly List<RecoveryStep> _steps = [];
    private readonly Stopwatch _clock = new();
    private readonly SupervisedProcess _child;
    private int _finished;

    public string Name => _child.Name;
    public int? KilledPid { get; private set; }
    public int? NewPid { get; private set; }
    public int? ExitCode { get; private set; }
    public TimeSpan? BackoffDelay { get; private set; }
    /// <summary>Kill to new process running; null until that has happened.</summary>
    public TimeSpan? RecoveryTime { get; private set; }
    /// <summary>True once the child is running again, or the supervisor has given up on it.</summary>
    public bool Finished => Volatile.Read(ref _finished) != 0;
    public bool GaveUp { get; private set; }
    public IReadOnlyList<RecoveryStep> Steps { get { lock (_gate) return _steps.ToArray(); } }

    private RecoveryWatch(SupervisedProcess child) => _child = child;

    /// <summary>Ends the child's current process and starts timing. Returns null if it has no running process.</summary>
    public static RecoveryWatch? Kill(SupervisedProcess child)
    {
        if (child.ProcessId is not { } pid) return null;
        var watch = new RecoveryWatch(child) { KilledPid = pid };
        child.Exited += watch.OnExited;
        child.RestartScheduled += watch.OnRestartScheduled;
        child.Started += watch.OnStarted;
        child.Ended += watch.OnEnded;
        watch._clock.Start();
        watch.Add($"PhoneFusion ends PID {pid} (TerminateProcess)");
        child.KillCurrent();
        return watch;
    }

    private void Add(string what) { lock (_gate) _steps.Add(new RecoveryStep(_clock.Elapsed.TotalMilliseconds, what)); }

    private void OnExited(SupervisedProcess child, ProcessExit exit)
    {
        if (exit.ProcessId != KilledPid) return;
        ExitCode = exit.ExitCode;
        Add($"the waiting thread collects the exit: PID {exit.ProcessId}, exit code {exit.ExitCode}, after running {exit.RanFor.TotalSeconds:0.0} s");
    }

    private void OnRestartScheduled(SupervisedProcess child, TimeSpan delay)
    {
        if (BackoffDelay is not null) return;
        BackoffDelay = delay;
        Add($"restart policy chooses a delay of {delay.TotalMilliseconds:0} ms (it doubles after each failure)");
    }

    private void OnStarted(SupervisedProcess child, int pid)
    {
        NewPid = pid;
        RecoveryTime = _clock.Elapsed;
        Add($"new process running: PID {pid}");
        Done();
    }

    private void OnEnded(SupervisedProcess child, bool clean)
    {
        GaveUp = !clean;
        Add(clean ? "the child ended and is not restarted" : "too many failures in a short time: the supervisor gives up");
        Done();
    }

    private void Done()
    {
        if (Interlocked.Exchange(ref _finished, 1) != 0) return;
        _child.Exited -= OnExited;
        _child.RestartScheduled -= OnRestartScheduled;
        _child.Started -= OnStarted;
        _child.Ended -= OnEnded;
    }
}
