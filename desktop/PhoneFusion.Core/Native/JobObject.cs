using System.ComponentModel;
using System.Runtime.InteropServices;

namespace PhoneFusion.Core.Native;

/// <summary>
/// A Windows job object with kill-on-close. Every child process PhoneFusion starts is placed in one
/// job, so when PhoneFusion exits for any reason (including a crash) the kernel closes the last handle
/// to the job and terminates every engine and ADB process with it. Nothing can outlive the app.
/// </summary>
public sealed class JobObject : IDisposable
{
    private IntPtr _handle;

    public JobObject()
    {
        _handle = Win32.CreateJobObject(IntPtr.Zero, null);
        if (_handle == IntPtr.Zero) throw new Win32Exception();

        var info = new Win32.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        info.BasicLimitInformation.LimitFlags = Win32.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
        if (!Win32.SetInformationJobObject(_handle, Win32.JobObjectExtendedLimitInformation, ref info,
                Marshal.SizeOf<Win32.JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()))
            throw new Win32Exception();
    }

    internal void Assign(IntPtr processHandle)
    {
        ObjectDisposedException.ThrowIf(_handle == IntPtr.Zero, this);
        if (!Win32.AssignProcessToJobObject(_handle, processHandle)) throw new Win32Exception();
    }

    /// <summary>
    /// The kernel's own figures for this job: how many processes were ever placed in it (children and
    /// the children they started), how many are alive now, and the processor time they have used.
    /// Null once the job is closed or if Windows refuses the query.
    /// </summary>
    public JobAccounting? Query()
    {
        var handle = _handle;
        if (handle == IntPtr.Zero) return null;
        if (!Win32.QueryInformationJobObject(handle, Win32.JobObjectBasicAccountingInformation, out var info,
                Marshal.SizeOf<Win32.JOBOBJECT_BASIC_ACCOUNTING_INFORMATION>(), IntPtr.Zero))
            return null;
        // Times are counted in units of 100 nanoseconds, which is also what a TimeSpan tick is.
        return new JobAccounting((int)info.TotalProcesses, (int)info.ActiveProcesses,
            TimeSpan.FromTicks(info.TotalUserTime), TimeSpan.FromTicks(info.TotalKernelTime));
    }

    /// <summary>Closing the job terminates every process still inside it.</summary>
    public void Dispose()
    {
        var handle = Interlocked.Exchange(ref _handle, IntPtr.Zero);
        if (handle != IntPtr.Zero) Win32.CloseHandle(handle);
    }
}

/// <summary>What Windows reports about a job object. Ended = Created - Alive.</summary>
public sealed record JobAccounting(int Created, int Alive, TimeSpan UserTime, TimeSpan KernelTime)
{
    public int Ended => Created - Alive;
}
