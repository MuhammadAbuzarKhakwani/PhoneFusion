using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using PhoneFusion.Core.Security;
using PhoneFusion.Protocol.V1;
using PhoneFusion.Transfer.Files;
using PhoneFusion.Transfer.Memory;
using PhoneFusion.Transfer.Scheduling;

namespace PhoneFusion.Tests;

public sealed class FileChannelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pf-files-" + Guid.NewGuid().ToString("N"));
    private readonly string _source, _destination;
    private static readonly TransferOptions Small = new() { ChunkSize = 16 * 1024, CheckpointEveryChunks = 4 };
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    public FileChannelTests()
    {
        _source = Directory.CreateDirectory(Path.Combine(_root, "source")).FullName;
        _destination = Path.Combine(_root, "destination");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* best effort */ }
    }

    private string MakeFile(string name, int size, int seed = 1)
    {
        var data = new byte[size];
        new Random(seed).NextBytes(data);
        var path = Path.Combine(_source, name);
        File.WriteAllBytes(path, data);
        return path;
    }

    private static async Task<(Stream[] Sender, Stream[] Receiver)> ConnectAsync(int count)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var sender = new Stream[count];
        var receiver = new Stream[count];
        for (var i = 0; i < count; i++)
        {
            var client = new TcpClient { NoDelay = true };
            var connecting = client.ConnectAsync(IPAddress.Loopback, port);
            var accepted = await listener.AcceptTcpClientAsync();
            await connecting;
            accepted.NoDelay = true;
            sender[i] = client.GetStream();
            receiver[i] = accepted.GetStream();
        }
        listener.Stop();
        return (sender, receiver);
    }

    private static void Close(params Stream[][] groups)
    {
        foreach (var stream in groups.SelectMany(g => g)) stream.Dispose();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task Files_arrive_intact_under_their_own_names(int connectionCount)
    {
        var files = new[]
        {
            MakeFile("video.bin", 16 * 1024 * 40 + 777, seed: 1),  // partial last chunk
            MakeFile("photo.jpg", 5000, seed: 2),                   // smaller than one chunk
            MakeFile("empty.txt", 0),
            MakeFile("exact.dat", 16 * 1024 * 3, seed: 3),          // exact multiple of the chunk size
        };
        var (s, r) = await ConnectAsync(connectionCount);
        FileOffer? seen = null;

        var receiving = FileReceiver.ReceiveAsync(r, _destination, offer => { seen = offer; return true; }, Small);
        var sent = await FileSender.SendAsync(s, files.Select(f => new OutgoingFile(f)).ToList(), Small).WaitAsync(Limit);
        var received = await receiving.WaitAsync(Limit);
        Close(s, r);

        Assert.True(sent.Accepted);
        Assert.Equal(4, seen!.Files.Count);
        Assert.Equal(files.Sum(f => new FileInfo(f).Length), sent.BytesSent);
        Assert.Equal(0, sent.BytesSkipped);
        foreach (var file in files)
        {
            var arrived = Path.Combine(_destination, Path.GetFileName(file));
            Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(arrived));
        }
        // Both ends agree on each file's hash, and no working files are left behind.
        Assert.Equal(sent.Files.OrderBy(f => f.Name).Select(f => f.FileHashHex), received.Files.OrderBy(f => f.Name).Select(f => f.FileHashHex));
        Assert.All(sent.Files, f => Assert.True(f.Ok));
        Assert.Equal(4, Directory.GetFiles(_destination).Length);
        Assert.All(sent.Schedule, job => Assert.True(job.IsDone));
    }

    [Fact]
    public async Task Declining_leaves_nothing_on_disk()
    {
        var file = MakeFile("unwanted.bin", 200_000);
        var (s, r) = await ConnectAsync(2);

        var receiving = FileReceiver.ReceiveAsync(r, _destination, _ => false, Small);
        var sent = await FileSender.SendAsync(s, [new OutgoingFile(file)], Small).WaitAsync(Limit);
        var received = await receiving.WaitAsync(Limit);
        Close(s, r);

        Assert.False(sent.Accepted);
        Assert.False(received.Accepted);
        Assert.False(Directory.Exists(_destination));
    }

    [Fact]
    public async Task An_interrupted_transfer_resumes_without_starting_again()
    {
        var file = MakeFile("big.bin", 16 * 1024 * 200);
        var size = new FileInfo(file).Length;
        var final = Path.Combine(_destination, "big.bin");

        // First attempt: the link drops once about a third has been delivered.
        var (s1, r1) = await ConnectAsync(2);
        var firstReceive = FileReceiver.ReceiveAsync(r1, _destination, _ => true, Small);
        var dropped = false;
        var progress = new SyncProgress(bytes =>
        {
            if (bytes < size / 3 || dropped) return;
            dropped = true;
            foreach (var stream in s1) ((NetworkStream)stream).Socket.Close(0); // like walking out of range
        });
        await Assert.ThrowsAnyAsync<Exception>(() => FileSender.SendAsync(s1, [new OutgoingFile(file)], Small, progress: progress).WaitAsync(Limit));
        await Assert.ThrowsAnyAsync<Exception>(() => firstReceive.WaitAsync(Limit));
        Close(s1, r1);

        Assert.False(File.Exists(final));                       // nothing published under the real name
        Assert.True(File.Exists(final + ".part"));
        Assert.True(File.Exists(final + ".part.resume"));

        // Second attempt on fresh connections.
        var (s2, r2) = await ConnectAsync(2);
        var secondReceive = FileReceiver.ReceiveAsync(r2, _destination, _ => true, Small);
        var sent = await FileSender.SendAsync(s2, [new OutgoingFile(file)], Small).WaitAsync(Limit);
        await secondReceive.WaitAsync(Limit);
        Close(s2, r2);

        Assert.True(sent.BytesSkipped > 0, "the second attempt should not resend verified chunks");
        Assert.Equal(size, sent.BytesSent + sent.BytesSkipped);
        Assert.True(sent.BytesSent < size);
        Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(final));
        Assert.False(File.Exists(final + ".part"));
        Assert.False(File.Exists(final + ".part.resume"));
    }

    [Fact]
    public async Task A_file_that_changed_since_the_first_attempt_is_sent_again_from_the_start()
    {
        var file = MakeFile("doc.bin", 16 * 1024 * 60, seed: 1);
        var (s1, r1) = await ConnectAsync(1);
        var firstReceive = FileReceiver.ReceiveAsync(r1, _destination, _ => true, Small);
        var dropped = false;
        var progress = new SyncProgress(bytes =>
        {
            if (bytes < 16 * 1024 * 20 || dropped) return;
            dropped = true;
            ((NetworkStream)s1[0]).Socket.Close(0);
        });
        await Assert.ThrowsAnyAsync<Exception>(() => FileSender.SendAsync(s1, [new OutgoingFile(file)], Small, progress: progress).WaitAsync(Limit));
        await Assert.ThrowsAnyAsync<Exception>(() => firstReceive.WaitAsync(Limit));
        Close(s1, r1);

        MakeFile("doc.bin", 16 * 1024 * 60, seed: 2); // same size, different content and time
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(5));

        var (s2, r2) = await ConnectAsync(1);
        var secondReceive = FileReceiver.ReceiveAsync(r2, _destination, _ => true, Small);
        var sent = await FileSender.SendAsync(s2, [new OutgoingFile(file)], Small).WaitAsync(Limit);
        await secondReceive.WaitAsync(Limit);
        Close(s2, r2);

        Assert.Equal(0, sent.BytesSkipped);
        Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(Path.Combine(_destination, "doc.bin")));
    }

    [Fact]
    public async Task Data_damaged_on_the_way_is_rejected_and_never_published()
    {
        var file = MakeFile("fragile.bin", 16 * 1024 * 30);
        var (s, r) = await ConnectAsync(1);
        s[0] = new CorruptingStream(s[0], corruptAfterBytes: 16 * 1024 * 10);

        var receiving = FileReceiver.ReceiveAsync(r, _destination, _ => true, Small);
        var sendError = await Assert.ThrowsAnyAsync<Exception>(() => FileSender.SendAsync(s, [new OutgoingFile(file)], Small).WaitAsync(Limit));
        var receiveError = await Assert.ThrowsAsync<IOException>(() => receiving.WaitAsync(Limit));
        Close(s, r);

        Assert.Contains("checksum", receiveError.Message);
        Assert.Contains("checksum", sendError.Message);       // the sender is told why
        Assert.False(File.Exists(Path.Combine(_destination, "fragile.bin")));
    }

    [Theory]
    [InlineData("..\\..\\evil.txt", "evil.txt")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("C:\\Windows\\System32\\drivers\\x.sys", "x.sys")]
    [InlineData("a<b>c?.txt", "a_b_c_.txt")]
    [InlineData("...", "file")]
    [InlineData("", "file")]
    public void A_hostile_file_name_cannot_escape_the_destination_folder(string offered, string expected)
    {
        Assert.Equal(expected, FileReceiver.Sanitise(offered));
    }

    [Fact]
    public async Task An_existing_file_is_never_overwritten()
    {
        var file = MakeFile("notes.txt", 1000, seed: 5);
        Directory.CreateDirectory(_destination);
        File.WriteAllText(Path.Combine(_destination, "notes.txt"), "already here");
        var (s, r) = await ConnectAsync(1);

        var receiving = FileReceiver.ReceiveAsync(r, _destination, _ => true, Small);
        await FileSender.SendAsync(s, [new OutgoingFile(file)], Small).WaitAsync(Limit);
        var received = await receiving.WaitAsync(Limit);
        Close(s, r);

        Assert.Equal("already here", File.ReadAllText(Path.Combine(_destination, "notes.txt")));
        Assert.EndsWith("notes (1).txt", received.Files[0].Path);
        Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(received.Files[0].Path));
    }

    [Fact]
    public async Task An_urgent_file_overtakes_a_large_one_already_in_progress()
    {
        var big = MakeFile("big.bin", 16 * 1024 * 300, seed: 1);
        var urgent = MakeFile("urgent.pdf", 16 * 1024 * 4, seed: 2);
        var (s, r) = await ConnectAsync(1);
        var options = Small with { Policy = () => new PriorityWithAgeing(double.PositiveInfinity) };

        var receiving = FileReceiver.ReceiveAsync(r, _destination, _ => true, options);
        var sent = await FileSender.SendAsync(s, [new OutgoingFile(big), new OutgoingFile(urgent, Priority: 10)], options).WaitAsync(Limit);
        await receiving.WaitAsync(Limit);
        Close(s, r);

        var bigJob = sent.Schedule.Single(j => j.Job.Name == "big.bin");
        var urgentJob = sent.Schedule.Single(j => j.Job.Name == "urgent.pdf");
        Assert.True(urgentJob.Completion < bigJob.Completion, "the scheduler should have sent the urgent file first");
    }

    [Fact]
    public async Task A_slow_receiver_holds_the_sender_to_its_fixed_memory_pool()
    {
        var file = MakeFile("steady.bin", 16 * 1024 * 150);
        var (s, r) = await ConnectAsync(2);
        var senderPool = new BufferPool(6, Small.ChunkSize);
        var slow = new SyncProgress(_ => Thread.Sleep(2)); // the receiver takes its time over every chunk

        var receiving = FileReceiver.ReceiveAsync(r, _destination, _ => true, Small with { CreditWindow = 2 }, progress: slow);
        await FileSender.SendAsync(s, [new OutgoingFile(file)], Small, senderPool).WaitAsync(Limit);
        await receiving.WaitAsync(Limit);
        Close(s, r);

        Assert.True(senderPool.PeakInUse <= 6);
        Assert.True(senderPool.Waits > 0, "back-pressure should have made the reader wait for a buffer");
        Assert.Equal(0, senderPool.InUse);
        Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(Path.Combine(_destination, "steady.bin")));
    }

    /// <summary>Calls back on the reporting thread, unlike Progress&lt;T&gt;, which posts to the thread pool.</summary>
    private sealed class SyncProgress(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }

    /// <summary>Flips one bit in the first large write after a given number of bytes, like a faulty link.</summary>
    private sealed class CorruptingStream(Stream inner, long corruptAfterBytes) : Stream
    {
        private long _written;
        private bool _done;

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (!_done && _written >= corruptAfterBytes && buffer.Length > 1024)
            {
                _done = true;
                var copy = buffer.ToArray();
                copy[copy.Length / 2] ^= 0x01;
                inner.Write(copy);
            }
            else inner.Write(buffer);
            _written += buffer.Length;
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default) => inner.WriteAsync(buffer, token);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) => inner.ReadAsync(buffer, token);
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken token) => inner.FlushAsync(token);
        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
    }
}

/// <summary>The whole stack together: mutual TLS underneath, the file channel on top.</summary>
public class EncryptedFileChannelTests : IClassFixture<IdentityFixture>
{
    private readonly IdentityFixture _ids;
    public EncryptedFileChannelTests(IdentityFixture ids) => _ids = ids;

    [Fact]
    public async Task A_file_crosses_an_encrypted_authenticated_connection_intact()
    {
        var (laptop, _, _) = _ids.Create();
        var (phone, _, _) = _ids.Create();
        var root = Directory.CreateDirectory(Path.Combine(_ids.Root, Guid.NewGuid().ToString("N"))).FullName;
        var source = Path.Combine(root, "holiday.mp4");
        var data = RandomNumberGenerator.GetBytes(3 * 1024 * 1024 + 99);
        File.WriteAllBytes(source, data);

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var client = new TcpClient();
        var connecting = client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        var accepted = await listener.AcceptTcpClientAsync();
        await connecting;
        listener.Stop();

        var accepting = SecureChannel.AcceptAsync(accepted.GetStream(), phone, fp => fp == laptop.Fingerprint);
        var laptopSide = await SecureChannel.ConnectAsync(client.GetStream(), laptop, fp => fp == phone.Fingerprint);
        var phoneSide = await accepting;

        var options = new TransferOptions { ChunkSize = 256 * 1024 };
        var receiving = FileReceiver.ReceiveAsync([phoneSide.Stream], Path.Combine(root, "in"), _ => true, options);
        var sent = await FileSender.SendAsync([laptopSide.Stream], [new OutgoingFile(source)], options).WaitAsync(TimeSpan.FromSeconds(60));
        var received = await receiving.WaitAsync(TimeSpan.FromSeconds(60));
        laptopSide.Stream.Dispose(); phoneSide.Stream.Dispose();

        Assert.Equal(data, File.ReadAllBytes(received.Files[0].Path));
        Assert.Equal(sent.Files[0].FileHashHex, received.Files[0].FileHashHex);
    }
}
