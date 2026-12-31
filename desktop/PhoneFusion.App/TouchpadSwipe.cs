using System.Collections.Concurrent;
using System.Diagnostics;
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
    // What the touchpad on the development laptop (Synaptics) really sends for one two-finger flick,
    // recorded by this class's own trace:
    //   1. while the fingers are on the pad: an event every 7 ms, for as little as 35-60 ms;
    //   2. a pause of 20-45 ms;
    //   3. then Windows "glides" on its own: an event every 16 ms, shrinking smoothly, for up to 0.8 s,
    //      adding up to five or ten times the movement of the fingers themselves.
    // The first version treated all of it as finger movement. The virtual finger was therefore dragged
    // for most of a second, over several screen heights, pressing again each time it ran out of screen:
    // slow to settle, pages skipped, nothing like a phone. Now the finger is lifted as soon as the real
    // fingers leave (step 2), the phone does its own fling from the finger's speed, and the glide
    // (step 3) is swallowed.
    private const double ContactGapMs = 10;   // events closer together than this come from fingers on the pad
    private const int FastLiftMs = 20;        // silence that ends a fast stroke (before the glide starts)
    private const int SlowLiftMs = 60;        // silence that ends a slow, careful scroll
    private const int GlideOverMs = 150;      // silence that ends the glide
    private const double FlickSpeed = 5;      // touchpad units per ms: at or above this, Windows will glide
    // The driver exaggerates fast movement (a flick reports 30-50 units per ms, a careful scroll 2-5).
    // Above the knee only a fifth of the extra speed is kept, so a flick is a brisk fling, not a wild one.
    // Gentle movement is passed on in full, so a slow, short swipe still carries the finger far enough
    // to pull down the notifications or open the app drawer (at first it moved only 4-8% of the screen
    // and nothing happened, because the glide that used to carry it is now ignored).
    private const double KneeSpeed = 3.5;
    private const double AboveKnee = 0.06;
    // The finger stays inside the screen. Android keeps the edges for its own gestures: a finger resting
    // at the bottom edge opened the assistant, and one starting there opened recent apps.
    private const double Edge = 0.10;
    private const double MinTravel = 0.03;   // of the screen; less than this is not a swipe
    private const int MinUnits = 12;          // touchpad movement below this is not worth a touch at all
    private const double StartOffset = 0.22;  // the finger starts this far from the middle, away from its direction

    private readonly record struct Wheel(IntPtr Window, int X, int Y, int Delta, bool Horizontal, long At);
    private enum Phase { Idle, Deciding, Dragging, Gliding }

    // Two fingers never move in a perfectly straight line. The direction is taken from the first few
    // events together, not from the very first one: a sideways swipe that happened to begin with a
    // trace of vertical movement used to become a vertical swipe, and on the home screen that opened
    // the app drawer or pulled down the notifications.
    private const int DecideEvents = 3;
    private const int DecideUnits = 150;
    private const int DecideMs = 16;
    private readonly List<Wheel> _deciding = [];

    private readonly Func<(int Width, int Height)?> _phoneScreen;
    private readonly Action<char, double, double, double> _send;
    private double _nowMs, _downMs; // time within the stroke of the event being handled, and of the latest press

    /// <summary>
    /// Sends one touch command with the moment it belongs to, counted from the press. The moment is when
    /// the touchpad reported the movement, not when the command is written: the first write after a
    /// pause was seen to take 30 ms, which squeezed a whole flick into a few milliseconds on the phone.
    /// </summary>
    private void Emit(char action)
    {
        if (action == 'D') _downMs = _nowMs;
        _send(action, _x, _y, _nowMs - _downMs);
    }
    private readonly BlockingCollection<Wheel> _queue = new();
    private volatile bool _engaged; // a gesture or its glide is in progress: keep every wheel event from the engine

    private Phase _phase;
    private IntPtr _window;
    private bool _horizontal;
    private int _sign;              // direction of the current gesture, in wheel terms
    private double _x, _y;          // the virtual finger, as fractions of the phone's screen
    private long _lastAt;           // when the latest event was seen by the hook
    private double _glideLevel = double.MaxValue; // size of the latest glide event
    private Wheel? _late;           // a late event after slow movement, not yet known to be fingers or glide
    private int _oldGlideSign, _oldGlideDropped; // the previous stroke's glide, still arriving during this one
    private bool _oldGlideAxis;
    private double _oldGlideLevel;
    private Wheel? _held;           // an event seen during the glide that may be the first of a new stroke
    private readonly Queue<(double Ms, double Units)> _recent = new(); // the last few moves, for speed

    /// <summary>
    /// How far the virtual finger travels, as a fraction of the phone's screen, per 1000 units of touchpad
    /// movement (after fast movement has been toned down). A fraction of the screen, not window pixels, so
    /// resizing the window changes nothing. At 0.8 slow movement scrolls about as far as the same movement
    /// scrolls a web page on the laptop, and a flick carries the finger a quarter of the screen before it lifts.
    /// </summary>
    public double Sensitivity { get; set; } = 1.0;

    /// <summary>Events the hook thread has queued and the worker has not taken yet. Read-only, for the live view.</summary>
    public int QueueDepth => _queue.Count;

    /// <summary>Gestures completed, for the log.</summary>
    public int Gestures { get; private set; }

    /// <summary>
    /// Receives one line per finished gesture describing exactly what the touchpad sent and what was done
    /// with it. This is how the real behaviour of a particular touchpad driver is learnt, not assumed.
    /// </summary>
    public Action<string>? Trace { get; set; }

    private readonly List<(double Ms, int Delta)> _events = [];
    private long _startAt;
    private int _contactEvents, _regrips;
    private double _liftMs, _travel, _liftSpeed, _sendMs, _queueMs;
    private bool _fastLift;
    private int _otherAxis;

    /// <param name="phoneScreen">The phone's screen size, or null while the touch injector is not ready.</param>
    /// <param name="send">Sends finger down ('D'), moved ('M'), lifted ('U') or withdrawn ('C') at a point in screen fractions, with the milliseconds since the press.</param>
    public TouchpadSwipe(Func<(int Width, int Height)?> phoneScreen, Action<char, double, double, double> send)
    {
        _phoneScreen = phoneScreen;
        _send = send;
        timeBeginPeriod(1); // waits of 20 ms must really be 20 ms, not the default 15.6 ms steps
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
        _queue.Add(new Wheel(window, screenPoint.X, screenPoint.Y, delta, horizontal, Stopwatch.GetTimestamp()));
        return true;
    }

    private static double Ms(long from, long to) => (to - from) * 1000.0 / Stopwatch.Frequency;

    private void Work()
    {
        while (!_queue.IsCompleted)
        {
            try
            {
                int wait;
                if (_phase == Phase.Idle) wait = Timeout.Infinite;
                else
                {
                    var limit = _phase == Phase.Deciding ? DecideMs : _phase == Phase.Gliding ? GlideOverMs : RecentSpeed() >= FlickSpeed ? FastLiftMs : SlowLiftMs;
                    wait = Math.Max(0, (int)Math.Ceiling(limit - Ms(_lastAt, Stopwatch.GetTimestamp())));
                }
                if (_queue.TryTake(out var wheel, wait)) Apply(wheel);
                else if (_phase == Phase.Deciding) Decide();
                else if (_phase == Phase.Dragging) Lift();
                else Finish(); // the glide has died away
            }
            catch (InvalidOperationException) { break; } // the queue was completed
        }
        if (_phase == Phase.Dragging) Lift();
        Finish();
    }
    // (Finish also covers a stroke that was still being decided.)

    /// <summary>Speed of the fingers over the last few moves, in raw touchpad units per millisecond.</summary>
    private double RecentSpeed()
    {
        if (_recent.Count == 0) return 0;
        return _recent.Sum(r => r.Units) / Math.Max(1, _recent.Sum(r => r.Ms));
    }

    private void Apply(Wheel wheel)
    {
        var started = Stopwatch.GetTimestamp();
        _queueMs = Math.Max(_queueMs, Ms(wheel.At, started));
        // After a quick change of direction, the glide of the previous stroke is still arriving while the
        // fingers are already moving the other way. It is recognised by its direction and its steadily
        // shrinking size, and left out.
        if (_phase is Phase.Deciding or Phase.Dragging && _oldGlideSign != 0 && wheel.Horizontal == _oldGlideAxis
            && Math.Sign(wheel.Delta) == _oldGlideSign && Math.Abs(wheel.Delta) <= _oldGlideLevel * 1.1 + 5)
        {
            _oldGlideLevel = Math.Abs(wheel.Delta);
            _oldGlideDropped++;
            return;
        }
        var gap = Ms(_lastAt, wheel.At);
        _lastAt = wheel.At;

        if (_phase == Phase.Gliding)
        {
            _events.Add((Ms(_startAt, wheel.At), wheel.Delta));
            // The glide comes every 16 ms in the direction of the stroke. Fingers back on the pad show up
            // as events 7 ms apart, or as movement the other way, or along the other axis.
            // A new stroke is also clearly bigger than the dying glide, which rules out two glide events
            // that merely arrived close together.
            var size = Math.Abs(wheel.Delta);
            var bigger = size > _glideLevel * 1.5 + 20;
            var fingers = wheel.Horizontal != _horizontal ? size >= 30
                        : Math.Sign(wheel.Delta) != _sign ? size >= 30
                        : gap < ContactGapMs && bigger;
            if (!fingers) { if (wheel.Horizontal == _horizontal) _glideLevel = size; _held = wheel; return; }
            if (wheel.Horizontal == _horizontal && Math.Sign(wheel.Delta) != _sign && _glideLevel < double.MaxValue)
            {
                _oldGlideSign = _sign; _oldGlideAxis = _horizontal; _oldGlideLevel = _glideLevel;
            }
            else _oldGlideSign = 0;
            var first = _held is { } held && gap < ContactGapMs && held.Horizontal == wheel.Horizontal && Math.Sign(held.Delta) == Math.Sign(wheel.Delta) ? held.Delta : 0;
            Finish();
            _deciding.Clear();
            if (first != 0) _deciding.Add(wheel with { Delta = first });
            _deciding.Add(wheel);
            _phase = Phase.Deciding;
            _engaged = true;
            if (Enough()) Decide();
        }
        else if (_phase == Phase.Deciding && wheel.Window == _deciding[0].Window)
        {
            _deciding.Add(wheel);
            if (Enough()) Decide();
        }
        else if (_phase is Phase.Idle or Phase.Deciding || wheel.Window != _window)
        {
            if (_phase == Phase.Dragging) { Lift(); Finish(); }
            if (_phase == Phase.Idle) _oldGlideSign = 0; // any earlier glide has long died away
            _deciding.Clear();
            _deciding.Add(wheel);
            _phase = Phase.Deciding;
            _engaged = true;
        }
        else
        {
            _events.Add((Ms(_startAt, wheel.At), wheel.Delta));
            _nowMs = Math.Max(_nowMs, Ms(_startAt, wheel.At));
            // Fingers on the pad report every 7 ms, however slowly they move. An event that comes later
            // than that is either the fingers moving again after a rest, or the start of Windows' glide
            // (which then arrives every 16 ms and would never leave a silence). After fast movement it
            // is the glide. After slow movement the event is kept back: a second late one settles it.
            if (wheel.Horizontal == _horizontal && gap >= ContactGapMs + 2 && Math.Sign(wheel.Delta) == _sign)
            {
                // One late event proves nothing: a busy laptop can deliver a finger event late. (A single
                // late event once ended a stroke early, and the rest of it then turned a second page.)
                if (_late is not null) { _late = null; Lift(glide: true); _held = wheel; }
                else _late = wheel;
            }
            else if (wheel.Horizontal == _horizontal)
            {
                if (_late is { } late) { _late = null; Move(late.Delta, 16); }
                Move(wheel.Delta, gap);
            }
            else { _otherAxis += Math.Abs(wheel.Delta); _events[^1] = (_events[^1].Ms, 0); } // stray movement along the other axis is dropped
        }
        _sendMs = Math.Max(_sendMs, Ms(started, Stopwatch.GetTimestamp()));
    }

    private bool Enough() => _deciding.Count >= DecideEvents || _deciding.Sum(w => Math.Abs(w.Delta)) >= DecideUnits;

    /// <summary>Chooses the direction of the stroke from its first events and puts the finger down.</summary>
    private void Decide()
    {
        var sideways = Math.Abs(_deciding.Where(w => w.Horizontal).Sum(w => w.Delta));
        var vertical = Math.Abs(_deciding.Where(w => !w.Horizontal).Sum(w => w.Delta));
        var horizontal = sideways > vertical;
        var sum = _deciding.Where(w => w.Horizontal == horizontal).Sum(w => w.Delta);
        var first = _deciding[0];
        var all = _deciding.ToList();
        _deciding.Clear();
        if (Math.Abs(sum) < MinUnits) { _phase = Phase.Idle; _engaged = false; return; }
        Begin(first with { Horizontal = horizontal, Delta = sum });
        if (_phase != Phase.Dragging) return;
        _events.Clear();
        foreach (var w in all) _events.Add((Ms(_startAt, w.At), w.Horizontal == horizontal ? w.Delta : 0));
        _otherAxis = all.Where(w => w.Horizontal != horizontal).Sum(w => Math.Abs(w.Delta));
        // The first events carry movement saved up while Windows recognised the gesture.
        _nowMs = Math.Max(1, Ms(_startAt, all[^1].At));
        Move(sum, 20, holdBack: true);
    }

    private void Begin(Wheel wheel)
    {
        if (_phoneScreen() is not { } phone || !GetClientRect(wheel.Window, out var client) || client.Right < 40 || client.Bottom < 40)
        {
            _phase = Phase.Idle;
            _engaged = false;
            return;
        }
        // The engine keeps the phone's proportions, so the picture may have bars beside it.
        var scale = Math.Min((double)client.Right / phone.Width, (double)client.Bottom / phone.Height);
        double wide = phone.Width * scale, high = phone.Height * scale;
        var point = new Point { X = wheel.X, Y = wheel.Y };
        ScreenToClient(wheel.Window, ref point);
        var pointerX = (point.X - (client.Right - wide) / 2) / wide;
        var pointerY = (point.Y - (client.Bottom - high) / 2) / high;

        _window = wheel.Window;
        _horizontal = wheel.Horizontal;
        _sign = Math.Sign(wheel.Delta);
        // Along the direction of travel the finger starts a little behind the middle, so it has room; on
        // the other axis it sits where the pointer is, so the swipe lands on what the pointer is over.
        // Windows' signs: fingers moving left report positive, fingers moving up report negative.
        _x = _horizontal ? 0.5 + _sign * StartOffset : Math.Clamp(pointerX, Edge, 1 - Edge);
        _y = _horizontal ? Math.Clamp(pointerY, Edge, 1 - Edge) : 0.5 - _sign * StartOffset;
        _events.Clear(); _recent.Clear(); _held = null;
        _startAt = wheel.At;
        _nowMs = 0;
        _events.Add((0, wheel.Delta));
        _contactEvents = 0; _regrips = 0; _travel = 0; _carry = 0; _sendMs = 0; _liftMs = 0; _liftSpeed = 0;
        Emit('D');
        _phase = Phase.Dragging;
        _engaged = true;
    }

    // The first events of a stroke carry movement saved up while Windows recognised the gesture. Applied
    // at once, it makes the finger leap in the instant after the press. Tested on the phone: the home
    // screen then ignores the flick completely, while the same flick with that movement spread over the
    // following touch points turns the page. So it is held back and released a little with each move.
    private const double CarryPerMove = 0.015; // of the screen
    private double _carry;

    private void Move(int delta, double gapMs, bool holdBack = false)
    {
        _contactEvents++;
        var ms = Math.Clamp(gapMs, 5, 20);
        _recent.Enqueue((ms, Math.Abs(delta)));
        while (_recent.Count > 4) _recent.Dequeue();

        var speed = Math.Abs(delta) / ms;
        if (speed > KneeSpeed) speed = KneeSpeed + (speed - KneeSpeed) * AboveKnee;
        var step = Math.Sign(delta) * speed * ms * Sensitivity / 1000.0;
        if (holdBack) { _carry += step; return; }
        if (_carry != 0)
        {
            var release = Math.Sign(_carry) * Math.Min(Math.Abs(_carry), CarryPerMove);
            _carry -= release;
            step += release;
        }
        _travel += Math.Abs(step);
        _liftSpeed = Math.Abs(step) / ms * 1000; // screens per second, for the log

        // Same direction as a finger on a touch screen: moving the fingers up moves the content up.
        if (_horizontal)
        {
            // A sideways swipe never travels further than the screen: one swipe, one page.
            _x = Math.Clamp(_x - step, Edge, 1 - Edge);
        }
        else
        {
            _y += step;
            if (_y < Edge || _y > 1 - Edge)
            {
                // A long, careful scroll used up the room. Lift and press again at the other end, as a thumb does.
                var up = _y < Edge;
                var overshoot = up ? _y - Edge : _y - (1 - Edge);
                _y = up ? Edge : 1 - Edge;
                Emit('M');
                Emit('C'); // withdrawn, not lifted: a lift here would fling the list on its own
                _y = up ? 1 - Edge : Edge;
                Emit('D');
                _y = Math.Clamp(_y + overshoot, Edge, 1 - Edge);
                _regrips++;
            }
        }
        Emit('M');
    }

    /// <summary>The fingers have left the pad: lift the virtual finger and let the phone fling.</summary>
    private void Lift(bool glide = false)
    {
        _fastLift = RecentSpeed() >= FlickSpeed;
        _late = null;
        // A touch that hardly moved would be a tap on whatever is under it. Two fingers on the touchpad
        // never mean a tap, so such a touch is withdrawn instead of lifted.
        _nowMs = Math.Max(_nowMs, Ms(_startAt, Stopwatch.GetTimestamp()));
        Emit(_travel < MinTravel ? 'C' : 'U');
        _liftMs = Ms(_startAt, Stopwatch.GetTimestamp());
        Gestures++;
        if (_fastLift || glide) { _phase = Phase.Gliding; _glideLevel = double.MaxValue; } // Windows will now glide; swallow it
        else Finish();
    }

    private void Finish()
    {
        if (_events.Count > 0 && Trace is { } trace)
        {
            var glide = _events.Count - _contactEvents;
            trace($"swipe {(_horizontal ? "sideways" : "vertical")}: {_contactEvents} finger events, lifted at {_liftMs:0} ms ({(_fastLift ? "flick" : "slow")}), " +
                  $"finger moved {_travel:0.00} of the screen, {_liftSpeed:0.0} screens/s at the end, {_regrips} re-grips, {_otherAxis} units along the other axis dropped, {_oldGlideDropped} events of the previous glide left out; " +
                  $"{glide} glide events swallowed up to {_events[^1].Ms:0} ms; worst queue wait {_queueMs:0.0} ms, worst send {_sendMs:0.0} ms; " +
                  $"deltas [{string.Join(' ', _events.Take(70).Select(e => e.Delta))}{(_events.Count > 70 ? " ..." : "")}] at ms [{string.Join(' ', _events.Take(70).Select(e => e.Ms.ToString("0")))}]");
        }
        _events.Clear();
        _held = null;
        _oldGlideDropped = 0;
        _queueMs = 0;
        _phase = Phase.Idle;
        _engaged = false;
    }

    // Two flicks recorded from the real touchpad (finger events, the pause, then Windows' glide), used to
    // test with exactly what the hardware sends. Positive is fingers moving down, or left.
    private static readonly (int Ms, int Delta)[] StrongFlick =
    [
        (0, 511), (7, 176), (14, 209), (22, 112), (28, 127), (35, 145), (42, -77), (49, 352), (56, 374),
        (78, 505), (94, 522), (110, 508), (125, 490), (143, 508), (158, 438), (174, 448), (191, 490), (203, 289), (219, 406),
        (234, 370), (250, 381), (267, 388), (283, 350), (299, 335), (314, 300), (329, 307), (346, 292), (361, 261), (377, 244),
        (393, 219), (409, 197), (425, 177), (440, 148), (456, 137), (472, 120), (488, 106), (504, 81), (521, 74), (537, 57),
        (552, 42), (568, 35), (584, 29), (600, 17), (617, 14), (633, 7), (649, 4),
    ];
    private static readonly (int Ms, int Delta)[] LightFlick =
    [
        (0, 296), (7, 67), (14, 116), (21, 134), (28, 89), (35, 77),
        (78, 71), (94, 67), (111, 49), (127, 42), (143, 32), (158, 21), (175, 14), (192, 11), (208, 4),
    ];

    // A gentle, short swipe as the user makes them (recorded): little movement, hardly any glide after it.
    private static readonly (int Ms, int Delta)[] GentleSwipe =
    [
        (0, 158), (7, 103), (14, 14), (21, 14), (29, 10), (36, 11), (43, 3), (50, 8), (57, 7), (64, 3), (71, 4),
    ];

    // A slower drag that ended gently, and the glide Windows added after it all the same.
    private static readonly (int Ms, int Delta)[] SlowDrag =
    [
        (0, 236), (7, 46), (14, 63), (21, 81), (29, 43), (36, 56), (43, 74), (50, 103), (57, 49), (64, 70), (71, 106), (79, 60), (86, 32), (93, 7), (100, 7),
        (121, 71), (138, 67), (154, 49), (170, 42), (186, 32), (202, 21), (218, 11), (233, 11), (250, 3),
    ];

    /// <summary>
    /// Feeds the movement a touchpad would produce, as if the pointer were at the centre of the window.
    /// For testing without a person at the touchpad; it generates no Windows input.
    /// Kinds: "strong", "light" and "drag" replay recorded strokes with their real timing; "slow" is a steady,
    /// careful scroll of <paramref name="total"/> units over <paramref name="durationMs"/>.
    /// </summary>
    public void Simulate(IntPtr window, string direction, string kind = "strong", int total = 500, int durationMs = 600)
    {
        if (!GetClientRect(window, out var client)) return;
        var centre = new Point { X = client.Right / 2, Y = client.Bottom / 2 };
        ClientToScreen(window, ref centre);
        var horizontal = direction is "left" or "right";
        var sign = direction is "left" or "down" ? 1 : -1;
        (int Ms, int Delta)[] events = kind switch
        {
            "strong" => StrongFlick,
            "light" => LightFlick,
            "drag" => SlowDrag,
            "gentle" => GentleSwipe,
            _ => [.. Enumerable.Range(0, Math.Max(2, durationMs / 7)).Select(i => (i * 7, Math.Max(1, total / Math.Max(2, durationMs / 7))))],
        };
        var clock = Stopwatch.StartNew();
        foreach (var (at, delta) in events)
        {
            while (clock.ElapsedMilliseconds < at) Thread.SpinWait(200); // exact timing matters here
            var value = delta * sign;
            if (value % 120 == 0) value += sign;
            OnWheel(window, (centre.X, centre.Y), value, horizontal);
        }
    }
    public void Dispose() => _queue.CompleteAdding();

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint milliseconds);
}
