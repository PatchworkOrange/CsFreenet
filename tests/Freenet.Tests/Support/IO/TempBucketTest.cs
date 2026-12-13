using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.IO.Tests;

/// <summary>Converted from freenet.support.io.TempBucketTest.TempBucketMigrationTest.</summary>
public class TempBucketMigrationTest
{
    internal const long MIN_DISK_SPACE = 2 * 1024 * 1024;
    internal static readonly MasterSecret secret = new();
    private readonly JavaRandom weakPRNG = new(12340);
    private readonly IExecutor exec = new SerialExecutor(NativeThread.NORM_PRIORITY);
    private readonly FilenameGenerator fg;

    public TempBucketMigrationTest()
    {
        fg = new FilenameGenerator(weakPRNG, false, null, "junit");
    }

    [Fact]
    public void TestRamLimitCreate()
    {
        var tbf = new TempBucketFactory(exec, fg, 16, 128, weakPRNG, false, MIN_DISK_SPACE, secret);
        int maxRamBucket = 128 / 16;
        var b = new TempBucketFactory.TempBucket[maxRamBucket + 1];
        for (int i = 0; i < maxRamBucket + 1; i++)
        {
            b[i] = (TempBucketFactory.TempBucket)tbf.MakeBucket(16);
            Stream os = b[i].GetOutputStream();
            os.Write(new byte[16]);
            os.Close();
        }
        try
        {
            assertTrue(b[0].IsRAMBucket());
            assertFalse(b[maxRamBucket].IsRAMBucket());
            b[0].Free();
            b[maxRamBucket].Free();
            b[0] = (TempBucketFactory.TempBucket)tbf.MakeBucket(8);
            b[maxRamBucket] = (TempBucketFactory.TempBucket)tbf.MakeBucket(8);
            assertTrue(b[0].IsRAMBucket());
            assertTrue(b[maxRamBucket].IsRAMBucket());
        }
        finally
        {
            foreach (IBucket bb in b) bb.Free();
        }
    }

    [Fact]
    public void TestWriteExcessConversionFactor()
    {
        var tbf = new TempBucketFactory(exec, fg, 16, 128, weakPRNG, false, MIN_DISK_SPACE, secret);
        var b = (TempBucketFactory.TempBucket)tbf.MakeBucket(16);
        try
        {
            assertTrue(b.IsRAMBucket());
            Stream os = b.GetOutputStreamUnbuffered();
            os.Write(new byte[16]);
            assertTrue(b.IsRAMBucket());
            for (int i = 0; i < TempBucketFactory.RAMBUCKET_CONVERSION_FACTOR - 1; i++) os.Write(new byte[16]);
            assertFalse(b.IsRAMBucket());
        }
        finally
        {
            b.Free();
        }
    }

    [Fact]
    public void TestWriteExcessLimit()
    {
        var tbf = new TempBucketFactory(exec, fg, 16, 17, weakPRNG, false, MIN_DISK_SPACE, secret);
        var b = (TempBucketFactory.TempBucket)tbf.MakeBucket(16);
        try
        {
            assertTrue(b.IsRAMBucket());
            Stream os = b.GetOutputStreamUnbuffered();
            os.Write(new byte[16]);
            assertTrue(b.IsRAMBucket());
            os.Write(new byte[2]);
            assertFalse(b.IsRAMBucket());
        }
        finally
        {
            b.Free();
        }
    }

    [Fact]
    public void TestConversionWhileReading()
    {
        var tbf = new TempBucketFactory(exec, fg, 1024, 65536, weakPRNG, false, MIN_DISK_SPACE, secret);
        var bucket = (TempBucketFactory.TempBucket)tbf.MakeBucket(64);
        Stream os = bucket.GetOutputStreamUnbuffered();
        os.Write(new byte[16]);
        Stream @is = bucket.GetInputStream();
        bucket.MigrateToDisk();
        var readTo = new byte[16];
        assertTrue(@is.Read(readTo, 0, 16) == 16);
        foreach (byte x in readTo) assertTrue(x == 0);
        @is.Close();
        os.Close();
        bucket.Free();
    }

    [Fact]
    public void TestBigConversionWhileReading()
    {
        var tbf = new TempBucketFactory(exec, fg, 4096, 65536, weakPRNG, false, MIN_DISK_SPACE, secret);
        var bucket = (TempBucketFactory.TempBucket)tbf.MakeBucket(2048);
        Stream os = bucket.GetOutputStreamUnbuffered();
        var data = new byte[2048];
        new JavaRandom(89).NextBytes(data);
        os.Write(data);
        Stream @is = bucket.GetInputStream();
        bucket.MigrateToDisk();
        var readTo = new byte[2048];
        new DataInputStream(@is, leaveOpen: true).ReadFully(readTo);
        assertArrayEquals(data, readTo);
        @is.Close();
        os.Close();
        bucket.Free();
    }
}

/// <summary>Converted from TempBucketTest.RealTempBucketTest_ (BucketTestBase over TempBuckets with various RAM limits).</summary>
public abstract class RealTempBucketTest : BucketTestBase
{
    private readonly RandomSource strongPRNG = new DummyRandomSource(12345);
    private readonly JavaRandom weakPRNG = new DummyRandomSource(54321);
    private readonly IExecutor exec = new SerialExecutor(NativeThread.NORM_PRIORITY);
    private readonly TempBucketFactory tbf;

    protected RealTempBucketTest(int maxRamSize, int maxTotalRamSize, bool encrypted)
    {
        var fg = new FilenameGenerator(weakPRNG, false, null, "junit");
        tbf = new TempBucketFactory(exec, fg, maxRamSize, maxTotalRamSize, weakPRNG, encrypted, TempBucketMigrationTest.MIN_DISK_SPACE, TempBucketMigrationTest.secret);
        canOverwrite = false;
    }

    protected override void FreeBucket(IBucket bucket) => bucket.Free();

    protected override IBucket MakeBucket(long size) => tbf.MakeBucket(1); // TempBucket allow resize
}

public class RealTempBucketTest_8_16_F : RealTempBucketTest { public RealTempBucketTest_8_16_F() : base(8, 16, false) { } }
public class RealTempBucketTest_64_128_F : RealTempBucketTest { public RealTempBucketTest_64_128_F() : base(64, 128, false) { } }
public class RealTempBucketTest_64k_128k_F : RealTempBucketTest { public RealTempBucketTest_64k_128k_F() : base(64 * 1024, 128 * 1024, false) { } }
public class RealTempBucketTest_8_16_T : RealTempBucketTest { public RealTempBucketTest_8_16_T() : base(8, 16, true) { } }
public class RealTempBucketTest_64k_128k_T : RealTempBucketTest { public RealTempBucketTest_64k_128k_T() : base(64 * 1024, 128 * 1024, true) { } }

/// <summary>Converted from freenet.support.io.TempBucketFactoryRAFBase (and its Encrypted/Plaintext subclasses).</summary>
public abstract class TempBucketFactoryRAFBase : RandomAccessBufferTestBase, IDisposable
{
    private static readonly int[] TEST_LIST = [0, 1, 32, 64, 32768, 1024 * 1024, 1024 * 1024 + 1];
    private static readonly int[] TEST_LIST_NOT_MIGRATED = [1, 32, 64, 1024, 2048, 4095];
    private readonly JavaRandom weakPRNG = new(12340);
    private readonly IExecutor exec = new SerialExecutor(NativeThread.NORM_PRIORITY);
    private readonly FilenameGenerator fg;
    private readonly TempBucketFactory factory;
    private readonly string temporaryFolder = Directory.CreateTempSubdirectory("tbfraf").FullName;
    internal static readonly MasterSecret secret = new();

    public abstract bool EnableCrypto();

    protected TempBucketFactoryRAFBase() : base(TEST_LIST)
    {
        fg = new FilenameGenerator(weakPRNG, true, Directory.CreateDirectory(Path.Combine(temporaryFolder, "d")).FullName, "temp-raf-test-");
        factory = new TempBucketFactory(exec, fg, 4096, 65536, weakPRNG, false, 1024 * 1024 * 2, secret);
        factory.SetEncryption(EnableCrypto());
        assertEquals(factory.GetRamUsed(), 0);
    }

    public void Dispose()
    {
        try
        {
            assertEquals(factory.GetRamUsed(), 0);
            assertEquals(Directory.GetFileSystemEntries(fg.GetDir()).Length, 0);
        }
        finally
        {
            try { Directory.Delete(temporaryFolder, true); } catch (Exception) { }
        }
    }

    protected override IRandomAccessBuffer Construct(long size) => factory.MakeRAF(size);

    [Fact]
    public void TestArrayMigration()
    {
        var r = new JavaRandom(21162506);
        foreach (int size in TEST_LIST_NOT_MIGRATED) InnerTestArrayMigration(size, r);
    }

    protected void InnerTestArrayMigration(int len, JavaRandom r)
    {
        if (len == 0) return;
        var buf = new byte[len];
        r.NextBytes(buf);
        IRandomAccessBuffer raf = Construct(len);
        var t = (TempBucketFactory.TempRandomAccessBuffer)raf;
        assertFalse(t.HasMigrated());
        assertEquals(factory.GetRamUsed(), len);
        t.MigrateToDisk();
        assertTrue(t.HasMigrated());
        assertEquals(factory.GetRamUsed(), 0);
        raf.Pwrite(0L, buf, 0, buf.Length);
        CheckArrayInner(buf, raf, len, r);
        raf.Close();
        raf.Free();
    }

    private TempBucketFactory.TempBucket MakeFilled(out byte[] buf, out JavaRandom r, bool close = true)
    {
        int len = 4095;
        r = new JavaRandom(21162101);
        var bucket = (TempBucketFactory.TempBucket)factory.MakeBucket(1024);
        buf = new byte[len];
        r.NextBytes(buf);
        Stream os = bucket.GetOutputStream();
        os.Write((byte[])buf.Clone());
        os.Close();
        assertTrue(bucket.IsRAMBucket());
        assertEquals(len, bucket.Size());
        return bucket;
    }

    private static string FileOf(TempBucketFactory.TempRandomAccessBuffer raf) => ((PooledFileRandomAccessBuffer)raf.GetUnderlying()).file;

    [Fact]
    public void TestBucketToRAFWhileArray()
    {
        var bucket = MakeFilled(out var buf, out var r);
        int len = buf.Length;
        var raf = (TempBucketFactory.TempRandomAccessBuffer)bucket.ToRandomAccessBuffer();
        bucket.GetInputStream().Close(); // Can read.
        Assert.ThrowsAny<IOException>(() => bucket.GetOutputStream()); // Cannot write.
        assertEquals(len, raf.Size());
        assertFalse(raf.HasMigrated());
        CheckArrayInner(buf, raf, len, r);
        // Now migrate to disk.
        raf.MigrateToDisk();
        string f = FileOf(raf);
        assertTrue(File.Exists(f));
        assertEquals(len, new FileInfo(f).Length);
        assertTrue(raf.HasMigrated());
        assertEquals(factory.GetRamUsed(), 0);
        CheckArrayInner(buf, raf, len, r);
        CheckBucket(bucket, buf);
        raf.Close();
        raf.Free();
        assertFalse(File.Exists(f));
    }

    [Fact]
    public void TestBucketToRAFCallTwiceArray()
    {
        var bucket = MakeFilled(out _, out _);
        var raf = (TempBucketFactory.TempRandomAccessBuffer)bucket.ToRandomAccessBuffer();
        assertTrue(raf != null);
        raf = (TempBucketFactory.TempRandomAccessBuffer)bucket.ToRandomAccessBuffer();
        assertTrue(raf != null);
        raf.Close();
        raf.Free();
    }

    [Fact]
    public void TestBucketToRAFCallTwiceFile()
    {
        var bucket = MakeFilled(out _, out _);
        assertTrue(bucket.MigrateToDisk());
        var raf = (TempBucketFactory.TempRandomAccessBuffer)bucket.ToRandomAccessBuffer();
        assertTrue(raf != null);
        raf = (TempBucketFactory.TempRandomAccessBuffer)bucket.ToRandomAccessBuffer();
        assertTrue(raf != null);
        raf.Close();
        raf.Free();
    }

    [Fact]
    public void TestBucketToRAFFreeBucketWhileArray()
    {
        var bucket = MakeFilled(out _, out _);
        bucket.GetInputStream().Close();
        bucket.Free();
        Assert.ThrowsAny<IOException>(() => bucket.ToRandomAccessBuffer());
    }

    [Fact]
    public void TestBucketToRAFFreeWhileArray()
    {
        var bucket = MakeFilled(out var buf, out _);
        bucket.GetInputStream().Close();
        var raf = (TempBucketFactory.TempRandomAccessBuffer)bucket.ToRandomAccessBuffer();
        bucket.Free();
        Assert.ThrowsAny<IOException>(() => raf.Pread(0, new byte[buf.Length], 0, buf.Length));
        Assert.ThrowsAny<IOException>(() => bucket.GetInputStream());
    }

    [Fact]
    public void TestBucketToRAFFreeWhileFile()
    {
        var bucket = MakeFilled(out var buf, out _);
        bucket.GetInputStream().Close();
        var raf = (TempBucketFactory.TempRandomAccessBuffer)bucket.ToRandomAccessBuffer();
        assertTrue(raf.MigrateToDisk());
        assertFalse(raf.MigrateToDisk());
        assertFalse(bucket.MigrateToDisk());
        assertTrue(raf.HasMigrated());
        string f = FileOf(raf);
        assertTrue(File.Exists(f));
        bucket.Free();
        assertFalse(File.Exists(f));
        Assert.ThrowsAny<IOException>(() => raf.Pread(0, new byte[buf.Length], 0, buf.Length));
        Assert.ThrowsAny<IOException>(() => bucket.GetInputStream());
    }

    [Fact]
    public void TestBucketToRAFFreeWhileFileFreeRAF()
    {
        var bucket = MakeFilled(out var buf, out _);
        bucket.GetInputStream().Close();
        var raf = (TempBucketFactory.TempRandomAccessBuffer)bucket.ToRandomAccessBuffer();
        raf.MigrateToDisk();
        assertTrue(raf.HasMigrated());
        string f = FileOf(raf);
        assertTrue(File.Exists(f));
        raf.Free();
        assertFalse(File.Exists(f));
        Assert.ThrowsAny<IOException>(() => raf.Pread(0, new byte[buf.Length], 0, buf.Length));
        Assert.ThrowsAny<IOException>(() =>
        {
            Stream @is = bucket.GetInputStream();
            @is.ReadByte(); // Tricky to make it fail on getInputStream(). FIXME.
        });
    }

    [Fact]
    public void TestBucketToRAFFreeWhileFileMigrateFirst()
    {
        var bucket = MakeFilled(out var buf, out _);
        bucket.GetInputStream().Close();
        bucket.MigrateToDisk();
        string f = GetFile(bucket);
        assertTrue(File.Exists(f));
        var raf = (TempBucketFactory.TempRandomAccessBuffer)bucket.ToRandomAccessBuffer();
        assertTrue(raf.HasMigrated());
        bucket.Free();
        assertFalse(File.Exists(f));
        Assert.ThrowsAny<IOException>(() => raf.Pread(0, new byte[buf.Length], 0, buf.Length));
        Assert.ThrowsAny<IOException>(() => bucket.GetInputStream());
    }

    private string GetFile(TempBucketFactory.TempBucket bucket)
    {
        if (!EnableCrypto()) return ((TempFileBucket)bucket.GetUnderlying()).GetFile();
        var erab = (EncryptedRandomAccessBucket)bucket.GetUnderlying();
        IRandomAccessBucket b = erab.GetUnderlying();
        if (b is PaddedRandomAccessBucket p) b = p.GetUnderlying();
        return ((TempFileBucket)b).GetFile();
    }

    private static void CheckBucket(TempBucketFactory.TempBucket bucket, byte[] buf)
    {
        var dis = new DataInputStream(bucket.GetInputStream());
        var cbuf = new byte[buf.Length];
        dis.ReadFully(cbuf);
        assertArrayEquals(buf, cbuf);
        dis.Close();
    }

    [Fact]
    public void TestBucketToRAFWhileFile()
    {
        var bucket = MakeFilled(out var buf, out var r);
        int len = buf.Length;
        bucket.MigrateToDisk();
        assertFalse(bucket.IsRAMBucket());
        string f = GetFile(bucket);
        assertTrue(File.Exists(f));
        assertEquals(new FileInfo(f).Length, EnableCrypto() ? 8192 : 4095);
        var raf = (TempBucketFactory.TempRandomAccessBuffer)bucket.ToRandomAccessBuffer();
        assertTrue(File.Exists(f));
        assertEquals(new FileInfo(f).Length, EnableCrypto() ? 8192 : 4095);
        assertEquals(len, raf.Size());
        CheckArrayInner(buf, raf, len, r);
        assertEquals(factory.GetRamUsed(), 0);
        CheckArrayInner(buf, raf, len, r);
        raf.Close();
        raf.Free();
        assertFalse(File.Exists(f));
    }

    [Fact]
    public void TestBucketToRAFFailure()
    {
        int len = 4095;
        var r = new JavaRandom(21162101);
        var bucket = (TempBucketFactory.TempBucket)factory.MakeBucket(1024);
        var buf = new byte[len];
        r.NextBytes(buf);
        Stream os = bucket.GetOutputStream();
        os.Write((byte[])buf.Clone());
        assertTrue(bucket.IsRAMBucket());
        Assert.ThrowsAny<IOException>(() => bucket.ToRandomAccessBuffer());
        os.Close();
        Stream @is = bucket.GetInputStream();
        Assert.ThrowsAny<IOException>(() => bucket.ToRandomAccessBuffer());
        @is.Close();
        var raf = (TempBucketFactory.TempRandomAccessBuffer)bucket.ToRandomAccessBuffer();
        Assert.ThrowsAny<IOException>(() => bucket.GetOutputStream()); // Cannot write.
        CheckBucket(bucket, buf);
        raf.Free();
    }

    private static void CheckArrayInner(byte[] buf, IRandomAccessBuffer raf, int len, JavaRandom r)
    {
        for (int i = 0; i < 100; i++)
        {
            int end = len == 1 ? 1 : r.NextInt(len) + 1;
            int start = r.NextInt(end);
            CheckArraySectionEqualsReadData(buf, raf, start, end, true);
        }
        CheckArraySectionEqualsReadData(buf, raf, 0, len, true);
        if (len > 1) CheckArraySectionEqualsReadData(buf, raf, 1, len - 1, true);
    }
}

public class TempBucketFactoryRAFEncryptedTest : TempBucketFactoryRAFBase
{
    public override bool EnableCrypto() => true;
}

public class TempBucketFactoryRAFPlaintextTest : TempBucketFactoryRAFBase
{
    public override bool EnableCrypto() => false;
}
