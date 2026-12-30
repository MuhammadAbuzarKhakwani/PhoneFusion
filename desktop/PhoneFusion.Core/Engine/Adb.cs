using System.Net;
using System.Net.Sockets;
using PhoneFusion.Core.Native;

namespace PhoneFusion.Core.Engine;

public enum DeviceState { Device, Unauthorized, Offline, Other }

/// <summary>One line of "adb devices".</summary>
public sealed record AdbDevice(string Serial, DeviceState State)
{
    /// <summary>A serial of the form address:port means the device is connected over the network.</summary>
    public bool IsWireless => Serial.Contains(':');
}

/// <summary>
/// Client for PhoneFusion's private ADB server. The server listens on its own port, so Android Studio
/// or another mirroring tool restarting the system-wide ADB server (port 5037) cannot disturb a session.
/// Every command runs inside the job object, so a stray ADB process can never be left behind.
/// </summary>
public sealed class Adb
{
    private readonly EnginePaths _paths;
    private readonly JobObject _job;

    public int Port { get; }

    public Adb(EnginePaths paths, JobObject job, int? port = null)
    {
        _paths = paths;
        _job = job;
        Port = port ?? FindFreePort();
    }

    /// <summary>Environment that points any ADB client, including the engine's, at the private server.</summary>
    public IReadOnlyDictionary<string, string> Environment => new Dictionary<string, string>
    {
        ["ANDROID_ADB_SERVER_PORT"] = Port.ToString(),
        ["ADB"] = _paths.Adb,
    };

    /// <summary>The server run in the foreground, so the supervisor owns it and reads its output.</summary>
    public ProcessSpec ServerSpec => new(_paths.Adb, ["-P", Port.ToString(), "nodaemon", "server"])
    {
        Environment = Environment,
    };

    private long _commands, _timedOut;

    /// <summary>Short ADB commands run so far. Each one is a child process created, waited for and collected.</summary>
    public long CommandsRun => Interlocked.Read(ref _commands);
    /// <summary>Commands that did not finish in their time limit and were ended by PhoneFusion.</summary>
    public long CommandsTimedOut => Interlocked.Read(ref _timedOut);

    public async Task<(int ExitCode, string Output)> RunAsync(TimeSpan timeout, params string[] arguments)
    {
        Interlocked.Increment(ref _commands);
        try
        {
            return await ChildProcess.RunAsync(new ProcessSpec(_paths.Adb, arguments) { Environment = Environment }, _job, timeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            Interlocked.Increment(ref _timedOut);
            throw;
        }
    }

    public Task<(int ExitCode, string Output)> ShellAsync(string serial, string command, TimeSpan? timeout = null) =>
        RunAsync(timeout ?? TimeSpan.FromSeconds(10), "-s", serial, "shell", command);

    public async Task<IReadOnlyList<AdbDevice>> ListDevicesAsync()
    {
        var (_, output) = await RunAsync(TimeSpan.FromSeconds(10), "devices").ConfigureAwait(false);
        return ParseDevices(output);
    }

    internal static IReadOnlyList<AdbDevice> ParseDevices(string output)
    {
        var devices = new List<AdbDevice>();
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('*') || line.StartsWith("List of devices")) continue;
            var parts = line.Split(['\t', ' '], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            var state = parts[1] switch
            {
                "device" => DeviceState.Device,
                "unauthorized" => DeviceState.Unauthorized,
                "offline" => DeviceState.Offline,
                _ => DeviceState.Other,
            };
            devices.Add(new AdbDevice(parts[0], state));
        }
        return devices;
    }

    private static int FindFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
