using System.Runtime.CompilerServices;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Freenet.Support.Mathematics;
using static Freenet.Client.FetchException;
using static Freenet.Client.InsertContext;
using COMPRESSOR_TYPE = Freenet.Support.Compress.ICompressor.COMPRESSOR_TYPE;

namespace Freenet.Client.Async;

/// <summary>
/// Stores the state for a SplitFileFetcher, persisted to a LockableRandomAccessBuffer (a single
/// random access file), with most of the metadata in memory (port of
/// freenet.client.async.SplitFileFetcherStorage).
/// <para>
/// On-disk layout: block storage (decoded data, one segment at a time), key list (checksummed
/// per segment), segment status (checksummed per segment), general progress, main Bloom filter,
/// per-segment Bloom filters, the original metadata, the original details, the basic settings,
/// then a footer (basic settings length, checksum, flags, checksum type, version, magic). All
/// checksums are 4-byte CRC32s. The layout is fred's, so a download started by fred can be
/// resumed from its storage file.
/// </para>
/// </summary>
public class SplitFileFetcherStorage
{
    private static volatile bool logMINOR;
    private static volatile bool logDEBUG;

    static SplitFileFetcherStorage()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() =>
        {
            logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(SplitFileFetcherStorage));
            logDEBUG = Logger.ShouldLog(LogLevel.DEBUG, typeof(SplitFileFetcherStorage));
        }));
    }

    internal readonly ISplitFileFetcherStorageCallback fetcher;
    /// <summary>The underlying presumably-on-disk storage.</summary>
    private readonly ILockableRandomAccessBuffer raf;
    private readonly long rafLength;
    /// <summary>
    /// If true we will complete the download by truncating the file. Cross-check blocks are kept
    /// after all the main data and check blocks for the whole file.
    /// </summary>
    internal readonly bool completeViaTruncation;
    /// <summary>The segments.</summary>
    internal readonly SplitFileFetcherSegmentStorage[] segments;
    /// <summary>The cross-segments. Null if no cross-segments.</summary>
    internal readonly SplitFileFetcherCrossSegmentStorage[]? crossSegments;
    /// <summary>Random iterator for segment selection. LOCKING: must synchronize on the iterator.</summary>
    private readonly RandomArrayIterator<SplitFileFetcherSegmentStorage> randomSegmentIterator;

    /// <summary>If the splitfile has a common encryption algorithm, this is it.</summary>
    internal readonly byte splitfileSingleCryptoAlgorithm;
    /// <summary>If the splitfile has a common encryption key, this is it.</summary>
    internal readonly byte[]? splitfileSingleCryptoKey;
    /// <summary>FEC codec for the splitfile, if needed.</summary>
    public readonly FECCodec? fecCodec;
    internal readonly ITicker ticker;
    internal readonly IPersistentJobRunner jobRunner;
    internal readonly MemoryLimitedJobRunner memoryLimitedJobRunner;
    /// <summary>Final length of the downloaded data, before decompression, filtering etc.</summary>
    internal readonly long finalLength;
    /// <summary>Final length of the downloaded data, after decompression.</summary>
    internal readonly long decompressedLength;
    internal readonly SplitfileAlgorithm splitfileType;
    /// <summary>MIME type etc. Set on construction and passed to onSuccess().</summary>
    internal readonly ClientMetadata clientMetadata;
    /// <summary>Decompressors. Set on construction and passed to onSuccess().</summary>
    internal readonly List<COMPRESSOR_TYPE> decompressors;
    /// <summary>False = transient (the RAF is scratch space); true = must be resumable after a restart.</summary>
    internal readonly bool persistent;

    private bool finishedFetcher;
    private bool finishedEncoding;
    private bool cancelled;
    private bool succeeded;

    /// <summary>Errors. For now, this is not persisted (FIXME in fred).</summary>
    private FailureCodeTracker errors;
    internal readonly int maxRetries;
    /// <summary>Every cooldownTries attempts, a key will enter cooldown, and won't be re-tried for a period.</summary>
    internal readonly int cooldownTries;
    /// <summary>Cooldown lasts this long for each key.</summary>
    internal readonly long cooldownLength;
    /// <summary>Only set if all segments are in cooldown.</summary>
    private long overallCooldownWakeupTime;
    internal readonly CompatibilityMode finalMinCompatMode;

    /// <summary>Contains Bloom filters.</summary>
    internal readonly SplitFileFetcherKeyListener keyListener;

    internal readonly RandomSource random;

    /// <summary>Offset to start of the key lists in bytes.</summary>
    internal readonly long offsetKeyList;
    /// <summary>Offset to start of the segment statuses in bytes.</summary>
    internal readonly long offsetSegmentStatus;
    /// <summary>Offset to start of the general progress section.</summary>
    internal readonly long offsetGeneralProgress;
    /// <summary>Offset to start of the main Bloom filter in bytes.</summary>
    internal readonly long offsetMainBloomFilter;
    /// <summary>Offset to start of the per-segment Bloom filters in bytes.</summary>
    internal readonly long offsetSegmentBloomFilters;
    /// <summary>Offset to start of the original metadata in bytes.</summary>
    internal readonly long offsetOriginalMetadata;
    /// <summary>Offset to start of the original details (URIs, client details) in bytes.</summary>
    internal readonly long offsetOriginalDetails;
    /// <summary>Offset to start of the basic settings in bytes.</summary>
    internal readonly long offsetBasicSettings;
    /// <summary>Length of all section checksums.</summary>
    internal readonly int checksumLength;
    /// <summary>Checksum implementation.</summary>
    internal readonly ChecksumChecker checksumChecker;
    private bool hasCheckedDatastore;
    private bool dirtyGeneralProgress;
    internal const long HAS_CHECKED_DATASTORE_FLAG = 1;
    /// <summary>Fixed value posted at the end of the file (if plaintext!).</summary>
    internal const long END_MAGIC = 0x28b32d99416eb6efL;
    /// <summary>Current format version.</summary>
    internal const int VERSION = 1;

    /// <summary>Segments we need to tryStartDecode() on because their metadata was corrupted on startup.</summary>
    private List<SplitFileFetcherSegmentStorage>? segmentsToTryDecode;

    private readonly IPersistentJob writeMetadataJob;
    private readonly IRunnable wrapLazyWriteMetadata;

    /// <summary>
    /// Construct a new SplitFileFetcherStorage from metadata. Creates the RandomAccessBuffer and
    /// writes the initial data to it.
    /// </summary>
    /// <param name="storageFile">If non-null, use this (existing, empty) file for the data and complete via truncation.</param>
    /// <exception cref="FetchException">If the metadata is unusable.</exception>
    /// <exception cref="MetadataParseException"/>
    /// <exception cref="IOException">If the storage could not be created.</exception>
    public SplitFileFetcherStorage(Metadata metadata, ISplitFileFetcherStorageCallback fetcher,
        IList<COMPRESSOR_TYPE> decompressors, ClientMetadata? clientMetadata,
        bool topDontCompress, short topCompatibilityMode, FetchContext origFetchContext,
        bool realTime, IKeySalter salt, FreenetURI thisKey, FreenetURI origKey,
        bool isFinalFetch, byte[] clientDetails, RandomSource random,
        IBucketFactory tempBucketFactory, ILockableRandomAccessBufferFactory rafFactory,
        IPersistentJobRunner exec, ITicker ticker, MemoryLimitedJobRunner memoryLimitedJobRunner,
        ChecksumChecker checker, bool persistent,
        string? storageFile, IFileRandomAccessBufferFactory? diskSpaceCheckingRAFFactory,
        IKeysFetchingLocally? keysFetching)
    {
        (writeMetadataJob, wrapLazyWriteMetadata) = MakeWriteMetadataJobs();
        this.fetcher = fetcher;
        jobRunner = exec;
        this.ticker = ticker;
        this.memoryLimitedJobRunner = memoryLimitedJobRunner;
        finalLength = metadata.DataLength();
        decompressedLength = metadata.UncompressedDataLength();
        splitfileType = metadata.GetSplitfileType()!;
        fecCodec = FECCodec.GetInstance(splitfileType);
        this.decompressors = decompressors as List<COMPRESSOR_TYPE> ?? new List<COMPRESSOR_TYPE>(decompressors);
        this.random = random;
        errors = new FailureCodeTracker(false);
        checksumChecker = checker;
        checksumLength = checker.ChecksumLength();
        this.persistent = persistent;
        completeViaTruncation = storageFile != null;
        if (decompressors.Count > 1)
            Logger.Error(this, "Multiple decompressors: " + decompressors.Count + " - this is almost certainly a bug", new Exception("debug"));
        this.clientMetadata = clientMetadata == null ? new ClientMetadata() : clientMetadata.Clone(); // copy it as in SingleFileFetcher
        SplitFileSegmentKeys[] segmentKeys = metadata.GetSegmentKeys()!;
        CompatibilityMode minCompatMode = metadata.GetMinCompatMode();
        CompatibilityMode maxCompatMode = metadata.GetMaxCompatMode();

        int crossCheckBlocks = metadata.GetCrossCheckBlocks();

        maxRetries = origFetchContext.maxSplitfileBlockRetries;
        cooldownTries = origFetchContext.GetCooldownRetries();
        cooldownLength = origFetchContext.GetCooldownTime();
        splitfileSingleCryptoAlgorithm = metadata.GetSplitfileCryptoAlgorithm();
        splitfileSingleCryptoKey = metadata.GetSplitfileCryptoKey();

        // These are approximate values, the number of blocks per segment varies.
        int blocksPerSegment = metadata.GetDataBlocksPerSegment();
        int checkBlocksPerSegment = metadata.GetCheckBlocksPerSegment();

        int splitfileDataBlocks = 0;
        int splitfileCheckBlocks = 0;

        long storedBlocksLength;
        long storedKeysLength = 0;
        long storedSegmentStatusLength = 0;
        // Only non-zero if the cross-check blocks are stored separately i.e. if completeViaTruncation
        long storedCrossCheckBlocksLength;

        foreach (SplitFileSegmentKeys keys in segmentKeys)
        {
            int dataBlocks = keys.GetDataBlocks();
            // Here data blocks include cross-segment blocks.
            int checkBlocks = keys.GetCheckBlocks();
            splitfileDataBlocks += dataBlocks;
            splitfileCheckBlocks += checkBlocks;
            storedKeysLength += SplitFileFetcherSegmentStorage.StoredKeysLength(dataBlocks, checkBlocks, splitfileSingleCryptoKey != null, checksumLength);
            storedSegmentStatusLength += SplitFileFetcherSegmentStorage.PaddedStoredSegmentStatusLength(dataBlocks - crossCheckBlocks, checkBlocks,
                crossCheckBlocks, maxRetries != -1, checksumLength, persistent);
        }

        int totalCrossCheckBlocks = segmentKeys.Length * crossCheckBlocks;
        splitfileDataBlocks -= totalCrossCheckBlocks;
        if (completeViaTruncation)
        {
            storedCrossCheckBlocksLength = (long)totalCrossCheckBlocks * CHKBlock.DATA_LENGTH;
            storedBlocksLength = (long)splitfileDataBlocks * CHKBlock.DATA_LENGTH;
        }
        else
        {
            storedCrossCheckBlocksLength = 0;
            storedBlocksLength = ((long)splitfileDataBlocks + totalCrossCheckBlocks) * CHKBlock.DATA_LENGTH;
        }

        int segmentCount = metadata.GetSegmentCount();
        if (segmentCount <= 0) throw new InvalidOperationException("A splitfile has to have at least one segment");

        if (splitfileType == SplitfileAlgorithm.NONREDUNDANT)
        {
            if (splitfileCheckBlocks > 0)
            {
                Logger.Error(this, "Splitfile type is SPLITFILE_NONREDUNDANT yet " + splitfileCheckBlocks + " check blocks found!! : " + this);
                throw new FetchException(FetchExceptionMode.INVALID_METADATA, "Splitfile type is non-redundant yet have " + splitfileCheckBlocks + " check blocks");
            }
        }
        else if (splitfileType == SplitfileAlgorithm.ONION_STANDARD)
        {
            bool dontCompress = decompressors.Count == 0;
            if (topCompatibilityMode != 0)
            {
                // If we have top compatibility mode, then we can give a definitive answer immediately.
                if (minCompatMode == CompatibilityMode.COMPAT_UNKNOWN ||
                    !(minCompatMode.Ordinal() > topCompatibilityMode || maxCompatMode.Ordinal() < topCompatibilityMode))
                {
                    minCompatMode = maxCompatMode = CompatibilityMode.Values()[topCompatibilityMode];
                    dontCompress = topDontCompress;
                }
                else
                    throw new FetchException(FetchExceptionMode.INVALID_METADATA, "Top compatibility mode is incompatible with detected compatibility mode");
            }
            // We assume we are the bottom layer. If the top-block stats are passed in then we can safely say the report is definitive.
            fetcher.OnSplitfileCompatibilityMode(minCompatMode, maxCompatMode, metadata.GetCustomSplitfileKey(), dontCompress, true, topCompatibilityMode != 0);

            if (blocksPerSegment > origFetchContext.maxDataBlocksPerSegment || checkBlocksPerSegment > origFetchContext.maxCheckBlocksPerSegment)
                throw new FetchException(FetchExceptionMode.TOO_MANY_BLOCKS_PER_SEGMENT, "Too many blocks per segment: " + blocksPerSegment + " data, " + checkBlocksPerSegment + " check");
        }
        else throw new MetadataParseException("Unknown splitfile format: " + splitfileType);

        if (logMINOR)
            Logger.Minor(this, "Algorithm: " + splitfileType + ", blocks per segment: " + blocksPerSegment +
                ", check blocks per segment: " + checkBlocksPerSegment + ", segments: " + segmentCount +
                ", data blocks: " + splitfileDataBlocks + ", check blocks: " + splitfileCheckBlocks);
        segments = new SplitFileFetcherSegmentStorage[segmentCount]; // initially null on all entries
        randomSegmentIterator = new RandomArrayIterator<SplitFileFetcherSegmentStorage>(segments);

        long checkLength = 1L * (splitfileDataBlocks - segmentCount * crossCheckBlocks) * CHKBlock.DATA_LENGTH;
        if (checkLength > finalLength && checkLength - finalLength > CHKBlock.DATA_LENGTH)
            throw new FetchException(FetchExceptionMode.INVALID_METADATA, "Splitfile is " + checkLength + " bytes long but length is " + finalLength + " bytes");

        byte[] localSalt = new byte[32];
        random.NextBytes(localSalt);

        keyListener = new SplitFileFetcherKeyListener(fetcher, this, false,
            localSalt, splitfileDataBlocks + totalCrossCheckBlocks + splitfileCheckBlocks, blocksPerSegment + checkBlocksPerSegment, segmentCount);

        finalMinCompatMode = minCompatMode;

        offsetKeyList = storedBlocksLength + storedCrossCheckBlocksLength;
        offsetSegmentStatus = offsetKeyList + storedKeysLength;

        byte[] generalProgress = EncodeGeneralProgress();

        if (persistent)
        {
            offsetGeneralProgress = offsetSegmentStatus + storedSegmentStatusLength;
            offsetMainBloomFilter = offsetGeneralProgress + generalProgress.Length;
            offsetSegmentBloomFilters = offsetMainBloomFilter + keyListener.PaddedMainBloomFilterSize();
            offsetOriginalMetadata = offsetSegmentBloomFilters + keyListener.TotalSegmentBloomFiltersSize();
        }
        else
        {
            // Don't store anything except the blocks and the key list.
            offsetGeneralProgress = offsetMainBloomFilter = offsetSegmentBloomFilters = offsetOriginalMetadata = offsetSegmentStatus;
        }

        long dataOffset = 0;
        long crossCheckBlocksOffset = storedBlocksLength; // Only used if completeViaTruncation
        long segmentKeysOffset = offsetKeyList;
        long segmentStatusOffset = offsetSegmentStatus;

        for (int i = 0; i < segments.Length; i++)
        {
            SplitFileSegmentKeys keys = segmentKeys[i];
            // Segment keys getDataBlocks() includes cross-check blocks
            int dataBlocks = keys.GetDataBlocks() - crossCheckBlocks;
            int checkBlocks = keys.GetCheckBlocks();
            if (dataBlocks > origFetchContext.maxDataBlocksPerSegment || checkBlocks > origFetchContext.maxCheckBlocksPerSegment)
                throw new FetchException(FetchExceptionMode.TOO_MANY_BLOCKS_PER_SEGMENT, "Too many blocks per segment: " + blocksPerSegment + " data, " + checkBlocksPerSegment + " check");
            segments[i] = new SplitFileFetcherSegmentStorage(this, i, splitfileType,
                dataBlocks, checkBlocks, crossCheckBlocks, dataOffset,
                completeViaTruncation ? crossCheckBlocksOffset : -1, // Put at end if truncating.
                segmentKeysOffset, segmentStatusOffset,
                maxRetries != -1, keys, keysFetching);
            dataOffset += dataBlocks * CHKBlock.DATA_LENGTH;
            if (!completeViaTruncation) dataOffset += crossCheckBlocks * CHKBlock.DATA_LENGTH;
            else crossCheckBlocksOffset += crossCheckBlocks * CHKBlock.DATA_LENGTH;
            segmentKeysOffset += SplitFileFetcherSegmentStorage.StoredKeysLength(dataBlocks + crossCheckBlocks, checkBlocks, splitfileSingleCryptoKey != null, checksumLength);
            segmentStatusOffset += SplitFileFetcherSegmentStorage.PaddedStoredSegmentStatusLength(dataBlocks, checkBlocks,
                crossCheckBlocks, maxRetries != -1, checksumLength, persistent);
            for (int j = 0; j < dataBlocks + crossCheckBlocks + checkBlocks; j++)
                keyListener.AddKey(keys.GetKey(j, null, false)!.GetNodeKey(false), i, salt);
            if (logDEBUG)
                Logger.Debug(this, "Segment " + i + ": data blocks offset " + segments[i].segmentBlockDataOffset + " cross-check blocks offset " + segments[i].segmentCrossCheckBlockDataOffset + " for segment " + i + " of " + this);
        }
        System.Diagnostics.Debug.Assert(dataOffset == storedBlocksLength);
        System.Diagnostics.Debug.Assert(segmentKeysOffset == storedBlocksLength + storedCrossCheckBlocksLength + storedKeysLength);
        System.Diagnostics.Debug.Assert(segmentStatusOffset == storedBlocksLength + storedCrossCheckBlocksLength + storedKeysLength + storedSegmentStatusLength);
        // Lie about the required number of blocks: progress over 100% is more annoying than finishing at 98%.
        fetcher.SetSplitfileBlocks(splitfileDataBlocks + totalCrossCheckBlocks, splitfileCheckBlocks);

        keyListener.FinishedSetup();

        if (crossCheckBlocks != 0)
        {
            // The PRNG is seeded from the splitfile hashes, so this allocation is part of the format.
            JavaRandom crossSegmentRandom = MersenneTwister.CreateUnsynchronized(Metadata.GetCrossSegmentSeed(metadata.GetHashes(), metadata.GetHashThisLayerOnly()));
            // Cross segment redundancy: Allocate the blocks.
            crossSegments = new SplitFileFetcherCrossSegmentStorage[segments.Length];
            int segLen = blocksPerSegment;
            int deductBlocksFromSegments = metadata.GetDeductBlocksFromSegments();
            for (int i = 0; i < crossSegments.Length; i++)
            {
                Logger.Normal(this, "Allocating blocks (on fetch) for cross segment " + i);
                if (segments.Length - i == deductBlocksFromSegments) segLen--;
                var seg = new SplitFileFetcherCrossSegmentStorage(i, segLen, crossCheckBlocks, this, fecCodec!);
                crossSegments[i] = seg;
                for (int j = 0; j < segLen; j++) AllocateCrossDataBlock(seg, crossSegmentRandom); // Allocate random data blocks
                for (int j = 0; j < crossCheckBlocks; j++) AllocateCrossCheckBlock(seg, crossSegmentRandom); // Allocate check blocks
            }
        }
        else crossSegments = null;

        long totalLength;
        IBucket? metadataTemp;
        byte[]? encodedURI;
        byte[]? encodedBasicSettings;
        if (persistent)
        {
            // Write the metadata to a temporary file to get its exact length.
            metadataTemp = tempBucketFactory.MakeBucket(-1);
            Stream os = metadataTemp.GetOutputStream();
            Stream cos = ChecksumOutputStream(os);
            try
            {
                // Need something bigger than a CRC for this...
                var mos = new MultiHashOutputStream(cos, HashType.SHA256.bitmask);
                var mdos = new DataOutputStream(mos, leaveOpen: true);
                metadata.WriteTo(mdos);
                mdos.Flush();
                mos.GetResults()[0].WriteTo(cos);
            }
            catch (MetadataUnresolvedException e)
            {
                throw new FetchException(FetchExceptionMode.INTERNAL_ERROR, "Metadata not resolved starting splitfile fetch?!: " + e, e);
            }
            cos.Dispose();
            long metadataLength = metadataTemp.Size();
            offsetOriginalDetails = offsetOriginalMetadata + metadataLength;

            encodedURI = EncodeAndChecksumOriginalDetails(thisKey, origKey, clientDetails, isFinalFetch);
            offsetBasicSettings = offsetOriginalDetails + encodedURI.Length;

            encodedBasicSettings = EncodeBasicSettings(splitfileDataBlocks, splitfileCheckBlocks, crossCheckBlocks * segments.Length);
            totalLength =
                offsetBasicSettings + // rest of file
                encodedBasicSettings.Length + // basic settings
                4 + // length of basic settings
                checksumLength + // might as well checksum the footer as well
                4 + // version
                4 + // flags
                2 + // checksum type
                8; // magic
        }
        else
        {
            totalLength = offsetSegmentStatus;
            offsetOriginalDetails = offsetBasicSettings = offsetSegmentStatus;
            metadataTemp = null;
            encodedURI = encodedBasicSettings = null;
        }

        // Create the actual LockableRandomAccessBuffer
        rafLength = totalLength;
        if (storageFile != null)
        {
            if (!File.Exists(storageFile)) throw new IOException("Must have already created storage file");
            if (new FileInfo(storageFile).Length > 0) throw new IOException("Storage file must be empty");
            raf = diskSpaceCheckingRAFFactory!.CreateNewRAF(storageFile, totalLength, random);
            Logger.Normal(this, "Creating splitfile storage file for complete-via-truncation: " + storageFile);
        }
        else raf = rafFactory.MakeRAF(totalLength);
        RAFLock rafLock = raf.LockOpen();
        try
        {
            for (int i = 0; i < segments.Length; i++) segments[i].WriteKeysWithChecksum(segmentKeys[i]);
            if (persistent)
            {
                foreach (SplitFileFetcherSegmentStorage segment in segments) segment.WriteMetadata();
                raf.Pwrite(offsetGeneralProgress, generalProgress, 0, generalProgress.Length);
                keyListener.InnerWriteMainBloomFilter(offsetMainBloomFilter);
                keyListener.InitialWriteSegmentBloomFilters(offsetSegmentBloomFilters);
                BucketTools.CopyTo(metadataTemp!, raf, offsetOriginalMetadata, -1);
                metadataTemp!.Free();
                raf.Pwrite(offsetOriginalDetails, encodedURI!, 0, encodedURI!.Length);
                raf.Pwrite(offsetBasicSettings, encodedBasicSettings!, 0, encodedBasicSettings!.Length);

                // This bit is tricky because the version is included in the checksum.
                byte[] bufToWrite = BigEndian(dos => dos.WriteInt(encodedBasicSettings.Length - checksumLength));
                byte[] version = BigEndian(dos =>
                {
                    dos.WriteInt(0); // flags
                    dos.WriteShort(checksumChecker.GetChecksumTypeID());
                    dos.WriteInt(VERSION);
                });
                byte[] bufToChecksum = new byte[bufToWrite.Length + version.Length];
                bufToWrite.CopyTo(bufToChecksum, 0);
                version.CopyTo(bufToChecksum, bufToWrite.Length);
                byte[] checksum = checksumChecker.GenerateChecksum(bufToChecksum);
                // Pointers.
                raf.Pwrite(offsetBasicSettings + encodedBasicSettings.Length, bufToWrite, 0, bufToWrite.Length);
                // Checksum.
                raf.Pwrite(offsetBasicSettings + encodedBasicSettings.Length + bufToWrite.Length, checksum, 0, checksum.Length);
                // Version.
                raf.Pwrite(offsetBasicSettings + encodedBasicSettings.Length + bufToWrite.Length + checksum.Length, version, 0, version.Length);
                // Write magic last.
                byte[] buf = BigEndian(dos => dos.WriteLong(END_MAGIC));
                raf.Pwrite(totalLength - 8, buf, 0, 8);
            }
        }
        finally
        {
            rafLock.Unlock();
        }
        if (logMINOR) Logger.Minor(this, "Fetching " + thisKey + " on " + this + " for " + fetcher);
    }

    internal static byte[] BigEndian(Action<DataOutputStream> write)
    {
        var baos = new MemoryStream();
        using (var dos = new DataOutputStream(baos, leaveOpen: true)) write(dos);
        return baos.ToArray();
    }

    private static DataInputStream Dis(byte[] buf) => new(new MemoryStream(buf));

    /// <summary>
    /// Construct a SplitFileFetcherStorage from a stored RandomAccessBuffer, and appropriate
    /// local settings passed in.
    /// </summary>
    /// <param name="newSalt">True if the global salt has changed.</param>
    /// <param name="salt">The global salter.</param>
    /// <exception cref="IOException">If the restore failed because of a failure to read from disk.</exception>
    /// <exception cref="StorageFormatException"/>
    /// <exception cref="FetchException">If the request has already failed.</exception>
    public SplitFileFetcherStorage(ILockableRandomAccessBuffer raf, bool realTime,
        ISplitFileFetcherStorageCallback callback, FetchContext origContext,
        RandomSource random, IPersistentJobRunner exec, IKeysFetchingLocally? keysFetching,
        ITicker ticker, MemoryLimitedJobRunner memoryLimitedJobRunner, ChecksumChecker checker,
        bool newSalt, IKeySalter salt, bool resumed, bool completeViaTruncation)
    {
        (writeMetadataJob, wrapLazyWriteMetadata) = MakeWriteMetadataJobs();
        persistent = true;
        this.raf = raf;
        fetcher = callback;
        this.ticker = ticker;
        jobRunner = exec;
        this.memoryLimitedJobRunner = memoryLimitedJobRunner;
        this.random = random;
        checksumChecker = checker;
        checksumLength = checker.ChecksumLength();
        maxRetries = origContext.maxSplitfileBlockRetries;
        cooldownTries = origContext.GetCooldownRetries();
        cooldownLength = origContext.GetCooldownTime();
        errors = new FailureCodeTracker(false); // FIXME (fred) persist???
        this.completeViaTruncation = completeViaTruncation;
        rafLength = raf.Size();
        if (raf.Size() < 8 /* FIXME more! */) throw new StorageFormatException("Too short");
        // Last 8 bytes: Magic value.
        byte[] buf = new byte[8];
        raf.Pread(rafLength - 8, buf, 0, 8);
        if (Dis(buf).ReadLong() != END_MAGIC) throw new StorageFormatException("Wrong magic bytes");
        // 4 bytes before that: Version.
        byte[] versionBuf = new byte[4];
        raf.Pread(rafLength - 12, versionBuf, 0, 4);
        int version = Dis(versionBuf).ReadInt();
        if (version != 1) throw new StorageFormatException("Wrong version " + version);
        // 2 bytes: Checksum type
        byte[] checksumTypeBuf = new byte[2];
        raf.Pread(rafLength - 14, checksumTypeBuf, 0, 2);
        int checksumType = Dis(checksumTypeBuf).ReadShort();
        if (checksumType != ChecksumChecker.CHECKSUM_CRC) throw new StorageFormatException("Unknown checksum type " + checksumType);
        // 4 bytes: Flags. Unused at present.
        byte[] flagsBuf = new byte[4];
        raf.Pread(rafLength - 18, flagsBuf, 0, 4);
        int flags = Dis(flagsBuf).ReadInt();
        if (flags != 0) throw new StorageFormatException("Unknown flags: " + flags);
        // 4 bytes basic settings length and a checksum, which includes both the settings length and the version.
        buf = new byte[14];
        raf.Pread(rafLength - (22 + checksumLength), buf, 0, 4);
        byte[] checksum = new byte[checksumLength];
        raf.Pread(rafLength - (18 + checksumLength), checksum, 0, checksumLength);
        Array.Copy(flagsBuf, 0, buf, 4, 4);
        Array.Copy(checksumTypeBuf, 0, buf, 8, 2);
        Array.Copy(versionBuf, 0, buf, 10, 4);
        if (!checksumChecker.CheckChecksum(buf, 0, 14, checksum))
            throw new StorageFormatException("Checksum failed on basic settings length and version");
        int basicSettingsLength = Dis(buf).ReadInt();
        if (basicSettingsLength < 0 || basicSettingsLength + 12 + 4 + checksumLength > raf.Size() || basicSettingsLength > 1024 * 1024)
            throw new StorageFormatException("Bad basic settings length");
        byte[] basicSettingsBuffer = new byte[basicSettingsLength];
        long basicSettingsOffset = rafLength - (18 + 4 + checksumLength * 2 + basicSettingsLength);
        try
        {
            PreadChecksummed(basicSettingsOffset, basicSettingsBuffer, 0, basicSettingsLength);
        }
        catch (ChecksumFailedException)
        {
            throw new StorageFormatException("Basic settings checksum invalid");
        }
        DataInputStream dis = Dis(basicSettingsBuffer);
        try
        {
            short s = dis.ReadShort();
            try
            {
                splitfileType = SplitfileAlgorithm.GetByCode(s);
            }
            catch (ArgumentException)
            {
                throw new StorageFormatException("Invalid splitfile type " + s);
            }
            fecCodec = FECCodec.GetInstance(splitfileType);
            splitfileSingleCryptoAlgorithm = dis.ReadByte();
            if (!Metadata.IsValidSplitfileCryptoAlgorithm(splitfileSingleCryptoAlgorithm))
                throw new StorageFormatException("Invalid splitfile crypto algorithm " + splitfileType);
            if (dis.ReadBoolean())
            {
                splitfileSingleCryptoKey = new byte[32];
                dis.ReadFully(splitfileSingleCryptoKey);
            }
            else splitfileSingleCryptoKey = null;
            finalLength = dis.ReadLong();
            if (finalLength < 0) throw new StorageFormatException("Invalid final length " + finalLength);
            decompressedLength = dis.ReadLong();
            if (decompressedLength < 0) throw new StorageFormatException("Invalid decompressed length " + decompressedLength);
            try
            {
                clientMetadata = ClientMetadata.Construct(dis);
            }
            catch (MetadataParseException)
            {
                throw new StorageFormatException("Invalid MIME type");
            }
            int decompressorCount = dis.ReadInt();
            if (decompressorCount < 0) throw new StorageFormatException("Invalid decompressor count " + decompressorCount);
            var decomp = new List<COMPRESSOR_TYPE>(Math.Min(decompressorCount, 16));
            for (int i = 0; i < decompressorCount; i++)
            {
                short type = dis.ReadShort();
                COMPRESSOR_TYPE d = COMPRESSOR_TYPE.GetCompressorByMetadataID(type) ?? throw new StorageFormatException("Invalid decompressor ID " + type);
                decomp.Add(d);
            }
            decompressors = decomp;
            offsetKeyList = ReadOffset(dis, "key list");
            offsetSegmentStatus = ReadOffset(dis, "segment status");
            offsetGeneralProgress = ReadOffset(dis, "general progress");
            offsetMainBloomFilter = ReadOffset(dis, "main bloom filter");
            offsetSegmentBloomFilters = ReadOffset(dis, "segment bloom filters");
            offsetOriginalMetadata = ReadOffset(dis, "original metadata");
            offsetOriginalDetails = ReadOffset(dis, "original metadata");
            offsetBasicSettings = dis.ReadLong();
            if (offsetBasicSettings != basicSettingsOffset)
                throw new StorageFormatException("Invalid basic settings offset (not the same as computed)");
            if (completeViaTruncation != dis.ReadBoolean())
                throw new StorageFormatException("Complete via truncation flag is wrong");
            int compatMode = dis.ReadInt();
            // Bug kept from fred: "> length" lets compatMode == length through (then out of range).
            if (compatMode < 0 || compatMode >= CompatibilityMode.Values().Count)
                throw new StorageFormatException("Invalid compatibility mode " + compatMode);
            finalMinCompatMode = CompatibilityMode.Values()[compatMode];
            int segmentCount = dis.ReadInt();
            if (segmentCount <= 0) throw new StorageFormatException("Invalid segment count " + segmentCount);
            segments = new SplitFileFetcherSegmentStorage[segmentCount];
            randomSegmentIterator = new RandomArrayIterator<SplitFileFetcherSegmentStorage>(segments);
            long totalDataBlocks = dis.ReadInt();
            if (totalDataBlocks < 0) throw new StorageFormatException("Invalid total data blocks " + totalDataBlocks);
            int totalCheckBlocks = dis.ReadInt();
            if (totalCheckBlocks < 0) throw new StorageFormatException("Invalid total check blocks " + totalDataBlocks);
            int totalCrossCheckBlocks = dis.ReadInt();
            if (totalCrossCheckBlocks < 0) throw new StorageFormatException("Invalid total cross-check blocks " + totalDataBlocks);
            if (totalDataBlocks + totalCheckBlocks + totalCrossCheckBlocks <= 0)
                throw new StorageFormatException("Total number of blocks in splitfile is non-positive");
            long dataOffset = 0;
            long crossCheckBlocksOffset = completeViaTruncation ? totalDataBlocks * CHKBlock.DATA_LENGTH : 0;
            long segmentKeysOffset = offsetKeyList;
            long segmentStatusOffset = offsetSegmentStatus;
            int countDataBlocks = 0;
            int countCheckBlocks = 0;
            int countCrossCheckBlocks = 0;
            for (int i = 0; i < segments.Length; i++)
            {
                segments[i] = new SplitFileFetcherSegmentStorage(this, dis, i, maxRetries != -1,
                    dataOffset, completeViaTruncation ? crossCheckBlocksOffset : -1,
                    segmentKeysOffset, segmentStatusOffset, keysFetching);
                int dataBlocks = segments[i].dataBlocks;
                countDataBlocks += dataBlocks;
                int checkBlocks = segments[i].checkBlocks;
                countCheckBlocks += checkBlocks;
                int crossCheckBlocks = segments[i].crossSegmentCheckBlocks;
                countCrossCheckBlocks += crossCheckBlocks;
                dataOffset += dataBlocks * CHKBlock.DATA_LENGTH;
                if (completeViaTruncation) crossCheckBlocksOffset += crossCheckBlocks * CHKBlock.DATA_LENGTH;
                else dataOffset += crossCheckBlocks * CHKBlock.DATA_LENGTH;
                segmentKeysOffset += SplitFileFetcherSegmentStorage.StoredKeysLength(dataBlocks + crossCheckBlocks, checkBlocks, splitfileSingleCryptoKey != null, checksumLength);
                segmentStatusOffset += SplitFileFetcherSegmentStorage.PaddedStoredSegmentStatusLength(dataBlocks, checkBlocks,
                    crossCheckBlocks, maxRetries != -1, checksumLength, true);
                if (dataOffset > rafLength)
                    throw new StorageFormatException("Data offset past end of file " + dataOffset + " of " + rafLength);
                if (segments[i].segmentCrossCheckBlockDataOffset > rafLength)
                    throw new StorageFormatException("Cross-check blocks offset past end of file " + segments[i].segmentCrossCheckBlockDataOffset + " of " + rafLength);
                if (logDEBUG)
                    Logger.Debug(this, "Segment " + i + ": data blocks offset " + segments[i].segmentBlockDataOffset + " cross-check blocks offset " + segments[i].segmentCrossCheckBlockDataOffset + " for segment " + i + " of " + this);
            }
            if (countDataBlocks != totalDataBlocks)
                throw new StorageFormatException("Total data blocks " + countDataBlocks + " but expected " + totalDataBlocks);
            if (countCheckBlocks != totalCheckBlocks)
                throw new StorageFormatException("Total check blocks " + countCheckBlocks + " but expected " + totalCheckBlocks);
            if (countCrossCheckBlocks != totalCrossCheckBlocks)
                throw new StorageFormatException("Total cross-check blocks " + countCrossCheckBlocks + " but expected " + totalCrossCheckBlocks);
            int crossSegmentCount = dis.ReadInt();
            if (crossSegmentCount < 0) throw new StorageFormatException("Invalid cross-segment count " + crossSegmentCount); // Java: NegativeArraySizeException
            crossSegments = crossSegmentCount == 0 ? null : new SplitFileFetcherCrossSegmentStorage[crossSegmentCount];
            for (int i = 0; i < crossSegmentCount; i++)
                crossSegments![i] = new SplitFileFetcherCrossSegmentStorage(this, i, dis);
            keyListener = new SplitFileFetcherKeyListener(this, fetcher, dis, false, newSalt);
        }
        catch (IOException e)
        {
            // We are reading from an array! Bad as written perhaps?
            throw new StorageFormatException("Cannot read basic settings even though passed checksum: " + e, e);
        }
        foreach (SplitFileFetcherSegmentStorage segment in segments)
        {
            bool needsDecode = false;
            try
            {
                segment.ReadMetadata();
                if (segment.HasFailed())
                {
                    raf.Close();
                    raf.Free(); // Failed, so free it.
                    throw new FetchException(FetchExceptionMode.SPLITFILE_ERROR, errors);
                }
            }
            catch (ChecksumFailedException)
            {
                Logger.Error(this, "Progress for segment " + segment.segNo + " on " + this + " corrupted.");
                needsDecode = true;
            }
            if (segment.NeedsDecode()) needsDecode = true;
            if (needsDecode) (segmentsToTryDecode ??= new List<SplitFileFetcherSegmentStorage>()).Add(segment);
        }
        foreach (SplitFileFetcherSegmentStorage segment in segments)
        {
            try
            {
                segment.ReadSegmentKeys();
            }
            catch (ChecksumFailedException)
            {
                throw new StorageFormatException("Keys corrupted");
            }
        }
        if (crossSegments != null)
        {
            // Must be after reading the metadata for the plain segments.
            foreach (SplitFileFetcherCrossSegmentStorage crossSegment in crossSegments) crossSegment.CheckBlocks();
        }
        ReadGeneralProgress();
    }

    private long ReadOffset(DataInputStream dis, string what)
    {
        long offset = dis.ReadLong();
        if (offset < 0 || offset > rafLength) throw new StorageFormatException("Invalid offset (" + what + ")");
        return offset;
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
                    foreach (SplitFileFetcherSegmentStorage segment in segments) segment.WriteMetadata(false);
                    keyListener.MaybeWriteMainBloomFilter(offsetMainBloomFilter);
                }
                finally
                {
                    l.Unlock();
                }
                WriteGeneralProgress(false);
                return false;
            }
            catch (IOException e)
            {
                if (IsFinishing()) return false;
                Logger.Error(this, "Failed writing metadata for " + this + ": " + e, e);
                return false;
            }
        }, "Write metadata for splitfile");
        // The Runnable must be the same object for de-duplication.
        IRunnable wrap = new Runnable(() => jobRunner.QueueNormalOrDrop(job), "Write metadata for splitfile");
        return (job, wrap);
    }

    private void ReadGeneralProgress()
    {
        try
        {
            byte[] buf = PreadChecksummedWithLength(offsetGeneralProgress);
            using DataInputStream dis = Dis(buf);
            long flags = dis.ReadLong();
            if ((flags & HAS_CHECKED_DATASTORE_FLAG) != 0) hasCheckedDatastore = true;
            errors = new FailureCodeTracker(false, dis);
        }
        catch (Exception e) when (e is ChecksumFailedException || e is StorageFormatException)
        {
            Logger.Error(this, "Failed to read general progress: " + e);
            // Reset general progress
            hasCheckedDatastore = false;
            errors = new FailureCodeTracker(false);
        }
    }

    private byte[] EncodeGeneralProgress()
    {
        var baos = new MemoryStream();
        try
        {
            Stream ccos = checksumChecker.ChecksumWriterWithLength(baos, new ArrayBucketFactory());
            var dos = new DataOutputStream(ccos);
            long flags = 0;
            if (hasCheckedDatastore) flags |= HAS_CHECKED_DATASTORE_FLAG;
            dos.WriteLong(flags);
            errors.WriteFixedLengthTo(dos);
            dos.Dispose();
        }
        catch (IOException e)
        {
            throw new InvalidOperationException(e.Message, e);
        }
        return baos.ToArray();
    }

    /// <summary>Start the storage layer.</summary>
    /// <param name="resume">True only if we are restarting from the file only; then the parent is told how many blocks have been fetched.</param>
    /// <returns>True if it should be scheduled immediately. If false, the storage layer will call back later.</returns>
    public bool Start(bool resume)
    {
        if (resume)
        {
            int splitfileDataBlocks = 0, splitfileCheckBlocks = 0, totalCrossCheckBlocks = 0;
            int succeededBlocks = 0;
            int failedBlocks = 0;
            foreach (SplitFileFetcherSegmentStorage segment in segments)
            {
                splitfileDataBlocks += segment.dataBlocks;
                splitfileCheckBlocks += segment.checkBlocks;
                totalCrossCheckBlocks += segment.crossSegmentCheckBlocks;
                succeededBlocks += segment.FoundBlocks();
                failedBlocks += segment.FailedBlocks();
            }
            fetcher.SetSplitfileBlocks(splitfileDataBlocks + totalCrossCheckBlocks, splitfileCheckBlocks);
            fetcher.OnResume(succeededBlocks, failedBlocks, clientMetadata, decompressedLength);
        }
        if (crossSegments != null)
            foreach (SplitFileFetcherCrossSegmentStorage segment in crossSegments) segment.Restart();
        if (segmentsToTryDecode != null)
        {
            List<SplitFileFetcherSegmentStorage>? brokenSegments;
            lock (this)
            {
                brokenSegments = segmentsToTryDecode;
                segmentsToTryDecode = null;
            }
            if (brokenSegments != null)
                foreach (SplitFileFetcherSegmentStorage segment in brokenSegments) segment.TryStartDecode();
        }
        if (keyListener.NeedsKeys())
        {
            try
            {
                jobRunner.Queue(new PersistentJob(context =>
                {
                    Console.WriteLine("Regenerating filters for " + this);
                    Logger.Error(this, "Regenerating filters for " + this);
                    IKeySalter salt = fetcher.GetSalter();
                    for (int i = 0; i < segments.Length; i++)
                    {
                        SplitFileFetcherSegmentStorage segment = segments[i];
                        try
                        {
                            SplitFileSegmentKeys keys = segment.ReadSegmentKeys();
                            for (int j = 0; j < keys.TotalKeys(); j++)
                                keyListener.AddKey(keys.GetKey(j, null, false)!.GetNodeKey(false), i, salt);
                        }
                        catch (IOException e)
                        {
                            FailOnDiskError(e);
                            return false;
                        }
                        catch (ChecksumFailedException e)
                        {
                            FailOnDiskError(e);
                            return false;
                        }
                    }
                    keyListener.AddedAllKeys();
                    try
                    {
                        keyListener.InitialWriteSegmentBloomFilters(offsetSegmentBloomFilters);
                        keyListener.InnerWriteMainBloomFilter(offsetMainBloomFilter);
                    }
                    catch (IOException e)
                    {
                        if (persistent) FailOnDiskError(e);
                    }
                    fetcher.RestartedAfterDataCorruption();
                    Logger.Warning(this, "Finished regenerating filters for " + this);
                    Console.WriteLine("Finished regenerating filters for " + this);
                    return false;
                }), NativeThread.LOW_PRIORITY + 1);
            }
            catch (PersistenceDisabledException)
            {
                // Ignore.
            }
            return false;
        }
        return true;
    }

    internal Stream ChecksumOutputStream(Stream os) => checksumChecker.ChecksumWriter(os);

    private byte[] EncodeBasicSettings(int totalDataBlocks, int totalCheckBlocks, int totalCrossCheckBlocks) =>
        AppendChecksum(InnerEncodeBasicSettings(totalDataBlocks, totalCheckBlocks, totalCrossCheckBlocks));

    /// <summary>Encode the basic settings (number of blocks etc) to a byte array.</summary>
    private byte[] InnerEncodeBasicSettings(int totalDataBlocks, int totalCheckBlocks, int totalCrossCheckBlocks) =>
        BigEndian(dos =>
        {
            dos.WriteShort(splitfileType.code);
            dos.WriteByte(splitfileSingleCryptoAlgorithm);
            dos.WriteBoolean(splitfileSingleCryptoKey != null);
            if (splitfileSingleCryptoKey != null) dos.Write(splitfileSingleCryptoKey);
            dos.WriteLong(finalLength);
            dos.WriteLong(decompressedLength);
            clientMetadata.WriteTo(dos);
            dos.WriteInt(decompressors.Count); // FIXME (fred) enforce size limits???
            foreach (COMPRESSOR_TYPE c in decompressors) dos.WriteShort(c.metadataID);
            dos.WriteLong(offsetKeyList);
            dos.WriteLong(offsetSegmentStatus);
            dos.WriteLong(offsetGeneralProgress);
            dos.WriteLong(offsetMainBloomFilter);
            dos.WriteLong(offsetSegmentBloomFilters);
            dos.WriteLong(offsetOriginalMetadata);
            dos.WriteLong(offsetOriginalDetails);
            dos.WriteLong(offsetBasicSettings);
            dos.WriteBoolean(completeViaTruncation);
            dos.WriteInt(finalMinCompatMode.Ordinal());
            dos.WriteInt(segments.Length);
            dos.WriteInt(totalDataBlocks);
            dos.WriteInt(totalCheckBlocks);
            dos.WriteInt(totalCrossCheckBlocks);
            foreach (SplitFileFetcherSegmentStorage segment in segments) segment.WriteFixedMetadata(dos);
            if (crossSegments == null) dos.WriteInt(0);
            else
            {
                dos.WriteInt(crossSegments.Length);
                foreach (SplitFileFetcherCrossSegmentStorage segment in crossSegments) segment.WriteFixedMetadata(dos);
            }
            keyListener.WriteStaticSettings(dos);
        });

    /// <summary>Write details needed to restart the download from scratch, and to identify whether it is useful to do so.</summary>
    private byte[] EncodeAndChecksumOriginalDetails(FreenetURI thisKey, FreenetURI origKey, byte[] clientDetails, bool isFinalFetch) =>
        checksumChecker.AppendChecksum(BigEndian(dos =>
        {
            dos.WriteUTF(thisKey.ToASCIIString());
            dos.WriteUTF(origKey.ToASCIIString());
            dos.WriteBoolean(isFinalFetch);
            dos.WriteInt(clientDetails.Length);
            dos.Write(clientDetails);
            dos.WriteInt(maxRetries);
            dos.WriteInt(cooldownTries);
            dos.WriteLong(cooldownLength);
        }));

    /// <summary>Allocate a cross-segment data block. Part of the splitfile format: must match fred exactly.</summary>
    private void AllocateCrossDataBlock(SplitFileFetcherCrossSegmentStorage segment, JavaRandom random)
    {
        int x = 0;
        for (int i = 0; i < 10; i++)
        {
            x = random.NextInt(segments.Length);
            SplitFileFetcherSegmentStorage seg = segments[x];
            int blockNum = seg.AllocateCrossDataBlock(segment, random);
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
            SplitFileFetcherSegmentStorage seg = segments[x];
            int blockNum = seg.AllocateCrossDataBlock(segment, random);
            if (blockNum >= 0)
            {
                segment.AddDataBlock(seg, blockNum);
                return;
            }
        }
        throw new InvalidOperationException("Unable to allocate cross data block!");
    }

    /// <summary>Allocate a cross-segment check block. Part of the splitfile format: must match fred exactly.</summary>
    private void AllocateCrossCheckBlock(SplitFileFetcherCrossSegmentStorage segment, JavaRandom random)
    {
        int x = 0;
        for (int i = 0; i < 10; i++)
        {
            x = random.NextInt(segments.Length);
            SplitFileFetcherSegmentStorage seg = segments[x];
            int blockNum = seg.AllocateCrossCheckBlock(segment, random);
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
            SplitFileFetcherSegmentStorage seg = segments[x];
            int blockNum = seg.AllocateCrossCheckBlock(segment, random);
            if (blockNum >= 0)
            {
                segment.AddDataBlock(seg, blockNum);
                return;
            }
        }
        throw new InvalidOperationException("Unable to allocate cross data block!");
    }

    public short GetPriorityClass() => fetcher.GetPriorityClass();

    /// <summary>A segment successfully completed.</summary>
    public void FinishedSuccess(SplitFileFetcherSegmentStorage segment)
    {
        if (logMINOR) Logger.Minor(this, "finishedSuccess on " + this + " from " + segment + " for " + fetcher, new Exception("debug"));
        if (!(completeViaTruncation || fetcher.WantBinaryBlob())) MaybeComplete();
    }

    private void MaybeComplete()
    {
        if (AllSucceeded()) CallSuccessOffThread();
        else if (AllFinished() && !AllSucceeded())
        {
            // Some failed.
            Fail(new FetchException(FetchExceptionMode.SPLITFILE_ERROR, errors));
        }
    }

    private void CallSuccessOffThread()
    {
        jobRunner.QueueNormalOrDrop(new PersistentJob(context =>
        {
            lock (this)
            {
                // Race conditions are possible, make sure we only call it once.
                if (succeeded) return false;
                succeeded = true;
            }
            fetcher.OnSuccess();
            return true;
        }));
    }

    private bool AllSucceeded() => segments.All(segment => segment.HasSucceeded());

    public IStreamGenerator StreamGenerator() => new FetchStreamGenerator(this);

    private sealed class FetchStreamGenerator(SplitFileFetcherStorage storage) : IStreamGenerator
    {
        public void WriteTo(Stream os, ClientContext context)
        {
            RAFLock l = storage.raf.LockOpen();
            try
            {
                foreach (SplitFileFetcherSegmentStorage segment in storage.segments) segment.WriteToInner(os);
                os.Dispose();
            }
            catch (Exception t)
            {
                Logger.Error(this, "Failed to write stream: " + t, t);
            }
            finally
            {
                l.Unlock();
            }
        }

        public long Size() => storage.finalLength;
    }

    internal static readonly long LAZY_WRITE_METADATA_DELAY = 5 * 60 * 1000L;

    public void LazyWriteMetadata()
    {
        if (!persistent) return;
        if (LAZY_WRITE_METADATA_DELAY != 0)
        {
            // The Runnable must be the same object for de-duplication.
            ticker.QueueTimedJob(wrapLazyWriteMetadata, "Write metadata for splitfile", LAZY_WRITE_METADATA_DELAY, false, true);
        }
        else
        {
            // Must still be off-thread, multiple segments, possible locking issues...
            jobRunner.QueueNormalOrDrop(writeMetadataJob);
        }
    }

    public void FinishedFetcher()
    {
        lock (this)
        {
            if (finishedFetcher)
            {
                if (logMINOR) Logger.Minor(this, "Already finishedFetcher");
                return;
            }
            finishedFetcher = true;
            if (completeViaTruncation && !cancelled) return; // Ignore.
            if (!finishedEncoding) return;
        }
        CloseOffThread();
    }

    /// <summary>Called on a normal non-truncation completion. Frees the storage file off-thread.</summary>
    private void CloseOffThread()
    {
        jobRunner.QueueNormalOrDrop(new PersistentJob(context =>
        {
            // This will run after the checkpoint after completion, so after a restart, even if
            // the checkpoint failed, we will be in a valid state.
            Close();
            return true;
        }));
    }

    private void FinishedEncoding()
    {
        bool lateCompletion = false;
        bool waitingForFetcher = false;
        lock (this)
        {
            if (finishedEncoding)
            {
                if (logMINOR) Logger.Minor(this, "Already finishedEncoding");
                return;
            }
            if (logMINOR) Logger.Minor(this, "Finished encoding");
            finishedEncoding = true;
            if (cancelled)
            {
                // Must close off-thread.
            }
            else if ((completeViaTruncation || fetcher.WantBinaryBlob()) && !succeeded)
            {
                // Must complete.
                lateCompletion = true;
            }
            else
            {
                // May wait for fetcher.
                waitingForFetcher = !finishedFetcher;
            }
        }
        if (lateCompletion)
        {
            // We have not called onSuccess() or fail() yet.
            if (AllFinished() && !AllSucceeded())
            {
                // No more blocks will be found, so fail *now*.
                Fail(new FetchException(FetchExceptionMode.SPLITFILE_ERROR, errors));
            }
            else
            {
                if (completeViaTruncation) raf.Close();
                MaybeComplete();
                return;
            }
        }
        if (waitingForFetcher) return;
        CloseOffThread();
    }

    /// <summary>Shutdown and free resources. Must not be called on a MemoryLimitedJob thread.</summary>
    internal void Close()
    {
        if (logMINOR) Logger.Minor(this, "Finishing " + this + " for " + fetcher, new Exception("debug"));
        raf.Close();
        raf.Free();
        fetcher.OnClosed();
    }

    /// <summary>A segment has finished encoding (or has simply restarted).</summary>
    internal void FinishedEncoding(SplitFileFetcherSegmentStorage segment)
    {
        if (logMINOR) Logger.Minor(this, "Successfully decoded " + segment + " for " + this + " for " + fetcher);
        if (!AllFinished()) return;
        FinishedEncoding();
    }

    /// <summary>A cross-segment has finished decoding.</summary>
    internal void FinishedEncoding(SplitFileFetcherCrossSegmentStorage segment)
    {
        if (logMINOR) Logger.Minor(this, "Successfully decoded " + segment + " for " + this + " for " + fetcher);
        if (!AllFinished()) return;
        FinishedEncoding();
    }

    private bool AllFinished()
    {
        // Are any of the segments still working (able to send requests, or decoding/encoding)?
        foreach (SplitFileFetcherSegmentStorage segment in segments)
            if (!segment.IsFinished()) return false;
        // We cannot proceed unless none of the cross-segments is decoding.
        if (crossSegments != null)
            foreach (SplitFileFetcherCrossSegmentStorage segment in crossSegments)
                if (segment.IsDecoding()) return false;
        return true;
    }

    /// <summary>Fail the request, off-thread. The callback will call cancel etc.</summary>
    public void Fail(FetchException e)
    {
        if (logMINOR) Logger.Minor(this, "Failing " + this + " with error " + e + " and codes " + errors);
        jobRunner.QueueNormalOrDrop(new PersistentJob(context =>
        {
            fetcher.Fail(e);
            return true;
        }));
    }

    /// <summary>A segment ran out of retries. We have given up on that segment and therefore on the whole splitfile.</summary>
    public void FailOnSegment(SplitFileFetcherSegmentStorage segment) => Fail(new FetchException(FetchExceptionMode.SPLITFILE_ERROR, errors));

    public void FailOnDiskError(IOException e)
    {
        Logger.Error(this, "Failing on disk error: " + e, e);
        jobRunner.QueueNormalOrDrop(new PersistentJob(context =>
        {
            fetcher.FailOnDiskError(e);
            return true;
        }));
    }

    public void FailOnDiskError(ChecksumFailedException e)
    {
        Logger.Error(this, "Failing on unrecoverable corrupt data: " + e, e);
        jobRunner.QueueNormalOrDrop(new PersistentJob(context =>
        {
            fetcher.FailOnDiskError(e);
            return true;
        }));
    }

    public long CountUnfetchedKeys() => segments.Sum(s => s.CountUnfetchedKeys());

    public Key[] ListUnfetchedKeys()
    {
        try
        {
            var keys = new List<Key>();
            foreach (SplitFileFetcherSegmentStorage segment in segments) segment.GetUnfetchedKeys(keys);
            return keys.ToArray();
        }
        catch (IOException e)
        {
            FailOnDiskError(e);
            return [];
        }
    }

    public long CountSendableKeys()
    {
        long now = Java.CurrentTimeMillis();
        long total = 0;
        foreach (SplitFileFetcherSegmentStorage segment in segments) total += segment.CountSendableKeys(now, maxRetries);
        return total;
    }

    public sealed class SplitFileFetcherStorageKey : ISendableRequestItem, ISendableRequestItemKey
    {
        public SplitFileFetcherStorageKey(int n, int segNo, SplitFileFetcherStorage storage)
        {
            blockNumber = n;
            segmentNumber = segNo;
            get = storage;
            hashCode = InitialHashCode();
        }

        internal readonly int blockNumber;
        internal readonly int segmentNumber;
        internal readonly SplitFileFetcherStorage get;
        private readonly int hashCode;

        public void Dump()
        {
            // Ignore.
        }

        public ISendableRequestItemKey GetKey() => this;

        public override bool Equals(object? o) =>
            ReferenceEquals(this, o) || (o is SplitFileFetcherStorageKey k && k.blockNumber == blockNumber && k.segmentNumber == segmentNumber && k.get == get);

        public override int GetHashCode() => hashCode;

        private int InitialHashCode()
        {
            const int prime = 31;
            int result = 1;
            unchecked
            {
                result = prime * result + blockNumber;
                result = prime * result + (get == null ? 0 : RuntimeHelpers.GetHashCode(get));
                result = prime * result + segmentNumber;
            }
            return result;
        }

        public override string ToString() => "SplitFileFetcherStorageKey:" + segmentNumber + ":" + blockNumber;
    }

    /// <summary>
    /// Choose a random key which can be fetched at the moment. Must not update any persistent
    /// data; if we fail etc we do it off-thread.
    /// </summary>
    public SplitFileFetcherStorageKey? ChooseRandomKey()
    {
        lock (this)
        {
            if (finishedFetcher) return null;
        }
        // Generally segments are fairly well balanced, so pick a random segment then a random key from it.
        lock (randomSegmentIterator)
        {
            randomSegmentIterator.Reset(random);
            while (randomSegmentIterator.HasNext())
            {
                SplitFileFetcherSegmentStorage segment = randomSegmentIterator.Next();
                int ret = segment.ChooseRandomKey();
                if (ret != -1) return new SplitFileFetcherStorageKey(ret, segment.segNo, this);
            }
        }
        return null;
    }

    /// <summary>Cancel the download, stop all FEC decodes, and call close() off-thread when done.</summary>
    internal void Cancel()
    {
        lock (this) cancelled = true;
        foreach (SplitFileFetcherSegmentStorage segment in segments) segment.Cancel();
        if (crossSegments != null)
            foreach (SplitFileFetcherCrossSegmentStorage segment in crossSegments) segment.Cancel();
    }

    /// <summary>
    /// Local only is true and we've finished checking the datastore. If all segments are not
    /// already finished/decoding, we need to fail with DNF.
    /// </summary>
    public void FinishedCheckingDatastoreOnLocalRequest(ClientContext context)
    {
        // At this point, all the blocks will have been processed.
        if (HasFinished()) return; // Don't need to do anything.
        errors.Inc(FetchExceptionMode.ALL_DATA_NOT_FOUND);
        foreach (SplitFileFetcherSegmentStorage segment in segments) segment.OnFinishedCheckingDatastoreNoFetch(context);
        MaybeComplete();
    }

    internal bool HasFinished()
    {
        lock (this) return cancelled || finishedFetcher;
    }

    internal bool IsFinishing()
    {
        lock (this) return cancelled || finishedFetcher || finishedEncoding;
    }

    public void OnFailure(SplitFileFetcherStorageKey key, FetchException fe)
    {
        if (logMINOR) Logger.Minor(this, "Failure: " + fe.mode + " for block " + key.blockNumber + " for " + key.segmentNumber);
        lock (this)
        {
            if (cancelled || finishedFetcher) return;
            dirtyGeneralProgress = true;
        }
        errors.Inc(fe.GetMode());
        SplitFileFetcherSegmentStorage segment = segments[key.segmentNumber];
        segment.OnNonFatalFailure(key.blockNumber);
        LazyWriteMetadata();
    }

    public ClientKey? GetKey(SplitFileFetcherStorageKey key)
    {
        try
        {
            return segments[key.segmentNumber].GetSegmentKeys().GetKey(key.blockNumber, null, false);
        }
        catch (IOException e)
        {
            FailOnDiskError(e);
            return null;
        }
    }

    public int MaxRetries() => maxRetries;

    public void FailedBlock()
    {
        jobRunner.QueueNormalOrDrop(new PersistentJob(context =>
        {
            fetcher.OnFailedBlock();
            return false;
        }));
    }

    public bool LastBlockMightNotBePadded() =>
        finalMinCompatMode == CompatibilityMode.COMPAT_UNKNOWN || finalMinCompatMode.Ordinal() < CompatibilityMode.COMPAT_1416.Ordinal();

    public void RestartedAfterDataCorruption(bool wasCorrupt)
    {
        jobRunner.QueueNormalOrDrop(new PersistentJob(context =>
        {
            MaybeClearCooldown();
            fetcher.RestartedAfterDataCorruption();
            return false;
        }));
    }

    /// <summary>Separate lock for cooldown operations, which must be serialized. Taken *before* segment locks.</summary>
    private readonly object cooldownLock = new();

    /// <summary>Called when a segment goes into overall cooldown.</summary>
    internal void IncreaseCooldown(SplitFileFetcherSegmentStorage segment, long cooldownTime)
    {
        // Risky locking-wise, so run as a separate job.
        jobRunner.QueueNormalOrDrop(new PersistentJob(context =>
        {
            long now = Java.CurrentTimeMillis();
            long wakeupTime;
            lock (cooldownLock)
            {
                if (cooldownTime < now) return false;
                long oldCooldownTime = overallCooldownWakeupTime;
                if (overallCooldownWakeupTime > now) return false; // Wait for it to wake up.
                wakeupTime = long.MaxValue;
                foreach (SplitFileFetcherSegmentStorage s in segments)
                {
                    long segmentTime = s.GetOverallCooldownTime();
                    if (segmentTime < now) return false;
                    wakeupTime = Math.Min(segmentTime, wakeupTime);
                }
                overallCooldownWakeupTime = wakeupTime;
                if (overallCooldownWakeupTime < oldCooldownTime) return false;
            }
            fetcher.ReduceCooldown(wakeupTime);
            return false;
        }));
    }

    /// <summary>Called when a segment exits cooldown. Must NOT be called with segment locks held.</summary>
    public void MaybeClearCooldown()
    {
        lock (cooldownLock)
        {
            if (overallCooldownWakeupTime == 0 || overallCooldownWakeupTime < Java.CurrentTimeMillis()) return;
            overallCooldownWakeupTime = 0;
        }
        fetcher.ClearCooldown();
    }

    /// <summary>Returns -1 if the request is finished, otherwise the wakeup time.</summary>
    public long GetCooldownWakeupTime(long now)
    {
        if (HasFinished()) return -1;
        lock (cooldownLock)
        {
            if (overallCooldownWakeupTime < now) overallCooldownWakeupTime = 0;
            return overallCooldownWakeupTime;
        }
    }

    // Operations with checksums and storage access.

    /// <summary>Append a CRC32 to a (short) byte[].</summary>
    private byte[] AppendChecksum(byte[] data) => checksumChecker.AppendChecksum(data);

    /// <exception cref="ChecksumFailedException"/>
    internal void PreadChecksummed(long fileOffset, byte[] buf, int offset, int length)
    {
        byte[] checksumBuf = new byte[checksumLength];
        RAFLock l = raf.LockOpen();
        try
        {
            raf.Pread(fileOffset, buf, offset, length);
            raf.Pread(fileOffset + length, checksumBuf, 0, checksumLength);
        }
        finally
        {
            l.Unlock();
        }
        if (!checksumChecker.CheckChecksum(buf, offset, length, checksumBuf))
        {
            Array.Clear(buf, offset, length);
            throw new ChecksumFailedException();
        }
    }

    /// <exception cref="ChecksumFailedException"/>
    /// <exception cref="StorageFormatException"/>
    internal byte[] PreadChecksummedWithLength(long fileOffset)
    {
        byte[] checksumBuf = new byte[checksumLength];
        RAFLock l = raf.LockOpen();
        byte[] lengthBuf = new byte[8];
        byte[] buf;
        int length;
        try
        {
            raf.Pread(fileOffset, lengthBuf, 0, lengthBuf.Length);
            long len = Dis(lengthBuf).ReadLong();
            if (len + fileOffset > rafLength || len > int.MaxValue || len < 0) throw new StorageFormatException("Bogus length " + len);
            length = (int)len;
            buf = new byte[length];
            raf.Pread(fileOffset + lengthBuf.Length, buf, 0, length);
            raf.Pread(fileOffset + length + lengthBuf.Length, checksumBuf, 0, checksumLength);
        }
        finally
        {
            l.Unlock();
        }
        if (!checksumChecker.CheckChecksum(buf, 0, length, checksumBuf))
        {
            Array.Clear(buf, 0, length);
            throw new ChecksumFailedException();
        }
        return buf;
    }

    /// <summary>
    /// Create a stream that we can write formatted data to, of a specific length (including the
    /// checksum). On close it checks the length, appends the checksum, and writes the data to the
    /// specified position in the file.
    /// </summary>
    internal Stream WriteChecksummedTo(long fileOffset, int length) => new ChecksummedRafWriter(this, fileOffset, length);

    private sealed class ChecksummedRafWriter : FilterOutputStream
    {
        private readonly SplitFileFetcherStorage storage;
        private readonly MemoryStream baos;
        private readonly long fileOffset;
        private readonly int length;
        private bool closed;

        public ChecksummedRafWriter(SplitFileFetcherStorage storage, long fileOffset, int length) : this(storage, new MemoryStream(length), fileOffset, length) { }

        private ChecksummedRafWriter(SplitFileFetcherStorage storage, MemoryStream baos, long fileOffset, int length) : base(storage.ChecksumOutputStream(baos))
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

    internal RAFLock LockRAFOpen() => raf.LockOpen();

    internal void WriteBlock(SplitFileFetcherSegmentStorage segment, int slotNumber, byte[] data) =>
        raf.Pwrite(segment.BlockOffset(slotNumber), data, 0, data.Length);

    internal byte[] ReadBlock(SplitFileFetcherSegmentStorage segment, int slotNumber)
    {
        long offset = segment.BlockOffset(slotNumber);
        if (logDEBUG) Logger.Minor(this, "Reading block " + slotNumber + " for " + segment.segNo + "/" + segments.Length + " from " + offset + " RAF length is " + raf.Size());
        byte[] buf = new byte[CHKBlock.DATA_LENGTH];
        raf.Pread(offset, buf, 0, buf.Length);
        return buf;
    }

    /// <summary>Needed for resuming.</summary>
    internal ILockableRandomAccessBuffer GetRAF() => raf;

    public void SetHasCheckedStore(ClientContext context)
    {
        lock (this)
        {
            hasCheckedDatastore = true;
            dirtyGeneralProgress = true;
            if (!persistent) return;
            writeMetadataJob.Run(context);
        }
    }

    private void WriteGeneralProgress(bool force)
    {
        lock (this)
        {
            if (!dirtyGeneralProgress && !force) return;
            dirtyGeneralProgress = false;
            byte[] generalProgress = EncodeGeneralProgress();
            try
            {
                raf.Pwrite(offsetGeneralProgress, generalProgress, 0, generalProgress.Length);
            }
            catch (IOException e)
            {
                FailOnDiskError(e);
            }
        }
    }

    public bool HasCheckedStore()
    {
        lock (this) return hasCheckedDatastore;
    }

    internal void OnShutdown(ClientContext context) => writeMetadataJob.Run(context);
}

