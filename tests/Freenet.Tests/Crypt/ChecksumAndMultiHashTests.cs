using System.Security.Cryptography;
using System.Text;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Crypt.Ciphers;
using Freenet.Support;
using Freenet.Support.IO;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Crypt.Tests;

public class MultiHashDigesterTest
{
    private static readonly long Three = HashType.SHA1.bitmask | HashType.MD5.bitmask | HashType.SHA256.bitmask;

    [Fact]
    public void CreateFromBitmask()
    {
        foreach (HashType hashType in HashType.Values())
        {
            var results = MultiHashDigester.FromBitmask(hashType.bitmask).GetResults();
            assertEquals(1, results.Count);
            assertEquals(hashType, results[0].type);
        }
    }

    [Fact]
    public void NoHash() => assertEquals(0, MultiHashDigester.FromBitmask(0).GetResults().Count);

    [Fact]
    public void MultiHash()
    {
        var results = MultiHashDigester.FromBitmask(Three).GetResults();
        assertEquals(3, results.Count);
        assertEquals(HashType.SHA1, results[0].type);
        assertEquals(HashType.MD5, results[1].type);
        assertEquals(HashType.SHA256, results[2].type);
    }

    [Fact]
    public void DigestEmpty()
    {
        var results = MultiHashDigester.FromBitmask(Three).GetResults();
        assertEquals("da39a3ee5e6b4b0d3255bfef95601890afd80709", results[0].HashAsHex());
        assertEquals("d41d8cd98f00b204e9800998ecf8427e", results[1].HashAsHex());
        assertEquals("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", results[2].HashAsHex());
    }

    [Fact]
    public void UpdateAndDigest()
    {
        var digester = MultiHashDigester.FromBitmask(Three);
        digester.Update(Encoding.UTF8.GetBytes("$"), 0, 1);
        var results = digester.GetResults();
        assertEquals("3cdf2936da2fc556bfa533ab1eb59ce710ac80e5", results[0].HashAsHex());
        assertEquals("c3e97dd6e97fb5125688c97f36720cbe", results[1].HashAsHex());
        assertEquals("09fc96082d34c2dfc1295d92073b5ea1dc8ef8da95f14dfded011ffb96d3e54b", results[2].HashAsHex());
    }

    [Fact]
    public void AllTypesHashTheSameData()
    {
        // ED2K and TTH are Freenet's own implementations; the others must match .NET's.
        byte[] data = new byte[100000];
        new JavaRandom(3).NextBytes(data);
        var digester = MultiHashDigester.FromBitmask(-1);
        digester.Update(data, 0, 40000);
        digester.Update(data, 40000, 60000);
        var r = digester.GetResults();
        assertEquals(HashType.Values().Length, r.Count);
        assertArrayEquals(SHA1.HashData(data), HashResult.Get(r.ToArray(), HashType.SHA1));
        assertArrayEquals(MD5.HashData(data), HashResult.Get(r.ToArray(), HashType.MD5));
        assertArrayEquals(SHA384.HashData(data), HashResult.Get(r.ToArray(), HashType.SHA384));
        assertArrayEquals(SHA512.HashData(data), HashResult.Get(r.ToArray(), HashType.SHA512));
    }
}

public class MultiHashOutputStreamTest
{
    private static readonly byte[] MESSAGE = Encoding.UTF8.GetBytes("Hello, World!");
    private const string MESSAGE_MD5 = "65a8e27d8879283831b664bd8b7f0ad4";

    [Fact]
    public void Write()
    {
        var output = new MemoryStream();
        var hash = new MultiHashOutputStream(output, HashType.MD5.bitmask);
        hash.WriteByte(MESSAGE[0]);
        hash.Write(MESSAGE, 1, MESSAGE.Length - 1);
        assertArrayEquals(MESSAGE, output.ToArray());
        HashResult[] results = hash.GetResults();
        assertEquals(1, results.Length);
        assertEquals(HashType.MD5, results[0].type);
        assertEquals(MESSAGE_MD5, results[0].HashAsHex());
    }
}

public class MultiHashInputStreamTest
{
    private static readonly byte[] MESSAGE = Encoding.UTF8.GetBytes("Hello, World!");
    private const string MESSAGE_MD5 = "65a8e27d8879283831b664bd8b7f0ad4";
    private readonly MultiHashInputStream hash = new(new MemoryStream(MESSAGE), HashType.MD5.bitmask);

    private void AssertMd5()
    {
        HashResult[] results = hash.GetResults();
        assertEquals(1, results.Length);
        assertEquals(HashType.MD5, results[0].type);
        assertEquals(MESSAGE_MD5, results[0].HashAsHex());
    }

    [Fact]
    public void Read()
    {
        byte[] buf = new byte[MESSAGE.Length];
        buf[0] = (byte)hash.ReadByte();
        assertEquals(buf.Length - 1, hash.Read(buf, 1, buf.Length - 1));
        assertEquals(-1, hash.ReadByte());
        assertEquals((long)MESSAGE.Length, hash.GetReadBytes());
        assertArrayEquals(MESSAGE, buf);
        AssertMd5();
    }

    [Fact]
    public void Skip()
    {
        assertEquals(1L, hash.Skip(1));
        assertEquals((long)MESSAGE.Length - 1, hash.Skip(long.MaxValue));
        assertEquals(-1, hash.ReadByte());
        assertEquals((long)MESSAGE.Length, hash.GetReadBytes());
        AssertMd5();
    }

    [Fact]
    public void SkipZero()
    {
        assertEquals(0L, hash.Skip(0));
        assertEquals(0L, hash.GetReadBytes());
    }

    [Fact]
    public void SkipLong()
    {
        byte[] data = new byte[18 * 1024];
        Random.Shared.NextBytes(data);
        byte[] expectedHash = System.Security.Cryptography.SHA256.HashData(data);
        var stream = new MultiHashInputStream(new MemoryStream(data), HashType.SHA256.bitmask);
        assertEquals(17L * 1024, stream.Skip(17 * 1024));
        assertEquals(1024L, stream.Skip(2048));
        assertEquals((long)data.Length, stream.GetReadBytes());
        assertArrayEquals(expectedHash, HashResult.Get(stream.GetResults(), HashType.SHA256));
    }

    [Fact]
    public void SkipAtEnd()
    {
        assertEquals((long)MESSAGE.Length, hash.Skip(MESSAGE.Length));
        assertEquals(0L, hash.Skip(1));
    }

    [Fact]
    public void MarkResetNotSupported()
    {
        assertFalse(hash.MarkSupported());
        Assert.Throws<IOException>(() => hash.Reset());
    }
}

public class BlockCiphersTest
{
    [Fact]
    public void IsCompatibleWithReferenceAes()
    {
        // The Java test compares the JCE cipher with BouncyCastle's AESEngine; here the .NET AES
        // ECB cipher is compared with the pure Rijndael implementation (128-bit block).
        IBCBlockCipher selected = BlockCiphers.Aes();
        assertEquals(16, selected.GetBlockSize());
        assertEquals("AES", selected.GetAlgorithmName());
        foreach (int keyLen in new[] { 16, 24, 32 })
        {
            byte[] key = RandomNumberGenerator.GetBytes(keyLen);
            var reference = new Freenet.Crypt.Ciphers.Rijndael(keyLen * 8, 128);
            reference.Initialize(key);
            selected.Init(true, key);
            byte[] block = RandomNumberGenerator.GetBytes(24);
            byte[] expectedOut = new byte[16];
            reference.Encipher(block.AsSpan(0, 16).ToArray(), expectedOut);
            byte[] actualOut = new byte[block.Length];
            assertEquals(16, selected.ProcessBlock(block, 0, actualOut, 0));
            assertArrayEquals(expectedOut, actualOut.AsSpan(0, 16).ToArray());
        }
    }
}

public class CRCChecksumCheckerTest
{
    private readonly ChecksumChecker checker = ChecksumChecker.Create(ChecksumChecker.CHECKSUM_CRC);

    [Fact]
    public void KnownValueAndAppend()
    {
        byte[] data = Encoding.ASCII.GetBytes("123456789");
        // CRC-32 check value 0xCBF43926, written little-endian (Fields.intToBytes).
        assertArrayEquals(new byte[] { 0x26, 0x39, 0xF4, 0xCB }, checker.GenerateChecksum(data));
        byte[] appended = checker.AppendChecksum(data);
        assertEquals(13, appended.Length);
        assertTrue(checker.CheckChecksum(appended, 0, 9, appended.AsSpan(9).ToArray()));
        appended[3] ^= 1;
        Assert.Throws<ChecksumFailedException>(() => checker.VerifyChecksum(appended, 0, 9, appended.AsSpan(9).ToArray()));
        Assert.Throws<ArgumentException>(() => ChecksumChecker.Create(2));
        assertEquals(12, checker.LengthAndChecksumOverhead());
    }

    [Fact]
    public void WriterSkipsPrefixAndStripRoundTrip()
    {
        byte[] data = new byte[100000];
        new JavaRandom(1).NextBytes(data);
        var ms = new MemoryStream();
        var w = checker.ChecksumWriter(ms, 10);
        w.Write(data, 0, 5);
        w.Write(data, 5, 30);
        w.WriteByte(data[35]);
        w.Write(data, 36, data.Length - 36);
        w.Dispose();
        byte[] written = ms.ToArray();
        assertEquals(data.Length + 4, written.Length);
        assertArrayEquals(checker.GenerateChecksum(data, 10, data.Length - 10), written.AsSpan(data.Length).ToArray());

        // copyAndStripChecksum verifies the whole data (no prefix here).
        ms = new MemoryStream();
        checker.WriteAndChecksum(ms, data);
        var output = new MemoryStream();
        checker.CopyAndStripChecksum(new MemoryStream(ms.ToArray()), output, data.Length);
        assertArrayEquals(data, output.ToArray());
        byte[] bad = ms.ToArray();
        bad[500] ^= 0x40;
        Assert.Throws<ChecksumFailedException>(() => checker.CopyAndStripChecksum(new MemoryStream(bad), Stream.Null, data.Length));
        Assert.Throws<EOFException>(() => checker.CopyAndStripChecksum(new MemoryStream(bad, 0, 1000), Stream.Null, data.Length));
    }

    [Fact]
    public void ReadAndChecksumZeroesOnFailure()
    {
        byte[] data = [1, 2, 3, 4, 5];
        byte[] stream = checker.AppendChecksum(data);
        byte[] buf = new byte[5];
        checker.ReadAndChecksum(new DataInputStream(new MemoryStream(stream)), buf, 0, 5);
        assertArrayEquals(data, buf);
        stream[0] = 9;
        Assert.Throws<ChecksumFailedException>(() => checker.ReadAndChecksum(new DataInputStream(new MemoryStream(stream)), buf, 0, 5));
        assertArrayEquals(new byte[5], buf);
    }

    [Fact]
    public void WithLengthRoundTrip()
    {
        byte[] data = new byte[5000];
        new JavaRandom(2).NextBytes(data);
        var bf = new ArrayBucketFactory();
        var ms = new MemoryStream();
        using (var os = checker.ChecksumWriterWithLength(ms, bf)) os.Write(data);
        assertEquals(data.Length + 12, (int)ms.Length);
        using var back = checker.ChecksumReaderWithLength(new MemoryStream(ms.ToArray()), bf, 10000);
        var copy = new MemoryStream();
        back.CopyTo(copy);
        assertArrayEquals(data, copy.ToArray());
        Assert.Throws<IOException>(() => checker.ChecksumReaderWithLength(new MemoryStream(ms.ToArray()), bf, 100));
    }
}
