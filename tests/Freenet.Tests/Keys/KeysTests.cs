using System.Text;
using Freenet.Client;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Support;
using Freenet.Support.IO;
using Freenet.Support.Mathematics;
using Xunit;
using static Freenet.Tests.JUnit;
using COMPRESSOR_TYPE = Freenet.Support.Compress.ICompressor.COMPRESSOR_TYPE;

namespace Freenet.Keys.Tests;

public class ClientCHKBlockTest
{
    [Fact]
    public void TestEncodeDecodeEmptyBlock()
    {
        byte[] buf = [];
        CheckBlock(buf, false);
        CheckBlock(buf, true);
    }

    [Fact]
    public void TestEncodeDecodeFullBlock()
    {
        byte[] fullBlock = new byte[CHKBlock.DATA_LENGTH];
        var random = new MersenneTwister(42);
        for (int i = 0; i < 10; i++)
        {
            random.NextBytes(fullBlock);
            CheckBlock(fullBlock, false);
            CheckBlock(fullBlock, true);
        }
    }

    [Fact]
    public void TestEncodeDecodeShortInteger()
    {
        for (int i = 0; i < 100; i++)
        {
            byte[] s = Encoding.UTF8.GetBytes(i.ToString());
            CheckBlock(s, false);
            CheckBlock(s, true);
        }
    }

    [Fact]
    public void TestEncodeDecodeRandomLength()
    {
        var random = new MersenneTwister(42);
        for (int i = 0; i < 10; i++)
        {
            byte[] buf = new byte[random.NextInt(CHKBlock.DATA_LENGTH + 1)];
            random.NextBytes(buf);
            CheckBlock(buf, false);
            CheckBlock(buf, true);
        }
    }

    [Fact]
    public void TestEncodeDecodeNearlyFullBlock()
    {
        var random = new MersenneTwister(68);
        for (int i = 0; i < 10; i++)
        {
            byte[] buf = new byte[CHKBlock.DATA_LENGTH - i];
            random.NextBytes(buf);
            CheckBlock(buf, false);
            CheckBlock(buf, true);
        }
        for (int i = 0; i < 10; i++)
        {
            byte[] buf = new byte[CHKBlock.DATA_LENGTH - (1 << i)];
            random.NextBytes(buf);
            CheckBlock(buf, false);
            CheckBlock(buf, true);
        }
    }

    [Fact]
    public void TestCompressibleDataAndUri()
    {
        // Compressible data goes through Key.compress (gzip first) and the key round-trips via its URI.
        byte[] data = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("hello freenet ", 5000)));
        var block = ClientCHKBlock.Encode(new ArrayBucket(data), false, false, -1, data.Length, null, null, Key.ALGO_AES_CTR_256_SHA256);
        ClientCHK key = block.GetClientKey();
        assertTrue(key.IsCompressed());
        assertEquals(COMPRESSOR_TYPE.GZIP.metadataID, key.compressionAlgorithm);
        FreenetURI uri = key.GetURI();
        var key2 = new ClientCHK(new FreenetURI(uri.ToString()));
        assertEquals(key, key2);
        var check = new ClientCHKBlock(CHKBlock.Construct(block.GetBlock().data, block.GetBlock().headers, Key.ALGO_AES_CTR_256_SHA256), key2);
        assertArrayEquals(data, BucketTools.ToByteArray(check.Decode(new ArrayBucketFactory(), data.Length, false)));
        Assert.Throws<TooBigException>(() => check.Decode(new ArrayBucketFactory(), 100, false));
        // A wrong key fails to decode.
        byte[] badKey = (byte[])key.cryptoKey.Clone();
        badKey[0] ^= 1;
        var wrong = new ClientCHK(key.routingKey, badKey, false, Key.ALGO_AES_CTR_256_SHA256, key.compressionAlgorithm);
        Assert.Throws<CHKDecodeException>(() => new ClientCHKBlock(block.GetBlock(), wrong).Decode(new ArrayBucketFactory(), data.Length, false));
        // A tampered block fails verification.
        byte[] badData = (byte[])block.GetBlock().data.Clone();
        badData[100] ^= 1;
        Assert.Throws<CHKVerifyException>(() => new ClientCHKBlock(badData, block.GetBlock().headers, key, true));
    }

    private static void CheckBlock(byte[] data, bool newAlgo)
    {
        byte cryptoAlgorithm = newAlgo ? Key.ALGO_AES_CTR_256_SHA256 : Key.ALGO_AES_PCFB_256_SHA256;
        byte[] copyOfData = (byte[])data.Clone();
        ClientCHKBlock encodedBlock = ClientCHKBlock.Encode(new ArrayBucket(data), false, false, -1, data.Length, null, null, cryptoAlgorithm);
        // Not modified in-place.
        assertArrayEquals(copyOfData, data);
        ClientCHK key = encodedBlock.GetClientKey();
        if (newAlgo)
        {
            // Check with the pure Rijndael implementation.
            ClientCHKBlock otherEncodedBlock = ClientCHKBlock.Encode(new ArrayBucket(data), false, false, -1, data.Length, null, null, cryptoAlgorithm, true);
            assertTrue(key.Equals(otherEncodedBlock.GetClientKey()));
            assertArrayEquals(otherEncodedBlock.GetBlock().data, encodedBlock.GetBlock().data);
            assertArrayEquals(otherEncodedBlock.GetBlock().headers, encodedBlock.GetBlock().headers);
        }
        // Verify it.
        CHKBlock block = CHKBlock.Construct(encodedBlock.GetBlock().data, encodedBlock.GetBlock().headers, cryptoAlgorithm);
        var checkBlock = new ClientCHKBlock(block, key);
        assertArrayEquals(data, BucketTools.ToByteArray(checkBlock.Decode(new ArrayBucketFactory(), data.Length, false)));
        if (newAlgo) assertArrayEquals(data, BucketTools.ToByteArray(checkBlock.Decode(new ArrayBucketFactory(), data.Length, false, true)));
    }
}

public class FreenetURITest
{
    // Some URI for wAnnA? index
    private const string WANNA_USK_1 = "USK@5hH~39FtjA7A9~VXWtBKI~prUDTuJZURudDG0xFn3KA,GDgRGt5f6xqbmo-WraQtU54x4H~871Sho9Hz6hC-0RA,AQACAAE/Search/17/index_d51.xml";
    private const string WANNA_SSK_1 = "SSK@5hH~39FtjA7A9~VXWtBKI~prUDTuJZURudDG0xFn3KA,GDgRGt5f6xqbmo-WraQtU54x4H~871Sho9Hz6hC-0RA,AQACAAE/Search-17/index_d51.xml";
    private const string WANNA_CHK_1 = "CHK@DTCDUmnkKFlrJi9UlDDVqXlktsIXvAJ~ZTseyx5cAZs,PmA2rLgWZKVyMXxSn-ZihSskPYDTY19uhrMwqDV-~Sk,AAICAAI/index_d51.xml";
    private const string KSK_EXAMPLE = "KSK@gpl.txt";

    [Fact]
    public void TestSskForUSK()
    {
        var uri1 = new FreenetURI(WANNA_USK_1);
        var uri2 = new FreenetURI(WANNA_SSK_1);
        assertEquals(uri2, uri1.SskForUSK());
        assertEquals(uri1, uri2.UskForSSK());
        Assert.Throws<InvalidOperationException>(() => uri1.UskForSSK());
        Assert.Throws<InvalidOperationException>(() => uri2.SskForUSK());
        Assert.Throws<InvalidOperationException>(() => new FreenetURI(WANNA_CHK_1).SskForUSK());
        Assert.Throws<InvalidOperationException>(() => new FreenetURI(WANNA_CHK_1).UskForSSK());
        Assert.Throws<InvalidOperationException>(() => new FreenetURI(
            "SSK@5hH~39FtjA7A9~VXWtBKI~prUDTuJZURudDG0xFn3KA,GDgRGt5f6xqbmo-WraQtU54x4H~871Sho9Hz6hC-0RA,AQACAAE/Search-17XXXX/index_d51.xml").SskForUSK());
        Assert.Throws<InvalidOperationException>(() => new FreenetURI(
            "SSK@5hH~39FtjA7A9~VXWtBKI~prUDTuJZURudDG0xFn3KA,GDgRGt5f6xqbmo-WraQtU54x4H~871Sho9Hz6hC-0RA,AQACAAE/Search17/index_d51.xml").SskForUSK());
    }

    [Fact]
    public void TestDeriveRequestURIFromInsertURI()
    {
        var chk = new FreenetURI("CHK@DTCDUmnkKFlrJi9UlDDVqXlktsIXvAJ~ZTseyx5cAZs,PmA2rLgWZKVyMXxSn-ZihSskPYDTY19uhrMwqDV-~Sk,AAICAAI/index_d51.xml");
        assertEquals(chk, chk.DeriveRequestURIFromInsertURI());
        var ksk = new FreenetURI("KSK@test");
        assertEquals(ksk, ksk.DeriveRequestURIFromInsertURI());
        // Real keys made by the Java node: the request URI's pubkey hash comes from the insert URI's private key.
        var requestUriUSK = new FreenetURI("USK@sdFxM0Z4zx4-gXhGwzXAVYvOUi6NRfdGbyJa797bNAg,ZP4aASnyZax8nYOvCOlUebegsmbGQIXfVzw7iyOsXEc,AQACAAE/WebOfTrust/5");
        var insertUriUSK = new FreenetURI("USK@ZTeIa1g4T3OYCdUFfHrFSlRnt5coeFFDCIZxWSb7abs,ZP4aASnyZax8nYOvCOlUebegsmbGQIXfVzw7iyOsXEc,AQECAAE/WebOfTrust/5");
        assertEquals(requestUriUSK, insertUriUSK.DeriveRequestURIFromInsertURI());
        Assert.Throws<MalformedURLException>(() => requestUriUSK.DeriveRequestURIFromInsertURI());
        var requestUriSSK = new FreenetURI("SSK@sdFxM0Z4zx4-gXhGwzXAVYvOUi6NRfdGbyJa797bNAg,ZP4aASnyZax8nYOvCOlUebegsmbGQIXfVzw7iyOsXEc,AQACAAE/WebOfTrust-5");
        var insertUriSSK = new FreenetURI("SSK@ZTeIa1g4T3OYCdUFfHrFSlRnt5coeFFDCIZxWSb7abs,ZP4aASnyZax8nYOvCOlUebegsmbGQIXfVzw7iyOsXEc,AQECAAE/WebOfTrust-5");
        assertEquals(requestUriSSK, insertUriSSK.DeriveRequestURIFromInsertURI());
        Assert.Throws<MalformedURLException>(() => requestUriSSK.DeriveRequestURIFromInsertURI());
        var requestUriSSKPlain = new FreenetURI("SSK@sdFxM0Z4zx4-gXhGwzXAVYvOUi6NRfdGbyJa797bNAg,ZP4aASnyZax8nYOvCOlUebegsmbGQIXfVzw7iyOsXEc,AQACAAE/");
        var insertUriSSKPlain = new FreenetURI("SSK@ZTeIa1g4T3OYCdUFfHrFSlRnt5coeFFDCIZxWSb7abs,ZP4aASnyZax8nYOvCOlUebegsmbGQIXfVzw7iyOsXEc,AQECAAE/");
        assertEquals(requestUriSSKPlain, insertUriSSKPlain.DeriveRequestURIFromInsertURI());
        Assert.Throws<MalformedURLException>(() => requestUriSSKPlain.DeriveRequestURIFromInsertURI());
    }

    [Fact]
    public void BrokenUskLinkResultsInMalformedUrlException() => Assert.Throws<MalformedURLException>(() => new FreenetURI("USK@/broken/0"));

    [Fact]
    public void BrokenSskLinkResultsInMalformedUrlException() => Assert.Throws<MalformedURLException>(() => new FreenetURI("SSK@/broken-0"));

    [Fact]
    public void SskCanBeCreatedWithoutRoutingKey() => _ = new FreenetURI("SSK@");

#pragma warning disable CS0618
    [Fact]
    public void InternedUskIsPreserved()
    {
        var uri1 = new FreenetURI(WANNA_USK_1);
        assertEquals(uri1.ToString(), uri1.Intern().ToString());
    }
#pragma warning restore CS0618

    [Fact]
    public void AddedValidSchemaPrefixesAreIgnored()
    {
        foreach (string prefix in new[] { "freenet", "web+freenet", "ext+freenet", "hypha", "hyphanet", "web+hypha", "web+hyphanet", "ext+hypha", "ext+hyphanet" })
        {
            assertEquals(WANNA_USK_1, new FreenetURI(prefix + ":" + WANNA_USK_1).ToString());
            assertEquals(WANNA_SSK_1, new FreenetURI(prefix + ":" + WANNA_SSK_1).ToString());
            assertEquals(WANNA_CHK_1, new FreenetURI(prefix + ":" + WANNA_CHK_1).ToString());
            assertEquals(KSK_EXAMPLE, new FreenetURI(prefix + ":" + KSK_EXAMPLE).ToString());
        }
    }

    [Fact]
    public void ParsingAndHelpers()
    {
        var u = new FreenetURI("http://127.0.0.1:8888/" + WANNA_USK_1 + "?max-size=100");
        assertEquals(WANNA_USK_1, u.ToString());
        assertEquals("USK", u.GetKeyType());
        assertEquals("Search", u.GetDocName());
        assertEquals(17L, u.GetSuggestedEdition());
        assertEquals("index_d51.xml", u.GetMetaString());
        assertEquals("freenet:" + WANNA_USK_1, u.ToASCIIString());
        assertEquals("USK@.../Search/17/index_d51.xml", u.ToShortString());
        assertEquals("Search-17-index_d51.xml", u.GetPreferredFilename());
        assertEquals(18L, u.SetSuggestedEdition(18).GetSuggestedEdition());
        assertEquals("a", u.PushMetaString("a").LastMetaString());
        assertFalse(u.PopMetaString().HasMetaStrings());
        // Spaces and non-ASCII are percent-encoded in the ASCII form, kept in the plain form.
        var ksk = new FreenetURI("KSK@hello%20wörld/x");
        assertEquals("hello wörld", ksk.GetDocName());
        assertEquals("freenet:KSK@hello%20w%c3%b6rld/x", ksk.ToASCIIString());
        // CHK extensions are stripped.
        var chk = new FreenetURI("CHK@DTCDUmnkKFlrJi9UlDDVqXlktsIXvAJ~ZTseyx5cAZs,PmA2rLgWZKVyMXxSn-ZihSskPYDTY19uhrMwqDV-~Sk,AAICAAI.mp3");
        assertEquals(new FreenetURI(WANNA_CHK_1).GetRoutingKey(), chk.GetRoutingKey());
        Assert.Throws<MalformedURLException>(() => new FreenetURI("XYZ@abc"));
        Assert.Throws<MalformedURLException>(() => new FreenetURI("no at sign"));
        Assert.Throws<InsertException>(() => new FreenetURI(WANNA_CHK_1).CheckInsertURI());
        new FreenetURI(WANNA_CHK_1).PopMetaString().CheckInsertURI();
        // Ordering and equality.
        assertEquals(0, new FreenetURI(WANNA_SSK_1).CompareTo(new FreenetURI(WANNA_SSK_1)));
        assertTrue(new FreenetURI(WANNA_CHK_1).CompareTo(new FreenetURI(WANNA_SSK_1)) < 0);
        assertEquals(new FreenetURI(WANNA_SSK_1).GetHashCode(), new FreenetURI(WANNA_SSK_1).GetHashCode());
    }

    [Fact]
    public void BinaryKeyRoundTrip()
    {
        foreach (string s in new[] { WANNA_CHK_1, WANNA_SSK_1, KSK_EXAMPLE + "/meta" })
        {
            var uri = new FreenetURI(s);
            var ms = new MemoryStream();
            uri.WriteFullBinaryKeyWithLength(new DataOutputStream(ms));
            var back = FreenetURI.ReadFullBinaryKeyWithLength(new DataInputStream(new MemoryStream(ms.ToArray())));
            assertEquals(uri, back);
        }
        Assert.Throws<MalformedURLException>(() => new FreenetURI(WANNA_USK_1).WriteFullBinaryKeyWithLength(new DataOutputStream(new MemoryStream())));
    }

    [Fact]
    public void BaseClientKeys()
    {
        assertTrue(BaseClientKey.GetBaseKey(new FreenetURI(WANNA_CHK_1)) is ClientCHK);
        assertTrue(BaseClientKey.GetBaseKey(new FreenetURI(WANNA_SSK_1)) is ClientSSK);
        assertTrue(BaseClientKey.GetBaseKey(new FreenetURI(WANNA_USK_1)) is USK);
        assertTrue(BaseClientKey.GetBaseKey(new FreenetURI(KSK_EXAMPLE)) is ClientKSK);
        var usk = USK.Create(new FreenetURI(WANNA_USK_1).PopMetaString());
        assertEquals("Search-17", usk.GetSSK(17).docName);
        assertEquals(new FreenetURI(WANNA_SSK_1).PopMetaString(), usk.GetSSK(17).GetURI());
        assertEquals(new FreenetURI(WANNA_USK_1).PopMetaString(), usk.TurnMySSKIntoUSK(new FreenetURI(WANNA_SSK_1).PopMetaString()));
        assertEquals(new FreenetURI(WANNA_CHK_1).PopMetaString(), new ClientCHK(new FreenetURI(WANNA_CHK_1)).GetURI());
    }
}

public class SSKTest
{
    private const string UNCOMPRESSED_DATA_1 = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaabbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"
        + "aksjdhaskjsdhaskjdhaksjdhkajsdhkasdhkqhdioqahdkashdkashdnkashdnaskdhnkasjhdnkasjhdnkasjhdnkasjhdnkasjhdnkashdnkasjhdnkasjhdnkasjhndkasjhdna"
        + "djjjjjjjjjjjjjjj3j12j312j312j312j31j23hj123niah1ia3h1iu2b321uiab31ugb312gba38gab23igb12i3ag1b2ig3bi1g3bi1gba3iu12ba3iug1bi3ug1b2i3gab1i2ua3";

    private const string CLIENT_URI = "SSK@AJrVygeiL9L1kQwaREMSSTIZSBoMKz2sok-d5rHG~LHd,94rxy87rAIFvF2xN0Rd6NXtwHROaneJ83ZC965wPcb4,AQECAAE/foo";
    private static readonly byte[] RAW_BLOCK_DATA = [106, 126, 184, 5, 53, 231, 184, 56, 125, 160, 237, 132, 240, 197, 248, 210, 213, 220, 172, 30, 163, 29, 220, 164, 123, 139, 178, 114, 118, 28, 71, 128, 198, 167, 68, 230, 249, 242, 94, 228, 150, 191, 143, 241, 128, 211, 99, 185, 253, 83, 58, 79, 11, 62, 13, 194, 31, 16, 0, 212, 25, 81, 117, 200, 44, 99, 93, 30, 151, 43, 207, 76, 3, 112, 203, 17, 251, 161, 154, 232, 109, 28, 140, 219, 254, 116, 6, 50, 180, 142, 92, 187, 68, 8, 126, 208, 241, 239, 252, 66, 47, 245, 237, 1, 176, 38, 184, 117, 17, 7, 67, 216, 179, 26, 15, 18, 108, 75, 122, 26, 62, 121, 101, 13, 248, 16, 204, 48, 83, 15, 44, 181, 173, 10, 18, 178, 64, 168, 253, 83, 40, 23, 105, 110, 204, 199, 234, 220, 45, 59, 242, 103, 50, 38, 22, 244, 165, 64, 155, 12, 191, 253, 112, 0, 225, 65, 179, 2, 204, 10, 79, 42, 191, 18, 166, 140, 14, 132, 148, 74, 240, 68, 31, 41, 240, 3, 97, 219, 28, 220, 253, 253, 114, 68, 144, 56, 16, 95, 106, 214, 74, 238, 214, 75, 78, 10, 150, 68, 23, 118, 215, 215, 120, 112, 144, 112, 54, 60, 25, 85, 109, 85, 22, 223, 158, 34, 3, 11, 135, 153, 190, 229, 6, 9, 101, 94, 83, 28, 203, 92, 24, 214, 249, 205, 149, 14, 121, 121, 234, 116, 128, 17, 192, 36, 156, 3, 26, 238, 199, 186, 4, 204, 153, 148, 80, 173, 63, 107, 103, 67, 140, 14, 141, 148, 39, 130, 61, 53, 130, 58, 150, 42, 249, 220, 197, 98, 145, 171, 211, 110, 117, 73, 87, 240, 222, 1, 91, 164, 182, 100, 163, 105, 191, 176, 139, 105, 243, 99, 160, 202, 1, 231, 149, 132, 67, 93, 174, 149, 142, 248, 100, 230, 169, 186, 59, 236, 135, 209, 145, 246, 31, 172, 98, 49, 230, 225, 164, 40, 109, 169, 249, 49, 61, 88, 100, 120, 196, 185, 143, 194, 211, 255, 53, 221, 62, 167, 127, 115, 252, 226, 197, 8, 126, 247, 111, 176, 91, 129, 191, 117, 115, 11, 63, 188, 145, 197, 144, 151, 242, 184, 240, 83, 177, 144, 214, 204, 154, 113, 132, 208, 53, 245, 194, 14, 255, 116, 64, 255, 15, 124, 163, 61, 177, 166, 81, 117, 143, 55, 76, 181, 138, 215, 144, 28, 8, 254, 136, 156, 171, 195, 178, 75, 209, 167, 118, 50, 32, 123, 160, 77, 103, 103, 229, 58, 252, 143, 248, 12, 44, 57, 33, 226, 216, 15, 204, 40, 226, 65, 25, 25, 72, 163, 112, 26, 161, 17, 99, 166, 242, 22, 186, 138, 117, 242, 188, 234, 236, 182, 128, 148, 88, 25, 75, 197, 187, 178, 251, 124, 203, 138, 127, 162, 24, 153, 41, 248, 200, 244, 227, 96, 159, 4, 26, 207, 31, 197, 60, 1, 210, 57, 216, 153, 224, 253, 185, 222, 245, 134, 25, 17, 254, 54, 193, 223, 231, 75, 114, 26, 42, 88, 81, 214, 95, 94, 193, 101, 177, 177, 197, 21, 16, 214, 178, 189, 67, 58, 67, 222, 62, 156, 204, 177, 203, 78, 16, 141, 177, 182, 90, 70, 207, 38, 33, 165, 104, 95, 46, 113, 120, 210, 19, 214, 215, 137, 142, 194, 29, 1, 148, 220, 228, 110, 86, 62, 45, 71, 215, 229, 147, 93, 4, 94, 95, 196, 87, 145, 16, 172, 115, 75, 21, 57, 39, 170, 195, 137, 23, 147, 33, 134, 184, 180, 190, 139, 49, 39, 225, 254, 49, 103, 110, 36, 213, 32, 169, 113, 252, 90, 26, 45, 211, 138, 198, 45, 184, 206, 209, 30, 113, 194, 236, 134, 64, 89, 98, 198, 137, 245, 60, 46, 82, 37, 175, 80, 193, 213, 29, 151, 26, 107, 179, 235, 251, 188, 178, 185, 211, 17, 230, 120, 124, 95, 59, 38, 60, 113, 101, 88, 91, 137, 186, 56, 19, 34, 68, 176, 172, 199, 195, 243, 29, 152, 171, 145, 60, 243, 115, 250, 77, 177, 222, 237, 244, 129, 252, 77, 88, 235, 16, 27, 23, 100, 246, 32, 178, 75, 77, 30, 246, 5, 65, 205, 150, 68, 196, 176, 38, 113, 128, 43, 124, 187, 140, 128, 132, 175, 228, 81, 254, 11, 14, 132, 179, 38, 161, 185, 210, 147, 48, 178, 105, 194, 188, 155, 12, 119, 169, 144, 40, 77, 147, 185, 251, 245, 104, 79, 95, 0, 251, 80, 121, 3, 157, 79, 56, 163, 34, 221, 95, 157, 231, 213, 36, 110, 195, 173, 211, 131, 90, 19, 159, 80, 180, 41, 198, 22, 254, 49, 122, 90, 142, 91, 216, 180, 15, 47, 78, 105, 177, 123, 114, 224, 252, 193, 151, 119, 2, 1, 12, 208, 88, 177, 136, 65, 208, 4, 43, 129, 236, 30, 226, 64, 29, 12, 130, 214, 214, 142, 194, 49, 208, 203, 209, 227, 242, 185, 247, 13, 210, 145, 59, 107, 218, 55, 22, 135, 196, 34, 53, 23, 11, 127, 222, 208, 237, 138, 63, 25, 191, 29, 123, 132, 240, 156, 157, 96, 104, 248, 107, 68, 251, 63, 158, 119, 195, 139, 218, 46, 210, 246, 234, 166, 159, 168, 7, 39, 254, 150, 27, 159, 219, 187, 202, 247, 44, 110, 43, 246, 42, 183, 102, 198, 182, 244, 234, 90, 236, 6, 145, 84, 57, 168, 242, 167, 53, 126, 30, 63, 247, 25, 189, 3, 26, 217, 144, 166, 129, 60, 33, 216, 102, 77, 200, 147, 159, 14, 58, 206, 107, 44, 101, 161, 137, 170, 41, 224, 20, 0, 179, 73, 137, 106, 226, 171, 70, 168, 198, 89, 32, 122, 223, 24, 231, 211, 50, 239, 78, 40, 19, 195, 5, 146, 220, 88, 140, 163, 88, 112, 11, 154, 99, 97, 170, 153, 47, 188, 224, 191, 42, 78, 236, 187, 69, 157, 132, 242, 129, 72, 199, 108, 37, 153, 42, 124, 89, 220, 223, 178, 133, 116, 58, 195, 33, 142, 49, 100, 94, 253, 128, 196, 56, 67, 143, 254];
    private static readonly byte[] RAW_BLOCK_HEADERS = [0, 1, 0, 2, 230, 138, 194, 132, 172, 178, 139, 99, 120, 98, 38, 194, 39, 140, 199, 109, 164, 255, 170, 103, 63, 231, 195, 127, 174, 21, 221, 1, 87, 123, 66, 62, 146, 141, 108, 45, 227, 231, 142, 211, 144, 201, 81, 94, 138, 166, 146, 126, 0, 110, 73, 57, 212, 32, 76, 146, 193, 192, 127, 56, 200, 86, 34, 176, 91, 54, 244, 0, 51, 136, 137, 222, 128, 123, 142, 68, 78, 117, 86, 111, 66, 43, 164, 105, 75, 68, 161, 231, 121, 96, 179, 113, 251, 76, 187, 207, 36, 156, 175, 4, 61, 253, 135, 38, 164, 33, 88, 39, 120, 90, 235, 106, 53, 108, 63, 193, 230, 212, 167, 208, 76, 160, 133, 81, 243, 122, 80, 94, 68, 246, 123, 210];

    private static byte[] Data() => Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(UNCOMPRESSED_DATA_1, 6)));

    /// <summary>From OldLZMACompressorTest: decodes an SSK block (old LZMA compression) made by the Java node.</summary>
    [Fact]
    public void TestCanUncompressKeyCompressedWithOldLzma()
    {
        var block = new ClientSSKBlock(RAW_BLOCK_DATA, RAW_BLOCK_HEADERS, InsertableClientSSK.Create(new FreenetURI(CLIENT_URI)), false);
        byte[] decoded = block.MemoryDecode();
        assertArrayEquals(Data(), decoded);
        assertEquals(COMPRESSOR_TYPE.LZMA.metadataID, block.GetCompressionCodec());
        assertFalse(block.IsMetadata());
    }

    /// <summary>Re-creates the same block the way the Java test data was made, and compares every byte.</summary>
    [Fact]
    public void TestEncodeMatchesJavaNode()
    {
        var random = new DummyRandomSource();
        InsertableClientSSK ik = InsertableClientSSK.Create(new FreenetURI(CLIENT_URI));
        assertEquals(CLIENT_URI, ik.GetInsertURI().ToString());
        byte[] data = Data();
        var bucket = new SimpleReadOnlyArrayBucket(data);
#pragma warning disable CS0618
        ClientSSKBlock clientSskBlock = ik.Encode(bucket, false, false, -1, bucket.Size(), random, COMPRESSOR_TYPE.LZMA.name);
#pragma warning restore CS0618
        assertArrayEquals(RAW_BLOCK_DATA, clientSskBlock.GetBlock().GetRawData());
        // Includes the deterministic (RFC 6979) DSA signature.
        assertArrayEquals(RAW_BLOCK_HEADERS, clientSskBlock.GetBlock().GetRawHeaders());
    }

    [Fact]
    public void TestRandomSskRoundTrip()
    {
        var random = new DummyRandomSource(7);
        InsertableClientSSK ik = InsertableClientSSK.CreateRandom(random, "doc");
        byte[] data = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("some text ", 300)));
        ClientSSKBlock block = ik.Encode(new ArrayBucket(data), true, false, -1, data.Length, random, null);
        // Fetch side: only the request URI and the block.
        var fetchKey = new ClientSSK(ik.GetURI());
        var keyBlock = Key.CreateBlock(block.GetKey().GetType(), block.GetKey().GetKeyBytes(), block.GetBlock().GetRawHeaders(), block.GetBlock().GetRawData(), block.GetBlock().GetPubkeyBytes());
        var decoded = (ClientSSKBlock)Key.CreateKeyBlock(fetchKey, keyBlock);
        assertArrayEquals(data, decoded.MemoryDecode());
        assertTrue(decoded.IsMetadata());
        // The insert URI derives the request URI.
        assertEquals(ik.GetURI(), ik.GetInsertURI().DeriveRequestURIFromInsertURI());
        // Tampering breaks the signature.
        byte[] headers = (byte[])block.GetBlock().GetRawHeaders().Clone();
        headers[headers.Length - 1] ^= 1;
        Assert.Throws<SSKVerifyException>(() => new SSKBlock(block.GetBlock().GetRawData(), headers, (NodeSSK)ik.GetNodeKey(true), false));
    }

    [Fact]
    public void TestKskIsDeterministic()
    {
        ClientKSK a = ClientKSK.Create("gpl.txt");
        ClientKSK b = ClientKSK.Create("gpl.txt");
        assertEquals(a.GetURI(), b.GetURI());
        assertArrayEquals(a.pubKeyHash, b.pubKeyHash);
        assertEquals("KSK@gpl.txt", a.GetURI().ToString());
        byte[] data = Encoding.UTF8.GetBytes("ksk payload");
        ClientSSKBlock block = a.Encode(new ArrayBucket(data), false, false, -1, data.Length, null, null);
        var fetch = (ClientSSK)BaseClientKey.GetBaseKey(new FreenetURI("KSK@gpl.txt"));
        var decoded = (ClientSSKBlock)Key.CreateKeyBlock(fetch, block.GetBlock());
        assertArrayEquals(data, decoded.MemoryDecode());
    }

    [Fact]
    public void TestNodeKeys()
    {
        var ik = InsertableClientSSK.CreateRandom(new DummyRandomSource(3), "x");
        var nodeKey = (NodeSSK)ik.GetNodeKey(true);
        byte[] full = nodeKey.GetFullKey();
        assertEquals(NodeSSK.FULL_KEY_LENGTH, full.Length);
        assertArrayEquals(nodeKey.GetRoutingKey(), NodeSSK.RoutingKeyFromFullKey(full));
        assertEquals(nodeKey, NodeSSK.Construct(full));
        var ms = new MemoryStream();
        nodeKey.Write(new DataOutputStream(ms));
        Key read = Key.Read(new DataInputStream(new MemoryStream(ms.ToArray())));
        assertEquals(nodeKey, read);
        double loc = nodeKey.ToNormalizedDouble();
        assertTrue(loc >= 0 && loc < 1);
        var chk = new NodeCHK(new byte[32], Key.ALGO_AES_CTR_256_SHA256);
        assertArrayEquals(chk.GetRoutingKey(), NodeCHK.RoutingKeyFromFullKey(chk.GetFullKey()));
        assertTrue(chk.CompareTo(nodeKey) > 0);
        assertTrue(nodeKey.CompareTo(chk) < 0);
        assertEquals("freenet.keys.NodeCHK@", chk.ToString().Substring(0, 21));
    }
}

public class FailureCodeTrackerTest
{
    [Fact]
    public void CountsAndSerialises()
    {
        var t = new FailureCodeTracker(false);
        t.Inc(FetchException.FetchExceptionMode.DATA_NOT_FOUND);
        t.Inc(FetchException.FetchExceptionMode.DATA_NOT_FOUND, 3);
        t.Inc(FetchException.FetchExceptionMode.ROUTE_NOT_FOUND, 2);
        assertEquals(6, t.TotalCount());
        assertEquals(4, t.GetErrorCount(FetchException.FetchExceptionMode.DATA_NOT_FOUND));
        assertFalse(t.IsOneCodeOnly());
        assertFalse(t.IsFatal(false));
        var ms = new MemoryStream();
        t.WriteFixedLengthTo(new DataOutputStream(ms));
        assertEquals(FailureCodeTracker.GetFixedLength(false), (int)ms.Length);
        var back = new FailureCodeTracker(false, new DataInputStream(new MemoryStream(ms.ToArray())));
        assertEquals(6, back.TotalCount());
        assertEquals(2, back.GetErrorCount(14));
        var fromFs = new FailureCodeTracker(false, t.ToFieldSet(false));
        assertEquals(6, fromFs.TotalCount());
        var merged = new FailureCodeTracker(false).Merge(t);
        merged.Inc(FetchException.FetchExceptionMode.INVALID_URI);
        assertTrue(merged.IsFatal(false));
        Assert.Throws<InvalidOperationException>(() => t.Inc(InsertException.InsertExceptionMode.COLLISION));
        var single = new FailureCodeTracker(true);
        single.Inc(InsertException.InsertExceptionMode.COLLISION);
        assertEquals(InsertException.InsertExceptionMode.COLLISION, InsertException.Construct(single)!.mode);
        assertNull(InsertException.Construct(new FailureCodeTracker(true)));
    }

    [Fact]
    public void ModesAndFatality()
    {
        assertEquals(FetchException.FetchExceptionMode.CANCELLED, FetchException.FetchExceptionMode.GetByCode(25));
        assertTrue(FetchException.IsFatal(FetchException.FetchExceptionMode.CANCELLED));
        assertFalse(FetchException.IsDefinitelyFatal(FetchException.FetchExceptionMode.CANCELLED));
        assertTrue(FetchException.IsErrorCode(37));
        assertFalse(FetchException.IsErrorCode(38));
        assertTrue(new FetchException(FetchException.FetchExceptionMode.ALL_DATA_NOT_FOUND).IsDNF());
        assertTrue(InsertException.IsFatal(InsertException.InsertExceptionMode.TOO_BIG));
        assertFalse(InsertException.IsFatal(InsertException.InsertExceptionMode.ROUTE_NOT_FOUND));
        Assert.Throws<ArgumentException>(() => InsertException.InsertExceptionMode.GetByCode(99));
    }
}
