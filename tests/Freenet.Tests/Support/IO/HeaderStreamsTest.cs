using System.Text;
using Freenet.Compat;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.IO.Tests;

/// <summary>Converted from freenet.support.io.HeaderStreamsTest (.NET Read returns 0, not -1, at end of stream).</summary>
public class HeaderStreamsTest
{
    public const string strHeader = "TEST";
    public const string strString = "testing testing 1 2 3";
    public static readonly byte[] bHeader = Encoding.UTF8.GetBytes(strHeader);
    public static readonly byte[] bString = Encoding.UTF8.GetBytes(strString);
    public static readonly byte[] bJoined = Encoding.UTF8.GetBytes(strHeader + strString);

    private readonly FilterInputStream augStream;
    private readonly MemoryStream origStream;
    private readonly Stream dimStream;

    public HeaderStreamsTest()
    {
        Stream testStream = new MemoryStream(bString);
        augStream = HeaderStreams.AugInput(bHeader, testStream);
        origStream = new MemoryStream();
        dimStream = HeaderStreams.DimOutput(bHeader, origStream);
    }

    private static byte[] CopyOfRange(byte[] a, int from, int to)
    {
        var r = new byte[to - from];
        Array.Copy(a, from, r, 0, System.Math.Min(a.Length - from, to - from));
        return r;
    }

    [Fact]
    public void TestAugInputRead1()
    {
        int size = augStream.Available();
        assertEquals(size, bHeader.Length + bString.Length);
        var buffer = new byte[size];
        for (int i = 0; i < bJoined.Length; i++)
        {
            int data = augStream.ReadByte();
            assertEquals(size - i - 1, augStream.Available());
            assertEquals(data, bJoined[i]);
            buffer[i] = (byte)data;
        }
        assertArrayEquals(bJoined, buffer);
    }

    [Theory]
    [InlineData(-4)]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(21)]
    public void TestAugInputRead(int m)
    {
        int i = bHeader.Length + m;
        int size = augStream.Available();
        var buffer = new byte[size];
        augStream.Read(buffer, 0, i);
        assertArrayEquals(CopyOfRange(CopyOfRange(bJoined, 0, i), 0, size), buffer);
        augStream.Read(buffer, i, size - i);
        assertArrayEquals(bJoined, buffer);
    }

    [Theory]
    [InlineData(-4)]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(21)]
    public void TestAugInputSkipAndRead(int m)
    {
        int i = bHeader.Length + m;
        augStream.Skip(i);
        int size = augStream.Available();
        assertEquals(size, bJoined.Length - i);
        var buffer = new byte[size];
        int read = augStream.Read(buffer);
        assertEquals(read, size);
        assertArrayEquals(CopyOfRange(bJoined, i, bJoined.Length), buffer);
    }

    [Fact]
    public void TestDimOutputWrite1()
    {
        for (int i = 0; i < bJoined.Length; i++)
        {
            assertArrayEquals(origStream.ToArray(), i < bHeader.Length ? [] : CopyOfRange(bString, 0, i - bHeader.Length));
            dimStream.WriteByte(bJoined[i]);
        }
        assertArrayEquals(bString, origStream.ToArray());
    }

    [Theory]
    [InlineData(-4)]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(21)]
    public void TestDimOutputWrite(int m)
    {
        int i = bHeader.Length + m;
        dimStream.Write(CopyOfRange(bJoined, 0, i));
        assertArrayEquals(origStream.ToArray(), i < bHeader.Length ? [] : CopyOfRange(bString, 0, i - bHeader.Length));
        dimStream.Write(CopyOfRange(bJoined, i, bJoined.Length));
        assertArrayEquals(bString, origStream.ToArray());
    }

    [Fact]
    public void TestDimOutputThrow0()
    {
        assertArrayEquals(Array.Empty<byte>(), origStream.ToArray());
        try
        {
            dimStream.WriteByte((byte)'!');
            fail("failed to throw IOException");
        }
        catch (IOException) { }
    }

    [Fact]
    public void TestDimOutputThrow1()
    {
        dimStream.WriteByte((byte)'T');
        assertArrayEquals(Array.Empty<byte>(), origStream.ToArray());
        try
        {
            dimStream.Write("!!!"u8.ToArray());
            fail("failed to throw IOException");
        }
        catch (IOException) { }
    }
}

/// <summary>Converted from freenet.support.io.BitInputStreamTest.</summary>
public class BitInputStreamTest
{
    [Fact]
    public void ReadAlignedBytesTest()
    {
        byte[] ba = [5, 1, 2, 3, 4, 5, 6, 7, 8, 9];
        using var @in = new BitInputStream(new MemoryStream(ba));
        assertEquals(5, @in.ReadInt(8));
        assertEquals(258, @in.ReadInt(16));
        assertEquals(197637, @in.ReadInt(24));
        assertEquals(101124105, @in.ReadInt(32));
    }

    [Fact]
    public void ReadFullyTest()
    {
        byte[] ba = [5, 4, 3, 2, 1];
        using var @in = new BitInputStream(new MemoryStream(ba));
        var a = new byte[3];
        @in.ReadFully(a);
        assertEquals(5, a[0]);
        assertEquals(4, a[1]);
        assertEquals(3, a[2]);
        @in.ReadInt(4);
        a = new byte[1];
        @in.ReadFully(a);
        assertEquals(32, a[0]);
    }

    [Fact]
    public void ReadAlignedBytes_littleEndianTest()
    {
        byte[] ba = [5, 2, 1, 5, 4, 3, 9, 8, 7, 6];
        using var @in = new BitInputStream(new MemoryStream(ba), ByteOrder.LITTLE_ENDIAN);
        assertEquals(5, @in.ReadInt(8));
        assertEquals(258, @in.ReadInt(16));
        assertEquals(197637, @in.ReadInt(24));
        assertEquals(101124105, @in.ReadInt(32));
    }

    /// <summary>BigInteger(bits, 2).toByteArray() (big-endian, minimal two's complement).</summary>
    private static byte[] BitsToBytes(string bits) =>
        System.Numerics.BigInteger.Parse("0" + bits, System.Globalization.NumberStyles.AllowBinarySpecifier).ToByteArray(isUnsigned: false, isBigEndian: true);

    [Fact]
    public void UnalignedBytesTest()
    {
        string bitData = "0101 00001 00001 00010 00011 00101 01000 01101 10101" // 5: 1, 1, 2, 3, 5, 8, 13, 21
                         + "0011 000 001 010 011 100 101 110" // 3: 0, 1, 2, 3, 4, 5, 6
                         + "101 11 111 1110 00100 00"; // 5, 3, 7, 14, 4, plus two additional bits for align data
        byte[] byteData = BitsToBytes(bitData.Replace(" ", ""));
        using var @in = new BitInputStream(new MemoryStream(byteData));
        assertArrayEquals(new[] { 1, 1, 2, 3, 5, 8, 13, 21 }, ReadNmbrs(@in, 8));
        assertArrayEquals(new[] { 0, 1, 2, 3, 4, 5, 6 }, ReadNmbrs(@in, 7));
        assertEquals(5, @in.ReadInt(3));
        assertEquals(3, @in.ReadInt(2));
        assertEquals(7, @in.ReadInt(3));
        assertEquals(14, @in.ReadInt(4));
        assertEquals(4, @in.ReadInt(5));
    }

    private static int[] ReadNmbrs(BitInputStream @in, int n)
    {
        var nmbrs = new int[n];
        int nBits = @in.ReadInt(4);
        for (int i = 0; i < n; i++) nmbrs[i] = @in.ReadInt(nBits);
        return nmbrs;
    }

    [Fact]
    public void UnalignedBytes_littleEndianTest()
    {
        using var @in = new BitInputStream(new MemoryStream(BitsToBytes("1111111100000001")), ByteOrder.LITTLE_ENDIAN);
        @in.ReadInt(1);
        assertEquals(0, @in.ReadInt(5));
        assertEquals(28, @in.ReadInt(5));
    }

    [Fact]
    public void EndOfStreamTest()
    {
        using var @in = new BitInputStream(new MemoryStream([0]));
        Assert.Throws<EOFException>(() => @in.ReadInt(9));
    }

    [Fact]
    public void ReadFully_endOfStreamTest()
    {
        using var @in = new BitInputStream(new MemoryStream([0]));
        Assert.Throws<EOFException>(() => @in.ReadFully(new byte[2]));
    }

    [Fact]
    public void ReadNegativeNumberOfBitsTest()
    {
        using var @in = new BitInputStream(new MemoryStream([0]));
        Assert.Throws<ArgumentException>(() => @in.ReadInt(-1));
    }

    [Fact]
    public void SkipTest()
    {
        using var @in = new BitInputStream(new MemoryStream(new byte[10]));
        assertEquals(0, @in.ReadBit());
        @in.Skip(75);
        @in.Skip(3);
        assertEquals(0, @in.ReadBit());
        assertEquals(0, @in.Skip(8));
        assertEquals(0, @in.Skip(4));
    }
}

/// <summary>Converted from freenet.support.io.TrivialPersistentFileTracker.</summary>
public class TrivialPersistentFileTracker : IPersistentFileTracker
{
    internal readonly string dir;
    internal readonly FilenameGenerator fg;

    public TrivialPersistentFileTracker(string dir, FilenameGenerator fg)
    {
        this.dir = dir;
        this.fg = fg;
    }

    public void Register(string file) { }
    public void DelayedFree(IDelayedFree bucket, long commitID) => bucket.RealFree();
    public string GetDir() => dir;
    public FilenameGenerator GetGenerator() => fg;
    public bool CheckDiskSpace(string file, int toWrite, int bufferSize) => true;
    public long CommitID() => 1;
}
