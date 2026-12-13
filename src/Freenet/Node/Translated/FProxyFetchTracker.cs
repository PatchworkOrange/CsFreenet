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
using REFILTER_POLICY = Freenet.Clients.Http.FProxyFetchInProgress.REFILTER_POLICY;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http;

public partial class FProxyFetchTracker : IRunnable {

	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(FProxyFetchTracker));
	
	private static readonly bool __staticInit1 = StaticInit1();
	
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	
	}
	
	private readonly MultiValueTable<FreenetURI, FProxyFetchInProgress> fetchers = new MultiValueTable<FreenetURI, FProxyFetchInProgress>();
	internal ClientContext context;
	private long fetchIdentifiers;
	private readonly FetchContext fctx;
	private readonly IRequestClient rc;
	private bool queuedJob;
	private bool requeue;

	public FProxyFetchTracker(ClientContext context, FetchContext fctx, IRequestClient rc) {
		this.context = context;
		this.fctx = fctx;
		this.rc = rc;
	}
	
	public virtual FProxyFetchWaiter MakeFetcher(FreenetURI key, long maxSize, FetchContext fctx, REFILTER_POLICY refilterPolicy) {
		FProxyFetchInProgress progress;
		/* LOCKING:
		 * Call getWaiter() inside the fetchers lock, since we will purge old 
		 * fetchers inside that lock, hence avoid a race condition. FetchInProgress 
		 * lock is always taken last. */
		lock (fetchers) {
			FProxyFetchWaiter waiter=MakeWaiterForFetchInProgress(key, maxSize, fctx != null ? fctx : this.fctx);
			if(waiter!=null){
				return waiter;
			}
			progress = new FProxyFetchInProgress(this, key, maxSize, fetchIdentifiers++, context, fctx != null ? fctx : this.fctx, rc, refilterPolicy);
			fetchers.JPut(key, progress);
		}
		try {
			progress.Start(context);
		} catch (FetchException e) {
			lock (fetchers) {
				fetchers.RemoveElement(key, progress);
			}
			throw e;
		}
		if(logMINOR) Logger.Minor(this, "Created new fetcher: "+progress, new Exception());
		return progress.GetWaiter();
		// FIXME promote a fetcher when it is re-used
		// FIXME get rid of fetchers over some age
	}
	
	internal virtual void RemoveFetcher(FProxyFetchInProgress progress) {
		lock (fetchers) {
			fetchers.RemoveElement(progress.uri, progress);
		}
	}
	
	public virtual FProxyFetchWaiter MakeWaiterForFetchInProgress(FreenetURI key,long maxSize, FetchContext fctx){
		FProxyFetchInProgress progress=GetFetchInProgress(key, maxSize, fctx);
		if(progress!=null){
			return progress.GetWaiter();
		}
		return null;
	}

	/**
	 * Gets an {@link FProxyFetchInProgress} identified by the URI and having provided max size.
	 * If optional fetch context parameter is specified,
	 * then fetch context in {@link FProxyFetchInProgress} is compared to provided fetch context.
	 * If no such FetchInProgress exists, then returns {@code null}.
	 *
	 * @param key     - The URI of the fetch
	 * @param maxSize - The maxSize of the fetch
	 * @param fctx    - Optional {@link FetchContext} with fetch parameters
	 * @return The FetchInProgress if found, {@code null} otherwise
	 */
	public virtual FProxyFetchInProgress GetFetchInProgress(FreenetURI key, long maxSize, FetchContext fctx) {
		lock (fetchers) {
			foreach (FProxyFetchInProgress fetch in fetchers.GetAllAsList(key)) {
				if ((fetch.maxSize == maxSize && fetch.NotFinishedOrFatallyFinished())
					|| fetch.HasData()
				) {
					if (logMINOR) {
						Logger.Minor(this, "Found " + fetch);
					}
					if (fctx != null && !fetch.FetchContextEquivalent(fctx)) {
						if (logMINOR) {
							Logger.Minor(this, "Fetch context does not match. Skipping " + fetch);
						}
						continue;
					}
					if (logMINOR) {
						Logger.Minor(this, "Using " + fetch);
					}
					return fetch;
				}
				if (logMINOR) {
					Logger.Minor(this, "Skipping " + fetch);
				}
			}
		}
		return null;
	}

	public virtual void QueueCancel(FProxyFetchInProgress progress) {
		if(logMINOR) Logger.Minor(this, "Queueing removal of old FProxyFetchInProgress's");
		lock (this) {
			if(queuedJob) {
				requeue = true;
				return;
			}
			queuedJob = true;
		}
		context.ticker.QueueTimedJob(this, FProxyFetchInProgress.LIFETIME);
	}

	public virtual void Run() {
		if (logMINOR) {
			Logger.Minor(this, "Removing old FProxyFetchInProgress's");
		}
		IList<FProxyFetchInProgress> toRemove;
		bool needRequeue = false;
		lock (fetchers) {
			if(requeue) {
				requeue = false;
				needRequeue = true;
			} else {
				queuedJob = false;
			}
			// Horrible hack, FIXME
			toRemove = fetchers.Values().Stream()
				// FIXME remove on the fly, although cancel must wait
				.Filter((__p => __p.CanCancel()))
				.Collect(Collectors.ToList());

			foreach (FProxyFetchInProgress r in toRemove) {
				if(logMINOR){
					Logger.Minor(this,"Removed fetchinprogress:"+r);
				}
				fetchers.RemoveElement(r.uri, r);
			}
		}
		foreach (FProxyFetchInProgress r in toRemove) {
			if (logMINOR) {
				Logger.Minor(this, "Cancelling for "+r);
			}
			r.FinishCancel();
		}
		if(needRequeue) {
			context.ticker.QueueTimedJob(this, FProxyFetchInProgress.LIFETIME);
		}
	}

	public virtual int MakeRandomElementID() {
		return context.fastWeakRandom.NextInt();
	}


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			
			public override void ShouldUpdate() {
			}
		
	}
}
