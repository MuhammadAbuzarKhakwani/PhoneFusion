namespace PhoneFusion.Core.Concepts;

/// <summary>How far a concept reaches into the product as it runs today.</summary>
public enum ConceptStatus
{
    /// <summary>The running app depends on it; its page shows figures from this run.</summary>
    Live,
    /// <summary>Written and tested, but no path in the running app reaches it. Shown only as a replay or demonstration.</summary>
    ReplayOnly,
    /// <summary>A course topic the product does not use, listed so that nobody has to guess.</summary>
    NotUsed,
}

/// <summary>
/// One operating-system concept and its place in PhoneFusion, always told in the same order:
/// the problem, the concept, what was done, where the code is, and which lab it matches.
/// </summary>
/// <param name="Files">Paths from the repository root. A test checks that each one exists.</param>
/// <param name="Labs">Lab numbers with a real correspondence. Empty means there is none.</param>
/// <param name="LabNote">What exactly corresponds, and where the correspondence stops.</param>
public sealed record OsConcept(string Id, string Title, ConceptStatus Status, string Problem, string Idea,
    string Solution, IReadOnlyList<string> Files, IReadOnlyList<int> Labs, string LabNote)
{
    public string LabLabel => OsCatalogue.LabLabel(Labs);
    public string StatusLabel => OsCatalogue.StatusLabel(Status);
}

/// <summary>One row of the lab-by-lab table.</summary>
public sealed record LabRow(IReadOnlyList<int> Labs, string Topic, string InPhoneFusion, ConceptStatus Status, IReadOnlyList<string> ConceptIds);

/// <summary>
/// The table behind the "OS concepts" window and the labels on the dashboard.
///
/// The problem it solves: a course project is tempted to claim every lab topic. An earlier version of
/// the concepts window described the file-transfer scheduler, the bounded buffers, the lock manager
/// and the cache as parts of the running product, when only tests and demonstrations ran them. Here
/// every entry carries a status, and the tests check two things that keep it honest: every file named
/// exists, and no entry marked Live points into code the app never calls. Since files can be sent, the
/// scheduler, the bounded buffers, the pool and the lock manager are in use; the block cache and the
/// two-way file protocol still are not, and are marked so.
/// </summary>
public static class OsCatalogue
{
    public const string RepoDesktop = "desktop/";

    public static string StatusLabel(ConceptStatus status) => status switch
    {
        ConceptStatus.Live => "In use now",
        ConceptStatus.ReplayOnly => "Replay only",
        _ => "Not used",
    };

    /// <summary>"Lab 4", "Labs 5 and 6", "Labs 1, 2 and 3", or "No lab equivalent".</summary>
    public static string LabLabel(IReadOnlyList<int> labs) => labs.Count switch
    {
        0 => "No lab equivalent",
        1 => $"Lab {labs[0]}",
        _ => $"Labs {string.Join(", ", labs.Take(labs.Count - 1))} and {labs[^1]}",
    };

    public static OsConcept Find(string id) => All.First(c => c.Id == id);

    public static IReadOnlyList<OsConcept> All { get; } =
    [
        new("processes", "Processes: creating, waiting for and cleaning up children", ConceptStatus.Live,
            "PhoneFusion does its work through other programs: the mirroring engine (scrcpy) and ADB. If PhoneFusion crashed and they kept running, they would go on holding the phone and the next start would fail. If one of them died quietly, the phone window would freeze with no explanation.",
            "A parent process creates children, learns their process IDs, waits for them and reads the exit status of each. A child whose parent has gone is an orphan. A child that has ended but whose status nobody has collected is a zombie.",
            "Each child is created suspended, placed in a Windows job object, and only then allowed to run, so the processes it starts itself belong to the job too. The job ends everything in it when PhoneFusion's handle to it closes, and the kernel closes that handle even after a crash: no orphans. One thread waits on each child and collects its exit code, then the handle is closed: no zombies. A child that failed is started again after a delay that doubles each time; more than five failures in a minute and the supervisor stops and says so.",
            ["desktop/PhoneFusion.Core/Native/JobObject.cs", "desktop/PhoneFusion.Core/Native/ChildProcess.cs", "desktop/PhoneFusion.Core/Supervision/SupervisedProcess.cs", "desktop/PhoneFusion.Core/Supervision/RestartPolicy.cs", "desktop/PhoneFusion.Core/Supervision/SessionSupervisor.cs"],
            [3, 4],
            "Lab 4 did this with fork, wait and waitpid, and read exit statuses 31 to 33 with WEXITSTATUS. Its zombie and orphan programs showed the two failures this design rules out. Windows has no fork: CreateProcess does the work of fork and exec, and WaitForSingleObject with GetExitCodeProcess the work of waitpid. Lab 3's kill by PID is what the button on this page does."),

        new("pipes", "Pipes: talking to a child process", ConceptStatus.Live,
            "The children have no window and no console. PhoneFusion still needs the engine's frame-rate lines, the agent's measurements as binary records, a way to send a touch to the phone within a few milliseconds, and call sound in both directions at once.",
            "A pipe is a buffer in the kernel with a write end and a read end. A process given one end as its standard output or input needs to know nothing about who holds the other. A read waits until data arrives, and reports end-of-file once every write end is closed.",
            "Every child gets one anonymous pipe as its standard output and error. The touch injector and the call agent get a second pipe as standard input. Each pipe is read on a thread of its own, because a read that waits would otherwise hold up everything else. Two faults were found by running it. A child inherited another child's pipe end and kept it open, so end-of-file never came; each child now inherits exactly its own two handles. Raw sound sent down a pipe stopped at the first byte 0x1A, which Windows text input takes as the end; sound is now sent as lines of Base64 text.",
            ["desktop/PhoneFusion.Core/Native/ChildProcess.cs", "desktop/PhoneFusion.Core/Engine/PhoneTouch.cs", "desktop/PhoneFusion.Core/Engine/PhoneSide.cs", "desktop/PhoneFusion.App/CallBridge.cs"],
            [3],
            "Lab 3 joined commands with | and redirected output with > and >>. The shell builds those from this same kernel object. Here the program creates the pipe and hands over the ends itself."),

        new("threads", "Threads and producer-consumer", ConceptStatus.Live,
            "Windows calls a low-level mouse hook for every mouse movement on the whole desktop and makes the pointer wait for the answer. The hook first ran on the user-interface thread, and whenever the dashboard was redrawing, the laptop's pointer stuttered. Turning touchpad movement into a finger drag also needs waits of 20 to 150 ms, which a hook must never make.",
            "Threads let one process do several things at once. A producer thread and a consumer thread joined by a queue let a source that must not wait hand its work to a slower worker. What happens when the queue fills is a choice: make the producer wait, drop data, or let the queue grow.",
            "The hook has a thread of its own that only decides and queues. A second thread takes events from the queue, waiting with a time limit that depends on the state of the gesture, and does the sending. This queue is allowed to grow, because making the producer wait would freeze the pointer. Call sound makes the opposite choice: its playback buffer holds 0.6 s and discards what does not fit, because late sound is worse than missing sound. Each child's pipe also has its own reader thread, and one more thread waits for each child to exit.",
            ["desktop/PhoneFusion.App/ClickWatcher.cs", "desktop/PhoneFusion.App/TouchpadSwipe.cs", "desktop/PhoneFusion.App/CallBridge.cs", "desktop/PhoneFusion.Core/Native/ChildProcess.cs"],
            [7],
            "Lab 7 created threads and joined them. Lab 10's bounded buffer is the same producer-consumer pattern. The swipe queue uses the library's blocking queue; the buffers built by hand for this project carry file data and are on the 'Semaphores, monitors and the bounded buffer' page."),

        new("locks", "Race conditions and mutual exclusion", ConceptStatus.Live,
            "Three threads write to the one pipe that leads to the touch injector: the swipe worker, key presses during unlock, and a keep-awake question sent many times a second over Wi-Fi. A command is one line of text, and two writers at once would mix their lines. Separately, on a real phone, two engine processes started in the same instant chose the same session identifier, connected to each other's server and both failed.",
            "A race condition is a result that depends on how the steps of two threads or processes happen to interleave. A critical section is code only one of them may run at a time, and a mutex enforces that. Mutual exclusion can be needed between processes as well as between threads.",
            "The injector's pipe is written under one lock, a whole line at a time. The control connection has a write lock, so a heartbeat and a reply cannot interleave inside a frame. Engine starts take turns through a semaphore and are kept 1.2 s apart, which removed the start race. One Windows Hello prompt at a time is enforced with an atomic test-and-set. A named mutex shared between processes allows one copy of PhoneFusion per user; a copy that finds the mutex abandoned by a dead owner takes it over.",
            ["desktop/PhoneFusion.Core/Engine/PhoneTouch.cs", "desktop/PhoneFusion.Protocol/ControlConnection.cs", "desktop/PhoneFusion.Core/Supervision/SessionSupervisor.cs", "desktop/PhoneFusion.App/App.xaml.cs"],
            [7, 10],
            "Lab 7's race_condition and bank_mutex programs and Lab 10's bank programs show the same fault and the same cure. The counter experiment on this page is the lab's experiment run again; it is marked as a demonstration because it is not product data."),

        new("liveness", "Detecting failure: heartbeats, time limits and back-off", ConceptStatus.Live,
            "A cable is pulled, the phone goes out of Wi-Fi range, a command to the phone never returns. Nothing announces these; the other side just goes quiet. Without a rule the app would wait for ever, or restart a child in a tight loop.",
            "Failure is detected as silence that outlasts a time limit. Retries are spaced further and further apart so that something broken is not hammered. A component with a small set of named states makes it possible to say what it does in each one.",
            "The control connection sends a heartbeat every 2 s and closes after 6 s of silence. The link then reconnects after 1, 2, 4 and 8 s, then every 15 s. Every short ADB command has a time limit and is ended when it passes it. A supervised child is in one of five states (stopped, starting, running, backing off, given up). Before a restart the supervisor waits until the phone is connected and authorised again, so a pulled cable is a wait and is not counted as a failure.",
            ["desktop/PhoneFusion.Protocol/ControlConnection.cs", "desktop/PhoneFusion.Core/Engine/PhoneSide.cs", "desktop/PhoneFusion.Core/Engine/Adb.cs", "desktop/PhoneFusion.Core/Supervision/RestartPolicy.cs", "desktop/PhoneFusion.Core/Supervision/SupervisedProcess.cs"],
            [],
            "No lab covered this. The nearest course topic is the process state diagram."),

        new("kernel", "Protection and kernel interfaces", ConceptStatus.Live,
            "The dashboard needs each core's load, the memory split and every process with its priority. Call audio needs the sound of a phone call. Android gives an ordinary app none of these.",
            "The kernel decides access by the identity a process runs under. On Linux much of the kernel's state is published as files under /proc, and reading them is checked like reading any other file.",
            "The agent is not an installed app. It is copied to the phone and started by the debugging shell, so it runs as the shell user. That user may read /proc/stat, /proc/meminfo and other processes' files under /proc, and holds the permission that reaches call audio. Limits are reported, not hidden: the test phone refuses its pressure files even to the shell user, and the dashboard prints 'not allowed' where a zero would be a false reading.",
            ["android/core/src/main/kotlin/com/phonefusion/core/StatsSampler.kt", "android/core/src/main/kotlin/com/phonefusion/core/ProcParsers.kt", "android/app/src/main/kotlin/com/phonefusion/companion/MainActivity.kt", "desktop/PhoneFusion.Core/Engine/PhoneSide.cs"],
            [1, 2, 3],
            "Lab 3 set a file to mode 600 and saw other users refused; the phone's kernel does the same to apps. Labs 1 and 2 read the system's state with shell commands; the agent reads the files those commands read."),

        new("phone-scheduler", "CPU scheduling, observed on the phone", ConceptStatus.Live,
            "Mirroring makes the phone encode video while the app on screen keeps running. When the picture stutters, the question is which processes got the processor. That has to be read from the phone's scheduler, not guessed.",
            "A scheduler decides which ready process runs next and for how long. Priorities and classes let a system favour what the user is looking at over work that can wait.",
            "Android places every process in a scheduling group (top-app for the app on screen, foreground, background and others) and gives the groups different shares of the processor. The agent reads each process's group, priority and nice value from /proc, and the dashboard adds up processor time by group. On the laptop PhoneFusion sets priorities in two places: the mouse-hook thread runs at the highest priority and the swipe worker above normal, so neither waits behind drawing.",
            ["android/core/src/main/kotlin/com/phonefusion/core/StatsSampler.kt", "android/core/src/main/kotlin/com/phonefusion/core/ProcParsers.kt", "desktop/PhoneFusion.Core/Concepts/SchedulingGroups.cs", "desktop/PhoneFusion.App/ClickWatcher.cs", "desktop/PhoneFusion.App/TouchpadSwipe.cs"],
            [5, 6],
            "Labs 5 and 6 worked out schedules for FCFS, SJF, SRTF, priority and Round Robin. Android's scheduler is none of those. What carries over is the vocabulary: priority, pre-emption, time slice, starvation. PhoneFusion observes this scheduler; it does not implement one that runs."),

        new("transfer-scheduler", "CPU scheduling algorithms, on the file queue", ConceptStatus.Live,
            "Files are sent to the phone over one link that is far slower than the disk. A 2 GB video added just before a one-page document makes the document wait behind it for minutes. That is the convoy effect, and which file goes next is a scheduling decision.",
            "A scheduler chooses which waiting job gets the processor next. Algorithms trade average waiting time against response time, fairness and the number of context switches.",
            "The link is the processor, a file is a process, its size is the burst time and one 256 KiB chunk is one time unit. One thread asks the scheduler which file gets the next chunk under the policy chosen (SRTF unless changed: a small file overtakes a large one at the next chunk boundary). Arrival, first run and finish are recorded for every file, so waiting, turnaround and response time are measured. At most four files are in progress at once: that is admission control, because each costs a process, four threads and seven buffers. The recorded workload is replayed under every policy to say which would have served it best.",
            ["desktop/PhoneFusion.Transfer/Scheduling/TransferScheduler.cs", "desktop/PhoneFusion.Transfer/Scheduling/Policies.cs", "desktop/PhoneFusion.Transfer/Send/SendEngine.cs", "desktop/PhoneFusion.Transfer/Send/PolicyAdvisor.cs", "desktop/PhoneFusion.Transfer/Scheduling/ReplaySimulator.cs", "desktop/PhoneFusion.App/OsLiveWindow.cs"],
            [5, 6],
            "A direct match: the same seven algorithms, and the same quantities the labs worked out by hand, here measured on real transfers. On the two workloads from Labs 5 and 6 the replay gives the same averages, orders and context-switch counts as the lab programs, and the automated tests check that. One difference was found: for SRTF on workload A the lab's typed table (5.20 / 10.80 / 2.80) does not agree with the chart beside it; the lab program's own output (6.60 / 12.20 / 4.40) does, and so does the replay."),

        new("bounded-buffer", "Semaphores, monitors and the bounded buffer", ConceptStatus.Live,
            "A disk reads far faster than Wi-Fi sends. With no limit, the reader of a 2 GB file would load all of it into memory while the link falls behind; and with several files in progress, every one of them would.",
            "A bounded buffer makes a producer wait when it is full and a consumer wait when it is empty. It can be built from two counting semaphores and a mutex, or as a monitor with condition variables.",
            "Every file being sent has a pipeline of three stages (read, hash, send), each on its own thread, joined by two bounded buffers of two chunks. While a file is off the link its buffers fill and its reader blocks: back-pressure. Both constructions from the lab are built by hand, and either can be chosen to carry the real data; each counts how often a producer or a consumer had to wait. A readers-writer lock around the list of trusted devices is also written and tested, but pairing is not connected, so that part is not in use.",
            ["desktop/PhoneFusion.Transfer/Sync/BoundedBuffers.cs", "desktop/PhoneFusion.Transfer/Pipeline/ChunkPipeline.cs", "desktop/PhoneFusion.Transfer/Send/SendEngine.cs"],
            [10],
            "Lab 10 built the same two constructions: producer-consumer with semaphores, and with a monitor. The lab's reader-preference and writer-preference programs have no live counterpart: the readers-writer lock in Core/Security/TrustStore.cs is the library's, and nothing in the running app creates that list yet."),

        new("deadlock", "Deadlock: prevention, detection and recovery", ConceptStatus.Live,
            "Sending files shares two things between threads: the table of transfers, and the folder on the phone, where choosing a free name and renaming a finished file must not interleave (found by reading the two commands: a rename landing between the two checks of a name would let two files claim it). Two locks taken in different orders by different threads can leave both waiting for ever.",
            "Deadlock needs four conditions at once: mutual exclusion, hold and wait, no pre-emption and circular wait. Remove one and it cannot happen. Otherwise it can be found as a cycle in the wait-for graph and broken by making one thread give way.",
            "Both locks come from a lock manager that gives every lock a rank and refuses a request out of rising rank, which rules out circular wait: that is prevention, and it is in force in the transfer path. The manager also keeps the wait-for graph and checks it for a cycle before any thread waits. In the product no cycle can form, so detection and recovery are shown by a demonstration: two real threads, the same manager with ordering switched off, the cycle found on the real graph and one thread made to back off and retry.",
            ["desktop/PhoneFusion.Transfer/Sync/LockManager.cs", "desktop/PhoneFusion.Transfer/Send/SendEngine.cs", "desktop/PhoneFusion.Transfer/Demos.cs"],
            [7, 9],
            "Lab 7's deadlock_demo is the provocation. Lab 9's detection and recovery match the wait-for graph and the thread that gives way. Lab 9's Banker's algorithm is not used: it needs every thread's largest possible claim in advance, and this program does not have that."),

        new("memory", "Memory: a fixed pool of equal blocks", ConceptStatus.Live,
            "Sending a file in 256 KiB chunks with a new buffer for each one creates gigabytes of garbage for a large file, and how much memory is in use at once would depend on how far the reader runs ahead of the link.",
            "Blocks of one size cannot leave unusable holes between them, which is also the idea behind paging. A fixed number of them bounds memory use; a request when none is free has to wait.",
            "Chunk memory comes from one pool of 29 buffers of 256 KiB, created once and reused: about 7 MB whatever the size or number of files. The pool is sized so that four files in progress can each fill both of their buffers and still have a chunk in every stage, so the pool is never the reason nothing moves; the bounded buffers are what make a reader wait. Rents, the most in use at once, and waits are counted.",
            ["desktop/PhoneFusion.Transfer/Memory/BufferPool.cs", "desktop/PhoneFusion.Transfer/Send/SendEngine.cs"],
            [11],
            "Lab 11 placed requests of different sizes with first fit, best fit and worst fit and watched holes form. The pool avoids that problem by making every block the same size, so the lab's three algorithms are not used."),

        new("cache", "Memory: page replacement policies", ConceptStatus.ReplayOnly,
            "For a planned feature, browsing the phone's files from the laptop: a cache of blocks is smaller than the files, so when it is full something has to be evicted.",
            "When memory is full a replacement policy chooses what to evict: first in first out, least recently used, or Clock. The policy that knows the future (evict what will be used last) is the limit the others are measured against.",
            "A block cache with FIFO, LRU and Clock behind one interface is written and tested. Nothing in the running app uses it, because the feature it serves does not exist. The comparison on its page replays an invented access pattern and says so.",
            ["desktop/PhoneFusion.Transfer/Memory/BlockCache.cs"],
            [],
            "Replacement policies come from the course's theory, not from a lab."),
    ];

    /// <summary>Every lab, including the ones the product has no use for.</summary>
    public static IReadOnlyList<LabRow> Labs { get; } =
    [
        new([1, 2], "Linux commands and the file system", "Background only. The agent reads kernel state as files under /proc.", ConceptStatus.Live, ["kernel"]),
        new([3], "Jobs and kill, permissions, redirection and pipes", "Pipes to every child process; ending a child by PID; the phone refusing a file by permission.", ConceptStatus.Live, ["pipes", "processes", "kernel"]),
        new([4], "fork, wait, exit status, zombies and orphans", "The supervisor: create, wait, collect the exit code, restart; a job object so no child outlives the app.", ConceptStatus.Live, ["processes"]),
        new([5, 6], "FCFS, SJF, SRTF, priority, Round Robin, LJF, LRTF", "The queue of files being sent to the phone is scheduled by these algorithms, with waiting, turnaround and response time measured. The phone's own scheduler is observed live.", ConceptStatus.Live, ["transfer-scheduler", "phone-scheduler"]),
        new([7], "Threads, race conditions, mutex, a deadlock", "Dedicated threads and locks around shared pipes are in use. Lock ordering guards the transfer path; a real deadlock is provoked only as a demonstration.", ConceptStatus.Live, ["threads", "locks", "deadlock"]),
        new([8], "Revision before the mid-term", "Nothing to show.", ConceptStatus.NotUsed, []),
        new([9], "Banker's algorithm, deadlock detection and recovery", "The lock manager in the transfer path prevents deadlock by rank order and checks its wait-for graph; detection and recovery are shown by a demonstration. Banker's algorithm is not used at all.", ConceptStatus.Live, ["deadlock"]),
        new([10], "Semaphores, monitors, readers-writers", "The hand-built semaphore and monitor bounded buffers carry every chunk of a file being sent. Semaphores of one guard engine starts and connection writes. The readers-writer lock is not in use.", ConceptStatus.Live, ["locks", "bounded-buffer"]),
        new([11], "Memory allocation (first, best, worst fit); disk FCFS and SCAN", "Not used. The buffer pool uses one block size so that no fitting is needed. PhoneFusion never orders disk requests.", ConceptStatus.NotUsed, ["memory"]),
        new([12], "Disk C-SCAN, LOOK and C-LOOK", "Not used. Nothing in PhoneFusion schedules a disk.", ConceptStatus.NotUsed, []),
    ];
}
