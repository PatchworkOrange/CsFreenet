using Freenet.Compat;
using Freenet.Support.Api;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.IO.Tests;

/// <summary>Converted from freenet.support.io.RandomAccessBufferTestBase.</summary>
public abstract class RandomAccessBufferTestBase
{
    protected readonly int[] sizeList;
    private readonly long[] fullSizeList;

    protected RandomAccessBufferTestBase(int[] allSmallTests)
    {
        sizeList = allSmallTests;
        fullSizeList = allSmallTests.Select(i => (long)i).ToArray();
    }

    protected RandomAccessBufferTestBase(int[] smallTests, long[] bigTests)
    {
        sizeList = smallTests;
        fullSizeList = bigTests;
    }

    protected abstract IRandomAccessBuffer Construct(long size);

    private void InnerTestSize(long sz)
    {
        IRandomAccessBuffer raf = Construct(sz);
        assertEquals(raf.Size(), sz);
        raf.Close();
        raf.Free();
    }

    [Fact]
    public void TestSize()
    {
        foreach (long size in fullSizeList) InnerTestSize(size);
    }

    private const int BUFFER_SIZE = 65536;

    [Fact]
    public void TestFormula()
    {
        var r = new JavaRandom(2126);
        foreach (long size in fullSizeList)
        {
            InnerTestFormula(size, r, offset => (byte)offset);
            InnerTestFormula(size, r, offset => (byte)(offset % 57));
        }
    }

    protected void InnerTestFormula(long sz, JavaRandom r, Func<long, byte> f)
    {
        IRandomAccessBuffer raf = Construct(sz);
        assertEquals(raf.Size(), sz);
        int x = 0;
        // Write and read back.
        while (x < sz)
        {
            int maxRead = (int)System.Math.Min(BUFFER_SIZE, sz - x);
            int toRead = maxRead == 1 ? 1 : r.NextInt(maxRead - 1) + 1;
            var buf = new byte[toRead];
            for (int i = 0; i < buf.Length; i++) buf[i] = f(i + x);
            raf.Pwrite(x, buf, 0, toRead);
            for (int i = 0; i < buf.Length; i++) buf[i] = (byte)~buf[i];
            raf.Pread(x, buf, 0, toRead);
            for (int i = 0; i < buf.Length; i++) assertEquals(buf[i], f(i + x));
            x += toRead;
        }
        raf.Close();
        raf.Free();
    }

    [Fact]
    public void TestWriteOverLimit()
    {
        var r = new JavaRandom(21092506);
        InnerTestWriteOverLimit(0L, 1);
        InnerTestWriteOverLimit(1, 1);
        InnerTestWriteOverLimit(1, 1024);
        for (int i = 0; i < 10; i++) InnerTestWriteOverLimit(1024 * 1024 + 1, r.NextInt(1024));
        InnerTestWriteOverLimit(1024 * 1024 + 1, 1024 * 1024);
        InnerTestWriteOverLimit(1024 * 1024 + 1, 1024 * 1024 + 2);
        foreach (long size in fullSizeList) InnerTestWriteOverLimit(size, 1024);
        foreach (int size in sizeList)
        {
            InnerTestWriteOverLimit(size, size);
            InnerTestWriteOverLimit(size, size + 1);
        }
    }

    private void InnerTestWriteOverLimit(long sz, int choppedBytes)
    {
        IRandomAccessBuffer raf = Construct(sz);
        assertEquals(raf.Size(), sz);
        long startAt = sz - choppedBytes;
        var buf = new byte[choppedBytes];
        if (sz != 0 && choppedBytes < sz)
        {
            if (startAt >= 0)
            {
                ReadWriteMustSucceed(raf, startAt, buf); // Read, write up to the end work.
            }
            else
            {
                try
                {
                    ReadWriteMustSucceed(raf, startAt, buf);
                    fail("Should fail to read at negative index");
                }
                catch (ArgumentException) { }
            }
        }
        if (startAt + 1 >= 0)
        {
            ReadWriteMustFail(raf, startAt + 1, buf); // Read, write over the end fail.
        }
        else
        {
            try
            {
                ReadWriteMustSucceed(raf, startAt + 1, buf);
                fail("Should fail to read at negative index");
            }
            catch (ArgumentException) { }
        }
        ReadWriteMustFail(raf, sz, buf); // Read, write at the end fail.
        ReadWriteMustFail(raf, sz + 1, buf); // One byte into end
        ReadWriteMustFail(raf, sz + 1025, buf); // 1KB in
        ReadWriteMustFail(raf, sz + buf.Length, buf);
        raf.Close();
        raf.Free();
    }

    private static void ReadWriteMustSucceed(IRandomAccessBuffer raf, long startAt, byte[] buf)
    {
        raf.Pread(startAt, buf, 0, buf.Length);
        raf.Pwrite(startAt, buf, 0, buf.Length);
    }

    private static void ReadWriteMustFail(IRandomAccessBuffer raf, long startAt, byte[] buf)
    {
        if (buf.Length == 0) return; // NOP.
        try
        {
            raf.Pread(startAt, buf, 0, buf.Length);
            fail("Must throw!");
        }
        catch (IOException) { }
        try
        {
            raf.Pwrite(startAt, buf, 0, buf.Length);
            fail("Must throw!");
        }
        catch (IOException) { }
    }

    [Fact]
    public void TestClose()
    {
        foreach (long size in fullSizeList) InnerTestClose(size);
    }

    protected virtual void InnerTestClose(long sz)
    {
        IRandomAccessBuffer raf = Construct(sz);
        raf.Close();
        var buf = new byte[(int)System.Math.Min(1024, sz)];
        // Java's RandomAccessFile throws IOException after close; .NET throws ObjectDisposedException (an InvalidOperationException).
        if (buf.Length > 0)
        {
            Assert.ThrowsAny<Exception>(() => raf.Pread(0, buf, 0, buf.Length));
            Assert.ThrowsAny<Exception>(() => raf.Pwrite(0, buf, 0, buf.Length));
        }
        raf.Free();
    }

    [Fact]
    public void TestArray()
    {
        var r = new JavaRandom(21162506);
        foreach (int size in sizeList) InnerTestArray(size, r, false);
    }

    protected void InnerTestArray(int len, JavaRandom r, bool readOnly)
    {
        if (len == 0) return;
        var buf = new byte[len];
        r.NextBytes(buf);
        IRandomAccessBuffer raf = Construct(len);
        raf.Pwrite(0L, buf, 0, buf.Length);
        for (int i = 0; i < 100; i++)
        {
            int end = len == 1 ? 1 : r.NextInt(len) + 1;
            int start = r.NextInt(end);
            CheckArraySectionEqualsReadData(buf, raf, start, end, readOnly);
        }
        CheckArraySectionEqualsReadData(buf, raf, 0, len, readOnly);
        if (len > 1) CheckArraySectionEqualsReadData(buf, raf, 1, len - 1, readOnly);
        raf.Close();
        raf.Free();
    }

    public static void CheckArraySectionEqualsReadData(byte[] buf, IRandomAccessBuffer raf, int start, int end, bool readOnly)
    {
        int len = end - start;
        if (len == 0) return;
        var tmp = new byte[len];
        raf.Pread(start, tmp, 0, len);
        for (int i = 0; i < len; i++) assertEquals(tmp[i], buf[start + i]);
        if (!readOnly) raf.Pwrite(start, buf, start, len);
        Array.Clear(tmp);
        raf.Pread(start, tmp, 0, len);
        for (int i = 0; i < len; i++) assertEquals(tmp[i], buf[start + i]);
    }
}

/// <summary>Converted from freenet.support.io.ByteArrayRandomAccessBufferTest.</summary>
public class ByteArrayRandomAccessBufferTest : RandomAccessBufferTestBase
{
    private static readonly int[] TEST_LIST = [0, 1, 32, 64, 32768, 1024 * 1024, 1024 * 1024 + 1];

    public ByteArrayRandomAccessBufferTest() : base(TEST_LIST) { }

    protected override IRandomAccessBuffer Construct(long size) => new ByteArrayRandomAccessBuffer(new byte[(int)size]);
}

/// <summary>Converted from freenet.support.io.RandomAccessFileWrapperTest (FileRandomAccessBuffer).</summary>
public class RandomAccessFileWrapperTest : RandomAccessBufferTestBase, IDisposable
{
    private static readonly int[] TEST_LIST = [0, 1, 32, 64, 32768, 1024 * 1024, 1024 * 1024 + 1];
    private readonly string temporaryFolder = Directory.CreateTempSubdirectory("rafw").FullName;

    public RandomAccessFileWrapperTest() : base(TEST_LIST) { }

    private string NewFile()
    {
        string f = Path.Combine(temporaryFolder, Guid.NewGuid().ToString("N"));
        File.WriteAllBytes(f, []);
        return f;
    }

    protected override IRandomAccessBuffer Construct(long size) => new FileRandomAccessBuffer(NewFile(), size, false);

    [Fact]
    public void TestStoreTo()
    {
        string tempFile = NewFile();
        var buf = new byte[4096];
        var r = new JavaRandom(1267612);
        r.NextBytes(buf);
        var rafw = new FileRandomAccessBuffer(tempFile, buf.Length, false);
        rafw.Pwrite(0, buf, 0, buf.Length);
        var tmp = new byte[buf.Length];
        rafw.Pread(0, tmp, 0, buf.Length);
        assertArrayEquals(buf, tmp);
        var baos = new MemoryStream();
        var dos = new DataOutputStream(baos);
        rafw.StoreTo(dos);
        dos.Close();
        rafw.Close();
        var dis = new DataInputStream(new MemoryStream(baos.ToArray()));
        var restored = (FileRandomAccessBuffer)BucketTools.RestoreRAFFrom(dis, null, null, null);
        assertEquals(buf.Length, restored.Size());
        assertEquals(rafw, restored);
        tmp = new byte[buf.Length];
        restored.Pread(0, tmp, 0, buf.Length);
        assertArrayEquals(buf, tmp);
        restored.Close();
        restored.Free();
    }

    public void Dispose()
    {
        try { Directory.Delete(temporaryFolder, true); } catch (Exception) { }
    }
}

/// <summary>Converted from freenet.support.io.PooledFileRandomAccessBufferTest.</summary>
public class PooledFileRandomAccessBufferTest : RandomAccessBufferTestBase, IDisposable
{
    private static readonly int[] TEST_LIST = [0, 1, 32, 64, 32768, 1024 * 1024, 1024 * 1024 + 1];
    private readonly string temporaryFolder = Directory.CreateTempSubdirectory("pfrab").FullName;
    private readonly JavaRandom r = new(222831072);
    private readonly PooledFileRandomAccessBuffer.FDTracker fds = new(100);

    public PooledFileRandomAccessBufferTest() : base(TEST_LIST) { }

    protected override IRandomAccessBuffer Construct(long size) => ConstructPooled(size);

    private PooledFileRandomAccessBuffer ConstructPooled(long size)
    {
        string f = FileUtil.CreateTempFile("test", ".tmp", Directory.CreateDirectory(Path.Combine(temporaryFolder, Guid.NewGuid().ToString("N"))).FullName);
        return new PooledFileRandomAccessBuffer(f, false, size, r.NextBoolean() ? r : null, -1, true, fds);
    }

    [Fact]
    public void TestSimplePooling()
    {
        foreach (int sz in TEST_LIST) InnerTestSimplePooling(sz);
    }

    private void InnerTestSimplePooling(int sz)
    {
        fds.SetMaxFDs(1);
        var a = ConstructPooled(sz);
        var b = ConstructPooled(sz);
        var buf1 = new byte[sz];
        var buf2 = new byte[sz];
        var rr = new JavaRandom(1153);
        rr.NextBytes(buf1);
        rr.NextBytes(buf2);
        a.Pwrite(0, buf1, 0, buf1.Length);
        b.Pwrite(0, buf2, 0, buf2.Length);
        var cmp1 = new byte[sz];
        var cmp2 = new byte[sz];
        a.Pread(0, cmp1, 0, cmp1.Length);
        b.Pread(0, cmp2, 0, cmp2.Length);
        assertTrue(cmp1.AsSpan().SequenceEqual(buf1));
        assertTrue(cmp2.AsSpan().SequenceEqual(buf2));
        a.Close();
        b.Close();
        a.Free();
        b.Free();
    }

    [Fact]
    public void TestLock()
    {
        int sz = 1024;
        fds.SetMaxFDs(1);
        assertEquals(fds.GetOpenFDs(), 0);
        assertEquals(fds.GetClosableFDs(), 0);
        var a = ConstructPooled(sz);
        var b = ConstructPooled(sz);
        assertEquals(fds.GetOpenFDs(), 1);
        assertEquals(fds.GetClosableFDs(), 1);
        assertFalse(a.IsLocked());
        assertFalse(b.IsLocked());
        RAFLock @lock = a.LockOpen();
        try
        {
            assertTrue(a.IsLocked());
            assertFalse(b.IsLocked());
            assertEquals(fds.GetOpenFDs(), 1);
            assertEquals(fds.GetClosableFDs(), 0);
        }
        finally
        {
            @lock.Unlock();
            assertFalse(a.IsLocked());
            assertEquals(fds.GetOpenFDs(), 1);
            assertEquals(fds.GetClosableFDs(), 1);
        }
        a.Close();
        b.Close();
        assertEquals(fds.GetOpenFDs(), 0);
        assertEquals(fds.GetClosableFDs(), 0);
        a.Free();
        b.Free();
    }

    [Fact]
    public void TestLocksB()
    {
        fds.SetMaxFDs(1);
        var a = ConstructPooled(0);
        var b = ConstructPooled(0);
        RAFLock @lock = b.LockOpen();
        @lock.Unlock();
        a.Close();
        b.Close();
        a.Free();
        b.Free();
        assertEquals(fds.GetOpenFDs(), 0);
        assertEquals(fds.GetClosableFDs(), 0);
    }

    [Fact]
    public void TestLockedNotClosable()
    {
        int sz = 1024;
        fds.SetMaxFDs(2);
        var a = ConstructPooled(sz);
        var b = ConstructPooled(sz);
        assertEquals(fds.GetOpenFDs(), 2);
        assertEquals(fds.GetClosableFDs(), 2);
        assertTrue(a.IsOpen());
        assertTrue(b.IsOpen());
        assertFalse(a.IsLocked());
        assertFalse(b.IsLocked());
        RAFLock la = a.LockOpen();
        assertEquals(fds.GetOpenFDs(), 2);
        assertEquals(fds.GetClosableFDs(), 1);
        RAFLock lb = b.LockOpen();
        assertEquals(fds.GetOpenFDs(), 2);
        assertEquals(fds.GetClosableFDs(), 0);
        la.Unlock();
        lb.Unlock();
        assertEquals(fds.GetOpenFDs(), 2);
        assertEquals(fds.GetClosableFDs(), 2);
        a.Close();
        b.Close();
    }

    [Fact]
    public void TestLockedNotClosableFromNotOpenFD()
    {
        int sz = 1024;
        fds.SetMaxFDs(2);
        var a = ConstructPooled(sz);
        var b = ConstructPooled(sz);
        assertEquals(fds.GetOpenFDs(), 2);
        assertEquals(fds.GetClosableFDs(), 2);
        assertTrue(a.IsOpen());
        assertTrue(b.IsOpen());
        a.CloseRAF();
        b.CloseRAF();
        assertFalse(a.IsLocked());
        assertFalse(b.IsLocked());
        RAFLock la = a.LockOpen();
        assertEquals(fds.GetOpenFDs(), 1);
        assertEquals(fds.GetClosableFDs(), 1);
        RAFLock lb = b.LockOpen();
        assertEquals(fds.GetOpenFDs(), 2);
        assertEquals(fds.GetClosableFDs(), 0);
        la.Unlock();
        lb.Unlock();
        assertEquals(fds.GetOpenFDs(), 2);
        assertEquals(fds.GetClosableFDs(), 2);
        a.Close();
        b.Close();
    }

    private sealed class Status
    {
        public bool hasStarted, hasLocked, canFinish, hasFinished, success;
    }

    [Fact]
    public void TestLockBlocking()
    {
        int sz = 1024;
        fds.SetMaxFDs(1);
        assertEquals(fds.GetOpenFDs(), 0);
        var a = ConstructPooled(sz);
        var b = ConstructPooled(sz);
        assertEquals(fds.GetOpenFDs(), 1);
        assertFalse(a.IsLocked());
        assertFalse(b.IsLocked());
        RAFLock @lock = a.LockOpen();
        assertTrue(a.IsOpen());
        assertEquals(fds.GetOpenFDs(), 1);
        var s = new Status();
        var t = new Thread(() =>
        {
            lock (s)
            {
                s.hasStarted = true;
                Monitor.Pulse(s);
            }
            try
            {
                RAFLock l = b.LockOpen();
                lock (s)
                {
                    s.hasLocked = true;
                    Monitor.Pulse(s);
                }
                lock (s)
                {
                    while (!s.canFinish) Monitor.Wait(s);
                }
                l.Unlock();
                s.success = true;
            }
            catch (IOException)
            {
            }
            finally
            {
                lock (s)
                {
                    s.hasFinished = true;
                    Monitor.Pulse(s);
                }
            }
        });
        t.Start();
        lock (s)
        {
            while (!s.hasStarted) Monitor.Wait(s);
            assertFalse(s.hasLocked);
            assertFalse(s.hasFinished);
        }
        assertEquals(fds.GetOpenFDs(), 1);
        assertTrue(a.IsOpen());
        assertFalse(b.IsOpen());
        Thread.Sleep(100);
        lock (s)
        {
            assertFalse(s.hasLocked);
            assertFalse(s.hasFinished);
        }
        assertEquals(fds.GetOpenFDs(), 1);
        assertTrue(a.IsOpen());
        assertFalse(b.IsOpen());
        @lock.Unlock();
        lock (s)
        {
            while (!(s.hasLocked || s.hasFinished)) Monitor.Wait(s);
            assertTrue(s.hasLocked);
        }
        assertFalse(a.IsOpen());
        assertTrue(b.IsOpen());
        assertTrue(b.IsLocked());
        assertEquals(fds.GetOpenFDs(), 1);
        lock (s)
        {
            s.canFinish = true;
            Monitor.PulseAll(s);
            while (!s.hasFinished) Monitor.Wait(s);
            assertTrue(s.success);
        }
        assertFalse(a.IsLocked());
        assertFalse(b.IsLocked());
        assertEquals(fds.GetClosableFDs(), 1);
        assertEquals(fds.GetOpenFDs(), 1);
        a.Close();
        assertEquals(fds.GetOpenFDs(), 1);
        b.Close();
        assertEquals(fds.GetOpenFDs(), 0);
        a.Free();
        b.Free();
    }

    public void Dispose()
    {
        try { Directory.Delete(temporaryFolder, true); } catch (Exception) { }
    }
}
