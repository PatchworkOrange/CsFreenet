using Freenet.Node;
using Freenet.Support.Api;
using Freenet.Support.Compress;
using Freenet.Client.Events;
using Freenet.Client.OnionFec;
using Freenet.Compat;
using Freenet.Support;

namespace Freenet.Client;

/// <summary>Splitfile algorithms (Metadata.SplitfileAlgorithm). The codes go into metadata.</summary>
public sealed class SplitfileAlgorithm : JavaEnum<SplitfileAlgorithm>
{
    private static readonly List<SplitfileAlgorithm> all = [];

    public static readonly SplitfileAlgorithm NONREDUNDANT = new(0, nameof(NONREDUNDANT));
    public static readonly SplitfileAlgorithm ONION_STANDARD = new(1, nameof(ONION_STANDARD));

    public readonly short code;

    private SplitfileAlgorithm(short code, string name) : base(code, name)
    {
        this.code = code;
        all.Add(this);
    }

    public static IReadOnlyList<SplitfileAlgorithm> Values() => all;

    public static SplitfileAlgorithm GetByCode(short s)
    {
        if (s < 0 || s >= all.Count) throw new ArgumentException("Bad splitfile code");
        return all[s];
    }
}

/// <summary>Settings for an insert.</summary>
public class InsertContext : ICloneable
{
    public bool dontCompress;
    private SplitfileAlgorithm splitfileAlgo;
    public int maxInsertRetries;
    /// <summary>Number of consecutive RNFs that count as success (-1 on large networks).</summary>
    public int consecutiveRNFsCountAsSuccess;
    public int splitfileSegmentDataBlocks;
    public int splitfileSegmentCheckBlocks;
    public readonly IClientEventProducer eventProducer;
    /// <summary>Can this insert write to the client cache?</summary>
    public bool canWriteClientCache;
    /// <summary>Compressors to try, e.g. "GZIP,BZIP2" (null for the default).</summary>
    public string? compressorDescriptor;
    public bool forkOnCacheable;
    /// <summary>Extra inserts for a single block inserted on its own.</summary>
    public int extraInsertsSingleBlock;
    /// <summary>Extra inserts for a block inserted above a splitfile.</summary>
    public int extraInsertsSplitfileHeaderBlock;
    public bool localRequestOnly;
    /// <summary>Don't insert USK date hints.</summary>
    public bool ignoreUSKDatehints;
    private CompatibilityMode realCompatMode;
    public bool getCHKOnly;
    public bool earlyEncode;

    /// <summary>
    /// Compatibility modes. Codes are stored in metadata and persistent requests; modes after
    /// COMPAT_CURRENT are comparable by ordinal.
    /// </summary>
    public sealed class CompatibilityMode : JavaEnum<CompatibilityMode>, IComparable<CompatibilityMode>
    {
        private static readonly List<CompatibilityMode> values = [];
        private static readonly Dictionary<short, CompatibilityMode> modesByCode = new();

        public static readonly CompatibilityMode COMPAT_UNKNOWN = new(0, nameof(COMPAT_UNKNOWN));
        public static readonly CompatibilityMode COMPAT_CURRENT = new(1, nameof(COMPAT_CURRENT));
        public static readonly CompatibilityMode COMPAT_1250_EXACT = new(2, nameof(COMPAT_1250_EXACT));
        public static readonly CompatibilityMode COMPAT_1250 = new(3, nameof(COMPAT_1250));
        public static readonly CompatibilityMode COMPAT_1251 = new(4, nameof(COMPAT_1251));
        public static readonly CompatibilityMode COMPAT_1255 = new(5, nameof(COMPAT_1255));
        public static readonly CompatibilityMode COMPAT_1416 = new(6, nameof(COMPAT_1416));
        public static readonly CompatibilityMode COMPAT_1468 = new(7, nameof(COMPAT_1468));

        public static readonly CompatibilityMode COMPAT_DEFAULT = COMPAT_CURRENT;

        public readonly short code;

        private CompatibilityMode(short code, string name) : base(values.Count, name)
        {
            this.code = code;
            if (modesByCode.ContainsKey(code)) throw new InvalidOperationException("Duplicated code!");
            modesByCode[code] = this;
            values.Add(this);
        }

        public static IReadOnlyList<CompatibilityMode> Values() => values;

        /// <summary>The newest mode. Inserts convert to a specific mode as soon as possible.</summary>
        public static CompatibilityMode Latest() => values[^1];

        public CompatibilityMode Intern() => this == COMPAT_CURRENT ? Latest() : this;

        public static CompatibilityMode ByCode(short code) =>
            modesByCode.TryGetValue(code, out CompatibilityMode? m) ? m : throw new ArgumentException();

        public static bool HasCode(short min) => modesByCode.ContainsKey(min);

        public static bool MaybeFutureCode(short code) => code > Latest().code;

        public static CompatibilityMode ValueOf(string name) =>
            values.FirstOrDefault(v => v.Name() == name) ?? throw new ArgumentException("No enum constant " + name);

        public int CompareTo(CompatibilityMode? other) => Ordinal().CompareTo(other!.Ordinal());
    }

    public CompatibilityMode GetCompatibilityMode() => realCompatMode;

    public long GetCompatibilityCode() => realCompatMode.Ordinal();

    public void SetCompatibilityMode(CompatibilityMode mode) => realCompatMode = mode.Intern();

    public InsertContext(int maxRetries, int rnfsToSuccess, int splitfileSegmentDataBlocks, int splitfileSegmentCheckBlocks, IClientEventProducer eventProducer,
        bool canWriteClientCache, bool forkOnCacheable, bool localRequestOnly, string? compressorDescriptor, int extraInsertsSingleBlock,
        int extraInsertsSplitfileHeaderBlock, CompatibilityMode compatibilityMode)
    {
        dontCompress = false;
        splitfileAlgo = SplitfileAlgorithm.ONION_STANDARD;
        consecutiveRNFsCountAsSuccess = rnfsToSuccess;
        maxInsertRetries = maxRetries;
        this.eventProducer = eventProducer;
        this.splitfileSegmentDataBlocks = splitfileSegmentDataBlocks;
        this.splitfileSegmentCheckBlocks = splitfileSegmentCheckBlocks;
        this.canWriteClientCache = canWriteClientCache;
        this.forkOnCacheable = forkOnCacheable;
        this.compressorDescriptor = compressorDescriptor;
        this.extraInsertsSingleBlock = extraInsertsSingleBlock;
        this.extraInsertsSplitfileHeaderBlock = extraInsertsSplitfileHeaderBlock;
        realCompatMode = compatibilityMode.Intern();
        this.localRequestOnly = localRequestOnly;
        ignoreUSKDatehints = false;
    }

    public InsertContext(InsertContext ctx, SimpleEventProducer producer)
    {
        dontCompress = ctx.dontCompress;
        splitfileAlgo = ctx.splitfileAlgo;
        consecutiveRNFsCountAsSuccess = ctx.consecutiveRNFsCountAsSuccess;
        maxInsertRetries = ctx.maxInsertRetries;
        eventProducer = producer;
        splitfileSegmentDataBlocks = ctx.splitfileSegmentDataBlocks;
        splitfileSegmentCheckBlocks = ctx.splitfileSegmentCheckBlocks;
        compressorDescriptor = ctx.compressorDescriptor;
        forkOnCacheable = ctx.forkOnCacheable;
        extraInsertsSingleBlock = ctx.extraInsertsSingleBlock;
        extraInsertsSplitfileHeaderBlock = ctx.extraInsertsSplitfileHeaderBlock;
        realCompatMode = ctx.realCompatMode;
        localRequestOnly = ctx.localRequestOnly;
        ignoreUSKDatehints = ctx.ignoreUSKDatehints;
        canWriteClientCache = ctx.canWriteClientCache;
    }

    public InsertContext Clone() => (InsertContext)MemberwiseClone();

    object ICloneable.Clone() => Clone();

    public override int GetHashCode()
    {
        const int prime = 31;
        int result = 1;
        unchecked
        {
            result = prime * result + (canWriteClientCache ? 1231 : 1237);
            result = prime * result + realCompatMode.Ordinal();
            result = prime * result + (compressorDescriptor == null ? 0 : Java.StringHashCode(compressorDescriptor));
            result = prime * result + consecutiveRNFsCountAsSuccess;
            result = prime * result + (dontCompress ? 1231 : 1237);
            // eventProducer is ignored.
            result = prime * result + extraInsertsSingleBlock;
            result = prime * result + extraInsertsSplitfileHeaderBlock;
            result = prime * result + (forkOnCacheable ? 1231 : 1237);
            result = prime * result + (ignoreUSKDatehints ? 1231 : 1237);
            result = prime * result + (localRequestOnly ? 1231 : 1237);
            result = prime * result + maxInsertRetries;
            result = prime * result + splitfileAlgo.code;
            result = prime * result + splitfileSegmentCheckBlocks;
            result = prime * result + splitfileSegmentDataBlocks;
        }
        return result;
    }

    /// <summary>
    /// Java compares the obsolete <c>compatibilityMode</c> long field (always 0 after loading) here,
    /// so two contexts with different modes compare equal there; this compares the actual mode.
    /// </summary>
    public override bool Equals(object? obj)
    {
        if (ReferenceEquals(this, obj)) return true;
        if (obj is not InsertContext other || other.GetType() != GetType()) return false;
        return canWriteClientCache == other.canWriteClientCache && realCompatMode == other.realCompatMode &&
            compressorDescriptor == other.compressorDescriptor && consecutiveRNFsCountAsSuccess == other.consecutiveRNFsCountAsSuccess &&
            dontCompress == other.dontCompress && extraInsertsSingleBlock == other.extraInsertsSingleBlock &&
            extraInsertsSplitfileHeaderBlock == other.extraInsertsSplitfileHeaderBlock && forkOnCacheable == other.forkOnCacheable &&
            ignoreUSKDatehints == other.ignoreUSKDatehints && localRequestOnly == other.localRequestOnly && maxInsertRetries == other.maxInsertRetries &&
            splitfileAlgo == other.splitfileAlgo && splitfileSegmentCheckBlocks == other.splitfileSegmentCheckBlocks &&
            splitfileSegmentDataBlocks == other.splitfileSegmentDataBlocks;
    }

    public SplitfileAlgorithm GetSplitfileAlgorithm() => splitfileAlgo;
}

/// <summary>Stores the metadata that the client might actually be interested in (the MIME type).</summary>
public class ClientMetadata : ICloneable
{
    private string? mimeType;

    public ClientMetadata()
    {
        mimeType = null;
    }

    public ClientMetadata(string? mime)
    {
        mimeType = mime == null ? null : string.Intern(mime);
    }

    private ClientMetadata(DataInputStream dis)
    {
        int magic = dis.ReadInt();
        if (magic != MAGIC) throw new MetadataParseException("Bad magic value in ClientMetadata");
        short version = dis.ReadShort();
        if (version != VERSION) throw new MetadataParseException("Unrecognised version " + version + " in ClientMetadata");
        bool hasMIMEType = dis.ReadBoolean();
        mimeType = hasMIMEType ? dis.ReadUTF() : null;
    }

    public static ClientMetadata Construct(DataInputStream dis) => new(dis);

    /// <summary>The document MIME type, or the default if none is set.</summary>
    public string GetMIMEType() => string.IsNullOrEmpty(mimeType) ? DefaultMIMETypes.DEFAULT_MIME_TYPE : mimeType;

    /// <summary>Merges the given metadata, without overwriting what is already set.</summary>
    public void MergeNoOverwrite(ClientMetadata clientMetadata)
    {
        if (string.IsNullOrEmpty(mimeType)) mimeType = clientMetadata.mimeType;
    }

    public bool IsTrivial() => string.IsNullOrEmpty(mimeType);

    public ClientMetadata Clone() => (ClientMetadata)MemberwiseClone();

    object ICloneable.Clone() => Clone();

    public override string ToString() => GetMIMEType();

    public void Clear() => mimeType = null;

    /// <summary>
    /// Java returns <c>s.substring(i)</c>, i.e. the parameters (";charset=..."), not the type
    /// without them, despite the name. Kept as in Java.
    /// </summary>
    public string? GetMIMETypeNoParams()
    {
        string? s = mimeType;
        if (s == null) return null;
        int i = s.IndexOf(';');
        if (i > -1) s = s.Substring(i);
        return s;
    }

    public void WriteTo(DataOutputStream dos)
    {
        dos.WriteInt(MAGIC);
        dos.WriteShort(VERSION);
        if (mimeType == null)
        {
            dos.WriteBoolean(false);
        }
        else
        {
            dos.WriteBoolean(true);
            dos.WriteUTF(mimeType);
        }
    }

    private const int VERSION = 1;
    private const int MAGIC = 0x021441fe8;
}

/// <summary>A forward error correction codec for splitfile segments.</summary>
public abstract class FECCodec
{
    /// <summary>Minimum memory for encoding/decoding.</summary>
    public const long MIN_MEMORY_ALLOCATION = 8 * 1024 * 1024 + 256 * 1024;

    /// <summary>The maximum number of data and check blocks in a segment.</summary>
    public const int MAX_TOTAL_BLOCKS_PER_SEGMENT = 256;

    public abstract long MaxMemoryOverheadDecode(int dataBlocks, int checkBlocks);

    public abstract long MaxMemoryOverheadEncode(int dataBlocks, int checkBlocks);

    /// <summary>
    /// Decodes in place: the missing data blocks are filled in. All blocks must be blockLength long
    /// (the last data block padded).
    /// </summary>
    public abstract void Decode(byte[][] dataBlocks, byte[][] checkBlocks, bool[] dataBlocksPresent, bool[] checkBlocksPresent, int blockLength);

    /// <summary>Encodes the check blocks that are not yet present.</summary>
    public abstract void Encode(byte[][] dataBlocks, byte[][] checkBlocks, bool[] checkBlocksPresent, int blockLength);

    public static FECCodec? GetInstance(SplitfileAlgorithm splitfileType)
    {
        if (splitfileType == SplitfileAlgorithm.NONREDUNDANT) return null;
        if (splitfileType == SplitfileAlgorithm.ONION_STANDARD) return new OnionFECCodec();
        throw new ArgumentException();
    }

    /// <summary>The number of check blocks for a segment with this many data blocks.</summary>
    public abstract int GetCheckBlocks(int dataBlocks, InsertContext.CompatibilityMode cmode);
}

/// <summary>The Onion (Vandermonde Reed-Solomon) FEC codec.</summary>
public class OnionFECCodec : FECCodec
{
    public override void Decode(byte[][] dataBlocks, byte[][] checkBlocks, bool[] dataBlocksPresent, bool[] checkBlocksPresent, int blockLength)
    {
        int k = dataBlocks.Length;
        int n = dataBlocks.Length + checkBlocks.Length;
        PureCode codec = GetCodec(k, n);
        int[] blockNumbers = new int[k];
        var buffers = new FecBuffer?[k];
        // The data blocks are already in the correct positions.
        for (int i = 0; i < dataBlocks.Length; i++)
        {
            if (dataBlocks[i].Length != blockLength) throw new ArgumentException();
            if (!dataBlocksPresent[i]) continue;
            buffers[i] = new FecBuffer(dataBlocks[i], 0, blockLength);
            blockNumbers[i] = i;
        }
        int target = 0;
        // Fill in the gaps with the check blocks.
        for (int i = 0; i < checkBlocks.Length; i++)
        {
            if (!checkBlocksPresent[i]) continue;
            if (checkBlocks[i].Length != blockLength) throw new ArgumentException();
            while (target < dataBlocks.Length && buffers[target] != null) target++; // Scan for a slot.
            if (target >= dataBlocks.Length) continue;
            // Decode into the slot for the relevant data block, starting from the check block's data.
            buffers[target] = new FecBuffer(dataBlocks[target]);
            blockNumbers[target] = i + dataBlocks.Length;
            Array.Copy(checkBlocks[i], 0, dataBlocks[target], 0, blockLength);
        }
        codec.Decode(buffers!, blockNumbers);
    }

    private static readonly object codecLock = new();
    private static readonly LRUMap<CodecKey, WeakReference<PureCode>> recentlyUsedCodecs = LRUMap<CodecKey, WeakReference<PureCode>>.CreateSafeMap();

    /// <summary>Codecs are cached (Java uses SoftReferences; here weak references in a small LRU).</summary>
    private static PureCode GetCodec(int k, int n)
    {
        lock (codecLock)
        {
            var key = new CodecKey(k, n);
            WeakReference<PureCode>? codeRef;
            // Remove the oldest codecs if they have been collected.
            while ((codeRef = recentlyUsedCodecs.PeekValue()) != null && !codeRef.TryGetTarget(out _)) recentlyUsedCodecs.PopKey();
            codeRef = recentlyUsedCodecs.Get(key);
            if (codeRef != null && codeRef.TryGetTarget(out PureCode? cached))
            {
                recentlyUsedCodecs.Push(key, codeRef);
                return cached;
            }
            var code = new PureCode(k, n);
            recentlyUsedCodecs.Push(key, new WeakReference<PureCode>(code));
            return code;
        }
    }

    private sealed class CodecKey(int k, int n) : IComparable<CodecKey>
    {
        private readonly int k = k;
        private readonly int n = n;

        public override bool Equals(object? o) => o is CodecKey key && key.n == n && key.k == k;

        public override int GetHashCode() => (n << 16) + k;

        public int CompareTo(CodecKey? o)
        {
            if (n > o!.n) return 1;
            if (n < o.n) return -1;
            if (k > o.k) return 1;
            if (k < o.k) return -1;
            return 0;
        }
    }

    public override void Encode(byte[][] dataBlocks, byte[][] checkBlocks, bool[] checkBlocksPresent, int blockLength)
    {
        int k = dataBlocks.Length;
        int n = dataBlocks.Length + checkBlocks.Length;
        PureCode codec = GetCodec(k, n);
        var data = new FecBuffer[dataBlocks.Length];
        for (int i = 0; i < data.Length; i++)
        {
            if (dataBlocks[i] == null || dataBlocks[i].Length != blockLength) throw new ArgumentException();
            data[i] = new FecBuffer(dataBlocks[i]);
        }
        int mustEncode = 0;
        for (int i = 0; i < checkBlocks.Length; i++)
        {
            if (checkBlocks[i] == null || checkBlocks[i].Length != blockLength) throw new ArgumentException();
            if (!checkBlocksPresent[i]) mustEncode++;
        }
        if (mustEncode == 0) return; // Done already.
        var check = new FecBuffer[mustEncode];
        int[] toEncode = new int[mustEncode];
        int x = 0;
        for (int i = 0; i < checkBlocks.Length; i++)
        {
            if (checkBlocksPresent[i]) continue;
            check[x] = new FecBuffer(checkBlocks[i]);
            toEncode[x++] = i + dataBlocks.Length;
        }
        codec.Encode(data, check, toEncode);
    }

    public override long MaxMemoryOverheadDecode(int dataBlocks, int checkBlocks)
    {
        int n = dataBlocks + checkBlocks;
        int k = dataBlocks;
        int matrixSize = n * k * 2; // char[] of n*k
        return matrixSize * 3; // Very approximately.
    }

    public override long MaxMemoryOverheadEncode(int dataBlocks, int checkBlocks) => MaxMemoryOverheadDecode(dataBlocks, checkBlocks);

    public override int GetCheckBlocks(int dataBlocks, InsertContext.CompatibilityMode compatibilityMode)
    {
        int checkBlocks = dataBlocks * HighLevelSimpleClientImpl.SPLITFILE_CHECK_BLOCKS_PER_SEGMENT / HighLevelSimpleClientImpl.SPLITFILE_SCALING_BLOCKS_PER_SEGMENT;
        if (dataBlocks >= HighLevelSimpleClientImpl.SPLITFILE_CHECK_BLOCKS_PER_SEGMENT) checkBlocks = HighLevelSimpleClientImpl.SPLITFILE_CHECK_BLOCKS_PER_SEGMENT;
        // An extra block for anything below the limit.
        checkBlocks++;
        // Keep it within 256 blocks.
        if (dataBlocks < 256 && dataBlocks + checkBlocks > 256) checkBlocks = 256 - dataBlocks;
        if (compatibilityMode == InsertContext.CompatibilityMode.COMPAT_1250 || compatibilityMode == InsertContext.CompatibilityMode.COMPAT_1250_EXACT)
        {
            // Pre-1250, redundancy was always 100% or less (native FEC builds of that period could
            // segfault above that), so limit check blocks to data blocks.
            if (checkBlocks > dataBlocks) checkBlocks = dataBlocks;
        }
        return checkBlocks;
    }
}
