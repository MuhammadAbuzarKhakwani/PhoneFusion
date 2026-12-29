using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace PhoneFusion.App;

/// <summary>A system-wide hotkey delivered to a message-only window, so it works with no window open.</summary>
public sealed class GlobalHotkey : IDisposable
{
    public const uint ControlAlt = 0x0001 | 0x0002; // MOD_ALT | MOD_CONTROL
    private const uint NoRepeat = 0x4000;
    private const int WmHotkey = 0x0312;
    private const int Id = 1;
    private static readonly IntPtr MessageOnlyParent = new(-3);

    private readonly HwndSource _source;
    private readonly Action _pressed;

    public bool Registered { get; }

    public GlobalHotkey(uint modifiers, Key key, Action pressed)
    {
        _pressed = pressed;
        _source = new HwndSource(new HwndSourceParameters("PhoneFusion.Hotkey") { ParentWindow = MessageOnlyParent });
        _source.AddHook(Hook);
        Registered = RegisterHotKey(_source.Handle, Id, modifiers | NoRepeat, (uint)KeyInterop.VirtualKeyFromKey(key));
    }

    private IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmHotkey && wParam.ToInt32() == Id) { handled = true; _pressed(); }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (Registered) UnregisterHotKey(_source.Handle, Id);
        _source.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
