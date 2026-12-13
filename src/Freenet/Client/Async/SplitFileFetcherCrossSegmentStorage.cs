using Freenet.Compat;
using Freenet.Keys;
using Freenet.Support;
using Freenet.Support.IO;
using static Freenet.Client.FetchException;

namespace Freenet.Client.Async;

/// <summary>
/// Cross-segments run "in parallel" with the main segments, an interlaced Reed-Solomon scheme
/// similar to that used on CDs, allowing us to fill in blocks from other segments. There are
/// (usually 3) cross-check blocks in each segment and in each cross-segment; the rest are data
/// blocks (port of freenet.client.async.SplitFileFetcherCrossSegmentStorage).
/// </summary>
public class SplitFileFetcherCrossSegmentStorage
{
    private static volatile bool logMINOR;

    static SplitFileFetcherCrossSegmentStorage()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(SplitFileFetcherCrossSegmentStorage))));
    }

    public readonly int crossSegmentNumber;
    public readonly SplitFileFetcherStorage parent;
    /// <summary>Segment for each block.</summary>
    private readonly SplitFileFetcherSegmentStorage[] segments;
    /// <summary>Block number within the segment for each block.</summary>
    private readonly int[] blockNumbers;
    /// <summary>Whether each block has been found (may not be 100% accurate).</summary>
    private readonly bool[] blocksFound;
    /// <summary>Number of data blocks chosen from the various segments.</summary>
    internal readonly int dataBlockCount;
    /// <summary>Number of check blocks chosen from the various segments. Typically 3.</summary>
    internal readonly int crossCheckBlockCount;
    internal readonly int totalBlocks;
    private int totalFound;
    /// <summary>If true, we are currently decoding.</summary>
    private bool tryDecode;
    /// <summary>True if the request has been terminated for some reason.</summary>
    private bool cancelled;
    /// <summary>If true, the segment has completed.</summary>
    private bool succeeded;
    private readonly FECCodec codec;
    /// <summary>Used in assigning blocks.</summary>
    private int counter;

    internal SplitFileFetcherCrossSegmentStorage(int segNo, int blocksPerSegment, int crossCheckBlocks, SplitFileFetcherStorage parent, FECCodec codec)
    {
        crossSegmentNumber = segNo;
        this.parent = parent;
        dataBlockCount = blocksPerSegment;
        crossCheckBlockCount = crossCheckBlocks;
        totalBlocks = dataBlockCount + crossCheckBlocks;
        this.codec = codec;
        segments = new SplitFileFetcherSegmentStorage[totalBlocks];
        blockNumbers = new int[totalBlocks];
        blocksFound = new bool[totalBlocks];
    }

    /// <summary>Called when a segment fetches a block that it believes to be relevant to us.</summary>
    public void OnFetchedRelevantBlock(SplitFileFetcherSegmentStorage segment, int blockNo)
    {
        short priorityClass = parent.GetPriorityClass();
        lock (this)
        {
            bool found = false;
            for (int i = 0; i < segments.Length; i++)
            {
                if (segments[i] == segment && blockNumbers[i] == blockNo)
                {
                    found = true;
                    if (blocksFound[i]) return; // Already handled, don't loop.
                    blocksFound[i] = true;
                    totalFound++;
                }
            }
            if (tryDecode || succeeded || cancelled) return;
            if (!found)
            {
                Logger.Warning(this, "Block " + blockNo + " on " + segment + " not wanted by " + this);
                return;
            }
            if (totalFound < dataBlockCount)
            {
                if (logMINOR) Logger.Minor(this, "Not decoding " + this + " : found " + totalFound + " blocks of " + dataBlockCount + " (total " + segments.Length + ")");
                return;
            }
            TryDecodeOrEncode(priorityClass);
        }
    }

    private void TryDecodeOrEncode(short prio)
    {
        lock (this)
        {
            if (succeeded) return;
            if (tryDecode) return;
            if (cancelled) return;
            long limit = totalBlocks * CHKBlock.DATA_LENGTH +
                Math.Max(parent.fecCodec!.MaxMemoryOverheadDecode(dataBlockCount, crossCheckBlockCount),
                    parent.fecCodec.MaxMemoryOverheadEncode(dataBlockCount, crossCheckBlockCount));
            // Set before queueing (fred sets it just after, inside the same lock; the job takes
            // this lock before clearing it, so the order only matters if the job ran inline).
            tryDecode = true;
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
                    shutdown = true;
                }
                finally
                {
                    chunk.Release();
                    try
                    {
                        if (!shutdown)
                        {
                            // Call the callback even if we threw something, because we may be waiting to cancel.
                            lock (this) tryDecode = false;
                            parent.FinishedEncoding(this);
                        }
                    }
                    finally
                    {
                        // Callback is part of the persistent job, unlock *after* calling it.
                        l?.Unlock(false, MemoryLimitedJobRunner.THREAD_PRIORITY);
                    }
                }
                return true;
            }));
        }
    }

    /// <summary>Attempt FEC decoding, checking blocks before and after.</summary>
    private void InnerDecode(MemoryLimitedChunk chunk)
    {
        if (logMINOR) Logger.Minor(this, "Trying to decode " + this + " for " + parent);
        lock (this)
        {
            if (succeeded) return;
            if (cancelled) return;
        }

        // readBlocks does most of the housekeeping for us.
        byte[]?[]? dataBlocks = ReadBlocks(false);
        byte[]?[]? checkBlocks = ReadBlocks(true);
        if (dataBlocks == null || checkBlocks == null) return; // Failed with disk error.
        // Original status.
        bool[] dataBlocksFound = WasNonNullFill(dataBlocks);
        bool[] checkBlocksFound = WasNonNullFill(checkBlocks);
        int realTotalDataBlocks = Count(dataBlocksFound);
        int realTotalCrossCheckBlocks = Count(checkBlocksFound);
        int realTotalFound = realTotalDataBlocks + realTotalCrossCheckBlocks;
        if (realTotalFound < dataBlockCount) return; // Not finished yet.
        if (realTotalDataBlocks < dataBlockCount)
        {
            // Decode.
            codec.Decode(dataBlocks!, checkBlocks!, dataBlocksFound, checkBlocksFound, CHKBlock.DATA_LENGTH);
            for (int i = 0; i < dataBlockCount; i++)
            {
                if (!dataBlocksFound[i])
                {
                    CheckDecodedBlock(i, dataBlocks[i]!);
                    dataBlocksFound[i] = true;
                }
            }
        }
        if (realTotalCrossCheckBlocks < crossCheckBlockCount)
        {
            // Encode.
            codec.Encode(dataBlocks!, checkBlocks!, checkBlocksFound, CHKBlock.DATA_LENGTH);
            for (int i = 0; i < crossCheckBlockCount; i++)
                if (!checkBlocksFound[i]) CheckDecodedBlock(i + dataBlockCount, checkBlocks[i]!);
        }
        lock (this) succeeded = true;
        if (logMINOR) Logger.Minor(this, "Completed a cross-segment");
    }

    private void CheckDecodedBlock(int i, byte[] data)
    {
        ClientCHK? key = GetKey(i);
        if (key == null)
        {
            Logger.Error(this, "Key not found");
            FailOffThread(new FetchException(FetchExceptionMode.INTERNAL_ERROR, "Key not found"));
            return;
        }
        ClientCHKBlock? block = EncodeBlock(key, data);
        string decoded = i >= dataBlockCount ? "Encoded" : "Decoded";
        if (block == null || !key.GetNodeCHK().Equals(block.GetKey()))
        {
            Logger.Error(this, decoded + " cross-segment block " + i + " failed!");
            FailOffThread(new FetchException(FetchExceptionMode.SPLITFILE_DECODE_ERROR, decoded + " cross-segment block does not match expected key"));
            return;
        }
        ReportBlockToSegmentOffThread(i, key, block, data);
    }

    private static ClientCHKBlock? EncodeBlock(ClientCHK key, byte[] data)
    {
        try
        {
            return ClientCHKBlock.EncodeSplitfileBlock(data, key.GetCryptoKey(), key.GetCryptoAlgorithm());
        }
        catch (CHKEncodeException)
        {
            return null;
        }
    }

    private void ReportBlockToSegmentOffThread(int blockNo, ClientCHK key, ClientCHKBlock block, byte[] data)
    {
        parent.jobRunner.QueueNormalOrDrop(new PersistentJob(context =>
        {
            try
            {
                // FIXME (fred) CPU USAGE Add another API to the segment to avoid re-decoding.
                SplitFileSegmentKeys keys = segments[blockNo].GetSegmentKeys();
                bool success = segments[blockNo].InnerOnGotKey(key.GetNodeCHK(), block, keys, blockNumbers[blockNo], data);
                if (success)
                {
                    if (logMINOR) Logger.Minor(this, "Successfully decoded cross-segment block");
                }
                else Logger.Warning(this, "Decoded cross-segment block but not wanted by segment");
            }
            catch (IOException e)
            {
                parent.FailOnDiskError(e);
                return true;
            }
            return false;
        }));
    }

    private void FailOffThread(FetchException e)
    {
        parent.jobRunner.QueueNormalOrDrop(new PersistentJob(context =>
        {
            parent.Fail(e);
            return true;
        }));
    }

    private void FailDiskOffThread(IOException e)
    {
        parent.jobRunner.QueueNormalOrDrop(new PersistentJob(context =>
        {
            parent.FailOnDiskError(e);
            return true;
        }));
    }

    private ClientCHK? GetKey(int i) => segments[i].GetKey(blockNumbers[i]);

    private static bool[] WasNonNullFill(byte[]?[] blocks)
    {
        bool[] nonNulls = new bool[blocks.Length];
        for (int i = 0; i < blocks.Length; i++)
        {
            if (blocks[i] == null) blocks[i] = new byte[CHKBlock.DATA_LENGTH];
            else nonNulls[i] = true;
        }
        return nonNulls;
    }

    /// <summary>
    /// Read all blocks from all segments, checking each against its key. Each element is a valid
    /// block or null. Also updates blocksFound.
    /// </summary>
    /// <param name="checkBlocks">False for data blocks, true for check blocks.</param>
    private byte[]?[]? ReadBlocks(bool checkBlocks)
    {
        int start = checkBlocks ? dataBlockCount : 0;
        int end = checkBlocks ? totalBlocks : dataBlockCount;
        var blocks = new byte[]?[end - start];
        for (int i = start; i < end; i++)
        {
            try
            {
                byte[]? block = segments[i].CheckAndGetBlockData(blockNumbers[i]);
                blocks[i - start] = block;
                lock (this)
                {
                    if (block != null)
                    {
                        if (!blocksFound[i]) totalFound++;
                        blocksFound[i] = true;
                    }
                    else
                    {
                        if (blocksFound[i]) totalFound--;
                        blocksFound[i] = false;
                    }
                }
            }
            catch (IOException e)
            {
                FailDiskOffThread(e);
                return null;
            }
        }
        return blocks;
    }

    private static int Count(bool[] array) => array.Count(b => b);

    public void AddDataBlock(SplitFileFetcherSegmentStorage seg, int blockNum)
    {
        segments[counter] = seg;
        blockNumbers[counter] = blockNum;
        counter++;
    }

    public bool IsDecoding()
    {
        lock (this) return tryDecode;
    }

    public void WriteFixedMetadata(IDataOutput dos)
    {
        dos.WriteInt(dataBlockCount);
        dos.WriteInt(crossCheckBlockCount);
        for (int i = 0; i < totalBlocks; i++)
        {
            dos.WriteInt(segments[i].segNo);
            dos.WriteInt(blockNumbers[i]);
        }
    }

    /// <exception cref="StorageFormatException"/>
    public SplitFileFetcherCrossSegmentStorage(SplitFileFetcherStorage parent, int segNo, IDataInput dis)
    {
        this.parent = parent;
        crossSegmentNumber = segNo;
        codec = parent.fecCodec!;
        dataBlockCount = dis.ReadInt();
        crossCheckBlockCount = dis.ReadInt();
        totalBlocks = dataBlockCount + crossCheckBlockCount;
        if (dataBlockCount < 0 || crossCheckBlockCount < 0 || totalBlocks > 256 * 256)
            throw new StorageFormatException("Bad cross-segment block counts"); // Java: NegativeArraySizeException
        blocksFound = new bool[totalBlocks];
        segments = new SplitFileFetcherSegmentStorage[totalBlocks];
        blockNumbers = new int[totalBlocks];
        for (int i = 0; i < totalBlocks; i++)
        {
            int readSeg = dis.ReadInt();
            if (readSeg < 0 || readSeg >= parent.segments.Length) throw new StorageFormatException("Invalid segment number " + readSeg);
            SplitFileFetcherSegmentStorage segment = parent.segments[readSeg];
            segments[i] = segment;
            int blockNo = dis.ReadInt();
            if (blockNo < 0 || blockNo >= segment.TotalBlocks()) throw new StorageFormatException("Invalid block number " + blockNo + " for segment " + segment.segNo);
            blockNumbers[i] = blockNo;
            segment.ResumeCallback(blockNo, this);
        }
    }

    /// <summary>Should be called before scheduling, after reading the metadata on the regular segments.</summary>
    public void CheckBlocks()
    {
        for (int i = 0; i < totalBlocks; i++)
        {
            if (segments[i].HasBlock(blockNumbers[i]))
            {
                blocksFound[i] = true;
                totalFound++;
            }
        }
    }

    /// <summary>Check for blocks and try to decode.</summary>
    public void Restart()
    {
        lock (this)
        {
            if (succeeded) return;
        }
        short priorityClass = parent.GetPriorityClass();
        lock (this)
        {
            // Bug kept from fred: compares totalBlocks (not totalFound) with dataBlockCount, so it always tries.
            if (totalBlocks < dataBlockCount) return;
            TryDecodeOrEncode(priorityClass);
        }
    }

    public void Cancel()
    {
        lock (this)
        {
            cancelled = true;
            if (tryDecode) return;
            succeeded = true;
        }
        parent.FinishedEncoding(this);
    }

    internal int[] GetSegmentNumbers()
    {
        int[] ret = new int[totalBlocks];
        for (int i = 0; i < totalBlocks; i++) ret[i] = segments[i].segNo;
        return ret;
    }

    internal int[] GetBlockNumbers() => (int[])blockNumbers.Clone();
}
