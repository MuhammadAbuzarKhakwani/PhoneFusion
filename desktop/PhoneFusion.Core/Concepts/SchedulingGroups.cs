using PhoneFusion.Protocol.V1;

namespace PhoneFusion.Core.Concepts;

/// <summary>Processor time and process count for one of Android's scheduling groups.</summary>
public sealed record GroupShare(string Group, int Processes, double CpuPercent);

/// <summary>
/// Adds up the phone's processes by scheduling group, for the dashboard's bar chart.
/// The groups keep a fixed order (most favoured first) so that a bar stays in its place from one
/// second to the next; ordering by size would make the bars swap places while being read.
/// </summary>
public static class SchedulingGroups
{
    /// <summary>Shown for a process whose group the agent could not read.</summary>
    public const string Unknown = "not reported";

    private static readonly string[] Order = ["top-app", "foreground", "camera-daemon", "system", "root", "system-background", "background", "restricted"];

    public static IReadOnlyList<GroupShare> Summarise(IEnumerable<ProcessInfo> processes) =>
        processes
            .GroupBy(p => string.IsNullOrWhiteSpace(p.SchedulingGroup) ? Unknown : p.SchedulingGroup.Trim())
            .Select(g => new GroupShare(g.Key, g.Count(), g.Sum(p => Math.Max(0, (double)p.CpuPercent))))
            .OrderBy(g => Rank(g.Group)).ThenBy(g => g.Group, StringComparer.Ordinal)
            .ToList();

    private static int Rank(string group)
    {
        if (group == Unknown) return int.MaxValue;
        var index = Array.IndexOf(Order, group);
        return index >= 0 ? index : Order.Length;
    }

    /// <summary>The top of the chart's axis: the smallest of 25, 50, 100, 200, 400 or 800 that holds every bar.</summary>
    public static double AxisMax(IEnumerable<GroupShare> shares)
    {
        var largest = shares.Select(s => s.CpuPercent).DefaultIfEmpty(0).Max();
        foreach (var step in new double[] { 25, 50, 100, 200, 400, 800 }) if (largest <= step) return step;
        return Math.Ceiling(largest / 100) * 100;
    }
}
