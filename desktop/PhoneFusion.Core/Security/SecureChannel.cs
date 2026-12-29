using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace PhoneFusion.Core.Security;

/// <summary>An established, mutually authenticated connection and what was negotiated for it.</summary>
public sealed record SecureSession(SslStream Stream, string PeerFingerprint, SslProtocols Protocol, TlsCipherSuite CipherSuite);

/// <summary>
/// Mutual TLS between two PhoneFusion devices, using the platform's TLS implementation only.
/// There is no certificate authority: each side presents its self-signed device certificate and the
/// other side decides by fingerprint (a trust-list lookup, or "accept and then compare the pairing
/// code" on first contact). Authentication therefore completes inside the handshake, before a single
/// byte of PhoneFusion Protocol is parsed.
/// TLS 1.3 is used where both ends have it; otherwise TLS 1.2, and then only with an AEAD cipher suite.
/// </summary>
public static class SecureChannel
{
    private const SslProtocols Allowed = SslProtocols.Tls12 | SslProtocols.Tls13;

    /// <param name="acceptPeer">Given the peer's certificate fingerprint, returns whether to proceed.</param>
    public static async Task<SecureSession> ConnectAsync(Stream transport, DeviceIdentity identity,
        Func<string, bool> acceptPeer, CancellationToken token = default)
    {
        string? peer = null;
        var ssl = new SslStream(transport, leaveInnerStreamOpen: false);
        try
        {
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "phonefusion.device", // not used for trust: the fingerprint decides
                EnabledSslProtocols = Allowed,
                ClientCertificates = [identity.Certificate],
                LocalCertificateSelectionCallback = (_, _, _, _, _) => identity.Certificate,
                RemoteCertificateValidationCallback = (_, certificate, _, _) => Check(certificate, acceptPeer, out peer),
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
            }, token).ConfigureAwait(false);
            return Finish(ssl, peer);
        }
        catch { await ssl.DisposeAsync().ConfigureAwait(false); throw; }
    }

    public static async Task<SecureSession> AcceptAsync(Stream transport, DeviceIdentity identity,
        Func<string, bool> acceptPeer, CancellationToken token = default)
    {
        string? peer = null;
        var ssl = new SslStream(transport, leaveInnerStreamOpen: false);
        try
        {
            await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = identity.Certificate,
                EnabledSslProtocols = Allowed,
                ClientCertificateRequired = true,
                RemoteCertificateValidationCallback = (_, certificate, _, _) => Check(certificate, acceptPeer, out peer),
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
            }, token).ConfigureAwait(false);
            return Finish(ssl, peer);
        }
        catch { await ssl.DisposeAsync().ConfigureAwait(false); throw; }
    }

    // Chain errors are expected and ignored on purpose: the certificates are self-signed and trust comes
    // from the fingerprint alone. A missing certificate is always refused.
    private static bool Check(X509Certificate? certificate, Func<string, bool> acceptPeer, out string? fingerprint)
    {
        fingerprint = null;
        if (certificate is null) return false;
        fingerprint = DeviceIdentity.FingerprintOf(certificate);
        return acceptPeer(fingerprint);
    }

    private static SecureSession Finish(SslStream ssl, string? peer)
    {
        if (peer is null || !ssl.IsMutuallyAuthenticated)
            throw new AuthenticationException("the peer did not present a device certificate");
        if (ssl.SslProtocol == SslProtocols.Tls12 && !IsAead(ssl.NegotiatedCipherSuite))
            throw new AuthenticationException($"refusing non-AEAD cipher suite {ssl.NegotiatedCipherSuite}");
        return new SecureSession(ssl, peer, ssl.SslProtocol, ssl.NegotiatedCipherSuite);
    }

    internal static bool IsAead(TlsCipherSuite suite)
    {
        var name = suite.ToString();
        return name.Contains("_GCM_") || name.Contains("CHACHA20_POLY1305") || name.Contains("_CCM");
    }
}
