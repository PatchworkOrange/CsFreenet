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
using IBlockTransmitterCompletion = Freenet.IO.Xfer.BlockTransmitter.IBlockTransmitterCompletion;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class CHKInsertSender : BaseSender, IPrioRunnable, IAnyInsertSender, IByteCounter {
	
	public partial class BackgroundTransfer : IPrioRunnable, ISlowAsyncMessageFilterCallback {
	internal CHKInsertSender outer;

		internal readonly long uid;
		/** Node we are waiting for response from */
		internal PeerNode pn;
		/** We may be sending data to that node */
		internal BlockTransmitter bt;
		/** Have we received notice of the downstream success
		 * or failure of dependant transfers from that node?
		 * Includes timing out. */
		internal bool receivedCompletionNotice;
		/** Set when we fatally timeout, or when we get a completion other than a timeout. */
		internal bool finishedWaiting;

		/** Was the notification of successful transfer? */
		internal bool completionSucceeded;
		
		/** Have we completed the immediate transfer? */
		internal bool completedTransfer;
		/** Did it succeed? */
		//boolean transferSucceeded;
		
		/** Do we have the InsertReply, RNF or similar completion? If not,
		 * there is no point starting to wait for a timeout. */
		internal bool gotInsertReply;
		/** Have we started the first wait? We start waiting when we have 
		 * completed the transfer AND received an InsertReply, RNF or similar. */
		internal bool startedWait;
		/** Has the background transfer been terminated due to not receiving
		 * an InsertReply, or due to disconnection etc? */
		internal bool killed;
		
		internal readonly InsertTag thisTag;
		
		internal BackgroundTransfer(CHKInsertSender outer, PeerNode pn, PartiallyReceivedBlock prb, InsertTag thisTag) { this.outer = outer;
			this.pn = pn;
			this.uid = outer.uid;
			this.thisTag = thisTag;
			bt = new BlockTransmitter(outer.node.GetUSM(), outer.node.GetTicker(), pn, uid, prb, outer, BlockTransmitter.NEVER_CASCADE,
					Anon.Of(new Anon_BlockTransmitterCompletion(), __a => { __a.blockTransferFinished_ = (success) => {
					if(logMINOR) Logger.Minor(__a, "Transfer completed: "+success+" for "+__a);
					this.CompletedTransfer(success);
					// Double-check that the node is still connected. Pointless to wait otherwise.
					if (pn.IsConnected() && success) {
						lock (outer.backgroundTransfers) {
							if(!gotInsertReply) return;
							if(startedWait) return;
							startedWait = true;
						}
						StartWait();
					} else {
						this.ReceivedNotice(false, false, false);
						pn.LocalRejectedOverload("TransferFailedInsert", outer.realTimeFlag);
					}
				}; }), outer.realTimeFlag, outer.node.GetNodeStats());
		}
		
		/** Start waiting for an acknowledgement or timeout. Caller must ensure
		 * that the transfer has succeeded and we have received an RNF, InsertReply
		 * or other valid completion. The timeout is relative to that, since up
		 * to that point we could still be routing. */
		internal virtual void StartWait() {
			if(logMINOR) Logger.Minor(this, "Waiting for completion notification from "+this);
			//synch-version: this.receivedNotice(waitForReceivedNotification(this));
			//Add ourselves as a listener for the longterm completion message of this transfer, then gracefully exit.
			try {
				outer.node.GetUSM().AddAsyncFilter(GetNotificationMessageFilter(false), this, null);
			} catch (DisconnectedException e) {
				// Normal
				if(logMINOR)
					Logger.Minor(this, "Disconnected while adding filter");
				this.CompletedTransfer(false);
				this.ReceivedNotice(false, false, true);
			}
		}
		
		internal virtual void Start() {
			outer.node.GetExecutor().Execute(this, "CHKInsert-BackgroundTransfer for "+uid+" to "+pn.GetPeer());
		}
		
		public virtual void Run() {
			try {
				this.RealRun();
			} catch (Exception t) {
				this.CompletedTransfer(false);
				this.ReceivedNotice(false, false, true);
				Logger.Error(this, "Caught "+t, t);
			}
		}
		
		internal virtual void RealRun() {
			bt.SendAsync();
			// REDFLAG: Load limiting:
			// No confirmation that it has finished, and it won't finish immediately on the transfer finishing.
			// So don't try to thisTag.removeRoutingTo(next), just assume it keeps running until the whole insert finishes.
		}
		
		internal virtual void CompletedTransfer(bool success) {
			lock (outer.backgroundTransfers) {
				//transferSucceeded = success; //FIXME Don't used
				completedTransfer = true;
				Monitor.PulseAll(outer.backgroundTransfers);
			}
			if(!success) {
				outer.SetTransferTimedOut();
			}
		}
		
		/** @param timeout Whether this completion is the result of a timeout.
		 * @return True if we should wait again, false if we have already received a notice or timed out. */
		internal virtual bool ReceivedNotice(bool success, bool timeout, bool kill) {
			if(logMINOR) Logger.Minor(this, "Received notice: "+success+(timeout ? " (timeout)" : "")+" on "+this);
			bool noUnlockPeer = false;
			bool gotFatalTimeout = false;
			lock (outer.backgroundTransfers) {
				if(finishedWaiting) {
					if(!(killed || kill))
						Logger.Error(this, "Finished waiting already yet receivedNotice("+success+","+timeout+","+kill+")", new Exception("error"));
					return false;
				}
				if(killed) {
					// Do nothing. But do unlock.
				} else if(kill) {
					killed = true;
					finishedWaiting = true;
					receivedCompletionNotice = true;
					completionSucceeded = false;
				} else {
					if (receivedCompletionNotice) {
						// Two stage timeout.
						if(logMINOR) Logger.Minor(this, "receivedNotice("+success+"), already had receivedNotice("+completionSucceeded+")");
						if(timeout) {
							// Fatal timeout.
							finishedWaiting = true;
							gotFatalTimeout = true;
						}
					} else {
						// Normal completion.
						completionSucceeded = success;
						receivedCompletionNotice = true;
						if(!timeout) // Any completion mode other than a timeout immediately sets finishedWaiting, because we won't wait any longer.
							finishedWaiting = true;
						else {
							// First timeout but not had second timeout yet.
							// Unlock downstream (below), but will wait here for the peer to fatally timeout.
							// UIDTag will automatically reassign to self when the time comes if we call handlingTimeout() here, and will avoid unnecessarily logging errors.
							// LOCKING: Note that it is safe to call the tag within the lock since we always take the UIDTag lock last.
							thisTag.HandlingTimeout(pn);
							noUnlockPeer = true;
						}
					}
				}
				if(!noUnlockPeer)
					startedWait = true; // Prevent further wait's.
			}
			if((!gotFatalTimeout) && (!success)) {
				outer.SetTransferTimedOut();
			}
			if(!noUnlockPeer)
				// Downstream (away from originator), we need to stay locked on the peer until the fatal timeout / the delayed notice.
				// Upstream (towards originator), of course, we can unlockHandler() as soon as all the transfers are finished.
				// LOCKING: Do this outside the lock as pn can do heavy stuff in response (new load management).
				pn.NoLongerRoutingTo(thisTag, false);
			lock (outer.backgroundTransfers) {
				// Avoid "Unlocked handler but still routing to yet not reassigned".
				if(!gotFatalTimeout) {
					Monitor.PulseAll(outer.backgroundTransfers);
				}
			}
			if(timeout && gotFatalTimeout) {
				Logger.Error(this, "Second timeout waiting for final ack from "+pn+" on "+this);
				pn.FatalTimeout(thisTag, false);
				return false;
			}
			return true;
		}
		
		public virtual void OnMatched(Message m) {
			pn.SuccessNotOverload(outer.realTimeFlag);
			PeerNode source = (PeerNode) m.GetSource();
			// pn cannot be null, because the filters will prevent garbage collection of the nodes
			
			if(this.pn.JEquals(source)) {
				bool anyTimedOut = m.GetBoolean(DMT.ANY_TIMED_OUT);
				if(anyTimedOut) {
					outer.SetTransferTimedOut();
				}
				ReceivedNotice(!anyTimedOut, false, false);
			} else {
				Logger.Error(this, "received completion notice for wrong node: "+source+" != "+this.pn);
			}			
		}
		
		public virtual bool ShouldTimeout() {
			//AFIACS, this will still let the filter timeout, but not call onMatched() twice.
			return finishedWaiting;
		}
		
		internal virtual MessageFilter GetNotificationMessageFilter(bool longTimeoutAnyway) {
			return MessageFilter.Create().SetField(DMT.UID, uid).SetType(DMT.FNPInsertTransfersCompleted).SetSource(pn).SetTimeout(longTimeoutAnyway ? TRANSFER_COMPLETION_ACK_TIMEOUT_BULK : outer.transferCompletionTimeout);
		}

		public virtual void OnTimeout() {
			/* FIXME: Cascading timeout...
			   if this times out, we don't have any time to report to the node of origin the timeout notification (anyTimedOut?).
			 */
			// NORMAL priority because it is normally caused by a transfer taking too long downstream, and that doesn't usually indicate a bug.
			Logger.Normal(this, "Timed out waiting for a final ack from: "+pn+" on "+this, new Exception("debug"));
			if(ReceivedNotice(false, true, false)) {
				pn.LocalRejectedOverload("InsertTimeoutNoFinalAck", outer.realTimeFlag);
				// First timeout. Wait for second timeout.
				try {
					outer.node.GetUSM().AddAsyncFilter(GetNotificationMessageFilter(true), this, outer);
				} catch (DisconnectedException e) {
					// Normal
					if(logMINOR)
						Logger.Minor(this, "Disconnected while adding filter after first timeout");
					pn.NoLongerRoutingTo(thisTag, false);
				}
			}
		}

		public virtual void OnDisconnect(IPeerContext ctx) {
			Logger.Normal(this, "Disconnected "+ctx+" for "+this);
			ReceivedNotice(true, false, true); // as far as we know
			pn.NoLongerRoutingTo(thisTag, false);
		}

		public virtual void OnRestarted(IPeerContext ctx) {
			Logger.Normal(this, "Restarted "+ctx+" for "+this);
			ReceivedNotice(true, false, true);
			pn.NoLongerRoutingTo(thisTag, false);
		}

		public virtual int GetPriority() {
			return NativeThread.HIGH_PRIORITY;
		}
		
		public override string ToString() {
			return base.ToString()+":"+uid+":"+pn;
		}

		/** Called when we have received an InsertReply, RouteNotFound or other
		 * successful or quasi-successful completion to routing. */
		public virtual void OnCompleted() {
			lock (outer.backgroundTransfers) {
				if(finishedWaiting) return;
				if(gotInsertReply) return;
				gotInsertReply = true;
				if(!completedTransfer) return;
				if(startedWait) return;
				startedWait = true;
			}
			StartWait();
		}

		/** Called when we get a failure, e.g. DataInsertRejected. */
		public virtual void Kill() {
			Logger.Normal(this, "Killed "+this);
			ReceivedNotice(false, false, true); // as far as we know
			pn.NoLongerRoutingTo(thisTag, false);
		}
	}
	
	internal CHKInsertSender(NodeCHK myKey, long uid, InsertTag tag, byte[] headers, short htl, 
            PeerNode source, Freenet.Node.Node node, PartiallyReceivedBlock prb, bool fromStore,
            bool canWriteClientCache, bool forkOnCacheable, bool preferInsert, bool ignoreLowBackoff, bool realTimeFlag) : base(myKey, realTimeFlag, source, node, htl, uid) {
        this.origUID = uid;
        this.origTag = tag;
        this.headers = headers;
        this.prb = prb;
        this.fromStore = fromStore;
        this.startTime = Java.CurrentTimeMillis();
        this.backgroundTransfers = new List<BackgroundTransfer>();
        this.forkOnCacheable = forkOnCacheable;
        this.preferInsert = preferInsert;
        this.ignoreLowBackoff = ignoreLowBackoff;
        if(realTimeFlag) {
        	transferCompletionTimeout = TRANSFER_COMPLETION_ACK_TIMEOUT_REALTIME;
        } else {
        	transferCompletionTimeout = TRANSFER_COMPLETION_ACK_TIMEOUT_BULK;
        }
    }

	internal virtual void Start() {
		node.GetExecutor().Execute(this, "CHKInsertSender for UID "+uid+" on "+node.GetDarknetPortNumber()+" at "+Java.CurrentTimeMillis());
	}

	internal static bool logMINOR;
	internal static bool logDEBUG;

	
    // Constants
    internal static readonly long ACCEPTED_TIMEOUT = ((long)(10) * 1000);
    internal static readonly long TRANSFER_COMPLETION_ACK_TIMEOUT_REALTIME = ((long)(1) * 60000);
    internal static readonly long TRANSFER_COMPLETION_ACK_TIMEOUT_BULK = ((long)(5) * 60000);

    internal long transferCompletionTimeout;
    
    // Basics
    internal long origUID;
    internal InsertTag origTag;
    private InsertTag forkedRequestTag;
    internal byte[] headers; // received BEFORE creation => we handle Accepted elsewhere
    internal PartiallyReceivedBlock prb;
    internal bool fromStore;
    private bool receiveFailed;
    internal long startTime;
    private readonly bool forkOnCacheable;
    private readonly bool preferInsert;
    private readonly bool ignoreLowBackoff;

    
    /** List of nodes we are waiting for either a transfer completion
     * notice or a transfer completion from. Also used as a sync object for waiting for transfer completion. */
    private IList<BackgroundTransfer> backgroundTransfers;
    
    /** Have all transfers completed and all nodes reported completion status? */
    private bool allTransfersCompleted;
    
    /** Has a transfer timed out, either directly or downstream? */
    private volatile bool transferTimedOut;
    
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
    /** Receive failed. Not used internally; only used by CHKInsertHandler. */
    internal const int RECEIVE_FAILED = 7;
    
    public override string ToString() {
        return base.ToString()+" for "+uid;
    }
    
    public virtual void Run() {
    	origTag.StartedSender();
        try {
            RouteRequests();
        } catch (Exception t) {
            Logger.Error(this, "Caught "+t, t);
        } finally {
        	// Always check: we ALWAYS set status, even if receiveFailed.
            int myStatus;
            lock (this) {
				myStatus = status;
			}
            if(myStatus == NOT_FINISHED)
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
        	if(FailIfReceiveFailed(null, null)) return; // don't need to set status as killed by CHKInsertHandler
            
        	if(origTag.ShouldStop()) {
        		Finish(SUCCESS, null);
        		return;
        	}
        	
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
            bool successNow = false;
            bool noRequest = false;
            lock (this) {
            	if(htl <= 0) {
            		successNow = true;
            		// Send an InsertReply back
            		noRequest = !hasForwarded;
            	}
            }
            if(successNow) {
        		if(noRequest)
        			origTag.SetNotRoutedOnwards();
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
				forkedRequestTag = new InsertTag(false, InsertTag.START.REMOTE, source, realTimeFlag, uid, node);
				forkedRequestTag.ReassignToSelf();
				forkedRequestTag.StartedSender();
				forkedRequestTag.UnlockHandler();
				forkedRequestTag.SetAccepted();
            	Logger.Normal(this, "FORKING CHK INSERT "+origUID+" to "+uid);
            	nodesRoutedTo.Clear();
            	node.GetTracker().LockUID(forkedRequestTag);
            }
            
            // Route it
            // Can backtrack, so only route to nodes closer than we are to target.
            next = node.GetPeers().CloserPeer(forkedRequestTag == null ? source : null, nodesRoutedTo, target, true, node.IsAdvancedModeEnabled(), -1, null,
			        null, htl, ignoreLowBackoff ? Node.LOW_BACKOFF : 0, source == null, realTimeFlag, newLoadManagement);
			
            if(next == null) {
                // Backtrack
        		if(!hasForwarded)
        			origTag.SetNotRoutedOnwards();
                Finish(ROUTE_NOT_FOUND, null);
                return;
            }
			
            if(logMINOR) Logger.Minor(this, "Routing insert to "+next);
            nodesRoutedTo.JAdd(next);
            
            InsertTag thisTag = forkedRequestTag;
            if(forkedRequestTag == null) thisTag = origTag;
            
			if(FailIfReceiveFailed(thisTag, next)) {
				// Need to tell the peer that the DataInsert is not forthcoming.
				// DataInsertRejected is overridden to work both ways.
				try {
					next.SendAsync(DMT.CreateFNPDataInsertRejected(uid, DMT.DATA_INSERT_REJECTED_RECEIVE_FAILED), null, this);
				} catch (NotConnectedException e) {
					// Ignore
				}
				return;
			}
			
			InnerRouteRequests(next, thisTag);
			return;
		}
	}

    private void HandleRejectedTimeout(Message msg, PeerNode next) {
    	// Some severe lag problem.
    	// However it is not fatal because we can be confident now that even if the DataInsert
    	// is delivered late, it will not be acted on. I.e. we are certain how many requests
    	// are running, which is what fatal timeouts are designed to deal with.
		Logger.Warning(this, "Node timed out waiting for our DataInsert (" + msg + " from " + next
				+ ") after Accepted in insert - treating as fatal timeout");
		// Terminal overload
		// Try to propagate back to source
		next.LocalRejectedOverload("AfterInsertAcceptedRejectedTimeout", realTimeFlag);
		
		// We have always started the transfer by the time this is called, so we do NOT need to removeRoutingTo().
		Finish(TIMED_OUT, next);
	}

	/** @return True if fatal i.e. we should try another node. */
	private bool HandleRejectedOverload(Message msg, PeerNode next, InsertTag thisTag) {
		// Probably non-fatal, if so, we have time left, can try next one
		if (msg.GetBoolean(DMT.IS_LOCAL)) {
			next.LocalRejectedOverload("ForwardRejectedOverload6", realTimeFlag);
			if(logMINOR) Logger.Minor(this,
					"Local RejectedOverload, moving on to next peer");
			// Give up on this one, try another
			return true;
		} else {
			ForwardRejectedOverload();
		}
		return false; // Wait for any further response
	}

	private void HandleRNF(Message msg, PeerNode next, InsertTag thisTag) {
		if(logMINOR) Logger.Minor(this, "Rejected: RNF");
		short newHtl = msg.GetShort(DMT.HTL);
		if(newHtl < 0) newHtl = 0;
		lock (this) {
			if (htl > newHtl)
				htl = newHtl;						
		}
		// Finished as far as this node is concerned - except for the data transfer, which will continue until it finishes.
		next.SuccessNotOverload(realTimeFlag);
	}

	private void HandleDataInsertRejected(Message msg, PeerNode next, InsertTag thisTag) {
		next.SuccessNotOverload(realTimeFlag);
		short reason = msg
				.GetShort(DMT.DATA_INSERT_REJECTED_REASON);
		if(logMINOR) Logger.Minor(this, "DataInsertRejected: " + reason);
		if (reason == DMT.DATA_INSERT_REJECTED_VERIFY_FAILED) {
			if (fromStore) {
				// That's odd...
				Logger.Error(this,"Verify failed on next node "
						+ next + " for DataInsert but we were sending from the store!");
			} else {
				try {
					if (!prb.AllReceived())
						Logger.Error(this,
								"Did not receive all packets but next node says invalid anyway!");
					else {
						// Check the data
						new CHKBlock(prb.GetBlock(), headers,
								(NodeCHK) key);
						Logger.Error(this,
								"Verify failed on " + next
								+ " but data was valid!");
					}
				} catch (CHKVerifyException e) {
					Logger.Normal(this,
									"Verify failed because data was invalid");
				} catch (AbortedException e) {
					OnReceiveFailed();
				}
			}
		} else if (reason == DMT.DATA_INSERT_REJECTED_RECEIVE_FAILED) {
			bool recvFailed;
			lock (backgroundTransfers) {
				recvFailed = receiveFailed;
			}
			if (recvFailed) {
				if(logMINOR) Logger.Minor(this, "Failed to receive data, so failed to send data");
			} else {
				try {
					if (prb.AllReceived()) {
						// Probably caused by transient connectivity problems.
						// Only fatal timeouts warrant ERROR's because they indicate something seriously wrong that didn't result in a disconnection, and because they cause disconnections.
						Logger.Warning(this, "Received all data but send failed to " + next);
					} else {
						if (prb.IsAborted()) {
							Logger.Normal(this, "Send failed: aborted: " + prb.GetAbortReason() + ": " + prb.GetAbortDescription());
						} else
							Logger.Normal(this, "Send failed; have not yet received all data but not aborted: " + next);
					}
				} catch (AbortedException e) {
					OnReceiveFailed();
				}
			}
		}
		Logger.Error(this, "DataInsert rejected! Reason="
				+ DMT.GetDataInsertRejectedReason(reason));
	}

	protected internal override MessageFilter MakeAcceptedRejectedFilter(PeerNode next, long acceptedTimeout, UIDTag tag) {
		// Use the right UID here, in case we fork on cacheable.
		long uid = tag.uid;
        MessageFilter mfAccepted = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(acceptedTimeout).SetType(DMT.FNPAccepted);
        MessageFilter mfRejectedLoop = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(acceptedTimeout).SetType(DMT.FNPRejectedLoop);
        MessageFilter mfRejectedOverload = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(acceptedTimeout).SetType(DMT.FNPRejectedOverload);
        
        // mfRejectedOverload must be the last thing in the or
        // So its or pointer remains null
        // Otherwise we need to recreate it below
        mfRejectedOverload.ClearOr();
        return mfAccepted.Or(mfRejectedLoop.Or(mfRejectedOverload));
	}

	private static readonly long TIMEOUT_AFTER_ACCEPTEDREJECTED_TIMEOUT = ((long)(1) * 60000);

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
						; // Assert(m.GetSpec() == DMT.FNPAccepted)
						if(logMINOR)
							Logger.Minor(__a, "Accepted after timeout on "+this+" - will not send DataInsert, waiting for RejectedTimeout");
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

	private BackgroundTransfer StartBackgroundTransfer(PeerNode node, PartiallyReceivedBlock prb, InsertTag tag) {
		BackgroundTransfer ac = new BackgroundTransfer(this, node, prb, tag);
		lock (backgroundTransfers) {
			backgroundTransfers.JAdd(ac);
			Monitor.PulseAll(backgroundTransfers);
		}
		ac.Start();
		return ac;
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
	
	private void SetTransferTimedOut() {
		lock (this) {
			if(!transferTimedOut) {
				transferTimedOut = true;
				Monitor.PulseAll(this);
			}
		}
	}
    
    /**
     * Finish the insert process. Will set status, wait for underlings to complete, and report success
     * if appropriate.
     * @param code The status code to set. 
     * @param next The node we successfully inserted to.
     */
    private void Finish(int code, PeerNode next) {
    	if(logMINOR) Logger.Minor(this, "Finished: "+code+" on "+this, new Exception("debug"));
     
    	// If there is an InsertReply, it always happens before the transfer completion notice.
    	// So we do NOT need to removeRoutingTo().
    	
        lock (this) {
        	if(allTransfersCompleted) return; // Already called. Doesn't prevent race condition resulting in the next bit running but that's not really a problem.
        	if((code == ROUTE_NOT_FOUND) && !hasForwarded)
        		code = ROUTE_REALLY_NOT_FOUND;

        	if(status != NOT_FINISHED) {
        		if(status == RECEIVE_FAILED) {
        			if(code == SUCCESS)
        				Logger.Error(this, "Request succeeded despite receive failed?! on "+this);
        		} else if(status != TIMED_OUT)
        			throw new InvalidOperationException("finish() called with "+code+" when was already "+status);
        	} else {
                status = code;
        	}
        	
        	Monitor.PulseAll(this);
        	if(logMINOR) Logger.Minor(this, "Set status code: "+GetStatusString()+" on "+uid);
        }
		
        bool failedRecv = false; // receiveFailed is protected by backgroundTransfers but status by this
        // Now wait for transfers, or for downstream transfer notifications.
        // Note that even the data receive may not have completed by this point.
        bool mustWait = false;
		lock (backgroundTransfers) {
			if (backgroundTransfers.JIsEmpty()) {
				if(logMINOR) Logger.Minor(this, "No background transfers");
				failedRecv = receiveFailed;
			} else {
				mustWait = true;
			}
		}
		if(mustWait) { 
			WaitForBackgroundTransferCompletions();
			lock (backgroundTransfers) {
				failedRecv = receiveFailed;
			}
		}
        
		lock (this) {
			// waitForBackgroundTransferCompletions() may have already set it.
			if(!allTransfersCompleted) {
				if(failedRecv)
					status = RECEIVE_FAILED;
				allTransfersCompleted = true;
				Monitor.PulseAll(this);
			}
		}
        	
        if(status == SUCCESS && next != null)
        	next.OnSuccess(true, false);
        
        if(logMINOR) Logger.Minor(this, "Returning from finish()");
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual int GetStatus() {
        return status;
    }
    
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual short GetHTL() {
        return htl;
    }
    
    public virtual bool FailIfReceiveFailed(InsertTag tag, PeerNode next) {
    	lock (backgroundTransfers) {
    		if(!receiveFailed) return false;
    	}
    	if(logMINOR) Logger.Minor(this, "Failing because receive failed on "+this);
    	if(tag != null && next != null) {
   			next.NoLongerRoutingTo(tag, false);
    	}
    	return true;
    }

    /**
     * Called by CHKInsertHandler to notify that the receive has
     * failed.
     */
    public virtual void OnReceiveFailed() {
    	if(logMINOR) Logger.Minor(this, "Receive failed on "+this);
    	lock (backgroundTransfers) {
    		receiveFailed = true;
    		Monitor.PulseAll(backgroundTransfers);
    		// Locking is safe as UIDTag always taken last.
    		foreach (BackgroundTransfer t in backgroundTransfers)
    			t.thisTag.HandlingTimeout(t.pn);
    	}
    	// Set status immediately.
    	// The code (e.g. waitForStatus()) relies on a status eventually being set,
    	// so we may as well set it here. The alternative is to set it in realRun()
    	// when we notice that receiveFailed = true.
    	lock (this) {
    		status = RECEIVE_FAILED;
    		allTransfersCompleted = true;
    		Monitor.PulseAll(this);
    	}
    	// Do not call finish(), that can only be called on the main thread and it will block.
    }

    /**
     * @return The current status as a string
     */
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual string GetStatusString() {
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

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool SentRequest() {
		return hasForwarded;
	}
		
		private void WaitForBackgroundTransferCompletions() {
			try {
				if(logMINOR) Logger.Minor(this, "Waiting for background transfer completions: "+this);
				
				// We must presently be at such a stage that no more background transfers will be added.
				
				BackgroundTransfer[] transfers;
				lock (backgroundTransfers) {
					transfers = new BackgroundTransfer[backgroundTransfers.Size()];
					transfers = backgroundTransfers.ToArray();
				}
				
				// Wait for the outgoing transfers to complete.
				if(!WaitForBackgroundTransfers(transfers)) {
					SetTransferTimedOut();
					return;
				}
			} finally {
				lock (this) {
					allTransfersCompleted = true;
					Monitor.PulseAll(this);
				}
			}
		}

		/**
		 * Block until all transfers have reached a final-terminal state (success/failure). On success this means that a
		 * successful 'received-notification' has been received.
		 * @return True if all background transfers were successful.
		 */
		private bool WaitForBackgroundTransfers(BackgroundTransfer[] transfers) {
			long start = Java.CurrentTimeMillis();
			// Generous deadline so we catch bugs more obviously
			long deadline = start + transferCompletionTimeout * 3;
			// MAYBE all done
			while(true) {
				if(Java.CurrentTimeMillis() > deadline) {
					// NORMAL priority because it is normally caused by a transfer taking too long downstream, and that doesn't usually indicate a bug.
					Logger.Normal(this, "Timed out waiting for background transfers! Probably caused by async filter not getting a timeout notification! DEBUG ME!");
					return false;
				}
				//If we want to be sure to exit as-soon-as the transfers are done, then we must hold the lock while we check.
				lock (backgroundTransfers) {
					if(receiveFailed) return false;
					
					bool noneRouteable = true;
					bool completedTransfers = true;
					bool completedNotifications = true;
					bool someFailed = false;
					foreach (BackgroundTransfer transfer in transfers) {
						if(!transfer.pn.IsRoutable()) {
							if(logMINOR)
								Logger.Minor(this, "Ignoring transfer to "+transfer.pn+" for "+this+" as not routable");
							continue;
						}
						noneRouteable = false;
						if(!transfer.completedTransfer) {
							if(logMINOR)
								Logger.Minor(this, "Waiting for transfer completion to "+transfer.pn+" : "+transfer);
							//must wait
							completedTransfers = false;
							break;
						}
						if (!transfer.receivedCompletionNotice) {
							if(logMINOR)
								Logger.Minor(this, "Waiting for completion notice from "+transfer.pn+" : "+transfer);
							//must wait
							completedNotifications = false;
							break;
						}
						if (!transfer.completionSucceeded)
							someFailed = true;
					}
					if(noneRouteable) return false;
					if(completedTransfers && completedNotifications) return !someFailed;
					
					if(logMINOR) Logger.Minor(this, "Waiting: transfer completion=" + completedTransfers + " notification="+completedNotifications); 
					try {
						Monitor.Wait(backgroundTransfers, (int)Math.Min(int.MaxValue, ((long)(100) * 1000)));
					} catch (ThreadInterruptedException e) {
						// Ignore
					}
				}				
			}
		}


	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool Completed() {
		return allTransfersCompleted;
	}

	/** Block until status has been set to something other than NOT_FINISHED */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void WaitForStatus() {
		while(status == NOT_FINISHED) {
			try {
				Monitor.Wait(this, (int)Math.Min(int.MaxValue, ((long)(100) * 1000)));
			} catch (ThreadInterruptedException e) {
				// Ignore
			}
		}
	}

	public virtual bool AnyTransfersFailed() {
		return transferTimedOut;
	}

	public virtual byte[] GetPubkeyHash() {
		return headers;
	}

	public virtual byte[] GetHeaders() {
		return headers;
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
		node.GetNodeStats().InsertSentBytes(false, x);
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
		node.GetNodeStats().InsertReceivedBytes(false, x);
	}
	
	public virtual int GetTotalReceivedBytes() {
		lock (totalBytesSync) {
			return totalBytesReceived;
		}
	}

	public override void SentPayload(int x) {
		node.SentPayload(x);
		node.GetNodeStats().InsertSentBytes(false, -x);
	}

	public virtual bool FailedReceive() {
		return receiveFailed;
	}

	public virtual bool StartedSendingData() {
		lock (backgroundTransfers) {
			return !backgroundTransfers.JIsEmpty();
		}
	}

	public virtual int GetPriority() {
		return NativeThread.HIGH_PRIORITY;
	}

	public virtual PeerNode[] GetRoutedTo() {
		return this.nodesRoutedTo.JToArray<PeerNode>();
	}

	protected internal override Message CreateDataRequest() {
        Message req;
        
        req = DMT.CreateFNPInsertRequest(uid, htl, key);
        if(forkOnCacheable != Node.FORK_ON_CACHEABLE_DEFAULT) {
        	req.AddSubMessage(DMT.CreateFNPSubInsertForkControl(forkOnCacheable));
        }
        if(ignoreLowBackoff != Node.IGNORE_LOW_BACKOFF_DEFAULT) {
        	req.AddSubMessage(DMT.CreateFNPSubInsertIgnoreLowBackoff(ignoreLowBackoff));
        }
        if(preferInsert != Node.PREFER_INSERT_DEFAULT) {
        	req.AddSubMessage(DMT.CreateFNPSubInsertPreferInsert(preferInsert));
        }
    	req.AddSubMessage(DMT.CreateFNPRealTimeFlag(realTimeFlag));
        
    	return req;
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

	protected internal override void OnAccepted(PeerNode next) {
        // Send them the data.
        // Which might be the new data resulting from a collision...

        Message dataInsert;
        dataInsert = DMT.CreateFNPDataInsert(uid, headers);
        /** What are we waiting for now??:
         * - FNPRouteNotFound - couldn't exhaust HTL, but send us the 
         *   data anyway please
         * - FNPInsertReply - used up all HTL, yay
         * - FNPRejectOverload - propagating an overload error :(
         * - FNPRejectTimeout - we took too long to send the DataInsert
         * - FNPDataInsertRejected - the insert was invalid
         */
        
        int searchTimeout = CalculateTimeout(htl);
        MessageFilter mfInsertReply = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(searchTimeout).SetType(DMT.FNPInsertReply);
        MessageFilter mfRejectedOverload = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(searchTimeout).SetType(DMT.FNPRejectedOverload);
        MessageFilter mfRouteNotFound = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(searchTimeout).SetType(DMT.FNPRouteNotFound);
        MessageFilter mfDataInsertRejected = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(searchTimeout).SetType(DMT.FNPDataInsertRejected);
        MessageFilter mfTimeout = MessageFilter.Create().SetSource(next).SetField(DMT.UID, uid).SetTimeout(searchTimeout).SetType(DMT.FNPRejectedTimeout);
        
        MessageFilter mf = mfInsertReply.Or(mfRouteNotFound.Or(mfDataInsertRejected.Or(mfTimeout.Or(mfRejectedOverload))));

        InsertTag thisTag = forkedRequestTag;
        if(forkedRequestTag == null) thisTag = origTag;
        
        if(logMINOR) Logger.Minor(this, "Sending DataInsert");
        try {
			next.SendSync(dataInsert, this, realTimeFlag);
		} catch (NotConnectedException e1) {
			if(logMINOR) Logger.Minor(this, "Not connected sending DataInsert: "+next+" for "+uid);
			next.NoLongerRoutingTo(thisTag, false);
			RouteRequests();
			return;
		} catch (SyncSendWaitedTooLongException e) {
			Logger.Error(this, "Unable to send "+dataInsert+" to "+next+" in a reasonable time");
			// Other side will fail. No need to do anything.
			next.NoLongerRoutingTo(thisTag, false);
			RouteRequests();
			return;
		}

		if(logMINOR) Logger.Minor(this, "Sending data");
		BackgroundTransfer transfer = 
			StartBackgroundTransfer(next, prb, thisTag);
		
		// Once the transfer has started, we only unlock the tag after the transfer completes (successfully or not).
		
        while (true) {

        	Message msg;
        	
			if(FailIfReceiveFailed(thisTag, next)) {
				// The transfer has started, it will be cancelled.
				transfer.OnCompleted();
				return;
			}
			
			try {
				msg = node.GetUSM().WaitFor(mf, this);
			} catch (DisconnectedException e) {
				Logger.Normal(this, "Disconnected from " + next
						+ " while waiting for InsertReply on " + this);
				transfer.OnDisconnect(next);
				break;
			}
			if(FailIfReceiveFailed(thisTag, next)) {
				// The transfer has started, it will be cancelled.
				transfer.OnCompleted();
				return;
			}
			
			if (msg == null) {
				
				Logger.Warning(this, "Timeout on insert "+this+" to "+next);
				
				// First timeout.
				// Could be caused by the next node, or could be caused downstream.
				next.LocalRejectedOverload("AfterInsertAcceptedTimeout2", realTimeFlag);
				ForwardRejectedOverload();

				lock (this) {
					status = TIMED_OUT;
					Monitor.PulseAll(this);
				}
				
				// Wait for the second timeout off-thread.
				// FIXME wait asynchronously.
				
				InsertTag tag = thisTag;
				PeerNode waitingFor = next;
				short htl = this.htl;
				
				IRunnable r = new Runnable_Anon1(this, htl, tag, transfer, waitingFor);
				
				// Wait for the timeout off-thread.
				node.GetExecutor().Execute(r);
				// Meanwhile, finish() to update allTransfersCompleted and hence allow the CHKInsertHandler to send the message downstream.
				// We have already set the status code, this is necessary in order to avoid race conditions.
				// However since it is set to TIMED_OUT, we are allowed to set it again.
				Finish(TIMED_OUT, next);
				return;
			}

			if (msg.GetSpec() == DMT.FNPRejectedTimeout) {
				// Next node timed out awaiting our DataInsert.
				// But we already sent it, so something is wrong. :(
				transfer.Kill();
				HandleRejectedTimeout(msg, next);
				return;
			}

			if (msg.GetSpec() == DMT.FNPRejectedOverload) {
				if(HandleRejectedOverload(msg, next, thisTag)) {
					// We have had an Accepted. This happens on a timeout downstream.
					// They will complete it (finish()), so we need to wait for a transfer completion.
					// FIXME it might be less confusing and therefore less likely to cause problems
					// if we had a different message sent post-accept???
					transfer.OnCompleted();
					break;
				}
				else continue;
			}

			if (msg.GetSpec() == DMT.FNPRouteNotFound) {
				//RNF means that the HTL was not exhausted, but that the data will still be stored.
				HandleRNF(msg, next, thisTag);
				transfer.OnCompleted();
				break;
			}

			//Can occur after reception of the entire chk block
			if (msg.GetSpec() == DMT.FNPDataInsertRejected) {
				HandleDataInsertRejected(msg, next, thisTag);
				transfer.Kill();
				break;
			}
			
			if (msg.GetSpec() != DMT.FNPInsertReply) {
				Logger.Error(this, "Unknown reply: " + msg);
				transfer.OnCompleted();
				Finish(INTERNAL_ERROR, next);
				return;
			} else {
				transfer.OnCompleted();
				// Our task is complete, one node (quite deep), has accepted the insert.
				// The request will not be routed to any other nodes, this is where the data *should* be.
				// We will removeRoutingTo() after the node has sent the transfer completion notice, which never happens before the InsertReply.
				Finish(SUCCESS, next);
				return;
			}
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


	public partial class Runnable_Anon1 : IRunnable {
	internal CHKInsertSender outer;

		internal short htl;
		internal InsertTag tag;
		internal BackgroundTransfer transfer;
		internal PeerNode waitingFor;
		internal Runnable_Anon1(CHKInsertSender outer, short htl, InsertTag tag, BackgroundTransfer transfer, PeerNode waitingFor) : base() { this.outer = outer; this.htl = htl; this.tag = tag; this.transfer = transfer; this.waitingFor = waitingFor; }


					public virtual void Run() {
						// We do not need to unlock the tag here.
						// That will happen in the BackgroundTransfer, which has already started.
						
						// FIXME factor out
				        int searchTimeout = outer.CalculateTimeout(htl);
		                MessageFilter mfInsertReply = MessageFilter.Create().SetSource(waitingFor).SetField(DMT.UID, outer.uid).SetTimeout(searchTimeout).SetType(DMT.FNPInsertReply);
		                MessageFilter mfRejectedOverload = MessageFilter.Create().SetSource(waitingFor).SetField(DMT.UID, outer.uid).SetTimeout(searchTimeout).SetType(DMT.FNPRejectedOverload);
		                MessageFilter mfRouteNotFound = MessageFilter.Create().SetSource(waitingFor).SetField(DMT.UID, outer.uid).SetTimeout(searchTimeout).SetType(DMT.FNPRouteNotFound);
		                MessageFilter mfDataInsertRejected = MessageFilter.Create().SetSource(waitingFor).SetField(DMT.UID, outer.uid).SetTimeout(searchTimeout).SetType(DMT.FNPDataInsertRejected);
		                MessageFilter mfTimeout = MessageFilter.Create().SetSource(waitingFor).SetField(DMT.UID, outer.uid).SetTimeout(searchTimeout).SetType(DMT.FNPRejectedTimeout);
		                
		                MessageFilter mf = mfInsertReply.Or(mfRouteNotFound.Or(mfDataInsertRejected.Or(mfTimeout.Or(mfRejectedOverload))));

			            while (true) {
			            	
			            	Message msg;

			    			if(outer.FailIfReceiveFailed(tag, waitingFor)) {
			    				transfer.OnCompleted();
			    				return;
			    			}
							
							try {
								msg = outer.node.GetUSM().WaitFor(mf, outer);
							} catch (DisconnectedException e) {
								Logger.Normal(this, "Disconnected from " + waitingFor
										+ " while waiting for InsertReply on " + outer);
								transfer.OnDisconnect(waitingFor);
								return;
							}
							
			    			if(outer.FailIfReceiveFailed(tag, waitingFor)) {
			    				transfer.OnCompleted();
			    				return;
			    			}
							
							if(msg == null) {
								// Second timeout.
								// Definitely caused by the next node, fatal.
								Logger.Error(this, "Got second (local) timeout on "+outer+" from "+waitingFor);
			    				transfer.OnCompleted();
								waitingFor.FatalTimeout();
								return;
							}
							
							if (msg.GetSpec() == DMT.FNPRejectedTimeout) {
								// Next node timed out awaiting our DataInsert.
								// But we already sent it, so something is wrong. :(
								outer.HandleRejectedTimeout(msg, waitingFor);
								transfer.Kill();
								return;
							}

							if (msg.GetSpec() == DMT.FNPRejectedOverload) {
								if(outer.HandleRejectedOverload(msg, waitingFor, tag)) {
									// Already set the status, and handle... will have unlocked the next node, so no need to call finished().
									transfer.OnCompleted();
									return; // Don't try another node.
								}
								else continue;
							}

							if (msg.GetSpec() == DMT.FNPRouteNotFound) {
								transfer.OnCompleted();
								return; // Don't try another node.
							}
							
							if (msg.GetSpec() == DMT.FNPDataInsertRejected) {
								outer.HandleDataInsertRejected(msg, waitingFor, tag);
								transfer.Kill();
								return; // Don't try another node.
							}
							
							if (msg.GetSpec() != DMT.FNPInsertReply) {
								Logger.Error(this, "Unknown reply: " + msg);
								transfer.OnCompleted();
								return;
							} else {
								// Our task is complete, one node (quite deep), has accepted the insert.
								// The request will not be routed to any other nodes, this is where the data *should* be.
								// We will removeRoutingTo() after the node has sent the transfer completion notice, which never happens before the InsertReply.
								transfer.OnCompleted();
								return;
							}
			            }
					}
					
				
	}
}
