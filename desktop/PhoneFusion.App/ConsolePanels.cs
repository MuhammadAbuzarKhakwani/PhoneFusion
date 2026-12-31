using System.Globalization;
using System.Windows;
using System.Windows.Media;
using PhoneFusion.Core.Concepts;
using PhoneFusion.Core.Supervision;
using PhoneFusion.Transfer.Send;
using Brush = System.Windows.Media.Brush;
using Point = System.Windows.Point;
using T = PhoneFusion.App.Con.T;

namespace PhoneFusion.App;

// The dashboard's panels. Each one paints itself from DashState and holds no data of its own.
// Wording rule for all of them: a figure with its unit, or a plain statement that there is nothing to show.

internal static class Fmt
{
    public static string I(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
    public static string Mb(double kiloBytes) => (kiloBytes / 1024).ToString("N0", CultureInfo.InvariantCulture);
    /// <summary>
    /// The control connection times its heartbeat with Windows' tick counter, which moves in steps of
    /// about 16 ms. A reading below one step only says "less than a step", so that is what is written.
    /// </summary>
    public static string HeartbeatMs(double? milliseconds) => milliseconds is { } ms ? ms < 16 ? "<16 ms" : ms.ToString("0", CultureInfo.InvariantCulture) + " ms" : "–";

    public static string Ms(double? milliseconds) => milliseconds is { } ms ? (ms < 10 ? ms.ToString("0.0", CultureInfo.InvariantCulture) : ms.ToString("0", CultureInfo.InvariantCulture)) + " ms" : "–";

    public static string State(SupervisedState state) => state switch
    {
        SupervisedState.Running => "running",
        SupervisedState.Starting => "starting",
        SupervisedState.Backoff => "restarting",
        SupervisedState.CrashLoop => "given up",
        _ => "stopped",
    };

    public static HealthLevel Level(SupervisedState state) => state switch
    {
        SupervisedState.Running => HealthLevel.Ok,
        SupervisedState.Backoff => HealthLevel.Degraded,
        SupervisedState.CrashLoop => HealthLevel.Fault,
        _ => HealthLevel.NoPhone,
    };
}

/// <summary>The strip across the top: which phone, how it is attached, how quickly it answers, and one verdict.</summary>
internal sealed class StatusBar : FrameworkElement
{
    public DashState? State { get; set; }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (State is not { } s || w < 200) return;
        dc.DrawRectangle(Con.Surface, null, new Rect(0, 0, w, h));
        Con.HLine(dc, Con.Line, 0, w, h - 1);

        Con.Text(dc, "PHONEFUSION", 16, 9, 15, Con.Ink, T.Mono | T.Bold);
        Con.Text(dc, "system monitor", 16, 30, 10.5, Con.Ink2);
        var x = 150.0;

        // Right side first, so the cells on the left know how much room is theirs.
        var clock = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        Con.Text(dc, "LOCAL TIME", w - 16, 9, 9.5, Con.Ink3, T.Mono | T.Right);
        Con.Text(dc, clock, w - 16, 24, 15, Con.Ink, T.Mono | T.Right);
        var right = w - 16 - 92;
        var word = s.Health.Level switch { HealthLevel.Ok => "OK", HealthLevel.Degraded => "DEGRADED", HealthLevel.Fault => "FAULT", _ => "NO PHONE" };
        var detailWidth = Math.Min(300, Math.Max(Con.Width(s.Health.Text, 11), Con.Width(word, 15, T.Mono | T.Bold) + 18));
        Con.VLine(dc, Con.Line, right, 8, h - 8);
        var healthLeft = right - 14 - detailWidth;
        Con.StatusMark(dc, s.Health.Level, healthLeft + 5, 18, 4.5);
        Con.Text(dc, word, healthLeft + 18, 8, 15, Con.Ink, T.Mono | T.Bold);
        Con.Text(dc, s.Health.Text, healthLeft, 31, 11, Con.Ink2, maxWidth: detailWidth);
        Con.VLine(dc, Con.Line, healthLeft - 14, 8, h - 8);
        var limit = healthLeft - 14;

        void Cell(string label, string value, double minWidth = 0, double maxWidth = 0)
        {
            var width = Math.Max(minWidth, Math.Max(Con.Width(label, 9.5, T.Mono), Con.Width(value, 15, T.Mono)));
            if (maxWidth > 0) width = Math.Min(width, maxWidth);
            if (x + 14 + width + 14 > limit) return; // no room: a cell is left out whole, never squeezed
            Con.VLine(dc, Con.Line, x, 8, h - 8);
            Con.Text(dc, label, x + 14, 9, 9.5, Con.Ink3, T.Mono);
            Con.Text(dc, value, x + 14, 24, 15, Con.Ink, T.Mono, width + 1);
            x += width + 28;
        }

        var phone = s.Phone;
        Cell("PHONE", phone?.Model ?? s.FallbackDeviceName ?? "none", maxWidth: 236);
        if (phone?.Android is { Length: > 0 } android) Cell("ANDROID", android);
        Cell("LINK", phone is null ? "–" : phone.Transport);
        Cell("ROUND TRIP", Fmt.I($"touch {Fmt.Ms(s.TouchTripNow)} · control {(s.LinkKnown && !s.LinkUp ? "down" : Fmt.HeartbeatMs(s.LinkTripNow))}"));
        Cell("MIRROR", s.FpsNow is { } fps ? Fmt.I($"{fps} fps") : "closed", 64);
        if (s.Send is { } send) Cell("TRANSFER POLICY", send.PolicyName);
        Cell("UPTIME", Telemetry.Clock(DateTime.Now - s.StartedAt));
        if (phone is { Awake: { } awake }) Cell("PHONE SCREEN", (awake ? "awake" : "asleep") + (phone.Locked is { } locked ? locked ? " · locked" : " · unlocked" : ""));
    }
}

/// <summary>Processor use on the phone: all cores together over two minutes, and each core by itself.</summary>
internal sealed class PhoneCpuPanel : ConsolePanel
{
    protected override bool TracksPointer => true;
    protected override bool Active => State?.SampleIsFresh == true;

    protected override void Draw(DrawingContext dc, Rect r, DashState s)
    {
        if (s.Sample is not { } sample) { Idle(dc, r, s.Phone is null ? "no phone connected" : "waiting for the statistics agent on the phone"); return; }
        var overall = s.CpuAll.Latest ?? 0;
        var bigWidth = Con.Text(dc, Fmt.I($"{overall:0}"), r.Left, r.Top - 4, 28, Con.Ink, T.Mono);
        Con.Text(dc, "%", r.Left + bigWidth + 2, r.Top + 9, 13, Con.Ink2, T.Mono);
        Con.Text(dc, Fmt.I($"busy, all {sample.Cores.Count} cores"), r.Left + bigWidth + 22, r.Top + 10, 11.5, Con.Ink2);

        var columns = r.Width >= 300 ? 2 : 1;
        var coreRows = (sample.Cores.Count + columns - 1) / columns;
        const double coreRowHeight = 17;
        var coresTop = r.Bottom - coreRows * coreRowHeight;
        var plot = new Rect(r.Left + 26, r.Top + 36, r.Width - 30, Math.Max(20, coresTop - (r.Top + 36) - 22));

        // One axis, from zero to all cores fully busy.
        foreach (var tick in new[] { 0, 50, 100 })
        {
            var y = plot.Bottom - tick / 100.0 * plot.Height;
            Con.HLine(dc, tick == 0 ? Con.Axis : Con.Grid, plot.Left, plot.Right, y);
            Con.Text(dc, tick.ToString(CultureInfo.InvariantCulture), plot.Left - 5, y - 7, 9.5, Con.Ink3, T.Mono | T.Right);
        }
        Con.Text(dc, Fmt.I($"-{s.CpuAll.Capacity} s"), plot.Left, plot.Bottom + 3, 9.5, Con.Ink3, T.Mono);
        Con.Text(dc, "% of all cores", plot.Left + plot.Width / 2, plot.Bottom + 3, 9.5, Con.Ink3, T.Mono | T.Centre);
        Con.Text(dc, "now", plot.Right, plot.Bottom + 3, 9.5, Con.Ink3, T.Mono | T.Right);
        Con.Sparkline(dc, s.CpuAll, plot, 100);

        // The value under the pointer, as a number.
        if (Hover is { } at && plot.Contains(new Point(at.X, Math.Clamp(at.Y, plot.Top, plot.Bottom - 1))) && s.CpuAll.Count > 0)
        {
            var step = plot.Width / (s.CpuAll.Capacity - 1);
            var ago = Math.Clamp((int)Math.Round((plot.Right - at.X) / step), 0, s.CpuAll.Count - 1);
            var value = s.CpuAll[s.CpuAll.Count - 1 - ago];
            var px = plot.Right - ago * step;
            Con.VLine(dc, Con.Axis, px, plot.Top, plot.Bottom);
            dc.DrawEllipse(Con.Accent, Con.Pen(Con.Surface, 2), new Point(px, plot.Bottom - Math.Clamp(value / 100, 0, 1) * plot.Height), 4, 4);
            Con.Text(dc, Fmt.I($"{value:0.0}%  {(ago == 0 ? "now" : Fmt.I($"{ago} s ago"))}"), r.Right, r.Top + 10, 11, Con.Ink, T.Mono | T.Right);
        }

        // Each core: the same scale for all, so they can be compared at a glance.
        var cellWidth = r.Width / columns;
        for (var i = 0; i < sample.Cores.Count; i++)
        {
            var core = sample.Cores[i];
            var cx = r.Left + i % columns * cellWidth;
            var cy = coresTop + i / columns * coreRowHeight;
            var cellRight = cx + cellWidth - (i % columns == columns - 1 ? 0 : 12);
            Con.Text(dc, Fmt.I($"cpu{core.Index}"), cx, cy + 1, 10.5, Con.Ink2, T.Mono);
            var spark = new Rect(cx + 36, cy + 2, Math.Max(10, cellRight - cx - 36 - 96), 12);
            Con.HLine(dc, Con.Grid, spark.Left, spark.Right, spark.Bottom);
            if (i < s.Cores.Count) Con.Sparkline(dc, s.Cores[i], spark, 100, fill: true, glow: false, thickness: 1);
            Con.Text(dc, Fmt.I($"{core.BusyPercent:0}%"), cellRight - 58, cy, 11, Con.Ink, T.Mono | T.Right);
            Con.Text(dc, Fmt.I($"{core.FrequencyKhz / 1e6:0.00} GHz"), cellRight, cy + 1, 10, Con.Ink3, T.Mono | T.Right);
        }
    }
}

/// <summary>The phone's memory split three ways, and the other figures the agent reads from the kernel.</summary>
internal sealed class PhoneMemoryPanel : ConsolePanel
{
    protected override bool Active => State?.SampleIsFresh == true;

    protected override void Draw(DrawingContext dc, Rect r, DashState s)
    {
        if (s.Sample is not { } sample) { Idle(dc, r, s.Phone is null ? "no phone connected" : "waiting for the statistics agent on the phone"); return; }
        var total = Math.Max(1UL, sample.MemTotalKb);
        var (used, cached, free) = Telemetry.MemoryParts(total, sample.MemFreeKb, sample.MemCachedKb);
        var leftWidth = Math.Floor(r.Width * 0.57);

        var big = Con.Text(dc, Fmt.I($"{used * 100 / total}"), r.Left, r.Top - 4, 28, Con.Ink, T.Mono);
        Con.Text(dc, "%", r.Left + big + 2, r.Top + 9, 13, Con.Ink2, T.Mono);
        Con.Text(dc, Fmt.I($"of {Fmt.Mb(total)} MB in use"), r.Left + big + 22, r.Top + 10, 11.5, Con.Ink2, maxWidth: leftWidth - big - 26);

        // Parts of one whole: one bar, the parts separated by a gap of the surface.
        var bar = new Rect(r.Left, r.Top + 33, leftWidth - 12, 8);
        double usedWidth = bar.Width * used / total, cachedWidth = bar.Width * cached / total;
        dc.DrawRectangle(Con.Track, null, bar);
        dc.DrawRectangle(Con.Accent, null, new Rect(bar.Left, bar.Top, Math.Max(0, usedWidth - 1), bar.Height));
        dc.DrawRectangle(Con.AccentMid, null, new Rect(bar.Left + usedWidth + 1, bar.Top, Math.Max(0, cachedWidth - 2), bar.Height));

        var y = bar.Bottom + 6;
        void Part(Brush? fill, string name, ulong kiloBytes)
        {
            if (y + 13 > r.Bottom + 6) return;
            if (fill is not null) dc.DrawRectangle(fill, null, new Rect(r.Left, y + 3, 8, 8));
            else dc.DrawRectangle(Con.Track, Con.Pen(Con.Axis), new Rect(r.Left + 0.5, y + 3.5, 7, 7));
            Con.Text(dc, name, r.Left + 14, y, 11, Con.Ink2);
            Con.Text(dc, Fmt.I($"{Fmt.Mb(kiloBytes)} MB"), bar.Right, y, 11, Con.Ink, T.Mono | T.Right);
            y += 14;
        }
        Part(Con.Accent, "programs", used);
        Part(Con.AccentMid, "cached files", cached);
        Part(null, "free", free);
        if (y + 13 <= r.Bottom + 6)
        {
            Con.Text(dc, "swapped to zram", r.Left + 14, y, 11, Con.Ink2);
            Con.Text(dc, Fmt.I($"{Fmt.Mb(sample.SwapUsedKb)} MB"), bar.Right, y, 11, Con.Ink, T.Mono | T.Right);
        }

        // The other kernel figures, as label and value.
        var x = r.Left + leftWidth + 4;
        Con.VLine(dc, Con.Line, x - 8, r.Top, r.Bottom);
        var ky = r.Top - 3;
        var spare = Math.Max(0, Math.Min(6, (r.Height + 6 - 88) / 2));
        void Pair(string label, string value, string? second = null)
        {
            if (ky + 24 > r.Bottom + 8) return;
            Con.Text(dc, label, x, ky, 9.5, Con.Ink3, T.Mono);
            Con.Text(dc, value, x, ky + 11, 11.5, Con.Ink, T.Mono, r.Right - x);
            if (second is not null) Con.Text(dc, second, x, ky + 24, 11.5, Con.Ink, T.Mono, r.Right - x);
            ky += (second is null ? 27 : 40) + spare;
        }
        Pair("BATTERY", Fmt.I($"{sample.BatteryPercent} %  {sample.BatteryTempC:0.0} °C"));
        if (s.NetDown is { } down && s.NetUp is { } up) Pair("NETWORK, whole phone", "rx " + Telemetry.Rate(down), "tx " + Telemetry.Rate(up));
        else Pair("NETWORK, whole phone", "–");
        // A negative value means the phone's kernel refused the agent that file; that is said, not shown as zero.
        static string Stall(float value) => value < 0 ? "×" : value.ToString("0.0", CultureInfo.InvariantCulture);
        var refused = sample.PressureCpuAvg10 < 0 && sample.PressureMemoryAvg10 < 0 && sample.PressureIoAvg10 < 0;
        Pair("PRESSURE cpu/mem/io, %", refused ? "not readable here" : Fmt.I($"{Stall(sample.PressureCpuAvg10)} / {Stall(sample.PressureMemoryAvg10)} / {Stall(sample.PressureIoAvg10)}"));
    }
}

/// <summary>The phone's busiest processes, and how Android's scheduler has grouped them.</summary>
internal sealed class PhoneProcessesPanel : ConsolePanel
{
    protected override bool Active => State?.SampleIsFresh == true;

    protected override void Draw(DrawingContext dc, Rect r, DashState s)
    {
        if (s.Sample is null) { Idle(dc, r, s.Phone is null ? "no phone connected" : "waiting for the statistics agent on the phone"); return; }

        // Processor time by scheduling group: one measure, one axis from zero, one colour; the names are the labels.
        var groups = s.Groups;
        var shown = Math.Min(groups.Count, Math.Max(2, (int)((r.Height * 0.42) / 15)));
        var max = SchedulingGroups.AxisMax(groups);
        const double labelWidth = 112, valueWidth = 84;
        var plotLeft = r.Left + labelWidth;
        var plotWidth = Math.Max(30, r.Width - labelWidth - valueWidth);
        Con.Text(dc, Fmt.I($"CPU by scheduling group, % of one core (axis 0 to {max:0})"), r.Left, r.Top - 2, 10, Con.Ink3, T.Mono, r.Width);
        var y = r.Top + 14;
        Con.VLine(dc, Con.Axis, plotLeft, y, y + shown * 15);
        for (var i = 0; i < shown; i++)
        {
            var g = groups[i];
            Con.Text(dc, g.Group, plotLeft - 8, y, 11, Con.Ink2, T.Right, labelWidth - 8);
            var length = Math.Clamp(g.CpuPercent / max, 0, 1) * plotWidth;
            if (length >= 1) dc.DrawRoundedRectangle(Con.Accent, null, new Rect(plotLeft + 1, y + 4, length, 7), 1.5, 1.5);
            Con.Text(dc, Fmt.I($"{g.CpuPercent:0.0}%  ×{g.Processes}"), plotLeft + length + 7, y, 10.5, Con.Ink, T.Mono);
            y += 15;
        }
        if (groups.Count > shown) { Con.Text(dc, Fmt.I($"+{groups.Count - shown} more groups"), plotLeft + 7, y, 10, Con.Ink3, T.Mono); y += 13; }

        // The busiest processes, as many as there is room for.
        y += 6;
        Con.HLine(dc, Con.Line, r.Left, r.Right, y - 3);
        double cPid = r.Left + r.Width * 0.44, cCpu = r.Left + r.Width * 0.58, cNice = r.Left + r.Width * 0.67, cGroup = r.Left + r.Width * 0.70;
        Con.Text(dc, "PROCESS", r.Left, y, 9.5, Con.Ink3, T.Mono);
        Con.Text(dc, "PID", cPid, y, 9.5, Con.Ink3, T.Mono | T.Right);
        Con.Text(dc, "CPU %", cCpu, y, 9.5, Con.Ink3, T.Mono | T.Right);
        Con.Text(dc, "NI", cNice, y, 9.5, Con.Ink3, T.Mono | T.Right);
        Con.Text(dc, "GROUP", cGroup, y, 9.5, Con.Ink3, T.Mono);
        y += 14;
        foreach (var p in s.Busiest)
        {
            if (y + 14 > r.Bottom + 4) break;
            // A process on a processor this second is marked; the others are sleeping.
            if (p.State == "running") dc.DrawRectangle(Con.Accent, null, new Rect(r.Left - 6, y + 4, 2, 8));
            Con.Text(dc, p.Name, r.Left, y, 11, Con.Ink, maxWidth: cPid - r.Left - 44);
            Con.Text(dc, p.Pid.ToString(CultureInfo.InvariantCulture), cPid, y, 10.5, Con.Ink2, T.Mono | T.Right);
            Con.Text(dc, p.CpuPercent.ToString("0.0", CultureInfo.InvariantCulture), cCpu, y, 10.5, Con.Ink, T.Mono | T.Right);
            Con.Text(dc, p.Nice.ToString(CultureInfo.InvariantCulture), cNice, y, 10.5, Con.Ink2, T.Mono | T.Right);
            Con.Text(dc, string.IsNullOrWhiteSpace(p.SchedulingGroup) ? "–" : p.SchedulingGroup, cGroup, y, 10.5, Con.Ink2, maxWidth: r.Right - cGroup);
            y += 15;
        }
    }
}

/// <summary>The supervisor's children as a table: what Windows says about each, read once a second.</summary>
internal sealed class ChildrenPanel : ConsolePanel
{
    protected override void Draw(DrawingContext dc, Rect r, DashState s)
    {
        double w = r.Width;
        double cPid = r.Left + w * 0.33, cState = r.Left + w * 0.355, cRestarts = r.Left + w * 0.595, cExit = r.Left + w * 0.685, cCpu = r.Left + w * 0.795, cTime = r.Left + w * 0.905, cMem = r.Right;
        var y = r.Top - 2;
        Con.Text(dc, "PROCESS", r.Left, y, 9.5, Con.Ink3, T.Mono);
        Con.Text(dc, "PID", cPid, y, 9.5, Con.Ink3, T.Mono | T.Right);
        Con.Text(dc, "STATE", cState + 12, y, 9.5, Con.Ink3, T.Mono);
        Con.Text(dc, "RST", cRestarts, y, 9.5, Con.Ink3, T.Mono | T.Right);
        Con.Text(dc, "EXIT", cExit, y, 9.5, Con.Ink3, T.Mono | T.Right);
        Con.Text(dc, "CPU %", cCpu, y, 9.5, Con.Ink3, T.Mono | T.Right);
        Con.Text(dc, "CPU s", cTime, y, 9.5, Con.Ink3, T.Mono | T.Right);
        Con.Text(dc, "MB", cMem, y, 9.5, Con.Ink3, T.Mono | T.Right);
        y += 15;
        var footer = 31.0;
        var room = (int)((r.Bottom - footer - y) / 16);
        var rows = new List<ChildRow>(s.Children.Count + 1);
        if (s.Host is { } host) rows.Add(host);
        rows.AddRange(s.Children);
        for (var i = 0; i < rows.Count && i < room; i++)
        {
            var c = rows[i];
            var last = i == room - 1 && rows.Count > room;
            if (last) { Con.Text(dc, Fmt.I($"+{rows.Count - i} more"), r.Left, y, 10.5, Con.Ink3, T.Mono); break; }
            var parent = i == 0;
            Con.Text(dc, parent ? c.Name : "  " + c.Name, r.Left, y, 11.5, Con.Ink, parent ? T.Bold : T.None, cPid - r.Left - 44);
            Con.Text(dc, c.Pid?.ToString(CultureInfo.InvariantCulture) ?? "–", cPid, y, 10.5, Con.Ink2, T.Mono | T.Right);
            Con.StatusMark(dc, Fmt.Level(c.State), cState + 5, y + 8, 3);
            var state = c.State == SupervisedState.Backoff && c.RestartDelay is { } delay ? Fmt.I($"restart {delay.TotalMilliseconds:0} ms") : parent ? "parent" : Fmt.State(c.State);
            Con.Text(dc, state, cState + 12, y, 10.5, Con.Ink2, maxWidth: cRestarts - cState - 30);
            Con.Text(dc, c.LastExit?.ToString(CultureInfo.InvariantCulture) ?? "–", cExit, y, 10.5, Con.Ink2, T.Mono | T.Right);
            Con.Text(dc, parent ? "–" : c.Restarts.ToString(CultureInfo.InvariantCulture), cRestarts, y, 10.5, c.Restarts > 0 ? Con.Ink : Con.Ink2, T.Mono | T.Right);
            Con.Text(dc, c.CpuPercent is { } cpu ? cpu.ToString("0.0", CultureInfo.InvariantCulture) : "–", cCpu, y, 10.5, Con.Ink, T.Mono | T.Right);
            Con.Text(dc, c.Reading is { } reading ? reading.CpuTime.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) : "–", cTime, y, 10.5, Con.Ink2, T.Mono | T.Right);
            Con.Text(dc, c.Reading is { } read ? (read.WorkingSetBytes / 1048576.0).ToString("0", CultureInfo.InvariantCulture) : "–", cMem, y, 10.5, Con.Ink2, T.Mono | T.Right);
            y += 16;
        }

        var fy = r.Bottom - footer + 5;
        Con.HLine(dc, Con.Line, r.Left, r.Right, fy - 4);
        var priorities = rows.Where(c => c.Reading is not null && c.Reading.Priority != "normal").Select(c => $"{c.Name} {c.Reading!.Priority}").ToList();
        Con.Text(dc, s.Job is { } job
            ? Fmt.I($"job object: {job.Created} created · {job.Alive} alive · {job.Ended} ended · CPU {Figures.Duration(job.UserTime + job.KernelTime)}")
            : "job object: Windows' count is not available", r.Left, fy, 10.5, Con.Ink2, T.Mono, r.Width);
        Con.Text(dc, "priority: " + (priorities.Count == 0 ? "all normal" : string.Join(", ", priorities)) +
            (s.AdbCommands is { } adb ? Fmt.I($" · adb commands {adb.Run:N0}, timed out {adb.TimedOut}") : ""), r.Left, fy + 13, 10.5, Con.Ink2, T.Mono, r.Width);
    }
}

/// <summary>The threads inside PhoneFusion, as Windows lists them.</summary>
internal sealed class ThreadsPanel : ConsolePanel
{
    protected override void Draw(DrawingContext dc, Rect r, DashState s)
    {
        var threads = s.Threads;
        if (threads.Count == 0) { Idle(dc, r, "reading the thread list"); return; }
        int running = 0, ready = 0;
        foreach (var t in threads) { if (t.State == "running") running++; else if (t.State is "ready" or "standby") ready++; }
        var big = Con.Text(dc, threads.Count.ToString(CultureInfo.InvariantCulture), r.Left, r.Top - 4, 28, Con.Ink, T.Mono);
        Con.Text(dc, "threads", r.Left + big + 8, r.Top - 1, 11.5, Con.Ink2);
        Con.Text(dc, Fmt.I($"{running} running · {ready} ready · {threads.Count - running - ready} waiting"), r.Left + big + 8, r.Top + 13, 10.5, Con.Ink2, T.Mono, r.Width - big - 8);

        // PhoneFusion's own named threads one by one; the runtime's are counted by name.
        var y = r.Top + 34;
        double cId = r.Left + r.Width * 0.56, cState = r.Left + r.Width * 0.59, cCpu = r.Right;
        Con.Text(dc, "THREAD", r.Left, y, 9.5, Con.Ink3, T.Mono);
        Con.Text(dc, "ID", cId, y, 9.5, Con.Ink3, T.Mono | T.Right);
        Con.Text(dc, "STATE", cState, y, 9.5, Con.Ink3, T.Mono);
        Con.Text(dc, "CPU s", cCpu, y, 9.5, Con.Ink3, T.Mono | T.Right);
        y += 14;
        var own = threads.Where(t => t.Name.Length > 0 && !t.Name.StartsWith(".NET", StringComparison.Ordinal)).OrderBy(t => t.Name, StringComparer.Ordinal).ToList();
        var others = threads.Where(t => t.Name.Length == 0 || t.Name.StartsWith(".NET", StringComparison.Ordinal))
            .GroupBy(t => t.Name.Length == 0 ? "(not named)" : t.Name).OrderByDescending(g => g.Count()).ToList();
        var room = (int)((r.Bottom + 4 - y) / 15);
        var ownRoom = Math.Max(0, room - Math.Min(others.Count, Math.Max(2, room - own.Count)));
        for (var i = 0; i < own.Count && i < ownRoom; i++)
        {
            var t = own[i];
            if (t.State == "running") dc.DrawRectangle(Con.Accent, null, new Rect(r.Left - 6, y + 4, 2, 8));
            Con.Text(dc, t.Name, r.Left, y, 11, Con.Ink, maxWidth: cId - r.Left - 44);
            Con.Text(dc, t.Id.ToString(CultureInfo.InvariantCulture), cId, y, 10.5, Con.Ink2, T.Mono | T.Right);
            Con.Text(dc, t.State, cState, y, 10.5, Con.Ink2, maxWidth: cCpu - cState - 44);
            Con.Text(dc, t.CpuTime.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture), cCpu, y, 10.5, Con.Ink2, T.Mono | T.Right);
            y += 15;
        }
        if (own.Count > ownRoom && ownRoom > 0) { /* the count above still includes them */ }
        foreach (var g in others)
        {
            if (y + 13 > r.Bottom + 4) break;
            Con.Text(dc, Fmt.I($"{g.Key} ×{g.Count()}"), r.Left, y, 11, Con.Ink2, maxWidth: cState - r.Left);
            Con.Text(dc, g.Sum(t => t.CpuTime.TotalSeconds).ToString("0.00", CultureInfo.InvariantCulture), cCpu, y, 10.5, Con.Ink2, T.Mono | T.Right);
            y += 15;
        }
    }
}

/// <summary>Three measures of the link, each on its own axis: frames shown, and two round trips.</summary>
internal sealed class LinkPanel : ConsolePanel
{
    protected override bool Active => State is { } s && (s.LinkUp || s.FpsNow is not null);

    protected override void Draw(DrawingContext dc, Rect r, DashState s)
    {
        const double footer = 30;
        var stripHeight = (r.Height - footer) / 3;

        void Strip(int index, string name, History history, string now, double floor, string idle)
        {
            var top = r.Top + index * stripHeight;
            Con.Text(dc, name, r.Left, top - 2, 11, Con.Ink2);
            Con.Text(dc, now, r.Right, top - 4, 14, Con.Ink, T.Mono | T.Right);
            var plot = new Rect(r.Left + 30, top + 16, r.Width - 30, Math.Max(8, stripHeight - 24));
            Con.HLine(dc, Con.Axis, plot.Left, plot.Right, plot.Bottom);
            if (history.Count < 2) { Con.Text(dc, idle, plot.Left + 6, plot.Top + Math.Max(0, plot.Height / 2 - 8), 10.5, Con.Ink3); return; }
            var max = Telemetry.NiceMax(history.Max(), floor);
            Con.HLine(dc, Con.Grid, plot.Left, plot.Right, plot.Top);
            Con.Text(dc, max.ToString("0", CultureInfo.InvariantCulture), plot.Left - 5, plot.Top - 6, 9.5, Con.Ink3, T.Mono | T.Right);
            if (plot.Height >= 20) Con.Text(dc, "0", plot.Left - 5, plot.Bottom - 9, 9.5, Con.Ink3, T.Mono | T.Right);
            Con.Sparkline(dc, history, plot, max);
        }

        Strip(0, "mirror frame rate, fps", s.Fps, s.FpsNow is { } fps ? Fmt.I($"{fps} fps") + (s.Skipped > 0 ? Fmt.I($" (+{s.Skipped} skipped)") : "") : "–", 60, "phone window closed");
        Strip(1, "touch command round trip, ms", s.TouchTrip, Fmt.Ms(s.TouchTripNow), 10, "touch injector not answering yet");
        Strip(2, "control heartbeat round trip, ms (16 ms steps)", s.LinkTrip, Fmt.HeartbeatMs(s.LinkTripNow), 20, s.LinkKnown ? "control link not connected" : "no control link");

        var y = r.Bottom - footer + 6;
        Con.HLine(dc, Con.Line, r.Left, r.Right, y - 4);
        if (s.Heartbeats is { } beats)
        {
            Con.Text(dc, Fmt.I($"heartbeats: {beats.Sent:N0} sent · {beats.Answered:N0} answered · last heard {beats.SilenceSeconds:0.0} s ago"), r.Left, y, 10.5, Con.Ink2, T.Mono, r.Width);
            Con.Text(dc, Fmt.I($"control link: connected {beats.Connects}× · dropped {beats.Drops}× · {(s.LinkUp ? "up" : "down")}"), r.Left, y + 13, 10.5, Con.Ink2, T.Mono, r.Width);
        }
        else Con.Text(dc, "control link: not started", r.Left, y, 10.5, Con.Ink2, T.Mono, r.Width);
    }
}

/// <summary>The file queue: who has the link, who waits, and the measured Gantt chart of the last half minute.</summary>
internal sealed class SchedulerPanel : ConsolePanel
{
    protected override bool Active => State?.SendBusy == true;

    protected override void Draw(DrawingContext dc, Rect r, DashState s)
    {
        if (s.Send is not { } send) { Idle(dc, r, "transfer engine not started"); return; }
        const double gutter = 66;
        var y = r.Top - 1;
        var waiting = send.Items.Where(i => !i.Finished && i.Id != send.OnLink).ToList();
        var onLink = send.Items.FirstOrDefault(i => i.Id == send.OnLink);
        var busy = onLink is not null || waiting.Count > 0;

        if (!busy) { Idle(dc, r, send.PhoneAvailable ? "idle: no files queued" : "idle: no phone to send to", y); y += 24; }
        else
        {
            Con.Text(dc, "ON LINK", r.Left, y + 2, 9.5, Con.Ink3, T.Mono);
            if (onLink is not null)
            {
                var series = s.SeriesOf(onLink.Id);
                Con.Chip(dc, series, series + 1, r.Left + gutter, y);
                var nameWidth = Math.Min(170, r.Width * 0.26);
                Con.Text(dc, onLink.Name, r.Left + gutter + 20, y - 1, 11.5, Con.Ink, maxWidth: nameWidth);
                var figure = Fmt.I($"{Figures.Bytes(onLink.BytesSent)} of {Figures.Bytes(onLink.Size)}") + (onLink.Throughput is { } rate ? " · " + Telemetry.Rate(rate) : "");
                var figureWidth = Con.Width(figure, 10.5, T.Mono);
                var meter = new Rect(r.Left + gutter + 28 + nameWidth, y + 4, Math.Max(20, r.Right - (r.Left + gutter + 28 + nameWidth) - figureWidth - 10), 6);
                Con.Meter(dc, meter, onLink.Size == 0 ? 1 : onLink.BytesSent / (double)onLink.Size, Con.SeriesAt(series));
                Con.Text(dc, figure, r.Right, y, 10.5, Con.Ink, T.Mono | T.Right);
            }
            else Con.Text(dc, send.Yielding ? "resting: the phone window is in use" : "between chunks", r.Left + gutter, y, 11, Con.Ink2);
            y += 21;

            Con.Text(dc, "WAITING", r.Left, y + 2, 9.5, Con.Ink3, T.Mono);
            var x = r.Left + gutter;
            if (waiting.Count == 0) Con.Text(dc, "none", x, y, 11, Con.Ink2);
            for (var i = 0; i < waiting.Count; i++)
            {
                var item = waiting[i];
                var label = item.Name.Length > 18 ? item.Name[..17] + "…" : item.Name;
                var note = item.State switch { SendState.Verifying => "checking", SendState.Paused => Figures.Bytes(item.Size - item.BytesSent) + " left", _ => Figures.Bytes(item.Size) };
                var width = 20 + Con.Width(label, 11) + 6 + Con.Width(note, 10, T.Mono) + 14;
                if (x + width > r.Right - (i < waiting.Count - 1 ? 40 : 0)) { Con.Text(dc, Fmt.I($"+{waiting.Count - i}"), x, y + 1, 10.5, Con.Ink2, T.Mono); break; }
                var series = s.SeriesOf(item.Id);
                Con.Chip(dc, series, series + 1, x, y);
                var used = Con.Text(dc, label, x + 20, y - 1, 11, Con.Ink);
                Con.Text(dc, note, x + 26 + used, y + 1, 10, Con.Ink3, T.Mono);
                x += width;
            }
            y += 23;
        }

        // The measured chart: one lane, because there is one link. Time runs to "now" at the right edge.
        var figuresTop = r.Bottom - 14;
        var lane = new Rect(r.Left + gutter, y + 2, r.Width - gutter, Math.Clamp(figuresTop - y - 22, 10, 30));
        const double span = 30;
        Con.Text(dc, "LINK", r.Left, lane.Top + lane.Height / 2 - 7, 9.5, Con.Ink3, T.Mono);
        dc.DrawRectangle(Con.Track, null, lane);
        var any = false;
        for (var i = send.Gantt.Count - 1; i >= 0; i--)
        {
            var slice = send.Gantt[i];
            if (slice.End < send.Now - span) break; // slices are in time order: nothing older is visible
            if (!Telemetry.ClipToWindow(slice.Start, slice.End, send.Now - span, send.Now, out var left, out var right)) continue;
            any = true;
            var series = s.SeriesOf(slice.JobId);
            var block = new Rect(lane.Left + left * lane.Width, lane.Top, Math.Max(1, (right - left) * lane.Width - 0.5), lane.Height);
            dc.DrawRectangle(Con.SeriesAt(series), null, block);
            if (slice.Preempted) dc.DrawRectangle(Con.Ink, null, new Rect(block.Right - 1.5, lane.Top - 3, 1.5, lane.Height + 6));
        }
        // Each run of blocks of one file carries that file's number once, where there is room for it.
        if (any) NumberRuns(dc, send, s, lane, span);
        for (var k = 0; k <= 2; k++)
        {
            var tx = lane.Left + k * lane.Width / 2;
            Con.VLine(dc, Con.Axis, Math.Min(tx, lane.Right - 1), lane.Bottom, lane.Bottom + 3);
            Con.Text(dc, k == 2 ? "now" : Fmt.I($"-{span * (2 - k) / 2:0} s"), tx, lane.Bottom + 4, 9.5, Con.Ink3, T.Mono | (k == 0 ? T.None : k == 1 ? T.Centre : T.Right));
        }
        if (!any) Con.Text(dc, Fmt.I($"nothing on the link in the last {span:0} s"), lane.Left + 8, lane.Top + lane.Height / 2 - 8, 10.5, Con.Ink3);

        var delivered = send.Delivered;
        var figures = delivered.Count == 0
            ? "no delivered file in the list"
            : Fmt.I($"delivered {delivered.Count} · avg waiting {delivered.Average(i => i.Waiting ?? 0):0.00} s · avg turnaround {delivered.Average(i => i.Turnaround ?? 0):0.00} s · avg response {delivered.Average(i => i.Response ?? 0):0.00} s · pre-emptions {send.Preemptions} · switches {send.ContextSwitches}");
        Con.Text(dc, figures, r.Left, figuresTop, 10.5, Con.Ink2, T.Mono, r.Width);
    }

    private static void NumberRuns(DrawingContext dc, SendSnapshot send, DashState s, Rect lane, double span)
    {
        double runLeft = 0, runRight = 0;
        var runJob = -1;
        void Close()
        {
            if (runJob < 0 || (runRight - runLeft) * lane.Width < 13) return;
            var series = s.SeriesOf(runJob);
            if (series < 0) return;
            Con.Text(dc, (series + 1).ToString(CultureInfo.InvariantCulture), lane.Left + (runLeft + runRight) / 2 * lane.Width, lane.Top + lane.Height / 2 - 7.5, 10.5, System.Windows.Media.Brushes.White, T.Mono | T.Bold | T.Centre);
        }
        foreach (var slice in send.Gantt)
        {
            if (!Telemetry.ClipToWindow(slice.Start, slice.End, send.Now - span, send.Now, out var left, out var right)) continue;
            if (slice.JobId == runJob && left - runRight < 0.004) { runRight = right; continue; }
            Close();
            runJob = slice.JobId; runLeft = left; runRight = right;
        }
        Close();
    }
}

/// <summary>The two bounded buffers of every file in progress, and who is blocked on them this moment.</summary>
internal sealed class BuffersPanel : ConsolePanel
{
    protected override bool Active => State?.Send?.Open.Count > 0;

    protected override void Draw(DrawingContext dc, Rect r, DashState s)
    {
        if (s.Send is not { } send) { Idle(dc, r, "transfer engine not started"); return; }
        var y = r.Top - 2;
        const double footer = 42;
        if (send.Open.Count == 0) { Idle(dc, r, "idle: no file open", y); y += 22; }
        else
        {
            Con.Text(dc, "reader → [buffer] → hasher → [buffer] → link", r.Left, y, 10, Con.Ink3, T.Mono, r.Width);
            y += 15;
            foreach (var open in send.Open)
            {
                if (y + 30 > r.Bottom - footer + 8) break;
                var series = s.SeriesOf(open.JobId);
                Con.Chip(dc, series, series + 1, r.Left, y);
                var x = r.Left + 20;
                void Slots(int filled)
                {
                    for (var k = 0; k < open.Capacity; k++)
                    {
                        var cell = new Rect(x + 0.5, y + 1.5, 11, 11);
                        if (k < filled) dc.DrawRectangle(Con.SeriesAt(series), null, cell); else dc.DrawRectangle(null, Con.Pen(Con.Axis), cell);
                        x += 14;
                    }
                }
                Slots(open.ReadToHash);
                Con.Text(dc, "→", x + 1, y - 1, 11, Con.Ink3, T.Mono); x += 14;
                Slots(open.HashToSend);
                Con.Text(dc, Fmt.I($"{open.ReadToHash}/{open.Capacity} · {open.HashToSend}/{open.Capacity}"), x + 4, y, 10.5, Con.Ink, T.Mono);
                Con.Text(dc, open.Name, x + 68, y - 1, 11, Con.Ink2, maxWidth: r.Right - x - 68);
                // Who is blocked, in words. Blocking on a full buffer is the back-pressure working, not a fault.
                var blocked = new List<string>(4);
                if (open.ReaderBlockedOnFull) blocked.Add("reader blocked: full");
                if (open.HasherBlockedOnFull) blocked.Add("hasher blocked: full");
                if (open.HasherWaitingOnEmpty) blocked.Add("hasher waiting: empty");
                if (open.SenderWaitingOnEmpty) blocked.Add("link waiting: empty");
                Con.Text(dc, blocked.Count == 0 ? "nobody blocked" : string.Join(" · ", blocked), r.Left + 20, y + 14, 10.5, blocked.Count == 0 ? Con.Ink3 : Con.Ink, T.Mono, r.Width - 20);
                y += 31;
            }
        }

        var fy = r.Bottom - footer + 6;
        Con.HLine(dc, Con.Line, r.Left, r.Right, fy - 4);
        var b = send.Buffers;
        Con.Text(dc, Fmt.I($"this run: {b.Puts:N0} put · {b.Takes:N0} taken ({(send.SemaphoreBuffers ? "semaphores" : "monitor")})"), r.Left, fy, 10.5, Con.Ink2, T.Mono, r.Width);
        Con.Text(dc, Fmt.I($"producer waited {b.ProducerWaits:N0}× · consumer waited {b.ConsumerWaits:N0}×"), r.Left, fy + 13, 10.5, Con.Ink2, T.Mono, r.Width);
        Con.Text(dc, s.SwipeQueue is { } queue
            ? Fmt.I($"touchpad queue: {queue.Depth} waiting · {queue.Gestures ?? 0:N0} gestures done")
            : "touchpad queue: swipes are switched off", r.Left, fy + 26, 10.5, Con.Ink2, T.Mono, r.Width);
    }
}

/// <summary>The fixed pool of equal blocks that all chunk memory comes from.</summary>
internal sealed class PoolPanel : ConsolePanel
{
    protected override bool Active => State?.Send?.Pool.InUse > 0;

    protected override void Draw(DrawingContext dc, Rect r, DashState s)
    {
        if (s.Send is not { } send) { Idle(dc, r, "transfer engine not started"); return; }
        var pool = send.Pool;
        var big = Con.Text(dc, pool.InUse.ToString(CultureInfo.InvariantCulture), r.Left, r.Top - 4, 24, Con.Ink, T.Mono);
        Con.Text(dc, Fmt.I($"of {pool.Buffers} blocks in use"), r.Left + big + 8, r.Top + 6, 11, Con.Ink2, maxWidth: r.Width - big - 8);

        // One cell for each block. They are counted, not located: the first N are lit, whichever blocks are out.
        const double cell = 9, gap = 3;
        var perRow = Math.Max(1, (int)((r.Width + gap) / (cell + gap)));
        var gridTop = r.Top + 30;
        for (var i = 0; i < pool.Buffers; i++)
        {
            var box = new Rect(r.Left + i % perRow * (cell + gap), gridTop + i / perRow * (cell + gap), cell, cell);
            if (box.Bottom > r.Bottom - 26) break;
            dc.DrawRectangle(i < pool.InUse ? Con.Accent : Con.Track, null, box);
            // The most ever out at once: a mark under that cell.
            if (i == pool.Peak - 1) dc.DrawRectangle(Con.Ink2, null, new Rect(box.Left, box.Bottom + 1, cell, 1.5));
        }
        var fy = r.Bottom - 22;
        Con.Text(dc, Fmt.I($"{pool.BufferBytes / 1024} KiB each · peak {pool.Peak}"), r.Left, fy, 10.5, Con.Ink2, T.Mono, r.Width);
        Con.Text(dc, Fmt.I($"rented {pool.Rents:N0}× · waited {pool.Waits:N0}×"), r.Left, fy + 13, 10.5, Con.Ink2, T.Mono, r.Width);
    }
}

/// <summary>The ranked locks of the transfer path: who holds each, who waits, and what the checks have caught.</summary>
internal sealed class LocksPanel : ConsolePanel
{
    protected override bool Active => State?.Locks is { } g && (g.Waits.Count > 0 || g.Locks.Any(l => l.Holder is not null));

    protected override void Draw(DrawingContext dc, Rect r, DashState s)
    {
        if (s.Locks is not { } graph) { Idle(dc, r, "transfer engine not started"); return; }
        var y = r.Top - 2;
        foreach (var l in graph.Locks.OrderBy(l => l.Rank))
        {
            if (y + 28 > r.Bottom - 22) break;
            Con.Text(dc, Fmt.I($"{l.Rank}"), r.Left + 16, y, 10.5, Con.Ink3, T.Mono | T.Right);
            Con.Text(dc, l.Name, r.Left + 23, y - 1, 11.5, Con.Ink, maxWidth: r.Width * 0.5);
            Con.Text(dc, l.Holder is null ? "free" : "held: " + l.Holder, r.Right, y, 10.5, l.Holder is null ? Con.Ink3 : Con.Ink, T.Mono | T.Right, r.Width * 0.45);
            Con.Text(dc, Fmt.I($"taken {l.Acquisitions:N0}× · contended {l.Contended:N0}×"), r.Left + 23, y + 13, 10.5, Con.Ink2, T.Mono, r.Width - 23);
            y += 30;
        }
        var fy = r.Bottom - 22;
        Con.HLine(dc, Con.Line, r.Left, r.Right, fy - 4);
        var counters = s.LockCounters ?? (0, 0);
        Con.Text(dc, Fmt.I($"waiting now {graph.Waits.Count} · taken in rank order"), r.Left, fy, 10.5, Con.Ink2, T.Mono, r.Width);
        Con.Text(dc, Fmt.I($"refused {counters.Refusals} · cycles found {counters.Cycles}"), r.Left, fy + 13, 10.5, Con.Ink2, T.Mono, r.Width);
    }
}

/// <summary>What happened, newest first: children starting and ending, and the session's own events.</summary>
internal sealed class EventsPanel : ConsolePanel
{
    protected override void Draw(DrawingContext dc, Rect r, DashState s)
    {
        if (s.Events.Count == 0) { Idle(dc, r, "nothing has happened yet in this run"); return; }
        var rows = Math.Max(1, (int)((r.Height + 6) / 15));
        var columns = r.Width > 1000 ? 2 : 1;
        var columnWidth = r.Width / columns;
        for (var i = 0; i < s.Events.Count && i < rows * columns; i++)
        {
            var e = s.Events[i];
            var x = r.Left + i / rows * columnWidth;
            var y = r.Top - 3 + i % rows * 15;
            Con.Text(dc, e.At.ToString("HH:mm:ss", CultureInfo.InvariantCulture), x, y, 10.5, Con.Ink3, T.Mono);
            // A plain entry has a small dot; an unexpected exit a triangle; giving up a square.
            if (e.Level == HealthLevel.Ok) dc.DrawEllipse(i == 0 ? Con.Accent : Con.Ink3, null, new Point(x + 68, y + 8), 2, 2);
            else Con.StatusMark(dc, e.Level, x + 68, y + 8, 3);
            Con.Text(dc, e.Source, x + 80, y, 10.5, Con.Ink2, T.Mono, 104);
            Con.Text(dc, e.Text, x + 192, y - 1, 11.5, i == 0 ? Con.Ink : Con.Ink2, maxWidth: columnWidth - 192 - 16);
        }
    }
}
