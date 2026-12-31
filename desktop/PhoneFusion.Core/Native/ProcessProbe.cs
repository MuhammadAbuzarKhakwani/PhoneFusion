using System.Runtime.InteropServices;

namespace PhoneFusion.Core.Native;

/// <summary>One process as Windows accounts for it at this moment.</summary>
/// <param name="CpuTime">Processor time used since it started, in user and kernel mode together.</param>
/// <param name="WorkingSetBytes">Physical memory it holds now.</param>
/// <param name="Priority">Its priority class in words ("normal", "above normal", ...).</param>
public sealed record ProcessReading(TimeSpan CpuTime, long WorkingSetBytes, string Priority);

/// <summary>
/// Reads one process's processor time, memory and priority class straight from Windows.
///
/// The problem: the dashboard asks about every child once a second. .NET's Process class answers the
/// memory question by taking a snapshot of every process and thread on the computer, which is far
/// more work than the answer needs. These three calls ask about the one process only, through a
/// handle that allows nothing but questions, so they also work on a child running at another priority.
/// </summary>
public static class ProcessProbe
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_MEMORY_COUNTERS
    {
        public uint cb, PageFaultCount;
        public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage,
            QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit, out long kernel, out long user);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool K32GetProcessMemoryInfo(IntPtr process, out PROCESS_MEMORY_COUNTERS counters, uint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetPriorityClass(IntPtr process);

    /// <summary>Null if the process has ended or Windows will not answer for it.</summary>
    public static ProcessReading? Read(int processId)
    {
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)processId);
        if (handle == IntPtr.Zero) return null;
        try
        {
            if (!GetProcessTimes(handle, out _, out _, out var kernel, out var user)) return null;
            long workingSet = 0;
            if (K32GetProcessMemoryInfo(handle, out var memory, (uint)Marshal.SizeOf<PROCESS_MEMORY_COUNTERS>()))
                workingSet = (long)memory.WorkingSetSize.ToUInt64();
            return new ProcessReading(TimeSpan.FromTicks(kernel + user), workingSet, PriorityName(GetPriorityClass(handle)));
        }
        finally { Win32.CloseHandle(handle); }
    }

    /// <summary>Windows' priority classes by their documented values; 0 means the question was refused.</summary>
    public static string PriorityName(uint priorityClass) => priorityClass switch
    {
        0x40 => "idle",
        0x4000 => "below normal",
        0x20 => "normal",
        0x8000 => "above normal",
        0x80 => "high",
        0x100 => "realtime",
        _ => "unknown",
    };
}
