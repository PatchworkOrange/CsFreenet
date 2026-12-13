using System.Runtime.CompilerServices;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.IO;
using static Freenet.Client.InsertException;

namespace Freenet.Client.Async;

/// <summary>A single segment within a splitfile to be inserted (port of freenet.client.async.SplitFileInserterSegmentStorage).</summary>
public class SplitFileInserterSegmentStorage
{
    private static volatile bool logMINOR;
    private static volatile bool logDEBUG;

    static SplitFileInserterSegmentStorage()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() =>
        {
            logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(SplitFileInserterSegmentStorage));
            logDEBUG = Logger.ShouldLog(LogLevel.DEBUG, typeof(SplitFileInserterSegmentStorage));
        }));
    }

    internal readonly SplitFileInserterStorage parent;

    internal readonly int segNo;
    internal readonly int dataBlockCount;
    internal readonly int crossCheckBlockCount;
    internal readonly int checkBlockCount;
    internal readonly int totalBlockCount;

    /// <summary>Has the segment been encoded? If so, all of the check blocks have been written.</summary>
    private bool encoded;
    private bool encoding;

    private readonly int statusLength;
    /// <summary>Length of a single key stored on disk. Includes checksum.</summary>
    private readonly int keyLength;

    /// <summary>For each cross-segment block, the cross-segment responsible.</summary>
    private readonly SplitFileInserterCrossSegmentStorage?[] crossSegmentBlockSegments;
    /// <summary>For each cross-segment block, the block number within that cross-segment.</summary>
    private readonly int[] crossSegmentBlockNumbers;

    private readonly bool[] blocksHaveKeys;
    private int blocksWithKeysCounter;

    // These are only used in construction.
    private readonly bool[] crossDataBlocksAllocated;
    private int crossDataBlocksAllocatedCount;
    private int crossCheckBlocksAllocatedCount;

    /// <summary>For modern splitfiles, the crypto key is the same for every block.</summary>
    private readonly byte[]? splitfileCryptoKey;
    /// <summary>Crypto algorithm is the same for every block.</summary>
    private readonly byte splitfileCryptoAlgorithm;

    /// <summary>LOCKING: Locked with (this) as needs to access encoded in chooseBlock.</summary>
    private readonly SplitFileInserterSegmentBlockChooser blockChooser;
    private bool metadataDirty;

    /// <summary>Set if the insert is cancelled.</summary>
    private bool cancelled;

    public SplitFileInserterSegmentStorage(SplitFileInserterStorage parent, int segNo, bool persistent, int dataBlocks, int checkBlocks,
        int crossCheckBlocks, int keyLength, byte splitfileCryptoAlgorithm, byte[]? splitfileCryptoKey, JavaRandom random, int maxRetries,
        int consecutiveRNFsCountAsSuccess, IKeysFetchingLocally? keysFetching)
    {
        this.parent = parent;
        this.segNo = segNo;
        dataBlockCount = dataBlocks;
        checkBlockCount = checkBlocks;
        crossCheckBlockCount = crossCheckBlocks;
        totalBlockCount = dataBlockCount + crossCheckBlockCount + checkBlockCount;
        this.keyLength = keyLength;
        crossSegmentBlockSegments = new SplitFileInserterCrossSegmentStorage[crossCheckBlocks];
        crossSegmentBlockNumbers = new int[crossCheckBlocks];
        blocksHaveKeys = new bool[totalBlockCount];
        this.splitfileCryptoAlgorithm = splitfileCryptoAlgorithm;
        this.splitfileCryptoKey = splitfileCryptoKey;
        crossDataBlocksAllocated = new bool[dataBlocks + crossCheckBlocks];
        blockChooser = new SplitFileInserterSegmentBlockChooser(this, totalBlockCount, random, maxRetries, keysFetching, consecutiveRNFsCountAsSuccess);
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

    /// <summary>Create a segment from the fixed settings stored by WriteFixedSettings().</summary>
    /// <exception cref="StorageFormatException"/>
    public SplitFileInserterSegmentStorage(SplitFileInserterStorage parent, IDataInput dis, int segNo, int keyLength, byte splitfileCryptoAlgorithm,
        byte[]? splitfileCryptoKey, JavaRandom random, int maxRetries, int consecutiveRNFsCountAsSuccess, IKeysFetchingLocally? keysFetching)
    {
        this.parent = parent;
        this.segNo = segNo;
        this.keyLength = keyLength;
        dataBlockCount = dis.ReadInt();
        if (dataBlockCount < 0) throw new StorageFormatException("Bogus data block count");
        crossCheckBlockCount = dis.ReadInt();
        if (crossCheckBlockCount < 0) throw new StorageFormatException("Bogus cross-check block count");
        if ((crossCheckBlockCount == 0) != (parent.crossSegments == null))
            throw new StorageFormatException("Cross-check block count inconsistent with parent");
        checkBlockCount = dis.ReadInt();
        if (checkBlockCount < 0) throw new StorageFormatException("Bogus check block count");
        totalBlockCount = dataBlockCount + crossCheckBlockCount + checkBlockCount;
        if (totalBlockCount > FECCodec.MAX_TOTAL_BLOCKS_PER_SEGMENT) throw new StorageFormatException("Bogus total block count");
        statusLength = dis.ReadInt();
        if (statusLength < 0) throw new StorageFormatException("Bogus status length");
        crossSegmentBlockSegments = new SplitFileInserterCrossSegmentStorage[crossCheckBlockCount];
        crossSegmentBlockNumbers = new int[crossCheckBlockCount];
        blocksHaveKeys = new bool[totalBlockCount];
        this.splitfileCryptoAlgorithm = splitfileCryptoAlgorithm;
        this.splitfileCryptoKey = splitfileCryptoKey;
        crossDataBlocksAllocated = new bool[dataBlockCount + crossCheckBlockCount];
        blockChooser = new SplitFileInserterSegmentBlockChooser(this, totalBlockCount, random, maxRetries, keysFetching, consecutiveRNFsCountAsSuccess);
        int minStatusLength = ComputeStatusLength() + parent.checker.ChecksumLength();
        if (minStatusLength > statusLength) throw new StorageFormatException("Bad status length (too short)");
    }

    // These two are only used in construction...

    /// <summary>
    /// Allocate a cross-segment data block. This algorithm must be reproduced exactly for
    /// splitfile compatibility; the Random seed is determined by the splitfile metadata.
    /// </summary>
    internal int AllocateCrossDataBlock(SplitFileInserterCrossSegmentStorage seg, JavaRandom random)
    {
        int size = dataBlockCount;
        if (crossDataBlocksAllocatedCount == size) return -1;
        int x = 0;
        for (int i = 0; i < 10; i++)
        {
            x = random.NextInt(size);
            if (!crossDataBlocksAllocated[x])
            {
                crossDataBlocksAllocated[x] = true;
                crossDataBlocksAllocatedCount++;
                return x;
            }
        }
        for (int i = 0; i < size; i++)
        {
            x++;
            if (x == size) x = 0;
            if (!crossDataBlocksAllocated[x])
            {
                crossDataBlocksAllocated[x] = true;
                crossDataBlocksAllocatedCount++;
                return x;
            }
        }
        throw new InvalidOperationException("Unable to allocate cross data block even though have not used all slots up???");
    }

    /// <summary>
    /// Allocate a cross-segment check block. **This algorithm must be reproduced exactly for
    /// splitfile compatibility.**
    /// </summary>
    /// <returns>The block number allocated (between dataBlockCount and dataBlockCount+crossCheckBlockCount).</returns>
    internal int AllocateCrossCheckBlock(SplitFileInserterCrossSegmentStorage seg, JavaRandom random, int crossSegmentBlockNumber)
    {
        if (crossCheckBlocksAllocatedCount == crossCheckBlockCount) return -1;
        int x = crossCheckBlockCount - (1 + random.NextInt(crossCheckBlockCount));
        for (int i = 0; i < crossCheckBlockCount; i++)
        {
            x++;
            if (x == crossCheckBlockCount) x = 0;
            if (crossSegmentBlockSegments[x] == null)
            {
                crossSegmentBlockSegments[x] = seg;
                crossSegmentBlockNumbers[x] = crossSegmentBlockNumber;
                crossCheckBlocksAllocatedCount++;
                return x + dataBlockCount;
            }
        }
        throw new InvalidOperationException("Unable to allocate cross check block even though have not used all slots up???");
    }

    public void StoreStatus(bool force)
    {
        if (!parent.persistent) return;
        if (parent.HasFinished()) return;
        try
        {
            DataOutputStream dos;
            lock (this)
            {
                if (!force && !metadataDirty) return;
                if (cancelled) return;
                dos = new DataOutputStream(parent.WriteChecksummedTo(parent.SegmentStatusOffset(segNo), statusLength));
                InnerStoreStatus(dos);
                metadataDirty = false;
            }
            // Outside the lock is safe since if we fail we will fail the whole splitfile.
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
        blockChooser.Write(dos);
    }

    /// <exception cref="ChecksumFailedException"/>
    /// <exception cref="StorageFormatException"/>
    public void ReadStatus()
    {
        byte[] data = new byte[statusLength - parent.checker.ChecksumLength()];
        parent.PreadChecksummed(parent.GetOffsetSegmentStatus(segNo), data, 0, data.Length);
        var dis = new DataInputStream(new MemoryStream(data));
        if (dis.ReadInt() != segNo) throw new StorageFormatException("Bad segment number");
        encoded = dis.ReadBoolean();
        blockChooser.Read(dis);
    }

    public long StoredStatusLength() => statusLength;

    public void WriteFixedSettings(IDataOutput dos)
    {
        dos.WriteInt(dataBlockCount);
        dos.WriteInt(crossCheckBlockCount);
        dos.WriteInt(checkBlockCount);
        dos.WriteInt(statusLength);
    }

    internal static int GetKeyLength(SplitFileInserterStorage parent) =>
        EncodeKey(1, 1, ClientCHK.TEST_KEY, parent.HasSplitfileKey(), parent.checker, parent).Length;

    private static byte[] EncodeKey(int segNo, int blockNumber, ClientCHK key, bool hasSplitfileKey, ChecksumChecker checker, SplitFileInserterStorage parent)
    {
        var baos = new MemoryStream();
        using (var dos = new DataOutputStream(baos, leaveOpen: true))
        {
            dos.WriteInt(segNo);
            dos.WriteInt(blockNumber);
            dos.WriteByte(1); // 1 = present, 0 = not present
            InnerWriteKey(key, dos, hasSplitfileKey);
        }
        byte[] fullBuf = baos.ToArray();
        byte[] bufNoKeyNumber = fullBuf[8..];
        return checker.AppendChecksum(bufNoKeyNumber);
    }

    internal static void InnerWriteKey(ClientCHK key, DataOutputStream dos, bool hasSplitfileKey)
    {
        if (hasSplitfileKey) dos.Write(key.GetRoutingKey());
        else key.WriteRawBinaryKey(dos);
    }

    internal void ClearKeys()
    {
        // Just write 0's. Not valid.
        byte[] buf = new byte[keyLength];
        for (int i = 0; i < totalBlockCount; i++) parent.InnerWriteSegmentKey(segNo, i, buf);
    }

    internal void SetKey(int blockNumber, ClientCHK key)
    {
        if (logMINOR) Logger.Minor(this, "Setting key " + key + " for block " + blockNumber + " on " + this, new Exception("debug"));
        try
        {
            ClientCHK oldKey = ReadKey(blockNumber);
            if (!oldKey.Equals(key)) throw new IOException("Key for block has changed! Data corruption or bugs in SplitFileInserter code");
        }
        catch (MissingKeyException)
        {
            // Ok.
            WriteKey(blockNumber, key);
        }
        // Must be called either way as we don't regenerate blocksHaveKeys on startup.
        SetHasKey(blockNumber);
    }

    /// <summary>Write a key for a block (data, cross-segment check or check block, in that numerical order).</summary>
    internal void WriteKey(int blockNumber, ClientCHK key)
    {
        byte[] buf = EncodeKey(segNo, blockNumber, key, parent.HasSplitfileKey(), parent.checker, parent);
        parent.InnerWriteSegmentKey(segNo, blockNumber, buf);
    }

    /// <summary>Note that we have a key; call parent.OnHasKeys if we have all of them. Not persisted.</summary>
    private void SetHasKey(int blockNumber)
    {
        lock (this)
        {
            if (blocksHaveKeys[blockNumber]) return;
            blocksHaveKeys[blockNumber] = true;
            blocksWithKeysCounter++;
            if (blocksWithKeysCounter != totalBlockCount) return;
        }
        parent.OnHasKeys(this);
    }

    public bool HasKeys()
    {
        lock (this) return blocksWithKeysCounter == totalBlockCount;
    }

    /// <summary>Called on startup to check which keys we actually have. Does nothing unless the segment claims to have been encoded.</summary>
    public void CheckKeys()
    {
        lock (this)
        {
            if (!encoded) return;
        }
        try
        {
            for (int i = 0; i < totalBlockCount; i++) ReadKey(i);
        }
        catch (IOException e)
        {
            parent.FailOnDiskError(e);
        }
        catch (MissingKeyException)
        {
            // Easy to recover so may as well...
            Logger.Error(this, "Missing key even though segment encoded. Recovering by re-encoding...");
            lock (this) encoded = false;
        }
    }

    public int StoredKeysLength() => keyLength * totalBlockCount;

    public byte[] ReadDataBlock(int blockNo) => parent.ReadSegmentDataBlock(segNo, blockNo);

    private void WriteCheckBlock(int checkBlockNo, byte[] buf) => parent.WriteSegmentCheckBlock(segNo, checkBlockNo, buf);

    public byte[] ReadCheckBlock(int checkBlockNo) => parent.ReadSegmentCheckBlock(segNo, checkBlockNo);

    public void StartEncode(short prio)
    {
        lock (this)
        {
            if (encoded) return;
            if (encoding) return;
            encoding = true;
            int total = dataBlockCount + checkBlockCount + crossCheckBlockCount;
            long limit = total * CHKBlock.DATA_LENGTH +
                Math.Max(parent.codec.MaxMemoryOverheadDecode(dataBlockCount, crossCheckBlockCount),
                    parent.codec.MaxMemoryOverheadEncode(dataBlockCount, crossCheckBlockCount));
            if (logMINOR) Logger.Minor(this, "Scheduling encode on " + this + " at priority " + prio + " blocks " + total + " memory limit " + limit);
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

    private void InnerEncode(MemoryLimitedChunk chunk)
    {
        RAFLock? l = null;
        try
        {
            lock (this)
            {
                if (cancelled) return;
            }
            l = parent.LockRAF();
            if (logMINOR) Logger.Minor(this, "Encoding " + this + " for " + parent);
            byte[][] dataBlocks = ReadDataAndCrossCheckBlocks();
            GenerateKeys(dataBlocks, 0);
            byte[][] checkBlocks = new byte[checkBlockCount][];
            for (int i = 0; i < checkBlocks.Length; i++) checkBlocks[i] = new byte[CHKBlock.DATA_LENGTH];
            parent.codec.Encode(dataBlocks, checkBlocks, new bool[checkBlocks.Length], CHKBlock.DATA_LENGTH);
            for (int i = 0; i < checkBlocks.Length; i++) WriteCheckBlock(i, checkBlocks[i]);
            GenerateKeys(checkBlocks, dataBlockCount + crossCheckBlockCount);
            lock (this) encoded = true;
            if (logMINOR) Logger.Minor(this, "Encoded " + this + " for " + parent);
        }
        catch (IOException e)
        {
            parent.FailOnDiskError(e);
        }
        catch (Exception t)
        {
            Logger.Error(this, "Failed: " + t, t);
            parent.Fail(new InsertException(InsertExceptionMode.INTERNAL_ERROR, t, null));
        }
        finally
        {
            l?.Unlock();
        }
    }

    /// <summary>Generate keys for each block and record them.</summary>
    private void GenerateKeys(byte[][] dataBlocks, int offset)
    {
        for (int i = 0; i < dataBlocks.Length; i++) SetKey(i + offset, EncodeBlock(dataBlocks[i]).GetClientKey());
    }

    private byte[][] ReadDataAndCrossCheckBlocks()
    {
        byte[][] data = new byte[dataBlockCount + crossCheckBlockCount][];
        RAFLock l = parent.LockUnderlying();
        try
        {
            for (int i = 0; i < dataBlockCount; i++) data[i] = ReadDataBlock(i);
        }
        finally
        {
            l.Unlock();
        }
        for (int i = 0; i < crossCheckBlockCount; i++) data[i + dataBlockCount] = ReadCrossCheckBlock(i);
        return data;
    }

    private byte[] ReadCrossCheckBlock(int blockNo) =>
        crossSegmentBlockSegments[blockNo]!.ReadCheckBlock(crossSegmentBlockNumbers[blockNo], segNo, blockNo + dataBlockCount);

    public bool IsFinishedEncoding()
    {
        lock (this) return encoded;
    }

    /// <summary>For unit tests.</summary>
    internal bool IsEncoding()
    {
        lock (this) return encoding;
    }

    /// <exception cref="IOException"/>
    public ClientCHKBlock EncodeBlock(int blockNo)
    {
        if (parent.IsFinishing()) throw new IOException("Already finishing reading block " + blockNo + " for " + this + " for " + parent);
        lock (this)
        {
            if (blockChooser.HasSucceeded(blockNo))
            {
                Logger.Error(this, "Already inserted block " + blockNo + " for " + this + " for " + parent);
                throw new IOException("Already inserted block " + blockNo + " for " + this + " for " + parent);
            }
        }
        return EncodeBlock(ReadBlock(blockNo));
    }

    private byte[] ReadBlock(int blockNo)
    {
        if (blockNo < dataBlockCount) return ReadDataBlock(blockNo);
        if (blockNo < dataBlockCount + crossCheckBlockCount) return ReadCrossCheckBlock(blockNo - dataBlockCount);
        return ReadCheckBlock(blockNo - (dataBlockCount + crossCheckBlockCount));
    }

    internal ClientCHKBlock EncodeBlock(byte[] buf)
    {
        try
        {
            return ClientCHKBlock.EncodeSplitfileBlock(buf, splitfileCryptoKey, splitfileCryptoAlgorithm);
        }
        catch (CHKEncodeException e)
        {
            throw new InvalidOperationException("Impossible!", e);
        }
    }

    private ClientCHK InnerReadKey(DataInputStream dis)
    {
        if (splitfileCryptoKey != null)
        {
            byte[] routingKey = new byte[32];
            dis.ReadFully(routingKey);
            return new ClientCHK(routingKey, splitfileCryptoKey, false, splitfileCryptoAlgorithm, -1);
        }
        return new ClientCHK(dis);
    }

    /// <exception cref="MissingKeyException"/>
    internal ClientCHK ReadKey(int blockNumber)
    {
        byte[] buf = parent.InnerReadSegmentKey(segNo, blockNumber);
        // Like fred, the stored checksum (which covers segNo and blockNumber too) is not verified here.
        var dis = new DataInputStream(new MemoryStream(buf));
        sbyte b = dis.ReadSByte();
        if (b != 1) throw new MissingKeyException();
        ClientCHK key = InnerReadKey(dis);
        SetHasKey(blockNumber);
        if (logDEBUG) Logger.Debug(this, "Returning " + key);
        return key;
    }

    public class MissingKeyException : Exception
    {
    }

    /// <summary>Has the segment completed all inserts?</summary>
    public bool HasSucceeded()
    {
        lock (this)
        {
            if (cancelled) return false;
            return blockChooser.HasSucceededAll();
        }
    }

    /// <summary>Has the segment encoded all check blocks and cross-check blocks?</summary>
    public bool HasEncoded()
    {
        lock (this) return encoded;
    }

    /// <summary>Called when a block insert succeeds.</summary>
    public void OnInsertedBlock(int blockNo, ClientCHK key)
    {
        try
        {
            if (parent.HasFinished()) return;
            SetKey(blockNo, key);
            if (blockChooser.OnSuccess(blockNo)) parent.callback.OnInsertedBlock();
            LazyWriteMetadata();
        }
        catch (IOException e)
        {
            if (parent.HasFinished()) return; // Race condition possible as this is a callback
            parent.FailOnDiskError(e);
        }
    }

    /// <summary>Called by the block chooser when all blocks have been inserted.</summary>
    internal void OnInsertedAllBlocks()
    {
        if (logMINOR) Logger.Minor(this, "Inserted all blocks in segment " + this);
        lock (this)
        {
            if (!encoded) return;
        }
        parent.SegmentSucceeded(this);
    }

    public void OnFailure(int blockNo, InsertException e)
    {
        if (logMINOR) Logger.Minor(this, "Failed block " + blockNo + " with " + e + " for " + this + " for " + parent);
        if (parent.HasFinished()) return; // Race condition possible as this is a callback
        parent.AddFailure(e);
        if (e.IsFatal())
        {
            parent.FailFatalErrorInBlock();
            return;
        }
        if (e.mode == InsertExceptionMode.ROUTE_NOT_FOUND && blockChooser.consecutiveRNFsCountAsSuccess > 0)
        {
            try
            {
                ReadKey(blockNo);
                blockChooser.OnRNF(blockNo);
                parent.ClearCooldown();
                return;
            }
            catch (MissingKeyException)
            {
                Logger.Error(this, "RNF but no key on block " + blockNo + " on " + this);
            }
            catch (IOException e1)
            {
                if (parent.HasFinished()) return; // Race condition possible as this is a callback
                parent.FailOnDiskError(e1);
                return;
            }
        }
        else if (blockChooser.consecutiveRNFsCountAsSuccess > 0)
        {
            if (blockChooser.PushRNFs(blockNo))
            {
                parent.FailTooManyRetriesInBlock();
                return;
            }
        }
        if (blockChooser.OnNonFatalFailure(blockNo)) parent.FailTooManyRetriesInBlock();
        else
        {
            if (blockChooser.maxRetries >= 0) LazyWriteMetadata();
            parent.ClearCooldown();
        }
    }

    private void LazyWriteMetadata()
    {
        lock (this) metadataDirty = true;
        parent.LazyWriteMetadata();
    }

    public bool HasCompletedOrFailed()
    {
        lock (this)
        {
            if (encoded) return true; // No more encoding jobs will run.
            if (encoding) return false; // Waiting for job to finish.
            if (cancelled) return true;
            return blockChooser.HasSucceededAll();
        }
    }

    /// <summary>
    /// Caller must check HasCompletedOrFailed() explicitly after calling Cancel() on all segments.
    /// </summary>
    /// <returns>True if cancellation is complete; false if waiting for an encode (the parent will get a callback).</returns>
    public bool Cancel()
    {
        lock (this)
        {
            if (cancelled) return false;
            cancelled = true;
            return HasCompletedOrFailed();
        }
    }

    public BlockInsert? ChooseBlock()
    {
        lock (this)
        {
            int chosenBlock = InnerChooseBlock();
            return chosenBlock == -1 ? null : new BlockInsert(this, chosenBlock);
        }
    }

    internal int InnerChooseBlock()
    {
        lock (this)
        {
            if (cancelled) return -1;
            return blockChooser.ChooseKey();
        }
    }

    public sealed class BlockInsert : ISendableRequestItemKey, ISendableRequestItem
    {
        internal readonly SplitFileInserterSegmentStorage segment;
        internal readonly int blockNumber;
        private readonly int hashCode;

        internal BlockInsert(SplitFileInserterSegmentStorage segment, int blockNumber)
        {
            this.segment = segment;
            this.blockNumber = blockNumber;
            hashCode = ComputeHashCode();
        }

        private int ComputeHashCode()
        {
            const int prime = 31;
            int result = 1;
            unchecked
            {
                result = prime * result + blockNumber;
                result = prime * result + (segment == null ? 0 : RuntimeHelpers.GetHashCode(segment));
            }
            return result;
        }

        public override int GetHashCode() => hashCode;

        public override bool Equals(object? obj) =>
            ReferenceEquals(this, obj) || (obj is BlockInsert other && blockNumber == other.blockNumber && segment == other.segment);

        public void Dump()
        {
            // Do nothing. We don't encode in advance.
        }

        public ISendableRequestItemKey GetKey() => this;

        public override string ToString() => "BlockInsert:" + segment + ":" + blockNumber + "@memory:" + RuntimeHelpers.GetHashCode(this);
    }

    /// <summary>Set the cross-segment associated with a cross-check block, which tells us how to read that block from disk.</summary>
    internal void SetCrossCheckBlock(SplitFileInserterCrossSegmentStorage crossSegment, int segmentBlockNumber, int crossSegmentBlockNumber)
    {
        crossSegmentBlockSegments[segmentBlockNumber - dataBlockCount] = crossSegment;
        crossSegmentBlockNumbers[segmentBlockNumber - dataBlockCount] = crossSegmentBlockNumber;
    }

    public int CountSendableKeys() => blockChooser.CountFetchable();

    public override string ToString() => Atomic.ObjectToString(this) + ":" + parent;
}

public class SplitFileInserterSegmentBlockChooser : SimpleBlockChooser
{
    internal readonly SplitFileInserterSegmentStorage segment;
    internal readonly IKeysFetchingLocally? keysFetching;
    internal readonly int[]? consecutiveRNFs;
    internal readonly int consecutiveRNFsCountAsSuccess;

    public SplitFileInserterSegmentBlockChooser(SplitFileInserterSegmentStorage segment, int blocks, JavaRandom random, int maxRetries,
        IKeysFetchingLocally? keysFetching, int consecutiveRNFsCountAsSuccess) : base(blocks, random, maxRetries)
    {
        this.segment = segment;
        this.keysFetching = keysFetching;
        this.consecutiveRNFsCountAsSuccess = consecutiveRNFsCountAsSuccess;
        consecutiveRNFs = consecutiveRNFsCountAsSuccess > 0 ? new int[blocks] : null;
    }

    /// <summary>
    /// Ignore cross-segment: we either send all blocks, if the segment has been encoded, or only
    /// the data blocks, if it hasn't.
    /// </summary>
    protected override int GetMaxBlockNumber() => segment.HasEncoded() ? segment.totalBlockCount : segment.dataBlockCount;

    protected override void OnCompletedAll() => segment.OnInsertedAllBlocks();

    protected override bool CheckValid(int chosen)
    {
        if (!base.CheckValid(chosen)) return false;
        return !keysFetching!.HasInsert(new SplitFileInserterSegmentStorage.BlockInsert(segment, chosen));
    }

    public void OnRNF(int blockNo)
    {
        lock (this)
        {
            if (++consecutiveRNFs![blockNo] < consecutiveRNFsCountAsSuccess) return;
        }
        OnSuccess(blockNo);
    }

    public bool PushRNFs(int blockNo)
    {
        lock (this)
        {
            int ret = consecutiveRNFs![blockNo];
            consecutiveRNFs[blockNo] = 0;
            for (int i = 0; i < ret; i++)
                if (OnNonFatalFailure(blockNo)) return true;
            return false;
        }
    }

    public override void Write(IDataOutput dos)
    {
        base.Write(dos);
        if (consecutiveRNFsCountAsSuccess > 0)
            foreach (int i in consecutiveRNFs!) dos.WriteInt(i);
    }

    public override void Read(IDataInput dis)
    {
        base.Read(dis);
        if (consecutiveRNFsCountAsSuccess > 0)
            for (int i = 0; i < consecutiveRNFs!.Length; i++) consecutiveRNFs[i] = dis.ReadInt();
    }
}
