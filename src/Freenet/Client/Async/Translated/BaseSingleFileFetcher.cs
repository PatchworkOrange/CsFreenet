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

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * Base class implements most of what is needed for fetching a single block.
 * 
 * WARNING: Changing non-transient members on classes that are Serializable can result in 
 * restarting downloads or losing uploads.
 * @author toad
 */
public abstract class BaseSingleFileFetcher : SendableGet, IHasKeyListener {
	protected internal readonly ClientKey key;
	protected internal bool cancelled;
	protected internal bool finished;
	internal int maxRetries;
	private int retryCount;
	protected internal readonly FetchContext ctx;
	protected internal bool deleteFetchContext;
	internal static readonly ISendableRequestItem[] keys = new ISendableRequestItem[] { NullSendableRequestItem.nullItem };
	private int cachedCooldownTries;
	private long cachedCooldownTime;
    public long cooldownWakeupTime;

	
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(BaseSingleFileFetcher));


	protected internal BaseSingleFileFetcher(ClientKey key, int maxRetries, FetchContext ctx, ClientRequester parent, bool deleteFetchContext, bool realTimeFlag) : base(parent, realTimeFlag) {
		this.deleteFetchContext = deleteFetchContext;
		if(logMINOR)
			Logger.Minor(this, "Creating BaseSingleFileFetcher for "+key);
		retryCount = 0;
		this.maxRetries = maxRetries;
		this.key = key;
		this.ctx = ctx;
		if(ctx == null) throw new NullReferenceException();
	}
	
	public override long CountAllKeys(ClientContext context) {
		return 1;
	}
	
	public override long CountSendableKeys(ClientContext context) {
		return 1;
	}
	
	public override ISendableRequestItem ChooseKey(IKeysFetchingLocally fetching, ClientContext context) {
		Key k = key.GetNodeKey(false);
		if(fetching.HasKey(k, this)) return null;
		long l = fetching.CheckRecentlyFailed(k, realTimeFlag);
		long now = Java.CurrentTimeMillis();
		if(l > 0 && l > now) {
			if(maxRetries == -1 || (maxRetries >= IRequestScheduler.COOLDOWN_RETRIES)) {
				// FIXME synchronization!!!
				if(logMINOR) Logger.Minor(this, "RecentlyFailed -> cooldown until "+TimeUtil.FormatTime(l-now)+" on "+this);
				cooldownWakeupTime = Math.Max(cooldownWakeupTime, l);
				return null;
			} else {
				this.OnFailure(new LowLevelGetException(LowLevelGetException.RECENTLY_FAILED), null, context);
				return null;
			}
		}
		return keys[0];
	}
	
	public override ClientKey GetKey(ISendableRequestItem token) {
		return key;
	}
	
	public override FetchContext GetContext() {
		return ctx;
	}

	public override bool IsSSK() {
		return key is ClientSSK;
	}

	/** Try again - returns true if we can retry */
	protected internal virtual bool Retry(ClientContext context) {
		if(IsEmpty()) {
			if(logMINOR) Logger.Minor(this, "Not retrying because empty");
			return false; // Cannot retry e.g. because we got the block and it failed to decode - that's a fatal error.
		}
		// We want 0, 1, ... maxRetries i.e. maxRetries+1 attempts (maxRetries=0 => try once, no retries, maxRetries=1 = original try + 1 retry)
		int r;
		r = ++retryCount;
		if(logMINOR)
			Logger.Minor(this, "Attempting to retry... (max "+maxRetries+", current "+r+") on "+this+" finished="+finished+" cancelled="+cancelled);
		if((r <= maxRetries) || (maxRetries == -1)) {
			CheckCachedCooldownData();
			if(cachedCooldownTries == 0 || r % cachedCooldownTries == 0) {
				// Add to cooldown queue. Don't reschedule yet.
				long now = Java.CurrentTimeMillis();
				if(cooldownWakeupTime > now) {
					Logger.Error(this, "Already on the cooldown queue for "+this+" until "+Freenet.Support.TimeUtil.FormatTime(cooldownWakeupTime - now), new Exception("error"));
				} else {
					if(logMINOR) Logger.Minor(this, "Adding to cooldown queue "+this);
					cooldownWakeupTime = now + cachedCooldownTime;
					ReduceWakeupTime(cooldownWakeupTime, context);
					if(logMINOR) Logger.Minor(this, "Added single file fetcher into cooldown until "+TimeUtil.FormatTime(cooldownWakeupTime - now));
				}
				OnEnterFiniteCooldown(context);
			} else {
				// Wake the CRS after clearing cache.
				ClearWakeupTime(context);
			}
			return true; // We will retry in any case, maybe not just not yet.
		}
		Unregister(context, GetPriorityClass());
		return false;
	}

	private void CheckCachedCooldownData() {
		// 0/0 is illegal, and it's also the default, so use it to indicate we haven't fetched them.
		if(!(cachedCooldownTime == 0 && cachedCooldownTries == 0)) {
			// Okay, we have already got them.
			return;
		}
		InnerCheckCachedCooldownData();
	}
	
	private void InnerCheckCachedCooldownData() {
		cachedCooldownTries = ctx.GetCooldownRetries();
		cachedCooldownTime = ctx.GetCooldownTime();
	}

	protected internal virtual void OnEnterFiniteCooldown(ClientContext context) {
		// Do nothing.
	}

	public override ClientRequester GetClientRequest() {
		return parent;
	}

	public override short GetPriorityClass() {
		return parent.GetPriorityClass();
	}

	public virtual void Cancel(ClientContext context) {
		lock (this) {
			cancelled = true;
		}
		UnregisterAll(context);
	}
	
	/**
	 * Remove the pendingKeys item and then remove from the queue as well.
	 * Call unregister(container) if you only want to remove from the queue.
	 */
	public virtual void UnregisterAll(ClientContext context) {
		GetScheduler(context).RemovePendingKeys(this, false);
		Unregister(context, (short)-1);
	}

	public override void Unregister(ClientContext context, short oldPrio) {
		base.Unregister(context, oldPrio);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override bool IsCancelled() {
		return cancelled;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool IsEmpty() {
		return cancelled || finished;
	}
	
	public override IRequestClient GetClient() {
		return parent.GetClient();
	}

	public virtual void OnGotKey(Key key, IKeyBlock block, ClientContext context) {
		lock (this) {
			if(finished) {
				if(logMINOR)
					Logger.Minor(this, "onGotKey() called twice on "+this, new Exception("debug"));
				return;
			}
			finished = true;
			if(IsCancelled()) return;
			if(key == null)
				throw new NullReferenceException();
			if(this.key == null)
				throw new NullReferenceException("Key is null on "+this);
			if(!key.JEquals(this.key.GetNodeKey(false))) {
				Logger.Normal(this, "Got sent key "+key+" but want "+this.key+" for "+this);
				return;
			}
		}
		Unregister(context, GetPriorityClass()); // Key has already been removed from pendingKeys
		OnSuccess(block, false, null, context);
	}
	
	public virtual void OnSuccess(IKeyBlock lowLevelBlock, bool fromStore, ISendableRequestItem token, ClientContext context) {
		IClientKeyBlock block;
		try {
			block = Key.CreateKeyBlock(this.key, lowLevelBlock);
			OnSuccess(block, fromStore, token, context);
		} catch (KeyVerifyException e) {
			OnBlockDecodeError(token, context);
		}
	}
	
	protected internal abstract void OnBlockDecodeError(ISendableRequestItem token, ClientContext context);

	/** Called when/if the low-level request succeeds. */
	public abstract void OnSuccess(IClientKeyBlock block, bool fromStore, object token, ClientContext context);
	
	public override long GetCooldownWakeup(ISendableRequestItem token, ClientContext context) {
		return cooldownWakeupTime;
	}

	public virtual void Schedule(ClientContext context) {
		if(key == null) throw new NullReferenceException();
		GetScheduler(context).Register(this, new SendableGet[] { this }, persistent, ctx.blocks, false);
	}
	
	public virtual void Reschedule(ClientContext context) {
		GetScheduler(context).Register(null, new SendableGet[] { this }, persistent, ctx.blocks, true);
	}
	
	public virtual SendableGet GetRequest(Key key) {
		return this;
	}

	public override Key[] ListKeys() {
		lock (this) {
			if(cancelled || finished)
				return new Key[0];
		}
		return new Key[] { key.GetNodeKey(true) };
	}

	public virtual IKeyListener MakeKeyListener(ClientContext context, bool onStartup) {
		lock (this) {
			if(finished) return null;
			if(cancelled) return null;
		}
		if(key == null) {
			Logger.Error(this, "Key is null - left over BSSF? on "+this+" in makeKeyListener()", new Exception("error"));
			return null;
		}
		Key newKey = key.GetNodeKey(true);
		if(parent == null) {
			Logger.Error(this, "Parent is null on "+this+" persistent="+persistent+" key="+key+" ctx="+ctx);
			return null;
		}
		short prio = parent.GetPriorityClass();
		IKeyListener ret = new SingleKeyListener(newKey, this, prio, persistent);
		return ret;
	}

	protected internal abstract void NotFoundInStore(ClientContext context);
	
	public override bool PreRegister(ClientContext context, bool toNetwork) {
		if(!toNetwork) return false;
		bool localOnly = ctx.localRequestOnly;
		if(localOnly) {
			NotFoundInStore(context);
			return true;
		}
		parent.ToNetwork(context);
		return false;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override long GetWakeupTime(ClientContext context, long now) {
		if(cancelled || finished) return -1;
		long wakeTime = cooldownWakeupTime;
		if(wakeTime <= now)
			cooldownWakeupTime = wakeTime = 0;
		IKeysFetchingLocally fetching = GetScheduler(context).FetchingKeys();
		if(wakeTime <= 0 && fetching.HasKey(GetNodeKey(null), this)) {
			wakeTime = long.MaxValue;
			// tracker.cooldownWakeupTime is only set for a real cooldown period, NOT when we go into hierarchical cooldown because the request is already running.
		}
		if(wakeTime == 0)
			return 0;
		return wakeTime;
	}
	
	/** Reread the cached cooldown values (and anything else) from the FetchContext
	 * after it changes. FIXME: Ideally this should be a generic mechanism, but
	 * that looks too complex without significant changes to data structures.
	 * For now it's just a hack to make changing the polling interval in USKs work.
	 * @see <a href="http://bugs.hyphanet.org/view.php?id=4984">Bug</a>
	 * @param context The context object.
	 */
	public virtual void OnChangedFetchContext(ClientContext context) {
		lock (this) {
			if(cancelled || finished) return;
		}
		InnerCheckCachedCooldownData();
	}
	
	public virtual byte[] GetWantedKey() {
		Key newKey = key.GetNodeKey(false);
		return newKey is NodeSSK ? ((NodeSSK)newKey).GetPubKeyHash() : newKey.GetRoutingKey();
	}

    public virtual void OnResume(ClientContext context) {
        Schedule(context);
    }

	public bool JIsEmpty() => IsEmpty();
}
