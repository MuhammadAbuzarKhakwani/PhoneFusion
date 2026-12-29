using System.Runtime.InteropServices;

namespace PhoneFusion.App;

/// <summary>
/// Notices a left click that lands in a window belonging to a given process (the phone window, which is
/// the engine's and not ours). Used for one thing: a click on a locked phone's screen offers the laptop's
/// fingerprint prompt. The click itself is not altered and still reaches the phone.
/// The hook does nothing but compare a process id, because a slow mouse hook slows the whole desktop.
/// </summary>
public sealed class ClickWatcher : IDisposable
{
    private const int WhMouseLl = 14;
    private const int WmLButtonDown = 0x0201;

    private readonly HookProc _proc; // kept in a field so the delegate is not collected while hooked
    private readonly IntPtr _hook;
    private readonly Func<int?> _targetProcess;
    private readonly Action _clicked;

    /// <param name="targetProcess">The process whose windows count, or null when there is none.</param>
    public ClickWatcher(Func<int?> targetProcess, Action clicked)
    {
        _targetProcess = targetProcess;
        _clicked = clicked;
        _proc = Callback;
        _hook = SetWindowsHookEx(WhMouseLl, _proc, GetModuleHandle(null), 0);
    }

    private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && wParam == WmLButtonDown && _targetProcess() is { } target)
        {
            var point = Marshal.PtrToStructure<Point>(lParam);
            var window = WindowFromPoint(point);
            if (window != IntPtr.Zero)
            {
                GetWindowThreadProcessId(window, out var owner);
                if (owner == target) _clicked();
            }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);
}
