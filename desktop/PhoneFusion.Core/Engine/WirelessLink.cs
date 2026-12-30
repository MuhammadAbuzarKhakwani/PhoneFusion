using System.Text.RegularExpressions;

namespace PhoneFusion.Core.Engine;

/// <summary>
/// Keeps the phone reachable over Wi-Fi.
///
/// The problem: the session ran over the USB cable only. The requirement is to use the phone from the
/// laptop with no cable, as long as both are on the same network.
///
/// How it is solved:
///   1. The first time the phone is seen on the cable, it is asked to accept ADB connections over the
///      network as well ("adb tcpip"), its Wi-Fi address is read, and the laptop connects to it.
///   2. The address is remembered. From then on the laptop keeps trying that address by itself, so the
///      phone connects whenever it is on the network: no cable, nothing to press.
///   3. While the Wi-Fi connection is up, the cable connection to the same phone is hidden from the rest
///      of the program. Everything then holds one stable connection, and plugging the cable in to charge
///      or pulling it out disturbs nothing.
///   4. If Wi-Fi drops while the cable is in, the cable connection is shown again and the session moves
///      to it.
///
/// Limits, stated plainly: the phone forgets step 1 when it restarts, so after a restart of the phone the
/// cable is needed once more. The connection is protected by the same key exchange as USB debugging: a
/// computer the phone has not approved gets a prompt on the phone, not access.
/// </summary>
public sealed partial class WirelessLink(Adb adb)
{
    public const int Port = 5555;

    /// <summary>Remembered network address of the phone, "address:port", or null before the first setup.</summary>
    public string? Address { get; set; }
    /// <summary>The cable serial number of the phone that <see cref="Address"/> belongs to.</summary>
    public string? PhoneSerial { get; set; }

    public event Action<string>? Log;
    /// <summary>The address or serial changed and should be saved.</summary>
    public event Action? Changed;

    private long _nextSetup, _nextConnect;
    private string? _lastProblem;

    /// <summary>
    /// Called with every fresh device list. Does at most one piece of connection work, then returns the
    /// list the rest of the program should see.
    /// </summary>
    public async Task<IReadOnlyList<AdbDevice>> UpdateAsync(IReadOnlyList<AdbDevice> devices)
    {
        try { await WorkAsync(devices).ConfigureAwait(false); }
        catch (Exception e) when (e is not OperationCanceledException) { Problem($"wireless: {e.Message}"); }
        return Filter(devices);
    }

    private async Task WorkAsync(IReadOnlyList<AdbDevice> devices)
    {
        var now = Environment.TickCount64;
        var wireless = devices.FirstOrDefault(d => d.Serial == Address);
        if (wireless?.State == DeviceState.Device) { _lastProblem = null; return; }

        var cable = devices.FirstOrDefault(d => !d.IsWireless && d.State == DeviceState.Device);
        if (cable is not null && now >= _nextSetup)
        {
            _nextSetup = now + 20_000;
            await SetUpAsync(cable.Serial, wireless is not null).ConfigureAwait(false);
        }
        else if (cable is null && Address is not null && now >= _nextConnect)
        {
            _nextConnect = now + 5_000;
            // A stale entry (the phone went away without saying so) blocks a new connection.
            if (wireless is not null) await adb.RunAsync(TimeSpan.FromSeconds(4), "disconnect", Address).ConfigureAwait(false);
            await adb.RunAsync(TimeSpan.FromSeconds(4), "connect", Address).ConfigureAwait(false);
        }
    }

    private async Task SetUpAsync(string cableSerial, bool stale)
    {
        var (_, addresses) = await adb.ShellAsync(cableSerial, "ip -f inet addr show wlan0").ConfigureAwait(false);
        var match = InetAddress().Match(addresses);
        if (!match.Success) { Problem("wireless: the phone is not on a Wi-Fi network; staying on the cable"); return; }
        var address = $"{match.Groups[1].Value}:{Port}";

        var (_, listening) = await adb.ShellAsync(cableSerial, "getprop service.adb.tcp.port").ConfigureAwait(false);
        if (listening.Trim() != Port.ToString())
        {
            Log?.Invoke("wireless: asking the phone to accept connections over Wi-Fi (the cable connection restarts once)");
            await adb.RunAsync(TimeSpan.FromSeconds(10), "-s", cableSerial, "tcpip", Port.ToString()).ConfigureAwait(false);
            await Task.Delay(3000).ConfigureAwait(false);
        }

        if (stale || (Address is not null && Address != address))
            await adb.RunAsync(TimeSpan.FromSeconds(4), "disconnect", Address ?? address).ConfigureAwait(false);
        var (_, answer) = await adb.RunAsync(TimeSpan.FromSeconds(8), "connect", address).ConfigureAwait(false);
        if (!answer.Contains("connected to", StringComparison.OrdinalIgnoreCase))
        {
            Problem($"wireless: could not reach the phone at {address} ({answer.Trim()}). Are the laptop and the phone on the same network?");
            return;
        }
        _lastProblem = null;
        if (Address != address || PhoneSerial != cableSerial)
        {
            Address = address;
            PhoneSerial = cableSerial;
            Changed?.Invoke();
        }
        Log?.Invoke($"wireless: connected to the phone at {address}; the cable is no longer needed");
    }

    /// <summary>Each distinct problem is reported once, not every few seconds.</summary>
    private void Problem(string text)
    {
        if (text == _lastProblem) return;
        _lastProblem = text;
        Log?.Invoke(text);
    }

    /// <summary>
    /// One entry per phone: the Wi-Fi connection when it is up, otherwise the cable. A Wi-Fi entry that
    /// is not usable is left out, so nothing waits on it.
    /// </summary>
    public IReadOnlyList<AdbDevice> Filter(IReadOnlyList<AdbDevice> devices)
    {
        if (Address is null) return devices;
        var wirelessUp = devices.Any(d => d.Serial == Address && d.State == DeviceState.Device);
        return [.. devices.Where(d => wirelessUp ? d.Serial != PhoneSerial : d.Serial != Address)];
    }

    /// <summary>The name a phone is known by whichever way it is connected: its cable serial number.</summary>
    public string StableName(string serial) => serial == Address && PhoneSerial is not null ? PhoneSerial : serial;

    [GeneratedRegex(@"inet (\d+\.\d+\.\d+\.\d+)/")]
    private static partial Regex InetAddress();
}
