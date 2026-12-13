using System.Runtime.CompilerServices;
using System.Text;
using Freenet.Client.Async;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.Compress;
using Freenet.Support.IO;
using static Freenet.Client.ArchiveManager;
using static Freenet.Client.FetchException;
using static Freenet.Client.InsertContext;
using COMPRESSOR_TYPE = Freenet.Support.Compress.ICompressor.COMPRESSOR_TYPE;

namespace Freenet.Client;

/// <summary>
/// Metadata parser/writer (port of freenet.client.Metadata). The binary format is the
/// on-network metadata format: every byte written here ends up inside a CHK/SSK, so the
/// writer must stay byte-identical to fred's. Manifest entries are kept in a
/// <see cref="JavaHashMap{TKey,TValue}"/> so they are written in fred's order.
/// </summary>
public class Metadata : ICloneable
{
    internal const long FREENET_METADATA_MAGIC = unchecked((long)0xf053b2842d91482bUL);
    internal const int MAX_SPLITFILE_PARAMS_LENGTH = 32768;
    /// <summary>Soft limit, to avoid memory DoS.</summary>
    internal const int MAX_SPLITFILE_BLOCKS = 1000 * 1000;

    public const short SPLITFILE_PARAMS_SIMPLE_SEGMENT = 0;
    public const short SPLITFILE_PARAMS_SEGMENT_DEDUCT_BLOCKS = 1;
    public const short SPLITFILE_PARAMS_CROSS_SEGMENT = 2;

    /// <summary>URI at which this Metadata has been/will be inserted.</summary>
    internal FreenetURI? resolvedURI;

    /// <summary>Name at which this Metadata has been/will be inside container.</summary>
    internal string? resolvedName;

    internal DocumentType documentType = null!;

    public sealed class DocumentType : JavaEnum<DocumentType>
    {
        private static readonly List<DocumentType> values = [];

        public static readonly DocumentType SIMPLE_REDIRECT = new(0, nameof(SIMPLE_REDIRECT));
        public static readonly DocumentType MULTI_LEVEL_METADATA = new(1, nameof(MULTI_LEVEL_METADATA));
        public static readonly DocumentType SIMPLE_MANIFEST = new(2, nameof(SIMPLE_MANIFEST));
        public static readonly DocumentType ARCHIVE_MANIFEST = new(3, nameof(ARCHIVE_MANIFEST));
        public static readonly DocumentType ARCHIVE_INTERNAL_REDIRECT = new(4, nameof(ARCHIVE_INTERNAL_REDIRECT));
        public static readonly DocumentType ARCHIVE_METADATA_REDIRECT = new(5, nameof(ARCHIVE_METADATA_REDIRECT));
        public static readonly DocumentType SYMBOLIC_SHORTLINK = new(6, nameof(SYMBOLIC_SHORTLINK));

        internal readonly byte code;

        private DocumentType(byte code, string name) : base(code, name)
        {
            this.code = code;
            values.Add(this);
        }

        public static IReadOnlyList<DocumentType> Values() => values;

        internal static DocumentType ByCode(sbyte b)
        {
            if (b < 0 || b >= values.Count) throw new ArgumentException();
            return values[b];
        }
    }

    internal short parsedVersion;
    // 2 bytes of flags
    /// <summary>Is a splitfile.</summary>
    internal bool splitfile;
    /// <summary>Is a DBR.</summary>
    internal bool dbr;
    /// <summary>No MIME type; on by default as not all doctypes have MIME.</summary>
    internal bool noMIME = true;
    /// <summary>Compressed MIME type.</summary>
    internal bool compressedMIME;
    /// <summary>Has extra client-metadata.</summary>
    internal bool extraMetadata;
    /// <summary>Keys stored in full (otherwise assumed to be CHKs).</summary>
    internal bool fullKeys;
    internal const short FLAGS_SPLITFILE = 1;
    internal const short FLAGS_DBR = 2; // not supported
    internal const short FLAGS_NO_MIME = 4;
    internal const short FLAGS_COMPRESSED_MIME = 8;
    internal const short FLAGS_EXTRA_METADATA = 16;
    internal const short FLAGS_FULL_KEYS = 32;
    // FLAGS_SPLIT_USE_LENGTHS = 64 not supported.
    internal const short FLAGS_COMPRESSED = 128;
    internal const short FLAGS_TOP_SIZE = 256;
    internal const short FLAGS_HASHES = 512;
    /// <summary>If parsed version = 1 and splitfile is set and hashes exist, we create the splitfile key from the
    /// hashes. This flag overrides this behaviour and reads a key anyway.</summary>
    internal const short FLAGS_SPECIFY_SPLITFILE_KEY = 1024;
    /// <summary>We can specify a hash just for this layer as well as hashes for the final content.</summary>
    internal const short FLAGS_HASH_THIS_LAYER = 2048;

    /// <summary>Container archive type.</summary>
    internal ARCHIVE_TYPE? archiveType;

    /// <summary>Compressed splitfile codec.</summary>
    internal COMPRESSOR_TYPE? compressionCodec;

    /// <summary>The length of the splitfile.</summary>
    internal long dataLength;
    /// <summary>The decompressed length of the compressed data.</summary>
    internal long decompressedLength;

    /// <summary>The MIME type, as a string.</summary>
    internal string? mimeType;

    /// <summary>The compressed MIME type - lookup index for the MIME types table. Must be between 0 and 32767.</summary>
    internal short compressedMIMEValue;
    internal bool hasCompressedMIMEParams;
    internal short compressedMIMEParams;

    /// <summary>The simple redirect key.</summary>
    internal FreenetURI? simpleRedirectKey;

    /// <summary>Metadata is sometimes used as a key in hashtables. Therefore it needs a persistent hashCode
    /// (identity based, like Java's Object.hashCode()).</summary>
    private readonly int hashCode;

    internal SplitfileAlgorithm? splitfileAlgorithm;

    public const int MAX_SIZE_IN_MANIFEST = short.MaxValue;

    /// <summary>Splitfile parameters.</summary>
    internal byte[]? splitfileParams;
    /// <summary>This includes cross-check blocks.</summary>
    internal int splitfileBlocks;
    internal int splitfileCheckBlocks;
    internal ClientCHK[]? splitfileDataKeys;
    internal ClientCHK[]? splitfileCheckKeys;
    /// <summary>Used if splitfile single crypto key is enabled.</summary>
    internal byte splitfileSingleCryptoAlgorithm;
    internal byte[]? splitfileSingleCryptoKey;
    /// <summary>If false, the splitfile key can be computed from the hashes. If true, it must be specified.</summary>
    private bool specifySplitfileKey;
    /// <summary>As opposed to hashes of the final content.</summary>
    internal byte[]? hashThisLayerOnly;

    internal int blocksPerSegment;
    internal int checkBlocksPerSegment;
    internal int segmentCount;
    internal int deductBlocksFromSegments;
    internal int crossCheckBlocks;
    internal SplitFileSegmentKeys[]? segments;
    internal CompatibilityMode minCompatMode = CompatibilityMode.COMPAT_UNKNOWN;
    internal CompatibilityMode maxCompatMode = CompatibilityMode.COMPAT_UNKNOWN;

    /// <summary>Manifest entries by name.</summary>
    internal JavaHashMap<string, Metadata>? manifestEntries;

    /// <summary>Archive internal redirect: name of file in archive. Symbolic short link: target name.</summary>
    internal string? targetName;

    internal ClientMetadata? clientMetadata;
    private HashResult[]? hashes;

    public readonly long topSize;
    public readonly long topCompressedSize;
    public readonly int topBlocksRequired;
    public readonly int topBlocksTotal;
    public readonly bool topDontCompress;
    public readonly CompatibilityMode topCompatibilityMode;

    private static volatile bool logMINOR;
    private static volatile bool logDEBUG;

    static Metadata()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() =>
        {
            logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(Metadata));
            logDEBUG = Logger.ShouldLog(LogLevel.DEBUG, typeof(Metadata));
        }));
    }

    public object Clone()
    {
        var meta = (Metadata)MemberwiseClone();
        meta.FinishClone(this);
        return meta;
    }

    /// <summary>Deep copy those fields that need to be deep copied after clone().</summary>
    private void FinishClone(Metadata orig)
    {
        if (orig.segments != null)
        {
            segments = new SplitFileSegmentKeys[orig.segments.Length];
            for (int i = 0; i < segments.Length; i++) segments[i] = orig.segments[i].Clone();
        }
        if (hashes != null)
        {
            hashes = new HashResult[orig.hashes!.Length];
            for (int i = 0; i < hashes.Length; i++) hashes[i] = orig.hashes[i].Clone();
        }
        if (manifestEntries != null)
        {
            var copy = new JavaHashMap<string, Metadata>(orig.manifestEntries!);
            foreach (var entry in copy.ToList()) copy.Put(entry.Key, (Metadata)entry.Value.Clone());
            manifestEntries = copy;
        }
        if (clientMetadata != null) clientMetadata = clientMetadata.Clone();
    }

    /// <summary>Parse a block of bytes into a Metadata structure.</summary>
    /// <exception cref="MetadataParseException">If the metadata is invalid.</exception>
    public static Metadata Construct(byte[] data)
    {
        try
        {
            return new Metadata(data);
        }
        catch (IOException e)
        {
            throw new MetadataParseException("Caught " + JavaExceptionString(e), e);
        }
    }

    private static string JavaExceptionString(Exception e) => e.GetType().FullName + ": " + e.Message;

    /// <summary>Parse a bucket of data into a Metadata structure.</summary>
    public static Metadata Construct(IBucket data)
    {
        using Stream @is = data.GetInputStream();
        var dis = new DataInputStream(@is);
        return new Metadata(dis, data.Size());
    }

    private Metadata(byte[] data) : this(new DataInputStream(new MemoryStream(data)), data.Length) { }

    public override int GetHashCode() => hashCode;

    /// <summary>Parse some metadata from a DataInputStream.</summary>
    /// <exception cref="IOException">If an I/O error occurs, or the data is incomplete.</exception>
    public Metadata(DataInputStream dis, long length)
    {
        hashCode = RuntimeHelpers.GetHashCode(this);
        long magic = dis.ReadLong();
        if (magic != FREENET_METADATA_MAGIC)
            throw new MetadataParseException("Invalid magic " + magic);
        short version = dis.ReadShort();
        if (version < 0 || version > 1)
            throw new MetadataParseException("Unsupported version " + version);
        parsedVersion = version;
        try
        {
            documentType = DocumentType.ByCode(dis.ReadSByte());
        }
        catch (ArgumentException)
        {
            throw new MetadataParseException("Unsupported document type: " + JavaToString(documentType));
        }
        if (logMINOR) Logger.Minor(this, "Document type: " + documentType);

        bool compressed = false;
        bool hasTopBlocks = false;
        HashResult[]? h = null;
        if (HaveFlags())
        {
            short flags = dis.ReadShort();
            splitfile = (flags & FLAGS_SPLITFILE) == FLAGS_SPLITFILE;
            dbr = (flags & FLAGS_DBR) == FLAGS_DBR;
            noMIME = (flags & FLAGS_NO_MIME) == FLAGS_NO_MIME;
            compressedMIME = (flags & FLAGS_COMPRESSED_MIME) == FLAGS_COMPRESSED_MIME;
            extraMetadata = (flags & FLAGS_EXTRA_METADATA) == FLAGS_EXTRA_METADATA;
            fullKeys = (flags & FLAGS_FULL_KEYS) == FLAGS_FULL_KEYS;
            compressed = (flags & FLAGS_COMPRESSED) == FLAGS_COMPRESSED;
            if ((flags & FLAGS_HASHES) == FLAGS_HASHES)
            {
                if (version == 0) throw new MetadataParseException("Version 0 does not support hashes");
                h = HashResult.ReadHashes(dis);
            }
            hasTopBlocks = (flags & FLAGS_TOP_SIZE) == FLAGS_TOP_SIZE;
            if (hasTopBlocks && version == 0)
                throw new MetadataParseException("Version 0 does not support top block data");
            specifySplitfileKey = (flags & FLAGS_SPECIFY_SPLITFILE_KEY) == FLAGS_SPECIFY_SPLITFILE_KEY;
            if ((flags & FLAGS_HASH_THIS_LAYER) == FLAGS_HASH_THIS_LAYER)
            {
                hashThisLayerOnly = new byte[32];
                dis.ReadFully(hashThisLayerOnly);
            }
        }
        hashes = h;

        if (hasTopBlocks)
        {
            if (parsedVersion == 0) throw new MetadataParseException("Top size data not supported in version 0");
            topSize = dis.ReadLong();
            topCompressedSize = dis.ReadLong();
            topBlocksRequired = dis.ReadInt();
            topBlocksTotal = dis.ReadInt();
            topDontCompress = dis.ReadBoolean();
            short code = dis.ReadShort();
            // COMPAT_UNKNOWN is OK but COMPAT_CURRENT should never be seen in published metadata.
            if (CompatibilityMode.HasCode(code) && code != CompatibilityMode.COMPAT_CURRENT.code)
            {
                topCompatibilityMode = CompatibilityMode.ByCode(code);
                if (topSize != 0 && topCompatibilityMode == CompatibilityMode.COMPAT_UNKNOWN)
                    maxCompatMode = CompatibilityMode.COMPAT_1416;
            }
            else if (CompatibilityMode.MaybeFutureCode(code))
            {
                Logger.Warning(this, "Content may have been inserted with a newer version of Freenet?");
                topCompatibilityMode = CompatibilityMode.COMPAT_UNKNOWN;
            }
            else throw new MetadataParseException("Bad compatibility mode " + code);
        }
        else
        {
            topSize = 0;
            topCompressedSize = 0;
            topBlocksRequired = 0;
            topBlocksTotal = 0;
            topDontCompress = false;
            topCompatibilityMode = CompatibilityMode.COMPAT_UNKNOWN;
        }

        if (documentType == DocumentType.ARCHIVE_MANIFEST)
        {
            if (logMINOR) Logger.Minor(this, "Archive manifest");
            archiveType = ARCHIVE_TYPE.GetArchiveType(dis.ReadShort());
            if (archiveType == null) throw new MetadataParseException("Unrecognized archive type null");
        }

        if (splitfile)
        {
            if (parsedVersion >= 1)
            {
                // Splitfile single crypto key.
                splitfileSingleCryptoAlgorithm = dis.ReadByte();
                if (specifySplitfileKey || hashes == null || hashes.Length == 0 || !HashResult.Contains(hashes, HashType.SHA256))
                {
                    byte[] key = new byte[32];
                    dis.ReadFully(key);
                    splitfileSingleCryptoKey = key;
                }
                else if (hashThisLayerOnly != null) splitfileSingleCryptoKey = GetCryptoKey(hashThisLayerOnly);
                else splitfileSingleCryptoKey = GetCryptoKey(hashes);
            }
            else
            {
                // Pre-1010 isn't supported, so there is only one possibility.
                splitfileSingleCryptoAlgorithm = Key.ALGO_AES_PCFB_256_SHA256;
            }

            if (logMINOR) Logger.Minor(this, "Splitfile");
            dataLength = dis.ReadLong();
            if (dataLength < -1) throw new MetadataParseException("Invalid real content length " + dataLength);
            if (dataLength == -1) throw new MetadataParseException("Splitfile must have a real-length");
        }

        if (compressed)
        {
            compressionCodec = COMPRESSOR_TYPE.GetCompressorByMetadataID(dis.ReadShort());
            if (compressionCodec == null)
                throw new MetadataParseException("Unrecognized splitfile compression codec null");
            decompressedLength = dis.ReadLong();
        }

        if (noMIME)
        {
            mimeType = null;
            if (logMINOR) Logger.Minor(this, "noMIME enabled");
        }
        else
        {
            if (compressedMIME)
            {
                if (logMINOR) Logger.Minor(this, "Compressed MIME");
                short x = dis.ReadShort();
                compressedMIMEValue = (short)(x & 32767); // chop off last bit
                // Bug kept from fred: compressedMIMEValue has already had bit 15 cleared, so this is always false.
                hasCompressedMIMEParams = (compressedMIMEValue & 32768) == 32768;
                if (hasCompressedMIMEParams)
                {
                    compressedMIMEParams = dis.ReadShort();
                    if (compressedMIMEParams != 0)
                        throw new MetadataParseException("Unrecognized MIME params ID (not yet implemented)");
                }
                mimeType = DefaultMIMETypes.ByNumber(x);
            }
            else
            {
                // Read an actual raw MIME type
                int len = dis.ReadByte() & 0xff;
                byte[] toRead = new byte[len];
                dis.ReadFully(toRead);
                // Use UTF-8 for everything, for simplicity
                mimeType = Encoding.UTF8.GetString(toRead);
                if (logMINOR) Logger.Minor(this, "Raw MIME");
                if (!DefaultMIMETypes.IsPlausibleMIMEType(mimeType))
                    throw new MetadataParseException("Does not look like a MIME type: \"" + mimeType + "\"");
            }
            if (logMINOR) Logger.Minor(this, "MIME = " + mimeType);
        }

        if (dbr) throw new MetadataParseException("Do not support DBRs pending decision on putting them in the key!");

        if (extraMetadata)
        {
            int numberOfExtraFields = dis.ReadShort() & 0xffff;
            for (int i = 0; i < numberOfExtraFields; i++)
            {
                short type = dis.ReadShort();
                int len = dis.ReadByte() & 0xff;
                byte[] buf = new byte[len];
                dis.ReadFully(buf);
                Logger.Normal(this, "Ignoring type " + type + " extra-client-metadata field of " + len + " bytes");
            }
            extraMetadata = false; // can't parse, can't write
        }

        clientMetadata = new ClientMetadata(mimeType);

        if (!splitfile && (documentType == DocumentType.SIMPLE_REDIRECT || documentType == DocumentType.ARCHIVE_MANIFEST))
        {
            simpleRedirectKey = ReadKey(dis);
            if (simpleRedirectKey.IsCHK())
            {
                byte algo = ClientCHK.GetCryptoAlgorithmFromExtra(simpleRedirectKey.GetExtra()!);
                if (algo == Key.ALGO_AES_CTR_256_SHA256)
                {
                    minCompatMode = CompatibilityMode.COMPAT_1416;
                    maxCompatMode = CompatibilityMode.Latest();
                }
                else if (GetParsedVersion() == 0)
                {
                    minCompatMode = CompatibilityMode.COMPAT_1250_EXACT;
                    maxCompatMode = CompatibilityMode.COMPAT_1251;
                }
                else minCompatMode = maxCompatMode = CompatibilityMode.COMPAT_1255;
            }
        }
        else if (splitfile)
        {
            ParseSplitfile(dis);
        }

        if (documentType == DocumentType.SIMPLE_MANIFEST)
        {
            int manifestEntryCount = dis.ReadInt();
            if (manifestEntryCount < 0)
                throw new MetadataParseException("Invalid manifest entry count: " + manifestEntryCount);

            manifestEntries = new JavaHashMap<string, Metadata>();

            if (logMINOR) Logger.Minor(this, "Simple manifest, " + manifestEntryCount + " entries");

            for (int i = 0; i < manifestEntryCount; i++)
            {
                short nameLength = dis.ReadShort();
                if (nameLength < 0) throw new MetadataParseException("Invalid manifest entry name length: " + nameLength); // Java: NegativeArraySizeException
                byte[] buf = new byte[nameLength];
                dis.ReadFully(buf);
                string name = string.Intern(Encoding.UTF8.GetString(buf));
                if (logMINOR) Logger.Minor(this, "Entry " + i + " name " + name);
                short len = dis.ReadShort();
                if (len < 0) throw new MetadataParseException("Invalid manifest entry size: " + len);
                if (len > length) throw new MetadataParseException("Impossibly long manifest entry: " + len + " - metadata size " + length);
                byte[] data = new byte[len];
                dis.ReadFully(data);
                Metadata m = Construct(data);
                manifestEntries.Put(name, m);
            }
            if (logMINOR) Logger.Minor(this, "End of manifest");
        }

        if (documentType == DocumentType.ARCHIVE_INTERNAL_REDIRECT || documentType == DocumentType.ARCHIVE_METADATA_REDIRECT || documentType == DocumentType.SYMBOLIC_SHORTLINK)
        {
            int len = dis.ReadShort();
            if (logMINOR) Logger.Minor(this, "Reading archive internal redirect length " + len);
            if (len < 0) throw new MetadataParseException("Invalid target name length: " + len); // Java: NegativeArraySizeException
            byte[] buf = new byte[len];
            dis.ReadFully(buf);
            targetName = Encoding.UTF8.GetString(buf);
            while (true)
            {
                if (targetName.Length == 0) throw new MetadataParseException("Invalid target name is empty: \"" + Encoding.UTF8.GetString(buf) + "\"");
                if (targetName[0] == '/')
                {
                    targetName = targetName.Substring(1);
                    continue;
                }
                break;
            }
            if (logMINOR) Logger.Minor(this, "Archive and/or internal redirect: " + targetName + " (" + len + ')');
        }
    }

    private static string JavaToString(object? o) => o?.ToString() ?? "null";

    private void ParseSplitfile(DataInputStream dis)
    {
        try
        {
            splitfileAlgorithm = SplitfileAlgorithm.GetByCode(dis.ReadShort());
        }
        catch (ArgumentException)
        {
            throw new MetadataParseException("Invalid splitfile code");
        }
        if (splitfileAlgorithm == SplitfileAlgorithm.NONREDUNDANT)
            throw new MetadataParseException("Non-redundant splitfile invalid");

        int paramsLength = dis.ReadInt();
        if (paramsLength > MAX_SPLITFILE_PARAMS_LENGTH)
            throw new MetadataParseException("Too many bytes of splitfile parameters: " + paramsLength);

        if (paramsLength > 0)
        {
            splitfileParams = new byte[paramsLength];
            dis.ReadFully(splitfileParams);
        }
        else if (paramsLength < 0)
            throw new MetadataParseException("Invalid splitfile params length: " + paramsLength);

        splitfileBlocks = dis.ReadInt(); // 64TB file size limit :)
        if (splitfileBlocks < 0)
            throw new MetadataParseException("Invalid number of blocks: " + splitfileBlocks);
        if (splitfileBlocks > MAX_SPLITFILE_BLOCKS)
            throw new MetadataParseException("Too many splitfile blocks (soft limit to prevent memory DoS): " + splitfileBlocks);
        splitfileCheckBlocks = dis.ReadInt();
        if (splitfileCheckBlocks < 0)
            throw new MetadataParseException("Invalid number of check blocks: " + splitfileCheckBlocks);
        if (splitfileCheckBlocks > MAX_SPLITFILE_BLOCKS)
            throw new MetadataParseException("Too many splitfile check-blocks (soft limit to prevent memory DoS): " + splitfileCheckBlocks);

        // PARSE SPLITFILE PARAMETERS
        crossCheckBlocks = 0;

        if (splitfileAlgorithm == SplitfileAlgorithm.ONION_STANDARD)
        {
            byte[]? @params = SplitfileParams();
            int checkBlocks;
            if (GetParsedVersion() == 0)
            {
                if (@params == null || @params.Length < 8)
                    throw new MetadataParseException("No splitfile params");
                blocksPerSegment = Fields.BytesToInt(@params, 0);
                checkBlocks = Fields.BytesToInt(@params, 4);
                deductBlocksFromSegments = 0;
                int countDataBlocks = splitfileBlocks;
                int countCheckBlocks = splitfileCheckBlocks;
                if (countDataBlocks == countCheckBlocks)
                {
                    // No extra check blocks, so before 1251.
                    if (blocksPerSegment == 128)
                    {
                        // Is the last segment small enough that we can't have used even splitting?
                        int segs = (countDataBlocks + 127) / 128;
                        int segSize = (countDataBlocks + segs - 1) / segs;
                        if (segSize == 128)
                        {
                            // Could be either
                            minCompatMode = CompatibilityMode.COMPAT_1250_EXACT;
                            maxCompatMode = CompatibilityMode.COMPAT_1250;
                        }
                        else minCompatMode = maxCompatMode = CompatibilityMode.COMPAT_1250_EXACT;
                    }
                    else minCompatMode = maxCompatMode = CompatibilityMode.COMPAT_1250;
                }
                else if (checkBlocks == 64)
                {
                    // Very old 128/64 redundancy.
                    minCompatMode = maxCompatMode = CompatibilityMode.COMPAT_UNKNOWN;
                }
                else
                {
                    // Extra block per segment in 1251.
                    minCompatMode = maxCompatMode = CompatibilityMode.COMPAT_1251;
                }
            }
            else
            {
                // Version 1 i.e. modern.
                if (splitfileSingleCryptoAlgorithm == Key.ALGO_AES_PCFB_256_SHA256)
                    minCompatMode = maxCompatMode = CompatibilityMode.COMPAT_1255;
                else if (splitfileSingleCryptoAlgorithm == Key.ALGO_AES_CTR_256_SHA256)
                {
                    minCompatMode = CompatibilityMode.COMPAT_1416;
                    if (maxCompatMode == CompatibilityMode.COMPAT_UNKNOWN)
                        maxCompatMode = CompatibilityMode.Latest();
                }
                // Java would throw NullPointerException here if params is missing; surface that as a parse error.
                if (@params == null || @params.Length < 10)
                    throw new MetadataParseException("Splitfile parameters too short for version 1");
                short paramsType = Fields.BytesToShort(@params, 0);
                if (paramsType == SPLITFILE_PARAMS_SIMPLE_SEGMENT || paramsType == SPLITFILE_PARAMS_SEGMENT_DEDUCT_BLOCKS || paramsType == SPLITFILE_PARAMS_CROSS_SEGMENT)
                {
                    blocksPerSegment = Fields.BytesToInt(@params, 2);
                    checkBlocks = Fields.BytesToInt(@params, 6);
                }
                else throw new MetadataParseException("Unknown splitfile params type " + paramsType);
                if (paramsType == SPLITFILE_PARAMS_SEGMENT_DEDUCT_BLOCKS || paramsType == SPLITFILE_PARAMS_CROSS_SEGMENT)
                {
                    deductBlocksFromSegments = BytesToIntChecked(@params, 10);
                    if (paramsType == SPLITFILE_PARAMS_CROSS_SEGMENT)
                        crossCheckBlocks = BytesToIntChecked(@params, 14);
                }
                else deductBlocksFromSegments = 0;
            }

            if (topCompatibilityMode != CompatibilityMode.COMPAT_UNKNOWN)
            {
                // If we have top compatibility mode, then we can give a definitive answer immediately.
                if (minCompatMode == CompatibilityMode.COMPAT_UNKNOWN ||
                    !(minCompatMode.Ordinal() > topCompatibilityMode.Ordinal() || maxCompatMode.Ordinal() < topCompatibilityMode.Ordinal()))
                {
                    minCompatMode = maxCompatMode = topCompatibilityMode;
                }
                else
                    throw new MetadataParseException("Top compatibility mode is incompatible with detected compatibility mode: min=" + minCompatMode + " max=" + maxCompatMode + " top=" + topCompatibilityMode);
            }

            // Work around a bug around build 1135: we were splitting as (128,255), but we were then
            // setting the checkBlocksPerSegment to 64. Detect this.
            if (checkBlocks == 64 && blocksPerSegment == 128 &&
                splitfileCheckBlocks == splitfileBlocks - splitfileBlocks / 128)
            {
                Logger.Normal(this, "Activating 1135 wrong check blocks per segment workaround for " + this);
                checkBlocks = 127;
            }
            checkBlocksPerSegment = checkBlocks;

            int divisor = blocksPerSegment + crossCheckBlocks;
            if (divisor == 0) throw new MetadataParseException("Invalid splitfile segment size 0"); // Java: ArithmeticException
            segmentCount = (splitfileBlocks + blocksPerSegment + crossCheckBlocks - 1) / divisor;
        }
        else throw new MetadataParseException("Unknown splitfile format: " + splitfileAlgorithm);

        if (segmentCount <= 0)
            throw new MetadataParseException("Splitfile segment count must be strictly positive: " + segmentCount);
        segments = new SplitFileSegmentKeys[segmentCount];

        if (segmentCount == 1)
        {
            segments[0] = new SplitFileSegmentKeys(splitfileBlocks, splitfileCheckBlocks, splitfileSingleCryptoKey, splitfileSingleCryptoAlgorithm);
        }
        else
        {
            int dataBlocksPtr = 0;
            int checkBlocksPtr = 0;
            for (int i = 0; i < segments.Length; i++)
            {
                // Create a segment. Give it its keys.
                int copyDataBlocks = blocksPerSegment + crossCheckBlocks;
                int copyCheckBlocks = checkBlocksPerSegment;
                if (i == segments.Length - 1)
                {
                    // Always accept the remainder as the last segment, but do basic sanity checking.
                    copyDataBlocks = splitfileBlocks - dataBlocksPtr;
                    copyCheckBlocks = splitfileCheckBlocks - checkBlocksPtr;
                    if (copyCheckBlocks <= 0 || copyDataBlocks <= 0)
                        throw new MetadataParseException("Last segment has bogus block count: total data blocks " + splitfileBlocks + " total check blocks " + splitfileCheckBlocks + " segment size " + blocksPerSegment + " data " + checkBlocksPerSegment + " check " + crossCheckBlocks + " cross check blocks, deduct " + deductBlocksFromSegments + ", segments " + segments.Length);
                }
                else if (segments.Length - i <= deductBlocksFromSegments)
                {
                    // Deduct one data block from each of the last deductBlocksFromSegments segments.
                    copyDataBlocks--;
                }
                if (copyDataBlocks < 0 || copyCheckBlocks < 0)
                    throw new MetadataParseException("Negative segment size"); // Java: NegativeArraySizeException
                segments[i] = new SplitFileSegmentKeys(copyDataBlocks, copyCheckBlocks, splitfileSingleCryptoKey, splitfileSingleCryptoAlgorithm);
                if (logMINOR) Logger.Minor(this, "REQUESTING: Segment " + i + " of " + segments.Length + " : " + copyDataBlocks + " data blocks " + copyCheckBlocks + " check blocks");
                dataBlocksPtr += copyDataBlocks;
                checkBlocksPtr += copyCheckBlocks;
            }
            if (dataBlocksPtr != splitfileBlocks)
                throw new MetadataParseException("Unable to allocate all data blocks to segments - buggy or malicious inserter");
            if (checkBlocksPtr != splitfileCheckBlocks)
                throw new MetadataParseException("Unable to allocate all check blocks to segments - buggy or malicious inserter");
        }

        for (int i = 0; i < segmentCount; i++) segments[i].ReadKeys(dis, false);
        for (int i = 0; i < segmentCount; i++) segments[i].ReadKeys(dis, true);
    }

    private static int BytesToIntChecked(byte[] buf, int offset)
    {
        // Java's Fields.bytesToInt would throw ArrayIndexOutOfBoundsException for short params.
        if (buf.Length < offset + 4) throw new MetadataParseException("Splitfile parameters too short");
        return Fields.BytesToInt(buf, offset);
    }

    private static readonly byte[] SPLITKEY = Encoding.UTF8.GetBytes("SPLITKEY");

    private static readonly byte[] CROSS_SEGMENT_SEED = Encoding.UTF8.GetBytes("CROSS_SEGMENT_SEED");

    public static byte[] GetCryptoKey(HashResult[]? hashes)
    {
        if (hashes == null || hashes.Length == 0 || !HashResult.Contains(hashes, HashType.SHA256))
            throw new ArgumentException("No hashes in getCryptoKey - need hashes to generate splitfile key!");
        return GetCryptoKey(HashResult.Get(hashes, HashType.SHA256));
    }

    public static byte[] GetCryptoKey(byte[] hash)
    {
        // Same algorithm used by e.g. JFK for generating multiple session keys from a single generated value.
        MessageDigest md = SHA256.GetMessageDigest();
        md.Update(hash);
        md.Update(SPLITKEY);
        return md.Digest();
    }

    public static byte[] GetCrossSegmentSeed(HashResult[]? hashes, byte[]? hashThisLayerOnly)
    {
        byte[]? hash = hashThisLayerOnly;
        if (hash == null)
        {
            if (hashes == null || hashes.Length == 0 || !HashResult.Contains(hashes, HashType.SHA256))
                throw new ArgumentException("No hashes in getCryptoKey - need hashes to generate splitfile key!");
            hash = HashResult.Get(hashes, HashType.SHA256);
        }
        return GetCrossSegmentSeed(hash);
    }

    public static byte[] GetCrossSegmentSeed(byte[] hash)
    {
        MessageDigest md = SHA256.GetMessageDigest();
        md.Update(hash);
        md.Update(CROSS_SEGMENT_SEED);
        return md.Digest();
    }

    /// <summary>Create an empty Metadata object.</summary>
    private Metadata()
    {
        hashCode = RuntimeHelpers.GetHashCode(this);
        hashes = null;
        topCompatibilityMode = CompatibilityMode.COMPAT_UNKNOWN;
    }

    /// <summary>Add data for redirection (a map of names to URI strings or nested maps).</summary>
    private void AddRedirectionManifest(IDictionary<string, object> dir)
    {
        // Simple manifest - contains actual redirects. Not archive manifest, which is basically a redirect.
        documentType = DocumentType.SIMPLE_MANIFEST;
        noMIME = true;
        manifestEntries = new JavaHashMap<string, Metadata>();
        foreach (var entry in dir)
        {
            string key = string.Intern(entry.Key);
            object o = entry.Value;
            Metadata target;
            if (o is string s)
            {
                // External redirect
                var uri = new FreenetURI(s);
                target = new Metadata(DocumentType.SIMPLE_REDIRECT, null, null, uri, null);
            }
            else if (o is IDictionary<string, object> sub)
            {
                target = new Metadata();
                target.AddRedirectionManifest(sub);
            }
            else throw new ArgumentException("Not String nor HashMap: " + o);
            manifestEntries.Put(key, target);
        }
    }

    /// <summary>
    /// Create a Metadata object and add data for redirection to it. The map should be a
    /// <see cref="JavaHashMap{TKey,TValue}"/> if the output must match fred byte for byte.
    /// </summary>
    /// <exception cref="MalformedURLException">One of the URIs was malformed.</exception>
    public static Metadata MkRedirectionManifest(IDictionary<string, object> dir)
    {
        var ret = new Metadata();
        ret.AddRedirectionManifest(dir);
        return ret;
    }

    /// <summary>
    /// Create a Metadata object and add manifest entries from the given map. The map can contain
    /// either string -> Metadata, or string -> map, the latter indicating subdirs.
    /// </summary>
    public static Metadata MkRedirectionManifestWithMetadata(IDictionary<string, object> dir)
    {
        var ret = new Metadata();
        ret.AddRedirectionManifestWithMetadata(dir);
        return ret;
    }

    private void AddRedirectionManifestWithMetadata(IDictionary<string, object> dir)
    {
        documentType = DocumentType.SIMPLE_MANIFEST;
        noMIME = true;
        manifestEntries = new JavaHashMap<string, Metadata>();
        foreach (var entry in dir)
        {
            string key = string.Intern(entry.Key);
            if (key.IndexOf('/') != -1)
                throw new ArgumentException("Slashes in simple redirect manifest filenames! (slashes denote sub-manifests): " + key);
            object o = entry.Value;
            if (o is Metadata data)
            {
                if (logDEBUG) Logger.Debug(this, "Putting metadata for " + key);
                manifestEntries.Put(key, data);
            }
            else if (o is IDictionary<string, object> hm)
            {
                if (key.Length == 0)
                    Logger.Error(this, "Creating a subdirectory called \"\" - it will not be possible to access this through fproxy!", new Exception("error"));
                if (logDEBUG) Logger.Debug(this, "Making metadata map for " + key);
                Metadata subMap = MkRedirectionManifestWithMetadata(hm);
                manifestEntries.Put(key, subMap);
                if (logDEBUG) Logger.Debug(this, "Putting metadata map for " + key);
            }
            else if (o == null) throw new NullReferenceException();
        }
    }

    /// <summary>Create a Metadata object for an archive which does not have its own metadata.</summary>
    internal Metadata(IDictionary<string, object> dir, string prefix)
    {
        hashCode = RuntimeHelpers.GetHashCode(this);
        hashes = null;
        documentType = DocumentType.SIMPLE_MANIFEST;
        noMIME = true;
        mimeType = null;
        clientMetadata = new ClientMetadata();
        manifestEntries = new JavaHashMap<string, Metadata>();
        foreach (var entry in dir)
        {
            string key = string.Intern(entry.Key);
            object o = entry.Value;
            Metadata target;
            if (o is string)
            {
                // Archive internal redirect
                target = new Metadata(DocumentType.ARCHIVE_INTERNAL_REDIRECT, null, null, prefix + key,
                    new ClientMetadata(DefaultMIMETypes.GuessMIMEType(key, false)));
            }
            else if (o is IDictionary<string, object> sub)
                target = new Metadata(sub, prefix + key + "/");
            else throw new ArgumentException("Not String nor HashMap: " + o);
            manifestEntries.Put(key, target);
        }
        topCompatibilityMode = CompatibilityMode.COMPAT_UNKNOWN;
    }

    /// <summary>
    /// Create a really simple Metadata object.
    /// </summary>
    /// <param name="docType">ARCHIVE_INTERNAL_REDIRECT or SYMBOLIC_SHORTLINK.</param>
    /// <param name="arg">The filename in the archive to read from, or the link target.</param>
    public Metadata(DocumentType docType, ARCHIVE_TYPE? archiveType, COMPRESSOR_TYPE? compressionCodec, string arg, ClientMetadata? cm)
    {
        hashCode = RuntimeHelpers.GetHashCode(this);
        if (docType == DocumentType.ARCHIVE_INTERNAL_REDIRECT || docType == DocumentType.SYMBOLIC_SHORTLINK)
        {
            documentType = docType;
            this.archiveType = archiveType;
            // Determine MIME type
            clientMetadata = cm;
            this.compressionCodec = compressionCodec;
            if (cm != null) SetMIMEType(cm.GetMIMEType());
            targetName = StripLeadingSlashes(arg);
        }
        else throw new ArgumentException();
        hashes = null;
        topCompatibilityMode = CompatibilityMode.COMPAT_UNKNOWN;
    }

    private string StripLeadingSlashes(string arg)
    {
        string name = arg;
        while (true)
        {
            if (name.Length == 0) throw new ArgumentException("Invalid target name is empty: \"" + arg + "\"");
            if (name[0] == '/')
            {
                name = name.Substring(1);
                Logger.Error(this, "Stripped initial slash from archive internal redirect on creating metadata: \"" + arg + "\"", new Exception("debug"));
                continue;
            }
            return name;
        }
    }

    /// <summary>
    /// Create a Metadata redirect object that points to resolved metadata inside container.
    /// docType = ARCHIVE_METADATA_REDIRECT.
    /// </summary>
    /// <param name="name">The filename in the archive to read from, must be ".metadata-N" scheme.</param>
    private Metadata(DocumentType docType, string name)
    {
        hashCode = RuntimeHelpers.GetHashCode(this);
        noMIME = true;
        if (docType == DocumentType.ARCHIVE_METADATA_REDIRECT)
        {
            documentType = docType;
            targetName = StripLeadingSlashes(name);
        }
        else throw new ArgumentException();
        hashes = null;
        topCompatibilityMode = CompatibilityMode.COMPAT_UNKNOWN;
    }

    public Metadata(DocumentType docType, ARCHIVE_TYPE? archiveType, COMPRESSOR_TYPE? compressionCodec, FreenetURI uri, ClientMetadata? cm)
        : this(docType, archiveType, compressionCodec, uri, cm, 0, 0, 0, 0, false, CompatibilityMode.COMPAT_UNKNOWN, null) { }

    /// <summary>Create another kind of simple Metadata object (a redirect or similar object).</summary>
    public Metadata(DocumentType docType, ARCHIVE_TYPE? archiveType, COMPRESSOR_TYPE? compressionCodec, FreenetURI uri, ClientMetadata? cm,
        long origDataLength, long origCompressedDataLength, int reqBlocks, int totalBlocks, bool topDontCompress, CompatibilityMode topCompatibilityMode, HashResult[]? hashes)
    {
        System.Diagnostics.Debug.Assert(topCompatibilityMode != CompatibilityMode.COMPAT_CURRENT);
        hashCode = RuntimeHelpers.GetHashCode(this);
        if (hashes != null && hashes.Length == 0) throw new ArgumentException();
        this.hashes = hashes;
        if (docType == DocumentType.SIMPLE_REDIRECT || docType == DocumentType.ARCHIVE_MANIFEST)
        {
            documentType = docType;
            this.archiveType = archiveType;
            this.compressionCodec = compressionCodec;
            clientMetadata = cm;
            if (cm != null && !cm.IsTrivial()) SetMIMEType(cm.GetMIMEType());
            else
            {
                SetMIMEType(DefaultMIMETypes.DEFAULT_MIME_TYPE);
                noMIME = true;
            }
            simpleRedirectKey = uri ?? throw new NullReferenceException();
            if (!(uri.GetKeyType() == "CHK" && !uri.HasMetaStrings())) fullKeys = true;
        }
        else throw new ArgumentException();
        if (origDataLength != 0 || origCompressedDataLength != 0 || reqBlocks != 0 || totalBlocks != 0 || hashes != null)
        {
            topSize = origDataLength;
            topCompressedSize = origCompressedDataLength;
            topBlocksRequired = reqBlocks;
            topBlocksTotal = totalBlocks;
            this.topDontCompress = topDontCompress;
            this.topCompatibilityMode = topCompatibilityMode;
            parsedVersion = 1;
        }
        else
        {
            this.topCompatibilityMode = CompatibilityMode.COMPAT_UNKNOWN;
            parsedVersion = 0;
        }
    }

    /// <summary>
    /// Create metadata for a splitfile.
    /// </summary>
    /// <param name="algo">The splitfile FEC algorithm.</param>
    /// <param name="dataURIs">The data URIs, including cross-check blocks for each segment.</param>
    /// <param name="checkURIs">The check URIs.</param>
    /// <param name="segmentSize">The number of data blocks in a typical segment (excluding cross-check blocks).</param>
    /// <param name="checkSegmentSize">The number of check blocks in a typical segment.</param>
    /// <param name="deductBlocksFromSegments">If set, the last few segments lose a data block so all segments are within 1 block of each other.</param>
    /// <param name="cm">The client metadata i.e. MIME type.</param>
    /// <param name="dataLength">Size of the data this splitfile encodes, after compression.</param>
    /// <param name="archiveType">The archive type, if the splitfile is a container.</param>
    /// <param name="compressionCodec">The compression codec used.</param>
    /// <param name="decompressedLength">The length of this splitfile's data after decompression.</param>
    /// <param name="isMetadata">If true, the splitfile is multi-level metadata.</param>
    /// <param name="hashes">Hashes of the final data.</param>
    /// <param name="hashThisLayerOnly">Hash of the data in this layer (before compression).</param>
    /// <param name="origDataSize">Size of the final/original data.</param>
    /// <param name="origCompressedDataSize">Size of the final/original data after compression.</param>
    /// <param name="requiredBlocks">Blocks required on fetch to reconstruct the final data.</param>
    /// <param name="totalBlocks">Total blocks inserted for the final data.</param>
    /// <param name="topDontCompress">Whether dontCompress was enabled.</param>
    /// <param name="topCompatibilityMode">The compatibility mode applying to the insert.</param>
    /// <param name="splitfileCryptoAlgorithm">The block level crypto algorithm for all blocks.</param>
    /// <param name="splitfileCryptoKey">The single encryption key used by all blocks.</param>
    /// <param name="specifySplitfileKey">If true the key is written explicitly rather than derived from hashes.</param>
    /// <param name="crossSegmentBlocks">The number of cross-check blocks (cross-segment redundancy).</param>
    public Metadata(SplitfileAlgorithm algo, ClientCHK[] dataURIs, ClientCHK[] checkURIs, int segmentSize, int checkSegmentSize, int deductBlocksFromSegments,
        ClientMetadata? cm, long dataLength, ARCHIVE_TYPE? archiveType, COMPRESSOR_TYPE? compressionCodec, long decompressedLength, bool isMetadata,
        HashResult[]? hashes, byte[]? hashThisLayerOnly, long origDataSize, long origCompressedDataSize, int requiredBlocks, int totalBlocks,
        bool topDontCompress, CompatibilityMode topCompatibilityMode, byte splitfileCryptoAlgorithm, byte[]? splitfileCryptoKey,
        bool specifySplitfileKey, int crossSegmentBlocks)
    {
        System.Diagnostics.Debug.Assert(topCompatibilityMode != CompatibilityMode.COMPAT_CURRENT);
        hashCode = RuntimeHelpers.GetHashCode(this);
        this.hashes = hashes;
        this.hashThisLayerOnly = hashThisLayerOnly;
        if (hashThisLayerOnly != null && hashThisLayerOnly.Length != 32) throw new ArgumentException();
        if (isMetadata) documentType = DocumentType.MULTI_LEVEL_METADATA;
        else if (archiveType != null)
        {
            documentType = DocumentType.ARCHIVE_MANIFEST;
            this.archiveType = archiveType;
        }
        else documentType = DocumentType.SIMPLE_REDIRECT;
        splitfile = true;
        splitfileAlgorithm = algo;
        this.dataLength = dataLength;
        this.compressionCodec = compressionCodec;
        splitfileBlocks = dataURIs.Length;
        splitfileCheckBlocks = checkURIs.Length;
        splitfileDataKeys = dataURIs;
        splitfileCheckKeys = checkURIs;
        clientMetadata = cm;
        this.decompressedLength = decompressedLength;
        SetMIMEType(cm != null ? cm.GetMIMEType() : DefaultMIMETypes.DEFAULT_MIME_TYPE);
        if (topCompatibilityMode.Ordinal() < CompatibilityMode.COMPAT_1255.Ordinal())
        {
            if (splitfileCryptoKey != null) throw new ArgumentException();
            if (hashes != null) throw new ArgumentException();
            if (deductBlocksFromSegments != 0) throw new ArgumentException();
            origDataSize = 0;
            origCompressedDataSize = 0;
            requiredBlocks = 0;
            totalBlocks = 0;
            parsedVersion = 0;
        }
        else
        {
            if (splitfileCryptoKey == null) throw new ArgumentException();
            parsedVersion = 1;
        }
        if (origDataSize != 0)
        {
            topSize = origDataSize;
            topCompressedSize = origCompressedDataSize;
            topBlocksRequired = requiredBlocks;
            topBlocksTotal = totalBlocks;
            // Bug for bug compatibility ...
            if (topCompatibilityMode.Ordinal() >= CompatibilityMode.COMPAT_1468.Ordinal())
            {
                this.topDontCompress = topDontCompress;
                this.topCompatibilityMode = topCompatibilityMode;
            }
            else
            {
                this.topDontCompress = false;
                this.topCompatibilityMode = CompatibilityMode.COMPAT_UNKNOWN;
            }
        }
        else
        {
            this.topDontCompress = false;
            this.topCompatibilityMode = CompatibilityMode.COMPAT_UNKNOWN;
        }

        if (parsedVersion == 0)
        {
            splitfileParams = Fields.IntsToBytes([segmentSize, checkSegmentSize]);
        }
        else
        {
            bool deductBlocks = deductBlocksFromSegments != 0;
            short mode;
            int len = 10;
            if (crossSegmentBlocks == 0)
            {
                if (deductBlocks)
                {
                    mode = SPLITFILE_PARAMS_SEGMENT_DEDUCT_BLOCKS;
                    len += 4;
                }
                else mode = SPLITFILE_PARAMS_SIMPLE_SEGMENT;
            }
            else
            {
                mode = SPLITFILE_PARAMS_CROSS_SEGMENT;
                len += 8;
            }
            splitfileParams = new byte[len];
            byte[] b = Fields.ShortToBytes(mode);
            Array.Copy(b, 0, splitfileParams, 0, 2);
            // FIXME (fred) we set the params but we don't include the values in the metadata. We don't set keys either.
            if (mode == SPLITFILE_PARAMS_CROSS_SEGMENT)
                b = Fields.IntsToBytes([segmentSize, checkSegmentSize, deductBlocksFromSegments, crossSegmentBlocks]);
            else if (mode == SPLITFILE_PARAMS_SEGMENT_DEDUCT_BLOCKS)
                b = Fields.IntsToBytes([segmentSize, checkSegmentSize, deductBlocksFromSegments]);
            else
                b = Fields.IntsToBytes([segmentSize, checkSegmentSize]);
            Array.Copy(b, 0, splitfileParams, 2, b.Length);
            splitfileSingleCryptoAlgorithm = splitfileCryptoAlgorithm;
            splitfileSingleCryptoKey = splitfileCryptoKey;
            this.specifySplitfileKey = specifySplitfileKey;
            if (splitfileCryptoKey == null) throw new ArgumentException("Splitfile with parsed version 1 must have a crypto key");
        }
        // FIXME (fred) set up segments?
    }

    /// <summary>Set the MIME type to a string. Compresses it if possible for transit.</summary>
    private void SetMIMEType(string type)
    {
        noMIME = false;
        short s = GetCompressedMIMEType(type);
        if (s >= 0)
        {
            compressedMIME = true;
            compressedMIMEValue = s;
        }
        else compressedMIME = false;
        mimeType = type;
    }

    /// <summary>
    /// Get a compressed MIME type code for the given MIME, or -1. Whether a MIME type is
    /// compressed influences the CHK of the splitfile, so types added to DefaultMIMETypes after
    /// COMPAT_MAX_MIME_SHORT_ID are never compressed.
    /// </summary>
    private static short GetCompressedMIMEType(string type)
    {
        short s = DefaultMIMETypes.ByName(type);
        return s <= DefaultMIMETypes.COMPAT_MAX_MIME_SHORT_ID ? s : (short)-1;
    }

    /// <summary>Write the data to a byte array.</summary>
    /// <exception cref="MetadataUnresolvedException"/>
    public byte[] WriteToByteArray()
    {
        var baos = new MemoryStream();
        var dos = new DataOutputStream(baos);
        try
        {
            WriteTo(dos);
            dos.Flush();
        }
        catch (IOException e)
        {
            throw new InvalidOperationException("Could not write to byte array: " + e, e);
        }
        return baos.ToArray();
    }

    public long WrittenLength()
    {
        var cos = new CountedOutputStream(new NullOutputStream());
        DataOutputStream? dos = null;
        try
        {
            dos = new DataOutputStream(cos);
            WriteTo(dos);
            dos.Flush();
        }
        catch (IOException e)
        {
            throw new InvalidOperationException("Could not write to CountedOutputStream: " + e, e);
        }
        finally
        {
            if (dos != null) Closer.Close(dos);
            Closer.Close(cos);
        }
        return cos.Written();
    }

    /// <summary>Read a key using the current settings.</summary>
    private FreenetURI ReadKey(DataInputStream dis)
    {
        if (fullKeys) return FreenetURI.ReadFullBinaryKeyWithLength(dis);
        return new ClientCHK(dis).GetURI();
    }

    /// <summary>Write a key using the current settings.</summary>
    private void WriteKey(DataOutputStream dos, FreenetURI freenetURI)
    {
        if (fullKeys)
        {
            freenetURI.WriteFullBinaryKeyWithLength(dos);
        }
        else
        {
            string[]? meta = freenetURI.GetAllMetaStrings();
            if (meta != null && meta.Length > 0) throw new MalformedURLException("Not a plain CHK");
            BaseClientKey key = BaseClientKey.GetBaseKey(freenetURI);
            if (key is ClientCHK chk) chk.WriteRawBinaryKey(dos);
            else throw new ArgumentException("Full keys must be enabled to write non-CHKs");
        }
    }

    private void WriteCHK(DataOutputStream dos, ClientCHK chk)
    {
        if (fullKeys) throw new NotSupportedException("Full keys not supported on splitfiles");
        chk.WriteRawBinaryKey(dos);
    }

    /// <summary>Is a manifest?</summary>
    public bool IsSimpleManifest() => documentType == DocumentType.SIMPLE_MANIFEST;

    /// <summary>Get the sub-document in a manifest file with the given name.</summary>
    public Metadata? GetDocument(string name) => manifestEntries!.Get(name);

    /// <summary>Return and remove a specific document.</summary>
    public Metadata? GrabDocument(string name) => manifestEntries!.Remove(name, out var m) ? m : null;

    /// <summary>The default document is the one which has an empty name.</summary>
    public Metadata? GetDefaultDocument() => GetDocument("");

    /// <summary>Return and remove the default document.</summary>
    public Metadata? GrabDefaultDocument() => GrabDocument("");

    /// <summary>Get all documents in the manifest (ignores default doc).</summary>
    public JavaHashMap<string, Metadata> GetDocuments()
    {
        var docs = new JavaHashMap<string, Metadata>();
        foreach (var entry in manifestEntries!)
            if (entry.Key.Length != 0) docs.Put(entry.Key, entry.Value);
        return docs;
    }

    /// <summary>Does the metadata point to a single URI?</summary>
    public bool IsSingleFileRedirect() =>
        !splitfile && (documentType == DocumentType.SIMPLE_REDIRECT || documentType == DocumentType.MULTI_LEVEL_METADATA ||
                       documentType == DocumentType.ARCHIVE_MANIFEST);

    /// <summary>Return the single target of this URI.</summary>
    public FreenetURI? GetSingleTarget() => simpleRedirectKey;

    /// <summary>Is this an archive manifest?</summary>
    public bool IsArchiveManifest() => documentType == DocumentType.ARCHIVE_MANIFEST;

    /// <summary>Is this an archive internal metadata redirect?</summary>
    public bool IsArchiveMetadataRedirect() => documentType == DocumentType.ARCHIVE_METADATA_REDIRECT;

    /// <summary>Is this an archive internal redirect?</summary>
    public bool IsArchiveInternalRedirect() => documentType == DocumentType.ARCHIVE_INTERNAL_REDIRECT;

    /// <summary>Return the name of the document referred to in the archive, if this is an archive internal redirect.</summary>
    public string GetArchiveInternalName()
    {
        if (documentType != DocumentType.ARCHIVE_INTERNAL_REDIRECT && documentType != DocumentType.ARCHIVE_METADATA_REDIRECT) throw new ArgumentException();
        return targetName!;
    }

    /// <summary>Return the name of the document referred to in the dir, if this is a symbolic short link.</summary>
    public string GetSymbolicShortlinkTargetName()
    {
        if (documentType != DocumentType.SYMBOLIC_SHORTLINK) throw new ArgumentException();
        return targetName!;
    }

    /// <summary>Return the client metadata (MIME type etc).</summary>
    public ClientMetadata? GetClientMetadata() => clientMetadata;

    /// <summary>Is this a splitfile manifest?</summary>
    public bool IsSplitfile() => splitfile;

    /// <summary>Is this a simple splitfile?</summary>
    public bool IsSimpleSplitfile() => splitfile && documentType == DocumentType.SIMPLE_REDIRECT;

    /// <summary>Is multi-level/indirect metadata?</summary>
    public bool IsMultiLevelMetadata() => documentType == DocumentType.MULTI_LEVEL_METADATA;

    /// <summary>What kind of archive is it?</summary>
    public ARCHIVE_TYPE? GetArchiveType() => archiveType;

    /// <summary>Change the document type to a simple redirect. Used by the archive code to fetch split archive manifests.</summary>
    public void SetSimpleRedirect() => documentType = DocumentType.SIMPLE_REDIRECT;

    /// <summary>Is this a simple redirect? (for KeyExplorer)</summary>
    public bool IsSimpleRedirect() => documentType == DocumentType.SIMPLE_REDIRECT;

    /// <summary>Is noMime enabled? (for KeyExplorer)</summary>
    public bool IsNoMimeEnabled() => noMIME;

    /// <summary>Get the resolved name (".metadata-N") (for KeyExplorer).</summary>
    public string? GetResolvedName() => resolvedName;

    /// <summary>Is this a symbolic shortlink?</summary>
    public bool IsSymbolicShortlink() => documentType == DocumentType.SYMBOLIC_SHORTLINK;

    /// <summary>Write the metadata as binary.</summary>
    /// <exception cref="IOException"/>
    /// <exception cref="MetadataUnresolvedException"/>
    public void WriteTo(DataOutputStream dos)
    {
        dos.WriteLong(FREENET_METADATA_MAGIC);
        dos.WriteShort(parsedVersion); // version
        dos.WriteByte(documentType.code);
        bool hasTopBlocks = topBlocksRequired != 0 || topBlocksTotal != 0 || topSize != 0 || topCompressedSize != 0 || topCompatibilityMode != CompatibilityMode.COMPAT_UNKNOWN;
        if (HaveFlags())
        {
            short flags = 0;
            if (splitfile) flags |= FLAGS_SPLITFILE;
            if (dbr) flags |= FLAGS_DBR;
            if (noMIME) flags |= FLAGS_NO_MIME;
            if (compressedMIME) flags |= FLAGS_COMPRESSED_MIME;
            if (extraMetadata) flags |= FLAGS_EXTRA_METADATA;
            if (fullKeys) flags |= FLAGS_FULL_KEYS;
            if (compressionCodec != null) flags |= FLAGS_COMPRESSED;
            if (hashes != null) flags |= FLAGS_HASHES;
            if (hasTopBlocks)
            {
                System.Diagnostics.Debug.Assert(parsedVersion >= 1);
                flags |= FLAGS_TOP_SIZE;
            }
            if (specifySplitfileKey) flags |= FLAGS_SPECIFY_SPLITFILE_KEY;
            if (hashThisLayerOnly != null) flags |= FLAGS_HASH_THIS_LAYER;
            dos.WriteShort(flags);
            if (hashes != null) HashResult.Write(hashes, dos);
            if (hashThisLayerOnly != null) dos.Write(hashThisLayerOnly);
        }

        if (hasTopBlocks)
        {
            dos.WriteLong(topSize);
            dos.WriteLong(topCompressedSize);
            dos.WriteInt(topBlocksRequired);
            dos.WriteInt(topBlocksTotal);
            dos.WriteBoolean(topDontCompress);
            dos.WriteShort(topCompatibilityMode.code);
        }

        if (documentType == DocumentType.ARCHIVE_MANIFEST)
            dos.WriteShort(archiveType!.metadataID);

        if (splitfile)
        {
            if (parsedVersion >= 1)
            {
                // Splitfile single crypto key.
                dos.WriteByte(splitfileSingleCryptoAlgorithm);
                if (specifySplitfileKey || hashes == null || hashes.Length == 0 || !HashResult.Contains(hashes, HashType.SHA256))
                    dos.Write(splitfileSingleCryptoKey!);
            }
            dos.WriteLong(dataLength);
        }

        if (compressionCodec != null)
        {
            dos.WriteShort(compressionCodec.metadataID);
            dos.WriteLong(decompressedLength);
        }

        if (!noMIME)
        {
            if (compressedMIME)
            {
                int x = compressedMIMEValue;
                if (hasCompressedMIMEParams) x |= 32768;
                dos.WriteShort((short)x);
                if (hasCompressedMIMEParams) dos.WriteShort(compressedMIMEParams);
            }
            else
            {
                byte[] data = Encoding.UTF8.GetBytes(mimeType!);
                if (data.Length > 255) throw new InvalidOperationException("MIME type too long: " + data.Length + " bytes: " + mimeType);
                dos.WriteByte((byte)data.Length);
                dos.Write(data);
            }
        }

        if (dbr) throw new NotSupportedException("No DBR support yet");

        if (extraMetadata) throw new NotSupportedException("No extra metadata support yet");

        if (!splitfile && (documentType == DocumentType.SIMPLE_REDIRECT || documentType == DocumentType.ARCHIVE_MANIFEST))
        {
            WriteKey(dos, simpleRedirectKey!);
        }
        else if (splitfile)
        {
            dos.WriteShort(splitfileAlgorithm!.code);
            if (splitfileParams != null)
            {
                dos.WriteInt(splitfileParams.Length);
                dos.Write(splitfileParams);
            }
            else dos.WriteInt(0);

            dos.WriteInt(splitfileBlocks);
            dos.WriteInt(splitfileCheckBlocks);
            if (segments != null)
            {
                for (int i = 0; i < segmentCount; i++) segments[i].WriteKeys(dos, false);
                for (int i = 0; i < segmentCount; i++) segments[i].WriteKeys(dos, true);
            }
            else if (splitfileSingleCryptoKey == null)
            {
                for (int i = 0; i < splitfileBlocks; i++) WriteCHK(dos, splitfileDataKeys![i]);
                for (int i = 0; i < splitfileCheckBlocks; i++) WriteCHK(dos, splitfileCheckKeys![i]);
            }
            else
            {
                for (int i = 0; i < splitfileBlocks; i++) dos.Write(splitfileDataKeys![i].GetRoutingKey());
                for (int i = 0; i < splitfileCheckBlocks; i++) dos.Write(splitfileCheckKeys![i].GetRoutingKey());
            }
        }

        if (documentType == DocumentType.SIMPLE_MANIFEST)
        {
            dos.WriteInt(manifestEntries!.Count);
            bool kill = false;
            LinkedList<Metadata>? unresolvedMetadata = null;
            foreach (var entry in manifestEntries)
            {
                string name = entry.Key;
                byte[] nameData = Encoding.UTF8.GetBytes(name);
                if (nameData.Length > short.MaxValue) throw new ArgumentException("Manifest name too long");
                dos.WriteShort(nameData.Length);
                dos.Write(nameData);
                Metadata meta = entry.Value;
                try
                {
                    byte[] data = meta.WriteToByteArray();
                    if (data.Length > MAX_SIZE_IN_MANIFEST)
                    {
                        FreenetURI? uri = meta.resolvedURI;
                        string? n = meta.resolvedName;
                        if (uri != null)
                        {
                            meta = new Metadata(DocumentType.SIMPLE_REDIRECT, null, null, uri, null);
                            data = meta.WriteToByteArray();
                        }
                        else if (n != null)
                        {
                            meta = new Metadata(DocumentType.ARCHIVE_METADATA_REDIRECT, n);
                            data = meta.WriteToByteArray();
                        }
                        else
                        {
                            kill = true;
                            (unresolvedMetadata ??= new LinkedList<Metadata>()).AddLast(meta);
                        }
                    }
                    // Like Java, an oversized unresolved entry is still written (truncated length); the
                    // exception thrown below discards the output anyway.
                    dos.WriteShort(data.Length);
                    dos.Write(data);
                }
                catch (MetadataUnresolvedException e)
                {
                    unresolvedMetadata ??= new LinkedList<Metadata>();
                    foreach (Metadata m in e.mustResolve) unresolvedMetadata.AddFirst(m);
                    kill = true;
                }
            }
            if (kill)
                throw new MetadataUnresolvedException(unresolvedMetadata!.ToArray(), "Manifest data too long and not resolved");
        }

        if (documentType == DocumentType.ARCHIVE_INTERNAL_REDIRECT || documentType == DocumentType.ARCHIVE_METADATA_REDIRECT || documentType == DocumentType.SYMBOLIC_SHORTLINK)
        {
            byte[] data = Encoding.UTF8.GetBytes(targetName!);
            if (data.Length > short.MaxValue) throw new ArgumentException("Archive internal redirect name too long");
            dos.WriteShort(data.Length);
            dos.Write(data);
        }
    }

    /// <summary>Has this metadata flags?</summary>
    public bool HaveFlags() =>
        documentType == DocumentType.SIMPLE_REDIRECT || documentType == DocumentType.MULTI_LEVEL_METADATA
        || documentType == DocumentType.ARCHIVE_MANIFEST || documentType == DocumentType.ARCHIVE_INTERNAL_REDIRECT
        || documentType == DocumentType.ARCHIVE_METADATA_REDIRECT || documentType == DocumentType.SYMBOLIC_SHORTLINK;

    /// <summary>Get the splitfile type.</summary>
    public SplitfileAlgorithm? GetSplitfileType() => splitfileAlgorithm;

    public ClientCHK[]? GetSplitfileDataKeys() => splitfileDataKeys;

    public ClientCHK[]? GetSplitfileCheckKeys() => splitfileCheckKeys;

    public bool IsCompressed() => compressionCodec != null;

    public COMPRESSOR_TYPE? GetCompressionCodec() => compressionCodec;

    public long DataLength() => dataLength;

    public byte[]? SplitfileParams() => splitfileParams;

    public long UncompressedDataLength() => decompressedLength;

    public FreenetURI? GetResolvedURI() => resolvedURI;

    public void Resolve(FreenetURI uri) => resolvedURI = uri;

    public void Resolve(string name) => resolvedName = name;

    public IRandomAccessBucket ToBucket(IBucketFactory bf)
    {
        IRandomAccessBucket b = bf.MakeBucket(-1);
        DataOutputStream? dos = null;
        bool success = false;
        try
        {
            dos = new DataOutputStream(b.GetOutputStream());
            WriteTo(dos);
            dos.Dispose();
            dos = null;
            b.SetReadOnly(); // Must be after dos.close()
            success = true;
            return b;
        }
        finally
        {
            if (dos != null) Closer.Close(dos);
            if (!success) b.Free();
        }
    }

    public bool IsResolved() => resolvedURI != null || resolvedName != null;

    public void SetArchiveManifest()
    {
        archiveType = ARCHIVE_TYPE.GetArchiveType(clientMetadata!.GetMIMEType());
        clientMetadata.Clear();
        documentType = DocumentType.ARCHIVE_MANIFEST;
    }

    public string? GetMIMEType() => clientMetadata?.GetMIMEType();

    public void ClearSplitfileKeys()
    {
        splitfileDataKeys = null;
        splitfileCheckKeys = null;
        segments = null;
    }

    public int CountDocuments() => manifestEntries!.Count;

    /// <summary>
    /// Helper for composing manifests; a replacement for MkRedirectionManifestWithMetadata, used in BaseManifestPutter.
    /// </summary>
    public class SimpleManifestComposer
    {
        private Metadata? m;

        /// <summary>Create a new compose helper (an empty dir).</summary>
        public SimpleManifestComposer()
        {
            m = new Metadata
            {
                documentType = DocumentType.SIMPLE_MANIFEST,
                noMIME = true,
                manifestEntries = new JavaHashMap<string, Metadata>(),
            };
        }

        /// <summary>Add an item to the manifest.</summary>
        public void AddItem(string name, Metadata item)
        {
            if (name == null || item == null) throw new NullReferenceException();
            if (m == null) throw new InvalidOperationException("You can't call it after getMetadata()");
            if (m.manifestEntries!.ContainsKey(name)) throw new InvalidOperationException("You can't add a item twice: '" + name + "'");
            m.manifestEntries.Put(name, item);
        }

        /// <summary>Stop editing and return the metadata object (read only after this).</summary>
        public Metadata? GetMetadata()
        {
            Metadata? result = m;
            m = null;
            return result;
        }
    }

    public string Dump()
    {
        var sb = new StringBuilder();
        Dump(0, sb);
        return sb.ToString();
    }

    public void Dump(int indent, StringBuilder sb)
    {
        Dumpline(indent, sb, "");
        Dumpline(indent, sb, "Document type: " + documentType);
        Dumpline(indent, sb, "Flags: sf=" + B(splitfile) + " dbr=" + B(dbr) + " noMIME=" + B(noMIME) + " cmime=" + B(compressedMIME) + " extra=" + B(extraMetadata) + " fullkeys=" + B(fullKeys));
        if (archiveType != null) Dumpline(indent, sb, "Archive type: " + archiveType);
        if (compressionCodec != null) Dumpline(indent, sb, "Compression codec: " + compressionCodec);
        if (simpleRedirectKey != null) Dumpline(indent, sb, "Simple redirect: " + simpleRedirectKey);
        if (splitfile)
        {
            Dumpline(indent, sb, "Splitfile algorithm: " + splitfileAlgorithm);
            Dumpline(indent, sb, "Splitfile blocks: " + splitfileBlocks);
            Dumpline(indent, sb, "Splitfile blocks: " + splitfileCheckBlocks);
        }
        if (targetName != null) Dumpline(indent, sb, "Target name: " + targetName);

        if (manifestEntries != null)
        {
            foreach (var entry in manifestEntries)
            {
                Dumpline(indent, sb, "Entry: " + entry.Key + ":");
                entry.Value.Dump(indent + 1, sb);
            }
        }
    }

    private static string B(bool b) => b ? "true" : "false";

    private static void Dumpline(int indent, StringBuilder sb, string s)
    {
        sb.Append(' ', indent);
        sb.Append(s);
        sb.Append('\n');
    }

    /// <summary>Casts the given object to a string-keyed map (Java's forceMap).</summary>
    public static IDictionary<string, object> ForceMap(object o) => (IDictionary<string, object>)o;

    public short GetParsedVersion() => parsedVersion;

    public bool HasTopData() => topSize != 0 || topCompressedSize != 0 || topBlocksRequired != 0 || topBlocksTotal != 0;

    public HashResult[]? GetHashes() => hashes;

    /// <summary>If there is a custom (not computed from hashes) splitfile key, return it. Else return null.</summary>
    public byte[]? GetCustomSplitfileKey() => specifySplitfileKey ? splitfileSingleCryptoKey : null;

    public byte[]? GetSplitfileCryptoKey() => splitfileSingleCryptoKey;

    public byte[]? GetHashThisLayerOnly() => hashThisLayerOnly;

    public byte GetSplitfileCryptoAlgorithm() => splitfileSingleCryptoAlgorithm;

    public CompatibilityMode GetTopCompatibilityMode() => topCompatibilityMode;

    public bool GetTopDontCompress() => topDontCompress;

    public short GetTopCompatibilityCode() => topCompatibilityMode.code;

    public CompatibilityMode GetMinCompatMode() => minCompatMode;

    public CompatibilityMode GetMaxCompatMode() => maxCompatMode;

    public int GetCrossCheckBlocks() => crossCheckBlocks;

    public int GetCheckBlocksPerSegment() => checkBlocksPerSegment;

    public int GetDataBlocksPerSegment() => blocksPerSegment;

    public int GetSegmentCount() => segmentCount;

    /// <summary>FIXME (fred) gross hack due to database/memory issues... remove and make segments final.</summary>
    public SplitFileSegmentKeys[]? GrabSegmentKeys()
    {
        lock (this)
        {
            if (segments == null && splitfileDataKeys != null && splitfileCheckKeys != null)
                throw new FetchException(FetchExceptionMode.INTERNAL_ERROR, "Please restart the download, need to re-parse metadata due to internal changes");
            SplitFileSegmentKeys[]? segs = segments;
            segments = null;
            return segs;
        }
    }

    public SplitFileSegmentKeys[]? GetSegmentKeys()
    {
        lock (this)
        {
            if (segments == null && splitfileDataKeys != null && splitfileCheckKeys != null)
                throw new FetchException(FetchExceptionMode.INTERNAL_ERROR, "Please restart the download, need to re-parse metadata due to internal changes");
            return segments;
        }
    }

    public int GetDeductBlocksFromSegments() => deductBlocksFromSegments;

    /// <summary>Return a best-guess compatibility mode, guaranteed not to be COMPAT_UNKNOWN or COMPAT_CURRENT.</summary>
    public CompatibilityMode GuessCompatibilityMode()
    {
        CompatibilityMode mode = GetTopCompatibilityMode();
        if (mode != CompatibilityMode.COMPAT_UNKNOWN) return mode;
        CompatibilityMode min = minCompatMode;
        CompatibilityMode max = maxCompatMode;
        if (max == CompatibilityMode.COMPAT_CURRENT) max = CompatibilityMode.Latest();
        if (min == max) return min;
        if (min == CompatibilityMode.COMPAT_UNKNOWN && max != CompatibilityMode.COMPAT_UNKNOWN) return max;
        if (max == CompatibilityMode.COMPAT_UNKNOWN && min != CompatibilityMode.COMPAT_UNKNOWN) return min;
        return max;
    }

    public static bool IsValidSplitfileCryptoAlgorithm(byte cryptoAlgorithm) =>
        cryptoAlgorithm == 0 || Key.IsValidCryptoAlgorithm(cryptoAlgorithm);
}
