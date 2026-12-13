using System.Text;
using Freenet.Compat;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

public class BufferTest
{
    private const string DATA_STRING_1 = "asldkjaskjdsakdhasdhaskjdhaskjhbkasbhdjkasbduiwbxgdoudgboewuydxbybuewyxbuewyuwe" +
                                         "dasdkljasndijwnodhnqweoidhnaouidhbnwoduihwnxodiuhnwuioxdhnwqiouhnxwqoiushdnxwqoiudhxnwqoiudhxni";

    private static byte[] B(string s) => Encoding.UTF8.GetBytes(s);

    [Fact]
    public void TestByteArrayBuffer()
    {
        byte[] data = B(DATA_STRING_1);
        var buffer = new Buffer(data);
        assertSame(data, buffer.GetData());
        DoTestBuffer(data, buffer);
    }

    [Fact]
    public void TestByteArrayIndexBuffer()
    {
        byte[] data = B(DATA_STRING_1);
        byte[] dataSub = data.AsSpan(4, 5).ToArray();
        var buffer = new Buffer(data, 4, 5);
        assertArrayEquals(dataSub, buffer.GetData());
        DoTestBuffer(dataSub, buffer);
    }

    [Fact]
    public void TestBadLength()
    {
        Assert.Throws<ArgumentException>(() => new Buffer([], 0, -1));
        Assert.Throws<ArgumentException>(() => new Buffer([], 0, 1));
        Assert.Throws<ArgumentException>(() => new Buffer([], 1, 0));
        _ = new Buffer(new byte[1], 1, 0);
        _ = new Buffer(new byte[1], 0, 1);
    }

    [Fact]
    public void TestDataInputStreamBuffer()
    {
        byte[] data = B(DATA_STRING_1);
        byte[] data2 = new byte[data.Length + 4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(data2, data.Length);
        Array.Copy(data, 0, data2, 4, data.Length);
        var buffer = new Buffer(new DataInputStream(new MemoryStream(data2)));
        DoTestBuffer(data, buffer);
    }

    [Fact]
    public void TestTooLong()
    {
        byte[] data2 = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(data2, Serializer.MAX_ARRAY_LENGTH + 1);
        Assert.Throws<ArgumentException>(() => new Buffer(new DataInputStream(new MemoryStream(data2))));
    }

    private static void DoTestBuffer(byte[] data, Buffer buffer)
    {
        assertEquals(data.Length, buffer.GetLength());
        for (int i = 0; i < buffer.GetLength(); i++) assertEquals(data[i], buffer.ByteAt(i));
        Assert.Throws<IndexOutOfRangeException>(() => buffer.ByteAt(data.Length + 1));
    }

    [Fact]
    public void TestLongBufferToString()
    {
        var buffer = new Buffer(B(DATA_STRING_1));
        assertEquals("Buffer {" + buffer.GetLength() + "}", buffer.ToString());
    }

    [Fact]
    public void TestEquals()
    {
        var b1 = new Buffer(B("Buffer1"));
        var b2 = new Buffer(B("Buffer2"));
        var b3 = new Buffer(B("Buffer1"));
        assertFalse(b1.Equals(b2));
        assertTrue(b1.Equals(b3));
        assertFalse(b2.Equals(b3));
        assertTrue(b1.Equals(b1));
        assertTrue(b3.Equals(b1));
    }

    [Fact]
    public void TestHashcode()
    {
        var b1 = new Buffer(B("Buffer1"));
        var b2 = new Buffer(B("Buffer2"));
        var b3 = new Buffer(B("Buffer1"));
        var map = new Dictionary<Buffer, Buffer> { [b1] = b1, [b2] = b2 };
        map[b3] = b3;
        assertSame(b3, map[b3]);
        assertSame(b3, map[b1]);
    }

    [Fact]
    public void TestCopy()
    {
        byte[] oldBuf = B(DATA_STRING_1);
        var b = new Buffer(oldBuf);
        byte[] newBuf = new byte[b.GetLength()];
        b.CopyTo(newBuf, 0);
        assertArrayEquals(oldBuf, newBuf);
    }

    [Fact]
    public void TestRoundTrip()
    {
        var ms = new MemoryStream();
        new Buffer(B("hello"), 1, 3).WriteToDataOutputStream(new DataOutputStream(ms));
        assertArrayEquals(new byte[] { 0, 0, 0, 3, (byte)'e', (byte)'l', (byte)'l' }, ms.ToArray());
    }
}

public class ShortBufferTest
{
    private const string DATA_STRING_1 = "asldkjaskjdsakdhasdhaskjdhaskjhbkasbhdjkasbduiwbxgdoudgboewuydxbybuewyxbuewyuwe" +
                                         "dasdkljasndijwnodhnqweoidhnaouidhbnwoduihwnxodiuhnwuioxdhnwqiouhnxwqoiushdnxwqoiudhxnwqoiudhxni";

    private static byte[] B(string s) => Encoding.UTF8.GetBytes(s);

    [Fact]
    public void TestByteArrayBuffer()
    {
        byte[] data = B(DATA_STRING_1);
        var buffer = new ShortBuffer(data);
        assertSame(data, buffer.GetData());
        DoTestBuffer(data, buffer);
    }

    [Fact]
    public void TestByteArrayIndexBuffer()
    {
        byte[] data = B(DATA_STRING_1);
        byte[] dataSub = data.AsSpan(4, 5).ToArray();
        var buffer = new ShortBuffer(data, 4, 5);
        assertArrayEquals(dataSub, buffer.GetData());
        DoTestBuffer(dataSub, buffer);
    }

    [Fact]
    public void TestBadLength()
    {
        Assert.Throws<ArgumentException>(() => new ShortBuffer([], 0, -1));
        Assert.Throws<ArgumentException>(() => new ShortBuffer([], 0, 1));
        Assert.Throws<ArgumentException>(() => new ShortBuffer([], 1, 0));
        Assert.Throws<ArgumentException>(() => new ShortBuffer(new byte[32768], 0, 32768));
        _ = new ShortBuffer(new byte[1], 1, 0);
        _ = new ShortBuffer(new byte[1], 0, 1);
    }

    [Fact]
    public void TestDataInputStreamBuffer()
    {
        byte[] data = B(DATA_STRING_1);
        byte[] data2 = new byte[data.Length + 2];
        data2[0] = (byte)(data.Length >> 8);
        data2[1] = (byte)data.Length;
        Array.Copy(data, 0, data2, 2, data.Length);
        DoTestBuffer(data, new ShortBuffer(new DataInputStream(new MemoryStream(data2))));
    }

    private static void DoTestBuffer(byte[] data, ShortBuffer buffer)
    {
        assertEquals(data.Length, buffer.GetLength());
        for (int i = 0; i < buffer.GetLength(); i++) assertEquals(data[i], buffer.ByteAt(i));
        Assert.Throws<IndexOutOfRangeException>(() => buffer.ByteAt(data.Length + 1));
    }

    [Fact]
    public void TestBufferToString() => assertEquals("{4:102 101 101 112 ", new ShortBuffer(B("feep")).ToString());

    [Fact]
    public void TestEqualsAndHash()
    {
        var b1 = new ShortBuffer(B("Buffer1"));
        var b2 = new ShortBuffer(B("Buffer2"));
        var b3 = new ShortBuffer(B("Buffer1"));
        assertFalse(b1.Equals(b2));
        assertTrue(b1.Equals(b3));
        var map = new Dictionary<ShortBuffer, ShortBuffer> { [b1] = b1, [b2] = b2 };
        map[b3] = b3;
        assertSame(b3, map[b1]);
    }

    [Fact]
    public void TestEmptyAndCopy()
    {
        assertEquals(0, new ShortBuffer().GetLength());
        byte[] oldBuf = B(DATA_STRING_1);
        var b = new ShortBuffer(oldBuf);
        byte[] newBuf = new byte[b.GetLength()];
        b.CopyTo(newBuf, 0);
        assertArrayEquals(oldBuf, newBuf);
    }
}

public class BitArrayTest
{
    private const int sampleBitsNumber = 10;
    private const int oneByteBits = 8;

    private static BitArray CreateAllEqualsBitArray(int arraySize, bool value)
    {
        var a = new BitArray(arraySize);
        for (int i = 0; i < a.GetSize(); i++) a.SetBit(i, value);
        return a;
    }

    [Fact]
    public void TestBitArray_int()
    {
        var a = new BitArray(sampleBitsNumber);
        for (int i = 0; i < sampleBitsNumber; i++) assertFalse(a.BitAt(i));
        assertEquals(sampleBitsNumber, a.GetSize());
    }

    [Fact]
    public void TestToStringAllEquals()
    {
        assertEquals(new string('1', sampleBitsNumber), CreateAllEqualsBitArray(sampleBitsNumber, true).ToString());
        assertEquals(new string('0', sampleBitsNumber), CreateAllEqualsBitArray(sampleBitsNumber, false).ToString());
    }

    [Fact]
    public void TestToStringEmpty() => assertEquals(0, new BitArray(0).ToString().Length);

    [Fact]
    public void TestSetBit_OutOfBounds()
    {
        var a = new BitArray(sampleBitsNumber);
        // As in Java, pos == size is accepted; beyond that throws.
        a.SetBit(sampleBitsNumber, true);
        Assert.Throws<IndexOutOfRangeException>(() => a.SetBit(sampleBitsNumber + 1, true));
        Assert.Throws<IndexOutOfRangeException>(() => a.SetBit(-1, true));
    }

    [Fact]
    public void TestSetAndGetBit()
    {
        var a = new BitArray(sampleBitsNumber);
        for (int i = 0; i < a.GetSize(); i += 2) a.SetBit(i, true);
        for (int i = 0; i < a.GetSize(); i += 2) assertTrue(a.BitAt(i));
        for (int i = 1; i < a.GetSize(); i += 2) assertFalse(a.BitAt(i));
    }

    [Fact]
    public void TestUnsignedByteToInt()
    {
        for (int i = 0; i < 256; i++) assertEquals(i, BitArray.UnsignedByteToInt((byte)i));
    }

    [Fact]
    public void TestGetSize()
    {
        assertEquals(0, new BitArray(0).GetSize());
        assertEquals(sampleBitsNumber, CreateAllEqualsBitArray(sampleBitsNumber, true).GetSize());
    }

    [Fact]
    public void TestSetAllOnes()
    {
        var expected = CreateAllEqualsBitArray(sampleBitsNumber, true);
        var a = new BitArray(sampleBitsNumber);
        a.SetAllOnes();
        assertEquals(expected, a);
    }

    [Fact]
    public void TestFirstOne()
    {
        BitArray a = new BitArray(oneByteBits);
        for (int i = 0; i < oneByteBits; i++)
        {
            a = new BitArray(oneByteBits);
            a.SetBit(i, true);
            assertEquals(i, a.FirstOne());
        }
        a.SetAllOnes();
        for (int i = 0; i < oneByteBits - 1; i++)
        {
            a.SetBit(i, false);
            assertEquals(i + 1, a.FirstOne());
        }
        a.SetBit(oneByteBits - 1, false);
        assertEquals(-1, a.FirstOne());
    }

    [Fact]
    public void TestLastOne()
    {
        var array = new BitArray(16);
        array.SetAllOnes();
        for (int i = 15; i >= 0; i--)
        {
            assertEquals(i, array.LastOne(int.MaxValue));
            assertEquals(i, array.LastOne(i + 1));
            assertEquals(i, array.LastOne(i + 8));
            array.SetBit(i, false);
        }
        assertEquals(-1, array.LastOne(int.MaxValue));
        assertEquals(-1, array.LastOne(0));
    }

    [Fact]
    public void TestShrinkGrow()
    {
        var array = new BitArray(16);
        array.SetAllOnes();
        array.SetSize(9);
        array.SetSize(16);
        for (int i = 9; i < 16; i++) assertFalse(array.BitAt(i));
        for (int i = 0; i < 9; i++) assertTrue(array.BitAt(i));
    }

    [Fact]
    public void TestSerialisation()
    {
        // Java's BitSet byte order: bit 0 is the low bit of the first byte.
        var a = new BitArray(12);
        a.SetBit(0, true);
        a.SetBit(9, true);
        var ms = new MemoryStream();
        a.WriteToDataOutputStream(new DataOutputStream(ms));
        assertArrayEquals(new byte[] { 0, 0, 0, 12, 0x01, 0x02 }, ms.ToArray());
        assertEquals(6, BitArray.SerializedLength(12));
        var back = new BitArray(new DataInputStream(new MemoryStream(ms.ToArray())));
        assertEquals(a, back);
        assertEquals("100000000100", back.ToString());
        // Trailing zero bytes are still written.
        ms = new MemoryStream();
        new BitArray(20).WriteToDataOutputStream(new DataOutputStream(ms));
        assertEquals(7, (int)ms.Length);
        Assert.Throws<IOException>(() => new BitArray(new DataInputStream(new MemoryStream(ms.ToArray())), 10));
    }

    [Fact]
    public void TestFirstZero()
    {
        var a = new BitArray(new byte[] { 0xFF, 0x0F });
        assertEquals(12, a.FirstZero(0));
        a.SetAllOnes();
        assertEquals(-1, a.FirstZero(0));
    }
}

public class ByteArrayWrapperTest
{
    [Fact]
    public void TestWrapper()
    {
        byte[] data1 = Encoding.UTF8.GetBytes("asldkjaskjdsakdhasdhaskjdhaskjhbkasbhdjkasbduiwbxgdoudgboewuydxbybuewyxbuewyuwe");
        byte[] data2 = Encoding.UTF8.GetBytes("string2");
        var wrapper1 = new ByteArrayWrapper(data1);
        var wrapper2 = new ByteArrayWrapper(data1);
        var wrapper3 = new ByteArrayWrapper(data2);
        assertEquals(wrapper1, wrapper2);
        assertFalse(wrapper2.Equals(wrapper3));
        assertFalse(wrapper1.Equals(""));
        var map = new Dictionary<ByteArrayWrapper, ByteArrayWrapper> { [wrapper1] = wrapper1 };
        map[wrapper2] = wrapper2;
        map[wrapper3] = wrapper3;
        assertSame(wrapper2, map[wrapper1]);
        assertSame(wrapper3, map[wrapper3]);
        // The wrapper copies its input.
        data1[0] ^= 1;
        assertEquals(wrapper1, wrapper2);
        assertEquals(Java.ArraysHashCode(wrapper1.Get()), wrapper1.GetHashCode());
        assertTrue(ByteArrayWrapper.FAST_COMPARATOR.Compare(wrapper1, wrapper2) == 0);
    }
}

public class ByteBufferInputStreamTest
{
    [Fact]
    public void TestUnsignedRead()
    {
        var bis = new ByteBufferInputStream(new byte[] { 0xFF, 0xFF, 0 });
        assertEquals(0xFF, bis.ReadUnsignedByte());
        assertEquals(0xFF00, bis.ReadUnsignedShort());
        Assert.Throws<EOFException>(() => bis.ReadUnsignedByte());
    }

    [Fact]
    public void TestSliceAndPrimitives()
    {
        var ms = new MemoryStream();
        var dos = new DataOutputStream(ms);
        dos.WriteInt(-5);
        dos.WriteLong(1L << 40);
        dos.WriteUTF("héllo");
        dos.WriteDouble(2.5);
        var bis = new ByteBufferInputStream(ms.ToArray());
        assertEquals(-5, bis.ReadInt());
        var slice = bis.Slice(8);
        assertEquals(1L << 40, slice.ReadLong());
        assertEquals(0, slice.Remaining());
        assertEquals("héllo", bis.ReadUTF());
        assertEquals(2.5, bis.ReadDouble());
        assertEquals(-1, bis.ReadOne());
        Assert.Throws<EOFException>(() => bis.Slice(1));
    }
}

public class BloomFilterTest
{
    private const int FILTER_SIZE = 4 * 1024;
    private const int PASS = 2048;
    private const int PASS_REMOVE = 4096;
    private const int PASS_POS = 256;
    private const int PASS_FALSE = 8192;

    private readonly JavaRandom rand = new(12345);

    private void TestFilterPositive(BloomFilter filter)
    {
        var list = new byte[PASS_POS][];
        for (int i = 0; i < PASS_POS; i++)
        {
            byte[] b = new byte[32];
            rand.NextBytes(b);
            filter.AddKey(b);
            list[i] = b;
        }
        foreach (byte[] b in list) assertTrue(filter.CheckFilter(b));
    }

    [Fact]
    public void TestCountingFilterPositive() => TestFilterPositive(BloomFilter.CreateFilter(FILTER_SIZE, BloomFilter.OptimialK(FILTER_SIZE, PASS_POS), true));

    [Fact]
    public void TestBinaryFilterPositive() => TestFilterPositive(BloomFilter.CreateFilter(FILTER_SIZE, BloomFilter.OptimialK(FILTER_SIZE, PASS_POS), false));

    [Fact]
    public void TestCountingFilterRemove()
    {
        int K = BloomFilter.OptimialK(FILTER_SIZE, PASS);
        BloomFilter filter = BloomFilter.CreateFilter(FILTER_SIZE, K, true);
        var baseList = new Dictionary<ByteArrayWrapper, byte[]>();
        for (int i = 0; i < PASS; i++)
        {
            byte[] b = new byte[32];
            do rand.NextBytes(b);
            while (baseList.ContainsKey(new ByteArrayWrapper(b)));
            filter.AddKey(b);
            baseList[new ByteArrayWrapper(b)] = (byte[])b.Clone();
            assertTrue("check add BASE", filter.CheckFilter(b));
        }
        var newList = new Dictionary<ByteArrayWrapper, byte[]>();
        for (int i = 0; i < PASS_REMOVE; i++)
        {
            byte[] b = new byte[64];
            ByteArrayWrapper wrapper;
            do
            {
                rand.NextBytes(b);
                wrapper = new ByteArrayWrapper(b);
            } while (newList.ContainsKey(wrapper));
            filter.AddKey(b);
            newList[wrapper] = (byte[])b.Clone();
            assertTrue("check add NEW", filter.CheckFilter(b));
        }
        foreach (byte[] b in newList.Values) filter.RemoveKey(b);
        int fPos = newList.Values.Count(b => filter.CheckFilter(b));
        assertFalse("100% false positive?", fPos == PASS_REMOVE);
        foreach (byte[] b in baseList.Values) assertTrue("check original", filter.CheckFilter(b));
    }

    private void TestFilterFalsePositive(BloomFilter filter)
    {
        var list = new HashSet<ByteArrayWrapper>();
        for (int i = 0; i < PASS; i++)
        {
            byte[] b = new byte[32];
            do rand.NextBytes(b);
            while (list.Contains(new ByteArrayWrapper(b)));
            filter.AddKey(b);
            list.Add(new ByteArrayWrapper(b));
            assertTrue("check add", filter.CheckFilter(b));
        }
        int fPos = 0;
        for (int i = 0; i < PASS_FALSE; i++)
        {
            byte[] b = new byte[64];
            rand.NextBytes(b);
            if (filter.CheckFilter(b)) fPos++;
        }
        int K = filter.GetK();
        double q = 1 - System.Math.Pow(1 - 1.0 / FILTER_SIZE, K * PASS);
        double p = System.Math.Pow(q, K);
        double actual = (double)fPos / PASS_FALSE;
        double limit = p * 1.05 + 1.0 / PASS_FALSE;
        assertFalse("false positive, p=" + p + ", actual=" + actual, actual > limit);
    }

    [Fact]
    public void TestCountingFilterFalsePositive() => TestFilterFalsePositive(BloomFilter.CreateFilter(FILTER_SIZE, BloomFilter.OptimialK(FILTER_SIZE, PASS), true));

    [Fact]
    public void TestBinaryFilterFalsePositive() => TestFilterFalsePositive(BloomFilter.CreateFilter(FILTER_SIZE, BloomFilter.OptimialK(FILTER_SIZE, PASS), false));

    [Fact]
    public void TestForkMergeAndFile()
    {
        string dir = Path.Combine(Path.GetTempPath(), "bloomtest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string file = Path.Combine(dir, "f.bloom");
            byte[] key1 = [1, 2, 3, 4], key2 = [4, 5, 6, 7];
            var f = BloomFilter.CreateFilter(file, 8192, 5, true);
            assertTrue(f.NeedRebuild());
            assertFalse(f.NeedRebuild());
            f.AddKey(key1);
            f.Fork(5);
            f.AddKeyForked(key2);
            assertFalse(f.CheckFilter(key2));
            f.Merge();
            assertTrue(f.CheckFilter(key2));
            assertFalse(f.CheckFilter(key1)); // the merge replaces the contents with the fork
            f.Close();
            // Reopened from disk: same contents, no rebuild needed.
            var g = BloomFilter.CreateFilter(file, 8192, 5, true);
            assertFalse(g.NeedRebuild());
            assertTrue(g.CheckFilter(key2));
            var copy = new byte[g.GetSizeBytes()];
            assertEquals(2048, g.CopyTo(copy, 0));
            var h = new CountingBloomFilter(8192, 5, copy);
            assertTrue(h.CheckFilter(key2));
            g.Close();
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void TestNullAndOptimalK()
    {
        var n = BloomFilter.CreateFilter(0, 5, false);
        assertTrue(n.CheckFilter([9]));
        assertEquals(0, n.GetK());
        assertEquals(0, BloomFilter.OptimialK(0, 10));
        assertEquals(1, BloomFilter.OptimialK(10, 1000));
        assertEquals(64, BloomFilter.OptimialK(1 << 20, 10));
        assertEquals(3, BloomFilter.OptimialK(4096, 1000)); // round(2.839)
    }
}
