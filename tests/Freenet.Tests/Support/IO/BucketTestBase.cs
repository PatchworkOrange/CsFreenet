using Freenet.Compat;
using Freenet.Support.Api;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.IO.Tests;

/// <summary>
/// Converted from freenet.support.io.BucketTestBase. Java's InputStream.read(byte[]) returns -1 at
/// end of stream; .NET's Stream.Read returns 0, so those expectations are 0 here.
/// </summary>
public abstract class BucketTestBase
{
    protected byte[] DATA1 = [0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08];
    protected byte[] DATA2 = [0x70, 0x81, 0x92, 0xa3, 0xb4, 0xc5, 0xd6, 0xe7, 0xf8];

    protected abstract IBucket MakeBucket(long size);

    protected abstract void FreeBucket(IBucket bucket);

    [Fact]
    public void TestReadEmpty()
    {
        IBucket bucket = MakeBucket(3);
        try
        {
            assertEquals("Size-0", 0, bucket.Size());
            Stream os = bucket.GetOutputStream();
            os.Close();
            Stream @is = bucket.GetInputStream();
            var data = new byte[10];
            int read = @is.Read(data, 0, 10);
            @is.Close();
            assertEquals("Read-Empty", 0, read);
        }
        finally
        {
            FreeBucket(bucket);
        }
    }

    [Fact]
    public void TestReadExcess()
    {
        IBucket bucket = MakeBucket(System.Math.Max(DATA1.Length, DATA2.Length));
        try
        {
            assertEquals("Size-0", 0, bucket.Size());
            Stream os = bucket.GetOutputStream();
            os.Write([5]);
            os.Close();
            assertEquals("Read-Excess-Size", 1, bucket.Size());
            Stream @is = bucket.GetInputStream();
            var data = new byte[10];
            int read = @is.Read(data, 0, 10);
            assertEquals("Read-Excess", 1, read);
            assertEquals("Read-Excess-5", 5, data[0]);
            read = @is.Read(data, 0, 10);
            assertEquals("Read-Excess-EOF", 0, read);
            @is.Close();
        }
        finally
        {
            FreeBucket(bucket);
        }
    }

    [Fact]
    public void TestReadWrite()
    {
        IBucket bucket = MakeBucket(System.Math.Max(DATA1.Length, DATA2.Length));
        try
        {
            assertEquals("Size-0", 0, bucket.Size());
            Stream os = bucket.GetOutputStream();
            os.Write(DATA1);
            os.Close();
            assertEquals("Size-1", DATA1.Length, bucket.Size());
            Stream @is = bucket.GetInputStream();
            var data = new byte[DATA1.Length];
            int read = @is.Read(data, 0, DATA1.Length);
            @is.Close();
            assertEquals("SimpleRead-1-SIZE", DATA1.Length, read);
            assertArrayEquals("SimpleRead-1", DATA1, data);
            @is = bucket.GetInputStream();
            foreach (byte b in DATA1) assertEquals("SimpleRead-2", b, (byte)@is.ReadByte());
            assertEquals("SimpleRead-EOF0", 0, @is.Read(new byte[4]));
            assertEquals("SimpleRead-EOF1", -1, @is.ReadByte());
            assertEquals("SimpleRead-EOF2", -1, @is.ReadByte());
            @is.Close();
        }
        finally
        {
            FreeBucket(bucket);
        }
    }

    protected bool canOverwrite = true;

    [Fact]
    public void TestReuse()
    {
        if (!canOverwrite) return;
        IBucket bucket = MakeBucket(System.Math.Max(DATA1.Length, DATA2.Length));
        try
        {
            Stream os = bucket.GetOutputStream();
            os.Write(DATA1);
            os.Close();
            Stream @is = bucket.GetInputStream();
            var data = new byte[DATA1.Length];
            int read = @is.Read(data, 0, DATA1.Length);
            @is.Close();
            assertEquals("Read-1-SIZE", DATA1.Length, read);
            assertArrayEquals("Read-1", DATA1, data);

            os = bucket.GetOutputStream();
            os.Write(DATA2);
            os.Close();
            @is = bucket.GetInputStream();
            data = new byte[DATA2.Length];
            read = @is.Read(data, 0, DATA2.Length);
            @is.Close();
            assertEquals("Read-2-SIZE", DATA2.Length, read);
            assertArrayEquals("Read-2", DATA2, data);
        }
        finally
        {
            FreeBucket(bucket);
        }
    }

    [Fact]
    public void TestNegative()
    {
        IBucket bucket = MakeBucket(System.Math.Max(DATA1.Length, DATA2.Length));
        try
        {
            Stream os = bucket.GetOutputStream();
            os.WriteByte(0);
            os.WriteByte(unchecked((byte)-1));
            os.WriteByte(unchecked((byte)-2));
            os.WriteByte(123);
            os.Close();
            Stream @is = bucket.GetInputStream();
            assertEquals("Write-0", 0, @is.ReadByte());
            assertEquals("Write-1", 0xff, @is.ReadByte());
            assertEquals("Write-2", 0xfe, @is.ReadByte());
            assertEquals("Write-123", 123, @is.ReadByte());
            assertEquals("EOF", -1, @is.ReadByte());
            @is.Close();
        }
        finally
        {
            FreeBucket(bucket);
        }
    }

    protected static readonly byte[] DATA_LONG = MakeLong();

    private static byte[] MakeLong()
    {
        var d = new byte[32768 + 1]; // 32K + 1
        for (int i = 0; i < d.Length; i++) d[i] = (byte)i;
        return d;
    }

    [Fact]
    public void TestLargeData()
    {
        IBucket bucket = MakeBucket(DATA_LONG.Length * 16);
        try
        {
            Stream os = bucket.GetOutputStream();
            for (int i = 0; i < 16; i++) os.Write(DATA_LONG);
            os.Close();
            var @is = new DataInputStream(bucket.GetInputStream());
            for (int i = 0; i < 16; i++)
            {
                var buf = new byte[DATA_LONG.Length];
                @is.ReadFully(buf);
                assertArrayEquals("Read-Long", DATA_LONG, buf);
            }
            int read = @is.Read(new byte[1]);
            assertEquals("Read-Long-Size", 0, read);
            @is.Close();
        }
        finally
        {
            FreeBucket(bucket);
        }
    }
}

/// <summary>Converted from freenet.support.io.ArrayBucketTest.</summary>
public class ArrayBucketTest : BucketTestBase
{
    public ArrayBucketFactory abf = new();

    protected override IBucket MakeBucket(long size) => abf.MakeBucket(size);

    protected override void FreeBucket(IBucket bucket) => bucket.Free();
}

/// <summary>Converted from freenet.support.io.TempFileBucketTest.</summary>
public class TempFileBucketTest : BucketTestBase
{
    private readonly JavaRandom weakPRNG = new(12345);

    protected override IBucket MakeBucket(long size)
    {
        var filenameGenerator = new FilenameGenerator(weakPRNG, false, null, "junit");
        BaseFileBucket bfb = new TempFileBucket(filenameGenerator.MakeRandomFilename(), filenameGenerator);
        assertTrue("deleteOnFree", bfb.DeleteOnFreeForTest());
        return bfb;
    }

    protected override void FreeBucket(IBucket bucket)
    {
        string file = ((BaseFileBucket)bucket).GetFile();
        if (bucket.Size() != 0) assertTrue("TempFile not exist", File.Exists(file));
        bucket.Free();
        assertFalse("TempFile not deleted", File.Exists(file));
    }
}

/// <summary>A FileBucket (write to temp file, rename on close) passes the same tests.</summary>
public class FileBucketTest : BucketTestBase, IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("fbt").FullName;
    private int n;

    protected override IBucket MakeBucket(long size) => new FileBucket(Path.Combine(dir, "f" + n++), false, false, false, true);

    protected override void FreeBucket(IBucket bucket)
    {
        string file = ((BaseFileBucket)bucket).GetFile();
        bucket.Free();
        assertFalse(File.Exists(file));
    }

    [Fact]
    public void TestStoreToRestore()
    {
        var b = new FileBucket(Path.Combine(dir, "stored"), false, false, false, false);
        using (var os = b.GetOutputStream()) os.Write(DATA1);
        var ms = new MemoryStream();
        var dos = new DataOutputStream(ms);
        b.StoreTo(dos);
        dos.Flush();
        var restored = (FileBucket)BucketTools.RestoreFrom(new DataInputStream(new MemoryStream(ms.ToArray())), null, null, null);
        assertEquals(b, restored);
        assertArrayEquals(DATA1, BucketTools.ToByteArray(restored));
        IBucket[] parts = restored.Split(4);
        assertEquals(3, parts.Length);
        assertArrayEquals(new byte[] { 8 }, BucketTools.ToByteArray(parts[2]));
    }

    public void Dispose()
    {
        try { Directory.Delete(dir, true); } catch (Exception) { }
    }
}
