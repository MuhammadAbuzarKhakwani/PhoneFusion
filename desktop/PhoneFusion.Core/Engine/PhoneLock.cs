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

    /// <summary>
    /// A script run on the phone in one command: wake, swipe up the middle of the screen, and poll until
    /// the phone reports its PIN pad. It prints PAD, UNKNOWN (this phone's dump has no such fields, so a
    /// short wait was used instead) or FAIL. Doing the loop on the phone avoids a laptop round trip per step.
    /// Found on a Motorola with a fingerprint sensor: "wm dismiss-keyguard" raises the fingerprint prompt,
    /// not the PIN pad, so it is not used; a swipe from the fingerprint prompt reaches the pad.
    /// </summary>
    public const string PrepareScript =
        "s=$(wm size | tail -n 1); s=${s##*: }; w=${s%x*}; h=${s#*x}; " +
        "x=$((w/2)); y1=$((h*85/100)); y2=$((h*25/100)); " +
        "input keyevent KEYCODE_WAKEUP; n=0; " +
        "while [ $n -lt 4 ]; do " +
        "input swipe $x $y1 $x $y2 120; i=0; " +
        "while [ $i -lt 5 ]; do " +
        "d=$(dumpsys activity service com.android.systemui | grep -E 'mBouncerShowing=|mAlternateBouncerShowing='); " +
        "case \"$d\" in *mAlternateBouncerShowing=true*) break;; *mBouncerShowing=true*) echo PAD; exit 0;; esac; " +
        "if [ -z \"$d\" ]; then sleep 0.6; echo UNKNOWN; exit 0; fi; " +
        "i=$((i+1)); done; " +
        "n=$((n+1)); done; echo FAIL";

    /// <summary>The PIN as key codes followed by Enter, so every digit goes in with a single command.</summary>
    public static string KeyEventsFor(string pin)
    {
        if (!PinVault.IsValidPin(pin)) throw new ArgumentException("The PIN must be 4 to 16 digits.", nameof(pin));
        return "input keyevent " + string.Join(' ', pin.Select(c => 7 + (c - '0'))) + " 66"; // KEYCODE_0 is 7, Enter is 66
    }

    /// <summary>
    /// Brings a locked phone to its PIN pad. Safe to run while the user is still at the fingerprint
    /// prompt: it types nothing.
    /// </summary>
    public async Task<PinPad> PrepareAsync(string serial)
    {
        var (_, output) = await adb.ShellAsync(serial, PrepareScript, TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        return output.Contains("PAD") ? PinPad.Showing : output.Contains("UNKNOWN") ? PinPad.Unknown : PinPad.NotShowing;
    }

    /// <summary>Types the PIN at the pad and waits for the lock screen to go. False if it is still locked after three seconds.</summary>
    public async Task<bool> EnterPinAsync(string serial, string pin)
    {
        await adb.ShellAsync(serial, KeyEventsFor(pin)).ConfigureAwait(false);
        for (var i = 0; i < 20; i++)
        {
            if (!await IsLockedAsync(serial).ConfigureAwait(false)) return true;
            await Task.Delay(100).ConfigureAwait(false);
        }
        return false;
    }

    /// <summary>Prepare, then enter the PIN. Never types unless the phone is at its PIN pad.</summary>
    public async Task<bool> UnlockAsync(string serial, string pin)
    {
        if (!PinVault.IsValidPin(pin)) throw new ArgumentException("The PIN must be 4 to 16 digits.", nameof(pin));
        if (!await IsLockedAsync(serial).ConfigureAwait(false)) return true;
        if (await PrepareAsync(serial).ConfigureAwait(false) == PinPad.NotShowing) return false;
        return await EnterPinAsync(serial, pin).ConfigureAwait(false);
    }
}
