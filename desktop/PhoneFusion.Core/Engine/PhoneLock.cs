using PhoneFusion.Core.Security;

namespace PhoneFusion.Core.Engine;

/// <summary>
/// Reads the phone's lock state and enters its PIN over the debugging connection.
/// Fingerprint and face unlock cannot be forwarded: biometrics are checked inside the phone's secure
/// hardware. Typing the PIN is the only unlock a laptop can perform.
/// </summary>
public sealed class PhoneLock(Adb adb)
{
    /// <summary>Whether "dumpsys window" output describes a phone showing its lock screen.</summary>
    public static bool IsLocked(string dumpsysWindow) =>
        dumpsysWindow.Contains("isKeyguardShowing=true") || dumpsysWindow.Contains("mShowingLockscreen=true")
        || dumpsysWindow.Contains("mDreamingLockscreen=true");

    public async Task<bool> IsLockedAsync(string serial)
    {
        var (_, output) = await adb.ShellAsync(serial, "dumpsys window | grep -E 'isKeyguardShowing|mShowingLockscreen|mDreamingLockscreen'").ConfigureAwait(false);
        return IsLocked(output);
    }

    /// <summary>
    /// Wakes the phone, brings up the PIN pad, types the PIN and confirms it.
    /// Returns true once the lock screen has gone, false if the phone is still locked after three seconds
    /// (a wrong PIN, or a phone that wants something other than a PIN).
    /// </summary>
    public async Task<bool> UnlockAsync(string serial, string pin)
    {
        if (!PinVault.IsValidPin(pin)) throw new ArgumentException("The PIN must be 4 to 16 digits.", nameof(pin));
        if (!await IsLockedAsync(serial).ConfigureAwait(false)) return true;

        await adb.ShellAsync(serial, "input keyevent KEYCODE_WAKEUP; wm dismiss-keyguard").ConfigureAwait(false);
        await Task.Delay(700).ConfigureAwait(false); // let the PIN pad finish sliding in
        await adb.ShellAsync(serial, $"input text {pin}; input keyevent KEYCODE_ENTER").ConfigureAwait(false);

        for (var i = 0; i < 12; i++)
        {
            await Task.Delay(250).ConfigureAwait(false);
            if (!await IsLockedAsync(serial).ConfigureAwait(false)) return true;
        }
        return false;
    }
}
