using PhoneFusion.Core.Engine;
using PhoneFusion.Core.Native;
using PhoneFusion.Core.Supervision;
using PhoneFusion.Protocol.V1;

namespace PhoneFusion.App;

/// <summary>
/// Where the dashboard and the concepts window get their live figures from. Every member reads the
/// running objects at the moment it is called; nothing here is stored or made up.
///
/// It is a set of functions, not references to the objects themselves, for two reasons: the objects
/// come and go (no link before a phone is found, no dashboard until it is opened), and the preview
/// used for checking the layout can supply stand-ins without the windows knowing the difference.
/// </summary>
/// <summary>
/// The phone as the status bar names it. It carries the model and how it is attached, and on purpose
/// neither the serial number nor a network address: the dashboard is shown on a projector.
/// </summary>
/// <param name="Transport">"USB" or "Wi-Fi".</param>
/// <param name="Android">The Android version the phone reports, if it has been asked.</param>
public sealed record PhoneView(string? Model, string? Android, string Transport, bool? Awake, bool? Locked);

public sealed class OsLive
{
    /// <summary>The supervised children: the ADB server first, then every engine, agent and injector.</summary>
    public Func<IReadOnlyList<SupervisedProcess>> Children { get; init; } = () => [];
    public Func<JobAccounting?> Job { get; init; } = () => null;
    public ProcessJournal? Journal { get; init; }
    /// <summary>Short ADB commands run, and how many were ended for passing their time limit.</summary>
    public Func<(long Run, long TimedOut)?> AdbCommands { get; init; } = () => null;
    public Func<int?> EngineStartsHeldBack { get; init; } = () => null;
    /// <summary>The newest sample from the phone's agent. Null while the dashboard has not been opened: the agent only runs for it.</summary>
    public Func<StatsSample?> LatestSample { get; init; } = () => null;
    public Func<CompanionLink?> Link { get; init; } = () => null;
    /// <summary>Touchpad gestures the swipe worker has completed; null if touchpad swipes are not running.</summary>
    public Func<int?> SwipeGestures { get; init; } = () => null;
    /// <summary>Whether a call is being carried now; null if the feature is switched off.</summary>
    public Func<bool?> InCall { get; init; } = () => null;
    /// <summary>Whether this process holds the one-copy-per-user mutex.</summary>
    public Func<bool> HoldsSingleInstanceLock { get; init; } = () => false;
    public Action? OpenDashboard { get; init; }
    /// <summary>Ends the named child's current process so that the supervisor has to restart it. Returns false if there is none.</summary>
    public Func<string, bool> KillChild { get; init; } = _ => false;
    /// <summary>The engine that sends files to the phone; null if there is no supervisor to start its children.</summary>
    public Func<PhoneFusion.Transfer.Send.SendEngine?> Send { get; init; } = () => null;
    /// <summary>Events waiting between the mouse-hook thread and the swipe worker; null if touchpad swipes are not running.</summary>
    public Func<int?> SwipeQueueDepth { get; init; } = () => null;
    /// <summary>Opens the live views on one tab ("scheduling", "parallel", "deadlock", "processes").</summary>
    public Action<string>? OpenLiveView { get; init; }

    /// <summary>The name of the child that is the ADB server. The layout preview has a stand-in with another name.</summary>
    public string AdbServerName { get; init; } = "adb";
    /// <summary>What is known about the attached phone and how it is attached; null when there is none.</summary>
    public Func<PhoneView?> Phone { get; init; } = () => null;
    /// <summary>Session events that are not a child starting or ending (phone woke, moved to Wi-Fi, file delivered).</summary>
    public PhoneFusion.Core.Concepts.EventFeed? Events { get; init; }
    /// <summary>
    /// Times one command to the touch injector on the phone and its answer, in milliseconds; null if the
    /// injector is not running or did not answer. Awaited off the window's thread.
    /// </summary>
    public Func<Task<double?>>? PingTouch { get; init; }

    /// <summary>
    /// Set only by the layout preview. Shown at the top of both windows so that a screenshot of the
    /// preview can never be mistaken for the product running against a phone.
    /// </summary>
    public string? PreviewNotice { get; init; }

    public static OsLive From(SessionSupervisor? supervisor) => supervisor is null ? new OsLive() : new OsLive
    {
        Children = () => ChildrenOf(supervisor),
        Job = () => supervisor.JobAccounting,
        Journal = supervisor.Journal,
        AdbCommands = () => (supervisor.Adb.CommandsRun, supervisor.Adb.CommandsTimedOut),
        EngineStartsHeldBack = () => supervisor.EngineStartsHeldBack,
        KillChild = name => Kill(supervisor, name),
    };

    public static IReadOnlyList<SupervisedProcess> ChildrenOf(SessionSupervisor supervisor)
    {
        var children = new List<SupervisedProcess>();
        if (supervisor.AdbServer is { } adb) children.Add(adb);
        children.AddRange(supervisor.Engines);
        return children;
    }

    public static bool Kill(SessionSupervisor supervisor, string name)
    {
        var child = supervisor.Engines.FirstOrDefault(e => e.Name == name);
        if (child?.ProcessId is null) return false;
        child.KillCurrent();
        return true;
    }
}
