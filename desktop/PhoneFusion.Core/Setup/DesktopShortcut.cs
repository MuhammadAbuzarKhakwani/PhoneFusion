namespace PhoneFusion.Core.Setup;

/// <summary>
/// A shortcut to PhoneFusion on the user's own desktop, made only when asked for.
///
/// It is one ".lnk" file in a folder the user owns: no administrator rights, nothing in the registry,
/// and deleting the file undoes it completely. The file is the truth: whether a shortcut exists is
/// read from the folder each time, not remembered in the settings.
///
/// Windows writes the file itself, through its scripting shell object, so the shortcut is exactly
/// what "Send to, Desktop" would make.
/// </summary>
public sealed class DesktopShortcut(string folder, string name = "PhoneFusion")
{
    /// <summary>A shortcut on the signed-in user's desktop.</summary>
    public static DesktopShortcut ForCurrentUser() => new(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));

    public string FilePath { get; } = Path.Combine(folder, name + ".lnk");

    public bool Exists => File.Exists(FilePath);

    /// <summary>Creates the shortcut, or replaces one of the same name. The target must be an existing file.</summary>
    public void Create(string target, string description = "PhoneFusion: your phone on this computer")
    {
        if (!File.Exists(target)) throw new FileNotFoundException("The program to point the shortcut at was not found.", target);
        Directory.CreateDirectory(folder);
        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows' scripting shell is not available on this computer.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            var link = shell.CreateShortcut(FilePath);
            link.TargetPath = target;
            link.WorkingDirectory = Path.GetDirectoryName(target) ?? "";
            link.Description = description;
            link.Save();
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }

    /// <summary>What the shortcut points at; null if there is none.</summary>
    public string? Target
    {
        get
        {
            if (!Exists) return null;
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null) return null;
            dynamic shell = Activator.CreateInstance(shellType)!;
            try { return (string)shell.CreateShortcut(FilePath).TargetPath; }
            finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
        }
    }

    /// <summary>Deletes the shortcut. Returns false if there was none.</summary>
    public bool Remove()
    {
        if (!Exists) return false;
        File.Delete(FilePath);
        return true;
    }
}
