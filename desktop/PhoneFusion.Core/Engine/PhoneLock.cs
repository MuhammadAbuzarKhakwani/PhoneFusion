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

    /// <summary>What the phone's system interface reports about its PIN pad ("bouncer").</summary>
    public enum PinPad { Unknown, NotShowing, FingerprintPrompt, Showing }

    /// <summary>
    /// Reads the PIN pad state from the system interface's dump. On a phone with a fingerprint sensor the
    /// lock screen first shows a fingerprint prompt (the "alternate bouncer"); digits typed there go
    /// nowhere. Only the primary bouncer accepts a PIN.
    /// </summary>
    public static PinPad ReadPinPad(string systemUiDump)
    {
        if (systemUiDump.Contains("mAlternateBouncerShowing=true")) return PinPad.FingerprintPrompt;
        if (systemUiDump.Contains("mBouncerShowing=true") || systemUiDump.Contains("mPrimaryBouncerIsOrWillBeShowing=true")) return PinPad.Showing;
        if (systemUiDump.Contains("mBouncerShowing=false")) return PinPad.NotShowing;
        return PinPad.Unknown; // a phone whose dump has none of these fields
    }

    /// <summary>The swipe that raises the PIN pad: up the middle of the screen, from 85% to 25% of its height.</summary>
    public static string SwipeUpCommand(string wmSizeOutput)
    {
        var match = System.Text.RegularExpressions.Regex.Matches(wmSizeOutput, @"(\d+)x(\d+)").LastOrDefault();
        var (width, height) = match is null ? (1080, 2400) : (int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value));
        return $"input swipe {width / 2} {height * 85 / 100} {width / 2} {height * 25 / 100} 250";
    }

    /// <summary>
    /// Wakes the phone, swipes up to the PIN pad, waits until the phone reports the pad is showing, then
    /// types the PIN and confirms it.
    /// Returns true once the lock screen has gone, false if the phone is still locked after three seconds
    /// (a wrong PIN, or a phone that wants something other than a PIN).
    /// Found on a Motorola with a fingerprint sensor: "wm dismiss-keyguard" raises the fingerprint prompt,
    /// not the PIN pad, so it is not used.
    /// </summary>
    public async Task<bool> UnlockAsync(string serial, string pin)
    {
        if (!PinVault.IsValidPin(pin)) throw new ArgumentException("The PIN must be 4 to 16 digits.", nameof(pin));
        if (!await IsLockedAsync(serial).ConfigureAwait(false)) return true;

        const string probe = "dumpsys activity service com.android.systemui | grep -E 'mBouncerShowing=|mAlternateBouncerShowing=|mPrimaryBouncerIsOrWillBeShowing='";
        var (_, size) = await adb.ShellAsync(serial, "wm size").ConfigureAwait(false);
        var swipe = SwipeUpCommand(size);
        await adb.ShellAsync(serial, "input keyevent KEYCODE_WAKEUP").ConfigureAwait(false);
        await Task.Delay(400).ConfigureAwait(false);

        var pad = PinPad.NotShowing;
        for (var attempt = 0; attempt < 3 && pad != PinPad.Showing; attempt++)
        {
            await adb.ShellAsync(serial, swipe).ConfigureAwait(false);
            for (var i = 0; i < 6 && pad != PinPad.Showing; i++)
            {
                await Task.Delay(250).ConfigureAwait(false);
                pad = ReadPinPad((await adb.ShellAsync(serial, probe).ConfigureAwait(false)).Output);
                if (pad == PinPad.Unknown) break; // cannot be read on this phone: rely on the delay
            }
            if (pad == PinPad.Unknown) { await Task.Delay(600).ConfigureAwait(false); break; }
        }
        if (pad is PinPad.NotShowing or PinPad.FingerprintPrompt) return false; // never type a PIN at the wrong screen

        await adb.ShellAsync(serial, $"input text {pin}; input keyevent KEYCODE_ENTER").ConfigureAwait(false);

        for (var i = 0; i < 12; i++)
        {
            await Task.Delay(250).ConfigureAwait(false);
            if (!await IsLockedAsync(serial).ConfigureAwait(false)) return true;
        }
        return false;
    }
}
