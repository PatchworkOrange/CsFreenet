using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using Freenet.Client.Async;
using Freenet.Compat.Zip;
using Freenet.Keys;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Xunit;
using static Freenet.Client.ArchiveManager;
using static Freenet.Tests.JUnit;
using COMPRESSOR_TYPE = Freenet.Support.Compress.ICompressor.COMPRESSOR_TYPE;

namespace Freenet.Client.Tests;

public class ArchiveManagerTest
{
    private static readonly FreenetURI KEY = new("CHK@KJ2PdRcMvmbXRDadIDRHmIP~ATwwV1BcLzozMf4L8bE,h-FQGmhpWKTvsRtaYoUCI6qcFr~hEpWGtvdRiMAk5w4,AAMC--8/site.tar");

    private sealed class Callback : IArchiveExtractCallback
    {
        public byte[]? got;
        public bool notIn;

        public void GotBucket(IBucket data, ClientContext context) => got = BucketTools.ToByteArray(data);

        public void NotInArchive(ClientContext context) => notIn = true;

        public void OnFailed(ArchiveRestartException e, ClientContext context) => throw e;

        public void OnFailed(ArchiveFailureException e, ClientContext context) => throw e;
    }

    private static readonly (string name, string content)[] Files =
    [
        ("index.html", "<html>hello</html>"),
        ("/css/style.css", "body{}"),
        ("css/print.css", "p{}"),
        ("img/a/b/c.txt", "deep"),
    ];

    private static byte[] MakeTar(params (string name, string content)[] files)
    {
        var ms = new MemoryStream();
        using (var w = new TarWriter(ms, TarEntryFormat.Ustar, leaveOpen: true))
        {
            w.WriteEntry(new UstarTarEntry(TarEntryType.Directory, "css/"));
            foreach (var (name, content) in files)
                w.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(content)) });
        }
        return ms.ToArray();
    }

    private static byte[] MakeZip(params (string name, string content)[] files)
    {
        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            z.CreateEntry("css/");
            foreach (var (name, content) in files)
            {
                using var s = z.CreateEntry(name).Open();
                s.Write(Encoding.UTF8.GetBytes(content));
            }
        }
        return ms.ToArray();
    }

    private static ArchiveManager NewManager(long maxFile = 1 << 20) => new(10, 1 << 24, maxFile, 100, new ArrayBucketFactory());

    private static string Get(ArchiveManager am, string name) =>
        Encoding.UTF8.GetString(BucketTools.ToByteArray(am.GetCached(KEY, name)!));

    private static void CheckExtracted(ArchiveManager am, Callback cb)
    {
        assertEquals("body{}", Encoding.UTF8.GetString(cb.got!));
        assertFalse(cb.notIn);
        assertEquals("<html>hello</html>", Get(am, "index.html"));
        assertEquals("p{}", Get(am, "css/print.css"));
        assertEquals("deep", Get(am, "img/a/b/c.txt"));
        // Generated metadata: a manifest of archive internal redirects.
        Metadata m = Metadata.Construct(am.GetCached(KEY, METADATA_NAME)!);
        assertTrue(m.IsSimpleManifest());
        Metadata idx = m.GetDocument("index.html")!;
        assertTrue(idx.IsArchiveInternalRedirect());
        assertEquals("index.html", idx.GetArchiveInternalName());
        assertEquals("text/html", idx.GetMIMEType());
        Metadata c = m.GetDocument("img")!.GetDocument("a")!.GetDocument("b")!.GetDocument("c.txt")!;
        assertEquals("img/a/b/c.txt", c.GetArchiveInternalName());
        assertNull(am.GetCached(KEY, "missing"));
    }

    private static void Extract(ArchiveManager am, ARCHIVE_TYPE type, COMPRESSOR_TYPE? ctype, byte[] data, string element, Callback cb)
    {
        IArchiveHandler h = am.MakeHandler(KEY, type, ctype, false, false);
        h.ExtractToCache(new ArrayBucket(data), new ArchiveContext(1 << 24, 10), element, cb, am, null!);
    }

    [Fact]
    public void TarExtraction()
    {
        var am = NewManager();
        var cb = new Callback();
        Extract(am, ARCHIVE_TYPE.TAR, null, MakeTar(Files), "css/style.css", cb);
        CheckExtracted(am, cb);
    }

    [Fact]
    public void GzipTarExtraction()
    {
        var ms = new MemoryStream();
        using (var gz = new GZIPOutputStream(ms)) gz.Write(MakeTar(Files));
        var am = NewManager();
        var cb = new Callback();
        Extract(am, ARCHIVE_TYPE.TAR, COMPRESSOR_TYPE.GZIP, ms.ToArray(), "css/style.css", cb);
        CheckExtracted(am, cb);
    }

    [Fact]
    public void ZipExtraction()
    {
        var am = NewManager();
        var cb = new Callback();
        Extract(am, ARCHIVE_TYPE.ZIP, COMPRESSOR_TYPE.GZIP /* ignored for ZIP */, MakeZip(Files), "css/style.css", cb);
        CheckExtracted(am, cb);
    }

    [Fact]
    public void NotInArchiveAndTooBig()
    {
        var am = NewManager(maxFile: 5);
        var cb = new Callback();
        Extract(am, ARCHIVE_TYPE.TAR, null, MakeTar(Files), "nope", cb);
        assertTrue(cb.notIn);
        assertNull(cb.got);
        // index.html is over the limit: error element, which getReaderBucket reports as null (tooBig).
        assertNull(am.GetCached(KEY, "index.html"));
        assertEquals("deep", Get(am, "img/a/b/c.txt"));

        // The requested element is delivered even if too big.
        var cb2 = new Callback();
        Extract(am, ARCHIVE_TYPE.TAR, null, MakeTar(Files), "index.html", cb2);
        assertEquals("<html>hello</html>", Encoding.UTF8.GetString(cb2.got!));
        assertFalse(cb2.notIn);
    }

    [Fact]
    public void ChangedArchiveIsReextracted()
    {
        var am = NewManager();
        Extract(am, ARCHIVE_TYPE.TAR, null, MakeTar(Files), "index.html", new Callback());
        // fred only updates lastSize/lastHash when they are already set, and they start unset, so
        // a changed archive is simply re-extracted without an ArchiveRestartException.
        byte[] other = MakeTar(("index.html", "changed!"), ("x/y.txt", new string('z', 1000)));
        Extract(am, ARCHIVE_TYPE.TAR, null, other, "index.html", new Callback());
        assertEquals("changed!", Get(am, "index.html"));
        assertNull(am.GetCached(KEY, "img/a/b/c.txt")); // old items were flushed
    }

    [Fact]
    public void BadArchives()
    {
        var am = NewManager();
        assertThrows<ArchiveFailureException>(() => Extract(am, ARCHIVE_TYPE.TAR, null, [], "a", new Callback()));
        assertThrows<ArchiveFailureException>(() =>
            new ArchiveManager(10, 1 << 24, 1 << 20, 100, new ArrayBucketFactory()).MakeHandler(KEY, ARCHIVE_TYPE.TAR, null, false, false)
                .ExtractToCache(new ArrayBucket(new byte[100]), new ArchiveContext(10, 10), "a", new Callback(), am, null!));
        byte[] garbage = Enumerable.Range(0, 1024).Select(i => (byte)(i * 7 + 3)).ToArray();
        assertThrows<ArchiveFailureException>(() => Extract(am, ARCHIVE_TYPE.ZIP, null, garbage, "a", new Callback()));
        // A file that is both a file and a directory.
        assertThrows<ArchiveFailureException>(() => Extract(NewManager(), ARCHIVE_TYPE.TAR, null, MakeTar(("a", "1"), ("a/b", "2")), "a", new Callback()));
    }

    [Fact]
    public void LoopDetection()
    {
        var ctx = new ArchiveContext(100, 2);
        ctx.DoLoopDetection(KEY);
        assertThrows<ArchiveFailureException>(() => ctx.DoLoopDetection(KEY));
        ctx.Clear();
        ctx.DoLoopDetection(KEY);
    }

    [Fact]
    public void ArchiveTypes()
    {
        assertEquals(ARCHIVE_TYPE.ZIP, ARCHIVE_TYPE.GetArchiveType("Application/X-Zip"));
        assertEquals(ARCHIVE_TYPE.TAR, ARCHIVE_TYPE.GetArchiveType((short)1));
        assertNull(ARCHIVE_TYPE.GetArchiveType("text/plain"));
        assertTrue(ARCHIVE_TYPE.IsValidMetadataID(0));
        assertFalse(ARCHIVE_TYPE.IsValidMetadataID(2));
        assertEquals(ARCHIVE_TYPE.TAR, ARCHIVE_TYPE.GetDefault());
    }
}
