namespace PhoneFusion.Core.Setup;

/// <summary>
/// Lets a second start of PhoneFusion bring the running copy's window to the front.
///
/// The problem: only one copy may run for each user (a second would start a second ADB server and
/// take the phone away from the first). Until now the second copy simply exited, so double-clicking
/// the program while it sat in the notification area looked as if nothing had happened.
///
/// How it is shaped: one named event of Windows, private to the user's session. The running copy
/// waits on it on a background thread; a second copy sets it and exits. The event carries no data,
/// so there is nothing to parse and nothing a stranger's process could inject: the only thing anyone
/// can make the running copy do through it is show its own window. Which copy is the first is still
/// decided by the mutex in the app; this class only carries the message.
/// </summary>
public sealed class SecondStart : IDisposable
{
    private readonly EventWaitHandle _signal;
    private readonly ManualResetEvent _stop = new(false);
    private Thread? _listener;

    /// <param name="name">The event's name; the app uses one fixed name, tests use their own.</param>
    public SecondStart(string name) => _signal = new EventWaitHandle(false, EventResetMode.AutoReset, name);

    /// <summary>Called by a copy that found another already running: asks that one to show itself.</summary>
    public void Signal() => _signal.Set();

    /// <summary>
    /// Called by the running copy: from now on <paramref name="onSignal"/> is called (on a background
    /// thread) each time another copy signals.
    /// </summary>
    public void Listen(Action onSignal)
    {
        if (_listener is not null) return;
        _listener = new Thread(() =>
        {
            WaitHandle[] both = [_stop, _signal];
            while (WaitHandle.WaitAny(both) == 1) onSignal();
        }) { IsBackground = true, Name = "second-start" };
        _listener.Start();
    }

    public void Dispose()
    {
        _stop.Set();
        _listener?.Join(1000);
        _signal.Dispose();
        _stop.Dispose();
    }
}
