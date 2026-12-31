using System.Text;

namespace PhoneFusion.Transfer.Send;

/// <summary>
/// The shell commands that put a file on the phone, and the quoting that makes a file name safe inside
/// them.
///
/// The problem: a file name chosen by a person ends up inside a command line run by the phone's shell.
/// A name such as  it's $(reboot).txt  must arrive as those characters and nothing else. Every name is
/// therefore wrapped in single quotes, inside which the shell gives no character a meaning; a single
/// quote in the name closes the quotes, adds an escaped quote and opens them again. Names the rule
/// cannot carry (control characters, path separators) are refused before anything is sent.
///
/// A file is written under a temporary name ending in ".pfpart" and renamed only after its SHA-256 has
/// been compared, so a half-written file never appears under the name the user expects.
/// </summary>
public static class PhoneShell
{
    public const string Folder = "/sdcard/Download/PhoneFusion";
    public const string PartSuffix = ".pfpart";
    private const int MaxNameBytes = 255 - 16; // room for the suffix and a " (999)" counter

    /// <summary>Wraps text in single quotes for the phone's shell. Refuses what quotes cannot carry.</summary>
    public static string Quote(string text)
    {
        foreach (var c in text)
            if (c < 0x20 || c == 0x7F) throw new ArgumentException("the text contains a control character, which cannot be passed to the phone safely");
        return "'" + text.Replace("'", "'\\''") + "'";
    }

    /// <summary>Why a file name cannot be sent, in words for the user; null if it can.</summary>
    public static string? WhyRefused(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "the name is empty";
        if (name is "." or "..") return "the name is not a file name";
        if (name.IndexOfAny(['/', '\\']) >= 0) return "the name contains a path separator";
        if (name.Any(c => c < 0x20 || c == 0x7F)) return "the name contains a control character";
        for (var i = 0; i < name.Length; i++)
        {
            if (char.IsHighSurrogate(name[i]) && i + 1 < name.Length && char.IsLowSurrogate(name[i + 1])) { i++; continue; }
            if (char.IsSurrogate(name[i])) return "the name contains a broken character";
        }
        if (Encoding.UTF8.GetByteCount(name) > MaxNameBytes) return "the name is too long for the phone";
        if (name.EndsWith(PartSuffix, StringComparison.OrdinalIgnoreCase)) return $"names ending in {PartSuffix} are kept for transfers in progress";
        return null;
    }

    /// <summary>"report.final.pdf" gives ("report.final", ".pdf"); ".profile" and "README" have no extension.</summary>
    public static (string Stem, string Extension) Split(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot <= 0 ? (name, "") : (name[..dot], name[dot..]);
    }

    /// <summary>The n-th alternative for a name that is taken: "photo (2).jpg".</summary>
    public static string Numbered(string name, int n)
    {
        var (stem, extension) = Split(name);
        return $"{stem} ({n}){extension}";
    }

    /// <summary>
    /// Picks a name that is free on the phone and claims it by creating the empty temporary file, in one
    /// command, so the choice cannot be overtaken between looking and creating. An existing file is
    /// never overwritten: the new one becomes "name (1).ext", "name (2).ext", ...
    /// Prints "PFNAME:" followed by the name chosen.
    /// </summary>
    public static string ReserveCommand(string name)
    {
        var (stem, extension) = Split(name);
        return $"mkdir -p {Quote(Folder)} && cd {Quote(Folder)} || exit 3; b={Quote(stem)}; e={Quote(extension)}; f=\"$b$e\"; i=1; " +
               $"while [ -e \"./$f\" ] || [ -e \"./$f{PartSuffix}\" ]; do f=\"$b ($i)$e\"; i=$((i+1)); [ $i -gt 999 ] && exit 4; done; " +
               $": > \"./$f{PartSuffix}\" || exit 5; printf 'PFNAME:%s\\n' \"$f\"";
    }

    public static string? ParseReserved(string output) =>
        output.Split('\n').Select(l => l.TrimEnd('\r')).FirstOrDefault(l => l.StartsWith("PFNAME:", StringComparison.Ordinal))?["PFNAME:".Length..];

    private static string Part(string remoteName) => Quote(Folder + "/" + remoteName + PartSuffix);
    private static string Final(string remoteName) => Quote(Folder + "/" + remoteName);

    /// <summary>The command given to "adb exec-in": everything written to its input becomes the temporary file.</summary>
    public static string WriteCommand(string remoteName) => $"cat > {Part(remoteName)}";

    /// <summary>
    /// Prints the SHA-256 of the temporary file. Found on the phone: "adb exec-in" can return a moment
    /// before the phone has written the last bytes, so the command first waits (up to 20 s) until the
    /// file has the expected size. If it never does, it prints "PFSIZE:" and the size it has.
    /// </summary>
    public static string HashCommand(string remoteName, long size) =>
        $"p={Part(remoteName)}; i=0; while [ \"$(stat -c %s \"$p\" 2>/dev/null)\" != \"{size}\" ]; do i=$((i+1)); " +
        "[ $i -gt 200 ] && { echo \"PFSIZE:$(stat -c %s \"$p\" 2>/dev/null)\"; exit 6; }; sleep 0.1; done; sha256sum < \"$p\"";

    /// <summary>The 64 hexadecimal digits "sha256sum" printed, in lower case; null if there are none.</summary>
    public static string? ParseHash(string output)
    {
        foreach (var line in output.Split('\n'))
        {
            var word = line.Trim().Split(' ', '\t')[0];
            if (word.Length == 64 && word.All(Uri.IsHexDigit)) return word.ToLowerInvariant();
        }
        return null;
    }

    /// <summary>Gives the verified file its real name. Refuses (exit 9) if that name has appeared meanwhile. Prints PFDONE.</summary>
    public static string CommitCommand(string remoteName) =>
        $"[ -e {Final(remoteName)} ] && exit 9; mv {Part(remoteName)} {Final(remoteName)} && [ -e {Final(remoteName)} ] && echo PFDONE";

    public static string DiscardCommand(string remoteName) => $"rm -f {Part(remoteName)}";
}

/// <summary>The far end of a transfer. The product's implementation runs ADB commands; the tests use a folder.</summary>
public interface IPhoneSink
{
    /// <summary>Whether a phone is connected and authorised right now.</summary>
    bool Available { get; }
    /// <summary>Claims a free name on the phone for a file that wants <paramref name="name"/>; returns the name claimed.</summary>
    string Reserve(string name);
    /// <summary>Starts the process whose input becomes the temporary file.</summary>
    IPhoneWriter OpenWriter(string remoteName, string label);
    /// <summary>The SHA-256 of the temporary file as the phone computes it, lower-case hexadecimal.</summary>
    string Hash(string remoteName, long size);
    /// <summary>Renames the temporary file to its real name.</summary>
    void Commit(string remoteName);
    /// <summary>Removes the temporary file. Returns false if that could not be done (the phone has gone).</summary>
    bool Discard(string remoteName);
}

/// <summary>One file being written on the phone: in the product, the pipe into an "adb exec-in" child process.</summary>
public interface IPhoneWriter
{
    int? ProcessId { get; }
    void Write(ReadOnlySpan<byte> data);
    /// <summary>Closes the input and waits for the far end to finish. Throws if it reports a failure.</summary>
    void Finish();
    /// <summary>Ends the far end at once. Safe to call from another thread and more than once.</summary>
    void Abort();
}
