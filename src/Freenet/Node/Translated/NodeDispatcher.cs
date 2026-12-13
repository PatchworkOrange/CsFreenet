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
using PeerLoadStats = Freenet.Node.NodeStats.PeerLoadStats;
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
 * @author amphibian
 * 
 * Dispatcher for unmatched FNP messages.
 * 
 * What can we get?
 * 
 * SwapRequests
 * 
 * DataRequests
 * 
 * InsertRequests
 * 
 * Probably a few others; those are the important bits.
 * 
 * Requests:
 * - Loop detection only works when the request is actually running. We do
 * NOT remember what UID's we have routed in the past. Hence there is no
 * possibility of an attacker probing for old UID's. Also, even in the rare-ish
 * case where a request forks because an Accepted is delayed, this isn't a
 * big problem: Since we moved on, we're not waiting for it, there will be
 * no timeout/snarl-up beyond what has already happened. 
 * - We should parse the message completely before checking the UID, 
 * overload, and passing it to the handler. Invalid requests should never
 * be accepted. However, because of inserts, we cannot guarantee that we
 * never check the UID before we know the request is fully routable.  
 */
public partial class NodeDispatcher : IDispatcher, IRunnable {

	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(NodeDispatcher));
	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(NodeDispatcher));

	private static readonly bool __staticInit1 = StaticInit1();

	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;

	}

	internal Freenet.Node.Node node;
	internal RequestTracker tracker;
	private NodeStats nodeStats;
	private INodeDispatcherCallback callback;
	internal Freenet.Node.Probe.Probe probe;
	
	private const long STALE_CONTEXT = 20000;
	private const long STALE_CONTEXT_CHECK = 20000;

	internal NodeDispatcher(Freenet.Node.Node node) { this.pingCounter = Anon.Of(new Anon_ByteCounter(), __a => { __a.receivedBytes_ = (x) => {
			node.GetNodeStats().PingCounterReceived(x);
		}; __a.sentBytes_ = (x) => {
			node.GetNodeStats().PingCounterSent(x);
		}; __a.sentPayload_ = (x) => {
			// Ignore
		}; }); this.queueRunner = new PrioRunnable_Anon1(this);
		this.node = node;
		this.tracker = node.GetTracker();
		this.nodeStats = node.GetNodeStats();
		node.GetTicker().QueueTimedJob(this, STALE_CONTEXT_CHECK);
		this.probe = new Freenet.Node.Probe.Probe(node);
	}

	internal IByteCounter pingCounter;
	
	public partial interface INodeDispatcherCallback {
		public void Snoop(Message m, Freenet.Node.Node n);
	}
	
	public virtual bool HandleMessage(Message m) {
		PeerNode source = (PeerNode)m.GetSource();
		if(source == null) {
			// Node has been disconnected and garbage collected already! Ouch.
			return true;
		}
		if(logMINOR) Logger.Minor(this, "Dispatching "+m+" from "+source);
		if(callback != null) {
			try {
				callback.Snoop(m, node);
			} catch (Exception t) {
				Logger.Error(this, "Callback threw "+t, t);
			}
		}
		MessageType spec = m.GetSpec();
		if(spec == DMT.FNPPing) {
			// Send an FNPPong
			Message reply = DMT.CreateFNPPong(m.GetInt(DMT.PING_SEQNO));
			try {
				source.SendAsync(reply, null, pingCounter); // nothing we can do if can't contact source
			} catch (NotConnectedException e) {
				if(logMINOR) Logger.Minor(this, "Lost connection replying to "+m);
			}
			return true;
		} else if(spec == DMT.FNPDetectedIPAddress) {
			Peer p = (Peer) m.GetObject(DMT.EXTERNAL_ADDRESS);
			source.SetRemoteDetectedPeer(p);
			node.GetIpDetector().RedetectAddress();
			return true;
		} else if(spec == DMT.FNPTime) {
			return HandleTime(m, source);
		} else if(spec == DMT.FNPUptime) {
			return HandleUptime(m, source);
		} else if(spec == DMT.FNPVisibility && source is DarknetPeerNode) {
			((DarknetPeerNode)source).HandleVisibility(m);
			return true;
		} else if(spec == DMT.FNPVoid) {
			return true;
		} else if(spec == DMT.FNPDisconnect) {
			HandleDisconnect(m, source);
			return true;
		} else if(spec == DMT.nodeToNodeMessage) {
			node.ReceivedNodeToNodeMessage(m, source);
			return true;
		} else if(spec == DMT.UOMAnnouncement && source.IsRealConnection()) {
			return node.GetNodeUpdater().GetUpdateOverMandatory().HandleAnnounce(m, source);
		} else if(spec == DMT.UOMRequestRevocation && source.IsRealConnection()) {
			return node.GetNodeUpdater().GetUpdateOverMandatory().HandleRequestRevocation(m, source);
		} else if(spec == DMT.UOMSendingRevocation && source.IsRealConnection()) {
			return node.GetNodeUpdater().GetUpdateOverMandatory().HandleSendingRevocation(m, source);
		} else if(spec == DMT.UOMRequestMainJar && node.GetNodeUpdater().IsEnabled() && source.IsRealConnection()) {
			node.GetNodeUpdater().GetUpdateOverMandatory().HandleRequestJar(m, source);
			return true;
		} else if(spec == DMT.UOMSendingMainJar && node.GetNodeUpdater().IsEnabled() && source.IsRealConnection()) {
			return node.GetNodeUpdater().GetUpdateOverMandatory().HandleSendingMain(m, source);
		} else if(spec == DMT.UOMFetchDependency && node.GetNodeUpdater().IsEnabled() && source.IsRealConnection()) {
			node.GetNodeUpdater().GetUpdateOverMandatory().HandleFetchDependency(m, source);
			return true;
		} else if(spec == DMT.FNPOpennetAnnounceRequest) {
			return HandleAnnounceRequest(m, source);
		} else if(spec == DMT.FNPRoutingStatus) {
			if(source is DarknetPeerNode) {
				bool value = m.GetBoolean(DMT.ROUTING_ENABLED);
				if(logMINOR)
					Logger.Minor(this, "The peer ("+source+") asked us to set routing="+value);
				((DarknetPeerNode)source).SetRoutingStatus(value, false);
			}
			// We claim it in any case
			return true;
		} else if(source.IsRealConnection() && spec == DMT.FNPLocChangeNotificationNew) {
			double newLoc = m.GetDouble(DMT.LOCATION);
			ShortBuffer buffer = ((ShortBuffer) m.GetObject(DMT.PEER_LOCATIONS));
			double[] locs = Fields.BytesToDoubles(buffer.GetData());
			
			/**
			 * Do *NOT* remove the sanity check below! 
			 * @see http://archives.freenetproject.org/message/20080718.144240.359e16d3.en.html
			 */
			if((OpennetManager.MAX_PEERS_FOR_SCALING < locs.Length) && (source.IsOpennet())) {
				if(locs.Length > OpennetManager.PANIC_MAX_PEERS) {
					// This can't happen by accident
					Logger.Error(this, "We received "+locs.Length+ " locations from "+source.ToString()+"! That should *NOT* happen! Possible attack!");
					source.ForceDisconnect();
					return true;
				} else {
					// A few extra can happen by accident. Just use the first 20.
					Logger.Normal(this, "Too many locations from "+source.ToString()+" : "+locs.Length+" could be an accident, using the first "+OpennetManager.MAX_PEERS_FOR_SCALING);
					locs = JavaArrays.CopyOf(locs, OpennetManager.MAX_PEERS_FOR_SCALING);
				}
			}
			// We are on darknet and we trust our peers OR we are on opennet
			// and the amount of locations sent to us seems reasonable
			source.UpdateLocation(newLoc, locs);
			
			return true;
		} else if(spec == DMT.FNPPeerLoadStatusByte || spec == DMT.FNPPeerLoadStatusShort || spec == DMT.FNPPeerLoadStatusInt) {
			// Must be handled before doing the routable check!
			// We may not have received the Location yet, etc.
			return HandlePeerLoadStatus(m, source);
		}
		
		if(!source.IsRoutable()) {
			if(logDEBUG) Logger.Debug(this, "Not routable");

			if(spec == DMT.FNPCHKDataRequest) {
				RejectRequest(m, node.GetNodeStats().chkRequestCtr);
			} else if(spec == DMT.FNPSSKDataRequest) {
				RejectRequest(m, node.GetNodeStats().sskRequestCtr);
			} else if(spec == DMT.FNPInsertRequest) {
				RejectRequest(m, node.GetNodeStats().chkInsertCtr);
			} else if(spec == DMT.FNPSSKInsertRequest) {
				RejectRequest(m, node.GetNodeStats().sskInsertCtr);
			} else if(spec == DMT.FNPSSKInsertRequestNew) {
				RejectRequest(m, node.GetNodeStats().sskInsertCtr);
			} else if(spec == DMT.FNPGetOfferedKey) {
				RejectRequest(m, node.GetFailureTable().senderCounter);
			} else {
				return false;
			}
			return true;
		}

		if(spec == DMT.FNPSwapRequest) {
			return node.GetLocationManager().HandleSwapRequest(m, source);
		} else if(spec == DMT.FNPSwapReply) {
			return node.GetLocationManager().HandleSwapReply(m, source);
		} else if(spec == DMT.FNPSwapRejected) {
			return node.GetLocationManager().HandleSwapRejected(m, source);
		} else if(spec == DMT.FNPSwapCommit) {
			return node.GetLocationManager().HandleSwapCommit(m, source);
		} else if(spec == DMT.FNPSwapComplete) {
			return node.GetLocationManager().HandleSwapComplete(m, source);
		} else if(spec == DMT.FNPCHKDataRequest) {
			HandleDataRequest(m, source, false);
			return true;
		} else if(spec == DMT.FNPSSKDataRequest) {
			HandleDataRequest(m, source, true);
			return true;
		} else if(spec == DMT.FNPInsertRequest) {
			HandleInsertRequest(m, source, false);
			return true;
		} else if(spec == DMT.FNPSSKInsertRequest) {
			HandleInsertRequest(m, source, true);
			return true;
		} else if(spec == DMT.FNPSSKInsertRequestNew) {
			HandleInsertRequest(m, source, true);
			return true;
		} else if(spec == DMT.FNPRoutedPing) {
			return HandleRouted(m, source);
		} else if(spec == DMT.FNPRoutedPong) {
			return HandleRoutedReply(m);
		} else if(spec == DMT.FNPRoutedRejected) {
			return HandleRoutedRejected(m);
		} else if(spec == DMT.FNPOfferKey) {
			return HandleOfferKey(m, source);
		} else if(spec == DMT.FNPGetOfferedKey) {
			return HandleGetOfferedKey(m, source);
		} else if(spec == DMT.FNPGetYourFullNoderef && source is DarknetPeerNode) {
			((DarknetPeerNode)source).SendFullNoderef();
			return true;
		} else if(spec == DMT.FNPMyFullNoderef && source is DarknetPeerNode) {
			((DarknetPeerNode)source).HandleFullNoderef(m);
			return true;
		} else if(spec == DMT.ProbeRequest) {
			//Response is handled by callbacks within probe.
			probe.Request(m, source);
			return true;
		}
		return false;
	}

	private void RejectRequest(Message m, IByteCounter ctr) {
		long uid = m.GetLong(DMT.UID);
		Message msg = DMT.CreateFNPRejectedOverload(uid, true);
		try {
			m.GetSource().SendAsync(msg, null, ctr);
		} catch (NotConnectedException e) {
			// Ignore
		}
	}

	private bool HandlePeerLoadStatus(Message m, PeerNode source) {
		PeerLoadStats stat = node.GetNodeStats().ParseLoadStats(source, m);
		source.ReportLoadStatus(stat);
		return true;
	}

	private bool HandleUptime(Message m, PeerNode source) {
		byte uptime = m.GetByte(DMT.UPTIME_PERCENT_48H);
		source.SetUptime(uptime);
		return true;
	}

	private bool HandleOfferKey(Message m, PeerNode source) {
		Key key = (Key) m.GetObject(DMT.KEY);
		byte[] authenticator = ((ShortBuffer) m.GetObject(DMT.OFFER_AUTHENTICATOR)).GetData();
		node.GetFailureTable().OnOffer(key, source, authenticator);
		return true;
	}

	private bool HandleGetOfferedKey(Message m, PeerNode source) {
		Key key = (Key) m.GetObject(DMT.KEY);
		byte[] authenticator = ((ShortBuffer) m.GetObject(DMT.OFFER_AUTHENTICATOR)).GetData();
		long uid = m.GetLong(DMT.UID);
		if(!HMAC.VerifyWithSHA256(node.GetFailureTable().offerAuthenticatorKey, key.GetFullKey(), authenticator)) {
			Logger.Error(this, "Invalid offer request from "+source+" : authenticator did not verify");
			try {
				source.SendAsync(DMT.CreateFNPGetOfferedKeyInvalid(uid, DMT.GET_OFFERED_KEY_REJECTED_BAD_AUTHENTICATOR), null, node.GetFailureTable().senderCounter);
			} catch (NotConnectedException e) {
				// Too bad.
			}
			return true;
		}
		if(logMINOR) Logger.Minor(this, "Valid GetOfferedKey for "+key+" from "+source);
		
		// Do we want it? We can RejectOverload if we don't have the bandwidth...
		bool isSSK = key is NodeSSK;
        bool realTimeFlag = DMT.GetRealTimeFlag(m);
		OfferReplyTag tag = new OfferReplyTag(isSSK, source, realTimeFlag, uid, node);
		
		if(!tracker.LockUID(uid, isSSK, false, true, false, realTimeFlag, tag)) {
			if(logMINOR) Logger.Minor(this, "Could not lock ID "+uid+" -> rejecting (already running)");
			Message rejected = DMT.CreateFNPRejectedLoop(uid);
			try {
				source.SendAsync(rejected, null, node.GetFailureTable().senderCounter);
			} catch (NotConnectedException e) {
				Logger.Normal(this, "Rejecting request from "+source.GetPeer()+": "+e);
			}
			return true;
		} else {
			if(logMINOR) Logger.Minor(this, "Locked "+uid);
		}
		bool needPubKey;
		try {
		needPubKey = m.GetBoolean(DMT.NEED_PUB_KEY);
		RejectReason reject = 
			nodeStats.ShouldRejectRequest(true, false, isSSK, false, true, source, false, false, realTimeFlag, tag);
		if(reject != null) {
			Logger.Normal(this, "Rejecting FNPGetOfferedKey from "+source+" for "+key+" : "+reject);
			Message rejected = DMT.CreateFNPRejectedOverload(uid, true);
			if(reject.soft)
				rejected.AddSubMessage(DMT.CreateFNPRejectIsSoft());
			try {
				source.SendAsync(rejected, null, node.GetFailureTable().senderCounter);
			} catch (NotConnectedException e) {
				Logger.Normal(this, "Rejecting (overload) data request from "+source.GetPeer()+": "+e);
			}
			tag.UnlockHandler(reject.soft);
			return true;
		}
		
		} catch (Exception e) when (e is Exception || e is Exception) {
			tag.UnlockHandler();
			throw e;
		} // Otherwise, sendOfferedKey is responsible for unlocking.
		
		// Accept it.
		
		try {
			node.GetFailureTable().SendOfferedKey(key, isSSK, needPubKey, uid, source, tag,realTimeFlag);
		} catch (NotConnectedException e) {
			// Too bad.
		}
		return true;
	}

	private void HandleDisconnect(Message m, PeerNode source) {
		// Wait for 1 second to ensure that the ack gets sent first.
		node.GetTicker().QueueTimedJob(new Runnable(() => {
				FinishDisconnect(m, source);
			}), 1000);
	}
	
	private void FinishDisconnect(Message m, PeerNode source) {
		source.Disconnected(true, true);
		// If true, remove from active routing table, likely to be down for a while.
		// Otherwise just dump all current connection state and keep trying to connect.
		bool remove = m.GetBoolean(DMT.REMOVE);
		if(remove) {
			node.GetPeers().DisconnectAndRemove(source, false, false, false);
			if(source is DarknetPeerNode)
				// FIXME remove, dirty logs.
				// FIXME add a useralert?
				Console.WriteLine("Disconnecting permanently from your friend \""+((DarknetPeerNode)source).GetName()+"\" because they asked us to remove them.");
		}
		// If true, purge all references to this node. Otherwise, we can keep the node
		// around in secondary tables etc in order to more easily reconnect later. 
		// (Mostly used on opennet)
		bool purge = m.GetBoolean(DMT.PURGE);
		if(purge) {
			OpennetManager om = node.GetOpennet();
			if(om != null && source is OpennetPeerNode)
				om.PurgeOldOpennetPeer((OpennetPeerNode)source);
		}
		// Process parting message
		int type = m.GetInt(DMT.NODE_TO_NODE_MESSAGE_TYPE);
		ShortBuffer messageData = (ShortBuffer) m.GetObject(DMT.NODE_TO_NODE_MESSAGE_DATA);
		if(messageData.GetLength() == 0) return;
		node.ReceivedNodeToNodeMessage(source, type, messageData, true);
	}

	private bool HandleTime(Message m, PeerNode source) {
		long delta = m.GetLong(DMT.TIME) - Java.CurrentTimeMillis();
		source.SetTimeDelta(delta);
		return true;
	}

	// We need to check the datastore before deciding whether to accept a request.
	// This can block - in bad cases, for a long time.
	// So we need to run it on a separate thread.
	
	private readonly IPrioRunnable queueRunner;
	
	private readonly ArrayBlockingQueue<Message> requestQueue = new ArrayBlockingQueue<Message>(100);
	
	private void HandleDataRequest(Message m, PeerNode source, bool isSSK) {
		// FIXME check probablyInStore and if not, we can handle it inline.
		// This and DatastoreChecker require that method be implemented...
		// For now just handle everything on the thread...
		if(!requestQueue.Offer(m)) {
			RejectRequest(m, isSSK ? node.GetNodeStats().sskRequestCtr : node.GetNodeStats().chkRequestCtr);
		}
	}
	
	/**
	 * Handle an incoming FNPDataRequest. We should parse it and determine 
	 * whether it is valid before we accept it.
	 */
	private void InnerHandleDataRequest(Message m, PeerNode source, bool isSSK) {
		if(!source.IsConnected()) {
			if(logMINOR) Logger.Minor(this, "Handling request off thread, source disconnected: "+source+" for "+m);
			return;
		}
		if(!source.IsRoutable()) {
			if(logMINOR) Logger.Minor(this, "Handling request off thread, source no longer routable: "+source+" for "+m);
			RejectRequest(m, isSSK ? node.GetNodeStats().sskRequestCtr : node.GetNodeStats().chkRequestCtr);
			return;
		}
		long id = m.GetLong(DMT.UID);
		IByteCounter ctr = isSSK ? node.GetNodeStats().sskRequestCtr : node.GetNodeStats().chkRequestCtr;
        short htl = m.GetShort(DMT.HTL);
		if(htl <= 0) htl = 1;
        Key key = (Key) m.GetObject(DMT.FREENET_ROUTING_KEY);
        bool realTimeFlag = DMT.GetRealTimeFlag(m);
        RequestTag tag = new RequestTag(isSSK, RequestTag.START.REMOTE, source, realTimeFlag, id, node);
		if(!tracker.LockUID(id, isSSK, false, false, false, realTimeFlag, tag)) {
			if(logMINOR) Logger.Minor(this, "Could not lock ID "+id+" -> rejecting (already running)");
			Message rejected = DMT.CreateFNPRejectedLoop(id);
			try {
				source.SendAsync(rejected, null, ctr);
			} catch (NotConnectedException e) {
				Logger.Normal(this, "Rejecting request from "+source.GetPeer()+": "+e);
			}
			node.GetFailureTable().OnFinalFailure(key, null, htl, htl, -1, -1, source);
			return;
		} else {
			if(logMINOR) Logger.Minor(this, "Locked "+id);
		}
		
		// There are at least 2 threads that call this function.
		// DO NOT reuse the meta object, unless on a per-thread basis.
		// Object allocation is pretty cheap in modern Java anyway...
		// If we do reuse it, call reset().
		BlockMetadata meta = new BlockMetadata();
		IKeyBlock block = node.Fetch(key, false, false, false, false, meta);
		if(block != null)
			tag.SetNotRoutedOnwards();
		
		RejectReason rejectReason = nodeStats.ShouldRejectRequest(!isSSK, false, isSSK, false, false, source, block != null, false, realTimeFlag, tag);
		if(rejectReason != null) {
			// can accept 1 CHK request every so often, but not with SSKs because they aren't throttled so won't sort out bwlimitDelayTime, which was the whole reason for accepting them when overloaded...
			Logger.Normal(this, "Rejecting "+(isSSK ? "SSK" : "CHK")+" request from "+source.GetPeer()+" preemptively because "+rejectReason);
			Message rejected = DMT.CreateFNPRejectedOverload(id, true, true, realTimeFlag);
			if(rejectReason.soft)
				rejected.AddSubMessage(DMT.CreateFNPRejectIsSoft());
			try {
				source.SendAsync(rejected, null, ctr);
			} catch (NotConnectedException e) {
				Logger.Normal(this, "Rejecting (overload) data request from "+source.GetPeer()+": "+e);
			}
			tag.SetRejected();
			tag.UnlockHandler(rejectReason.soft);
			// Do not tell failure table.
			// Otherwise an attacker can flood us with requests very cheaply and purge our
			// failure table even though we didn't accept any of them.
			return;
		}
		nodeStats.ReportIncomingRequestLocation(key.ToNormalizedDouble());
		//if(!node.lockUID(id)) return false;
		bool needsPubKey = false;
		if(key is NodeSSK)
			needsPubKey = m.GetBoolean(DMT.NEED_PUB_KEY);
		RequestHandler rh = new RequestHandler(source, id, node, htl, key, tag, block, realTimeFlag, needsPubKey);
		rh.ReceivedBytes(m.ReceivedByteCount());
		node.GetExecutor().Execute(rh, "RequestHandler for UID "+id+" on "+node.GetDarknetPortNumber());
	}

	/**
	 * Handle an incoming insert. We should parse it and determine whether it
	 * is valid before we accept it. However in the case of inserts it *IS* 
	 * possible for the request sender to cause it to fail later during the 
	 * receive of the data or the DataInsert.
	 * @param m The incoming message.
	 * @param source The node that sent the message.
	 * @param isSSK True if it is an SSK insert, false if it is a CHK insert.
	 */
	private void HandleInsertRequest(Message m, PeerNode source, bool isSSK) {
		IByteCounter ctr = isSSK ? node.GetNodeStats().sskInsertCtr : node.GetNodeStats().chkInsertCtr;
		long id = m.GetLong(DMT.UID);
        bool realTimeFlag = DMT.GetRealTimeFlag(m);
		InsertTag tag = new InsertTag(isSSK, InsertTag.START.REMOTE, source, realTimeFlag, id, node);
		if(!tracker.LockUID(id, isSSK, true, false, false, realTimeFlag, tag)) {
			if(logMINOR) Logger.Minor(this, "Could not lock ID "+id+" -> rejecting (already running)");
			Message rejected = DMT.CreateFNPRejectedLoop(id);
			try {
				source.SendAsync(rejected, null, ctr);
			} catch (NotConnectedException e) {
				Logger.Normal(this, "Rejecting insert request from "+source.GetPeer()+": "+e);
			}
			return;
		}
		bool preferInsert = Node.PREFER_INSERT_DEFAULT;
		bool ignoreLowBackoff = Node.IGNORE_LOW_BACKOFF_DEFAULT;
		bool forkOnCacheable = Node.FORK_ON_CACHEABLE_DEFAULT;
		Message forkControl = m.GetSubMessage(DMT.FNPSubInsertForkControl);
		if(forkControl != null)
			forkOnCacheable = forkControl.GetBoolean(DMT.ENABLE_INSERT_FORK_WHEN_CACHEABLE);
		Message lowBackoff = m.GetSubMessage(DMT.FNPSubInsertIgnoreLowBackoff);
		if(lowBackoff != null)
			ignoreLowBackoff = lowBackoff.GetBoolean(DMT.IGNORE_LOW_BACKOFF);
		Message preference = m.GetSubMessage(DMT.FNPSubInsertPreferInsert);
		if(preference != null)
			preferInsert = preference.GetBoolean(DMT.PREFER_INSERT);
		// SSKs don't fix bwlimitDelayTime so shouldn't be accepted when overloaded.
		RejectReason rejectReason = nodeStats.ShouldRejectRequest(!isSSK, true, isSSK, false, false, source, false, preferInsert, realTimeFlag, tag);
		if(rejectReason != null) {
			Logger.Normal(this, "Rejecting insert from "+source.GetPeer()+" preemptively because "+rejectReason);
			Message rejected = DMT.CreateFNPRejectedOverload(id, true, true, realTimeFlag);
			if(rejectReason.soft)
				rejected.AddSubMessage(DMT.CreateFNPRejectIsSoft());
			try {
				source.SendAsync(rejected, null, ctr);
			} catch (NotConnectedException e) {
				Logger.Normal(this, "Rejecting (overload) insert request from "+source.GetPeer()+": "+e);
			}
			tag.UnlockHandler(rejectReason.soft);
			return;
		}
		long now = Java.CurrentTimeMillis();
		if(m.GetSpec().JEquals(DMT.FNPSSKInsertRequest)) {
			NodeSSK key = (NodeSSK) m.GetObject(DMT.FREENET_ROUTING_KEY);
	        byte[] data = ((ShortBuffer) m.GetObject(DMT.DATA)).GetData();
	        byte[] headers = ((ShortBuffer) m.GetObject(DMT.BLOCK_HEADERS)).GetData();
	        short htl = m.GetShort(DMT.HTL);
			if(htl <= 0) htl = 1;
			SSKInsertHandler rh = new SSKInsertHandler(key, data, headers, htl, source, id, node, now, tag, node.CanWriteDatastoreInsert(htl), forkOnCacheable, preferInsert, ignoreLowBackoff, realTimeFlag);
	        rh.ReceivedBytes(m.ReceivedByteCount());
			node.GetExecutor().Execute(rh, "SSKInsertHandler for "+id+" on "+node.GetDarknetPortNumber());
		} else if(m.GetSpec().JEquals(DMT.FNPSSKInsertRequestNew)) {
			NodeSSK key = (NodeSSK) m.GetObject(DMT.FREENET_ROUTING_KEY);
			short htl = m.GetShort(DMT.HTL);
			if(htl <= 0) htl = 1;
			SSKInsertHandler rh = new SSKInsertHandler(key, null, null, htl, source, id, node, now, tag, node.CanWriteDatastoreInsert(htl), forkOnCacheable, preferInsert, ignoreLowBackoff, realTimeFlag);
	        rh.ReceivedBytes(m.ReceivedByteCount());
			node.GetExecutor().Execute(rh, "SSKInsertHandler for "+id+" on "+node.GetDarknetPortNumber());
		} else {
	        NodeCHK key = (NodeCHK) m.GetObject(DMT.FREENET_ROUTING_KEY);
	        short htl = m.GetShort(DMT.HTL);
			if(htl <= 0) htl = 1;
			CHKInsertHandler rh = new CHKInsertHandler(key, htl, source, id, node, now, tag, forkOnCacheable, preferInsert, ignoreLowBackoff, realTimeFlag);
	        rh.ReceivedBytes(m.ReceivedByteCount());
			node.GetExecutor().Execute(rh, "CHKInsertHandler for "+id+" on "+node.GetDarknetPortNumber());
		}
		if(logMINOR) Logger.Minor(this, "Started InsertHandler for "+id);
	}
	
	private bool HandleAnnounceRequest(Message m, PeerNode source) {
		long uid = m.GetLong(DMT.UID);
		double target = m.GetDouble(DMT.TARGET_LOCATION); // FIXME validate
		short htl = (short) Math.Min(m.GetShort(DMT.HTL), node.MaxHTL());
		long xferUID = m.GetLong(DMT.TRANSFER_UID);
		int noderefLength = m.GetInt(DMT.NODEREF_LENGTH);
		int paddedLength = m.GetInt(DMT.PADDED_LENGTH);

		// Only accept a valid message. See comments at top of NodeDispatcher, but it's a good idea anyway.
		if(target < 0.0 || target >= 1.0 || htl <= 0 || 
				paddedLength < 0 || paddedLength > OpennetManager.MAX_OPENNET_NODEREF_LENGTH ||
				noderefLength > paddedLength) {
			Message msg = DMT.CreateFNPRejectedOverload(uid, true);
			try {
				source.SendAsync(msg, null, node.GetNodeStats().announceByteCounter);
			} catch (NotConnectedException e) {
				// OK
			}
			if(logMINOR) Logger.Minor(this, "Got bogus announcement message from "+source);
			return true;
		}
		
		OpennetManager om = node.GetOpennet();
		if(om == null || !source.CanAcceptAnnouncements()) {
			if(om != null && source is SeedClientPeerNode)
				om.GetSeedTracker().RejectedAnnounce((SeedClientPeerNode)source);
			Message msg = DMT.CreateFNPOpennetDisabled(uid);
			try {
				source.SendAsync(msg, null, node.GetNodeStats().announceByteCounter);
			} catch (NotConnectedException e) {
				// OK
			}
			if(logMINOR) Logger.Minor(this, "Rejected announcement (opennet or announcement disabled) from "+source);
			return true;
		}
		bool success = false;
		try {
			// UIDs for announcements are separate from those for requests.
			// So we don't need to, and should not, ask Node.
			NodeStats.AnnouncementDecision shouldAcceptAnnouncement = node.GetNodeStats().ShouldAcceptAnnouncement(uid);
			if (!(NodeStats.AnnouncementDecision.ACCEPT == shouldAcceptAnnouncement)) {
				if (om != null && source is SeedClientPeerNode)
					om.GetSeedTracker().RejectedAnnounce((SeedClientPeerNode)source);
				Message msg = null;
				if (NodeStats.AnnouncementDecision.OVERLOAD == shouldAcceptAnnouncement) {
					msg = DMT.CreateFNPRejectedOverload(uid, true);
					if (logMINOR)
						Logger.Minor(this,
							     "Rejected announcement (overall overload) from "
							     + source);
				} else if (NodeStats.AnnouncementDecision.LOOP == shouldAcceptAnnouncement) {
					msg = DMT.CreateFNPRejectedLoop(uid);
					if (logMINOR)
						Logger.Minor(this,
							     "Rejected announcement (loop) from "+
							     source);
				} else {
					throw new Exception("This shouldn't happen. Please report");
				}

				try {
					source.SendAsync(msg, null, node.GetNodeStats().announceByteCounter);
				} catch (NotConnectedException e) {
					// OK
				}
				return true;
			}
			if(!source.ShouldAcceptAnnounce(uid)) {
				if(om != null && source is SeedClientPeerNode)
					om.GetSeedTracker().RejectedAnnounce((SeedClientPeerNode)source);
				node.GetNodeStats().EndAnnouncement(uid);
				Message msg = DMT.CreateFNPRejectedOverload(uid, true);
				try {
					source.SendAsync(msg, null, node.GetNodeStats().announceByteCounter);
				} catch (NotConnectedException e) {
					// OK
				}
				if(logMINOR) Logger.Minor(this, "Rejected announcement (peer limit) from "+source);
				return true;
			}
			if(om != null && source is SeedClientPeerNode) {
				if(!om.GetSeedTracker().AcceptAnnounce((SeedClientPeerNode)source, node.GetFastWeakRandom())) {
					node.GetNodeStats().EndAnnouncement(uid);
					Message msg = DMT.CreateFNPRejectedOverload(uid, true);
					try {
						source.SendAsync(msg, null, node.GetNodeStats().announceByteCounter);
					} catch (NotConnectedException e) {
						// OK
					}
					if(logMINOR) Logger.Minor(this, "Rejected announcement (seednode limit) from "+source);
					return true;
				}
			}
			if(source is SeedClientPeerNode) {
				short maxHTL = node.MaxHTL();
				if(htl < maxHTL-1) {
					Logger.Error(this, "Announcement from seed client not at max HTL: "+htl+" for "+source);
					htl = maxHTL;
				}
			}
			IAnnouncementCallback cb = null;
			if(logMINOR) {
				string origin = source.ToString()+" (htl "+htl+")";
				// Log the progress of the announcement.
				// This is similar to Announcer's logging.
				cb = new AnnouncementCallback_Anon1(this, origin);
			}
			AnnounceSender sender = new AnnounceSender(target, htl, uid, source, om, node, xferUID, noderefLength, paddedLength, cb);
			node.GetExecutor().Execute(sender, "Announcement sender for "+uid);
			success = true;
			if(logMINOR) Logger.Minor(this, "Accepted announcement from "+source);
			return true;
		} finally {
			if(!success)
				source.CompletedAnnounce(uid);
		}
	}

	Dictionary<long, RoutedContext> routedContexts = new Dictionary<long, RoutedContext>();

	public partial class RoutedContext {
		internal long createdTime;
		internal long accessTime;
		internal PeerNode source;
		internal HashSet<PeerNode> routedTo;
		internal Message msg;
		internal short lastHtl;
		internal byte[] identity;

		internal RoutedContext(Message msg, PeerNode source, byte[] identity) {
			createdTime = accessTime = Java.CurrentTimeMillis();
			this.source = source;
			routedTo = new HashSet<PeerNode>();
			this.msg = msg;
			lastHtl = msg.GetShort(DMT.HTL);
			this.identity = identity;
		}

		internal virtual void AddSent(PeerNode n) {
			routedTo.JAdd(n);
		}
	}
	
	/**
	 * Cleanup any old/stale routing contexts and reschedule execution.
	 */
	public virtual void Run() {
		long now=Java.CurrentTimeMillis();
		lock (routedContexts) {
			IRemovableIterator<RoutedContext> i = routedContexts.ValuesIterator();
			while (i.HasNext()) {
				RoutedContext rc = i.Next();
				if (now-rc.createdTime > STALE_CONTEXT) {
					i.Remove();
				}
			}
		}
		node.GetTicker().QueueTimedJob(this, STALE_CONTEXT_CHECK);
	}

	/**
	 * Handle an FNPRoutedRejected message.
	 */
	private bool HandleRoutedRejected(Message m) {
		if(!node.EnableRoutedPing()) return true;
		long id = m.GetLong(DMT.UID);
		RoutedContext rc = routedContexts.JGet(id);
		if(rc == null) {
			// Gah
			Logger.Error(this, "Unrecognized FNPRoutedRejected");
			return false; // locally originated??
		}
		short htl = rc.lastHtl;
		if(rc.source != null)
			htl = rc.source.DecrementHTL(htl);
		short ohtl = m.GetShort(DMT.HTL);
		if(ohtl < htl) htl = ohtl;
		if(htl == 0) {
			// Equivalent to DNF.
			// Relay.
			if(rc.source != null) {
				try {
					rc.source.SendAsync(DMT.CreateFNPRoutedRejected(id, (short)0), null, nodeStats.routedMessageCtr);
				} catch (NotConnectedException e) {
					// Ouch.
					Logger.Error(this, "Unable to relay probe DNF: peer disconnected: "+rc.source);
				}
			}
		} else {
			// Try routing to the next node
			Forward(rc.msg, id, rc.source, htl, rc.msg.GetDouble(DMT.TARGET_LOCATION), rc, rc.identity);
		}
		return true;
	}

	/**
	 * Handle a routed-to-a-specific-node message.
	 * @param m
	 * @return False if we want the message put back on the queue.
	 */
	internal virtual bool HandleRouted(Message m, PeerNode source) {
		if(!node.EnableRoutedPing()) return true;
		if(logMINOR) Logger.Minor(this, "handleRouted("+m+ ')');

		long id = m.GetLong(DMT.UID);
		short htl = m.GetShort(DMT.HTL);
		byte[] identity = ((ShortBuffer) m.GetObject(DMT.NODE_IDENTITY)).GetData();
		if(source != null) htl = source.DecrementHTL(htl);
		RoutedContext ctx;
		ctx = routedContexts.JGet(id);
		if(ctx != null) {
			try {
				source.SendAsync(DMT.CreateFNPRoutedRejected(id, htl), null, nodeStats.routedMessageCtr);
			} catch (NotConnectedException e) {
				if(logMINOR) Logger.Minor(this, "Lost connection rejecting "+m);
			}
			return true;
		}
		ctx = new RoutedContext(m, source, identity);
		lock (routedContexts) {
			routedContexts.JPut(id, ctx);
		}
		// source == null => originated locally, keep full htl
		double target = m.GetDouble(DMT.TARGET_LOCATION);
		if(logMINOR) Logger.Minor(this, "id "+id+" from "+source+" htl "+htl+" target "+target);
		if(Math.Abs(node.GetLocationManager().GetLocation() - target) <= double.Epsilon) {
			if(logMINOR) Logger.Minor(this, "Dispatching "+m.GetSpec()+" on "+node.GetDarknetPortNumber());
			// Handle locally
			// Message type specific processing
			DispatchRoutedMessage(m, source, id);
			return true;
		} else if(htl == 0) {
			Message reject = DMT.CreateFNPRoutedRejected(id, (short)0);
			if(source != null) try {
				source.SendAsync(reject, null, nodeStats.routedMessageCtr);
			} catch (NotConnectedException e) {
				if(logMINOR) Logger.Minor(this, "Lost connection rejecting "+m);
			}
			return true;
		} else {
			return Forward(m, id, source, htl, target, ctx, identity);
		}
	}

	internal virtual bool HandleRoutedReply(Message m) {
		if(!node.EnableRoutedPing()) return true;
		long id = m.GetLong(DMT.UID);
		if(logMINOR) Logger.Minor(this, "Got reply: "+m);
		RoutedContext ctx = routedContexts.JGet(id);
		if(ctx == null) {
			Logger.Error(this, "Unrecognized routed reply: "+m);
			return false;
		}
		PeerNode pn = ctx.source;
		if(pn == null) return false;
		try {
			pn.SendAsync(m.CloneAndDropSubMessages(), null, nodeStats.routedMessageCtr);
		} catch (NotConnectedException e) {
			if(logMINOR) Logger.Minor(this, "Lost connection forwarding "+m+" to "+pn);
		}
		return true;
	}

	private bool Forward(Message m, long id, PeerNode pn, short htl, double target, RoutedContext ctx, byte[] targetIdentity) {
		if(logMINOR) Logger.Minor(this, "Should forward");
		// Forward
		m = PreForward(m, htl);
		while(true) {
			PeerNode next = node.GetPeers().GetByPubKeyHash(targetIdentity);
			if(next != null && !next.IsConnected()) {
				Logger.Error(this, "Found target but disconnected!: "+next);
				next = null;
			}
			if(next == null)
			next = node.GetPeers().CloserPeer(pn, ctx.routedTo, target, true, node.IsAdvancedModeEnabled(), -1, null,
				        null, htl, 0, pn == null, false, false);
			if(logMINOR) Logger.Minor(this, "Next: "+next+" message: "+m);
			if(next != null) {
				// next is connected, or at least has been => next.getPeer() CANNOT be null.
				if(logMINOR) Logger.Minor(this, "Forwarding "+m.GetSpec()+" to "+next.GetPeer().GetPort());
				ctx.AddSent(next);
				try {
					next.SendAsync(m, null, nodeStats.routedMessageCtr);
				} catch (NotConnectedException e) {
					continue;
				}
			} else {
				if(logMINOR) Logger.Minor(this, "Reached dead end for "+m.GetSpec()+" on "+node.GetDarknetPortNumber());
				// Reached a dead end...
				Message reject = DMT.CreateFNPRoutedRejected(id, htl);
				if(pn != null) try {
					pn.SendAsync(reject, null, nodeStats.routedMessageCtr);
				} catch (NotConnectedException e) {
					Logger.Error(this, "Cannot send reject message back to source "+pn);
					return true;
				}
			}
			return true;
		}
	}

	/**
	 * Prepare a routed-to-node message for forwarding.
	 */
	private Message PreForward(Message m, short newHTL) {
		m = m.CloneAndDropSubMessages();
		m.JSet(DMT.HTL, newHTL); // update htl
		if(m.GetSpec() == DMT.FNPRoutedPing) {
			int x = m.GetInt(DMT.COUNTER);
			x++;
			m.JSet(DMT.COUNTER, x);
		}
		return m;
	}

	/**
	 * Deal with a routed-to-node message that landed on this node.
	 * This is where message-type-specific code executes. 
	 * @param m
	 * @return
	 */
	private bool DispatchRoutedMessage(Message m, PeerNode src, long id) {
		if(m.GetSpec() == DMT.FNPRoutedPing) {
			if(logMINOR) Logger.Minor(this, "RoutedPing reached other side! ("+id+")");
			int x = m.GetInt(DMT.COUNTER);
			Message reply = DMT.CreateFNPRoutedPong(id, x);
			if(logMINOR) Logger.Minor(this, "Replying - counter = "+x+" for "+id);
			try {
				src.SendAsync(reply, null, nodeStats.routedMessageCtr);
			} catch (NotConnectedException e) {
				if(logMINOR) Logger.Minor(this, "Lost connection replying to "+m+" in dispatchRoutedMessage");
			}
			return true;
		}
		return false;
	}

	internal virtual void Start(NodeStats stats) {
		this.nodeStats = stats;
		node.GetExecutor().Execute(queueRunner);
	}

	public static string PeersUIDsToString(long[] peerUIDs, double[] peerLocs) {
		StringBuilder sb = new StringBuilder(peerUIDs.Length*23+peerLocs.Length*26);
		int min=Math.Min(peerUIDs.Length, peerLocs.Length);
		for(int i=0;i<min;i++) {
			double loc = peerLocs[i];
			long uid = peerUIDs[i];
			sb.Append(loc);
			sb.Append('=');
			sb.Append(uid);
			if(i != min-1)
				sb.Append('|');
		}
		if(peerUIDs.Length > min) {
			for(int i=min;i<peerUIDs.Length;i++) {
				sb.Append("|U:");
				sb.Append(peerUIDs[i]);
			}
		} else if(peerLocs.Length > min) {
			for(int i=min;i<peerLocs.Length;i++) {
				sb.Append("|L:");
				sb.Append(peerLocs[i]);
			}
		}
		return sb.ToString();
	}
	
	public virtual void SetHook(INodeDispatcherCallback cb) {
		this.callback = cb;
	}

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}

	public partial class PrioRunnable_Anon1 : IPrioRunnable {
	internal NodeDispatcher outer;

		internal PrioRunnable_Anon1(NodeDispatcher outer) { this.outer = outer; }


		public virtual void Run() {
			while(true) {
				try {
					Message msg = outer.requestQueue.Take();
					bool isSSK = msg.GetSpec() == DMT.FNPSSKDataRequest;
					outer.InnerHandleDataRequest(msg, (PeerNode)msg.GetSource(), isSSK);
				} catch (ThreadInterruptedException e) {
					// Ignore
				}
			}
		}

		public virtual int GetPriority() {
			// Slightly less than the actual requests themselves because accepting requests increases load.
			return NativeThread.HIGH_PRIORITY-1;
		}
		
	
	}

	public partial class AnnouncementCallback_Anon1 : IAnnouncementCallback {
	internal NodeDispatcher outer;

		internal string origin;
		internal AnnouncementCallback_Anon1(NodeDispatcher outer, string origin) { this.outer = outer; this.origin = origin; }

					internal int totalAdded;
					internal int totalNotWanted;
					internal bool acceptedSomewhere;
					[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void AcceptedSomewhere() {
						acceptedSomewhere = true;
					}
					public virtual void AddedNode(PeerNode pn) {
						lock (this) {
							totalAdded++;
						}
						Logger.Minor(this, "Announcement from "+origin+" added node "+pn+(pn is SeedClientPeerNode ? " (seed server added the peer directly)" : ""));
						return;
					}
					public virtual void BogusNoderef(string reason) {
						Logger.Minor(this, "Announcement from "+origin+" got bogus noderef: "+reason, new Exception("debug"));
					}
					public virtual void Completed() {
						lock (this) {
							Logger.Minor(this, "Announcement from "+origin+" completed");
						}
						int shallow=outer.node.MaxHTL()-(totalAdded+totalNotWanted);
						if(acceptedSomewhere)
							Logger.Minor(this, "Announcement from "+origin+" completed ("+totalAdded+" added, "+totalNotWanted+" not wanted, "+shallow+" shallow)");
						else
							Logger.Minor(this, "Announcement from "+origin+" not accepted anywhere.");
					}

					public virtual void NodeFailed(PeerNode pn, string reason) {
						Logger.Minor(this, "Announcement from "+origin+" failed: "+reason);
					}
					public virtual void NoMoreNodes() {
						Logger.Minor(this, "Announcement from "+origin+" ran out of nodes (route not found)");
					}
					public virtual void NodeNotWanted() {
						lock (this) {
							totalNotWanted++;
						}
						Logger.Minor(this, "Announcement from "+origin+" returned node not wanted for a total of "+totalNotWanted+" from this announcement)");
					}
					public virtual void NodeNotAdded() {
						Logger.Minor(this, "Announcement from "+origin+" : node not wanted (maybe already have it, opennet just turned off, etc)");
					}
					public virtual void RelayedNoderef() {
						lock (this) {
							totalAdded++;
							Logger.Minor(this, "Announcement from "+origin+" accepted by a downstream node, relaying noderef for a total of "+totalAdded+" from this announcement)");
						}
					}
				
	}
}
