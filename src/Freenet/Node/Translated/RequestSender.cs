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
using IBlockReceiverCompletion = Freenet.IO.Xfer.BlockReceiver.IBlockReceiverCompletion;
using IBlockReceiverTimeoutHandler = Freenet.IO.Xfer.BlockReceiver.IBlockReceiverTimeoutHandler;
using BlockOffer = Freenet.Node.FailureTable.BlockOffer;
using OfferList = Freenet.Node.FailureTable.OfferList;
using ConnectionType = Freenet.Node.OpennetManager.ConnectionType;
using WaitedTooLongForOpennetNoderefException = Freenet.Node.OpennetManager.WaitedTooLongForOpennetNoderefException;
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
 * @author amphibian
 * 
 * Sends a request out onto the network, and deals with the 
 * consequences. Other half of the request functionality is provided
 * by RequestHandler.
 * 
 * Must put self onto node's list of senders on creation, and remove
 * self from it on destruction. Must put self onto node's list of
 * transferring senders when starts transferring, and remove from it
 * when finishes transferring.
 */
public partial class RequestSender : BaseSender, IPrioRunnable {

    // Constants
    internal static readonly long ACCEPTED_TIMEOUT = ((long)(10) * 1000);
    // After a get offered key fails, wait this long for two stage timeout. Probably we will
    // have disconnected by then.
    internal static readonly long GET_OFFER_LONG_TIMEOUT = ((long)(60) * 1000);
    internal long getOfferedTimeout;
    /** Wait up to this long to get a path folding reply */
    internal static readonly long OPENNET_TIMEOUT = ((long)(2) * 60000);
    /** One in this many successful requests is randomly reinserted.
     * This is probably a good idea anyway but with the split store it's essential. */
    internal const int RANDOM_REINSERT_INTERVAL = 200;
    
    // Basics
    internal RequestTag origTag;
    private PartiallyReceivedBlock prb;
    private byte[] finalHeaders;
    private byte[] finalSskData;
    private DSAPublicKey pubKey;
    private SSKBlock block;
    private PeerNode transferringFrom;
    private bool reassignedToSelfDueToMultipleTimeouts;
    private readonly bool canWriteClientCache;
    private readonly bool canWriteDatastore;
    
    /** If true, only try to fetch the key from nodes which have offered it */
    private bool tryOffersOnly;
    
	private readonly List<IRequestSenderListener> listeners=new List<IRequestSenderListener>();
	
    // Terminal status
    // Always set finished AFTER setting the reason flag

    private int status = -1;
    internal const int NOT_FINISHED = -1;
    internal const int SUCCESS = 0;
    internal const int ROUTE_NOT_FOUND = 1;
    internal const int DATA_NOT_FOUND = 3;
    internal const int TRANSFER_FAILED = 4;
    internal const int VERIFY_FAILURE = 5;
    internal const int TIMED_OUT = 6;
    internal const int GENERATED_REJECTED_OVERLOAD = 7;
    internal const int INTERNAL_ERROR = 8;
    internal const int RECENTLY_FAILED = 9;
    internal const int GET_OFFER_VERIFY_FAILURE = 10;
    internal const int GET_OFFER_TRANSFER_FAILED = 11;
    private PeerNode successFrom;
    
    internal static string GetStatusString(int status) {
    	switch(status) {
    	case NOT_FINISHED:
    		return "NOT FINISHED";
    	case SUCCESS:
    		return "SUCCESS";
    	case ROUTE_NOT_FOUND:
    		return "ROUTE NOT FOUND";
    	case DATA_NOT_FOUND:
    		return "DATA NOT FOUND";
    	case TRANSFER_FAILED:
    		return "TRANSFER FAILED";
    	case GET_OFFER_TRANSFER_FAILED:
    		return "GET OFFER TRANSFER FAILED";
    	case VERIFY_FAILURE:
    		return "VERIFY FAILURE";
    	case GET_OFFER_VERIFY_FAILURE:
    		return "GET OFFER VERIFY FAILURE";
    	case TIMED_OUT:
    		return "TIMED OUT";
    	case GENERATED_REJECTED_OVERLOAD:
    		return "GENERATED REJECTED OVERLOAD";
    	case INTERNAL_ERROR:
    		return "INTERNAL ERROR";
    	case RECENTLY_FAILED:
    		return "RECENTLY FAILED";
    	default:
    		return "UNKNOWN STATUS CODE: "+status;
    	}
    }
    
    internal virtual string GetStatusString() {
    	return GetStatusString(GetStatus());
    }
    
    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(RequestSender));
    private static readonly bool __staticInit1 = StaticInit1();
    private static bool StaticInit1() {
	Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
    	return true;
    }
    
    public override string ToString() {
        return base.ToString()+" for "+uid;
    }

    /**
     * RequestSender constructor.
     * @param key The key to request. Its public key should have been looked up
     * already; RequestSender will not look it up.
     * @param realTimeFlag If enabled,  
     */
    public RequestSender(Key key, DSAPublicKey pubKey, short htl, long uid, RequestTag tag, Freenet.Node.Node n,
            PeerNode source, bool offersOnly, bool canWriteClientCache, bool canWriteDatastore, bool realTimeFlag) : base(key, realTimeFlag, source, n, htl, uid) { this.killedByRecentlyFailed = false; this.myTimeoutHandler = new BlockReceiverTimeoutHandler_Anon1(this);
    	if(realTimeFlag) {
    		getOfferedTimeout = BlockReceiver.RECEIPT_TIMEOUT_REALTIME;
    	} else {
    		getOfferedTimeout = BlockReceiver.RECEIPT_TIMEOUT_BULK;
    	}
        this.pubKey = pubKey;
        this.origTag = tag;
        this.tryOffersOnly = offersOnly;
        this.canWriteClientCache = canWriteClientCache;
        this.canWriteDatastore = canWriteDatastore;
    }

    public virtual void Start() {
    	node.GetExecutor().Execute(this, "RequestSender for UID "+uid+" on "+node.GetDarknetPortNumber());
    }
    
    public virtual void Run() {
    	node.GetTicker().QueueTimedJob(new Runnable_Anon1(this), incomingSearchTimeout);
        try {
        	RealRun();
        } catch (Exception t) {
            Logger.Error(this, "Caught "+t, t);
            Finish(INTERNAL_ERROR, null, false);
        } finally {
        	// LOCKING: Normally receivingAsync is set by this thread, so there is no need to synchronize.
        	// If it is set by another thread it will only be after it was set by this thread.
        	if(status == NOT_FINISHED && !receivingAsync) {
        		Logger.Error(this, "Not finished: "+this);
        		Finish(INTERNAL_ERROR, null, false);
        	}
        	if(logMINOR) Logger.Minor(this, "Leaving RequestSender.run() for "+uid);
        }
    }

	internal const int MAX_HIGH_HTL_FAILURES = 5;
	
    private void RealRun() {
        if(isSSK && (pubKey == null)) {
        	pubKey = ((NodeSSK)key).GetPubKey();
        }
        
        // First ask any nodes that have offered the data
        
        OfferList offers = node.GetFailureTable().GetOffers(key);
        
        if(offers != null)
        	TryOffers(offers, null, null);
        else
        	StartRequests();
    }
    
    private void StartRequests() {
        if(tryOffersOnly) {
        	if(logMINOR) Logger.Minor(this, "Tried all offers, not doing a regular request for key");
        	Finish(DATA_NOT_FOUND, null, true); // FIXME need a different error code?
        	return;
        }
        
		routeAttempts=0;
		starting = true;
        // While in no-cache mode, we don't decrement HTL on a RejectedLoop or similar, but we only allow a limited number of such failures before RNFing.
		highHTLFailureCount = 0;
        RouteRequests();
	}

    private bool starting;
    private int highHTLFailureCount = 0;
    private bool killedByRecentlyFailed;
    
    /** Route requests. Method is responsible for its own completion, e.g. finish
     * or chaining to MainLoopCallback, i.e. the caller isn't going to do more 
     * stuff relevant to the request afterwards. */
    protected internal override void RouteRequests() {
    	
    	if(logMINOR) Logger.Minor(this, "Routing requests on "+this, new Exception("debug"));
    	
    	PeerNode next = null;
    	
        while(true) {
            bool canWriteStorePrev = node.CanWriteDatastoreInsert(htl);
            if(dontDecrementHTLThisTime) {
            	// NLM needs us to reroute.
            	dontDecrementHTLThisTime = false;
            } else {
            	// FIXME SECURITY/NETWORK: Should we never decrement on the originator?
            	// It would buy us another hop of no-cache, making it significantly
            	// harder to trace after the fact; however it would make local 
            	// requests fractionally easier to detect by peers.
            	// IMHO local requests are so easy for peers to detect anyway that
            	// it's probably worth it.
            	// Currently the worst case is we don't cache on the originator
            	// and we don't cache on the first peer we route to. If we get
            	// RejectedOverload's etc we won't cache on them either, up to 5;
            	// but lets assume that one of them accepts, and routes onward;
            	// the *second* hop out (with the originator being 0) WILL cache.
            	// Note also that changing this will have a performance impact.
            	if((!starting) && (!canWriteStorePrev)) {
            		// We always decrement on starting a sender.
            		// However, after that, if our HTL is above the no-cache threshold,
            		// we do not want to decrement the HTL for trivial rejections (e.g. RejectedLoop),
            		// because we would end up caching data too close to the originator.
            		// So allow 5 failures and then RNF.
            		if(highHTLFailureCount++ >= MAX_HIGH_HTL_FAILURES) {
            			if(logMINOR) Logger.Minor(this, "Too many failures at non-cacheable HTL");
            			Finish(ROUTE_NOT_FOUND, null, false);
            			return;
            		}
            		if(logMINOR) Logger.Minor(this, "Allowing failure "+highHTLFailureCount+" htl is still "+htl);
            	} else {
            		/*
            		 * If we haven't routed to any node yet, decrement according to the source.
            		 * If we have, decrement according to the node which just failed.
            		 * Because:
            		 * 1) If we always decrement according to source then we can be at max or min HTL
            		 * for a long time while we visit *every* peer node. This is BAD!
            		 * 2) The node which just failed can be seen as the requestor for our purposes.
            		 */
            		// Decrement at this point so we can DNF immediately on reaching HTL 0.
            		htl = node.DecrementHTL((hasForwarded ? next : source), htl);
            		if(logMINOR) Logger.Minor(this, "Decremented HTL to "+htl);
            	}
            }
            starting = false;

            if(logMINOR) Logger.Minor(this, "htl="+htl);
            if(htl <= 0) {
            	// This used to be RNF, I dunno why
				//???: finish(GENERATED_REJECTED_OVERLOAD, null);
                node.GetFailureTable().OnFinalFailure(key, null, htl, origHTL, FailureTable.RECENTLY_FAILED_TIME, FailureTable.REJECT_TIME, source);
                Finish(DATA_NOT_FOUND, null, false);
                return;
            }
            
            // If we are unable to reply in a reasonable time, and we haven't started a 
            // transfer, we should not route further. There are other cases e.g. we 
            // reassign to self (due to external timeout) while waiting for the data, then
            // get a transfer without timing out on the node. In that case we will get the
            // data, but just for ourselves.
            bool failed;
            lock (this) {
            	failed = reassignedToSelfDueToMultipleTimeouts;
            	if(!failed) routeAttempts++;
            }
            if(failed) {
            	Finish(TIMED_OUT, null, false);
            	return;
            }
            
        	if(origTag.ShouldStop()) {
        		Finish(ROUTE_NOT_FOUND, null, false);
        		return;
        	}
        	
            RecentlyFailedReturn r = new RecentlyFailedReturn();
            
            long now = Java.CurrentTimeMillis();
            
            // Route it
            next = node.GetPeers().CloserPeer(source, nodesRoutedTo, target, true, node.IsAdvancedModeEnabled(), -1, null,
			        2.0, key, htl, 0, source == null, realTimeFlag, r, false, now, newLoadManagement);
            
            long recentlyFailed = r.RecentlyFailed();
            if(recentlyFailed > now) {
            	lock (this) {
            		recentlyFailedTimeLeft = (int)Math.Min(int.MaxValue, recentlyFailed - now);
            	}
            	Finish(RECENTLY_FAILED, null, false);
                node.GetFailureTable().OnFinalFailure(key, null, htl, origHTL, -1, -1, source);
            	return;
            } else {
            	bool rfAnyway = false;
            	lock (this) {
            		rfAnyway = killedByRecentlyFailed;
            	}
            	if(rfAnyway) {
            		// We got a RecentlyFailed so we have to send one.
            		// But we set a timeout of 0 because we're not generating one based on where we've routed the key to.
            		// Returning the time we were passed minus some value will give the next node an inaccurate high timeout.
            		// Rerouting (even assuming we change FNPRecentlyFailed to include a hop count) would also cause problems because nothing would be quenched until we have visited every node on the network.
            		// That leaves forwarding a RecentlyFailed which won't create further RecentlyFailed's.
            		// However the peer will still avoid sending us the same key for 10 minutes due to per-node failure tables. This is fine, we probably don't have it anyway!
            		lock (this) {
            			recentlyFailedTimeLeft = 0;
            		}
                	Finish(RECENTLY_FAILED, null, false);
                    node.GetFailureTable().OnFinalFailure(key, null, htl, origHTL, -1, -1, source);
                	return;
            	}
            }
            
            if(next == null) {
				if (logMINOR && rejectOverloads>0)
					Logger.Minor(this, "no more peers, but overloads ("+rejectOverloads+"/"+routeAttempts+" overloaded)");
                // Backtrack
                Finish(ROUTE_NOT_FOUND, null, false);
                node.GetFailureTable().OnFinalFailure(key, null, htl, origHTL, -1, -1, source);
                return;
            }
            
            InnerRouteRequests(next, origTag);
            // Will either chain back to routeRequests(), or call onAccepted().
           	return;
        }
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private long TimeSinceSentForTimeout() {
    	int time = TimeSinceSent();
    	if(time > FailureTable.REJECT_TIME) {
    		if(time < searchTimeout + ((long)(10) * 1000)) return FailureTable.REJECT_TIME;
    		Logger.Error(this, "Very long time since sent: "+time+" ("+TimeUtil.FormatTime(time, 2, true)+")");
    		return FailureTable.REJECT_TIME;
    	}
    	return time;
    }
    
    public partial class MainLoopCallback : ISlowAsyncMessageFilterCallback {
	internal RequestSender outer;

    	
    	// Needs to be a separate class so it can check whether the main loop has moved on to another peer.
    	// If it has
    	
    	internal readonly PeerNode waitingFor;
    	internal readonly bool noReroute;
    	internal readonly long deadline;
		public byte[] sskData;
		public byte[] headers;
		internal long searchTimeout;

		public MainLoopCallback(RequestSender outer, PeerNode source, bool noReroute, long searchTimeout) { this.outer = outer;
			waitingFor = source;
			this.noReroute = noReroute;
			this.searchTimeout = searchTimeout;
			deadline = Java.CurrentTimeMillis() + searchTimeout;
		}

		public virtual void OnMatched(Message msg) {
			
			; // Assert(waitingFor == msg.GetSource())
			
        	DO action = outer.HandleMessage(msg, noReroute, waitingFor, this);
        	
        	if(action == DO.FINISHED)
        		return;
        	else if(action == DO.NEXT_PEER) {
        		if(!noReroute) {
        			// Try another peer
        			outer.RouteRequests();
        		}
        	} else /*if(action == DO.WAIT)*/ {
        		// Try again.
        		Schedule();
        	}
		}
		
		public virtual void Schedule() {
        	long now = Java.CurrentTimeMillis();
        	int timeout = (int)(Math.Min(int.MaxValue, deadline - now));
        	if(timeout >= 0) {
        		MessageFilter mf = outer.CreateMessageFilter(timeout, waitingFor);
        		try {
        			outer.node.GetUSM().AddAsyncFilter(mf, this, outer);
        		} catch (DisconnectedException e) {
        			OnDisconnect(outer.lastNode);
        		}
        	} else {
        		OnTimeout();
        	}
		}

		public virtual bool ShouldTimeout() {
			if(noReroute) return false;
			return false;
		}

		public virtual void OnTimeout() {
			// This is probably a downstream timeout.
			// It's not a serious problem until we have a second (fatal) timeout.
			Logger.Warning(this, "Timed out after waiting "+searchTimeout+" on "+outer.uid+" from "+waitingFor+" ("+outer.gotMessages+" messages; last="+outer.lastMessage+") for "+outer.uid+" noReroute="+noReroute);
			if(noReroute) {
				waitingFor.LocalRejectedOverload("FatalTimeoutForked", outer.realTimeFlag);
			} else {
				// Fatal timeout
				waitingFor.LocalRejectedOverload("FatalTimeout", outer.realTimeFlag);
				outer.ForwardRejectedOverload();
				outer.node.GetFailureTable().OnFinalFailure(outer.key, waitingFor, outer.htl, outer.origHTL, FailureTable.RECENTLY_FAILED_TIME, FailureTable.REJECT_TIME, outer.source);
				outer.Finish(TIMED_OUT, waitingFor, false);
			}
    		
			// Wait for second timeout.
    		// FIXME make this async.
    		long deadline = Java.CurrentTimeMillis() + searchTimeout;
			while(true) {
				
				Message msg;
				try {
		        	int timeout = (int)(Math.Min(int.MaxValue, deadline - Java.CurrentTimeMillis()));
					msg = outer.node.GetUSM().WaitFor(outer.CreateMessageFilter(timeout, waitingFor), outer);
				} catch (DisconnectedException e) {
					Logger.Normal(this, "Disconnected from " + waitingFor
							+ " while waiting for reply on " + this);
					waitingFor.NoLongerRoutingTo(outer.origTag, false);
					return;
				}
				
				if(msg == null) {
					// Second timeout.
					Logger.Error(this, "Fatal timeout waiting for reply after Accepted on "+this+" from "+waitingFor);
					waitingFor.FatalTimeout(outer.origTag, false);
					return;
				}
				
				DO action = outer.HandleMessage(msg, noReroute, waitingFor, this);
				
				if(action == DO.FINISHED)
					return;
				else if(action == DO.NEXT_PEER) {
					waitingFor.NoLongerRoutingTo(outer.origTag, false);
					return; // Don't try others
				}
				// else if(action == DO.WAIT) continue;
			}
		}

		public virtual void OnDisconnect(IPeerContext ctx) {
			Logger.Normal(this, "Disconnected from "+waitingFor+" while waiting for data on "+outer.uid);
			waitingFor.NoLongerRoutingTo(outer.origTag, false);
			if(noReroute) return;
			// Try another peer.
			outer.RouteRequests();
		}

		public virtual void OnRestarted(IPeerContext ctx) {
			OnDisconnect(ctx);
		}

		public virtual int GetPriority() {
			return NativeThread.NORM_PRIORITY;
		}
		
		public override string ToString() {
			return base.ToString()+":"+waitingFor+":"+noReroute+":"+outer;
		}
    	
    }

    public partial class OFFER_STATUS : JavaEnum<OFFER_STATUS> {
	public static readonly OFFER_STATUS FETCHING = new OFFER_STATUS(0, "FETCHING");
	public static readonly OFFER_STATUS TWO_STAGE_TIMEOUT = new OFFER_STATUS(1, "TWO_STAGE_TIMEOUT");
	public static readonly OFFER_STATUS FATAL = new OFFER_STATUS(2, "FATAL");
	public static readonly OFFER_STATUS TRY_ANOTHER = new OFFER_STATUS(3, "TRY_ANOTHER");
	public static readonly OFFER_STATUS KEEP = new OFFER_STATUS(4, "KEEP");

	internal OFFER_STATUS(int __ordinal, string __name) : base(__ordinal, __name) { }
}
    
	/** Tries offers. If we succeed or fatally fail, end the request. If an offer is being
	 * transferred asynchronously, set the receivingAsync flag and return. Otherwise we 
	 * have run out of offers without succeeding, so chain to startRequests(). 
	 * @param pn If this and status are non-null, we have just tried an offer, and these
	 * two contain its status. This should be handled before we try to do any more. */
    private void TryOffers(OfferList offers, PeerNode pn, OFFER_STATUS status) {
        while(true) {
        	if(pn == null) {
        		// Fetches valid offers, then expired ones. Expired offers don't count towards failures,
        		// but they're still worth trying.
        		BlockOffer offer = offers.GetFirstOffer();
        		if(offer == null) {
        			if(logMINOR) Logger.Minor(this, "No more offers");
        			StartRequests();
        			return;
        		}
        		pn = offer.GetPeerNode();
        		status = TryOffer(offer, pn, offers);
        	}
			switch(status) {
			case var _ when status == Freenet.Node.RequestSender.OFFER_STATUS.FATAL:
				offers.DeleteLastOffer();
				pn.NoLongerRoutingTo(origTag, true);
				return;
			case var _ when status == Freenet.Node.RequestSender.OFFER_STATUS.TWO_STAGE_TIMEOUT:
				offers.DeleteLastOffer();
				break;
			case var _ when status == Freenet.Node.RequestSender.OFFER_STATUS.FETCHING:
				return;
			case var _ when status == Freenet.Node.RequestSender.OFFER_STATUS.KEEP:
				offers.KeepLastOffer();
				pn.NoLongerRoutingTo(origTag, true);
				break;
			case var _ when status == Freenet.Node.RequestSender.OFFER_STATUS.TRY_ANOTHER:
				offers.DeleteLastOffer();
				pn.NoLongerRoutingTo(origTag, true);
				break;
			}
			pn = null;
			status = null;
        }
    }

    private OFFER_STATUS TryOffer(BlockOffer offer, PeerNode pn, OfferList offers) {
    	if(pn == null) return OFFER_STATUS.TRY_ANOTHER;
    	if(pn.GetBootID() != offer.bootID) return OFFER_STATUS.TRY_ANOTHER;
    	origTag.AddRoutedTo(pn, true);
    	Message msg = DMT.CreateFNPGetOfferedKey(key, offer.authenticator, pubKey == null, uid);
    	msg.AddSubMessage(DMT.CreateFNPRealTimeFlag(realTimeFlag));
    	try {
    		pn.SendSync(msg, this, realTimeFlag);
		} catch (NotConnectedException e2) {
			if(logMINOR)
				Logger.Minor(this, "Disconnected: "+pn+" getting offer for "+key);
    		return OFFER_STATUS.TRY_ANOTHER;
		} catch (SyncSendWaitedTooLongException e) {
			if(logMINOR)
				Logger.Minor(this, "Took too long sending offer get to "+pn+" for "+key);
    		return OFFER_STATUS.TRY_ANOTHER;
		}
    	// Wait asynchronously for a response.
		lock (this) {
			receivingAsync = true;
		}
		try {
			node.GetUSM().AddAsyncFilter(GetOfferedKeyReplyFilter(pn, getOfferedTimeout), Anon.Of(new Anon_SlowAsyncMessageFilterCallback(), __a => { __a.onMatched_ = (m) => {
					OFFER_STATUS status =
						isSSK ? HandleSSKOfferReply(m, pn, offer) :
							HandleCHKOfferReply(m, pn, offer, offers);
					TryOffers(offers, pn, status);
				}; __a.shouldTimeout_ = () => {
					return false;
				}; __a.onTimeout_ = () => {
					Logger.Warning(__a, "Timeout awaiting reply to offer request on "+__a+" to "+pn);
					// Two stage timeout.
					OFFER_STATUS status = HandleOfferTimeout(offer, pn, offers);
					TryOffers(offers, pn, status);
				}; __a.onDisconnect_ = (ctx) => {
					if(logMINOR)
						Logger.Minor(__a, "Disconnected: "+pn+" getting offer for "+key);
					TryOffers(offers, pn, OFFER_STATUS.TRY_ANOTHER);
				}; __a.onRestarted_ = (ctx) => {
					if(logMINOR)
						Logger.Minor(__a, "Disconnected: "+pn+" getting offer for "+key);
					TryOffers(offers, pn, OFFER_STATUS.TRY_ANOTHER);
				}; __a.getPriority_ = () => {
					return NativeThread.HIGH_PRIORITY;
				}; }), this);
			return OFFER_STATUS.FETCHING;
		} catch (DisconnectedException e) {
			if(logMINOR)
				Logger.Minor(this, "Disconnected: "+pn+" getting offer for "+key);
			return OFFER_STATUS.TRY_ANOTHER;
		}
	}

	private MessageFilter GetOfferedKeyReplyFilter(PeerNode pn, long timeout) {
    	MessageFilter mfRO = MessageFilter.Create().SetSource(pn).SetField(DMT.UID, uid).SetTimeout(timeout).SetType(DMT.FNPRejectedOverload);
    	MessageFilter mfGetInvalid = MessageFilter.Create().SetSource(pn).SetField(DMT.UID, uid).SetTimeout(timeout).SetType(DMT.FNPGetOfferedKeyInvalid);
    	if(isSSK) {
    		MessageFilter mfAltDF = MessageFilter.Create().SetSource(pn).SetField(DMT.UID, uid).SetTimeout(timeout).SetType(DMT.FNPSSKDataFoundHeaders);
    		return mfAltDF.Or(mfRO.Or(mfGetInvalid));
    	} else {
    		MessageFilter mfDF = MessageFilter.Create().SetSource(pn).SetField(DMT.UID, uid).SetTimeout(timeout).SetType(DMT.FNPCHKDataFound);
    		return mfDF.Or(mfRO.Or(mfGetInvalid));
    	}
	}

	private OFFER_STATUS HandleOfferTimeout(BlockOffer offer, PeerNode pn,
			OfferList offers) {
		try {
			node.GetUSM().AddAsyncFilter(GetOfferedKeyReplyFilter(pn, GET_OFFER_LONG_TIMEOUT), Anon.Of(new Anon_SlowAsyncMessageFilterCallback(), __a => { __a.onMatched_ = (m) => {
					OFFER_STATUS status = 
						isSSK ? HandleSSKOfferReply(m, pn, offer) :
							HandleCHKOfferReply(m, pn, offer, null);
						if(status != OFFER_STATUS.FETCHING)
							pn.NoLongerRoutingTo(origTag, true);
						// If FETCHING, the block transfer will unlock it.
						if(logMINOR) Logger.Minor(__a, "Forked get offered key due to two stage timeout completed with status "+status+" from message "+m+" for "+this+" to "+pn);
				}; __a.shouldTimeout_ = () => {
					return false;
				}; __a.onTimeout_ = () => {
					Logger.Error(__a, "Fatal timeout getting offered key from "+pn+" for "+this);
					pn.FatalTimeout(origTag, true);
				}; __a.onDisconnect_ = (ctx) => {
					// Ok.
					pn.NoLongerRoutingTo(origTag, true);
				}; __a.onRestarted_ = (ctx) => {
					// Ok.
					pn.NoLongerRoutingTo(origTag, true);
				}; __a.getPriority_ = () => {
					return NativeThread.HIGH_PRIORITY;
				}; }), this);
			return OFFER_STATUS.TWO_STAGE_TIMEOUT;
		} catch (DisconnectedException e) {
			// Okay.
			if(logMINOR)
				Logger.Minor(this, "Disconnected (2): "+pn+" getting offer for "+key);
    		return OFFER_STATUS.TRY_ANOTHER;
		}
	}

	private OFFER_STATUS HandleSSKOfferReply(Message reply, PeerNode pn,
			BlockOffer offer) {
    	if(reply.GetSpec() == DMT.FNPRejectedOverload) {
			// Non-fatal, keep it.
			if(logMINOR)
				Logger.Minor(this, "Node "+pn+" rejected FNPGetOfferedKey for "+key+" (expired="+offer.IsExpired());
			return OFFER_STATUS.KEEP;
		} else if(reply.GetSpec() == DMT.FNPGetOfferedKeyInvalid) {
			// Fatal, delete it.
			if(logMINOR)
				Logger.Minor(this, "Node "+pn+" rejected FNPGetOfferedKey as invalid with reason "+reply.GetShort(DMT.REASON));
			return OFFER_STATUS.TRY_ANOTHER;
		} else if(reply.GetSpec() == DMT.FNPSSKDataFoundHeaders) {
			byte[] headers = ((ShortBuffer) reply.GetObject(DMT.BLOCK_HEADERS)).GetData();
			// Wait for the data
			MessageFilter mfData = MessageFilter.Create().SetSource(pn).SetField(DMT.UID, uid).SetTimeout(getOfferedTimeout).SetType(DMT.FNPSSKDataFoundData);
			Message dataMessage;
			try {
				dataMessage = node.GetUSM().WaitFor(mfData, this);
			} catch (DisconnectedException e) {
				if(logMINOR)
					Logger.Minor(this, "Disconnected: "+pn+" getting data for offer for "+key);
				return OFFER_STATUS.TRY_ANOTHER;
			}
			if(dataMessage == null) {
				Logger.Error(this, "Got headers but not data from "+pn+" for offer for "+key+" on "+this);
				return OFFER_STATUS.TRY_ANOTHER;
			}
			byte[] sskData = ((ShortBuffer) dataMessage.GetObject(DMT.DATA)).GetData();
			if(pubKey == null) {
				MessageFilter mfPK = MessageFilter.Create().SetSource(pn).SetField(DMT.UID, uid).SetTimeout(getOfferedTimeout).SetType(DMT.FNPSSKPubKey);
				Message pk;
				try {
					pk = node.GetUSM().WaitFor(mfPK, this);
				} catch (DisconnectedException e) {
					if(logMINOR)
						Logger.Minor(this, "Disconnected: "+pn+" getting pubkey for offer for "+key);
					return OFFER_STATUS.TRY_ANOTHER;
				}
				if(pk == null) {
					Logger.Error(this, "Got data but not pubkey from "+pn+" for offer for "+key+" on "+this);
					return OFFER_STATUS.TRY_ANOTHER;
				}
				try {
					pubKey = DSAPublicKey.Create(((ShortBuffer)pk.GetObject(DMT.PUBKEY_AS_BYTES)).GetData());
				} catch (CryptFormatException e) {
					Logger.Error(this, "Bogus pubkey from "+pn+" for offer for "+key+" : "+e, e);
					return OFFER_STATUS.TRY_ANOTHER;
				}
				
				try {
					((NodeSSK)key).SetPubKey(pubKey);
				} catch (SSKVerifyException e) {
					Logger.Error(this, "Bogus SSK data from "+pn+" for offer for "+key+" : "+e, e);
					return OFFER_STATUS.TRY_ANOTHER;
				}
			}
			
			if(FinishSSKFromGetOffer(pn, headers, sskData)) {
				if(logMINOR) Logger.Minor(this, "Successfully fetched SSK from offer from "+pn+" for "+key);
				return OFFER_STATUS.FETCHING;
			} else {
				return OFFER_STATUS.TRY_ANOTHER;
			}
		} else {
			// Impossible???
			Logger.Error(this, "Unexpected reply to get offered key: "+reply);
			return OFFER_STATUS.TRY_ANOTHER;
		}
	}

	/** @return True if we successfully received the offer or failed fatally, or we started
	 * to receive a block transfer asynchronously (in which case receivingAsync will be set,
	 * and if it fails the whole request will fail). False if we should try the next offer 
	 * and/or normal fetches.
	 * @param offers The list of offered keys. Only used if we complete asynchronously.
	 * Null indicates this is a fork due to two stage timeout. 
	 * */
	private OFFER_STATUS HandleCHKOfferReply(Message reply, PeerNode pn, BlockOffer offer, OfferList offers) {
		if(reply.GetSpec() == DMT.FNPRejectedOverload) {
			// Non-fatal, keep it.
			if(logMINOR)
				Logger.Minor(this, "Node "+pn+" rejected FNPGetOfferedKey for "+key+" (expired="+offer.IsExpired());
			return OFFER_STATUS.KEEP;
		} else if(reply.GetSpec() == DMT.FNPGetOfferedKeyInvalid) {
			// Fatal, delete it.
			if(logMINOR)
				Logger.Minor(this, "Node "+pn+" rejected FNPGetOfferedKey as invalid with reason "+reply.GetShort(DMT.REASON));
			return OFFER_STATUS.TRY_ANOTHER;
		} else if(reply.GetSpec() == DMT.FNPCHKDataFound) {
			finalHeaders = ((ShortBuffer)reply.GetObject(DMT.BLOCK_HEADERS)).GetData();
			// Receive the data
			
        	// FIXME: Validate headers
        	
			origTag.SenderTransferBegins((NodeCHK)key, this);
        	
        	try {
        		
        		prb = new PartiallyReceivedBlock(Node.PACKETS_IN_BLOCK, Node.PACKET_SIZE);
        		
        		// FIXME kill the transfer if off-thread (two stage timeout, offers == null) and it's already completed successfully?
        		// FIXME we are also plotting to get rid of transfer cancels so maybe not?
        		lock (this) {
        			transferringFrom = pn;
        			Monitor.PulseAll(this);
        		}
        		FireCHKTransferBegins();
				
        		BlockReceiver br = new BlockReceiver(node.GetUSM(), pn, uid, prb, this, node.GetTicker(), true, realTimeFlag, myTimeoutHandler, true);
        		
       			if(logMINOR) Logger.Minor(this, "Receiving data (for offer reply)");
       			receivingAsync = true;
       			br.Receive(Anon.Of(new Anon_BlockReceiverCompletion(), __a => { __a.blockReceived_ = (data) => {
        				lock (this) {
        					transferringFrom = null;
        				}
        				origTag.SenderTransferEnds((NodeCHK)key, this);
                		try {
	                		// Received data
	               			pn.TransferSuccess(realTimeFlag);
	                		if(logMINOR) Logger.Minor(__a, "Received data from offer reply");
                			VerifyAndCommit(finalHeaders, data);
	                		Finish(SUCCESS, pn, true);
	                		node.GetNodeStats().SuccessfulBlockReceive(realTimeFlag, source == null);
                		} catch (KeyVerifyException e1) {
                			Logger.Normal(__a, "Got data but verify failed: "+e1, e1);
                			if(offers != null) {
                				Finish(GET_OFFER_VERIFY_FAILURE, pn, true);
                				offers.DeleteLastOffer();
                			}
                		} catch (Exception t) {
                			Logger.Error(__a, "Failed on "+__a, t);
                			if(offers != null) {
                				Finish(INTERNAL_ERROR, pn, true);
                			}
                		} finally {
                			// This is only necessary here because we don't always call finish().
                			pn.NoLongerRoutingTo(origTag, true);
                		}
					}; __a.blockReceiveFailed_ = (e) => {
        				lock (this) {
        					transferringFrom = null;
        				}
        				origTag.SenderTransferEnds((NodeCHK)key, this);
						try {
							if (e.GetReason()==RetrievalException.SENDER_DISCONNECTED)
								Logger.Normal(__a, "Transfer failed (disconnect): "+e, e);
							else
								// A certain number of these are normal, it's better to track them through statistics than call attention to them in the logs.
								Logger.Normal(__a, "Transfer for offer failed ("+e.GetReason()+"/"+RetrievalException.GetErrString(e.GetReason())+"): "+e+" from "+pn, e);
							if(offers != null) {
								Finish(GET_OFFER_TRANSFER_FAILED, pn, true);
							}
							// Backoff here anyway - the node really ought to have it!
							pn.TransferFailed("RequestSenderGetOfferedTransferFailed", realTimeFlag);
							if(offers != null) {
								offers.DeleteLastOffer();
							}
		    				if(!prb.AbortedLocally())
		    					node.GetNodeStats().FailedBlockReceive(false, false, realTimeFlag, source == null);
                		} catch (Exception t) {
                			Logger.Error(__a, "Failed on "+__a, t);
                			if(offers != null) {
                				Finish(INTERNAL_ERROR, pn, true);
                			}
                		} finally {
                			// This is only necessary here because we don't always call finish().
                			pn.NoLongerRoutingTo(origTag, true);
                		}
					}; }));
        		return OFFER_STATUS.FETCHING;
        	} finally {
        		origTag.SenderTransferEnds((NodeCHK)key, this);
        	}
		} else {
			// Impossible.
			Logger.Error(this, "Unexpected reply to get offered key: "+reply);
			return OFFER_STATUS.TRY_ANOTHER;
		}
	}

	protected internal override MessageFilter MakeAcceptedRejectedFilter(PeerNode next,
			long acceptedTimeout, UIDTag tag) {
		; // Assert(tag == origTag)
		/**
		 * What are we waiting for?
		 * FNPAccepted - continue
		 * FNPRejectedLoop - go to another node
		 * FNPRejectedOverload - propagate back to source, go to another node if local
		 */
		
		MessageFilter mfAccepted = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(acceptedTimeout).SetType(DMT.FNPAccepted);
		MessageFilter mfRejectedLoop = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(acceptedTimeout).SetType(DMT.FNPRejectedLoop);
		MessageFilter mfRejectedOverload = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(acceptedTimeout).SetType(DMT.FNPRejectedOverload);
		
		// The order of these filters is performance critical. The last or-filter is checked first.
		// So the last filter in the or-"chain" must be the filter which matches most frequently.
		return mfRejectedOverload.Or(mfRejectedLoop.Or(mfAccepted));
	}

	private MessageFilter CreateMessageFilter(int timeout, PeerNode next) {
		MessageFilter mfDNF = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(timeout).SetType(DMT.FNPDataNotFound);
		MessageFilter mfRF = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(timeout).SetType(DMT.FNPRecentlyFailed);
		MessageFilter mfRouteNotFound = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(timeout).SetType(DMT.FNPRouteNotFound);
		MessageFilter mfRejectedOverload = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(timeout).SetType(DMT.FNPRejectedOverload);
		
		if(!isSSK) {
			MessageFilter mfRealDFCHK = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(timeout).SetType(DMT.FNPCHKDataFound);
			return mfDNF.Or(mfRF.Or(mfRouteNotFound.Or(mfRejectedOverload.Or(mfRealDFCHK))));
		} else {
			MessageFilter mfPubKey = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(timeout).SetType(DMT.FNPSSKPubKey);
			MessageFilter mfDFSSKHeaders = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(timeout).SetType(DMT.FNPSSKDataFoundHeaders);
			MessageFilter mfDFSSKData = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(timeout).SetType(DMT.FNPSSKDataFoundData);
			return mfDNF.Or(mfRF.Or(mfRouteNotFound.Or(mfRejectedOverload.Or(mfPubKey.Or(mfDFSSKHeaders.Or(mfDFSSKData))))));
		}
	}

	private DO HandleMessage(Message msg, bool wasFork, PeerNode source, MainLoopCallback waiter) {
		//For debugging purposes, remember the number of responses AFTER the insert, and the last message type we received.
		gotMessages++;
		lastMessage=msg.GetSpec().GetName();
		if(logMINOR) Logger.Minor(this, "Handling message "+msg+" on "+this);
    	
    	if(msg.GetSpec() == DMT.FNPDataNotFound) {
    		HandleDataNotFound(msg, wasFork, source);
    		return DO.FINISHED;
    	}
    	
    	if(msg.GetSpec() == DMT.FNPRecentlyFailed) {
    		HandleRecentlyFailed(msg, wasFork, source);
    		// We will resolve finish() in routeRequests(), after recomputing.
    		return DO.NEXT_PEER;
    	}
    	
    	if(msg.GetSpec() == DMT.FNPRouteNotFound) {
    		HandleRouteNotFound(msg, source);
    		return DO.NEXT_PEER;
    	}
    	
    	if(msg.GetSpec() == DMT.FNPRejectedOverload) {
    		if(HandleRejectedOverload(msg, wasFork, source)) return DO.WAIT;
    		else return DO.FINISHED;
    	}

    	if((!isSSK) && msg.GetSpec() == DMT.FNPCHKDataFound) {
    		HandleCHKDataFound(msg, wasFork, source, waiter);
    		return DO.FINISHED;
    	}
    	
    	if(isSSK && msg.GetSpec() == DMT.FNPSSKPubKey) {
    		
    		if(!HandleSSKPubKey(msg, source)) return DO.NEXT_PEER;
			if(waiter.sskData != null && waiter.headers != null) {
				FinishSSK(source, wasFork, waiter.headers, waiter.sskData);
				return DO.FINISHED;
			}
			return DO.WAIT;
    	}
    	            	
    	if(isSSK && msg.GetSpec() == DMT.FNPSSKDataFoundData) {
    		
    		if(logMINOR) Logger.Minor(this, "Got data on "+uid);
    		
        	waiter.sskData = ((ShortBuffer)msg.GetObject(DMT.DATA)).GetData();
        	
        	if(pubKey != null && waiter.headers != null) {
        		FinishSSK(source, wasFork, waiter.headers, waiter.sskData);
        		return DO.FINISHED;
        	}
        	return DO.WAIT;

    	}
    	
    	if(isSSK && msg.GetSpec() == DMT.FNPSSKDataFoundHeaders) {
    		
    		if(logMINOR) Logger.Minor(this, "Got headers on "+uid);
    		
        	waiter.headers = ((ShortBuffer)msg.GetObject(DMT.BLOCK_HEADERS)).GetData();
    		
        	if(pubKey != null && waiter.sskData != null) {
        		FinishSSK(source, wasFork, waiter.headers, waiter.sskData);
        		return DO.FINISHED;
        	}
        	return DO.WAIT;

    	}
    	
   		Logger.Error(this, "Unexpected message: "+msg);
   		int t = TimeSinceSent();
   		node.GetFailureTable().OnFailed(key, source, htl, t, t);
   		source.NoLongerRoutingTo(origTag, false);
   		return DO.NEXT_PEER;
    	
	}
    
    /** @return True unless the pubkey is broken and we should try another node */
    private bool HandleSSKPubKey(Message msg, PeerNode next) {
		if(logMINOR) Logger.Minor(this, "Got pubkey on "+uid);
		byte[] pubkeyAsBytes = ((ShortBuffer)msg.GetObject(DMT.PUBKEY_AS_BYTES)).GetData();
		try {
			if(pubKey == null)
				pubKey = DSAPublicKey.Create(pubkeyAsBytes);
			((NodeSSK)key).SetPubKey(pubKey);
			return true;
		} catch (SSKVerifyException e) {
			pubKey = null;
			Logger.Error(this, "Invalid pubkey from "+source+" on "+uid+" ("+e.Message+ ')', e);
			int t = TimeSinceSent();
    		node.GetFailureTable().OnFailed(key, next, htl, t, t);
    		next.NoLongerRoutingTo(origTag, false);
			return false; // try next node
		} catch (CryptFormatException e) {
			Logger.Error(this, "Invalid pubkey from "+source+" on "+uid+" ("+e+ ')');
			int t = TimeSinceSent();
    		node.GetFailureTable().OnFailed(key, next, htl, t, t);
    		next.NoLongerRoutingTo(origTag, false);
			return false; // try next node
		}
	}

	private void HandleCHKDataFound(Message msg, bool wasFork, PeerNode next, MainLoopCallback waiter) {
    	// Found data
    	
    	// First get headers
    	
    	waiter.headers = ((ShortBuffer)msg.GetObject(DMT.BLOCK_HEADERS)).GetData();
    	
    	// FIXME: Validate headers
    	
    	if(!wasFork)
    		origTag.SenderTransferBegins((NodeCHK)key, this);
    	
    	PartiallyReceivedBlock prb = new PartiallyReceivedBlock(Node.PACKETS_IN_BLOCK, Node.PACKET_SIZE);
    	
    	bool failNow = false;
    	
    	lock (this) {
        	finalHeaders = waiter.headers;
    		if(this.status == SUCCESS || this.prb != null && transferringFrom != null)
    			failNow = true;
    		if((!wasFork) && (this.prb == null || !this.prb.AllReceivedAndNotAborted())) 
    			this.prb = prb;
    		Monitor.PulseAll(this);
    	}
    	if(!wasFork)
    		// Don't fire transfer begins on a fork since we have not set headers or prb.
    		// If we find the data we will offer it to the requester.
    		FireCHKTransferBegins();
    	
    	long tStart = Java.CurrentTimeMillis();
    	BlockReceiver br = new BlockReceiver(node.GetUSM(), next, uid, prb, this, node.GetTicker(), true, realTimeFlag, myTimeoutHandler, true);
    	
    	if(failNow) {
    		if(logMINOR) Logger.Minor(this, "Terminating forked transfer on "+this+" from "+next);
    		prb.Abort(RetrievalException.CANCELLED_BY_RECEIVER, "Cancelling fork", true);
    		br.Receive(Anon.Of(new Anon_BlockReceiverCompletion(), __a => { __a.blockReceived_ = (buf) => {
    				if(!wasFork)
    					origTag.SenderTransferEnds((NodeCHK)key, this);
					next.NoLongerRoutingTo(origTag, false);
				}; __a.blockReceiveFailed_ = (e) => {
    				if(!wasFork)
    					origTag.SenderTransferEnds((NodeCHK)key, this);
					next.NoLongerRoutingTo(origTag, false);
				}; }));
    		return;
    	}
    	
    	if(logMINOR) Logger.Minor(this, "Receiving data");
    	if(!wasFork) {
    		lock (this) {
    			transferringFrom = next;
    		}
    	} else
        	if(logMINOR) Logger.Minor(this, "Receiving data from fork");
    	
    	receivingAsync = true;
    	br.Receive(Anon.Of(new Anon_BlockReceiverCompletion(), __a => { __a.blockReceived_ = (data) => {
    			try {
    				long tEnd = Java.CurrentTimeMillis();
    				transferTime = tEnd - tStart;
    				bool haveSetPRB = false;
    				lock (this) {
    					transferringFrom = null;
    					if(this.prb == null || !this.prb.AllReceivedAndNotAborted()) {
    						this.prb = prb;
    						haveSetPRB = true;
    					}
    				}
    				if(!wasFork)
    					origTag.SenderTransferEnds((NodeCHK)key, this);
   					next.TransferSuccess(realTimeFlag);
    				next.SuccessNotOverload(realTimeFlag);
   					node.GetNodeStats().SuccessfulBlockReceive(realTimeFlag, source == null);
    				if(logMINOR) Logger.Minor(__a, "Received data");
    				// Received data
    				try {
    					VerifyAndCommit(waiter.headers, data);
    					if(logMINOR) Logger.Minor(__a, "Written to store");
    				} catch (KeyVerifyException e1) {
    					Logger.Normal(__a, "Got data but verify failed: "+e1, e1);
    					node.GetFailureTable().OnFinalFailure(key, next, htl, origHTL, FailureTable.RECENTLY_FAILED_TIME, FailureTable.REJECT_TIME, source);
    					if(!wasFork)
    						Finish(VERIFY_FAILURE, next, false);
    					else
    						next.NoLongerRoutingTo(origTag, false);
    					return;
    				}
    				if(haveSetPRB) // It was a fork, so we didn't immediately send the data.
    					FireCHKTransferBegins();
    				Finish(SUCCESS, next, false);
    			} catch (Exception t) {
        			Logger.Error(__a, "Failed on "+__a, t);
        			if(!wasFork)
        				Finish(INTERNAL_ERROR, next, true);
    			} finally {
    				if(wasFork)
    					next.NoLongerRoutingTo(origTag, false);
    			}
    		}; __a.blockReceiveFailed_ = (e) => {
    			try {
    				lock (this) {
    					transferringFrom = null;
    				}
    				origTag.SenderTransferEnds((NodeCHK)key, this);
    				if (e.GetReason()==RetrievalException.SENDER_DISCONNECTED)
    					Logger.Normal(__a, "Transfer failed (disconnect): "+e, e);
    				else
    					// A certain number of these are normal, it's better to track them through statistics than call attention to them in the logs.
    					Logger.Normal(__a, "Transfer failed ("+e.GetReason()+"/"+RetrievalException.GetErrString(e.GetReason())+"): "+e+" from "+next, e);
    				if(this.source == null)
    					Logger.Normal(__a, "Local transfer failed: "+e.GetReason()+" : "+RetrievalException.GetErrString(e.GetReason())+"): "+e+" from "+next, e);
    				// We do an ordinary backoff in all cases.
    				if(!prb.AbortedLocally())
    					next.LocalRejectedOverload("TransferFailedRequest"+e.GetReason(), realTimeFlag);
    				node.GetFailureTable().OnFinalFailure(key, next, htl, origHTL, FailureTable.RECENTLY_FAILED_TIME, FailureTable.REJECT_TIME, source);
    				if(!wasFork)
    					Finish(TRANSFER_FAILED, next, false);
    				int reason = e.GetReason();
    				bool timeout = (!br.SenderAborted()) &&
    				(reason == RetrievalException.SENDER_DIED || reason == RetrievalException.RECEIVER_DIED || reason == RetrievalException.TIMED_OUT
    						|| reason == RetrievalException.UNABLE_TO_SEND_BLOCK_WITHIN_TIMEOUT);
    				// But we only do a transfer backoff (which is separate, and starts at a higher threshold) if we timed out.
    				if(timeout) {
    					// Looks like a timeout. Backoff.
    					if(logMINOR) Logger.Minor(__a, "Timeout transferring data : "+e, e);
    					next.TransferFailed(e.GetErrString(), realTimeFlag);
    				} else {
    					// Quick failure (in that we didn't have to timeout). Don't backoff.
    					// Treat as a DNF.
    					node.GetFailureTable().OnFinalFailure(key, next, htl, origHTL, FailureTable.RECENTLY_FAILED_TIME, FailureTable.REJECT_TIME, source);
    				}
    				if(!prb.AbortedLocally())
    					node.GetNodeStats().FailedBlockReceive(true, timeout, realTimeFlag, source == null);
    			} catch (Exception t) {
        			Logger.Error(__a, "Failed on "+__a, t);
        			if(!wasFork)
        				Finish(INTERNAL_ERROR, next, true);
    			} finally {
    				if(wasFork)
    					next.NoLongerRoutingTo(origTag, false);
    			}
    		}; }));
	}

	/** @param next 
	 * @return True to continue waiting for this node, false to move on to another. */
	private bool HandleRejectedOverload(Message msg, bool wasFork, PeerNode next) {
		
		// Non-fatal - probably still have time left
		ForwardRejectedOverload();
		rejectOverloads++;
		if (msg.GetBoolean(DMT.IS_LOCAL)) {
			//NB: IS_LOCAL means it's terminal. not(IS_LOCAL) implies that the rejection message was forwarded from a downstream node.
			//"Local" from our peers perspective, this has nothing to do with local requests (source==null)
			long t = TimeSinceSentForTimeout();
    		node.GetFailureTable().OnFailed(key, next, htl, t, t);
			next.LocalRejectedOverload("ForwardRejectedOverload2", realTimeFlag);
			// Node in trouble suddenly??
			Logger.Normal(this, "Local RejectedOverload after Accepted, moving on to next peer");
			// Local RejectedOverload, after already having Accepted.
			// This indicates either:
			// a) The node no longer has the resources to handle the request, even though it did initially.
			// b) The node has a severe internal error.
			// c) The node knows we will timeout fatally if it doesn't send something.
			// In all 3 cases, it is possible that the request is continuing downstream.
			// So this is fatal. Treat similarly to a DNF.
			// FIXME use a different message for termination after accepted.
			next.NoLongerRoutingTo(origTag, false);
			node.GetFailureTable().OnFinalFailure(key, next, htl, origHTL, FailureTable.RECENTLY_FAILED_TIME, FailureTable.REJECT_TIME, source);
			if(!wasFork)
				Finish(TIMED_OUT, next, false);
			return false;
		}
		//so long as the node does not send a (IS_LOCAL) message. Interestingly messages can often timeout having only received this message.
		return true;
	}

	private void HandleRouteNotFound(Message msg, PeerNode next) {
		// Backtrack within available hops
		short newHtl = msg.GetShort(DMT.HTL);
		if(newHtl < 0) newHtl = 0;
		if(newHtl < htl) htl = newHtl;
		next.SuccessNotOverload(realTimeFlag);
		int t = TimeSinceSent();
		node.GetFailureTable().OnFailed(key, next, htl, t, t);
		next.NoLongerRoutingTo(origTag, false);
	}

	private void HandleDataNotFound(Message msg, bool wasFork, PeerNode next) {
		next.SuccessNotOverload(realTimeFlag);
		node.GetFailureTable().OnFinalFailure(key, next, htl, origHTL, FailureTable.RECENTLY_FAILED_TIME, FailureTable.REJECT_TIME, source);
		if(!wasFork)
			Finish(DATA_NOT_FOUND, next, false);
		else
			next.NoLongerRoutingTo(origTag, false);
	}

	private void HandleRecentlyFailed(Message msg, bool wasFork, PeerNode next) {
		next.SuccessNotOverload(realTimeFlag);
		/*
		 * Must set a correct recentlyFailedTimeLeft before calling this finish(), because it will be
		 * passed to the handler.
		 * 
		 * It is *VITAL* that the TIME_LEFT we pass on is not larger than it should be.
		 * It is somewhat less important that it is not too much smaller than it should be.
		 * 
		 * Why? Because:
		 * 1) We have to use FNPRecentlyFailed to create failure table entries. Because otherwise,
		 * the failure table is of little value: A request is routed through a node, which gets a DNF,
		 * and adds a failure table entry. Other requests then go through that node via other paths.
		 * They are rejected with FNPRecentlyFailed - not with DataNotFound. If this does not create
		 * failure table entries, more requests will be pointlessly routed through that chain.
		 * 
		 * 2) If we use a fixed timeout on receiving FNPRecentlyFailed, they can be self-seeding. 
		 * What this means is A sends a request to B, which DNFs. This creates a failure table entry 
		 * which lasts for 10 minutes. 5 minutes later, A sends another request to B, which is killed
		 * with FNPRecentlyFailed because of the failure table entry. B's failure table lasts for 
		 * another 5 minutes, but A's lasts for the full 10 minutes i.e. until 5 minutes after B's. 
		 * After B's failure table entry has expired, but before A's expires, B sends a request to A. 
		 * A replies with FNPRecentlyFailed. Repeat ad infinitum: A reinforces B's blocks, and B 
		 * reinforces A's blocks!
		 * 
		 * 3) This can still happen even if we check where the request is coming from. A loop could 
		 * very easily form: A - B - C - A. A requests from B, DNFs (assume the request comes in from 
		 * outside, there are more nodes. C requests from A, sets up a block. B's block expires, C's 
		 * is still active. A requests from B which requests from C ... and it goes round again.
		 * 
		 * 4) It is exactly the same if we specify a timeout, unless the timeout can be guaranteed to 
		 * not increase the expiry time.
		 */
		
		// First take the original TIME_LEFT. This will start at 3 (FailureTable.REJECT_TIME) minutes if we get rejected in
		// the same millisecond as the failure table block was added.
		int timeLeft = msg.GetInt(DMT.TIME_LEFT);
		int origTimeLeft = timeLeft;
		
		if(timeLeft <= 0) {
			if(timeLeft == 0) {
				if(logMINOR) Logger.Minor(this, "RecentlyFailed: timeout already consumed on "+this);
			} else {
				Logger.Error(this, "Impossible: timeLeft="+timeLeft);
			}
			origTimeLeft = 0;
			timeLeft = 0;
		}
		
		// This is in theory relative to when the request was received by the node. Lets make it relative
		// to a known event before that: the time when we sent the request.
		
		long timeSinceSent = Math.Max((int)0, TimeSinceSent());
		timeLeft = (int)(timeLeft - timeSinceSent);
		
		// Subtract 1% for good measure / to compensate for dodgy clocks
		timeLeft -= origTimeLeft / 100;
		
		if(timeLeft < 0) timeLeft = 0;
		
		// We don't store the recently failed time because we will either generate our own, based on which
		// peers we have routed the key to (including the timeout we got here, which we DO store in the 
		// FTE), or we will send a RecentlyFailed with timeout 0, which won't cause RF's on the downstream
		// peer. The point is, forwarding it as-is is inaccurate: it creates a timeout which is not 
		// justified. More info in routeRequests().
		
		lock (this) {
			killedByRecentlyFailed = true;
		}
		
		// Kill the request, regardless of whether there is timeout left.
		// If there is, we will avoid sending requests for the specified period.
		node.GetFailureTable().OnFinalFailure(key, next, htl, origHTL, timeLeft, FailureTable.REJECT_TIME, source);
		next.NoLongerRoutingTo(origTag, false);
	}

	/**
     * Finish fetching an SSK. We must have received the data, the headers and the pubkey by this point.
     * @param next The node we received the data from.
	 * @param wasFork 
     */
	private void FinishSSK(PeerNode next, bool wasFork, byte[] headers, byte[] sskData) {
    	try {
			block = new SSKBlock(sskData, headers, (NodeSSK)key, false);
			node.StoreShallow(block, canWriteClientCache, canWriteDatastore, false);
			if(node.GetRandom().NextInt(RANDOM_REINSERT_INTERVAL) == 0)
				node.QueueRandomReinsert(block);
			lock (this) {
				finalHeaders = headers;
				finalSskData = sskData;
			}
			Finish(SUCCESS, next, false);
		} catch (SSKVerifyException e) {
			Logger.Error(this, "Failed to verify: "+e+" from "+next, e);
			if(!wasFork)
				Finish(VERIFY_FAILURE, next, false);
			else
				next.NoLongerRoutingTo(origTag, false);
			return;
		} catch (KeyCollisionException e) {
			Logger.Normal(this, "Collision on "+this);
			block = node.Fetch((NodeSSK)key, false, canWriteClientCache, canWriteClientCache, canWriteDatastore, false, null);
			if(block != null) {
				headers = block.GetRawHeaders();
				sskData = block.GetRawData();
			}
			lock (this) {
				if(finalHeaders == null || finalSskData == null) {
					finalHeaders = headers;
					finalSskData = sskData;
				}
			}
			Finish(SUCCESS, next, false);
		}
	}

    /**
     * Finish fetching an SSK. We must have received the data, the headers and the pubkey by this point.
     * @param next The node we received the data from.
     * @return True if the request has completed. False if we need to look elsewhere.
     */
	private bool FinishSSKFromGetOffer(PeerNode next, byte[] headers, byte[] sskData) {
    	try {
			block = new SSKBlock(sskData, headers, (NodeSSK)key, false);
			lock (this) {
				finalHeaders = headers;
				finalSskData = sskData;
			}
			node.StoreShallow(block, canWriteClientCache, canWriteDatastore, tryOffersOnly);
			if(node.GetRandom().NextInt(RANDOM_REINSERT_INTERVAL) == 0)
				node.QueueRandomReinsert(block);
			Finish(SUCCESS, next, true);
			return true;
		} catch (SSKVerifyException e) {
			Logger.Error(this, "Failed to verify (from get offer): "+e+" from "+next, e);
			return false;
		} catch (KeyCollisionException e) {
			Logger.Normal(this, "Collision (from get offer) on "+this);
			Finish(SUCCESS, next, true);
			return false;
		}
	}

	protected internal override Message CreateDataRequest() {
		Message req;
    	if(!isSSK)
    		req = DMT.CreateFNPCHKDataRequest(uid, htl, (NodeCHK)key);
    	else// if(key instanceof NodeSSK)
    		req = DMT.CreateFNPSSKDataRequest(uid, htl, (NodeSSK)key, pubKey == null);
    	req.AddSubMessage(DMT.CreateFNPRealTimeFlag(realTimeFlag));
    	return req;
	}

	private void VerifyAndCommit(byte[] headers, byte[] data) {
    	if(!isSSK) {
    		CHKBlock block = new CHKBlock(data, headers, (NodeCHK)key);
    		lock (this) {
    			finalHeaders = headers;
    		}
    		if(logMINOR) Logger.Minor(this, "Verified");
    		// Cache only in the cache, not the store. The reason for this is that
    		// requests don't go to the full distance, and therefore pollute the 
    		// store; simulations it is best to only include data from requests
    		// which go all the way i.e. inserts.
    		node.StoreShallow(block, canWriteClientCache, canWriteDatastore, tryOffersOnly);
			if(node.GetRandom().NextInt(RANDOM_REINSERT_INTERVAL) == 0)
				node.QueueRandomReinsert(block);
    	} else /*if (key instanceof NodeSSK)*/ {
    		lock (this) {
    			finalHeaders = headers;
    			finalSskData = data;
    		}
    		try {
    			SSKBlock block = new SSKBlock(data, headers, (NodeSSK)key, false);
        		if(logMINOR) Logger.Minor(this, "Verified SSK");
				node.StoreShallow(block, canWriteClientCache, canWriteDatastore, tryOffersOnly);
			} catch (KeyCollisionException e) {
				Logger.Normal(this, "Collision on "+this);
			}
    	}
	}

	private volatile bool hasForwardedRejectedOverload;
    
    /** Forward RejectedOverload to the request originator */
    protected internal override void ForwardRejectedOverload() {
		lock (this) {
			if(hasForwardedRejectedOverload) return;
			hasForwardedRejectedOverload = true;
			Monitor.PulseAll(this);
		}
		FireReceivedRejectOverload();
	}
    
    public virtual PartiallyReceivedBlock GetPRB() {
        return prb;
    }

    public virtual bool TransferStarted() {
        return prb != null;
    }

    // these are bit-masks
    internal const short WAIT_REJECTED_OVERLOAD = 1;
    internal const short WAIT_TRANSFERRING_DATA = 2;
    internal const short WAIT_FINISHED = 4;
    
    internal static readonly short WAIT_ALL = 
    	WAIT_REJECTED_OVERLOAD | WAIT_TRANSFERRING_DATA | WAIT_FINISHED;
    
    /**
     * Wait until either the transfer has started, we receive a 
     * RejectedOverload, or we get a terminal status code.
     * Must not return until we are finished - cannot timeout, because the caller will unlock
     * the UID!
     * @param mask Bitmask indicating what NOT to wait for i.e. the situation when this function
     * exited last time (see WAIT_ constants above). Bits can also be set true even though they
     * were not valid, to indicate that the caller doesn't care about that bit.
     * If zero, function will throw an IllegalArgumentException.
     * @return Bitmask indicating present situation. Can be fed back to this function,
     * if nonzero.
     */
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual short WaitUntilStatusChange(short mask) {
    	if(mask == WAIT_ALL) throw new ArgumentException("Cannot ignore all!");
    	while(true) {
    	long now = Java.CurrentTimeMillis();
    	long deadline = now + (realTimeFlag ? ((long)(5) * 60000) : ((long)(21) * 60000));
        while(true) {
        	short current = mask; // If any bits are set already, we ignore those states.
        	
       		if(hasForwardedRejectedOverload)
       			current |= WAIT_REJECTED_OVERLOAD;
        	
       		if(prb != null)
       			current |= WAIT_TRANSFERRING_DATA;
        	
        	if(status != NOT_FINISHED)
        		current |= WAIT_FINISHED;
        	
        	if(current != mask) return current;
			
            try {
            	if(now >= deadline) {
            		Logger.Error(this, "Waited more than 5 minutes for status change on " + this + " current = " + current + " and there was no change.");
            		break;
            	}
            	
            	if(logMINOR) Logger.Minor(this, "Waiting for status change on "+this+" current is "+current+" status is "+status);
                Monitor.Wait(this, (int)Math.Min(int.MaxValue, deadline - now));
                now = Java.CurrentTimeMillis(); // Is used in the next iteration so needed even without the logging
                
                if(now >= deadline) {
                    Logger.Error(this, "Waited more than 5 minutes for status change on " + this + " current = " + current + ", maybe nobody called notify()");
                    // Normally we would break; here, but we give the function a change to succeed
                    // in the next iteration and break in the above if(now >= deadline) if it
                    // did not succeed. This makes the function work if notify() is not called.
                }
            } catch (ThreadInterruptedException e) {
                // Ignore
            }
        }
    	}
    }
    
	private static readonly IRunningAverage avgTimeTaken = new TrivialRunningAverage();
	
	private static readonly IRunningAverage avgTimeTakenTransfer = new TrivialRunningAverage();
	
	private long transferTime;
	
	/** Complete the request. Note that if the request was forked (which unfortunately is
	 * possible because of timeouts awaiting Accepted/Rejected), it is *possible* that 
	 * there are other forks still running; UIDTag will wait for them. Hence a fork that 
	 * fails should NOT call this method, however a fork that succeeds SHOULD call it. 
	 * @param code The completion code.
	 * @param next The node being routed to.
	 * @param fromOfferedKey Whether this was the result of fetching an offered key.
	 */
    private void Finish(int code, PeerNode next, bool fromOfferedKey) {
    	if(logMINOR) Logger.Minor(this, "finish("+code+ ") on "+this+" from "+next);
        
    	bool doOpennet;
    	
        lock (this) {
        	if(status != NOT_FINISHED) {
        		if(logMINOR) Logger.Minor(this, "Status already set to "+status+" - returning on "+this+" would be setting "+code+" from "+next);
            	if(next != null) next.NoLongerRoutingTo(origTag, fromOfferedKey);
        		return;
        	}
            doOpennet = code == SUCCESS && !(fromOfferedKey || isSSK);
       		if(doOpennet)
       			origTag.WaitingForOpennet(next); // Call this first so we don't unlock.
       		if(next != null) next.NoLongerRoutingTo(origTag, fromOfferedKey);
       		// After calling both, THEN tell handler.
            status = code;
            if(status == SUCCESS)
            	successFrom = next;
            Monitor.PulseAll(this);
        }
        
    	bool shouldUnlock = doOpennet && next != null;
        
        if(status == SUCCESS) {
        	if((!isSSK) && transferTime > 0 && logMINOR) {
        		long timeTaken = Java.CurrentTimeMillis() - startTime;
				avgTimeTaken.Report(timeTaken);
				avgTimeTakenTransfer.Report(transferTime);
				Logger.Minor(this, "Successful CHK request took "+timeTaken+" average "+avgTimeTaken.CurrentValue());
				Logger.Minor(this, "Successful CHK request transfer "+transferTime+" average "+avgTimeTakenTransfer.CurrentValue());
				Logger.Minor(this, "Search phase: mean "+(avgTimeTaken.CurrentValue() - avgTimeTakenTransfer.CurrentValue())+"ms");
        	}
        	if(next != null) {
        		next.OnSuccess(false, isSSK);
        	}
        	// FIXME should this be called when fromOfferedKey??
       		node.GetNodeStats().RequestCompleted(true, source != null, isSSK);
        	
       		FireRequestSenderFinished(code, fromOfferedKey);
       		
       		if(doOpennet) {
       			if(FinishOpennet(next))
       				shouldUnlock = false;
       		}
        } else {
        	node.GetNodeStats().RequestCompleted(false, source != null, isSSK);
			FireRequestSenderFinished(code, fromOfferedKey);
		}
        
    	if(shouldUnlock) next.NoLongerRoutingTo(origTag, fromOfferedKey);
		
		lock (this) {
			opennetFinished = true;
			Monitor.PulseAll(this);
		}
		
    }
    
    internal virtual IAsyncMessageCallback FinishOpennetOnAck(PeerNode next) {
    	
    	return new AsyncMessageCallback_Anon1(this, next);
    }

	/** Acknowledge the opennet path folding attempt without sending a reference. Once
	 * the send completes (asynchronously), unlock everything. */
	internal virtual void AckOpennet(PeerNode next) {
		Message msg = DMT.CreateFNPOpennetCompletedAck(uid);
		// We probably should set opennetFinished after the send completes.
		try {
			next.SendAsync(msg, FinishOpennetOnAck(next), this);
		} catch (NotConnectedException e) {
			// Ignore.
		}
	}

	/** Number of ping times to simulate */
	internal static readonly double PINGS = 3.0;
	/** Standard deviation in ping times */
	internal static readonly double PINGS_STDDEV = PINGS / 6.0;
	internal static readonly double MAX_PING_TIME = RequestSender.OPENNET_TIMEOUT / 10;

    private long RandomDelayFinishOpennetLocal() {
        double pingTime =
                // Noderefs are sent as real-time
                node.GetNodeStats().GetBwlimitDelayTimeRT() +
                node.GetNodeStats().nodePinger.AveragePingTime();
        pingTime = Math.Min(pingTime, MAX_PING_TIME);
        double delay =
                ((node.GetRandom().NextGaussian() * PINGS_STDDEV) + PINGS) * pingTime;
        return Math.Max((long) delay, 0L);
    }

	/**
     * Do path folding, maybe.
     * Wait for either a CompletedAck or a ConnectDestination.
     * If the former, exit.
     * If we want a connection, reply with a ConnectReply, otherwise send a ConnectRejected and exit.
     * Add the peer.
     * @return True only if there was a fatal timeout and the caller should not unlock.
     */
    private bool FinishOpennet(PeerNode next) {
    	
    	OpennetManager om;
    	
    	try {
   			byte[] noderef = OpennetManager.WaitForOpennetNoderef(false, next, uid, this, node);
        	
        	if(noderef == null) {
        		AckOpennet(next);
        		return false;
        	}
        	
    		om = node.GetOpennet();
    		
    		if(om == null) {
        		AckOpennet(next);
        		return false;
    		}
    		
        	SimpleFieldSet @ref = OpennetManager.ValidateNoderef(noderef, 0, noderef.Length, next, false);
        	
        	if(@ref == null) {
        		AckOpennet(next);
        	    return false;
        	}
        	
        	if (!node.CanWriteDatastoreRequest(origHTL)) {
        	    // Do not path fold at all at high HTL.
        	    AckOpennet(next);
        	    return false;
        	}

			if(node.AddNewOpennetNode(@ref, ConnectionType.PATH_FOLDING) == null) {
				if(logMINOR) Logger.Minor(this, "Don't want noderef on "+this);
				// If we don't want it let somebody else have it
				lock (this) {
					opennetNoderef = noderef;
				}
				// RequestHandler will send a noderef back up, eventually, and will unlockHandler() after that point.
				// If this is a local request, we must still wait for the noderef
				// to prevent giving an indication that we are the source.
				if (source == null) {
					long delay = RandomDelayFinishOpennetLocal();
					if (logMINOR) {
						Logger.Minor(
								this,
								"Delaying opennet completion for " + TimeUtil.FormatTime(delay, 2, true));
					}
					node.GetTicker().QueueTimedJob(new Runnable(() => {
							AckOpennet(next);
						}), delay);

				} else if (origTag.ShouldStop()) {
					// Can't pass it on.
					origTag.FinishedWaitingForOpennet(next);
				}
				return false;
			} else {
				// opennetNoderef = null i.e. we want the noderef so we won't pass it further down.
				Logger.Normal(this, "Added opennet noderef in "+this+" from "+next);
			}
			
	    	// We want the node: send our reference
    		om.SendOpennetRef(true, uid, next, om.GetCrypto().MyCompressedFullRef(), this);
			origTag.FinishedWaitingForOpennet(next);

		} catch (FSParseException e) {
			Logger.Error(this, "Could not parse opennet noderef for "+this+" from "+next, e);
    		AckOpennet(next);
			return false;
		} catch (PeerParseException e) {
			Logger.Error(this, "Could not parse opennet noderef for "+this+" from "+next, e);
    		AckOpennet(next);
			return false;
		} catch (ReferenceSignatureVerificationException e) {
			Logger.Error(this, "Bad signature on opennet noderef for "+this+" from "+next+" : "+e, e);
    		AckOpennet(next);
			return false;
		} catch (NotConnectedException e) {
			// Hmmm... let the LRU deal with it
			if(logMINOR)
				Logger.Minor(this, "Not connected sending ConnectReply on "+this+" to "+next);
			origTag.FinishedWaitingForOpennet(next);
    	} catch (WaitedTooLongForOpennetNoderefException e) {
    		Logger.Error(this, "RequestSender timed out waiting for noderef from "+next+" for "+this);
    		// Not an error since it can be caused downstream.
    		origTag.TimedOutToHandlerButContinued(); // Since we will tell downstream that we are finished.
    		Logger.Warning(this, "RequestSender timed out waiting for noderef from "+next+" for "+this);
			lock (this) {
				opennetTimedOut = true;
				opennetFinished = true;
				try {
					next.SendAsync(
							DMT.CreateFNPOpennetCompletedTimeout(uid),
							FinishOpennetOnAck(next),
							this);
				} catch (NotConnectedException notConnectedException) {
					if (logMINOR) {
						Logger.Minor(this, "Not connected sending ConnectReply on " + this + " to " + next);
					}
					origTag.FinishedWaitingForOpennet(next);
				}
				Monitor.PulseAll(this);
			}
			// We need to wait.
			try {
				OpennetManager.WaitForOpennetNoderef(false, next, uid, this, node);
			} catch (WaitedTooLongForOpennetNoderefException e1) {
	    		Logger.Error(this, "RequestSender FATAL TIMEOUT out waiting for noderef from "+next+" for "+this);
				// Fatal timeout. Urgh.
				next.FatalTimeout(origTag, false);
	    		AckOpennet(next);
	    		return true;
			}
    		AckOpennet(next);
		} finally {
    		lock (this) {
    			opennetFinished = true;
    			Monitor.PulseAll(this);
    		}
    	}
		return false;
	}

    // Opennet stuff
    
    /** Have we finished all opennet-related activities? */
    private bool opennetFinished;
    
    /** Did we timeout waiting for opennet noderef? */
    private bool opennetTimedOut;
    
    /** Opennet noderef from next node */
    private byte[] opennetNoderef;
    
    public virtual byte[] WaitForOpennetNoderef() {
    	lock (this) {
    		long startTime = Java.CurrentTimeMillis();
    		while(true) {
    			if(opennetFinished) {
    				if(opennetTimedOut)
    					throw new WaitedTooLongForOpennetNoderefException();
    				if(logMINOR)
    					Logger.Minor(this, "Grabbing opennet noderef on "+this, new Exception("debug"));
    				// Only one RequestHandler may take the noderef
    				byte[] @ref = opennetNoderef;
    				opennetNoderef = null;
    				return @ref;
    			}
    			try {
    				int waitTime = (int) Math.Min(int.MaxValue, OPENNET_TIMEOUT + startTime - Java.CurrentTimeMillis());
    				if(waitTime > 0) {
    					Monitor.Wait(this, (int)Math.Min(int.MaxValue, waitTime));
    					continue;
    				}
				} catch (ThreadInterruptedException e) {
					// Ignore
					continue;
				}
				if(logMINOR) Logger.Minor(this, "Took too long waiting for opennet ref on "+this);
				return null;
    		}
    	}
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual PeerNode SuccessFrom() {
    	return successFrom;
    }
    
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual byte[] GetHeaders() {
        return finalHeaders;
    }

    public virtual int GetStatus() {
        return status;
    }

    public virtual short GetHTL() {
        return htl;
    }
    
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual byte[] GetSSKData() {
    	return finalSskData;
    }
    
    public virtual SSKBlock GetSSKBlock() {
    	return block;
    }

	private readonly object totalBytesSync = new object();
	private int totalBytesSent;
	
	public override void SentBytes(int x) {
		lock (totalBytesSync) {
			totalBytesSent += x;
		}
		if(logMINOR) Logger.Minor(this, "Sent bytes: "+x+" for "+this+" isSSK="+isSSK, new Exception("debug"));
		node.GetNodeStats().RequestSentBytes(isSSK, x);
	}
	
	public virtual int GetTotalSentBytes() {
		lock (totalBytesSync) {
			return totalBytesSent;
		}
	}
	
	private int totalBytesReceived;
	
	public override void ReceivedBytes(int x) {
		lock (totalBytesSync) {
			totalBytesReceived += x;
		}
		node.GetNodeStats().RequestReceivedBytes(isSSK, x);
	}
	
	public virtual int GetTotalReceivedBytes() {
		lock (totalBytesSync) {
			return totalBytesReceived;
		}
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual bool HasForwarded() {
		return hasForwarded;
	}

	public override void SentPayload(int x) {
		node.SentPayload(x);
		node.GetNodeStats().RequestSentBytes(isSSK, -x);
	}
	
	private int recentlyFailedTimeLeft;

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual int GetRecentlyFailedTimeLeft() {
		return recentlyFailedTimeLeft;
	}
	
	public virtual bool IsLocalRequestSearch() {
		return (source==null);
	}
	
	public virtual void AddListener(IRequestSenderListener l) {
		// Only call here if we've already called for the other listeners.
		// Therefore the callbacks will only be called once.
		bool reject=false;
		bool transfer=false;
		bool sentFinished;
		bool sentFinishedFromOfferedKey = false;
		int status;
		// LOCKING: We add the new listener. We check each notification.
		// If it has already been sent when we add the new listener, we need to send it here.
		// Otherwise we don't, it will be called by the thread processing that event, even if it's already happened.
		lock (listeners) {
			listeners.JAdd(l);
			if(logMINOR) Logger.Minor(this, "Added listener "+l+" to "+this);
			reject = sentReceivedRejectOverload;
			transfer = sentCHKTransferBegins;
			sentFinished = sentRequestSenderFinished;
			sentFinishedFromOfferedKey = completedFromOfferedKey;
		}
		transfer=transfer && TransferStarted();
		if (reject)
			l.OnReceivedRejectOverload();
		if (transfer)
			l.OnCHKTransferBegins();
		if (sentFinished) {
			// At the time when we added the listener, we had sent the status to the others.
			// Therefore, we need to send it to this one too.
			lock (this) {
				status = this.status;
			}
			if (status!=NOT_FINISHED)
				l.OnRequestSenderFinished(status, sentFinishedFromOfferedKey, this);
			else
				Logger.Error(this, "sentFinished is true but status is still NOT_FINISHED?!?! on "+this, new Exception("error"));
		}
	}
	
	private bool sentReceivedRejectOverload;
	
	private void FireReceivedRejectOverload() {
		lock (listeners) {
			if(sentReceivedRejectOverload) return;
			sentReceivedRejectOverload = true;
			foreach (IRequestSenderListener l in listeners) {
				try {
					l.OnReceivedRejectOverload();
				} catch (Exception t) {
					Logger.Error(this, "Caught: "+t, t);
				}
			}
		}
	}
	
	private bool sentCHKTransferBegins;
	
	private void FireCHKTransferBegins() {
		lock (listeners) {
			if(sentCHKTransferBegins) return;
			sentCHKTransferBegins = true;
			foreach (IRequestSenderListener l in listeners) {
				try {
					l.OnCHKTransferBegins();
				} catch (Exception t) {
					Logger.Error(this, "Caught: "+t, t);
				}
			}
		}
	}
	
	private bool sentRequestSenderFinished;
	private bool completedFromOfferedKey;
	
	private void FireRequestSenderFinished(int status, bool fromOfferedKey) {
		origTag.SetRequestSenderFinished(status);
		lock (listeners) {
			if(sentRequestSenderFinished) {
				Logger.Error(this, "Request sender finished twice: "+status+", "+fromOfferedKey+" on "+this);
				return;
			}
			sentRequestSenderFinished = true;
			completedFromOfferedKey = fromOfferedKey;
			if(logMINOR) Logger.Minor(this, "Notifying "+listeners.Size()+" listeners of status "+status);
			foreach (IRequestSenderListener l in listeners) {
				try {
					l.OnRequestSenderFinished(status, fromOfferedKey, this);
				} catch (Exception t) {
					Logger.Error(this, "Caught: "+t, t);
				}
			}
		}
	}

	private bool receivingAsync;
	
	private void ReassignToSelfOnTimeout(bool fromOfferedKey) {
		IRequestSenderListener[] list;
		lock (listeners) {
			if(sentCHKTransferBegins) {
				Logger.Error(this, "Transfer started, not dumping listeners when reassigning to self on timeout (race condition?) on "+this);
				return;
			}
			list = listeners.JToArray<IRequestSenderListener>();
			listeners.Clear();
		}
		foreach (IRequestSenderListener l in list) {
			l.OnRequestSenderFinished(TIMED_OUT, fromOfferedKey, this);
		}
		origTag.TimedOutToHandlerButContinued();
	}
	
	public virtual int GetPriority() {
		return NativeThread.HIGH_PRIORITY;
	}

	public virtual PeerNode TransferringFrom() {
		return transferringFrom;
	}

	public virtual long FetchTimeout() {
		return incomingSearchTimeout;
	}

	internal IBlockReceiverTimeoutHandler myTimeoutHandler;
	
	// FIXME this should not be necessary, we should be able to ask our listeners.
	// However at the moment NodeClientCore's realGetCHK and realGetSSK (the blocking fetches)
	// do not register a RequestSenderListener. Eventually they will be replaced with something that does.
	
	// Also we should consider whether a local RequestSenderListener added *after* the request starts should
	// impact on the decision or whether that leaks too much information. It's probably safe
	// given the amount leaked anyway! (Note that if we start the request locally we will want
	// to finish it even if incoming RequestHandler's are coalesced with it and they fail their 
	// onward transfers).
	
	private bool transferCoalesced;

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void SetTransferCoalesced() {
		transferCoalesced = true;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool IsTransferCoalesced() {
		return transferCoalesced;
	}
	
	private int searchTimeout;
	
	protected internal override void OnAccepted(PeerNode next) {
		OnAccepted(next, false, htl);
	}
	
	/** If we handled a timeout, and forked, we need to know the original HTL. */
	protected internal virtual void OnAccepted(PeerNode next, bool forked, short htl) {
		MainLoopCallback cb;
        lock (this) {
        	receivingAsync = true;
        	searchTimeout = CalculateTimeout(htl);
            cb = new MainLoopCallback(this, next, forked, searchTimeout);
        }
        cb.Schedule();
	}

	protected internal override long GetAcceptedTimeout() {
		return ACCEPTED_TIMEOUT;
	}

	protected internal override void TimedOutWhileWaiting(double load) {
		htl -= (short)Math.Max(0, (int)HopsForFatalTimeoutWaitingForPeer());
		if(htl < 0) htl = 0;
		// Timeouts while waiting for a slot are relatively normal.
		// That is, in an ideal world they wouldn't happen.
		// They happen when the network is very small, or when there is a capacity bottleneck.
		// They are best considered statistically, see the stats page.
		// Individual timeouts are therefore not very interesting...
		if(logMINOR) {
			if(source != null)
				Logger.Minor(this, "Timed out while waiting for a slot on "+this);
			else
				Logger.Minor(this, "Local request timed out while waiting for a slot on "+this);
		}
    	Finish(ROUTE_NOT_FOUND, null, false);
        node.GetFailureTable().OnFinalFailure(key, null, htl, origHTL, -1, -1, source);
	}

	protected internal override bool IsInsert() {
		return false;
	}

	protected internal override void HandleAcceptedRejectedTimeout(PeerNode next,
			UIDTag origTag) {
		
		short htl = this.htl;
		origTag.HandlingTimeout(next);

		long timeout = ((long)(1) * 60000);

		MessageFilter mf = MakeAcceptedRejectedFilter(next, timeout, origTag);
		try {
			node.GetUSM().AddAsyncFilter(mf, Anon.Of(new Anon_SlowAsyncMessageFilterCallback(), __a => { __a.onMatched_ = (m) => {
					if(m.GetSpec() == DMT.FNPRejectedLoop ||
							m.GetSpec() == DMT.FNPRejectedOverload) {
						// Ok.
						next.NoLongerRoutingTo(origTag, false);
					} else {
						// Accepted. May as well wait for the data, if any.
						OnAccepted(next, true, htl);
					}
				}; __a.shouldTimeout_ = () => {
					return false;
				}; __a.onTimeout_ = () => {
					Logger.Error(__a, "Fatal timeout waiting for Accepted/Rejected from "+next+" on "+this);
					next.FatalTimeout(origTag, false);
				}; __a.onDisconnect_ = (ctx) => {
					next.NoLongerRoutingTo(origTag, false);
				}; __a.onRestarted_ = (ctx) => {
					next.NoLongerRoutingTo(origTag, false);
				}; __a.getPriority_ = () => {
					return NativeThread.NORM_PRIORITY;
				}; }), this);
		} catch (DisconnectedException e) {
			next.NoLongerRoutingTo(origTag, false);
		}
	}


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

		public override void ShouldUpdate(){
		}
	
	}

	public partial class Runnable_Anon1 : IRunnable {
	internal RequestSender outer;

		internal Runnable_Anon1(RequestSender outer) : base() { this.outer = outer; }

    		
    		public virtual void Run() {
    			// Because we can reroute, and we apply the same timeout for each peer,
    			// it is possible for us to exceed the timeout. In which case the downstream
				// node will get impatient. So we need to reassign to self when this happens,
				// so that we don't ourselves get blamed.
				
    			bool fromOfferedKey;
    			
				lock (outer) {
					if(outer.status != NOT_FINISHED) return;
					if(outer.transferringFrom != null) return;
					outer.reassignedToSelfDueToMultipleTimeouts = true;
					fromOfferedKey = (outer.routeAttempts == 0);
				}
				
				// We are still routing, yet we have exceeded the per-peer timeout, probably due to routing to multiple nodes e.g. RNFs and accepted timeouts.
				Logger.Normal(this, "Reassigning to self on timeout: "+outer);
				
				outer.ReassignToSelfOnTimeout(fromOfferedKey);
			}
    		
    	
	}

	public partial class AsyncMessageCallback_Anon1 : IAsyncMessageCallback {
	internal RequestSender outer;

		internal PeerNode next;
		internal AsyncMessageCallback_Anon1(RequestSender outer, PeerNode next) { this.outer = outer; this.next = next; }


			internal bool completed;
			
			public virtual void Sent() {
				// Ignore
			}

			public virtual void Acknowledged() {
				lock (this) {
					if(completed) return;
					completed = true;
				}
				outer.origTag.FinishedWaitingForOpennet(next);
			}

			public virtual void Disconnected() {
				lock (this) {
					if(completed) return;
					completed = true;
				}
				outer.origTag.FinishedWaitingForOpennet(next);
			}

			public virtual void FatalError() {
				lock (this) {
					if(completed) return;
					completed = true;
				}
				outer.origTag.FinishedWaitingForOpennet(next);
			}
			
		
	}

	public partial class BlockReceiverTimeoutHandler_Anon1 : IBlockReceiverTimeoutHandler {
	internal RequestSender outer;

		internal BlockReceiverTimeoutHandler_Anon1(RequestSender outer) : base() { this.outer = outer; }


		/** The data receive has failed. A block timed out. The PRB will be cancelled as
		 * soon as we return, and that will cause the source node to consider the request
		 * finished. Meantime we don't know whether the upstream node has finished or not.
		 * So we reassign the request to ourself, and then wait for the second timeout. */
		public virtual void OnFirstTimeout() {
			outer.origTag.TimedOutToHandlerButContinued();
		}

		/** The timeout appears to have been caused by the node we are directly connected
		 * to. So we need to disconnect the node, or take other fairly strong sanctions,
		 * to avoid load management problems. */
		public virtual void OnFatalTimeout(IPeerContext receivingFrom) {
			Logger.Error(this, "Fatal timeout receiving requested block on "+this+" from "+receivingFrom);
			((PeerNode)receivingFrom).FatalTimeout();
		}
		
	
	}
}
