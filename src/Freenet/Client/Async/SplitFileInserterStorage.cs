using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Freenet.Support.Mathematics;
using static Freenet.Client.ArchiveManager;
using static Freenet.Client.InsertContext;
using static Freenet.Client.InsertException;
using COMPRESSOR_TYPE = Freenet.Support.Compress.ICompressor.COMPRESSOR_TYPE;

namespace Freenet.Client.Async;

/// <summary>
/// The status of a splitfile insert, including the encoded check and cross-check blocks,
/// stored in a RandomAccessBuffer separate from the data itself (port of
/// freenet.client.async.SplitFileInserterStorage).
/// <para>
/// The segment sizes, check block counts, cross-segment allocation, splitfile crypto key and
/// the resulting metadata are all part of the network format: given the same data and
/// settings this must produce exactly the same metadata (and so the same CHK) as fred.
/// </para>
/// <para>
/// File contents (persistent case; transient leaves most of this out): magic, version etc;
/// basic settings; settings for each segment; settings for each cross-segment (including block
/// lists); padded last block (if necessary); global status; padding to 4096 bytes; cross-check
/// blocks; check blocks; segment status; segment key list.
/// </para>
/// </summary>
public class SplitFileInserterStorage
{
    private static volatile bool logMINOR;
    private static volatile bool logDEBUG;

    static SplitFileInserterStorage()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() =>
        {
            logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(SplitFileInserterStorage));
            logDEBUG = Logger.ShouldLog(LogLevel.DEBUG, typeof(SplitFileInserterStorage));
        }));
    }

    /// <summary>The original file to upload.</summary>
    internal readonly ILockableRandomAccessBuffer originalData;
    /// <summary>The RAF containing check blocks, status etc.</summary>
    private readonly ILockableRandomAccessBuffer raf;
    private readonly long rafLength;
    /// <summary>Is the request persistent?</summary>
    internal readonly bool persistent;
    internal readonly ISplitFileInserterStorageCallback callback;

    internal readonly SplitFileInserterSegmentStorage[] segments;
    internal readonly SplitFileInserterCrossSegmentStorage[]? crossSegments;

    /// <summary>Random iterator for segment selection. LOCKING: cooldownLock must be held.</summary>
    private readonly RandomArrayIterator<SplitFileInserterSegmentStorage> randomSegmentIterator;

    internal readonly int totalDataBlocks;
    internal readonly int totalCheckBlocks;

    /// <summary>FEC codec used to encode check and cross-check blocks.</summary>
    internal readonly FECCodec codec;

    /// <summary>Length in bytes of the data being uploaded (the original file).</summary>
    internal readonly long dataLength;

    // These are kept for creating Metadata etc.
    private readonly ClientMetadata clientMetadata;
    private readonly bool isMetadata;
    /// <summary>Compression codec used to decompress the data (the compression itself is done elsewhere).</summary>
    private readonly COMPRESSOR_TYPE? compressionCodec;
    /// <summary>Length of the file after decompression.</summary>
    private readonly long decompressedLength;
    /// <summary>For reinserting old splitfiles etc.</summary>
    private readonly CompatibilityMode cmode;
    private readonly byte[]? hashThisLayerOnly;
    private readonly ARCHIVE_TYPE? archiveType;

    // Top level stuff
    private readonly HashResult[]? hashes;
    private readonly bool topDontCompress;
    internal readonly int topRequiredBlocks;
    internal readonly int topTotalBlocks;
    private readonly long origDataSize;
    private readonly long origCompressedDataSize;

    /// <summary>Type of splitfile.</summary>
    private readonly SplitfileAlgorithm splitfileType;
    /// <summary>Nominal number of data blocks per segment.</summary>
    private readonly int segmentSize;
    /// <summary>Nominal number of check blocks per segment.</summary>
    private readonly int checkSegmentSize;
    /// <summary>Number of segments which have 1 fewer block than segmentSize.</summary>
    private readonly int deductBlocksFromSegments;
    /// <summary>Number of cross-check blocks per segment and therefore also per cross-segment.</summary>
    private readonly int crossCheckBlocks;

    /// <summary>For modern splitfiles, the crypto key is the same for every block.</summary>
    private readonly byte[]? splitfileCryptoKey;
    /// <summary>Crypto algorithm is the same for every block.</summary>
    private readonly byte splitfileCryptoAlgorithm;
    /// <summary>If true, the splitfile crypto key must be included in the metadata; if false it was derived from the hashes.</summary>
    private readonly bool specifySplitfileKeyInMetadata;

    // Misc settings
    internal readonly ChecksumChecker checker;
    /// <summary>Length of a key as stored on disk.</summary>
    private readonly int keyLength;
    private readonly int maxRetries;
    private readonly int consecutiveRNFsCountAsSuccess;

    // System utilities.
    internal readonly MemoryLimitedJobRunner memoryLimitedJobRunner;
    internal readonly IPersistentJobRunner jobRunner;
    internal readonly ITicker ticker;
    internal readonly JavaRandom random;

    /// <summary>True if the file size is not a multiple of the block size; then the padded last block is stored in raf.</summary>
    private readonly bool hasPaddedLastBlock;

    /// <summary>Status. Not persisted: deduced from the segments, except the last 3 states, used only during completion.</summary>
    public enum Status
    {
        NOT_STARTED, STARTED, ENCODED_CROSS_SEGMENTS, ENCODED, GENERATING_METADATA, SUCCEEDED, FAILED
    }

    private Status status;
    private readonly FailureCodeTracker errors;
    private bool overallStatusDirty;

    // Not persisted, only used briefly during completion
    private InsertException? failing;

    /// <summary>Offset in originalData to the start of each data segment.</summary>
    private readonly long[] underlyingOffsetDataSegments;
    private readonly long offsetPaddedLastBlock;
    private readonly long offsetOverallStatus;
    private readonly long[]? offsetCrossSegmentBlocks;
    private readonly long[] offsetSegmentCheckBlocks;
    private readonly long[]? offsetSegmentStatus;
    private readonly long[]? offsetCrossSegmentStatus;
    private readonly long[] offsetSegmentKeys;

    private readonly int overallStatusLength;

    private readonly object cooldownLock = new();
    private bool noBlocksToSend;

    private readonly IPersistentJob writeMetadataJob;
    private readonly IRunnable wrapLazyWriteMetadata;

    internal const long MAGIC = 0x4d2a3f596bbf5de5L;
    internal const int VERSION = 1;

    /// <summary>Create a SplitFileInserterStorage.</summary>
    /// <param name="originalData">The original data. We need to be able to read single blocks.</param>
    /// <param name="rafFactory">Factory (persistent or not as appropriate) for the RAF storing check blocks etc.</param>
    /// <param name="bf">A temporary bucket factory used for storing the cross-segment settings.</param>
    /// <param name="topRequiredBlocks">The minimum number of blocks needed to fetch the content, so far.</param>
    /// <exception cref="IOException"/>
    /// <exception cref="InsertException"/>
    public SplitFileInserterStorage(ILockableRandomAccessBuffer originalData,
        long decompressedLength, ISplitFileInserterStorageCallback callback,
        COMPRESSOR_TYPE? compressionCodec, ClientMetadata meta, bool isMetadata,
        ARCHIVE_TYPE? archiveType, ILockableRandomAccessBufferFactory rafFactory,
        bool persistent, InsertContext ctx, byte splitfileCryptoAlgorithm,
        byte[]? splitfileCryptoKey, byte[]? hashThisLayerOnly, HashResult[]? hashes,
        IBucketFactory bf, ChecksumChecker checker, JavaRandom random,
        MemoryLimitedJobRunner memoryLimitedJobRunner, IPersistentJobRunner jobRunner,
        ITicker ticker, IKeysFetchingLocally? keysFetching,
        bool topDontCompress, int topRequiredBlocks, int topTotalBlocks,
        long origDataSize, long origCompressedDataSize)
    {
        (writeMetadataJob, wrapLazyWriteMetadata) = MakeWriteMetadataJobs();
        this.originalData = originalData;
        this.callback = callback;
        this.persistent = persistent;
        dataLength = originalData.Size();
        if (dataLength > (long)int.MaxValue * CHKBlock.DATA_LENGTH) throw new InsertException(InsertExceptionMode.TOO_BIG);
        totalDataBlocks = (int)((dataLength + CHKBlock.DATA_LENGTH - 1) / CHKBlock.DATA_LENGTH);
        this.decompressedLength = decompressedLength;
        this.compressionCodec = compressionCodec;
        clientMetadata = meta;
        this.checker = checker;
        this.memoryLimitedJobRunner = memoryLimitedJobRunner;
        this.jobRunner = jobRunner;
        this.isMetadata = isMetadata;
        this.archiveType = archiveType;
        this.hashThisLayerOnly = hashThisLayerOnly;
        this.topDontCompress = topDontCompress;
        this.origDataSize = origDataSize;
        this.origCompressedDataSize = origCompressedDataSize;
        maxRetries = ctx.maxInsertRetries;
        errors = new FailureCodeTracker(true);
        this.ticker = ticker;
        this.random = random;

        // Work out how many blocks in each segment, crypto keys etc. Complicated by back
        // compatibility, i.e. the need to be able to reinsert old splitfiles.
        int segs;
        cmode = ctx.GetCompatibilityMode();
        if (cmode.Ordinal() < CompatibilityMode.COMPAT_1255.Ordinal())
        {
            this.hashes = null;
            splitfileCryptoKey = null;
        }
        else this.hashes = hashes;
        if (cmode == CompatibilityMode.COMPAT_1250_EXACT)
        {
            segs = (totalDataBlocks + 128 - 1) / 128;
            segmentSize = 128;
            deductBlocksFromSegments = 0;
        }
        else
        {
            if (cmode == CompatibilityMode.COMPAT_1251)
            {
                // Max 131 blocks per segment.
                segs = (totalDataBlocks + 131 - 1) / 131;
            }
            else
            {
                // Algorithm from evanbd, see bug #2931.
                if (totalDataBlocks > 520) segs = (totalDataBlocks + 128 - 1) / 128;
                else if (totalDataBlocks > 393) segs = 4; // maxSegSize = 130
                else if (totalDataBlocks > 266) segs = 3; // maxSegSize = 131
                else if (totalDataBlocks > 136) segs = 2; // maxSegSize = 133
                else segs = 1; // maxSegSize = 136
            }
            int segSize = (totalDataBlocks + segs - 1) / segs;
            if (ctx.splitfileSegmentDataBlocks < segSize)
            {
                segs = (totalDataBlocks + ctx.splitfileSegmentDataBlocks - 1) / ctx.splitfileSegmentDataBlocks;
                segSize = (totalDataBlocks + segs - 1) / segs;
            }
            segmentSize = segSize;
            if (cmode == CompatibilityMode.COMPAT_CURRENT || cmode.Ordinal() >= CompatibilityMode.COMPAT_1255.Ordinal())
            {
                // Drop a single data block from each of the last [segmentSize-lastSegmentSize]
                // segments, so all the segments are within 1 block of segmentSize.
                int lastSegmentSize = totalDataBlocks - segmentSize * (segs - 1);
                deductBlocksFromSegments = segmentSize - lastSegmentSize;
            }
            else deductBlocksFromSegments = 0;
        }

        int crossCheckBlocks = 0;

        // Cross-segment splitfile redundancy becomes useful at 20 segments.
        if (segs >= 20 && (cmode == CompatibilityMode.COMPAT_CURRENT || cmode.Ordinal() >= CompatibilityMode.COMPAT_1255.Ordinal()))
        {
            // The optimal number of cross-check blocks per segment (and per cross-segment) is 3.
            crossCheckBlocks = 3;
        }

        this.crossCheckBlocks = crossCheckBlocks;

        splitfileType = ctx.GetSplitfileAlgorithm();
        codec = FECCodec.GetInstance(splitfileType)!;

        checkSegmentSize = codec.GetCheckBlocks(segmentSize + crossCheckBlocks, cmode);

        this.splitfileCryptoAlgorithm = splitfileCryptoAlgorithm;
        if (splitfileCryptoKey != null)
        {
            this.splitfileCryptoKey = splitfileCryptoKey;
            specifySplitfileKeyInMetadata = true;
        }
        else if (cmode == CompatibilityMode.COMPAT_CURRENT || cmode.Ordinal() >= CompatibilityMode.COMPAT_1255.Ordinal())
        {
            this.splitfileCryptoKey = hashThisLayerOnly != null ? Metadata.GetCryptoKey(hashThisLayerOnly) : Metadata.GetCryptoKey(hashes);
            specifySplitfileKeyInMetadata = false;
        }
        else
        {
            this.splitfileCryptoKey = null;
            specifySplitfileKeyInMetadata = false;
        }

        int totalCheckBlocks = 0;
        int checkTotalDataBlocks = 0;
        underlyingOffsetDataSegments = new long[segs];
        keyLength = SplitFileInserterSegmentStorage.GetKeyLength(this);
        consecutiveRNFsCountAsSuccess = ctx.consecutiveRNFsCountAsSuccess;
        segments = MakeSegments(segmentSize, segs, totalDataBlocks, crossCheckBlocks, deductBlocksFromSegments, persistent,
            cmode, random, keysFetching, consecutiveRNFsCountAsSuccess);
        randomSegmentIterator = new RandomArrayIterator<SplitFileInserterSegmentStorage>(segments);
        foreach (SplitFileInserterSegmentStorage segment in segments)
        {
            totalCheckBlocks += segment.checkBlockCount;
            checkTotalDataBlocks += segment.dataBlockCount;
        }
        System.Diagnostics.Debug.Assert(checkTotalDataBlocks == totalDataBlocks);
        this.totalCheckBlocks = totalCheckBlocks;

        if (crossCheckBlocks != 0)
        {
            byte[] seed = Metadata.GetCrossSegmentSeed(hashes, hashThisLayerOnly);
            if (logMINOR) Logger.Minor(this, "Cross-segment seed: " + HexUtil.BytesToHex(seed));
            JavaRandom xsRandom = MersenneTwister.CreateUnsynchronized(seed);
            // Cross segment redundancy: Allocate the blocks.
            crossSegments = new SplitFileInserterCrossSegmentStorage[segs];
            int segLen = segmentSize;
            for (int i = 0; i < crossSegments.Length; i++)
            {
                if (logMINOR) Logger.Minor(this, "Allocating blocks for cross segment " + i);
                if (segments.Length - i == deductBlocksFromSegments) segLen--;
                var seg = new SplitFileInserterCrossSegmentStorage(this, i, persistent, segLen, crossCheckBlocks);
                crossSegments[i] = seg;
                for (int j = 0; j < segLen; j++) AllocateCrossDataBlock(seg, xsRandom); // Allocate random data blocks
                for (int j = 0; j < crossCheckBlocks; j++) AllocateCrossCheckBlock(seg, xsRandom); // Allocate check blocks
            }
        }
        else crossSegments = null;

        // Now set up the RAF. Setup offset arrays early so we can compute the length of encodeOffsets().
        if (crossSegments != null)
        {
            offsetCrossSegmentBlocks = new long[crossSegments.Length];
            offsetCrossSegmentStatus = persistent ? new long[crossSegments.Length] : null;
        }
        else
        {
            offsetCrossSegmentBlocks = null;
            offsetCrossSegmentStatus = null;
        }

        offsetSegmentCheckBlocks = new long[segments.Length];
        offsetSegmentKeys = new long[segments.Length];
        offsetSegmentStatus = persistent ? new long[segments.Length] : null;

        // First we have all the fixed stuff ...
        byte[]? paddedLastBlock = null;
        if (dataLength % CHKBlock.DATA_LENGTH != 0)
        {
            hasPaddedLastBlock = true;
            long from = dataLength / CHKBlock.DATA_LENGTH * CHKBlock.DATA_LENGTH;
            byte[] buf = new byte[(int)(dataLength - from)];
            this.originalData.Pread(from, buf, 0, buf.Length);
            paddedLastBlock = BucketTools.Pad(buf, CHKBlock.DATA_LENGTH, buf.Length);
        }
        else hasPaddedLastBlock = false;

        byte[]? header = null;
        IBucket? segmentSettings = null, crossSegmentSettings = null;
        int offsetsLength = 0;
        if (persistent)
        {
            header = EncodeHeader();
            offsetsLength = EncodeOffsets().Length;
            segmentSettings = EncodeSegmentSettings(); // Checksummed with length
            try
            {
                crossSegmentSettings = EncodeCrossSegmentSettings(bf); // Checksummed with length
            }
            catch (IOException)
            {
                throw new InsertException(InsertExceptionMode.BUCKET_ERROR, "Failed to write to temporary storage while creating splitfile inserter", null);
            }
        }

        long ptr = 0;
        if (persistent)
        {
            ptr = header!.Length + offsetsLength + segmentSettings!.Size() + (crossSegmentSettings == null ? 0 : crossSegmentSettings.Size());
            offsetOverallStatus = ptr;
            overallStatusLength = EncodeOverallStatus().Length;
            ptr += overallStatusLength;

            // Pad to a 4KB block boundary.
            int padding = (int)(ptr % 4096);
            if (padding != 0) padding = 4096 - padding;
            ptr += padding;
        }
        else
        {
            overallStatusLength = 0;
            offsetOverallStatus = 0;
        }

        offsetPaddedLastBlock = ptr;

        if (hasPaddedLastBlock) ptr += CHKBlock.DATA_LENGTH;

        if (crossSegments != null)
        {
            for (int i = 0; i < crossSegments.Length; i++)
            {
                offsetCrossSegmentBlocks![i] = ptr;
                ptr += crossSegments[i].crossCheckBlockCount * CHKBlock.DATA_LENGTH;
            }
        }

        for (int i = 0; i < segments.Length; i++)
        {
            offsetSegmentCheckBlocks[i] = ptr;
            ptr += segments[i].checkBlockCount * CHKBlock.DATA_LENGTH;
        }

        if (persistent)
        {
            for (int i = 0; i < segments.Length; i++)
            {
                offsetSegmentStatus![i] = ptr;
                ptr += segments[i].StoredStatusLength();
            }
            if (crossSegments != null)
            {
                for (int i = 0; i < crossSegments.Length; i++)
                {
                    offsetCrossSegmentStatus![i] = ptr;
                    ptr += crossSegments[i].StoredStatusLength();
                }
            }
        }

        for (int i = 0; i < segments.Length; i++)
        {
            offsetSegmentKeys[i] = ptr;
            ptr += segments[i].StoredKeysLength();
        }

        rafLength = ptr;
        raf = rafFactory.MakeRAF(ptr);
        if (persistent)
        {
            ptr = 0;
            raf.Pwrite(ptr, header!, 0, header!.Length);
            ptr += header.Length;
            byte[] encodedOffsets = EncodeOffsets();
            System.Diagnostics.Debug.Assert(encodedOffsets.Length == offsetsLength);
            raf.Pwrite(ptr, encodedOffsets, 0, encodedOffsets.Length);
            ptr += encodedOffsets.Length;
            BucketTools.CopyTo(segmentSettings!, raf, ptr, long.MaxValue);
            ptr += segmentSettings!.Size();
            segmentSettings.Free();
            if (crossSegmentSettings != null)
            {
                BucketTools.CopyTo(crossSegmentSettings, raf, ptr, long.MaxValue);
                ptr += crossSegmentSettings.Size();
                crossSegmentSettings.Free();
            }
            WriteOverallStatus(true);
        }
        if (hasPaddedLastBlock) raf.Pwrite(offsetPaddedLastBlock, paddedLastBlock!, 0, paddedLastBlock!.Length);
        if (persistent)
        {
            // Padding is initialized to random already.
            foreach (SplitFileInserterSegmentStorage segment in segments)
            {
                if (logMINOR) Logger.Minor(this, "Clearing status for " + segment);
                segment.StoreStatus(true);
            }
            if (crossSegments != null)
            {
                foreach (SplitFileInserterCrossSegmentStorage segment in crossSegments)
                {
                    if (logMINOR) Logger.Minor(this, "Clearing status for " + segment);
                    segment.StoreStatus();
                }
            }
        }
        // Encrypted RAFs are not initialised with 0's, so clear explicitly (we do store keys even for transient inserts).
        foreach (SplitFileInserterSegmentStorage segment in segments) segment.ClearKeys();
        // Keys are empty, and invalid.
        status = Status.NOT_STARTED;

        // Include the cross check blocks in the required blocks. The actual number needed may be
        // slightly less, but this is consistent with fetching, and also with pre-1468 metadata.
        int totalCrossCheckBlocks = crossCheckBlocks * segments.Length;
        this.topRequiredBlocks = topRequiredBlocks + totalDataBlocks + totalCrossCheckBlocks;
        this.topTotalBlocks = topTotalBlocks + totalDataBlocks + totalCrossCheckBlocks + totalCheckBlocks;
    }

    /// <summary>Create a splitfile insert from stored data.</summary>
    /// <param name="raf">The file the insert was stored to. Caller must resume it first.</param>
    /// <param name="originalData">The original data, or null to restore it from the stored settings. Caller must resume it first.</param>
    /// <exception cref="IOException"/>
    /// <exception cref="StorageFormatException"/>
    /// <exception cref="ChecksumFailedException"/>
    /// <exception cref="ResumeFailedException"/>
    public SplitFileInserterStorage(ILockableRandomAccessBuffer raf, ILockableRandomAccessBuffer? originalData,
        ISplitFileInserterStorageCallback callback, JavaRandom random, MemoryLimitedJobRunner memoryLimitedJobRunner,
        IPersistentJobRunner jobRunner, ITicker ticker, IKeysFetchingLocally? keysFetching, FilenameGenerator? persistentFG,
        IPersistentFileTracker? persistentFileTracker, MasterSecret? masterKey)
    {
        (writeMetadataJob, wrapLazyWriteMetadata) = MakeWriteMetadataJobs();
        persistent = true;
        this.callback = callback;
        this.ticker = ticker;
        this.memoryLimitedJobRunner = memoryLimitedJobRunner;
        this.jobRunner = jobRunner;
        this.random = random;
        this.raf = raf;
        rafLength = raf.Size();
        Stream ois = new RAFInputStream(raf, 0, rafLength);
        var dis = new DataInputStream(ois, leaveOpen: true);
        long magic = dis.ReadLong();
        if (magic != MAGIC) throw new StorageFormatException("Bad magic");
        int checksumType = dis.ReadInt();
        try
        {
            checker = ChecksumChecker.Create(checksumType);
        }
        catch (ArgumentException)
        {
            throw new StorageFormatException("Bad checksum type");
        }

        long maxLength = long.MaxValue;

        dis = new DataInputStream(checker.ChecksumReaderWithLength(ois, new ArrayBucketFactory(), maxLength));
        int version = dis.ReadInt();
        if (version != VERSION) throw new StorageFormatException("Bad version");
        ILockableRandomAccessBuffer rafOrig = BucketTools.RestoreRAFFrom(dis, persistentFG!, persistentFileTracker!, masterKey!);
        if (originalData == null) this.originalData = rafOrig;
        else
        {
            // Check that it's the same, but use the passed-in one.
            if (!originalData.Equals(rafOrig))
                throw new StorageFormatException("Original data restored from different filename! Expected " + originalData + " but restored " + rafOrig);
            this.originalData = originalData;
        }
        totalDataBlocks = dis.ReadInt();
        if (totalDataBlocks <= 0) throw new StorageFormatException("Bad total data blocks " + totalDataBlocks);
        totalCheckBlocks = dis.ReadInt();
        if (totalCheckBlocks <= 0) throw new StorageFormatException("Bad total data blocks " + totalCheckBlocks);
        try
        {
            splitfileType = SplitfileAlgorithm.GetByCode(dis.ReadShort());
        }
        catch (ArgumentException)
        {
            throw new StorageFormatException("Bad splitfile type");
        }
        codec = FECCodec.GetInstance(splitfileType) ?? throw new StorageFormatException("Bad splitfile codec type");
        dataLength = dis.ReadLong();
        if (dataLength <= 0) throw new StorageFormatException("Bad data length");
        if (dataLength != this.originalData.Size())
            throw new ResumeFailedException("Original data size is " + this.originalData.Size() + " should be " + dataLength);
        if ((dataLength + CHKBlock.DATA_LENGTH - 1) / CHKBlock.DATA_LENGTH != totalDataBlocks)
            throw new StorageFormatException("Data blocks " + totalDataBlocks + " not compatible with size " + dataLength);
        decompressedLength = dis.ReadLong();
        if (decompressedLength <= 0) throw new StorageFormatException("Bogus decompressed length");
        isMetadata = dis.ReadBoolean();
        short atype = dis.ReadShort();
        if (atype == -1) archiveType = null;
        else archiveType = ARCHIVE_TYPE.GetArchiveType(atype) ?? throw new StorageFormatException("Unknown archive type " + atype);
        try
        {
            clientMetadata = ClientMetadata.Construct(dis);
        }
        catch (MetadataParseException e)
        {
            throw new StorageFormatException("Failed to read MIME type: " + e);
        }
        short codecID = dis.ReadShort();
        if (codecID == -1) compressionCodec = null;
        else compressionCodec = COMPRESSOR_TYPE.GetCompressorByMetadataID(codecID) ?? throw new StorageFormatException("Unknown compression codec ID " + codecID);
        int segmentCount = dis.ReadInt();
        if (segmentCount <= 0) throw new StorageFormatException("Bad segment count");
        segmentSize = dis.ReadInt();
        if (segmentSize <= 0) throw new StorageFormatException("Bad segment size");
        checkSegmentSize = dis.ReadInt();
        if (checkSegmentSize <= 0) throw new StorageFormatException("Bad check segment size");
        crossCheckBlocks = dis.ReadInt();
        if (crossCheckBlocks < 0) throw new StorageFormatException("Bad cross-check block count");
        if (segmentSize + checkSegmentSize + crossCheckBlocks > FECCodec.MAX_TOTAL_BLOCKS_PER_SEGMENT)
            throw new StorageFormatException("Must be no more than " + FECCodec.MAX_TOTAL_BLOCKS_PER_SEGMENT + " blocks per segment");
        splitfileCryptoAlgorithm = dis.ReadByte();
        if (!Metadata.IsValidSplitfileCryptoAlgorithm(splitfileCryptoAlgorithm))
            throw new StorageFormatException("Invalid splitfile crypto algorithm " + splitfileCryptoAlgorithm);
        if (dis.ReadBoolean())
        {
            splitfileCryptoKey = new byte[32];
            dis.ReadFully(splitfileCryptoKey);
        }
        else splitfileCryptoKey = null;
        keyLength = dis.ReadInt(); // FIXME (fred) validate
        if (keyLength < SplitFileInserterSegmentStorage.GetKeyLength(this))
            throw new StorageFormatException("Invalid key length " + keyLength + " should be at least " + SplitFileInserterSegmentStorage.GetKeyLength(this));
        int compatMode = dis.ReadInt();
        // fred checks "> length", which lets compatMode == length through (then fails out of range).
        if (compatMode < 0 || compatMode >= CompatibilityMode.Values().Count) throw new StorageFormatException("Invalid compatibility mode " + compatMode);
        cmode = CompatibilityMode.Values()[compatMode];
        deductBlocksFromSegments = dis.ReadInt();
        if (deductBlocksFromSegments < 0 || deductBlocksFromSegments > segmentCount) throw new StorageFormatException("Bad deductBlocksFromSegments");
        maxRetries = dis.ReadInt();
        if (maxRetries < -1) throw new StorageFormatException("Bad maxRetries");
        consecutiveRNFsCountAsSuccess = dis.ReadInt();
        if (consecutiveRNFsCountAsSuccess < 0) throw new StorageFormatException("Bad consecutiveRNFsCountAsSuccess");
        specifySplitfileKeyInMetadata = dis.ReadBoolean();
        if (dis.ReadBoolean())
        {
            hashThisLayerOnly = new byte[32];
            dis.ReadFully(hashThisLayerOnly);
        }
        else hashThisLayerOnly = null;
        topDontCompress = dis.ReadBoolean();
        topRequiredBlocks = dis.ReadInt();
        topTotalBlocks = dis.ReadInt();
        origDataSize = dis.ReadLong();
        origCompressedDataSize = dis.ReadLong();
        hashes = HashResult.ReadHashes(dis);
        dis.Dispose();
        hasPaddedLastBlock = dataLength % CHKBlock.DATA_LENGTH != 0;
        segments = new SplitFileInserterSegmentStorage[segmentCount];
        randomSegmentIterator = new RandomArrayIterator<SplitFileInserterSegmentStorage>(segments);
        crossSegments = crossCheckBlocks != 0 ? new SplitFileInserterCrossSegmentStorage[segmentCount] : null;
        // Read offsets.
        dis = new DataInputStream(checker.ChecksumReaderWithLength(ois, new ArrayBucketFactory(), maxLength));
        offsetPaddedLastBlock = hasPaddedLastBlock ? ReadOffset(dis, rafLength, "offsetPaddedLastBlock") : 0;
        offsetOverallStatus = ReadOffset(dis, rafLength, "offsetOverallStatus");
        overallStatusLength = dis.ReadInt();
        if (overallStatusLength < 0) throw new StorageFormatException("Negative overall status length");
        if (overallStatusLength < FailureCodeTracker.GetFixedLength(true)) throw new StorageFormatException("Bad overall status length");
        // Will be read after offsets
        if (crossSegments != null)
        {
            offsetCrossSegmentBlocks = new long[crossSegments.Length];
            for (int i = 0; i < crossSegments.Length; i++) offsetCrossSegmentBlocks[i] = ReadOffset(dis, rafLength, "cross-segment block offset");
        }
        else offsetCrossSegmentBlocks = null;
        offsetSegmentCheckBlocks = new long[segmentCount];
        for (int i = 0; i < segmentCount; i++) offsetSegmentCheckBlocks[i] = ReadOffset(dis, rafLength, "segment check block offset");
        offsetSegmentStatus = new long[segmentCount];
        for (int i = 0; i < segmentCount; i++) offsetSegmentStatus[i] = ReadOffset(dis, rafLength, "segment status offset");
        if (crossSegments != null)
        {
            offsetCrossSegmentStatus = new long[crossSegments.Length];
            for (int i = 0; i < crossSegments.Length; i++) offsetCrossSegmentStatus[i] = ReadOffset(dis, rafLength, "cross-segment status offset");
        }
        else offsetCrossSegmentStatus = null;
        offsetSegmentKeys = new long[segmentCount];
        for (int i = 0; i < segmentCount; i++) offsetSegmentKeys[i] = ReadOffset(dis, rafLength, "segment keys offset");
        dis.Dispose();
        // Set up segments...
        underlyingOffsetDataSegments = new long[segmentCount];
        dis = new DataInputStream(checker.ChecksumReaderWithLength(ois, new ArrayBucketFactory(), maxLength));
        long blocks = 0;
        for (int i = 0; i < segmentCount; i++)
        {
            segments[i] = new SplitFileInserterSegmentStorage(this, dis, i, keyLength, splitfileCryptoAlgorithm, splitfileCryptoKey, random,
                maxRetries, consecutiveRNFsCountAsSuccess, keysFetching);
            underlyingOffsetDataSegments[i] = blocks * CHKBlock.DATA_LENGTH;
            blocks += segments[i].dataBlockCount;
        }
        dis.Dispose();
        if (blocks != totalDataBlocks) throw new StorageFormatException("Total data blocks should be " + totalDataBlocks + " but is " + blocks);
        if (crossSegments != null)
        {
            dis = new DataInputStream(checker.ChecksumReaderWithLength(ois, new ArrayBucketFactory(), maxLength));
            for (int i = 0; i < crossSegments.Length; i++) crossSegments[i] = new SplitFileInserterCrossSegmentStorage(this, dis, i);
            dis.Dispose();
        }
        ois.Dispose();
        ois = new RAFInputStream(raf, offsetOverallStatus, rafLength - offsetOverallStatus);
        dis = new DataInputStream(checker.ChecksumReaderWithLength(ois, new ArrayBucketFactory(), maxLength));
        errors = new FailureCodeTracker(true, dis);
        dis.Dispose();
        foreach (SplitFileInserterSegmentStorage segment in segments) segment.ReadStatus();
        if (crossSegments != null)
            foreach (SplitFileInserterCrossSegmentStorage segment in crossSegments) segment.ReadStatus();
        ComputeStatus();
    }

    private (IPersistentJob, IRunnable) MakeWriteMetadataJobs()
    {
        IPersistentJob job = new PersistentJob(context =>
        {
            try
            {
                if (IsFinishing()) return false;
                RAFLock l = raf.LockOpen();
                try
                {
                    foreach (SplitFileInserterSegmentStorage segment in segments) segment.StoreStatus(false);
                }
                finally
                {
                    l.Unlock();
                }
                WriteOverallStatus(false);
                return false;
            }
            catch (IOException e)
            {
                if (IsFinishing()) return false;
                Logger.Error(this, "Failed writing metadata for " + this + ": " + e, e);
                return false;
            }
        }, "Write metadata for splitfile insert");
        IRunnable wrap = new Runnable(() => jobRunner.QueueNormalOrDrop(job), "Write metadata for splitfile insert");
        return (job, wrap);
    }

    private void ComputeStatus()
    {
        status = Status.STARTED;
        if (crossSegments != null)
        {
            foreach (SplitFileInserterCrossSegmentStorage segment in crossSegments)
                if (!segment.IsFinishedEncoding()) return;
            status = Status.ENCODED_CROSS_SEGMENTS;
        }
        foreach (SplitFileInserterSegmentStorage segment in segments)
            if (!segment.IsFinishedEncoding()) return;
        status = Status.ENCODED;
        // Last 3 statuses are only used during completion.
    }

    private static long ReadOffset(DataInputStream dis, long rafLength, string error)
    {
        long l = dis.ReadLong();
        if (l < 0) throw new StorageFormatException("Negative " + error);
        if (l > rafLength) throw new StorageFormatException("Too big " + error);
        return l;
    }

    private void WriteOverallStatus(bool force)
    {
        byte[] buf;
        lock (this)
        {
            if (!persistent) return;
            if (!force && !overallStatusDirty) return;
            buf = EncodeOverallStatus();
        }
        raf.Pwrite(offsetOverallStatus, buf, 0, buf.Length);
    }

    private byte[] EncodeOverallStatus()
    {
        var bucket = new ArrayBucket(); // Will be small.
        Stream os = bucket.GetOutputStream();
        Stream cos = checker.ChecksumWriterWithLength(os, new ArrayBucketFactory());
        var dos = new DataOutputStream(cos);
        lock (this)
        {
            errors.WriteFixedLengthTo(dos);
            overallStatusDirty = false;
        }
        dos.Dispose();
        os.Dispose();
        return bucket.ToByteArray();
    }

    private IBucket EncodeSegmentSettings()
    {
        var bucket = new ArrayBucket(); // Will be small.
        Stream os = bucket.GetOutputStream();
        Stream cos = checker.ChecksumWriterWithLength(os, new ArrayBucketFactory());
        var dos = new DataOutputStream(cos);
        foreach (SplitFileInserterSegmentStorage segment in segments) segment.WriteFixedSettings(dos);
        dos.Dispose();
        os.Dispose();
        return bucket;
    }

    /// <summary>This one could be rather large, since it includes the block lists of the cross-segments.</summary>
    private IBucket? EncodeCrossSegmentSettings(IBucketFactory bf)
    {
        // Java returns a NullBucket here (size 0), which is then never written; null is equivalent.
        if (crossSegments == null) return null;
        IBucket bucket = bf.MakeBucket(-1);
        Stream os = bucket.GetOutputStream();
        Stream cos = checker.ChecksumWriterWithLength(os, new ArrayBucketFactory());
        var dos = new DataOutputStream(cos);
        foreach (SplitFileInserterCrossSegmentStorage segment in crossSegments) segment.WriteFixedSettings(dos);
        dos.Dispose();
        os.Dispose();
        return bucket;
    }

    /// <summary>Includes magic, version, length, basic settings, checksum.</summary>
    private byte[] EncodeHeader()
    {
        var baos = new MemoryStream();
        var dos0 = new DataOutputStream(baos, leaveOpen: true);
        dos0.WriteLong(MAGIC);
        dos0.WriteInt(checker.GetChecksumTypeID());
        dos0.Flush();
        Stream os = checker.ChecksumWriterWithLength(baos, new ArrayBucketFactory());
        var dos = new DataOutputStream(os);
        dos.WriteInt(VERSION);
        originalData.StoreTo(dos);
        dos.WriteInt(totalDataBlocks);
        dos.WriteInt(totalCheckBlocks);
        dos.WriteShort(splitfileType.code); // And hence the FECCodec
        dos.WriteLong(dataLength);
        dos.WriteLong(decompressedLength);
        dos.WriteBoolean(isMetadata);
        dos.WriteShort(archiveType == null ? -1 : archiveType.metadataID);
        clientMetadata.WriteTo(dos);
        dos.WriteShort(compressionCodec == null ? -1 : compressionCodec.metadataID);
        dos.WriteInt(segments.Length);
        dos.WriteInt(segmentSize);
        dos.WriteInt(checkSegmentSize);
        dos.WriteInt(crossCheckBlocks);
        dos.WriteByte(splitfileCryptoAlgorithm);
        dos.WriteBoolean(splitfileCryptoKey != null);
        if (splitfileCryptoKey != null) dos.Write(splitfileCryptoKey);
        dos.WriteInt(keyLength);
        dos.WriteInt(cmode.Ordinal());
        // hasPaddedLastBlock will be recomputed.
        dos.WriteInt(deductBlocksFromSegments);
        dos.WriteInt(maxRetries);
        dos.WriteInt(consecutiveRNFsCountAsSuccess);
        dos.WriteBoolean(specifySplitfileKeyInMetadata);
        dos.WriteBoolean(hashThisLayerOnly != null);
        if (hashThisLayerOnly != null) dos.Write(hashThisLayerOnly);
        // Top level stuff
        dos.WriteBoolean(topDontCompress);
        dos.WriteInt(topRequiredBlocks);
        dos.WriteInt(topTotalBlocks);
        dos.WriteLong(origDataSize);
        dos.WriteLong(origCompressedDataSize);
        HashResult.Write(hashes!, dos);
        dos.Dispose();
        return baos.ToArray();
    }

    /// <summary>Encode the offsets.</summary>
    private byte[] EncodeOffsets()
    {
        var baos = new MemoryStream();
        Stream os = checker.ChecksumWriterWithLength(baos, new ArrayBucketFactory());
        var dos = new DataOutputStream(os);
        if (hasPaddedLastBlock) dos.WriteLong(offsetPaddedLastBlock);
        dos.WriteLong(offsetOverallStatus);
        dos.WriteInt(overallStatusLength);
        if (crossSegments != null)
            foreach (long l in offsetCrossSegmentBlocks!) dos.WriteLong(l);
        foreach (long l in offsetSegmentCheckBlocks) dos.WriteLong(l);
        foreach (long l in offsetSegmentStatus!) dos.WriteLong(l);
        if (crossSegments != null)
            foreach (long l in offsetCrossSegmentStatus!) dos.WriteLong(l);
        foreach (long l in offsetSegmentKeys) dos.WriteLong(l);
        dos.Dispose();
        return baos.ToArray();
    }

    /// <summary>Part of the splitfile format: must match fred exactly.</summary>
    private void AllocateCrossDataBlock(SplitFileInserterCrossSegmentStorage segment, JavaRandom xsRandom)
    {
        int x = 0;
        for (int i = 0; i < 10; i++)
        {
            x = xsRandom.NextInt(segments.Length);
            SplitFileInserterSegmentStorage seg = segments[x];
            int blockNum = seg.AllocateCrossDataBlock(segment, xsRandom);
            if (blockNum >= 0)
            {
                segment.AddDataBlock(seg, blockNum);
                return;
            }
        }
        for (int i = 0; i < segments.Length; i++)
        {
            x++;
            if (x == segments.Length) x = 0;
            SplitFileInserterSegmentStorage seg = segments[x];
            int blockNum = seg.AllocateCrossDataBlock(segment, xsRandom);
            if (blockNum >= 0)
            {
                segment.AddDataBlock(seg, blockNum);
                return;
            }
        }
        throw new InvalidOperationException("Unable to allocate cross data block!");
    }

    /// <summary>Part of the splitfile format: must match fred exactly.</summary>
    private void AllocateCrossCheckBlock(SplitFileInserterCrossSegmentStorage segment, JavaRandom xsRandom)
    {
        int x = 0;
        for (int i = 0; i < 10; i++)
        {
            x = xsRandom.NextInt(segments.Length);
            SplitFileInserterSegmentStorage seg = segments[x];
            int blockNum = seg.AllocateCrossCheckBlock(segment, xsRandom, segment.GetAllocatedCrossCheckBlocks());
            if (blockNum >= 0)
            {
                segment.AddCheckBlock(seg, blockNum);
                return;
            }
        }
        for (int i = 0; i < segments.Length; i++)
        {
            x++;
            if (x == segments.Length) x = 0;
            SplitFileInserterSegmentStorage seg = segments[x];
            int blockNum = seg.AllocateCrossCheckBlock(segment, xsRandom, segment.GetAllocatedCrossCheckBlocks());
            if (blockNum >= 0)
            {
                segment.AddCheckBlock(seg, blockNum);
                return;
            }
        }
        throw new InvalidOperationException("Unable to allocate cross data block!");
    }

    private SplitFileInserterSegmentStorage[] MakeSegments(int segmentSize, int segCount, int dataBlocks, int crossCheckBlocks,
        int deductBlocksFromSegments, bool persistent, CompatibilityMode cmode, JavaRandom random, IKeysFetchingLocally? keysFetching,
        int consecutiveRNFsCountAsSuccess)
    {
        var segments = new SplitFileInserterSegmentStorage[segCount];
        if (segCount == 1)
        {
            // Single segment
            int checkBlocks = codec.GetCheckBlocks(dataBlocks + crossCheckBlocks, cmode);
            segments[0] = new SplitFileInserterSegmentStorage(this, 0, persistent, dataBlocks, checkBlocks, crossCheckBlocks, keyLength,
                splitfileCryptoAlgorithm, splitfileCryptoKey, random, maxRetries, consecutiveRNFsCountAsSuccess, keysFetching);
        }
        else
        {
            int j = 0;
            int segNo = 0;
            int data = segmentSize;
            int check = codec.GetCheckBlocks(data + crossCheckBlocks, cmode);
            for (int i = segmentSize; ;)
            {
                underlyingOffsetDataSegments[segNo] = (long)j * CHKBlock.DATA_LENGTH;
                if (i > dataBlocks) i = dataBlocks;
                if (data > i - j)
                {
                    // Last segment.
                    System.Diagnostics.Debug.Assert(segNo == segCount - 1);
                    data = i - j;
                    check = codec.GetCheckBlocks(data + crossCheckBlocks, cmode);
                }
                j = i;
                segments[segNo] = new SplitFileInserterSegmentStorage(this, segNo, persistent, data, check, crossCheckBlocks, keyLength,
                    splitfileCryptoAlgorithm, splitfileCryptoKey, random, maxRetries, consecutiveRNFsCountAsSuccess, keysFetching);
                if (deductBlocksFromSegments != 0 && logMINOR)
                    Logger.Minor(this, "INSERTING: Segment " + segNo + " of " + segCount + " : " + data + " data blocks " + check + " check blocks");
                segNo++;
                if (i == dataBlocks) break;
                // Deduct one block from each later segment, rather than having a really short last segment.
                if (segCount - segNo == deductBlocksFromSegments) data--; // Don't change check.
                i += data;
            }
            System.Diagnostics.Debug.Assert(segNo == segCount);
        }
        return segments;
    }

    public void Start()
    {
        bool startSegments = crossSegments == null;
        lock (this)
        {
            if (status == Status.NOT_STARTED) status = Status.STARTED;
            if (status == Status.ENCODED_CROSS_SEGMENTS) startSegments = true;
            if (status == Status.ENCODED) return;
            if (status == Status.FAILED || status == Status.GENERATING_METADATA || status == Status.SUCCEEDED) return;
        }
        foreach (SplitFileInserterSegmentStorage segment in segments) segment.CheckKeys();
        Logger.Normal(this, "Starting splitfile, " + CountEncodedSegments() + "/" + segments.Length + " segments encoded on " + this);
        if (crossSegments != null)
            Logger.Normal(this, "Starting splitfile, " + CountEncodedCrossSegments() + "/" + crossSegments.Length + " cross-segments encoded on " + this);
        if (startSegments) StartSegmentEncode();
        else StartCrossSegmentEncode(); // Cross-segment encode must complete before main encode.
    }

    public int CountEncodedSegments() => segments.Count(s => s.HasEncoded());

    public int CountEncodedCrossSegments() => crossSegments!.Count(s => s.IsFinishedEncoding());

    private void StartSegmentEncode()
    {
        short prio = callback.GetPriorityClass();
        foreach (SplitFileInserterSegmentStorage segment in segments) segment.StartEncode(prio);
    }

    private void StartCrossSegmentEncode()
    {
        short prio = callback.GetPriorityClass();
        foreach (SplitFileInserterCrossSegmentStorage segment in crossSegments!) segment.StartEncode(prio);
    }

    /// <summary>Called when a cross-segment finishes encoding blocks. Runs off-thread.</summary>
    public void OnFinishedEncoding(SplitFileInserterCrossSegmentStorage completed)
    {
        jobRunner.QueueNormalOrDrop(new PersistentJob(context =>
        {
            lock (cooldownLock) noBlocksToSend = false;
            callback.EncodingProgress();
            if (MaybeFail()) return true;
            if (AllFinishedCrossEncoding()) OnCompletedCrossSegmentEncode();
            return false;
        }));
    }

    private bool AllFinishedCrossEncoding() => crossSegments!.All(s => s.IsFinishedEncoding());

    /// <summary>Called when a segment finishes encoding blocks. Runs off-thread.</summary>
    public void OnFinishedEncoding(SplitFileInserterSegmentStorage completed)
    {
        jobRunner.QueueNormalOrDrop(new PersistentJob(context =>
        {
            lock (cooldownLock) noBlocksToSend = false;
            completed.StoreStatus(true);
            callback.EncodingProgress();
            if (MaybeFail()) return true;
            if (AllFinishedEncoding()) OnCompletedSegmentEncode();
            return false;
        }));
    }

    private bool AllFinishedEncoding() => segments.All(s => s.IsFinishedEncoding());

    /// <summary>Called when we have completed encoding all the cross-segments.</summary>
    private void OnCompletedCrossSegmentEncode()
    {
        lock (this)
        {
            if (status == Status.ENCODED_CROSS_SEGMENTS) return; // Race condition.
            if (status != Status.STARTED)
            {
                Logger.Error(this, "Wrong state " + status + " for " + this, new Exception("error"));
                return;
            }
            status = Status.ENCODED_CROSS_SEGMENTS;
        }
        StartSegmentEncode();
    }

    private void OnCompletedSegmentEncode()
    {
        lock (this)
        {
            if (status == Status.ENCODED) return; // Race condition.
            if (!(status == Status.ENCODED_CROSS_SEGMENTS || (crossSegments == null && status == Status.STARTED)))
            {
                Logger.Error(this, "Wrong state " + status + " for " + this, new Exception("error"));
                return;
            }
            status = Status.ENCODED;
        }
        callback.OnFinishedEncode();
    }

    public void OnHasKeys(SplitFileInserterSegmentStorage segment)
    {
        foreach (SplitFileInserterSegmentStorage s in segments)
            if (!s.HasKeys()) return;
        // Called when we have keys for every block.
        callback.OnHasKeys();
    }

    /// <summary>
    /// A stream to write formatted data of a specific length to; on close it checks the length,
    /// appends the checksum, and writes the data to the given position in the file.
    /// </summary>
    internal Stream WriteChecksummedTo(long fileOffset, int length) => new ChecksummedRafWriter(this, fileOffset, length);

    private sealed class ChecksummedRafWriter : FilterOutputStream
    {
        private readonly SplitFileInserterStorage storage;
        private readonly MemoryStream baos;
        private readonly long fileOffset;
        private readonly int length;
        private bool closed;

        public ChecksummedRafWriter(SplitFileInserterStorage storage, long fileOffset, int length) : this(storage, new MemoryStream(length), fileOffset, length) { }

        private ChecksummedRafWriter(SplitFileInserterStorage storage, MemoryStream baos, long fileOffset, int length) : base(storage.checker.ChecksumWriter(baos))
        {
            this.storage = storage;
            this.baos = baos;
            this.fileOffset = fileOffset;
            this.length = length;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !closed)
            {
                closed = true;
                @out.Dispose();
                byte[] buf = baos.ToArray();
                if (buf.Length != length) throw new InvalidOperationException("Wrote wrong number of bytes: " + buf.Length + " should be " + length);
                storage.raf.Pwrite(fileOffset, buf, 0, length);
            }
        }
    }

    internal long SegmentStatusOffset(int segNo) => offsetSegmentStatus![segNo];

    internal long CrossSegmentStatusOffset(int segNo) => offsetCrossSegmentStatus![segNo];

    public bool HasSplitfileKey() => splitfileCryptoKey != null;

    /// <summary>Write a cross-check block to disk.</summary>
    internal void WriteCheckBlock(int segNo, int checkBlockNo, byte[] buf)
    {
        lock (this)
        {
            if (status == Status.ENCODED || status == Status.ENCODED_CROSS_SEGMENTS) throw new InvalidOperationException("Already encoded!?");
        }
        long offset = offsetCrossSegmentBlocks![segNo] + checkBlockNo * CHKBlock.DATA_LENGTH;
        raf.Pwrite(offset, buf, 0, buf.Length);
    }

    public byte[] ReadCheckBlock(int segNo, int checkBlockNo)
    {
        long offset = offsetCrossSegmentBlocks![segNo] + checkBlockNo * CHKBlock.DATA_LENGTH;
        byte[] buf = new byte[CHKBlock.DATA_LENGTH];
        raf.Pread(offset, buf, 0, buf.Length);
        return buf;
    }

    /// <summary>Lock the main RAF open during a major I/O operation.</summary>
    internal RAFLock LockRAF() => raf.LockOpen();

    /// <summary>Lock the originalData RAF open during a major I/O operation.</summary>
    internal RAFLock LockUnderlying() => originalData.LockOpen();

    public byte[] ReadSegmentDataBlock(int segNo, int blockNo)
    {
        byte[] buf = new byte[CHKBlock.DATA_LENGTH];
        if (hasPaddedLastBlock && segNo == segments.Length - 1 && blockNo == segments[segNo].dataBlockCount - 1)
        {
            // Don't need to lock, locking is just an optimisation.
            raf.Pread(offsetPaddedLastBlock, buf, 0, buf.Length);
            return buf;
        }
        long offset = underlyingOffsetDataSegments[segNo] + blockNo * CHKBlock.DATA_LENGTH;
        originalData.Pread(offset, buf, 0, buf.Length);
        return buf;
    }

    public void WriteSegmentCheckBlock(int segNo, int checkBlockNo, byte[] buf)
    {
        long offset = offsetSegmentCheckBlocks[segNo] + checkBlockNo * CHKBlock.DATA_LENGTH;
        raf.Pwrite(offset, buf, 0, buf.Length);
    }

    public byte[] ReadSegmentCheckBlock(int segNo, int checkBlockNo)
    {
        byte[] buf = new byte[CHKBlock.DATA_LENGTH];
        long offset = offsetSegmentCheckBlocks[segNo] + checkBlockNo * CHKBlock.DATA_LENGTH;
        raf.Pread(offset, buf, 0, buf.Length);
        return buf;
    }

    /// <summary>Encode the Metadata. All segments must have encoded keys first.</summary>
    /// <exception cref="SplitFileInserterSegmentStorage.MissingKeyException">Disk corruption or a bug.</exception>
    internal Metadata EncodeMetadata()
    {
        var dataKeys = new ClientCHK[totalDataBlocks + crossCheckBlocks * segments.Length];
        var checkKeys = new ClientCHK[totalCheckBlocks];
        int dataPtr = 0;
        int checkPtr = 0;
        foreach (SplitFileInserterSegmentStorage segment in segments)
        {
            for (int i = 0; i < segment.dataBlockCount + segment.crossCheckBlockCount; i++) dataKeys[dataPtr++] = segment.ReadKey(i);
            for (int i = 0; i < segment.checkBlockCount; i++) checkKeys[checkPtr++] = segment.ReadKey(i + segment.dataBlockCount + segment.crossCheckBlockCount);
        }
        return new Metadata(splitfileType, dataKeys, checkKeys, segmentSize, checkSegmentSize,
            deductBlocksFromSegments, clientMetadata, dataLength, archiveType, compressionCodec,
            decompressedLength, isMetadata, hashes, hashThisLayerOnly, origDataSize,
            origCompressedDataSize, topRequiredBlocks, topTotalBlocks, topDontCompress,
            cmode, splitfileCryptoAlgorithm, splitfileCryptoKey, specifySplitfileKeyInMetadata, crossCheckBlocks);
    }

    internal void InnerWriteSegmentKey(int segNo, int blockNo, byte[] buf)
    {
        long fileOffset = offsetSegmentKeys[segNo] + keyLength * blockNo;
        if (logDEBUG) Logger.Debug(this, "Writing key for block " + blockNo + " for segment " + segNo + " of " + this + " to " + fileOffset);
        raf.Pwrite(fileOffset, buf, 0, buf.Length);
    }

    internal byte[] InnerReadSegmentKey(int segNo, int blockNo)
    {
        byte[] buf = new byte[keyLength];
        long fileOffset = offsetSegmentKeys[segNo] + keyLength * blockNo;
        if (logDEBUG) Logger.Debug(this, "Reading key for block " + blockNo + " for segment " + segNo + " of " + this + " to " + fileOffset);
        raf.Pread(fileOffset, buf, 0, buf.Length);
        return buf;
    }

    public int TotalCrossCheckBlocks() => segments.Length * crossCheckBlocks;

    /// <summary>Called when a segment completes. Runs off-thread.</summary>
    public void SegmentSucceeded(SplitFileInserterSegmentStorage completedSegment)
    {
        if (logMINOR) Logger.Minor(this, "Succeeded segment " + completedSegment + " for " + callback);
        jobRunner.QueueNormalOrDrop(new PersistentJob(context =>
        {
            if (logMINOR) Logger.Minor(this, "Succeeding segment " + completedSegment + " for " + callback);
            if (MaybeFail()) return true;
            if (AllSegmentsSucceeded())
            {
                lock (this)
                {
                    if (HasFinished()) return false;
                    status = Status.GENERATING_METADATA;
                }
                if (logMINOR) Logger.Minor(this, "Generating metadata...");
                try
                {
                    Metadata metadata = EncodeMetadata();
                    lock (this) status = Status.SUCCEEDED;
                    callback.OnSucceeded(metadata);
                }
                catch (IOException)
                {
                    var e1 = new InsertException(InsertExceptionMode.BUCKET_ERROR);
                    lock (this)
                    {
                        failing = e1;
                        status = Status.FAILED;
                    }
                    callback.OnFailed(e1);
                }
                catch (SplitFileInserterSegmentStorage.MissingKeyException)
                {
                    // If we're getting disk corruption on keys, we're probably getting it on the original data too.
                    var e1 = new InsertException(InsertExceptionMode.BUCKET_ERROR, "Missing keys", null);
                    lock (this)
                    {
                        failing = e1;
                        status = Status.FAILED;
                    }
                    callback.OnFailed(e1);
                }
            }
            else if (logMINOR) Logger.Minor(this, "Not all segments succeeded for " + this);
            return true;
        }));
    }

    private bool MaybeFail()
    {
        // Have to check segments before checking for failure because of race conditions.
        if (!AllSegmentsCompletedOrFailed()) return false;
        InsertException e;
        lock (this)
        {
            if (failing == null) return false;
            e = failing;
            if (HasFinished())
            {
                if (logMINOR) Logger.Minor(this, "Maybe fail returning true because already finished");
                return true;
            }
            status = Status.FAILED;
        }
        if (logMINOR) Logger.Minor(this, "Maybe fail returning true with error " + e);
        callback.OnFailed(e);
        return true;
    }

    private bool AllSegmentsCompletedOrFailed()
    {
        foreach (SplitFileInserterSegmentStorage segment in segments)
            if (!segment.HasCompletedOrFailed()) return false;
        if (crossSegments != null)
            foreach (SplitFileInserterCrossSegmentStorage segment in crossSegments)
                if (!segment.HasCompletedOrFailed()) return false;
        return true;
    }

    private bool AllSegmentsSucceeded()
    {
        foreach (SplitFileInserterSegmentStorage segment in segments)
        {
            if (!segment.HasSucceeded()) return false;
            if (logMINOR) Logger.Minor(this, "Succeeded " + segment);
        }
        return true;
    }

    public void AddFailure(InsertException e)
    {
        errors.Inc(e.GetMode());
        lock (this)
        {
            overallStatusDirty = true;
            LazyWriteMetadata();
        }
    }

    public void FailOnDiskError(IOException e) => Fail(new InsertException(InsertExceptionMode.BUCKET_ERROR, e, null));

    public void FailFatalErrorInBlock() => Fail(new InsertException(InsertExceptionMode.FATAL_ERRORS_IN_BLOCKS, errors, null));

    public void FailTooManyRetriesInBlock() => Fail(new InsertException(InsertExceptionMode.TOO_MANY_RETRIES_IN_BLOCKS, errors, null));

    internal void Fail(InsertException e)
    {
        lock (this)
        {
            if (status == Status.SUCCEEDED || status == Status.FAILED || status == Status.GENERATING_METADATA)
            {
                // Not serious but often indicates a problem e.g. we are sending requests after completing.
                Logger.Error(this, "Already finished (" + status + ") but failing with " + e + " (" + this + ")", e);
                return;
            }
            // Only fail once.
            if (failing != null) return;
            failing = e;
        }
        if (e.mode == InsertExceptionMode.BUCKET_ERROR || e.mode == InsertExceptionMode.INTERNAL_ERROR)
            Logger.Error(this, "Failing: " + e + " for " + this, e);
        else
            Logger.Normal(this, "Failing: " + e + " for " + this, e);
        jobRunner.QueueNormalOrDrop(new PersistentJob(context =>
        {
            // Tell the segments to cancel.
            bool allDone = true;
            foreach (SplitFileInserterSegmentStorage segment in segments)
                if (!segment.Cancel()) allDone = false;
            if (crossSegments != null)
                foreach (SplitFileInserterCrossSegmentStorage segment in crossSegments)
                    if (!segment.Cancel()) allDone = false;
            if (allDone)
            {
                lock (this)
                {
                    // Could have beaten us to it in callback.
                    if (HasFinished()) return false;
                    status = Status.FAILED;
                }
                callback.OnFailed(e);
                return true;
            }
            // Wait for them to finish encoding.
            return false;
        }));
    }

    public bool HasFinished()
    {
        lock (this) return status == Status.SUCCEEDED || status == Status.FAILED;
    }

    public Status GetStatus()
    {
        lock (this) return status;
    }

    internal static readonly long LAZY_WRITE_METADATA_DELAY = 5 * 60 * 1000L;

    public void LazyWriteMetadata()
    {
        lock (this)
        {
            if (!persistent) return;
            if (LAZY_WRITE_METADATA_DELAY != 0)
            {
                // The Runnable must be the same object for de-duplication.
                ticker.QueueTimedJob(wrapLazyWriteMetadata, "Write metadata for splitfile", LAZY_WRITE_METADATA_DELAY, false, true);
            }
            else jobRunner.QueueNormalOrDrop(writeMetadataJob);
        }
    }

    protected internal bool IsFinishing()
    {
        lock (this) return failing != null || status == Status.FAILED || status == Status.SUCCEEDED || status == Status.GENERATING_METADATA;
    }

    internal void OnShutdown(ClientContext context) => writeMetadataJob.Run(context);

    /// <exception cref="ChecksumFailedException"/>
    internal void PreadChecksummed(long fileOffset, byte[] buf, int offset, int length)
    {
        byte[] checksumBuf = new byte[checker.ChecksumLength()];
        RAFLock l = raf.LockOpen();
        try
        {
            raf.Pread(fileOffset, buf, offset, length);
            raf.Pread(fileOffset + length, checksumBuf, 0, checker.ChecksumLength());
        }
        finally
        {
            l.Unlock();
        }
        if (!checker.CheckChecksum(buf, offset, length, checksumBuf))
        {
            Array.Clear(buf, offset, length);
            throw new ChecksumFailedException();
        }
    }

    /// <exception cref="ChecksumFailedException"/>
    /// <exception cref="StorageFormatException"/>
    internal byte[] PreadChecksummedWithLength(long fileOffset)
    {
        byte[] checksumBuf = new byte[checker.ChecksumLength()];
        RAFLock l = raf.LockOpen();
        byte[] lengthBuf = new byte[8];
        byte[] buf;
        int length;
        try
        {
            raf.Pread(fileOffset, lengthBuf, 0, lengthBuf.Length);
            long len = new DataInputStream(new MemoryStream(lengthBuf)).ReadLong();
            if (len + fileOffset > rafLength || len > int.MaxValue || len < 0) throw new StorageFormatException("Bogus length " + len);
            length = (int)len;
            buf = new byte[length];
            raf.Pread(fileOffset + lengthBuf.Length, buf, 0, length);
            raf.Pread(fileOffset + length + lengthBuf.Length, checksumBuf, 0, checker.ChecksumLength());
        }
        finally
        {
            l.Unlock();
        }
        if (!checker.CheckChecksum(buf, 0, length, checksumBuf))
        {
            Array.Clear(buf, 0, length);
            throw new ChecksumFailedException();
        }
        return buf;
    }

    public long GetOffsetSegmentStatus(int segNo) => offsetSegmentStatus![segNo];

    internal ILockableRandomAccessBuffer GetRAF() => raf;

    public void OnResume(ClientContext context)
    {
        if (crossSegments != null && status != Status.ENCODED_CROSS_SEGMENTS) StartCrossSegmentEncode();
        else StartSegmentEncode();
    }

    /// <summary>Choose a block to insert.</summary>
    public SplitFileInserterSegmentStorage.BlockInsert? ChooseBlock()
    {
        lock (cooldownLock)
        {
            lock (this)
            {
                if (status == Status.FAILED || status == Status.SUCCEEDED || status == Status.GENERATING_METADATA || failing != null) return null;
            }
            // Generally segments are fairly well balanced, so pick a random segment then a random key from it.
            randomSegmentIterator.Reset(random);
            while (randomSegmentIterator.HasNext())
            {
                SplitFileInserterSegmentStorage segment = randomSegmentIterator.Next();
                SplitFileInserterSegmentStorage.BlockInsert? ret = segment.ChooseBlock();
                if (ret != null)
                {
                    noBlocksToSend = false;
                    return ret;
                }
            }
            noBlocksToSend = true;
            return null;
        }
    }

    public bool NoBlocksToSend()
    {
        lock (cooldownLock) return noBlocksToSend;
    }

    public long CountAllKeys() => segments.Sum(s => (long)s.totalBlockCount);

    public long CountSendableKeys() => segments.Sum(s => (long)s.CountSendableKeys());

    public int GetTotalBlockCount() => totalDataBlocks + totalCheckBlocks + crossCheckBlocks * segments.Length;

    public void ClearCooldown()
    {
        lock (cooldownLock) noBlocksToSend = false;
        callback.ClearCooldown();
    }

    /// <returns>-1 if the insert has finished, 0 if it has blocks to send, otherwise long.MaxValue.</returns>
    public long GetWakeupTime(ClientContext context, long now)
    {
        if (HasFinished()) return -1;
        return NoBlocksToSend() ? long.MaxValue : 0;
    }
}
