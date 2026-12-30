using System.Diagnostics;
using PhoneFusion.Core.Engine;
using PhoneFusion.Core.Native;
using PhoneFusion.Core.Supervision;

namespace PhoneFusion.Tests;

public class RestartPolicyTests
{
    private static readonly DateTimeOffset T0 = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Backoff_doubles_up_to_the_maximum()
    {
        var policy = new RestartPolicy { MaxFailures = 100 };
        var delays = Enumerable.Range(0, 4)
            .Select(i => policy.OnExit(T0.AddSeconds(i * 10), TimeSpan.FromSeconds(1))!.Value.TotalSeconds);
        Assert.Equal([1, 2, 4, 4], delays);
    }

    [Fact]
    public void A_custom_initial_delay_is_honoured()
    {
        // Found with a real phone: the delay was captured before the initializer had set it.
        var policy = new RestartPolicy { InitialDelay = TimeSpan.FromMilliseconds(250), MaxFailures = 100 };
        Assert.Equal(TimeSpan.FromMilliseconds(250), policy.OnExit(T0, TimeSpan.FromSeconds(1)));
        Assert.Equal(TimeSpan.FromMilliseconds(500), policy.OnExit(T0.AddSeconds(1), TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void More_failures_than_allowed_inside_the_window_is_a_crash_loop()
    {
        var policy = new RestartPolicy();
        for (var i = 0; i < 5; i++) Assert.NotNull(policy.OnExit(T0.AddSeconds(i), TimeSpan.Zero));
        Assert.Null(policy.OnExit(T0.AddSeconds(5), TimeSpan.Zero));
    }

    [Fact]
    public void Failures_outside_the_window_are_forgotten()
    {
        var policy = new RestartPolicy();
        for (var i = 0; i < 20; i++) Assert.NotNull(policy.OnExit(T0.AddSeconds(i * 61), TimeSpan.Zero));
    }

    [Fact]
    public void A_stable_run_resets_the_backoff()
    {
        var policy = new RestartPolicy { MaxFailures = 100 };
        policy.OnExit(T0, TimeSpan.FromSeconds(1));
        policy.OnExit(T0.AddSeconds(1), TimeSpan.FromSeconds(1));
        Assert.Equal(TimeSpan.FromSeconds(1), policy.OnExit(T0.AddSeconds(100), TimeSpan.FromSeconds(45)));
    }
}

public class ChildProcessTests
{
    private static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
    private static readonly string Ping = Path.Combine(Environment.SystemDirectory, "ping.exe");

    private static ProcessSpec Sleeper => new(Ping, ["-n", "60", "127.0.0.1"]);

    private static bool IsAlive(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch (ArgumentException) { return false; }
    }

    [Fact]
    public async Task Output_and_exit_code_come_back_through_the_pipe()
    {
        using var job = new JobObject();
        var (code, output) = await ChildProcess.RunAsync(
            new ProcessSpec(Cmd, ["/c", "echo hello& echo oops 1>&2& exit 7"]), job, TimeSpan.FromSeconds(10));
        Assert.Equal(7, code);
        Assert.Contains("hello", output);
        Assert.Contains("oops", output); // standard error is merged into the same pipe
    }

    [Fact]
    public async Task Environment_overrides_reach_the_child()
    {
        using var job = new JobObject();
        var spec = new ProcessSpec(Cmd, ["/c", "echo %PF_TEST%"])
        {
            Environment = new Dictionary<string, string> { ["PF_TEST"] = "value-42" },
        };
        var (_, output) = await ChildProcess.RunAsync(spec, job, TimeSpan.FromSeconds(10));
        Assert.Contains("value-42", output);
    }

    [Fact]
    public async Task Closing_the_job_kills_the_child_and_its_own_children()
    {
        var job = new JobObject();
        // cmd starts ping as a grandchild; both must die with the job.
        using var child = ChildProcess.Start(new ProcessSpec(Cmd, ["/c", Ping, "-n", "60", "127.0.0.1"]), job);
        // Wait for cmd to start its child; on a busy machine that can take well over half a second.
        var started = DateTime.Now.AddSeconds(-2);
        int[] grandchildren = [];
        for (var i = 0; i < 100 && grandchildren.Length == 0; i++)
        {
            await Task.Delay(100);
            grandchildren = Process.GetProcessesByName("ping")
                .Where(p => { try { return p.StartTime > started; } catch { return false; } })
                .Select(p => p.Id).ToArray();
        }
        Assert.NotEmpty(grandchildren);

        job.Dispose();

        var finished = await Task.WhenAny(child.Exited, Task.Delay(5000));
        Assert.Same(child.Exited, finished);
        await Task.Delay(300);
        Assert.DoesNotContain(grandchildren, IsAlive);
    }

    [Fact]
    public async Task A_killed_process_is_restarted_with_a_new_process_id()
    {
        using var job = new JobObject();
        var policy = new RestartPolicy { InitialDelay = TimeSpan.FromMilliseconds(100) };
        var pids = new List<int>();
        var second = new TaskCompletionSource();
        await using var supervised = new SupervisedProcess("sleeper", () => Sleeper, job, policy: policy);
        supervised.Started += (_, pid) => { lock (pids) { pids.Add(pid); if (pids.Count == 2) second.TrySetResult(); } };
        supervised.Start();

        while (supervised.ProcessId is null) await Task.Delay(20);
        supervised.KillCurrent();

        Assert.Same(second.Task, await Task.WhenAny(second.Task, Task.Delay(5000)));
        Assert.NotEqual(pids[0], pids[1]);
        Assert.Equal(1, supervised.RestartCount);
        Assert.Equal(1, supervised.LastExitCode);
    }

    [Fact]
    public async Task A_process_that_keeps_failing_ends_in_a_crash_loop_instead_of_restarting_forever()
    {
        using var job = new JobObject();
        var policy = new RestartPolicy { InitialDelay = TimeSpan.FromMilliseconds(10), MaxDelay = TimeSpan.FromMilliseconds(10), MaxFailures = 3 };
        var ended = new TaskCompletionSource<bool>();
        await using var supervised = new SupervisedProcess("failing", () => new ProcessSpec(Cmd, ["/c", "exit 3"]), job, policy: policy);
        supervised.Ended += (_, clean) => ended.TrySetResult(clean);
        supervised.Start();

        Assert.Same(ended.Task, await Task.WhenAny(ended.Task, Task.Delay(10000)));
        Assert.False(await ended.Task);
        Assert.Equal(SupervisedState.CrashLoop, supervised.State);
        Assert.Equal(3, supervised.RestartCount);
    }

    [Fact]
    public async Task A_start_condition_that_throws_is_reported_and_retried_not_silently_fatal()
    {
        // Found with a real phone: an exception in the start condition killed the supervising loop without a trace.
        using var job = new JobObject();
        var policy = new RestartPolicy { InitialDelay = TimeSpan.FromMilliseconds(20) };
        var attempts = 0;
        var lines = new List<string>();
        var started = new TaskCompletionSource();
        await using var supervised = new SupervisedProcess("gated", () => Sleeper, job, policy: policy)
        {
            ReadyGate = _ => ++attempts < 3 ? throw new InvalidOperationException("not yet") : Task.CompletedTask,
        };
        supervised.OutputLine += (_, line) => { lock (lines) lines.Add(line); };
        supervised.Started += (_, _) => started.TrySetResult();
        supervised.Start();

        Assert.Same(started.Task, await Task.WhenAny(started.Task, Task.Delay(5000)));
        Assert.Equal(3, attempts);
        lock (lines) Assert.Equal(2, lines.Count(l => l.Contains("start condition failed: not yet")));
    }

    [Fact]
    public async Task A_clean_exit_is_not_restarted_when_only_failures_are()
    {
        using var job = new JobObject();
        var ended = new TaskCompletionSource<bool>();
        await using var supervised = new SupervisedProcess("clean", () => new ProcessSpec(Cmd, ["/c", "exit 0"]), job, ExitHandling.RestartOnFailure);
        supervised.Ended += (_, clean) => ended.TrySetResult(clean);
        supervised.Start();

        Assert.Same(ended.Task, await Task.WhenAny(ended.Task, Task.Delay(5000)));
        Assert.True(await ended.Task);
        Assert.Equal(0, supervised.RestartCount);
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("two words", "\"two words\"")]
    [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
    [InlineData("C:\\dir with space\\", "\"C:\\dir with space\\\\\"")]
    [InlineData("", "\"\"")]
    public void Arguments_are_quoted_the_way_the_C_runtime_splits_them(string argument, string expected)
    {
        Assert.Equal("x " + expected, ChildProcess.BuildCommandLine("x", [argument]));
    }
}

public class EngineTests
{
    [Fact]
    public void Device_list_is_parsed_and_daemon_chatter_ignored()
    {
        var devices = Adb.ParseDevices(
            "* daemon not running; starting now at tcp:5037\r\n* daemon started successfully\r\n" +
            "List of devices attached\r\nR58M123ABC\tdevice\r\n192.168.1.20:5555\tunauthorized\r\nXYZ\toffline\r\n\r\n");
        Assert.Equal(
            [new AdbDevice("R58M123ABC", DeviceState.Device), new AdbDevice("192.168.1.20:5555", DeviceState.Unauthorized), new AdbDevice("XYZ", DeviceState.Offline)],
            devices);
        Assert.False(devices[0].IsWireless);
        Assert.True(devices[1].IsWireless);
    }

    [Fact]
    public void An_app_window_asks_for_a_virtual_display_and_starts_the_app()
    {
        var args = new EngineOptions { Serial = "ABC", AppPackage = "org.example.chat", Audio = false }.ToArguments();
        Assert.Contains("--serial=ABC", args);
        Assert.Contains("--new-display", args);
        Assert.Contains("--start-app=org.example.chat", args);
        Assert.Contains("--no-audio", args);
        Assert.Contains("--keyboard=uhid", args);
    }

    [Theory]
    [InlineData("INFO: 57 fps (+7 frames skipped)", true, 57, 7)]
    [InlineData("INFO: 60 fps", true, 60, 0)]
    [InlineData("INFO: 0 fps", true, 0, 0)]
    [InlineData("INFO: Renderer: direct3d11", false, 0, 0)]
    [InlineData("[server] INFO: Device: [motorola] moto g (Android 15)", false, 0, 0)]
    public void Frame_rate_is_read_from_the_engine_log(string line, bool isFps, int fps, int skipped)
    {
        Assert.Equal(isFps, EngineLog.TryParseFps(line, out var f, out var s));
        Assert.Equal(fps, f);
        Assert.Equal(skipped, s);
    }

    [Fact]
    public void Sound_can_stay_on_the_phone_go_to_the_laptop_or_both()
    {
        var basis = new EngineOptions { Serial = "ABC" };
        var laptop = AudioRoute.Laptop.Apply(basis).ToArguments();
        var phone = AudioRoute.Phone.Apply(basis).ToArguments();
        var both = AudioRoute.Both.Apply(basis).ToArguments();

        Assert.DoesNotContain(laptop, a => a.Contains("audio"));
        Assert.Contains("--no-audio", phone);
        Assert.Contains("--audio-dup", both);
        Assert.Contains("--audio-source=playback", both);
        Assert.DoesNotContain("--no-audio", both);
    }

    [Fact]
    public void A_camera_window_shows_the_camera_and_leaves_the_phone_alone()
    {
        var args = new EngineOptions { Serial = "ABC", CameraFacing = "front", MaxSize = 1920 }.ToArguments();
        Assert.Contains("--video-source=camera", args);
        Assert.Contains("--camera-facing=front", args);
        Assert.Contains("--max-size=1920", args);
        Assert.DoesNotContain(args, a => a.StartsWith("--turn-screen-off") || a.StartsWith("--keyboard") || a.StartsWith("--stay-awake"));
    }

    [Fact]
    public void A_quality_preset_sets_size_frame_rate_and_bit_rate()
    {
        var saver = QualityPreset.BatterySaver.Apply(new EngineOptions { Serial = "ABC" }).ToArguments();
        Assert.Contains("--max-size=1024", saver);
        Assert.Contains("--max-fps=30", saver);
        Assert.Contains("--video-bit-rate=2M", saver);

        var game = QualityPreset.Game.Apply(new EngineOptions { Serial = "ABC" }).ToArguments();
        Assert.DoesNotContain(game, a => a.StartsWith("--max-size") || a.StartsWith("--max-fps"));
        Assert.Same(QualityPreset.Balanced, QualityPreset.ByName("no such preset"));
    }

    [Fact]
    public void A_control_only_session_has_no_video_audio_or_window_flags()
    {
        var args = new EngineOptions { Serial = "ABC", Video = false, Audio = false, Window = false, AppPackage = "x", MaxFps = 60 }.ToArguments();
        Assert.Contains("--no-video", args);
        Assert.Contains("--no-audio", args);
        Assert.Contains("--no-window", args);
        Assert.DoesNotContain(args, a => a.StartsWith("--new-display") || a.StartsWith("--max-fps") || a.StartsWith("--start-app"));
    }
}
