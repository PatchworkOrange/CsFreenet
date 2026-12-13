using Freenet.Compat.Zip;
using System.Text;
using Freenet.Compat;
using Freenet.L10n;
using Freenet.Keys;
using Freenet.Support;
using Freenet.Support.IO;

namespace Freenet.Client.Filter;

/// <summary>Stream helpers shared by the data filters.</summary>
internal static class FilterIO
{
    /// <summary>
    /// java.io.InputStream.skip as the filters rely on it: skips up to n bytes and returns how many
    /// were skipped, fewer only at end of stream. (A Java BufferedInputStream may skip fewer even
    /// before the end; the C# filters never rely on that.)
    /// </summary>
    internal static long Skip(Stream s, long n)
    {
        if (n <= 0) return 0;
        long remaining = n;
        byte[] buf = new byte[(int)Math.Min(8192, n)];
        while (remaining > 0)
        {
            int read = s.Read(buf, 0, (int)Math.Min(buf.Length, remaining));
            if (read <= 0) break;
            remaining -= read;
        }
        return n - remaining;
    }

    /// <summary>Read up to buf.Length bytes once, like InputStream.read(byte[]): -1 at end of stream.</summary>
    internal static int ReadOnce(Stream s, byte[] buf)
    {
        int r = s.Read(buf, 0, buf.Length);
        return r <= 0 ? -1 : r;
    }

    internal static int ReverseBytes(int v) => System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(v);

    internal static short ReverseBytes(short v) => System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(v);
}

/// <summary>Content filter for BMPs (port of freenet.client.filter.BMPFilter). Checks the headers and passes the data through.</summary>
public class BMPFilter : IContentDataFilter
{
    internal static readonly byte[] bmpHeaderwindows = "BM"u8.ToArray();
    internal static readonly byte[] bmpHeaderos2bArray = "BA"u8.ToArray();
    internal static readonly byte[] bmpHeaderos2cIcon = "CI"u8.ToArray();
    internal static readonly byte[] bmpHeaderos2cPointer = "CP"u8.ToArray();
    internal static readonly byte[] bmpHeaderos2Icon = "IC"u8.ToArray();
    internal static readonly byte[] bmpHeaderos2Pointer = "PT"u8.ToArray();

    public int ReadInt(Stream dis)
    {
        byte[] data = new byte[4];
        int result = FilterIO.ReadOnce(dis, data);
        if (result < 0) throw new EOFException(); // end of file reached
        result = (data[2] << 16) | (data[1] << 8) | data[0];
        result |= data[3] << 24;
        return result;
    }

    public int ReadShort(Stream dis)
    {
        int result = dis.ReadByte();
        if (result < 0) throw new EOFException();
        int r2 = dis.ReadByte();
        if (r2 < 0) throw new EOFException();
        return result | (r2 * 256);
    }

    public void ReadFilter(Stream input, Stream output, string? charset, IDictionary<string, string>? otherParams, string? schemeHostAndPort, IFilterCallback? cb)
    {
        // fred marks the stream at 54 bytes and resets it after checking the header; the header
        // fits in the first 54 bytes, so read those first and check them from memory.
        byte[] head = new byte[54];
        int got = 0;
        while (got < head.Length)
        {
            int r = input.Read(head, got, head.Length - got);
            if (r <= 0) break;
            got += r;
        }
        var dis = new DataInputStream(new MemoryStream(head, 0, got, false));
        byte[] startWord = new byte[2];
        dis.ReadFully(startWord);
        if (!startWord.AsSpan().SequenceEqual(bmpHeaderwindows) && !startWord.AsSpan().SequenceEqual(bmpHeaderos2bArray) && !startWord.AsSpan().SequenceEqual(bmpHeaderos2cIcon)
            && !startWord.AsSpan().SequenceEqual(bmpHeaderos2cPointer) && !startWord.AsSpan().SequenceEqual(bmpHeaderos2Icon) && !startWord.AsSpan().SequenceEqual(bmpHeaderos2Pointer))
            ThrowHeaderError(L10n("InvalidStartWordT"), L10n("InvalidStartWordD"));
        int fileSize = ReadInt(dis); // read total file size
        byte[] skipbytes = new byte[4];
        dis.ReadFully(skipbytes);
        int headerSize = ReadInt(dis); // read file header size or pixel offset
        if (headerSize < 0) ThrowHeaderError(L10n("InvalidOffsetT"), L10n("InvalidOffsetD"));
        int sizeBitmapinfoheader = ReadInt(dis);
        if (sizeBitmapinfoheader != 40) ThrowHeaderError(L10n("InvalidBitMapInfoHeaderSizeT"), L10n("InvalidBitMapInfoHeaderSizeD"));
        int imageWidth = ReadInt(dis);
        int imageHeight = ReadInt(dis);
        if (imageWidth < 0 || imageHeight < 0) ThrowHeaderError(L10n("InvalidDimensionT"), L10n("InvalidDimensionD"));
        int noPlane = ReadShort(dis);
        if (noPlane != 1) ThrowHeaderError(L10n("InvalidNoOfPlanesT"), L10n("InvalidNoOfPlanesD"));
        int bitDepth = ReadShort(dis);
        // Bit depth should be 1,2,4,8,16 or 32.
        if (bitDepth != 1 && bitDepth != 2 && bitDepth != 4 && bitDepth != 8 && bitDepth != 16 && bitDepth != 24 && bitDepth != 32)
            ThrowHeaderError(L10n("InvalidBitDepthT"), L10n("InvalidBitDepthD"));
        int compressionType = ReadInt(dis);
        if (!(compressionType >= 0 && compressionType <= 3))
            ThrowHeaderError(L10n("Invalid Compression type"), L10n("Compression type field is set to " + compressionType + " instead of 0-3"));
        int imagedatasize = ReadInt(dis);
        if (fileSize != headerSize + imagedatasize) ThrowHeaderError(L10n("InvalidFileSizeT"), L10n("InvalidFileSizeD"));
        int horizontalResolution = ReadInt(dis);
        int verticalResolution = ReadInt(dis);
        if (horizontalResolution < 0 || verticalResolution < 0) ThrowHeaderError(L10n("InvalidResolutionT"), L10n("InvalidResolutionD"));
        if (compressionType == 0)
        {
            // Verifying the file size w.r.t. image dimensions(width and height), bitDepth with imagedatasize(including padding).
            int bitsPerLine = imageWidth * bitDepth;
            // Lines are padded to a 4 byte boundary
            if (bitsPerLine % 32 != 0) bitsPerLine += 32 - bitsPerLine % 32;
            int bytesPerLine = bitsPerLine / 8;
            int calculatedsize = bytesPerLine * imageHeight;
            if (calculatedsize != imagedatasize) ThrowHeaderError(L10n("InvalidImageDataSizeT"), L10n("InvalidImageDataSizeD"));
        }
        output.Write(head, 0, got);
        FileUtil.Copy(input, output, -1);
        output.Flush();
    }

    private static string L10n(string key) => NodeL10n.GetBase().GetString("BMPFilter." + key);

    private static void ThrowHeaderError(string? shortReason, string? reason)
    {
        string message = L10n("notBMP");
        if (reason != null) message += ' ' + reason;
        if (shortReason != null) message += " - (" + shortReason + ')';
        throw new DataFilterException(shortReason!, shortReason!, message);
    }
}

/// <summary>
/// Content filter for GIFs (port of freenet.client.filter.GIFFilter). Throws out all optional
/// non-raster data that it cannot validate.
/// </summary>
public class GIFFilter : IContentDataFilter
{
    internal const int HEADER_SIZE = 6;
    internal static readonly byte[] gif87aHeader = "GIF87a"u8.ToArray();
    internal static readonly byte[] gif89aHeader = "GIF89a"u8.ToArray();

    public void ReadFilter(Stream input, Stream output, string? charset, IDictionary<string, string>? otherParams, string? schemeHostAndPort, IFilterCallback? cb)
    {
        var dis = new DataInputStream(input, true);
        try
        {
            // Check the header
            byte[] headerCheck = new byte[HEADER_SIZE];
            dis.ReadFully(headerCheck);
            bool isGIF87a = headerCheck.AsSpan().SequenceEqual(gif87aHeader);
            bool isGIF89a = headerCheck.AsSpan().SequenceEqual(gif89aHeader);
            if (!isGIF87a && !isGIF89a) ThrowDataError(L10n("invalidHeaderTitle"), L10n("invalidHeader"));
            output.Write(headerCheck);
            if (isGIF87a) new GIF87aValidator(input, output).Filter();
            else new GIF89aValidator(input, output).Filter();
        }
        catch (EOFException)
        {
            ThrowDataError(L10n("unexpectedEOFTitle"), L10n("unexpectedEOF"));
        }
        output.Flush();
    }

    private abstract class GIFValidator(Stream input, Stream output)
    {
        // Screen descriptor data
        protected int screenWidth;
        protected int screenHeight;
        protected int screenFlags;
        protected int screenColors; // Parsed from screenFlags
        protected int screenBackgroundColor;
        protected int screenAspectRatio;

        private const int IMAGE_SEPARATOR = 0x2C; // ","
        private const int GIF_TERMINATOR = 0x3B; // ";"
        protected const int EXTENSION_INTRODUCER = 0x21; // "!"

        /// <summary>Checks whether the parsed screen descriptor is valid.</summary>
        protected virtual bool ValidateScreenDescriptor() =>
            // Not in the specification, but check whether the background color index is within the bounds of the Global Color Table just to be sure.
            screenBackgroundColor < screenColors;

        protected virtual bool ValidateImageFlags(int imageFlags) => true;

        /// <summary>Filters the next extension block, and skips it when it is unsupported or invalid.</summary>
        protected virtual void FilterExtensionBlock() => SkipExtensionBlock();

        /// <summary>Signals that image data is found. If valid, it will be written immediately after this returns.</summary>
        protected virtual void FoundImageData(bool valid)
        {
        }

        /// <summary>Filters a complete GIF stream; assuming its header has already been read.</summary>
        internal void Filter()
        {
            ReadScreenDescriptor();
            if (!ValidateScreenDescriptor()) ThrowDataError(L10n("invalidHeaderTitle"), L10n("invalidHeader"));
            WriteScreenDescriptor();
            bool hasGlobalColorMap = (screenFlags & 0x80) == 0x80;
            if (hasGlobalColorMap) Copy(3 * screenColors);
            FilterData();
        }

        private void ReadScreenDescriptor()
        {
            screenWidth = ReadShort();
            screenHeight = ReadShort();
            screenFlags = ReadByte();
            screenBackgroundColor = ReadByte();
            screenAspectRatio = ReadByte();
            int bitsPerPixel = (screenFlags & 0x07) + 1;
            screenColors = 1 << bitsPerPixel;
        }

        private void WriteScreenDescriptor()
        {
            WriteShort(screenWidth);
            WriteShort(screenHeight);
            WriteByte(screenFlags);
            WriteByte(screenBackgroundColor);
            WriteByte(screenAspectRatio);
        }

        /// <summary>Looks for data blocks and filters them according to their type.</summary>
        private void FilterData()
        {
            bool imageSeen = false;
            bool terminated = false;
            int lastByte;
            while (!terminated && (lastByte = input.ReadByte()) != -1)
            {
                switch (lastByte)
                {
                    case IMAGE_SEPARATOR:
                        imageSeen |= FilterImage();
                        break;
                    case GIF_TERMINATOR:
                        terminated |= imageSeen;
                        break;
                    case EXTENSION_INTRODUCER:
                        FilterExtensionBlock();
                        break;
                    default:
                        // The specification expects us to skip other data; we can simply omit it.
                        break;
                }
            }
            if (!imageSeen) ThrowDataError(L10n("noDataTitle"), L10n("noData"));
            if (!terminated) ThrowDataError(L10n("unterminatedGifTitle"), L10n("unterminatedGif"));
            // There may still be trailing data at this point; we can simply omit it.
            WriteByte(GIF_TERMINATOR);
        }

        /// <summary>Filters a render block. Actual LZW data is *not* checked.</summary>
        private bool FilterImage()
        {
            int imageLeft = ReadShort();
            int imageTop = ReadShort();
            int imageWidth = ReadShort();
            int imageHeight = ReadShort();
            int imageFlags = ReadByte();
            bool hasLocalColorMap = (imageFlags & 0x80) == 0x80;
            byte[] localColorMap;
            if (hasLocalColorMap)
            {
                int bitsPerPixel = (imageFlags & 0x07) + 1;
                int imageColors = 1 << bitsPerPixel;
                localColorMap = ReadBytes(3 * imageColors);
            }
            else localColorMap = [];
            int lzwCodeSize = ReadByte();
            if (imageLeft + imageWidth > screenWidth || imageTop + imageHeight > screenHeight || lzwCodeSize < 2 || lzwCodeSize >= 12 || !ValidateImageFlags(imageFlags))
            {
                FoundImageData(false);
                SkipSubBlocks();
                return false;
            }
            FoundImageData(true);
            WriteByte(IMAGE_SEPARATOR);
            WriteShort(imageLeft);
            WriteShort(imageTop);
            WriteShort(imageWidth);
            WriteShort(imageHeight);
            WriteByte(imageFlags);
            WriteBytes(localColorMap);
            WriteByte(lzwCodeSize);
            CopySubBlocks();
            return true;
        }

        private void SkipExtensionBlock()
        {
            Skip(1); // extension function
            SkipSubBlocks();
        }

        protected void SkipSubBlocks()
        {
            int length;
            while ((length = ReadByte()) != 0) Skip(length);
        }

        protected void CopySubBlocks()
        {
            int length;
            while ((length = ReadByte()) != 0)
            {
                WriteByte(length);
                Copy(length);
            }
            WriteByte(0);
        }

        protected void Copy(int length)
        {
            for (int i = 0; i < length; i++) WriteByte(ReadByte());
        }

        protected int ReadByte()
        {
            int val = input.ReadByte();
            if (val == -1) throw new EOFException();
            return val;
        }

        protected void WriteByte(int val) => output.WriteByte((byte)(val & 0xFF));

        protected byte[] ReadBytes(int num)
        {
            byte[] buf = new byte[num];
            int remaining = buf.Length;
            while (remaining > 0)
            {
                int read = input.Read(buf, buf.Length - remaining, remaining);
                if (read <= 0) throw new EOFException();
                remaining -= read;
            }
            return buf;
        }

        protected void WriteBytes(byte[] data) => output.Write(data);

        /// <summary>Read a little-endian unsigned short.</summary>
        protected int ReadShort()
        {
            int lsb = ReadByte();
            int msb = ReadByte();
            return (msb << 8) | lsb;
        }

        protected void WriteShort(int val)
        {
            output.WriteByte((byte)(val & 0xFF));
            output.WriteByte((byte)((val >>> 8) & 0xFF));
        }

        protected void Skip(int num)
        {
            long remaining = num;
            while (remaining > 0)
            {
                long skipped = FilterIO.Skip(input, remaining);
                remaining -= skipped;
                if (skipped == 0)
                {
                    ReadByte();
                    remaining--;
                }
            }
        }
    }

    private sealed class GIF87aValidator(Stream input, Stream output) : GIFValidator(input, output)
    {
        protected override bool ValidateScreenDescriptor()
        {
            // The sort flag and aspect ratio indicator must be 0 in GIF87a.
            bool sort = (screenFlags & 0x08) == 0x08;
            if (sort || screenAspectRatio != 0) return false;
            return base.ValidateScreenDescriptor();
        }

        // The disposal method must be 0 in GIF87a.
        protected override bool ValidateImageFlags(int imageFlags) => (imageFlags & 0x38) == 0x00 && base.ValidateImageFlags(imageFlags);
    }

    private sealed class GIF89aValidator(Stream input, Stream output) : GIFValidator(input, output)
    {
        // Whether we have a valid graphic control block to output.
        private bool hasGraphicControl;
        private int gcFlags;
        private int gcDelayTime;
        private int gcTransparentColor;
        // Whether the (render, extension) block is yet to be written.
        private bool firstBlock = true;

        private const int GRAPHIC_CONTROL_LABEL = 0xF9;
        private const int APPLICATION_LABEL = 0xFF;
        private static readonly byte[] NETSCAPE2_0_SIG = "NETSCAPE2.0"u8.ToArray();
        private static readonly byte[] ANIMEXTS1_0_SIG = "ANIMEXTS1.0"u8.ToArray();

        protected override void FilterExtensionBlock()
        {
            int label = ReadByte();
            switch (label)
            {
                case GRAPHIC_CONTROL_LABEL:
                    ReadGraphicControl();
                    break;
                case APPLICATION_LABEL:
                    FilterApplicationBlock();
                    break;
                default:
                    SkipSubBlocks();
                    break;
            }
        }

        protected override void FoundImageData(bool success)
        {
            if (success && hasGraphicControl) WriteGraphicControl();
            // Graphic control only applies to the single following render block; we must drop it when we encounter an invalid render block.
            hasGraphicControl = false;
            if (success) firstBlock = false;
        }

        /// <summary>Filters an application extension block. The only supported extension is the Loop Extension.</summary>
        private void FilterApplicationBlock()
        {
            int length = ReadByte();
            byte[] signature = ReadBytes(length);
            int remaining;
            if (signature.AsSpan().SequenceEqual(ANIMEXTS1_0_SIG) || signature.AsSpan().SequenceEqual(NETSCAPE2_0_SIG))
            {
                // Netscape 2.0 / AnimExts 1.0 extension.
                int subLength = ReadByte();
                if (subLength == 3)
                {
                    int subID = ReadByte();
                    int loopCount = ReadShort();
                    remaining = ReadByte();
                    if (remaining == 0 && subID == 0x01 && firstBlock)
                    {
                        // Valid Loop Extension, and this is the first block.
                        WriteByte(EXTENSION_INTRODUCER);
                        WriteByte(APPLICATION_LABEL);
                        WriteByte(NETSCAPE2_0_SIG.Length);
                        WriteBytes(NETSCAPE2_0_SIG);
                        WriteByte(subLength);
                        WriteByte(subID);
                        WriteShort(loopCount);
                        WriteByte(0);
                        firstBlock = false;
                    }
                }
                else remaining = subLength;
            }
            else remaining = ReadByte();
            if (remaining != 0)
            {
                Skip(remaining);
                SkipSubBlocks();
            }
        }

        private void ReadGraphicControl()
        {
            if (hasGraphicControl)
            {
                // Graphic control may only appear once per render block.
                SkipSubBlocks();
                return;
            }
            int length = ReadByte();
            if (length != 4)
            {
                Skip(length);
                SkipSubBlocks();
                return;
            }
            gcFlags = ReadByte();
            gcDelayTime = ReadShort();
            gcTransparentColor = ReadByte();
            int terminator = ReadByte();
            if (terminator != 0)
            {
                // There is more data: this should not happen. Skip the rest of the stream.
                Skip(terminator);
                SkipSubBlocks();
                return;
            }
            int disposalMethod = (gcFlags & 0x1C) >>> 2;
            if (disposalMethod >= 4) return; // Undefined disposal method.
            hasGraphicControl = true;
        }

        private void WriteGraphicControl()
        {
            WriteByte(EXTENSION_INTRODUCER);
            WriteByte(GRAPHIC_CONTROL_LABEL);
            WriteByte(4);
            WriteByte(gcFlags);
            WriteShort(gcDelayTime);
            WriteByte(gcTransparentColor);
            WriteByte(0);
            firstBlock = false;
        }
    }

    private static string L10n(string key) => NodeL10n.GetBase().GetString("GIFFilter." + key);

    private static void ThrowDataError(string? shortReason, string? reason)
    {
        string message = L10n("notGif");
        if (reason != null) message += ' ' + reason;
        if (shortReason != null) message += " - (" + shortReason + ')';
        throw new DataFilterException(shortReason!, shortReason!, message);
    }
}

/// <summary>Content filter for JPEG/JFIF (port of freenet.client.filter.JPEGFilter).</summary>
public class JPEGFilter : IContentDataFilter
{
    private readonly bool deleteComments;
    private readonly bool deleteExif;
    private const int MARKER_EOI = 0xD9; // End of image
    private const int MARKER_RST0 = 0xD0; // First reset marker
    private const int MARKER_RST7 = 0xD7; // Last reset marker

    private static bool LogMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(JPEGFilter));

    internal JPEGFilter(bool deleteComments, bool deleteExif)
    {
        this.deleteComments = deleteComments;
        this.deleteExif = deleteExif;
    }

    internal static readonly byte[] soi = [0xFF, 0xD8]; // Start of Image
    internal static readonly byte[] identifier = "JFIF\0"u8.ToArray();
    internal static readonly byte[] extensionIdentifier = "JFXX\0"u8.ToArray();

    public void ReadFilter(Stream input, Stream output, string? charset, IDictionary<string, string>? otherParams, string? schemeHostAndPort, IFilterCallback? cb)
    {
        ReadFilter(input, output, charset, otherParams, cb, deleteComments, deleteExif);
        output.Flush();
    }

    public void ReadFilter(Stream input, Stream output, string? charset, IDictionary<string, string>? otherParams, IFilterCallback? cb, bool deleteComments, bool deleteExif)
    {
        var cis = new CountedInputStream(input);
        var dis = new DataInputStream(cis, true);
        AssertHeader(dis, soi);
        output.Write(soi);
        var baos = new MemoryStream();
        var dos = new DataOutputStream(baos, true);
        // Check the chunks.
        bool finished = false;
        int forceMarkerType = -1;
        while (!finished)
        {
            baos.SetLength(0);
            int markerType;
            if (forceMarkerType != -1)
            {
                markerType = forceMarkerType;
                forceMarkerType = -1;
            }
            else
            {
                int markerStart = dis.ReadOne();
                if (markerStart == -1) break; // No more chunks to scan.
                if (markerStart != 0xFF)
                    ThrowError("Invalid marker", "The file includes an invalid marker start " + markerStart.ToString("x") + " and cannot be parsed further.");
                baos.WriteByte(0xFF);
                markerType = dis.ReadUnsignedByte();
                baos.WriteByte((byte)markerType);
            }
            long countAtStart = cis.Count(); // After marker but before type
            int blockLength;
            if (markerType == MARKER_EOI || (markerType >= MARKER_RST0 && markerType <= MARKER_RST7)) blockLength = 0;
            else
            {
                blockLength = dis.ReadUnsignedShort();
                dos.WriteShort(blockLength);
            }
            if (markerType == 0xDA)
            {
                // Start of scan marker. Copy marker.
                if (blockLength < 2) ThrowError("Invalid frame length", "The file includes an invalid frame (length " + blockLength + ").");
                byte[] buf = new byte[blockLength - 2];
                dis.ReadFully(buf);
                dos.Write(buf);
                baos.WriteTo(output); // will continue; at end
                // Now copy the scan itself
                int prevChar = -1;
                while (true)
                {
                    int x = dis.ReadOne();
                    if (prevChar != -1) output.WriteByte((byte)prevChar);
                    if (x == -1) break; // Termination inside a scan; valid I suppose
                    if (prevChar == 0xFF && x != 0 && !(x >= MARKER_RST0 && x <= MARKER_RST7))
                    {
                        // reset markers can occur in the scan
                        forceMarkerType = x;
                        output.WriteByte((byte)x);
                        break; // End of scan, new marker
                    }
                    prevChar = x;
                }
                continue; // Avoid writing the header twice
            }
            if (markerType == 0xE0)
            {
                // APP0
                string type = ReadNullTerminatedAsciiString(dis);
                WriteNullTerminatedString(baos, type);
                if (type == "JFIF")
                {
                    // File header
                    int majorVersion = dis.ReadUnsignedByte();
                    if (majorVersion != 1) ThrowError("Invalid header", "Unrecognized major version " + majorVersion + ".");
                    dos.Write(majorVersion);
                    int minorVersion = dis.ReadUnsignedByte();
                    if (minorVersion > 2) ThrowError("Invalid header", "Unrecognized version 1." + minorVersion + ".");
                    dos.Write(minorVersion);
                    int units = dis.ReadUnsignedByte();
                    if (units > 2) ThrowError("Invalid header", "Unrecognized units type " + units + ".");
                    dos.Write(units);
                    dos.WriteShort(dis.ReadShort()); // Copy Xdensity
                    dos.WriteShort(dis.ReadShort()); // Copy Ydensity
                    int thumbX = dis.ReadUnsignedByte();
                    dos.WriteByte(thumbX);
                    int thumbY = dis.ReadUnsignedByte();
                    dos.WriteByte(thumbY);
                    int thumbLen = thumbX * thumbY * 3;
                    byte[] buf = new byte[thumbLen];
                    dis.ReadFully(buf);
                    dos.Write(buf);
                }
                else if (type == "JFXX")
                {
                    // JFIF extension marker
                    int extensionCode = dis.ReadUnsignedByte();
                    if (extensionCode == 0x10 || extensionCode == 0x11 || extensionCode == 0x13)
                    {
                        // Alternate thumbnail, perfectly valid
                        dos.Write(extensionCode);
                        SkipRest(blockLength, countAtStart, cis, dis, dos, "thumbnail frame");
                    }
                    else ThrowError("Unknown JFXX extension " + extensionCode, "The file contains an unknown JFXX extension.");
                }
                else
                {
                    // Application-specific extension
                    SkipRest(blockLength, countAtStart, cis, dis, dos, "application-specific frame");
                    continue; // Don't write the frame.
                }
            }
            else if (markerType == 0xE1)
            {
                // EXIF
                if (deleteExif)
                {
                    SkipBytes(dis, blockLength - 2);
                    continue; // Don't write the frame
                }
                SkipRest(blockLength, countAtStart, cis, dis, dos, "EXIF frame");
            }
            else if (markerType == 0xFE)
            {
                // Comment
                if (deleteComments)
                {
                    SkipBytes(dis, blockLength - 2);
                    continue; // Don't write the frame
                }
                SkipRest(blockLength, countAtStart, cis, dis, dos, "comment");
            }
            else if (markerType == 0xD9)
            {
                // End of image
                finished = true;
            }
            else
            {
                bool valid = markerType switch
                {
                    // descriptions from http://svn.xiph.org/experimental/giles/jpegdump.c (GPL)
                    // start of frame; extended sequential, huffman; progressive, huffman; lossless, huffman;
                    // differential sequential/progressive/lossless, huffman (0xc8 is excluded: "reserved for JPEG extension");
                    // extended sequential, arithmetic; progressive, arithmetic; lossless, arithmetic;
                    // differential sequential/lossless, arithmetic; define huffman tables; define arithmetic-coding conditioning
                    0xc0 or 0xc1 or 0xc2 or 0xc3 or 0xc5 or 0xc6 or 0xc7 or 0xc9 or 0xca or 0xcb or 0xcd or 0xcf or 0xc4 or 0xcc => true,
                    // Restart markers
                    >= 0xd0 and <= 0xd7 => true,
                    // Delimiters: SOI, EOI, SOS, DQT, DNL, DRI, DHP, EXP
                    >= 0xd8 and <= 0xdf => true,
                    // APP0 - APP15, extension sections, reserved sections and JPEG2000 are deleted.
                    _ => false,
                };
                if (valid)
                {
                    // Essential, non-terminal, but unparsed frames.
                    if (blockLength < 2) ThrowError("Invalid frame length", "The file includes an invalid frame (length " + blockLength + ").");
                    byte[] buf = new byte[blockLength - 2];
                    dis.ReadFully(buf);
                    dos.Write(buf);
                }
                else
                {
                    // APP markers can be safely deleted; so can unknown frames.
                    SkipBytes(dis, blockLength - 2);
                    continue;
                }
            }
            if (cis.Count() != countAtStart + blockLength)
                ThrowError("Invalid frame", "The length of the frame is incorrect (read " + (cis.Count() - countAtStart) + " bytes, frame length " + blockLength + " for type " + markerType.ToString("x") + ").");
            // Write frame
            baos.WriteTo(output);
        }
    }

    private static string L10n(string key) => NodeL10n.GetBase().GetString("JPEGFilter." + key);

    private static void WriteNullTerminatedString(MemoryStream baos, string type)
    {
        byte[] data = Encoding.Latin1.GetBytes(type); // ascii, near enough
        baos.Write(data);
        baos.WriteByte(0);
    }

    private static string ReadNullTerminatedAsciiString(DataInputStream dis)
    {
        var sb = new StringBuilder();
        while (true)
        {
            int x = dis.ReadOne();
            if (x == -1) ThrowError("Invalid extension frame", "Could not read an extension frame name.");
            if (x == 0) break;
            char c = (char)x; // ASCII
            if (x > 128 || (c < 32 && c != 10 && c != 13)) ThrowError("Invalid extension frame name", "Non-ASCII character in extension frame name");
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static void SkipRest(int blockLength, long countAtStart, CountedInputStream cis, DataInputStream dis, DataOutputStream dos, string thing)
    {
        // Skip the rest of the data
        int skip = (int)(blockLength - (cis.Count() - countAtStart));
        if (skip < 0) ThrowError("Invalid " + thing, "The file includes an invalid " + thing + '.');
        if (skip == 0) return;
        byte[] buf = new byte[skip];
        dis.ReadFully(buf);
        dos.Write(buf);
    }

    private static void SkipBytes(DataInputStream dis, int skip)
    {
        int skipped = 0;
        while (skipped < skip)
        {
            byte[] buf = new byte[Math.Min(4096, skip - skipped)];
            dis.ReadFully(buf);
            skipped += buf.Length;
        }
    }

    private static void AssertHeader(DataInputStream dis, byte[] expected)
    {
        byte[] read = new byte[expected.Length];
        dis.ReadFully(read);
        if (!read.AsSpan().SequenceEqual(expected)) ThrowError("Invalid header", "The file does not start with a valid JPEG (JFIF) header.");
    }

    private static void ThrowError(string? shortReason, string? reason)
    {
        string message = L10n("notJpeg");
        if (reason != null) message += ' ' + reason;
        if (shortReason != null) message += " - " + shortReason;
        var e = new DataFilterException(shortReason!, shortReason!, message);
        if (LogMINOR) Logger.Normal(typeof(JPEGFilter), "Throwing " + e.Message, e);
        throw e;
    }
}

/// <summary>Content filter for PNGs (port of freenet.client.filter.PNGFilter). Drops unknown and (optionally) text/time chunks.</summary>
public class PNGFilter : IContentDataFilter
{
    private readonly bool deleteText;
    private readonly bool deleteTimestamp;
    private readonly bool checkCRCs;
    internal static readonly byte[] pngHeader = [137, 80, 78, 71, 13, 10, 26, 10];

    internal static readonly string[] HARMLESS_CHUNK_TYPES_BEFORE_PLTE =
    [
        "cHRM", "iCCP", // FIXME Embedded ICC profile: could this conceivably cause a web lookup?
        "sBIT", "gAMA", "cLLI", "sRGB",
    ];

    internal static readonly string[] HARMLESS_CHUNK_TYPES_OTHER_ORDER = ["pHYs", "sPLT", "tRNS", "bKGD", "hIST", "acTL", "fcTL", "fdAT"];

    internal PNGFilter(bool deleteText, bool deleteTimestamp, bool checkCRCs)
    {
        this.deleteText = deleteText;
        this.deleteTimestamp = deleteTimestamp;
        this.checkCRCs = checkCRCs;
    }

    public void ReadFilter(Stream input, Stream output, string? charset, IDictionary<string, string>? otherParams, string? schemeHostAndPort, IFilterCallback? cb)
    {
        ReadFilter(input, output, charset, otherParams, cb, deleteText, deleteTimestamp, checkCRCs);
        output.Flush();
    }

    public void ReadFilter(Stream input, Stream output, string? charset, IDictionary<string, string>? otherParams, IFilterCallback? cb, bool deleteText, bool deleteTimestamp, bool checkCRCs)
    {
        bool hasSeenIHDR = false;
        bool hasSeenIEND = false;
        bool hasSeenIDAT = false;
        bool hasSeenPLTE = false;
        bool hasSeenCICP = false;
        bool hasSeenMDCV = false;
        try
        {
            var dis = new DataInputStream(input, true);
            byte[] headerCheck = new byte[pngHeader.Length];
            dis.ReadFully(headerCheck);
            if (!headerCheck.AsSpan().SequenceEqual(pngHeader))
            {
                string message = L10n("invalidHeader");
                string title = L10n("invalidHeaderTitle");
                throw new DataFilterException(title, title, message);
            }
            var baos = new MemoryStream();
            output.Write(pngHeader);
            string lastChunkType = "";
            while (!hasSeenIEND)
            {
                bool skip = false;
                baos.SetLength(0);
                byte[] lengthBytes = new byte[4];
                try
                {
                    dis.ReadFully(lengthBytes);
                }
                catch (EOFException)
                {
                    break;
                }
                int length = (lengthBytes[0] << 24) + (lengthBytes[1] << 16) + (lengthBytes[2] << 8) + lengthBytes[3];
                baos.Write(lengthBytes);
                dis.ReadFully(lengthBytes);
                var sb = new StringBuilder();
                byte[] chunkTypeBytes = new byte[4];
                for (int i = 0; i < 4; i++)
                {
                    char val = (char)(sbyte)lengthBytes[i];
                    // fred accepts 'A'..'c' and 'a'..'z' (sic)
                    if ((val >= 65 && val <= 99) || (val >= 97 && val <= 122))
                    {
                        chunkTypeBytes[i] = lengthBytes[i];
                        sb.Append(val);
                    }
                    else
                    {
                        string chunkName = HexUtil.BytesToHex(lengthBytes, 0, 4);
                        ThrowError("Unknown Chunk", "The name of the chunk is invalid! (" + chunkName + ")");
                    }
                }
                string chunkTypeString = sb.ToString();
                baos.Write(chunkTypeBytes);
                byte[] chunkData;
                try
                {
                    chunkData = new byte[length];
                }
                catch (OverflowException)
                {
                    ThrowError("NegativeArraySizeException while filtering", "NegativeArraySizeException while filtering");
                    throw;
                }
                if (length > 0)
                {
                    dis.ReadFully(chunkData, 0, length);
                    baos.Write(chunkData);
                }
                byte[] crcLengthBytes = new byte[4];
                dis.ReadFully(crcLengthBytes);
                baos.Write(crcLengthBytes);
                if (checkCRCs)
                {
                    long readCRC = ((crcLengthBytes[0] << 24) + (crcLengthBytes[1] << 16) + (crcLengthBytes[2] << 8) + crcLengthBytes[3]) & 0x00000000ffffffffL;
                    var crc = new CRC32();
                    crc.Update(chunkTypeBytes, 0, 4);
                    if (length > 0) crc.Update(chunkData, 0, chunkData.Length);
                    long computedCRC = crc.GetValue();
                    if (readCRC != computedCRC) skip = true;
                }
                bool validChunkType = false;
                if (!skip && chunkTypeString == "IHDR")
                {
                    // http://www.w3.org/TR/PNG/#11IHDR
                    if (hasSeenIHDR) ThrowError("Duplicate IHDR", "Two IHDR chunks detected!!");
                    if (length != 13) ThrowError("IHDR length!= 13", "The length of the IHDR file is not 13");
                    long width = (chunkData[0] << 24) + (chunkData[1] << 16) + (chunkData[2] << 8) + chunkData[3];
                    long height = (chunkData[4] << 24) + (chunkData[5] << 16) + (chunkData[6] << 8) + chunkData[7];
                    if (width < 1 || height < 1) ThrowError("Width or Height is invalid", "Width or Height is invalid (<1)");
                    int bitDepth = (sbyte)chunkData[8];
                    int colourType = (sbyte)chunkData[9];
                    ThrowOnInvalidColour(bitDepth, colourType);
                    int compressionMethod = (sbyte)chunkData[10];
                    if (compressionMethod != 0) ThrowError("Invalid CompressionMethod", "Invalid CompressionMethod! " + compressionMethod);
                    int filterMethod = (sbyte)chunkData[11];
                    if (filterMethod != 0) ThrowError("Invalid FilterMethod", "Invalid FilterMethod! " + filterMethod);
                    int interlaceMethod = (sbyte)chunkData[12];
                    if (interlaceMethod < 0 || interlaceMethod > 1) ThrowError("Invalid InterlaceMethod", "Invalid InterlaceMethod! " + interlaceMethod);
                    hasSeenIHDR = true;
                    validChunkType = true;
                }
                if (!hasSeenIHDR) ThrowError("No IHDR chunk!", "No IHDR chunk!");
                if (!skip && chunkTypeString == "IEND")
                {
                    if (hasSeenIEND) ThrowError("Two IEND chunks detected!!", "Two IEND chunks detected!!");
                    hasSeenIEND = true;
                    validChunkType = true;
                }
                if (!skip && chunkTypeString.Equals("PLTE", StringComparison.OrdinalIgnoreCase))
                {
                    if (hasSeenIDAT) ThrowError("PLTE must be before IDAT", "PLTE must be before IDAT");
                    if (hasSeenMDCV && !hasSeenCICP) ThrowError("mDCV requires cICP", "mDCV requires cICP");
                    validChunkType = true;
                    hasSeenPLTE = true;
                }
                if (!skip && chunkTypeString.Equals("IDAT", StringComparison.OrdinalIgnoreCase))
                {
                    if (hasSeenIDAT && !lastChunkType.Equals("IDAT", StringComparison.OrdinalIgnoreCase))
                        ThrowError("Multiple IDAT chunks must be consecutive!", "Multiple IDAT chunks must be consecutive!");
                    if (hasSeenMDCV && !hasSeenCICP) ThrowError("mDCV requires cICP", "mDCV requires cICP");
                    hasSeenIDAT = true;
                    validChunkType = true;
                }
                if (!skip && chunkTypeString == "cICP")
                {
                    if (length != 4) ThrowError("cICP chunks invalid!", "cICP chunks must be 4 bytes long!");
                    if (chunkData[2] != 0) ThrowError("cICP chunks invalid!", "Unsupported color model other than RGB is specified in PNG!");
                    validChunkType = !(hasSeenPLTE || hasSeenIDAT);
                    hasSeenCICP = true;
                }
                if (!skip && chunkTypeString == "mDCV")
                {
                    validChunkType = !(hasSeenPLTE || hasSeenIDAT);
                    hasSeenMDCV = true;
                }
                if (!validChunkType)
                {
                    foreach (string t in HARMLESS_CHUNK_TYPES_BEFORE_PLTE)
                    {
                        if (t == chunkTypeString)
                        {
                            if (!hasSeenPLTE && !hasSeenIDAT)
                            {
                                validChunkType = true;
                                break;
                            }
                            ThrowError("The chunk appeared in an unexpected order!", "The chunk \"" + chunkTypeString + "\" appeared in an unexpected order!");
                        }
                    }
                }
                if (!validChunkType)
                {
                    foreach (string t in HARMLESS_CHUNK_TYPES_OTHER_ORDER)
                    {
                        if (t == chunkTypeString)
                        {
                            validChunkType = true;
                            break;
                        }
                    }
                }
                if (chunkTypeString.Equals("text", StringComparison.OrdinalIgnoreCase) || chunkTypeString.Equals("itxt", StringComparison.OrdinalIgnoreCase)
                    || chunkTypeString.Equals("ztxt", StringComparison.OrdinalIgnoreCase))
                {
                    if (deleteText) skip = true;
                    else validChunkType = true;
                }
                else if (deleteTimestamp && chunkTypeString.Equals("time", StringComparison.OrdinalIgnoreCase))
                {
                    skip = true;
                }
                if (!validChunkType) skip = true; // Skipping unknown chunk type
                else if (!skip) baos.WriteTo(output);
                lastChunkType = chunkTypeString;
            }
            if (!hasSeenIEND) ThrowError("Missing IEND", "Missing IEND");
            if (!hasSeenIHDR) ThrowError("Missing IHDR", "Missing IHDR");
            // Strip everything after IEND.
        }
        catch (IndexOutOfRangeException)
        {
            ThrowError("ArrayIndexOutOfBoundsException while filtering", "ArrayIndexOutOfBoundsException while filtering");
        }
        catch (EOFException)
        {
            if (hasSeenIEND && hasSeenIHDR) return;
            ThrowError("EOF Exception while filtering", "EOF Exception while filtering");
        }
    }

    private static void ThrowOnInvalidColour(int bitDepth, int colourType)
    {
        bool ok = bitDepth switch
        {
            1 or 2 or 4 => colourType == 0 || colourType == 3,
            16 => colourType != 3 && (colourType == 0 || colourType == 2 || colourType == 4 || colourType == 6),
            8 => colourType == 0 || colourType == 2 || colourType == 3 || colourType == 4 || colourType == 6,
            _ => false,
        };
        if (!ok) ThrowError("Invalid colourType/bitDepth combination!", "Invalid colourType/bitDepth combination! (" + colourType + '|' + bitDepth + ')');
    }

    private static string L10n(string key) => NodeL10n.GetBase().GetString("PNGFilter." + key);

    private static void ThrowError(string? shortReason, string? reason)
    {
        string message = "Invalid PNG";
        if (reason != null) message += ' ' + reason;
        if (shortReason != null) message += " - " + shortReason;
        var e = new DataFilterException(shortReason!, shortReason!, message);
        Logger.Normal(typeof(PNGFilter), "Throwing " + e.Message, e);
        throw e;
    }
}

/// <summary>Content filter for MP3s (port of freenet.client.filter.MP3Filter). Keeps only MPEG audio frames.</summary>
public class MP3Filter : IContentDataFilter
{
    // Bitrate indices: [version][layer][bitrateIndex]
    internal static readonly short[][][] bitRateIndices =
    [
        // MPEG 2.5
        [
            [],
            [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160],
            [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160],
            [0, 32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256],
        ],
        // Reserved
        [],
        // MPEG 2.0
        [
            [],
            [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160],
            [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160],
            [0, 32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256],
        ],
        // MPEG 1.0
        [
            [],
            [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320],
            [0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384],
            [0, 32, 64, 96, 128, 160, 192, 224, 256, 288, 320, 352, 384, 416, 448],
        ],
    ];

    internal static readonly int[][] sampleRateIndices = [[11025, 12000, 8000], [], [22050, 24000, 16000], [44100, 48000, 32000]];

    internal static readonly int[][] samplesPerFrame = [[0, 576, 1152, 384], [], [0, 576, 1152, 384], [0, 1152, 1152, 384]];

    internal static readonly int[] bitsPerSlot = [0, 8, 8, 32];

    public void ReadFilter(Stream input, Stream output, string? charset, IDictionary<string, string>? otherParams, string? schemeHostAndPort, IFilterCallback? cb) => Filter(input, output);

    public void Filter(Stream input, Stream output)
    {
        var @in = new DataInputStream(input, true);
        var @out = new DataOutputStream(output, true);
        bool foundStream;
        int totalFrames = 0;
        int totalCRCs = 0;
        int foundFrames = 0;
        int maxFoundFrames = 0;
        long countLostSyncBytes = 0;
        int countFreeBitrate = 0;
        try
        {
            int frameHeader = @in.ReadInt();
            foundStream = (frameHeader & 0xffe00000) == 0xffe00000;
            while (true)
            {
                if (foundStream && (frameHeader & 0xffe00000) == 0xffe00000)
                {
                    int version = (frameHeader & 0x00180000) >>> 19; // 2 bits
                    if (version == 1)
                    {
                        foundStream = false;
                        continue; // Not valid
                    }
                    int layer = (frameHeader & 0x00060000) >>> 17; // 2 bits
                    if (layer == 0)
                    {
                        foundStream = false;
                        continue; // Not valid
                    }
                    bool hasCRC = ((frameHeader & 0x00010000) >>> 16) != 1; // 1 bit, but inverted
                    int bitrateIndex = (frameHeader & 0x0000f000) >>> 12; // 4 bits
                    if (bitrateIndex == 0)
                    {
                        foundStream = false;
                        countFreeBitrate++;
                        continue; // Not valid
                    }
                    if (bitrateIndex == 15)
                    {
                        foundStream = false;
                        continue; // Not valid
                    }
                    int samplerateIndex = (frameHeader & 0x00000c00) >>> 10; // 2 bits
                    if (samplerateIndex == 3)
                    {
                        foundStream = false;
                        continue; // Not valid
                    }
                    bool paddingBit = ((frameHeader & 0x00000200) >>> 9) == 1;
                    int emphasis = frameHeader & 0x00000003;
                    if (emphasis == 2)
                    {
                        foundStream = false;
                        continue; // Not valid
                    }
                    int bitrate = bitRateIndices[version][layer][bitrateIndex] * 1000;
                    int samplerate = sampleRateIndices[version][samplerateIndex];
                    int samples = samplesPerFrame[version][layer];
                    int granularity = bitsPerSlot[layer];
                    int frameLength = samples / granularity * bitrate / samplerate;
                    frameLength += paddingBit ? 1 : 0;
                    frameLength *= granularity / 8;
                    short crc = 0;
                    if (hasCRC)
                    {
                        totalCRCs++;
                        crc = @in.ReadShort();
                    }
                    byte[] frame = new byte[frameLength - 4];
                    @in.ReadFully(frame);
                    @out.WriteInt(frameHeader);
                    if (hasCRC) @out.WriteShort(crc);
                    @out.Write(frame);
                    totalFrames++;
                    foundFrames++;
                    countLostSyncBytes = 0;
                    frameHeader = @in.ReadInt();
                }
                else if (!foundStream && (frameHeader & 0xffffff00) == 0x49443300)
                {
                    // ID3v2 tag
                    FilterIO.Skip(@in, 2);
                    byte[] encodedSize = new byte[4];
                    @in.ReadFully(encodedSize);
                    int size = 0;
                    size |= (encodedSize[0] & 0x7F) << 21;
                    size |= (encodedSize[1] & 0x7F) << 14;
                    size |= (encodedSize[2] & 0x7F) << 7;
                    size |= encodedSize[3] & 0x7F;
                    FilterIO.Skip(@in, size);
                    frameHeader = @in.ReadInt();
                    foundStream = (frameHeader & 0xffe00000) == 0xffe00000;
                }
                else if (!foundStream && (frameHeader & 0xffffff00) == 0x54414700)
                {
                    // ID3v1 TAG
                    FilterIO.Skip(@in, 124);
                    frameHeader = @in.ReadInt();
                    foundStream = (frameHeader & 0xffe00000) == 0xffe00000;
                }
                else
                {
                    if (foundFrames > maxFoundFrames) maxFoundFrames = foundFrames;
                    foundFrames = 0;
                    frameHeader <<= 8;
                    frameHeader |= @in.ReadUnsignedByte();
                    if ((frameHeader & 0xffe00000) == 0xffe00000) foundStream = true;
                    else countLostSyncBytes++;
                }
            }
        }
        catch (EOFException)
        {
            if (totalFrames == 0 || maxFoundFrames < 10)
            {
                if (countFreeBitrate > 100)
                    throw new DataFilterException(L10n("freeBitrateNotSupported"), L10n("freeBitrateNotSupported"), L10n("freeBitrateNotSupportedExplanation"));
                if (totalFrames == 0) throw new DataFilterException(L10n("bogusMP3NoFrames"), L10n("bogusMP3NoFrames"), L10n("bogusMP3NoFramesExplanation"));
            }
            @out.Flush();
            Logger.Normal(this, totalFrames + " frames, of which " + totalCRCs + " had a CRC");
        }
    }

    private static string L10n(string key) => NodeL10n.GetBase().GetString("MP3Filter." + key);
}

/// <summary>Checks the header of a VP8 frame (port of freenet.client.filter.VP8PacketFilter).</summary>
public class VP8PacketFilter(bool isWebp)
{
    /// <exception cref="DataFilterException"/>
    public void Parse(byte[] buf, int size)
    {
        int[] header = new int[6];
        for (int i = 0; i < 6; i++)
        {
            if (i >= buf.Length) throw new EOFException();
            header[i] = buf[i];
        }
        int tmp = header[0] | (header[1] << 8) | (header[2] << 16);
        bool isKeyframe = (tmp & 1) == 0;
        if (!isKeyframe && isWebp) throw new DataFilterException("VP8 decode error", "VP8 decode error", "Not a keyframe in WebP image");
        if ((tmp & 0x8) != 0) throw new DataFilterException("VP8 decode error", "VP8 decode error", "VP8 frame version is unsupported"); // is_experimental bit is unsupported
        if ((tmp & 0x10) == 0 && isWebp) throw new DataFilterException("VP8 decode error", "VP8 decode error", "WebP frame contains an image without is_shown flag");
        int sizeInHeader = (tmp >> 5) & 0x7ffff;
        if (size <= sizeInHeader + (isKeyframe ? 10 : 3)) throw new DataFilterException("VP8 decode error", "VP8 decode error", "VP8 frame size is invalid");
        if (isKeyframe && (header[3] != 0x9d || header[4] != 0x01 || header[5] != 0x2a))
            throw new DataFilterException("VP8 decode error", "VP8 decode error", "VP8 frame sync code is invalid");
    }
}

/// <summary>A base class for RIFF-based container filters (port of freenet.client.filter.RIFFFilter).</summary>
public abstract class RIFFFilter : IContentDataFilter
{
    private static readonly byte[] magicNumber = "RIFF"u8.ToArray();

    public void ReadFilter(Stream input, Stream output, string? charset, IDictionary<string, string>? otherParams, string? schemeHostAndPort, IFilterCallback? cb)
    {
        var @in = new DataInputStream(input, true);
        var @out = new DataOutputStream(output, true);
        foreach (byte magicCharacter in magicNumber)
            if (magicCharacter != @in.ReadByte()) throw new DataFilterException(L10n("invalidTitle"), L10n("invalidTitle"), L10n("invalidStream"));
        int fileSize = ReadLittleEndianInt(@in);
        foreach (byte magicCharacter in GetChunkMagicNumber())
            if (magicCharacter != @in.ReadByte()) throw new DataFilterException(L10n("invalidTitle"), L10n("invalidTitle"), L10n("invalidStream"));
        @out.Write(magicNumber);
        if (fileSize < 0) throw new DataFilterException(L10n("invalidTitle"), L10n("invalidTitle"), L10n("data2GB"));
        if (fileSize < 12) throw new DataFilterException(L10n("invalidTitle"), L10n("invalidTitle"), NodeL10n.GetBase().GetString("ContentFilter.EOFMessage"));
        WriteLittleEndianInt(@out, fileSize);
        @out.Write(GetChunkMagicNumber());
        object context = CreateContext();
        int remainingSize = fileSize - 4;
        try
        {
            do
            {
                byte[] fccType = new byte[4];
                @in.ReadFully(fccType);
                int ckSize = ReadLittleEndianInt(@in);
                if (ckSize < 0 || remainingSize < ckSize + 8 + (ckSize & 1))
                    throw new DataFilterException(L10n("invalidTitle"), L10n("invalidTitle"), L10n("dataTooBig"));
                remainingSize -= ckSize + 8 + (ckSize & 1);
                ReadFilterChunk(fccType, ckSize, context, @in, @out, charset, otherParams, schemeHostAndPort, cb);
            } while (remainingSize != 0);
        }
        catch (EOFException)
        {
            throw new DataFilterException(L10n("invalidTitle"), L10n("invalidTitle"), NodeL10n.GetBase().GetString("ContentFilter.EOFMessage"));
        }
        if (input.ReadByte() != -1) throw new DataFilterException(L10n("invalidTitle"), L10n("invalidTitle"), NodeL10n.GetBase().GetString("ContentFilter.EOFMessage"));
        if (remainingSize != 0) throw new DataFilterException(L10n("invalidTitle"), L10n("invalidTitle"), NodeL10n.GetBase().GetString("ContentFilter.EOFMessage"));
        EOFCheck(context);
    }

    protected abstract byte[] GetChunkMagicNumber();

    protected abstract object CreateContext();

    protected abstract void ReadFilterChunk(byte[] ID, int size, object context, DataInputStream input, DataOutputStream output, string? charset, IDictionary<string, string>? otherParams, string? schemeHostAndPort, IFilterCallback? cb);

    protected abstract void EOFCheck(object context);

    private static string L10n(string key) => NodeL10n.GetBase().GetString("RIFFFilter." + key);

    protected void PassthroughBytes(DataInputStream @in, DataOutputStream @out, int size)
    {
        if (size < 0)
        {
            Logger.Warning(this, "RIFF block size " + size + " is less than 0");
            throw new DataFilterException(L10n("invalidTitle"), L10n("invalidTitle"), L10n("dataTooBig"));
        }
        int remaining = size;
        byte[] buf = new byte[Math.Min(remaining, 1024 * 1024)];
        while (remaining > 0)
        {
            int section = Math.Min(remaining, 1024 * 1024);
            @in.ReadFully(buf, 0, section);
            @out.Write(buf, 0, section);
            remaining -= section;
        }
    }

    protected void WriteJunkChunk(DataInputStream @in, DataOutputStream @out, int size)
    {
        size += size % 2; // Add a padding if necessary
        if (FilterIO.Skip(@in, size) < size) throw new EOFException();
        if (size < 0)
        {
            Logger.Warning(this, "RIFF block size " + size + " is less than 0");
            throw new DataFilterException(L10n("invalidTitle"), L10n("invalidTitle"), L10n("dataTooBig"));
        }
        int remaining = size;
        byte[] zeros = new byte[1024 * 1024];
        @out.Write("JUNK"u8.ToArray());
        WriteLittleEndianInt(@out, size);
        while (remaining > 0)
        {
            int section = Math.Min(remaining, 1024 * 1024);
            @out.Write(zeros, 0, section);
            remaining -= section;
        }
    }

    protected static int ReadLittleEndianInt(DataInputStream stream) => FilterIO.ReverseBytes(stream.ReadInt());

    protected static void WriteLittleEndianInt(DataOutputStream stream, int a) => stream.WriteInt(FilterIO.ReverseBytes(a));
}

/// <summary>Filter for WAV files (port of freenet.client.filter.WAVFilter).</summary>
public class WAVFilter : RIFFFilter
{
    private const int WAVE_FORMAT_PCM = 1;
    private const int WAVE_FORMAT_IEEE_FLOAT = 3;
    private const int WAVE_FORMAT_ALAW = 6;
    private const int WAVE_FORMAT_MULAW = 7;
    private const int FMT_SIZE_BASIC = 16;
    private const int FMT_SIZE_cbSize = 18;
    private const int FMT_SIZE_cbSize_extension = 40;

    protected override byte[] GetChunkMagicNumber() => "WAVE"u8.ToArray();

    private sealed class WAVFilterContext
    {
        internal bool hasfmt;
        internal bool hasdata;
        internal int nSamplesPerSec;
        internal int nChannels;
        internal int nBlockAlign;
        internal int wBitsPerSample;
        internal int format;
    }

    protected override object CreateContext() => new WAVFilterContext();

    private static bool Is(byte[] id, string s) => id[0] == s[0] && id[1] == s[1] && id[2] == s[2] && id[3] == s[3];

    protected override void ReadFilterChunk(byte[] ID, int size, object context, DataInputStream input, DataOutputStream output, string? charset, IDictionary<string, string>? otherParams, string? schemeHostAndPort, IFilterCallback? cb)
    {
        var ctx = (WAVFilterContext)context;
        if (Is(ID, "fmt "))
        {
            if (ctx.hasfmt) throw new DataFilterException(L10n("invalidTitle"), L10n("invalidTitle"), "Unexpected fmt chunk was encountered");
            if (size != FMT_SIZE_BASIC && size != FMT_SIZE_cbSize && size != FMT_SIZE_cbSize_extension)
                throw new DataFilterException(L10n("invalidTitle"), L10n("invalidTitle"), "fmt chunk size is invalid");
            ctx.format = FilterIO.ReverseBytes(input.ReadShort());
            if (ctx.format != WAVE_FORMAT_PCM && ctx.format != WAVE_FORMAT_IEEE_FLOAT && ctx.format != WAVE_FORMAT_ALAW && ctx.format != WAVE_FORMAT_MULAW)
                throw new DataFilterException(L10n("invalidTitle"), L10n("invalidTitle"), "WAV file uses a not yet supported format");
            ctx.nChannels = FilterIO.ReverseBytes(input.ReadShort());
            output.Write(ID);
            WriteLittleEndianInt(output, size);
            output.WriteInt((FilterIO.ReverseBytes((short)ctx.format) << 16) | FilterIO.ReverseBytes((short)ctx.nChannels));
            ctx.nSamplesPerSec = ReadLittleEndianInt(input);
            WriteLittleEndianInt(output, ctx.nSamplesPerSec);
            int nAvgBytesPerSec = ReadLittleEndianInt(input);
            WriteLittleEndianInt(output, nAvgBytesPerSec);
            ctx.nBlockAlign = FilterIO.ReverseBytes(input.ReadShort());
            ctx.wBitsPerSample = FilterIO.ReverseBytes(input.ReadShort());
            output.WriteInt((FilterIO.ReverseBytes((short)ctx.nBlockAlign) << 16) | FilterIO.ReverseBytes((short)ctx.wBitsPerSample));
            ctx.hasfmt = true;
            if (size > FMT_SIZE_BASIC)
            {
                short cbSize = FilterIO.ReverseBytes(input.ReadShort());
                if (cbSize + FMT_SIZE_cbSize != size) throw new DataFilterException(L10n("invalidTitle"), L10n("invalidTitle"), "fmt chunk size is invalid");
                output.WriteShort(FilterIO.ReverseBytes(cbSize));
            }
            if (size > FMT_SIZE_cbSize) PassthroughBytes(input, output, FMT_SIZE_cbSize_extension - FMT_SIZE_cbSize);
            if ((ctx.format == WAVE_FORMAT_ALAW || ctx.format == WAVE_FORMAT_MULAW) && ctx.wBitsPerSample != 8)
                throw new DataFilterException(L10n("invalidTitle"), L10n("invalidTitle"), "Unexpected bits per sample value");
            return;
        }
        if (!ctx.hasfmt) throw new DataFilterException(L10n("invalidTitle"), L10n("invalidTitle"), "Unexpected header chunk was encountered, instead of fmt chunk");
        if (Is(ID, "data"))
        {
            output.Write(ID);
            WriteLittleEndianInt(output, size);
            PassthroughBytes(input, output, size);
            if ((size & 1) != 0) output.WriteByte(input.ReadByte()); // Add padding if necessary
            ctx.hasdata = true;
        }
        else if (Is(ID, "fact"))
        {
            if (size != 4) WriteJunkChunk(input, output, size);
            else
            {
                output.Write(ID);
                WriteLittleEndianInt(output, size);
                PassthroughBytes(input, output, size);
            }
        }
        else WriteJunkChunk(input, output, size);
    }

    protected override void EOFCheck(object context)
    {
        var ctx = (WAVFilterContext)context;
        if (!ctx.hasfmt || !ctx.hasdata) throw new DataFilterException(L10n("invalidTitle"), L10n("invalidTitle"), "WAV file is missing fmt chunk or data chunk");
    }

    private static string L10n(string key) => NodeL10n.GetBase().GetString("WAVFilter." + key);
}

/// <summary>Filter for WebP images (port of freenet.client.filter.WebPFilter).</summary>
public class WebPFilter : RIFFFilter
{
    private const int ANIMATION_FLAG = 0x00000002;
    private const int XMP_FLAG = 0x00000004;
    private const int EXIF_FLAG = 0x00000008;
    private const int ALPHA_FLAG = 0x00000010;
    private const int ICCP_FLAG = 0x00000020;
    private const int ALL_VALID_FLAGS = 0x0000003e;

    protected override byte[] GetChunkMagicNumber() => "WEBP"u8.ToArray();

    private sealed class WebPFilterContext
    {
        internal int VP8XFlags;
        internal bool hasVP8X;
        internal bool hasANIM;
        internal bool hasANMF;
        internal bool hasALPH;
        internal bool hasVP8;
        internal bool hasVP8L;
        internal int width;
        internal int height;
    }

    protected override object CreateContext() => new WebPFilterContext();

    private static bool Is(byte[] id, string s) => id[0] == s[0] && id[1] == s[1] && id[2] == s[2] && id[3] == s[3];

    private static DataFilterException Invalid(string message) => new(L10n("invalidTitle"), L10n("invalidTitle"), message);

    protected override void ReadFilterChunk(byte[] ID, int size, object context, DataInputStream input, DataOutputStream output, string? charset, IDictionary<string, string>? otherParams, string? schemeHostAndPort, IFilterCallback? cb)
    {
        var ctx = (WebPFilterContext)context;
        if (Is(ID, "VP8 "))
        {
            if (ctx.hasVP8 || ctx.hasVP8L || ctx.hasANIM) throw Invalid("Unexpected VP8 chunk was encountered");
            ctx.hasVP8 = true;
            FilterVP8Block(ID, size, input, output);
        }
        else if (Is(ID, "VP8L"))
        {
            if (ctx.hasVP8 || ctx.hasVP8L || ctx.hasANIM || ctx.hasALPH) throw Invalid("Unexpected VP8L chunk was encountered");
            ctx.hasVP8L = true;
            throw new DataFilterException(L10n("losslessUnsupportedTitle"), L10n("losslessUnsupportedTitle"), L10n("losslessUnsupported"));
        }
        else if (Is(ID, "ALPH"))
        {
            if (ctx.hasVP8L || ctx.hasANIM || ctx.hasALPH || !ctx.hasVP8X || (ctx.VP8XFlags & ALPHA_FLAG) == 0) throw Invalid("Unexpected ALPH chunk was encountered");
            ctx.hasALPH = true;
            FilterALPHBlock(ID, size, input, output);
        }
        else if (Is(ID, "ANIM"))
        {
            if ((ctx.VP8XFlags & ANIMATION_FLAG) == 0 || ctx.hasVP8 || ctx.hasVP8L || ctx.hasANIM) throw Invalid("Unexpected ANIM chunk was encountered");
            ctx.hasANIM = true;
            output.Write(ID);
            WriteLittleEndianInt(output, size);
            if (size != 6) throw Invalid("ANIM chunk size is too small or too big");
            PassthroughBytes(input, output, size);
        }
        else if (Is(ID, "ANMF"))
        {
            if ((ctx.VP8XFlags & ANIMATION_FLAG) == 0 || ctx.hasVP8 || ctx.hasVP8L || !ctx.hasANIM) throw Invalid("Unexpected ANMF chunk was encountered");
            if (size < 16 + 8 || size % 2 != 0) throw Invalid("ANMF chunk size is invalid (size=" + size + ")");
            ctx.hasANMF = true;
            output.Write(ID);
            WriteLittleEndianInt(output, size);
            int[] anmf = new int[16];
            for (int i = 0; i < 16; i++) anmf[i] = input.ReadUnsignedByte();
            int frameX = anmf[0] | (anmf[1] << 8) | (anmf[2] << 16);
            int frameY = anmf[3] | (anmf[4] << 8) | (anmf[5] << 16);
            int frameWidth = (anmf[6] | (anmf[7] << 8) | (anmf[8] << 16)) + 1;
            int frameHeight = (anmf[9] | (anmf[10] << 8) | (anmf[11] << 16)) + 1;
            int frameFlags = anmf[15];
            if (frameX + frameWidth > ctx.width || frameY + frameHeight > ctx.height) throw Invalid("ANMF canvas size extends beyond image size");
            if ((frameFlags & 0xfc) != 0) throw Invalid("ANMF block contains reserved flag");
            for (int i = 0; i < 16; i++) output.WriteByte(anmf[i]);
            int remaining = size - 16;
            bool hasVP8 = false;
            bool hasALPH = false;
            byte[] blockID = new byte[4];
            while (remaining >= 8)
            {
                input.ReadFully(blockID);
                int blockSize = ReadLittleEndianInt(input);
                if (Is(blockID, "VP8 "))
                {
                    if (hasVP8) throw Invalid("Unexpected VP8 chunk was encountered inside ANMF block");
                    hasVP8 = true;
                    FilterVP8Block(blockID, blockSize, input, output);
                }
                else if (Is(blockID, "VP8L"))
                {
                    throw new DataFilterException(L10n("animUnsupportedTitle"), L10n("animUnsupportedTitle"), L10n("animUnsupported"));
                }
                else if (Is(blockID, "ALPH"))
                {
                    if (hasALPH) throw Invalid("Unexpected ALPH chunk was encountered inside ANMF block");
                    hasALPH = true;
                    FilterALPHBlock(blockID, blockSize, input, output);
                }
                else WriteJunkChunk(input, output, blockSize);
                remaining -= blockSize + blockSize % 2 + 8;
            }
            if (remaining != 0) throw Invalid("Unexpected data remaining at the end of ANMF chunk");
        }
        else if (Is(ID, "VP8X"))
        {
            if (ctx.hasVP8 || ctx.hasVP8L || ctx.hasANIM || ctx.hasVP8X) throw Invalid("Unexpected VP8X chunk was encountered");
            ctx.VP8XFlags = ReadLittleEndianInt(input);
            if ((ctx.VP8XFlags & ~ALL_VALID_FLAGS) != 0) throw Invalid("VP8X header has reserved flags");
            if (size != 10) throw Invalid("VP8X header is too small or too big");
            output.Write(ID);
            WriteLittleEndianInt(output, size);
            ctx.VP8XFlags &= ~(XMP_FLAG | EXIF_FLAG | ICCP_FLAG); // removing ICCP, EXIF and XMP bits
            WriteLittleEndianInt(output, ctx.VP8XFlags);
            ctx.hasVP8X = true;
            int[] wh = new int[6];
            for (int i = 0; i < 6; i++) wh[i] = input.ReadUnsignedByte();
            ctx.width = (wh[0] | (wh[1] << 8) | (wh[2] << 16)) + 1;
            ctx.height = (wh[3] | (wh[4] << 8) | (wh[5] << 16)) + 1;
            if (ctx.width > 16384 || ctx.height > 16384) throw Invalid("WebP image size is too big");
            for (int i = 0; i < 6; i++) output.WriteByte(wh[i]);
        }
        else
        {
            // ICCP, EXIF, XMP and unknown blocks are converted into JUNK chunks.
            WriteJunkChunk(input, output, size);
        }
    }

    protected override void EOFCheck(object context)
    {
        var ctx = (WebPFilterContext)context;
        if (!ctx.hasVP8 && !ctx.hasVP8L && !ctx.hasANMF) throw Invalid("No image chunk in the WebP file is found");
    }

    private void FilterVP8Block(byte[] ID, int size, DataInputStream input, DataOutputStream output)
    {
        if (size < 10) throw Invalid("The VP8 chunk was too small to be valid");
        output.Write(ID);
        var vp8filter = new VP8PacketFilter(true);
        byte[] buf = new byte[6];
        input.ReadFully(buf);
        vp8filter.Parse(buf, size);
        WriteLittleEndianInt(output, size);
        output.Write(buf);
        PassthroughBytes(input, output, size - buf.Length);
        if ((size & 1) != 0) output.WriteByte(input.ReadByte()); // Add padding if necessary
    }

    private void FilterALPHBlock(byte[] ID, int size, DataInputStream input, DataOutputStream output)
    {
        if (size == 0) throw Invalid("Unexpected empty ALPH chunk");
        int flags = input.ReadUnsignedByte();
        if ((flags & 2) != 0) throw Invalid("WebP alpha channel contains reserved bits");
        if ((flags & 0xc0) != 0) throw new DataFilterException(L10n("alphUnsupportedTitle"), L10n("alphUnsupportedTitle"), L10n("alphUnsupported"));
        output.Write(ID);
        WriteLittleEndianInt(output, size);
        output.WriteByte(flags);
        PassthroughBytes(input, output, size - 1);
        if ((size & 1) != 0) output.WriteByte(input.ReadByte()); // Add padding if necessary
    }

    private static string L10n(string key) => NodeL10n.GetBase().GetString("WebPFilter." + key);
}
