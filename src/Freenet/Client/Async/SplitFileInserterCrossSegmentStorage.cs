using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.IO;

namespace Freenet.Client.Async;

/// <summary>A cross-segment of a splitfile insert (port of freenet.client.async.SplitFileInserterCrossSegmentStorage).</summary>
public class SplitFileInserterCrossSegmentStorage
{
    private static volatile bool logMINOR;

    static SplitFileInserterCrossSegmentStorage()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(SplitFileInserterCrossSegmentStorage))));
    }

    internal readonly SplitFileInserterStorage parent;
    internal readonly int segNo;
    internal readonly int dataBlockCount;
    internal readonly int crossCheckBlockCount;
    internal readonly int totalBlocks;
    private bool encoded;
    private bool encoding;
    private bool cancelled;
    /// <summary>Segment for each block.</summary>
    private readonly SplitFileInserterSegmentStorage[] segments;
    /// <summary>Block number within the segment for each block.</summary>
    private readonly int[] blockNumbers;
    // Only used in construction.
    private int counter;
    private readonly int statusLength;

    /// <summary>
    /// Encode block keys during *cross-segment* encoding, and thus detect e.g. storage bugs.
    /// fred has this on ("FIXME turn off before merging into master"); kept for identical behaviour.
    /// </summary>
    internal const bool DEBUG_ENCODE = true;

    public SplitFileInserterCrossSegmentStorage(SplitFileInserterStorage parent, int segNo, bool persistent, int segLen, int crossCheckBlocks)
    {
        this.parent = parent;
        this.segNo = segNo;
        dataBlockCount = segLen;
        crossCheckBlockCount = crossCheckBlocks;
        totalBlocks = dataBlockCount + crossCheckBlocks;
        segments = new SplitFileInserterSegmentStorage[totalBlocks];
        blockNumbers = new int[totalBlocks];
        statusLength = ComputeStatusLength() + parent.checker.ChecksumLength();
    }

    private int ComputeStatusLength()
    {
        var cos = new CountedOutputStream(new NullOutputStream());
        var dos = new DataOutputStream(cos);
        InnerStoreStatus(dos);
        dos.Dispose();
        return (int)cos.Written();
    }

    /// <summary>Only used during construction.</summary>
    internal void AddBlock(SplitFileInserterSegmentStorage seg, int blockNum)
    {
        segments[counter] = seg;
        blockNumbers[counter] = blockNum;
        if (logMINOR) Logger.Minor(this, "Allocated cross-segment block " + counter + " to block " + blockNum + " on " + seg + " for " + this);
        counter++;
    }

    internal void AddDataBlock(SplitFileInserterSegmentStorage seg, int blockNum) => AddBlock(seg, blockNum);

    /// <summary>Only used during construction.</summary>
    internal void AddCheckBlock(SplitFileInserterSegmentStorage seg, int blockNum) => AddBlock(seg, blockNum);

    public void WriteFixedSettings(IDataOutput dos)
    {
        dos.WriteInt(dataBlockCount);
        dos.WriteInt(crossCheckBlockCount);
        for (int i = 0; i < totalBlocks; i++)
        {
            dos.WriteInt(segments[i].segNo);
            dos.WriteInt(blockNumbers[i]);
        }
        dos.WriteInt(statusLength);
    }

    /// <exception cref="StorageFormatException"/>
    internal SplitFileInserterCrossSegmentStorage(SplitFileInserterStorage parent, IDataInput dis, int segNo)
    {
        this.segNo = segNo;
        this.parent = parent;
        dataBlockCount = dis.ReadInt();
        if (dataBlockCount <= 0) throw new StorageFormatException("Negative cross-segment data block count");
        crossCheckBlockCount = dis.ReadInt();
        if (crossCheckBlockCount <= 0) throw new StorageFormatException("Negative cross-check block count");
        totalBlocks = dataBlockCount + crossCheckBlockCount;
        if (totalBlocks > FECCodec.MAX_TOTAL_BLOCKS_PER_SEGMENT) throw new StorageFormatException("Bogus total block count");
        segments = new SplitFileInserterSegmentStorage[totalBlocks];
        blockNumbers = new int[totalBlocks];
        for (int i = 0; i < totalBlocks; i++)
        {
            int readSegmentNumber = dis.ReadInt();
            if (readSegmentNumber < 0 || readSegmentNumber >= parent.segments.Length) throw new StorageFormatException("Bogus segment number " + readSegmentNumber);
            int readBlockNumber = dis.ReadInt();
            SplitFileInserterSegmentStorage segment = parent.segments[readSegmentNumber];
            if (readBlockNumber < 0 || readBlockNumber >= segment.dataBlockCount + segment.crossCheckBlockCount
                || (i < dataBlockCount && readBlockNumber >= segment.dataBlockCount)
                || (i >= dataBlockCount && readBlockNumber < segment.dataBlockCount))
                throw new StorageFormatException("Bogus block number " + readBlockNumber + " for slot " + i);
            segments[i] = segment;
            blockNumbers[i] = readBlockNumber;
        }
        for (int i = 0; i < crossCheckBlockCount; i++)
            segments[i + dataBlockCount].SetCrossCheckBlock(this, blockNumbers[i + dataBlockCount], i + dataBlockCount);
        statusLength = dis.ReadInt();
        if (statusLength < 0) throw new StorageFormatException("Bogus status length");
        int computedStatusLength = ComputeStatusLength() + parent.checker.ChecksumLength();
        if (computedStatusLength > statusLength) throw new StorageFormatException("Stored status length smaller than required");
    }

    public void StartEncode(short prio)
    {
        lock (this)
        {
            if (encoded) return;
            if (cancelled) return;
            if (encoding) return;
            encoding = true;
            long limit = totalBlocks * CHKBlock.DATA_LENGTH +
                Math.Max(parent.codec.MaxMemoryOverheadDecode(dataBlockCount, crossCheckBlockCount),
                    parent.codec.MaxMemoryOverheadEncode(dataBlockCount, crossCheckBlockCount));
            parent.memoryLimitedJobRunner.QueueJob(new LambdaMemoryLimitedJob(limit, prio, chunk =>
            {
                bool shutdown = false;
                ICheckpointLock? l = null;
                try
                {
                    l = parent.jobRunner.Lock();
                    InnerEncode(chunk);
                }
                catch (PersistenceDisabledException)
                {
                    // Will be retried on restarting.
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
                            lock (this) encoding = false;
                            parent.OnFinishedEncoding(this);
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

    /// <summary>Encode a segment. Much simpler than fetcher!</summary>
    private void InnerEncode(MemoryLimitedChunk chunk)
    {
        try
        {
            lock (this)
            {
                if (cancelled) return;
            }
            if (logMINOR) Logger.Minor(this, "Encoding " + this);
            byte[][] dataBlocks = ReadDataBlocks();
            byte[][] checkBlocks = new byte[crossCheckBlockCount][];
            for (int i = 0; i < checkBlocks.Length; i++) checkBlocks[i] = new byte[CHKBlock.DATA_LENGTH];
            parent.codec.Encode(dataBlocks, checkBlocks, new bool[checkBlocks.Length], CHKBlock.DATA_LENGTH);
            WriteCheckBlocks(checkBlocks);
            lock (this) encoded = true;
            if (logMINOR) Logger.Minor(this, "Finished encoding " + this);
            StoreStatus();
        }
        catch (IOException e)
        {
            parent.FailOnDiskError(e);
        }
    }

    private void WriteCheckBlocks(byte[][] checkBlocks)
    {
        RAFLock l = parent.LockRAF();
        try
        {
            for (int i = 0; i < checkBlocks.Length; i++) WriteCheckBlock(i, checkBlocks[i]);
        }
        finally
        {
            l.Unlock();
        }
    }

    private void WriteCheckBlock(int checkBlockNo, byte[] buf)
    {
        parent.WriteCheckBlock(segNo, checkBlockNo, buf);
        if (DEBUG_ENCODE)
        {
            SplitFileInserterSegmentStorage segment = segments[checkBlockNo + dataBlockCount];
            ClientCHK key = segment.EncodeBlock(buf).GetClientKey();
            segment.SetKey(blockNumbers[checkBlockNo + dataBlockCount], key);
        }
    }

    /// <summary>Read a cross-check block.</summary>
    internal byte[] ReadCheckBlock(int slotNumberWithinCrossSegment, int segmentNumber, int blockNoWithinSegment) =>
        parent.ReadCheckBlock(segNo, slotNumberWithinCrossSegment - dataBlockCount);

    private byte[][] ReadDataBlocks()
    {
        RAFLock l = parent.LockUnderlying();
        try
        {
            byte[][] data = new byte[dataBlockCount][];
            for (int i = 0; i < dataBlockCount; i++)
            {
                data[i] = segments[i].ReadDataBlock(blockNumbers[i]);
                if (DEBUG_ENCODE)
                {
                    ClientCHK key = segments[i].EncodeBlock(data[i]).GetClientKey();
                    segments[i].SetKey(blockNumbers[i], key);
                }
            }
            return data;
        }
        finally
        {
            l.Unlock();
        }
    }

    public bool IsFinishedEncoding()
    {
        lock (this) return encoded;
    }

    public int GetAllocatedCrossCheckBlocks() => counter;

    public long StoredStatusLength() => statusLength;

    public void StoreStatus()
    {
        if (!parent.persistent) return;
        var dos = new DataOutputStream(parent.WriteChecksummedTo(parent.CrossSegmentStatusOffset(segNo), statusLength));
        InnerStoreStatus(dos);
        try
        {
            dos.Dispose();
        }
        catch (IOException e)
        {
            Logger.Error(this, "I/O error writing segment status?: " + e, e);
            parent.FailOnDiskError(e);
        }
    }

    private void InnerStoreStatus(IDataOutput dos)
    {
        dos.WriteInt(segNo); // To make checksum different.
        dos.WriteBoolean(encoded);
    }

    /// <exception cref="ChecksumFailedException"/>
    /// <exception cref="StorageFormatException"/>
    internal void ReadStatus()
    {
        byte[] data = new byte[statusLength - parent.checker.ChecksumLength()];
        parent.PreadChecksummed(parent.CrossSegmentStatusOffset(segNo), data, 0, data.Length);
        var dis = new DataInputStream(new MemoryStream(data));
        if (dis.ReadInt() != segNo) throw new StorageFormatException("Bad segment number");
        encoded = dis.ReadBoolean();
    }

    internal int[] GetSegmentNumbers()
    {
        int[] ret = new int[totalBlocks];
        for (int i = 0; i < totalBlocks; i++) ret[i] = segments[i].segNo;
        return ret;
    }

    internal int[] GetBlockNumbers() => (int[])blockNumbers.Clone();

    /// <summary>Cancel the encode.</summary>
    /// <returns>True if cancellation is complete now; false if encoding (the parent gets the usual callback).</returns>
    public bool Cancel()
    {
        lock (this)
        {
            cancelled = true;
            return !encoding;
        }
    }

    public bool HasCompletedOrFailed()
    {
        lock (this)
        {
            if (encoding) return false;
            return encoded || cancelled;
        }
    }

    /// <summary>For tests only.</summary>
    internal bool IsEncoding()
    {
        lock (this) return encoding;
    }

    /// <summary>For tests only.</summary>
    internal bool HasEncodedSuccessfully()
    {
        lock (this) return encoded;
    }
}
