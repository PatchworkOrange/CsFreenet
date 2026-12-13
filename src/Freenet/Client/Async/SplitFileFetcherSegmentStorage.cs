using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.IO;
using static Freenet.Client.FetchException;

namespace Freenet.Client.Async;

/// <summary>
/// A single segment of a splitfile download, in memory and on disk. Handles storage and
/// decoding. The on-disk data and the metadata read from it may be inaccurate; everything is
/// checked opportunistically (port of freenet.client.async.SplitFileFetcherSegmentStorage).
/// </summary>
public class SplitFileFetcherSegmentStorage
{
    /// <summary>Check the CHKs of blocks decoded (and encoded) via FEC.</summary>
    private const bool FORCE_CHECK_FEC_KEYS = true;

    /// <summary>The segment number within the splitfile.</summary>
    internal readonly int segNo;
    /// <summary>Offset to the segment's block data.</summary>
    internal readonly long segmentBlockDataOffset;
    /// <summary>Offset to the segment's cross-check block data.</summary>
    internal readonly long segmentCrossCheckBlockDataOffset;
    /// <summary>Offset to the segment's status metadata storage.</summary>
    internal readonly long segmentStatusOffset;
    /// <summary>Length of the segment status on disk (may be larger than the status itself).</summary>
    internal readonly int segmentStatusPaddedLength;
    /// <summary>Offset to the segment's key list.</summary>
    internal readonly long segmentKeyListOffset;
    /// <summary>Length of the segment key list.</summary>
    internal readonly int segmentKeyListLength;
    /// <summary>The splitfile.</summary>
    internal readonly SplitFileFetcherStorage parent;
    /// <summary>Count of data blocks. Numbered 0 .. dataBlocks-1.</summary>
    public readonly int dataBlocks;
    /// <summary>Count of cross-segment check blocks (0 to 3 usually). Numbered dataBlocks .. dataBlocks+crossSegmentCheckBlocks-1.</summary>
    public readonly int crossSegmentCheckBlocks;
    /// <summary>Count of check blocks, numbered after the cross-segment check blocks.</summary>
    public readonly int checkBlocks;
    /// <summary>Tracks retries and which blocks have been downloaded.</summary>
    private readonly SplitFileFetcherSegmentBlockChooser blockChooser;
    /// <summary>Block number in each slot on disk; -1 = not fetched yet. Checked on FEC decode.</summary>
    private readonly int[] blocksFetched;
    /// <summary>True if we have downloaded and decoded all the data blocks and written them to their final location.</summary>
    private bool succeeded;
    /// <summary>True if we have also finished with encoding and queueing healing blocks.</summary>
    private bool finished;
    /// <summary>True if cancelled or failed due to an internal error etc. Not set when out of retries.</summary>
    private bool failed;
    /// <summary>True if we've run out of retries.</summary>
    private bool failedRetries;
    /// <summary>True if the metadata needs writing but isn't going to be written immediately.</summary>
    private bool metadataDirty;
    /// <summary>True if the metadata was corrupt and we need to innerDecode().</summary>
    private bool corruptMetadata;
    /// <summary>The cross segment for each data or cross-segment check block, or null.</summary>
    private readonly SplitFileFetcherCrossSegmentStorage?[]? crossSegmentsByBlock;
    /// <summary>
    /// The keys. fred keeps them in a SoftReference (dropped only under memory pressure); a .NET
    /// WeakReference would be dropped at every GC and force a checksummed disk read each time the
    /// block chooser looks at a key, so they are simply kept.
    /// </summary>
    private SplitFileSegmentKeys? keysCache;
    private bool tryDecode;
    private int crossDataBlocksAllocated;
    private int crossCheckBlocksAllocated;
    /// <summary>Number of blocks we've given up on.</summary>
    private int failedBlocks;

    private static volatile bool logMINOR;

    static SplitFileFetcherSegmentStorage()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(SplitFileFetcherSegmentStorage))));
    }

    /// <summary>Construct a segment.</summary>
    /// <param name="segmentCrossCheckDataOffset">-1 to store the cross-check blocks just after the data blocks for this segment.</param>
    public SplitFileFetcherSegmentStorage(SplitFileFetcherStorage parent, int segNumber,
        SplitfileAlgorithm splitfileType, int dataBlocks, int checkBlocks, int crossCheckBlocks,
        long segmentDataOffset, long segmentCrossCheckDataOffset, long segmentKeysOffset, long segmentStatusOffset,
        bool writeRetries, SplitFileSegmentKeys keys, IKeysFetchingLocally? keysFetching)
    {
        this.parent = parent;
        segNo = segNumber;
        this.dataBlocks = dataBlocks;
        this.checkBlocks = checkBlocks;
        crossSegmentCheckBlocks = crossCheckBlocks;
        int total = dataBlocks + checkBlocks + crossSegmentCheckBlocks;
        bool ignoreLastBlock = segNo == parent.segments.Length - 1 && parent.LastBlockMightNotBePadded();
        blockChooser = new SplitFileFetcherSegmentBlockChooser(total, parent.random, parent.maxRetries, parent.cooldownTries,
            parent.cooldownLength, this, keysFetching, ignoreLastBlock ? dataBlocks - 1 : -1);
        int minFetched = BlocksForDecode();
        crossSegmentsByBlock = crossCheckBlocks != 0 ? new SplitFileFetcherCrossSegmentStorage[minFetched] : null;
        blocksFetched = new int[minFetched];
        Array.Fill(blocksFetched, -1);
        segmentStatusPaddedLength = PaddedStoredSegmentStatusLength(dataBlocks, checkBlocks, crossCheckBlocks, writeRetries, parent.checksumLength, parent.persistent);
        segmentKeyListLength = StoredKeysLength(BlocksForDecode(), checkBlocks, parent.splitfileSingleCryptoKey != null, parent.checksumLength);
        segmentBlockDataOffset = segmentDataOffset;
        if (segmentCrossCheckDataOffset == -1) segmentCrossCheckDataOffset = segmentBlockDataOffset + dataBlocks * CHKBlock.DATA_LENGTH;
        segmentCrossCheckBlockDataOffset = segmentCrossCheckDataOffset;
        segmentKeyListOffset = segmentKeysOffset;
        this.segmentStatusOffset = segmentStatusOffset;
        // This must be passed in here or we will read the uninitialised keys!
        keysCache = keys;
    }

    /// <summary>
    /// Construct from a saved file. Reads the static settings (block counts) from dis; the
    /// caller must call ReadMetadata and ReadSegmentKeys separately.
    /// </summary>
    /// <exception cref="StorageFormatException"/>
    public SplitFileFetcherSegmentStorage(SplitFileFetcherStorage parent, IDataInput dis, int segNo, bool writeRetries,
        long segmentDataOffset, long segmentCrossCheckDataOffset, long segmentKeysOffset, long segmentStatusOffset, IKeysFetchingLocally? keysFetching)
    {
        this.segNo = segNo;
        this.parent = parent;
        dataBlocks = dis.ReadInt();
        if (dataBlocks < 1 || dataBlocks > 256) throw new StorageFormatException("Bad data block count");
        crossSegmentCheckBlocks = dis.ReadInt();
        // REDFLAG one day we will support more than 256 blocks per segment?
        if (crossSegmentCheckBlocks < 0 || crossSegmentCheckBlocks > 256) throw new StorageFormatException("Bad cross-segment check block count");
        checkBlocks = dis.ReadInt();
        if (checkBlocks < 0 || checkBlocks > 256) throw new StorageFormatException("Bad check block count");
        int total = dataBlocks + checkBlocks + crossSegmentCheckBlocks;
        if (total > 256) throw new StorageFormatException("Too many blocks in segment");
        bool ignoreLastBlock = segNo == parent.segments.Length - 1 && parent.LastBlockMightNotBePadded();
        blockChooser = new SplitFileFetcherSegmentBlockChooser(total, parent.random, parent.maxRetries, parent.cooldownTries,
            parent.cooldownLength, this, keysFetching, ignoreLastBlock ? dataBlocks - 1 : -1);
        int minFetched = BlocksForDecode();
        crossSegmentsByBlock = crossSegmentCheckBlocks != 0 ? new SplitFileFetcherCrossSegmentStorage[minFetched] : null;
        blocksFetched = new int[minFetched];
        Array.Fill(blocksFetched, -1);
        segmentStatusPaddedLength = PaddedStoredSegmentStatusLength(dataBlocks, checkBlocks, crossSegmentCheckBlocks, writeRetries, parent.checksumLength, true);
        segmentKeyListLength = StoredKeysLength(BlocksForDecode(), checkBlocks, parent.splitfileSingleCryptoKey != null, parent.checksumLength);
        keysCache = null; // Will be read later
        segmentBlockDataOffset = segmentDataOffset;
        if (segmentCrossCheckDataOffset == -1) segmentCrossCheckDataOffset = segmentBlockDataOffset + dataBlocks * CHKBlock.DATA_LENGTH;
        segmentCrossCheckBlockDataOffset = segmentCrossCheckDataOffset;
        segmentKeyListOffset = segmentKeysOffset;
        this.segmentStatusOffset = segmentStatusOffset;
    }

    /// <exception cref="IOException">If the keys cannot be read (including corrupted keys).</exception>
    public SplitFileSegmentKeys GetSegmentKeys()
    {
        lock (this)
        {
            if (keysCache != null) return keysCache;
            SplitFileSegmentKeys keys;
            try
            {
                keys = ReadSegmentKeys();
            }
            catch (ChecksumFailedException e)
            {
                Logger.Error(this, "Keys corrupted on " + this + " !");
                // Treat as IOException, i.e. fatal. FIXME (fred)
                throw new IOException(e.Message, e);
            }
            keysCache = keys;
            return keys;
        }
    }

    /// <exception cref="ChecksumFailedException"/>
    internal SplitFileSegmentKeys ReadSegmentKeys()
    {
        var keys = new SplitFileSegmentKeys(BlocksForDecode(), checkBlocks, parent.splitfileSingleCryptoKey, parent.splitfileSingleCryptoAlgorithm);
        byte[] buf = new byte[SplitFileSegmentKeys.StoredKeysLength(BlocksForDecode(), checkBlocks, parent.splitfileSingleCryptoKey != null)];
        parent.PreadChecksummed(segmentKeyListOffset, buf, 0, buf.Length);
        var dis = new DataInputStream(new MemoryStream(buf));
        keys.ReadKeys(dis, false);
        keys.ReadKeys(dis, true);
        return keys;
    }

    /// <summary>Write the status metadata to disk, after a series of updates.</summary>
    public void WriteMetadata() => WriteMetadata(true);

    public void WriteMetadata(bool force) => InnerWriteMetadata(force);

    /// <summary>
    /// If we have enough blocks to decode (or the metadata was corrupt), schedule a decode on the
    /// FEC thread, which also checks every block against its key.
    /// </summary>
    /// <returns>True if we scheduled a decode or one is already running.</returns>
    public bool TryStartDecode()
    {
        lock (this)
        {
            if (succeeded || failed || finished) return false;
            if (!corruptMetadata && blockChooser.SuccessCount() < BlocksForDecode()) return false;
            if (tryDecode) return true;
            tryDecode = true;
        }
        long limit = TotalBlocks() * CHKBlock.DATA_LENGTH +
            Math.Max(parent.fecCodec!.MaxMemoryOverheadDecode(BlocksForDecode(), checkBlocks),
                parent.fecCodec.MaxMemoryOverheadEncode(BlocksForDecode(), checkBlocks));
        int prio = parent.GetPriorityClass();
        parent.memoryLimitedJobRunner.QueueJob(new LambdaMemoryLimitedJob(limit, prio, chunk =>
        {
            bool shutdown = false;
            ICheckpointLock? l = null;
            try
            {
                l = parent.jobRunner.Lock();
                InnerDecode(chunk);
            }
            catch (IOException e)
            {
                Logger.Error(this, "Failed to decode " + this + " because of disk error: " + e, e);
                parent.FailOnDiskError(e);
            }
            catch (PersistenceDisabledException)
            {
                // Shutting down. We don't call the callback here, so we don't care.
                shutdown = true;
            }
            catch (Exception e)
            {
                Logger.Error(this, "Failed to decode " + this + " because of internal error: " + e, e);
                parent.Fail(new FetchException(FetchExceptionMode.INTERNAL_ERROR, e));
            }
            finally
            {
                chunk.Release();
                lock (this) tryDecode = false;
                try
                {
                    // We may not have completed, but we HAVE finished; the parent needs to know (e.g. to complete cancellation).
                    if (!shutdown) parent.FinishedEncoding(this);
                }
                finally
                {
                    l?.Unlock(false, MemoryLimitedJobRunner.THREAD_PRIORITY);
                }
            }
            return true;
        }));
        return true;
    }

    private sealed class FetcherBlock(byte[] buf, int blockNumber, int slot)
    {
        public readonly byte[] buf = buf;
        public readonly int blockNumber = blockNumber;
        public readonly int slot = slot;
    }

    /// <summary>
    /// Attempt FEC decoding. Check blocks before decoding in case there is disk corruption, and
    /// check the new decoded blocks afterwards to ensure reproducible behaviour.
    /// </summary>
    private void InnerDecode(MemoryLimitedChunk chunk)
    {
        if (logMINOR) Logger.Minor(this, "Trying to decode " + this + " for " + parent);
        // Even if we fail, once we set tryDecode=true, we need to notify the parent when we're done.
        bool fail;
        lock (this)
        {
            if (finished) return;
            fail = succeeded || failed;
            if (fail) finished = true;
        }
        if (fail) return;

        int totalBlocks = TotalBlocks();
        byte[][]? allBlocks = ReadAllBlocks();
        SplitFileSegmentKeys keys = GetSegmentKeys();
        if (allBlocks == null) return;
        var maybeBlocks = new List<FetcherBlock>();
        int fetchedCount = 0;
        lock (this)
        {
            bool[] used = new bool[totalBlocks];
            for (int i = 0; i < blocksFetched.Length; i++)
            {
                // Bug kept from fred: "> totalBlocks" lets a block number equal to totalBlocks through.
                if (blocksFetched[i] < 0 || blocksFetched[i] > totalBlocks)
                {
                    Logger.Warning(this, "Inconsistency decoding splitfile: slot " + i + " has bogus block number " + blocksFetched[i]);
                    if (blocksFetched[i] != -1) blocksFetched[i] = -1;
                    maybeBlocks.Add(new FetcherBlock(allBlocks[i], -1, i));
                    continue;
                }
                if (used[blocksFetched[i]])
                {
                    Logger.Warning(this, "Inconsistency decoding splitfile: slot " + i + " has duplicate block number " + blocksFetched[i]);
                    blocksFetched[i] = -1;
                    continue;
                }
                if (logMINOR) Logger.Minor(this, "Found block " + blocksFetched[i] + " in slot " + i);
                maybeBlocks.Add(new FetcherBlock(allBlocks[i], blocksFetched[i], i));
                used[blocksFetched[i]] = true;
                fetchedCount++;
            }
            if (fetchedCount < BlocksForDecode())
            {
                int oldBlocksFetchedCount = blockChooser.SuccessCount();
                blockChooser.ReplaceSuccesses(used);
                if (blockChooser.SuccessCount() != oldBlocksFetchedCount)
                    Logger.Warning(this, "Corrected block count to " + blockChooser.SuccessCount() + " from " + oldBlocksFetchedCount);
            }
        }
        if (fetchedCount < BlocksForDecode())
        {
            // We *DO* want to write the metadata immediately here, because we've just gone over
            // the blocks on disk and determined that the metadata is inaccurate.
            WriteMetadata();
            bool wasCorrupt;
            lock (this)
            {
                wasCorrupt = corruptMetadata;
                corruptMetadata = false;
            }
            parent.RestartedAfterDataCorruption(wasCorrupt);
            return;
        }

        // Check the blocks and put them into the correct positions.
        int validBlocks = 0;
        int validDataBlocks = 0;
        byte[][] dataBlocks = new byte[BlocksForDecode()][];
        byte[][] checkBlocks = new byte[this.checkBlocks][];

        foreach (FetcherBlock test in maybeBlocks)
        {
            bool failedBlock = false;
            int blockNumber = test.blockNumber;
            byte[] buf = test.buf;
            // As in fred, a slot with no block number throws here (decodeKey is dereferenced),
            // which fails the decode as an internal error.
            ClientCHK? decodeKey = blockNumber == -1 ? null : keys.GetKey(blockNumber, null, false);
            try
            {
                ClientCHKBlock block = ClientCHKBlock.EncodeSplitfileBlock(buf, decodeKey!.GetCryptoKey(), decodeKey.GetCryptoAlgorithm());
                ClientCHK actualKey = block.GetClientKey();
                if (decodeKey == null || !decodeKey.Equals(actualKey))
                {
                    // Is it a different block?
                    blockNumber = (short)keys.GetBlockNumber(actualKey, null);
                    if (blockNumber == -1)
                    {
                        Logger.Error(this, "Block which should be block #" + test.blockNumber + " in slot " + test.slot + " for segment " + this + " is not valid for key " + decodeKey);
                        failedBlock = true;
                        lock (this)
                        {
                            // Bug kept from fred: blockNumber is -1 here. CooldownBlockChooser's
                            // onUnSuccess only clears the cooldown entry, which throws for -1.
                            blockChooser.OnUnSuccess(blockNumber);
                            if (blocksFetched[test.slot] == test.blockNumber) blocksFetched[test.slot] = -1;
                        }
                    }
                    else
                    {
                        lock (this)
                        {
                            blockChooser.OnUnSuccess(blockNumber);
                            blocksFetched[test.slot] = blockNumber;
                            blockChooser.OnSuccess(blockNumber);
                        }
                    }
                }
            }
            catch (CHKEncodeException)
            {
                Logger.Error(this, "Block which should be " + blockNumber + " for segment " + this + " cannot be encoded for key " + decodeKey);
                failedBlock = true;
            }
            if (!failedBlock)
            {
                validBlocks++;
                if (blockNumber < BlocksForDecode()) validDataBlocks++;
                if (blockNumber < dataBlocks.Length) dataBlocks[blockNumber] = buf;
                else checkBlocks[blockNumber - dataBlocks.Length] = buf;
            }
        }
        maybeBlocks.Clear();
        if (validBlocks < BlocksForDecode())
        {
            // Metadata didn't match blocks on disk; write metadata immediately.
            WriteMetadata();
            bool wasCorrupt;
            lock (this)
            {
                wasCorrupt = corruptMetadata;
                corruptMetadata = false;
            }
            parent.RestartedAfterDataCorruption(wasCorrupt);
            return;
        }
        bool[] dataBlocksPresent = new bool[dataBlocks.Length];
        bool[] checkBlocksPresent = new bool[checkBlocks.Length];
        for (int i = 0; i < dataBlocks.Length; i++)
        {
            if (dataBlocks[i] == null) dataBlocks[i] = new byte[CHKBlock.DATA_LENGTH];
            else dataBlocksPresent[i] = true;
        }
        for (int i = 0; i < checkBlocks.Length; i++)
        {
            if (checkBlocks[i] == null) checkBlocks[i] = new byte[CHKBlock.DATA_LENGTH];
            else checkBlocksPresent[i] = true;
        }
        if (validDataBlocks < BlocksForDecode())
        {
            if (logMINOR) Logger.Minor(this, "Decoding in memory for " + this);
            parent.fecCodec!.Decode(dataBlocks, checkBlocks, dataBlocksPresent, checkBlocksPresent, CHKBlock.DATA_LENGTH);
        }
        bool capturingBinaryBlob = parent.fetcher.WantBinaryBlob();
        bool checkDecodedKeys = FORCE_CHECK_FEC_KEYS || capturingBinaryBlob;
        if (checkDecodedKeys)
        {
            // Check that the decoded blocks correspond to the keys given.
            CheckDecodedDataBlocks(dataBlocks, dataBlocksPresent, keys, capturingBinaryBlob);
        }
        WriteAllDataBlocks(dataBlocks);
        // Report success if we are not verifying decoded keys; if we are, wait until FEC encoding completes.
#pragma warning disable CS0162 // Unreachable code (FORCE_CHECK_FEC_KEYS is a constant, as in fred)
        if (!checkDecodedKeys) parent.FinishedSuccess(this);
#pragma warning restore CS0162
        TriggerAllCrossSegmentCallbacks();
        parent.fecCodec!.Encode(dataBlocks, checkBlocks, checkBlocksPresent, CHKBlock.DATA_LENGTH);
        // Check these *after* we complete, to reduce the critical path.
        if (checkDecodedKeys)
        {
            if (!CheckEncodedDataBlocks(checkBlocks, checkBlocksPresent, keys, capturingBinaryBlob))
            {
                // The downloaded blocks were correct, the encoded blocks are not: the splitfile is broken as inserted.
                lock (this) finished = true;
                parent.Fail(new FetchException(FetchExceptionMode.SPLITFILE_DECODE_ERROR, "Encoded blocks do not match metadata"));
                return;
            }
            parent.FinishedSuccess(this);
        }
        QueueHeal(dataBlocks, checkBlocks, dataBlocksPresent, checkBlocksPresent);
        // Finished a segment, definitely want to write metadata right now.
        WriteMetadata();
        // Now we've REALLY finished.
        lock (this)
        {
            corruptMetadata = false;
            finished = true;
        }
        if (logMINOR) Logger.Minor(this, "Finished decoding " + this + " for " + parent);
    }

    private void CheckDecodedDataBlocks(byte[][] dataBlocks, bool[] dataBlocksPresent, SplitFileSegmentKeys keys, bool capturingBinaryBlob)
    {
        for (int i = 0; i < dataBlocks.Length; i++)
        {
            if (dataBlocksPresent[i]) continue;
            ClientCHK decodeKey = keys.GetKey(i, null, false)!;
            try
            {
                ClientCHKBlock block = ClientCHKBlock.EncodeSplitfileBlock(dataBlocks[i], decodeKey.GetCryptoKey(), decodeKey.GetCryptoAlgorithm());
                ClientCHK actualKey = block.GetClientKey();
                if (!actualKey.Equals(decodeKey))
                {
                    if (i == dataBlocks.Length - 1 && segNo == parent.segments.Length - 1 && parent.LastBlockMightNotBePadded())
                    {
                        // Ignore.
                        return;
                    }
                    // Usual case.
                    parent.Fail(new FetchException(FetchExceptionMode.SPLITFILE_DECODE_ERROR, "Decoded block does not match expected key"));
                    return;
                }
                if (capturingBinaryBlob) parent.fetcher.MaybeAddToBinaryBlob(block);
            }
            catch (CHKEncodeException)
            {
                // Impossible!
                parent.Fail(new FetchException(FetchExceptionMode.INTERNAL_ERROR, "Decoded block could not be encoded"));
                Logger.Error(this, "Impossible: Decoded block could not be encoded");
                return;
            }
        }
    }

    private bool CheckEncodedDataBlocks(byte[][] checkBlocks, bool[] checkBlocksPresent, SplitFileSegmentKeys keys, bool capturingBinaryBlob)
    {
        for (int i = 0; i < checkBlocks.Length; i++)
        {
            if (checkBlocksPresent[i]) continue;
            ClientCHK decodeKey = keys.GetKey(i + BlocksForDecode(), null, false)!;
            try
            {
                ClientCHKBlock block = ClientCHKBlock.EncodeSplitfileBlock(checkBlocks[i], decodeKey.GetCryptoKey(), decodeKey.GetCryptoAlgorithm());
                ClientCHK actualKey = block.GetClientKey();
                if (!actualKey.Equals(decodeKey))
                {
                    Logger.Error(this, "Splitfile check block " + i + " does not encode to expected key for " + this + " for " + parent);
                    return false;
                }
                if (capturingBinaryBlob) parent.fetcher.MaybeAddToBinaryBlob(block);
            }
            catch (CHKEncodeException)
            {
                parent.Fail(new FetchException(FetchExceptionMode.INTERNAL_ERROR, "Decoded block could not be encoded"));
                Logger.Error(this, "Impossible: Decoded block could not be encoded");
                return false;
            }
        }
        return true;
    }

    /// <summary>Queue up for healing all blocks that either failed or needed more than one try to retrieve.</summary>
    private void QueueHeal(byte[][] dataBlocks, byte[][] checkBlocks, bool[] dataBlocksPresent, bool[] checkBlocksPresent)
    {
        for (int i = 0; i < dataBlocks.Length; i++)
        {
            if (dataBlocksPresent[i]) continue;
            if (blockChooser.GetRetries(i) == 0) continue;
            QueueHeal(i, dataBlocks[i]);
        }
        for (int i = 0; i < checkBlocks.Length; i++)
        {
            if (checkBlocksPresent[i]) continue;
            if (blockChooser.GetRetries(i + dataBlocks.Length) == 0) continue;
            QueueHeal(i + dataBlocks.Length, checkBlocks[i]);
        }
    }

    private void QueueHeal(int blockNumber, byte[] data)
    {
        byte[] cryptoKey;
        byte cryptoAlgorithm;
        if (parent.splitfileSingleCryptoKey != null)
        {
            cryptoKey = parent.splitfileSingleCryptoKey;
            cryptoAlgorithm = parent.splitfileSingleCryptoAlgorithm;
        }
        else
        {
            ClientCHK key = GetSegmentKeys().GetKey(blockNumber, null, false)!;
            cryptoKey = key.GetCryptoKey();
            cryptoAlgorithm = key.GetCryptoAlgorithm();
        }
        parent.fetcher.QueueHeal(data, cryptoKey, cryptoAlgorithm);
    }

    private byte[][] ReadAllBlocks()
    {
        lock (this)
        {
            RAFLock l = parent.LockRAFOpen();
            try
            {
                byte[][] ret = new byte[BlocksForDecode()][];
                for (int i = 0; i < ret.Length; i++) ret[i] = ReadBlock(i);
                return ret;
            }
            finally
            {
                l.Unlock();
            }
        }
    }

    private void TriggerAllCrossSegmentCallbacks()
    {
        SplitFileFetcherCrossSegmentStorage?[] copy;
        lock (this)
        {
            if (crossSegmentsByBlock == null) return;
            copy = (SplitFileFetcherCrossSegmentStorage?[])crossSegmentsByBlock.Clone();
        }
        for (int i = 0; i < copy.Length; i++) copy[i]?.OnFetchedRelevantBlock(this, i);
    }

    /// <summary>Write a full set of data blocks to disk and update the metadata accordingly.</summary>
    private void WriteAllDataBlocks(byte[][] dataBlocks)
    {
        RAFLock l = parent.LockRAFOpen();
        try
        {
            lock (this)
            {
                for (int i = 0; i < dataBlocks.Length; i++)
                {
                    WriteDownloadedBlock(i, dataBlocks[i]);
                    blockChooser.OnSuccess(i);
                    blocksFetched[i] = i;
                }
                succeeded = true;
            }
        }
        finally
        {
            l.Unlock();
        }
    }

    internal int TotalBlocks() => dataBlocks + crossSegmentCheckBlocks + checkBlocks;

    /// <summary>
    /// A block has been fetched which the caller believes is one of ours. Check whether it is,
    /// decode it and store it; tell cross-segments; decode the segment if we can.
    /// </summary>
    /// <returns>True if we stored a block.</returns>
    /// <exception cref="IOException">If we were unable to write the block to disk.</exception>
    public bool OnGotKey(NodeCHK key, CHKBlock block)
    {
        SplitFileSegmentKeys keys = GetSegmentKeys();
        int blockNumber;
        ClientCHK decodeKey;
        lock (this)
        {
            if (succeeded || failed || finished) return false;
            blockNumber = blockChooser.GetBlockNumber(keys, key);
            if (blockNumber == -1)
            {
                if (logMINOR) Logger.Minor(this, "Block not found " + key);
                return false;
            }
            if (blockChooser.HasSucceeded(blockNumber)) return false; // Even if this is inaccurate, it will be corrected on a FEC attempt.
            if (tryDecode) return false;
            decodeKey = keys.GetKey(blockNumber, null, false)!;
        }
        ClientCHKBlock decodedBlock;
        byte[] decodedData;
        try
        {
            decodedBlock = new ClientCHKBlock(block, decodeKey);
            decodedData = decodedBlock.MemoryDecode();
        }
        catch (CHKVerifyException)
        {
            Logger.Error(this, "Verify failed on block for " + decodeKey);
            return false;
        }
        catch (CHKDecodeException)
        {
            Logger.Error(this, "Decode failed on block for " + decodeKey);
            return false;
        }
        return InnerOnGotKey(key, decodedBlock, keys, blockNumber, decodedData);
    }

    /// <summary>Store a block that was fetched or decoded.</summary>
    /// <returns>True only if we actually saved the block to disk.</returns>
    internal bool InnerOnGotKey(NodeCHK key, ClientCHKBlock block, SplitFileSegmentKeys keys, int blockNumber, byte[] decodedData)
    {
        if (decodedData.Length != CHKBlock.DATA_LENGTH)
        {
            if (blockNumber == dataBlocks - 1 && segNo == parent.segments.Length - 1 && parent.LastBlockMightNotBePadded())
            {
                // Can't use it for FEC decode. Just ignore it.
                Logger.Warning(this, "Ignoring last block");
                return false;
            }
            parent.Fail(new FetchException(FetchExceptionMode.SPLITFILE_ERROR, "Splitfile block is too short"));
            return false;
        }
        SplitFileFetcherCrossSegmentStorage? callback = null;
        // Clearer to do duplicate handling here, plus we only need to decode once.
        bool saved = false;
        do
        {
            int nextBlockNumber;
            int slotNumber;
            // LOCKING We have to do the write inside the lock to prevent parallel decodes messing up etc.
            lock (this)
            {
                if (succeeded || failed || finished)
                {
                    if (logMINOR) Logger.Minor(this, "Already succeeded/finished/failed");
                    return saved; // Don't double remove from bloom filter!
                }
                if (blockChooser.HasSucceeded(blockNumber))
                {
                    if (logMINOR) Logger.Minor(this, "Already have block " + blockNumber);
                    blockNumber = blockChooser.GetBlockNumber(keys, key);
                    if (logMINOR) Logger.Minor(this, "Trying block " + blockNumber);
                    continue;
                }
                if (blockChooser.SuccessCount() >= BlocksForDecode())
                {
                    if (logMINOR) Logger.Minor(this, "Already decoding");
                    // Don't remove it from the filter; if we decode successfully, the filter will be ignored.
                    return saved;
                }
                slotNumber = FindFreeSlot();
                System.Diagnostics.Debug.Assert(slotNumber != -1);
                blocksFetched[slotNumber] = blockNumber;
                blockChooser.OnSuccess(blockNumber);
                RAFLock l = parent.LockRAFOpen();
                try
                {
                    WriteDownloadedBlock(slotNumber, decodedData);
                    saved = true;
                }
                catch (IOException e)
                {
                    blocksFetched[slotNumber] = -1;
                    blockChooser.OnUnSuccess(blockNumber);
                    Logger.Error(this, "Unable to write downloaded block to disk: " + e, e);
                    throw;
                }
                finally
                {
                    l.Unlock();
                }
                if (crossSegmentsByBlock != null && blockNumber < crossSegmentsByBlock.Length) callback = crossSegmentsByBlock[blockNumber];
                nextBlockNumber = (short)blockChooser.GetBlockNumber(keys, key);
                metadataDirty = true;
            }
            callback?.OnFetchedRelevantBlock(this, blockNumber);
            LazyWriteMetadata();
            if (logMINOR) Logger.Minor(this, "Got block " + blockNumber + " (" + key + ") for " + this + " for " + parent + " written to " + slotNumber);
            parent.jobRunner.QueueNormalOrDrop(new PersistentJob(context =>
            {
                parent.fetcher.OnFetchedBlock();
                return false;
            }));
            TryStartDecode();
            parent.fetcher.MaybeAddToBinaryBlob(block);
            blockNumber = nextBlockNumber;
        } while (blockNumber != -1);
        return saved;
    }

    private int FindFreeSlot()
    {
        lock (this)
        {
            for (int i = 0; i < blocksFetched.Length; i++)
                if (blocksFetched[i] == -1) return i;
            return -1;
        }
    }

    /// <summary>Caller must have already locked parent.raf and this.</summary>
    private void WriteDownloadedBlock(int slotNumber, byte[] data)
    {
        lock (this)
        {
            // FIXME (fred) Do we need to pad here for really old splitfiles, or does the FEC code do it?
            if (data.Length != CHKBlock.DATA_LENGTH) throw new ArgumentException();
            if (slotNumber >= BlocksForDecode()) throw new ArgumentException();
            parent.WriteBlock(this, slotNumber, data);
        }
    }

    internal long BlockOffset(int slotNumber)
    {
        if (slotNumber < dataBlocks) return segmentBlockDataOffset + slotNumber * CHKBlock.DATA_LENGTH;
        if (slotNumber >= dataBlocks + crossSegmentCheckBlocks)
        {
            slotNumber -= crossSegmentCheckBlocks;
            return segmentBlockDataOffset + slotNumber * CHKBlock.DATA_LENGTH;
        }
        slotNumber -= dataBlocks;
        return segmentCrossCheckBlockDataOffset + slotNumber * CHKBlock.DATA_LENGTH;
    }

    /// <summary>Write the metadata (status).</summary>
    private void InnerWriteMetadata(bool force)
    {
        if (!parent.persistent) return;
        lock (this)
        {
            if (!(force || metadataDirty)) return;
            if (logMINOR) Logger.Debug(this, "Writing metadata for " + segNo + " for " + parent, new Exception("debug"));
            Stream cos = parent.WriteChecksummedTo(segmentStatusOffset, segmentStatusPaddedLength);
            var dos = new DataOutputStream(cos);
            foreach (int s in blocksFetched) dos.WriteInt(s);
            blockChooser.WriteRetries(dos);
            dos.Dispose();
            metadataDirty = false;
        }
    }

    /// <summary>Only called during construction. Reads the variable metadata from the RandomAccessBuffer.</summary>
    /// <exception cref="ChecksumFailedException"/>
    /// <exception cref="StorageFormatException"/>
    internal void ReadMetadata()
    {
        byte[] buf = new byte[segmentStatusPaddedLength];
        try
        {
            parent.PreadChecksummed(segmentStatusOffset, buf, 0, segmentStatusPaddedLength - parent.checksumLength);
        }
        catch (ChecksumFailedException)
        {
            corruptMetadata = true;
            throw;
        }
        var dis = new DataInputStream(new MemoryStream(buf));
        for (int i = 0; i < blocksFetched.Length; i++)
        {
            int s = dis.ReadInt();
            if (s < -1 || s >= TotalBlocks()) throw new StorageFormatException("Bogus block number in blocksFetched[" + i + "]: " + s);
            blocksFetched[i] = s;
            if (s >= 0)
            {
                if (!blockChooser.HasSucceeded(s)) blockChooser.OnSuccess(s);
                else throw new StorageFormatException("Duplicated block number in blocksFetched in " + this);
            }
        }
        blockChooser.ReadRetries(dis);
        failedBlocks = blockChooser.CountFailedBlocks();
        if (failedBlocks >= checkBlocks) failedRetries = true;
    }

    public static int StoredSegmentStatusLength(int dataBlocks, int checkBlocks, int crossCheckBlocks, bool trackRetries)
    {
        int fetchedBlocks = dataBlocks + crossCheckBlocks;
        int totalBlocks = dataBlocks + checkBlocks + crossCheckBlocks;
        return fetchedBlocks * 4 + (trackRetries ? totalBlocks * 4 : 0);
    }

    public static int PaddedStoredSegmentStatusLength(int dataBlocks, int checkBlocks, int crossCheckBlocks, bool trackRetries, int checksumLength, bool persistent)
    {
        if (!persistent) return 0;
        return StoredSegmentStatusLength(dataBlocks, checkBlocks, crossCheckBlocks, trackRetries) + checksumLength;
    }

    private int BlocksForDecode() => dataBlocks + crossSegmentCheckBlocks;

    public bool IsFinished()
    {
        lock (this) return finished || failed || failedRetries;
    }

    public bool IsDecodingOrFinished()
    {
        lock (this) return finished || failed || succeeded || tryDecode;
    }

    public bool HasSucceeded()
    {
        lock (this) return succeeded;
    }

    /// <summary>Write content to a stream. We already have raf.lock().</summary>
    internal void WriteToInner(Stream os)
    {
        for (int i = 0; i < dataBlocks; i++)
        {
            // Don't include cross-check blocks.
            byte[] buf = ReadBlock(i);
            if (i == dataBlocks - 1 && segNo == parent.segments.Length - 1)
            {
                int length = (int)(parent.finalLength % CHKBlock.DATA_LENGTH);
                if (length == 0) length = CHKBlock.DATA_LENGTH;
                os.Write(buf, 0, length);
            }
            else os.Write(buf, 0, buf.Length);
        }
    }

    /// <summary>Read a single block from a specific slot, which could be any block number.</summary>
    private byte[] ReadBlock(int slotNumber)
    {
        lock (this)
        {
            if (slotNumber >= BlocksForDecode()) throw new ArgumentException();
            return parent.ReadBlock(this, slotNumber);
        }
    }

    public void OnNonFatalFailure(int blockNumber)
    {
        bool givenUp = false;
        bool kill = false;
        bool wake = false;
        bool write = false;
        if (logMINOR) Logger.Minor(this, "Non-fatal failure on block " + blockNumber + " for " + this + " for " + parent);
        lock (this)
        {
            long cooldown = blockChooser.OverallCooldownTime();
            if (blockChooser.OnNonFatalFailure(blockNumber))
            {
                if (logMINOR) Logger.Minor(this, "Giving up on block " + blockNumber + " on " + this);
                givenUp = true;
                failedBlocks++;
                int target = checkBlocks;
                if (!parent.LastBlockMightNotBePadded()) target++;
                if (failedBlocks >= target)
                {
                    kill = true;
                    failedRetries = true;
                    if (crossSegmentsByBlock == null)
                    {
                        // If not cross-segment, fail completely. If cross-segment, we may still pick up blocks from elsewhere.
                        finished = true;
                        failed = true;
                    }
                }
                else write = true;
            }
            else
            {
                if (logMINOR) Logger.Minor(this, "Block " + blockNumber + " on " + this + " : " + blockChooser.GetRetries(blockNumber) + "/" + blockChooser.maxRetries);
                if (blockChooser.OverallCooldownTime() < cooldown) wake = true;
                write = true;
            }
            if (write) metadataDirty = true;
        }
        if (write) LazyWriteMetadata();
        if (givenUp) parent.FailedBlock();
        if (kill)
        {
            if (crossSegmentsByBlock == null)
            {
                // Fail the whole splitfile immediately.
                parent.FailOnSegment(this);
            }
            else
            {
                // Could still succeed, but we're not gonna find any more blocks.
                parent.FinishedEncoding(this);
            }
        }
        if (wake) parent.MaybeClearCooldown();
    }

    /// <summary>The metadata has been updated; write it at some point. CALLER MUST SET metadataDirty!</summary>
    private void LazyWriteMetadata() => parent.LazyWriteMetadata();

    /// <summary>
    /// Allocate a cross-segment data block. This algorithm must be reproduced exactly for
    /// splitfile compatibility; the Random seed is determined by the splitfile metadata.
    /// </summary>
    public int AllocateCrossDataBlock(SplitFileFetcherCrossSegmentStorage seg, JavaRandom random)
    {
        int size = dataBlocks;
        if (crossDataBlocksAllocated == size) return -1;
        int x = 0;
        for (int i = 0; i < 10; i++)
        {
            x = random.NextInt(size);
            if (crossSegmentsByBlock![x] == null)
            {
                crossSegmentsByBlock[x] = seg;
                crossDataBlocksAllocated++;
                return x;
            }
        }
        for (int i = 0; i < size; i++)
        {
            x++;
            if (x == size) x = 0;
            if (crossSegmentsByBlock![x] == null)
            {
                crossSegmentsByBlock[x] = seg;
                crossDataBlocksAllocated++;
                return x;
            }
        }
        throw new InvalidOperationException("Unable to allocate cross data block even though have not used all slots up???");
    }

    /// <summary>
    /// Allocate a cross-segment check block. This algorithm must be reproduced exactly for
    /// splitfile compatibility.
    /// </summary>
    public int AllocateCrossCheckBlock(SplitFileFetcherCrossSegmentStorage seg, JavaRandom random)
    {
        if (crossCheckBlocksAllocated == crossSegmentCheckBlocks) return -1;
        int x = dataBlocks + crossSegmentCheckBlocks - (1 + random.NextInt(crossSegmentCheckBlocks));
        for (int i = 0; i < crossSegmentCheckBlocks; i++)
        {
            x++;
            if (x == dataBlocks + crossSegmentCheckBlocks) x = dataBlocks;
            if (crossSegmentsByBlock![x] == null)
            {
                crossSegmentsByBlock[x] = seg;
                crossCheckBlocksAllocated++;
                return x;
            }
        }
        throw new InvalidOperationException("Unable to allocate cross check block even though have not used all slots up???");
    }

    internal static int StoredKeysLength(int dataBlocks, int checkBlocks, bool commonDecryptKey, int checksumLength) =>
        SplitFileSegmentKeys.StoredKeysLength(dataBlocks, checkBlocks, commonDecryptKey) + checksumLength;

    /// <summary>Only called during creation. Do not read the keys in before writing them!</summary>
    internal void WriteKeysWithChecksum(SplitFileSegmentKeys keys)
    {
        Stream cos = parent.WriteChecksummedTo(segmentKeyListOffset, segmentKeyListLength);
        var dos = new DataOutputStream(cos);
        keys.WriteKeys(dos, false);
        keys.WriteKeys(dos, true);
        dos.Dispose();
    }

    public bool DefinitelyWantKey(NodeCHK key)
    {
        lock (this)
        {
            if (succeeded || failed || finished) return false;
        }
        SplitFileSegmentKeys keys;
        try
        {
            keys = GetSegmentKeys();
        }
        catch (IOException e)
        {
            parent.FailOnDiskError(e);
            return false;
        }
        lock (this) return blockChooser.GetBlockNumber(keys, key) >= 0;
    }

    /// <summary>Write minimal fixed metadata for the segment (lengths, not offsets).</summary>
    public void WriteFixedMetadata(IDataOutput dos)
    {
        dos.WriteInt(dataBlocks);
        dos.WriteInt(crossSegmentCheckBlocks);
        dos.WriteInt(checkBlocks);
    }

    // For unit testing.

    internal bool HasStartedDecode()
    {
        lock (this) return succeeded || failed || finished || tryDecode;
    }

    internal bool HasFailed()
    {
        lock (this) return failed || failedRetries;
    }

    internal bool[] CopyDownloadedBlocks()
    {
        lock (this) return blockChooser.CopyDownloadedBlocks();
    }

    public long CountUnfetchedKeys()
    {
        lock (this)
        {
            if (finished || tryDecode) return 0;
            return TotalBlocks() - blockChooser.SuccessCount();
        }
    }

    public long CountSendableKeys(long now, int maxRetries)
    {
        lock (this)
        {
            if (finished || tryDecode) return 0;
            return blockChooser.CountFetchable();
        }
    }

    public void GetUnfetchedKeys(List<Key> keys)
    {
        lock (this)
        {
            if (finished || tryDecode) return;
            SplitFileSegmentKeys keyList = GetSegmentKeys();
            for (int i = 0; i < TotalBlocks(); i++)
                if (!blockChooser.HasSucceeded(i)) keys.Add(keyList.GetNodeKey(i, null, false)!);
        }
    }

    /// <summary>Pick a key to fetch. Must not update any persistent field (cooldowns etc are fine).</summary>
    public int ChooseRandomKey()
    {
        int chosen;
        lock (this)
        {
            if (finished) return -1;
            if (failedRetries) return -1;
            if (tryDecode)
            {
                if (logMINOR) Logger.Minor(this, "Segment decoding so not choosing a key on " + this);
                return -1;
            }
            if (corruptMetadata) return -1; // Will be fetchable after we've found out what blocks we actually have.
            chosen = blockChooser.ChooseKey();
            if (chosen != -1)
            {
                if (logMINOR) Logger.Minor(this, "Chosen key " + chosen + "/" + TotalBlocks() + " for " + this + " (retries " + blockChooser.GetRetries(chosen) + "/" + blockChooser.maxRetries + ")");
            }
            else if (logMINOR) Logger.Minor(this, "No keys chosen for " + this);
        }
        if (chosen == -1)
        {
            long cooldownTime = blockChooser.OverallCooldownTime();
            if (cooldownTime > Java.CurrentTimeMillis()) parent.IncreaseCooldown(this, cooldownTime);
            return -1;
        }
        return chosen;
    }

    public void Cancel()
    {
        bool decoding;
        lock (this)
        {
            if (finished) return;
            finished = true;
            decoding = tryDecode;
            // If already decoding, must wait for decoder to check in before completing shutdown.
        }
        if (!decoding) parent.FinishedEncoding(this);
    }

    public long GetOverallCooldownTime()
    {
        lock (this)
        {
            if (finished || succeeded || failed || failedRetries) return 0;
            return blockChooser.OverallCooldownTime();
        }
    }

    internal long GetCooldownTime(int blockNumber)
    {
        lock (this)
        {
            if (finished || succeeded || failed || failedRetries) return 0;
            return blockChooser.GetCooldownTime(blockNumber);
        }
    }

    internal bool CorruptMetadata()
    {
        lock (this) return corruptMetadata;
    }

    public bool NeedsDecode()
    {
        lock (this)
        {
            if (finished || succeeded || failed) return false;
            if (tryDecode) return false;
            return blockChooser.SuccessCount() == BlocksForDecode();
        }
    }

    public int FoundBlocks()
    {
        lock (this) return blockChooser.SuccessCount();
    }

    public int FailedBlocks()
    {
        lock (this) return failedBlocks;
    }

    public ClientCHK? GetKey(int blockNum)
    {
        lock (this)
        {
            SplitFileSegmentKeys keys;
            try
            {
                keys = GetSegmentKeys();
            }
            catch (IOException)
            {
                return null;
            }
            return keys.GetKey(blockNum, null, false);
        }
    }

    public byte[]? CheckAndGetBlockData(int blockNum)
    {
        lock (this)
        {
            if (!blockChooser.HasSucceeded(blockNum)) return null;
            ClientCHK? key = GetKey(blockNum);
            if (key == null) return null;
            for (int i = 0; i < blocksFetched.Length; i++)
            {
                if (blocksFetched[i] != blockNum) continue;
                byte[] buf = ReadBlock(i);
                try
                {
                    ClientCHKBlock block = ClientCHKBlock.EncodeSplitfileBlock(buf, key.GetCryptoKey(), key.GetCryptoAlgorithm());
                    if (!block.GetClientKey().Equals(key))
                    {
                        Logger.Error(this, "Block " + blockNum + " in blocksFound[" + i + "] is not valid!");
                        blockChooser.OnUnSuccess(blockNum);
                        succeeded = false;
                        finished = false;
                    }
                    else return buf;
                }
                catch (CHKEncodeException e)
                {
                    // Should not be possible.
                    Logger.Error(this, "Impossible: " + e);
                    return null;
                }
            }
            Logger.Error(this, "Block " + blockNum + " in blocksFound but not in blocksFetched on " + this);
            return null;
        }
    }

    internal void ResumeCallback(int blockNo, SplitFileFetcherCrossSegmentStorage crossSegment)
    {
        lock (this) crossSegmentsByBlock![blockNo] = crossSegment;
    }

    public bool HasBlock(int blockNo)
    {
        lock (this) return blockChooser.HasSucceeded(blockNo);
    }

    public bool IsDecoding()
    {
        lock (this) return tryDecode;
    }

    /// <summary>Called after checking datastore for a datastore-only request.</summary>
    public void OnFinishedCheckingDatastoreNoFetch(ClientContext context)
    {
        lock (this)
        {
            if (tryDecode) return;
            if (succeeded) return;
            if (finished) return;
            if (failed) return;
            failed = true;
            finished = true;
        }
        parent.FinishedEncoding(this);
    }
}

/// <summary>A MemoryLimitedJob from a lambda.</summary>
public sealed class LambdaMemoryLimitedJob(long initial, int priority, Func<MemoryLimitedChunk, bool> start) : MemoryLimitedJob(initial)
{
    public override int GetPriority() => priority;

    public override bool Start(MemoryLimitedChunk chunk) => start(chunk);
}
