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
 *
 * On 0.7, this shouldn't however take more than 10 seconds or so; these are SSKs
 * we are talking about. If this is fast enough then people will use the "-" form.
 *
 * FProxy should cause USKs with negative edition numbers to be redirected to USKs
 * with positive edition numbers.
 *
 * If the number specified is up to date, we just do the fetch. If a more recent
 * USK can be found, then we fail with an exception with the new version. The
 * client is expected to redirect to this. The point here is that FProxy will then
 * have the correct number in the location bar, so that if the user copies the URL,
 * it will keep the edition number hint.
 *
 * A positive number fetch triggers a background fetch.
 *
 * This class does both background fetches and negative number fetches.
 *
 * It does them in the same way.
 *
 * There is one USKFetcher for a given USK, at most. They are registered on the
 * USKManager. They have a list of ClientGetState-implementing callbacks; these
 * are all triggered on completion.
 *
 * When a new suggestedEdition is added, if that is later than the
 * currently searched-for version, the USKFetcher will try to fetch that as well
 * as its current pointer.
 *
 * Current algorithm:
 * - Fetch the next 5 editions all at once.
 * - If we have four consecutive editions with DNF, and no later pending fetches,
 *   then we finish with the last known good version. (There are details relating
 *   to other error codes handled below in the relevant method).
 * - We immediately update the USKManager if we successfully fetch an edition.
 * - If a new, higher suggestion comes in, that is also fetched.
 *
 * Future extensions:
 * - Binary search.
 * - Hierarchical DBRs.
 * - TUKs (when we have TUKs).
 * - Passive requests (when we have passive requests).
 *
 * PERSISTENCE: This class is not persistent. USKFetcherTag is used to mark persistent USK fetches,
 * which will be restarted on startup.
 */
public class USKFetcher : IClientGetState, IUSKCallback, IHasKeyListener, IKeyListener {
    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(USKFetcher));
    private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(USKFetcher));


	/** USK manager */
	private readonly USKManager uskManager;

	/** The USK to fetch */
	private readonly USK origUSK;

	/** Callbacks */
	private readonly IList<IUSKFetcherCallback> callbacks;

	/** Fetcher context */
	internal FetchContext ctx;
	/** Fetcher context ignoring store */
	internal FetchContext ctxNoStore;
	/** Fetcher context for DBR hint fetches */
	internal FetchContext ctxDBR;

	/** Finished? */
	private bool completed;

	/** Cancelled? */
	private bool cancelled;

	private readonly bool checkStoreOnly;

	internal ClientRequester parent;

	// We keep the data from the last (highest number) request.
	private IBucket lastRequestData;
	private short lastCompressionCodec;
	private bool lastWasMetadata;

	/** Structure tracking which keys we want. */
	private readonly USKWatchingKeys watchingKeys;

	private readonly List<USKAttempt> attemptsToStart;

	private const int WATCH_KEYS = 50;

	/**
	 * Callbacks are told when the USKFetcher finishes, and unless background poll is
	 * enabled, they are only sent onFoundEdition *once*, on completion.
	 *
	 * However they do help to determine the fetcher's priority.
	 *
	 * FIXME: Don't allow callbacks if backgroundPoll is enabled??
	 * @param cb
	 * @return
	 */
	public virtual bool AddCallback(IUSKFetcherCallback cb) {
		lock (this) {
			if(completed) return false;
			callbacks.JAdd(cb);
		}
		UpdatePriorities();
		return true;
	}

	public class DBRFetcher : SimpleSingleFileFetcher {
	internal USKFetcher outer;


		internal DBRFetcher(USKFetcher outer, ClientKey key, int maxRetries, FetchContext ctx,
				ClientRequester parent, IGetCompletionCallback rcb,
				bool isEssential, bool dontAdd, long l,
				ClientContext context,
				bool deleteFetchContext, bool realTimeFlag) : base(key, maxRetries, ctx, parent, rcb, isEssential, dontAdd, l,
					context, deleteFetchContext, realTimeFlag) { this.outer = outer;
		}

		public override short GetPriorityClass() {
			return outer.progressPollPriority;
		}

		public string ToString() {
			return base.ObjectToString()+" for "+outer+" for "+outer.origUSK;
		}
	}

	public class DBRAttempt : IGetCompletionCallback {
	internal USKFetcher outer;

		internal SimpleSingleFileFetcher fetcher;
		internal USKDateHint.Type type;
		internal DBRAttempt(USKFetcher outer, ClientKey key, ClientContext context, USKDateHint.Type type) { this.outer = outer;
			fetcher = new DBRFetcher(outer, key, outer.ctxDBR.maxUSKRetries, outer.ctxDBR, outer.parent,
					this, false, true, 0, context, false, outer.realTimeFlag);
			this.type = type;
			if(logMINOR) Logger.Minor(this, "Created "+this+" with "+fetcher);
		}
		public virtual void OnSuccess(IStreamGenerator streamGenerator,
				ClientMetadata clientMetadata,
				IReadOnlyList<ICompressor> decompressors, IClientGetState state,
				ClientContext context) {
			Stream output = null;
			PipedInputStream pipeIn = new PipedInputStream();
			PipedOutputStream pipeOut = new PipedOutputStream();
			IBucket data = null;
			long maxLen = Math.Max(outer.ctx.maxTempLength, outer.ctx.maxOutputLength);
			try {
				data = context.GetBucketFactory(false).MakeBucket(maxLen);
				output = data.GetOutputStream();
				if(decompressors != null) {
					if(logMINOR) Logger.Minor(this, "decompressing...");
					pipeOut.Connect(pipeIn);
					DecompressorThreadManager decompressorManager =  new DecompressorThreadManager(pipeIn, decompressors, maxLen);
					pipeIn = decompressorManager.Execute();
					ClientGetWorkerThread worker = new ClientGetWorkerThread(new BufferedInputStream(pipeIn), output, null, null,  outer.ctx.GetSchemeHostAndPort(), null, false, null, null, null, context.linkFilterExceptionProvider);
					worker.Start();
					streamGenerator.WriteTo(pipeOut, context);
					decompressorManager.WaitFinished();
					worker.WaitFinished();
				} else streamGenerator.WriteTo(output, context);

				output.Close();
				pipeOut.Close();
				pipeIn.Close();
				output = null;
				pipeOut = null;
				pipeIn = null;

				// Run directly - we are running on some thread somewhere, don't worry about it.
				InnerSuccess(data, context);
			} catch (Exception t) {
				Logger.Error(this, "Caught "+t, t);
				OnFailure(new FetchException(FetchExceptionMode.INTERNAL_ERROR, t), state, context);
				return;
			} finally {
				bool dbrsFinished;
				lock (outer) {
					outer.dbrAttempts.JRemove(this);
					if(logMINOR) Logger.Minor(this, "Remaining DBR attempts: "+outer.dbrAttempts);
					dbrsFinished = outer.dbrAttempts.JIsEmpty();
				}
				Closer.Close(pipeOut);
				Closer.Close(pipeIn);
				Closer.Close(output);
				if(dbrsFinished)
					outer.OnDBRsFinished(context);
				Closer.Close(data);
			}
		}
		internal virtual void InnerSuccess(IBucket bucket,
				ClientContext context) {
			byte[] data;
			try {
				data = BucketTools.ToByteArray(bucket);
			} catch (IOException e) {
				Logger.Error(this, "Unable to read hint data because of I/O error, maybe bad decompression?: "+e, e);
				return;
			}
			string line;
			try {
				line = Encoding.UTF8.GetString(data);
			} catch (Exception t) {
				// Something very bad happened, most likely bogus encoding.
				// Ignore it.
				Logger.Error(this, "Impossible throwable - maybe bogus encoding?: "+t, t);
				return;
			}
			string[] split = line.JSplit("\n");
			if(split.Length < 3) {
				Logger.Error(this, "Unable to parse hint (not enough lines): \""+line+"\"");
				return;
			}
			if(!split[0].JStartsWith("HINT")) {
				Logger.Error(this, "Unable to parse hint (first line doesn't start with HINT): \""+line+"\"");
				return;
			}
			string value = split[1];
			long hint;
			try {
				hint = JavaNum.ParseLong(value);
			} catch (FormatException e) {
				Logger.Error(this, "Unable to parse hint \""+value+"\"", e);
				return;
			}
			if(logMINOR) Logger.Minor(this, "Found DBR hint edition "+hint+" for "+this.fetcher.GetKey(null).GetURI()+" for "+outer);
			outer.ProcessDBRHint(hint, context, this);
		}

		public virtual void OnFailure(FetchException e, IClientGetState state,
				ClientContext context) {
			// Okay.
			if(logMINOR) Logger.Minor(this, "Failed to fetch hint "+fetcher.GetKey(null)+" for "+this+" for "+outer);
			bool dbrsFinished;
			lock (outer) {
				outer.dbrAttempts.JRemove(this);
				if(logMINOR) Logger.Minor(this, "Remaining DBR attempts: "+outer.dbrAttempts);
				dbrsFinished = outer.dbrAttempts.JIsEmpty();
			}
			if(dbrsFinished)
				outer.OnDBRsFinished(context);
		}
		public virtual void OnBlockSetFinished(IClientGetState state,
				ClientContext context) {
			// Ignore
		}
		public virtual void OnTransition(IClientGetState oldState,
				IClientGetState newState, ClientContext context) {
			// Ignore
		}
		public virtual void OnExpectedSize(long size,
				ClientContext context) {
			// Ignore
		}
		public virtual void OnExpectedMIME(ClientMetadata meta,
				ClientContext context) {
			// Ignore
		}
		public virtual void OnFinalizedMetadata() {
			// Ignore
		}
		public virtual void OnExpectedTopSize(long size, long compressed,
				int blocksReq, int blocksTotal,
				ClientContext context) {
			// Ignore
		}
		public virtual void OnSplitfileCompatibilityMode(CompatibilityMode min,
				CompatibilityMode max, byte[] customSplitfileKey,
				bool compressed, bool bottomLayer,
				bool definitiveAnyway,
				ClientContext context) {
			// Ignore
		}
		public virtual void OnHashes(HashResult[] hashes,
				ClientContext context) {
			// Ignore
		}
		public virtual void Start(ClientContext context) {
			this.fetcher.Schedule(context);
		}

		public virtual void Cancel(ClientContext context) {
			this.fetcher.Cancel(context);
		}
	}

	public class USKAttempt : IUSKCheckerCallback {
	internal USKFetcher outer;

		/** Edition number */
		internal long number;
		/** Attempt to fetch that edition number (or null if the fetch has finished) */
		internal USKChecker checker;
		/** Successful fetch? */
		internal bool succeeded;
		/** DNF? */
		internal bool dnf;
		internal bool cancelled;
		internal Lookup lookup;
		internal bool forever;
		internal bool everInCooldown;
		public USKAttempt(USKFetcher outer, Lookup l, bool forever) { this.outer = outer;
			this.lookup = l;
			this.number = l.val;
			this.succeeded = false;
			this.dnf = false;
			this.forever = forever;
			this.checker = new USKChecker(this, l.key, forever ? -1 : outer.ctx.maxUSKRetries, l.ignoreStore ? outer.ctxNoStore : outer.ctx, outer.parent, outer.realTimeFlag);
		}
		public virtual void OnDNF(ClientContext context) {
		    lock (this) {
		        checker = null;
		        dnf = true;
		    }
			outer.OnDNF(this, context);
		}
		public virtual void OnSuccess(ClientSSKBlock block, ClientContext context) {
		    lock (this) {
		        checker = null;
		        succeeded = true;
		    }
			outer.OnSuccess(this, false, block, context);
		}

		public virtual void OnFatalAuthorError(ClientContext context) {
		    lock (this) {
		        checker = null;
		    }
			// Counts as success except it doesn't update
			outer.OnSuccess(this, true, null, context);
		}

		public virtual void OnNetworkError(ClientContext context) {
		    lock (this) {
		        checker = null;
		    }
			// Not a DNF
			outer.OnFail(this, context);
		}

		public virtual void OnCancelled(ClientContext context) {
		    lock (this) {
		        checker = null;
		    }
			outer.OnCancelled(this, context);
		}

		public virtual void Cancel(ClientContext context) {
			cancelled = true;
            USKChecker c;
            lock (this) {
                c = checker;
            }
			if(c != null)
				c.Cancel(context);
			OnCancelled(context);
		}

		public virtual void Schedule(ClientContext context) {
		    USKChecker c;
		    lock (this) {
		        c = checker;
		    }
			if(c == null) {
				if(logMINOR)
					Logger.Minor(this, "Checker == null in schedule() for "+this, new Exception("debug"));
			} else {
				// Assert(!c.Persistent());
				c.Schedule(context);
			}
		}

		public string ToString() {
			return "USKAttempt for "+number+" for "+outer.origUSK.GetURI()+" for "+outer+(forever?" (forever)" : "");
		}

		public virtual short GetPriority() {
			if(outer.backgroundPoll) {
				lock (this) {
					if(forever) {
						if(!everInCooldown) {
							// Boost the priority initially, so that finding the first edition takes precedence over ongoing polling after we're fairly sure we're not going to find anything.
							// The ongoing polling keeps the ULPRs up to date so that we will get told quickly, but if we are overloaded we won't be able to keep up regardless.
							return outer.progressPollPriority;
						} else {
							return outer.normalPollPriority;
						}
					} else {
						// If !forever, this is a random-probe.
						// It's not that important.
						return outer.normalPollPriority;
					}
				}
			}
			return outer.parent.GetPriorityClass();
		}

		public virtual void OnEnterFiniteCooldown(ClientContext context) {
			lock (this) {
				everInCooldown = true;
			}
			outer.OnCheckEnteredFiniteCooldown(context);
		}
		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool EverInCooldown() {
			return everInCooldown;
		}
		public virtual void ReloadPollParameters(ClientContext context) {
			USKChecker c;
			lock (this) {
			    c = checker;
			}
			if(c == null) return;
			c.OnChangedFetchContext(context);
		}
	}

	private readonly HashSet<DBRAttempt> dbrAttempts = new HashSet<DBRAttempt>();
	private readonly JavaTreeMap<long, USKAttempt> runningAttempts = new JavaTreeMap<long, USKAttempt>();
	private readonly JavaTreeMap<long, USKAttempt> pollingAttempts = new JavaTreeMap<long, USKAttempt>();

	private long lastFetchedEdition;

	internal long origMinFailures;
	internal bool firstLoop;

	internal static readonly long origSleepTime = ((long)(30) * 60000);
	internal static readonly long maxSleepTime = ((long)(24) * 3600000);
	internal long sleepTime = origSleepTime;

	private long valueAtSchedule;

	/** Keep going forever? */
	private readonly bool backgroundPoll;

	/** Keep the last fetched data? */
	internal bool keepLastData;

	private bool started;

	private readonly bool realTimeFlag;

	private static short DEFAULT_NORMAL_POLL_PRIORITY = RequestStarter.PREFETCH_PRIORITY_CLASS;
	private short normalPollPriority = DEFAULT_NORMAL_POLL_PRIORITY;
	private static short DEFAULT_PROGRESS_POLL_PRIORITY = RequestStarter.UPDATE_PRIORITY_CLASS;
	private short progressPollPriority = DEFAULT_PROGRESS_POLL_PRIORITY;

	private bool scheduledDBRs;
	private bool scheduleAfterDBRsDone;

	// FIXME use this!
	internal USKFetcher(USK origUSK, USKManager manager, FetchContext ctx, ClientRequester requester, int minFailures, bool pollForever, bool keepLastData, bool checkStoreOnly) { this.runningStoreChecker = null;
		this.parent = requester;
		this.origUSK = origUSK;
		this.uskManager = manager;
		this.origMinFailures = minFailures;
		if(origMinFailures > WATCH_KEYS)
			throw new ArgumentException();
		firstLoop = true;
		callbacks = new List<IUSKFetcherCallback>();
		subscribers = new HashSet<IUSKCallback>();
		lastFetchedEdition = -1;
		this.realTimeFlag = parent.RealTimeFlag();
		ctxDBR = ctx.Clone();
		if(ctx.followRedirects) {
			this.ctx = ctx.Clone();
			this.ctx.followRedirects = false;
		} else {
			this.ctx = ctx;
		}
		ctxDBR.maxOutputLength = 1024;
		ctxDBR.maxTempLength = 32768;
		ctxDBR.filterData = false;
		ctxDBR.maxArchiveLevels = 0;
		ctxDBR.maxArchiveRestarts = 0;
		if(checkStoreOnly) ctxDBR.localRequestOnly = true;
		if(ctx.ignoreStore) {
			ctxNoStore = this.ctx;
		} else {
			ctxNoStore = this.ctx.Clone();
			ctxNoStore.ignoreStore = true;
		}
		this.backgroundPoll = pollForever;
		this.keepLastData = keepLastData;
		this.checkStoreOnly = checkStoreOnly;
		if(checkStoreOnly && logMINOR)
			Logger.Minor(this, "Just checking store on "+this);
		// origUSK is a hint. We *do* want to check the edition given.
		// Whereas latestSlot we've definitely fetched, we don't want to re-check.
		watchingKeys = new USKWatchingKeys(this, origUSK, Math.Max(0, uskManager.LookupLatestSlot(origUSK)+1));
		attemptsToStart = new List<USKAttempt>();
	}

	public virtual void OnDBRsFinished(ClientContext context) {
		bool needSchedule = false;
		lock (this) {
			if(scheduleAfterDBRsDone) needSchedule = true; // FIXME other conditions???
		}
		if(needSchedule)
			Schedule(context);
		CheckFinishedForNow(context);
	}

	private int dbrHintsFound = 0;
	private int dbrHintsStarted = 0;

	public virtual void ProcessDBRHint(long hint, ClientContext context, DBRAttempt dbrAttempt) {
		// FIXME this is an inefficient first attempt!
		// We should have a separate registry of latest DBR hint versions,
		// like those for latest known good and latest slot.
		// We should dump anything before it within USKFetcher, and fetch from
		// the given slot onwards, inclusive (unlike elsewhere where we fetch
		// from the last known exclusive).
		try {
			UpdatePriorities();
			short prio;
			IList<DBRAttempt> toCancel = null;
			lock (this) {
				if(cancelled || completed) return;
				dbrHintsFound++;
				prio = progressPollPriority;
				for(IRemovableIterator<DBRAttempt> i = dbrAttempts.Iterator();i.HasNext();) {
					DBRAttempt a = i.Next();
					if(dbrAttempt.type.AlwaysMorePreciseThan(a.type)) {
						if(toCancel == null) toCancel = new List<DBRAttempt>();
						toCancel.JAdd(a);
						i.Remove();
					}
				}
			}
			this.uskManager.HintUpdate(this.origUSK.Copy(hint).GetURI(), context, prio);
			if(toCancel != null) {
				foreach (DBRAttempt a in toCancel)
					a.Cancel(context);
			}
		} catch (MalformedURLException e) {
			// Impossible
		}
	}

	public virtual void OnCheckEnteredFiniteCooldown(ClientContext context) {
		CheckFinishedForNow(context);
	}

	private void CheckFinishedForNow(ClientContext context) {
		USKAttempt[] attempts;
		lock (this) {
			if(cancelled || completed) return;
			if(runningStoreChecker != null) {
				if(logMINOR) Logger.Minor(this, "Not finished because still running store checker on "+this);
				return; // Still checking the store
			}
			if(!runningAttempts.JIsEmpty()) {
				if(logMINOR) Logger.Minor(this, "Not finished because running attempts (random probes) on "+this);
				return; // Still running
			}
			if(pollingAttempts.JIsEmpty()) {
				if(logMINOR) Logger.Minor(this, "Not finished because no polling attempts (not started???) on "+this);
				return; // Not started yet
			}
			if(!dbrAttempts.JIsEmpty()) {
				if(logMINOR) Logger.Minor(this, "Not finished because still waiting for DBR attempts on "+this+" : "+dbrAttempts);
				return; // DBRs
			}
			attempts = pollingAttempts.Values.ToArray();
		}
		foreach (USKAttempt a in attempts) {
			// All the polling attempts currently running must have entered cooldown once.
			// I.e. they must have done all their fetches at least once.
			// If we check whether they are *currently* in cooldown, then under heavy USK load (the common case!), we can see them overlapping and never notify finished.
			if(!a.EverInCooldown()) {
				if(logMINOR) Logger.Minor(this, "Not finished because polling attempt "+a+" never entered cooldown on "+this);
				return;
			}
		}
		NotifyFinishedForNow(context);
	}

	private void NotifyFinishedForNow(ClientContext context) {
		if(logMINOR) Logger.Minor(this, "Notifying finished for now on "+this+" for "+origUSK+(this.realTimeFlag?" (realtime)" : " (bulk)"));
		IUSKCallback[] toCheck;
		lock (this) {
			if(cancelled || completed) return;
			toCheck = subscribers.ToArray();
		}
		foreach (IUSKCallback cb in toCheck) {
			if(cb is IUSKProgressCallback)
				((IUSKProgressCallback)cb).OnRoundFinished(context);
		}
	}

	private void NotifySendingToNetwork(ClientContext context) {
		IUSKCallback[] toCheck;
		lock (this) {
			if(cancelled || completed) return;
			toCheck = subscribers.ToArray();
		}
		foreach (IUSKCallback cb in toCheck) {
			if(cb is IUSKProgressCallback)
				((IUSKProgressCallback)cb).OnSendingToNetwork(context);
		}
	}

	internal virtual void OnDNF(USKAttempt att, ClientContext context) {
		if(logMINOR) Logger.Minor(this, "DNF: "+att);
		bool finished = false;
		long curLatest = uskManager.LookupLatestSlot(origUSK);
		lock (this) {
			if(completed || cancelled) return;
			lastFetchedEdition = Math.Max(lastFetchedEdition, att.number);
			runningAttempts.JRemove(att.number);
			if(runningAttempts.JIsEmpty()) {
				if(logMINOR) Logger.Minor(this, "latest: "+curLatest+", last fetched: "+lastFetchedEdition+", curLatest+MIN_FAILURES: "+(curLatest+origMinFailures));
				if(started) {
					finished = true;
				}
			} else if(logMINOR) Logger.Minor(this, "Remaining: "+RunningAttempts());
		}
		if(finished) {
			FinishSuccess(context);
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private string RunningAttempts() {
		StringBuilder sb = new StringBuilder();
		bool first = true;
		foreach (USKAttempt a in runningAttempts.Values) {
			if(!first) sb.Append(", ");
			sb.Append(a.number);
			if(a.cancelled)
				sb.Append("(cancelled)");
			if(a.succeeded)
				sb.Append("(succeeded)");
		}
		return sb.ToString();
	}

	private void FinishSuccess(ClientContext context) {
		if(logMINOR)
			Logger.Minor(this, "finishSuccess() on "+this);
		if(backgroundPoll) {
			long valAtEnd = uskManager.LookupLatestSlot(origUSK);
			long end;
			long now = Java.CurrentTimeMillis();
			lock (this) {
				started = false; // don't finish before have rescheduled

                //Find out when we should check next ('end'), in an increasing delay (unless we make progress).
                long newSleepTime = sleepTime * 2;
				if(newSleepTime > maxSleepTime) newSleepTime = maxSleepTime;
				sleepTime = newSleepTime;
				end = now + context.random.NextInt((int) sleepTime);

				if(valAtEnd > valueAtSchedule && valAtEnd > origUSK.suggestedEdition) {
					// We have advanced; keep trying as if we just started.
					// Only if we actually DO advance, not if we just confirm our suspicion (valueAtSchedule always starts at 0).
					sleepTime = origSleepTime;
					firstLoop = false;
					end = now;
					if(logMINOR)
						Logger.Minor(this, "We have advanced: at start, "+valueAtSchedule+" at end, "+valAtEnd);
				}
				if(logMINOR) Logger.Minor(this, "Sleep time is "+sleepTime+" this sleep is "+(end-now)+" for "+this);
			}
			Schedule(end-now, context);
			CheckFinishedForNow(context);
		} else {
			IUSKFetcherCallback[] cb;
			lock (this) {
				completed = true;
				cb = callbacks.ToArray();
			}
			uskManager.Unsubscribe(origUSK, this);
			uskManager.OnFinished(this);
			context.GetSskFetchScheduler(realTimeFlag).schedTransient.RemovePendingKeys((IKeyListener)this);
			long ed = uskManager.LookupLatestSlot(origUSK);
            byte[] data;
			lock (this) {
			    if(lastRequestData == null)
			        data = null;
			    else {
			        try {
			            data = BucketTools.ToByteArray(lastRequestData);
			        } catch (IOException e) {
			            Logger.Error(this, "Unable to turn lastRequestData into byte[]: caught I/O exception: "+e, e);
			            data = null;
			        }
			        lastRequestData.Free();
			    }
			}
			foreach (IUSKFetcherCallback c in cb) {
				try {
					if(ed == -1)
						c.OnFailure(context);
					else
						c.OnFoundEdition(ed, origUSK.Copy(ed), context, lastWasMetadata, lastCompressionCodec, data, false, false);
				} catch (Exception e) {
					Logger.Error(this, "An exception occured while dealing with a callback:"+c.ToString()+"\n"+e.Message,e);
				}
			}
		}
	}

	internal virtual void OnSuccess(USKAttempt att, bool dontUpdate, ClientSSKBlock block, ClientContext context) {
		OnSuccess(att, att.number, dontUpdate, block, context);
	}

	internal virtual void OnSuccess(USKAttempt att, long curLatest, bool dontUpdate, ClientSSKBlock block, ClientContext context) {
		long lastEd = uskManager.LookupLatestSlot(origUSK);
		if(logMINOR) Logger.Minor(this, "Found edition "+curLatest+" for "+origUSK+" official is "+lastEd+" on "+this);
		bool decode = false;
		IList<USKAttempt> killAttempts = null;
		bool registerNow;
		// FIXME call uskManager.updateSlot BEFORE getEditionsToFetch, avoids a possible conflict, but creates another (with onFoundEdition) - we'd probably have to handle this there???
		lock (this) {
			if(att != null) runningAttempts.JRemove(att.number);
			if(completed || cancelled) {
				if(logMINOR) Logger.Minor(this, "Finished already: completed="+completed+" cancelled="+cancelled);
				return;
			}
			decode = curLatest >= lastEd && !(dontUpdate && block == null);
			curLatest = Math.Max(lastEd, curLatest);
			if(logMINOR) Logger.Minor(this, "Latest: "+curLatest+" in onSuccess");
			if(!checkStoreOnly) {
				killAttempts = CancelBefore(curLatest, context);
				USKWatchingKeys.ToFetch list = watchingKeys.GetEditionsToFetch(curLatest, context.random, GetRunningFetchEditions(), ShouldAddRandomEditions(context.random));
				Lookup[] toPoll = list.toPoll;
				Lookup[] toFetch = list.toFetch;
				foreach (Lookup i in toPoll) {
					if(logDEBUG) Logger.Debug(this, "Polling "+i+" for "+this);
					attemptsToStart.JAdd(Add(i, true));
				}
				foreach (Lookup i in toFetch) {
					if(logMINOR) Logger.Minor(this, "Adding checker for edition "+i+" for "+origUSK);
					attemptsToStart.JAdd(Add(i, false));
				}
			}
			if((!scheduleAfterDBRsDone) || dbrAttempts.JIsEmpty())
				registerNow = !FillKeysWatching(curLatest, context);
			else
				registerNow = false;
		}
		FinishCancelBefore(killAttempts, context);
		IBucket data = null;
		if(decode && block != null) {
			try {
				data = block.Decode(context.GetBucketFactory(parent.Persistent()), 1025 /* it's an SSK */, true);
			} catch (KeyDecodeException e) {
				data = null;
			} catch (IOException e) {
				data = null;
				Logger.Error(this, "An IOE occured while decoding: "+e.Message,e);
			}
		}
		lock (this) {
			if (decode) {
				if(block != null) {
					lastCompressionCodec = block.GetCompressionCodec();
					lastWasMetadata = block.IsMetadata();
					if(keepLastData) {
						if(lastRequestData != null)
							lastRequestData.Free();
						lastRequestData = data;
					} else
						data.Free();
				} else {
					lastCompressionCodec = -1;
					lastWasMetadata = false;
					lastRequestData = null;
				}
			}
		}
		if(!dontUpdate)
			uskManager.UpdateSlot(origUSK, curLatest, context);
		if(registerNow)
			RegisterAttempts(context);
	}

	private bool ShouldAddRandomEditions(JavaRandom random) {
		if(firstLoop) return false;
		return random.NextInt(dbrHintsStarted + 1) >= dbrHintsFound;
	}

	internal virtual void OnCancelled(USKAttempt att, ClientContext context) {
		lock (this) {
			runningAttempts.JRemove(att.number);
			if(!runningAttempts.JIsEmpty()) return;

			if(cancelled)
				FinishCancelled(context);
		}
	}

	private void FinishCancelled(ClientContext context) {
		IUSKFetcherCallback[] cb;
		lock (this) {
			completed = true;
			cb = callbacks.ToArray();
		}
		foreach (IUSKFetcherCallback c in cb)
			c.OnCancelled(context);
	}

	public virtual void OnFail(USKAttempt attempt, ClientContext context) {
		// FIXME what else can we do?
		// Certainly we don't want to continue fetching indefinitely...
		// ... e.g. RNFs don't indicate we should try a later slot, none of them
		// really do.
		OnDNF(attempt, context);
	}

	private IList<USKAttempt> CancelBefore(long curLatest, ClientContext context) {
		IList<USKAttempt> v = null;
		int count = 0;
		lock (this) {
			for(IRemovableIterator<USKAttempt> i=runningAttempts.ValuesIterator();i.HasNext();) {
				USKAttempt att = i.Next();
				if(att.number < curLatest) {
					if(v == null) v = new List<USKAttempt>(runningAttempts.Size()-count);
					v.JAdd(att);
					i.Remove();
				}
				count++;
			}
			for(IRemovableIterator<KeyValuePair<long, USKAttempt>> i = pollingAttempts.Iterator();i.HasNext();) {
				KeyValuePair<long, USKAttempt> entry = i.Next();
				if(entry.GetKey() < curLatest) {
					if(v == null) v = new List<USKAttempt>(Math.Max(1, pollingAttempts.Size()-count));
					v.JAdd(entry.GetValue());
					i.Remove();
				} else break; // TreeMap is ordered.
			}
		}
		return v;
	}

	private void FinishCancelBefore(IList<USKAttempt> v, ClientContext context) {
		if(v != null) {
			for(int i=0;i<v.Size();i++) {
				USKAttempt att = v.JGet(i);
				att.Cancel(context);
			}
		}
	}

	/**
	 * Add a USKAttempt for another edition number.
	 * Caller is responsible for calling .schedule().
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private USKAttempt Add(Lookup l, bool forever) {
		long i = l.val;
		if(l.val < 0) throw new ArgumentException("Can't check <0 for "+l.val+" on "+this+" for "+origUSK);
		if(cancelled) return null;
		if(checkStoreOnly) return null;
		if(logMINOR) Logger.Minor(this, "Adding USKAttempt for "+i+" for "+origUSK.GetURI());
		if(forever) {
			if(pollingAttempts.ContainsKey(i)) {
				if(logMINOR) Logger.Minor(this, "Already polling edition: "+i+" for "+this);
				return null;
			}
		} else {
				if(runningAttempts.ContainsKey(i)) {
					if(logMINOR) Logger.Minor(this, "Returning because already running for "+origUSK.GetURI());
					return null;
				}
		}
		USKAttempt a = new USKAttempt(this, l, forever);
		if(forever)
			pollingAttempts.JPut(i, a);
		else {
			runningAttempts.JPut(i, a);
		}
		if(logMINOR) Logger.Minor(this, "Added "+a+" for "+origUSK);
		return a;
	}

	public virtual FreenetURI GetURI() {
		return origUSK.GetURI();
	}

	public virtual bool IsFinished() {
		lock (this) {
			return completed || cancelled;
		}
	}

	public virtual USK GetOriginalUSK() {
		return origUSK;
	}

	public virtual void Schedule(long delay, ClientContext context) {
		if (delay<=0) {
			Schedule(context);
		} else {
			context.ticker.QueueTimedJob(new Runnable(() => {
					this.Schedule(context);
				}), delay);
		}
	}

	public virtual void Schedule(ClientContext context) {
		if(logMINOR) Logger.Minor(this, "Scheduling "+this);
		DBRAttempt[] atts = null;
		lock (this) {
			if(cancelled) return;
			if(completed) return;
			if(!scheduledDBRs && !ctx.ignoreUSKDatehints) {
				atts = AddDBRs(context);
			}
			scheduledDBRs = true;
		}
		context.GetSskFetchScheduler(realTimeFlag).schedTransient.AddPendingKeys(this);
		UpdatePriorities();
		uskManager.Subscribe(origUSK, this, false, parent.GetClient());
		if(atts != null)
			StartDBRs(atts, context);
		long lookedUp = uskManager.LookupLatestSlot(origUSK);
		bool registerNow = false;
		bool bye = false;
		bool completeCheckingStore = false;
		lock (this) {
			valueAtSchedule = Math.Max(lookedUp+1, valueAtSchedule);
			bye = cancelled || completed;
			if(!bye) {

				// subscribe() above may have called onFoundEdition and thus added a load of stuff. If so, we don't need to do so here.
				if((!checkStoreOnly) && attemptsToStart.JIsEmpty() && runningAttempts.JIsEmpty() && pollingAttempts.JIsEmpty()) {
					USKWatchingKeys.ToFetch list = watchingKeys.GetEditionsToFetch(lookedUp, context.random, GetRunningFetchEditions(), ShouldAddRandomEditions(context.random));
					Lookup[] toPoll = list.toPoll;
					Lookup[] toFetch = list.toFetch;
					foreach (Lookup i in toPoll) {
						if(logDEBUG) Logger.Debug(this, "Polling "+i+" for "+this);
						attemptsToStart.JAdd(Add(i, true));
					}
					foreach (Lookup i in toFetch) {
						if(logMINOR) Logger.Minor(this, "Adding checker for edition "+i+" for "+origUSK);
						attemptsToStart.JAdd(Add(i, false));
					}
				}

				started = true;
				if(lookedUp <= 0 && atts != null) {
					// If we don't know anything, do the DBRs first.
					scheduleAfterDBRsDone = true;
					registerNow = false;
				} else if((!scheduleAfterDBRsDone) || dbrAttempts.JIsEmpty()) {
					registerNow = !FillKeysWatching(lookedUp, context);
				} else {
					registerNow = false;
				}
				completeCheckingStore = checkStoreOnly && scheduleAfterDBRsDone && runningStoreChecker == null;
			}
		}
		if(registerNow)
			RegisterAttempts(context);
		else if(completeCheckingStore) {
			this.FinishSuccess(context);
			return;
		}
		if(!bye) return;
		// We have been cancelled.
		uskManager.Unsubscribe(origUSK, this);
		context.GetSskFetchScheduler(realTimeFlag).schedTransient.RemovePendingKeys((IKeyListener)this);
		uskManager.OnFinished(this, true);
	}

	/** Call synchronized, then call startDBRs() */
	private DBRAttempt[] AddDBRs(ClientContext context) {
		USKDateHint date = USKDateHint.Now();
		ClientSSK[] ssks = date.GetRequestURIs(this.origUSK);
		DBRAttempt[] atts = new DBRAttempt[ssks.Length];
		int x = 0;
		for(int i=0;i<ssks.Length;i++) {
			ClientKey key = ssks[i];
			DBRAttempt att = new DBRAttempt(this, key, context, USKDateHint.Type.Values()[i]);
			this.dbrAttempts.JAdd(att);
			atts[x++] = att;
		}
		dbrHintsStarted = atts.Length;
		return atts;
	}

	private void StartDBRs(DBRAttempt[] toStart, ClientContext context) {
		foreach (DBRAttempt att in toStart)
			att.Start(context);
	}

	public virtual void Cancel(ClientContext context) {
		if(logMINOR) Logger.Minor(this, "Cancelling "+this);
		uskManager.Unsubscribe(origUSK, this);
		context.GetSskFetchScheduler(realTimeFlag).schedTransient.RemovePendingKeys((IKeyListener)this);
		USKAttempt[] attempts;
		USKAttempt[] polling;
		DBRAttempt[] atts;
		uskManager.OnFinished(this);
		SendableGet storeChecker;
		IBucket data;
		lock (this) {
			if(cancelled) Logger.Error(this, "Already cancelled "+this);
			if(completed) Logger.Error(this, "Already completed "+this);
			cancelled = true;
			attempts = runningAttempts.Values.ToArray();
			polling = pollingAttempts.Values.ToArray();
			atts = dbrAttempts.ToArray();
			attemptsToStart.Clear();
			runningAttempts.Clear();
			pollingAttempts.Clear();
			dbrAttempts.Clear();
			storeChecker = runningStoreChecker;
			runningStoreChecker = null;
			data = lastRequestData;
			lastRequestData = null;
		}
		foreach (USKAttempt attempt in attempts)
			attempt.Cancel(context);
		foreach (USKAttempt p in polling)
			p.Cancel(context);
		foreach (DBRAttempt a in atts)
			a.Cancel(context);
		if(storeChecker != null)
			// Remove from the store checker queue.
			storeChecker.Unregister(context, storeChecker.GetPriorityClass());
		if(data != null)
		    data.Free();
	}

	/** Set of interested USKCallbacks. Note that we don't actually
	 * send them any information - they are essentially placeholders,
	 * an alternative to a refcount. This could be replaced with a
	 * Bloom filter or whatever, we only need .exists and .count.
	 */
	internal HashSet<IUSKCallback> subscribers;
	/** Map from subscribers to hint editions. */
	IDictionary<IUSKCallback, long> subscriberHints = new JavaHashMap<IUSKCallback, long>();

	/**
	 * Add a subscriber. Subscribers are not directly sent onFoundEdition()'s by the
	 * USKFetcher, we just use them to determine the priority of our requests and
	 * whether we should continue to request.
	 * @param cb
	 */
	public virtual void AddSubscriber(IUSKCallback cb, long hint) {
		long[] hints;
		lock (this) {
			subscribers.JAdd(cb);
			subscriberHints.JPut(cb, hint);
			hints = subscriberHints.Values.ToArray();
		}
		UpdatePriorities();
		watchingKeys.UpdateSubscriberHints(hints, uskManager.LookupLatestSlot(origUSK));
	}

	private void UpdatePriorities() {
		// FIXME should this be synchronized? IMHO it doesn't matter that much if we get the priority
		// wrong for a few requests... also, we avoid any possible deadlock this way if the callbacks
		// take locks...
		short normalPrio = RequestStarter.PAUSED_PRIORITY_CLASS;
		short progressPrio = RequestStarter.PAUSED_PRIORITY_CLASS;
		IUSKCallback[] localCallbacks;
		IUSKFetcherCallback[] fetcherCallbacks;
		lock (this) {
			localCallbacks = subscribers.ToArray();
			// Callbacks also determine the fetcher's priority.
			// Otherwise USKFetcherTag would have no way to tell us the priority we should run at.
			fetcherCallbacks = callbacks.ToArray();
		}
		if(localCallbacks.Length == 0 && fetcherCallbacks.Length == 0) {
			normalPollPriority = DEFAULT_NORMAL_POLL_PRIORITY;
			progressPollPriority = DEFAULT_PROGRESS_POLL_PRIORITY;
			if(logMINOR) Logger.Minor(this, "Updating priorities: normal = "+normalPollPriority+" progress = "+progressPollPriority+" for "+this+" for "+origUSK);
			return;
		}

		foreach (IUSKCallback cb in localCallbacks) {
			short prio = cb.GetPollingPriorityNormal();
			if(logDEBUG) Logger.Debug(this, "Normal priority for "+cb+" : "+prio);
			if(prio < normalPrio) normalPrio = prio;
			if(logDEBUG) Logger.Debug(this, "Progress priority for "+cb+" : "+prio);
			prio = cb.GetPollingPriorityProgress();
			if(prio < progressPrio) progressPrio = prio;
		}
		foreach (IUSKFetcherCallback cb in fetcherCallbacks) {
			short prio = cb.GetPollingPriorityNormal();
			if(logDEBUG) Logger.Debug(this, "Normal priority for "+cb+" : "+prio);
			if(prio < normalPrio) normalPrio = prio;
			if(logDEBUG) Logger.Debug(this, "Progress priority for "+cb+" : "+prio);
			prio = cb.GetPollingPriorityProgress();
			if(prio < progressPrio) progressPrio = prio;
		}
		if(logMINOR) Logger.Minor(this, "Updating priorities: normal="+normalPrio+" progress="+progressPrio+" for "+this+" for "+origUSK);
		lock (this) {
			normalPollPriority = normalPrio;
			progressPollPriority = progressPrio;
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool HasSubscribers() {
		return !subscribers.JIsEmpty();
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool HasCallbacks() {
		return !callbacks.JIsEmpty();
	}

	public virtual void RemoveSubscriber(IUSKCallback cb, ClientContext context) {
		long[] hints;
		lock (this) {
			subscribers.JRemove(cb);
			subscriberHints.JRemove(cb);
			hints = subscriberHints.Values.ToArray();
		}
		UpdatePriorities();
		watchingKeys.UpdateSubscriberHints(hints, uskManager.LookupLatestSlot(origUSK));
	}

	public virtual void RemoveCallback(IUSKCallback cb) {
		long[] hints;
		lock (this) {
			subscribers.JRemove(cb);
			subscriberHints.JRemove(cb);
			hints = subscriberHints.Values.ToArray();
		}
		watchingKeys.UpdateSubscriberHints(hints, uskManager.LookupLatestSlot(origUSK));
	}

	public virtual long GetToken() {
		return -1;
	}

	public virtual short GetPollingPriorityNormal() {
		throw new NotSupportedException();
	}

	public virtual short GetPollingPriorityProgress() {
		throw new NotSupportedException();
	}

	public virtual void OnFoundEdition(long ed, USK key, ClientContext context, bool metadata, short codec, byte[] data, bool newKnownGood, bool newSlotToo) {
		if(newKnownGood && !newSlotToo) return; // Only interested in slots
		// Because this is frequently run off-thread, it is actually possible that the looked up edition is not the same as the edition we are being notified of.
		long lastEd = uskManager.LookupLatestSlot(origUSK);
		bool decode = false;
		IList<USKAttempt> killAttempts = null;
		bool registerNow = false;
		lock (this) {
			if(completed || cancelled) return;
			decode = lastEd == ed && data != null;
			ed = Math.Max(lastEd, ed);
			if(logMINOR) Logger.Minor(this, "Latest: "+ed+" in onFoundEdition");

			if(!checkStoreOnly) {
				killAttempts = CancelBefore(ed, context);
				USKWatchingKeys.ToFetch list = watchingKeys.GetEditionsToFetch(ed, context.random, GetRunningFetchEditions(), ShouldAddRandomEditions(context.random));
				Lookup[] toPoll = list.toPoll;
				Lookup[] toFetch = list.toFetch;
				foreach (Lookup i in toPoll) {
					if(logMINOR) Logger.Minor(this, "Polling "+i+" for "+this+" in onFoundEdition");
					attemptsToStart.JAdd(Add(i, true));
				}
				foreach (Lookup i in toFetch) {
					if(logMINOR) Logger.Minor(this, "Adding checker for edition "+i+" for "+origUSK+" in onFoundEdition");
					attemptsToStart.JAdd(Add(i, false));
				}
			}
			if((!scheduleAfterDBRsDone) || dbrAttempts.JIsEmpty())
				registerNow = !FillKeysWatching(ed, context);
			else
				registerNow = false;

		}
		FinishCancelBefore(killAttempts, context);
		if(registerNow)
			RegisterAttempts(context);
		lock (this) {
			if (decode) {
				lastCompressionCodec = codec;
				lastWasMetadata = metadata;
				if(keepLastData) {
					// FIXME inefficient to convert from bucket to byte[] to bucket
					if(lastRequestData != null)
						lastRequestData.Free();
					try {
						lastRequestData = BucketTools.MakeImmutableBucket(context.tempBucketFactory, data);
					} catch (IOException e) {
						Logger.Error(this, "Caught "+e, e);
					}
				}
			}
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private IList<Lookup> GetRunningFetchEditions() {
		IList<Lookup> ret = new List<Lookup>();
		foreach (USKAttempt a in runningAttempts.Values) {
			if(!ret.JContains(a.lookup)) ret.JAdd(a.lookup);
		}
		foreach (USKAttempt a in pollingAttempts.Values) {
			if(!ret.JContains(a.lookup)) ret.JAdd(a.lookup);
		}
		return ret;
	}

	private void RegisterAttempts(ClientContext context) {
		USKAttempt[] attempts;
		lock (this) {
			if(cancelled || completed) return;
			attempts = attemptsToStart.ToArray();
			attemptsToStart.Clear();
		}

		if(attempts.Length > 0)
			parent.ToNetwork(context);
		if(logMINOR)
			Logger.Minor(this, "Registering "+attempts.Length+" USKChecker's for "+this+" running="+runningAttempts.Size()+" polling="+pollingAttempts.Size());
		foreach (USKAttempt attempt in attempts) {
			// Look up on each iteration since scheduling can cause new editions to be found sometimes.
			long lastEd = uskManager.LookupLatestSlot(origUSK);
			lock (this) {
	            // FIXME not sure this condition works, test it!
			    if(keepLastData && lastRequestData == null && lastEd == origUSK.suggestedEdition)
			        lastEd--; // If we want the data, then get it for the known edition, so we always get the data, so USKInserter can compare it and return the old edition if it is identical.
			}
			if(attempt == null) continue;
			if(attempt.number > lastEd)
				attempt.Schedule(context);
			else {
				lock (this) {
					runningAttempts.JRemove(attempt.number);
				}
			}
		}
	}

	private StoreCheckerGetter runningStoreChecker;

	public class USKStoreChecker {
	internal USKFetcher outer;


		internal USKWatchingKeys.KeyList.StoreSubChecker[] checkers;

		public USKStoreChecker(USKFetcher outer, IList<USKWatchingKeys.KeyList.StoreSubChecker> c) { this.outer = outer;
			checkers = c.ToArray();
		}

		public USKStoreChecker(USKFetcher outer, USKWatchingKeys.KeyList.StoreSubChecker[] checkers2) { this.outer = outer;
			checkers = checkers2;
		}

		public virtual Key[] GetKeys() {
			if(checkers.Length == 0) return new Key[0];
			else if(checkers.Length == 1) return checkers[0].keysToCheck;
			else {
				int x = 0;
				foreach (USKWatchingKeys.KeyList.StoreSubChecker checker in checkers) {
					x += checker.keysToCheck.Length;
				}
				Key[] keys = new Key[x];
				int ptr = 0;
				// FIXME more intelligent (cheaper) merging algorithm, e.g. considering the ranges in each.
				HashSet<Key> check = new HashSet<Key>();
				foreach (USKWatchingKeys.KeyList.StoreSubChecker checker in checkers) {
					foreach (Key k in checker.keysToCheck) {
						if(!check.JAdd(k)) continue;
						keys[ptr++] = k;
					}
				}
				if(keys.Length != ptr) {
					keys = JavaArrays.CopyOf(keys, ptr);
				}
				return keys;
			}
		}

		public virtual void Checked() {
			foreach (USKWatchingKeys.KeyList.StoreSubChecker checker in checkers) {
				checker.Checked();
			}
		}

	}

	private bool FillKeysWatching(long ed, ClientContext context) {
		lock (this) {
			// Do not run a new one until this one has finished.
			// StoreCheckerGetter itself will automatically call back to fillKeysWatching so there is no chance of losing it.
			if(runningStoreChecker != null) return true;
			USKStoreChecker checker = watchingKeys.GetDatastoreChecker(ed);
			if(checker == null) {
				if(logMINOR) Logger.Minor(this, "No datastore checker");
				return false;
			}

			runningStoreChecker = new StoreCheckerGetter(this, parent, checker);
		}
		try {
			context.GetSskFetchScheduler(realTimeFlag).Register(null, new SendableGet[] { runningStoreChecker } , false, null, false);
		} catch (Exception t) {
			lock (this) {
				runningStoreChecker = null;
			}
			Logger.Error(this, "Unable to start: "+t, t);
			try {
				runningStoreChecker.Unregister(context, progressPollPriority);
			} catch (Exception ignored) {
				// Ignore, hopefully it's already unregistered
			}
		}
		if(logMINOR) Logger.Minor(this, "Registered "+runningStoreChecker+" for "+this);
		return true;
	}

	public class StoreCheckerGetter : SendableGet {
	internal USKFetcher outer;


		public StoreCheckerGetter(USKFetcher outer, ClientRequester parent, USKStoreChecker c) : base(parent, outer.realTimeFlag) { this.outer = outer;
			checker = c;
		}

		public readonly USKStoreChecker checker;

		internal bool done = false;

		public override FetchContext GetContext() {
			return outer.ctx;
		}

		public override long GetCooldownWakeup(ISendableRequestItem token, ClientContext context) {
			return -1;
		}

		public override ClientKey GetKey(ISendableRequestItem token) {
			return null;
		}

		public override Key[] ListKeys() {
			return checker.GetKeys();
		}

		public override void OnFailure(LowLevelGetException e, ISendableRequestItem token, ClientContext context) {
			// Ignore
		}

		public override bool PreRegister(ClientContext context, bool toNetwork) {
			Unregister(context, GetPriorityClass());
			USKAttempt[] attempts;
			lock (outer) {
				outer.runningStoreChecker = null;
				// FIXME should we only start the USKAttempt's if the datastore check hasn't made progress?
				attempts = outer.attemptsToStart.ToArray();
				outer.attemptsToStart.Clear();
				done = true;
				if(outer.cancelled) return true;
			}
			checker.Checked();

			if(logMINOR) Logger.Minor(this, "Checked datastore, finishing registration for "+attempts.Length+" checkers for "+outer+" for "+outer.origUSK);
			if(attempts.Length > 0) {
				parent.ToNetwork(context);
				outer.NotifySendingToNetwork(context);
			}
			foreach (USKAttempt attempt in attempts) {
				long lastEd = outer.uskManager.LookupLatestSlot(outer.origUSK);
				lock (outer) {
	                // FIXME not sure this condition works, test it!
				    if(outer.keepLastData && outer.lastRequestData == null && lastEd == outer.origUSK.suggestedEdition)
				        lastEd--; // If we want the data, then get it for the known edition, so we always get the data, so USKInserter can compare it and return the old edition if it is identical.
				}
				if(attempt == null) continue;
				if(attempt.number > lastEd)
					attempt.Schedule(context);
				else {
					lock (outer) {
						outer.runningAttempts.JRemove(attempt.number);
						outer.pollingAttempts.JRemove(attempt.number);
					}
				}
			}
			long lastEd_1 = outer.uskManager.LookupLatestSlot(outer.origUSK);
			// Do not check beyond WATCH_KEYS after the current slot.
			if(!outer.FillKeysWatching(lastEd_1, context)) {
				if(outer.checkStoreOnly) {
					if(logMINOR)
						Logger.Minor(this, "Just checking store, terminating "+outer+" ...");
					lock (this) {
						if(!outer.dbrAttempts.JIsEmpty()) {
							outer.scheduleAfterDBRsDone = true;
							return true;
						}
					}
					outer.FinishSuccess(context);
				}
				// No need to call registerAttempts as we have already registered them.
			}
			return true;
		}

		public override ISendableRequestItem ChooseKey(IKeysFetchingLocally keys, ClientContext context) {
			return null;
		}

		public override long CountAllKeys(ClientContext context) {
			return outer.watchingKeys.Size();
		}

		public override long CountSendableKeys(ClientContext context) {
			return 0;
		}

		public override IRequestClient GetClient() {
			return realTimeFlag ? USKManager.rcRT : USKManager.rcBulk;
		}

		public override ClientRequester GetClientRequest() {
			return parent;
		}

		public override short GetPriorityClass() {
			return outer.progressPollPriority; // FIXME
		}

		public override bool IsCancelled() {
			return done || outer.cancelled || outer.completed;
		}

		public override bool IsSSK() {
			return true;
		}

		public override long GetWakeupTime(ClientContext context, long now) {
			return 0;
		}

        protected override IClientGetState GetClientGetState() {
            return outer;
        }

	}


	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool IsCancelled() {
		return completed || cancelled;
	}

	public virtual IKeyListener MakeKeyListener(ClientContext context, bool onStartup) {
		return this;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long CountKeys() {
		return watchingKeys.Size();
	}

	public virtual short DefinitelyWantKey(Key key, byte[] saltedKey, ClientContext context) {
		if(!(key is NodeSSK)) return -1;
		NodeSSK k = (NodeSSK) key;
		if(!origUSK.SamePubKeyHash(k))
			return -1;
		long lastSlot = uskManager.LookupLatestSlot(origUSK) + 1;
		lock (this) {
			if(watchingKeys.Match(k, lastSlot) != -1) return progressPollPriority;
		}
		return -1;
	}

	public virtual IHasKeyListener GetHasKeyListener() {
		return this;
	}

	public virtual short GetPriorityClass() {
		return progressPollPriority;
	}

	public virtual SendableGet[] GetRequestsForKey(Key key, byte[] saltedKey, ClientContext context) {
		return new SendableGet[0];
	}

	public virtual bool HandleBlock(Key key, byte[] saltedKey, IKeyBlock found, ClientContext context) {
		if(!(found is SSKBlock)) return false;
		long lastSlot = uskManager.LookupLatestSlot(origUSK) + 1;
		long edition = watchingKeys.Match((NodeSSK)key, lastSlot);
		if(edition == -1) return false;
		if(logMINOR) Logger.Minor(this, "Matched edition "+edition+" for "+origUSK);

		ClientSSKBlock data;
		try {
			data = watchingKeys.Decode((SSKBlock)found, edition);
		} catch (SSKVerifyException e) {
			data = null;
		}
		OnSuccess(null, edition, false, data, context);
		return true;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool IsEmpty() {
		return cancelled || completed;
	}

	public virtual bool IsSSK() {
		return true;
	}

	public virtual void OnRemove() {
		// Ignore
	}

	public virtual bool Persistent() {
		return false;
	}

	public virtual byte[] GetWantedKey() {
		return origUSK.GetPubKeyHash();
	}

	public virtual bool ProbablyWantKey(Key key, byte[] saltedKey) {
		if(!(key is NodeSSK)) return false;
		NodeSSK k = (NodeSSK) key;
		if(!origUSK.SamePubKeyHash(k))
			return false;
		long lastSlot = uskManager.LookupLatestSlot(origUSK) + 1;
		lock (this) {
			return watchingKeys.Match(k, lastSlot) != -1;
		}
	}

	/** FIXME this is a special case hack
	 * For a generic solution see http://bugs.hyphanet.org/view.php?id=4984
	 */
	public virtual void ChangeUSKPollParameters(long time, int tries, ClientContext context) {
		this.ctx.SetCooldownRetries(tries);
		this.ctxNoStore.SetCooldownRetries(tries);
		this.ctx.SetCooldownTime(time);
		this.ctxNoStore.SetCooldownTime(time);
		USKAttempt[] pollers;
		lock (this) {
			pollers = pollingAttempts.Values.ToArray();
		}
		foreach (USKAttempt a in pollers)
			a.ReloadPollParameters(context);
	}

	/**
	 * Tracks the list of editions that we want to fetch, from various sources - subscribers, origUSK,
	 * last known slot from USKManager, etc.
	 *
	 * LOCKING: Take the lock on this class last and always pass in lookup values. Do not lookup values
	 * in USKManager inside this class's lock.
	 * @author Matthew Toseland <toad@amphibian.dyndns.org> (0xE43DA450)
	 */
	public class USKWatchingKeys {
	internal USKFetcher outer;


		// Common for whole USK
		internal byte[] pubKeyHash;
		internal byte cryptoAlgorithm;

		// List of slots since the USKManager's current last known good edition.
		internal readonly KeyList fromLastKnownSlot;
		internal JavaTreeMap<long, KeyList> fromSubscribers;
		internal JavaTreeSet<long> persistentHints = new JavaTreeSet<long>();
		//private ArrayList<KeyList> fromCallbacks;

		// FIXME add more WeakReference<KeyList>'s: one for the origUSK, one for each subscriber who gave an edition number. All of which should disappear on the subscriber going or on the last known superceding.

		public USKWatchingKeys(USKFetcher outer, USK origUSK, long lookedUp) { this.outer = outer;
			this.pubKeyHash = origUSK.GetPubKeyHash();
			this.cryptoAlgorithm = origUSK.cryptoAlgorithm;
			if(logMINOR) Logger.Minor(this, "Creating KeyList from last known good: "+lookedUp);
			fromLastKnownSlot = new KeyList(this, lookedUp);
			fromSubscribers = new JavaTreeMap<long, KeyList>();
			if(origUSK.suggestedEdition > lookedUp)
				fromSubscribers.JPut(origUSK.suggestedEdition, new KeyList(this, origUSK.suggestedEdition));
		}

		public class ToFetch {
	internal USKWatchingKeys outer;


			public ToFetch(USKWatchingKeys outer, IList<Lookup> toFetch2, IList<Lookup> toPoll2) { this.outer = outer;
				toFetch = toFetch2.ToArray();
				toPoll = toPoll2.ToArray();
			}
			public readonly Lookup[] toFetch;
			public readonly Lookup[] toPoll;

		}

		/**
		 * Get a bunch of editions to probe for.
		 * @param lookedUp The current best known slot, from USKManager.
		 * @param random The random number generator.
		 * @param alreadyRunning This will be modified: We will remove anything that should still be running from it.
		 * @return Editions to fetch and editions to poll for.
		 */
		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual ToFetch GetEditionsToFetch(long lookedUp, JavaRandom random, IList<Lookup> alreadyRunning, bool doRandom) {

			if(logMINOR) Logger.Minor(this, "Get editions to fetch, latest slot is "+lookedUp+" running is "+alreadyRunning);

			IList<Lookup> toFetch = new List<Lookup>();
			IList<Lookup> toPoll = new List<Lookup>();

			bool probeFromLastKnownGood =
				lookedUp > -1 || (outer.backgroundPoll && !outer.firstLoop) || fromSubscribers.JIsEmpty();

			if(probeFromLastKnownGood)
				fromLastKnownSlot.GetNextEditions(toFetch, toPoll, lookedUp, alreadyRunning, random);

			// If we have moved past the origUSK, then clear the KeyList for it.
			for(IRemovableIterator<KeyValuePair<long,KeyList>> it = fromSubscribers.Iterator();it.HasNext();) {
				KeyValuePair<long,KeyList> entry = it.Next();
				long l = entry.GetKey() - 1;
				if(l <= lookedUp) {
					it.Remove();
				}
				if (l == 0) {
					// add check for edition 0: this happens if -1 is suggested.
					// Needed because we cannot set -0 for exhaustive search (-0 == 0 in Java).
					entry.GetValue().GetEditionIfNotAlreadyRunning(toFetch, alreadyRunning, l, false);
				}
				entry.GetValue().GetNextEditions(toFetch, toPoll, l-1, alreadyRunning, random);
			}

			if(doRandom) {
				// Now getRandomEditions
				// But how many???
				int runningRandom = 0;
				foreach (Lookup l in alreadyRunning) {
					if(toFetch.JContains(l) || toPoll.JContains(l)) continue;
					runningRandom++;
				}

				int allowedRandom = 1 + fromSubscribers.Size();
				if(logMINOR) Logger.Minor(this, "Running random requests: "+runningRandom+" total allowed: "+allowedRandom+" looked up is "+lookedUp+" for "+outer);

				allowedRandom -= runningRandom;

				if(allowedRandom > 0 && probeFromLastKnownGood) {
					fromLastKnownSlot.GetRandomEditions(toFetch, lookedUp, alreadyRunning, random, Math.Min(1, allowedRandom));
					allowedRandom-=1;
				}

				for(IRemovableIterator<KeyList> it = fromSubscribers.ValuesIterator(); allowedRandom >= 2 && it.HasNext();) {
					KeyList k = it.Next();
					k.GetRandomEditions(toFetch, lookedUp, alreadyRunning, random, Math.Min(1, allowedRandom));
					allowedRandom -= 1;
				}
			}

			return new ToFetch(this, toFetch, toPoll);
		}

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void UpdateSubscriberHints(long[] hints, long lookedUp) {
			IList<long> surviving = new List<long>();
			JavaArrays.Sort(hints);
			long prev = -1;
			foreach (long hint in hints) {
				if(hint == prev) continue;
				prev = hint;
				if(hint <= lookedUp) continue;
				surviving.JAdd(hint);
			}
			for(IRemovableIterator<long> i = persistentHints.Iterator();i.HasNext();) {
				long hint = i.Next();
				if(hint <= lookedUp) {
					i.Remove();
				}
				if(surviving.JContains(hint)) continue;
				surviving.JAdd(hint);
			}
			if(outer.origUSK.suggestedEdition > lookedUp && !surviving.JContains(outer.origUSK.suggestedEdition))
				surviving.JAdd(outer.origUSK.suggestedEdition);
			for(IRemovableIterator<long> it = fromSubscribers.KeysIterator();it.HasNext();) {
				long l = it.Next();
				if(surviving.JContains(l)) continue;
				it.Remove();
			}
			foreach (long l in surviving) {
				if(fromSubscribers.ContainsKey(l)) continue;
				fromSubscribers.JPut(l, new KeyList(this, l));
			}
		}

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void AddHintEdition(long suggestedEdition, long lookedUp) {
			if(suggestedEdition <= lookedUp) return;
			if(!persistentHints.JAdd(suggestedEdition)) return;
			if(fromSubscribers.ContainsKey(suggestedEdition)) return;
			fromSubscribers.JPut(suggestedEdition, new KeyList(this, suggestedEdition));
		}

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long Size() {
			return WATCH_KEYS + fromSubscribers.Size() * WATCH_KEYS; // FIXME take overlap into account
		}

		/** A precomputed list of E(H(docname))'s for each slot we might match.
		 * This is from an edition number which might be out of date. */
		public class KeyList {
	internal USKWatchingKeys outer;


			/** The USK edition number of the first slot */
			internal long firstSlot;
			/** The precomputed E(H(docname)) for each such slot. */
			internal WeakReference<RemoveRangeArrayList<byte[]>> cache;
			/** We have checked the datastore from this point. */
			internal long checkedDatastoreFrom = -1;
			/** We have checked the datastore up to this point. */
			internal long checkedDatastoreTo = -1;

			public KeyList(USKWatchingKeys outer, long slot) { this.outer = outer;
				if(logMINOR) Logger.Minor(this, "Creating KeyList from "+slot+" on "+outer.outer+" "+this, new Exception("debug"));
				firstSlot = slot;
				RemoveRangeArrayList<byte[]> ehDocnames = new RemoveRangeArrayList<byte[]>(WATCH_KEYS);
				cache = new WeakReference<RemoveRangeArrayList<byte[]>>(ehDocnames);
				Generate(firstSlot, WATCH_KEYS, ehDocnames);
			}

			/** Add the next bunch of editions to fetch to toFetch and toPoll. If they are already running,
			 * REMOVE THEM from the alreadyRunning array.
			 * @param toFetch
			 * @param toPoll
			 * @param lookedUp
			 * @param alreadyRunning
			 * @param random
			 */
			[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void GetNextEditions(IList<Lookup> toFetch, IList<Lookup> toPoll, long lookedUp, IList<Lookup> alreadyRunning, JavaRandom random) {
				if(logMINOR) Logger.Minor(this, "Getting next editions from "+lookedUp);
				if(lookedUp < 0) lookedUp = 0;
				bool poll = outer.outer.backgroundPoll;
				for(int i=1;i<=outer.outer.origMinFailures;i++) {
					long ed = i + lookedUp;
					if (poll) {
						GetEditionIfNotAlreadyRunning(toPoll, alreadyRunning, ed, true);
					} else {
						GetEditionIfNotAlreadyRunning(toFetch, alreadyRunning, ed, true);
					}
				}
			}

			/** @return whether the edition was added. */
			public virtual bool GetEditionIfNotAlreadyRunning(
					IList<Lookup> lookupList,
					IList<Lookup> alreadyRunning,
					long ed,
					bool ignoreStore) {
				Lookup l = new Lookup(outer.outer);
				l.val = ed;
				if(lookupList.JContains(l)) {
					if(logDEBUG) Logger.Debug(this, "Ignoring "+l);
					return false;
				}
				if(alreadyRunning.JRemove(l)) {
					if(logDEBUG) Logger.Debug(this, "Ignoring (2): "+l);
					return false;
				}
				ClientSSK key;
				// FIXME reuse ehDocnames somehow
				// The problem is we need a ClientSSK for the high level stuff.
				key = outer.outer.origUSK.GetSSK(ed);
				l.key = key;
				l.ignoreStore = ignoreStore;
				if(lookupList.JContains(l)) {
					if (logDEBUG) Logger.Debug(this, "Ignoring (3): " + l);
					return false;
				}
				return lookupList.JAdd(l);
			}

			[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void GetRandomEditions(IList<Lookup> toFetch, long lookedUp, IList<Lookup> alreadyRunning, JavaRandom random, int allowed) {
				// Then add a couple of random editions for catch-up.
				long baseEdition = lookedUp + outer.outer.origMinFailures;
				for(int i=0;i<allowed;i++) {
					while(true) { // TODO switch to limited for-loop to ensure there can be no infinite loop
						// Geometric distribution.
						// 20% chance of mean 100, 80% chance of mean 10. Thanks evanbd.
						int mean = random.NextInt(5) == 0 ? 100 : 10;
						long fetch = baseEdition + (long)Math.Floor(Math.Log(random.NextFloat()) / Math.Log(1.0 - 1.0/mean));
						if(fetch < baseEdition) continue;
						if(logMINOR) Logger.Minor(this, "Trying random future edition "+fetch+" for "+outer.outer.origUSK+" current edition "+lookedUp);
						if (GetEditionIfNotAlreadyRunning(toFetch, alreadyRunning, fetch, !(fetch - lookedUp >= WATCH_KEYS))) {
							break;
						}
					}
				}
			}

			public class StoreSubChecker {
	internal KeyList outer;


				/** Keys to check */
				internal NodeSSK[] keysToCheck;
				/** The edition from which we will have checked after we have executed this. */
				internal readonly long checkedFrom;
				/** The edition up to which we have checked after we have executed this. */
				internal readonly long checkedTo;

				internal StoreSubChecker(KeyList outer, NodeSSK[] keysToCheck, long checkFrom, long checkTo) { this.outer = outer;
					this.keysToCheck = keysToCheck;
					this.checkedFrom = checkFrom;
					this.checkedTo = checkTo;
					if(logMINOR) Logger.Minor(this, "Checking datastore from "+checkFrom+" to "+checkTo+" for "+outer.outer.outer+" on "+this);
				}

				/** The keys have been checked. */
				internal virtual void Checked() {
					lock (outer) {
						if(outer.checkedDatastoreTo >= checkedFrom && outer.checkedDatastoreFrom <= checkedFrom) {
							// checkedFrom is unchanged
							outer.checkedDatastoreTo = checkedTo;
						} else {
							outer.checkedDatastoreFrom = checkedFrom;
							outer.checkedDatastoreTo = checkedTo;
						}
						if(logMINOR) Logger.Minor(this, "Checked from "+checkedFrom+" to "+checkedTo+" (now overall is "+outer.checkedDatastoreFrom+" to "+outer.checkedDatastoreTo+") for "+outer.outer.outer+" for "+outer.outer.outer.origUSK);
					}

				}

			}

			/**
			 * Check for WATCH_KEYS from lastSlot, but do not check any slots earlier than checkedDatastoreUpTo.
			 * Re-use the cache if possible, and extend it if necessary; all we need to construct a NodeSSK is the base data and the E(H(docname)), and we have that.
			 */
			[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual StoreSubChecker CheckStore(long lastSlot) {
				if(logDEBUG) Logger.Minor(this, "check store from "+lastSlot+" current first slot "+firstSlot);
				long checkFrom = lastSlot;
				long checkTo = lastSlot + WATCH_KEYS;
				if(checkedDatastoreTo >= checkFrom) {
					checkFrom = checkedDatastoreTo;
				}
				if(checkFrom >= checkTo) return null; // Nothing to check.
				// Update the cache.
				RemoveRangeArrayList<byte[]> ehDocnames = UpdateCache(lastSlot);
				// Now create NodeSSK[] from the part of the cache that
				// ehDocnames[0] is firstSlot
				// ehDocnames[checkFrom-firstSlot] is checkFrom
				int offset = (int)(checkFrom - firstSlot);
				NodeSSK[] keysToCheck = new NodeSSK[WATCH_KEYS - offset];
				for(int x=0, i=offset; i<WATCH_KEYS; i++, x++) {
					keysToCheck[x] = new NodeSSK(outer.pubKeyHash, ehDocnames.JGet(i), outer.cryptoAlgorithm);
				}
				return new StoreSubChecker(this, keysToCheck, checkFrom, checkTo);
			}

			[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual RemoveRangeArrayList<byte[]> UpdateCache(long curBaseEdition) {
				if(logMINOR) Logger.Minor(this, "update cache from "+curBaseEdition+" current first slot "+firstSlot);
				RemoveRangeArrayList<byte[]> ehDocnames = null;
				if(cache == null || (ehDocnames = cache.Get()) == null) {
					ehDocnames = new RemoveRangeArrayList<byte[]>(WATCH_KEYS);
					cache = new WeakReference<RemoveRangeArrayList<byte[]>>(ehDocnames);
					firstSlot = curBaseEdition;
					if(logMINOR) Logger.Minor(this, "Regenerating because lost cached keys");
					Generate(firstSlot, WATCH_KEYS, ehDocnames);
					return ehDocnames;
				}
				Match(null, curBaseEdition, ehDocnames);
				return ehDocnames;
			}

			/** Update the key list if necessary based on the new base edition.
			 * Then try to match the given key. If it matches return the edition number.
			 * @param key The key we are trying to match. If null, just update the cache, do not
			 * do any matching (used by checkStore(); it is only necessary to update the cache
			 * if you are actually going to use it).
			 * @param curBaseEdition The new base edition.
			 * @return The edition number for the key, or -1 if the key is not a match.
			 */
			[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long Match(NodeSSK key, long curBaseEdition) {
				if(logDEBUG) Logger.Minor(this, "match from "+curBaseEdition+" current first slot "+firstSlot);
				RemoveRangeArrayList<byte[]> ehDocnames = null;
				if(cache == null || (ehDocnames = cache.Get()) == null) {
					ehDocnames = new RemoveRangeArrayList<byte[]>(WATCH_KEYS);
					cache = new WeakReference<RemoveRangeArrayList<byte[]>>(ehDocnames);
					firstSlot = curBaseEdition;
					Generate(firstSlot, WATCH_KEYS, ehDocnames);
					return key == null ? -1 : InnerMatch(key, ehDocnames, 0, ehDocnames.Size(), firstSlot);
				}
				// Might as well check first.
				long x = InnerMatch(key, ehDocnames, 0, ehDocnames.Size(), firstSlot);
				if(x != -1) return x;
				return Match(key, curBaseEdition, ehDocnames);
			}

			/** Update ehDocnames as needed according to the new curBaseEdition, then innerMatch against *only
			 * the changed parts*. The caller must already have done innerMatch over the passed in ehDocnames.
			 * @param curBaseEdition The edition to check from. If this is different to firstSlot, we will
			 * update ehDocnames. */
			internal virtual long Match(NodeSSK key, long curBaseEdition, RemoveRangeArrayList<byte[]> ehDocnames) {
				if(logMINOR) Logger.Minor(this, "Matching "+key+" cur base edition "+curBaseEdition+" first slot was "+firstSlot+" for "+outer.outer.origUSK+" on "+this);
				if(firstSlot < curBaseEdition) {
					if(firstSlot + ehDocnames.Size() <= curBaseEdition) {
						// No overlap. Clear it and start again.
						ehDocnames.Clear();
						firstSlot = curBaseEdition;
						Generate(curBaseEdition, WATCH_KEYS, ehDocnames);
						return key == null ? -1 : InnerMatch(key, ehDocnames, 0, ehDocnames.Size(), firstSlot);
					} else {
						// There is some overlap. Delete the first part of the array then add stuff at the end.
						// ehDocnames[i] is slot firstSlot + i
						// We want to get rid of anything before curBaseEdition
						// So the first slot that is useful is the slot at i = curBaseEdition - firstSlot
						// Which is the new [0], whose edition is curBaseEdition
						ehDocnames.RemoveRange(0, (int)(curBaseEdition - firstSlot));
						int size = ehDocnames.Size();
						firstSlot = curBaseEdition;
						Generate(curBaseEdition + size, WATCH_KEYS - size, ehDocnames);
						return key == null ? -1 : InnerMatch(key, ehDocnames, WATCH_KEYS - size, size, firstSlot);
					}
				} else if(firstSlot > curBaseEdition) {
					// Normal due to race conditions. We don't always report the new edition to the USKManager immediately.
					// So ignore it.
					if(logMINOR) Logger.Minor(this, "Ignoring regression in match() from "+curBaseEdition+" to "+firstSlot);
					return key == null ? -1 : InnerMatch(key, ehDocnames, 0, ehDocnames.Size(), firstSlot);
				}
				return -1;
			}

			/** Do the actual match, using the current firstSlot, and a specified offset and length within the array. */
			internal virtual long InnerMatch(NodeSSK key, RemoveRangeArrayList<byte[]> ehDocnames, int offset, int size, long firstSlot) {
				byte[] data = key.GetKeyBytes();
				for(int i=offset;i<(offset+size);i++) {
					if(JavaArrays.Equals(data, ehDocnames.JGet(i))) {
						if(logMINOR) Logger.Minor(this, "Found edition "+(firstSlot+i)+" for "+outer.outer.origUSK);
						return firstSlot+i;
					}
				}
				return -1;
			}

			/** Append a series of E(H(docname))'s to the array.
			 * @param baseEdition The edition to start from.
			 * @param keys The number of keys to add.
			 */
			internal virtual void Generate(long baseEdition, int keys, RemoveRangeArrayList<byte[]> ehDocnames) {
				if(logMINOR) Logger.Minor(this, "generate() from "+baseEdition+" for "+outer.outer.origUSK);
				// Assert(baseEdition >= 0);
				for(int i=0;i<keys;i++) {
					long ed = baseEdition + i;
					ehDocnames.JAdd(outer.outer.origUSK.GetSSK(ed).ehDocname);
				}
			}

		}

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual USKStoreChecker GetDatastoreChecker(long lastSlot) {
			// Check WATCH_KEYS from last known good slot.
			// FIXME: Take into account origUSK, subscribers, etc.
			if(logMINOR) Logger.Minor(this, "Getting datastore checker from "+lastSlot+" for "+outer.origUSK+" on "+outer, new Exception("debug"));
			IList<KeyList.StoreSubChecker> checkers = new List<KeyList.StoreSubChecker>();
			KeyList.StoreSubChecker c = fromLastKnownSlot.CheckStore(lastSlot+1);
			if(c != null) checkers.JAdd(c);
			// If we have moved past the origUSK, then clear the KeyList for it.
			for(IRemovableIterator<KeyValuePair<long,KeyList>> it = fromSubscribers.Iterator(); it.HasNext(); ) {
				KeyValuePair<long,KeyList> entry = it.Next();
				long l = entry.GetKey();
				if(l <= lastSlot)
					it.Remove();
				c = entry.GetValue().CheckStore(l);
				if(c != null) checkers.JAdd(c);
			}
			if(!checkers.JIsEmpty())
				return new USKStoreChecker(outer, checkers);
			else return null;
		}

		public virtual ClientSSKBlock Decode(SSKBlock block, long edition) {
			ClientSSK csk = outer.origUSK.GetSSK(edition);
			// Assert(JavaArrays.Equals(csk.ehDocname, block.GetKey().GetKeyBytes()));
			return ClientSSKBlock.Construct(block, csk);
		}

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long Match(NodeSSK key, long lastSlot) {
			if(logMINOR) Logger.Minor(this, "Trying to match "+key+" from slot "+lastSlot+" for "+outer.origUSK);
			long ret = fromLastKnownSlot.Match(key, lastSlot);
			if(ret != -1) return ret;

			for(IRemovableIterator<KeyValuePair<long,KeyList>> it = fromSubscribers.Iterator(); it.HasNext(); ) {
				KeyValuePair<long,KeyList> entry = it.Next();
				long l = entry.GetKey();
				if(l <= lastSlot)
					it.Remove();
				ret = entry.GetValue().Match(key, l);
				if(ret != -1) return ret;
			}
			return -1;
		}

	}

	public virtual void AddHintEdition(long suggestedEdition) {
		watchingKeys.AddHintEdition(suggestedEdition, uskManager.LookupLatestSlot(origUSK));
	}

	public class Lookup {
	internal USKFetcher outer;
	internal Lookup(USKFetcher outer) { this.outer = outer; }

		internal long val;
		internal ClientSSK key;
		internal bool ignoreStore;

		public virtual bool equals(object o) {
			if(o is Lookup) {
				return ((Lookup)o).val == val;
			} else return false;
		}

		public int GetHashCode() {
			return (int)(val ^ (val >>> 32));
		}

		public string ToString() {
			return outer.origUSK+":"+val;
		}

	}

    public virtual void OnResume(ClientContext context) {
        throw new NotSupportedException("Not persistent");
    }

    public virtual void OnShutdown(ClientContext context) {
        throw new NotSupportedException("Not persistent");
    }

	public bool JIsEmpty() => IsEmpty();
}
