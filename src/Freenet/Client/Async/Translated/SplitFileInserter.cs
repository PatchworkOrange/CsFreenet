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
using ARCHIVE_TYPE = Freenet.Client.ArchiveManager.ARCHIVE_TYPE;
using InsertExceptionMode = Freenet.Client.InsertException.InsertExceptionMode;
using MissingKeyException = Freenet.Client.Async.SplitFileInserterSegmentStorage.MissingKeyException;
using COMPRESSOR_TYPE = Freenet.Support.Compress.ICompressor.COMPRESSOR_TYPE;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Client.Async;

/** Top level class for a splitfile insert. Note that Storage is not persistent, it will be 
 * recreated here on resume, like in splitfile fetches. The actual status is stored in a RAF.
 * @author toad
 */
public class SplitFileInserter : IClientPutState, ISplitFileInserterStorageCallback {
    
    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(SplitFileInserter));
    private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(SplitFileInserter));

    /** Is the insert persistent? */
    internal bool persistent;
    /** Parent ClientPutter etc */
    internal BaseClientPutter parent;
    /** Callback to send Metadata, completion status etc to */
    private readonly IPutCompletionCallback cb;
    /** The file to be inserted */
    private readonly ILockableRandomAccessBuffer originalData;
    /** Whether to free the data when the insert completes/fails. E.g. this is true if the data is
     * the result of compression. */
    private readonly bool freeData;
    /** The RAF that stores check blocks and status info, used and created by storage. */
    private readonly ILockableRandomAccessBuffer raf;
    /** Stores the state of the insert and does most of the work. 
     * Created in onResume() or in the constructor, so must be volatile. */
    private volatile SplitFileInserterStorage storage;
    /** Actually does the insert.
     * Created in onResume() or in the constructor, so must be volatile. */
    private volatile SplitFileInserterSender sender;
    /** Used any time a callback from storage needs us to do something higher level */
    private ClientContext context;
    /** Is the insert real-time? */
    internal bool realTime;
    /** Token to be kept with the insert */
    private readonly object token;
    /** Insert settings */
    internal InsertContext ctx;
    private bool resumed;
    
    internal SplitFileInserter(bool persistent, BaseClientPutter parent, IPutCompletionCallback cb,
            ILockableRandomAccessBuffer originalData, bool freeData, InsertContext ctx, 
            ClientContext context, long decompressedLength, COMPRESSOR_TYPE compressionCodec, 
            ClientMetadata meta, bool isMetadata, ARCHIVE_TYPE archiveType, 
            byte splitfileCryptoAlgorithm, byte[] splitfileCryptoKey, byte[] hashThisLayerOnly, 
            HashResult[] hashes, bool topDontCompress, int topRequiredBlocks, 
            int topTotalBlocks, long origDataSize, long origCompressedDataSize, bool realTime, 
            object token) {
        this.persistent = persistent;
        this.parent = parent;
        this.cb = cb;
        this.originalData = originalData;
        this.context = context;
        this.freeData = freeData;
        try {
            storage = new SplitFileInserterStorage(originalData, decompressedLength, this, 
                    compressionCodec, meta, isMetadata, archiveType, 
                    context.GetRandomAccessBufferFactory(persistent), persistent, 
                    ctx, splitfileCryptoAlgorithm, splitfileCryptoKey, hashThisLayerOnly, hashes,
                    context.tempBucketFactory /* only used for temporaries within constructor */,
                    new CRCChecksumChecker(), context.fastWeakRandom, context.memoryLimitedJobRunner,
                    context.GetJobRunner(persistent), context.ticker, 
                    context.GetChkInsertScheduler(realTime).FetchingKeys(), topDontCompress, 
                    topRequiredBlocks, topTotalBlocks, origDataSize, origCompressedDataSize);
            int mustSucceed = storage.topRequiredBlocks - topRequiredBlocks;
            parent.AddMustSucceedBlocks(mustSucceed);
            parent.AddRedundantBlocksInsert(storage.topTotalBlocks - topTotalBlocks - mustSucceed);
            parent.NotifyClients(context);
        } catch (IOException e) {
            throw new InsertException(InsertExceptionMode.BUCKET_ERROR, e, null);
        }
        this.raf = storage.GetRAF();
        this.sender = new SplitFileInserterSender(this, storage);
        this.realTime = realTime;
        this.token = token;
        this.ctx = ctx;
    }

    public virtual BaseClientPutter GetParent() {
        return parent;
    }

    public virtual void Cancel(ClientContext context) {
        storage.Fail(new InsertException(InsertExceptionMode.CANCELLED));
    }

    public virtual void Schedule(ClientContext context) {
        cb.OnBlockSetFinished(this, context);
        storage.Start();
        if(!ctx.getCHKOnly) {
            sender.ClearWakeupTime(context);
            sender.Schedule(context);
        }
    }

    public virtual object GetToken() {
        return token;
    }

    public virtual void OnResume(ClientContext context) {
        // Assert(persistent);
        lock (this) {
            if(resumed) return;
            resumed = true;
        }
        this.context = context;
        try {
            raf.OnResume(context);
            originalData.OnResume(context);
            this.storage = new SplitFileInserterStorage(raf, originalData, this, context.fastWeakRandom, 
                    context.memoryLimitedJobRunner, context.GetJobRunner(true), context.ticker,
                    context.GetChkInsertScheduler(realTime).FetchingKeys(), context.persistentFG, 
                    context.persistentFileTracker, context.GetPersistentMasterSecret());
            storage.OnResume(context);
            this.sender = new SplitFileInserterSender(this, storage);
            Schedule(context);
        } catch (IOException e) {
            Logger.Error(this, "Resume failed: "+e, e);
            raf.Close();
            raf.Free();
            originalData.Close();
            if(freeData)
                originalData.Free();
            throw new InsertException(InsertExceptionMode.BUCKET_ERROR, e, null);
        } catch (StorageFormatException e) {
            Logger.Error(this, "Resume failed: "+e, e);
            raf.Close();
            raf.Free();
            originalData.Close();
            if(freeData)
                originalData.Free();
            throw new InsertException(InsertExceptionMode.BUCKET_ERROR, e, null);
        } catch (ChecksumFailedException e) {
            Logger.Error(this, "Resume failed: "+e, e);
            raf.Close();
            raf.Free();
            originalData.Close();
            if(freeData)
                originalData.Free();
            throw new InsertException(InsertExceptionMode.BUCKET_ERROR, e, null);
        }
    }

    public virtual void OnFinishedEncode() {
        // Ignore.
    }

    public virtual void EncodingProgress() {
        // We've encoded a segment. Start inserting the blocks we have immediately.
        if (ctx.getCHKOnly) {
            // We are not inserting any blocks. Wait for onHasKeys().
            return;
        }
        try {
            // Reschedule to insert the new check blocks.
            Schedule(context);
        } catch (InsertException e) {
            storage.Fail(e);
        }
    }

    public virtual void OnHasKeys() {
        if(ctx.earlyEncode || ctx.getCHKOnly) {
            context.GetJobRunner(persistent).QueueNormalOrDrop(new PersistentJob(context => {
                    try {
                        Metadata metadata = storage.EncodeMetadata();
                        ReportMetadata(metadata);
                        if(ctx.getCHKOnly)
                            OnSucceeded(metadata);
                    } catch (IOException e) {
                        storage.Fail(new InsertException(InsertExceptionMode.BUCKET_ERROR, e, null));
                    } catch (MissingKeyException e) {
                        storage.Fail(new InsertException(InsertExceptionMode.BUCKET_ERROR, "Lost one or more keys", e, null));
                    }
                    return false;
                }));
        }
    }

    public virtual void OnSucceeded(Metadata metadata) {
        context.GetJobRunner(persistent).QueueNormalOrDrop(new PersistentJob(context => {
                if(logMINOR) Logger.Minor(this, "Succeeding on "+this);
                UnregisterSender();
                if(!(ctx.earlyEncode || ctx.getCHKOnly)) {
                    ReportMetadata(metadata);
                }
                cb.OnSuccess(this, context);
                raf.Close();
                raf.Free();
                originalData.Close();
                if(freeData)
                    originalData.Free();
                return true;
            }));
    }

    protected internal virtual void UnregisterSender() {
        sender.Unregister(context, parent.GetPriorityClass());
    }

    protected internal virtual void ReportMetadata(Metadata metadata) {
        // Splitfile insert is always reportMetadataOnly, i.e. it always passes the metadata back 
        // to the parent SingleFileInserter, which will write it to a Bucket and probably insert it.
        cb.OnMetadata(metadata, this, context);
    }

    public virtual void OnFailed(InsertException e) {
        context.GetJobRunner(persistent).QueueNormalOrDrop(new PersistentJob(context => {
                UnregisterSender();
                raf.Close();
                raf.Free();
                originalData.Close();
                if(freeData)
                    originalData.Free();
                cb.OnFailure(e, this, context);
                return true;
            }));
    }

    public virtual long GetLength() {
        return storage.dataLength;
    }

    public virtual void OnInsertedBlock() {
        parent.CompletedBlock(false, context);
    }
    
    public virtual void OnShutdown(ClientContext context) {
        storage.OnShutdown(context);
    }

    public virtual void ClearCooldown() {
        sender.ClearWakeupTime(context);
    }

    public virtual short GetPriorityClass() {
        return parent.GetPriorityClass();
    }

}
