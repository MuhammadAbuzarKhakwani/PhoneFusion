using Google.Protobuf;
using PhoneFusion.Core.Native;
using PhoneFusion.Protocol;
using PhoneFusion.Protocol.V1;

namespace PhoneFusion.Tests;

public class AgentStreamTests
{
    private static StatsSample Sample(ulong time, int processes)
    {
        var sample = new StatsSample { TakenAtMs = time, MemTotalKb = 8_000_000, BatteryPercent = 80 };
        sample.Cores.Add(new CpuCore { Index = 0, BusyPercent = 12.5f });
        for (var i = 0; i < processes; i++) sample.Processes.Add(new ProcessInfo { Pid = (uint)(100 + i), Name = "process " + i, State = "sleeping" });
        return sample;
    }

    private static byte[] Delimited(params StatsSample[] samples)
    {
        var stream = new MemoryStream();
        foreach (var sample in samples) sample.WriteDelimitedTo(stream);
        return stream.ToArray();
    }

    [Theory]
    [InlineData(1)]      // one byte at a time: every prefix and message is split
    [InlineData(7)]
    [InlineData(4096)]
    [InlineData(1_000_000)]
    public void Messages_are_reassembled_whatever_the_piece_size(int pieceSize)
    {
        var bytes = Delimited(Sample(1, 0), Sample(2, 40), Sample(3, 300), Sample(4, 1));
        var reader = new DelimitedReader<StatsSample>(StatsSample.Parser);
        var got = new List<StatsSample>();
        for (var offset = 0; offset < bytes.Length; offset += pieceSize)
            got.AddRange(reader.Feed(bytes.AsSpan(offset, Math.Min(pieceSize, bytes.Length - offset))));

        Assert.Equal([1UL, 2UL, 3UL, 4UL], got.Select(s => s.TakenAtMs));
        Assert.Equal(300, got[2].Processes.Count);
        Assert.Equal("process 299", got[2].Processes[299].Name);
    }

    [Fact]
    public void An_absurd_length_prefix_is_refused()
    {
        var reader = new DelimitedReader<StatsSample>(StatsSample.Parser, maxMessageBytes: 1024);
        Assert.Throws<ProtocolException>(() => reader.Feed([0xFF, 0xFF, 0xFF, 0x7F])); // claims about 268 MB
    }

    [Fact]
    public async Task Binary_output_of_a_child_process_arrives_byte_for_byte()
    {
        // A stand-in for the agent: a child that writes delimited samples, including bytes such as 0x0A and
        // 0x0D that a text-mode pipe would mangle.
        var bytes = Delimited(Sample(10, 5), Sample(13, 60), Sample(0x0D0A, 2));
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".bin");
        await File.WriteAllBytesAsync(file, bytes);
        try
        {
            using var job = new JobObject();
            var reader = new DelimitedReader<StatsSample>(StatsSample.Parser);
            var got = new List<StatsSample>();
            using var child = ChildProcess.Start(
                new ProcessSpec(Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/c", "type", file]), job,
                onOutputBytes: data => { lock (got) got.AddRange(reader.Feed(data.Span)); });

            Assert.Equal(0, await child.Exited.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.Equal([10UL, 13UL, 0x0D0AUL], got.Select(s => s.TakenAtMs));
            Assert.Equal(60, got[1].Processes.Count);
        }
        finally { File.Delete(file); }
    }
}
