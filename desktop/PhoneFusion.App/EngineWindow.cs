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

    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? className, string? title);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);
}
