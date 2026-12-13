using System.Buffers.Binary;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.L10n;
using Freenet.Keys;
using Freenet.Support;
using Freenet.Support.IO;

namespace Freenet.Client.Filter;

/// <summary>An Ogg page (port of freenet.client.filter.OggPage).</summary>
public class OggPage
{
    internal static readonly byte[] magicNumber = [0x4f, 0x67, 0x67, 0x53];

    // This CRC lookup table was taken from libogg (polynomial 0x04c11db7, no reflection).
    private static readonly uint[] crc_lookup = MakeCrcTable();

    private static uint[] MakeCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint r = i << 24;
            for (int j = 0; j < 8; j++) r = (r & 0x80000000) != 0 ? (r << 1) ^ 0x04c11db7 : r << 1;
            table[i] = r;
        }
        return table;
    }

    internal readonly byte version;
    internal readonly byte headerType;
    internal readonly byte[] granuelPosition;
    internal readonly byte[] bitStreamSerial;
    internal readonly byte[] pageSequenceNumber;
    internal byte[] checksum = new byte[4];
    internal byte segments;
    internal byte[] segmentTable;
    internal byte[] payload;

    /// <exception cref="IOException"/>
    public OggPage(DataInputStream input)
    {
        version = input.ReadByte();
        headerType = input.ReadByte();
        granuelPosition = new byte[8];
        bitStreamSerial = new byte[4];
        pageSequenceNumber = new byte[4];
        input.ReadFully(granuelPosition);
        input.ReadFully(bitStreamSerial);
        input.ReadFully(pageSequenceNumber);
        input.ReadFully(checksum);
        segments = (byte)input.ReadUnsignedByte();
        segmentTable = new byte[segments];
        input.ReadFully(segmentTable);
        int payloadSize = 0;
        for (int i = 0; i < segments; i++) payloadSize += segmentTable[i];
        payload = new byte[payloadSize];
        input.ReadFully(payload);
    }

    public OggPage(OggPage oldPage, ICollection<CodecPacket> packets)
    {
        version = oldPage.version;
        headerType = oldPage.headerType;
        granuelPosition = oldPage.granuelPosition;
        bitStreamSerial = oldPage.bitStreamSerial;
        pageSequenceNumber = oldPage.pageSequenceNumber;
        var segmentSizes = new List<byte>();
        var payloadStream = new MemoryStream();
        foreach (CodecPacket packet in packets)
        {
            int wholeSegments = packet.payload.Length / 255;
            int concludingPartialSegment = packet.payload.Length % 255;
            for (int i = 0; i < wholeSegments; i++) segmentSizes.Add(255);
            if (concludingPartialSegment != 0) segmentSizes.Add((byte)concludingPartialSegment);
            payloadStream.Write(packet.payload);
        }
        segments = (byte)segmentSizes.Count;
        segmentTable = new byte[segments];
        // fred copies every size into the table, which throws if there are more than 255 segments.
        for (int i = 0; i < segmentSizes.Count; i++) segmentTable[i] = segmentSizes[i];
        payload = payloadStream.ToArray();
        checksum = CalculateCRC();
    }

    public static void SeekToPage(DataInputStream input)
    {
        while (true)
        {
            if (input.ReadByte() != magicNumber[0]) continue;
            if (input.ReadByte() != magicNumber[1]) continue;
            if (input.ReadByte() != magicNumber[2]) continue;
            if (input.ReadByte() != magicNumber[3]) continue;
            return;
        }
    }

    public static OggPage ReadPage(DataInputStream input)
    {
        SeekToPage(input);
        return new OggPage(input);
    }

    public bool HeaderValid()
    {
        if (version != 0) return false;
        return checksum.AsSpan().SequenceEqual(CalculateCRC());
    }

    public bool IsPacketContinued() => (headerType & 0x01) == 1;

    public bool IsFinalPacket() => (headerType & 0x04) == 4;

    public byte[] ToArray()
    {
        var bb = new byte[27 + segments + payload.Length];
        int p = 0;
        void Put(ReadOnlySpan<byte> b)
        {
            b.CopyTo(bb.AsSpan(p));
            p += b.Length;
        }
        Put(magicNumber);
        bb[p++] = version;
        bb[p++] = headerType;
        Put(granuelPosition);
        Put(bitStreamSerial);
        Put(pageSequenceNumber);
        Put(checksum);
        bb[p++] = segments;
        Put(segmentTable);
        Put(payload);
        return bb;
    }

    public int GetSerial() => BinaryPrimitives.ReadInt32BigEndian(bitStreamSerial);

    public int GetPageNumber() => BinaryPrimitives.ReadInt32LittleEndian(pageSequenceNumber);

    public byte[] CalculateCRC()
    {
        byte[] array = ToArray();
        array[22] = 0;
        array[23] = 0;
        array[24] = 0;
        array[25] = 0;
        uint crc_reg = 0;
        foreach (byte b in array) crc_reg = (crc_reg << 8) ^ crc_lookup[((crc_reg >> 24) & 0xff) ^ b];
        return [(byte)crc_reg, (byte)(crc_reg >> 8), (byte)(crc_reg >> 16), (byte)(crc_reg >> 24)];
    }

    public void RecalculateSegmentLacing(List<int>? packetSizes)
    {
        packetSizes ??= [payload.Length];
        segments = 0;
        foreach (int packet in packetSizes) segments += (byte)(packet / 255 + (packet % 255 == 0 ? 0 : 1));
        segmentTable = new byte[segments];
        int segment = 0;
        foreach (int packet in packetSizes)
        {
            for (int packetSegment = 0; packetSegment < packet / 255; packetSegment++)
            {
                segmentTable[segment] = 255;
                segment++;
            }
            int remainder = packet % 255;
            if (remainder != 0)
            {
                segmentTable[segment] = (byte)remainder;
                segment++;
            }
        }
    }

    public ICollection<CodecPacket> AsPackets()
    {
        var packets = new List<CodecPacket>();
        int bytesParsed = 0;
        int packetSize = 0;
        for (int i = 0; i < segmentTable.Length; i++)
        {
            if (segmentTable[i] % 255 != 0 || segmentTable[i] == 0 || i == segmentTable.Length - 1)
            {
                packetSize += segmentTable[i];
                byte[] packetPayload = new byte[packetSize];
                if (bytesParsed + packetSize > payload.Length)
                {
                    Logger.Error(this, "Error, Out of Bounds. bytesParsed: " + bytesParsed + " packetSize: " + packetSize + " Payload length: " + payload.Length);
                    throw new IndexOutOfRangeException();
                }
                Array.Copy(payload, bytesParsed, packetPayload, 0, packetSize);
                bytesParsed += packetSize;
                packets.Add(new CodecPacket(packetPayload));
                packetSize = 0;
            }
            else packetSize += 255;
        }
        return packets;
    }
}

/// <summary>Filters Ogg containers (port of freenet.client.filter.OggFilter). Only Vorbis and Theora streams are kept.</summary>
public class OggFilter : IContentDataFilter
{
    public void ReadFilter(Stream input, Stream output, string? charset, IDictionary<string, string>? otherParams, string? schemeHostAndPort, IFilterCallback? cb)
    {
        var streamFilters = new Dictionary<int, OggBitstreamFilter?>();
        var splitPages = new LinkedList<OggPage>();
        var @out = new CountedOutputStream(output);
        var @in = new DataInputStream(new BufferedStream(input, 255), true);
        OggPage? nextPage = OggPage.ReadPage(@in);
        bool running = true;
        while (running)
        {
            OggPage? page = nextPage!;
            try
            {
                nextPage = OggPage.ReadPage(@in);
            }
            catch (EOFException)
            {
                nextPage = null;
                running = false;
            }
            if (!streamFilters.TryGetValue(page.GetSerial(), out OggBitstreamFilter? filter))
            {
                filter = OggBitstreamFilter.GetBitstreamFilter(page);
                streamFilters[page.GetSerial()] = filter;
            }
            if (filter == null) continue;
            page = filter.Parse(page);
            if (page != null && page.HeaderValid() && !HasValidSubpage(page, nextPage))
            {
                splitPages.AddLast(page);
                if (nextPage == null || !nextPage.IsPacketContinued())
                {
                    while (splitPages.Count > 0)
                    {
                        OggPage part = splitPages.First!.Value;
                        splitPages.RemoveFirst();
                        @out.Write(part.ToArray());
                    }
                }
            }
            else if (splitPages.Count > 0) splitPages.Clear();
        }
        @out.Flush();
        if (@out.Written() == 0) throw new DataFilterException(L10n("EmptyOutputTitle"), L10n("EmptyOutputTitle"), L10n("EmptyOutputDescription"));
    }

    private bool HasValidSubpage(OggPage page, OggPage? nextPage)
    {
        int pageCount = 0;
        var data = new MemoryStream();
        data.Write(page.ToArray());
        if (nextPage != null) data.Write(nextPage.ToArray());
        var ms = new MemoryStream(data.ToArray(), false);
        var @in = new DataInputStream(ms);
        try
        {
            while (true)
            {
                OggPage.SeekToPage(@in);
                long mark = ms.Position;
                var subpage = new OggPage(@in);
                if (subpage.HeaderValid()) pageCount++;
                ms.Position = mark;
                ms.Position++; // Break the lock on the current page
            }
        }
        catch (EOFException)
        {
        }
        return pageCount > 2 || HasValidSubpage(page);
    }

    private static bool HasValidSubpage(OggPage page)
    {
        var @in = new DataInputStream(new MemoryStream(page.ToArray(), false));
        FilterIO.Skip(@in, 1); // Break alignment with the first page
        try
        {
            while (true)
            {
                OggPage subpage = OggPage.ReadPage(@in);
                if (subpage.HeaderValid()) return true;
            }
        }
        catch (EOFException)
        {
        }
        return false;
    }

    private static string L10n(string key) => NodeL10n.GetBase().GetString("OggFilter." + key);
}

/// <summary>Filters one logical Ogg bitstream (port of freenet.client.filter.OggBitstreamFilter).</summary>
public class OggBitstreamFilter
{
    internal long lastPageSequenceNumber;
    internal readonly int serialNumber;
    internal bool isValidStream = true;

    protected internal OggBitstreamFilter(OggPage page)
    {
        serialNumber = page.GetSerial();
        lastPageSequenceNumber = page.GetPageNumber();
    }

    /// <exception cref="IOException"/>
    internal virtual OggPage? Parse(OggPage page)
    {
        if (!(page.GetPageNumber() == lastPageSequenceNumber + 1 || page.GetPageNumber() == lastPageSequenceNumber))
        {
            isValidStream = false;
            throw new DataFilterException(L10n("MalformedTitle"), L10n("MalformedTitle"), L10n("MalformedMessage"));
        }
        lastPageSequenceNumber = page.GetPageNumber();
        return page;
    }

    public static OggBitstreamFilter? GetBitstreamFilter(OggPage page)
    {
        for (int i = 0; i <= VorbisPacketFilter.magicNumber.Length; i++)
        {
            if (i == VorbisPacketFilter.magicNumber.Length) return new VorbisBitstreamFilter(page);
            if (page.payload.Length < i + 1 || page.payload[i + 1] != VorbisPacketFilter.magicNumber[i]) break;
        }
        for (int i = 0; i <= TheoraPacketFilter.magicNumber.Length; i++)
        {
            if (i == TheoraPacketFilter.magicNumber.Length) return new TheoraBitstreamFilter(page);
            if (page.payload.Length < i + 1 || page.payload[i + 1] != TheoraPacketFilter.magicNumber[i]) break;
        }
        return null;
    }

    protected void Invalidate()
    {
        isValidStream = false;
        throw new DataFilterException(L10n("MalformedTitle"), L10n("MalformedTitle"), L10n("MalformedMessage"));
    }

    private string L10n(string key) => NodeL10n.GetBase().GetString(GetType().Name + "." + key);
}

/// <summary>Port of freenet.client.filter.VorbisBitstreamFilter.</summary>
public class VorbisBitstreamFilter : OggBitstreamFilter
{
    private readonly VorbisPacketFilter parser = new();

    internal VorbisBitstreamFilter(OggPage page) : base(page) { }

    internal override OggPage? Parse(OggPage page)
    {
        page = base.Parse(page)!;
        if (!isValidStream) return null;
        var parsedPackets = new List<CodecPacket>();
        foreach (CodecPacket p in page.AsPackets())
        {
            CodecPacket? packet = parser.Parse(p);
            if (packet != null) parsedPackets.Add(packet);
        }
        return new OggPage(page, parsedPackets);
    }
}

/// <summary>Port of freenet.client.filter.TheoraBitstreamFilter.</summary>
public class TheoraBitstreamFilter : OggBitstreamFilter
{
    private readonly TheoraPacketFilter parser = new();

    protected internal TheoraBitstreamFilter(OggPage page) : base(page) { }

    internal override OggPage? Parse(OggPage page)
    {
        page = base.Parse(page)!;
        if (!isValidStream) return null;
        var parsedPackets = new List<CodecPacket>();
        foreach (CodecPacket packet in page.AsPackets())
        {
            try
            {
                parsedPackets.Add(parser.Parse(packet));
            }
            catch (DataFilterException e)
            {
                // skip packet
                Logger.Minor(this, e.Message);
            }
        }
        return new OggPage(page, parsedPackets);
    }
}

/// <summary>Checks Vorbis header packets and strips comments (port of freenet.client.filter.VorbisPacketFilter).</summary>
public class VorbisPacketFilter : ICodecPacketFilter
{
    internal enum State
    {
        UNINITIALIZED,
        IDENTIFICATION_FOUND,
        COMMENT_FOUND,
        SETUP_FOUND,
    }

    internal static readonly byte[] magicNumber = [0x76, 0x6f, 0x72, 0x62, 0x69, 0x73];
    internal State currentState = State.UNINITIALIZED;

    /// <summary>Integer.reverse: reverses the bit order.</summary>
    private static int ReverseBits(int v)
    {
        uint x = (uint)v;
        uint r = 0;
        for (int i = 0; i < 32; i++)
        {
            r = (r << 1) | (x & 1);
            x >>= 1;
        }
        return (int)r;
    }

    public CodecPacket? Parse(CodecPacket packet)
    {
        var input = new DataInputStream(new MemoryStream(packet.payload, false));
        byte[] magicHeader;
        switch (currentState)
        {
            case State.UNINITIALIZED:
            {
                // The header packets begin with the header type and the magic number
                magicHeader = new byte[1 + magicNumber.Length];
                input.ReadFully(magicHeader);
                if (magicHeader[0] != 1) return null;
                for (int i = 0; i < magicNumber.Length; i++)
                    if (magicHeader[i + 1] != magicNumber[i]) return null;
                // fred reverses the bits (not the bytes) of the version; any non-zero version still fails.
                long vorbisVersion = ReverseBits(input.ReadInt());
                int audioChannels = input.ReadUnsignedByte();
                long audioSampleRate = FilterIO.ReverseBytes(input.ReadInt());
                input.ReadInt(); // bitrate_maximum
                input.ReadInt(); // bitrate_nominal
                input.ReadInt(); // bitrate_minimum
                int blocksize = input.ReadUnsignedByte();
                bool framingFlag = input.ReadBoolean();
                if (vorbisVersion != 0) return null;
                if (audioChannels == 0) return null;
                if (audioSampleRate == 0) return null;
                // fred's precedence: 0xf0 >>> 4 is evaluated first, i.e. (blocksize & 0x0f) > (blocksize & 0x0f)
                if ((blocksize & (0xf0 >>> 4)) > (blocksize & 0x0f)) return null;
                if (!framingFlag) return null;
                currentState = State.IDENTIFICATION_FOUND;
                break;
            }
            case State.IDENTIFICATION_FOUND:
            {
                magicHeader = new byte[1 + magicNumber.Length];
                input.ReadFully(magicHeader);
                if (magicHeader[0] != 0x3) return null;
                for (int i = 0; i < magicNumber.Length; i++)
                    if (magicHeader[i + 1] != magicNumber[i]) return null;
                long vendorLength = FilterIO.ReverseBytes(input.ReadInt());
                byte[] vendorString = new byte[(int)vendorLength];
                input.ReadFully(vendorString);
                long userCommentListLength = FilterIO.ReverseBytes(input.ReadInt());
                for (long i = 0; i < userCommentListLength; i++)
                {
                    for (long j = FilterIO.ReverseBytes(input.ReadInt()); j > 0; j--) input.SkipBytes(1);
                }
                if (!input.ReadBoolean()) return null;
                var data = new MemoryStream();
                var output = new DataOutputStream(data);
                output.Write(magicHeader);
                output.WriteInt(0);
                output.WriteInt(0);
                output.WriteBoolean(true);
                output.Flush();
                packet = new CodecPacket(data.ToArray());
                currentState = State.COMMENT_FOUND;
                break;
            }
            case State.COMMENT_FOUND:
                currentState = State.SETUP_FOUND;
                break;
            case State.SETUP_FOUND:
                break;
        }
        return packet;
    }
}

/// <summary>Checks Theora header packets and strips comments (port of freenet.client.filter.TheoraPacketFilter).</summary>
public class TheoraPacketFilter : ICodecPacketFilter
{
    internal static readonly byte[] magicNumber = "theora"u8.ToArray();

    internal enum Packet
    {
        IDENTIFICATION_HEADER,
        COMMENT_HEADER,
        SETUP_HEADER,
        FRAME,
    }

    private Packet expectedPacket = Packet.IDENTIFICATION_HEADER;

    public CodecPacket Parse(CodecPacket packet)
    {
        var input = new BitInputStream(new MemoryStream(packet.payload, false));
        try
        {
            switch (expectedPacket)
            {
                case Packet.IDENTIFICATION_HEADER: // must be first
                    VerifyIdentificationHeader(input);
                    expectedPacket = Packet.COMMENT_HEADER;
                    break;
                case Packet.COMMENT_HEADER: // must be second
                    VerifyTypeAndHeader("Comment", input, 0x81); // expected -127
                    expectedPacket = Packet.SETUP_HEADER;
                    return ConstructCommentHeaderWithEmptyVendorStringAndComments();
                case Packet.SETUP_HEADER: // must be third
                    VerifySetupHeader(input);
                    expectedPacket = Packet.FRAME;
                    break;
                case Packet.FRAME:
                    break;
            }
        }
        catch (IOException e)
        {
            Logger.Minor(this, "In Theora parser caught " + e, e);
            throw;
        }
        return packet;
    }

    private void VerifyIdentificationHeader(BitInputStream input)
    {
        VerifyTypeAndHeader("Identification", input, 0x80); // expected -128
        CheckHeaderField("Identification", "VMAJ", input, 8, v => !(v != 3));
        CheckHeaderField("Identification", "VMIN", input, 8, v => !(v != 2));
        input.Skip(8); // skip VREV
        int FMBW = CheckHeaderField("Identification", "FMBW", input, 16, v => v > 0);
        int FMBH = CheckHeaderField("Identification", "FMBH", input, 16, v => v > 0);
        CheckHeaderField("Identification", "PICW", input, 24, v => !(v > FMBW * 16));
        CheckHeaderField("Identification", "PICH", input, 24, v => !(v > FMBH * 16));
        CheckHeaderField("Identification", "PICX", input, 8, v => !(v > FMBW * 16 - v));
        CheckHeaderField("Identification", "PICY", input, 8, v => !(v > FMBH * 16 - v));
        CheckHeaderField("Identification", "FRN", input, 32, v => v > 0);
        CheckHeaderField("Identification", "FRD", input, 32, v => v > 0);
        input.Skip(48); // skip PARN and PARD
        CheckHeaderField("Identification", "CS", input, 8, v => v == 0 || v == 1 || v == 2);
        input.Skip(35); // skip NOMBR, QUAL and KFGSHIFT
        CheckHeaderField("Identification", "PF", input, 2, v => !(v == 1));
        CheckHeaderField("Identification", "Res", input, 3, v => !(v != 0));
    }

    private void VerifySetupHeader(BitInputStream input)
    {
        VerifyTypeAndHeader("Setup", input, 0x82); // expected -126
        int NBITS = input.ReadInt(3);
        for (int i = 0; i < 64; i++) input.Skip(NBITS); // skip LFLIMS[i]
        NBITS = input.ReadInt(4) + 1;
        for (int i = 0; i < 64; i++) input.Skip(NBITS); // skip ACSCALE[i]
        NBITS = input.ReadInt(4) + 1;
        for (int i = 0; i < 64; i++) input.Skip(NBITS); // skip DCSCALE[i]
        int NBMS = CheckHeaderField("Setup", "NBMS", input, 9, v => !(v > 383)) + 1;
        var BMS = new int[NBMS][];
        for (int i = 0; i < BMS.Length; i++)
        {
            BMS[i] = new int[64];
            for (int j = 0; j < 64; j++) BMS[i][j] = input.ReadInt(8);
        }
        for (int qti = 0; qti <= 1; qti++)
        {
            for (int pli = 0; pli <= 2; pli++)
            {
                int NEWQR = 1;
                if (qti > 0 || pli > 0) NEWQR = input.ReadBit();
                var NQRS = new int[2, 3];
                var QRSIZES = new int[2, 3][];
                var QRBMIS = new int[2, 3][];
                for (int a = 0; a < 2; a++)
                {
                    for (int b = 0; b < 3; b++)
                    {
                        QRSIZES[a, b] = new int[63];
                        QRBMIS[a, b] = new int[64];
                    }
                }
                if (NEWQR == 0)
                {
                    int qtj, plj;
                    int RPQR = 0;
                    if (qti > 0) RPQR = input.ReadBit();
                    if (RPQR == 1)
                    {
                        qtj = qti - 1;
                        plj = pli;
                    }
                    else
                    {
                        qtj = (3 * qti + pli - 1) / 3;
                        plj = (pli + 2) % 3;
                    }
                    NQRS[qti, pli] = NQRS[qtj, plj];
                    QRSIZES[qti, pli] = QRSIZES[qtj, plj];
                    QRBMIS[qti, pli] = QRBMIS[qtj, plj];
                }
                else
                {
                    if (NEWQR != 1) throw new UnknownContentTypeException("SetupHeader NEWQR: " + NEWQR + "(MUST be 0|1)");
                    int qri = 0;
                    int qi = 0;
                    QRBMIS[qti, pli][qri] = input.ReadInt(Ilog(NBMS - 1));
                    if (QRBMIS[qti, pli][qri] >= NBMS)
                        throw new UnknownContentTypeException("SetupHeader (QRBMIS[qti][pli][qri]: " + QRBMIS[qti, pli][qri] + ") >= (NBMS: " + NBMS + ") The stream is undecodable.");
                    while (true)
                    {
                        QRSIZES[qti, pli][qri] = input.ReadInt(Ilog(62 - qi)) + 1;
                        qi += QRSIZES[qti, pli][qri];
                        qri++;
                        QRBMIS[qti, pli][qri] = input.ReadInt(Ilog(NBMS - 1));
                        if (qi < 63) continue;
                        if (qi > 63) throw new UnknownContentTypeException("SetupHeader qi: " + qi + " > 63 The stream is undecodable.");
                        break;
                    }
                    NQRS[qti, pli] = qri;
                }
            }
        }
        var HTS = new int[80][];
        for (int hti = 0; hti < 80; hti++) HTS[hti] = ReadHuffmanTable(0, [], input);
        try
        {
            input.ReadBit();
            Logger.Minor(this, "SETUP_HEADER contains redundant bits");
        }
        catch (EOFException)
        {
            // should be eof
        }
    }

    private void VerifyTypeAndHeader(string headerName, BitInputStream input, int expectedHeaderType)
    {
        try
        {
            CheckHeaderField(headerName, "type", input, 8, v => v == expectedHeaderType);
        }
        catch (UnknownContentTypeException e)
        {
            throw new UnknownContentTypeException(e.GetType_() + "; expected: " + expectedHeaderType);
        }
        byte[] magicHeader = new byte[magicNumber.Length];
        input.ReadFully(magicHeader);
        if (!magicNumber.AsSpan().SequenceEqual(magicHeader))
            throw new UnknownContentTypeException("Packet magicHeader: " + JavaArrays(magicHeader) + "; expected: " + JavaArrays(magicNumber));
    }

    /// <summary>java.util.Arrays.toString(byte[]).</summary>
    private static string JavaArrays(byte[] a) => "[" + string.Join(", ", a.Select(b => ((sbyte)b).ToString(System.Globalization.CultureInfo.InvariantCulture))) + "]";

    private static int CheckHeaderField(string headerName, string fieldName, BitInputStream input, int sizeInBits, Func<int, bool> validator)
    {
        int value = input.ReadInt(sizeInBits);
        if (!validator(value)) throw new UnknownContentTypeException(headerName + "Header " + fieldName + ": " + value);
        return value;
    }

    private static CodecPacket ConstructCommentHeaderWithEmptyVendorStringAndComments()
    {
        byte[] emptyCommentHeader = new byte[magicNumber.Length + 9];
        emptyCommentHeader[0] = 0x81;
        Array.Copy(magicNumber, 0, emptyCommentHeader, 1, magicNumber.Length);
        return new CodecPacket(emptyCommentHeader);
    }

    private static int Ilog(int a) => a <= 0 ? 0 : 32 - System.Numerics.BitOperations.LeadingZeroCount((uint)a);

    /// <summary>
    /// fred's recursive reader: the subtrees are read into copies that are then dropped, so only
    /// the shape of the tree (and the 32-level limit) is checked.
    /// </summary>
    private int[] ReadHuffmanTable(int HBITSLength, int[] HTS, BitInputStream input)
    {
        if (HBITSLength > 32)
            throw new UnknownContentTypeException("HBITS.length = " + HBITSLength + "; HBITS is longer than 32 bits in length - The stream is undecodable.");
        int ISLEAF = input.ReadBit();
        if (ISLEAF == 1)
        {
            if (HTS.Length == 32)
                throw new UnknownContentTypeException("HTS[hti] = [" + string.Join(", ", HTS) + "]; HTS[hti] is already 32 - The stream is undecodable.");
            int TOKEN = input.ReadInt(5);
            Array.Resize(ref HTS, HTS.Length + 1);
            HTS[^1] = TOKEN;
        }
        else
        {
            int subTreeHbitsLength = HBITSLength + 1;
            ReadHuffmanTable(subTreeHbitsLength, HTS, input);
            ReadHuffmanTable(subTreeHbitsLength, HTS, input);
        }
        return HTS;
    }
}

/// <summary>Filters FLAC streams (port of freenet.client.filter.FlacFilter).</summary>
public class FlacFilter : IContentDataFilter
{
    internal static readonly byte[] magicNumber = [0x66, 0x4C, 0x61, 0x43];

    internal enum State
    {
        UNINITIALIZED,
        STREAMINFO_FOUND,
        METADATA_FOUND,
        STREAM_FINISHED,
    }

    public void ReadFilter(Stream input, Stream output, string? charset, IDictionary<string, string>? otherParams, string? schemeHostAndPort, IFilterCallback? cb)
    {
        var parser = new FlacPacketFilter();
        var @in = new DataInputStream(input, true);
        State currentState = State.UNINITIALIZED;
        short frameHeader = 0;
        foreach (byte magicCharacter in magicNumber)
            if (magicCharacter != @in.ReadByte()) throw new DataFilterException(L10n("InvalidFLACStreamTitle"), L10n("InvalidFLACStreamTitle"), L10n("InvalidFLACStreamMessage"));
        output.Write(magicNumber);
        while (currentState != State.STREAM_FINISHED)
        {
            CodecPacket? packet = null;
            try
            {
                if (currentState == State.METADATA_FOUND) frameHeader = (short)(@in.ReadUnsignedShort() & 0x0000FFFF);
                byte[] payload;
                switch (currentState)
                {
                    case State.UNINITIALIZED:
                    {
                        int header = @in.ReadInt();
                        payload = new byte[header & 0x00FFFFFF];
                        @in.ReadFully(payload);
                        packet = new FlacMetadataBlock(header, payload);
                        break;
                    }
                    case State.METADATA_FOUND:
                    {
                        bool firstHalfOfSyncHeaderFound = false;
                        var buffer = new List<byte>();
                        int data = 0;
                        buffer.Add((byte)((frameHeader & 0xFF00) >>> 8));
                        buffer.Add((byte)(frameHeader & 0x00FF));
                        bool running = true;
                        while (running)
                        {
                            try
                            {
                                data = @in.ReadUnsignedByte();
                            }
                            catch (EOFException)
                            {
                                currentState = State.STREAM_FINISHED;
                                running = false;
                                frameHeader = 0;
                                packet = new FlacFrame(buffer.ToArray());
                            }
                            if (!firstHalfOfSyncHeaderFound)
                            {
                                if ((data & 0xFF) == 0xFF)
                                {
                                    firstHalfOfSyncHeaderFound = true;
                                    continue;
                                }
                            }
                            else
                            {
                                if ((data & 0x7E) == 0x7D)
                                {
                                    frameHeader = unchecked((short)(0xFF00 | data));
                                    running = false;
                                    packet = new FlacFrame(buffer.ToArray());
                                }
                                else
                                {
                                    firstHalfOfSyncHeaderFound = false;
                                    buffer.Add(0xFF);
                                }
                            }
                            buffer.Add((byte)(data & 0xFF));
                        }
                        break;
                    }
                }
                if (currentState == State.UNINITIALIZED && packet is FlacMetadataBlock mb && mb.IsLastMetadataBlock()) currentState = State.METADATA_FOUND;
                packet = parser.Parse(packet!);
                if (packet != null) output.Write(packet.ToArray());
            }
            catch (EOFException)
            {
                return;
            }
        }
    }

    private static string L10n(string key) => NodeL10n.GetBase().GetString("FLAC." + key);
}

/// <summary>Port of freenet.client.filter.FlacPacket.</summary>
public abstract class FlacPacket : CodecPacket
{
    internal FlacPacket(byte[] payload) : base(payload) { }
}

internal class FlacMetadataBlock : FlacPacket
{
    internal enum BlockType
    {
        STREAMINFO,
        PADDING,
        APPLICATION,
        SEEKTABLE,
        VORBIS_COMMENT,
        CUESHEET,
        PICTURE,
        UNKNOWN,
        INVALID,
    }

    private readonly FlacMetadataBlockHeader header = new();

    internal FlacMetadataBlock(int header, byte[] payload) : base(payload)
    {
        this.header.lastMetadataBlock = ((header & 0x80000000) >>> 31) == 1;
        this.header.block_type = (byte)((header & 0x7F000000) >>> 24);
        this.header.length = header & 0x00FFFFFF;
    }

    public override byte[] ToArray()
    {
        // fred's ByteBuffer.allocate(4 + header.length); a payload of another length overflows or underflows it.
        var bb = new byte[GetLength()];
        BinaryPrimitives.WriteInt32BigEndian(bb, header.ToInt());
        if (payload.Length > bb.Length - 4) throw new InvalidOperationException("BufferOverflowException");
        payload.CopyTo(bb, 4);
        return bb;
    }

    public bool IsLastMetadataBlock() => header.lastMetadataBlock;

    public BlockType GetMetadataBlockType() => header.block_type switch
    {
        0 => BlockType.STREAMINFO,
        1 => BlockType.PADDING,
        2 => BlockType.APPLICATION,
        3 => BlockType.SEEKTABLE,
        4 => BlockType.VORBIS_COMMENT,
        5 => BlockType.CUESHEET,
        6 => BlockType.PICTURE,
        127 => BlockType.INVALID,
        _ => BlockType.UNKNOWN,
    };

    public void SetMetadataBlockType(BlockType type)
    {
        switch (type)
        {
            case BlockType.STREAMINFO: header.block_type = 0; break;
            case BlockType.PADDING: header.block_type = 1; break;
            case BlockType.APPLICATION: header.block_type = 2; break;
            case BlockType.SEEKTABLE: header.block_type = 3; break;
            case BlockType.VORBIS_COMMENT: header.block_type = 4; break;
            case BlockType.CUESHEET: header.block_type = 5; break;
            case BlockType.PICTURE: header.block_type = 6; break;
        }
    }

    public FlacMetadataBlockHeader GetHeader() => new() { lastMetadataBlock = header.lastMetadataBlock, block_type = header.block_type, length = header.length };

    public int GetLength() => 4 + header.length;

    internal class FlacMetadataBlockHeader
    {
        internal bool lastMetadataBlock;
        internal byte block_type;
        internal int length;

        public int ToInt() => ((lastMetadataBlock ? 1 : 0) << 31) | (block_type << 24) | length;
    }
}

internal class FlacFrame : FlacPacket
{
    internal FlacFrame(byte[] payload) : base(payload) { }
}

/// <summary>Checks FLAC metadata and blanks application, comment and picture blocks (port of freenet.client.filter.FlacPacketFilter).</summary>
public class FlacPacketFilter : ICodecPacketFilter
{
    internal bool streamValid = true;

    internal enum State
    {
        UNINITIALIZED,
        STREAMINFO_FOUND,
        METADATA_FOUND,
    }

    internal State currentState = State.UNINITIALIZED;
    internal int minimumBlockSize;
    internal int maximumBlockSize;
    internal int minimumFrameSize;
    internal int maximumFrameSize;
    internal int sampleRate;
    internal int channels;
    internal int bitsPerSample;
    internal long totalSamples;
    internal HashResult? md5sum;

    public CodecPacket? Parse(CodecPacket packet)
    {
        if (!streamValid) return null;
        // As in fred, the STREAMINFO fields are read from the whole block including its 4-byte header.
        var input = new DataInputStream(new MemoryStream(packet.ToArray(), false));
        switch (currentState)
        {
            case State.UNINITIALIZED:
            {
                if (packet is not FlacMetadataBlock mb)
                {
                    // fred casts here and throws a ClassCastException
                    throw new InvalidCastException();
                }
                if (mb.IsLastMetadataBlock()) currentState = State.METADATA_FOUND;
                minimumBlockSize = input.ReadUnsignedShort();
                maximumBlockSize = input.ReadUnsignedShort();
                minimumFrameSize = (input.ReadUnsignedShort() << 8) | input.ReadUnsignedByte();
                maximumFrameSize = (input.ReadUnsignedShort() << 8) | input.ReadUnsignedByte();
                long unaligned = input.ReadLong();
                sampleRate = (int)((ulong)unaligned >> 40);
                channels = (int)((ulong)unaligned >> 37) & 0x06;
                bitsPerSample = (int)((ulong)unaligned >> 32) & 0x1F;
                totalSamples = (long)((ulong)(unaligned << 28) >> 28);
                byte[] hash = new byte[4];
                input.ReadFully(hash);
                md5sum = new HashResult(HashType.MD5, hash, true);
                currentState = State.STREAMINFO_FOUND;
                break;
            }
            case State.STREAMINFO_FOUND:
            {
                var mb = (FlacMetadataBlock)packet;
                if (mb.IsLastMetadataBlock()) currentState = State.METADATA_FOUND;
                switch (mb.GetMetadataBlockType())
                {
                    case FlacMetadataBlock.BlockType.APPLICATION:
                    case FlacMetadataBlock.BlockType.VORBIS_COMMENT:
                    case FlacMetadataBlock.BlockType.PICTURE:
                    {
                        byte[] payload = new byte[packet.payload.Length];
                        FlacMetadataBlock.FlacMetadataBlockHeader header = mb.GetHeader();
                        var padding = new FlacMetadataBlock(header.ToInt(), payload);
                        padding.SetMetadataBlockType(FlacMetadataBlock.BlockType.PADDING);
                        packet = padding;
                        break;
                    }
                }
                break;
            }
        }
        return packet;
    }
}
