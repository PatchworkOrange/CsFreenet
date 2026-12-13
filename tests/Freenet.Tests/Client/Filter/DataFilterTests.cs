using System.Buffers.Binary;
using Freenet.Compat;
using Freenet.Compat.Zip;
using Freenet.Support.IO;
using Xunit;

namespace Freenet.Client.Filter.Tests;

/// <summary>Loads the filter test resources (port of ResourceFileUtil).</summary>
internal static class ResourceFileUtil
{
    internal static byte[] ResourceToBytes(string fileName)
    {
        string name = "freenet/client/filter/" + (fileName.StartsWith("./") ? fileName[2..] : fileName);
        using Stream? s = typeof(ResourceFileUtil).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);
        var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    internal static ArrayBucket ResourceToBucket(string fileName) => new(ResourceToBytes(fileName));

    internal static DataInputStream ResourceToDataInputStream(string fileName) => new(new MemoryStream(ResourceToBytes(fileName)));

    internal static OggPage ResourceToOggPage(string fileName) => OggPage.ReadPage(ResourceToDataInputStream(fileName));

    internal static byte[] Filter(IContentDataFilter filter, byte[] input)
    {
        var output = new MemoryStream();
        filter.ReadFilter(new MemoryStream(input), output, "", null, null, null);
        return output.ToArray();
    }

    /// <summary>A little-endian buffer like the tests' ByteBuffer.order(LITTLE_ENDIAN).</summary>
    internal sealed class LE(int size)
    {
        private readonly byte[] buf = new byte[size];
        private int p;

        internal LE Put(string ascii)
        {
            foreach (char c in ascii) buf[p++] = (byte)c;
            return this;
        }

        internal LE Put(params byte[] b)
        {
            b.CopyTo(buf, p);
            p += b.Length;
            return this;
        }

        internal LE PutInt(int v)
        {
            BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(p), v);
            p += 4;
            return this;
        }

        internal LE PutLong(long v)
        {
            BinaryPrimitives.WriteInt64LittleEndian(buf.AsSpan(p), v);
            p += 8;
            return this;
        }

        internal byte[] Array() => buf;
    }
}

public class BMPFilterTest
{
    private static void Reject(string f) => Assert.Throws<DataFilterException>(() => ResourceFileUtil.Filter(new BMPFilter(), ResourceFileUtil.ResourceToBytes("bmp/" + f)));

    private static void Same(string f)
    {
        byte[] input = ResourceFileUtil.ResourceToBytes("bmp/" + f);
        Assert.Equal(input, ResourceFileUtil.Filter(new BMPFilter(), input));
    }

    [Fact] public void testTooShortImage() => Reject("small.bmp");
    [Fact] public void testIllegalStartWord() => Reject("one.bmp");
    [Fact] public void testInvalidOffset() => Reject("two.bmp");
    [Fact] public void testInvalidBitmapInfoHeaderSize() => Reject("three.bmp");
    [Fact] public void testNegativeImageWidth() => Reject("four.bmp");
    [Fact] public void testInvalidNumberOfPlanes() => Reject("five.bmp");
    [Fact] public void testInvalidBitDepth() => Reject("six.bmp");
    [Fact] public void testInvalidCompressionType() => Reject("seven.bmp");
    [Fact] public void testInvalidImageDataSize() => Reject("eight.bmp");
    [Fact] public void testInvalidImageResolution() => Reject("nine.bmp");
    [Fact] public void testNotEnoughImageData() => Reject("ten.bmp");
    [Fact] public void testValidImage() => Same("ok.bmp");
    [Fact] public void testImageSizeCalculationWithPadding() => Same("sizeCalculationWithPadding.bmp");
    [Fact] public void testImageSizeCalculationWithoutPadding() => Same("sizeCalculationWithoutPadding.bmp");
}

public class GIFFilterTest
{
    private static readonly string[] GOOD =
    [
        "animated-gif-finalframe.gif", "clean.gif", "bethlehem.gif", "bill.gif", "charing.gif", "welville.gif", "animated1.gif", "animated-gif2.gif",
        "animated-gif.gif", "bug1132427.gif", "clear2.gif", "clear2-results.gif", "clear.gif", "first-frame-padding.gif", "keep.gif", "purple.gif", "red.gif",
        "restore-previous.gif", "transparent.gif",
    ];

    private static readonly string[][] FILTER_PAIRS =
    [
        ["animated-gif_trailing-garbage.gif", "animated-gif_trailing-garbage.filtered.gif"],
        ["short_header.gif", "short_header.filtered.gif"],
        ["share-the-safety-like.gif", "share-the-safety-like.filtered.gif"],
        ["road.gif", "road.filtered.gif"],
    ];

    private static readonly string[] REJECT = ["11khz-48kbps-cbr-stereo.mp3", "basn0g01.png", "share-the-safety-like.truncated.gif"];

    private static void AssertEqualAfterFilter(string unfiltered, string expected) =>
        Assert.Equal(ResourceFileUtil.ResourceToBytes("gif/" + expected), ResourceFileUtil.Filter(new GIFFilter(), ResourceFileUtil.ResourceToBytes("gif/" + unfiltered)));

    [Fact]
    public void testKnownGood()
    {
        foreach (string good in GOOD) AssertEqualAfterFilter(good, good);
    }

    [Fact]
    public void testFilterPairs()
    {
        foreach (string[] pair in FILTER_PAIRS) AssertEqualAfterFilter(pair[0], pair[1]);
    }

    [Fact]
    public void testReject()
    {
        foreach (string reject in REJECT)
            Assert.Throws<DataFilterException>(() => ResourceFileUtil.Filter(new GIFFilter(), ResourceFileUtil.ResourceToBytes("gif/" + reject)));
    }
}

public class JPEGFilterTest
{
    [Fact]
    public void testThatAThumbnailExtensionCodeIsPreserved()
    {
        var jpeg = new MemoryStream();
        jpeg.Write([0xff, 0xd8]);
        void App(byte[] payload)
        {
            jpeg.Write([0xff, 0xe0]);
            int len = payload.Length + 2;
            jpeg.Write([(byte)((len >> 8) & 0xff), (byte)(len & 0xff)]);
            jpeg.Write(payload);
        }
        App([0x4a, 0x46, 0x49, 0x46, 0x00, 0x01, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]);
        App([0x4a, 0x46, 0x58, 0x58, 0x00, 0x13, 0x01, 0x01, 0x00, 0x7f, 0x00]);
        jpeg.Write([0xff, 0xd9]);
        byte[] file = jpeg.ToArray();
        var output = new MemoryStream();
        new JPEGFilter(true, true).ReadFilter(new MemoryStream(file), output, "UTF-8", new Dictionary<string, string>(), null, new NullFilterCallback());
        Assert.Equal(file, output.ToArray());
    }

    [Fact]
    public void DropsCommentsAndUnknownAppMarkers()
    {
        byte[] file = [0xff, 0xd8, 0xff, 0xfe, 0x00, 0x05, (byte)'h', (byte)'i', (byte)'!', 0xff, 0xe5, 0x00, 0x04, 1, 2, 0xff, 0xd9];
        var output = new MemoryStream();
        new JPEGFilter(true, true).ReadFilter(new MemoryStream(file), output, null, null, null, null);
        Assert.Equal(new byte[] { 0xff, 0xd8, 0xff, 0xd9 }, output.ToArray());
    }
}

public class MP3FilterTest
{
    private static readonly string[] GOOD =
    [
        "8khz-8kbps-cbr-stereo.mp3", "11khz-48kbps-cbr-stereo.mp3", "16khz-56kbps-cbr-stereo.mp3", "22khz-96kbps-cbr-stereo.mp3", "32khz-96kbps-cbr-stereo.mp3",
        "44khz-96kbps-cbr-stereo.mp3", "48khz-64kbps-vbr-stereo.mp3", "48khz-96kbps-vbr-joint.mp3", "48khz-128kbps-cbr-stereo.mp3", "48khz-320kbps-cbr-joint.mp3",
    ];

    private static readonly string[][] FILTER_PAIRS =
    [
        ["48khz-96kbps-vbr-joint-randompadding-unfiltered.mp3", "48khz-96kbps-vbr-joint-randompadding-expected.mp3"],
        ["48khz-128kbps-cbr-stereo-id3v2.mp3", "48khz-128kbps-cbr-stereo.mp3"],
    ];

    private static void AssertEqualAfterFilter(string unfiltered, string expected) =>
        Assert.Equal(ResourceFileUtil.ResourceToBytes("mp3/" + expected), ResourceFileUtil.Filter(new MP3Filter(), ResourceFileUtil.ResourceToBytes("mp3/" + unfiltered)));

    [Fact]
    public void testKnownGood()
    {
        foreach (string good in GOOD) AssertEqualAfterFilter(good, good);
    }

    [Fact]
    public void testFilterPairs()
    {
        foreach (string[] pair in FILTER_PAIRS) AssertEqualAfterFilter(pair[0], pair[1]);
    }
}

public class OggBitStreamFilterTest
{
    [Fact] public void testGetVorbisBitstreamFilter() => Assert.IsType<VorbisBitstreamFilter>(OggBitstreamFilter.GetBitstreamFilter(ResourceFileUtil.ResourceToOggPage("ogg/vorbis_header.ogg")));
    [Fact] public void testGetTheoraBitStreamFilter() => Assert.IsType<TheoraBitstreamFilter>(OggBitstreamFilter.GetBitstreamFilter(ResourceFileUtil.ResourceToOggPage("ogg/theora_header.ogg")));
    [Fact] public void testGetFilterForInvalidFormat() => Assert.Null(OggBitstreamFilter.GetBitstreamFilter(ResourceFileUtil.ResourceToOggPage("ogg/invalid_header.ogg")));

    [Fact]
    public void testPagesOutOfOrderCausesException()
    {
        DataInputStream input = ResourceFileUtil.ResourceToDataInputStream("ogg/pages_out_of_order.ogg");
        OggPage filterPage = OggPage.ReadPage(input);
        var filter = new OggBitstreamFilter(filterPage);
        OggPage page = OggPage.ReadPage(input);
        Assert.Throws<DataFilterException>(() => filter.Parse(page));
    }
}

public class OggFilterTest
{
    [Fact]
    public void testEmptyOutputRaisesException() =>
        Assert.Throws<DataFilterException>(() => new OggFilter().ReadFilter(ResourceFileUtil.ResourceToDataInputStream("ogg/invalid_header.ogg"), new MemoryStream(), null, null, null, null));

    [Fact]
    public void testValidSubPageStripped()
    {
        var output = new MemoryStream();
        Assert.Throws<DataFilterException>(() => new OggFilter().ReadFilter(ResourceFileUtil.ResourceToDataInputStream("ogg/contains_subpages.ogg"), output, null, null, null, null));
        Assert.Empty(output.ToArray());
    }

    [Fact]
    public void testFilterFfmpegEncodedVideoSegment()
    {
        byte[] expected = ResourceFileUtil.ResourceToBytes("ogg/36C3_-_opening--cc-by--c3voc--fem-ags-opensuse--ccc--filtered.ogv");
        var output = new MemoryStream();
        new OggFilter().ReadFilter(ResourceFileUtil.ResourceToDataInputStream("ogg/36C3_-_opening--cc-by--c3voc--fem-ags-opensuse--ccc--orig.ogv"), output, null, null, null, null);
        Assert.Equal(expected, output.ToArray());
    }
}

public class OggPageTest
{
    private static void ReadPages(MemoryStream output, DataInputStream input)
    {
        for (int i = 0; i < 2; i++)
        {
            OggPage page = OggPage.ReadPage(input);
            if (page.HeaderValid()) output.Write(page.ToArray());
        }
    }

    [Fact]
    public void testStripNonsenseInterruption()
    {
        var actual = new MemoryStream();
        var expected = new MemoryStream();
        ReadPages(expected, ResourceFileUtil.ResourceToDataInputStream("ogg/nonsensical_interruption_filtered.ogg"));
        ReadPages(actual, ResourceFileUtil.ResourceToDataInputStream("ogg/nonsensical_interruption.ogg"));
        Assert.Equal(expected.ToArray(), actual.ToArray());
    }

    [Fact] public void testChecksum() => Assert.True(ResourceFileUtil.ResourceToOggPage("ogg/valid_checksum.ogg").HeaderValid());
    [Fact] public void testInvalidChecksumInvalidates() => Assert.False(ResourceFileUtil.ResourceToOggPage("ogg/invalid_checksum.ogg").HeaderValid());
}

public class TheoraBitstreamFilterTest
{
    [Fact]
    public void parseIdentificationHeaderTest()
    {
        OggPage page = ResourceFileUtil.ResourceToOggPage("ogg/theora_header.ogg");
        var filter = new TheoraBitstreamFilter(page);
        Assert.True(page.AsPackets().SequenceEqual(filter.Parse(page)!.AsPackets()));
    }

    [Fact]
    public void parseTest()
    {
        DataInputStream input = ResourceFileUtil.ResourceToDataInputStream("ogg/Infinite_Hands-2008-Thusnelda-2009-09-18.ogv");
        OggPage page = OggPage.ReadPage(input);
        int pageSerial = page.GetSerial();
        var filter = new TheoraBitstreamFilter(page);
        while (true)
        {
            try
            {
                if (page.GetSerial() == pageSerial) filter.Parse(page);
                page = OggPage.ReadPage(input);
            }
            catch (EOFException)
            {
                break;
            }
        }
    }

    [Fact]
    public void parseInvalidHeaderTest()
    {
        OggPage page = ResourceFileUtil.ResourceToOggPage("ogg/invalid_header.ogg");
        var filter = new TheoraBitstreamFilter(page);
        Assert.Throws<UnknownContentTypeException>(() => filter.Parse(page));
    }
}

public class WAVFilterTest
{
    [Fact]
    public void testValidWAV()
    {
        byte[] input = ResourceFileUtil.ResourceToBytes("wav/test.wav");
        Assert.Equal(input, ResourceFileUtil.Filter(new WAVFilter(), input));
    }

    [Fact] public void testAnotherFile() => Assert.Throws<DataFilterException>(() => ResourceFileUtil.Filter(new WAVFilter(), ResourceFileUtil.ResourceToBytes("webp/test.webp")));

    [Fact]
    public void testFileJustJUNK()
    {
        byte[] input = new ResourceFileUtil.LE(28).Put("RIFF").PutInt(20).Put("WAVE").Put("JUNK").PutInt(7).PutLong(0).Array();
        Assert.Throws<DataFilterException>(() => ResourceFileUtil.Filter(new WAVFilter(), input));
    }

    [Fact]
    public void testFileNoData()
    {
        byte[] input = new ResourceFileUtil.LE(36).Put("RIFF").PutInt(28).Put("WAVE").Put("fmt ").PutInt(16).Put(1, 0, 2, 0).PutInt(44100).PutInt(44100 * 4).Put(4, 0, 16, 0).Array();
        Assert.Throws<DataFilterException>(() => ResourceFileUtil.Filter(new WAVFilter(), input));
    }
}

public class WebPFilterTest
{
    private const long FrameTag = ((long)0x2a019d << 24) | (1 << 4);

    private static void Reject(byte[] input) => Assert.Throws<DataFilterException>(() => ResourceFileUtil.Filter(new WebPFilter(), input));

    [Fact] public void testNoChunkFile() => Reject(new ResourceFileUtil.LE(12).Put("RIFF").PutInt(4).Put("WEBP").Array());
    [Fact] public void testFileEOF() => Reject(new ResourceFileUtil.LE(33).Put("RIFF").PutInt(0x1308).Put("WEBP").Put("VP8 ").PutInt(0x12FC).PutLong(FrameTag).Array());
    [Fact] public void testFileJustJUNK() => Reject(new ResourceFileUtil.LE(28).Put("RIFF").PutInt(20).Put("WEBP").Put("JUNK").PutInt(7).PutLong(0).Array());
    [Fact] public void testTooBig() => Reject(new ResourceFileUtil.LE(32).Put("RIFF").PutInt(0x7fffff0c).Put("WEBP").Put("VP8 ").PutInt(0x7fffff00).PutLong(FrameTag).Array());
    [Fact] public void fileSizeTooSmall() => Reject(new ResourceFileUtil.LE(32).Put("RIFF").PutInt(0).Put("WEBP").Put("VP8 ").PutInt(12).PutLong(FrameTag).Array());

    private static void Valid(string resource)
    {
        byte[] input = ResourceFileUtil.ResourceToBytes("webp/" + resource);
        Assert.Equal(input, ResourceFileUtil.Filter(new WebPFilter(), input));
    }

    [Fact] public void testValidImageLossy() => Valid("test.webp");
    [Fact] public void testValidImageLossyAlpha() => Valid("1_webp_a.webp");
    [Fact] public void testValidAnimationLossyAlpha() => Valid("Simple_Animated_Clock.webp");

    [Fact]
    public void testDataAfterEOF()
    {
        byte[] valid = ResourceFileUtil.ResourceToBytes("webp/test.webp");
        byte[] input = new byte[valid.Length + 1];
        valid.CopyTo(input, 0);
        Reject(input);
    }
}

public class PNGFilterTest
{
    private static readonly (string file, bool valid)[] testImages =
    [
        ("broken/nonconsecutive_idat.png", false), ("broken/truncate_zlib_2.png", false), ("broken/plte_after_idat.png", false), ("broken/chunk_length.png", false),
        ("broken/chunk_crc.png", false), ("broken/missing_ihdr.png", false), ("broken/gama_after_plte.png", false), ("broken/multiple_ihdr.png", false),
        ("broken/truncate_zlib.png", false), ("broken/srgb_after_idat.png", false), ("broken/iccp_after_idat.png", false), ("broken/gama_after_idat.png", false),
        ("misc/pngbar.png", true), ("misc/pngnow.png", true), ("misc/pngtest.png", true), ("suite/basn2c16.png", true), ("suite/basn3p01.png", true),
        ("suite/basn2c08.png", true), ("suite/basn3p04.png", true), ("suite/basn0g16.png", true), ("suite/basn0g08.png", true), ("suite/basn0g02.png", true),
        ("suite/basn4a08.png", true), ("suite/basn6a08.png", true), ("suite/basn6a16.png", true), ("suite/basn4a16.png", true), ("suite/basn0g01.png", true),
        ("suite/basn3p08.png", true), ("suite/basn3p02.png", true), ("suite/basn0g04.png", true),
    ];

    [Fact]
    public void testSuiteTest()
    {
        var filter = new PNGFilter(false, false, true);
        foreach (var (file, valid) in testImages)
        {
            byte[] data;
            try
            {
                data = ResourceFileUtil.ResourceToBytes("png/" + file);
            }
            catch (FileNotFoundException)
            {
                continue;
            }
            bool ok;
            try
            {
                filter.ReadFilter(new MemoryStream(data), Stream.Null, "", null, null, null);
                ok = true;
            }
            catch (DataFilterException)
            {
                ok = false;
            }
            Assert.True(ok == valid, file + " should " + (valid ? "" : "not ") + "be valid");
        }
    }

    internal sealed record Chunk(string Type, byte[] Data, int Crc)
    {
        public Chunk(string type, byte[] data) : this(type, data, GetCrc(type, data)) { }

        private static int GetCrc(string type, byte[] data)
        {
            var crc = new CRC32();
            byte[] t = System.Text.Encoding.UTF8.GetBytes(type);
            crc.Update(t, 0, t.Length);
            crc.Update(data, 0, data.Length);
            return (int)crc.GetValue();
        }

        internal void Write(Stream s)
        {
            byte[] b = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(b, Data.Length);
            s.Write(b);
            s.Write(System.Text.Encoding.UTF8.GetBytes(Type));
            s.Write(Data);
            BinaryPrimitives.WriteInt32BigEndian(b, Crc);
            s.Write(b);
        }

        public bool Equals(Chunk? o) => o is not null && Crc == o.Crc && Type == o.Type && Data.AsSpan().SequenceEqual(o.Data);

        public override int GetHashCode() => HashCode.Combine(Type, Crc);
    }

    private static readonly byte[] pngHeader = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static byte[] CreatePng(List<Chunk> pre, List<Chunk> post)
    {
        var s = new MemoryStream();
        s.Write(pngHeader);
        new Chunk("IHDR", [0, 0, 0, 1, 0, 0, 0, 1, 8, 6, 0, 0, 0]).Write(s);
        foreach (Chunk c in pre) c.Write(s);
        new Chunk("IDAT", [0x08, 0x5b, 0x63, 0x60, 0x00, 0x02, 0x00, 0x00, 0x05, 0x00, 0x01]).Write(s);
        foreach (Chunk c in post) c.Write(s);
        new Chunk("IEND", []).Write(s);
        return s.ToArray();
    }

    private static List<Chunk> GetChunks(byte[] png)
    {
        var chunks = new List<Chunk>();
        var dis = new DataInputStream(new MemoryStream(png));
        byte[] header = new byte[8];
        dis.ReadFully(header);
        if (!header.AsSpan().SequenceEqual(pngHeader)) return chunks;
        while (true)
        {
            try
            {
                int length = dis.ReadInt();
                byte[] type = new byte[4];
                dis.ReadFully(type);
                byte[] data = new byte[length];
                dis.ReadFully(data);
                int crc = dis.ReadInt();
                chunks.Add(new Chunk(System.Text.Encoding.UTF8.GetString(type), data, crc));
            }
            catch (EOFException)
            {
                break;
            }
        }
        return chunks;
    }

    /// <summary>Returns the filtered chunks, or an empty list if the filter rejects the file.</summary>
    private static List<Chunk> Filtered(List<Chunk> pre, List<Chunk> post)
    {
        var output = new MemoryStream();
        try
        {
            new PNGFilter(false, false, true).ReadFilter(new MemoryStream(CreatePng(pre, post)), output, "", null, null, null);
        }
        catch (DataFilterException)
        {
            return [];
        }
        return GetChunks(output.ToArray());
    }

    private static readonly Chunk cICPChunk = new("cICP", [0xC, 0xD, 0x0, 0x1]);
    private static readonly Chunk PLTEChunk = new("PLTE", []);
    private static readonly Chunk mDCVChunk = new("mDCV", []);

    [Fact]
    public void brokencICPChunkIsFiltered()
    {
        var b1 = new Chunk("cICP", []);
        Assert.DoesNotContain(b1, Filtered([b1], []));
        var b2 = new Chunk("cICP", [0xC, 0xD, 0x1, 0x1]);
        Assert.DoesNotContain(b2, Filtered([b2], []));
    }

    [Fact] public void cICPChunkIsNotFiltered() => Assert.Contains(cICPChunk, Filtered([cICPChunk], []));
    [Fact] public void cICPChunkAfterPLTEChunkIsRemoved() => Assert.DoesNotContain(cICPChunk, Filtered([PLTEChunk, cICPChunk], []));
    [Fact] public void cICPChunkAfterIDATChunkIsRemoved() => Assert.DoesNotContain(cICPChunk, Filtered([], [cICPChunk]));
    [Fact] public void mDCVChunkWithCICPChunkIsNotFiltered() => Assert.Contains(mDCVChunk, Filtered([cICPChunk, mDCVChunk], []));
    [Fact] public void mDCVChunkWithoutCICPChunkIsFiltered() => Assert.DoesNotContain(mDCVChunk, Filtered([mDCVChunk], []));
    [Fact] public void mDCVChunkAfterPLTEChunkIsRemoved() => Assert.DoesNotContain(mDCVChunk, Filtered([cICPChunk, PLTEChunk, mDCVChunk], []));
    [Fact] public void mDCVChunkAfterIDATChunkIsRemoved() => Assert.DoesNotContain(mDCVChunk, Filtered([cICPChunk], [mDCVChunk]));
    [Fact] public void cLLIChunkIsNotFiltered() => Assert.Contains(new Chunk("cLLI", []), Filtered([new Chunk("cLLI", [])], []));
}
