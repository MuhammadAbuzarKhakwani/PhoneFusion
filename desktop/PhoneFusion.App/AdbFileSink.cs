using System.IO;
using PhoneFusion.Core.Engine;
using PhoneFusion.Core.Supervision;
using PhoneFusion.Transfer.Send;

namespace PhoneFusion.App;

/// <summary>
/// The phone as the send engine sees it, reached through ADB.
///
/// Each file is written by its own "adb exec-in" child process, started through the supervisor so that
/// it is in the job object like every other child. "exec-in" is used and not "shell" because of what
/// was measured on this phone: bytes piped into "adb shell" on Windows stop at the first 0x1A, while a
/// file holding every byte value arrived intact through "exec-in" (see compat/devices.md).
///
/// The short commands (claim a name, hash, rename, remove) run through the ordinary ADB command path,
/// with a time limit each. Every method blocks; the engine calls them from its own threads, never from
/// the user-interface thread.
/// </summary>
public sealed class AdbFileSink(SessionSupervisor supervisor, Func<string?> serial) : IPhoneSink
{
    private string Serial => serial() ?? throw new IOException("no phone is connected");

    public bool Available => serial() is { } s && supervisor.Devices.Any(d => d.Serial == s && d.State == DeviceState.Device);

    private (int Code, string Output) Shell(string command, TimeSpan timeout)
    {
        try { return supervisor.Adb.ShellAsync(Serial, command, timeout).GetAwaiter().GetResult(); }
        catch (TimeoutException e) { throw new IOException("the phone did not answer in time", e); }
    }

    private static string LastLine(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? "no message";

    public string Reserve(string name)
    {
        var (code, output) = Shell(PhoneShell.ReserveCommand(name), TimeSpan.FromSeconds(15));
        if (code == 0 && PhoneShell.ParseReserved(output) is { Length: > 0 } reserved) return reserved;
        throw new IOException(code == 4 ? "too many files with this name are already on the phone" : $"the phone refused the file ({LastLine(output)})");
    }

    public IPhoneWriter OpenWriter(string remoteName, string label) => new Writer(supervisor, Serial, remoteName, label);

    public string Hash(string remoteName, long size)
    {
        // Hashing on the phone was measured at tens of megabytes a second; the limit allows for far less.
        var (code, output) = Shell(PhoneShell.HashCommand(remoteName, size), TimeSpan.FromSeconds(60 + size / 2_000_000));
        if (code == 0 && PhoneShell.ParseHash(output) is { } hash) return hash;
        throw new IOException(code == 6 ? $"the phone holds a different number of bytes ({LastLine(output).Replace("PFSIZE:", "")} of {size})" : $"the phone could not hash the file ({LastLine(output)})");
    }

    public void Commit(string remoteName)
    {
        var (code, output) = Shell(PhoneShell.CommitCommand(remoteName), TimeSpan.FromSeconds(15));
        if (code == 0 && output.Contains("PFDONE")) return;
        throw new IOException(code == 9 ? "a file with this name appeared on the phone meanwhile; nothing was overwritten" : $"the phone could not rename the file ({LastLine(output)})");
    }

    public bool Discard(string remoteName)
    {
        try { return Shell(PhoneShell.DiscardCommand(remoteName), TimeSpan.FromSeconds(10)).Code == 0; }
        catch (IOException) { return false; }
    }

    private sealed class Writer : IPhoneWriter
    {
        private readonly SupervisedProcess _child;
        private readonly ManualResetEventSlim _started = new(), _ended = new();
        private string _lastLine = "";
        private Stream? _input;
        private int _aborted;

        public Writer(SessionSupervisor supervisor, string serial, string remoteName, string label)
        {
            _child = supervisor.StartOnce(label, serial, ["exec-in", PhoneShell.WriteCommand(remoteName)], line => _lastLine = line);
            _child.Started += (_, _) => _started.Set();
            _child.Ended += (_, _) => { _ended.Set(); _started.Set(); };
            // The child may have started, or even ended, before the two handlers above were attached.
            if (_child.ProcessId is not null) _started.Set();
            if (_child.State == SupervisedState.Stopped && _child.StartCount > 0) { _ended.Set(); _started.Set(); }
            if (!_started.Wait(TimeSpan.FromSeconds(10))) { Abort(); throw new IOException("the ADB process for this file did not start"); }
            _input = _child.Input;
            if (_input is null && !_ended.IsSet) { Abort(); throw new IOException("the ADB process for this file has no input pipe"); }
        }

        public int? ProcessId => _child.ProcessId;

        public void Write(ReadOnlySpan<byte> data)
        {
            // If the child has gone (phone disconnected, cancelled), the pipe is broken and this throws.
            if (_input is null) throw new IOException($"the ADB process ended early ({_lastLine})");
            _input.Write(data);
        }

        public void Finish()
        {
            // Closing our end is end-of-file for "cat" on the phone; ADB then exits with its result.
            try { _input?.Dispose(); } catch (IOException) { /* reported through the exit code below */ }
            if (!_ended.Wait(TimeSpan.FromSeconds(120))) { Abort(); throw new IOException("the ADB process did not finish after the last byte"); }
            if (_child.LastExitCode is not 0) throw new IOException($"ADB reported a failure (exit code {_child.LastExitCode}: {_lastLine})");
        }

        public void Abort()
        {
            if (Interlocked.Exchange(ref _aborted, 1) != 0) return;
            // Ended as "stopped by the parent", which is what it is; the job object would end it in any case.
            _ = Task.Run(async () => { try { await _child.DisposeAsync(); } catch (Exception) { /* already gone */ } });
        }
    }
}
