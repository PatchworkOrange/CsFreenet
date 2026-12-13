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

/** Tracks recent requests for a specific key. If we have recently routed to a specific 
 * node, and failed, we should not route to it again, unless it is at a higher HTL. 
 * Different failures cause different timeouts. Similarly we track the nodes that have
 * requested the key, because for both sets of nodes, when we find the data we offer them
 * it; this greatly improves latency and efficiency for polling-based tools. For nodes
 * we have routed to, we keep up to HTL separate entries; for nodes we have received 
 * requests from, we keep only one entry.
 * 
 * SECURITY: All this could be a security risk if not regularly cleared - which it is,
 * of course: We forget about either kind of node after a fixed period, in 
 * cleanupRequested(), which the FailureTable calls regularly. Against a near-omnipotent 
 * attacker able to compromise nodes at will of course it is still a security risk to 
 * track anything but we have bigger problems at that level.
 * @author toad
 */
public partial class FailureTableEntry : ITimedOutNodesList {
	
	/** The key */
	internal Key key; // FIXME should this be stored compressed somehow e.g. just the routing key?
	/** Time of creation of this entry */
	internal long creationTime;
	/** Time we last received a request for the key */
	internal long receivedTime;
	/** Time we last received a DNF after sending a request for a key */
	internal long sentTime;
	/** WeakReference's to PeerNodeUnlocked's who have requested the key */
	WeakReference< IPeerNodeUnlocked>[] requestorNodes;
	/** Times at which they requested it */
	internal long[] requestorTimes;
	/** Boot ID when they requested it. We don't send it to restarted nodes, as a 
	 * (weak, but useful if combined with other measures) protection against seizure. */
	internal long[] requestorBootIDs;
	internal short[] requestorHTLs;
	
	// FIXME Note that just because a node is in this list doesn't mean it DNFed or RFed.
	// We include *ALL* nodes we routed to here!
	/** WeakReference's to PeerNodeUnlocked's we have requested it from */
	WeakReference< IPeerNodeUnlocked>[] requestedNodes;
	/** Their locations when we requested it. This may be needed in the future to
	 * determine whether to let a request through that we would otherwise have
	 * failed with RecentlyFailed, because the node we would route it to is closer
	 * to the target than any we've routed to in the past. */
	internal double[] requestedLocs;
	internal long[] requestedBootIDs;
	internal long[] requestedTimes;
	/** Timeouts for each node for purposes of RecentlyFailed. We accept what
	 * they say, subject to an upper limit, because we MUST NOT suppress too
	 * many requests, as that could lead to a self-sustaining key blocking. */
	internal long[] requestedTimeoutsRF;
	/** Timeouts for each node for purposes of per-node failure tables. We use
	 * our own estimates, based on time elapsed, for most failure modes; a fixed
	 * period for DNF and RecentlyFailed. */
	internal long[] requestedTimeoutsFT;
	
	internal short[] requestedTimeoutHTLs;
	
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(FailureTableEntry));
	
	private static readonly bool __staticInit1 = StaticInit1();
	
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	
	}
	
	/** We remember that a node has asked us for a key for up to an hour; after that, we won't offer the key, and
	 * if we receive an offer from that node, we will reject it */
	internal static readonly long MAX_TIME_BETWEEN_REQUEST_AND_OFFER = ((long)(1) * 3600000);

        public static readonly long[] EMPTY_LONG_ARRAY = new long[0];
        public static readonly short[] EMPTY_SHORT_ARRAY = new short[0];
        public static readonly double[] EMPTY_DOUBLE_ARRAY = new double[0];
        public static readonly WeakReference< IPeerNodeUnlocked>[] EMPTY_WEAK_REFERENCE =
            new WeakReference<IPeerNodeUnlocked>[0];
        
	internal FailureTableEntry(Key key) {
		this.key = key.ArchivalCopy();
		long now = Java.CurrentTimeMillis();
		creationTime = now;
		receivedTime = -1;
		sentTime = -1;
		requestorNodes = EMPTY_WEAK_REFERENCE;
		requestorTimes = EMPTY_LONG_ARRAY;
		requestorBootIDs = EMPTY_LONG_ARRAY;
		requestorHTLs = EMPTY_SHORT_ARRAY;
		requestedNodes = EMPTY_WEAK_REFERENCE;
		requestedLocs = EMPTY_DOUBLE_ARRAY;
		requestedBootIDs = EMPTY_LONG_ARRAY;
		requestedTimes = EMPTY_LONG_ARRAY;
		requestedTimeoutsRF = EMPTY_LONG_ARRAY;
		requestedTimeoutsFT = EMPTY_LONG_ARRAY;
		requestedTimeoutHTLs = EMPTY_SHORT_ARRAY;
	}
	
	/** A request failed to a specific peer.
	 * @param routedTo The peer we routed to.
	 * @param rfTimeout The time until we can route to the node again, for purposes of RecentlyFailed.
	 * @param ftTimeout The time until we can route to the node again, for purposes of per-node failure tables.
	 * @param now The current time.
	 * @param htl The HTL of the request. Note that timeouts only apply to the same HTL.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void FailedTo(IPeerNodeUnlocked routedTo, long rfTimeout, long ftTimeout, long now, short htl) {
		if(logMINOR) {
			Logger.Minor(this, "Failed sending request to "+routedTo.ShortToString()+" : timeout "+rfTimeout+" / "+ftTimeout);
		}
		int idx = AddRequestedFrom(routedTo, htl, now);
		if(rfTimeout > 0) {
			long curTimeoutTime = requestedTimeoutsRF[idx];
			long newTimeoutTime = now + rfTimeout;
			if(newTimeoutTime > curTimeoutTime) {
				requestedTimeoutsRF[idx] = newTimeoutTime;
				requestedTimeoutHTLs[idx] = htl;
			}
		}
		if(ftTimeout > 0) {
			long curTimeoutTime = requestedTimeoutsFT[idx];
			long newTimeoutTime = now +  ftTimeout;
			if(newTimeoutTime > curTimeoutTime) {
				requestedTimeoutsFT[idx] = newTimeoutTime;
				requestedTimeoutHTLs[idx] = htl;
			}
		}
	}

	// These are rather low level, in an attempt to absolutely minimize memory usage...
	// The two methods have almost identical code/logic.
	// Dunno if there's a more elegant way of dealing with this which doesn't significantly increase
	// per entry byte cost.
	// Note also this will generate some churn...
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual int AddRequestor(IPeerNodeUnlocked requestor, long now, short origHTL) {
		if(logMINOR) Logger.Minor(this, "Adding requestors: "+requestor+" at "+now);
		receivedTime = now;
		bool includedAlready = false;
		int nulls = 0;
		int ret = -1;
		for(int i=0;i<requestorNodes.Length;i++) {
			IPeerNodeUnlocked got = requestorNodes[i] == null ? null : requestorNodes[i].Get();
			// No longer subscribed if they have rebooted, or expired
			if(got == requestor) {
				// Update existing entry
				includedAlready = true;
				requestorTimes[i] = now;
				requestorBootIDs[i] = requestor.GetBootID();
				requestorHTLs[i] = origHTL;
				ret = i;
				break;
			} else if(got != null && 
					(got.GetBootID() != requestorBootIDs[i] || now - requestorTimes[i] > MAX_TIME_BETWEEN_REQUEST_AND_OFFER)) {
				requestorNodes[i] = null;
				got = null;
			}
			if(got == null)
				nulls++;
		}
		if(nulls == 0 && includedAlready) return ret;
		int notIncluded = includedAlready ? 0 : 1;
		// Because weak, these can become null; doesn't matter, but we want to minimise memory usage
		if(nulls == 1 && !includedAlready) {
			// Nice special case
			for(int i=0;i<requestorNodes.Length;i++) {
				if(requestorNodes[i] == null || requestorNodes[i].Get() == null) {
					requestorNodes[i] = requestor.GetWeakRef();
					requestorTimes[i] = now;
					requestorBootIDs[i] = requestor.GetBootID();
					requestorHTLs[i] = origHTL;
					return i;
				}
			}
		}
        WeakReference< IPeerNodeUnlocked>[] newRequestorNodes =
		    new WeakReference<IPeerNodeUnlocked>[requestorNodes.Length+notIncluded-nulls];
		long[] newRequestorTimes = new long[requestorNodes.Length+notIncluded-nulls];
		long[] newRequestorBootIDs = new long[requestorNodes.Length+notIncluded-nulls];
		short[] newRequestorHTLs = new short[requestorNodes.Length+notIncluded-nulls];
		int toIndex = 0;
		
		for(int i=0;i<requestorNodes.Length;i++) {
			WeakReference< IPeerNodeUnlocked> @ref = requestorNodes[i];
			IPeerNodeUnlocked pn = @ref == null ? null : @ref.Get();
			if(pn == null) continue;
			if(pn == requestor) ret = toIndex;
			newRequestorNodes[toIndex] = requestorNodes[i];
			newRequestorTimes[toIndex] = requestorTimes[i];
			newRequestorBootIDs[toIndex] = requestorBootIDs[i];
			newRequestorHTLs[toIndex] = requestorHTLs[i];
			toIndex++;
		}
		
		if(!includedAlready) {
			newRequestorNodes[toIndex] = requestor.GetWeakRef();
			newRequestorTimes[toIndex] = now;
			newRequestorBootIDs[toIndex] = requestor.GetBootID();
			newRequestorHTLs[toIndex] = origHTL;
			ret = toIndex;
			toIndex++;
		}
		
		for(int i=toIndex;i<newRequestorNodes.Length;i++) newRequestorNodes[i] = null;
		if(toIndex > newRequestorNodes.Length + 2) {
			newRequestorNodes = JavaArrays.CopyOf(newRequestorNodes, toIndex);
			newRequestorTimes = JavaArrays.CopyOf(newRequestorTimes, toIndex);
			newRequestorBootIDs = JavaArrays.CopyOf(newRequestorBootIDs, toIndex);
			newRequestorHTLs = JavaArrays.CopyOf(newRequestorHTLs, toIndex);
		}
		requestorNodes = newRequestorNodes;
		requestorTimes = newRequestorTimes;
		requestorBootIDs = newRequestorBootIDs;
		requestorHTLs = newRequestorHTLs;
		
		return ret;
	}

	/** Add a requested from entry to the node. If there already is one reuse it but only
	 * if the HTL matches. Return the index so we can update timeouts etc.
	 * @param requestedFrom The node we have routed the request to.
	 * @param htl The HTL at which the request was sent.
	 * @param now The current time.
	 * @return The index of the new or old entry.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private int AddRequestedFrom(IPeerNodeUnlocked requestedFrom, short htl, long now) {
		if(logMINOR) Logger.Minor(this, "Adding requested from: "+requestedFrom+" at "+now);
		sentTime = now;
		bool includedAlready = false;
		int nulls = 0;
		int ret = -1;
		for(int i=0;i<requestedNodes.Length;i++) {
			IPeerNodeUnlocked got = requestedNodes[i] == null ? null : requestedNodes[i].Get();
			if(got == requestedFrom && (requestedTimeoutsRF[i] == -1 || requestedTimeoutsFT[i] == -1 || requestedTimeoutHTLs[i] == htl)) {
				includedAlready = true;
				requestedLocs[i] = requestedFrom.GetLocation();
				requestedBootIDs[i] = requestedFrom.GetBootID();
				requestedTimes[i] = now;
				ret = i;
			} else if(got != null && 
					(got.GetBootID() != requestedBootIDs[i] || now - requestedTimes[i] > MAX_TIME_BETWEEN_REQUEST_AND_OFFER)) {
				requestedNodes[i] = null;
				got = null;
			}
			if(got == null)
				nulls++;
		}
		if(includedAlready && nulls == 0) return ret;
		int notIncluded = includedAlready ? 0 : 1;
		// Because weak, these can become null; doesn't matter, but we want to minimise memory usage
		if(nulls == 1 && !includedAlready) {
			// Nice special case
			for(int i=0;i<requestedNodes.Length;i++) {
				if(requestedNodes[i] == null || requestedNodes[i].Get() == null) {
					requestedNodes[i] = requestedFrom.GetWeakRef();
					requestedLocs[i] = requestedFrom.GetLocation();
					requestedBootIDs[i] = requestedFrom.GetBootID();
					requestedTimes[i] = now;
					requestedTimeoutsRF[i] = -1;
					requestedTimeoutsFT[i] = -1;
					requestedTimeoutHTLs[i] = (short) -1;
					return i;
				}
			}
		}
		WeakReference< IPeerNodeUnlocked>[] newRequestedNodes =
		    new WeakReference<IPeerNodeUnlocked>[requestedNodes.Length+notIncluded-nulls];
		double[] newRequestedLocs = new double[requestedNodes.Length+notIncluded-nulls];
		long[] newRequestedBootIDs = new long[requestedNodes.Length+notIncluded-nulls];
		long[] newRequestedTimes = new long[requestedNodes.Length+notIncluded-nulls];
		long[] newRequestedTimeoutsFT = new long[requestedNodes.Length+notIncluded-nulls];
		long[] newRequestedTimeoutsRF = new long[requestedNodes.Length+notIncluded-nulls];
		short[] newRequestedTimeoutHTLs = new short[requestedNodes.Length+notIncluded-nulls];

		int toIndex = 0;
		for(int i=0;i<requestedNodes.Length;i++) {
			WeakReference< IPeerNodeUnlocked> @ref = requestedNodes[i];
			IPeerNodeUnlocked pn = @ref == null ? null : @ref.Get();
			if(pn == null) continue;
			if(pn == requestedFrom) ret = toIndex;
			newRequestedNodes[toIndex] = requestedNodes[i];
			newRequestedTimes[toIndex] = requestedTimes[i];
			newRequestedBootIDs[toIndex] = requestedBootIDs[i];
			newRequestedLocs[toIndex] = requestedLocs[i];
			newRequestedTimeoutsFT[toIndex] = requestedTimeoutsFT[i];
			newRequestedTimeoutsRF[toIndex] = requestedTimeoutsRF[i];
			newRequestedTimeoutHTLs[toIndex] = requestedTimeoutHTLs[i];
			toIndex++;
		}
		
		if(!includedAlready) {
			ret = toIndex;
			newRequestedNodes[toIndex] = requestedFrom.GetWeakRef();
			newRequestedTimes[toIndex] = now;
			newRequestedBootIDs[toIndex] = requestedFrom.GetBootID();
			newRequestedLocs[toIndex] = requestedFrom.GetLocation();
			newRequestedTimeoutsFT[toIndex] = -1;
			newRequestedTimeoutsRF[toIndex] = -1;
			newRequestedTimeoutHTLs[toIndex] = (short) -1;
			ret = toIndex;
			toIndex++;
		}
		
		for(int i=toIndex;i<newRequestedNodes.Length;i++) newRequestedNodes[i] = null;
		if(toIndex > newRequestedNodes.Length + 2) {
			newRequestedNodes = JavaArrays.CopyOf(newRequestedNodes, toIndex);
			newRequestedLocs = JavaArrays.CopyOf(newRequestedLocs, toIndex);
			newRequestedBootIDs = JavaArrays.CopyOf(newRequestedBootIDs, toIndex);
			newRequestedTimes = JavaArrays.CopyOf(newRequestedTimes, toIndex);
			newRequestedTimeoutsRF = JavaArrays.CopyOf(newRequestedTimeoutsRF, toIndex);
			newRequestedTimeoutsFT = JavaArrays.CopyOf(newRequestedTimeoutsFT, toIndex);
			newRequestedTimeoutHTLs = JavaArrays.CopyOf(newRequestedTimeoutHTLs, toIndex);
		}
		requestedNodes = newRequestedNodes;
		requestedLocs = newRequestedLocs;
		requestedBootIDs = newRequestedBootIDs;
		requestedTimes = newRequestedTimes;
		requestedTimeoutsRF = newRequestedTimeoutsRF;
		requestedTimeoutsFT = newRequestedTimeoutsFT;
		requestedTimeoutHTLs = newRequestedTimeoutHTLs;
		
		return ret;
	}

	/** Offer this key to all the nodes that have requested it, and all the nodes it has been requested from.
	 * Called after a) the data has been stored, and b) this entry has been removed from the FT */
	public virtual void Offer() {
		HashSet<IPeerNodeUnlocked> set = new HashSet<IPeerNodeUnlocked>();
		bool logMINOR = FailureTableEntry.logMINOR;
		if(logMINOR) Logger.Minor(this, "Sending offers to nodes which requested the key from us: ("+requestorNodes.Length+") for "+key);
		lock (this) {
			for(int i=0;i<requestorNodes.Length;i++) {
				WeakReference< IPeerNodeUnlocked> @ref = requestorNodes[i];
				if(@ref == null) continue;
				IPeerNodeUnlocked pn = @ref.Get();
				if(pn == null) continue;
				if(pn.GetBootID() != requestorBootIDs[i]) continue;
				if(!set.JAdd(pn)) {
					Logger.Error(this, "Node is in requestorNodes twice: "+pn);
				}
			}
			if(logMINOR) Logger.Minor(this, "Sending offers to nodes which we sent the key to: ("+requestedNodes.Length+") for "+key);
			for(int i=0;i<requestedNodes.Length;i++) {
				WeakReference< IPeerNodeUnlocked> @ref = requestedNodes[i];
				if(@ref == null) continue;
				IPeerNodeUnlocked pn = @ref.Get();
				if(pn == null) continue;
				if(pn.GetBootID() != requestedBootIDs[i]) continue;
				if(!set.JAdd(pn)) continue;
			}
		}
		// Do the offers outside the lock. 
		// We do not need to hold it, offer() doesn't do anything that affects us.
		foreach (IPeerNodeUnlocked pn in set) {
			if(logMINOR) Logger.Minor(this, "Offering to "+pn);
			pn.Offer(key);
		}
	}

	/**
	 * Has any node asked for this key?
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool OthersWant(IPeerNodeUnlocked peer) {
		bool anyValid = false;
		for(int i=0;i<requestorNodes.Length;i++) {
			WeakReference< IPeerNodeUnlocked> @ref = requestorNodes[i];
			if(@ref == null) continue;
			IPeerNodeUnlocked pn = @ref.Get();
			if(pn == null) {
				requestorNodes[i] = null;
				continue;
			}
			long bootID = pn.GetBootID();
			if(bootID != requestorBootIDs[i]) {
				requestorNodes[i] = null;
				continue;
			}
			anyValid = true;
		}
		if(!anyValid) {
			requestorNodes = EMPTY_WEAK_REFERENCE;
			requestorTimes = requestorBootIDs = EMPTY_LONG_ARRAY;
			requestorHTLs = EMPTY_SHORT_ARRAY;
		}
		return anyValid;
	}

	/**
	 * Has this peer asked us for the key?
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool AskedByPeer(IPeerNodeUnlocked peer, long now) {
		bool anyValid = false;
		bool ret = false;
		for(int i=0;i<requestorNodes.Length;i++) {
			WeakReference< IPeerNodeUnlocked> @ref = requestorNodes[i];
			if(@ref == null) continue;
			IPeerNodeUnlocked pn = @ref.Get();
			if(pn == null) {
				requestorNodes[i] = null;
				continue;
			}
			long bootID = pn.GetBootID();
			if(bootID != requestorBootIDs[i]) {
				requestorNodes[i] = null;
				continue;
			}
			if(now - requestorTimes[i] < MAX_TIME_BETWEEN_REQUEST_AND_OFFER) {
				if(pn == peer) ret = true;
				anyValid = true;
			} 
		}
		if(!anyValid) {
			requestorNodes = EMPTY_WEAK_REFERENCE;
			requestorTimes = requestorBootIDs = EMPTY_LONG_ARRAY;
			requestorHTLs = EMPTY_SHORT_ARRAY;
		}
		return ret;
	}

	/**
	 * Have we asked this peer for the key?
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool AskedFromPeer(IPeerNodeUnlocked peer, long now) {
		bool anyValid = false;
		bool ret = false;
		for(int i=0;i<requestedNodes.Length;i++) {
			WeakReference< IPeerNodeUnlocked> @ref = requestedNodes[i];
			if(@ref == null) continue;
			IPeerNodeUnlocked pn = @ref.Get();
			if(pn == null) {
				requestedNodes[i] = null;
				continue;
			}
			long bootID = pn.GetBootID();
			if(bootID != requestedBootIDs[i]) {
				requestedNodes[i] = null;
				continue;
			}
			anyValid = true;
			if(now - requestedTimes[i] < MAX_TIME_BETWEEN_REQUEST_AND_OFFER) {
				if(pn == peer) ret = true;
				anyValid = true;
			}
		}
		if(!anyValid) {
			requestedNodes = EMPTY_WEAK_REFERENCE;
			requestedTimes = requestedBootIDs = requestedTimeoutsRF = requestedTimeoutsFT = EMPTY_LONG_ARRAY;
			requestedTimeoutHTLs =EMPTY_SHORT_ARRAY;
		}
		return ret;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool IsEmpty(long now) {
		if(requestedNodes.Length > 0) return false;
		if(requestorNodes.Length > 0) return false;
		return true;
	}

	/** Get the timeout time for the given peer, taking HTL into account.
	 * If there was a timeout at HTL 1, and we are now sending a request at
	 * HTL 2, we ignore the timeout. */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetTimeoutTime(PeerNode peer, short htl, long now, bool forPerNodeFailureTables) {
		long timeout = -1;
		for(int i=0;i<requestedNodes.Length;i++) {
			WeakReference< IPeerNodeUnlocked> @ref = requestedNodes[i];
			if(@ref != null && @ref.Get() == peer) {
				if(requestedTimeoutHTLs[i] >= htl) {
					long thisTimeout = forPerNodeFailureTables ? requestedTimeoutsFT[i] : requestedTimeoutsRF[i];
					if(thisTimeout > timeout && thisTimeout > now)
						timeout = thisTimeout;
				}
			}
		}
		return timeout;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool Cleanup() {
		long now = Java.CurrentTimeMillis(); // don't pass in as a pass over the whole FT may take a while. get it in the method.
		
		bool empty = CleanupRequestor(now);
		empty &= CleanupRequested(now);
		return empty;
	}

	private bool CleanupRequestor(long now) {
		bool empty = true;
		int x = 0;
		for(int i=0;i<requestorNodes.Length;i++) {
			WeakReference< IPeerNodeUnlocked> @ref = requestorNodes[i];
			if(@ref == null) continue;
			IPeerNodeUnlocked pn = @ref.Get();
			if(pn == null) continue;
			long bootID = pn.GetBootID();
			if(bootID != requestorBootIDs[i]) continue;
			if(!pn.IsConnected()) continue;
			if(now - requestorTimes[i] > MAX_TIME_BETWEEN_REQUEST_AND_OFFER) continue;
			empty = false;
			requestorNodes[x] = requestorNodes[i];
			requestorTimes[x] = requestorTimes[i];
			requestorBootIDs[x] = requestorBootIDs[i];
			requestorHTLs[x] = requestorHTLs[i];
			x++;
		}
		if(x < requestorNodes.Length) {
			requestorNodes = JavaArrays.CopyOf(requestorNodes, x);
			requestorTimes = JavaArrays.CopyOf(requestorTimes, x);
			requestorBootIDs = JavaArrays.CopyOf(requestorBootIDs, x);
			requestorHTLs = JavaArrays.CopyOf(requestorHTLs, x);
		}
		
		return empty;
	}
	
	private bool CleanupRequested(long now) {
		bool empty = true;
		int x = 0;
		for(int i=0;i<requestedNodes.Length;i++) {
			WeakReference< IPeerNodeUnlocked> @ref = requestedNodes[i];
			if(@ref == null) continue;
			IPeerNodeUnlocked pn = @ref.Get();
			if(pn == null) continue;
			long bootID = pn.GetBootID();
			if(bootID != requestedBootIDs[i]) continue;
			if(!pn.IsConnected()) continue;
			if(now - requestedTimes[i] > MAX_TIME_BETWEEN_REQUEST_AND_OFFER) continue;
			empty = false;
			requestedNodes[x] = requestedNodes[i];
			requestedTimes[x] = requestedTimes[i];
			requestedBootIDs[x] = requestedBootIDs[i];
			requestedLocs[x] = requestedLocs[i];
			if(now < requestedTimeoutsRF[x] || now < requestedTimeoutsFT[x]) { 
				requestedTimeoutsRF[x] = requestedTimeoutsRF[i];
				requestedTimeoutsFT[x] = requestedTimeoutsFT[i];
				requestedTimeoutHTLs[x] = requestedTimeoutHTLs[i];
			} else {
				requestedTimeoutsRF[x] = -1;
				requestedTimeoutsFT[x] = -1;
				requestedTimeoutHTLs[x] = (short)-1;
			}
			x++;
		}
		if(x < requestedNodes.Length) {
			requestedNodes = JavaArrays.CopyOf(requestedNodes, x);
			requestedTimes = JavaArrays.CopyOf(requestedTimes, x);
			requestedBootIDs = JavaArrays.CopyOf(requestedBootIDs, x);
			requestedLocs = JavaArrays.CopyOf(requestedLocs, x);
			requestedTimeoutsRF = JavaArrays.CopyOf(requestedTimeoutsRF, x);
			requestedTimeoutsFT = JavaArrays.CopyOf(requestedTimeoutsFT, x);
			requestedTimeoutHTLs = JavaArrays.CopyOf(requestedTimeoutHTLs, x);
		}
		return empty;
	}

	public virtual bool IsEmpty() {
		return IsEmpty(Java.CurrentTimeMillis());
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual short MinRequestorHTL(short htl) {
		long now = Java.CurrentTimeMillis();
		bool anyValid = false;
		for(int i=0;i<requestorNodes.Length;i++) {
			WeakReference< IPeerNodeUnlocked> @ref = requestorNodes[i];
			if(@ref == null) continue;
			IPeerNodeUnlocked pn = @ref.Get();
			if(pn == null) {
				requestorNodes[i] = null;
				continue;
			}
			long bootID = pn.GetBootID();
			if(bootID != requestorBootIDs[i]) {
				requestorNodes[i] = null;
				continue;
			}
			if(now - requestorTimes[i] < MAX_TIME_BETWEEN_REQUEST_AND_OFFER) {
				if(requestorHTLs[i] < htl) htl = requestorHTLs[i];
			}
			anyValid = true;
		}
		if(!anyValid) {
			requestorNodes = EMPTY_WEAK_REFERENCE;
			requestorTimes = requestorBootIDs = EMPTY_LONG_ARRAY;
			requestorHTLs = EMPTY_SHORT_ARRAY;
		}
		return htl;
	}


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate() {
			}
		
	}
	public bool JIsEmpty() => IsEmpty();
	public bool JIsEmpty(long now) => IsEmpty(now);
}
