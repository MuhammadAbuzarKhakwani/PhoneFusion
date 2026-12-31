using PhoneFusion.Core.Concepts;
using PhoneFusion.Core.Native;
using PhoneFusion.Transfer.Send;

namespace PhoneFusion.App;

/// <summary>
/// Reads the figures for the exported OS report from the running objects, at the moment of the call.
/// Files are given numbers, not their names, and nothing that names the phone is read: the report is
/// meant to be handed in and must not carry personal details.
/// </summary>
public static class OsReportGather
{
    public static OsReportData Read(OsLive live)
    {
        var evidence = new Dictionary<string, IReadOnlyList<string>>();
        void Add(string id, IEnumerable<string> lines) { var list = lines.ToList(); if (list.Count > 0) evidence[id] = list; }
        static string S(double? seconds) => seconds is null ? "–" : $"{seconds:0.00} s";

        var children = live.Children();
        var processes = new List<string>();
        if (children.Count > 0)
            processes.Add("Children now: " + string.Join("; ", children.Select(c => $"{c.Name} ({OsViews.StateText(c.State)}, started {c.StartCount}×, restarts {c.RestartCount}, last exit code {c.LastExitCode?.ToString() ?? "none"})")));
        if (live.Job() is { } job) processes.Add($"Job object, counted by Windows: {job.Created} processes created in it, {job.Alive} alive, {job.Ended} ended.");
        if (live.Journal is { } journal)
            processes.Add($"Supervisor's journal: {journal.Starts} starts, {journal.UnexpectedExits} unexpected exits, {journal.Restarts} restarts scheduled, {journal.Completed} run-once children finished, {journal.StoppedByParent} ended on purpose, {journal.GaveUp} given up on.");
        if (live.AdbCommands() is { } adb) processes.Add($"Short ADB commands (create, wait, collect): {adb.Run:N0} run, {adb.TimedOut:N0} ended for passing their time limit.");
        Add("processes", processes);

        Add("pipes", children.Select(c => $"{c.Name}: {Figures.Bytes(c.OutputBytes)} read from its output pipe" + (c.HasInputPipe || c.InputBytes > 0 ? $", {Figures.Bytes(c.InputBytes)} written to its input pipe." : ", no input pipe.")));

        var threads = ThreadList.Current();
        var named = threads.Where(t => t.Name is "mouse-hook" or "touchpad-swipe" || t.Name.StartsWith("transfer-", StringComparison.Ordinal)).Select(t => $"{t.Name} ({t.Priority})").Distinct().ToList();
        var threadLines = new List<string> { $"{threads.Count} threads in the PhoneFusion process." };
        if (named.Count > 0) threadLines.Add("Threads PhoneFusion creates and names, running now: " + string.Join(", ", named) + ".");
        if (live.SwipeGestures() is { } gestures) threadLines.Add($"Touchpad gestures passed from the hook thread through the queue to the swipe worker: {gestures}.");
        Add("threads", threadLines);

        var locks = new List<string>();
        if (live.EngineStartsHeldBack() is { } held) locks.Add($"Engine starts made to wait their turn: {held}.");
        locks.Add(live.HoldsSingleInstanceLock() ? "The one-copy named mutex is held by this process." : "The one-copy named mutex is not held (preview).");
        Add("locks", locks);

        if (live.Link() is { } link)
        {
            var lines = new List<string> { $"Control connection: {link.Connects} handshakes, {link.Drops} connections lost." };
            if (link.Connection is { } connection) lines.Add($"Heartbeats on the current connection: {connection.HeartbeatsSent:N0} sent, {connection.HeartbeatsAnswered:N0} answered.");
            Add("liveness", lines);
        }

        if (live.LatestSample() is { } sample)
        {
            Add("kernel",
            [
                $"/proc/stat read: {sample.Cores.Count} cores. /proc/meminfo read: {sample.MemTotalKb / 1024:N0} MB in total. {sample.Processes.Count} processes read with state and priority.",
                $"/proc/pressure/cpu: {(sample.PressureCpuAvg10 < 0 ? "refused by the kernel" : "read")}.",
            ]);
            Add("phone-scheduler", SchedulingGroups.Summarise(sample.Processes).Select(g => $"{g.Group}: {g.Processes} processes, {g.CpuPercent:0.0}% of one core."));
        }

        if (live.Send() is { } engine)
        {
            var s = engine.Snapshot();
            var scheduling = new List<string>();
            if (s.Items.Count > 0)
            {
                scheduling.Add($"Policy in use: {s.PolicyName}. Files in the table: {s.Items.Count}.");
                var number = 0;
                foreach (var i in s.Items)
                    scheduling.Add($"File {++number} ({Figures.Bytes(i.Size)}): {i.State}; response {S(i.Response)}, waiting {S(i.Waiting)}, turnaround {S(i.Turnaround)}, on the link {S(i.Active)}, " +
                                   $"pre-empted {i.Preemptions}×, check: {(i.HashMatched switch { true => "SHA-256 matches", false => "SHA-256 differs", _ => "not checked" })}.");
                var delivered = s.Delivered;
                if (delivered.Count > 0)
                    scheduling.Add($"Measured averages over {delivered.Count} delivered: waiting {S(delivered.Average(i => i.Waiting!.Value))}, turnaround {S(delivered.Average(i => i.Turnaround!.Value))}, " +
                                   $"response {S(delivered.Average(i => i.Response!.Value))}; context switches {s.ContextSwitches}, pre-emptions {s.Preemptions}; link speed {Figures.Bytes((long)(s.LinkRate ?? 0))}/s.");
                if (s.LinkFit is { } fit && PolicyAdvisor.Compare(PolicyAdvisor.WorkloadOf(s), fit.BytesPerSecond, s.PolicyKey, fit.SecondsPerFile) is { } advice)
                {
                    scheduling.Add("Replay of the same arrivals and sizes under each policy (simulated): " + string.Join("; ", advice.Rows.Select(r => $"{r.Label} average wait {S(r.AvgWaiting)}, longest {S(r.MaxWaiting)}, {r.ContextSwitches} switches")) + ".");
                    scheduling.Add("Recommendation (lowest average wait, then fewest switches): " + advice.Verdict);
                }
            }
            Add("transfer-scheduler", scheduling);

            var b = s.Buffers;
            if (b.Puts > 0)
                Add("bounded-buffer", [$"{b.Puts:N0} chunks put in and {b.Takes:N0} taken out of the stage buffers. A producer found a buffer full and blocked {b.ProducerWaits:N0} times; a consumer found one empty and blocked {b.ConsumerWaits:N0} times. Buffers built from: {(s.SemaphoreBuffers ? "two semaphores and a mutex" : "a monitor")}."]);
            if (s.Pool.Rents > 0)
                Add("memory", [$"Pool of {s.Pool.Buffers} blocks of {Figures.Bytes(s.Pool.BufferBytes)}: rented {s.Pool.Rents:N0} times, at most {s.Pool.Peak} in use at once, {s.Pool.Waits:N0} rents had to wait."]);
            var graph = engine.Locks.Snapshot();
            if (graph.Locks.Any(l => l.Acquisitions > 0))
                Add("deadlock", graph.Locks.Select(l => $"Lock '{l.Name}' (rank {l.Rank}): taken {l.Acquisitions:N0} times, a thread had to wait {l.Contended:N0} times.")
                    .Append($"Requests refused for breaking rank order: {engine.Locks.OrderRefusals}. Cycles found in the wait-for graph: {engine.Locks.DeadlocksDetected}."));
        }
        return new OsReportData(DateTimeOffset.Now, evidence);
    }

    /// <summary>Writes the report; returns null, or why it could not be written.</summary>
    public static string? Save(OsLive live, string path)
    {
        try { System.IO.File.WriteAllText(path, OsReport.Build(Read(live))); return null; }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { return e.Message; }
    }
}
