using Freenet.Keys;
using Freenet.Node;
using Freenet.Client;
using Freenet.Client.Events;
using Freenet.Client.Filter;
using Freenet.Support.Api;
using Freenet.Support.Compress;
using Freenet.Store;
using Freenet.Crypt;
using Freenet.Client.Async;
using FetchExceptionMode = Freenet.Client.FetchException.FetchExceptionMode;
using CompatibilityMode = Freenet.Client.InsertContext.CompatibilityMode;
using COMPRESSOR_TYPE = Freenet.Support.Compress.ICompressor.COMPRESSOR_TYPE;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Client.Async;

/** Splitfile fetcher based on keeping as much state as possible, and in particular the downloaded blocks,
 * in a single file.
 * 
 * The main goals here are:
 * 1) Minimising disk seeks. E.g. in the older versions we abstracted out block storage, this 
 * caused a lot of unnecessary seeking and copying. It's better to keep the downloaded data close 
 * together on disk. 
 * 2) Robustness. This should be robust even against moderate levels of on-disk data corruption. 
 * And it's separate for each splitfile. And it has fixed disk usage, until it completes. Some of 
 * this robustness violates layering e.g. checking blocks against the CHKs they are supposed to 
 * represent. This actually simplifies matters e.g. when decoding a segment, and allows us to not 
 * only recover from almost any error (at least in the parts that change, which are most likely to 
 * be corrupted), but also to do so efficiently.
 * 
 * The SplitFileFetcher*Storage classes manage storing the data and FEC decoding. This class deals 
 * with everything else: The interface to the rest of the client layer, selection of keys to fetch, 
 * listening for blocks, etc.
 * 
 * PERSISTENCE ROADMAP:
 * Now: Currently this class does not support persistence.
 * 
 * Near future goal: Support persistence within the database. Stay in memory, do not deactivate.
 * Store this class in the database but not its *Storage classes. Load the SplitFileFetcherStorage 
 * on loading Freenet, resuming existing downloads.
 * => Significant improvement in reliability and disk I/O. In principle we could resume downloads
 * separately from the database e.g. if it breaks. Too complicated in practice because of other
 * data structures.
 * - Require: Add "persistence", hashCode, force no deactivation, activate where necessary (when
 * dealing with other stuff). Fill in context and load storage when activated on startup.
 * 
 * Longer term goal: Implement similar code for inserts. Eliminate db4o and persist everything that
 * remains with simple checkpointed serialisation.
 * 
 * LOCKING: (this) should be taken last, because it is used by e.g. SplitFileFetcherGet.isCancelled().
 * 
 * @author toad
 */
public class SplitFileFetcher : IClientGetState, ISplitFileFetcherStorageCallback{
    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(SplitFileFetcher));


    /** Stores the progress of the download, including the actual data, in a separate file. 
     * Created in onResume() or in the constructor, so must be volatile. */
    private volatile SplitFileFetcherStorage storage;
    /** Kept here so we can resume from storage */
    private ILockableRandomAccessBuffer raf;
    internal ClientRequester parent;
    internal IGetCompletionCallback cb;
    /** If non-null, we will complete via truncation. */
    internal IFileGetCompletionCallback callbackCompleteViaTruncation;
    /** If non-null, this is the temporary file we have allocated for completion via truncation.
     * The download will be stored in this file until it is complete, at which point the storage
     * will truncate it and we will feed it to the callback. */
    internal FileInfo fileCompleteViaTruncation;
    internal bool realTimeFlag;
    internal FetchContext blockFetchContext;
    internal long token;
    /** Storage doesn't have a ClientContext so we need one here. */
    private ClientContext context;
    /** Does the actual requests. 
     * Created in onResume() or in the constructor, so must be volatile. */
    private volatile SplitFileFetcherGet getter;
    private bool failed;
    private bool succeeded;
    private readonly bool wantBinaryBlob;
    private readonly bool persistent;
    
    public SplitFileFetcher(Metadata metadata, IGetCompletionCallback rcb, ClientRequester parent,
            FetchContext fetchContext, bool realTimeFlag, IList<COMPRESSOR_TYPE> decompressors, 
            ClientMetadata clientMetadata, long token, bool topDontCompress, 
            short topCompatibilityMode, bool persistent, FreenetURI thisKey, bool isFinalFetch,
            ClientContext context) 
            {
        this.persistent = persistent;
        this.cb = rcb;
        this.parent = parent;
        this.realTimeFlag = realTimeFlag;
        this.token = token;
        this.context = context;
        if(parent is ClientGetter) {
            wantBinaryBlob = ((ClientGetter)parent).CollectingBinaryBlob();
        } else {
            wantBinaryBlob = false;
        }
        blockFetchContext = new FetchContext(fetchContext, FetchContext.SPLITFILE_DEFAULT_BLOCK_MASK, true, null);
        if(parent.IsCancelled())
            throw new FetchException(FetchExceptionMode.CANCELLED);
        
        try {
            // Completion via truncation.
            if(isFinalFetch && cb is IFileGetCompletionCallback && 
                    (decompressors == null || decompressors.JIsEmpty()) &&
                    !fetchContext.filterData) {
                IFileGetCompletionCallback fileCallback = ((IFileGetCompletionCallback)cb);
                FileInfo targetFile = fileCallback.GetCompletionFile();
                if(targetFile != null) {
                    callbackCompleteViaTruncation = fileCallback;
                    fileCompleteViaTruncation = new FileInfo(FileUtil.CreateTempFile(targetFile.Name, ".freenet-tmp", targetFile.DirectoryName!));
                    // Storage must actually create the RAF since it knows the length.
                } else {
                    callbackCompleteViaTruncation = null;
                    fileCompleteViaTruncation = null;
                }
            } else {
                callbackCompleteViaTruncation = null;
                fileCompleteViaTruncation = null;
            }
            // Construct the storage.
            ChecksumChecker checker = new CRCChecksumChecker();
            storage = new SplitFileFetcherStorage(metadata, this, decompressors, clientMetadata, 
                    topDontCompress, topCompatibilityMode, fetchContext, realTimeFlag, GetSalter(),
                    thisKey, parent.GetURI(), isFinalFetch, parent.GetClientDetail(checker), 
                    context.random, context.tempBucketFactory, 
                    persistent ? context.persistentRAFFactory : context.tempRAFFactory, 
                    persistent ? context.jobRunner : context.dummyJobRunner, 
                    context.ticker, context.memoryLimitedJobRunner, checker, persistent,
                    fileCompleteViaTruncation?.FullName, context.GetFileRandomAccessBufferFactory(persistent), 
                    context.GetChkFetchScheduler(realTimeFlag).FetchingKeys());
        } catch (InsufficientDiskSpaceException e) {
            throw new FetchException(FetchExceptionMode.NOT_ENOUGH_DISK_SPACE);
        } catch (IOException e) {
            Logger.Error(this, "Failed to start splitfile fetcher because of disk I/O error?: "+e, e);
            throw new FetchException(FetchExceptionMode.BUCKET_ERROR, e);
        }
        long eventualLength = Math.Max(storage.decompressedLength, metadata.UncompressedDataLength());
        cb.OnExpectedSize(eventualLength, context);
        if(metadata.UncompressedDataLength() > 0)
            cb.OnFinalizedMetadata();
        if(eventualLength > 0 && fetchContext.maxOutputLength > 0 && eventualLength > fetchContext.maxOutputLength)
            throw new FetchException(FetchExceptionMode.TOO_BIG, eventualLength, true, clientMetadata.GetMIMEType());
        getter = new SplitFileFetcherGet(this, storage);
        raf = storage.GetRAF();
        if(logMINOR)
            Logger.Minor(this, "Created "+(persistent?"persistent" : "transient")+" download for "+
                    thisKey+" on "+raf+" for "+this);
        lastNotifiedStoreFetch = Java.CurrentTimeMillis();
    }
    
    protected internal SplitFileFetcher() {
        // For serialization.
        parent = null;
        cb = null;
        realTimeFlag = false;
        blockFetchContext = null;
        token = 0;
        wantBinaryBlob = false;
        persistent = true;
        callbackCompleteViaTruncation = null;
        fileCompleteViaTruncation = null;
    }

    public virtual void Schedule(ClientContext context) {
        if(storage.Start(false))
            getter.Schedule(context, false);
    }
    
    /** Fail the whole splitfile request when we get an IOException on writing to or reading from 
     * the on-disk storage. Can be called asynchronously by SplitFileFetcher*Storage if an 
     * off-thread job (e.g. FEC decoding) breaks, or may be called when SplitFileFetcher*Storage
     * throws.
     * @param e The IOException, generated when accessing the on-disk storage.
     */
    public virtual void FailOnDiskError(IOException e) {
        Fail(new FetchException(FetchExceptionMode.BUCKET_ERROR));
    }
    
    /** Fail the whole splitfile request when we get unrecoverable data corruption, e.g. can't 
     * read the keys. FIXME ROBUSTNESS in some cases this could actually be recovered by 
     * restarting from the metadata or the original URI. */
    public virtual void FailOnDiskError(ChecksumFailedException e) {
        Fail(new FetchException(FetchExceptionMode.BUCKET_ERROR));
    }
    
    public virtual void Fail(FetchException e) {
        lock (this) {
            if(succeeded || failed) return;
            failed = true;
        }
        if(storage != null)
            context.GetChkFetchScheduler(realTimeFlag).RemovePendingKeys(storage.keyListener, true);
        if(getter != null)
            getter.Cancel(context);
        if(storage != null)
            storage.Cancel();
        cb.OnFailure(e, this, context);
    }

    public virtual void Cancel(ClientContext context) {
        Fail(new FetchException(FetchExceptionMode.CANCELLED));
    }

    public virtual long GetToken() {
        return token;
    }

    /** The splitfile download succeeded. Generate a stream and send it to the 
     * GetCompletionCallback. See bug #6063 for a better way that probably is too much complexity
     * for the benefit. */
    public virtual void OnSuccess() {
        bool fail = false;
        lock (this) {
            if(failed) {
                fail = true;
            } else {
                if(succeeded) {
                    Logger.Error(this, "Called onSuccess() twice on "+this, new Exception("debug"));
                    return;
                } else {
                    if(logMINOR) Logger.Minor(this, "onSuccess() on "+this, new Exception("debug"));
                }
                succeeded = true;
            }
        }
        if(fail) {
            storage.FinishedFetcher();
            return;
        }
        context.GetChkFetchScheduler(realTimeFlag).RemovePendingKeys(storage.keyListener, true);
        getter.Cancel(context);
        if(this.callbackCompleteViaTruncation != null) {
            long finalLength = storage.finalLength;
            this.callbackCompleteViaTruncation.OnSuccess(fileCompleteViaTruncation, 
                    finalLength, storage.clientMetadata, this, context);
            // Don't need to call storage.finishedFetcher().
        } else {
            cb.OnSuccess(storage.StreamGenerator(), storage.clientMetadata, storage.decompressors, 
                    this, context);
            storage.FinishedFetcher();
        }
    }
    
    public virtual void OnClosed() {
        // Don't need to do anything.
    }

    public virtual short GetPriorityClass() {
        return this.parent.GetPriorityClass();
    }

    public virtual void SetSplitfileBlocks(int requiredBlocks, int remainingBlocks) {
        parent.AddMustSucceedBlocks(requiredBlocks);
        parent.AddBlocks(remainingBlocks);
        parent.NotifyClients(context);
    }

    public virtual void OnSplitfileCompatibilityMode(CompatibilityMode min, CompatibilityMode max,
            byte[] customSplitfileKey, bool compressed, bool bottomLayer,
            bool definitiveAnyway) {
        cb.OnSplitfileCompatibilityMode(min, max, customSplitfileKey, compressed, bottomLayer, definitiveAnyway, context);
    }

    public virtual void QueueHeal(byte[] data, byte[] cryptoKey, byte cryptoAlgorithm) {
        try {
            IBucket dataBucket = BucketTools.MakeImmutableBucket(
                context.tempBucketFactory,
                data);
            context.healingQueue.Queue(dataBucket, cryptoKey, cryptoAlgorithm, context);
        } catch (IOException e) {
            // Nothing to be done, but need to log the error.
            Logger.Error(this, "I/O error, failed to queue healing block: "+e, e);
        }
    }

    public virtual bool LocalRequestOnly() {
        return blockFetchContext.localRequestOnly;
    }

    public virtual void ToNetwork() {
        parent.ToNetwork(context);
    }

    public virtual bool HasFinished() {
        return failed || succeeded;
    }
    
    /** Incremented whenever we fetch a block from the store */
    private int storeFetchCounter;
    /** Time when we last passed through a block fetch from the store */
    private long lastNotifiedStoreFetch;
    internal const int STORE_NOTIFY_BLOCKS = 100;
    internal const long STORE_NOTIFY_INTERVAL = 200;

    public virtual void OnFetchedBlock() {
        bool dontNotify = true;
        if(getter.HasQueued()) {
            dontNotify = false;
        } else {
            lock (this) {
                if(storeFetchCounter++ == STORE_NOTIFY_BLOCKS) {
                    storeFetchCounter = 0;
                    dontNotify = false;
                    lastNotifiedStoreFetch = Java.CurrentTimeMillis();
                } else {
                    long now = Java.CurrentTimeMillis();
                    if(now - lastNotifiedStoreFetch >= STORE_NOTIFY_INTERVAL) {
                        dontNotify = false;
                        lastNotifiedStoreFetch = now;
                    }
                }
            }
        }
        parent.CompletedBlock(dontNotify, context);
    }

    public virtual void OnFailedBlock() {
        parent.FailedBlock(context);
    }
    
    public virtual void OnResume(int succeededBlocks, int failedBlocks, ClientMetadata meta, long finalSize) {
        for(int i=0;i<succeededBlocks-1;i++)
            parent.CompletedBlock(true, context);
        if(succeededBlocks > 0)
            parent.CompletedBlock(false, context);
        for(int i=0;i<failedBlocks-1;i++)
            parent.FailedBlock(true, context);
        if(failedBlocks > 0)
            parent.FailedBlock(false, context);
        parent.BlockSetFinalized(context);
        try {
            cb.OnExpectedMIME(meta, context);
        } catch (FetchException e) {
            Fail(e);
            return;
        }
        cb.OnExpectedSize(finalSize, context);
    }

    public virtual void MaybeAddToBinaryBlob(ClientCHKBlock block) {
        if(parent is ClientGetter) {
            ((ClientGetter)parent).AddKeyToBinaryBlob(block, context);
        }
    }

    public virtual bool WantBinaryBlob() {
        return wantBinaryBlob;
    }

    public virtual BaseSendableGet GetSendableGet() {
        return getter;
    }

    public virtual void RestartedAfterDataCorruption() {
        if(HasFinished()) return;
        Logger.Error(this, "Restarting download "+this+" after data corruption");
        // We need to fetch more blocks. Some of them may even be in the datastore.
        getter.Unregister(context, GetPriorityClass());
        getter.Schedule(context, false);
        context.jobRunner.SetCheckpointASAP();
    }

    public virtual void ClearCooldown() {
        if(HasFinished()) return;
        getter.ClearWakeupTime(context);
    }

    public virtual void ReduceCooldown(long wakeupTime) {
        getter.ReduceWakeupTime(wakeupTime, context);
    }

    public virtual IHasKeyListener GetHasKeyListener() {
        return getter;
    }

    public virtual void OnResume(ClientContext context) {
        if(logMINOR) Logger.Minor(this, "Restarting SplitFileFetcher from storage...");
        bool resumed = parent is ClientGetter && ((ClientGetter)parent).ResumedFetcher();
        this.context = context;
        try {
            IKeySalter salter = GetSalter();
            raf.OnResume(context);
            this.storage = new SplitFileFetcherStorage(raf, realTimeFlag, this, blockFetchContext, 
                    context.random, context.jobRunner, 
                    context.GetChkFetchScheduler(realTimeFlag).FetchingKeys(), context.ticker, 
                    context.memoryLimitedJobRunner, new CRCChecksumChecker(), 
                    context.jobRunner.NewSalt(), salter, resumed, 
                    callbackCompleteViaTruncation != null);
        } catch (ResumeFailedException e) {
            raf.Free();
            Logger.Error(this, "Failed to resume storage file: "+e+" for "+raf, e);
            throw new FetchException(FetchExceptionMode.BUCKET_ERROR, e);
        } catch (IOException e) {
            raf.Free();
            Logger.Error(this, "Failed to resume due to I/O error: "+e+" raf = "+raf, e);
            throw new FetchException(FetchExceptionMode.BUCKET_ERROR, e);
        } catch (StorageFormatException e) {
            raf.Free();
            Logger.Error(this, "Failed to resume due to storage error: "+e+" raf = "+raf, e);
            throw new FetchException(FetchExceptionMode.INTERNAL_ERROR, "Resume failed: "+e, e);
        } catch (FetchException e) {
            raf.Free();
            throw e;
        }
        lock (this) {
            lastNotifiedStoreFetch = Java.CurrentTimeMillis();
        }
        getter = new SplitFileFetcherGet(this, storage);
        if (storage.Start(resumed)) {
            getter.Schedule(context, storage.HasCheckedStore());
        }
    }

    public virtual IKeySalter GetSalter() {
        return context.GetChkFetchScheduler(realTimeFlag).GetGlobalKeySalter(persistent);
    }

    public virtual bool WriteTrivialProgress(DataOutputStream dos) {
        bool done = false;
        lock (this) {
            done = failed || succeeded;
        }
        if(done) {
            dos.WriteBoolean(false);
            return false;
        }
        dos.WriteBoolean(true);
        if(callbackCompleteViaTruncation == null) {
            dos.WriteBoolean(false);
            raf.StoreTo(dos);
        } else {
            dos.WriteBoolean(true);
            dos.WriteUTF(fileCompleteViaTruncation.ToString());
            dos.WriteLong(raf.Size());
        }
        dos.WriteLong(token);
        return true;
    }
    
    public SplitFileFetcher(ClientGetter getter, DataInputStream dis, ClientContext context) 
    {
        Logger.Normal(this, "Resuming splitfile download for "+this);
        bool completeViaTruncation = dis.ReadBoolean();
        if(completeViaTruncation) {
            fileCompleteViaTruncation = new FileInfo(dis.ReadUTF());
            if(!fileCompleteViaTruncation.JExists())
                throw new ResumeFailedException("Storage file does not exist: "+fileCompleteViaTruncation);
            callbackCompleteViaTruncation = (IFileGetCompletionCallback) getter;
            long rafSize = dis.ReadLong();
            if(fileCompleteViaTruncation.Length != rafSize)
                throw new ResumeFailedException("Storage file is not of the correct length");
            // FIXME check against finalLength too, maybe we can finish straight away.
            this.raf = new PooledFileRandomAccessBuffer(fileCompleteViaTruncation.FullName, false, rafSize, null, -1, true);
        } else {
            this.raf = BucketTools.RestoreRAFFrom(dis, context.persistentFG, context.persistentFileTracker, context.GetPersistentMasterSecret());
            fileCompleteViaTruncation = null;
            callbackCompleteViaTruncation = null;
        }
        this.parent = getter;
        this.cb = getter;
        this.persistent = true;
        this.realTimeFlag = parent.RealTimeFlag();
        token = dis.ReadLong();
        this.blockFetchContext = getter.ctx;
        this.wantBinaryBlob = getter.CollectingBinaryBlob();
        // onResume() will do the rest.
        Logger.Normal(this, "Resumed splitfile download for "+this);
        lastNotifiedStoreFetch = Java.CurrentTimeMillis();
    }

    public virtual void OnShutdown(ClientContext context) {
        storage.OnShutdown(context);
    }

}
