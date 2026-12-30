using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PhoneFusion.App;

/// <summary>
/// The few things PhoneFusion does to windows that are not its own: the engine's phone window and the
/// Windows Hello prompt.
/// </summary>
public static class EngineWindow
{
    private const uint WmKeyUp = 0x0101, WmSysKeyDown = 0x0104, WmSysKeyUp = 0x0105;
    private const int VkMenu = 0x12, VkO = 0x4F;

    /// <summary>
    /// Asks the engine to switch the phone's physical screen off, by posting its own shortcut (Alt+O) to
    /// its window. The engine has no other outside control; posting works without taking focus.
    /// Checked on a real phone: the engine answers "Device display turned off" each time.
    /// </summary>
    public static bool TurnPhoneScreenOff(int engineProcessId)
    {
        IntPtr window;
        try { using var process = Process.GetProcessById(engineProcessId); window = process.MainWindowHandle; }
        catch (ArgumentException) { return false; }
        if (window == IntPtr.Zero) return false;

        PostMessage(window, WmSysKeyDown, VkMenu, 0x20380001);
        PostMessage(window, WmSysKeyDown, VkO, 0x20180001);
        PostMessage(window, WmSysKeyUp, VkO, unchecked((nint)0xE0180001));
        PostMessage(window, WmKeyUp, VkMenu, unchecked((nint)0xC0380001));
        return true;
    }

    /// <summary>
    /// Windows shows the Hello prompt without giving it focus when the request comes from a tray
    /// program, so it opens behind the phone window. This waits for the prompt and brings it forward.
    /// </summary>
    public static async Task BringHelloPromptForwardAsync(CancellationToken token)
    {
        try
        {
            for (var i = 0; i < 40 && !token.IsCancellationRequested; i++)
            {
                var prompt = FindWindow("Credential Dialog Xaml Host", null);
                if (prompt != IntPtr.Zero)
                {
                    // A background process may only take the foreground after input of its own; a single
                    // Alt press and release is the documented way to earn that right.
                    keybd_event(VkMenu, 0, 0, 0);
                    keybd_event(VkMenu, 0, 2, 0);
                    SetForegroundWindow(prompt);
                    return;
                }
                await Task.Delay(100, token);
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>
    /// Times a touch injected on the phone until its effect is visible in the phone window. The phone must
    /// be showing the companion app's measuring screen, which flips black and white on every touch.
    /// Covers: command to the phone, one frame drawn, capture, encode, transfer, decode, display.
    /// The window is kept on top for the duration so nothing can cover the sampled pixel.
    /// </summary>
    public static string MeasureInjectedTouch(IntPtr window, int samples, Action<char, double, double> send, int gapMs = 250)
    {
        if (!GetClientRect(window, out var client)) return "tap latency: no window";
        var centre = new Point { X = client.Right / 2, Y = client.Bottom / 2 };
        ClientToScreen(window, ref centre);
        SetWindowPos(window, new IntPtr(-1), 0, 0, 0, 0, 0x0013); // topmost; no move, no size, no activate
        Thread.Sleep(300);
        var screen = GetDC(IntPtr.Zero);
        int Brightness() { var c = GetPixel(screen, centre.X, centre.Y); return (int)((c & 0xFF) + ((c >> 8) & 0xFF) + ((c >> 16) & 0xFF)) / 3; }
        var results = new List<double>();
        var missed = 0;
        try
        {
            for (var i = 0; i < samples + 2; i++)
            {
                var before = Brightness();
                var watch = Stopwatch.StartNew();
                send('D', 0.5, 0.5);
                double? seen = null;
                while (watch.ElapsedMilliseconds < 1500)
                    if (Math.Abs(Brightness() - before) > 90) { seen = watch.Elapsed.TotalMilliseconds; break; }
                send('U', 0.5, 0.5);
                if (i >= 2) { if (seen is { } ms) results.Add(ms); else missed++; }
                Thread.Sleep(gapMs + Random.Shared.Next(200));
            }
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screen);
            SetWindowPos(window, new IntPtr(-2), 0, 0, 0, 0, 0x0013); // back to an ordinary window
        }
        if (results.Count == 0) return $"tap latency: no change seen in {samples} tries (is the measuring screen showing?)";
        results.Sort();
        return $"tap latency (injected touch to visible change): median {results[results.Count / 2]:0} ms, p95 {results[(int)(0.95 * (results.Count - 1))]:0} ms, " +
               $"min {results[0]:0}, max {results[^1]:0}, n={results.Count}{(missed > 0 ? $", missed {missed}" : "")}";
    }

    /// <summary>Whether a point in screen pixels lies inside the window's picture area.</summary>
    public static bool IsInsideClient(IntPtr window, int screenX, int screenY)
    {
        var point = new Point { X = screenX, Y = screenY };
        return ScreenToClient(window, ref point) && GetClientRect(window, out var client)
            && point.X >= 0 && point.Y >= 0 && point.X < client.Right && point.Y < client.Bottom;
    }

    /// <summary>Centre of the window's picture area, in screen pixels.</summary>
    public static (int X, int Y) Centre(IntPtr window)
    {
        GetClientRect(window, out var client);
        var point = new Point { X = client.Right / 2, Y = client.Bottom / 2 };
        ClientToScreen(window, ref point);
        return (point.X, point.Y);
    }

    /// <summary>Whether the mouse pointer is currently over a window of the given process.</summary>
    public static bool PointerIsOver(int processId)
    {
        if (!GetCursorPos(out var at)) return false;
        var window = WindowFromPoint(at);
        if (window == IntPtr.Zero) return false;
        GetWindowThreadProcessId(window, out var owner);
        return owner == (uint)processId;
    }

    [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);

    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? className, string? title);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);
}
