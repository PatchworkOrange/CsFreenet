using System.Text;
using Freenet.Compat;
using Freenet.Support.Api;
using Freenet.Support.Compress;
using Freenet.Support.IO;
using Xunit;
using static Freenet.Tests.JUnit;
using COMPRESSOR_TYPE = Freenet.Support.Compress.ICompressor.COMPRESSOR_TYPE;

namespace Freenet.Support.Compress.Tests;

/// <summary>
/// Shared helpers. The expected compressed bytes in these tests were produced by the Java node,
/// so they check that the C# codecs give byte-identical output.
/// </summary>
internal static class CompressTestUtil
{
    public const string UNCOMPRESSED_DATA_1 = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaabbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"
        + "aksjdhaskjsdhaskjdhaksjdhkajsdhkasdhkqhdioqahdkashdkashdnkashdnaskdhnkasjhdnkasjhdnkasjhdnkasjhdnkasjhdnkashdnkasjhdnkasjhdnkasjhndkasjhdna"
        + "djjjjjjjjjjjjjjj3j12j312j312j312j31j23hj123niah1ia3h1iu2b321uiab31ugb312gba38gab23igb12i3ag1b2ig3bi1g3bi1gba3iu12ba3iug1bi3ug1b2i3gab1i2ua3";

    public static byte[] Bytes(string s) => Encoding.UTF8.GetBytes(s);

    public static byte[] DoCompress(ICompressor c, byte[] data, long maxRead, long maxWrite)
    {
        IBucket inBucket = new ArrayBucket(data);
        IBucketFactory factory = new ArrayBucketFactory();
        IBucket outBucket = c.Compress(inBucket, factory, maxRead, maxWrite);
        return BucketTools.ToByteArray(outBucket);
    }

    public static byte[] DoStreamDecompress(ICompressor c, byte[] compressed, long maxLen, long maxCheck)
    {
        var output = new MemoryStream();
        c.Decompress(new MemoryStream(compressed), output, maxLen, maxCheck);
        return output.ToArray();
    }

    public static byte[] Ones(int n)
    {
        var b = new byte[n];
        Array.Fill(b, (byte)1);
        return b;
    }

    /// <summary>Decompressing 5k of ones with a 4k limit must throw CompressionOutputSizeException.</summary>
    public static void DecompressMustThrow(ICompressor c, byte[] compressed)
    {
        IBucket inBucket = new ArrayBucket(compressed);
        var outBucket = new NullBucket();
        try
        {
            using Stream input = inBucket.GetInputStream();
            using Stream output = outBucket.GetOutputStream();
            c.Decompress(input, output, 4096 + 10, 4096 + 20);
        }
        catch (CompressionOutputSizeException)
        {
            return;
        }
        finally
        {
            inBucket.Free();
            outBucket.Free();
        }
        fail("did not throw expected CompressionOutputSizeException");
    }
}

public class GzipCompressorTest
{
    private static readonly byte[] COMPRESSED_DATA_1 = [31, 139, 8, 0, 0, 0, 0, 0, 0, 0, 157, 139, 81, 10, 196, 48, 8, 68, 207, 164, 243, 179, 215, 25, 9, 36, 26, 232, 82, 66, 238, 95, 219, 244, 167, 176, 44, 203, 14, 248, 70, 71, 37, 255, 148, 253, 36, 246, 17, 165, 113, 244, 24, 203, 146, 87, 212, 121, 38, 157, 39, 246, 86, 252, 189, 179, 149, 28, 111, 108, 139, 249, 81, 218, 217, 199, 138, 190, 217, 231, 213, 86, 238, 137, 37, 158, 66, 136, 6, 30, 21, 138, 150, 41, 54, 103, 19, 39, 18, 83, 13, 42, 211, 105, 144, 89, 19, 90, 141, 120, 85, 154, 194, 171, 137, 58, 88, 197, 212, 43, 204, 101, 33, 15, 124, 138, 94, 150, 59, 199, 188, 46, 144, 79, 226, 58, 137, 3, 168, 145, 58, 68, 117, 1, 0, 0];

    [Fact]
    public void TestGzipCompressor() => assertEquals(COMPRESSOR_TYPE.GZIP, COMPRESSOR_TYPE.GetCompressorByMetadataID(0));

    [Fact]
    public void TestCompress()
    {
        byte[] compressedData = CompressTestUtil.DoCompress(COMPRESSOR_TYPE.GZIP, CompressTestUtil.Bytes(CompressTestUtil.UNCOMPRESSED_DATA_1), 32768, 32768);
        assertEquals(COMPRESSED_DATA_1.Length, compressedData.Length);
        assertArrayEquals(COMPRESSED_DATA_1, compressedData);
    }

    [Fact]
    public void TestBucketDecompress()
    {
        byte[] data = CompressTestUtil.DoStreamDecompress(COMPRESSOR_TYPE.GZIP, COMPRESSED_DATA_1, 32768, 32768 * 2);
        assertEquals(CompressTestUtil.UNCOMPRESSED_DATA_1, Encoding.UTF8.GetString(data));
    }

    [Fact]
    public void TestByteArrayDecompress()
    {
        byte[] original = CompressTestUtil.Ones(5 * 1024);
        byte[] compressed = CompressTestUtil.DoCompress(COMPRESSOR_TYPE.GZIP, original, 32768, 32768);
        byte[] output = new byte[5 * 1024];
        int written = COMPRESSOR_TYPE.GZIP.Decompress(compressed, 0, compressed.Length, output);
        assertEquals(original.Length, written);
        assertArrayEquals(original, output);
    }

    [Fact]
    public void TestCompressException()
    {
        // The size limit is only checked after each 32k of input, so this may or may not throw.
        try
        {
            CompressTestUtil.DoCompress(COMPRESSOR_TYPE.GZIP, CompressTestUtil.Bytes(CompressTestUtil.UNCOMPRESSED_DATA_1), 32, 32);
        }
        catch (CompressionOutputSizeException)
        {
        }
    }

    [Fact]
    public void TestDecompressException() =>
        CompressTestUtil.DecompressMustThrow(COMPRESSOR_TYPE.GZIP, CompressTestUtil.DoCompress(COMPRESSOR_TYPE.GZIP, CompressTestUtil.Ones(5 * 1024), 32768, 32768));

    [Fact]
    public void TestSizeEstimate()
    {
        // With maxCheckSizeBytes the exception carries the real size, if it fits in the window.
        byte[] compressed = CompressTestUtil.DoCompress(COMPRESSOR_TYPE.GZIP, CompressTestUtil.Ones(100000), 1000000, 1000000);
        var e = Assert.Throws<CompressionOutputSizeException>(() =>
            COMPRESSOR_TYPE.GZIP.Decompress(new MemoryStream(compressed), Stream.Null, 40000, 100000));
        assertEquals(100000L, e.estimatedSize);
    }

    [Fact]
    public void TestOSByteIsZero()
    {
        byte[] compressed = CompressTestUtil.DoCompress(COMPRESSOR_TYPE.GZIP, [1, 2, 3], 32768, 32768);
        assertEquals((byte)0, compressed[9]);
    }
}

public class Bzip2CompressorTest
{
    private static readonly byte[] COMPRESSED_DATA_1 = [104, 57, 49, 65, 89, 38, 83, 89, 238, 169, 157, 182, 0, 0, 33, 217, 128, 0, 8, 16, 0, 58, 64, 52, 249, 170, 0, 48, 0, 187, 65, 76, 38, 154, 3, 76, 65, 164, 244, 213, 61, 71, 168, 205, 35, 76, 37, 52, 32, 19, 212, 67, 74, 210, 247, 17, 14, 221, 55, 100, 246, 73, 181, 121, 222, 83, 56, 131, 15, 32, 138, 35, 66, 124, 136, 217, 119, 152, 148, 66, 101, 200, 94, 185, 215, 213, 68, 51, 65, 19, 212, 138, 4, 220, 139, 33, 155, 136, 207, 246, 17, 205, 237, 28, 76, 199, 144, 188, 206, 190, 196, 213, 175, 127, 205, 246, 58, 164, 38, 18, 45, 102, 117, 225, 140, 142, 250, 169, 197, 213, 150, 41, 226, 193, 222, 217, 139, 152, 142, 100, 141, 36, 144, 23, 104, 146, 71, 211, 140, 233, 171, 220, 232, 195, 14, 32, 105, 55, 151, 225, 252, 93, 201, 20, 225, 66, 67, 186, 166, 118, 216];

    [Fact]
    public void TestBzip2Compressor() => assertEquals(COMPRESSOR_TYPE.BZIP2, COMPRESSOR_TYPE.GetCompressorByMetadataID(1));

    [Fact]
    public void TestCompress()
    {
        byte[] compressedData = CompressTestUtil.DoCompress(COMPRESSOR_TYPE.BZIP2, CompressTestUtil.Bytes(CompressTestUtil.UNCOMPRESSED_DATA_1), 32768, 32768);
        // The Java test compares a prefix only; this checks the whole stream.
        assertArrayEquals(COMPRESSED_DATA_1, compressedData);
    }

    [Fact]
    public void TestBucketDecompress()
    {
        byte[] data = CompressTestUtil.DoStreamDecompress(COMPRESSOR_TYPE.BZIP2, COMPRESSED_DATA_1, 32768, 32768 * 2);
        assertEquals(CompressTestUtil.UNCOMPRESSED_DATA_1, Encoding.UTF8.GetString(data));
    }

    [Fact]
    public void TestByteArrayDecompress()
    {
        byte[] original = CompressTestUtil.Ones(5 * 1024);
        byte[] compressed = CompressTestUtil.DoCompress(COMPRESSOR_TYPE.BZIP2, original, 32768, 32768);
        byte[] output = new byte[5 * 1024];
        int written = COMPRESSOR_TYPE.BZIP2.Decompress(compressed, 0, compressed.Length, output);
        assertEquals(original.Length, written);
        assertArrayEquals(original, output);
    }

    [Fact]
    public void TestCompressException()
    {
        try
        {
            CompressTestUtil.DoCompress(COMPRESSOR_TYPE.BZIP2, CompressTestUtil.Bytes(CompressTestUtil.UNCOMPRESSED_DATA_1), 32, 32);
        }
        catch (CompressionOutputSizeException)
        {
        }
    }

    [Fact]
    public void TestDecompressException() =>
        CompressTestUtil.DecompressMustThrow(COMPRESSOR_TYPE.BZIP2, CompressTestUtil.DoCompress(COMPRESSOR_TYPE.BZIP2, CompressTestUtil.Ones(5 * 1024), 32768, 32768));
}

public class OldLZMACompressorTest
{
    private static readonly byte[] COMPRESSED_DATA_1_LZMA_OLD = [0, 48, 238, 72, 98, 220, 19, 25, 240, 224, 77, 96, 144, 117, 165, 80, 129, 51, 102, 145, 200, 246, 247, 248, 69, 94, 206, 147, 175, 112, 255, 71, 89, 248, 119, 118, 219, 202, 22, 86, 121, 216, 143, 136, 125, 77, 228, 202, 174, 124, 178, 126, 17, 28, 72, 186, 43, 216, 181, 243, 255, 34, 90, 150, 73, 55, 142, 149, 61, 232, 73, 98, 155, 120, 81, 83, 219, 107, 240, 245, 82, 177, 161, 250, 44, 234, 191, 93, 180, 70, 226, 253, 19, 13, 32, 119, 185, 32, 65, 4, 4, 34, 6, 73, 22, 189, 239, 18, 6, 226, 161, 53, 255, 165, 236, 233, 163, 12, 25, 94, 52, 211, 42, 211, 158, 176, 252, 113, 108, 59, 33, 15, 238, 214, 169, 196, 135, 223, 92, 1, 124, 10, 113, 187, 32, 149, 126, 44, 218, 253, 184, 22, 192];

    [Fact]
    public void TestOldLzmaCompressor() => assertEquals(COMPRESSOR_TYPE.LZMA, COMPRESSOR_TYPE.GetCompressorByMetadataID(2));

    // testCanUncompressKeyCompressedWithOldLzma needs SSK blocks: ported with freenet.keys.

    [Fact]
    public void TestCompress()
    {
        byte[] data = CompressTestUtil.Bytes(CompressTestUtil.UNCOMPRESSED_DATA_1);
        byte[] compressedData = CompressTestUtil.DoCompress(COMPRESSOR_TYPE.LZMA, data, data.Length, data.Length * 2 + 64);
        assertArrayEquals(COMPRESSED_DATA_1_LZMA_OLD, compressedData);
    }

    [Fact]
    public void TestBucketDecompress()
    {
        byte[] data = CompressTestUtil.DoStreamDecompress(COMPRESSOR_TYPE.LZMA, COMPRESSED_DATA_1_LZMA_OLD, 32768, 32768 * 2);
        assertEquals(CompressTestUtil.UNCOMPRESSED_DATA_1, Encoding.UTF8.GetString(data));
    }

    [Fact]
    public void TestByteArrayDecompress()
    {
        byte[] original = CompressTestUtil.Ones(5 * 1024);
        byte[] compressed = CompressTestUtil.DoCompress(COMPRESSOR_TYPE.LZMA, original, original.Length, original.Length * 2 + 64);
        byte[] output = new byte[5 * 1024];
        int written = COMPRESSOR_TYPE.LZMA.Decompress(compressed, 0, compressed.Length, output);
        assertEquals(original.Length, written);
        assertArrayEquals(original, output);
    }

    [Fact]
    public void TestRatioCheckUnsupported() =>
        Assert.Throws<IOException>(() => COMPRESSOR_TYPE.LZMA.Compress(new MemoryStream([1]), Stream.Null, 1, 100, 0, 10));
}

public class NewLzmaCompressorTest
{
    private static byte[] DoCompress(byte[] data) =>
        CompressTestUtil.DoCompress(COMPRESSOR_TYPE.LZMA_NEW, data, data.Length, data.Length * 2 + 64);

    [Fact]
    public void TestNewLzmaCompressor() => assertEquals(COMPRESSOR_TYPE.LZMA_NEW, COMPRESSOR_TYPE.GetCompressorByMetadataID(3));

    [Fact]
    public void TestByteArrayDecompress()
    {
        byte[] original = CompressTestUtil.Ones(5 * 1024);
        byte[] compressed = DoCompress(original);
        byte[] output = new byte[5 * 1024];
        int written = COMPRESSOR_TYPE.LZMA_NEW.Decompress(compressed, 0, compressed.Length, output);
        assertEquals(original.Length, written);
        assertArrayEquals(original, output);
    }

    [Fact]
    public void TestRandomByteArrayDecompress()
    {
        var random = new JavaRandom(1234);
        for (int rounds = 0; rounds < 100; rounds++)
        {
            int scale = random.NextInt(19) + 1;
            int size = random.NextInt(1 << scale);
            byte[] original = new byte[size];
            random.NextBytes(original);
            byte[] compressed = DoCompress(original);
            byte[] output = new byte[size];
            int written = COMPRESSOR_TYPE.LZMA_NEW.Decompress(compressed, 0, compressed.Length, output);
            assertEquals(original.Length, written);
            assertArrayEquals(original, output);
        }
    }

    [Fact]
    public void TestDictionarySizeInHeader()
    {
        // The dictionary is the smallest power of two >= the input length, capped at 1MB.
        byte[] c = DoCompress(new byte[3000]);
        assertEquals(4096, BitConverter.ToInt32(c, 1));
        c = CompressTestUtil.DoCompress(COMPRESSOR_TYPE.LZMA_NEW, new byte[10], 5000000, 5000000);
        assertEquals(1 << 20, BitConverter.ToInt32(c, 1));
    }

    [Fact]
    public void TestTooBigDictionary()
    {
        byte[] c = DoCompress(new byte[100]);
        c[1] = 0; c[2] = 0; c[3] = 0x20; c[4] = 0; // 2MB
        Assert.Throws<TooBigDictionaryException>(() => COMPRESSOR_TYPE.LZMA_NEW.Decompress(new MemoryStream(c), Stream.Null, 1000, -1));
    }

    [Fact]
    public void TestCompressionRatio()
    {
        var random = new JavaRandom(99);
        byte[] noise = new byte[300000];
        random.NextBytes(noise);
        Assert.Throws<CompressionRatioException>(() =>
            COMPRESSOR_TYPE.LZMA_NEW.Compress(new MemoryStream(noise), new MemoryStream(), noise.Length, noise.Length * 2, 65536, 10));
        // Compressible data passes the check.
        COMPRESSOR_TYPE.LZMA_NEW.Compress(new MemoryStream(new byte[300000]), new MemoryStream(), 300000, 600000, 65536, 10);
    }

    [Fact]
    public void TestCompressException()
    {
        try
        {
            COMPRESSOR_TYPE.LZMA_NEW.Compress(new ArrayBucket(CompressTestUtil.Bytes(CompressTestUtil.UNCOMPRESSED_DATA_1)), new ArrayBucketFactory(), 32, 32);
        }
        catch (CompressionOutputSizeException)
        {
        }
    }
}

public class CompressorTypeTest
{
    [Fact]
    public void TestDescriptors()
    {
        assertEquals("GZIP(0), BZIP2(1), LZMA(2), LZMA_NEW(3)", COMPRESSOR_TYPE.GetCompressorDescriptor());
        assertEquals("4 - GZIP(0), BZIP2(1), LZMA(2), LZMA_NEW(3)", COMPRESSOR_TYPE.GetHelloCompressorDescriptor());
        assertEquals(4, COMPRESSOR_TYPE.CountCompressors());
        assertEquals(COMPRESSOR_TYPE.LZMA_NEW, COMPRESSOR_TYPE.GetCompressorByName("LZMA_NEW"));
        assertNull(COMPRESSOR_TYPE.GetCompressorByName("lzma_new"));
    }

    [Fact]
    public void TestGetCompressorsArray()
    {
        assertArrayEquals(new[] { COMPRESSOR_TYPE.GZIP, COMPRESSOR_TYPE.BZIP2, COMPRESSOR_TYPE.LZMA_NEW }, COMPRESSOR_TYPE.GetCompressorsArray(null));
        assertArrayEquals(new[] { COMPRESSOR_TYPE.GZIP, COMPRESSOR_TYPE.BZIP2, COMPRESSOR_TYPE.LZMA_NEW }, COMPRESSOR_TYPE.GetCompressorsArray("  "));
        assertArrayEquals(new[] { COMPRESSOR_TYPE.LZMA_NEW, COMPRESSOR_TYPE.GZIP }, COMPRESSOR_TYPE.GetCompressorsArray("3, GZIP"));
        // Old LZMA is accepted only alone.
        assertArrayEquals(new[] { COMPRESSOR_TYPE.LZMA }, COMPRESSOR_TYPE.GetCompressorsArray("LZMA"));
        assertArrayEquals(new[] { COMPRESSOR_TYPE.GZIP }, COMPRESSOR_TYPE.GetCompressorsArray("GZIP,2"));
        Assert.Throws<InvalidCompressionCodecException>(() => COMPRESSOR_TYPE.GetCompressorsArray("GZIP,0"));
        Assert.Throws<InvalidCompressionCodecException>(() => COMPRESSOR_TYPE.GetCompressorsArray("ZSTD"));
        Assert.Throws<InvalidCompressionCodecException>(() => COMPRESSOR_TYPE.GetCompressorsArray("9"));
    }
}

public class SingleOffsetReplacingOutputStreamTest
{
    [Fact] public void AllBytesBeforeTheOffsetAreUnchanged() => ByteArrays(32768, 1, 65536);
    [Fact] public void ByteAtOffsetZeroCanBeReplaced() => ByteArrays(10, 1, 0);
    [Fact] public void ByteAtOffsetOneCanBeReplaced() => ByteArrays(10, 1, 1);
    [Fact] public void ByteAtEndOfBufferCanBeReplaced() => ByteArrays(10, 1, 9);
    [Fact] public void ByteAtBeginningOfSecondBufferCanBeReplaced() => ByteArrays(10, 2, 10);
    [Fact] public void ByteInTheMiddleOfSecondBufferCanBeReplaced() => ByteArrays(10, 3, 15);
    [Fact] public void ByteAtOffsetZeroCanBeReplacedWhenWritingSingleBytes() => SingleBytes(4096, 16, 0);
    [Fact] public void ByteInMiddleOfStreamBeReplacedWhenWritingSingleBytes() => SingleBytes(8192, 8, 12345);
    [Fact] public void ByteAtEndOfStreamCanBeReplacedWhenWritingSingleBytes() => SingleBytes(16384, 4, 65535);
    [Fact] public void ByteAtStartOfBufferCanBeReplacedWhenWritingHalfBuffers() => HalfBuffers(4096, 16, 0);
    [Fact] public void ByteAtMiddleOfBufferCanBeReplacedWhenWritingHalfBuffers() => HalfBuffers(8192, 8, 12345);
    [Fact] public void ByteAtEndOfBufferCanBeReplacedWhenWritingHalfBuffers() => HalfBuffers(16384, 4, 65535);

    private static void SingleBytes(int blockSize, int blocks, int offset) =>
        Run(blockSize, blocks, offset, (buffer, length, repetitions, os) =>
        {
            for (int i = 0; i < length * repetitions; i++) os.WriteByte(buffer[i % length]);
        });

    private static void ByteArrays(int blockSize, int blocks, int offset) =>
        Run(blockSize, blocks, offset, (buffer, length, repetitions, os) =>
        {
            for (int i = 0; i < repetitions; i++) os.Write(buffer, 0, length);
        });

    private static void HalfBuffers(int blockSize, int blocks, int offset) =>
        Run(blockSize, blocks, offset, (buffer, length, repetitions, os) =>
        {
            for (int i = 0; i < repetitions; i++)
            {
                os.Write(buffer, 0, length / 2);
                os.Write(buffer, length / 2, length - length / 2);
            }
        });

    private static void Run(int blockSize, int numberOfBlocks, int replacementOffset, Action<byte[], int, int, Stream> copier)
    {
        byte[] bufferToWrite = new byte[blockSize];
        Random.Shared.NextBytes(bufferToWrite);
        var baos = new MemoryStream();
        var os = new SingleOffsetReplacingOutputStream(baos, replacementOffset, (byte)(bufferToWrite[replacementOffset % blockSize] ^ 0xff));
        copier(bufferToWrite, blockSize, numberOfBlocks, os);
        byte[] written = baos.ToArray();
        assertEquals(blockSize * numberOfBlocks, written.Length);
        for (int offset = 0; offset < blockSize * numberOfBlocks; offset++)
            assertEquals("offset " + offset, (byte)(bufferToWrite[offset % blockSize] ^ (offset == replacementOffset ? 0xff : 0x00)), written[offset]);
    }
}

public class DecompressorThreadManagerTest
{
    [Fact]
    public void TestChain()
    {
        // gzip(bzip2(data)) must come back out through a two-thread chain.
        var random = new JavaRandom(5);
        byte[] data = new byte[200000];
        for (int i = 0; i < data.Length; i++) data[i] = (byte)(random.NextInt(4) + 'a');
        byte[] inner = CompressTestUtil.DoCompress(COMPRESSOR_TYPE.BZIP2, data, data.Length, data.Length * 2);
        byte[] outer = CompressTestUtil.DoCompress(COMPRESSOR_TYPE.GZIP, inner, inner.Length, inner.Length * 2);

        var src = new PipedOutputStream();
        var pin = new PipedInputStream(src);
        var mgr = new DecompressorThreadManager(pin, new List<ICompressor> { COMPRESSOR_TYPE.BZIP2, COMPRESSOR_TYPE.GZIP }, data.Length);
        var writer = new Thread(() =>
        {
            using (src) src.Write(outer, 0, outer.Length);
        });
        writer.Start();
        PipedInputStream result = mgr.Execute();
        var back = new MemoryStream();
        result.CopyTo(back);
        mgr.WaitFinished();
        writer.Join();
        assertArrayEquals(data, back.ToArray());
    }

    [Fact]
    public void TestNoDecompressors()
    {
        var src = new PipedOutputStream();
        var pin = new PipedInputStream(src);
        var mgr = new DecompressorThreadManager(pin, new List<ICompressor>(), 100);
        assertSame(pin, mgr.Execute());
        mgr.WaitFinished();
    }

    [Fact]
    public void TestErrorReported()
    {
        var src = new PipedOutputStream();
        var pin = new PipedInputStream(src);
        var mgr = new DecompressorThreadManager(pin, new List<ICompressor> { COMPRESSOR_TYPE.GZIP }, 1000);
        var writer = new Thread(() =>
        {
            try
            {
                using (src) src.Write(new byte[5000], 0, 5000); // not gzip
            }
            catch (IOException)
            {
                // The reader may close first.
            }
        });
        writer.Start();
        PipedInputStream result = mgr.Execute();
        result.CopyTo(Stream.Null);
        Assert.ThrowsAny<IOException>(() => mgr.WaitFinished());
        writer.Join();
    }

    [Fact]
    public void TestNullInput() =>
        Assert.Throws<IOException>(() => new DecompressorThreadManager(null, new List<ICompressor>(), 1));
}
