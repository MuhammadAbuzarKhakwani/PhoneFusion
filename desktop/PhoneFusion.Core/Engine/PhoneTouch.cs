using System.Globalization;
using System.Text;
using PhoneFusion.Core.Supervision;

namespace PhoneFusion.Core.Engine;

/// <summary>
/// Sends finger touches to the phone through the agent's touch injector, which runs on the phone as the
/// shell user. Used for two-finger touchpad swipes: nothing on the laptop's own pointer is moved.
/// </summary>
public sealed class PhoneTouch(SessionSupervisor supervisor, PhonePackages packages)
{
    private SupervisedProcess? _process;
    private readonly object _write = new();

    /// <summary>The phone's screen size as last reported by the injector; null until it is ready.</summary>
    public (int Width, int Height)? Screen { get; private set; }
    public bool Ready => Screen is not null && _process?.Input is not null;

    public event Action<string>? Log;

    public async Task StartAsync(string serial)
    {
        if (_process is not null) return;
        await AgentFile.EnsureAsync(supervisor.Adb, serial, packages).ConfigureAwait(false);
        _process = supervisor.StartInteractive("touch", serial,
            $"CLASSPATH={PhonePackages.AgentOnPhone} app_process / com.phonefusion.agent.Main touch",
            line =>
            {
                var parts = line.Trim().Split(' ');
                if (parts.Length == 3 && parts[0] == "READY" && int.TryParse(parts[1], out var w) && int.TryParse(parts[2], out var h))
                {
                    Screen = (w, h);
                    Log?.Invoke($"touch injector ready, screen {w}x{h}");
                }
                else if (line.Length > 0) Log?.Invoke("touch injector: " + line.Trim());
            });
        _process.StateChanged += (_, state) => { if (state != SupervisedState.Running) Screen = null; };
    }

    /// <summary>Finger down, moved or lifted at a point given as fractions of the screen (0 to 1).</summary>
    public void Send(char action, double x, double y)
    {
        var stream = _process?.Input;
        if (stream is null) return;
        var line = string.Create(CultureInfo.InvariantCulture, $"{action} {Math.Clamp(x, 0, 1):0.####} {Math.Clamp(y, 0, 1):0.####}\n");
        try
        {
            lock (_write)
            {
                stream.Write(Encoding.ASCII.GetBytes(line));
                stream.Flush();
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { /* the injector is restarting */ }
    }
}

/// <summary>Keeps the agent package on the phone up to date without replacing a copy that is in use.</summary>
public static class AgentFile
{
    public static async Task EnsureAsync(Adb adb, string serial, PhonePackages packages)
    {
        // Pushing over a file that a running agent has loaded could break it, so push only when the
        // phone's copy really differs. Compared by SHA-256: comparing sizes was tried and failed, because
        // two different builds came out exactly the same size.
        if (await SameOnPhoneAsync(adb, serial, packages.Agent, PhonePackages.AgentOnPhone).ConfigureAwait(false)) return;
        var (code, pushed) = await adb.RunAsync(TimeSpan.FromSeconds(30), "-s", serial, "push", packages.Agent, PhonePackages.AgentOnPhone).ConfigureAwait(false);
        if (code != 0) throw new IOException("could not copy the agent to the phone: " + pushed.Trim());
    }

    /// <summary>Whether a file on the phone has the same contents as a file on the laptop.</summary>
    public static async Task<bool> SameOnPhoneAsync(Adb adb, string serial, string localPath, string phonePath)
    {
        if (string.IsNullOrEmpty(phonePath)) return false;
        var (_, output) = await adb.ShellAsync(serial, $"sha256sum \"{phonePath}\" 2>/dev/null").ConfigureAwait(false);
        var onPhone = output.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        await using var file = File.OpenRead(localPath);
        var local = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(file).ConfigureAwait(false));
        return onPhone.Length == 64 && onPhone.Equals(local, StringComparison.OrdinalIgnoreCase);
    }
}
