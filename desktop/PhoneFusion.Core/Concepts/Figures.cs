using System.Globalization;

namespace PhoneFusion.Core.Concepts;

/// <summary>How the dashboard writes quantities. One place, so every table agrees.</summary>
public static class Figures
{
    /// <summary>"0 B", "812 B", "4.2 KB", "31 MB", "1.25 GB". Decimal units, as file managers show.</summary>
    public static string Bytes(long bytes)
    {
        if (bytes < 0) bytes = 0;
        return bytes switch
        {
            < 1000 => $"{bytes} B",
            < 1_000_000 => Scaled(bytes / 1e3, "KB"),
            < 1_000_000_000 => Scaled(bytes / 1e6, "MB"),
            _ => Scaled(bytes / 1e9, "GB"),
        };
    }

    // Three significant figures at most: 4.21, 42.1, 421.
    private static string Scaled(double value, string unit) =>
        value.ToString(value < 10 ? "0.00" : value < 100 ? "0.0" : "0", CultureInfo.InvariantCulture) + " " + unit;

    /// <summary>"12 s", "4 min 05 s", "2 h 13 min".</summary>
    public static string Duration(TimeSpan time)
    {
        if (time < TimeSpan.Zero) time = TimeSpan.Zero;
        if (time.TotalSeconds < 60) return $"{(int)time.TotalSeconds} s";
        if (time.TotalMinutes < 60) return $"{(int)time.TotalMinutes} min {time.Seconds:00} s";
        return $"{(int)time.TotalHours} h {time.Minutes:00} min";
    }
}
