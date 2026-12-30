using System.Diagnostics;


/// <summary>
/// Tests call audio through the laptop during a real call, before anything is built on it.
///
/// Waits until the phone reports that a call is connected, starts the agent's call mode, then for a
/// set time:
///   - saves what the far end says to a WAV file and reports how loud it was (silence means the phone
///     hands over nothing, whatever it claimed);
///   - plays a beeping tone into the call (one second on, one second off), which the far end, or a
///     voicemail recording, should contain.
/// The phone's answers and errors are printed as they come.
/// </summary>
public static class CallProbe
{
    private const int Rate = 16_000;

    public static async Task RunAsync(string adb, int serverPort, string serial, int seconds, int waitSeconds, string agentPath)
    {
        ProcessStartInfo Adb(params string[] arguments)
        {
            var info = new ProcessStartInfo(adb) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            info.Environment["ANDROID_ADB_SERVER_PORT"] = serverPort.ToString();
            info.ArgumentList.Add("-s"); info.ArgumentList.Add(serial);
            foreach (var argument in arguments) info.ArgumentList.Add(argument);
            return info;
        }
        async Task<string> Shell(string command)
        {
            using var process = Process.Start(Adb("shell", command))!;
            var text = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            return text;
        }

        Console.WriteLine($"waiting up to {waitSeconds} s for a connected call...");
        var waited = Stopwatch.StartNew();
        while (true)
        {
            var mode = await Shell("dumpsys audio | grep -m1 -E 'mMode|mode='; dumpsys telephony.registry | grep -m1 mCallState");
            if (mode.Contains("mCallState=2")) break;
            if (waited.Elapsed.TotalSeconds > waitSeconds) { Console.WriteLine("no call was connected in that time"); return; }
            await Task.Delay(1000);
        }
        Console.WriteLine($"call connected after {waited.Elapsed.TotalSeconds:0} s; starting in 2 s");
        await Task.Delay(2000);

        using var agent = Process.Start(Adb("shell", $"CLASSPATH={agentPath} app_process / com.phonefusion.agent.Main call"))!;
        var errors = Task.Run(async () =>
        {
            while (await agent.StandardError.ReadLineAsync() is { } line) Console.WriteLine("phone: " + line);
        });

        // Far end to a file, measuring loudness second by second.
        var folder = Path.Combine(Path.GetTempPath(), "phonefusion-call");
        Directory.CreateDirectory(folder);
        var wavPath = Path.Combine(folder, $"far-end-{DateTime.Now:HHmmss}.wav");
        long received = 0;
        var levels = new List<double>();
        var reading = Task.Run(async () =>
        {
            await using var wav = File.Create(wavPath);
            wav.Write(new byte[44]);
            var buffer = new byte[Rate * 2 / 10];
            var output = agent.StandardOutput.BaseStream;
            double sum = 0; long count = 0;
            while (true)
            {
                var n = await output.ReadAsync(buffer);
                if (n <= 0) break;
                wav.Write(buffer, 0, n);
                received += n;
                for (var i = 0; i + 1 < n; i += 2) { var sample = (short)(buffer[i] | buffer[i + 1] << 8); sum += (double)sample * sample; count++; }
                if (count >= Rate) { levels.Add(Math.Sqrt(sum / count)); sum = 0; count = 0; }
            }
            WriteWavHeader(wav, (int)received);
        });

        // A 440 Hz tone into the call: one second on, one second off, in 20 ms pieces at real-time pace.
        var input = agent.StandardInput.BaseStream;
        var frame = new byte[Rate / 50 * 2];
        var clock = Stopwatch.StartNew();
        long sent = 0;
        try
        {
            for (var index = 0; clock.Elapsed.TotalSeconds < seconds && !agent.HasExited; index++)
            {
                var on = index / 50 % 2 == 0;
                for (var i = 0; i < frame.Length / 2; i++)
                {
                    var t = (index * (frame.Length / 2) + i) / (double)Rate;
                    var value = on ? (short)(Math.Sin(2 * Math.PI * 440 * t) * 9000) : (short)0;
                    frame[2 * i] = (byte)value; frame[2 * i + 1] = (byte)(value >> 8);
                }
                await input.WriteAsync(System.Text.Encoding.ASCII.GetBytes(Convert.ToBase64String(frame) + "\n"));
                await input.FlushAsync();
                sent += frame.Length;
                var due = (index + 1) * 20 - clock.ElapsedMilliseconds;
                if (due > 0) await Task.Delay((int)due);
            }
        }
        catch (IOException e) { Console.WriteLine("sending stopped: " + e.Message); }

        try { input.Close(); } catch (IOException) { }
        if (!agent.WaitForExit(4000)) agent.Kill();
        await Task.WhenAny(reading, Task.Delay(3000));
        await Task.WhenAny(errors, Task.Delay(1000));

        Console.WriteLine($"sent into the call: {sent / 2.0 / Rate:0.0} s of beeping tone");
        Console.WriteLine($"received from the call: {received / 2.0 / Rate:0.0} s of sound, saved to {wavPath}");
        if (levels.Count > 0)
            Console.WriteLine($"loudness per second (0 = silence, speech is typically 300-5000): {string.Join(' ', levels.Select(l => l.ToString("0")))}");
        Console.WriteLine($"agent exit code: {(agent.HasExited ? agent.ExitCode.ToString() : "still running")}");
    }

    private static void WriteWavHeader(Stream wav, int dataBytes)
    {
        wav.Position = 0;
        using var writer = new BinaryWriter(wav, System.Text.Encoding.ASCII, leaveOpen: true);
        writer.Write("RIFF"u8); writer.Write(36 + dataBytes); writer.Write("WAVEfmt "u8); writer.Write(16);
        writer.Write((short)1); writer.Write((short)1); writer.Write(Rate); writer.Write(Rate * 2); writer.Write((short)2); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(dataBytes);
    }
}
