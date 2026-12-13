using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.IO;

namespace Freenet.Client.Async;

/// <summary>Thrown when a persistent job can't be queued because persistence is shutting down.</summary>
public class PersistenceDisabledException : Exception
{
}

/// <summary>A job run by the persistent job runner (or immediately, for transient requests).</summary>
public interface IPersistentJob
{
    /// <returns>True if a checkpoint should be written soon.</returns>
    bool Run(ClientContext context);
}

/// <summary>An IPersistentJob from a lambda (fred's anonymous PersistentJob classes).</summary>
public sealed class PersistentJob(Func<ClientContext, bool> run, string? name = null) : IPersistentJob
{
    public bool Run(ClientContext context) => run(context);

    public override string ToString() => name ?? base.ToString()!;
}

/// <summary>Runs jobs that may change persistent state, serialized against checkpoints.</summary>
public interface IPersistentJobRunner
{
    /// <exception cref="PersistenceDisabledException"/>
    void Queue(IPersistentJob persistentJob, int threadPriority);

    /// <summary>Queue the job at normal priority, or drop it silently if persistence is disabled.</summary>
    void QueueNormalOrDrop(IPersistentJob persistentJob);

    /// <summary>Queue a job that must run even during shutdown (internal use).</summary>
    /// <exception cref="PersistenceDisabledException"/>
    void QueueInternal(IPersistentJob job, int threadPriority);

    void QueueInternal(IPersistentJob job);

    void SetCheckpointASAP();

    bool HasLoaded();

    /// <exception cref="PersistenceDisabledException"/>
    ICheckpointLock Lock();

    bool NewSalt();

    bool ShuttingDown();
}

/// <summary>Held while doing something that must not overlap a checkpoint.</summary>
public interface ICheckpointLock
{
    void Unlock(bool forceWrite, int threadPriority);
}

/// <summary>Salts a key with the global salt (for the main Bloom filters).</summary>
public interface IKeySalter
{
    byte[] SaltKey(Key key);
}

/// <summary>Something that can create a KeyListener for itself.</summary>
public interface IHasKeyListener
{
    IKeyListener? MakeKeyListener(ClientContext context, bool onStartup);

    bool IsCancelled();

    byte[]? GetWantedKey();
}

/// <summary>Listens for keys arriving at the node (port of freenet.client.async.KeyListener).</summary>
public interface IKeyListener
{
    /// <summary>Fast check, may give false positives.</summary>
    bool ProbablyWantKey(Key key, byte[] saltedKey);

    /// <summary>Returns the priority class if the key is wanted, otherwise -1.</summary>
    short DefinitelyWantKey(Key key, byte[] saltedKey, ClientContext context);

    SendableGet[]? GetRequestsForKey(Key key, byte[] saltedKey, ClientContext context);

    /// <returns>True if the block was wanted and used.</returns>
    bool HandleBlock(Key key, byte[] saltedKey, IKeyBlock found, ClientContext context);

    bool Persistent();

    short GetPriorityClass();

    long CountKeys();

    IHasKeyListener? GetHasKeyListener();

    void OnRemove();

    bool IsEmpty();

    bool IsSSK();

    byte[]? GetWantedKey();
}

/// <summary>Writes the result of a fetch.</summary>
public interface IStreamGenerator
{
    /// <summary>Writes the data, closing the stream when done.</summary>
    void WriteTo(Stream os, ClientContext context);

    long Size();
}

/// <summary>Callback from the splitfile storage layer to the SplitFileFetcher.</summary>
public interface ISplitFileFetcherStorageCallback
{
    /// <summary>Called when the splitfile has been successfully downloaded and decoded.</summary>
    void OnSuccess();

    short GetPriorityClass();

    void FailOnDiskError(IOException e);

    void FailOnDiskError(ChecksumFailedException e);

    void SetSplitfileBlocks(int requiredBlocks, int remainingBlocks);

    void OnSplitfileCompatibilityMode(InsertContext.CompatibilityMode min, InsertContext.CompatibilityMode max, byte[]? customSplitfileKey,
        bool compressed, bool bottomLayer, bool definitiveAnyway);

    void QueueHeal(byte[] data, byte[] cryptoKey, byte cryptoAlgorithm);

    /// <summary>Called when the storage layer has finished and freed its storage.</summary>
    void OnClosed();

    void OnFetchedBlock();

    void OnFailedBlock();

    void OnResume(int succeededBlocks, int failedBlocks, ClientMetadata mimeType, long finalSize);

    void Fail(FetchException fetchException);

    void MaybeAddToBinaryBlob(ClientCHKBlock decodedBlock);

    bool WantBinaryBlob();

    BaseSendableGet? GetSendableGet();

    void RestartedAfterDataCorruption();

    void ClearCooldown();

    void ReduceCooldown(long wakeupTime);

    IHasKeyListener? GetHasKeyListener();

    IKeySalter GetSalter();
}

/// <summary>Callback from the splitfile insert storage layer to the SplitFileInserter.</summary>
public interface ISplitFileInserterStorageCallback
{
    void OnFinishedEncode();

    void EncodingProgress();

    /// <summary>All the keys have been generated (so the metadata can be generated).</summary>
    void OnHasKeys();

    void OnSucceeded(Metadata metadata);

    void OnFailed(InsertException e);

    void OnInsertedBlock();

    void ClearCooldown();

    short GetPriorityClass();
}

public class SplitFileFetcherSegmentSendableRequestItem(int x) : ISendableRequestItem, ISendableRequestItemKey
{
    internal readonly int blockNum = x;

    public void Dump()
    {
        // Ignore, we will be GC'ed
    }

    public ISendableRequestItemKey GetKey() => this;

    public override int GetHashCode() => blockNum;

    public override bool Equals(object? o) => o is SplitFileFetcherSegmentSendableRequestItem i && i.blockNum == blockNum;
}

/// <summary>Chooses blocks to fetch or insert, tracking retries and completion.</summary>
public class SimpleBlockChooser
{
    private static volatile bool logMINOR;

    static SimpleBlockChooser()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(SimpleBlockChooser))));
    }

    private readonly int blocks;
    private readonly bool[] completed;
    private int completedCount;
    private readonly int[] retries;
    protected internal readonly int maxRetries;
    private readonly JavaRandom random;

    public SimpleBlockChooser(int blocks, JavaRandom random, int maxRetries)
    {
        this.maxRetries = maxRetries;
        this.blocks = blocks;
        this.random = random;
        completed = new bool[blocks];
        retries = new int[blocks];
    }

    /// <summary>Choose a block with the lowest retry count, at random. -1 if none can be chosen now.</summary>
    public virtual int ChooseKey()
    {
        lock (this)
        {
            int max = GetMaxBlockNumber();
            int[] candidates = new int[max];
            int count = 0;
            int minRetryCount = int.MaxValue;
            for (int i = 0; i < max; i++)
            {
                int retry = retries[i];
                if (retry > maxRetries && maxRetries != -1) continue;
                if (retry > minRetryCount) continue;
                if (!CheckValid(i)) continue;
                if (retry < minRetryCount)
                {
                    count = 0;
                    candidates[count++] = i;
                    minRetryCount = retry;
                }
                else if (retry == minRetryCount)
                {
                    candidates[count++] = i;
                }
            }
            return count == 0 ? -1 : candidates[random.NextInt(count)];
        }
    }

    /// <returns>True if we have run out of retries for this block.</returns>
    public bool OnNonFatalFailure(int blockNo) => IsFatalRetries(InnerOnNonFatalFailure(blockNo));

    private bool IsFatalRetries(int retries)
    {
        if (maxRetries == -1) return false;
        return retries > maxRetries;
    }

    protected virtual int InnerOnNonFatalFailure(int blockNo)
    {
        lock (this) return ++retries[blockNo];
    }

    /// <returns>False if the block had already succeeded.</returns>
    public bool OnSuccess(int blockNo)
    {
        lock (this)
        {
            if (completed[blockNo]) return false;
            completed[blockNo] = true;
            completedCount++;
            if (completedCount < blocks)
            {
                if (logMINOR) Logger.Minor(this, "Completed blocks: " + completedCount + "/" + blocks);
                return true;
            }
        }
        OnCompletedAll();
        return true;
    }

    public virtual void OnUnSuccess(int blockNo)
    {
        lock (this)
        {
            if (!completed[blockNo]) return;
            completed[blockNo] = false;
            completedCount--;
        }
    }

    protected virtual void OnCompletedAll()
    {
        // Do nothing.
    }

    /// <summary>Called inside the lock.</summary>
    protected virtual bool CheckValid(int chosen) => !completed[chosen];

    protected virtual int GetMaxBlockNumber() => blocks;

    public void ReplaceSuccesses(bool[] used)
    {
        lock (this)
        {
            for (int i = 0; i < blocks; i++)
            {
                if (used[i] && !completed[i]) OnSuccess(i);
                else if (!used[i] && completed[i]) OnUnSuccess(i);
            }
        }
    }

    public int SuccessCount()
    {
        lock (this) return completedCount;
    }

    public int GetRetries(int blockNumber)
    {
        lock (this) return retries[blockNumber];
    }

    public int GetBlockNumber(SplitFileSegmentKeys keys, NodeCHK key)
    {
        lock (this) return keys.GetBlockNumber(key, completed);
    }

    public bool HasSucceeded(int blockNumber)
    {
        lock (this) return completed[blockNumber];
    }

    public void WriteRetries(IDataOutput dos)
    {
        if (maxRetries == -1) return;
        foreach (int retry in retries) dos.WriteInt(retry);
    }

    public void ReadRetries(IDataInput dis)
    {
        if (maxRetries == -1) return;
        for (int i = 0; i < blocks; i++) retries[i] = dis.ReadInt();
    }

    internal const int VERSION = 1;

    public virtual void Write(IDataOutput dos)
    {
        dos.WriteInt(VERSION);
        foreach (bool b in completed) dos.WriteBoolean(b);
        dos.WriteInt(maxRetries);
        WriteRetries(dos);
    }

    /// <exception cref="StorageFormatException"/>
    public virtual void Read(IDataInput dis)
    {
        if (dis.ReadInt() != VERSION) throw new StorageFormatException("Bad version in block chooser");
        for (int i = 0; i < completed.Length; i++)
        {
            completed[i] = dis.ReadBoolean();
            if (completed[i]) completedCount++;
        }
        if (dis.ReadInt() != maxRetries) throw new StorageFormatException("Max retries has changed");
        ReadRetries(dis);
    }

    public int CountFailedBlocks()
    {
        lock (this)
        {
            if (maxRetries == -1) return 0;
            int total = 0;
            for (int i = 0; i < retries.Length; i++)
            {
                if (completed[i]) continue;
                if (retries[i] > maxRetries) total++;
            }
            return total;
        }
    }

    public bool[] CopyDownloadedBlocks()
    {
        lock (this) return (bool[])completed.Clone();
    }

    /// <summary>Bug kept from fred: indexes with the running count instead of i (only used for stats).</summary>
    public int CountFetchable()
    {
        lock (this)
        {
            int x = 0;
            for (int i = 0; i < blocks; i++)
            {
                if (retries[x] >= maxRetries) continue;
                if (!CheckValid(x)) continue;
                if (!completed[x]) x++;
            }
            return x;
        }
    }

    public bool HasSucceededAll()
    {
        lock (this) return completedCount == blocks;
    }
}

/// <summary>A block chooser where every cooldownTries failures a block goes into cooldown.</summary>
public class CooldownBlockChooser : SimpleBlockChooser
{
    public CooldownBlockChooser(int blocks, JavaRandom random, int maxRetries, int cooldownTries, long cooldownTime) : base(blocks, random, maxRetries)
    {
        this.cooldownTries = cooldownTries;
        this.cooldownTime = cooldownTime;
        blockCooldownTimes = new long[blocks];
    }

    private readonly int cooldownTries;
    private readonly long cooldownTime;
    private long overallCooldownTime;
    private readonly long[] blockCooldownTimes;
    private long now;

    public override int ChooseKey()
    {
        lock (this)
        {
            now = Java.CurrentTimeMillis();
            if (overallCooldownTime > now) return -1;
            overallCooldownTime = long.MaxValue; // Will find the earliest wake-up.
            int ret = base.ChooseKey();
            if (ret != -1) overallCooldownTime = 0; // Fetchable now, else waiting for cooldown.
            return ret;
        }
    }

    protected override bool CheckValid(int blockNo)
    {
        if (!base.CheckValid(blockNo)) return false;
        long wakeUp = blockCooldownTimes[blockNo];
        if (now > wakeUp)
        {
            blockCooldownTimes[blockNo] = 0;
            return true;
        }
        // Update the overall cooldown wakeup time.
        overallCooldownTime = Math.Min(overallCooldownTime, wakeUp);
        return false;
    }

    protected override int InnerOnNonFatalFailure(int blockNo)
    {
        lock (this)
        {
            int ret = base.InnerOnNonFatalFailure(blockNo);
            if (ret > maxRetries && maxRetries != -1) return ret;
            if (ret % cooldownTries == 0)
            {
                blockCooldownTimes[blockNo] = Java.CurrentTimeMillis() + cooldownTime;
                overallCooldownTime = Math.Min(blockCooldownTimes[blockNo], overallCooldownTime); // Must not be left at infinite!
            }
            else
            {
                // Fetchable.
                blockCooldownTimes[blockNo] = 0;
                overallCooldownTime = 0;
            }
            return ret;
        }
    }

    public void ClearCooldown()
    {
        lock (this) overallCooldownTime = 0;
    }

    /// <summary>Like fred, this does not mark the block as not completed (the base is not called).</summary>
    public override void OnUnSuccess(int blockNo)
    {
        lock (this)
        {
            blockCooldownTimes[blockNo] = 0;
            ClearCooldown();
        }
    }

    public long OverallCooldownTime()
    {
        lock (this) return overallCooldownTime;
    }

    public long GetCooldownTime(int blockNumber)
    {
        lock (this)
        {
            if (HasSucceeded(blockNumber)) return 0;
            return blockCooldownTimes[blockNumber];
        }
    }
}

public class SplitFileFetcherSegmentBlockChooser : CooldownBlockChooser
{
    private readonly SplitFileFetcherSegmentStorage segment;
    private readonly IKeysFetchingLocally? keysFetching;
    private readonly int ignoreLastBlock;

    public SplitFileFetcherSegmentBlockChooser(int blocks, JavaRandom random, int maxRetries, int cooldownTries, long cooldownTime,
        SplitFileFetcherSegmentStorage segment, IKeysFetchingLocally? keysFetching, int ignoreLastBlock)
        : base(blocks, random, maxRetries, cooldownTries, cooldownTime)
    {
        this.segment = segment;
        this.keysFetching = keysFetching;
        this.ignoreLastBlock = ignoreLastBlock;
    }

    protected override bool CheckValid(int chosen)
    {
        if (!base.CheckValid(chosen)) return false;
        if (chosen == ignoreLastBlock) return false;
        try
        {
            SplitFileSegmentKeys keys = segment.GetSegmentKeys();
            return !keysFetching!.HasKey(keys.GetNodeKey(chosen, null, false)!, segment.parent.fetcher.GetSendableGet());
        }
        catch (IOException e)
        {
            segment.parent.jobRunner.QueueNormalOrDrop(new PersistentJob(context =>
            {
                segment.parent.FailOnDiskError(e);
                return true;
            }));
            return false;
        }
    }
}
