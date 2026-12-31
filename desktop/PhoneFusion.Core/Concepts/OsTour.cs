namespace PhoneFusion.Core.Concepts;

/// <summary>One step of the guided tour: which live view to show, what to say and what to click.</summary>
/// <param name="Tab">"processes", "scheduling", "parallel" or "deadlock".</param>
public sealed record TourStep(string Tab, string Title, string Say, string Do);

/// <summary>
/// A fixed order through the live views for presenting the project in a few minutes. It opens with the
/// problem the project answers and then shows one operating-system mechanism per step, each by making
/// something happen on screen. The same opening is used by the exported report.
/// </summary>
public static class OsTour
{
    /// <summary>
    /// The problem statement. Worded with care: mirroring an Android phone on Windows is possible, but
    /// there is no built-in answer that works for any phone on any PC.
    /// </summary>
    public const string Problem =
        "On a Mac, an iPhone appears in a window with nothing to set up. Android and Windows have no built-in equivalent that works for any phone on any PC: " +
        "Microsoft's Phone Link mirrors the screen only on selected phone models, and the open tool scrcpy mirrors any phone but is a bare command-line viewer. " +
        "PhoneFusion builds the missing layer on top of an unmodified scrcpy, and that layer is made of operating-system mechanisms: " +
        "a supervisor that keeps several processes alive, pipes between them, a scheduler and bounded buffers that move files, and an agent that reads the phone's kernel through its own files.";

    public static IReadOnlyList<TourStep> Steps { get; } =
    [
        new("processes", "The problem, and the processes that answer it",
            "No built-in way to use any Android phone from any Windows PC. Our answer runs as one parent and several child processes: the mirroring engine, ADB, the touch injector. This table is read from Windows now.",
            "Point at the table: every child's parent PID is PhoneFusion's PID."),
        new("processes", "Kill a child, watch it come back",
            "The supervisor waits on every child, collects its exit code and restarts it after a delay that doubles. All of them sit in one job object, so none can outlive the app.",
            "Choose 'mirror', press 'End it and watch'. Read out the exit code, the delay and the recovery time."),
        new("processes", "Priority and processor affinity",
            "Priority class and affinity are set through the Win32 calls and read back from Windows, not from our own records.",
            "Set 'mirror' to Below normal, then back to Normal. The table shows what Windows reports."),
        new("scheduling", "CPU scheduling, on a real queue",
            "The link to the phone is the processor, each file is a process, 256 KiB is one time slice. The chart is drawn from real writes as they happen; waiting, turnaround and response time are measured, not worked out on paper.",
            "Press 'Add files', choose one large and two small files. Watch a small file overtake the large one."),
        new("scheduling", "Which policy, and why",
            "The same recorded arrivals and sizes are replayed under every policy from Labs 5 and 6. The top row is measured; the others are simulated on the real workload. The rule is stated: lowest average wait, then fewest switches.",
            "Read the recommendation. Switch to Round Robin, add the same files again, and compare the two charts."),
        new("parallel", "Threads, bounded buffers and back-pressure",
            "Each file has a reader thread, a hash thread and a send stage joined by bounded buffers, and its own ADB process. When a file is off the link its buffers fill and its reader blocks: memory stays at the size of the pool whatever the file size.",
            "While files are sending, watch the buffer slots fill, 'reader blocked' appear, and the pool squares stay within the pool."),
        new("deadlock", "Deadlock: prevented, detected, recovered",
            "The transfer path has two ranked locks and always takes them in rank order: that is prevention. With ordering off, two threads really deadlock; the detector finds the cycle in the wait-for graph and one thread backs off.",
            "Press 'Provoke with ordering off', then 'Provoke with ordering on'. The first shows the cycle in red; the second shows the request refused."),
        new("processes", "What is not claimed",
            "Each concept has a page with its problem, its code and its lab. Topics the product does not use are listed as not used: Banker's algorithm, memory fits, disk scheduling.",
            "Press 'Concept pages' for the lab-by-lab table, and 'Save OS report' for the one-file hand-in."),
    ];
}
