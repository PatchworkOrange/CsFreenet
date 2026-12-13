using Freenet.Compat;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Freenet.Support.IO.Tests;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Crypt.Tests;

/// <summary>Converted from freenet.crypt.EncryptedRandomAccessBucketTest (testSerialize omitted: Java object serialization).</summary>
public class EncryptedRandomAccessBucketTest : BucketTestBase, IDisposable
{
    private static readonly MasterSecret secret = new();
    private static readonly EncryptedRandomAccessBufferType[] types = EncryptedRandomAccessBufferType.Values();
    private readonly string temporaryFolder = Directory.CreateTempSubdirectory("erabk").FullName;

    public void Dispose()
    {
        try { Directory.Delete(temporaryFolder, true); } catch (Exception) { }
    }

    protected override IBucket MakeBucket(long size) => new EncryptedRandomAccessBucket(types[0], new ArrayBucket(), secret);

    protected override void FreeBucket(IBucket bucket) => bucket.Free();

    private IRandomAccessBucket WriteIrregular(JavaRandom r, byte[] data)
    {
        var bucket = (IRandomAccessBucket)MakeBucket(data.Length);
        Stream os = bucket.GetOutputStream();
        r.NextBytes(data);
        for (int written = 0; written < data.Length;)
        {
            int toWrite = System.Math.Min(data.Length - written, 4095);
            os.Write(data, written, toWrite);
            written += toWrite;
        }
        os.Close();
        return bucket;
    }

    private static void ReadIrregular(IBucket bucket, byte[] data, int chunk)
    {
        Stream @is = bucket.GetInputStream();
        for (int moved = 0; moved < data.Length;)
        {
            int readBytes = System.Math.Min(data.Length - moved, chunk);
            var buf = new byte[readBytes];
            readBytes = @is.Read(buf);
            assertTrue(readBytes > 0);
            assertArrayEquals(data.AsSpan(moved, readBytes).ToArray(), buf.AsSpan(0, readBytes).ToArray());
            moved += readBytes;
        }
        @is.Close();
    }

    [Fact]
    public void TestIrregularWrites()
    {
        var data = new byte[1024 * 64 + 1];
        var bucket = WriteIrregular(new JavaRandom(6032405), data);
        ReadIrregular(bucket, data, 4095);
        bucket.Free();
    }

    [Fact]
    public void TestIrregularWritesNotOverlapping()
    {
        var data = new byte[1024 * 64 + 1];
        var bucket = WriteIrregular(new JavaRandom(6032405), data);
        ReadIrregular(bucket, data, 4093); // Co-prime with 4095
        bucket.Free();
    }

    [Fact]
    public void TestBucketToRAF()
    {
        var r = new JavaRandom(6032405);
        int length = 1024 * 64 + 1;
        var data = new byte[length];
        var bucket = WriteIrregular(r, data);
        ReadIrregular(bucket, data, 4095);
        ILockableRandomAccessBuffer raf = bucket.ToRandomAccessBuffer();
        assertEquals(length, raf.Size());
        var wrapped = new RAFBucket(raf);
        assertTrue(BucketTools.EqualBuckets(bucket, wrapped));
        for (int i = 0; i < 100; i++)
        {
            int end = length == 1 ? 1 : r.NextInt(length) + 1;
            int start = r.NextInt(end);
            RandomAccessBufferTestBase.CheckArraySectionEqualsReadData(data, raf, start, end, true);
        }
    }

    [Fact]
    public void TestStoreTo()
    {
        string tempFile = Path.Combine(temporaryFolder, "f");
        var buf = new byte[4096];
        var r = new JavaRandom(1267612);
        r.NextBytes(buf);
        var fb = new FileBucket(tempFile, false, false, false, true);
        var erab = new EncryptedRandomAccessBucket(types[0], fb, secret);
        Stream os = erab.GetOutputStream();
        os.Write(buf, 0, buf.Length);
        os.Close();
        var tmp = new byte[buf.Length];
        using (var dis0 = new DataInputStream(erab.GetInputStream())) dis0.ReadFully(tmp);
        assertArrayEquals(buf, tmp);
        var baos = new MemoryStream();
        var dos = new DataOutputStream(baos);
        erab.StoreTo(dos);
        dos.Close();
        var dis = new DataInputStream(new MemoryStream(baos.ToArray()));
        var restored = (EncryptedRandomAccessBucket)BucketTools.RestoreFrom(dis, null, null, secret);
        assertEquals(buf.Length, restored.Size());
        assertEquals(erab, restored);
        tmp = new byte[buf.Length];
        using (var dis1 = new DataInputStream(restored.GetInputStream())) dis1.ReadFully(tmp);
        assertArrayEquals(buf, tmp);
        restored.Free();
    }

    /// <summary>A bucket written as a stream reads back through EncryptedRandomAccessBuffer and vice versa: same format.</summary>
    [Fact]
    public void TestSameFormatAsBuffer()
    {
        var data = new byte[5000];
        new JavaRandom(3).NextBytes(data);
        var underlying = new ArrayBucket();
        var erab = new EncryptedRandomAccessBucket(types[1], underlying, secret);
        using (var os = erab.GetOutputStream()) os.Write(data);
        var raw = underlying.ToByteArray();
        var buffer = new EncryptedRandomAccessBuffer(types[1], new ByteArrayRandomAccessBuffer(raw), secret, false);
        var back = new byte[data.Length];
        buffer.Pread(0, back, 0, back.Length);
        assertArrayEquals(data, back);
    }
}

/// <summary>Converted from freenet.support.io.PaddedEphemerallyEncryptedBucketTest.</summary>
public class PaddedEphemerallyEncryptedBucketTest : BucketTestBase
{
    private readonly RandomSource strongPRNG = new DummyRandomSource(12345);
    private readonly JavaRandom weakPRNG = new DummyRandomSource(54321);

    protected override IBucket MakeBucket(long size)
    {
        var filenameGenerator = new FilenameGenerator(weakPRNG, false, null, "junit");
        var fileBucket = new TempFileBucket(filenameGenerator.MakeRandomFilename(), filenameGenerator);
        return new PaddedEphemerallyEncryptedBucket(fileBucket, 1024, strongPRNG, weakPRNG);
    }

    protected override void FreeBucket(IBucket bucket) => bucket.Free();
}

/// <summary>Converted from freenet.crypt.TrivialPaddedBucketTest.</summary>
public class TrivialPaddedBucketTest
{
    [Fact]
    public void TestSimple()
    {
        CheckSimple(4000, 4096);
        CheckSimple(1, 1024);
        CheckSimple((1 << 17) - 1, 1 << 17);
    }

    public void CheckSimple(int length, int expectedLength)
    {
        var input = new ArrayBucket();
        BucketTools.Fill(input, length);
        var copy = new ArrayBucket();
        var padded = new PaddedBucket(copy);
        BucketTools.Copy(input, padded);
        assertEquals(padded.Size(), input.Size());
        assertEquals(copy.Size(), expectedLength);
        assertTrue(BucketTools.EqualBuckets(input, padded));
        Stream aIn = input.GetInputStream();
        Stream bIn = copy.GetInputStream();
        assertTrue(FileUtil.EqualStreams(aIn, bIn, length));
    }
}
