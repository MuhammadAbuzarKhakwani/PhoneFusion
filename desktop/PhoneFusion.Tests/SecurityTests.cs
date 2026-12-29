using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using PhoneFusion.Core.Security;
using PhoneFusion.Protocol;
using PhoneFusion.Protocol.V1;

namespace PhoneFusion.Tests;

/// <summary>Creates throw-away identities in the Windows key store and removes them afterwards.</summary>
public sealed class IdentityFixture : IDisposable
{
    private readonly List<(string Directory, string KeyName)> _created = [];
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "pf-tests-" + Guid.NewGuid().ToString("N"));

    public (DeviceIdentity Identity, string Directory, string KeyName) Create()
    {
        var keyName = "PhoneFusion.Test." + Guid.NewGuid().ToString("N");
        var directory = Path.Combine(Root, keyName);
        _created.Add((directory, keyName));
        return (DeviceIdentity.LoadOrCreate(directory, keyName), directory, keyName);
    }

    public void Dispose()
    {
        foreach (var (directory, keyName) in _created)
            try { DeviceIdentity.Delete(directory, keyName); } catch { /* best effort */ }
        try { Directory.Delete(Root, recursive: true); } catch { /* best effort */ }
    }
}

public class SecurityTests : IClassFixture<IdentityFixture>
{
    private readonly IdentityFixture _ids;
    public SecurityTests(IdentityFixture ids) => _ids = ids;

    private static async Task<(NetworkStream A, NetworkStream B)> SocketPairAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var client = new TcpClient();
        var connect = client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        var server = await listener.AcceptTcpClientAsync();
        await connect;
        listener.Stop();
        return (client.GetStream(), server.GetStream());
    }

    [Fact]
    public void An_identity_is_created_once_and_its_private_key_cannot_be_exported()
    {
        var (first, directory, keyName) = _ids.Create();
        using var again = DeviceIdentity.LoadOrCreate(directory, keyName);

        Assert.Equal(first.Fingerprint, again.Fingerprint);
        Assert.Equal(first.DeviceId, again.DeviceId);
        Assert.Equal(64, first.Fingerprint.Length);
        Assert.True(again.Certificate.HasPrivateKey);
        Assert.DoesNotContain("PRIVATE", File.ReadAllText(Path.Combine(directory, "identity.json")));
        using var key = again.Certificate.GetECDsaPrivateKey()!;
        Assert.ThrowsAny<CryptographicException>(() => key.ExportPkcs8PrivateKey());
    }

    [Fact]
    public async Task Two_paired_devices_connect_with_mutual_authentication_and_a_modern_cipher()
    {
        var (laptop, _, _) = _ids.Create();
        var (phone, _, _) = _ids.Create();
        var (a, b) = await SocketPairAsync();

        var accept = SecureChannel.AcceptAsync(b, phone, fp => fp == laptop.Fingerprint);
        var connect = SecureChannel.ConnectAsync(a, laptop, fp => fp == phone.Fingerprint);
        var client = await connect.WaitAsync(TimeSpan.FromSeconds(15));
        var server = await accept.WaitAsync(TimeSpan.FromSeconds(15));

        Assert.Equal(phone.Fingerprint, client.PeerFingerprint);
        Assert.Equal(laptop.Fingerprint, server.PeerFingerprint);
        Assert.True(client.Protocol is SslProtocols.Tls13 or SslProtocols.Tls12, client.Protocol.ToString());
        Assert.True(client.Protocol == SslProtocols.Tls13 || SecureChannel.IsAead(client.CipherSuite), client.CipherSuite.ToString());

        // The PhoneFusion Protocol runs unchanged on top of the encrypted stream.
        await using var laptopSide = new ControlConnection(client.Stream, new Hello { DeviceId = laptop.DeviceId });
        await using var phoneSide = new ControlConnection(server.Stream, new Hello { DeviceId = phone.DeviceId });
        var hellos = await Task.WhenAll(laptopSide.StartAsync(TimeSpan.FromSeconds(5)), phoneSide.StartAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(phone.DeviceId, hellos[0].DeviceId);
        Assert.Equal(laptop.DeviceId, hellos[1].DeviceId);
    }

    [Fact]
    public async Task A_device_that_is_not_in_the_trust_list_is_refused()
    {
        var (stranger, _, _) = _ids.Create();
        var (phone, _, _) = _ids.Create();
        var (a, b) = await SocketPairAsync();

        var accept = SecureChannel.AcceptAsync(b, phone, _ => false);            // the phone knows nobody
        var connect = SecureChannel.ConnectAsync(a, stranger, fp => fp == phone.Fingerprint);

        await Assert.ThrowsAnyAsync<Exception>(() => accept.WaitAsync(TimeSpan.FromSeconds(15)));
        // TLS 1.3 reports a rejected client certificate after the client's handshake has returned, so the
        // client learns of it on first use: either the connect fails or the stream is already dead.
        try
        {
            var session = await connect.WaitAsync(TimeSpan.FromSeconds(15));
            await Assert.ThrowsAnyAsync<Exception>(async () =>
            {
                await session.Stream.WriteAsync(new byte[1]);
                await session.Stream.FlushAsync();
                var n = await session.Stream.ReadAsync(new byte[1]).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
                if (n == 0) throw new IOException("closed by peer");
            });
        }
        catch (Exception e) when (e is AuthenticationException or IOException) { /* refused during the handshake */ }
    }

    [Fact]
    public async Task An_impostor_presenting_a_different_key_than_the_pinned_one_is_refused()
    {
        var (laptop, _, _) = _ids.Create();
        var (realPhone, _, _) = _ids.Create();
        var (impostor, _, _) = _ids.Create();
        var (a, b) = await SocketPairAsync();

        var accept = SecureChannel.AcceptAsync(b, impostor, _ => true);
        var connect = SecureChannel.ConnectAsync(a, laptop, fp => fp == realPhone.Fingerprint);

        // What matters is that the laptop refuses. Whether the impostor's own handshake call reports the
        // failure, or only its first read does, depends on the TLS version.
        await Assert.ThrowsAsync<AuthenticationException>(() => connect.WaitAsync(TimeSpan.FromSeconds(15)));
        try { (await accept.WaitAsync(TimeSpan.FromSeconds(15))).Stream.Dispose(); } catch { /* refused */ }
    }

    [Fact]
    public void The_pairing_code_is_the_same_on_both_devices_and_changes_with_either_key()
    {
        var (a, _, _) = _ids.Create();
        var (b, _, _) = _ids.Create();
        var (c, _, _) = _ids.Create();

        var code = PairingCode.Compute(a.Fingerprint, b.Fingerprint);
        Assert.Equal(code, PairingCode.Compute(b.Fingerprint, a.Fingerprint));
        Assert.Matches("^[0-9]{6}$", code);
        Assert.NotEqual(code, PairingCode.Compute(a.Fingerprint, c.Fingerprint));
    }

    [Fact]
    public void The_trust_list_survives_a_restart_and_forgets_on_request()
    {
        var path = Path.Combine(_ids.Root, Guid.NewGuid().ToString("N"), "trusted.json");
        using (var store = new TrustStore(path))
        {
            store.Trust(new TrustedDevice("phone-1", "Pixel", "AA11", DateTimeOffset.UtcNow));
            store.Trust(new TrustedDevice("phone-2", "Galaxy", "BB22", DateTimeOffset.UtcNow));
            store.Trust(new TrustedDevice("phone-1", "Pixel", "CC33", DateTimeOffset.UtcNow)); // paired again with a new key
        }
        using (var store = new TrustStore(path))
        {
            Assert.False(store.IsTrusted("AA11"));  // the old key of phone-1 was replaced
            Assert.True(store.IsTrusted("cc33"));   // fingerprints compare without regard to case
            Assert.Equal(2, store.All.Count);
            Assert.True(store.Forget("phone-2"));
            Assert.False(store.Forget("phone-2"));
        }
        using (var store = new TrustStore(path)) Assert.Equal("phone-1", Assert.Single(store.All).DeviceId);
    }

    [Fact]
    public void A_damaged_trust_file_trusts_nobody()
    {
        var path = Path.Combine(_ids.Root, Guid.NewGuid().ToString("N") + ".json");
        Directory.CreateDirectory(_ids.Root);
        File.WriteAllText(path, "{ not json");
        using var store = new TrustStore(path);
        Assert.Empty(store.All);
        Assert.False(store.IsTrusted("AA11"));
    }

    [Fact]
    public async Task Readers_are_never_blocked_or_confused_by_a_concurrent_writer()
    {
        var path = Path.Combine(_ids.Root, Guid.NewGuid().ToString("N"), "trusted.json");
        using var store = new TrustStore(path);
        store.Trust(new TrustedDevice("fixed", "Fixed", "F1XED", DateTimeOffset.UtcNow));
        using var stop = new CancellationTokenSource();

        var readers = Enumerable.Range(0, 6).Select(_ => Blocking.Run(() =>
        {
            long reads = 0;
            while (!stop.IsCancellationRequested) { Assert.True(store.IsTrusted("F1XED")); reads++; }
            return reads;
        })).ToArray();
        var writer = Blocking.Run(() =>
        {
            for (var i = 0; i < 100; i++)
            {
                store.Trust(new TrustedDevice($"d{i}", "x", $"FP{i}", DateTimeOffset.UtcNow));
                if (i % 2 == 0) store.Forget($"d{i}");
            }
        });

        await writer.WaitAsync(TimeSpan.FromSeconds(30));
        stop.Cancel();
        var total = (await Task.WhenAll(readers)).Sum();
        Assert.True(total > 0);
        Assert.Equal(51, store.All.Count); // "fixed" plus the 50 odd-numbered devices
    }
}
