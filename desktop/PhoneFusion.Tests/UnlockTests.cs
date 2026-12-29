using System.Security.Cryptography;
using PhoneFusion.Core.Engine;
using PhoneFusion.Core.Security;

namespace PhoneFusion.Tests;

public sealed class PinVaultTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "pf-vault-" + Guid.NewGuid().ToString("N"), "unlock.json");

    public void Dispose()
    {
        try { Directory.Delete(Path.GetDirectoryName(_path)!, recursive: true); } catch { /* best effort */ }
    }

    // Stands in for Windows Hello: a deterministic signature under a key that never appears in the vault file.
    private static Func<byte[], Task<byte[]?>> Signer(string secret, Func<bool>? allow = null) => challenge =>
        Task.FromResult(allow?.Invoke() == false ? null : HMACSHA256.HashData(System.Text.Encoding.UTF8.GetBytes(secret), challenge));

    [Fact]
    public async Task A_stored_pin_comes_back_only_through_the_hello_check()
    {
        var prompts = 0;
        var vault = new PinVault(_path, c => { prompts++; return Signer("hello-key")(c); });

        Assert.True(await vault.StoreAsync("PHONE1", "482915"));
        Assert.True(vault.Has("PHONE1"));
        Assert.Equal("482915", await vault.RevealAsync("PHONE1"));
        Assert.Equal(2, prompts); // one check to store, one for every reveal
        Assert.Null(await vault.RevealAsync("OTHER"));
    }

    [Fact]
    public async Task The_file_does_not_contain_the_pin_and_is_useless_without_the_hello_key()
    {
        await new PinVault(_path, Signer("hello-key")).StoreAsync("PHONE1", "482915");

        Assert.DoesNotContain("482915", await File.ReadAllTextAsync(_path));
        // Another computer or another account has a different Hello key.
        Assert.Null(await new PinVault(_path, Signer("someone-else")).RevealAsync("PHONE1"));
    }

    [Fact]
    public async Task Cancelling_the_hello_prompt_stores_nothing_and_reveals_nothing()
    {
        var allowed = false;
        var vault = new PinVault(_path, Signer("hello-key", () => allowed));

        Assert.False(await vault.StoreAsync("PHONE1", "1234"));
        Assert.False(vault.Has("PHONE1"));

        allowed = true;
        Assert.True(await vault.StoreAsync("PHONE1", "1234"));
        allowed = false;
        Assert.Null(await vault.RevealAsync("PHONE1"));
    }

    [Fact]
    public async Task An_entry_cannot_be_moved_to_another_phone_or_altered()
    {
        var vault = new PinVault(_path, Signer("hello-key"));
        await vault.StoreAsync("PHONE1", "1234");

        // Rename the entry: the serial is bound into the encryption, so it no longer decrypts.
        File.WriteAllText(_path, File.ReadAllText(_path).Replace("PHONE1", "PHONE2"));
        Assert.Null(await vault.RevealAsync("PHONE2"));

        File.WriteAllText(_path, "{ broken");
        Assert.False(vault.Has("PHONE1"));
        Assert.Null(await vault.RevealAsync("PHONE1"));
    }

    [Fact]
    public async Task Forgetting_erases_the_entry()
    {
        var vault = new PinVault(_path, Signer("hello-key"));
        await vault.StoreAsync("PHONE1", "1234");
        await vault.StoreAsync("PHONE2", "5678");
        vault.Forget("PHONE1");

        Assert.False(vault.Has("PHONE1"));
        Assert.Equal("5678", await vault.RevealAsync("PHONE2"));
    }

    [Theory]
    [InlineData("1234", true)]
    [InlineData("0000000000000000", true)]
    [InlineData("123", false)]                 // too short
    [InlineData("12345678901234567", false)]   // too long
    [InlineData("12a4", false)]
    [InlineData("1234; reboot", false)]        // nothing but digits may ever reach the phone's shell
    [InlineData("$(id)", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_a_plain_numeric_pin_is_accepted(string? pin, bool valid)
    {
        Assert.Equal(valid, PinVault.IsValidPin(pin));
    }

    [Fact]
    public async Task An_invalid_pin_is_refused_before_anything_is_stored()
    {
        var vault = new PinVault(_path, Signer("hello-key"));
        await Assert.ThrowsAsync<ArgumentException>(() => vault.StoreAsync("PHONE1", "1234; reboot"));
        Assert.False(File.Exists(_path));
    }
}

public class PhoneLockTests
{
    [Theory]
    // Lines as printed by the Motorola on Android 15 in each state:
    [InlineData("  mAlternateBouncerShowing=true\n  mBouncerShowing=false", PhoneLock.PinPad.FingerprintPrompt)]
    [InlineData("  mPrimaryBouncerIsOrWillBeShowing=true\n  mAlternateBouncerShowing=false\n  mBouncerShowing=true", PhoneLock.PinPad.Showing)]
    [InlineData("  mAlternateBouncerShowing=false\n  mBouncerShowing=false", PhoneLock.PinPad.NotShowing)]
    [InlineData("", PhoneLock.PinPad.Unknown)]
    public void The_pin_pad_is_told_apart_from_the_fingerprint_prompt(string dump, PhoneLock.PinPad expected)
    {
        Assert.Equal(expected, PhoneLock.ReadPinPad(dump));
    }

    [Theory]
    [InlineData("1234", "input keyevent 8 9 10 11 66")]
    [InlineData("9070", "input keyevent 16 7 14 7 66")]
    public void The_pin_is_sent_as_key_codes_in_one_command(string pin, string expected)
    {
        Assert.Equal(expected, PhoneLock.KeyEventsFor(pin));
    }

    [Fact]
    public void Only_digits_can_ever_be_turned_into_a_phone_command()
    {
        Assert.Throws<ArgumentException>(() => PhoneLock.KeyEventsFor("12; reboot"));
        Assert.Throws<ArgumentException>(() => PhoneLock.KeyEventsFor("abcd"));
    }

    [Fact]
    public void The_preparation_script_types_nothing_and_holds_no_pin()
    {
        Assert.DoesNotContain("input text", PhoneLock.PrepareScript);
        Assert.DoesNotContain(" 66", PhoneLock.PrepareScript);        // no Enter
        Assert.DoesNotContain("dismiss-keyguard", PhoneLock.PrepareScript); // raises the fingerprint prompt, not the pad
        Assert.Contains("KEYCODE_WAKEUP", PhoneLock.PrepareScript);
    }

    [Theory]
    // As printed by the Motorola on Android 15 when unlocked:
    [InlineData("    mShowingDream=false mDreamingLockscreen=false     isKeyguardShowing=false", false)]
    [InlineData("    mShowingDream=false mDreamingLockscreen=true     isKeyguardShowing=true", true)]
    [InlineData("  KeyguardServiceDelegate\n    isKeyguardShowing=true\n", true)]
    [InlineData("    mShowingLockscreen=true mShowingDream=false", true)]
    [InlineData("", false)]
    public void Lock_state_is_read_from_the_window_dump(string dump, bool locked)
    {
        Assert.Equal(locked, PhoneLock.IsLocked(dump));
    }
}
