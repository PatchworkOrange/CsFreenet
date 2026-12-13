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

public partial class RequestTracker {
	
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(RequestTracker));
	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(RequestTracker));

	
	// The runningLocal* are secondary. That is, we take the lock on the
	// corresponding running* when accessing runningLocal*. Local requests
	// have a tag in *both*.
	
	private readonly IDictionary<long,RequestTag> runningCHKGetUIDsBulk;
	private readonly IDictionary<long,RequestTag> runningLocalCHKGetUIDsBulk;
	private readonly IDictionary<long,RequestTag> runningSSKGetUIDsBulk;
	private readonly IDictionary<long,RequestTag> runningLocalSSKGetUIDsBulk;
	private readonly IDictionary<long,InsertTag> runningCHKPutUIDsBulk;
	private readonly IDictionary<long,InsertTag> runningLocalCHKPutUIDsBulk;
	private readonly IDictionary<long,InsertTag> runningSSKPutUIDsBulk;
	private readonly IDictionary<long,InsertTag> runningLocalSSKPutUIDsBulk;
	private readonly IDictionary<long,OfferReplyTag> runningCHKOfferReplyUIDsBulk;
	private readonly IDictionary<long,OfferReplyTag> runningSSKOfferReplyUIDsBulk;

	private readonly IDictionary<long,RequestTag> runningCHKGetUIDsRT;
	private readonly IDictionary<long,RequestTag> runningLocalCHKGetUIDsRT;
	private readonly IDictionary<long,RequestTag> runningSSKGetUIDsRT;
	private readonly IDictionary<long,RequestTag> runningLocalSSKGetUIDsRT;
	private readonly IDictionary<long,InsertTag> runningCHKPutUIDsRT;
	private readonly IDictionary<long,InsertTag> runningLocalCHKPutUIDsRT;
	private readonly IDictionary<long,InsertTag> runningSSKPutUIDsRT;
	private readonly IDictionary<long,InsertTag> runningLocalSSKPutUIDsRT;
	private readonly IDictionary<long,OfferReplyTag> runningCHKOfferReplyUIDsRT;
	private readonly IDictionary<long,OfferReplyTag> runningSSKOfferReplyUIDsRT;
	
	private readonly PeerManager peers;
	private readonly ITicker ticker;

	/** RequestSender's currently transferring, by key */
	private readonly IDictionary<NodeCHK, RequestSender> transferringRequestSendersRT;
	private readonly IDictionary<NodeCHK, RequestSender> transferringRequestSendersBulk;
	/** UIDs of RequestHandler's currently transferring */
	private readonly HashSet<long> transferringRequestHandlers;
	
	internal RequestTracker(PeerManager peers, ITicker ticker) { this.deadUIDChecker = new Runnable_Anon1(this);
		this.peers = peers;
		this.ticker = ticker;
		runningCHKGetUIDsRT = new JavaHashMap<long,RequestTag>();
		runningLocalCHKGetUIDsRT = new JavaHashMap<long,RequestTag>();
		runningSSKGetUIDsRT = new JavaHashMap<long,RequestTag>();
		runningLocalSSKGetUIDsRT = new JavaHashMap<long,RequestTag>();
		runningCHKPutUIDsRT = new JavaHashMap<long,InsertTag>();
		runningLocalCHKPutUIDsRT = new JavaHashMap<long,InsertTag>();
		runningSSKPutUIDsRT = new JavaHashMap<long,InsertTag>();
		runningLocalSSKPutUIDsRT = new JavaHashMap<long,InsertTag>();
		runningCHKOfferReplyUIDsRT = new JavaHashMap<long,OfferReplyTag>();
		runningSSKOfferReplyUIDsRT = new JavaHashMap<long,OfferReplyTag>();

		runningCHKGetUIDsBulk = new JavaHashMap<long,RequestTag>();
		runningLocalCHKGetUIDsBulk = new JavaHashMap<long,RequestTag>();
		runningSSKGetUIDsBulk = new JavaHashMap<long,RequestTag>();
		runningLocalSSKGetUIDsBulk = new JavaHashMap<long,RequestTag>();
		runningCHKPutUIDsBulk = new JavaHashMap<long,InsertTag>();
		runningLocalCHKPutUIDsBulk = new JavaHashMap<long,InsertTag>();
		runningSSKPutUIDsBulk = new JavaHashMap<long,InsertTag>();
		runningLocalSSKPutUIDsBulk = new JavaHashMap<long,InsertTag>();
		runningCHKOfferReplyUIDsBulk = new JavaHashMap<long,OfferReplyTag>();
		runningSSKOfferReplyUIDsBulk = new JavaHashMap<long,OfferReplyTag>();
		
		transferringRequestSendersRT = new JavaHashMap<NodeCHK, RequestSender>();
		transferringRequestSendersBulk = new JavaHashMap<NodeCHK, RequestSender>();
		transferringRequestHandlers = new HashSet<long>();
	}

	public virtual bool LockUID(UIDTag tag) {
		return LockUID(tag.uid, tag.IsSSK(), tag.IsInsert(), tag.IsOfferReply(), tag.WasLocal(), tag.realTimeFlag, tag);
	}

	public virtual bool LockUID(long uid, bool ssk, bool insert, bool offerReply, bool local, bool realTimeFlag, UIDTag tag) {
		// If these are switched around, we must remember to remove from both.
		if(offerReply) {
			// local irrelevant for OfferReplyTag's.
			IDictionary<long,OfferReplyTag> map = GetOfferTracker(ssk, realTimeFlag);
			return InnerLock(map, null, (OfferReplyTag)tag, uid, ssk, insert, offerReply, false);
		} else if(insert) {
			IDictionary<long,InsertTag> overallMap = GetInsertTracker(ssk, false, realTimeFlag);
			IDictionary<long,InsertTag> localMap = local ? GetInsertTracker(ssk, local, realTimeFlag) : null;
			return InnerLock(overallMap, localMap, (InsertTag)tag, uid, ssk, insert, offerReply, local);
		} else {
			IDictionary<long,RequestTag> overallMap = GetRequestTracker(ssk,false, realTimeFlag);
			IDictionary<long,RequestTag> localMap = local ? GetRequestTracker(ssk,local, realTimeFlag) : null;
			return InnerLock(overallMap, localMap, (RequestTag)tag, uid, ssk, insert, offerReply, local);
		}
	}

	private bool InnerLock<T>(IDictionary<long, T> overallMap, IDictionary<long, T> localMap, T tag, long uid, bool ssk, bool insert, bool offerReply, bool local) where T : UIDTag {
		lock (overallMap) {
			if(logMINOR) Logger.Minor(this, "Locking "+uid+" ssk="+ssk+" insert="+insert+" offerReply="+offerReply+" local="+local+" size="+overallMap.Size(), new Exception("debug"));
			T oldTag = overallMap.JGet(uid);
			if(oldTag != null) {
				if(oldTag == tag) {
					Logger.Error(this, "Tag already registered: "+tag, new Exception("debug"));
				} else {
					return false;
				}
			}
			overallMap.JPut(uid, tag);
			if(logMINOR) Logger.Minor(this, "Locked "+uid+" ssk="+ssk+" insert="+insert+" offerReply="+offerReply+" local="+local+" size="+overallMap.Size());
			if(local) {
				if(logMINOR) Logger.Minor(this, "Locking (local) "+uid+" ssk="+ssk+" insert="+insert+" offerReply="+offerReply+" local="+local+" size="+localMap.Size(), new Exception("debug"));
				oldTag = localMap.JGet(uid);
				if(oldTag != null) {
					if(oldTag == tag) {
						Logger.Error(this, "Tag already registered (local): "+tag, new Exception("debug"));
					} else {
						// Violates the invariant that local requests are always registered on the main (non-local) map too.
						Logger.Error(this, "Different tag already registered (local) EVEN THOUGH NOT ON MAIN MAP: "+tag, new Exception("debug"));
						overallMap.JRemove(uid);
						return false;
					}
				}
				localMap.JPut(uid, tag);
				if(logMINOR) Logger.Minor(this, "Locked (local) "+uid+" ssk="+ssk+" insert="+insert+" offerReply="+offerReply+" local="+local+" size="+localMap.Size());
			}
		}
		return true;
	}

	/** Only used by UIDTag. */
	internal virtual void UnlockUID(UIDTag tag, bool canFail, bool noRecord) {
		UnlockUID(tag.uid, tag.IsSSK(), tag.IsInsert(), canFail, tag.IsOfferReply(), tag.WasLocal(), tag.realTimeFlag, tag, noRecord);
	}

	protected internal virtual void UnlockUID(long uid, bool ssk, bool insert, bool canFail, bool offerReply, bool local, bool realTimeFlag, UIDTag tag, bool noRecord) {
		if(!noRecord)
			Completed(uid);

		if(offerReply) {
			IDictionary<long,OfferReplyTag> map = GetOfferTracker(ssk, realTimeFlag);
			InnerUnlock(map, null, (OfferReplyTag)tag, uid, ssk, insert, offerReply, false, canFail);
		} else if(insert) {
			IDictionary<long,InsertTag> overallMap = GetInsertTracker(ssk, false, realTimeFlag);
			IDictionary<long,InsertTag> localMap = local ? GetInsertTracker(ssk,local, realTimeFlag) : null;
			InnerUnlock(overallMap, localMap, (InsertTag)tag, uid, ssk, insert, offerReply, local, canFail);
		} else {
			IDictionary<long,RequestTag> overallMap = GetRequestTracker(ssk, false, realTimeFlag);
			IDictionary<long,RequestTag> localMap = local ? GetRequestTracker(ssk,local, realTimeFlag) : null;
			InnerUnlock(overallMap, localMap, (RequestTag)tag, uid, ssk, insert, offerReply, local, canFail);
		}
	}

	/**
	 * Do the actual unlock.
	 * @param <T> The type of the tag.
	 * @param overallMap The overall map for this group of requests. LOCKING:
	 * We use the overallMap as lock for both.
	 * @param localMap The local map if any. We check on overallMap and then
	 * remove from both.
	 * @param tag The tag to remove.
	 * @param uid The UID of the tag.
	 * @param ssk Whether it is an SSK.
	 * @param insert Whether it is an insert.
	 * @param offerReply Whether it is an offer reply.
	 * @param local Whether it is local. If it is local we use both maps. If
	 * it is not we expect the latter to be null.
	 * @param canFail
	 */
	private void InnerUnlock<T>(IDictionary<long, T> overallMap, IDictionary<long, T> localMap, T tag, long uid, bool ssk, bool insert, bool offerReply, bool local, bool canFail) where T : UIDTag {
		lock (overallMap) {
			if(logMINOR) Logger.Minor(this, "Unlocking "+uid+" ssk="+ssk+" insert="+insert+" offerReply="+offerReply+" local="+local+" size="+overallMap.Size(), new Exception("debug"));
			if(overallMap.JGet(uid) != tag) {
				if(canFail) {
					if(logMINOR) Logger.Minor(this, "Can fail and did fail: removing "+tag+" got "+overallMap.JGet(uid)+" for "+uid);
				} else {
					Logger.Error(this, "Removing "+tag+" for "+uid+" returned "+overallMap.JGet(uid));
				}
			} else
				overallMap.JRemove(uid);
			if(logMINOR) Logger.Minor(this, "Unlocked "+uid+" ssk="+ssk+" insert="+insert+" offerReply="+offerReply+" local="+local+" size="+overallMap.Size());
			if(local) {
				if(localMap.JGet(uid) != tag) {
					if(canFail) {
						if(logMINOR) Logger.Minor(this, "Can fail and did fail (local): removing "+tag+" got "+localMap.JGet(uid)+" for "+uid);
					} else {
						Logger.Error(this, "Removing "+tag+" for "+uid+" returned (local) "+localMap.JGet(uid));
					}
				} else
					localMap.JRemove(uid);
				if(logMINOR) Logger.Minor(this, "Unlocked (local) "+uid+" ssk="+ssk+" insert="+insert+" offerReply="+offerReply+" local="+local+" size="+localMap.Size());
				
			} else {
				; // Assert(localMap == null)
			}
		}
	}

	public partial class CountedRequests {
		internal int total;
		internal int expectedTransfersOut;
		internal int expectedTransfersIn;
		public virtual int Total() {
			return total;
		}
		public virtual int ExpectedTransfersOut() {
			return expectedTransfersOut;
		}
		public virtual int ExpectedTransfersIn() {
			return expectedTransfersIn;
		}
	}

	/** Count all requests running globally which match particular parameters.
	 * @param local If true, only include requests which originated locally.
	 * @param ssk If true, count SSK requests, if false, count CHK requests.
	 * @param insert If true, count inserts, otherwise count requests.
	 * @param offer If true, count offer replies (takes precedence over insert).
	 * @param realTimeFlag If true, count real-time requests, if false, count bulk requests. 
	 * @param transfersPerInsert Assume that any insert will cause this many outgoing transfers. 
	 * This is not predictable, so we use an average.
	 * @param ignoreLocalVsRemote If true, pretend that the request is remote even if it's local 
	 * (that is, count imaginary onward transfers etc depending on the request type).
	 * @param counter Transfer counts for all requests will be added to this counter object.
	 * @param counterSourceRestarted Transfer counts for requests whose source restarted (and so 
	 * are counted as local) will be added to this counter object. */
	public virtual void CountRequests(bool local, bool ssk, bool insert, bool offer, bool realTimeFlag, int transfersPerInsert, bool ignoreLocalVsRemote, CountedRequests counter, CountedRequests counterSourceRestarted) {
		UidMapView map = GetTracker(local, ssk, insert, offer, realTimeFlag);
		// Map is locked by the non-local version, although we're counting from the local version.
		UidMapView mapLock = map;
		if(local)
			mapLock = GetTracker(false, ssk, insert, offer, realTimeFlag);
		lock (mapLock.Lock) {
			int count = 0;
			int transfersOut = 0;
			int transfersIn = 0;
			int countSR = 0;
			int transfersOutSR = 0;
			int transfersInSR = 0;
			foreach (KeyValuePair<long, UIDTag> entry in map) {
				UIDTag tag = entry.GetValue();
				// The overall running* map can include local. But the local map can't include non-local.
				if((!local) && tag.wasLocal) continue;
				int @out = tag.ExpectedTransfersOut(ignoreLocalVsRemote, transfersPerInsert, true);
				int @in = tag.ExpectedTransfersIn(ignoreLocalVsRemote, transfersPerInsert, true);
				count++;
				transfersOut += @out;
				transfersIn += @in;
				if(counterSourceRestarted != null && tag.CountAsSourceRestarted()) {
					countSR++;
					transfersOutSR += @out;
					transfersInSR += @in;
				}
				if(logDEBUG) Logger.Debug(this, "UID "+entry.GetKey()+" : out "+transfersOut+" in "+transfersIn);
			}
			counter.total += count;
			counter.expectedTransfersIn += transfersIn;
			counter.expectedTransfersOut += transfersOut;
			if(counterSourceRestarted != null) {
				counterSourceRestarted.total += countSR;
				counterSourceRestarted.expectedTransfersIn += transfersInSR;
				counterSourceRestarted.expectedTransfersOut += transfersOutSR;
			}
		}
	}

	/**
	 * Count requests routed to a peer, or accepted from a peer, that match the specified criteria.
	 * PERFORMANCE: There is a map for all requests of a given type (local, ssk, etc). However this
	 * is not divided up by node. FIXME ideally we would countRequests for all PeerNode's
	 * simultaneously when we need data on more than one. FIXME it would be even better if we could
	 * just store the status on the PeerNode's, but the memory usage might be an issue and 
	 * synchronization would likely be problematic.
	 * @param source The peer the requests were accepted from or routed to.
	 * @param requestsToNode If true, count requests sent to the node and currently 
	 * running. If false, count requests originated by the node.
	 * @param local If true, only include requests which originated locally. 
	 * @param ssk If true, count SSK requests, if false, count CHK requests. 
	 * @param insert If true, count inserts, otherwise count requests.
	 * @param offer If true, count offer replies (takes precedence over insert).
	 * @param realTimeFlag If true, count real-time requests, if false, count bulk requests.
	 * @param transfersPerInsert Assume that any insert will cause this many outgoing transfers. 
	 * This is not predictable, so we use an average.
	 * @param ignoreLocalVsRemote If true, pretend that the request is remote even if it's local 
	 * (that is, count imaginary onward transfers etc depending on the request type).
	 * @param counter Transfer counts for all requests will be added to this counter object.
	 * @param counterSR Transfer counts for requests whose source restarted (and so 
	 * are counted as local) will be added to this counter object. */
	public virtual void CountRequests(PeerNode source, bool requestsToNode, bool local, bool ssk, bool insert, bool offer, bool realTimeFlag, int transfersPerInsert, bool ignoreLocalVsRemote, CountedRequests counter, CountedRequests counterSR) {
		UidMapView map = GetTracker(local, ssk, insert, offer, realTimeFlag);
		// Map is locked by the non-local version, although we're counting from the local version.
		UidMapView mapLock = map;
		if(local)
			mapLock = GetTracker(false, ssk, insert, offer, realTimeFlag);
		lock (mapLock.Lock) {
			int count = 0;
			int transfersOut = 0;
			int transfersIn = 0;
			int countSR = 0;
			int transfersOutSR = 0;
			int transfersInSR = 0;
			if(!requestsToNode) {
				// If a request is adopted by us as a result of a timeout, it can be in the
				// remote map despite having source == null. However, if a request is in the
				// local map it will always have source == null.
				if(source != null && local) return;
				foreach (KeyValuePair<long, UIDTag> entry in map) {
					UIDTag tag = entry.GetValue();
					// The overall running* map can include local. But the local map can't include non-local.
					if((!local) && tag.wasLocal) continue;
					if(tag.GetSource() == source) {
						int @out = tag.ExpectedTransfersOut(ignoreLocalVsRemote, transfersPerInsert, true);
						int @in = tag.ExpectedTransfersIn(ignoreLocalVsRemote, transfersPerInsert, true);
						count++;
						transfersOut += @out;
						transfersIn += @in;
						if(counterSR != null && tag.CountAsSourceRestarted()) {
							countSR++;
							transfersOutSR += @out;
							transfersInSR += @in;
						}
						if(logMINOR) Logger.Minor(this, "Counting "+tag+" from "+entry.GetKey()+" from "+source+" count now "+count+" out now "+transfersOut+" in now "+transfersIn);
					} else if(logDEBUG) Logger.Debug(this, "Not counting "+entry.GetKey());
				}
				if(logMINOR) Logger.Minor(this, "Returning count: "+count+" in: "+transfersIn+" out: "+transfersOut);
				counter.total += count;
				counter.expectedTransfersIn += transfersIn;
				counter.expectedTransfersOut += transfersOut;
				if(counterSR != null) {
					counterSR.total += countSR;
					counterSR.expectedTransfersIn += transfersInSR;
					counterSR.expectedTransfersOut += transfersOutSR;
				}
			} else {
				// hasSourceRestarted is irrelevant for requests *to* a node.
				// FIXME improve efficiency!
				foreach (KeyValuePair<long, UIDTag> entry in map) {
					UIDTag tag = entry.GetValue();
					// The overall running* map can include local. But the local map can't include non-local.
					if((!local) && tag.wasLocal) continue;
					// Ordinary requests can be routed to an offered key.
					// So we *DO NOT* care whether it's an ordinary routed relayed request or a GetOfferedKey, if we are counting outgoing requests.
					if(tag.CurrentlyFetchingOfferedKeyFrom(source)) {
						if(logMINOR) Logger.Minor(this, "Counting "+tag+" to "+entry.GetKey());
						transfersOut += tag.ExpectedTransfersOut(ignoreLocalVsRemote, transfersPerInsert, false);
						transfersIn += tag.ExpectedTransfersIn(ignoreLocalVsRemote, transfersPerInsert, false);
						count++;
					} else if(tag.CurrentlyRoutingTo(source)) {
						if(logMINOR) Logger.Minor(this, "Counting "+tag+" to "+entry.GetKey());
						transfersOut += tag.ExpectedTransfersOut(ignoreLocalVsRemote, transfersPerInsert, false);
						transfersIn += tag.ExpectedTransfersIn(ignoreLocalVsRemote, transfersPerInsert, false);
						count++;
					} else if(logDEBUG) Logger.Debug(this, "Not counting "+entry.GetKey());
				}
				if(logMINOR) Logger.Minor(this, "Counted for "+(local?"local":"remote")+" "+(ssk?"ssk":"chk")+" "+(insert?"insert":"request")+" "+(offer?"offer":"")+" : "+count+" of "+map.Size()+" for "+source);
				counter.total += count;
				counter.expectedTransfersIn += transfersIn;
				counter.expectedTransfersOut += transfersOut;
			}
		}
	}
	
	/**
	 * Count all requests, by the peer which originated the request.
	 * @param source The peer the requests were accepted from or routed to.
	 * @param local If true, only include requests which originated locally. 
	 * @param ssk If true, count SSK requests, if false, count CHK requests. 
	 * @param insert If true, count inserts, otherwise count requests.
	 * @param offer If true, count offer replies (takes precedence over insert).
	 * @param realTimeFlag If true, count real-time requests, if false, count bulk requests.
	 * @param transfersPerInsert Assume that any insert will cause this many outgoing transfers. 
	 * This is not predictable, so we use an average.
	 * @param ignoreLocalVsRemote If true, pretend that the request is remote even if it's local 
	 * (that is, count imaginary onward transfers etc depending on the request type).
	 * @param counterMap Map from PeerNode to CountedRequests counters. We will use "null" for 
	 * various cases: local requests, requested that have been adopted because their originator
	 * restarted, requests where the originator PeerNode has been removed from the routing table
	 * etc. */
	public virtual void CountAllRequestsByIncomingPeer(bool requestsToNode, bool local, bool ssk, bool insert, bool offer, bool realTimeFlag, int transfersPerInsert, bool ignoreLocalVsRemote, IDictionary<PeerNode, CountedRequests> counterMap) {
		UidMapView map = GetTracker(local, ssk, insert, offer, realTimeFlag);
		// Map is locked by the non-local version, although we're counting from the local version.
		UidMapView mapLock = map;
		if(local)
			mapLock = GetTracker(false, ssk, insert, offer, realTimeFlag);
		lock (mapLock.Lock) {
			if(!requestsToNode) {
				// If a request is adopted by us as a result of a timeout, it can be in the
				// remote map despite having source == null. However, if a request is in the
				// local map it will always have source == null.
				foreach (KeyValuePair<long, UIDTag> entry in map) {
					UIDTag tag = entry.GetValue();
					// The overall running* map can include local. But the local map can't include non-local.
					if((!local) && tag.wasLocal) continue;
					PeerNode source = tag.GetSource(); // Can be null in various cases
					CountedRequests counter = counterMap.JGet(source);
					if(counter == null) {
						counter = new CountedRequests();
						counterMap.JPut(source, counter);
					}
					int @out = tag.ExpectedTransfersOut(ignoreLocalVsRemote, transfersPerInsert, true);
					int @in = tag.ExpectedTransfersIn(ignoreLocalVsRemote, transfersPerInsert, true);
					counter.total++;
					counter.expectedTransfersIn += @in;
					counter.expectedTransfersOut += @out;
				}
			}
		}
	}
	
	public partial class WaitingForSlots {
	internal RequestTracker outer;
	internal WaitingForSlots(RequestTracker outer) { this.outer = outer; }

		internal int local;
		internal int remote;
	}
	
	/**
	 * @return [0] is the number of local requests waiting for slots, [1] is the
	 * number of remote requests waiting for slots.
	 */
	public virtual WaitingForSlots CountRequestsWaitingForSlots() {
		WaitingForSlots slots = new WaitingForSlots(this);
		CountRequestsWaitingForSlots(runningSSKGetUIDsRT, slots);
		CountRequestsWaitingForSlots(runningCHKGetUIDsRT, slots);
		CountRequestsWaitingForSlots(runningSSKPutUIDsRT, slots);
		CountRequestsWaitingForSlots(runningCHKPutUIDsRT, slots);
		CountRequestsWaitingForSlots(runningSSKOfferReplyUIDsRT, slots);
		CountRequestsWaitingForSlots(runningCHKOfferReplyUIDsRT, slots);
		CountRequestsWaitingForSlots(runningSSKGetUIDsBulk, slots);
		CountRequestsWaitingForSlots(runningCHKGetUIDsBulk, slots);
		CountRequestsWaitingForSlots(runningSSKPutUIDsBulk, slots);
		CountRequestsWaitingForSlots(runningCHKPutUIDsBulk, slots);
		return slots;
	}
	
	private void CountRequestsWaitingForSlots<W1>(IDictionary<long, W1> runningUIDs, WaitingForSlots slots) where W1 : UIDTag {
		// FIXME use a counter, but that means make sure it always removes it when something bad happens.
		
		lock (runningUIDs) {
			foreach (UIDTag tag in runningUIDs.Values) {
				if(!tag.IsWaitingForSlot()) continue;
				if(tag.IsLocal())
					slots.local++;
				else
					slots.remote++;
			}
		}
	}

	internal virtual void ReassignTagToSelf(UIDTag tag) {
		// The tag remains remote, but we flag it as adopted.
		tag.ReassignToSelf();
	}

	private UidMapView GetTracker(bool local, bool ssk,
			bool insert, bool offer, bool realTimeFlag) {
		if(offer)
			return UidMapView.Of(GetOfferTracker(ssk, realTimeFlag));
		else if(insert)
			return UidMapView.Of(GetInsertTracker(ssk, local, realTimeFlag));
		else
			return UidMapView.Of(GetRequestTracker(ssk, local, realTimeFlag));
	}


	private IDictionary<long, RequestTag> GetRequestTracker(bool ssk, bool local, bool realTimeFlag) {
		if(realTimeFlag) {
			if(ssk) {
				return local ? runningLocalSSKGetUIDsRT : runningSSKGetUIDsRT;
			} else {
				return local ? runningLocalCHKGetUIDsRT : runningCHKGetUIDsRT;
			}
		} else {
			if(ssk) {
				return local ? runningLocalSSKGetUIDsBulk : runningSSKGetUIDsBulk;
			} else {
				return local ? runningLocalCHKGetUIDsBulk : runningCHKGetUIDsBulk;
			}
		}
	}

	private IDictionary<long, InsertTag> GetInsertTracker(bool ssk, bool local, bool realTimeFlag) {
		if(realTimeFlag) {
			if(ssk) {
				return local ? runningLocalSSKPutUIDsRT : runningSSKPutUIDsRT;
			} else {
				return local ? runningLocalCHKPutUIDsRT : runningCHKPutUIDsRT;
			}
		} else {
			if(ssk) {
				return local ? runningLocalSSKPutUIDsBulk : runningSSKPutUIDsBulk;
			} else {
				return local ? runningLocalCHKPutUIDsBulk : runningCHKPutUIDsBulk;
			}
		}
	}

	private IDictionary<long, OfferReplyTag> GetOfferTracker(bool ssk, bool realTimeFlag) {
		if(realTimeFlag)
			return ssk ? runningSSKOfferReplyUIDsRT : runningCHKOfferReplyUIDsRT;
		else
			return ssk ? runningSSKOfferReplyUIDsBulk : runningCHKOfferReplyUIDsBulk;
	}

	// Must include bulk inserts so fairly long.
	// 21 minutes is enough for a fatal timeout.
	internal static readonly long TIMEOUT = ((long)(21) * 60000);

	internal virtual void StartDeadUIDChecker() {
		ticker.QueueTimedJob(deadUIDChecker, TIMEOUT);
	}

	private IRunnable deadUIDChecker;
	

	public virtual void OnRestartOrDisconnect(PeerNode pn) {
		OnRestartOrDisconnect(pn, runningSSKGetUIDsRT);
		OnRestartOrDisconnect(pn, runningCHKGetUIDsRT);
		OnRestartOrDisconnect(pn, runningSSKPutUIDsRT);
		OnRestartOrDisconnect(pn, runningCHKPutUIDsRT);
		OnRestartOrDisconnect(pn, runningSSKOfferReplyUIDsRT);
		OnRestartOrDisconnect(pn, runningCHKOfferReplyUIDsRT);
		OnRestartOrDisconnect(pn, runningSSKGetUIDsBulk);
		OnRestartOrDisconnect(pn, runningCHKGetUIDsBulk);
		OnRestartOrDisconnect(pn, runningSSKPutUIDsBulk);
		OnRestartOrDisconnect(pn, runningCHKPutUIDsBulk);
		OnRestartOrDisconnect(pn, runningSSKOfferReplyUIDsBulk);
		OnRestartOrDisconnect(pn, runningCHKOfferReplyUIDsBulk);
	}

	private void OnRestartOrDisconnect<W1>(PeerNode pn,
			IDictionary<long, W1> uids) where W1 : UIDTag {
		lock (uids) {
			foreach (UIDTag tag in uids.Values) {
				if(tag.IsSource(pn))
					tag.OnRestartOrDisconnectSource();
			}
		}
	}
	
	public virtual int GetNumSSKRequests() {
		int total = 0;
		// running* include all requests, local and remote.
		lock (runningSSKGetUIDsBulk) {
			total += runningSSKGetUIDsBulk.Size();
		}
		lock (runningSSKGetUIDsRT) {
			total += runningSSKGetUIDsRT.Size();
		}
		return total;
	}

	public virtual int GetNumCHKRequests() {
		int total = 0;
		lock (runningCHKGetUIDsBulk) {
			total += runningCHKGetUIDsBulk.Size();
		}
		lock (runningCHKGetUIDsRT) {
			total += runningCHKGetUIDsRT.Size();
		}
		return total;
	}

	public virtual int GetNumSSKInserts() {
		int total = 0;
		lock (runningSSKPutUIDsBulk) {
			total += runningSSKPutUIDsBulk.Size();
		}
		lock (runningSSKPutUIDsRT) {
			total += runningSSKPutUIDsRT.Size();
		}
		return total;
	}

	public virtual int GetNumCHKInserts() {
		int total = 0;
		lock (runningCHKPutUIDsBulk) {
			total += runningCHKPutUIDsBulk.Size();
		}
		lock (runningCHKPutUIDsRT) {
			total += runningCHKPutUIDsRT.Size();
		}
		return total;
	}

	public virtual int GetNumLocalSSKRequests() {
		int total = 0;
		lock (runningSSKGetUIDsBulk) {
			total += runningLocalSSKGetUIDsBulk.Size();
		}
		lock (runningSSKGetUIDsRT) {
			total += runningLocalSSKGetUIDsRT.Size();
		}
		return total;
	}

	public virtual int GetNumLocalCHKRequests() {
		int total = 0;
		lock (runningCHKGetUIDsBulk) {
			total += runningLocalCHKGetUIDsBulk.Size();
		}
		lock (runningCHKGetUIDsRT) {
			total += runningLocalCHKGetUIDsRT.Size();
		}
		return total;
	}

	public virtual int GetNumRemoteCHKRequests() {
		int total = 0;
		lock (runningCHKGetUIDsBulk) {
			total += runningCHKGetUIDsBulk.Size();
			total -= runningLocalCHKGetUIDsBulk.Size();
		}
		lock (runningCHKGetUIDsRT) {
			total += runningCHKGetUIDsRT.Size();
			total -= runningLocalCHKGetUIDsRT.Size();
		}
		return total;
	}

	public virtual int GetNumRemoteSSKRequests() {
		int total = 0;
		lock (runningSSKGetUIDsBulk) {
			total += runningSSKGetUIDsBulk.Size();
			total -= runningLocalSSKGetUIDsBulk.Size();
		}
		lock (runningSSKGetUIDsRT) {
			total += runningSSKGetUIDsRT.Size();
			total -= runningLocalSSKGetUIDsRT.Size();
		}
		return total;
	}

	public virtual int GetNumLocalCHKInserts() {
		int total = 0;
		lock (runningCHKPutUIDsBulk) {
			total += runningLocalCHKPutUIDsBulk.Size();
		}
		lock (runningCHKPutUIDsRT) {
			total += runningLocalCHKPutUIDsRT.Size();
		}
		return total;
	}

	public virtual int GetNumLocalSSKInserts() {
		int total = 0;
		lock (runningSSKPutUIDsBulk) {
			total += runningLocalSSKPutUIDsBulk.Size();
		}
		lock (runningSSKPutUIDsRT) {
			total += runningLocalSSKPutUIDsRT.Size();
		}
		return total;
	}

	public virtual int GetNumRemoteCHKInserts() {
		int total = 0;
		lock (runningCHKPutUIDsBulk) {
			total += runningCHKPutUIDsBulk.Size() - runningLocalCHKPutUIDsBulk.Size();
		}
		lock (runningCHKPutUIDsRT) {
			total += runningCHKPutUIDsRT.Size() - runningLocalCHKPutUIDsRT.Size();
		}
		return total;
	}

	public virtual int GetNumRemoteSSKInserts() {
		int total = 0;
		lock (runningSSKPutUIDsRT) {
			total += runningSSKPutUIDsRT.Size() - runningLocalSSKPutUIDsRT.Size();
		}
		lock (runningSSKPutUIDsBulk) {
			total += runningSSKPutUIDsBulk.Size() - runningLocalSSKPutUIDsBulk.Size();
		}
		return total;
	}

	public virtual int GetNumSSKOfferReplies() {
		int total = 0;
		lock (runningSSKOfferReplyUIDsRT) {
			total += runningSSKOfferReplyUIDsRT.Size();
		}
		lock (runningSSKOfferReplyUIDsBulk) {
			total += runningSSKOfferReplyUIDsBulk.Size();
		}
		return total;
	}

	public virtual int GetNumCHKOfferReplies() {
		int total = 0;
		lock (runningCHKOfferReplyUIDsRT) {
			total += runningCHKOfferReplyUIDsRT.Size();
		}
		lock (runningCHKOfferReplyUIDsBulk) {
			total += runningCHKOfferReplyUIDsBulk.Size();
		}
		return total;
	}

	public virtual int GetNumSSKOfferReplies(bool realTimeFlag) {
		return realTimeFlag ? runningSSKOfferReplyUIDsRT.Size() : runningSSKOfferReplyUIDsBulk.Size();
	}

	public virtual int GetNumCHKOfferReplies(bool realTimeFlag) {
		return realTimeFlag ? runningCHKOfferReplyUIDsRT.Size() : runningCHKOfferReplyUIDsBulk.Size();
	}

	public virtual void AddRunningUIDs(IList<long> list) {
		AddRunningUIDs(runningSSKGetUIDsRT, list);
		AddRunningUIDs(runningCHKGetUIDsRT, list);
		AddRunningUIDs(runningSSKPutUIDsRT, list);
		AddRunningUIDs(runningCHKPutUIDsRT, list);
		AddRunningUIDs(runningSSKOfferReplyUIDsRT, list);
		AddRunningUIDs(runningCHKOfferReplyUIDsRT, list);
		AddRunningUIDs(runningSSKGetUIDsBulk, list);
		AddRunningUIDs(runningCHKGetUIDsBulk, list);
		AddRunningUIDs(runningSSKPutUIDsBulk, list);
		AddRunningUIDs(runningCHKPutUIDsBulk, list);
		AddRunningUIDs(runningSSKOfferReplyUIDsBulk, list);
		AddRunningUIDs(runningCHKOfferReplyUIDsBulk, list);
	}
	
	private void AddRunningUIDs<W1>(IDictionary<long, W1> runningUIDs, IList<long> list) where W1 : UIDTag {
		lock (runningUIDs) {
			list.JAddAll(runningUIDs.Keys);
		}
	}

	public virtual int GetTotalRunningUIDsAlt() {
		return this.runningCHKGetUIDsRT.Size() + this.runningCHKPutUIDsRT.Size() + this.runningSSKGetUIDsRT.Size() +
		this.runningSSKPutUIDsRT.Size() + this.runningSSKOfferReplyUIDsRT.Size() + this.runningCHKOfferReplyUIDsRT.Size() +
		this.runningCHKGetUIDsBulk.Size() + this.runningCHKPutUIDsBulk.Size() + this.runningSSKGetUIDsBulk.Size() +
		this.runningSSKPutUIDsBulk.Size() + this.runningSSKOfferReplyUIDsBulk.Size() + this.runningCHKOfferReplyUIDsBulk.Size();
	}

	private List<long> completedBuffer = new List<long>();

	// Every this many slots, we tell all the PeerMessageQueue's to remove the old Items for the ID's in question.
	// This prevents memory DoS amongst other things.
	internal const int COMPLETED_THRESHOLD = 128;

	/**
	 * A request completed (regardless of success).
	 */
	internal virtual void Completed(long id) {
		long[] list;
		lock (completedBuffer) {
			completedBuffer.JAdd(id);
			if(completedBuffer.Size() < COMPLETED_THRESHOLD) return;
			list = completedBuffer.JToArray<long>();
			completedBuffer.Clear();
		}
		foreach (PeerNode pn in peers.MyPeers()) {
			if(!pn.IsRoutingCompatible()) continue;
			pn.RemoveUIDsFromMessageQueues(list);
		}
	}

	public virtual RequestSender GetTransferringRequestSenderByKey(NodeCHK key, bool realTimeFlag) {
		IDictionary<NodeCHK, RequestSender> transferringRequestSenders =
			realTimeFlag ? transferringRequestSendersRT : transferringRequestSendersBulk;
		lock (transferringRequestSenders) {
			return transferringRequestSenders.JGet(key);
		}
	}
	
	/**
	 * Add a transferring RequestSender to our HashMap.
	 * Should only be called by UIDTag.
	 */
	public virtual void AddTransferringSender(NodeCHK key, RequestSender sender) {
		IDictionary<NodeCHK, RequestSender> transferringRequestSenders =
			sender.realTimeFlag ? transferringRequestSendersRT : transferringRequestSendersBulk;
		lock (transferringRequestSenders) {
			transferringRequestSenders.JPut(key, sender);
		}
	}

	/** Should only be called by RequestTag. */
	internal virtual void AddTransferringRequestHandler(long id) {
		lock (transferringRequestHandlers) {
			transferringRequestHandlers.JAdd(id);
		}
	}

	/** Should only be called by RequestTag. */
	internal virtual void RemoveTransferringRequestHandler(long id) {
		lock (transferringRequestHandlers) {
			transferringRequestHandlers.JRemove(id);
		}
	}

	/**
	 * Remove a sender from the set of currently transferring senders.
	 */
	public virtual void RemoveTransferringSender(NodeCHK key, RequestSender sender) {
		IDictionary<NodeCHK, RequestSender> transferringRequestSenders =
			sender.realTimeFlag ? transferringRequestSendersRT : transferringRequestSendersBulk;
		lock (transferringRequestSenders) {
//			RequestSender rs = (RequestSender) transferringRequestSenders.remove(key);
//			if(rs != sender) {
//				Logger.error(this, "Removed "+rs+" should be "+sender+" for "+key+" in removeTransferringSender");
//			}

			// Since there is no request coalescing, we only remove it if it matches,
			// and don't complain if it doesn't.
			if(transferringRequestSenders.JGet(key) == sender)
				transferringRequestSenders.JRemove(key);
		}
	}

	public virtual int GetNumTransferringRequestSenders() {
		int total = 0;
		lock (transferringRequestSendersRT) {
			total += transferringRequestSendersRT.Size();
		}
		lock (transferringRequestSendersBulk) {
			total += transferringRequestSendersBulk.Size();
		}
		return total;
	}

	public virtual int GetNumTransferringRequestHandlers() {
		lock (transferringRequestHandlers) {
			return transferringRequestHandlers.Size();
		}
	}



	public partial class Runnable_Anon1 : IRunnable {
	internal RequestTracker outer;

		internal Runnable_Anon1(RequestTracker outer) : base() { this.outer = outer; }

		public virtual void Run() {
			try {
				CheckUIDs(outer.runningSSKGetUIDsRT);
				CheckUIDs(outer.runningCHKGetUIDsRT);
				CheckUIDs(outer.runningSSKPutUIDsRT);
				CheckUIDs(outer.runningCHKPutUIDsRT);
				CheckUIDs(outer.runningSSKOfferReplyUIDsRT);
				CheckUIDs(outer.runningCHKOfferReplyUIDsRT);
				CheckUIDs(outer.runningSSKGetUIDsBulk);
				CheckUIDs(outer.runningCHKGetUIDsBulk);
				CheckUIDs(outer.runningSSKPutUIDsBulk);
				CheckUIDs(outer.runningCHKPutUIDsBulk);
				CheckUIDs(outer.runningSSKOfferReplyUIDsBulk);
				CheckUIDs(outer.runningCHKOfferReplyUIDsBulk);
			} finally {
				outer.ticker.QueueTimedJob(this, ((long)(60) * 1000));
			}
		}

		internal virtual void CheckUIDs<W1>(IDictionary<long, W1> map) where W1 : UIDTag {
			long[] uids;
			UIDTag[] tags;
			lock (map) {
				uids = map.Keys.JToArray<long>();
				tags = map.Values.JToArray<UIDTag>();
			}
			long now = Java.CurrentTimeMillis();
			for(int i=0;i<uids.Length;i++) {
				tags[i].MaybeLogStillPresent(now, uids[i]);
			}
		}
	
	}
}
