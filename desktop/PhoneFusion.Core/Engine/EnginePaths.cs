namespace PhoneFusion.Core.Engine;

/// <summary>Locates the bundled, unmodified engine files (scrcpy client and ADB).</summary>
public sealed record EnginePaths(string Directory)
{
    public string Client => Path.Combine(Directory, "scrcpy.exe");
    public string Adb => Path.Combine(Directory, "adb.exe");

    public bool Exists => File.Exists(Client) && File.Exists(Adb);

    /// <summary>
    /// Looks for an "engine\win64" folder beside the application, then in each parent folder,
    /// so the same code works from an installed package and from a development build.
    /// </summary>
    public static EnginePaths? Find(string startDirectory)
    {
        for (var dir = new DirectoryInfo(startDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = new EnginePaths(Path.Combine(dir.FullName, "engine", "win64"));
            if (candidate.Exists) return candidate;
        }
        return null;
    }
}
