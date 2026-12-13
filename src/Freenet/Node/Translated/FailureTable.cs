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
// FIXME it is ESSENTIAL that we delete the ULPR data on requestors etc once we have found the key.
// Otherwise it will be much too easy to trace a request if an attacker busts the node afterwards.
// We can use an HMAC or something to authenticate offers.

// LOCKING: Always take the FailureTable lock first if you need both. Take the FailureTableEntry 
// lock only on cheap internal operations.

/**
 * Tracks recently DNFed keys, where they were routed to, what the location was at the time, who requested them.
 * Implements Ultra-Lightweight Persistent Requests: Refuse requests for a key for 10 minutes after it's DNFed 
 * (UNLESS we find a better route for the request), and when it is found, offer it to those who've asked for it
 * in the last hour.
 * LOCKING: Do not lock PeerNode before FailureTable/FailureTableEntry.
 * @author toad
 */
public partial class FailureTable {
	
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(FailureTable));
	//private static volatile boolean logDEBUG;

	private static readonly bool __staticInit1 = StaticInit1();

	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;

	}

	/** FailureTableEntry's by key. Note that we push an entry only when sentTime changes. */
	private readonly LRUMap<Key,FailureTableEntry> entriesByKey;
	/** BlockOfferList by key. Synchronized on self, as it doesn't interact with the main FT. */
	private readonly LRUMap<Key,BlockOfferList> blockOfferListByKey;
	private readonly Freenet.Node.Node node;
	
	/** Maximum number of keys to track */
	internal static readonly int MAX_ENTRIES = 20*1000;
	/** Maximum number of offers to track */
	internal static readonly int MAX_OFFERS = 10*1000;
	/** Terminate a request if there was a DNF on the same key less than this time ago.
	 * Maximum time for any FailureTable i.e. for this period after a DNF, we will avoid the node that 
	 * DNFed. */
	internal static readonly long REJECT_TIME = ((long)(3) * 60000);
	internal static readonly long REJECT_TIME_BEFORE_BUILD_1498 = ((long)(5) * 60000);
	/** Maximum time for a RecentlyFailed. I.e. until this period expires, we take a request into account
	 * when deciding whether we have recently failed to this peer. If we get a DNF, we use this figure.
	 * If we get a RF, we use what it tells us, which can be less than this. Most other failures use
	 * shorter periods. */
	internal static readonly long RECENTLY_FAILED_TIME = ((long)(5) * 60000);
	internal static readonly long RECENTLY_FAILED_TIME_BEFORE_BUILD_1498 = ((long)(30) * 60000);
	/** After 1 hour we forget about an entry completely */
	internal static readonly long MAX_LIFETIME = ((long)(60) * 60000);
	/** Offers expire after 10 minutes */
	internal static readonly long OFFER_EXPIRY_TIME = ((long)(10) * 60000);
	/** HMAC key for the offer authenticator */
	internal byte[] offerAuthenticatorKey;
	/** Clean up old data every 10 minutes to save memory and improve privacy */
	internal static readonly long CLEANUP_PERIOD = ((long)(10) * 60000);

	internal FailureTable(Freenet.Node.Node node) { this.senderCounter = new OfferedKeysByteCounter(this);
		entriesByKey = LRUMap<Key,FailureTableEntry>.CreateSafeMap();
		blockOfferListByKey = LRUMap<Key,BlockOfferList>.CreateSafeMap();
		this.node = node;
		offerAuthenticatorKey = new byte[32];
		node.GetRandom().NextBytes(offerAuthenticatorKey);
		offerExecutor = new SerialExecutor(NativeThread.HIGH_PRIORITY);
		node.GetTicker().QueueTimedJob(new FailureTableCleaner(this), CLEANUP_PERIOD);
	}
	
	public virtual void Start() {
		offerExecutor.Start(node.GetExecutor(), "FailureTable offers executor for "+node.GetDarknetPortNumber());
	}
	
	/**
	 * Called when we route to a node and it fails for some reason, but we continue the request.
	 * Normally the timeout will be the time it took to route to that node and wait for its 
	 * response / timeout waiting for its response.
	 * @param key
	 * @param routedTo
	 * @param htl
	 * @param rfTimeout
	 * @param ftTimeout
	 */
	public virtual void OnFailed(Key key, PeerNode routedTo, short htl, long rfTimeout, long ftTimeout) {
		if(ftTimeout < 0 || ftTimeout > REJECT_TIME) {
			if (ftTimeout > REJECT_TIME_BEFORE_BUILD_1498) { // only log an error if the time is invalid for 1497, too
				Logger.Error(this, "Bogus timeout "+ftTimeout, new Exception("error"));
            }
			ftTimeout = Math.Max(Math.Min(REJECT_TIME, ftTimeout), 0);
		}
		if(rfTimeout < 0 || rfTimeout > RECENTLY_FAILED_TIME) {
			if(rfTimeout > RECENTLY_FAILED_TIME_BEFORE_BUILD_1498) { // only log an error if the time is invalid for 1497, too
				Logger.Error(this, "Bogus timeout "+rfTimeout, new Exception("error"));
			}
			rfTimeout = Math.Max(Math.Min(RECENTLY_FAILED_TIME, rfTimeout), 0);
		}
		if(!(node.IsEnableULPRDataPropagation() || node.IsEnablePerNodeFailureTables())) return;
		long now = Java.CurrentTimeMillis();
		FailureTableEntry entry;
		lock (this) {
			entry = entriesByKey.JGet(key);
			if(entry == null)
				entry = new FailureTableEntry(key);
			entriesByKey.Push(key, entry);
			// LOCKING: Taking PeerNode then FT/FTE will deadlock.
			// However this should not happen.
			// We have to do this inside the lock to prevent race condition with the cleaner causing us to get dropped because isEmpty() before updating.
			entry.FailedTo(routedTo, rfTimeout, ftTimeout, now, htl);

			TrimEntries(now);
		}
	}
	
	/** When a request finishes with a failure, record who generated the failure
	 * so we don't route to them next time, and also who originated it so we can
	 * send the data back to them if we find them.
	 * ORDERING: You should generally call this *before* calling finish() to 
	 * avoid problems.
	 * LOCKING: NEVER synchronize on PeerNode before calling any FailureTable method.
	 */
	public virtual void OnFinalFailure(Key key, PeerNode routedTo, short htl, short origHTL, long rfTimeout, long ftTimeout, PeerNode requestor) {
		if(ftTimeout < -1 || ftTimeout > REJECT_TIME) {
			// -1 is a valid no-op.
			Logger.Error(this, "Bogus timeout "+ftTimeout, new Exception("error"));
			ftTimeout = Math.Max(Math.Min(REJECT_TIME, ftTimeout), 0);
		}
		if(rfTimeout < 0 || rfTimeout > RECENTLY_FAILED_TIME) {
			if(rfTimeout > 0)
				Logger.Error(this, "Bogus timeout "+rfTimeout, new Exception("error"));
			rfTimeout = Math.Max(Math.Min(RECENTLY_FAILED_TIME, rfTimeout), 0);
		}
		if(!(node.IsEnableULPRDataPropagation() || node.IsEnablePerNodeFailureTables())) return;
		long now = Java.CurrentTimeMillis();
		FailureTableEntry entry;
		lock (this) {
			entry = entriesByKey.JGet(key);
			if(entry == null)
				entry = new FailureTableEntry(key);
			entriesByKey.Push(key, entry);

			// LOCKING: Taking PeerNode then FT/FTE will deadlock.
			// However this should not happen.
			// We have to do this inside the lock to prevent race condition with the cleaner causing us to get dropped because isEmpty() before updating.
			
			if(routedTo != null)
				entry.FailedTo(routedTo, rfTimeout, ftTimeout, now, htl);
			if(requestor != null)
				entry.AddRequestor(requestor, now, origHTL);
			
			TrimEntries(now);
		}
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private void TrimEntries(long now) {
		while(entriesByKey.Size() > MAX_ENTRIES) {
			entriesByKey.PopKey();
		}
	}

	// LOCKING: Synchronized on FailureTable because we need to remove self in deleteOffer(). 
	public partial class BlockOfferList {
	internal FailureTable outer;

		internal BlockOffer[] offers;
		internal FailureTableEntry entry;
		
		internal BlockOfferList(FailureTable outer, FailureTableEntry entry, BlockOffer offer) { this.outer = outer;
			this.entry = entry;
			this.offers = new BlockOffer[] { offer };
		}

		public virtual long Expires() {
			lock (outer.blockOfferListByKey) {
				long last = 0;
				foreach (BlockOffer offer in offers) {
					if(offer.offeredTime > last) last = offer.offeredTime;
				}
				return last + OFFER_EXPIRY_TIME;
			}
		}

		public virtual bool IsEmpty(long now) {
			lock (outer.blockOfferListByKey) {
				foreach (BlockOffer offer in offers) {
					if(!offer.IsExpired(now)) return false;
				}
				return true;
			}
		}

		public virtual void DeleteOffer(BlockOffer offer) {
			if(logMINOR) Logger.Minor(this, "Deleting "+offer+" from "+this);
			lock (outer.blockOfferListByKey) {
				int idx = -1;
				int offerLength = offers.Length;
				for(int i=0;i<offerLength;i++) {
					if(offers[i] == offer) idx = i;
				}
				if(idx < 0) return;
				BlockOffer[] newOffers = new BlockOffer[offerLength - 1];
				if(idx > 0)
					Array.Copy(offers, 0, newOffers, 0, idx);
				if(idx < newOffers.Length)
					Array.Copy(offers, idx + 1, newOffers, idx, offers.Length - idx - 1);
				offers = newOffers;
				if(offers.Length > 1) return;
				outer.blockOfferListByKey.RemoveKey(entry.key);
			}
			outer.node.GetClientCore().DequeueOfferedKey(entry.key);
		}

		public virtual void AddOffer(BlockOffer offer) {
			lock (outer.blockOfferListByKey) {
				offers = JavaArrays.CopyOf(offers, offers.Length+1);
				offers[offers.Length-1] = offer;
			}
		}
		
		public override string ToString() {
			return base.ToString()+"("+offers.Length+")";
		}
		public bool JIsEmpty(long now) => IsEmpty(now);
}
	
	public partial class BlockOffer {
		internal long offeredTime;
		/** Either offered by or offered to this node */
		internal WeakReference<PeerNode> nodeRef;
		/** Authenticator */
		internal byte[] authenticator;
		/** Boot ID when the offer was made */
		internal long bootID;
		
		internal BlockOffer(PeerNode pn, long now, byte[] authenticator, long bootID) {
			this.nodeRef = pn.myRef;
			this.offeredTime = now;
			this.authenticator = authenticator;
			this.bootID = bootID;
		}

		public virtual PeerNode GetPeerNode() {
			return nodeRef.Get();
		}

		public virtual bool IsExpired(long now) {
			return nodeRef.Get() == null || now > (offeredTime + OFFER_EXPIRY_TIME);
		}

		public virtual bool IsExpired() {
			return IsExpired(Java.CurrentTimeMillis());
		}
	}
	
	/**
	 * Called when a data block is found (after it has been stored; there is a good chance of its being available in the
	 * near future). If there are nodes waiting for it, we will offer it to them. Removes the list of 
	 * nodes that offered the key too (but this is a separate operation).
	 * LOCKING: Never call when locked PeerNode, and try to avoid other locks as
	 * they might cause a deadlock. Schedule off-thread if necessary.
	 */
	public virtual void OnFound(IKeyBlock block) {
		if(logMINOR) Logger.Minor(this, "Found "+block.GetKey());
		if(!(node.IsEnableULPRDataPropagation() || node.IsEnablePerNodeFailureTables())) {
			if(logMINOR) Logger.Minor(this, "Ignoring onFound because enable ULPR = "+node.IsEnableULPRDataPropagation()+" and enable failure tables = "+node.IsEnablePerNodeFailureTables());
			return;
		}
		Key key = block.GetKey();
		if(key == null) throw new NullReferenceException();
		FailureTableEntry entry;
		lock (blockOfferListByKey) {
			blockOfferListByKey.RemoveKey(key);
		}
		lock (this) {
			entry = entriesByKey.JGet(key);
			if(entry == null) {
				if(logMINOR) Logger.Minor(this, "Key not found in entriesByKey");
				return; // Nobody cares
			}
			entriesByKey.RemoveKey(key);
		}
		if(logMINOR) Logger.Minor(this, "Offering key");
		if(!node.IsEnableULPRDataPropagation()) return;
		entry.Offer();
	}
	
	/** Run onOffer() on a separate thread since it can block for disk I/O, and we don't want to cause 
	 * transfer timeouts etc because of slow disk. */
	private readonly SerialExecutor offerExecutor;
	
	/**
	 * Called when we get an offer for a key. If this is an SSK, we will only accept it if we have previously asked for it.
	 * If it is a CHK, we will accept it if we want it.
	 * @param key The key we are being offered.
	 * @param peer The node offering it.
	 * @param authenticator 
	 */
	internal virtual void OnOffer(Key key, PeerNode peer, byte[] authenticator) {
		if(!node.IsEnableULPRDataPropagation()) return;
		if(logMINOR)
			Logger.Minor(this, "Offered key "+key+" by peer "+peer);
		FailureTableEntry entry;
		lock (this) {
			entry = entriesByKey.JGet(key);
			if(entry == null) {
				if(logMINOR) Logger.Minor(this, "We didn't ask for the key");
				return; // we haven't asked for it
			}
		}
		offerExecutor.Execute(new Runnable(() => {
				InnerOnOffer(key, peer, authenticator);
			}), "onOffer()");
	}

	/**
	 * This method runs on the SerialExecutor. Therefore, any blocking network I/O needs to be scheduled
	 * on a separate thread. However, blocking disk I/O *should happen on this thread*. We deliberately
	 * serialise it, as high latencies can otherwise result.
	 */
	protected internal virtual void InnerOnOffer(Key key, PeerNode peer, byte[] authenticator) {
		if(logMINOR) Logger.Minor(this, "Inner on offer for "+key+" from "+peer+" on "+node.GetDarknetPortNumber());
		if(key.GetRoutingKey() == null) throw new NullReferenceException();
		//NB: node.hasKey() executes a datastore fetch
		// If we have the key in the datastore (store or cache), we don't want it.
		// If we have the key in the client cache, we might want it for other nodes,
		// although hopefully the client layer was tripped when we got it.
		if(node.HasKey(key, false, true)) {
			Logger.Minor(this, "Already have key");
			return;
		}
		
		// Re-check after potentially long disk I/O.
		FailureTableEntry entry;
		long now = Java.CurrentTimeMillis();
		lock (this) {
			entry = entriesByKey.JGet(key);
			if(entry == null) {
				if(logMINOR) Logger.Minor(this, "We didn't ask for the key");
				return; // we haven't asked for it
			}
		}

		/*
		 * Accept (subject to later checks) if we asked for it.
		 * Should we accept it if we were asked for it? This is "bidirectional propagation".
		 * It's good because it makes the whole structure much more reliable; it's bad because
		 * it's not entirely under our control - we didn't choose to route it to the node, the node
		 * routed it to us. Now it's found it before we did...
		 * 
		 * Attacks:
		 * - Frost spamming etc: Is it easier to offer data to our peers rather than inserting it? Will
		 * it result in it being propagated further? The peer node would then do the request, rather than
		 * this node doing an insert. Is that beneficial?
		 * 
		 * Not relevant with CHKs anyway.
		 * 
		 * On the plus side, propagation to nodes that have asked is worthwhile because reduced polling 
		 * cost enables more secure messaging systems e.g. outbox polling...
		 * - Social engineering: If a key is unpopular, you can put a different copy of it on different 
		 * nodes. You can then use this to trace the requestor - identify that he is or isn't on the target. 
		 * You can't do this with a regular insert because it will often go several nodes even at htl 0. 
		 * With subscriptions, you might be able to bypass this - but only if you know no other nodes in the
		 * neighbourhood are subscribed. Easier with SSKs; with CHKs you have only binary information of 
		 * whether the person got the key (with social engineering). Hard to exploit on darknet; if you're 
		 * that close to the suspect there are easier ways to get at them e.g. correlation attacks.
		 * 
		 * Conclusion: We should accept the request if:
		 * - We asked for it from that node. (Note that a node might both have asked us and been asked).
		 * - That node asked for it, and it's a CHK.
		 */
		
		bool weAsked = entry.AskedFromPeer(peer, now);
		bool heAsked = entry.AskedByPeer(peer, now);
		if(!(weAsked || heAsked)) {
			if(logMINOR) Logger.Minor(this, "Not propagating key: weAsked="+weAsked+" heAsked="+heAsked);
			if(entry.IsEmpty(now)) {
				lock (this) {
					entriesByKey.RemoveKey(key);
				}
			}
			return;
		}
		if(entry.IsEmpty(now)) {
			lock (this) {
				entriesByKey.RemoveKey(key);
			}
		}
		
		// Valid offer.
		
		// Add to offers list
		
		lock (blockOfferListByKey) {			
			if(logMINOR) Logger.Minor(this, "Valid offer");
			BlockOfferList bl = blockOfferListByKey.JGet(key);
			BlockOffer offer = new BlockOffer(peer, now, authenticator, peer.GetBootID());
			if(bl == null) {
				bl = new BlockOfferList(this, entry, offer);
			} else {
				bl.AddOffer(offer);
			}
			blockOfferListByKey.Push(key, bl);
			TrimOffersList(now);
		}
		
		// Accept the offer.
		// Either a peer wants it, in which case we want it for them,
		// or we want it, or we have requested it in the past, in which case
		// we will probably want it in the future.
		// FIXME: Not safe to queue offered keys as realtime????
		// For the same reason that priorities are not safe?
		// But do it at low priorities?
		// Offers mostly happen for SSKs anyway ... reconsider?
		node.GetClientCore().QueueOfferedKey(key, false);
	}

	private void TrimOffersList(long now) {
		lock (blockOfferListByKey) {
			while(true) {
				if(blockOfferListByKey.JIsEmpty()) return;
				BlockOfferList bl = blockOfferListByKey.PeekValue();
				if(bl.IsEmpty(now) || bl.Expires() < now || blockOfferListByKey.Size() > MAX_OFFERS) {
					if(logMINOR) Logger.Minor(this, "Removing block offer list "+bl+" list size now "+blockOfferListByKey.Size());
					blockOfferListByKey.PopKey();
				} else {
					return;
				}
			}
		}
	}

	/**
	 * We offered a key, a node has responded to the offer. Note that this runs on the incoming
	 * packets thread so should allocate a new thread if it does anything heavy. Note also that
	 * it is responsible for unlocking the UID.
	 * @param key The key to send.
	 * @param isSSK Whether it is an SSK.
	 * @param uid The UID.
	 * @param source The node that asked for the key.
	 * @throws NotConnectedException If the sender ceases to be connected.
	 */
	public virtual void SendOfferedKey(Key key, bool isSSK, bool needPubKey, long uid, PeerNode source, OfferReplyTag tag, bool realTimeFlag) {
		this.offerExecutor.Execute(new Runnable_Anon1(this, isSSK, key, needPubKey, realTimeFlag, source, tag, uid), "sendOfferedKey");
	}

	/**
	 * This method runs on the SerialExecutor. Therefore, any blocking network I/O needs to be scheduled
	 * on a separate thread. However, blocking disk I/O *should happen on this thread*. We deliberately
	 * serialise it, as high latencies can otherwise result.
	 */
	protected internal virtual void InnerSendOfferedKey(Key key, bool isSSK, bool needPubKey, long uid, PeerNode source, OfferReplyTag tag, bool realTimeFlag) {
		if(isSSK) {
			SSKBlock block = node.Fetch((NodeSSK)key, false, false, false, false, true, null);
			if(block == null) {
				// Don't have the key
				source.SendAsync(DMT.CreateFNPGetOfferedKeyInvalid(uid, DMT.GET_OFFERED_KEY_REJECTED_NO_KEY), null, senderCounter);
				tag.UnlockHandler();
				return;
			}
			
			Message data = DMT.CreateFNPSSKDataFoundData(uid, block.GetRawData(), realTimeFlag);
			Message headers = DMT.CreateFNPSSKDataFoundHeaders(uid, block.GetRawHeaders(), realTimeFlag);
			int dataLength = block.GetRawData().Length;
			
			source.SendAsync(headers, null, senderCounter);
			
			node.GetExecutor().Execute(new PrioRunnable(() => {
					try {
						source.SendSync(data, senderCounter, realTimeFlag);
						senderCounter.SentPayload(dataLength);
					} catch (NotConnectedException e) {
						// :(
					} catch (SyncSendWaitedTooLongException e) {
						// Impossible
					} finally {
						tag.UnlockHandler();
					}
				}, NativeThread.HIGH_PRIORITY), "Send offered SSK");
			
			if(needPubKey) {
				Message pk = DMT.CreateFNPSSKPubKey(uid, block.GetPubKey(), realTimeFlag);
				source.SendAsync(pk, null, senderCounter);
			}
		} else {
			CHKBlock block = node.Fetch((NodeCHK)key, false, false, false, false, true, null);
			if(block == null) {
				// Don't have the key
				source.SendAsync(DMT.CreateFNPGetOfferedKeyInvalid(uid, DMT.GET_OFFERED_KEY_REJECTED_NO_KEY), null, senderCounter);
				tag.UnlockHandler();
				return;
			}
			Message df = DMT.CreateFNPCHKDataFound(uid, block.GetRawHeaders());
			source.SendAsync(df, null, senderCounter);
        	PartiallyReceivedBlock prb =
        		new PartiallyReceivedBlock(Node.PACKETS_IN_BLOCK, Node.PACKET_SIZE, block.GetRawData());
        	BlockTransmitter bt =
        		new BlockTransmitter(node.GetUSM(), node.GetTicker(), source, uid, prb, senderCounter, BlockTransmitter.NEVER_CASCADE,
        				Anon.Of(new Anon_BlockTransmitterCompletion(), __a => { __a.blockTransferFinished_ = (success) => {
						tag.UnlockHandler();
					}; }), realTimeFlag, node.GetNodeStats());
        	node.GetExecutor().Execute(new PrioRunnable(() => {
					bt.SendAsync();
				}, NativeThread.HIGH_PRIORITY), "CHK offer sender");
		}
	}

	public readonly OfferedKeysByteCounter senderCounter;
	
	public partial class OfferedKeysByteCounter : IByteCounter {
	internal FailureTable outer;
	internal OfferedKeysByteCounter(FailureTable outer) { this.outer = outer; }


		public virtual void ReceivedBytes(int x) {
			outer.node.GetNodeStats().OfferedKeysSenderReceivedBytes(x);
		}

		public virtual void SentBytes(int x) {
			outer.node.GetNodeStats().OfferedKeysSenderSentBytes(x);
		}

		public virtual void SentPayload(int x) {
			outer.node.SentPayload(x);
			outer.node.GetNodeStats().OfferedKeysSenderSentBytes(-x);
		}
		
	}
	
	public partial class OfferList {
	internal FailureTable outer;


		internal OfferList(FailureTable outer, BlockOfferList offerList) { this.outer = outer;
			this.offerList = offerList;
			recentOffers = new List<BlockOffer>();
			expiredOffers = new List<BlockOffer>();
			long now = Java.CurrentTimeMillis();
			foreach (BlockOffer offer in offerList.offers) {
				if(!offer.IsExpired(now))
					recentOffers.JAdd(offer);
				else
					expiredOffers.JAdd(offer);
			}
			if(logMINOR)
				Logger.Minor(this, "Offers: "+recentOffers.Size()+" recent "+expiredOffers.Size()+" expired");
		}
		
		internal readonly BlockOfferList offerList;
		
		internal readonly IList<BlockOffer> recentOffers;
		internal readonly IList<BlockOffer> expiredOffers;
		
		/** The last offer we returned */
		internal BlockOffer lastOffer;
		
		public virtual BlockOffer GetFirstOffer() {
			if(lastOffer != null) {
				throw new InvalidOperationException("Last offer not dealt with");
			}
			if(!recentOffers.JIsEmpty()) {
				return lastOffer = ListUtils.RemoveRandomBySwapLastSimple(outer.node.GetRandom(), recentOffers);
			}
			if(!expiredOffers.JIsEmpty()) {
				return lastOffer = ListUtils.RemoveRandomBySwapLastSimple(outer.node.GetRandom(), expiredOffers);
			}
			// No more offers.
			return null;
		}
		
		/**
		 * Delete the last offer - we have used it, successfully or not.
		 */
		public virtual void DeleteLastOffer() {
			offerList.DeleteOffer(lastOffer);
			lastOffer = null;
		}

		/**
		 * Keep the last offer - we weren't able to use it e.g. because of RejectedOverload.
		 * Maybe it will be useful again in the future.
		 */
		public virtual void KeepLastOffer() {
			lastOffer = null;
		}
		
	}
	
	/** Have we had any offers for the key?
	 * @param key The key to check.
	 * @return True if there are any offers, false otherwise.
	 */
	public virtual bool HadAnyOffers(Key key) {
		lock (blockOfferListByKey) {
			return blockOfferListByKey.JGet(key) != null;
		}
	}

	public virtual OfferList GetOffers(Key key) {
		if(!node.IsEnableULPRDataPropagation()) return null;
		BlockOfferList bl;
		lock (blockOfferListByKey) {
			bl = blockOfferListByKey.JGet(key);
			if(bl == null) return null;
		}
		return new OfferList(this, bl);
	}

	/** Called when a node disconnects */
	public virtual void OnDisconnect(PeerNode pn) {
		if(!(node.IsEnableULPRDataPropagation() || node.IsEnablePerNodeFailureTables())) return;
		// FIXME do something (off thread if expensive)
	}

	public virtual ITimedOutNodesList GetTimedOutNodesList(Key key) {
		if(!node.IsEnablePerNodeFailureTables()) return null;
		lock (this) {
			return entriesByKey.JGet(key);
		}
	}
	
	public partial class FailureTableCleaner : IRunnable {
	internal FailureTable outer;
	internal FailureTableCleaner(FailureTable outer) { this.outer = outer; }


		public virtual void Run() {
			try {
				RealRun();
			} catch (Exception t) {
				Logger.Error(this, "FailureTableCleaner caught "+t, t);
			} finally {
				outer.node.GetTicker().QueueTimedJob(this, CLEANUP_PERIOD);
			}
		}

		internal virtual void RealRun() {
			if(logMINOR) Logger.Minor(this, "Starting FailureTable cleanup");
			long startTime = Java.CurrentTimeMillis();
			FailureTableEntry[] entries;
			lock (outer) {
				entries = new FailureTableEntry[outer.entriesByKey.Size()];
				outer.entriesByKey.ValuesToArray(entries);
			}
			foreach (FailureTableEntry entry in entries) {
				if(entry.Cleanup()) {
					lock (outer) {
						lock (entry) {
						if(entry.JIsEmpty()) {
							if(logMINOR) Logger.Minor(this, "Removing entry for "+entry.key);
							outer.entriesByKey.RemoveKey(entry.key);
						}
						}
					}
				}
			}
			long endTime = Java.CurrentTimeMillis();
			if(logMINOR) Logger.Minor(this, "Finished FailureTable cleanup took "+(endTime-startTime)+"ms");
		}
	}

	public virtual bool PeersWantKey(Key key, PeerNode apartFrom) {
		FailureTableEntry entry;
		lock (this) {
			entry = entriesByKey.JGet(key);
			if(entry == null) return false; // Nobody cares
		}
		return entry.OthersWant(apartFrom);
	}
        
        /** @return The lowest HTL at which any peer has requested this key recently */
	public virtual short MinOfferedHTL(Key key, short htl) {
		FailureTableEntry entry;
		lock (this) {
			entry = entriesByKey.JGet(key);
			if(entry == null) return htl;
		}
		return entry.MinRequestorHTL(htl);
	}

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
				//logDEBUG = Logger.shouldLog(LogLevel.DEBUG, this);
			}
		
	}

	public partial class Runnable_Anon1 : IRunnable {
	internal FailureTable outer;

		internal bool isSSK;
		internal Key key;
		internal bool needPubKey;
		internal bool realTimeFlag;
		internal PeerNode source;
		internal OfferReplyTag tag;
		internal long uid;
		internal Runnable_Anon1(FailureTable outer, bool isSSK, Key key, bool needPubKey, bool realTimeFlag, PeerNode source, OfferReplyTag tag, long uid) : base() { this.outer = outer; this.isSSK = isSSK; this.key = key; this.needPubKey = needPubKey; this.realTimeFlag = realTimeFlag; this.source = source; this.tag = tag; this.uid = uid; }

			public virtual void Run() {
				try {
					outer.InnerSendOfferedKey(key, isSSK, needPubKey, uid, source, tag, realTimeFlag);
				} catch (NotConnectedException e) {
					tag.UnlockHandler();
					// Too bad.
				} catch (Exception t) {
					tag.UnlockHandler();
					Logger.Error(this, "Caught "+t+" sending offered key", t);
				}
			}
		
	}
}
