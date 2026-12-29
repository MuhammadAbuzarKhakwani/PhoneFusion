using System.Text.Json;

namespace PhoneFusion.Core.Security;

public sealed record TrustedDevice(string DeviceId, string Name, string Fingerprint, DateTimeOffset AddedAt);

/// <summary>
/// The devices this laptop has paired with, keyed by certificate fingerprint. Unknown keys are refused.
/// Guarded by a readers-writer lock: every incoming connection reads it, and reads must not queue behind
/// each other, while pairing and "forget this device" are rare writes that need exclusive access.
/// </summary>
public sealed class TrustStore : IDisposable
{
    private readonly string _path;
    private readonly ReaderWriterLockSlim _lock = new();
    private readonly Dictionary<string, TrustedDevice> _byFingerprint = new(StringComparer.OrdinalIgnoreCase);

    public TrustStore(string path)
    {
        _path = path;
        if (!File.Exists(path)) return;
        try
        {
            foreach (var device in JsonSerializer.Deserialize<List<TrustedDevice>>(File.ReadAllText(path)) ?? [])
                _byFingerprint[device.Fingerprint] = device;
        }
        catch (JsonException) { /* a damaged file means nobody is trusted, never that everybody is */ }
    }

    public IReadOnlyList<TrustedDevice> All
    {
        get
        {
            _lock.EnterReadLock();
            try { return _byFingerprint.Values.OrderBy(d => d.AddedAt).ToArray(); }
            finally { _lock.ExitReadLock(); }
        }
    }

    public TrustedDevice? Find(string fingerprint)
    {
        _lock.EnterReadLock();
        try { return _byFingerprint.GetValueOrDefault(fingerprint); }
        finally { _lock.ExitReadLock(); }
    }

    public bool IsTrusted(string fingerprint) => Find(fingerprint) is not null;

    public void Trust(TrustedDevice device)
    {
        _lock.EnterWriteLock();
        try
        {
            // One entry per device: pairing again after a reinstall replaces the old key.
            foreach (var old in _byFingerprint.Values.Where(d => d.DeviceId == device.DeviceId).ToArray())
                _byFingerprint.Remove(old.Fingerprint);
            _byFingerprint[device.Fingerprint] = device;
            Save();
        }
        finally { _lock.ExitWriteLock(); }
    }

    public bool Forget(string deviceId)
    {
        _lock.EnterWriteLock();
        try
        {
            var matches = _byFingerprint.Values.Where(d => d.DeviceId == deviceId).ToArray();
            foreach (var device in matches) _byFingerprint.Remove(device.Fingerprint);
            if (matches.Length > 0) Save();
            return matches.Length > 0;
        }
        finally { _lock.ExitWriteLock(); }
    }

    // Write to a temporary file and rename, so a crash mid-save cannot leave a half-written list.
    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_byFingerprint.Values.OrderBy(d => d.AddedAt)));
        File.Move(temp, _path, overwrite: true);
    }

    public void Dispose() => _lock.Dispose();
}
