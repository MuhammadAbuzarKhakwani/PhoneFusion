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
            double sum = 0; long count = 0;
            while (await agent.StandardOutput.ReadLineAsync() is { } line)
            {
                byte[] buffer;
                try { buffer = Convert.FromBase64String(line.Trim()); } catch (FormatException) { continue; }
                var n = buffer.Length;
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

    /// <summary>
    /// The loop self-test: sends a known signal (a rising tone) through the same encoding, pipe and
    /// phone-side steps a call uses, gets it straight back from the phone, and compares.
    /// Reports the round-trip delay, how much sound was lost, and how closely the return matches.
    /// </summary>
    public static async Task LoopAsync(string adb, int serverPort, string serial, int seconds, string agentPath)
    {
        var info = new ProcessStartInfo(adb) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        info.Environment["ANDROID_ADB_SERVER_PORT"] = serverPort.ToString();
        foreach (var argument in new[] { "-s", serial, "shell", $"CLASSPATH={agentPath} app_process / com.phonefusion.agent.Main call-loop" }) info.ArgumentList.Add(argument);
        using var agent = Process.Start(info)!;
        await Task.Delay(1500);
        var clock = Stopwatch.StartNew();

        // The signal: a tone sweeping from 300 Hz to 3400 Hz (the range of telephone speech) every two seconds.
        var total = seconds * Rate;
        var sent = new short[total];
        double phase = 0;
        for (var i = 0; i < total; i++)
        {
            var position = i % (2 * Rate) / (double)(2 * Rate);
            phase += 2 * Math.PI * (300 + 3100 * position) / Rate;
            sent[i] = (short)(Math.Sin(phase) * 10000);
        }

        var received = new List<short>(total + Rate);
        var arrivals = new List<(long Ms, int Samples)>();
        var reading = Task.Run(async () =>
        {
            while (await agent.StandardOutput.ReadLineAsync() is { } line)
            {
                byte[] piece;
                try { piece = Convert.FromBase64String(line.Trim()); } catch (FormatException) { continue; }
                for (var i = 0; i + 1 < piece.Length; i += 2) received.Add((short)(piece[i] | piece[i + 1] << 8));
                arrivals.Add((clock.ElapsedMilliseconds, received.Count));
            }
        });

        var input = agent.StandardInput.BaseStream;
        var frame = new byte[Rate / 50 * 2];
        for (var index = 0; index * (Rate / 50) < total; index++)
        {
            Buffer.BlockCopy(sent, index * (Rate / 50) * 2, frame, 0, frame.Length);
            await input.WriteAsync(System.Text.Encoding.ASCII.GetBytes(Convert.ToBase64String(frame) + "\n"));
            await input.FlushAsync();
            var due = (index + 1) * 20 - clock.ElapsedMilliseconds;
            if (due > 0) await Task.Delay((int)due);
        }
        await Task.Delay(1500);
        try { input.Close(); } catch (IOException) { }
        await Task.WhenAny(reading, Task.Delay(4000));
        if (!agent.HasExited) agent.Kill();

        Console.WriteLine($"sent {total} samples ({seconds} s); got back {received.Count} ({received.Count * 100.0 / total:0.00}%)");
        if (received.Count < Rate) { Console.WriteLine("too little came back to compare"); return; }

        // Exactness: after the two rate changes the samples should come back identical.
        var compare = Math.Min(total, received.Count);
        long different = 0; double noise = 0, signal = 0;
        for (var i = 0; i < compare; i++)
        {
            var d = received[i] - sent[i];
            if (d != 0) different++;
            noise += (double)d * d; signal += (double)sent[i] * sent[i];
        }
        Console.WriteLine($"samples that differ from what was sent: {different} of {compare}" + (noise > 0 ? $"; signal-to-noise {10 * Math.Log10(signal / noise):0.0} dB" : "; the return is bit-for-bit identical"));

        // Timing: how late each piece came back, compared with when its sound was sent.
        var late = arrivals.Select(a => a.Ms - a.Samples * 1000.0 / Rate).OrderBy(x => x).ToList();
        if (late.Count > 0)
            Console.WriteLine($"round trip laptop-phone-laptop: median {late[late.Count / 2]:0} ms, 95th percentile {late[(int)(0.95 * (late.Count - 1))]:0} ms, worst {late[^1]:0} ms over {late.Count} pieces");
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
