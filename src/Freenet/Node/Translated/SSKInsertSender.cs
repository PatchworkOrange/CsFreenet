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
 * SSKs require separate logic for inserts and requests, for various reasons:
 * - SSKs can collide.
 * - SSKs have only 1kB of data, so we can pack it into the DataReply, and we don't need to
 *   wait for a long data-transfer timeout.
 * - SSKs have pubkeys, which don't always need to be sent.
 */
public partial class SSKInsertSender : BaseSender, IPrioRunnable, IAnyInsertSender, IByteCounter {

    // Constants
    internal static readonly long ACCEPTED_TIMEOUT = ((long)(10) * 1000);

    // Basics
    internal NodeSSK myKey;
    internal long origUID;
    internal InsertTag origTag;
    /** SSK's pubkey */
    internal DSAPublicKey pubKey;
    /** SSK's pubkey's hash */
    internal byte[] pubKeyHash;
    /** Data (we know at start of insert) - can change if we get a collision */
    internal byte[] data;
    /** Headers (we know at start of insert) - can change if we get a collision */
    internal byte[] headers;
    internal bool fromStore;
    internal long startTime;
    private bool hasCollided;
    private bool hasRecentlyCollided;
    private SSKBlock block;
    private static bool logMINOR;
    private static bool logDEBUG;

    private readonly bool forkOnCacheable;
    private readonly bool preferInsert;
    private readonly bool ignoreLowBackoff;
    private readonly bool realTimeFlag;
    private InsertTag forkedRequestTag;
    
    private int status = -1;
    /** Still running */
    internal const int NOT_FINISHED = -1;
    /** Successful insert */
    internal const int SUCCESS = 0;
    /** Route not found */
    internal const int ROUTE_NOT_FOUND = 1;
    /** Internal error */
    internal const int INTERNAL_ERROR = 3;
    /** Timed out waiting for response */
    internal const int TIMED_OUT = 4;
    /** Locally Generated a RejectedOverload */
    internal const int GENERATED_REJECTED_OVERLOAD = 5;
    /** Could not get off the node at all! */
    internal const int ROUTE_REALLY_NOT_FOUND = 6;
    
    internal SSKInsertSender(SSKBlock block, long uid, InsertTag tag, short htl, PeerNode source, Freenet.Node.Node node, bool fromStore, bool canWriteClientCache, bool forkOnCacheable, bool preferInsert, bool ignoreLowBackoff, bool realTimeFlag) : base(block.GetKey(), realTimeFlag, source, node, htl, uid) {
    	this.fromStore = fromStore;
    	this.origUID = uid;
    	this.origTag = tag;
    	myKey = block.GetKey();
    	data = block.GetRawData();
    	headers = block.GetRawHeaders();
    	pubKey = myKey.GetPubKey();
    	if(pubKey == null)
    		throw new ArgumentException("Must have pubkey to insert data!!");
    	// pubKey.fingerprint() is not the same as hash(pubKey.asBytes())). FIXME it should be!
    	byte[] pubKeyAsBytes = pubKey.AsBytes();
    	pubKeyHash = SHA256.Digest(pubKeyAsBytes);
    	this.block = block;
    	startTime = Java.CurrentTimeMillis();
    	this.forkOnCacheable = forkOnCacheable;
    	this.preferInsert = preferInsert;
    	this.ignoreLowBackoff = ignoreLowBackoff;
    	this.realTimeFlag = realTimeFlag;
    }

    internal virtual void Start() {
    	node.GetExecutor().Execute(this, "SSKInsertSender for UID "+uid+" on "+node.GetDarknetPortNumber()+" at "+Java.CurrentTimeMillis());
    }
    
	public virtual void Run() {
        origTag.StartedSender();
        try {
            RouteRequests();
        } catch (Exception t) {
            Logger.Error(this, "Caught "+t, t);
            if(status == NOT_FINISHED)
            	Finish(INTERNAL_ERROR, null);
        } finally {
        	if(logMINOR) Logger.Minor(this, "Finishing "+this);
            if(status == NOT_FINISHED)
            	Finish(INTERNAL_ERROR, null);
            origTag.FinishedSender();
        	if(forkedRequestTag != null)
        		forkedRequestTag.FinishedSender();
        }
	}

	internal const int MAX_HIGH_HTL_FAILURES = 5;
	
    protected internal override void RouteRequests() {
        PeerNode next = null;
        // While in no-cache mode, we don't decrement HTL on a RejectedLoop or similar, but we only allow a limited number of such failures before RNFing.
        int highHTLFailureCount = 0;
        bool starting = true;
        while(true) {
            /*
             * If we haven't routed to any node yet, decrement according to the source.
             * If we have, decrement according to the node which just failed.
             * Because:
             * 1) If we always decrement according to source then we can be at max or min HTL
             * for a long time while we visit *every* peer node. This is BAD!
             * 2) The node which just failed can be seen as the requestor for our purposes.
             */
            // Decrement at this point so we can DNF immediately on reaching HTL 0.
            bool canWriteStorePrev = node.CanWriteDatastoreInsert(htl);
            if((!starting) && (!canWriteStorePrev)) {
            	// We always decrement on starting a sender.
            	// However, after that, if our HTL is above the no-cache threshold,
            	// we do not want to decrement the HTL for trivial rejections (e.g. RejectedLoop),
            	// because we would end up caching data too close to the originator.
            	// So allow 5 failures and then RNF.
            	if(highHTLFailureCount++ >= MAX_HIGH_HTL_FAILURES) {
            		if(logMINOR) Logger.Minor(this, "Too many failures at non-cacheable HTL");
                    Finish(ROUTE_NOT_FOUND, null);
                    return;
            	}
            	if(logMINOR) Logger.Minor(this, "Allowing failure "+highHTLFailureCount+" htl is still "+htl);
            } else {
                htl = node.DecrementHTL(hasForwarded ? next : source, htl);
                if(logMINOR) Logger.Minor(this, "Decremented HTL to "+htl);
            }
            starting = false;
            if(htl <= 0) {
                // Send an InsertReply back
        		if(!hasForwarded)
        			origTag.SetNotRoutedOnwards();
                Finish(SUCCESS, null);
                return;
            }
            
        	if(origTag.ShouldStop()) {
        		Finish(SUCCESS, null);
        		return;
        	}
        	
            if( node.CanWriteDatastoreInsert(htl) && (!canWriteStorePrev) && forkOnCacheable && forkedRequestTag == null) {
            	// FORK! We are now cacheable, and it is quite possible that we have already gone over the ideal sink nodes,
            	// in which case if we don't fork we will miss them, and greatly reduce the insert's reachability.
            	// So we fork: Create a new UID so we can go over the previous hops again if they happen to be good places to store the data.
            	
            	// Existing transfers will keep their existing UIDs, since they copied the UID in the constructor.
            	// Both local and remote inserts can be forked here: If it has reached this HTL, it means it's already been routed to some nodes.
            	
            	uid = node.GetClientCore().MakeUID();
            	forkedRequestTag = new InsertTag(true, InsertTag.START.REMOTE, source, realTimeFlag, uid, node);
            	forkedRequestTag.ReassignToSelf();
            	forkedRequestTag.StartedSender();
            	forkedRequestTag.UnlockHandler();
				forkedRequestTag.SetAccepted();
            	Logger.Normal(this, "FORKING SSK INSERT "+origUID+" to "+uid);
            	nodesRoutedTo.Clear();
            	node.GetTracker().LockUID(forkedRequestTag);
            }
            
            // Route it
            next = node.GetPeers().CloserPeer(forkedRequestTag == null ? source : null, nodesRoutedTo, target, true, node.IsAdvancedModeEnabled(), -1, null,
			        null, htl, ignoreLowBackoff ? Node.LOW_BACKOFF : 0, source == null, realTimeFlag, newLoadManagement);
            
            if(next == null) {
                // Backtrack
        		if(!hasForwarded)
        			origTag.SetNotRoutedOnwards();
                Finish(ROUTE_NOT_FOUND, null);
                return;
            }
            
            InsertTag thisTag = forkedRequestTag;
            if(forkedRequestTag == null) thisTag = origTag;
            
            InnerRouteRequests(next, thisTag);
            return;
        }            
    }
    
    private void HandleNoPubkeyAccepted(PeerNode next, InsertTag thisTag) {
    	// FIXME implementing two stage timeout would likely involve forking at this point.
    	// The problem is the peer has now got everything it needs to run the insert!
    	
		// Try to propagate back to source
		Logger.Error(this, "Timeout waiting for FNPSSKPubKeyAccepted on "+next);
		next.LocalRejectedOverload("Timeout2", realTimeFlag);
		// This is a local timeout, they should send it immediately.
		ForwardRejectedOverload();
		next.FatalTimeout(thisTag, false);
	}

	private MessageFilter MakeSearchFilter(PeerNode next,
			int searchTimeout) {
        /** What are we waiting for now??:
         * - FNPRouteNotFound - couldn't exhaust HTL, but send us the 
         *   data anyway please
         * - FNPInsertReply - used up all HTL, yay
         * - FNPRejectOverload - propagating an overload error :(
         * - FNPDataFound - target already has the data, and the data is
         *   an SVK/SSK/KSK, therefore could be different to what we are
         *   inserting.
         * - FNPDataInsertRejected - the insert was invalid
         */
        
        MessageFilter mfInsertReply = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(searchTimeout).SetType(DMT.FNPInsertReply);
        MessageFilter mfRejectedOverload = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(searchTimeout).SetType(DMT.FNPRejectedOverload);
        MessageFilter mfRouteNotFound = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(searchTimeout).SetType(DMT.FNPRouteNotFound);
        MessageFilter mfDataInsertRejected = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(searchTimeout).SetType(DMT.FNPDataInsertRejected);
        MessageFilter mfSSKDataFoundHeaders = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(searchTimeout).SetType(DMT.FNPSSKDataFoundHeaders);
        
        return mfRouteNotFound.Or(mfInsertReply.Or(mfRejectedOverload.Or(mfDataInsertRejected.Or(mfSSKDataFoundHeaders))));
	}

	private DO HandleMessage(Message msg, PeerNode next, InsertTag thisTag) {
		if (msg.GetSpec() == DMT.FNPRejectedOverload) {
			if(HandleRejectedOverload(msg, next, thisTag)) return DO.NEXT_PEER;
			else return DO.WAIT;
		}

		if (msg.GetSpec() == DMT.FNPRouteNotFound) {
			HandleRouteNotFound(msg, next, thisTag);
			// Finished as far as this node is concerned
			return DO.NEXT_PEER;
		}

		if (msg.GetSpec() == DMT.FNPDataInsertRejected) {
			HandleDataInsertRejected(msg, next, thisTag);
			return DO.NEXT_PEER; // What else can we do?
		}
		
		if(msg.GetSpec() == DMT.FNPSSKDataFoundHeaders) {
			return HandleSSKDataFoundHeaders(msg, next, thisTag);
		}
		
		if (msg.GetSpec() != DMT.FNPInsertReply) {
			Logger.Error(this, "Unknown reply: " + msg);
			Finish(INTERNAL_ERROR, next);
			return DO.FINISHED;
		}
				
		// Our task is complete
		next.SuccessNotOverload(realTimeFlag);
		Finish(SUCCESS, next);
		return DO.FINISHED;

    }

    public partial class DO : JavaEnum<DO> {
	public static readonly DO FINISHED = new DO(0, "FINISHED");
	public static readonly DO WAIT = new DO(1, "WAIT");
	public static readonly DO NEXT_PEER = new DO(2, "NEXT_PEER");

	internal DO(int __ordinal, string __name) : base(__ordinal, __name) { }
}

	private static readonly long TIMEOUT_AFTER_ACCEPTEDREJECTED_TIMEOUT = ((long)(60) * 1000);

	protected internal override void HandleAcceptedRejectedTimeout(PeerNode next, UIDTag tag) {
		// It could still be running. So the timeout is fatal to the node.
		// This is a WARNING not an ERROR because it's possible that the problem is we simply haven't been able to send the message yet, because we don't use sendSync().
		// FIXME use a callback to rule this out and log an ERROR.
		Logger.Warning(this, "Timeout awaiting Accepted/Rejected "+this+" to "+next);
		// Use the right UID here, in case we fork.
		long uid = tag.uid;
		tag.HandlingTimeout(next);
		// The node didn't accept the request. So we don't need to send them the data.
		// However, we do need to wait a bit longer to try to postpone the fatalTimeout().
		// Somewhat intricate logic to try to avoid fatalTimeout() if at all possible.
		MessageFilter mf = MakeAcceptedRejectedFilter(next, TIMEOUT_AFTER_ACCEPTEDREJECTED_TIMEOUT, tag);
		try {
			node.GetUSM().AddAsyncFilter(mf, Anon.Of(new Anon_SlowAsyncMessageFilterCallback(), __a => { __a.onMatched_ = (m) => {
					if(m.GetSpec() == DMT.FNPRejectedLoop ||
							m.GetSpec() == DMT.FNPRejectedOverload) {
						// Ok.
						next.NoLongerRoutingTo(tag, false);
					} else {
						; // Assert(m.GetSpec() == DMT.FNPSSKAccepted)
						if(logMINOR)
							Logger.Minor(__a, "Accepted after timeout on "+this+" - will not send DataInsert, waiting for RejectedTimeout");
						if(logMINOR) Logger.Minor(__a, "Forked timed out insert but not going to send DataInsert on "+this+" to "+next);
						// We are not going to send the DataInsert.
						// We have moved on, and we don't want inserts to fork unnecessarily.
						// However, we need to send a DataInsertRejected, or two-stage timeout will happen.
						try {
							next.SendAsync(DMT.CreateFNPDataInsertRejected(uid, DMT.DATA_INSERT_REJECTED_TIMEOUT_WAITING_FOR_ACCEPTED), Anon.Of(new Anon_AsyncMessageCallback(), __a => { __a.sent_ = () => {
									// Ignore.
									if(logDEBUG) Logger.Debug(__a, "DataInsertRejected sent after accepted timeout on "+this);
								}; __a.acknowledged_ = () => {
									if(logDEBUG) Logger.Debug(__a, "DataInsertRejected acknowledged after accepted timeout on "+this);
									next.NoLongerRoutingTo(tag, false);
								}; __a.disconnected_ = () => {
									if(logDEBUG) Logger.Debug(__a, "DataInsertRejected peer disconnected after accepted timeout on "+this);
									next.NoLongerRoutingTo(tag, false);
								}; __a.fatalError_ = () => {
									if(logDEBUG) Logger.Debug(__a, "DataInsertRejected fatal error after accepted timeout on "+this);
									next.NoLongerRoutingTo(tag, false);
								}; }), this);
						} catch (NotConnectedException e) {
							next.NoLongerRoutingTo(tag, false);
						}
					}
				}; __a.shouldTimeout_ = () => {
					return false;
				}; __a.onTimeout_ = () => {
					Logger.Error(__a, "Fatal: No Accepted/Rejected for "+this);
					next.FatalTimeout(tag, false);
				}; __a.onDisconnect_ = (ctx) => {
					next.NoLongerRoutingTo(tag, false);
				}; __a.onRestarted_ = (ctx) => {
					next.NoLongerRoutingTo(tag, false);
				}; __a.getPriority_ = () => {
					return NativeThread.NORM_PRIORITY;
				}; }), this);
		} catch (DisconnectedException e) {
			next.NoLongerRoutingTo(tag, false);
		}
	}

    /** @return True if fatal and we should try another node, false if just relayed so 
     * we should wait for more responses. */
    private bool HandleRejectedOverload(Message msg, PeerNode next, InsertTag thisTag) {
		// Probably non-fatal, if so, we have time left, can try next one
		if (msg.GetBoolean(DMT.IS_LOCAL)) {
			next.LocalRejectedOverload("ForwardRejectedOverload4", realTimeFlag);
			if(logMINOR) Logger.Minor(this,
					"Local RejectedOverload, moving on to next peer");
			// Give up on this one, try another
        	next.NoLongerRoutingTo(thisTag, false);
			return true;
		} else {
			ForwardRejectedOverload();
		}
		return false; // Wait for any further response
	}

	private void HandleRouteNotFound(Message msg, PeerNode next, InsertTag thisTag) {
		if(logMINOR) Logger.Minor(this, "Rejected: RNF");
		short newHtl = msg.GetShort(DMT.HTL);
		if(newHtl < 0) newHtl = 0;
		if (htl > newHtl)
			htl = newHtl;
		next.SuccessNotOverload(realTimeFlag);
    	next.NoLongerRoutingTo(thisTag, false);
	}

	private void HandleDataInsertRejected(Message msg, PeerNode next, InsertTag thisTag) {
		next.SuccessNotOverload(realTimeFlag);
		short reason = msg.GetShort(DMT.DATA_INSERT_REJECTED_REASON);
		if(logMINOR) Logger.Minor(this, "DataInsertRejected: " + reason);
		if (reason == DMT.DATA_INSERT_REJECTED_VERIFY_FAILED) {
			if (fromStore) {
				// That's odd...
				Logger.Error(this,"Verify failed on next node "
						+ next + " for DataInsert but we were sending from the store!");
			}
		}
		Logger.Error(this, "SSK insert rejected! Reason="
				+ DMT.GetDataInsertRejectedReason(reason));
    	next.NoLongerRoutingTo(thisTag, false);
	}

	/** @return True if we got new data and are propagating it. False if something failed
     * and we need to try the next node. */
	private DO HandleSSKDataFoundHeaders(Message msg, PeerNode next, InsertTag thisTag) {
		
		/**
		 * Data was already on node, and was NOT equal to what we sent. COLLISION!
		 * 
		 * We can either accept the old data or the new data.
		 * OLD DATA:
		 * - KSK-based stuff is usable. Well, somewhat; a node could spoof KSKs on
		 * receiving an insert, (if it knows them in advance), but it cannot just 
		 * start inserts to overwrite old SSKs.
		 * - You cannot "update" an SSK.
		 * NEW DATA:
		 * - KSK-based stuff not usable. (Some people think this is a good idea!).
		 * - Illusion of updatability. (VERY BAD IMHO, because it's not really
		 * updatable... FIXME implement TUKs; would determine latest version based
		 * on version number, and propagate on request with a certain probability or
		 * according to time. However there are good arguments to do updating at a
		 * higher level (e.g. key bottleneck argument), and TUKs should probably be 
		 * distinct from SSKs.
		 * 
		 * For now, accept the "old" i.e. preexisting data.
		 */
		Logger.Normal(this, "Got collision on "+myKey+" ("+uid+") sending to "+next.GetPeer());
		
		headers = ((ShortBuffer) msg.GetObject(DMT.BLOCK_HEADERS)).GetData();
		// Wait for the data
		MessageFilter mfData = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(SSKInsertHandler.DATA_INSERT_TIMEOUT).SetType(DMT.FNPSSKDataFoundData);
		Message dataMessage;
		try {
			dataMessage = node.GetUSM().WaitFor(mfData, this);
		} catch (DisconnectedException e) {
			if(logMINOR)
				Logger.Minor(this, "Disconnected: "+next+" getting datareply for "+this);
			next.NoLongerRoutingTo(thisTag, false);
			return DO.NEXT_PEER;
		}
		if(dataMessage == null) {
			Logger.Error(this, "Got headers but not data for datareply for insert from "+this);
			next.NoLongerRoutingTo(thisTag, false);
			return DO.NEXT_PEER;
		}
		// collided, overwrite data with remote data
		try {
			data = ((ShortBuffer) dataMessage.GetObject(DMT.DATA)).GetData();
			block = new SSKBlock(data, headers, block.GetKey(), false);
			
			lock (this) {
				hasRecentlyCollided = true;
				hasCollided = true;
				Monitor.PulseAll(this);
			}
			
			// The node will now propagate the new data. There is no need to move to the next node yet.
			return DO.WAIT;
		} catch (SSKVerifyException e) {
			Logger.Error(this, "Invalid SSK from remote on collusion: " + this + ":" +block);
			Finish(INTERNAL_ERROR, next);
			return DO.FINISHED;
		}
	}

	protected internal override MessageFilter MakeAcceptedRejectedFilter(PeerNode next,
			long acceptedTimeout, UIDTag tag) {
		// Use the right UID here, in case we fork.
		long uid = tag.uid;
        /*
         * Because messages may be re-ordered, it is
         * entirely possible that we get a non-local RejectedOverload,
         * followed by an Accepted. So we must loop here.
         */
        
        MessageFilter mfAccepted = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(acceptedTimeout).SetType(DMT.FNPSSKAccepted);
        MessageFilter mfRejectedLoop = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(acceptedTimeout).SetType(DMT.FNPRejectedLoop);
        MessageFilter mfRejectedOverload = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(acceptedTimeout).SetType(DMT.FNPRejectedOverload);
        return mfAccepted.Or(mfRejectedLoop.Or(mfRejectedOverload));
	}

	private bool hasForwardedRejectedOverload;
    
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual bool ReceivedRejectedOverload() {
    	return hasForwardedRejectedOverload;
    }
    
    /** Forward RejectedOverload to the request originator.
     * DO NOT CALL if have a *local* RejectedOverload.
     */
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] protected internal override void ForwardRejectedOverload() {
    	if(hasForwardedRejectedOverload) return;
    	hasForwardedRejectedOverload = true;
   		Monitor.PulseAll(this);
	}
    
    private void Finish(int code, PeerNode next) {
    	if(logMINOR) Logger.Minor(this, "Finished: "+GetStatusString(code)+" on "+this+" from "+(next == null ? "(null)" : next.ShortToString()), new Exception("debug"));
    	
    	if(next != null) {
    		if(origTag != null) next.NoLongerRoutingTo(origTag, false);
    		if(forkedRequestTag != null) next.NoLongerRoutingTo(forkedRequestTag, false);
    	}
    	
    	lock (this) {
    		if(status != NOT_FINISHED && status != TIMED_OUT)
    			throw new InvalidOperationException("finish() called with "+code+" when was already "+status);
    		
    		if((code == ROUTE_NOT_FOUND) && !hasForwarded)
    			code = ROUTE_REALLY_NOT_FOUND;
    		
    		if(status != TIMED_OUT) {
    			status = code;
    			Monitor.PulseAll(this);
    		}
        }

        if(code == SUCCESS && next != null)
        	next.OnSuccess(true, true);
        
        if(logMINOR) Logger.Minor(this, "Set status code: "+GetStatusString());
        // Nothing to wait for, no downstream transfers, just exit.
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual int GetStatus() {
        return status;
    }
    
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual short GetHTL() {
        return htl;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual string GetStatusString() {
    	return GetStatusString(status);
    }
    
    /**
     * @return The current status as a string
     */
    public static string GetStatusString(int status) {
        if(status == SUCCESS)
            return "SUCCESS";
        if(status == ROUTE_NOT_FOUND)
            return "ROUTE NOT FOUND";
        if(status == NOT_FINISHED)
            return "NOT FINISHED";
        if(status == INTERNAL_ERROR)
        	return "INTERNAL ERROR";
        if(status == TIMED_OUT)
        	return "TIMED OUT";
        if(status == GENERATED_REJECTED_OVERLOAD)
        	return "GENERATED REJECTED OVERLOAD";
        if(status == ROUTE_REALLY_NOT_FOUND)
        	return "ROUTE REALLY NOT FOUND";
        return "UNKNOWN STATUS CODE: "+status;
    }

	public virtual bool SentRequest() {
		return hasForwarded;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool HasRecentlyCollided() {
		bool status = hasRecentlyCollided;
		hasRecentlyCollided = false;
		return status;
	}
	
	public virtual bool HasCollided() {
		return hasCollided;
	}
	
	public virtual byte[] GetPubkeyHash() {
		return headers;
	}

	public virtual byte[] GetHeaders() {
		return headers;
	}
	
	public virtual byte[] GetData() {
		return data;
	}

	public virtual SSKBlock GetBlock() {
		return block;
	}

	public virtual long GetUID() {
		return uid;
	}

	private readonly object totalBytesSync = new object();
	private int totalBytesSent;
	
	public override void SentBytes(int x) {
		lock (totalBytesSync) {
			totalBytesSent += x;
		}
		node.GetNodeStats().InsertSentBytes(true, x);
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
		node.GetNodeStats().InsertReceivedBytes(true, x);
	}
	
	public virtual int GetTotalReceivedBytes() {
		lock (totalBytesSync) {
			return totalBytesReceived;
		}
	}

	public override void SentPayload(int x) {
		node.SentPayload(x);
		node.GetNodeStats().InsertSentBytes(true, -x);
	}

	public virtual int GetPriority() {
		return NativeThread.HIGH_PRIORITY;
	}

	public override string ToString() {
		return "SSKInsertSender:" + myKey+":"+uid;
	}

	public virtual PeerNode[] GetRoutedTo() {
		return this.nodesRoutedTo.JToArray<PeerNode>();
	}

	protected internal override Message CreateDataRequest() {
        Message request = DMT.CreateFNPSSKInsertRequestNew(uid, htl, myKey);
        if(forkOnCacheable != Node.FORK_ON_CACHEABLE_DEFAULT) {
        	request.AddSubMessage(DMT.CreateFNPSubInsertForkControl(forkOnCacheable));
        }
        if(ignoreLowBackoff != Node.IGNORE_LOW_BACKOFF_DEFAULT) {
        	request.AddSubMessage(DMT.CreateFNPSubInsertIgnoreLowBackoff(ignoreLowBackoff));
        }
        if(preferInsert != Node.PREFER_INSERT_DEFAULT) {
        	request.AddSubMessage(DMT.CreateFNPSubInsertPreferInsert(preferInsert));
        }
    	request.AddSubMessage(DMT.CreateFNPRealTimeFlag(realTimeFlag));
        return request;
	}

	protected internal override long GetAcceptedTimeout() {
		return ACCEPTED_TIMEOUT;
	}

	protected internal override void TimedOutWhileWaiting(double load) {
		htl -= (short)Math.Max(0, (int)HopsForFatalTimeoutWaitingForPeer());
		if(htl < 0) htl = 0;
        // Backtrack, i.e. RNF.
		if(!hasForwarded)
			origTag.SetNotRoutedOnwards();
        Finish(ROUTE_NOT_FOUND, null);
	}
	
	private bool needPubKey;
	
	protected internal override bool IsAccepted(Message msg) {
		if(msg.GetSpec() == DMT.FNPSSKAccepted) {
			needPubKey = msg.GetBoolean(DMT.NEED_PUB_KEY);
			return true;
		} else return false;
	}

	protected internal override void OnAccepted(PeerNode next) {
        if(logMINOR) Logger.Minor(this, "Got Accepted on "+this);
        
        InsertTag thisTag = forkedRequestTag;
        if(forkedRequestTag == null) thisTag = origTag;
        
        // Send the headers and data
        
        Message headersMsg = DMT.CreateFNPSSKInsertRequestHeaders(uid, headers, realTimeFlag);
        Message dataMsg = DMT.CreateFNPSSKInsertRequestData(uid, data, realTimeFlag);
        
        try {
			next.SendAsync(headersMsg, null, this);
			next.SendSync(dataMsg, this, realTimeFlag);
			SentPayload(data.Length);
		} catch (NotConnectedException e1) {
			if(logMINOR) Logger.Minor(this, "Not connected to "+next);
			next.NoLongerRoutingTo(thisTag, false);
			RouteRequests();
			return;
		} catch (SyncSendWaitedTooLongException e) {
			Logger.Error(this, "Waited too long to send "+dataMsg+" to "+next+" on "+this);
			next.NoLongerRoutingTo(thisTag, false);
			RouteRequests();
			return;
		}
        
        // Do we need to send them the pubkey?
        
		if(needPubKey) {
        	Message pkMsg = DMT.CreateFNPSSKPubKey(uid, pubKey, realTimeFlag);
        	try {
        		next.SendSync(pkMsg, this, realTimeFlag);
        	} catch (NotConnectedException e) {
        		if(logMINOR) Logger.Minor(this, "Node disconnected while sending pubkey: "+next);
				next.NoLongerRoutingTo(thisTag, false);
				RouteRequests();
				return;
        	} catch (SyncSendWaitedTooLongException e) {
        		Logger.Warning(this, "Took too long to send pubkey to "+next+" on "+this);
				next.NoLongerRoutingTo(thisTag, false);
				RouteRequests();
				return;
			}
        	
        	// Wait for the SSKPubKeyAccepted
        	
        	// FIXME doubled the timeout because handling it properly would involve forking.
        	MessageFilter mf1 = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(ACCEPTED_TIMEOUT*2).SetType(DMT.FNPSSKPubKeyAccepted);
        	
        	Message newAck;
			try {
				newAck = node.GetUSM().WaitFor(mf1, this);
			} catch (DisconnectedException e) {
				if(logMINOR) Logger.Minor(this, "Disconnected from "+next);
				next.NoLongerRoutingTo(thisTag, false);
				RouteRequests();
				return;
			}
        	
        	if(newAck == null) {
        		HandleNoPubkeyAccepted(next, thisTag);
				// Try another peer
    			RouteRequests();
    			return;
        	}
        }
        
        // We have sent them the pubkey, and the data.
        // Wait for the response.
        
		MessageFilter mf = MakeSearchFilter(next, CalculateTimeout(htl));
        
        while (true) {
        	Message msg;
			try {
				msg = node.GetUSM().WaitFor(mf, this);
			} catch (DisconnectedException e) {
				Logger.Normal(this, "Disconnected from " + next
						+ " while waiting for InsertReply on " + this);
				next.NoLongerRoutingTo(thisTag, false);
				break;
			}

			if (msg == null) {
				
				// First timeout.
				Logger.Warning(this, "Timeout waiting for reply after Accepted in "+this+" from "+next);
				next.LocalRejectedOverload("AfterInsertAcceptedTimeout", realTimeFlag);
				ForwardRejectedOverload();
				Finish(TIMED_OUT, next);
				
				// Wait for second timeout.
				while(true) {
					
					try {
						msg = node.GetUSM().WaitFor(mf, this);
					} catch (DisconnectedException e) {
						Logger.Normal(this, "Disconnected from " + next
								+ " while waiting for InsertReply on " + this);
						next.NoLongerRoutingTo(thisTag, false);
						return;
					}
					
					if(msg == null) {
						// Second timeout.
						Logger.Error(this, "Fatal timeout waiting for reply after Accepted on "+this+" from "+next);
						next.FatalTimeout(thisTag, false);
						return;
					}
					
					DO action = HandleMessage(msg, next, thisTag);
					
					if(action == DO.FINISHED)
						return;
					else if(action == DO.NEXT_PEER) {
						next.NoLongerRoutingTo(thisTag, false);
						return; // Don't try others
					}
					// else if(action == DO.WAIT) continue;
					
				}
			}
			
			DO action_1 = HandleMessage(msg, next, thisTag);
			
			if(action_1 == DO.FINISHED)
				return;
			else if(action_1 == DO.NEXT_PEER)
				break;
			// else if(action == DO.WAIT) continue;
        }
		RouteRequests();
	}

	protected internal override bool IsInsert() {
		return true;
	}
	
	protected internal override PeerNode SourceForRouting() {
		if(forkedRequestTag != null) return null;
		return source;
	}

	protected internal override long IgnoreLowBackoff() {
		return ignoreLowBackoff ? Node.LOW_BACKOFF : 0;
	}

}
