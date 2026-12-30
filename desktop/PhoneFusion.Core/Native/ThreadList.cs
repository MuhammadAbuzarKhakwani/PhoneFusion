using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PhoneFusion.Core.Native;

/// <summary>One thread of this process as Windows sees it.</summary>
public sealed record ThreadInfo(int Id, string Name, string Priority, TimeSpan CpuTime, string State);

/// <summary>
/// The threads of the running process, read from Windows: name, priority and processor time used.
/// PhoneFusion names the threads it creates itself ("mouse-hook", "touchpad-swipe"), and .NET passes
/// such a name on to Windows, so this list shows them next to the runtime's own threads.
/// </summary>
public static class ThreadList
{
    public static IReadOnlyList<ThreadInfo> Current()
    {
        var list = new List<ThreadInfo>();
        using var process = Process.GetCurrentProcess();
        foreach (ProcessThread thread in process.Threads)
        {
            try
            {
                var state = thread.ThreadState == System.Diagnostics.ThreadState.Wait ? "waiting" : thread.ThreadState.ToString().ToLowerInvariant();
                list.Add(new ThreadInfo(thread.Id, NameOf((uint)thread.Id), PriorityName(thread.PriorityLevel), thread.TotalProcessorTime, state));
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
            {
                // The thread ended between being listed and being asked about. Leave it out.
            }
        }
        return list;
    }

    public static string PriorityName(ThreadPriorityLevel level) => level switch
    {
        ThreadPriorityLevel.TimeCritical => "time-critical",
        ThreadPriorityLevel.Highest => "highest",
        ThreadPriorityLevel.AboveNormal => "above normal",
        ThreadPriorityLevel.Normal => "normal",
        ThreadPriorityLevel.BelowNormal => "below normal",
        ThreadPriorityLevel.Lowest => "lowest",
        ThreadPriorityLevel.Idle => "idle",
        _ => level.ToString(),
    };

    private static string NameOf(uint threadId)
    {
        var handle = Win32.OpenThread(Win32.THREAD_QUERY_LIMITED_INFORMATION, false, threadId);
        if (handle == IntPtr.Zero) return "";
        try
        {
            if (Win32.GetThreadDescription(handle, out var text) < 0 || text == IntPtr.Zero) return "";
            try { return Marshal.PtrToStringUni(text) ?? ""; }
            finally { Win32.LocalFree(text); }
        }
        finally { Win32.CloseHandle(handle); }
    }
}
