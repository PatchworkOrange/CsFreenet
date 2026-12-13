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
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Client.Async;

/**
 * Not the actual fetcher. Just a tag associating a USK with the client that should be called when
 * the fetch has been done. Can be included in persistent requests. On startup, all USK fetches are
 * restarted, but this remains the same: the actual USKFetcher's are always transient.
 * 
 * WARNING: Changing non-transient members on classes that are Serializable can result in 
 * restarting downloads or losing uploads.
 * @author toad
 */
public class USKFetcherTag : IClientGetState, IUSKFetcherCallback{
	/** The callback */
	public readonly IUSKFetcherCallback callback;
	/** The original USK */
	public readonly USK origUSK;
	/** The edition number found so far */
	protected internal long edition;
	/** Persistent?? */
	public readonly bool persistent;
	/** Context */
	public readonly FetchContext ctx;
	public readonly bool keepLastData;
	/** Priority */
	private short priority;
	private long token;
	private USKFetcher fetcher;
	private short pollingPriorityNormal;
	private short pollingPriorityProgress;
	private bool finished;
	private readonly bool ownFetchContext;
	private readonly bool checkStoreOnly;
	private readonly int hashCode;
	private readonly bool realTimeFlag;
	
	private USKFetcherTag(USK origUSK, IUSKFetcherCallback callback, bool persistent, bool realTime, FetchContext ctx, bool keepLastData, long token, bool hasOwnFetchContext, bool checkStoreOnly) {
		this.callback = callback;
		this.origUSK = origUSK;
		this.edition = origUSK.suggestedEdition;
		this.persistent = persistent;
		this.ctx = ctx;
		this.keepLastData = keepLastData;
		this.token = token;
		this.ownFetchContext = hasOwnFetchContext;
		this.realTimeFlag = realTime;
		pollingPriorityNormal = callback.GetPollingPriorityNormal();
		pollingPriorityProgress = callback.GetPollingPriorityProgress();
		priority = pollingPriorityNormal;
		this.checkStoreOnly = checkStoreOnly;
		this.hashCode = base.GetHashCode();
		if(logMINOR) Logger.Minor(this, "Created tag for "+origUSK+" and "+callback+" : "+this);
	}
	
	public int GetHashCode() {
		return hashCode;
	}
	
	/**
	 * For a persistent request, the caller must call removeFromDatabase() when finished. Note that the caller is responsible for
	 * deleting the USKFetcherCallback and the FetchContext.
	 * @param usk
	 * @param callback
	 * @param persistent
	 * @param container
	 * @param ctx
	 * @param keepLast
	 * @param token
	 * @return
	 */
	public static USKFetcherTag Create(USK usk, IUSKFetcherCallback callback, bool persistent, bool realTime, 
			FetchContext ctx, bool keepLast, int token, bool hasOwnFetchContext, bool checkStoreOnly) {
		USKFetcherTag tag = new USKFetcherTag(usk, callback, persistent, realTime, ctx, keepLast, token, hasOwnFetchContext, checkStoreOnly);
		return tag;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void UpdatedEdition(long ed) {
		if(edition < ed) edition = ed;
	}

	public virtual void Start(USKManager manager, ClientContext context) {
		USK usk = origUSK;
		if(usk.suggestedEdition < edition)
			usk = usk.Copy(edition);
		else if(persistent) // Copy it to avoid deactivation issues
			usk = usk.Copy();
		fetcher = manager.GetFetcher(usk, ctx, new USKFetcherWrapper(usk, priority, realTimeFlag ? USKManager.rcRT : USKManager.rcBulk), keepLastData, checkStoreOnly);
		fetcher.AddCallback(this);
		fetcher.Schedule(context); // non-persistent
		if(logMINOR) Logger.Minor(this, "Starting "+fetcher+" for "+this);
	}

	public virtual void Cancel(ClientContext context) {
		USKFetcher f = fetcher;
		if(f != null) fetcher.Cancel(context);
		lock (this) {
			if(finished) {
				if(logMINOR) Logger.Minor(this, "Already cancelled "+this);
				return;
			}
			finished = true;
		}
		if(f != null)
			Logger.Error(this, "cancel() for "+fetcher+" did not set finished on "+this+" ???");
	}

	public virtual long GetToken() {
		return token;
	}

	public virtual void Schedule(ClientContext context) {
		Start(context.uskManager, context);
	}

	public virtual void OnCancelled(ClientContext context) {
		if(logMINOR) Logger.Minor(this, "Cancelled on "+this);
		lock (this) {
			finished = true;
		}
		if(persistent) {
		    // This can be called from USKFetcher, in which case we want to run on the 
		    // PersistentJobRunner.
			try {
				context.jobRunner.Queue(new PersistentJob(context => {
						if(callback is IUSKFetcherTagCallback)
							((IUSKFetcherTagCallback)callback).SetTag(this, context);
						callback.OnCancelled(context);
						return false;
					}), NativeThread.HIGH_PRIORITY);
			} catch (PersistenceDisabledException e) {
				// Impossible.
			}
		} else {
			if(callback is IUSKFetcherTagCallback)
				((IUSKFetcherTagCallback)callback).SetTag(this, context);
			callback.OnCancelled(context);
		}
	}

	public virtual void OnFailure(ClientContext context) {
		if(logMINOR) Logger.Minor(this, "Failed on "+this);
		lock (this) {
			if(finished) {
				Logger.Error(this, "onFailure called after finish on "+this, new Exception("error"));
				return;
			}
			finished = true;
		}
		if(persistent) {
			try {
				context.jobRunner.Queue(new PersistentJob(context => {
						if(callback is IUSKFetcherTagCallback)
							((IUSKFetcherTagCallback)callback).SetTag(this, context);
						callback.OnFailure(context);
						return true;
					}), NativeThread.HIGH_PRIORITY);
			} catch (PersistenceDisabledException e) {
				// Impossible.
			}
		} else {
			if(callback is IUSKFetcherTagCallback)
				((IUSKFetcherTagCallback)callback).SetTag(this, context);
			callback.OnFailure(context);
		}
	}

	public virtual short GetPollingPriorityNormal() {
		return pollingPriorityNormal;
	}

	public virtual short GetPollingPriorityProgress() {
		return pollingPriorityProgress;
	}

	public virtual void OnFoundEdition(long l, USK key, ClientContext context, bool metadata, short codec, byte[] data, bool newKnownGood, bool newSlotToo) {
		if(logMINOR) Logger.Minor(this, "Found edition "+l+" on "+this);
		lock (this) {
			if(fetcher == null) {
				Logger.Error(this, "onFoundEdition but fetcher is null - isn't onFoundEdition() terminal for USKFetcherCallback's??", new Exception("debug"));
			}
			if(finished) {
				Logger.Error(this, "onFoundEdition called after finish on "+this, new Exception("error"));
				return;
			}
			finished = true;
			fetcher = null;
		}
		if(persistent) {
			try {
				context.jobRunner.Queue(new PersistentJob(context => {
						if(callback is IUSKFetcherTagCallback)
							((IUSKFetcherTagCallback)callback).SetTag(this, context);
						callback.OnFoundEdition(l, key, context, metadata, codec, data, newKnownGood, newSlotToo);
						return false;
					}), NativeThread.HIGH_PRIORITY);
			} catch (PersistenceDisabledException e) {
				// Impossible.
			}
		} else {
			if(callback is IUSKFetcherTagCallback)
				((IUSKFetcherTagCallback)callback).SetTag(this, context);
			callback.OnFoundEdition(l, key, context, metadata, codec, data, newKnownGood, newSlotToo);
		}
	}

	public virtual bool IsFinished() {
		return finished;
	}

	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(USKFetcherTag));
//	private static volatile boolean logDEBUG;

	
    public virtual void OnResume(ClientContext context) {
        if(finished) return;
        Start(context.uskManager, context);
    }

    public virtual void OnShutdown(ClientContext context) {
        // Ignore.
    }
	
}
