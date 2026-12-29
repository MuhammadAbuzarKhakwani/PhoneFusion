using System.Diagnostics;
using PhoneFusion.Core.Engine;
using PhoneFusion.Core.Supervision;

namespace PhoneFusion.Tests;

/// <summary>
/// Runs against the real bundled engine files. Needs no phone. Skipped (passes trivially) when the
/// engine has not been fetched, so the unit tests still run on a fresh checkout.
/// </summary>
public class EngineIntegrationTests
{
    private static readonly EnginePaths? Paths = EnginePaths.Find(AppContext.BaseDirectory);

    [Fact]
    public async Task The_private_adb_server_runs_under_the_supervisor_and_dies_with_it()
    {
        if (Paths is null) return;

        var log = new List<string>();
        var supervisor = new SessionSupervisor(Paths);
        supervisor.Log += (source, line) => { lock (log) log.Add($"{source}: {line}"); };
        supervisor.Start();

        // The server answers on our private port, not on the system-wide 5037.
        var (code, output) = await supervisor.Adb.RunAsync(TimeSpan.FromSeconds(20), "devices");
        Assert.True(code == 0, $"adb devices failed: {output}\n{string.Join('\n', log)}");
        Assert.Contains("List of devices attached", output);
        Assert.NotEqual(5037, supervisor.Adb.Port);

        var server = supervisor.AdbServer!;
        Assert.Equal(SupervisedState.Running, server.State);
        Assert.Equal(0, server.RestartCount); // the client used our server; it did not spawn its own
        var pid = server.ProcessId!.Value;

        // Kill test: the supervisor brings the server back with a new process.
        server.KillCurrent();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while ((server.ProcessId is null || server.ProcessId == pid) && DateTime.UtcNow < deadline) await Task.Delay(50);
        Assert.NotEqual(pid, server.ProcessId);
        var newPid = server.ProcessId!.Value;

        await supervisor.DisposeAsync();
        await Task.Delay(300);
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(newPid));
    }
}
