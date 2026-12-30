using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace PhoneFusion.App;

/// <summary>
/// Turns two-finger touchpad movement over the phone window into a finger drag on the phone.
///
/// The engine forwards touchpad movement as mouse-wheel scroll events. Apps do not treat a scroll
/// event like a finger: the home screen jumped two pages for one swipe and short-video feeds stopped
/// between two videos, because their page snapping is driven by touch gestures. (A press-and-drag with
/// the button held behaved perfectly, because that already is a finger drag.) Here the two-finger
/// movement is sent to the phone as finger down, moves and lift, through the touch injector running on
/// the phone. The phone then applies its own rules: one page per swipe, snapping to a whole item, a
/// fling when the fingers leave quickly.
///
/// What this class deliberately does not do, both learned by testing:
///   - post mouse messages to the engine's window (honoured only some of the time);
///   - move the real pointer or press the real mouse button (an automated test of that deadlocked
///     inside Windows' input system and left processes that could not be ended).
/// It only reads where the pointer is and how big the window is. The hook decides and queues; a thread
/// of its own does the sending.
///
/// Notched mouse wheels (movement in whole steps of 120) are left alone; they keep scrolling as before.
/// </summary>
public sealed class TouchpadSwipe : IDisposable
{
    // No movement for this long means the fingers have left the touchpad (and Windows has finished its
    // own gliding): lift the virtual finger.
    private const int LiftAfterMs = 55;
    private const double Edge = 0.03; // keep the finger this far inside the screen

    private readonly record struct Wheel(IntPtr Window, int X, int Y, int Delta, bool Horizontal);

    private readonly Func<(int Width, int Height)?> _phoneScreen;
    private readonly Action<char, double, double> _send;
    private readonly BlockingCollection<Wheel> _queue = new();
    private volatile bool _engaged; // a gesture is in progress: consume every wheel event until it ends

    private IntPtr _window;
    private bool _active, _horizontal;
    private double _x, _y;          // the virtual finger, as fractions of the phone's screen
    private double _pixelsWide, _pixelsHigh; // size of the phone picture inside the window

    /// <summary>Window pixels the virtual finger moves per unit of touchpad movement.</summary>
    public double Sensitivity { get; set; } = 0.6;

    /// <summary>Gestures completed, for the log.</summary>
    public int Gestures { get; private set; }

    /// <param name="phoneScreen">The phone's screen size, or null while the touch injector is not ready.</param>
    /// <param name="send">Sends finger down ('D'), moved ('M') or lifted ('U') at a point in screen fractions.</param>
    public TouchpadSwipe(Func<(int Width, int Height)?> phoneScreen, Action<char, double, double> send)
    {
        _phoneScreen = phoneScreen;
        _send = send;
        new Thread(Work) { IsBackground = true, Name = "touchpad-swipe", Priority = ThreadPriority.AboveNormal }.Start();
    }

    /// <summary>
    /// Called from the mouse hook. Decides at once whether the event is touchpad movement to be turned
    /// into a drag (returns true: the engine must not see it) and queues it.
    /// </summary>
    public bool OnWheel(IntPtr window, (int X, int Y) screenPoint, int delta, bool horizontal)
    {
        if (_phoneScreen() is null) return false; // injector not running: leave ordinary scrolling alone
        if (delta == 0) return _engaged;
        // A mouse wheel moves in whole notches; a precision touchpad sends fine-grained values.
        if (!_engaged && delta % 120 == 0) return false;
        _engaged = true;
        _queue.Add(new Wheel(window, screenPoint.X, screenPoint.Y, delta, horizontal));
        return true;
    }

    private void Work()
    {
        while (!_queue.IsCompleted)
        {
            try
            {
                if (_queue.TryTake(out var wheel, _active ? LiftAfterMs : Timeout.Infinite)) Apply(wheel);
                else End(); // the touchpad went quiet: lift the finger
            }
            catch (InvalidOperationException) { break; } // the queue was completed
        }
        End();
    }

    private void Apply(Wheel wheel)
    {
        if (!_active || wheel.Window != _window)
        {
            if (_active) End();
            if (_phoneScreen() is not { } phone || !GetClientRect(wheel.Window, out var client) || client.Right < 40 || client.Bottom < 40)
            {
                _engaged = false;
                return;
            }
            // The engine keeps the phone's proportions, so the picture may have bars beside it.
            var scale = Math.Min((double)client.Right / phone.Width, (double)client.Bottom / phone.Height);
            _pixelsWide = phone.Width * scale;
            _pixelsHigh = phone.Height * scale;
            var point = new Point { X = wheel.X, Y = wheel.Y };
            ScreenToClient(wheel.Window, ref point);
            var pointerX = (point.X - (client.Right - _pixelsWide) / 2) / _pixelsWide;
            var pointerY = (point.Y - (client.Bottom - _pixelsHigh) / 2) / _pixelsHigh;

            _window = wheel.Window;
            _horizontal = wheel.Horizontal;
            // The finger starts in the middle along the direction of travel, so it has the most room,
            // and where the pointer is on the other axis, so the swipe lands on what it is over.
            _x = _horizontal ? 0.5 : Math.Clamp(pointerX, Edge, 1 - Edge);
            _y = _horizontal ? Math.Clamp(pointerY, Edge, 1 - Edge) : 0.5;
            _send('D', _x, _y);
            _active = true;
            _engaged = true;
        }
        else if (wheel.Horizontal != _horizontal) return; // one direction per gesture; stray sideways drift is dropped

        // Same direction as a finger on a touch screen: moving the fingers up moves the content up.
        if (_horizontal) _x -= wheel.Delta * Sensitivity / _pixelsWide;
        else _y += wheel.Delta * Sensitivity / _pixelsHigh;

        if (_horizontal)
        {
            // A sideways swipe never travels further than the screen: one swipe, one page.
            _x = Math.Clamp(_x, Edge, 1 - Edge);
        }
        else if (_y < Edge || _y > 1 - Edge)
        {
            // A long vertical scroll ran out of screen. Lift and press again in the middle, as a thumb does.
            var overshoot = _y < Edge ? _y - Edge : _y - (1 - Edge);
            _y = Math.Clamp(_y, Edge, 1 - Edge);
            _send('M', _x, _y);
            _send('U', _x, _y);
            _y = 0.5;
            _send('D', _x, _y);
            _y = Math.Clamp(_y + overshoot, Edge, 1 - Edge);
        }
        _send('M', _x, _y);
    }

    private void End()
    {
        if (_active)
        {
            _send('U', _x, _y);
            _active = false;
            Gestures++;
        }
        _engaged = false;
    }

    /// <summary>
    /// Feeds the movement a touchpad would produce for one two-finger swipe, as if the pointer were at
    /// the centre of the window. For testing without a person at the touchpad; it generates no Windows input.
    /// </summary>
    public void Simulate(IntPtr window, string direction, int total = 500, int durationMs = 350)
    {
        if (!GetClientRect(window, out var client)) return;
        var centre = new Point { X = client.Right / 2, Y = client.Bottom / 2 };
        ClientToScreen(window, ref centre);
        var horizontal = direction is "left" or "right";
        // Windows' signs: a finger moving left reports as scrolling right (positive); a finger moving up as scrolling down (negative).
        var sign = direction is "left" or "down" ? 1 : -1;
        const int steps = 24;
        var weights = Enumerable.Range(0, steps).Select(i => Math.Pow(0.86, i)).ToArray(); // fast at first, tailing off
        var scale = total / weights.Sum();
        foreach (var weight in weights)
        {
            var delta = Math.Max(1, (int)Math.Round(weight * scale)) * sign;
            if (delta % 120 == 0) delta += sign;
            OnWheel(window, (centre.X, centre.Y), delta, horizontal);
            Thread.Sleep(durationMs / steps);
        }
    }

    public void Dispose() => _queue.CompleteAdding();

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
}
