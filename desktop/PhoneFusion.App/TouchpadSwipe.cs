using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace PhoneFusion.App;

/// <summary>
/// Turns two-finger touchpad movement over the phone window into a finger drag on the phone.
///
/// The engine forwards touchpad movement as mouse-wheel scroll events. Apps do not treat a scroll
/// event like a finger: the home screen jumped two pages for one swipe and short-video feeds stopped
/// between two videos, because their page snapping is driven by touch gestures. Here the same movement
/// becomes a press, a drag and a release of the real pointer over the window, which the engine sends
/// on as a touch. The phone then applies its own rules: one page per swipe, snapping to a whole item,
/// a fling when the fingers leave quickly. The pointer is put back where it was when the gesture ends.
///
/// Two lessons are built in, both found by testing:
///   - Real system input is used. Mouse messages posted straight to the engine's window were honoured
///     only some of the time.
///   - Input is never generated inside the mouse hook. Moving the pointer there makes Windows call the
///     same hook again and wait for the thread that is already busy in it. The hook only decides and
///     queues; a thread of its own does the moving.
///
/// Notched mouse wheels (movement in whole steps of 120) are left alone; they keep scrolling as before.
/// </summary>
public sealed class TouchpadSwipe : IDisposable
{
    private const uint LeftDown = 0x0002, LeftUp = 0x0004;
    private const int Margin = 8;
    // No movement for this long means the fingers have left the touchpad (and Windows has finished its
    // own gliding): lift the virtual finger.
    private const int LiftAfterMs = 55;

    private readonly record struct Wheel(IntPtr Window, int X, int Y, int Delta, bool Horizontal);

    private readonly BlockingCollection<Wheel> _queue = new();
    private readonly Thread _worker;
    private volatile bool _engaged; // a gesture is in progress: consume every wheel event until it ends

    private IntPtr _window;
    private bool _active, _horizontal;
    private double _x, _y;                 // the virtual finger, in screen coordinates
    private Rect _area;                    // the window's client area, in screen coordinates
    private Point _pointerBefore;

    /// <summary>Screen pixels the virtual finger moves per unit of touchpad movement.</summary>
    public double Sensitivity { get; set; } = 0.5;

    /// <summary>Gestures completed, for the log.</summary>
    public int Gestures { get; private set; }

    public TouchpadSwipe()
    {
        _worker = new Thread(Work) { IsBackground = true, Name = "touchpad-swipe", Priority = ThreadPriority.AboveNormal };
        _worker.Start();
    }

    /// <summary>
    /// Called from the mouse hook. Decides at once whether the event is touchpad movement to be turned
    /// into a drag (returns true: the engine must not see it) and queues it; does no input itself.
    /// </summary>
    public bool OnWheel(IntPtr window, (int X, int Y) screenPoint, int delta, bool horizontal)
    {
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
            if (!GetClientRect(wheel.Window, out var client) || client.Right < 40 || client.Bottom < 40) { _engaged = false; return; }
            var origin = new Point();
            ClientToScreen(wheel.Window, ref origin);
            _area = new Rect { Left = origin.X + Margin, Top = origin.Y + Margin, Right = origin.X + client.Right - Margin, Bottom = origin.Y + client.Bottom - Margin };
            _window = wheel.Window;
            _horizontal = wheel.Horizontal;
            GetCursorPos(out _pointerBefore);
            // The finger starts in the middle along the direction of travel, so it has the most room,
            // and where the pointer is on the other axis, so the swipe lands on what it is over.
            _x = _horizontal ? (_area.Left + _area.Right) / 2.0 : Math.Clamp(wheel.X, _area.Left, _area.Right);
            _y = _horizontal ? Math.Clamp(wheel.Y, _area.Top, _area.Bottom) : (_area.Top + _area.Bottom) / 2.0;
            Move();
            mouse_event(LeftDown, 0, 0, 0, 0);
            _active = true;
            _engaged = true;
        }
        else if (wheel.Horizontal != _horizontal) return; // one direction per gesture; stray sideways drift is dropped

        // Same direction as a finger on a touch screen: moving the fingers up moves the content up.
        if (_horizontal) _x -= wheel.Delta * Sensitivity; else _y += wheel.Delta * Sensitivity;

        if (_horizontal)
        {
            // A sideways swipe never travels further than the window: one swipe, one page.
            _x = Math.Clamp(_x, _area.Left, _area.Right);
        }
        else if (_y < _area.Top || _y > _area.Bottom)
        {
            // A long vertical scroll ran out of screen. Lift and press again in the middle, as a thumb does.
            var overshoot = _y < _area.Top ? _y - _area.Top : _y - _area.Bottom;
            _y = Math.Clamp(_y, _area.Top, _area.Bottom);
            Move();
            mouse_event(LeftUp, 0, 0, 0, 0);
            _y = (_area.Top + _area.Bottom) / 2.0;
            Move();
            mouse_event(LeftDown, 0, 0, 0, 0);
            _y = Math.Clamp(_y + overshoot, _area.Top, _area.Bottom);
        }
        Move();
    }

    private void Move() => SetCursorPos((int)Math.Round(_x), (int)Math.Round(_y));

    private void End()
    {
        if (_active)
        {
            mouse_event(LeftUp, 0, 0, 0, 0);
            SetCursorPos(_pointerBefore.X, _pointerBefore.Y); // give the pointer back where the user left it
            _active = false;
            Gestures++;
        }
        _engaged = false;
    }

    public void Dispose() => _queue.CompleteAdding();

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, nuint extra);
}
