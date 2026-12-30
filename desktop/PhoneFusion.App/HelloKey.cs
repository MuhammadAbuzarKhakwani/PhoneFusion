using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Security.Credentials;
using Windows.Security.Cryptography;

namespace PhoneFusion.App;

/// <summary>
/// The Windows Hello key PhoneFusion uses to protect a stored phone PIN. Every signature shows the
/// Hello prompt (fingerprint, face or Windows PIN); the private key never leaves this computer.
/// </summary>
public static class HelloKey
{
    private const string Name = "PhoneFusion.PhoneUnlock";

    public static async Task<bool> IsAvailableAsync()
    {
        try { return await KeyCredentialManager.IsSupportedAsync(); }
        catch (Exception) { return false; }
    }

    /// <summary>Signs the challenge after a Hello check. Returns null if the user cancels or Hello is not set up.</summary>
    public static async Task<byte[]?> SignAsync(byte[] challenge)
    {
        try
        {
            var opened = await KeyCredentialManager.OpenAsync(Name);
            if (opened.Status == KeyCredentialStatus.NotFound)
                opened = await KeyCredentialManager.RequestCreateAsync(Name, KeyCredentialCreationOption.FailIfExists);
            if (opened.Status != KeyCredentialStatus.Success) return null;

            using var promptClosed = new CancellationTokenSource();
            var signing = opened.Credential.RequestSignAsync(CryptographicBuffer.CreateFromByteArray(challenge)).AsTask();
            _ = EngineWindow.BringHelloPromptForwardAsync(promptClosed.Token); // otherwise it opens behind the phone window
            var signed = await signing;
            promptClosed.Cancel();
            return signed.Status == KeyCredentialStatus.Success ? signed.Result.ToArray() : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>Deletes the key. Any PIN stored with it can no longer be decrypted.</summary>
    public static async Task DeleteAsync()
    {
        try { await KeyCredentialManager.DeleteAsync(Name); } catch (Exception) { /* nothing to delete */ }
    }
}
