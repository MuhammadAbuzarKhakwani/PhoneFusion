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
    /// <summary>
    /// Every address the phone has been reached at (home network, its own hotspot, ...). The phone has a
    /// different address on each network; all of them are tried, so moving between networks needs no cable.
    /// </summary>
    public List<string> KnownAddresses { get; set; } = [];
    private int _turn;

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
        else if (cable is null && PhoneSerial is not null && now >= _nextConnect)
        {
            _nextConnect = now + 3_000;
            // A stale entry (the phone went away without saying so) blocks a new connection.
            if (wireless is not null && Address is not null) await adb.RunAsync(TimeSpan.FromSeconds(4), "disconnect", Address).ConfigureAwait(false);
            // One candidate per turn: the last address that worked, the others seen before, and the
            // laptop's own Wi-Fi gateway. That last one is the phone itself when the laptop has joined
            // the phone's hotspot, which gives a direct link with no router in between.
            string?[] candidates = [Address, .. KnownAddresses, HotspotAddress()];
            var list = candidates.Where(c => c is not null).Distinct().ToList();
            if (list.Count == 0) return;
            var candidate = list[_turn++ % list.Count]!;
            string answer;
            try { (_, answer) = await adb.RunAsync(TimeSpan.FromSeconds(4), "connect", candidate).ConfigureAwait(false); }
            catch (TimeoutException) { return; } // nothing at that address on this network: expected, not a problem
            if (!answer.Contains("connected to", StringComparison.OrdinalIgnoreCase)) return;
            // Something answered at that address. Make sure it is this phone and not another device.
            var (_, serial) = await adb.ShellAsync(candidate, "getprop ro.serialno", TimeSpan.FromSeconds(4)).ConfigureAwait(false);
            if (serial.Trim() != PhoneSerial)
            {
                await adb.RunAsync(TimeSpan.FromSeconds(4), "disconnect", candidate).ConfigureAwait(false);
                return;
            }
            if (candidate != Address || !KnownAddresses.Contains(candidate))
            {
                Log?.Invoke($"wireless: found the phone at {candidate}" + (candidate == HotspotAddress() ? " (direct link through the phone's hotspot)" : ""));
                Address = candidate;
                if (!KnownAddresses.Contains(candidate)) KnownAddresses.Add(candidate);
                Changed?.Invoke();
            }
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
        if (Address != address || PhoneSerial != cableSerial || !KnownAddresses.Contains(address))
        {
            Address = address;
            PhoneSerial = cableSerial;
            if (!KnownAddresses.Contains(address)) KnownAddresses.Add(address);
            Changed?.Invoke();
        }
        Log?.Invoke($"wireless: connected to the phone at {address}; the cable is no longer needed");
    }

    /// <summary>The gateway of the laptop's Wi-Fi connection: the phone, when the laptop is on the phone's hotspot.</summary>
    private static string? HotspotAddress()
    {
        try
        {
            foreach (var card in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (card.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211
                    || card.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                var gateway = card.GetIPProperties().GatewayAddresses
                    .FirstOrDefault(g => g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
                if (gateway is not null) return $"{gateway.Address}:{Port}";
            }
        }
        catch (System.Net.NetworkInformation.NetworkInformationException) { }
        return null;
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
