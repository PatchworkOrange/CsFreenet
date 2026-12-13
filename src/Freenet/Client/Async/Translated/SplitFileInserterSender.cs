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
using BlockInsert = Freenet.Client.Async.SplitFileInserterSegmentStorage.BlockInsert;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Client.Async;

/**
 * Interface to the low level insertion code for inserting a splitfile.
 * 
 * PERSISTENCE: Not persisted, recreated on resume by SplitFileInserter.
 * @author toad
 */
// Not persisted.
public class SplitFileInserterSender : SendableInsert {
    
    internal SplitFileInserter parent;
    internal SplitFileInserterStorage storage;

    public SplitFileInserterSender(SplitFileInserter parent, SplitFileInserterStorage storage) : base(parent.persistent, parent.realTime) { this.sender = new MySendableRequestSender(this); // Persistence should be from parent so that e.g. callbacks get run on the right jobRunner.
        this.parent = parent;
        this.storage = storage;
    }

    public override void OnSuccess(ISendableRequestItem keyNum, ClientKey key, ClientContext context) {
        BlockInsert block = (BlockInsert) keyNum;
        block.segment.OnInsertedBlock(block.blockNumber, (ClientCHK) key);
    }

    public override void OnFailure(LowLevelPutException e, ISendableRequestItem keyNum, ClientContext context) {
        InsertException e1 = InsertException.ConstructFrom(e);
        if(keyNum == null) {
            storage.Fail(e1);
        } else {
            BlockInsert block = (BlockInsert) keyNum;
            block.segment.OnFailure(block.blockNumber, e1);
        }
    }

    public override bool CanWriteClientCache() {
        return parent.ctx.canWriteClientCache;
    }

    public override bool LocalRequestOnly() {
        return parent.ctx.localRequestOnly;
    }

    public override bool ForkOnCacheable() {
        return parent.ctx.forkOnCacheable;
    }

    public override void OnEncode(ISendableRequestItem token, ClientKey key, ClientContext context) {
        BlockInsert block = (BlockInsert) token;
        // Should already be set. This is a sanity check.
        try {
            if(storage.HasFinished()) return;
            block.segment.SetKey(block.blockNumber, (ClientCHK) key);
        } catch (IOException e) {
            if(storage.HasFinished()) return; // Race condition possible as this is a callback
            storage.FailOnDiskError(e);
        }
    }

    public override bool IsEmpty() {
        return IsCancelled();
    }

    protected override void InnerOnResume(ClientContext context) {
        throw new NotSupportedException(); // Not persisted.
    }

    public override short GetPriorityClass() {
        return parent.parent.GetPriorityClass();
    }

    public override ISendableRequestItem ChooseKey(IKeysFetchingLocally keys, ClientContext context) {
        return storage.ChooseBlock();
    }

    public override long CountAllKeys(ClientContext context) {
        return storage.CountAllKeys();
    }

    public override long CountSendableKeys(ClientContext context) {
        return storage.CountSendableKeys();
    }
    
    public class MySendableRequestSender : ISendableRequestSender {
	internal SplitFileInserterSender outer;
	internal MySendableRequestSender(SplitFileInserterSender outer) { this.outer = outer; }

        
        public virtual bool Send(NodeClientCore node, IRequestScheduler sched, ClientContext context,
                ChosenBlock request) {
            BlockInsert token = (BlockInsert) request.token;
            try {
                ClientCHKBlock clientBlock = token.segment.EncodeBlock(token.blockNumber);
                CHKBlock block = clientBlock.GetBlock();
                ClientCHK key = clientBlock.GetClientKey();
                context.GetJobRunner(request.IsPersistent()).QueueNormalOrDrop(new PersistentJob(context => {
                        outer.OnEncode(token, key, context);
                        return false;
                    }));
                if(request.localRequestOnly) {
                    try {
                        node.GetNode().Store(block, false, request.canWriteClientCache, true, false);
                    } catch (KeyCollisionException e) {
                        throw new LowLevelPutException(LowLevelPutException.COLLISION);
                    }
                } else {
                    node.RealPut(block, request.canWriteClientCache, request.forkOnCacheable, Freenet.Node.Node.PREFER_INSERT_DEFAULT, Freenet.Node.Node.IGNORE_LOW_BACKOFF_DEFAULT, request.realTimeFlag);
                }
                request.OnInsertSuccess(key, context);
                return true;
            } catch (LowLevelPutException e) {
                request.OnFailure(e, context);
                return true;
            } catch (IOException e) {
                context.GetJobRunner(request.IsPersistent()).QueueNormalOrDrop(new PersistentJob(context => {
                        try {
                            outer.storage.FailOnDiskError(e);
                        } finally {
                            // Must terminate the request anyway.
                            request.OnFailure(new LowLevelPutException(LowLevelPutException.INTERNAL_ERROR, "Disk error", e), context);
                        }
                        return true;
                    }));
                return true;
            } catch (Exception t) {
                Logger.Error(this, "Failed to send insert: "+t, t);
                // We still need to terminate the insert.
                request.OnFailure(new LowLevelPutException(LowLevelPutException.INTERNAL_ERROR, "Failed: "+t, t), context);
                return true;
            }
        }

        public virtual bool SendIsBlocking() {
            return true;
        }
        
    }
    
    internal MySendableRequestSender sender;
    
    public override ISendableRequestSender GetSender(ClientContext context) {
        return sender;
    }

    public override bool IsCancelled() {
        return storage.HasFinished();
    }

    public override IRequestClient GetClient() {
        return parent.parent.GetClient();
    }

    public override ClientRequester GetClientRequest() {
        return parent.parent;
    }

    public override bool IsSSK() {
        return false;
    }

    public virtual void Schedule(ClientContext context) {
        if(GetParentGrabArray() != null) return; // If change priority will unregister first.
        context.GetChkInsertScheduler(parent.realTime).RegisterInsert(this, persistent);
    }
    
    public override long GetWakeupTime(ClientContext context, long now) {
        return storage.GetWakeupTime(context, now);
    }
	public bool JIsEmpty() => IsEmpty();
}
