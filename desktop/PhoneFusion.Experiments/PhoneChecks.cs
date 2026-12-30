using System.Diagnostics;
using System.Net.Sockets;
using PhoneFusion.Protocol;
using PhoneFusion.Protocol.V1;

/// <summary>
/// Checks run against a real phone.
///   agent &lt;adb.exe&gt; &lt;adb server port&gt; &lt;serial&gt; [samples]   run the statistics agent (OS2) and print what it reports
///   link &lt;local port&gt;                                      talk to the companion app's control server through an ADB forward
/// </summary>
internal static class PhoneChecks
{
    public const string AgentPath = "/data/local/tmp/pf-agent.apk";

    public static async Task AgentAsync(string adb, int port, string serial, int samples)
    {
        var start = new ProcessStartInfo(adb)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        start.Environment["ANDROID_ADB_SERVER_PORT"] = port.ToString();
        foreach (var a in new[] { "-s", serial, "exec-out", $"CLASSPATH={AgentPath} app_process / com.phonefusion.agent.Main 1000" }) start.ArgumentList.Add(a);

        using var process = Process.Start(start)!;
        var reader = new DelimitedReader<StatsSample>(StatsSample.Parser);
        var buffer = new byte[64 * 1024];
        var got = 0;
        var watch = Stopwatch.StartNew();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(samples * 2 + 15));
        try
        {
            while (got < samples)
            {
                var n = await process.StandardOutput.BaseStream.ReadAsync(buffer, limit.Token);
                if (n == 0) break;
                foreach (var s in reader.Feed(buffer.AsSpan(0, n)))
                {
                    got++;
                    Console.WriteLine($"sample {got} at {watch.Elapsed.TotalSeconds:0.0} s");
                    Console.WriteLine($"  cpu busy per core: {string.Join(' ', s.Cores.Select(c => $"{c.BusyPercent,3:0}%"))}");
                    Console.WriteLine($"  core speeds MHz:   {string.Join(' ', s.Cores.Select(c => $"{c.FrequencyKhz / 1000,4}"))}");
                    Console.WriteLine($"  memory: total {s.MemTotalKb / 1024} MB, free {s.MemFreeKb / 1024} MB, cached {s.MemCachedKb / 1024} MB, swap used {s.SwapUsedKb / 1024} MB");
                    Console.WriteLine($"  pressure (10 s): cpu {s.PressureCpuAvg10:0.00}  memory {s.PressureMemoryAvg10:0.00}  io {s.PressureIoAvg10:0.00}");
                    Console.WriteLine($"  battery {s.BatteryPercent}% at {s.BatteryTempC:0.0} C; network rx {s.NetRxBytes / 1e6:0.0} MB, tx {s.NetTxBytes / 1e6:0.0} MB");
                    Console.WriteLine($"  processes reported: {s.Processes.Count}; top by cpu:");
                    foreach (var p in s.Processes.Take(6))
                        Console.WriteLine($"    {p.Pid,6} {p.CpuPercent,5:0.0}%  {p.RssKb / 1024,5} MB  {p.State,-9} prio {p.Priority,3} nice {p.Nice,3}  {p.SchedulingGroup,-12} {p.Name}");
                }
            }
        }
        catch (OperationCanceledException) { Console.WriteLine("timed out waiting for the agent"); }
        try { process.Kill(); } catch { /* already gone */ }
        var errors = await process.StandardError.ReadToEndAsync();
        if (got == 0) Console.WriteLine("no samples received. agent said: " + errors.Trim());
        else Console.WriteLine($"received {got} samples in {watch.Elapsed.TotalSeconds:0.0} s");
    }

    public static async Task LinkAsync(int localPort)
    {
        using var client = new TcpClient { NoDelay = true };
        await client.ConnectAsync("127.0.0.1", localPort);
        await using var connection = new ControlConnection(client.GetStream(),
            new Hello { DeviceId = "laptop-check", DeviceName = Environment.MachineName, AppVersion = "0.1" });
        var watch = Stopwatch.StartNew();
        var peer = await connection.StartAsync(TimeSpan.FromSeconds(10));
        Console.WriteLine($"handshake in {watch.ElapsedMilliseconds} ms");
        Console.WriteLine($"phone says: device '{peer.DeviceName}', id {peer.DeviceId[..8]}…, app {peer.AppVersion}, protocol {peer.ProtocolVersion}, capabilities [{string.Join(", ", peer.Capabilities)}]");
        for (var i = 0; i < 4; i++)
        {
            await Task.Delay(2100);
            if (connection.Closed.IsCompleted) { Console.WriteLine("connection closed: " + await connection.Closed); return; }
            Console.WriteLine($"  after {watch.Elapsed.TotalSeconds:0} s: heartbeat round trip {connection.RoundTrip?.TotalMilliseconds:0} ms");
        }
        Console.WriteLine("link held for 8 s with heartbeats in both directions");
    }
}
