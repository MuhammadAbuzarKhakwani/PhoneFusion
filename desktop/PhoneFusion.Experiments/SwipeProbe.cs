using System.Runtime.InteropServices;

/// <summary>
/// Produces the wheel events a precision touchpad sends for a two-finger swipe, with the pointer over
/// the phone window, so the app's swipe handling can be tested without a person at the touchpad.
/// Usage: swipe &lt;window title&gt; &lt;left|right|up|down&gt; [total movement] [duration ms]
/// </summary>
internal static class SwipeProbe
{
    public static void Run(string title, string direction, int total, int durationMs)
    {
        SetProcessDPIAware();
        var window = FindWindow("SDL_app", title);
        if (window == IntPtr.Zero) { Console.WriteLine($"window '{title}' not found"); return; }
        GetClientRect(window, out var client);
        var centre = new Point { X = client.Right / 2, Y = client.Bottom / 2 };
        ClientToScreen(window, ref centre);
        SetCursorPos(centre.X, centre.Y);
        Thread.Sleep(150);

        var horizontal = direction is "left" or "right";
        // Wheel sign conventions: positive vertical = scroll up; positive horizontal = scroll right.
        // A finger moving left on a touch screen shows what is to the right, which Windows reports as scrolling right.
        var sign = direction is "left" or "down" ? 1 : -1;
        if (!horizontal) sign = direction == "up" ? -1 : 1;
        const int steps = 24;
        // A touchpad's values start large and tail off as the fingers slow and Windows glides on.
        var weights = Enumerable.Range(0, steps).Select(i => Math.Pow(0.86, i)).ToArray();
        var scale = total / weights.Sum();
        foreach (var weight in weights)
        {
            var delta = (int)Math.Round(weight * scale) * sign;
            if (delta == 0) delta = sign;
            if (delta % 120 == 0) delta += sign; // never look like a notched wheel
            mouse_event(horizontal ? 0x1000u : 0x0800u, 0, 0, unchecked((uint)delta), 0);
            Thread.Sleep(durationMs / steps);
        }
        Thread.Sleep(400);
        Console.WriteLine($"sent a two-finger swipe {direction}: total {total} over {durationMs} ms");
    }

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? className, string title);
    [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, nuint extra);
}
