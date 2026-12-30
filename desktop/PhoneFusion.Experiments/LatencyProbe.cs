using System.Diagnostics;
using System.Runtime.InteropServices;

/// <summary>
/// Software measurement of the mirror's round-trip delay (a companion to experiment E1).
///
/// The phone shows the companion app's LatencyActivity, which flips the whole screen between black and
/// white the instant a touch goes down. This program sends a touch to the mirror window and polls one
/// pixel of the laptop's screen until it sees the flip. The time between is:
///   touch into the engine -> phone -> one frame drawn -> capture -> encode -> USB or Wi-Fi -> decode
///   -> render -> Windows compositor.
/// Not included: the mouse or touchpad hardware, and the laptop panel's own refresh. The compositor
/// updates 60 times a second, so single readings are quantised to about 17 ms.
///
/// Usage: latency &lt;window title&gt; [samples] [label]
/// </summary>
internal static class LatencyProbe
{
    public static void Run(string title, int samples, string label)
    {
        SetProcessDPIAware();
        // The engine's windows have this class; asking for it avoids matching another window with the same title.
        var window = FindWindow("SDL_app", title);
        if (window == IntPtr.Zero) window = FindWindow(null, title);
        if (window == IntPtr.Zero) { Console.WriteLine($"window '{title}' not found"); return; }
        SetForegroundWindow(window);
        Thread.Sleep(400);
        GetClientRect(window, out var client);
        var centre = new Point { X = client.Right / 2, Y = client.Bottom / 2 };
        var onScreen = centre;
        ClientToScreen(window, ref onScreen);
        var lParam = (nint)((centre.Y << 16) | (centre.X & 0xFFFF));
        var screen = GetDC(IntPtr.Zero);

        int Brightness()
        {
            var c = GetPixel(screen, onScreen.X, onScreen.Y);
            return (int)((c & 0xFF) + ((c >> 8) & 0xFF) + ((c >> 16) & 0xFF)) / 3;
        }

        var results = new List<double>();
        var missed = 0;
        for (var i = 0; i < samples + 2; i++)
        {
            // A genuine system mouse press at the window's centre. Messages posted straight to the engine's
            // window were tried first and were honoured only some of the time; real input always is, and
            // it is also the path a person's click takes.
            SetCursorPos(onScreen.X, onScreen.Y);
            Thread.Sleep(40);
            var before = Brightness();
            var watch = Stopwatch.StartNew();
            mouse_event(0x0002, 0, 0, 0, 0); // left button down = touch down
            double? seen = null;
            while (watch.ElapsedMilliseconds < 1500)
            {
                if (Math.Abs(Brightness() - before) > 90) { seen = watch.Elapsed.TotalMilliseconds; break; }
            }
            mouse_event(0x0004, 0, 0, 0, 0);
            if (i >= 2) { if (seen is { } ms) results.Add(ms); else missed++; } // the first two warm things up
            Thread.Sleep(250 + Random.Shared.Next(200)); // not in step with the frame clock
        }
        ReleaseDC(IntPtr.Zero, screen);

        if (results.Count == 0) { Console.WriteLine($"{label}: no flips seen. Is the measuring screen showing in the window, unobstructed?"); return; }
        results.Sort();
        double Percentile(double p) => results[(int)Math.Min(results.Count - 1, Math.Round(p * (results.Count - 1)))];
        Console.WriteLine($"{label,-34} median {Percentile(0.5),5:0} ms   p95 {Percentile(0.95),5:0}   min {results[0],5:0}   max {results[^1],5:0}   n={results.Count}{(missed > 0 ? $"  missed {missed}" : "")}");

        var directory = AppContext.BaseDirectory;
        for (var d = new DirectoryInfo(directory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "experiments")) && Directory.Exists(Path.Combine(d.FullName, "desktop")))
            { directory = Directory.CreateDirectory(Path.Combine(d.FullName, "experiments", "e1")).FullName; break; }
        var csv = Path.Combine(directory, "software_round_trip.csv");
        if (!File.Exists(csv)) File.WriteAllText(csv, "when,label,sample_ms\n");
        File.AppendAllLines(csv, results.Select(r => FormattableString.Invariant($"{DateTime.Now:yyyy-MM-dd HH:mm:ss},{label},{r:0.0}")));
    }

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? className, string title);
    [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, nuint extra);
}
