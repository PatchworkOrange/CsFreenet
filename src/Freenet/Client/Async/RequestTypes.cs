using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.Compress;
using Freenet.Support.IO;
using static Freenet.Client.InsertContext;
using COMPRESSOR_TYPE = Freenet.Support.Compress.ICompressor.COMPRESSOR_TYPE;

namespace Freenet.Client.Async;

/// <summary>A node in the request selection tree (port of freenet.client.async.RequestSelectionTreeNode).</summary>
public interface IRequestSelectionTreeNode
{
    /// <summary>Get the parent node (an RGA for a request, an SRGA for an RGA etc).</summary>
    IRequestSelectionTreeNode? GetParentGrabArray();

    /// <summary>Get the time at which this node and its children can next be usefully checked.</summary>
    long GetWakeupTime(ClientContext context, long now);

    /// <summary>Reduce the wakeup time. Recursive: the parent's is reduced too if needed.</summary>
    bool ReduceWakeupTime(long wakeupTime, ClientContext context);

    /// <summary>Clear the wakeup time (something changed, recheck). Recurses up the tree.</summary>
    void ClearWakeupTime(ClientContext context);
}

/// <summary>Groups SendableRequests for fair scheduling within a RequestClient (port of freenet.client.async.ClientRequestSchedulerGroup).</summary>
public interface IClientRequestSchedulerGroup
{
}

/// <summary>A request that can be scheduled and cancelled (port of freenet.client.async.ClientGetState).</summary>
public interface IClientGetState
{
    /// <exception cref="KeyListenerConstructionException"/>
    void Schedule(ClientContext context);

    void Cancel(ClientContext context);

    /// <summary>A token for the state, which is not stored.</summary>
    long GetToken();

    /// <exception cref="FetchException"/>
    void OnResume(ClientContext context);

    void OnShutdown(ClientContext context);
}

/// <summary>An insert state (port of freenet.client.async.ClientPutState).</summary>
public interface IClientPutState
{
    BaseClientPutter GetParent();

    void Cancel(ClientContext context);

    /// <exception cref="InsertException"/>
    void Schedule(ClientContext context);

    object? GetToken();

    /// <exception cref="InsertException"/>
    /// <exception cref="ResumeFailedException"/>
    void OnResume(ClientContext context);

    void OnShutdown(ClientContext context);
}

/// <summary>Callback from a ClientGetState to its parent (port of freenet.client.async.GetCompletionCallback).</summary>
public interface IGetCompletionCallback
{
    void OnSuccess(IStreamGenerator streamGenerator, ClientMetadata clientMetadata, IReadOnlyList<ICompressor>? decompressors, IClientGetState state, ClientContext context);

    void OnFailure(FetchException e, IClientGetState? state, ClientContext context);

    /// <summary>Called when the ClientGetState knows that it knows about all the blocks it will need to fetch.</summary>
    void OnBlockSetFinished(IClientGetState state, ClientContext context);

    void OnTransition(IClientGetState oldState, IClientGetState newState, ClientContext context);

    void OnExpectedSize(long size, ClientContext context);

    /// <exception cref="FetchException"/>
    void OnExpectedMIME(ClientMetadata metadata, ClientContext context);

    void OnFinalizedMetadata();

    void OnExpectedTopSize(long size, long compressed, int blocksReq, int blocksTotal, ClientContext context);

    void OnSplitfileCompatibilityMode(CompatibilityMode min, CompatibilityMode max, byte[]? customSplitfileKey, bool compressed, bool bottomLayer, bool definitiveAnyway, ClientContext context);

    void OnHashes(HashResult[] hashes, ClientContext context);
}

/// <summary>A GetCompletionCallback that can take a completed file directly (port of freenet.client.async.FileGetCompletionCallback).</summary>
public interface IFileGetCompletionCallback : IGetCompletionCallback
{
    /// <summary>If non-null, the final destination file.</summary>
    FileInfo? GetCompletionFile();

    /// <summary>Called when the download has completed directly to a file.</summary>
    void OnSuccess(FileInfo tempFile, long length, ClientMetadata metadata, IClientGetState state, ClientContext context);
}

/// <summary>Callback from a ClientPutState to its parent (port of freenet.client.async.PutCompletionCallback).</summary>
public interface IPutCompletionCallback
{
    void OnSuccess(IClientPutState state, ClientContext context);

    void OnFailure(InsertException e, IClientPutState state, ClientContext context);

    void OnEncode(BaseClientKey usk, IClientPutState state, ClientContext context);

    void OnTransition(IClientPutState oldState, IClientPutState newState, ClientContext context);

    /// <summary>Only called if explicitly asked for, in which case, generally the metadata won't be inserted.</summary>
    void OnMetadata(Metadata m, IClientPutState state, ClientContext context);

    /// <summary>Called by a ClientPutState with metadata in a bucket.</summary>
    void OnMetadata(IBucket meta, IClientPutState state, ClientContext context);

    /// <summary>Called when enough data has been inserted that the file can be retrieved.</summary>
    void OnFetchable(IClientPutState state);

    /// <summary>Called when the ClientPutState knows that it knows about all the blocks it will need to put.</summary>
    void OnBlockSetFinished(IClientPutState state, ClientContext context);

    /// <exception cref="InsertException"/>
    /// <exception cref="ResumeFailedException"/>
    void OnResume(ClientContext context);
}

/// <summary>Base callback for clients of the high-level request API (port of freenet.client.async.ClientBaseCallback).</summary>
public interface IClientBaseCallback
{
    /// <summary>Called when the request is restarted after a reboot.</summary>
    /// <exception cref="ResumeFailedException"/>
    void OnResume(ClientContext context);

    /// <summary>Get the RequestClient context object used to indicate which requests are related.</summary>
    IRequestClient GetRequestClient();
}

/// <summary>A client process which inserts data (port of freenet.client.async.ClientPutCallback).</summary>
public interface IClientPutCallback : IClientBaseCallback
{
    void OnGeneratedURI(FreenetURI uri, BaseClientPutter state);

    void OnGeneratedMetadata(IBucket metadata, BaseClientPutter state);

    void OnFetchable(BaseClientPutter state);

    void OnSuccess(BaseClientPutter state);

    void OnFailure(InsertException e, BaseClientPutter state);
}

/// <summary>A callback that can save details to client.dat (port of freenet.client.async.PersistentClientCallback).</summary>
public interface IPersistentClientCallback : IClientBaseCallback
{
    /// <summary>Write enough information to restart the request.</summary>
    void GetClientDetail(DataOutputStream dos, ChecksumChecker checker);
}

/// <summary>Told when a request enters or leaves cooldown (port of freenet.client.async.WantsCooldownCallback).</summary>
public interface IWantsCooldownCallback
{
    void EnterCooldown(IClientGetState state, long wakeupTime, ClientContext context);

    void ClearCooldown(IClientGetState state);
}

/// <summary>Snoops metadata as it is fetched (port of freenet.client.async.SnoopMetadata).</summary>
public interface ISnoopMetadata
{
    /// <returns>True to stop the request.</returns>
    bool SnoopMetadata(Metadata meta, ClientContext context);
}

/// <summary>Snoops buckets as they are fetched (port of freenet.client.async.SnoopBucket).</summary>
public interface ISnoopBucket
{
    /// <returns>True to stop the request.</returns>
    bool SnoopBucket(IBucket data, bool isMetadata, ClientContext context);
}

/// <summary>Dumps metadata to stderr (port of freenet.client.async.DumperSnoopMetadata).</summary>
public class DumperSnoopMetadata : ISnoopMetadata
{
    public bool SnoopMetadata(Metadata meta, ClientContext context)
    {
        Console.Error.Write(meta.Dump());
        return false;
    }
}

/// <summary>Queues blocks to be reinserted (port of freenet.client.async.HealingQueue).</summary>
public interface IHealingQueue
{
    void Queue(IBucket data, byte[] cryptoKey, byte cryptoAlgorithm, ClientContext context);
}

/// <summary>A cache of completed downloads (port of freenet.client.async.DownloadCache).</summary>
public interface IDownloadCache
{
    CacheFetchResult? LookupInstant(FreenetURI key, bool noFilter, bool mustCopy, IBucket? preferred);

    CacheFetchResult? Lookup(FreenetURI key, bool noFilter, ClientContext context, bool mustCopy, IBucket? preferred);
}

/// <summary>A fetch result from the download cache (port of freenet.client.async.CacheFetchResult).</summary>
public class CacheFetchResult : FetchResult
{
    public readonly bool alreadyFiltered;

    public CacheFetchResult(ClientMetadata dm, IBucket fetched, bool alreadyFiltered) : base(dm, fetched) => this.alreadyFiltered = alreadyFiltered;
}

/// <summary>The result of compressing the data for an insert (port of freenet.client.async.CompressionOutput).</summary>
internal sealed class CompressionOutput(IRandomAccessBucket bestCompressedData, COMPRESSOR_TYPE? bestCodec, HashResult[]? hashes)
{
    internal readonly IRandomAccessBucket data = bestCompressedData;
    internal readonly COMPRESSOR_TYPE? bestCodec = bestCodec;
    internal readonly HashResult[]? hashes = hashes;
}

public class NoValidBlocksException : Exception
{
}

/// <summary>Callback for USK editions (port of freenet.client.async.USKCallback).</summary>
public interface IUSKCallback
{
    /// <summary>Found the latest edition.</summary>
    void OnFoundEdition(long l, USK key, ClientContext context, bool metadata, short codec, byte[]? data, bool newKnownGood, bool newSlotToo);

    /// <summary>Priority at which the polling should run normally.</summary>
    short GetPollingPriorityNormal();

    /// <summary>Priority at which the polling should run when starting, or immediately after making some progress.</summary>
    short GetPollingPriorityProgress();
}

/// <summary>Port of freenet.client.async.USKProgressCallback.</summary>
public interface IUSKProgressCallback : IUSKCallback
{
    /// <summary>Called when the USK fetcher sends requests to the network.</summary>
    void OnSendingToNetwork(ClientContext context);

    /// <summary>Called when a round of checking has finished.</summary>
    void OnRoundFinished(ClientContext context);
}

/// <summary>Callback for a USK fetch (port of freenet.client.async.USKFetcherCallback).</summary>
public interface IUSKFetcherCallback : IUSKCallback
{
    /// <summary>Failed to find any edition at all (later than or equal to the specified hint).</summary>
    void OnFailure(ClientContext context);

    void OnCancelled(ClientContext context);
}

/// <summary>Callback for a USKRetriever (port of freenet.client.async.USKRetrieverCallback).</summary>
public interface IUSKRetrieverCallback
{
    /// <summary>Called when a new edition is found and downloaded.</summary>
    void OnFound(USK origUSK, long edition, FetchResult data);

    short GetPollingPriorityNormal();

    short GetPollingPriorityProgress();
}

/// <summary>Callback for a USKChecker (port of freenet.client.async.USKCheckerCallback).</summary>
internal interface IUSKCheckerCallback
{
    /// <summary>Data Not Found.</summary>
    void OnDNF(ClientContext context);

    /// <summary>Successfully found the latest version of the key.</summary>
    void OnSuccess(ClientSSKBlock block, ClientContext context);

    /// <summary>Error committed by author e.g. requested resource is a collision.</summary>
    void OnFatalAuthorError(ClientContext context);

    /// <summary>Network on our node or on nodes we have been talking to.</summary>
    void OnNetworkError(ClientContext context);

    /// <summary>Request cancelled.</summary>
    void OnCancelled(ClientContext context);

    /// <summary>Get the priority for a USKChecker.</summary>
    short GetPriority();

    /// <summary>Called when we enter a finite cooldown.</summary>
    void OnEnterFiniteCooldown(ClientContext context);
}

/// <summary>
/// A single block chosen to be sent by the request starter (port of freenet.client.async.ChosenBlock).
/// </summary>
public abstract class ChosenBlock
{
    /// <summary>The token indicating the key within the request to be fetched/inserted.</summary>
    public readonly ISendableRequestItem token;
    /// <summary>The key to be fetched, null if not a BaseSendableGet.</summary>
    public readonly Key? key;
    /// <summary>The client-layer key to be fetched, null if not a SendableGet.</summary>
    public readonly ClientKey? ckey;
    public readonly bool localRequestOnly;
    public readonly bool ignoreStore;
    public readonly bool canWriteClientCache;
    public readonly bool forkOnCacheable;
    public readonly bool realTimeFlag;
    private bool sendIsBlocking;

    protected ChosenBlock(ISendableRequestItem token, Key? key, ClientKey? ckey, bool localRequestOnly, bool ignoreStore, bool canWriteClientCache, bool forkOnCacheable, bool realTimeFlag, IRequestScheduler? sched)
    {
        this.token = token ?? throw new ArgumentNullException(nameof(token));
        this.key = key;
        this.ckey = ckey;
        this.localRequestOnly = localRequestOnly;
        this.ignoreStore = ignoreStore;
        this.canWriteClientCache = canWriteClientCache;
        this.forkOnCacheable = forkOnCacheable;
        this.realTimeFlag = realTimeFlag;
    }

    public abstract bool IsPersistent();

    public abstract bool IsCancelled();

    public abstract void OnFailure(LowLevelPutException e, ClientContext context);

    public abstract void OnInsertSuccess(ClientKey key, ClientContext context);

    public abstract void OnFailure(LowLevelGetException e, ClientContext context);

    /// <summary>The actual data delivery goes through CRS.tripPendingKey(). This is just a notification for book-keeping purposes.</summary>
    public abstract void OnFetchSuccess(ClientContext context);

    public abstract short GetPriority();

    public bool Send(NodeClientCore core, IRequestScheduler sched)
    {
        ClientContext context = sched.GetContext();
        ISendableRequestSender sender = GetSender(context);
        sendIsBlocking = sender.SendIsBlocking();
        return sender.Send(core, sched, context, this);
    }

    public abstract ISendableRequestSender GetSender(ClientContext context);

    public void OnDumped() => token.Dump();

    public bool SendIsBlocking() => sendIsBlocking;
}

/// <summary>A ChosenBlock for a SendableRequest (port of freenet.client.async.ChosenBlockImpl).</summary>
public class ChosenBlockImpl : ChosenBlock
{
    public readonly SendableRequest request;
    public readonly IRequestScheduler sched;
    public readonly bool persistent;

    public ChosenBlockImpl(SendableRequest req, ISendableRequestItem token, Key? key, ClientKey? ckey, bool localRequestOnly, bool ignoreStore, bool canWriteClientCache, bool forkOnCacheable, bool realTimeFlag, IRequestScheduler sched, bool persistent)
        : base(token, key, ckey, localRequestOnly, ignoreStore, canWriteClientCache, forkOnCacheable, realTimeFlag, sched)
    {
        request = req;
        this.sched = sched;
        this.persistent = persistent;
    }

    public override bool IsCancelled() => request.IsCancelled();

    public override bool IsPersistent() => persistent;

    public override void OnFailure(LowLevelPutException e, ClientContext context) =>
        context.GetJobRunner(persistent).QueueNormalOrDrop(new PersistentJob(ctx =>
        {
            try
            {
                ((SendableInsert)request).OnFailure(e, token, ctx);
            }
            finally
            {
                sched.RemoveRunningInsert((SendableInsert)request, token.GetKey());
            }
            sched.WakeStarter();
            return false;
        }));

    public override void OnInsertSuccess(ClientKey key, ClientContext context) =>
        context.GetJobRunner(persistent).QueueNormalOrDrop(new PersistentJob(ctx =>
        {
            try
            {
                ((SendableInsert)request).OnSuccess(token, key, ctx);
            }
            finally
            {
                sched.RemoveRunningInsert((SendableInsert)request, token.GetKey());
            }
            sched.WakeStarter();
            return false;
        }));

    public override void OnFailure(LowLevelGetException e, ClientContext context) =>
        context.GetJobRunner(persistent).QueueNormalOrDrop(new PersistentJob(ctx =>
        {
            try
            {
                ((SendableGet)request).OnFailure(e, token, ctx);
            }
            finally
            {
                sched.RemoveFetchingKey(key!);
            }
            sched.WakeStarter();
            return false;
        }));

    public override void OnFetchSuccess(ClientContext context) =>
        context.GetJobRunner(persistent).QueueNormalOrDrop(new PersistentJob(_ =>
        {
            try
            {
                sched.Succeeded((SendableGet)request, false);
            }
            finally
            {
                sched.RemoveFetchingKey(key!);
            }
            sched.WakeStarter();
            return false;
        }));

    public override short GetPriority() => request.GetPriorityClass();

    public override ISendableRequestSender GetSender(ClientContext context) => request.GetSender(context);
}

/// <summary>
/// A high level request or insert. This may result in any number of low-level requests being
/// sent (port of freenet.client.async.ClientRequester).
/// </summary>
public abstract class ClientRequester : IClientRequestSchedulerGroup
{
    public abstract void OnTransition(IClientGetState oldState, IClientGetState newState, ClientContext context);

    protected internal short priorityClass;
    protected internal readonly bool realTimeFlag;
    protected internal bool cancelled;
    protected IRequestClient client = null!;

    public short GetPriorityClass() => priorityClass;

    /// <summary>For serialization.</summary>
    protected ClientRequester()
    {
        realTimeFlag = false;
        creationTime = 0;
        hashCode = 0;
    }

    protected ClientRequester(short priorityClass, IRequestClient requestClient)
    {
        this.priorityClass = priorityClass;
        client = requestClient ?? throw new ArgumentNullException(nameof(requestClient));
        realTimeFlag = client.RealTimeFlag();
        hashCode = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
        if (!Persistent())
            lock (allRequesters) allRequesters.Add(this, dumbValue);
        creationTime = Compat.Java.CurrentTimeMillis();
    }

    protected bool Cancel()
    {
        lock (this)
        {
            bool ret = cancelled;
            cancelled = true;
            return ret;
        }
    }

    public abstract void Cancel(ClientContext context);

    public bool IsCancelled() => cancelled;

    public abstract FreenetURI GetURI();

    public abstract bool IsFinished();

    private readonly int hashCode;

    public override int GetHashCode() => hashCode;

    /// <summary>Total number of blocks this request has tried to fetch/put.</summary>
    protected internal int totalBlocks;
    /// <summary>Number of blocks we have successfully completed a fetch/put for.</summary>
    protected internal int successfulBlocks;
    /// <summary>Time of last successful progress.</summary>
    protected DateTime latestSuccess = DateTime.Now;
    /// <summary>Number of blocks which have failed.</summary>
    protected internal int failedBlocks;
    /// <summary>Number of blocks which have failed fatally.</summary>
    protected internal int fatallyFailedBlocks;
    /// <summary>Time of last failure.</summary>
    protected DateTime? latestFailure;
    /// <summary>Minimum number of blocks required to succeed for success.</summary>
    protected internal int minSuccessBlocks;
    /// <summary>Has totalBlocks stopped growing?</summary>
    protected internal bool blockSetFinalized;
    /// <summary>Has at least one block been scheduled to be sent to the network?</summary>
    protected internal bool sentToNetwork;

    public int GetTotalBlocks() => totalBlocks;

    public DateTime GetLatestSuccess() => latestSuccess;

    public DateTime? GetLatestFailure() => latestFailure;

    protected void ResetBlocks()
    {
        lock (this)
        {
            totalBlocks = 0;
            successfulBlocks = 0;
            latestSuccess = DateTime.Now;
            failedBlocks = 0;
            fatallyFailedBlocks = 0;
            latestFailure = null;
            minSuccessBlocks = 0;
            blockSetFinalized = false;
            sentToNetwork = false;
        }
    }

    public void BlockSetFinalized(ClientContext context)
    {
        lock (this)
        {
            if (blockSetFinalized) return;
            blockSetFinalized = true;
        }
        NotifyClients(context);
    }

    public void AddBlock()
    {
        bool wasFinalized;
        lock (this)
        {
            totalBlocks++;
            wasFinalized = blockSetFinalized;
        }
        if (wasFinalized) Logger.Error(this, "addBlock() but set finalized! on " + this);
    }

    public void AddBlocks(int num)
    {
        bool wasFinalized;
        lock (this)
        {
            totalBlocks += num;
            wasFinalized = blockSetFinalized;
        }
        if (wasFinalized) Logger.Error(this, "addBlocks() but set finalized! on " + this);
    }

    public void CompletedBlock(bool dontNotify, ClientContext context)
    {
        lock (this)
        {
            if (cancelled) return;
            successfulBlocks++;
            latestSuccess = DateTime.Now;
        }
        if (dontNotify) return;
        NotifyClients(context);
    }

    public void FailedBlock(bool dontNotify, ClientContext context)
    {
        lock (this)
        {
            failedBlocks++;
            latestFailure = DateTime.Now;
        }
        if (!dontNotify) NotifyClients(context);
    }

    public void FailedBlock(ClientContext context) => FailedBlock(false, context);

    public void FatallyFailedBlock(ClientContext context)
    {
        lock (this)
        {
            fatallyFailedBlocks++;
            latestFailure = DateTime.Now;
        }
        NotifyClients(context);
    }

    public void AddMustSucceedBlocks(int blocks)
    {
        lock (this)
        {
            totalBlocks += blocks;
            minSuccessBlocks += blocks;
        }
    }

    public void AddRedundantBlocksInsert(int blocks)
    {
        lock (this)
        {
            totalBlocks += blocks;
            minSuccessBlocks += blocks;
        }
    }

    public void NotifyClients(ClientContext context) =>
        context.GetJobRunner(Persistent()).QueueNormalOrDrop(new PersistentJob(ctx =>
        {
            InnerNotifyClients(ctx);
            return false;
        }));

    protected abstract void InnerNotifyClients(ClientContext context);

    /// <summary>Called when we know that at least one block has been sent to the network.</summary>
    public void ToNetwork(ClientContext context)
    {
        lock (this)
        {
            if (sentToNetwork) return;
            sentToNetwork = true;
        }
        InnerToNetwork(context);
    }

    protected abstract void InnerToNetwork(ClientContext context);

    protected virtual void ClearCountersOnRestart()
    {
        blockSetFinalized = false;
        cancelled = false;
        failedBlocks = 0;
        fatallyFailedBlocks = 0;
        latestFailure = null;
        minSuccessBlocks = 0;
        sentToNetwork = false;
        successfulBlocks = 0;
        latestSuccess = DateTime.Now;
        totalBlocks = 0;
    }

    public IRequestClient GetClient() => client;

    public void SetPriorityClass(short newPriorityClass, ClientContext ctx)
    {
        short oldPrio;
        lock (this)
        {
            oldPrio = priorityClass;
            priorityClass = newPriorityClass;
        }
        ctx.GetChkFetchScheduler(realTimeFlag).ReregisterAll(this, oldPrio);
        ctx.GetChkInsertScheduler(realTimeFlag).ReregisterAll(this, oldPrio);
        ctx.GetSskFetchScheduler(realTimeFlag).ReregisterAll(this, oldPrio);
        ctx.GetSskInsertScheduler(realTimeFlag).ReregisterAll(this, oldPrio);
    }

    public bool RealTimeFlag() => realTimeFlag;

    /// <summary>Is this request persistent? MUST NOT CHANGE.</summary>
    public bool Persistent() => client.Persistent();

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ClientRequester, object> allRequesters = new();
    private static readonly object dumbValue = new();
    public readonly long creationTime;

    /// <summary>All transient requesters still alive (for debugging).</summary>
    public static ClientRequester[] GetAll()
    {
        lock (allRequesters) return allRequesters.Select(kv => kv.Key).ToArray();
    }

    /// <summary>Get the information needed to restart the request after a restart.</summary>
    public virtual byte[] GetClientDetail(ChecksumChecker checker) => [];

    protected static byte[] GetClientDetail(IPersistentClientCallback callback, ChecksumChecker checker)
    {
        var baos = new MemoryStream();
        var dos = new DataOutputStream(baos);
        callback.GetClientDetail(dos, checker);
        dos.Flush();
        return baos.ToArray();
    }

    private bool resumed;

    /// <summary>Called after restarting.</summary>
    /// <exception cref="ResumeFailedException"/>
    public void OnResume(ClientContext context)
    {
        lock (this)
        {
            if (resumed) return;
            resumed = true;
        }
        InnerOnResume(context);
    }

    /// <exception cref="ResumeFailedException"/>
    protected virtual void InnerOnResume(ClientContext context)
    {
        IClientBaseCallback cb = GetCallback();
        client = cb.GetRequestClient();
        System.Diagnostics.Debug.Assert(client.Persistent());
        if (sentToNetwork) InnerToNetwork(context);
    }

    protected abstract IClientBaseCallback GetCallback();

    /// <summary>Called just before the final write when shutting down the node.</summary>
    public virtual void OnShutdown(ClientContext context)
    {
    }

    /// <summary>Is this state the current state of the request?</summary>
    public virtual bool IsCurrentState(IClientGetState state) => false;

    /// <summary>Grouping object for this request, for scheduling purposes.</summary>
    public virtual IClientRequestSchedulerGroup GetSchedulerGroup() => this;
}

/// <summary>Port of freenet.client.async.BaseClientGetter.</summary>
public abstract class BaseClientGetter : ClientRequester, IGetCompletionCallback
{
    protected BaseClientGetter(short priorityClass, IRequestClient requestClient) : base(priorityClass, requestClient) { }

    protected BaseClientGetter() { }

    public abstract void OnSuccess(IStreamGenerator streamGenerator, ClientMetadata clientMetadata, IReadOnlyList<ICompressor>? decompressors, IClientGetState state, ClientContext context);
    public abstract void OnFailure(FetchException e, IClientGetState? state, ClientContext context);
    public abstract void OnBlockSetFinished(IClientGetState state, ClientContext context);
    public abstract void OnExpectedSize(long size, ClientContext context);
    public abstract void OnExpectedMIME(ClientMetadata metadata, ClientContext context);
    public abstract void OnFinalizedMetadata();
    public abstract void OnExpectedTopSize(long size, long compressed, int blocksReq, int blocksTotal, ClientContext context);
    public abstract void OnSplitfileCompatibilityMode(CompatibilityMode min, CompatibilityMode max, byte[]? customSplitfileKey, bool compressed, bool bottomLayer, bool definitiveAnyway, ClientContext context);
    public abstract void OnHashes(HashResult[] hashes, ClientContext context);
}

/// <summary>Port of freenet.client.async.BaseClientPutter.</summary>
public abstract class BaseClientPutter : ClientRequester
{
    protected BaseClientPutter() { }

    protected BaseClientPutter(short priorityClass, IRequestClient requestClient) : base(priorityClass, requestClient) { }

    /// <summary>Dump debugging info.</summary>
    public virtual void Dump()
    {
    }

    public abstract void OnTransition(IClientPutState from, IClientPutState to, ClientContext context);

    public abstract int GetMinSuccessFetchBlocks();
}

/// <summary>Port of freenet.client.async.ManifestPutter.</summary>
public abstract class ManifestPutter : BaseClientPutter
{
    protected ManifestPutter() { }

    protected ManifestPutter(short priorityClass, IRequestClient requestClient) : base(priorityClass, requestClient) { }

    public abstract int CountFiles();

    public abstract long TotalSize();

    /// <exception cref="InsertException"/>
    public abstract void Start(ClientContext context);

    public virtual byte[]? GetSplitfileCryptoKey() => null;
}
