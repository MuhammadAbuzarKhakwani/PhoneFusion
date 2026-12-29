using PhoneFusion.Transfer.Memory;

/// <summary>
/// Synthetic block-access traces for the first run of E11. Each models one way the phone drive and the
/// quick panel are expected to be used. They are stand-ins: once the phone drive exists, real traces
/// recorded with <see cref="AccessTrace"/> replace them and are replayed through the same simulator.
/// </summary>
internal static class SyntheticTraces
{
    /// <summary>Thumbnail browsing: 2,000 images, popularity following Zipf's law (a few are opened again and again).</summary>
    public static BlockKey[] Gallery(int seed, int accesses = 30_000, int images = 2000)
    {
        var random = new Random(seed);
        var cumulative = new double[images];
        var sum = 0.0;
        for (var i = 0; i < images; i++) cumulative[i] = sum += 1.0 / (i + 1);
        var trace = new BlockKey[accesses];
        for (var n = 0; n < accesses; n++)
        {
            var pick = Array.BinarySearch(cumulative, random.NextDouble() * sum);
            if (pick < 0) pick = ~pick;
            trace[n] = new BlockKey($"thumb{Math.Min(pick, images - 1)}", 0);
        }
        return trace;
    }

    /// <summary>One 1,500-block file read in order, then read in order again.</summary>
    public static BlockKey[] Video(int blocks = 1500) =>
        Enumerable.Range(0, blocks * 2).Select(i => new BlockKey("video.mp4", i % blocks)).ToArray();

    /// <summary>Thumbnail browsing, interrupted every 400 accesses by a sequential scan of 150 blocks of a file never read again.</summary>
    public static BlockKey[] Mixed(int seed)
    {
        var browse = Gallery(seed, accesses: 24_000, images: 600);
        var trace = new List<BlockKey>(browse.Length + 10_000);
        var scan = 0;
        for (var i = 0; i < browse.Length; i++)
        {
            trace.Add(browse[i]);
            if (i % 400 != 399) continue;
            for (var block = 0; block < 150; block++) trace.Add(new BlockKey($"download{scan}.zip", block));
            scan++;
        }
        return trace.ToArray();
    }
}
