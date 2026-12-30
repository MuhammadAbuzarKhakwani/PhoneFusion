using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace PhoneFusion.Core.Native;

public enum ProcessPriority : uint
{
    Idle = 0x40, BelowNormal = 0x4000, Normal = 0x20, AboveNormal = 0x8000, High = 0x80,
}

/// <summary>What to run: executable, arguments and extra environment variables.</summary>
public sealed record ProcessSpec(string Executable, IReadOnlyList<string> Arguments)
{
    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>();
    public string? WorkingDirectory { get; init; }
    /// <summary>Give the child a pipe as its standard input, so the parent can write commands to it.</summary>
    public bool StdinPipe { get; init; }
}

/// <summary>
/// A child process created directly with CreateProcess so that it can be:
///   1. created suspended, 2. placed in the job object, 3. only then allowed to run.
/// That order closes the window in which a child could start its own children outside the job.
/// Standard output and standard error are merged into one anonymous pipe that the parent reads.
/// </summary>
public sealed class ChildProcess : IDisposable
{
    private IntPtr _process;
    private readonly Task<int> _exit;
    private readonly Task _pump;

    public int Id { get; }
    public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;

    /// <summary>The child's standard input, when it was started with <see cref="ProcessSpec.StdinPipe"/>.</summary>
    public Stream? Input { get; private set; }

    private long _outputBytes;
    private CountingStream? _counted;

    /// <summary>Bytes this process has written into its output pipe and the parent has read so far.</summary>
    public long OutputBytes => Interlocked.Read(ref _outputBytes);

    /// <summary>Bytes the parent has written into this process's input pipe so far (0 when it has none).</summary>
    public long InputBytes => _counted?.Written ?? 0;

    /// <summary>Completes with the exit code when the process has ended and its output is drained.</summary>
    public Task<int> Exited => _exit;

    private ChildProcess(IntPtr process, int id, SafeFileHandle outputRead, Action<string>? onLine,
        Action<ReadOnlyMemory<byte>>? onBytes)
    {
        _process = process;
        Id = id;
        // Both of these block for the life of the child, so each gets a dedicated thread. Parking them
        // on the shared thread pool would starve timers and network callbacks (heartbeats among them).
        _pump = Task.Factory.StartNew(
            () =>
            {
                var counted = new CountingStream(new FileStream(outputRead, FileAccess.Read, onBytes is null ? 4096 : 1, isAsync: false), read: n => Interlocked.Add(ref _outputBytes, n));
                if (onBytes is null) PumpOutput(counted, onLine); else PumpBytes(counted, onBytes);
            },
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        var exitCode = Task.Factory.StartNew(() =>
        {
            Win32.WaitForSingleObject(process, Win32.INFINITE);
            Win32.GetExitCodeProcess(process, out var code);
            return code;
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        _exit = Task.Run(async () =>
        {
            var code = await exitCode.ConfigureAwait(false);
            // Normally the pipe ends with the process and this returns at once. If a descendant still holds
            // the pipe open (the engine's own ADB helpers do), do not let that delay the exit report:
            // what the process itself wrote is already in the pipe and drains in milliseconds.
            await Task.WhenAny(_pump, Task.Delay(250)).ConfigureAwait(false);
            return unchecked((int)code);
        });
    }

    /// <param name="onOutputLine">Receives the child's output as text lines.</param>
    /// <param name="onOutputBytes">
    /// If given, the child's output is delivered as raw bytes instead of lines, for children that write
    /// binary data (the statistics agent). The memory is only valid during the call.
    /// </param>
    public static ChildProcess Start(ProcessSpec spec, JobObject job, Action<string>? onOutputLine = null,
        Action<ReadOnlyMemory<byte>>? onOutputBytes = null)
    {
        var inherit = new Win32.SECURITY_ATTRIBUTES
        {
            nLength = Marshal.SizeOf<Win32.SECURITY_ATTRIBUTES>(), bInheritHandle = true,
        };
        if (!Win32.CreatePipe(out var read, out var write, ref inherit, 0)) throw new Win32Exception();
        // The parent's end of the pipe must not leak into the child, or the pipe never reports end-of-file.
        Win32.SetHandleInformation(read, Win32.HANDLE_FLAG_INHERIT, 0);
        // Standard input: a pipe the parent writes to, or the null device.
        SafeFileHandle nul;
        SafeFileHandle? inputWrite = null;
        if (spec.StdinPipe)
        {
            if (!Win32.CreatePipe(out nul, out inputWrite, ref inherit, 0)) throw new Win32Exception();
            Win32.SetHandleInformation(inputWrite, Win32.HANDLE_FLAG_INHERIT, 0); // our end stays ours
        }
        else nul = Win32.CreateFile("NUL", Win32.GENERIC_READ, Win32.FILE_SHARE_READ_WRITE, ref inherit,
            Win32.OPEN_EXISTING, 0, IntPtr.Zero);

        var startup = new Win32.STARTUPINFOEX();
        startup.StartupInfo.cb = Marshal.SizeOf<Win32.STARTUPINFOEX>();
        // The child gets a console of its own that is never shown, rather than no console at all.
        // The engine runs several short ADB commands while starting; a console program started by a
        // parent without a console makes Windows create a fresh console host for each one, which was
        // measured to add about two seconds to every engine start. With a hidden console they inherit it.
        startup.StartupInfo.dwFlags = Win32.STARTF_USESTDHANDLES | Win32.STARTF_USESHOWWINDOW;
        startup.StartupInfo.wShowWindow = Win32.SW_HIDE;
        startup.StartupInfo.hStdInput = nul.DangerousGetHandle();
        startup.StartupInfo.hStdOutput = write.DangerousGetHandle();
        startup.StartupInfo.hStdError = write.DangerousGetHandle();

        // Restrict inheritance to exactly these two handles. Without the list, a child inherits every
        // inheritable handle in the parent, including the pipe ends of other children being started at
        // the same moment; a long-lived child would then hold another child's pipe open for ever.
        var handles = Marshal.AllocHGlobal(IntPtr.Size * 2);
        Marshal.WriteIntPtr(handles, 0, nul.DangerousGetHandle());
        Marshal.WriteIntPtr(handles, IntPtr.Size, write.DangerousGetHandle());
        var listSize = IntPtr.Zero;
        Win32.InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref listSize);
        startup.lpAttributeList = Marshal.AllocHGlobal(listSize);
        var listReady = false;

        var environment = Marshal.StringToHGlobalUni(BuildEnvironmentBlock(spec.Environment));
        Win32.PROCESS_INFORMATION info;
        try
        {
            if (!Win32.InitializeProcThreadAttributeList(startup.lpAttributeList, 1, 0, ref listSize))
                throw new Win32Exception();
            listReady = true;
            if (!Win32.UpdateProcThreadAttribute(startup.lpAttributeList, 0, Win32.PROC_THREAD_ATTRIBUTE_HANDLE_LIST,
                    handles, IntPtr.Size * 2, IntPtr.Zero, IntPtr.Zero))
                throw new Win32Exception();

            var commandLine = new StringBuilder(BuildCommandLine(spec.Executable, spec.Arguments));
            var flags = Win32.CREATE_SUSPENDED | Win32.CREATE_NEW_CONSOLE | Win32.CREATE_UNICODE_ENVIRONMENT
                        | Win32.EXTENDED_STARTUPINFO_PRESENT;
            if (!Win32.CreateProcess(spec.Executable, commandLine, IntPtr.Zero, IntPtr.Zero, true, flags,
                    environment, spec.WorkingDirectory, ref startup, out info))
            {
                var error = new Win32Exception();
                throw new InvalidOperationException($"Could not start '{spec.Executable}': {error.Message}", error);
            }
        }
        catch
        {
            read.Dispose();
            throw;
        }
        finally
        {
            if (listReady) Win32.DeleteProcThreadAttributeList(startup.lpAttributeList);
            Marshal.FreeHGlobal(startup.lpAttributeList);
            Marshal.FreeHGlobal(handles);
            Marshal.FreeHGlobal(environment);
            write.Dispose(); // the child holds its own copy; ours must close so the pipe can end
            nul.Dispose();
        }

        try
        {
            job.Assign(info.hProcess);
        }
        catch
        {
            Win32.TerminateProcess(info.hProcess, 1);
            Win32.CloseHandle(info.hThread);
            Win32.CloseHandle(info.hProcess);
            read.Dispose();
            throw;
        }
        var child = new ChildProcess(info.hProcess, info.dwProcessId, read, onOutputLine, onOutputBytes);
        // The parent's writes go straight through; the wrapper only adds them up for the dashboard.
        if (inputWrite is not null) child.Input = child._counted = new CountingStream(new FileStream(inputWrite, FileAccess.Write, 1, isAsync: false));
        Win32.ResumeThread(info.hThread);
        Win32.CloseHandle(info.hThread);
        return child;
    }

    /// <summary>Runs a short command to completion and returns its exit code and combined output.</summary>
    public static async Task<(int ExitCode, string Output)> RunAsync(ProcessSpec spec, JobObject job,
        TimeSpan timeout)
    {
        var output = new StringBuilder();
        using var child = Start(spec, job, line => { lock (output) output.AppendLine(line); });
        if (await Task.WhenAny(child.Exited, Task.Delay(timeout)).ConfigureAwait(false) != child.Exited)
        {
            child.Kill();
            await child.Exited.ConfigureAwait(false);
            throw new TimeoutException($"'{Path.GetFileName(spec.Executable)}' did not finish in {timeout.TotalSeconds:0} s");
        }
        lock (output) return (child.Exited.Result, output.ToString());
    }

    public void Kill()
    {
        if (_process != IntPtr.Zero) Win32.TerminateProcess(_process, 1);
    }

    /// <summary>Sets the Windows priority class. Used by OS1 and measured in experiment E2.</summary>
    public void SetPriority(ProcessPriority priority)
    {
        if (!Win32.SetPriorityClass(_process, (uint)priority)) throw new Win32Exception();
    }

    /// <summary>Pins the process to the cores whose bits are set in <paramref name="mask"/>.</summary>
    public void SetAffinity(ulong mask)
    {
        if (!Win32.SetProcessAffinityMask(_process, (UIntPtr)mask)) throw new Win32Exception();
    }

    /// <summary>Bytes the process has read and written so far; the dashboard derives stream bitrate from this.</summary>
    public (ulong Read, ulong Written) GetIoBytes() =>
        Win32.GetProcessIoCounters(_process, out var c) ? (c.ReadTransferCount, c.WriteTransferCount) : (0, 0);

    private static void PumpOutput(Stream source, Action<string>? onLine)
    {
        using var stream = source;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        try
        {
            while (reader.ReadLine() is { } line)
            {
                try { onLine?.Invoke(line); } catch { /* a listener must never stop the pump */ }
            }
        }
        catch (IOException) { /* pipe broken: the child has gone */ }
    }

    private static void PumpBytes(Stream source, Action<ReadOnlyMemory<byte>> onBytes)
    {
        using var stream = source;
        var buffer = new byte[64 * 1024];
        try
        {
            int n;
            while ((n = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                try { onBytes(buffer.AsMemory(0, n)); } catch { /* a listener must never stop the pump */ }
            }
        }
        catch (IOException) { /* pipe broken: the child has gone */ }
    }

    internal static string BuildCommandLine(string executable, IEnumerable<string> arguments)
    {
        var sb = new StringBuilder();
        AppendArgument(sb, executable);
        foreach (var argument in arguments) { sb.Append(' '); AppendArgument(sb, argument); }
        return sb.ToString();
    }

    // Quoting rules of the Microsoft C runtime, which both adb and the engine use to split arguments.
    private static void AppendArgument(StringBuilder sb, string argument)
    {
        if (argument.Length > 0 && argument.IndexOfAny([' ', '\t', '"']) < 0) { sb.Append(argument); return; }
        sb.Append('"');
        var backslashes = 0;
        foreach (var c in argument)
        {
            if (c == '\\') { backslashes++; continue; }
            if (c == '"') sb.Append('\\', backslashes * 2 + 1);
            else sb.Append('\\', backslashes);
            backslashes = 0;
            sb.Append(c);
        }
        sb.Append('\\', backslashes * 2).Append('"');
    }

    private static string BuildEnvironmentBlock(IReadOnlyDictionary<string, string> overrides)
    {
        var variables = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry entry in System.Environment.GetEnvironmentVariables())
            variables[(string)entry.Key] = (string?)entry.Value ?? "";
        foreach (var (key, value) in overrides) variables[key] = value;
        var sb = new StringBuilder();
        foreach (var (key, value) in variables) sb.Append(key).Append('=').Append(value).Append('\0');
        return sb.Append('\0').ToString();
    }

    public void Dispose()
    {
        var handle = Interlocked.Exchange(ref _process, IntPtr.Zero);
        if (handle == IntPtr.Zero) return;
        // Wait for the exit task before closing the handle it is waiting on.
        if (!_exit.IsCompleted) { Win32.TerminateProcess(handle, 1); _exit.Wait(TimeSpan.FromSeconds(5)); }
        Win32.CloseHandle(handle);
    }
}

/// <summary>
/// Passes every read and write straight to another stream and adds up the bytes. It exists so the
/// dashboard can show how much really went through each pipe; it changes nothing about the transfer.
/// </summary>
internal sealed class CountingStream(Stream inner, Action<int>? read = null) : Stream
{
    private long _written;

    public long Written => Interlocked.Read(ref _written);

    public override bool CanRead => inner.CanRead;
    public override bool CanSeek => false;
    public override bool CanWrite => inner.CanWrite;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var n = inner.Read(buffer, offset, count);
        if (n > 0) read?.Invoke(n);
        return n;
    }

    public override int Read(Span<byte> buffer)
    {
        var n = inner.Read(buffer);
        if (n > 0) read?.Invoke(n);
        return n;
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        inner.Write(buffer, offset, count);
        Interlocked.Add(ref _written, count);
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        inner.Write(buffer);
        Interlocked.Add(ref _written, buffer.Length);
    }

    public override void Flush() => inner.Flush();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing) inner.Dispose();
        base.Dispose(disposing);
    }
}
