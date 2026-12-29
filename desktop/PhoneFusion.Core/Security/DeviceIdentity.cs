using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace PhoneFusion.Core.Security;

/// <summary>
/// This laptop's identity: a P-256 key pair created at first run and a self-signed certificate.
/// The private key lives in the Windows key store and is marked non-exportable, so it cannot be copied
/// off the machine; only the certificate (public) is kept in a file. Peers recognise this device by the
/// SHA-256 fingerprint of that certificate.
/// </summary>
public sealed class DeviceIdentity : IDisposable
{
    public const string DefaultKeyName = "PhoneFusion.DeviceIdentity";

    public string DeviceId { get; }
    public X509Certificate2 Certificate { get; }
    public string Fingerprint { get; }

    private DeviceIdentity(string deviceId, X509Certificate2 certificate)
    {
        DeviceId = deviceId;
        Certificate = certificate;
        Fingerprint = FingerprintOf(certificate);
    }

    public static string FingerprintOf(X509Certificate certificate) =>
        Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData()));

    private sealed record Stored(string DeviceId, string Certificate);

    public static DeviceIdentity LoadOrCreate(string directory, string keyName = DefaultKeyName)
    {
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, "identity.json");

        if (File.Exists(file) && CngKey.Exists(keyName))
        {
            try
            {
                var stored = JsonSerializer.Deserialize<Stored>(File.ReadAllText(file))!;
                using var publicOnly = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(stored.Certificate));
                using var key = new ECDsaCng(CngKey.Open(keyName));
                return new DeviceIdentity(stored.DeviceId, publicOnly.CopyWithPrivateKey(key));
            }
            catch (Exception e) when (e is JsonException or CryptographicException or FormatException or NullReferenceException)
            {
                // Certificate file and key no longer match: fall through and make a fresh identity.
            }
        }

        Delete(directory, keyName);
        var deviceId = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var cngKey = CngKey.Create(CngAlgorithm.ECDsaP256, keyName, new CngKeyCreationParameters
        {
            ExportPolicy = CngExportPolicies.None,
            KeyUsage = CngKeyUsages.Signing,
        });
        using var ecdsa = new ECDsaCng(cngKey);
        var request = new CertificateRequest($"CN=PhoneFusion {deviceId}", ecdsa, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(20));

        File.WriteAllText(file, JsonSerializer.Serialize(new Stored(deviceId, Convert.ToBase64String(certificate.RawData))));
        return new DeviceIdentity(deviceId, certificate);
    }

    /// <summary>Removes the key and certificate. Every peer will have to pair again.</summary>
    public static void Delete(string directory, string keyName = DefaultKeyName)
    {
        if (CngKey.Exists(keyName)) CngKey.Open(keyName).Delete();
        var file = Path.Combine(directory, "identity.json");
        if (File.Exists(file)) File.Delete(file);
    }

    public void Dispose() => Certificate.Dispose();
}

/// <summary>
/// The short code two people compare the first time two devices meet. Both devices derive it from the
/// two certificate fingerprints, so an attacker in the middle, who must present different keys to each
/// side, produces codes that do not match.
/// </summary>
public static class PairingCode
{
    public static string Compute(string fingerprintA, string fingerprintB)
    {
        var ordered = string.CompareOrdinal(fingerprintA, fingerprintB) <= 0
            ? fingerprintA + "|" + fingerprintB
            : fingerprintB + "|" + fingerprintA;
        var hash = SHA256.HashData(System.Text.Encoding.ASCII.GetBytes("PhoneFusion pairing v1|" + ordered));
        var number = BitConverter.ToUInt64(hash, 0) % 1_000_000;
        return number.ToString("D6");
    }
}
