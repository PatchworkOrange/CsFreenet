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
using InsertExceptionMode = Freenet.Client.InsertException.InsertExceptionMode;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Client.Async;

public class BinaryBlobInserter : IClientPutState {

	internal ClientPutter parent;
	internal IRequestClient clientContext;
	internal MySendableInsert[] inserters;
	internal FailureCodeTracker errors;
	internal int maxRetries;
	internal int consecutiveRNFsCountAsSuccess;
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(BinaryBlobInserter));
	private int completedBlocks;
	private int succeededBlocks;
	private bool fatal;
	internal InsertContext ctx;
	internal bool realTimeFlag;

	internal BinaryBlobInserter(IBucket blob, ClientPutter parent, IRequestClient clientContext, bool tolerant, short prioClass, InsertContext ctx, ClientContext context)
	{
		this.ctx = ctx;
		this.maxRetries = ctx.maxInsertRetries;
		this.consecutiveRNFsCountAsSuccess = ctx.consecutiveRNFsCountAsSuccess;
		this.parent = parent;
		this.clientContext = clientContext;
		this.errors = new FailureCodeTracker(true);
		this.realTimeFlag = clientContext.RealTimeFlag();
		DataInputStream dis = new DataInputStream(blob.GetInputStream());

		IBlockSet blocks = new SimpleBlockSet();

		try {
			BinaryBlob.ReadBinaryBlob(dis, blocks, tolerant);
		} finally {
			dis.Close();
		}

		List<MySendableInsert> myInserters = new List<MySendableInsert>();
		int x=0;
		foreach (Key key in blocks.Keys()) {
			IKeyBlock block = blocks.JGet(key);
			MySendableInsert inserter =
				new MySendableInsert(this, x++, block, prioClass, GetScheduler(block, context), clientContext);
			myInserters.JAdd(inserter);
		}

		inserters = myInserters.ToArray();
		parent.AddMustSucceedBlocks(inserters.Length);
		parent.NotifyClients(context);
	}

	private ClientRequestScheduler GetScheduler(IKeyBlock block, ClientContext context) {
		if(block is CHKBlock)
			return context.GetChkInsertScheduler(realTimeFlag);
		else if(block is SSKBlock)
			return context.GetSskInsertScheduler(realTimeFlag);
		else throw new ArgumentException("Unknown block type "+block.GetType()+" : "+block);
	}

	public virtual void Cancel(ClientContext context) {
		foreach (MySendableInsert inserter in inserters) {
			if(inserter != null)
				inserter.Cancel(context);
		}
		parent.OnFailure(new InsertException(InsertExceptionMode.CANCELLED), this, context);
	}

	public virtual BaseClientPutter GetParent() {
		return parent;
	}

	public virtual object GetToken() {
		return clientContext;
	}

	public virtual void Schedule(ClientContext context) {
		foreach (MySendableInsert inserter in inserters) {
			inserter.Schedule();
		}
	}

	public class MySendableInsert : SimpleSendableInsert {
	internal BinaryBlobInserter outer;
        internal int blockNum;
		internal int consecutiveRNFs;
		internal int retries;

		public MySendableInsert(BinaryBlobInserter outer, int i, IKeyBlock block, short prioClass, ClientRequestScheduler scheduler, IRequestClient client) : base(block, prioClass, client, scheduler) { this.outer = outer;
			this.blockNum = i;
		}

		public override void OnSuccess(ISendableRequestItem keyNum, ClientKey key, ClientContext context) {
			lock (this) {
				if(outer.inserters[blockNum] == null) return;
				outer.inserters[blockNum] = null;
				outer.completedBlocks++;
				outer.succeededBlocks++;
			}
			outer.parent.CompletedBlock(false, context);
			outer.MaybeFinish(context);
		}

		// FIXME duplicated code from SingleBlockInserter
		// FIXME combine it somehow
		public override void OnFailure(LowLevelPutException e, ISendableRequestItem keyNum, ClientContext context) {
			lock (outer) {
				if(outer.inserters[blockNum] == null) return;
			}
			if(outer.parent.IsCancelled()) {
				Fail(new InsertException(InsertExceptionMode.CANCELLED), true, context);
				return;
			}
			switch(e.code) {
			case LowLevelPutException.COLLISION:
				Fail(new InsertException(InsertExceptionMode.COLLISION), false, context);
				break;
			case LowLevelPutException.INTERNAL_ERROR:
				outer.errors.Inc(InsertExceptionMode.INTERNAL_ERROR);
				break;
			case LowLevelPutException.REJECTED_OVERLOAD:
				outer.errors.Inc(InsertExceptionMode.REJECTED_OVERLOAD);
				break;
			case LowLevelPutException.ROUTE_NOT_FOUND:
				outer.errors.Inc(InsertExceptionMode.ROUTE_NOT_FOUND);
				break;
			case LowLevelPutException.ROUTE_REALLY_NOT_FOUND:
				outer.errors.Inc(InsertExceptionMode.ROUTE_REALLY_NOT_FOUND);
				break;
			default:
				Logger.Error(this, "Unknown LowLevelPutException code: "+e.code);
				outer.errors.Inc(InsertExceptionMode.INTERNAL_ERROR);
			 break; }
			if(e.code == LowLevelPutException.ROUTE_NOT_FOUND) {
				consecutiveRNFs++;
				if(logMINOR) Logger.Minor(this, "Consecutive RNFs: "+consecutiveRNFs+" / "+outer.consecutiveRNFsCountAsSuccess);
				if(consecutiveRNFs == outer.consecutiveRNFsCountAsSuccess) {
					if(logMINOR) Logger.Minor(this, "Consecutive RNFs: "+consecutiveRNFs+" - counting as success");
					OnSuccess(keyNum, null, context);
					return;
				}
			} else
				consecutiveRNFs = 0;
			if(logMINOR) Logger.Minor(this, "Failed: "+e);
			retries++;
			if((retries > outer.maxRetries) && (outer.maxRetries != -1)) {
				Fail(InsertException.Construct(outer.errors), false, context);
				return;
			}
			this.ClearWakeupTime(context);
			// Retry *this block*
			this.Schedule();
		}

		internal virtual void Fail(InsertException e, bool fatal, ClientContext context) {
			lock (outer) {
				if(outer.inserters[blockNum] == null) return;
				outer.inserters[blockNum] = null;
				outer.completedBlocks++;
				if(fatal) outer.fatal = true;
			}
			if(fatal)
				outer.parent.FatallyFailedBlock(context);
			else
				outer.parent.FailedBlock(context);
			outer.MaybeFinish(context);
		}

	}

	public virtual void MaybeFinish(ClientContext context) {
		bool success;
		bool wasFatal;
		lock (this) {
			if(completedBlocks != inserters.Length)
				return;
			success = completedBlocks == succeededBlocks;
			wasFatal = fatal;
		}
		if(success) {
			parent.OnSuccess(this, context);
		} else if(wasFatal)
			parent.OnFailure(new InsertException(InsertExceptionMode.FATAL_ERRORS_IN_BLOCKS, errors, null), this, context);
		else
			parent.OnFailure(new InsertException(InsertExceptionMode.TOO_MANY_RETRIES_IN_BLOCKS, errors, null), this, context);
	}

    public virtual void OnResume(ClientContext context) {
        // TODO binary blob inserter isn't persistent yet, right?
        throw new InsertException(InsertExceptionMode.INTERNAL_ERROR, "Persistence not supported yet", null);
    }

    public virtual void OnShutdown(ClientContext context) {
        // Ignore.
    }

}
