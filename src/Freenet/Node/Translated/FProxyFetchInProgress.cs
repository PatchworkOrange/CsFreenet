using Freenet.Keys;
using Freenet.Node;
using Freenet.Client;
using Freenet.Client.Events;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Freenet.Support.Mathematics;
using Freenet.Support.Transport.IP;
using Freenet.Store;
using Freenet.Crypt;
using Freenet.Client.Async;
using Freenet.IO;
using Freenet.IO.Comm;
using Freenet.IO.Xfer;
using Freenet.Config;
using Freenet.L10n;
using Freenet.Node.UserAlerts;
using Freenet.Node.Stats;
using Freenet.Node.Probe;
using Freenet.Client.Filter;
using Freenet.Store.Caching;
using Freenet.Pluginmanager;
using Freenet.Node.Diagnostics;
using Freenet.Node.Diagnostics.Threads;
using Freenet.Clients.Http;
using Freenet.Clients.Fcp;
using Freenet.Node.Updater;
using Freenet.Clients.Http.Bookmark;
using Freenet.Clients.Http.Wizardsteps;
using Freenet.Support.Compress;
using Freenet.Crypt.Ciphers;
using Freenet.Store.SaltedHash;
using Freenet.Clients.Http.Complexhtmlnodes;
using Freenet.Support.Transport.IP;
using Freenet.Store.Caching;
using Freenet.Clients.Http.Updateableelements;
using Freenet.Clients.Http.Ajaxpush;
using Freenet.Clients.Http.Geoip;
using Freenet.Clients.Http.Utils;
using static Freenet.Compat.TimeUnit;
using FetchExceptionMode = Freenet.Client.FetchException.FetchExceptionMode;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http;

/**
 * Fetching a page for a browser.
 *
 * LOCKING: The lock on this object is always taken last.
 */
public partial class FProxyFetchInProgress : IClientEventListener, IClientGetCallback {

	/** What to do when we find data which matches the request but it has already been
	 * filtered, assuming we want a filtered copy. */
	public partial class REFILTER_POLICY : JavaEnum<REFILTER_POLICY> {
	public static readonly REFILTER_POLICY RE_FILTER = new REFILTER_POLICY(0, "RE_FILTER");
	public static readonly REFILTER_POLICY ACCEPT_OLD = new REFILTER_POLICY(1, "ACCEPT_OLD");
	public static readonly REFILTER_POLICY RE_FETCH = new REFILTER_POLICY(2, "RE_FETCH");

	internal REFILTER_POLICY(int __ordinal, string __name) : base(__ordinal, __name) { }
}

	private readonly REFILTER_POLICY refilterPolicy;

	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(FProxyFetchInProgress));

	private static readonly bool __staticInit1 = StaticInit1();

	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;

	}

	/** The key we are fetching */
	public readonly FreenetURI uri;
	/** The maximum size specified by the client */
	public readonly long maxSize;
	/** Fetcher */
	private readonly ClientGetter getter;
	/** Any request which is waiting for a progress screen or data.
	 * We may want to wake requests separately in future. */
	private readonly List<FProxyFetchWaiter> waiters;
	private readonly List<FProxyFetchResult> results;
	/** Gets notified with every change*/
	private readonly IList<IFProxyFetchListener> listener=JavaCollections.SynchronizedList(new List<IFProxyFetchListener>());
	/** The data, if we have it */
	private IBucket data;
	/** Creation time */
	private readonly long timeStarted;
	/** Finished? */
	private bool finished;
	/** Size, if known */
	private long size;
	/** MIME type, if known */
	private string mimeType;
	/** Gone to network? */
	private bool goneToNetwork;
	/** Total blocks */
	private int totalBlocks;
	/** Required blocks */
	private int requiredBlocks;
	/** Fetched blocks */
	private int fetchedBlocks;
	/** Failed blocks */
	private int failedBlocks;
	/** Fatally failed blocks */
	private int fatallyFailedBlocks;
	private int fetchedBlocksPreNetwork;
	/** Finalized the block set? */
	private bool finalizedBlocks;
	/** Fetch failed */
	private FetchException failed;
	private bool hasWaited;
	private bool hasNotifiedFailure;
	/** Last time the fetch was accessed from the fproxy end */
	private long lastTouched;
	internal FProxyFetchTracker tracker;
	/** Show even non-fatal failures for 5 seconds. Necessary for javascript to work,
	 * because it fetches the page and then reloads it if it isn't a progress update. */
	private long timeFailed;
	/** If this is set, then it can be removed instantly, doesn't need to wait for 30sec*/
	private bool requestImmediateCancel;
	private int fetched = 0;
	/** Stores the fetch context this class was created with*/
	private FetchContext fctx;
	private bool cancelled;
	private readonly IRequestClient rc;

	public FProxyFetchInProgress(FProxyFetchTracker tracker, FreenetURI key, long maxSize2, long identifier, ClientContext context, FetchContext fctx, IRequestClient rc, REFILTER_POLICY refilter) { this.requestImmediateCancel = false; this.cancelled = false;
		this.refilterPolicy = refilter;
		this.tracker = tracker;
		this.uri = key;
		this.maxSize = maxSize2;
		this.timeStarted = Java.CurrentTimeMillis();
		this.fctx = fctx;
        this.rc = rc;
		FetchContext alteredFctx = new FetchContext(fctx, FetchContext.IDENTICAL_MASK);
		alteredFctx.maxOutputLength = fctx.maxTempLength = maxSize;
		alteredFctx.eventProducer.AddEventListener(this);
		waiters = new List<FProxyFetchWaiter>();
		results = new List<FProxyFetchResult>();
		getter = new ClientGetter(this, uri, alteredFctx, FProxyToadlet.PRIORITY, null, null, null);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual FProxyFetchWaiter GetWaiter() {
		lastTouched = Java.CurrentTimeMillis();
		FProxyFetchWaiter waiter = new FProxyFetchWaiter(this);
		waiters.JAdd(waiter);
		return waiter;
	}

	public virtual FProxyFetchTracker GetTracker() {
		return tracker;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void AddCustomWaiter(FProxyFetchWaiter waiter){
		waiters.JAdd(waiter);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual FProxyFetchResult InnerGetResult(bool hasWaited) {
		lastTouched = Java.CurrentTimeMillis();
		FProxyFetchResult res;
		if(data != null)
			res = new FProxyFetchResult(this, data, mimeType, timeStarted, goneToNetwork, GetETA(), hasWaited);
		else {
			res = new FProxyFetchResult(this, mimeType, size, timeStarted, goneToNetwork,
					totalBlocks, requiredBlocks, fetchedBlocks, failedBlocks, fatallyFailedBlocks, finalizedBlocks, failed, GetETA(), hasWaited);
		}
		results.JAdd(res);
		if(data != null || failed != null) {
			res.SetFetchCount(fetched);
			fetched++;
		}
		return res;
	}

	public virtual void Start(ClientContext context) {
		try {
			if(!CheckCache(context))
				context.Start(getter);
		} catch (FetchException e) {
			lock (this) {
				this.failed = e;
				this.finished = true;
			}
		} catch (PersistenceDisabledException e) {
			// Impossible
			Logger.Error(this, "Failed to start: "+e);
			lock (this) {
				this.failed = new FetchException(FetchExceptionMode.INTERNAL_ERROR, e);
				this.finished = true;
			}
		}
	}

	/** Look up the key in the downloads queue.
	 * @return True if it was found and we don't need to start the request. */
	private bool CheckCache(ClientContext context) {
		// Fproxy uses lookupInstant() with mustCopy = false. I.e. it can reuse stuff unsafely. If the user frees it it's their fault.
		if(BogusUSK(context)) return false;
		CacheFetchResult result = context.downloadCache == null ? null : context.downloadCache.LookupInstant(uri, !fctx.filterData, false, null);
		if(result == null) return false;
		IBucket data = null;
		string mimeType = null;
		if((!fctx.filterData) && (!result.alreadyFiltered)) {
			if(fctx.overrideMIME == null || fctx.overrideMIME.JEquals(result.GetMimeType())) {
				// Works as-is.
				// Any time we re-use old content we need to remove the tracker because it may not remain available.
				tracker.RemoveFetcher(this);
				OnSuccess(result, null);
				return true;
			} else if(fctx.overrideMIME != null && !fctx.overrideMIME.JEquals(result.GetMimeType())) {
				// Change the MIME type.
				tracker.RemoveFetcher(this);
				OnSuccess(new FetchResult(new ClientMetadata(fctx.overrideMIME), result.AsBucket()), null);
				return true;
			}
		} else if(result.alreadyFiltered) {
			if(refilterPolicy == REFILTER_POLICY.RE_FETCH || !fctx.filterData) {
				// Can't use it.
				return false;
			} else if(fctx.filterData) {
				if(ShouldAcceptCachedFilteredData(fctx, result)) {
					if(refilterPolicy == REFILTER_POLICY.ACCEPT_OLD) {
						tracker.RemoveFetcher(this);
						OnSuccess(result, null);
						return true;
					} // else re-filter
				} else
					return false;
			} else {
				return false;
			}
		}
		data = result.AsBucket();
		mimeType = result.GetMimeType();
		if(mimeType == null || mimeType.JIsEmpty()) mimeType = DefaultMIMETypes.DEFAULT_MIME_TYPE;
		if(fctx.overrideMIME != null && !result.alreadyFiltered)
			mimeType = fctx.overrideMIME;
		else if(fctx.overrideMIME != null && !mimeType.JEquals(fctx.overrideMIME)) {
			// Doesn't work.
			return false;
		}
		string fullMimeType = mimeType;
		mimeType = ContentFilter.StripMIMEType(mimeType);
		FilterMIMEType type = ContentFilter.GetMIMEType(mimeType);
		if(type == null || ((!type.safeToRead) && type.readFilter == null)) {
			UnknownContentTypeException e = new UnknownContentTypeException(mimeType);
			data.Free();
			OnFailure(new FetchException(e.GetFetchErrorCode(), data.Size(), e, mimeType), null);
			return true;
		} else if(type.safeToRead) {
			tracker.RemoveFetcher(this);
			OnSuccess(new FetchResult(new ClientMetadata(mimeType), data), null);
			return true;
		} else {
			// Try to filter it.
			IBucket output = null;
			Stream @is = null;
			Stream os = null;
			try {
				output = context.tempBucketFactory.MakeBucket(-1);
				@is = data.GetInputStream();
				os = output.GetOutputStream();
				ContentFilter.Filter(@is, os, fullMimeType, uri.ToURI("/"), fctx.GetSchemeHostAndPort(), null, null, fctx.charset, context.linkFilterExceptionProvider);
				@is.Close();
				@is = null;
				os.Close();
				os = null;
				// Since we are not re-using the data bucket, we can happily stay in the FProxyFetchTracker.
				this.OnSuccess(new FetchResult(new ClientMetadata(fullMimeType), output), null);
				output = null;
				return true;
			} catch (IOException e) {
				Logger.Normal(this, "Failed filtering coalesced data in fproxy");
				// Failed. :|
				// Let it run normally.
				return false;
			} catch (URISyntaxException e) {
				Logger.Error(this, "Impossible: "+e, e);
				return false;
			} finally {
				Closer.Close(@is);
				Closer.Close(os);
				Closer.Close(output);
				Closer.Close(data);
			}
		}
	}

	/** If the key is a USK and a) we are requested to do an exhaustive search, or b)
	 * there is a later version, then we can't use the download queue as a cache.
	 * @return True if we can't use the download queue, false if we can. */
	private bool BogusUSK(ClientContext context) {
		if(!uri.IsUSK()) return false;
		long edition = uri.GetSuggestedEdition();
		if(edition < 0)
			return true; // Need to do the fetch.
		USK usk;
		try {
			usk = USK.Create(uri);
		} catch (MalformedURLException e) {
			return false; // Will fail later.
		}
		long ret = context.uskManager.LookupKnownGood(usk);
		if(ret == -1) return false;
		return ret > edition;
	}

	private bool ShouldAcceptCachedFilteredData(FetchContext fctx,
			CacheFetchResult result) {
		// FIXME allow the charset if it's the same
		if(fctx.charset != null) return false;
		if(fctx.overrideMIME == null) {
			return true;
		} else {
			string finalMIME = result.GetMimeType();
			if(fctx.overrideMIME.JEquals(finalMIME))
				return true;
			else if(ContentFilter.StripMIMEType(finalMIME).JEquals(fctx.overrideMIME) && fctx.charset == null)
				return true;
			// FIXME we could make this work in a few more cases... it doesn't matter much though as usually people don't override the MIME type!
		}
		return false;
	}

	public virtual void Receive(IClientEvent ce, ClientContext context) {
		try{
			if(ce is SplitfileProgressEvent) {
				SplitfileProgressEvent split = (SplitfileProgressEvent) ce;
				lock (this) {
					int oldReq = requiredBlocks - (fetchedBlocks + failedBlocks + fatallyFailedBlocks);
					totalBlocks = split.totalBlocks;
					fetchedBlocks = split.succeedBlocks;
					requiredBlocks = split.minSuccessfulBlocks;
					failedBlocks = split.failedBlocks;
					fatallyFailedBlocks = split.fatallyFailedBlocks;
					finalizedBlocks = split.finalizedTotal;
					int req = requiredBlocks - (fetchedBlocks + failedBlocks + fatallyFailedBlocks);
					if(!(req > 1024 && oldReq <= 1024)) return;
				}
			} else if(ce is SendingToNetworkEvent) {
				lock (this) {
					if(goneToNetwork) return;
					goneToNetwork = true;
					fetchedBlocksPreNetwork = fetchedBlocks;
				}
			} else if(ce is ExpectedMIMEEvent) {
				lock (this) {
					this.mimeType = ((ExpectedMIMEEvent)ce).expectedMIMEType;
				}
				if(!goneToNetwork) return;
			} else if(ce is ExpectedFileSizeEvent) {
				lock (this) {
					this.size = ((ExpectedFileSizeEvent)ce).expectedSize;
				}
				if(!goneToNetwork) return;
			} else return;
			WakeWaiters(false);
		}finally{
			foreach (IFProxyFetchListener l in new List<IFProxyFetchListener>(listener)){
				l.OnEvent();
			}
		}
	}

	private void WakeWaiters(bool finished) {
		FProxyFetchWaiter[] waiting;
		lock (this) {
			waiting = waiters.JToArray<FProxyFetchWaiter>();
		}
		foreach (FProxyFetchWaiter w in waiting) {
			w.WakeUp(finished);
		}
		if(finished==true){
			foreach (IFProxyFetchListener l in new List<IFProxyFetchListener>(listener)){
				l.OnEvent();
			}
		}
	}

	public virtual void OnFailure(FetchException e, ClientGetter state) {
		lock (this) {
			this.failed = e;
			this.finished = true;
			this.timeFailed = Java.CurrentTimeMillis();
		}
		WakeWaiters(true);
	}

	public virtual void OnSuccess(FetchResult result, ClientGetter state) {
		IBucket droppedData = null;
		lock (this) {
			if(cancelled)
				droppedData = result.AsBucket();
			else
				this.data = result.AsBucket();
			this.mimeType = result.GetMimeType();
			this.finished = true;
		}
		WakeWaiters(true);
		if(droppedData != null)
			droppedData.Free();
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool HasData() {
		return data != null;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool Finished() {
		return finished;
	}

	public virtual void Close(FProxyFetchWaiter waiter) {
		lock (this) {
			waiters.JRemove(waiter);
			if(!results.JIsEmpty()) return;
			if(!waiters.JIsEmpty()) return;
		}
		tracker.QueueCancel(this);
	}

	/** Keep for 30 seconds after last access */
	internal static readonly long LIFETIME = ((long)(30) * 1000);

	/** Caller should take the lock on FProxyToadlet.fetchers, then call this
	 * function, if it returns true then finish the cancel outside the lock.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool CanCancel() {
		if(!waiters.JIsEmpty()) return false;
		if(!results.JIsEmpty()) return false;
		if(!listener.JIsEmpty()) return false;
		if(lastTouched + LIFETIME >= Java.CurrentTimeMillis() && !requestImmediateCancel) {
			if(logMINOR) Logger.Minor(this, "Not able to cancel for "+this+" : "+uri+" : "+maxSize);
			return false;
		}
		if(logMINOR) Logger.Minor(this, "Can cancel for "+this+" : "+uri+" : "+maxSize);
		return true;
	}

	/** Finish the cancel process, freeing the data if necessary. The fetch
	 * must have been removed from the tracker already, so it won't be reused. */
	public virtual void FinishCancel() {
		if(logMINOR) Logger.Minor(this, "Finishing cancel for "+this+" : "+uri+" : "+maxSize);
		try {
			getter.Cancel(tracker.context);
		} catch (Exception t) {
			// Ensure we get to the next bit
			Logger.Error(this, "Failed to cancel: "+t, t);
		}
		IBucket d;
		lock (this) {
			d = data;
			cancelled = true;
		}
		if(d != null) {
			try {
				d.Free();
			} catch (Exception t) {
				// Ensure we get to the next bit
				Logger.Error(this, "Failed to free: "+t, t);
			}
		}
	}

	public virtual void Close(FProxyFetchResult result) {
		lock (this) {
			results.JRemove(result);
			if(!results.JIsEmpty()) return;
			if(!waiters.JIsEmpty()) return;
		}
		tracker.QueueCancel(this);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetETA() {
		if(!goneToNetwork) return -1;
		if(requiredBlocks <= 0) return -1;
		if(fetchedBlocks >= requiredBlocks) return -1;
		if(fetchedBlocks - fetchedBlocksPreNetwork < 5) return -1;
		return ((Java.CurrentTimeMillis() - timeStarted) * (requiredBlocks - fetchedBlocksPreNetwork)) / (fetchedBlocks - fetchedBlocksPreNetwork);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool NotFinishedOrFatallyFinished() {
		if(data == null && failed == null) return true;
		if(failed != null && failed.IsFatal()) return true;
		if(failed != null && !hasNotifiedFailure) {
			hasNotifiedFailure = true;
			return true;
		}
		if(failed != null && (Java.CurrentTimeMillis() - timeFailed < 1000 || fetched < 2)) // Once for javascript and once for the user when it re-pulls.
			return true;
		return false;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool HasNotifiedFailure() {
		return true;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool HasWaited() {
		return hasWaited;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void SetHasWaited() {
		hasWaited = true;
	}

	/** Adds a listener that will be notified when a change occurs to this fetch
	 * @param listener - The listener to be added*/
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void AddListener(IFProxyFetchListener listener){
		if(logMINOR){
			Logger.Minor(this,"Registered listener:"+listener);
		}
		this.listener.JAdd(listener);
	}

	/** Removes a listener
	 * @param listener - The listener to be removed*/
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void RemoveListener(IFProxyFetchListener listener){
		if(logMINOR){
			Logger.Minor(this,"Removed listener:"+listener);
		}
		this.listener.JRemove(listener);
		if(logMINOR){
			Logger.Minor(this,"can cancel now?:"+CanCancel());
		}
	}

	/** Allows the fetch to be removed immediately*/
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void RequestImmediateCancel(){
		requestImmediateCancel=true;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long LastTouched() {
		return lastTouched;
	}

	public virtual bool FetchContextEquivalent(FetchContext context) {
		if(this.fctx.filterData != context.filterData) return false;
		if(this.fctx.maxOutputLength != context.maxOutputLength) return false;
		if(this.fctx.maxTempLength != context.maxTempLength) return false;
		if(this.fctx.charset == null && context.charset != null) return false;
		if(this.fctx.charset != null && !this.fctx.charset.JEquals(context.charset)) return false;
		if(this.fctx.overrideMIME == null && context.overrideMIME != null) return false;
		if(this.fctx.overrideMIME != null && !this.fctx.overrideMIME.JEquals(context.overrideMIME)) return false;
		return true;
	}

    public virtual void OnResume(ClientContext context) {
        throw new NotSupportedException(); // Not persistent.
    }

    public virtual IRequestClient GetRequestClient() {
        return rc;
    }


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }


			public override void ShouldUpdate() {
			}
		
	}
}
