using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PhoneFusion.Core.Security;

/// <summary>
/// Keeps a phone's PIN on the laptop so it can be typed after a fingerprint check, without the PIN ever
/// being readable from the file alone.
///
/// The PIN is encrypted with AES-256-GCM. The key is not stored anywhere: it is the SHA-256 of a
/// signature that Windows Hello produces over a random challenge kept beside the ciphertext. Hello only
/// signs after the user passes its fingerprint, face or PIN check, and its private key cannot leave the
/// machine. So decrypting needs this laptop, this Windows account, and a fresh Hello check every time;
/// copying the file to another computer, or reading it as another program without the check, gives nothing.
///
/// This is a convenience the user opts into, with a real cost: the phone's PIN is recoverable by anyone
/// who can pass Windows Hello on this account.
/// </summary>
/// <param name="path">File holding the encrypted entries.</param>
/// <param name="signWithHello">
/// Signs a challenge with the Hello-protected key, prompting the user. Returns null if the user cancels
/// or Hello is unavailable. Must be deterministic for a given challenge (Hello signs with RSA PKCS#1 v1.5).
/// </param>
public sealed class PinVault(string path, Func<byte[], Task<byte[]?>> signWithHello)
{
    private sealed record Entry(string Challenge, string Nonce, string Cipher, string Tag);

    /// <summary>Only numeric PINs are supported: the PIN is typed with a shell command and must need no escaping.</summary>
    public static bool IsValidPin(string? pin) => pin is { Length: >= 4 and <= 16 } && pin.All(c => c is >= '0' and <= '9');

    public bool Has(string serial) => Load().ContainsKey(serial);

    public void Forget(string serial)
    {
        var entries = Load();
        if (entries.Remove(serial)) Save(entries);
    }

    /// <summary>Encrypts and stores the PIN. Returns false if the Hello check was cancelled.</summary>
    public async Task<bool> StoreAsync(string serial, string pin)
    {
        if (!IsValidPin(pin)) throw new ArgumentException("The PIN must be 4 to 16 digits.", nameof(pin));
        var challenge = RandomNumberGenerator.GetBytes(32);
        var signature = await signWithHello(challenge).ConfigureAwait(false);
        if (signature is null) return false;

        var key = SHA256.HashData(signature);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var plain = Encoding.ASCII.GetBytes(pin);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(key, 16)) aes.Encrypt(nonce, plain, cipher, tag, Encoding.UTF8.GetBytes(serial));
        CryptographicOperations.ZeroMemory(key);
        CryptographicOperations.ZeroMemory(plain);

        var entries = Load();
        entries[serial] = new Entry(Convert.ToBase64String(challenge), Convert.ToBase64String(nonce),
            Convert.ToBase64String(cipher), Convert.ToBase64String(tag));
        Save(entries);
        return true;
    }

    /// <summary>
    /// Asks Hello to sign again and decrypts the PIN. Returns null if there is no entry, the check was
    /// cancelled, or the Hello key is no longer the one the PIN was stored with.
    /// </summary>
    public async Task<string?> RevealAsync(string serial)
    {
        if (!Load().TryGetValue(serial, out var entry)) return null;
        var signature = await signWithHello(Convert.FromBase64String(entry.Challenge)).ConfigureAwait(false);
        if (signature is null) return null;

        var key = SHA256.HashData(signature);
        try
        {
            var cipher = Convert.FromBase64String(entry.Cipher);
            var plain = new byte[cipher.Length];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(Convert.FromBase64String(entry.Nonce), cipher, Convert.FromBase64String(entry.Tag), plain, Encoding.UTF8.GetBytes(serial));
            var pin = Encoding.ASCII.GetString(plain);
            CryptographicOperations.ZeroMemory(plain);
            return IsValidPin(pin) ? pin : null;
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            return null; // wrong key (Hello was reset) or a damaged file
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private Dictionary<string, Entry> Load()
    {
        try
        {
            if (File.Exists(path)) return JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(path)) ?? [];
        }
        catch (Exception e) when (e is JsonException or IOException) { /* treated as empty */ }
        return [];
    }

    private void Save(Dictionary<string, Entry> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(entries));
        File.Move(temp, path, overwrite: true);
    }
}
