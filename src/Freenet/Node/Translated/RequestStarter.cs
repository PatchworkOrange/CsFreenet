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
using RejectReason = Freenet.Node.NodeStats.RejectReason;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * Starts requests.
 * Nobody starts a request directly, you have to go through RequestStarter.
 * And you have to provide a RequestStarterClient. We do round robin between 
 * clients on the same priority level.
 */
public partial class RequestStarter : IRunnable, IRandomGrabArrayItemExclusionList {
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(RequestStarter));

	private static readonly bool __staticInit1 = StaticInit1();

	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;

	}

	/*
	 * Priority classes
	 */
	/** Anything more important than FProxy */
	public const short MAXIMUM_PRIORITY_CLASS = 0;
	/** FProxy etc */
	public const short INTERACTIVE_PRIORITY_CLASS = 1;
	/** FProxy splitfile fetches */
	public const short IMMEDIATE_SPLITFILE_PRIORITY_CLASS = 2;
	/** USK updates etc */
	public const short UPDATE_PRIORITY_CLASS = 3;
	/** Bulk splitfile fetches */
	public const short BULK_SPLITFILE_PRIORITY_CLASS = 4;
	/** Prefetch */
	public const short PREFETCH_PRIORITY_CLASS = 5;
	/** Anything less important than prefetch (redundant??) */
	public const short PAUSED_PRIORITY_CLASS = 6;
	
	public static readonly short NUMBER_OF_PRIORITY_CLASSES = PAUSED_PRIORITY_CLASS - MAXIMUM_PRIORITY_CLASS + 1; // include 0 and max !!
	
    public static readonly short MINIMUM_FETCHABLE_PRIORITY_CLASS = PREFETCH_PRIORITY_CLASS;
    
	public static bool IsValidPriorityClass(int prio) {
		return !((prio < MAXIMUM_PRIORITY_CLASS) || (prio > PAUSED_PRIORITY_CLASS));
	}
	
	internal IBaseRequestThrottle throttle;
	internal IRunningAverage averageInputBytesPerRequest;
	internal IRunningAverage averageOutputBytesPerRequest;
	internal IRequestScheduler sched;
	internal NodeClientCore core;
	internal NodeStats stats;
	private readonly bool isInsert;
	private readonly bool isSSK;
	internal bool realTime;
	
	internal const int MAX_WAITING_FOR_SLOTS = 50;
	
	public RequestStarter(NodeClientCore node, IBaseRequestThrottle throttle, string name, 
			IRunningAverage averageOutputBytesPerRequest, IRunningAverage averageInputBytesPerRequest, bool isInsert, bool isSSK, bool realTime) {
		this.core = node;
		this.stats = core.GetNodeStats();
		this.throttle = throttle;
		this.name = name + (realTime ? " (realtime)" : " (bulk)");
		this.averageOutputBytesPerRequest = averageOutputBytesPerRequest;
		this.averageInputBytesPerRequest = averageInputBytesPerRequest;
		this.isInsert = isInsert;
		this.isSSK = isSSK;
		this.realTime = realTime;
	}

	internal virtual void SetScheduler(IRequestScheduler sched) {
		this.sched = sched;
	}
	
	internal virtual void Start() {
		core.GetExecutor().Execute(this, name);
	}
	
	internal string name;
	
	public override string ToString() {
		return name;
	}
	
	internal virtual void RealRun() {
		ChosenBlock req = null;
		// The last time at which we sent a request or decided not to
		long cycleTime = Java.CurrentTimeMillis();
		while(true) {
			// Allow 5 minutes before we start killing requests due to not connecting.
			OpennetManager om;
			if(core.GetNode().GetPeers().CountConnectedPeers() < 3 && (om = core.GetNode().GetOpennet()) != null &&
					Java.CurrentTimeMillis() - om.GetCreationTime() < ((long)(5) * 60000)) {
				try {
					lock (this) {
						Monitor.Wait(this, (int)Math.Min(int.MaxValue, 1000));
					}
				} catch (ThreadInterruptedException e) {
					// TODO Auto-generated catch block
					e.PrintStackTrace();
				}
				continue;
			}
			if(req == null) {
				req = sched.GrabRequest();
			}
			if(req != null) {
				if(logMINOR) Logger.Minor(this, "Running "+req+" priority "+req.GetPriority());
				if(!req.localRequestOnly) {
					// Wait
					long delay;
					delay = throttle.GetDelay();
					if(logMINOR) Logger.Minor(this, "Delay="+delay+" from "+throttle);
					long sleepUntil = cycleTime + delay;
					long now;
					do {
						now = Java.CurrentTimeMillis();
						if(now < sleepUntil)
							try {
								JavaThread.Sleep(sleepUntil - now);
								if(logMINOR) Logger.Minor(this, "Slept: "+(sleepUntil-now)+"ms");
							} catch (ThreadInterruptedException e) {
								// Ignore
							}
					} while(now < sleepUntil);
				}
//				if(!doAIMD) {
//					// Arbitrary limit on number of local requests waiting for slots.
//					// Firstly, they use threads. This could be a serious problem for faster nodes.
//					// Secondly, it may help to prevent wider problems:
//					// If all queues are full, the network will die.
//					int[] waiting = core.node.countRequestsWaitingForSlots();
//					int localRequestsWaitingForSlots = waiting[0];
//					int maxWaitingForSlots = MAX_WAITING_FOR_SLOTS;
//					// FIXME calibrate this by the number of local timeouts.
//					// FIXME consider an AIMD, or some similar mechanism.
//					// Local timeout-waiting-for-slots is largely dependant on
//					// the number of requests running, due to strict round-robin,
//					// so we can probably do something even simpler than an AIMD.
//					// For now we'll just have a fixed number.
//					// This should partially address the problem.
//					// Note that while waitFor() is blocking, we need such a limit anyway.
//					if(localRequestsWaitingForSlots > maxWaitingForSlots) continue;
//				}
				RejectReason reason;
				; // Assert(req.realTimeFlag == realTime)
				if (!req.localRequestOnly) {
					reason = stats.ShouldRejectRequest(true, isInsert, isSSK, true, false, null, false, 
							Node.PREFER_INSERT_DEFAULT && isInsert, req.realTimeFlag, null);
					if(reason != null) {
						if(logMINOR)
							Logger.Minor(this, "Not sending local request: "+reason);
						// Wait one throttle-delay before trying again
						cycleTime = Java.CurrentTimeMillis();
						continue; // Let local requests compete with all the others
					}
				} else {
					stats.WaitUntilNotOverloaded(isInsert);
				}
			} else {
				if(logMINOR) Logger.Minor(this, "Waiting...");				
				// Always take the lock on RequestStarter first. AFAICS we don't synchronize on RequestStarter anywhere else.
				// Nested locks here prevent extra latency when there is a race, and therefore allow us to sleep indefinitely
				lock (this) {
					req = sched.GrabRequest();
					if(req == null) {
						try {
							Monitor.Wait(this);
						} catch (ThreadInterruptedException e) {
							// Ignore
						}
					}
				}
			}
			if(req == null) continue;
			if(!StartRequest(req, logMINOR)) {
				// Don't log if it's a cancelled transient request.
				if(!((!req.IsPersistent()) && req.IsCancelled()))
					Logger.Normal(this, "No requests to start on "+req);
			}
			if(!req.localRequestOnly)
				cycleTime = Java.CurrentTimeMillis();
			req = null;
		}
	}

	private bool StartRequest(ChosenBlock req, bool logMINOR) {
		if((!req.IsPersistent()) && req.IsCancelled()) {
			req.OnDumped();
			return false;
		}
		if(req.key != null) {
			if(!sched.AddToFetching(req.key)) {
				req.OnDumped();
				return false;
			}
		} else if(((ChosenBlockImpl)req).request is SendableInsert) {
			if(!sched.AddRunningInsert((SendableInsert)(((ChosenBlockImpl)req).request), req.token.GetKey())) {
				req.OnDumped();
				return false;
			}
		}
		if(logMINOR) Logger.Minor(this, "Running request "+req+" priority "+req.GetPriority());
		core.GetExecutor().Execute(new SenderThread(this, req, req.key), "RequestStarter$SenderThread for "+req);
		return true;
	}

	public virtual void Run() {
            while(true) {
                try {
                    RealRun();
                } catch (Exception t) {
                        Logger.Error(this, "Caught "+t, t);
                }
            }
	}
	
	public partial class SenderThread : IRunnable {
	internal RequestStarter outer;


		internal readonly ChosenBlock req;
		internal readonly Key key;
		
		public SenderThread(RequestStarter outer, ChosenBlock req, Key key) { this.outer = outer;
			this.req = req;
			this.key = key;
		}

		public virtual void Run() {
		    // FIXME ? key is not known for inserts here
		    if (key != null)
		    	outer.stats.ReportOutgoingLocalRequestLocation(key.ToNormalizedDouble());
		    if(!req.Send(outer.core, outer.sched)) {
				if(!((!req.IsPersistent()) && req.IsCancelled()))
					Logger.Error(this, "run() not able to send a request on "+req);
				else
					Logger.Normal(this, "run() not able to send a request on "+req+" - request was cancelled");
			}
			if(logMINOR) 
				Logger.Minor(this, "Finished "+req);
		}
		
	}

	/** LOCKING: Caller must avoid locking while calling this function. In particular,
	 * if the RequestStarter lock is held we will get a deadlock. */
	public virtual void WakeUp() {
		lock (this) {
			Monitor.PulseAll(this);
		}
	}

	/** Can this item be excluded, based on e.g. already running requests?
	 */
	public virtual long Exclude(IRandomGrabArrayItem item, ClientContext context, long now) {
		if(sched.IsRunningOrQueuedPersistentRequest((SendableRequest)item)) {
			Logger.Normal(this, "Excluding already-running request: "+item, new Exception("debug"));
			return long.MaxValue;
		}
		if(isInsert) return -1;
		if(!(item is BaseSendableGet)) {
			Logger.Error(this, "On a request scheduler, exclude() called with "+item, new Exception("error"));
			return -1;
		}
		BaseSendableGet get = (BaseSendableGet) item;
		return get.GetWakeupTime(context, now);
	}


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
