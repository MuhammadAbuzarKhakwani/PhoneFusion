using System.Net.Sockets;
using System.Text.RegularExpressions;
using PhoneFusion.Core.Supervision;
using PhoneFusion.Protocol;
using PhoneFusion.Protocol.V1;

namespace PhoneFusion.Core.Engine;

/// <summary>Locates the two phone-side packages: the companion app and the statistics agent.</summary>
public sealed record PhonePackages(string Companion, string Agent)
{
    public const string CompanionPackage = "com.phonefusion.companion";
    public const string AgentOnPhone = "/data/local/tmp/pf-agent.apk";
    public const int ControlPort = 38917;

    /// <summary>
    /// Looks for "phone\companion.apk" and "phone\agent.apk" beside the application (an installed copy),
    /// then for the Android build outputs in a parent folder (a development checkout).
    /// </summary>
    public static PhonePackages? Find(string startDirectory)
    {
        for (var dir = new DirectoryInfo(startDirectory); dir is not null; dir = dir.Parent)
        {
            var packaged = new PhonePackages(Path.Combine(dir.FullName, "phone", "companion.apk"), Path.Combine(dir.FullName, "phone", "agent.apk"));
            if (File.Exists(packaged.Companion) && File.Exists(packaged.Agent)) return packaged;
            var built = new PhonePackages(
                Path.Combine(dir.FullName, "android", "app", "build", "outputs", "apk", "debug", "app-debug.apk"),
                Path.Combine(dir.FullName, "android", "agent", "build", "outputs", "apk", "debug", "agent-debug.apk"));
            if (File.Exists(built.Companion) && File.Exists(built.Agent)) return built;
        }
        return null;
    }
}

/// <summary>
/// Live kernel statistics from the phone (OS2). Pushes the agent to the phone, runs it as the shell
/// user through ADB and turns its byte stream into samples. Runs only between Start and Stop, so the
/// phone pays nothing while the dashboard is closed.
/// </summary>
public sealed class PhoneStats(SessionSupervisor supervisor, PhonePackages packages)
{
    private SupervisedProcess? _stream;

    public event Action<StatsSample>? Sample;
    public bool Running => _stream is not null;

    public async Task StartAsync(string serial, int intervalMs = 1000)
    {
        if (_stream is not null) return;
        await AgentFile.EnsureAsync(supervisor.Adb, serial, packages).ConfigureAwait(false);

        var reader = new DelimitedReader<StatsSample>(StatsSample.Parser);
        _stream = supervisor.StartStream("agent", serial,
            ["exec-out", $"CLASSPATH={PhonePackages.AgentOnPhone} app_process / com.phonefusion.agent.Main {intervalMs}"],
            bytes =>
            {
                try
                {
                    foreach (var sample in reader.Feed(bytes.Span)) Sample?.Invoke(sample);
                }
                catch (Exception e) when (e is ProtocolException or Google.Protobuf.InvalidProtocolBufferException)
                {
                    // Text mixed into the stream (an ADB error message). Start clean; the supervisor restarts the agent.
                    reader = new DelimitedReader<StatsSample>(StatsSample.Parser);
                    _stream?.KillCurrent();
                }
            });
    }

    public async Task StopAsync()
    {
        var stream = Interlocked.Exchange(ref _stream, null);
        if (stream is not null) await supervisor.CloseWindowAsync(stream).ConfigureAwait(false);
    }
}

/// <summary>
/// The control connection to the companion app, kept up for as long as the phone is attached:
/// makes sure the app is installed and its service running, forwards a local port to it through ADB,
/// performs the handshake, and reconnects with back-off whenever the link drops.
/// </summary>
public sealed class CompanionLink(Adb adb, PhonePackages packages, Hello localHello) : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;

    public Hello? Peer { get; private set; }
    public ControlConnection? Connection { get; private set; }
    public TimeSpan? RoundTrip => Connection?.RoundTrip;
    public string State { get; private set; } = "not started";

    private int _connects, _drops;
    /// <summary>Completed handshakes since the app started (1 + reconnections).</summary>
    public int Connects => Volatile.Read(ref _connects);
    /// <summary>Times an established connection ended and the loop went back to reconnecting.</summary>
    public int Drops => Volatile.Read(ref _drops);
    /// <summary>Why the most recent connection ended; null if none has.</summary>
    public string? LastDropReason { get; private set; }
    /// <summary>The wait before the next attempt: 1 s, doubling to 15 s, back to 1 s after a success.</summary>
    public TimeSpan RetryDelay { get; private set; } = TimeSpan.FromSeconds(1);

    public event Action<string>? StateChanged;
    public event Action<ReceivedMessage>? MessageReceived;

    private volatile string _serial = "";

    /// <summary>
    /// Starts the link, or moves it to another connection to the same phone (cable to Wi-Fi or back):
    /// the current connection is closed and the loop connects again through the new one.
    /// </summary>
    public void Start(string serial)
    {
        var moved = _serial.Length > 0 && _serial != serial;
        _serial = serial;
        _loop ??= Task.Run(RunAsync);
        if (moved && Connection is { } current) _ = current.DisposeAsync();
    }

    private void Set(string state)
    {
        State = state;
        StateChanged?.Invoke(state);
    }

    private async Task RunAsync()
    {
        var token = _stop.Token;
        var delay = TimeSpan.FromSeconds(1);
        while (!token.IsCancellationRequested)
        {
            var serial = _serial;
            try
            {
                await EnsureCompanionAsync(serial).ConfigureAwait(false);
                var (_, forwarded) = await adb.RunAsync(TimeSpan.FromSeconds(10), "-s", serial, "forward", "tcp:0", $"tcp:{PhonePackages.ControlPort}").ConfigureAwait(false);
                if (!int.TryParse(forwarded.Trim(), out var localPort)) throw new IOException("could not forward a port to the phone: " + forwarded.Trim());
                try
                {
                    using var client = new TcpClient { NoDelay = true };
                    await client.ConnectAsync("127.0.0.1", localPort, token).ConfigureAwait(false);
                    await using var connection = new ControlConnection(client.GetStream(), localHello);
                    connection.MessageReceived += m => MessageReceived?.Invoke(m);
                    Peer = await connection.StartAsync(TimeSpan.FromSeconds(10), token).ConfigureAwait(false);
                    Connection = connection;
                    delay = TimeSpan.FromSeconds(1);
                    RetryDelay = delay;
                    Interlocked.Increment(ref _connects);
                    Set($"connected to {Peer.DeviceName}");
                    using var registration = token.Register(() => _ = connection.DisposeAsync());
                    var reason = await connection.Closed.ConfigureAwait(false);
                    Interlocked.Increment(ref _drops);
                    LastDropReason = reason;
                    Set($"link down: {reason}");
                }
                finally
                {
                    Connection = null;
                    try { await adb.RunAsync(TimeSpan.FromSeconds(5), "-s", serial, "forward", "--remove", $"tcp:{localPort}").ConfigureAwait(false); }
                    catch (Exception) { /* the phone may already be gone */ }
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception e) { Set($"link failed: {e.Message}"); }

            try { await Task.Delay(delay, token).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 15));
            RetryDelay = delay;
        }
    }

    /// <summary>Installs the companion over ADB if it is missing, grants what can be granted, and starts its service.</summary>
    private async Task EnsureCompanionAsync(string serial)
    {
        // Installed, and the same build as the one this laptop carries? The installed package's size is
        // compared with the local file: a cheap check that also updates the phone after a new build.
        var (_, path) = await adb.ShellAsync(serial, $"pm path {PhonePackages.CompanionPackage} | head -n 1").ConfigureAwait(false);
        var installedAt = path.Trim().StartsWith("package:") ? path.Trim()["package:".Length..] : "";
        if (!await AgentFile.SameOnPhoneAsync(adb, serial, packages.Companion, installedAt).ConfigureAwait(false))
        {
            Set(installedAt.Length == 0 ? "installing the phone app" : "updating the phone app");
            var (code, output) = await adb.RunAsync(TimeSpan.FromSeconds(90), "-s", serial, "install", "-r", "-g", packages.Companion).ConfigureAwait(false);
            if (code != 0 || !output.Contains("Success")) throw new IOException("could not install the phone app: " + Regex.Replace(output, @"\s+", " ").Trim());
            await adb.ShellAsync(serial, $"pm grant {PhonePackages.CompanionPackage} android.permission.POST_NOTIFICATIONS; dumpsys deviceidle whitelist +{PhonePackages.CompanionPackage}").ConfigureAwait(false);
        }
        await adb.ShellAsync(serial, $"am start-foreground-service {PhonePackages.CompanionPackage}/.LinkService").ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        if (_loop is not null) await _loop.ConfigureAwait(false);
        _stop.Dispose();
    }
}

/// <summary>Reads the engine's own log lines.</summary>
public static partial class EngineLog
{
    /// <summary>Frames shown and frames skipped in the last second, from a line such as "INFO: 57 fps (+7 frames skipped)".</summary>
    public static bool TryParseFps(string line, out int fps, out int skipped)
    {
        var match = FpsLine().Match(line);
        fps = match.Success ? int.Parse(match.Groups[1].Value) : 0;
        skipped = match.Success && match.Groups[2].Success ? int.Parse(match.Groups[2].Value) : 0;
        return match.Success;
    }

    [GeneratedRegex(@"INFO: (\d+) fps(?: \(\+(\d+) frames skipped\))?")]
    private static partial Regex FpsLine();
}
