using System.Globalization;

namespace PhoneFusion.Core.Supervision;

public enum ProcessEventKind { Started, Exited, StoppedByParent, RestartScheduled, GaveUp, Completed }

/// <summary>One thing that happened to one child process.</summary>
public sealed record ProcessEvent(DateTimeOffset At, string Name, ProcessEventKind Kind,
    int? ProcessId = null, int? ExitCode = null, TimeSpan? Duration = null)
{
    /// <summary>The event in plain words, as the dashboard prints it.</summary>
    public string Describe() => Kind switch
    {
        ProcessEventKind.Started => $"started, PID {ProcessId}",
        ProcessEventKind.Exited => $"PID {ProcessId} exited with code {ExitCode} after {Seconds(Duration)}",
        ProcessEventKind.StoppedByParent => $"PID {ProcessId} ended by PhoneFusion after {Seconds(Duration)}",
        ProcessEventKind.RestartScheduled => $"restart in {Seconds(Duration)}",
        ProcessEventKind.Completed => $"PID {ProcessId} finished its work (code 0) after {Seconds(Duration)}",
        ProcessEventKind.GaveUp => "too many failures in a short time: not restarted again",
        _ => Kind.ToString(),
    };

    private static string Seconds(TimeSpan? time)
    {
        var s = time?.TotalSeconds ?? 0;
        return s < 10 ? s.ToString("0.00", CultureInfo.InvariantCulture) + " s" : s.ToString("0", CultureInfo.InvariantCulture) + " s";
    }
}

/// <summary>
/// A record of what happened to the supervisor's children during this run: starts, exits with their
/// codes, restarts and the delay before each.
///
/// The problem: the supervisor forgets a child as soon as its window is closed, and a restart takes
/// well under a second, so the table of running children alone never shows that anything went wrong.
/// The journal keeps the last few hundred events and running totals, so the dashboard can show what
/// the supervisor actually did, not what it is designed to do.
/// </summary>
public sealed class ProcessJournal(int capacity = 300)
{
    private readonly object _gate = new();
    private readonly Queue<ProcessEvent> _events = new();
    private int _starts, _exits, _stops, _restarts, _gaveUp, _completed;

    /// <summary>Process instances started.</summary>
    public int Starts { get { lock (_gate) return _starts; } }
    /// <summary>Instances that ended by themselves or were killed from outside (not ended by PhoneFusion on purpose).</summary>
    public int UnexpectedExits { get { lock (_gate) return _exits; } }
    /// <summary>Instances PhoneFusion ended on purpose.</summary>
    public int StoppedByParent { get { lock (_gate) return _stops; } }
    /// <summary>Run-once children that finished their work with exit code 0 (one per file sent).</summary>
    public int Completed { get { lock (_gate) return _completed; } }
    /// <summary>Restarts scheduled after an exit.</summary>
    public int Restarts { get { lock (_gate) return _restarts; } }
    /// <summary>Children given up on as crash loops.</summary>
    public int GaveUp { get { lock (_gate) return _gaveUp; } }

    /// <summary>The most recent events, oldest first.</summary>
    public IReadOnlyList<ProcessEvent> Recent { get { lock (_gate) return _events.ToArray(); } }

    /// <summary>Starts recording one child. Call before the child is started.</summary>
    public void Watch(SupervisedProcess child)
    {
        child.Started += (p, pid) => Add(new ProcessEvent(DateTimeOffset.Now, p.Name, ProcessEventKind.Started, pid));
        child.Exited += (p, exit) => Add(new ProcessEvent(DateTimeOffset.Now, p.Name,
            exit.StoppedByParent ? ProcessEventKind.StoppedByParent : exit.Completed ? ProcessEventKind.Completed : ProcessEventKind.Exited, exit.ProcessId, exit.ExitCode, exit.RanFor));
        child.RestartScheduled += (p, delay) => Add(new ProcessEvent(DateTimeOffset.Now, p.Name, ProcessEventKind.RestartScheduled, Duration: delay));
        child.Ended += (p, clean) => { if (!clean && p.State == SupervisedState.CrashLoop) Add(new ProcessEvent(DateTimeOffset.Now, p.Name, ProcessEventKind.GaveUp)); };
    }

    public void Add(ProcessEvent e)
    {
        lock (_gate)
        {
            switch (e.Kind)
            {
                case ProcessEventKind.Started: _starts++; break;
                case ProcessEventKind.Exited: _exits++; break;
                case ProcessEventKind.StoppedByParent: _stops++; break;
                case ProcessEventKind.RestartScheduled: _restarts++; break;
                case ProcessEventKind.GaveUp: _gaveUp++; break;
                case ProcessEventKind.Completed: _completed++; break;
            }
            _events.Enqueue(e);
            while (_events.Count > capacity) _events.Dequeue();
        }
    }
}
