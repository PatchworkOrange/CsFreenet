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
using CompatibilityMode = Freenet.Client.InsertContext.CompatibilityMode;
using InsertExceptionMode = Freenet.Client.InsertException.InsertExceptionMode;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Client.Async;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * Insert a single block.
 *
 * WARNING: Changing non-transient members on classes that are Serializable can result in
 * restarting downloads or losing uploads.
 */
public class SingleBlockInserter : SendableInsert, IClientPutState{
    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(SingleBlockInserter));
	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(SingleBlockInserter));


	private IBucket sourceData;
	internal short compressionCodec;
	internal FreenetURI uri; // uses essentially no RAM in the common case of a CHK because we use FreenetURI.EMPTY_CHK_URI
	private ClientKey resultingKey;
	internal IPutCompletionCallback cb;
	internal BaseClientPutter parent;
	internal InsertContext ctx;
	private int retries;
	private readonly FailureCodeTracker errors;
	private bool finished;
	private readonly bool dontSendEncoded;
	internal int token; // for e.g. splitfiles
	private readonly object tokenObject;
	internal bool isMetadata;
	internal int sourceLength;
	private int consecutiveRNFs;
	private bool isSSK;
	private bool freeData;
	private int completedInserts;
	internal int extraInserts;
	internal byte[] cryptoKey;
	internal byte cryptoAlgorithm;

	/**
	 * Create a SingleBlockInserter.
	 * @param parent The parent. Must be activated.
	 * @param data
	 * @param compressionCodec The compression codec.
	 * @param uri
	 * @param ctx
	 * @param realTimeFlag
	 * @param cb
	 * @param isMetadata
	 * @param sourceLength The length of the original, uncompressed data.
	 * @param token
	 * @param addToParent
	 * @param dontSendEncoded
	 * @param tokenObject
	 * @param context
	 * @param persistent
	 * @param freeData
	 * @param extraInserts
	 * @param cryptoAlgorithm
	 * @param cryptoKey
	 */
	public SingleBlockInserter(BaseClientPutter parent, IBucket data, short compressionCodec, FreenetURI uri, InsertContext ctx, bool realTimeFlag, IPutCompletionCallback cb, bool isMetadata, int sourceLength, int token, bool addToParent, bool dontSendEncoded, object tokenObject, ClientContext context, bool persistent, bool freeData, int extraInserts, byte cryptoAlgorithm, byte[] cryptoKey) : base(persistent, realTimeFlag) {
		this.consecutiveRNFs = 0;
		this.tokenObject = tokenObject;
		this.token = token;
		this.parent = parent;
		this.dontSendEncoded = dontSendEncoded;
		this.retries = 0;
		this.finished = false;
		this.ctx = ctx;
		this.freeData = freeData;
		errors = new FailureCodeTracker(true);
		this.cb = cb;
		this.uri = uri;
		this.compressionCodec = compressionCodec;
		this.sourceData = data;
		if(sourceData == null) throw new NullReferenceException();
		this.isMetadata = isMetadata;
		this.sourceLength = sourceLength;
		isSSK = uri.GetKeyType().JToUpperCase().JEquals("SSK");
		if(addToParent) {
			parent.AddMustSucceedBlocks(1);
			parent.NotifyClients(context);
		}
		this.extraInserts = extraInserts;
		this.cryptoAlgorithm = cryptoAlgorithm;
		this.cryptoKey = cryptoKey;
	}

	protected internal virtual IClientKeyBlock InnerEncode(RandomSource random) {
		try {
			return InnerEncode(random, uri, sourceData, isMetadata, compressionCodec, sourceLength, ctx.compressorDescriptor,
					cryptoAlgorithm, cryptoKey);
		} catch (KeyEncodeException e) {
			Logger.Error(typeof(SingleBlockInserter), "Caught "+e, e);
			throw new InsertException(InsertExceptionMode.INTERNAL_ERROR, e, null);
		} catch (MalformedURLException e) {
			throw new InsertException(InsertExceptionMode.INVALID_URI, e, null);
		} catch (IOException e) {
			Logger.Error(typeof(SingleBlockInserter), "Caught "+e+" encoding data "+sourceData, e);
			throw new InsertException(InsertExceptionMode.BUCKET_ERROR, e, null);
		} catch (InvalidCompressionCodecException e) {
			throw new InsertException(InsertExceptionMode.INTERNAL_ERROR, e, null);
		}

	}

	protected internal static IClientKeyBlock InnerEncode(
			RandomSource random,
			FreenetURI uri,
			IBucket sourceData,
			bool isMetadata,
			short compressionCodec,
			int sourceLength,
			string compressorDescriptor,
			byte cryptoAlgorithm,
			byte[] cryptoKey) {
		string uriType = uri.GetKeyType();
		if(uriType.JEquals("CHK")) {
			return ClientCHKBlock.Encode(sourceData, isMetadata, compressionCodec == -1, compressionCodec, sourceLength, compressorDescriptor,
          cryptoKey, cryptoAlgorithm);
		} else if(uriType.JEquals("SSK") || uriType.JEquals("KSK")) {
			InsertableClientSSK ik = InsertableClientSSK.Create(uri);
			return ik.Encode(sourceData, isMetadata, compressionCodec == -1, compressionCodec, sourceLength, random, compressorDescriptor);
		} else {
			throw new InsertException(InsertExceptionMode.INVALID_URI, "Unknown keytype "+uriType, null);
		}
	}

	protected internal virtual void OnEncode(ClientKey key, ClientContext context) {
		lock (this) {
			if(finished) return;
			if(resultingKey != null) return;
			resultingKey = key;
		}
		if(!persistent) {
			context.GetMainExecutor().Execute(new Runnable(() => {
					cb.OnEncode(key, this, context);
				}), "Got URI");
		} else {
		    context.jobRunner.QueueNormalOrDrop(new PersistentJob(context => {
                    cb.OnEncode(key, this, context);
                    return false;
                }));
		}
	}
	
	protected internal virtual IClientKeyBlock Encode(ClientContext context, bool calledByCB) {
		IClientKeyBlock block;
		bool shouldSend;
		lock (this) {
			if(finished) return null;
			if(sourceData == null) {
				Logger.Error(this, "Source data is null on "+this+" but not finished!");
				return null;
			}
			block = InnerEncode(context.random);
			shouldSend = (resultingKey == null);
			resultingKey = block.GetClientKey();
		}
		if(logMINOR)
			Logger.Minor(this, "Encoded "+resultingKey.GetURI()+" for "+this+" shouldSend="+shouldSend+" dontSendEncoded="+dontSendEncoded);
		if(shouldSend && !dontSendEncoded)
			cb.OnEncode(block.GetClientKey(), this, context);
		return block;
	}
	
	public override short GetPriorityClass() {
		return parent.GetPriorityClass(); // Not much point deactivating
	}

	public override void OnFailure(LowLevelPutException e, ISendableRequestItem keyNum, ClientContext context) {
		lock (this) {
			if(finished) return;
		}
		if(parent.IsCancelled()) {
			Fail(new InsertException(InsertExceptionMode.CANCELLED), context);
			return;
		}
		if(logMINOR) Logger.Minor(this, "onFailure() on "+e+" for "+this);
		
		switch(e.code) {
		case LowLevelPutException.COLLISION:
			Fail(new InsertException(InsertExceptionMode.COLLISION), context);
			return;
		case LowLevelPutException.INTERNAL_ERROR:
			Fail(new InsertException(InsertExceptionMode.INTERNAL_ERROR), context);
			return;
		case LowLevelPutException.REJECTED_OVERLOAD:
			errors.Inc(InsertExceptionMode.REJECTED_OVERLOAD);
			break;
		case LowLevelPutException.ROUTE_NOT_FOUND:
			errors.Inc(InsertExceptionMode.ROUTE_NOT_FOUND);
			break;
		case LowLevelPutException.ROUTE_REALLY_NOT_FOUND:
			errors.Inc(InsertExceptionMode.ROUTE_REALLY_NOT_FOUND);
			break;
		default:
			Logger.Error(this, "Unknown LowLevelPutException code: "+e.code);
			errors.Inc(InsertExceptionMode.INTERNAL_ERROR);
		 break; }
		if(e.code == LowLevelPutException.ROUTE_NOT_FOUND || e.code == LowLevelPutException.ROUTE_REALLY_NOT_FOUND) {
			consecutiveRNFs++;
			if(logMINOR) Logger.Minor(this, "Consecutive RNFs: "+consecutiveRNFs+" / "+ctx.consecutiveRNFsCountAsSuccess);
			// Use >= so that extra inserts see this as a success.
			if(consecutiveRNFs >= ctx.consecutiveRNFsCountAsSuccess) {
				if(logMINOR) Logger.Minor(this, "Consecutive RNFs: "+consecutiveRNFs+" - counting as success");
				OnSuccess(keyNum, GetKeyNoEncode(), context);
				return;
			}
		} else
			consecutiveRNFs = 0;
		if(logMINOR) Logger.Minor(this, "Failed: "+e);
		retries++;
		if((retries > ctx.maxInsertRetries) && (ctx.maxInsertRetries != -1)) {
			Fail(InsertException.Construct(persistent ? errors.Clone() : errors), context);
			return;
		}
		ClearWakeupTime(context);
	}

	private void Fail(InsertException e, ClientContext context) {
		Fail(e, false, context);
	}
	
	private void Fail(InsertException e, bool forceFatal, ClientContext context) {
		lock (this) {
			if(finished) return;
			finished = true;
		}
		if(e.IsFatal() || forceFatal)
			parent.FatallyFailedBlock(context);
		else
			parent.FailedBlock(context);
		Unregister(context, GetPriorityClass());
		if(freeData) {
			sourceData.Free();
			sourceData = null;
		}
		cb.OnFailure(e, this, context);
	}

	public virtual IClientKeyBlock GetBlock(ClientContext context, bool calledByCB) {
		try {
			lock (this) {
				if(finished) return null;
			}
			return Encode(context, calledByCB);
		} catch (InsertException e) {
			cb.OnFailure(e, this, context);
			return null;
		} catch (Exception t) {
			Logger.Error(this, "Caught "+t, t);
			cb.OnFailure(new InsertException(InsertExceptionMode.INTERNAL_ERROR, t, null), this, context);
			return null;
		}
	}

	public virtual void Schedule(ClientContext context) {
		lock (this) {
			if(finished) {
				if(logMINOR)
					Logger.Minor(this, "Finished already: "+this);
				return;
			}
		}
		if(ctx.getCHKOnly || ctx.earlyEncode) {
			TryEncode(context);
		}
		if(ctx.getCHKOnly) { 
			OnSuccess(null, GetKeyNoEncode(), context);
		} else {
			GetScheduler(context).RegisterInsert(this, persistent);
		}
	}

	public override bool IsSSK() {
		return isSSK;
	}

	public virtual FreenetURI GetURI(ClientContext context) {
		lock (this) {
			if(resultingKey != null) {
				return resultingKey.GetURI();
			}
		}
		GetBlock(context, true);
		lock (this) {
			// FIXME not really necessary? resultingKey is never dropped, only set.
		    return resultingKey.GetURI();
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual FreenetURI GetURINoEncode() {
		return resultingKey == null ? null : resultingKey.GetURI();
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual ClientKey GetKeyNoEncode() {
	    return resultingKey;
	}

	public override void OnSuccess(ISendableRequestItem keyNum, ClientKey key, ClientContext context) {
	    OnEncode(key, context);
		if(logMINOR) Logger.Minor(this, "Succeeded ("+this+"): "+token);
		if(parent.IsCancelled()) {
			Fail(new InsertException(InsertExceptionMode.CANCELLED), context);
			return;
		}
		bool shouldSendKey = false;
		lock (this) {
			if(extraInserts > 0 && !ctx.getCHKOnly) {
				if(++completedInserts <= extraInserts) {
					if(logMINOR) Logger.Minor(this, "Completed inserts "+completedInserts+" of extra inserts "+extraInserts+" on "+this);
					return; // Let it repeat until we've done enough inserts. It hasn't been unregistered yet.
				}
			}
			if(finished) {
				// Normal with persistence.
				Logger.Normal(this, "Block already completed: "+this);
				return;
			}
			finished = true;
			if(resultingKey == null) {
			    shouldSendKey = true;
			    resultingKey = key;
			} else {
			    if(!resultingKey.JEquals(key))
			        Logger.Error(this, "Different key: "+resultingKey+" -> "+key+" for "+this);
			}
		}
		if(freeData) {
			sourceData.Free();
			sourceData = null;
		}
		parent.CompletedBlock(false, context);
		Unregister(context, GetPriorityClass());
		if(logMINOR) Logger.Minor(this, "Calling onSuccess for "+cb);
		if(shouldSendKey)
		    cb.OnEncode(key, this, context); // In case of race conditions etc, especially for LocalRequestOnly.
		cb.OnSuccess(this, context);
	}

	public virtual BaseClientPutter GetParent() {
		return parent;
	}

	public virtual void Cancel(ClientContext context) {
		lock (this) {
			if(finished) return;
			finished = true;
		}
		if(freeData) {
			sourceData.Free();
			sourceData = null;
		}
		base.Unregister(context, GetPriorityClass());
		cb.OnFailure(new InsertException(InsertExceptionMode.CANCELLED), this, context);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override bool IsEmpty() {
		return finished;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override bool IsCancelled() {
		return finished;
	}

	public class MySendableRequestSender : ISendableRequestSender {

		internal string compressorDescriptor;
		// Only use when sure it is available!
		internal SingleBlockInserter orig;

		internal MySendableRequestSender(string compress, SingleBlockInserter orig) {
			compressorDescriptor = compress;
			this.orig = orig;
		}

		public virtual bool Send(NodeClientCore core, IRequestScheduler sched, ClientContext context, ChosenBlock req) {
			// Ignore keyNum, key, since we're only sending one block.
			IClientKeyBlock encodedBlock;
			IKeyBlock b;
			ClientKey key;
			ClientKey k = null;
			if(SingleBlockInserter.logMINOR) Logger.Minor(this, "Starting request");
			BlockItem block = (BlockItem) req.token;
			try {
				try {
					encodedBlock = InnerEncode(context.random, block.uri, block.copyBucket, block.isMetadata, block.compressionCodec, block.sourceLength, compressorDescriptor,
							block.cryptoAlgorithm, block.cryptoKey);
					b = encodedBlock.GetBlock();
				} catch (CHKEncodeException e) {
					throw new LowLevelPutException(LowLevelPutException.INTERNAL_ERROR, e.ToString() + ":" + e.Message, e);
				} catch (SSKEncodeException e) {
					throw new LowLevelPutException(LowLevelPutException.INTERNAL_ERROR, e.ToString() + ":" + e.Message, e);
				} catch (MalformedURLException e) {
					throw new LowLevelPutException(LowLevelPutException.INTERNAL_ERROR, e.ToString() + ":" + e.Message, e);
				} catch (InsertException e) {
					throw new LowLevelPutException(LowLevelPutException.INTERNAL_ERROR, e.ToString() + ":" + e.Message, e);
				} catch (IOException e) {
					throw new LowLevelPutException(LowLevelPutException.INTERNAL_ERROR, e.ToString() + ":" + e.Message, e);
				} catch (InvalidCompressionCodecException e) {
					throw new LowLevelPutException(LowLevelPutException.INTERNAL_ERROR, e.ToString() + ":" + e.Message, e);
				}
				if (b==null) {
					Logger.Error(this, "Asked to send empty block", new Exception("error"));
					return false;
				}
				key = encodedBlock.GetClientKey();
				k = key;
				context.GetJobRunner(block.persistent).QueueNormalOrDrop(new PersistentJob(context => {
				        orig.OnEncode(key, context);
				        return true;
				    }));
				if(req.localRequestOnly)
					try {
						core.GetNode().Store(b, false, req.canWriteClientCache, true, false);
					} catch (KeyCollisionException e) {
						LowLevelPutException failed = new LowLevelPutException(LowLevelPutException.COLLISION);
						IKeyBlock collided = core.GetNode().Fetch(k.GetNodeKey(), true, req.canWriteClientCache, false, false, null);
						if(collided == null) {
							Logger.Error(this, "Collided but no key?!");
							// Could be a race condition.
							try {
								core.GetNode().Store(b, false, req.canWriteClientCache, true, false);
							} catch (KeyCollisionException e2) {
								Logger.Error(this, "Collided but no key and still collided!");
								throw new LowLevelPutException(LowLevelPutException.INTERNAL_ERROR, "Collided, can't find block, but still collides!", e);
							}
						}
						
						failed.SetCollidedBlock(collided);
						throw failed;
					}
				else
					core.RealPut(b, req.canWriteClientCache, req.forkOnCacheable, Freenet.Node.Node.PREFER_INSERT_DEFAULT, Freenet.Node.Node.IGNORE_LOW_BACKOFF_DEFAULT, req.realTimeFlag);
			} catch (LowLevelPutException e) {
				if(logMINOR) Logger.Minor(this, "Caught "+e, e);
				if(e.code == LowLevelPutException.COLLISION) {
					// Collision
					try {
						ClientSSKBlock collided = ClientSSKBlock.Construct(((SSKBlock)e.GetCollidedBlock()), (ClientSSK)k);
						byte[] data = collided.MemoryDecode(true);
						byte[] inserting = BucketTools.ToByteArray(block.copyBucket);
						if(collided.IsMetadata() == block.isMetadata && collided.GetCompressionCodec() == block.compressionCodec && JavaArrays.Equals(data, inserting)) {
							if(SingleBlockInserter.logMINOR) Logger.Minor(this, "Collided with identical data");
							req.OnInsertSuccess(k, context);
							return true;
						} else {
							if(SingleBlockInserter.logMINOR) Logger.Minor(this, "Apparently real collision: collided.isMetadata="+collided.IsMetadata()+" block.isMetadata="+block.isMetadata+
									" collided.codec="+collided.GetCompressionCodec()+" block.codec="+block.compressionCodec+
									" collided.datalength="+data.Length+" block.datalength="+inserting.Length+" H(collided)="+Fields.HashCode(data)+" H(inserting)="+Fields.HashCode(inserting));
						}
					} catch (KeyVerifyException e1) {
						Logger.Error(this, "Caught "+e1+" when checking collision!", e1);
					} catch (KeyDecodeException e1) {
						Logger.Error(this, "Caught "+e1+" when checking collision!", e1);
					} catch (IOException e1) {
						Logger.Error(this, "Caught "+e1+" when checking collision!", e1);
					}
				}
				req.OnFailure(e, context);
				if(SingleBlockInserter.logMINOR) Logger.Minor(this, "Request failed for "+e);
				return true;
			} finally {
				block.copyBucket.Free();
			}
			if(SingleBlockInserter.logMINOR) Logger.Minor(this, "Request succeeded");
			req.OnInsertSuccess(k, context);
			return true;
		}

		public virtual bool SendIsBlocking() {
			return true;
		}
	}

	
	public override ISendableRequestSender GetSender(ClientContext context) {
		string compress;
		compress = ctx.compressorDescriptor;
		return new MySendableRequestSender(compress, this);
	}

	public override IRequestClient GetClient() {
		return parent.GetClient();
	}

	public override ClientRequester GetClientRequest() {
		return parent;
	}

	public virtual object GetToken() {
		return tokenObject;
	}

	/** Attempt to encode the block, if necessary */
	public virtual void TryEncode(ClientContext context) {
		lock (this) {
			if(resultingKey != null) return;
			if(finished) return;
		}
		try {
			Encode(context, false);
		} catch (InsertException e) {
			Fail(e, context);
		} catch (Exception t) {
			Logger.Error(this, "Caught "+t, t);
			// Don't requeue on BackgroundBlockEncoder.
			// Not necessary to do so (we'll ask again when we need it), and it'll probably just break again.
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override long CountSendableKeys(ClientContext context) {
		if(finished)
			return 0;
		else
			return 1;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override long CountAllKeys(ClientContext context) {
		return CountSendableKeys(context);
	}

	public override ISendableRequestItem ChooseKey(IKeysFetchingLocally ignored, ClientContext context) {
		try {
			BlockItemKey key;
			lock (this) {
				if(finished) return null;
				key = new BlockItemKey(this, GetHashCode());
				if(ignored.HasInsert(key))
				    return null;
				return GetBlockItem(key, context);
			}
		} catch (InsertException e) {
			Fail(e, context);
			return null;
		}
	}
	
	public override long GetWakeupTime(ClientContext context, long now) {
	    IKeysFetchingLocally keysFetching = GetScheduler(context).FetchingKeys();
	    lock (this) {
	        if(finished) return -1;
            BlockItemKey key = new BlockItemKey(this, GetHashCode());
            if(keysFetching.HasInsert(key))
                return long.MaxValue;
            return 0;
	    }
	}

	private BlockItem GetBlockItem(BlockItemKey key, ClientContext context) {
		try {
			lock (this) {
				if(finished) return null;
			}
			if(persistent) {
				if(sourceData == null) {
					Logger.Error(this, "getBlockItem(): sourceData = null", new Exception("error"));
					Fail(new InsertException(InsertExceptionMode.INTERNAL_ERROR), context);
					return null;
				}
			}
			IBucket data = sourceData.CreateShadow();
			FreenetURI u = uri;
			if(u.GetKeyType().JEquals("CHK")) u = FreenetURI.EMPTY_CHK_URI;
			if(data == null) {
				data = context.tempBucketFactory.MakeBucket(sourceData.Size());
				BucketTools.Copy(sourceData, data);
			}
			CompatibilityMode cmode = ctx.GetCompatibilityMode();
			return new BlockItem(key, data, isMetadata, compressionCodec, sourceLength, u, persistent,
					cryptoAlgorithm, cryptoKey);
		} catch (IOException e) {
			throw new InsertException(InsertExceptionMode.BUCKET_ERROR, e, null);
		}
	}
	
	/** Everything needed to check whether we are already running a request */
	public class BlockItemKey : ISendableRequestItemKey {
		internal readonly int hashCode;
		/** STRICTLY for purposes of equals() !!! */
		internal readonly SingleBlockInserter parent;
		
		internal BlockItemKey(SingleBlockInserter parent, int hashCode) {
			this.parent = parent;
			this.hashCode = hashCode;
		}
		
		public int GetHashCode() {
			return hashCode;
		}
		
		public virtual bool equals(object o) {
			if(o is BlockItemKey) {
				if(((BlockItemKey)o).parent == parent) return true;
			}
			return false;
		}
		
	}

	/** Everything needed to actually run a request, without access to the SingleBlockInserter (this is
	 * why we copy the Bucket). */
	public class BlockItem : ISendableRequestItem {

		internal readonly IBucket copyBucket;
		internal BlockItemKey key;
		internal readonly FreenetURI uri;
		internal readonly bool persistent;
		internal readonly bool isMetadata;
		internal readonly short compressionCodec;
		internal readonly int sourceLength;
		public byte cryptoAlgorithm;
		public byte[] cryptoKey;

		internal BlockItem(
				BlockItemKey key,
				IBucket bucket,
				bool meta,
				short codec,
				int srclen,
				FreenetURI u,
				bool persistent,
				byte cryptoAlgorithm,
				byte[] cryptoKey) {
			this.key = key;
			this.copyBucket = bucket;
			this.uri = u;
			this.isMetadata = meta;
			this.compressionCodec = codec;
			this.sourceLength = srclen;
			this.persistent = persistent;
			this.cryptoAlgorithm = cryptoAlgorithm;
			this.cryptoKey = cryptoKey;
		}
		
		public virtual void Dump() {
			copyBucket.Free();
		}

		public virtual ISendableRequestItemKey GetKey() {
			return key;
		}
		
	}
	
	public override bool CanWriteClientCache() {
		bool retval = ctx.canWriteClientCache;
		return retval;
	}
	
	public override bool LocalRequestOnly() {
		bool retval = ctx.localRequestOnly;
		return retval;
	}
	
	public override bool ForkOnCacheable() {
		bool retval = ctx.forkOnCacheable;
		return retval;
	}
	
	public override void OnEncode(ISendableRequestItem token, ClientKey key, ClientContext context) {
		OnEncode(key, context);
	}

    protected override void InnerOnResume(ClientContext context) {
        sourceData.OnResume(context);
        if(cb != parent) cb.OnResume(context);
        if(resultingKey != null)
            cb.OnEncode(resultingKey, this, context);
        this.Schedule(context);
    }

    public virtual void OnShutdown(ClientContext context) {
        // Ignore.
    }

	public bool JIsEmpty() => IsEmpty();
}
