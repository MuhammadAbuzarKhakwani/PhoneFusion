using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Color = System.Windows.Media.Color;
using Brushes = System.Windows.Media.Brushes;

namespace PhoneFusion.App;

/// <summary>
/// An instant mark where the user clicks on the phone window.
///
/// The problem: a click travels to the phone, the phone draws its answer, and the picture travels back.
/// Measured, that is about 75 ms on the cable and on a good wireless link, and it cannot be made much
/// shorter: none of the engine settings tried moved it. For that short moment nothing on the screen
/// shows that the click was taken, and that gap is what reads as "lag".
///
/// The technique: answer on the laptop straight away. A small ring is drawn under the pointer the
/// instant the button goes down and fades as the phone's own response arrives. The delay is the same;
/// the wait is no longer empty. (Phones do the same thing for themselves with their touch ripple.)
///
/// The ring is a tiny window that never takes the focus and lets every click fall through to the
/// phone window underneath. It only draws; it sends nothing anywhere.
/// </summary>
public sealed class TouchRipple
{
    private const double Size = 46; // device-independent pixels
    private readonly Window _window;
    private readonly Ellipse _ring;
    private readonly ScaleTransform _scale = new(0.4, 0.4, Size / 2, Size / 2);
    private IntPtr _handle;

    public TouchRipple()
    {
        _ring = new Ellipse
        {
            Width = Size, Height = Size,
            Stroke = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)),
            StrokeThickness = 2.5,
            Fill = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)),
            RenderTransform = _scale,
            Opacity = 0,
            // A dark edge keeps the ring visible on a white page as well as on a dark one.
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 0, Color = Colors.Black, Opacity = 0.7 },
        };
        _window = new Window
        {
            Width = Size + 8, Height = Size + 8,
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            Topmost = true, ShowInTaskbar = false, ShowActivated = false, Focusable = false, IsHitTestVisible = false,
            ResizeMode = ResizeMode.NoResize, Left = -10000, Top = -10000,
            Content = new System.Windows.Controls.Grid { Children = { _ring } },
        };
        _window.SourceInitialized += (_, _) =>
        {
            _handle = new WindowInteropHelper(_window).Handle;
            // Click-through, never activated, not in Alt+Tab.
            SetWindowLong(_handle, -20, GetWindowLong(_handle, -20) | 0x20 | 0x80000 | 0x08000000 | 0x80);
        };
        _window.Show(); // shown once, off-screen; afterwards it is only moved
    }

    /// <summary>Draws the ring at a point given in screen pixels. Call on the UI thread.</summary>
    public void ShowAt(int screenX, int screenY)
    {
        if (_handle == IntPtr.Zero) return;
        var dpi = VisualTreeHelper.GetDpi(_window);
        var width = (int)(_window.Width * dpi.DpiScaleX);
        var height = (int)(_window.Height * dpi.DpiScaleY);
        // Moved in pixels with no activation, so the phone window keeps the keyboard.
        SetWindowPos(_handle, new IntPtr(-1), screenX - width / 2, screenY - height / 2, 0, 0, 0x0001 | 0x0010);

        var grow = new DoubleAnimation(0.4, 1.0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        _ring.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(260)) { BeginTime = TimeSpan.FromMilliseconds(40) });
        _ring.Opacity = 1;
    }

    public void Close() => _window.Close();

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr window, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
