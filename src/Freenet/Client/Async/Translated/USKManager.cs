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
 * Tracks the latest version of every known USK.
 * Also does auto-updates.
 * 
 * Note that this is a transient class. It is not stored in the database. All fetchers and subscriptions are likewise transient.
 * 
 * Plugin authors: Don't construct it yourself, get it from ClientContext from NodeClientCore.
 */
public class USKManager {

	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(USKManager));
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(USKManager));

	internal static IRequestClient rcRT = new RequestClientBuilder().RealTime().Build();

	internal static IRequestClient rcBulk = new RequestClientBuilder().Build();

	
	/** Latest version successfully fetched by blanked-edition-number USK */
	IDictionary<USK, long> latestKnownGoodByClearUSK;
	
	/** Latest SSK slot known to be by the author by blanked-edition-number USK */
	IDictionary<USK, long> latestSlotByClearUSK;
	
	/** Subscribers by clear USK */
	IDictionary<USK, IUSKCallback[]> subscribersByClearUSK;
	
	/** Backgrounded USKFetchers by USK. These have pollForever=true and are only
	 * created when subscribe(,true) is called. */
	IDictionary<USK, USKFetcher> backgroundFetchersByClearUSK;
	
	/** Temporary fetchers, started when a USK (with a positive edition number) is 
	 * fetched. These have pollForever=false. Keyed by the clear USK, i.e. one per 
	 * USK, not one per {USK, start edition}, unlike fetchersByUSK. */
	LRUMap<USK, USKFetcher> temporaryBackgroundFetchersLRU;
	
	/** Temporary fetchers where we have been asked to prefetch content. We track
	 * the time we last had a new last-slot, so that if there is no new last-slot
	 * found in 60 seconds, we start prefetching. We delete the entry when the 
	 * fetcher finishes.
	 * FIXME this should be TreeMap-based to prevent hash collision DoS'es.
	 * But we also need it to be weak ... how to implement?
	 */
	JavaWeakHashMap<USK, long> temporaryBackgroundFetchersPrefetch;
	
	internal FetchContext backgroundFetchContext;
	internal FetchContext backgroundFetchContextIgnoreDBR;
	/** This one actually fetches data */
	internal FetchContext realFetchContext;
	
	internal IExecutor executor;
	
	private ClientContext context;
	
	public USKManager(NodeClientCore core) { this.prefetchChecker = new Runnable(() => {
			if(logDEBUG) Logger.Debug(this, "Running prefetch checker...");
			List<USK> toFetch = null;
			long now = Java.CurrentTimeMillis();
			bool empty = true;
			lock (this) {
				List<USK> resetCounters = new List<USK>();
				foreach (KeyValuePair<USK, long> entry in temporaryBackgroundFetchersPrefetch) {
					empty = false;
					if(entry.GetValue() > 0 && now - entry.GetValue() >= PREFETCH_DELAY) {
						if(toFetch == null)
							toFetch = new List<USK>();
						USK clear = entry.GetKey();
						long l = LookupLatestSlot(clear);
						if(LookupKnownGood(clear) < l)
							toFetch.JAdd(clear.Copy(l));
						resetCounters.Add(entry.Key); // Reset counter until new data comes in
					} else {
						if(logMINOR) Logger.Minor(this, "Not prefetching: "+entry.GetKey()+" : "+entry.GetValue());
					}
				}
				foreach (USK k in resetCounters) temporaryBackgroundFetchersPrefetch.JPut(k, -1L);
			}
			if(toFetch == null) return;
			foreach (USK key in toFetch) {
				long l = key.suggestedEdition;
				if(logMINOR) Logger.Minor(this, "Prefetching content for background fetch for edition "+l+" on "+key);
				FetchContext fctx = new FetchContext(realFetchContext, FetchContext.IDENTICAL_MASK);
				ClientGetter get = new ClientGetter(Anon.Of(new Anon_ClientGetCallback(), __a => { __a.onFailure_ = (e, state) => {
						if(e.newURI != null) {
							if(logMINOR) Logger.Minor(__a, "Prefetch succeeded with redirect for "+key);
							UpdateKnownGood(key, l, context);
							return;
						} else {
							if(logMINOR) Logger.Minor(__a, "Prefetch failed later: "+e+" for "+key, e);
							// Ignore
						}
					}; __a.onSuccess_ = (result, state) => {
						if(logMINOR) Logger.Minor(__a, "Prefetch succeeded for "+key);
						result.AsBucket().Free();
						UpdateKnownGood(key, l, context);
					}; __a.onResume_ = (context) => {
                        // Do nothing. Not persistent.
                    }; __a.getRequestClient_ = () => {
                        return rcBulk;
                    }; }), key.GetURI().SskForUSK() /* FIXME add getSSKURI() */, fctx, RequestStarter.UPDATE_PRIORITY_CLASS, new NullBucket(), null, null);
				try {
					get.Start(context);
				} catch (FetchException e) {
					if(logMINOR) Logger.Minor(this, "Prefetch failed: "+e, e);
					// Ignore
				}
			}
			if(!empty)
				SchedulePrefetchChecker();
		});
		var clientEvents = new SimpleEventProducer();
		long maxLen = Freenet.Clients.Http.FProxyToadlet.MAX_LENGTH_NO_PROGRESS;
		backgroundFetchContext = HighLevelSimpleClientImpl.MakeDefaultFetchContext(maxLen, maxLen, core.tempBucketFactory, clientEvents);
		backgroundFetchContext.followRedirects = false;
		backgroundFetchContextIgnoreDBR = backgroundFetchContext.Clone();
		backgroundFetchContextIgnoreDBR.ignoreUSKDatehints = true;
		realFetchContext = HighLevelSimpleClientImpl.MakeDefaultFetchContext(maxLen, maxLen, core.tempBucketFactory, clientEvents);
		// Performance: I'm pretty sure there is no spatial locality in the underlying data, so it's okay to use the FAST_COMPARATOR here.
		// That is, even if two USKs are by the same author, they won't necessarily be updated or polled at the same time.
		latestKnownGoodByClearUSK = new JavaTreeMap<USK, long>(USK.FAST_COMPARATOR);
		latestSlotByClearUSK = new JavaTreeMap<USK, long>(USK.FAST_COMPARATOR);
		subscribersByClearUSK = new JavaTreeMap<USK, IUSKCallback[]>(USK.FAST_COMPARATOR);
		backgroundFetchersByClearUSK = new JavaTreeMap<USK, USKFetcher>(USK.FAST_COMPARATOR);
		temporaryBackgroundFetchersLRU = LRUMap<USK, USKFetcher>.CreateSafeMap(USK.FAST_COMPARATOR);
		temporaryBackgroundFetchersPrefetch = new JavaWeakHashMap<USK, long>();
		executor = core.GetExecutor();
	}

	public virtual void Init(ClientContext context) {
		this.context = context;
	}

	/**
	 * Look up the latest known working version of the given USK.
	 * @return The latest known edition number, or -1.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long LookupKnownGood(USK usk) {
		long l = latestKnownGoodByClearUSK.JGet(usk.ClearCopy());
		if(l != null)
			return l;
		else return -1;
	}

	/**
	 * Look up the latest SSK slot, whether the data it links to has been successfully
	 * fetched or not, of the given USK.
	 * @return The latest known edition number, or -1.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long LookupLatestSlot(USK usk) {
		long l = latestSlotByClearUSK.JGet(usk.ClearCopy());
		if(l != null)
			return l;
		else return -1;
	}

	public virtual USKFetcherTag GetFetcher(USK usk, FetchContext ctx, bool keepLast, bool persistent, bool realTime, 
			IUSKFetcherCallback callback, bool ownFetchContext, ClientContext context, bool checkStoreOnly) {
		return USKFetcherTag.Create(usk, callback, persistent, realTime, ctx, keepLast, 0, ownFetchContext, checkStoreOnly || ctx.localRequestOnly);
	}

	internal virtual USKFetcher GetFetcher(USK usk, FetchContext ctx,
			ClientRequester requester, bool keepLastData, bool checkStoreOnly) {
		return new USKFetcher(usk, this, ctx, requester, 3, false, keepLastData, checkStoreOnly);
	}
	
	public virtual USKFetcherTag GetFetcherForInsertDontSchedule(USK usk, short prioClass, IUSKFetcherCallback cb, IRequestClient client, ClientContext context, bool persistent, bool ignoreUSKDatehints) {
		FetchContext fctx = ignoreUSKDatehints ? backgroundFetchContextIgnoreDBR : backgroundFetchContext;
		return GetFetcher(usk, persistent ? new FetchContext(fctx, FetchContext.IDENTICAL_MASK) : fctx, true, client.Persistent(), client.RealTimeFlag(), cb, true, context, false);
	}
	
	/**
	 * A non-authoritative hint that a specific edition *might* exist. At the moment,
	 * we just fetch the block. We do not fetch the contents, and it is possible that
	 * USKFetcher's are also fetching the block. FIXME would it be more efficient to
	 * pass it along to a USKFetcher?
	 * @param usk
	 * @param edition
	 * @param context
	 */
	public virtual void HintUpdate(USK usk, long edition, ClientContext context) {
		if(edition < LookupLatestSlot(usk)) return;
		FreenetURI uri = usk.Copy(edition).GetURI().SskForUSK();
		ClientGetter get = new ClientGetter(new NullClientCallback(rcBulk), uri, new FetchContext(backgroundFetchContext, FetchContext.IDENTICAL_MASK), RequestStarter.UPDATE_PRIORITY_CLASS, new NullBucket(), null, null);
		try {
			get.Start(context);
		} catch (FetchException e) {
			// Ignore
		}
	}

	public virtual void HintUpdate(FreenetURI uri, ClientContext context) {
		HintUpdate(uri, context, RequestStarter.UPDATE_PRIORITY_CLASS);
	}
	
	/**
	 * A non-authoritative hint that a specific edition *might* exist. At the moment,
	 * we just fetch the block. We do not fetch the contents, and it is possible that
	 * USKFetcher's are also fetching the block. FIXME would it be more efficient to
	 * pass it along to a USKFetcher?
	 * @param context
	 * @throws MalformedURLException If the uri passed in is not a USK.
	 */
	public virtual void HintUpdate(FreenetURI uri, ClientContext context, short priority) {
		if(uri.GetSuggestedEdition() < LookupLatestSlot(USK.Create(uri))) {
			if(logMINOR) Logger.Minor(this, "Ignoring hint because edition is "+uri.GetSuggestedEdition()+" but latest is "+LookupLatestSlot(USK.Create(uri)));
			return;
		}
		uri = uri.SskForUSK();
		if(logMINOR) Logger.Minor(this, "Doing hint fetch for "+uri);
		ClientGetter get = new ClientGetter(new NullClientCallback(rcBulk), uri, new FetchContext(backgroundFetchContext, FetchContext.IDENTICAL_MASK), priority, new NullBucket(), null, null);
		try {
			get.Start(context);
		} catch (FetchException e) {
			if(logMINOR) Logger.Minor(this, "Cannot start hint fetch for "+uri+" : "+e, e);
			// Ignore
		}
	}
	
	public interface IHintCallback {

		/** The SSK block exists. The USK tracker will have been updated. We 
		 * did not try to fetch the rest of the key.
		 * @param origURI The original FreenetURI object.
		 * @param token The token object passed in by the caller.
		 */
		internal void Success(FreenetURI origURI, object token);

		/** The SSK block does not exist. We got a DNF, DNF with RecentlyFailed,
		 * check store only and it wasn't in the datastore etc.
		 * @param origURI The original FreenetURI object.
		 * @param token The token object passed in by the caller.
		 * @param e The exception.
		 */
		internal void Dnf(FreenetURI origURI, object token, FetchException e);

		/** Some other error. We don't necessarily know that it doesn't exist. 
		 * @param origURI The original FreenetURI object.
		 * @param token The token object passed in by the caller.
		 * @param e The exception.
		 */
		internal void Failed(FreenetURI origURI, object token, FetchException e);
		
	}
	
	/** Simply check whether the block exists, in such a way that we don't fetch
	 * the full content. If it does exist then the USK tracker, and therefore 
	 * any fetchers, will be updated. You can pass either an SSK or a USK. */
	public virtual void HintCheck(FreenetURI uri, object token, ClientContext context, short priority, IHintCallback cb) {
		FreenetURI origURI = uri;
		if(uri.IsUSK()) uri = uri.SskForUSK();
		if(logMINOR) Logger.Minor(this, "Doing hint fetch for "+uri);
		ClientGetter get = new ClientGetter(Anon.Of(new Anon_ClientGetCallback(), __a => { __a.onSuccess_ = (result, state) => {
				cb.Success(origURI, token);
			}; __a.onFailure_ = (e, state) => {
				if(e.IsDataFound())
					cb.Success(origURI, token);
				else if(e.IsDNF())
					cb.Dnf(origURI, token, e);
				else
					cb.Failed(origURI, token, e);
			}; __a.onResume_ = (context) => {
                // Do nothing.
            }; __a.getRequestClient_ = () => {
                return rcBulk;
            }; }), uri, new FetchContext(backgroundFetchContext, FetchContext.IDENTICAL_MASK), priority, new NullBucket(), null, null);
		try {
			get.Start(context);
		} catch (FetchException e) {
			if(logMINOR) Logger.Minor(this, "Cannot start hint fetch for "+uri+" : "+e, e);
			if(e.IsDataFound())
				cb.Success(origURI, token);
			else if(e.IsDNF())
				cb.Dnf(origURI, token, e);
			else
				cb.Failed(origURI, token, e);
		}
	}

	public virtual void StartTemporaryBackgroundFetcher(USK usk, ClientContext context, FetchContext fctx, bool prefetchContent, bool realTimeFlag) {
		USK clear = usk.ClearCopy();
		USKFetcher sched = null;
		List<USKFetcher> toCancel = null;
		lock (this) {
//			int x = 0;
//			for(USK key: backgroundFetchersByClearUSK.keySet()) {
//				System.err.println("Fetcher "+x+": "+key);
//				x++;
//			}
			USKFetcher f = temporaryBackgroundFetchersLRU.JGet(clear);
			if(f == null) {
				f = new USKFetcher(usk, this, fctx.ignoreUSKDatehints ? backgroundFetchContextIgnoreDBR : backgroundFetchContext, new USKFetcherWrapper(usk, RequestStarter.UPDATE_PRIORITY_CLASS, realTimeFlag ? rcRT : rcBulk), 3, false, false, false);
				sched = f;
				temporaryBackgroundFetchersLRU.Push(clear, f);
			} else {
				f.AddHintEdition(usk.suggestedEdition);
			}
			if(prefetchContent) {
				long fetchTime = -1;
				// If nothing in 60 seconds, try fetching the last known slot.
				long slot = LookupLatestSlot(clear);
				long good = LookupKnownGood(clear);
				if(slot > -1 && good != slot)
					fetchTime = Java.CurrentTimeMillis();
				temporaryBackgroundFetchersPrefetch.JPut(clear, fetchTime);
				if(logMINOR) Logger.Minor(this, "Prefetch: set "+fetchTime+" for "+clear);
				SchedulePrefetchChecker();
			}
			temporaryBackgroundFetchersLRU.Push(clear, f);
			while(temporaryBackgroundFetchersLRU.Size() > NodeClientCore.GetMaxBackgroundUSKFetchers()) {
				USKFetcher fetcher = temporaryBackgroundFetchersLRU.PopValue();
				temporaryBackgroundFetchersPrefetch.JRemove(fetcher.GetOriginalUSK().ClearCopy());
				if(!fetcher.HasSubscribers()) {
					if(toCancel == null) toCancel = new List<USKFetcher>(2);
					toCancel.JAdd(fetcher);
				} else {
					if(logMINOR)
						Logger.Minor(this, "Allowing temporary background fetcher to continue as it has subscribers... "+fetcher);
				}
			}
		}
		List<USKFetcher> cancelled = toCancel;
		USKFetcher scheduleMe = sched;
		// This is just a prefetching method. so it should not unnecessarily delay the parent, nor should it take important locks.
		// So we should do the actual schedule/cancels off-thread.
		// However, the above is done on-thread because a lot of the time it will already be running.
		if(cancelled != null || sched != null) {
			executor.Execute(new Runnable(() => {
					if(cancelled != null) {
						for(int i=0;i<cancelled.Size();i++) {
							USKFetcher fetcher = cancelled.JGet(i);
							fetcher.Cancel(this.context);
						}
					}
					if(scheduleMe != null) scheduleMe.Schedule(this.context);
				}));
		}
	}
	
	internal static readonly long PREFETCH_DELAY = ((long)(60) * 1000);
	
	private void SchedulePrefetchChecker() {
		context.ticker.QueueTimedJob(prefetchChecker, "Check for USKs to prefetch", PREFETCH_DELAY, false, true);
	}
	
	private readonly Runnable prefetchChecker;

	internal virtual void UpdateKnownGood(USK origUSK, long number, ClientContext context) {
		if(logMINOR) Logger.Minor(this, "Updating (known good) "+origUSK.GetURI()+" : "+number);
		USK clear = origUSK.ClearCopy();
		IUSKCallback[] callbacks;
		bool newSlot = false;
		lock (this) {
			long l = latestKnownGoodByClearUSK.JGet(clear);
			if(logMINOR) Logger.Minor(this, "Old known good: "+l);
			if((l == null) || (number > l)) {
				l = number;
				latestKnownGoodByClearUSK.JPut(clear, l);
				if(logMINOR) Logger.Minor(this, "Put "+number);
			} else
				return; // If it's in KnownGood, it will also be in Slot
			
			l = latestSlotByClearUSK.JGet(clear);
			if(logMINOR) Logger.Minor(this, "Old slot: "+l);
			if((l == null) || (number > l)) {
				l = number;
				latestSlotByClearUSK.JPut(clear, l);
				if(logMINOR) Logger.Minor(this, "Put "+number);
				newSlot = true;
			} 
			
			callbacks = subscribersByClearUSK.JGet(clear);
		}
		if(callbacks != null) {
			// Run off-thread, because of locking, and because client callbacks may take some time
					USK usk = origUSK.Copy(number);
					bool newSlotToo = newSlot;
					foreach (IUSKCallback callback in callbacks)
						context.GetMainExecutor().Execute(new Runnable(() => {
								callback.OnFoundEdition(number, usk, // non-persistent
										context, false, (short)-1, null, true, newSlotToo);
							}), "USKManager callback executor for " +callback);
				}
	}
	
	internal virtual void UpdateSlot(USK origUSK, long number, ClientContext context) {
		if(logMINOR) Logger.Minor(this, "Updating (slot) "+origUSK.GetURI()+" : "+number);
		USK clear = origUSK.ClearCopy();
		IUSKCallback[] callbacks;
		lock (this) {
			long l = latestSlotByClearUSK.JGet(clear);
			if(logMINOR) Logger.Minor(this, "Old slot: "+l);
			if((l == null) || (number > l)) {
				l = number;
				latestSlotByClearUSK.JPut(clear, l);
				if(logMINOR) Logger.Minor(this, "Put "+number);
			} else
				return;
			
			callbacks = subscribersByClearUSK.JGet(clear);
			if(temporaryBackgroundFetchersPrefetch.ContainsKey(clear)) {
				temporaryBackgroundFetchersPrefetch.JPut(clear, Java.CurrentTimeMillis());
				SchedulePrefetchChecker();
			}
		}
		if(callbacks != null) {
			// Run off-thread, because of locking, and because client callbacks may take some time
					USK usk = origUSK.Copy(number);
					foreach (IUSKCallback callback in callbacks)
						context.GetMainExecutor().Execute(new Runnable(() => {
								callback.OnFoundEdition(number, usk, // non-persistent
										context, false, (short)-1, null, false, false);
							}), "USKManager callback executor for " +callback);
				}
	}
	
	/** Subscribe to a given USK, and poll it in the background, but only 
	 * report new editions when we've been through a round and are confident 
	 * that we won't find more in the near future. Note that it will ignore
	 * KnownGood, it only cares about latest slot.
	 * @return The proxy object which was actually subscribed. The caller MUST
	 * record this and pass it in to unsubscribe() when unsubscribing.  
	 * */
	public virtual USKSparseProxyCallback SubscribeSparse(USK origUSK, IUSKCallback cb, bool ignoreUSKDatehints, IRequestClient client) {
		USKSparseProxyCallback proxy = new USKSparseProxyCallback(cb, origUSK);
		Subscribe(origUSK, proxy, true, ignoreUSKDatehints, client);
		return proxy;
	}
	
	public virtual USKSparseProxyCallback SubscribeSparse(USK origUSK, IUSKCallback cb, IRequestClient client) {
		return SubscribeSparse(origUSK, cb, false, client);
	}
	
	/**
	 * Subscribe to a given USK. Callback will be notified when it is
	 * updated. Note that this does not imply that the USK will be
	 * checked on a regular basis, unless runBackgroundFetch=true.
	 */
	public virtual void Subscribe(USK origUSK, IUSKCallback cb, bool runBackgroundFetch, bool ignoreUSKDatehints, IRequestClient client) {
		if(logMINOR) Logger.Minor(this, "Subscribing to "+origUSK+" for "+cb);
		if(client.Persistent()) throw new NotSupportedException("USKManager subscriptions cannot be persistent");
		USKFetcher sched = null;
		long ed = origUSK.suggestedEdition;
		if(ed < 0) {
			Logger.Error(this, "Subscribing to USK with negative edition number: "+ed);
			ed = -ed;
		}
		long curEd;
		curEd = LookupLatestSlot(origUSK);
		long goodEd;
		goodEd = LookupKnownGood(origUSK);
		lock (this) {
			USK clear = origUSK.ClearCopy();
			IUSKCallback[] callbacks = subscribersByClearUSK.JGet(clear);
			if(callbacks == null) {
				callbacks = new IUSKCallback[] { cb };
			} else {
				bool mustAdd = true;
				foreach (IUSKCallback callback in callbacks) {
					if(callback == cb) {
						// Already subscribed.
						// But it may still be waiting for the callback.
						if(!(curEd > ed || goodEd > ed)) return;
						mustAdd = false;
					}
				}
				if(mustAdd) {
					callbacks = JavaArrays.CopyOf(callbacks, callbacks.Length+1);
					callbacks[callbacks.Length-1] = cb;
				}
			}
			subscribersByClearUSK.JPut(clear, callbacks);
			if(runBackgroundFetch) {
				USKFetcher f = backgroundFetchersByClearUSK.JGet(clear);
				if(f == null) {
					f = new USKFetcher(origUSK, this, ignoreUSKDatehints ? backgroundFetchContextIgnoreDBR : backgroundFetchContext, new USKFetcherWrapper(origUSK, RequestStarter.UPDATE_PRIORITY_CLASS, client), 3, true, false, false);
					sched = f;
					backgroundFetchersByClearUSK.JPut(clear, f);
				}
				f.AddSubscriber(cb, origUSK.suggestedEdition);
			}
		}
		if(goodEd > ed)
			cb.OnFoundEdition(goodEd, origUSK.Copy(curEd), context, false, (short)-1, null, true, curEd > ed);
		else if(curEd > ed)
			cb.OnFoundEdition(curEd, origUSK.Copy(curEd), context, false, (short)-1, null, false, false);
		USKFetcher fetcher = sched;
		if(fetcher != null) {
			executor.Execute(new Runnable(() => {
					if(logMINOR) Logger.Minor(this, "Starting "+fetcher);
					fetcher.Schedule(context);
				}), "USKManager.schedule for "+fetcher);
		}
	}
	
	public virtual void Subscribe(USK origUSK, IUSKCallback cb, bool runBackgroundFetch, IRequestClient client) {
		Subscribe(origUSK, cb, runBackgroundFetch, false, client);
	}
	
	public virtual void Unsubscribe(USK origUSK, IUSKCallback cb) {
		USKFetcher toCancel = null;
		lock (this) {
			USK clear = origUSK.ClearCopy();
			IUSKCallback[] callbacks = subscribersByClearUSK.JGet(clear);
			if(callbacks == null){ // maybe we should throw something ? shall we allow multiple unsubscriptions ?
				if(logMINOR) Logger.Minor(this, "No longer subscribed");
				return;
			}
			int j=0;
			foreach (IUSKCallback c in callbacks) {
				if((c != null) && (c != cb)) {
					callbacks[j++] = c;
				}
			}
			IUSKCallback[] newCallbacks = JavaArrays.CopyOf(callbacks, j);
			if(newCallbacks.Length > 0)
				subscribersByClearUSK.JPut(clear, newCallbacks);
			else{
				subscribersByClearUSK.JRemove(clear);
			}
			USKFetcher f = backgroundFetchersByClearUSK.JGet(clear);
			if(f != null) {
				f.RemoveSubscriber(cb, context);
				if(!f.HasSubscribers()) {
						toCancel = f;
						backgroundFetchersByClearUSK.JRemove(clear);
				}
			}
			// Temporary background fetchers run once and then die.
			// They do not care about callbacks.
		}
		if(toCancel != null) {
			toCancel.Cancel(context);
		} else {
			if(logMINOR) Logger.Minor(this, "Not found unsubscribing: "+cb+" for "+origUSK);
		}
	}

	/**
	 * Subscribe to a USK. When it is updated, the content will be fetched (subject to the limits in fctx),
	 * and returned to the callback. If we are asked to do a background fetch, we will only fetch editions
	 * when we are fairly confident there are no more to fetch.
	 * @param origUSK The USK to poll.
	 * @param cb Callback, called when we have downloaded a new key.
	 * @param runBackgroundFetch If true, start a background fetcher for the key, which will run
	 * forever until we unsubscribe. Note that internally we use subscribeSparse() in this case,
	 * i.e. we will only download editions which we are confident about.
	 * @param fctx Fetcher context for actually fetching the keys. Not used by the USK polling.
	 * @param prio Priority for fetching the content (see constants in RequestScheduler).
	 * @return
	 */
	public virtual USKRetriever SubscribeContent(USK origUSK, IUSKRetrieverCallback cb, bool runBackgroundFetch, FetchContext fctx, short prio, IRequestClient client) {
		USKRetriever ret = new USKRetriever(fctx, prio, client, cb, origUSK);
		IUSKCallback toSub = ret;
		if(logMINOR) Logger.Minor(this, "Subscribing to "+origUSK+" for "+cb);
		if(runBackgroundFetch) {
			USKSparseProxyCallback proxy = new USKSparseProxyCallback(ret, origUSK);
			ret.SetProxy(proxy);
			toSub = proxy;
		}
		Subscribe(origUSK, toSub, runBackgroundFetch, fctx.ignoreUSKDatehints, client);
		return ret;
	}
	
	/**
	 * Subscribe to a USK with a custom FetchContext. This is "off the books",
	 * i.e. the background fetcher isn't started by subscribe().
	 */
	public virtual USKRetriever SubscribeContentCustom(USK origUSK, IUSKRetrieverCallback cb, FetchContext fctx, short prio, IRequestClient client) {
		USKRetriever ret = new USKRetriever(fctx, prio, client, cb, origUSK);
		IUSKCallback toSub = ret;
		if(logMINOR) Logger.Minor(this, "Subscribing to "+origUSK+" for "+cb);
		USKSparseProxyCallback proxy = new USKSparseProxyCallback(ret, origUSK);
		ret.SetProxy(proxy);
		toSub = proxy;
		/* runBackgroundFetch=false -> ignoreUSKDatehints unused */
		Subscribe(origUSK, toSub, false, client);
		USKFetcher f = new USKFetcher(origUSK, this, fctx, new USKFetcherWrapper(origUSK, prio, client), 3, true, false, false);
		ret.SetFetcher(f);
		return ret;
	}
	
	public virtual void UnsubscribeContent(USK origUSK, USKRetriever ret, bool runBackgroundFetch) {
		ret.Unsubscribe(this);
	}
	
	// REMOVE: DO NOT Synchronize! ... debugging only.
	/**
	 * The result of that method will be displayed on the Statistic Toadlet : it will help catching #1147 
	 * Afterwards it should be removed: it's not usefull :)
	 * @return the number of BackgroundFetchers started by USKManager
	 */
	public virtual int GetBackgroundFetcherByUSKSize(){
		return backgroundFetchersByClearUSK.Size();
	}
	
	/**
	 * The result of that method will be displayed on the Statistic Toadlet : it will help catching #1147 
	 * Afterwards it should be removed: it's not usefull :)
	 * @return the size of temporaryBackgroundFetchersLRU
	 */
	public virtual int GetTemporaryBackgroundFetchersLRU(){
		return temporaryBackgroundFetchersLRU.Size();
	}

	public virtual void OnFinished(USKFetcher fetcher) {
		OnFinished(fetcher, false);
	}
	
	public virtual void OnFinished(USKFetcher fetcher, bool ignoreError) {
		USK orig = fetcher.GetOriginalUSK();
		USK clear = orig.ClearCopy();
		lock (this) {
			if(backgroundFetchersByClearUSK.JGet(clear) == fetcher) {
				backgroundFetchersByClearUSK.JRemove(clear);
				if(!ignoreError) {
					// This shouldn't happen, it's a sanity check: the only way we get cancelled is from USKManager, which removes us before calling cancel().
					Logger.Error(this, "onCancelled for "+fetcher+" - was still registered, how did this happen??", new Exception("debug"));
				}
			}
			if(temporaryBackgroundFetchersLRU.JGet(clear) == fetcher) {
				temporaryBackgroundFetchersLRU.RemoveKey(clear);
				temporaryBackgroundFetchersPrefetch.JRemove(clear);
			}
		}
	}

	public virtual bool Persistent() {
		return false;
	}

	internal virtual ClientContext GetContext() {
		return context;
	}

	public virtual void CheckUSK(FreenetURI uri, bool persistent, bool isMetadata) {
		try {
			FreenetURI uu;
			if(uri.IsSSK() && uri.IsSSKForUSK()) {
				uu = uri.SetMetaString(null).UskForSSK();
			} else if(uri.IsUSK()) {
				uu = uri;
			} else {
				return;
			}
			USK usk = USK.Create(uu);
			if(!isMetadata)
				context.uskManager.UpdateKnownGood(usk, uu.GetSuggestedEdition(), context);
			else
				// We don't know whether the metadata is fetchable.
				// FIXME add a callback so if the rest of the request completes we updateKnownGood().
				context.uskManager.UpdateSlot(usk, uu.GetSuggestedEdition(), context);
		} catch (MalformedURLException e) {
			Logger.Error(this, "Caught "+e, e);
		} catch (Exception t) {
			// Don't let the USK hint cause us to not succeed on the block.
			Logger.Error(this, "Caught "+t, t);
		}
	}
}
