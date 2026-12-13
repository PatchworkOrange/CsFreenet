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
using RequestLikelyAcceptedState = Freenet.Node.PeerNode.RequestLikelyAcceptedState;
using SlotWaiter = Freenet.Node.PeerNode.SlotWaiter;
using SlotWaiterFailedException = Freenet.Node.PeerNode.SlotWaiterFailedException;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

/** Base class for request and insert senders.
 * Mostly concerned with what happens *before and up to* we get the Accepted.
 * After that it hands over to the child class. */
public abstract partial class BaseSender : IByteCounter, IHighHtlAware {
	public abstract void SentBytes(int x);
	public abstract void ReceivedBytes(int x);
	public abstract void SentPayload(int x);
	
    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(BaseSender));
    private static readonly bool __staticInit1 = StaticInit1();
    private static bool StaticInit1() {
	Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
    	return true;
    }
    
    internal bool realTimeFlag;
    internal Key key;
    /** The source of this request if any - purely so we can avoid routing to it */
    internal PeerNode source;
    internal double target;
    internal bool isSSK;
    protected internal readonly short origHTL;
    internal Freenet.Node.Node node;
    protected internal readonly long startTime;
    internal long uid;
    internal static readonly long SEARCH_TIMEOUT_BULK = ((long)(10) * 60000);
    internal static readonly long SEARCH_TIMEOUT_REALTIME = ((long)(1) * 60000);
    internal int incomingSearchTimeout;
    
    internal BaseSender(Key key, bool realTimeFlag, PeerNode source, Freenet.Node.Node node, short htl, long uid) {
    	if(key.GetRoutingKey() == null) throw new NullReferenceException();
    	startTime = Java.CurrentTimeMillis();
    	this.uid = uid;
    	this.key = key;
    	this.realTimeFlag = realTimeFlag;
    	this.node = node;
    	this.source = source;
        target = key.ToNormalizedDouble();
        this.isSSK = key is NodeSSK;
        ; // Assert(isSSK || key is NodeCHK)
        this.htl = htl;
        this.origHTL = htl;
        newLoadManagement = node.EnableNewLoadManagement(realTimeFlag);
        incomingSearchTimeout = CalculateTimeout(realTimeFlag, htl, node);
    }
    
    internal static readonly double EXTRA_HOPS_AT_BOTTOM = 1.0 / Node.DECREMENT_AT_MIN_PROB;
    
	static public int CalculateTimeout(bool realTimeFlag, short htl, Freenet.Node.Node node) {
		double timeout = realTimeFlag ? SEARCH_TIMEOUT_REALTIME : SEARCH_TIMEOUT_BULK;
		timeout = (timeout * ((double)htl + EXTRA_HOPS_AT_BOTTOM) / (EXTRA_HOPS_AT_BOTTOM + (double) node.MaxHTL())); 
		return (int)timeout;
	}
	
	protected internal virtual int CalculateTimeout(short htl) {
		return CalculateTimeout(realTimeFlag, htl, node);
	}
	
	private short HopsForTime(long time) {
		double timeout = realTimeFlag ? SEARCH_TIMEOUT_REALTIME : SEARCH_TIMEOUT_BULK;
		double timePerHop = timeout / (EXTRA_HOPS_AT_BOTTOM + node.MaxHTL());
		return (short) Math.Min(node.MaxHTL(), time / timePerHop);
	}

	protected internal abstract Message CreateDataRequest();

    protected internal PeerNode lastNode;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual PeerNode RoutedLast() {
    	return lastNode;
    }
    
    protected internal HashSet<PeerNode> nodesRoutedTo = new HashSet<PeerNode>();
    
    private long timeSentRequest;
    
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] protected internal virtual int TimeSinceSent() {
    	return (int) (Java.CurrentTimeMillis() - timeSentRequest);
    }
    
    protected internal bool hasForwarded;
    
    protected internal int gotMessages;
    protected internal string lastMessage;
    
    protected internal short htl;
    
    protected internal int rejectOverloads;
    
	protected internal int routeAttempts = 0;
	
    private IDictionary<PeerNode, int> softRejectCount;
    
    /** If this is set, don't decrement HTL, and then unset it. */
    protected internal bool dontDecrementHTLThisTime;
    
    internal bool newLoadManagement;
    
    /** The main route requests loop. This must be filled in by the implementation. 
     * It will deal with decrementing the HTL, completing on running out of HTL,
     * RecentlyFailed for requests, fork on cacheable for inserts, and so on. It 
     * will choose a peer and then chain to innerRouteRequests(), which in turn 
     * can call back to routeRequests() if it needs a new peer. */
    protected internal abstract void RouteRequests();
    
	protected internal virtual void InnerRouteRequests(PeerNode next, UIDTag origTag) {
        if(newLoadManagement) 
        	InnerRouteRequestsNew(next, origTag);
        else
        	InnerRouteRequestsOld(next, origTag);
	}

    protected internal virtual void InnerRouteRequestsOld(PeerNode next, UIDTag origTag) {
        
        lock (this) {
        	lastNode = next;
        }
		
        if(logMINOR) Logger.Minor(this, "Routing request to "+next);
        nodesRoutedTo.JAdd(next);
        
        Message req = CreateDataRequest();
        
        // Not possible to get an accurate time for sending, guaranteed to be not later than the time of receipt.
        // Why? Because by the time the sent() callback gets called, it may already have been acked, under heavy load.
        // So take it from when we first started to try to send the request.
        // See comments below when handling FNPRecentlyFailed for why we need this.
        lock (this) {
        	timeSentRequest = Java.CurrentTimeMillis();
        }
		
        origTag.AddRoutedTo(next, false);
        
        try {
        	//This is the first contact to this node, it is more likely to timeout
			/*
			 * using sendSync could:
			 *   make ACCEPTED_TIMEOUT more accurate (as it is measured from the send-time),
			 *   use a lot of our time that we have to fulfill this request (simply waiting on the send queue, or longer if the node just went down),
			 * using sendAsync could:
			 *   make ACCEPTED_TIMEOUT much more likely,
			 *   leave many hanging-requests/unclaimedFIFO items,
			 *   potentially make overloaded peers MORE overloaded (we make a request and promptly forget about them).
			 * 
			 * Don't use sendAsync().
			 */
        	next.SendSync(req, this, realTimeFlag);
                next.ReportRoutedTo(key.ToNormalizedDouble(), source == null, realTimeFlag, source, nodesRoutedTo, htl);
			node.GetPeers().IncrementSelectionSamples(Java.CurrentTimeMillis(), next);
        } catch (NotConnectedException e) {
        	Logger.Minor(this, "Not connected");
        	next.NoLongerRoutingTo(origTag, false);
        	RouteRequests();
        	return;
        } catch (SyncSendWaitedTooLongException e) {
        	Logger.Error(this, "Failed to send "+req+" to "+next+" in a reasonable time.");
        	next.NoLongerRoutingTo(origTag, false);
        	// Try another node.
        	RouteRequests();
        	return;
		}
        
        lock (this) {
        	hasForwarded = true;
        }
        
while(true) {
        	DO action = WaitForAccepted(null, next, origTag);
        	// Here FINISHED means accepted, WAIT means try again (soft reject).
        	if(action == DO.WAIT) {
				//retriedForLoadManagement = true;
        		goto loadWaiterLoop_continue;
        	} else if(action == DO.NEXT_PEER) {
            	RouteRequests();
            	return;
        	} else { // FINISHED => accepted
        		break;
        	}
         loadWaiterLoop_continue: ;} // loadWaiterLoop
        
        if(logMINOR) Logger.Minor(this, "Got Accepted");
        
        // Otherwise, must be Accepted
        
        gotMessages = 0;
        lastMessage = null;
        
        OnAccepted(next);
	}
    
    /** Limit the number of nodes that we route to that reject the request due to
     * looping, while waiting for a peer. This ensures that if there is a slow 
     * node, we don't route to all the other nodes and DNF, rather than waiting, 
     * and possibly timing out, for the slow node. Note that this does not cause
     * us to stop routing, only to stop adding more nodes to wait for while
     * waiting. This is particularly an issue if we have a fast network connected
     * to a slow network. */
    private const int MAX_REJECTED_LOOPS = 3;

    private bool addedExtraNode = false;
    
    /**
     * New load management. Give it the peer you want to route to, it might 
     * route to a different one, but it will either get accepted and call
     * onAccepted(), or decide it needs to reroute and call routeRequests().
     * 
     * IMPORTANT: Caller must not decrement htl when rerouting if 
     * dontDecrementHTLThisTime is set (but must still reroute); this happens
     * when we discover too that the proposed peer is no longer suitable. One 
     * of the reasons for this is that BaseSender does not handle 
     * RecentlyFailedReturn, which can only happen in the main peer selection
     * loop. If we set it, we haven't routed to a peer (we might have been
     * soft-rejected, but that is not serious in NLM).
     * @param next The peer that we have routed to. We won't necessarily route
     * to this one in all cases.
     * @return True to try another peer. False if the request has been accepted.
     */
    protected internal virtual void InnerRouteRequestsNew(PeerNode next, UIDTag origTag) {
        
    	NodeStats.RequestType type =
    		isSSK ? NodeStats.RequestType.SSK_REQUEST : NodeStats.RequestType.CHK_REQUEST;
    	
        int tryCount = 0;
        
        long startedTryingPeer = Java.CurrentTimeMillis();
        
        bool waitedForLoadManagement = false;
        bool retriedForLoadManagement = false;
        
        SlotWaiter waiter = null;
        
        PeerNode lastNext = null;
        RequestLikelyAcceptedState lastExpectedAcceptState = null;
        RequestLikelyAcceptedState expectedAcceptState = null;
        
    while(true) {
    		
    		bool canRerouteWhileWaiting = true;
    		lock (this) {
    			if(rejectedLoops > MAX_REJECTED_LOOPS)
    				canRerouteWhileWaiting = false;
    		}
    		
    		if(logMINOR) Logger.Minor(this, "Going around loop");
    		
    		long now = Java.CurrentTimeMillis();
    		
    		if(next == null) {
				dontDecrementHTLThisTime = true;
	        	RouteRequests();
	        	return;
    		}
        
   			expectedAcceptState = 
   				next.GetOutputLoadTracker(realTimeFlag).TryRouteTo(origTag, RequestLikelyAcceptedState.LIKELY, false);
    		
    		if(expectedAcceptState == RequestLikelyAcceptedState.UNKNOWN) {
    			// No stats, old style, just go for it.
    			// This can happen both when talking to an old node and when we've just connected, but should not be the case for long enough to be a problem.
    			if(logMINOR) Logger.Minor(this, "No load stats for "+next);
    		} else {
    			if(expectedAcceptState != null) {
    				if(logMINOR)
    					Logger.Minor(this, "Predicted accept state for "+this+" : "+expectedAcceptState+" realtime="+realTimeFlag);
    				// FIXME sanity check based on new data. Backoff if not plausible.
    				// FIXME recalculate with broader check, allow a few percent etc.
    				if(lastNext == next && lastExpectedAcceptState == RequestLikelyAcceptedState.GUARANTEED && 
    						(expectedAcceptState == RequestLikelyAcceptedState.GUARANTEED)) {
    					// We routed it, thinking it was GUARANTEED.
    					// It was rejected, and as far as we know it's still GUARANTEED. :(
    					Logger.Warning(this, "Rejected overload (last time) yet expected state was "+lastExpectedAcceptState+" is now "+expectedAcceptState+" from "+next.ShortToString()+" ("+next.GetVersionNumber()+")");
    					next.RejectedGuaranteed(realTimeFlag);
    					next.NoLongerRoutingTo(origTag, false);
    					expectedAcceptState = null;
    					dontDecrementHTLThisTime = true;
    		        	RouteRequests();
    		        	return;
    				}
    			}
    			
				int canWaitFor = 1;
				
    			if(expectedAcceptState == null) {
    				if(logMINOR)
    					Logger.Minor(this, "Cannot send to "+next+" realtime="+realTimeFlag);
    				waitedForLoadManagement = true;
    				if(waiter == null)
    					waiter = PeerNode.CreateSlotWaiter(origTag, type, false, realTimeFlag, source);
    				if(next != null) {
    					if(!waiter.AddWaitingFor(next)) {
        					dontDecrementHTLThisTime = true;
        		        	RouteRequests();
        		        	return;
    						// Will be rerouted.
    						// This is essential to avoid adding the same bogus node again and again.
    						// This is only an issue with next. Hence the other places we route explicitly so there is no risk as they won't return the same node repeatedly after it is no longer routable.
    					}
    				}
				
    	            if(next.IsLowCapacity(realTimeFlag)) {
    	            	if(waiter.WaitingForCount() == 1 // if not, already accepted 
    	            			&& canRerouteWhileWaiting) {
    	            		canWaitFor++;
    	            		// Wait for another one if the first is low capacity.
        					// Nodes we were waiting for that then became backed off will have been removed from the list.
        					HashSet<PeerNode> exclude = waiter.WaitingForList();
        					exclude.JAddAll(nodesRoutedTo);
    	            		PeerNode alsoWaitFor = CloserPeer(exclude, now, true);
    	            		if(alsoWaitFor != null) {
    	            			waiter.AddWaitingFor(alsoWaitFor);
    	            			// We do not need to check the return value here.
    	            			// We will not reuse alsoWaitFor if it is disconnected etc.
    	            			if(logMINOR) Logger.Minor(this, "Waiting for "+next+" and "+alsoWaitFor+" on "+waiter+" because realtime");
    	            			PeerNode matched;
								try {
									matched = waiter.WaitForAny(0, false);
								} catch (SlotWaiterFailedException e) {
									if(logMINOR) Logger.Minor(this, "Rerouting as slot waiter failed...");
									continue;
								}
    	            			if(matched != null) {
    	            				expectedAcceptState = waiter.GetAcceptedState();
    	            				next = matched;
    	            				if(logMINOR) Logger.Minor(this, "Matched "+matched+" with "+expectedAcceptState);
    	            			}
    	            		}
    	            	}
    	            }
    			}
    			
    			if(realTimeFlag) canWaitFor++;
    			// Skip it and go straight to rerouting if no next, as above.
    			if(expectedAcceptState == null && waiter.WaitingForCount() <= canWaitFor
    					&& canRerouteWhileWaiting) {
            		// Wait for another one if realtime.
					// Nodes we were waiting for that then became backed off will have been removed from the list.
					HashSet<PeerNode> exclude = waiter.WaitingForList();
					exclude.JAddAll(nodesRoutedTo);
            		PeerNode alsoWaitFor = CloserPeer(exclude, now, true);
            		if(alsoWaitFor != null) {
            			waiter.AddWaitingFor(alsoWaitFor);
            			// We do not need to check the return value here.
            			// We will not reuse alsoWaitFor if it is disconnected etc.
            			if(logMINOR) Logger.Minor(this, "Waiting for "+next+" and "+alsoWaitFor+" on "+waiter+" because realtime");
            			PeerNode matched;
						try {
							matched = waiter.WaitForAny(0, false);
						} catch (SlotWaiterFailedException e) {
							if(logMINOR) Logger.Minor(this, "Rerouting as slot waiter failed...");
							continue;
						}
            			if(matched != null) {
            				expectedAcceptState = waiter.GetAcceptedState();
            				next = matched;
            				if(logMINOR) Logger.Minor(this, "Matched "+matched+" with "+expectedAcceptState);
            			}
            		}
    			}
    			
    			if(addedExtraNode) canWaitFor++;
    			// Skip it and go straight to rerouting if no next, as above.
    			if(expectedAcceptState == null && waiter.WaitingForCount() <= canWaitFor
    					&& canRerouteWhileWaiting) {
            		// Wait for another one if realtime.
					// Nodes we were waiting for that then became backed off will have been removed from the list.
					HashSet<PeerNode> exclude = waiter.WaitingForList();
					exclude.JAddAll(nodesRoutedTo);
            		PeerNode alsoWaitFor = CloserPeer(exclude, now, true);
            		if(alsoWaitFor != null) {
            			waiter.AddWaitingFor(alsoWaitFor);
            			// We do not need to check the return value here.
            			// We will not reuse alsoWaitFor if it is disconnected etc.
            			if(logMINOR) Logger.Minor(this, "Waiting for "+next+" and "+alsoWaitFor+" on "+waiter+" because realtime");
            			PeerNode matched;
						try {
							matched = waiter.WaitForAny(0, false);
						} catch (SlotWaiterFailedException e) {
							// Reroute.
							continue;
						}
            			if(matched != null) {
            				expectedAcceptState = waiter.GetAcceptedState();
            				next = matched;
            			}
            		}
    			}
    			
    			if(expectedAcceptState == null) {
    				long maxWait = GetLongSlotWaiterTimeout();
    				// After waitForAny() it will be null, it is all cleared.
    				if(!addedExtraNode) {
    					// Can add another one if it's taking ages.
    					// However after adding it once, we will wait for as long as it takes.
    					maxWait = GetShortSlotWaiterTimeout();
    				}
    				HashSet<PeerNode> waitedFor = waiter.WaitingForList();
    				PeerNode waited;
    				// FIXME figure out a way to wake-up mid-wait if origTag.hasSourceRestarted().
					try {
						waited = waiter.WaitForAny(maxWait, addedExtraNode);
					} catch (SlotWaiterFailedException e) {
						// Failed. Reroute.
						continue;
					}
    				if(waited == null) {
    					// Timed out, or not waiting for anything, not failed.
    					if(logMINOR) Logger.Minor(this, "Timed out waiting for a peer to accept "+this+" on "+waiter);
    					
    					if(addedExtraNode) {
    						// Backtrack
    						TimedOutWhileWaiting(GetLoad(waitedFor));
    						// Above is responsible for termination or rerouting.
    						return;
    					} else {
    						addedExtraNode = true;
    						continue;
    					}
    				} else {
    					next = waited;
    					expectedAcceptState = waiter.GetAcceptedState();
    					long endTime = Java.CurrentTimeMillis();
    					if(logMINOR) Logger.Minor(this, "Sending to "+next+ " after waited for "+TimeUtil.FormatTime(endTime-startTime)+" realtime="+realTimeFlag);
    					expectedAcceptState = waiter.GetAcceptedState();
    				}
    				
    			}
    			; // Assert(expectedAcceptState != null)
    			lastExpectedAcceptState = expectedAcceptState;
    			lastNext = next;
				if(logMINOR)
					Logger.Minor(this, "Leaving new load management big block: Predicted accept state for "+this+" : "+expectedAcceptState+" realtime="+realTimeFlag+" for "+next);
    			// FIXME only report for routing accuracy purposes at this point, not in closerPeer().
    			// In fact, we should report only after Accepted.
    		}
    		if(logMINOR) Logger.Minor(this, "Routing to "+next);
    		
        	if(origTag.HasSourceReallyRestarted()) {
        		origTag.RemoveRoutingTo(next);
        		// FIXME finish more directly.
	        	RouteRequests();
	        	return;
        	}
        	
    		lock (this) {
    			lastNode = next;
    		}
    		
    		if(logMINOR) Logger.Minor(this, "Routing request to "+next+" realtime="+realTimeFlag);
    		nodesRoutedTo.JAdd(next);
    		
    		Message req = CreateDataRequest();
    		
    		// Not possible to get an accurate time for sending, guaranteed to be not later than the time of receipt.
    		// Why? Because by the time the sent() callback gets called, it may already have been acked, under heavy load.
    		// So take it from when we first started to try to send the request.
    		// See comments below when handling FNPRecentlyFailed for why we need this.
    		lock (this) {
    			timeSentRequest = Java.CurrentTimeMillis();
    		}
    		
    		origTag.AddRoutedTo(next, false);
    		
    		tryCount++;
    		
    		try {
    			//This is the first contact to this node, it is more likely to timeout
    			/*
    			 * using sendSync could:
    			 *   make ACCEPTED_TIMEOUT more accurate (as it is measured from the send-time),
    			 *   use a lot of our time that we have to fulfill this request (simply waiting on the send queue, or longer if the node just went down),
    			 * using sendAsync could:
    			 *   make ACCEPTED_TIMEOUT much more likely,
    			 *   leave many hanging-requests/unclaimedFIFO items,
    			 *   potentially make overloaded peers MORE overloaded (we make a request and promptly forget about them).
    			 * 
    			 * Don't use sendAsync().
    			 */
    			if(logMINOR) Logger.Minor(this, "Sending "+req+" to "+next);
                        next.ReportRoutedTo(key.ToNormalizedDouble(), source == null, realTimeFlag, source, nodesRoutedTo, htl);
    			next.SendSync(req, this, realTimeFlag);
    		} catch (NotConnectedException e) {
    			Logger.Minor(this, "Not connected");
    			next.NoLongerRoutingTo(origTag, false);
            	RouteRequests();
            	return;
            } catch (SyncSendWaitedTooLongException e) {
            	Logger.Error(this, "Failed to send "+req+" to "+next+" in a reasonable time.");
            	next.NoLongerRoutingTo(origTag, false);
            	// Try another node.
            	continue;
			}
    		
    		lock (this) {
    			hasForwarded = true;
    		}
        	
    		if(logMINOR) Logger.Minor(this, "Waiting for accepted");
        	DO action = WaitForAccepted(expectedAcceptState, next, origTag);
        	// Here FINISHED means accepted, WAIT means try again (soft reject).
        	if(action == DO.WAIT) {
				retriedForLoadManagement = true;
				if(logMINOR) Logger.Minor(this, "Retrying");
        		goto loadWaiterLoop_continue;
        	} else if(action == DO.NEXT_PEER) {
				if(logMINOR) Logger.Minor(this, "Trying next peer");
	        	RouteRequests();
	        	return;
        	} else { // FINISHED => accepted
        		addedExtraNode = false;
				if(logMINOR) Logger.Minor(this, "Accepted!");
        		break;
        	}
         loadWaiterLoop_continue: ;} // loadWaiterLoop
        
        long now_1 = Java.CurrentTimeMillis();
        long delta = now_1-startedTryingPeer;
        // This includes the time for the Accepted to come back, so it can take a while sometimes.
        // So log it at error only if it's really bad.
        LogDelta(delta, tryCount, waitedForLoadManagement, retriedForLoadManagement);
        
        if(logMINOR) Logger.Minor(this, "Got Accepted");
        
        // Otherwise, must be Accepted
        
        gotMessages = 0;
        lastMessage = null;
        
        next.AcceptedAny(realTimeFlag);
        
        OnAccepted(next);
	}
    
    private PeerNode CloserPeer(HashSet<PeerNode> exclude, long now, bool newLoadManagement) {
		return node.GetPeers().CloserPeer(SourceForRouting(), exclude, target, true, node.IsAdvancedModeEnabled(), -1, null,
				2.0, IsInsert() ? null : key, htl, IgnoreLowBackoff(), source == null, realTimeFlag, null, false, now, newLoadManagement);
	}

	protected internal virtual PeerNode SourceForRouting() {
		return source;
	}

	private double GetLoad(HashSet<PeerNode> waitedFor) {
    	double total = 0;
    	foreach (PeerNode pn in waitedFor) {
    		total += pn.GetOutputLoadTracker(realTimeFlag).ProportionTimingOutFatallyInWait();
    	}
    	return total / waitedFor.Size();
	}

	protected internal virtual long GetLongSlotWaiterTimeout() {
		return (realTimeFlag ? SEARCH_TIMEOUT_REALTIME : SEARCH_TIMEOUT_BULK) / 5;
	}

	protected internal virtual long GetShortSlotWaiterTimeout() {
		return (realTimeFlag ? SEARCH_TIMEOUT_REALTIME : SEARCH_TIMEOUT_BULK) / 20;
	}
	
	protected internal virtual short HopsForFatalTimeoutWaitingForPeer() {
		return HopsForTime(GetLongSlotWaiterTimeout());
	}

	private void LogDelta(long delta, int tryCount, bool waitedForLoadManagement, bool retriedForLoadManagement) {
		long longTimeout = GetLongSlotWaiterTimeout();
        if((delta > longTimeout) || tryCount > 3)
        	Logger.Error(this, "Took "+tryCount+" tries in "+TimeUtil.FormatTime(delta, 2, true)+" waited="+waitedForLoadManagement+" retried="+retriedForLoadManagement+(realTimeFlag ? " (realtime)" : " (bulk)")+((source == null)?" (local)":" (remote)"));
        else if((delta > longTimeout / 5) || tryCount > 1)
        	Logger.Warning(this, "Took "+tryCount+" tries in "+TimeUtil.FormatTime(delta, 2, true)+" waited="+waitedForLoadManagement+" retried="+retriedForLoadManagement+(realTimeFlag ? " (realtime)" : " (bulk)")+((source == null)?" (local)":" (remote)"));            	
        else if(logMINOR && (waitedForLoadManagement || retriedForLoadManagement))
        	Logger.Minor(this, "Took "+tryCount+" tries in "+TimeUtil.FormatTime(delta, 2, true)+" waited="+waitedForLoadManagement+" retried="+retriedForLoadManagement+(realTimeFlag ? " (realtime)" : " (bulk)")+((source == null)?" (local)":" (remote)"));
        node.GetNodeStats().ReportNLMDelay(delta, realTimeFlag, source == null);
	}
	
	private int rejectedLoops;

	/** Here FINISHED means accepted, WAIT means try again (soft reject). */
    private DO WaitForAccepted(RequestLikelyAcceptedState expectedAcceptState, PeerNode next, UIDTag origTag) {
    	while(true) {
    		
    		Message msg;
    		
    		MessageFilter mf = MakeAcceptedRejectedFilter(next, GetAcceptedTimeout(), origTag);
    		
    		try {
    			msg = node.GetUSM().WaitFor(mf, this);
    			if(logMINOR) Logger.Minor(this, "first part got "+msg);
    		} catch (DisconnectedException e) {
    			Logger.Normal(this, "Disconnected from "+next+" while waiting for Accepted on "+uid);
    			next.NoLongerRoutingTo(origTag, false);
    			return DO.NEXT_PEER;
    		}
    		
    		if(msg == null) {
    			if(logMINOR) Logger.Minor(this, "Timeout waiting for Accepted for "+this);
    			// Timeout waiting for Accepted
    			next.LocalRejectedOverload("AcceptedTimeout", realTimeFlag);
    			ForwardRejectedOverload();
    			int t = TimeSinceSent();
    			node.GetFailureTable().OnFailed(key, next, htl, t, t);
    			lock (this) {
    				rejectedLoops++;
    			}
    			// Try next node
    			HandleAcceptedRejectedTimeout(next, origTag);
    			return DO.NEXT_PEER;
    		}
    		
    		if(msg.GetSpec() == DMT.FNPRejectedLoop) {
    			if(logMINOR) Logger.Minor(this, "Rejected loop");
    			next.SuccessNotOverload(realTimeFlag);
    			int t = TimeSinceSent();
    			node.GetFailureTable().OnFailed(key, next, htl, t, t);
    			// Find another node to route to
    			next.NoLongerRoutingTo(origTag, false);
    			return DO.NEXT_PEER;
    		}
    		
    		if(msg.GetSpec() == DMT.FNPRejectedOverload) {
    			if(logMINOR) Logger.Minor(this, "Rejected: overload");
    			// Non-fatal - probably still have time left
    			if (msg.GetBoolean(DMT.IS_LOCAL)) {
    				
    				if(logMINOR) Logger.Minor(this, "Is local");
  
					// FIXME soft rejects, only check then, but don't backoff if sane
					// FIXME recalculate with broader check, allow a few percent etc.
    				
    				if(msg.GetSubMessage(DMT.FNPRejectIsSoft) != null && expectedAcceptState != null) {
    					if(logMINOR) Logger.Minor(this, "Soft rejection, waiting to resend");
    					if(expectedAcceptState == RequestLikelyAcceptedState.GUARANTEED)
    						// Need to recalculate to be sure this is an error.
    						Logger.Normal(this, "Rejected overload yet expected state was "+expectedAcceptState);
    					nodesRoutedTo.JRemove(next);
    					next.NoLongerRoutingTo(origTag, false);
    					if(softRejectCount == null) softRejectCount = new JavaHashMap<PeerNode, int>();
    					int i = softRejectCount.JGet(next);
    					if(i == null) softRejectCount.JPut(next, 1);
    					else {
    						softRejectCount.JPut(next, i+1);
    						if(i > 3) {
    							Logger.Error(this, "Rejected repeatedly ("+i+") by "+next+" : "+this);
    							next.GetOutputLoadTracker(realTimeFlag).SetDontSendUnlessGuaranteed();
    						}
    					}
    					return DO.WAIT;
    				}
    				
        			ForwardRejectedOverload();
    				next.LocalRejectedOverload("ForwardRejectedOverload", realTimeFlag);
    				int t = TimeSinceSent();
    				node.GetFailureTable().OnFailed(key, next, htl, t, t);
    				if(logMINOR) Logger.Minor(this, "Local RejectedOverload, moving on to next peer");
    				// Give up on this one, try another
    				next.NoLongerRoutingTo(origTag, false);
    				return DO.NEXT_PEER;
    			} else {
        			ForwardRejectedOverload();
    			}
    			//Could be a previous rejection, the timeout to incur another ACCEPTED_TIMEOUT is minimal...
    			continue;
    		}
    		
    		if(!IsAccepted(msg)) {
    			Logger.Error(this, "Unrecognized message: "+msg);
    			return DO.NEXT_PEER;
    		}
    		
    		next.ResetMandatoryBackoff(realTimeFlag);
    		next.GetOutputLoadTracker(realTimeFlag).ClearDontSendUnlessGuaranteed();
    		return DO.FINISHED;
    		
    	}
	}

	protected internal abstract void HandleAcceptedRejectedTimeout(PeerNode next,
			UIDTag origTag);
    
	protected internal virtual bool IsAccepted(Message msg) {
		// SSKInsertSender needs an alternative accepted message.
		return msg.GetSpec() == DMT.FNPAccepted;
	}

	protected internal abstract long GetAcceptedTimeout();
	
	/** We timed out while waiting for a slot from any node. Fail the request.
	 * @param load The proportion of requests getting timed out, on average,
	 * across the nodes we are waiting for. This is used to decide how long the
	 * RecentlyFailed should be for. */
	protected internal abstract void TimedOutWhileWaiting(double load);
	
	protected internal abstract void OnAccepted(PeerNode next);
	
	public partial class DO : JavaEnum<DO> {
	public static readonly DO FINISHED = new DO(0, "FINISHED");
	public static readonly DO WAIT = new DO(1, "WAIT");
	public static readonly DO NEXT_PEER = new DO(2, "NEXT_PEER");

	internal DO(int __ordinal, string __name) : base(__ordinal, __name) { }
}

	/** Construct a filter to wait the specified time for accepted or rejected.
	 * The actual messages may vary.
	 * @param next The peer we are waiting for a response from.
	 * @param acceptedTimeout The time to wait.
	 * @param tag Use the UID from this tag. Some requests may change the tag
	 * after some hops, and if e.g. waiting for confirmation after a timeout,
	 * we need to use the old tag.
	 */
	protected internal abstract MessageFilter MakeAcceptedRejectedFilter(PeerNode next,
			long acceptedTimeout, UIDTag tag);
	
	protected internal abstract void ForwardRejectedOverload();
	
	protected internal abstract bool IsInsert();
	
	public virtual bool IsHighHtl() {
		return htl >= (node.MaxHTL() - 1);
	}

	protected internal virtual long IgnoreLowBackoff() {
		return 0;
	}
	

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

		public override void ShouldUpdate(){
		}
	
	}
}
