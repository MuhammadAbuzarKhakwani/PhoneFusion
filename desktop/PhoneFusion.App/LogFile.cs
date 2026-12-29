using System.IO;

namespace PhoneFusion.App;

/// <summary>
/// The diagnostic log: everything the supervisor and its child processes report, one file per day under
/// %LOCALAPPDATA%\PhoneFusion\logs. It stays on this computer; the user exports it if they choose to.
/// </summary>
public sealed class LogFile
{
    private readonly object _lock = new();
    public string Path { get; }

    public LogFile()
    {
        var directory = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhoneFusion", "logs");
        Directory.CreateDirectory(directory);
        Path = System.IO.Path.Combine(directory, $"phonefusion-{DateTime.Now:yyyy-MM-dd}.log");
        Write("app", "---- started ----");
    }

    public void Write(string source, string line)
    {
        try
        {
            lock (_lock) File.AppendAllText(Path, $"{DateTime.Now:HH:mm:ss.fff}  {source,-10}  {line}{Environment.NewLine}");
        }
        catch (IOException) { /* logging must never break the app */ }
    }
}
