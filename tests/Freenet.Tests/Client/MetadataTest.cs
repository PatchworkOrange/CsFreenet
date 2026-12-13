using System.Text;
using Freenet.Client.Async;
using Freenet.Compat;
using Freenet.Keys;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Xunit;
using static Freenet.Client.InsertContext;
using static Freenet.Tests.JUnit;

namespace Freenet.Client.Tests;

/// <summary>
/// Metadata golden vectors. Expected bytes come from an independent Python encoder written
/// from the format description (/tmp/metaref/ref.py at port time), not from this port.
/// </summary>
public class MetadataTest
{
    private static readonly byte[] RK = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
    private static readonly byte[] CK = Enumerable.Range(100, 32).Select(i => (byte)i).ToArray();
    private static readonly byte[] EXTRA = [0, 3, 0, 0xff, 0xff];

    private const string CASE1 = "f053b2842d91482b000000000c000300ffff000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f6465666768696a6b6c6d6e6f707172737475767778797a7b7c7d7e7f80818283";
    private const string CASE2 = "f053b2842d91482b00000000080215000300ffff000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f6465666768696a6b6c6d6e6f707172737475767778797a7b7c7d7e7f80818283";
    private const string CASE3 = "f053b2842d91482b0000000000186170706c69636174696f6e2f782d746573742d7468696e67000300ffff000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f6465666768696a6b6c6d6e6f707172737475767778797a7b7c7d7e7f80818283";
    private const string CASE4 = "f053b2842d91482b00000400080219000e6469722f696e6465782e68746d6c";
    private const string CASE5 = "f053b2842d91482b00010004090355555555555555555555555555555555555555555555555555555555555555550000000000003039021900010000000a0000800000007f0000000000000200000001010101010101010101010101010101010101010101010101010101010101010102020202020202020202020202020202020202020202020202020202020202020303030303030303030303030303030303030303030303030303030303030303";
    private const string CASE6 = "f053b2842d91482b0000020000000800000052f053b2842d91482b000000000c000300ffff000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f6465666768696a6b6c6d6e6f707172737475767778797a7b7c7d7e7f808182830003615f620052f053b2842d91482b000000000c000300ffff000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f6465666768696a6b6c6d6e6f707172737475767778797a7b7c7d7e7f808182830004666f75720052f053b2842d91482b000000000c000300ffff000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f6465666768696a6b6c6d6e6f707172737475767778797a7b7c7d7e7f80818283000a696e6465782e68746d6c0052f053b2842d91482b000000000c000300ffff000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f6465666768696a6b6c6d6e6f707172737475767778797a7b7c7d7e7f8081828300036f6e650052f053b2842d91482b000000000c000300ffff000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f6465666768696a6b6c6d6e6f707172737475767778797a7b7c7d7e7f80818283000374776f0052f053b2842d91482b000000000c000300ffff000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f6465666768696a6b6c6d6e6f707172737475767778797a7b7c7d7e7f80818283000574687265650052f053b2842d91482b000000000c000300ffff000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f6465666768696a6b6c6d6e6f707172737475767778797a7b7c7d7e7f8081828300097374796c652e6373730052f053b2842d91482b000000000c000300ffff000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f6465666768696a6b6c6d6e6f707172737475767778797a7b7c7d7e7f80818283";

    private static FreenetURI ChkUri() => new ClientCHK(RK, CK, EXTRA).GetURI();

    private static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();

    private static Metadata Redirect(ClientMetadata? cm) =>
        new(Metadata.DocumentType.SIMPLE_REDIRECT, null, null, ChkUri(), cm);

    private static void AssertRoundTrip(string hex)
    {
        byte[] bytes = Convert.FromHexString(hex);
        Metadata m = Metadata.Construct(bytes);
        assertEquals(hex, Hex(m.WriteToByteArray()));
        assertEquals((long)bytes.Length, m.WrittenLength());
    }

    [Fact]
    public void SimpleRedirectNoMime()
    {
        assertEquals(CASE1, Hex(Redirect(null).WriteToByteArray()));
        Metadata m = Metadata.Construct(Convert.FromHexString(CASE1));
        assertTrue(m.IsSingleFileRedirect());
        assertTrue(m.IsNoMimeEnabled());
        assertEquals(ChkUri(), m.GetSingleTarget());
        assertEquals(CompatibilityMode.COMPAT_1416, m.GetMinCompatMode());
        assertEquals(CompatibilityMode.Latest(), m.GetMaxCompatMode());
        AssertRoundTrip(CASE1);
    }

    [Fact]
    public void SimpleRedirectCompressedMime()
    {
        assertEquals(CASE2, Hex(Redirect(new ClientMetadata("text/html")).WriteToByteArray()));
        Metadata m = Metadata.Construct(Convert.FromHexString(CASE2));
        assertEquals("text/html", m.GetMIMEType());
        AssertRoundTrip(CASE2);
    }

    [Fact]
    public void SimpleRedirectRawMime()
    {
        assertEquals(CASE3, Hex(Redirect(new ClientMetadata("application/x-test-thing")).WriteToByteArray()));
        assertEquals("application/x-test-thing", Metadata.Construct(Convert.FromHexString(CASE3)).GetMIMEType());
        AssertRoundTrip(CASE3);
    }

    [Fact]
    public void ArchiveInternalRedirect()
    {
        var m = new Metadata(Metadata.DocumentType.ARCHIVE_INTERNAL_REDIRECT, null, null, "dir/index.html", new ClientMetadata("text/plain"));
        assertEquals(CASE4, Hex(m.WriteToByteArray()));
        Metadata p = Metadata.Construct(Convert.FromHexString(CASE4));
        assertTrue(p.IsArchiveInternalRedirect());
        assertEquals("dir/index.html", p.GetArchiveInternalName());
        AssertRoundTrip(CASE4);
    }

    [Fact]
    public void SplitfileVersion1SpecifiedKey()
    {
        byte[] skey = Enumerable.Repeat((byte)0x55, 32).ToArray();
        ClientCHK K(byte b) => new(Enumerable.Repeat(b, 32).ToArray(), skey, ClientCHK.GetExtra(Key.ALGO_AES_CTR_256_SHA256, -1, false));
        var m = new Metadata(SplitfileAlgorithm.ONION_STANDARD, [K(1), K(2)], [K(3)], 128, 127, 0,
            new ClientMetadata("text/plain"), 12345, null, null, 0, false, null, null, 0, 0, 0, 0, false,
            CompatibilityMode.COMPAT_1468, Key.ALGO_AES_CTR_256_SHA256, skey, true, 0);
        assertEquals(CASE5, Hex(m.WriteToByteArray()));

        Metadata p = Metadata.Construct(Convert.FromHexString(CASE5));
        assertTrue(p.IsSplitfile());
        assertEquals(1, p.GetSegmentCount());
        assertEquals(128, p.GetDataBlocksPerSegment());
        assertEquals(127, p.GetCheckBlocksPerSegment());
        assertEquals(12345L, p.DataLength());
        assertArrayEquals(skey, p.GetCustomSplitfileKey()!);
        SplitFileSegmentKeys seg = p.GetSegmentKeys()![0];
        assertEquals(2, seg.GetDataBlocks());
        assertEquals(1, seg.GetCheckBlocks());
        assertEquals(K(3), seg.GetKey(2, null, false));
        assertEquals(1, seg.GetBlockNumber(K(2), null));
        assertEquals(CompatibilityMode.COMPAT_1416, p.GetMinCompatMode());
        AssertRoundTrip(CASE5);
    }

    [Fact]
    public void ManifestUsesJavaHashMapOrder()
    {
        var dir = new JavaHashMap<string, object>();
        foreach (string n in new[] { "index.html", "", "style.css", "four", "one", "two", "three", "a_b" })
            dir.Put(n, Redirect(null));
        Metadata m = Metadata.MkRedirectionManifestWithMetadata(dir);
        assertEquals(CASE6, Hex(m.WriteToByteArray()));

        Metadata p = Metadata.Construct(Convert.FromHexString(CASE6));
        assertTrue(p.IsSimpleManifest());
        assertEquals(8, p.CountDocuments());
        assertNotNull(p.GetDefaultDocument());
        assertEquals(7, p.GetDocuments().Count);
        AssertRoundTrip(CASE6);
    }

    [Fact]
    public void SimpleManifestComposerMatches()
    {
        var smc = new Metadata.SimpleManifestComposer();
        foreach (string n in new[] { "index.html", "", "style.css", "four", "one", "two", "three", "a_b" })
            smc.AddItem(n, Redirect(null));
        assertEquals(CASE6, Hex(smc.GetMetadata()!.WriteToByteArray()));
    }

    [Fact]
    public void CryptoKeyDerivation()
    {
        byte[] h = Enumerable.Repeat((byte)7, 32).ToArray();
        assertEquals("035df954ed2a95e08c7df3f2d0b25bf818aebf34f17aabc51c9db2538b9acc14", Hex(Metadata.GetCryptoKey(h)));
        assertEquals("ab28018816bc41ea542bc3c631fb1dcb1603f1d88cf3e07816d133303ec6d214", Hex(Metadata.GetCrossSegmentSeed(h)));
    }

    [Fact]
    public void RejectsBadMagicAndVersion()
    {
        byte[] b = Convert.FromHexString(CASE1);
        b[0] ^= 1;
        assertThrows<MetadataParseException>(() => Metadata.Construct(b));
        b = Convert.FromHexString(CASE1);
        b[9] = 2;
        assertThrows<MetadataParseException>(() => Metadata.Construct(b));
        b = Convert.FromHexString(CASE1);
        b[10] = 9; // document type
        assertThrows<MetadataParseException>(() => Metadata.Construct(b));
    }

    [Fact]
    public void TruncatedIsParseException()
    {
        byte[] b = Convert.FromHexString(CASE5);
        for (int len = 0; len < b.Length; len += 7)
            assertThrows<MetadataParseException>(() => Metadata.Construct(b.AsSpan(0, len).ToArray()));
    }

    [Fact]
    public void OversizedManifestEntryUnresolved()
    {
        var big = new Metadata.SimpleManifestComposer();
        for (int i = 0; i < 500; i++) big.AddItem("file-" + i + new string('x', 20), Redirect(null));
        Metadata sub = big.GetMetadata()!;
        var top = new Metadata.SimpleManifestComposer();
        top.AddItem("sub", sub);
        Metadata t = top.GetMetadata()!;
        var e = assertThrows<MetadataUnresolvedException>(() => t.WriteToByteArray());
        assertEquals(1, e.mustResolve.Length);
        assertSame(sub, e.mustResolve[0]);
        // Once resolved it is replaced by a redirect.
        sub.Resolve(ChkUri());
        Metadata p = Metadata.Construct(t.WriteToByteArray());
        assertTrue(p.GetDocument("sub")!.IsSingleFileRedirect());
    }

    [Fact]
    public void CloneIsDeep()
    {
        var dir = new JavaHashMap<string, object> { ["a"] = Redirect(null) };
        Metadata m = Metadata.MkRedirectionManifestWithMetadata(dir);
        var c = (Metadata)m.Clone();
        c.GrabDocument("a");
        assertEquals(1, m.CountDocuments());
        assertEquals(0, c.CountDocuments());
    }
}

public class JavaHashMapTest
{
    [Fact]
    public void IterationOrderMatchesJava()
    {
        // Java: new HashMap<>() put one,two,three,four prints {four=4, one=1, two=2, three=3}
        var m = new JavaHashMap<string, int>();
        m.Put("one", 1); m.Put("two", 2); m.Put("three", 3); m.Put("four", 4);
        assertEquals("four,one,two,three", string.Join(",", m.Select(e => e.Key)));
    }

    [Fact]
    public void ResizeKeepsBucketOrder()
    {
        var m = new JavaHashMap<string, int>();
        for (int i = 0; i < 100; i++) m.Put("k" + i, i);
        assertEquals(100, m.Count);
        for (int i = 0; i < 100; i++) assertEquals(i, m.Get("k" + i));
        // Order is by (spread hash & (cap-1)) for cap 256, ties in insertion order.
        var expected = Enumerable.Range(0, 100).Select(i => "k" + i)
            .Select((k, idx) => (k, idx, b: Spread(Java.StringHashCode(k)) & 255))
            .OrderBy(t => t.b).ThenBy(t => t.idx).Select(t => t.k);
        assertEquals(string.Join(",", expected), string.Join(",", m.Select(e => e.Key)));
        assertTrue(m.Remove("k5"));
        assertFalse(m.ContainsKey("k5"));
        assertEquals(99, m.Count);
        var copy = new JavaHashMap<string, int>(m);
        assertEquals(99, copy.Count);
    }

    private static int Spread(int h) => h ^ (h >>> 16);
}
