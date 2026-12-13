using System.Buffers.Binary;
using System.Text;
using Freenet.Compat;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Freenet.Support.IO.Tests;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Crypt.Tests;

/// <summary>
/// Converted from freenet.crypt.EncryptedRandomAccessBufferTest. testSerialize (Java object
/// serialization) has no .NET equivalent; storeTo/restore covers persistence.
/// </summary>
public class EncryptedRandomAccessBufferTest : IDisposable
{
    private static readonly EncryptedRandomAccessBufferType[] types = EncryptedRandomAccessBufferType.Values();
    private static readonly byte[] message = Encoding.UTF8.GetBytes("message");
    private static readonly MasterSecret secret = new();
    private const long falseMagic = 0x2c158a6c8882ffd3L;
    private readonly string temporaryFolder = Directory.CreateTempSubdirectory("erab").FullName;

    public void Dispose()
    {
        try { Directory.Delete(temporaryFolder, true); } catch (Exception) { }
    }

    private static void ExpectMessage<T>(string msg, Action a) where T : Exception
    {
        var e = Assert.ThrowsAny<T>(a);
        assertTrue("message: " + e.Message, e.Message.Contains(msg));
    }

    [Fact]
    public void TestSuccesfulRoundTrip()
    {
        foreach (var type in types)
        {
            var bytes = new byte[100];
            var barat = new ByteArrayRandomAccessBuffer(bytes);
            var erat = new EncryptedRandomAccessBuffer(type, barat, secret, true);
            erat.Pwrite(0, message, 0, message.Length);
            var result = new byte[message.Length];
            erat.Pread(0, result, 0, result.Length);
            erat.Close();
            assertArrayEquals(message, result);
        }
    }

    [Fact]
    public void TestSuccesfulRoundTripReadHeader()
    {
        foreach (var type in types)
        {
            var bytes = new byte[100];
            var barat = new ByteArrayRandomAccessBuffer(bytes);
            var erat = new EncryptedRandomAccessBuffer(type, barat, secret, true);
            erat.Pwrite(0, message, 0, message.Length);
            erat.Close();
            var barat2 = new ByteArrayRandomAccessBuffer(bytes);
            var erat2 = new EncryptedRandomAccessBuffer(type, barat2, secret, false);
            var result = new byte[message.Length];
            erat2.Pread(0, result, 0, result.Length);
            erat2.Close();
            assertArrayEquals(message, result);
        }
    }

    [Fact]
    public void TestWrongERATType()
    {
        var bytes = new byte[100];
        var erat = new EncryptedRandomAccessBuffer(types[0], new ByteArrayRandomAccessBuffer(bytes), secret, true);
        erat.Close();
        var barat2 = new ByteArrayRandomAccessBuffer(bytes);
        ExpectMessage<IOException>("This is not an EncryptedRandomAccessBuffer", () => new EncryptedRandomAccessBuffer(types[1], barat2, secret, false));
    }

    [Fact]
    public void TestUnderlyingRandomAccessThingTooSmall()
    {
        var barat = new ByteArrayRandomAccessBuffer(new byte[10]);
        ExpectMessage<IOException>("Underlying RandomAccessBuffer is not long enough to include the footer.",
            () => new EncryptedRandomAccessBuffer(types[0], barat, secret, true));
    }

    [Fact]
    public void TestWrongMagic()
    {
        var bytes = new byte[100];
        var erat = new EncryptedRandomAccessBuffer(types[0], new ByteArrayRandomAccessBuffer(bytes), secret, true);
        erat.Close();
        var barat2 = new ByteArrayRandomAccessBuffer(bytes);
        var magic = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(magic, falseMagic);
        barat2.Pwrite(types[0].headerLen - 8, magic, 0, 8);
        ExpectMessage<IOException>("This is not an EncryptedRandomAccessBuffer!", () => new EncryptedRandomAccessBuffer(types[0], barat2, secret, false));
    }

    [Fact]
    public void TestWrongMasterSecret()
    {
        var bytes = new byte[100];
        var erat = new EncryptedRandomAccessBuffer(types[0], new ByteArrayRandomAccessBuffer(bytes), secret, true);
        erat.Close();
        var barat2 = new ByteArrayRandomAccessBuffer(bytes);
        ExpectMessage<GeneralSecurityException>("MAC is incorrect", () => new EncryptedRandomAccessBuffer(types[0], barat2, new MasterSecret(), false));
    }

    [Fact]
    public void TestNullInputs()
    {
        Assert.ThrowsAny<NullReferenceException>(() => new EncryptedRandomAccessBuffer(null, new ByteArrayRandomAccessBuffer(new byte[10]), secret, true));
        Assert.ThrowsAny<NullReferenceException>(() => new EncryptedRandomAccessBuffer(types[0], new ByteArrayRandomAccessBuffer(null), secret, true));
        Assert.ThrowsAny<NullReferenceException>(() => new EncryptedRandomAccessBuffer(types[0], null, secret, true));
        Assert.ThrowsAny<NullReferenceException>(() => new EncryptedRandomAccessBuffer(types[0], new ByteArrayRandomAccessBuffer(new byte[10]), null, true));
    }

    [Fact]
    public void TestSize()
    {
        var barat = new ByteArrayRandomAccessBuffer(new byte[100]);
        var erat = new EncryptedRandomAccessBuffer(types[0], barat, secret, true);
        assertEquals(erat.Size(), barat.Size() - types[0].headerLen);
    }

    [Fact]
    public void TestOffsetChecks()
    {
        var erat = new EncryptedRandomAccessBuffer(types[0], new ByteArrayRandomAccessBuffer(new byte[100]), secret, true);
        var result = new byte[20];
        ExpectMessage<ArgumentException>("Cannot read before zero", () => erat.Pread(-1, result, 0, 20));
        ExpectMessage<ArgumentException>("Cannot read before zero", () => erat.Pwrite(-1, result, 0, 20));
        ExpectMessage<IOException>("Cannot read after end: trying to read from 100 to 120 on block length " + erat.Size(), () => erat.Pread(100, result, 0, 20));
        ExpectMessage<IOException>("Cannot write after end: trying to write from 100 to 120 on block length " + erat.Size(), () => erat.Pwrite(100, result, 0, 20));
    }

    [Fact]
    public void TestClose()
    {
        var erat = new EncryptedRandomAccessBuffer(types[0], new ByteArrayRandomAccessBuffer(new byte[100]), secret, true);
        erat.Close();
        erat.Close();
        var result = new byte[20];
        ExpectMessage<IOException>("This RandomAccessBuffer has already been closed. It can no longer be read from.", () => erat.Pread(0, result, 0, 20));
        ExpectMessage<IOException>("This RandomAccessBuffer has already been closed. It can no longer be written to.", () => erat.Pwrite(0, result, 0, 20));
    }

    [Fact]
    public void TestStoreTo()
    {
        string tempFile = Path.Combine(temporaryFolder, "f");
        var buf = new byte[4096];
        var r = new JavaRandom(1267612);
        r.NextBytes(buf);
        var rafw = new FileRandomAccessBuffer(tempFile, buf.Length + types[0].headerLen, false);
        var eraf = new EncryptedRandomAccessBuffer(types[0], rafw, secret, true);
        eraf.Pwrite(0, buf, 0, buf.Length);
        var tmp = new byte[buf.Length];
        eraf.Pread(0, tmp, 0, buf.Length);
        assertArrayEquals(buf, tmp);
        var baos = new MemoryStream();
        var dos = new DataOutputStream(baos);
        eraf.StoreTo(dos);
        dos.Close();
        eraf.Close();
        var dis = new DataInputStream(new MemoryStream(baos.ToArray()));
        var restored = (EncryptedRandomAccessBuffer)BucketTools.RestoreRAFFrom(dis, null, null, secret);
        assertEquals(buf.Length, restored.Size());
        tmp = new byte[buf.Length];
        restored.Pread(0, tmp, 0, buf.Length);
        assertArrayEquals(buf, tmp);
        restored.Close();
        restored.Free();
    }

    /// <summary>The skippable ChaCha engine gives the same keystream as the javax-style CHACHA cipher, from any position.</summary>
    [Fact]
    public void TestChaChaEngineMatchesCipher()
    {
        var r = new JavaRandom(77);
        foreach (int keyLen in new[] { 16, 32 })
        {
            var key = new byte[keyLen];
            var iv = new byte[8];
            r.NextBytes(key);
            r.NextBytes(iv);
            var zeros = new byte[1000];
            var c = Cipher.GetInstance("CHACHA");
            c.Init(Cipher.ENCRYPT_MODE, new SecretKeySpec(key, "CHACHA"), new IvParameterSpec(iv));
            byte[] reference = c.Update(zeros);
            var e = new ChaChaEngine();
            e.Init(true, key, iv);
            for (int i = 0; i < 200; i++)
            {
                int pos = r.NextInt(900);
                int len = r.NextInt(100) + 1;
                e.Skip(pos - e.GetPosition());
                var o = new byte[len];
                e.ProcessBytes(new byte[len], 0, len, o, 0);
                assertArrayEquals(reference.AsSpan(pos, len).ToArray(), o);
                assertEquals((long)(pos + len), e.GetPosition());
            }
        }
    }
}

/// <summary>Converted from freenet.crypt.EncryptedRandomAccessBufferAltTest.</summary>
public class EncryptedRandomAccessBufferAltTest : RandomAccessBufferTestBase
{
    private static readonly EncryptedRandomAccessBufferType[] types = EncryptedRandomAccessBufferType.Values();
    private static readonly MasterSecret secret = new();
    private static readonly int[] TEST_LIST = [0, 1, 32, 64, 32768, 1024 * 1024, 1024 * 1024 + 1];

    public EncryptedRandomAccessBufferAltTest() : base(TEST_LIST) { }

    protected override IRandomAccessBuffer Construct(long size) =>
        new EncryptedRandomAccessBuffer(types[0], new ByteArrayRandomAccessBuffer((int)(size + types[0].headerLen)), secret, true);
}
