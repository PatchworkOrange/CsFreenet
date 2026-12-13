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
using IAllSentCallback = Freenet.IO.Xfer.BulkTransmitter.IAllSentCallback;
using NOT_DROP_REASON = Freenet.Node.OpennetPeerNode.NOT_DROP_REASON;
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
 * Central location for all things opennet.
 * In particular:
 * - Opennet crypto
 * - LRU connections
 * 
 * Both here and in OpennetPeerNode there are lots of dubious heuristics to avoid excessive 
 * connection churn.
 * @author toad
 */
public partial class OpennetManager {

	/**
	 * @deprecated Use {@link #getNode()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal Freenet.Node.Node node;

	/**
	 * @deprecated Use {@link #getCrypto()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal NodeCrypto crypto;

	/**
	 * @deprecated Use {@link #getAnnouncer()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal Announcer announcer;

	/**
	 * @deprecated Use {@link #getSeedTracker()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal SeedAnnounceTracker seedTracker = new SeedAnnounceTracker();

	/* The routing table is split into "buckets" by distance, each of which has a separate LRU 
	 * list. For now there are only 2 buckets; the PETS paper suggested many buckets, but this 
	 * would have larger overhead, more dependence on the network size, and it is not clear that 
	 * it is necessary at the moment.
	 * 
	 * The measured global link length distribution showed a good (1/d) length distribution below 
	 * 0.01 (but nowhere near enough nodes) and a flat distribution above 0.01. Hence the choice of
	 * LONG_DISTANCE as 0.01. It appeared that there were very few short links (~ 15% less than 
	 * 0.01 distance) and a lot of random long links, which is the opposite of what we need for
	 * good routing, so requests would mostly bounce around randomly on the long links.
	 * 
	 * LONG_PROPORTION is chosen as 30% for two reasons: (a) It is close to the Kleinberg optimum 
	 * (around 20%), and (b) it ensures that nodes with 10 connections still have 3 long links, so 
	 * long links cannot form chains and the routing still scales if the short routing is broken.
	 * 
	 * See USK@ZLwcSLwqpM1527Tw1YmnSiXgzITU0neHQ11Cyl0iLmk,f6FLo3TvsEijIcJq-X3BTjjtm0ErVZwAPO7AUd9V7lY,AQACAAE/fix-link-length/22/
	 * (FIXME move to wiki or other permanent storage)
	 */
	/** Peers with more than this distance are considered "long links". */
	public static readonly double LONG_DISTANCE = 0.01;
	/** This proportion of the routing table consists of "long links". */
	internal static readonly double LONG_PROPORTION = 0.3;
	/** The proportion of the routing table which consists of "short links". */
	public static readonly double SHORT_PROPORTION = 1.0 - LONG_PROPORTION;
	/** Assumed proportion of slow peers for scaling up the peer count
	 * to take limited capacity of slow peers into account. */
	public static readonly double ASSUMPTION_50_PERCENT_SLOW_PEERS = 0.5;
	
    public abstract partial class LinkLengthClass : JavaEnum<LinkLengthClass> {
	public static readonly LinkLengthClass SHORT = new LinkLengthClass_Anon1();
	public static readonly LinkLengthClass LONG = new LinkLengthClass_Anon2();

	internal LinkLengthClass(int __ordinal, string __name) : base(__ordinal, __name) { }

        /** Get the target number of peers for this class, given the overall target number of peers */
        public abstract int GetTargetPeers(int target);
    
	public partial class LinkLengthClass_Anon1 : LinkLengthClass {
		internal LinkLengthClass_Anon1() : base(0, "SHORT") { }

            public override int GetTargetPeers(int target) {
                int longPeers = (int) (target * LONG_PROPORTION);
                return target - longPeers;
            }
        
	}

	public partial class LinkLengthClass_Anon2 : LinkLengthClass {
		internal LinkLengthClass_Anon2() : base(1, "LONG") { }

            public override int GetTargetPeers(int target) {
                int longPeers = (int) (target * LONG_PROPORTION);
                return longPeers;
            }
        
	}
}
    
    /** Peers LRUs by LinkLengthClass. PeerNodes are promoted within their LRU when they 
     * successfully fetch a key. Normally we take the bottom peer, but if that isn't eligible 
     * to be dropped, we iterate up the list. */
    private readonly JavaEnumMap<LinkLengthClass, LRUQueue<OpennetPeerNode>> peersLRUByDistance;
	
	/** Old peers. Opennet peers which we dropped but would still like to talk to
	 * if we have no other option. */
	private readonly LRUQueue<OpennetPeerNode> oldPeers;
	/** Maximum number of old peers */
	internal const int MAX_OLD_PEERS = 25;
	/** Time at which last dropped a peer due to an incoming connection of each type. */
	private readonly JavaEnumMap<ConnectionType,long> timeLastDropped;
	// These only count stuff where we actually have a node to add.
	private readonly JavaEnumMap<ConnectionType,long> connectionAttempts;
	private readonly JavaEnumMap<ConnectionType,long> connectionAttemptsAdded;
	private readonly JavaEnumMap<ConnectionType,long> connectionAttemptsAddedPlentySpace;
	private readonly JavaEnumMap<ConnectionType,long> connectionAttemptsRejectedByPerTypeEnforcement;
	private readonly JavaEnumMap<ConnectionType,long> connectionAttemptsRejectedNoPeersDroppable;
	/** Number of successful CHK requests since last added a node. All values are incremented on a 
	 * successful request, but when we add a node, we reset the value for that type of node. */
	private readonly JavaEnumMap<ConnectionType,long> successCount;

	/** Only drop a connection after at least this many successful requests.
	 * This is per connection type. */
	// FIXME should be a function of # opennet peers? max # opennet peers? ...
	public const int MIN_SUCCESS_BETWEEN_DROP_CONNS = 10;
	/** Chance of resetting path folding (for plausible deniability) is 1 in this number. */
	public const int RESET_PATH_FOLDING_PROB = 20;
	/** Don't re-add a node until it's been up and disconnected for at least this long */
	public static readonly long DONT_READD_TIME = ((long)(1) * 60000);
	/** Don't drop a node until it's at least this old, if it's connected. */
	public static readonly long DROP_MIN_AGE = ((long)(5) * 60000);
	/** Don't drop a node until it's at least this old, if it's not connected
	 * (if it has connected once then DROP_DISCONNECT_DELAY applies,
	 * but only once an hour as below). Must be less than DROP_MIN_AGE.
	 * Relatively generous because noderef transfers e.g. for announcement can be slow (Note
	 * that announcements actually wait for previous transfers!). */
	public static readonly long DROP_MIN_AGE_DISCONNECTED = ((long)(5) * 60000);
	/** Don't drop a node until this long after startup */
	public static readonly long DROP_STARTUP_DELAY = ((long)(2) * 60000);
	/** Don't drop a node until this long after losing connection to it.
	 * This should be long enough to cover a typical reboot, but not so long as to result in a lot
	 * of disconnected nodes in the Strangers list. Also it should probably not be longer than DROP_MIN_AGE! */
	public static readonly long DROP_DISCONNECT_DELAY = ((long)(5) * 60000);
	/** But if it has disconnected more than once in this period, allow it to be dropped anyway */
	public static readonly long DROP_DISCONNECT_DELAY_COOLDOWN = ((long)(60) * 60000);
	/** Every DROP_CONNECTED_TIME, we may drop a peer even though it is connected.
	 * This is per connection type, we should consider whether to reduce it further. */
	public static readonly long DROP_CONNECTED_TIME = ((long)(5) * 60000);
	/** Minimum time between offers, if we have maximum peers. Less than the above limits,
	 * since an offer may not be accepted. */
	public static readonly long MIN_TIME_BETWEEN_OFFERS = ((long)(30) * 1000);

	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(OpennetManager));

	private static readonly bool __staticInit1 = StaticInit1();

	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;

	}

	/** How big to pad opennet noderefs to? If they are bigger than this then we won't send them. */
	public const int PADDED_NODEREF_SIZE = 3072;
	/** Allow for future expansion. However at any given time all noderefs should be PADDED_NODEREF_SIZE */
	public const int MAX_OPENNET_NODEREF_LENGTH = 32768;

	/** Enable scaling of peers with bandwidth? */
	public const bool ENABLE_PEERS_PER_KB_OUTPUT = true;
	/** Constant for scaling peers: we multiply bandwidth in kB/sec by this
	 * and then take the square root. Minimum is MIN_PEERs_FOR_SCALING.
     *
     * (define (peers kBps) (sqrt (* kBps scaling)))
     *
     * Scaling at 3 gives 4 peers at 5K (min peers),
	 * 5 at 7K, 5 at 10K, 8 at 20K, 9 at 30K, 13 at 60K,
     * 17 at 100K, 20 at 140K, 87 at 2500K.
	 * 106 at 30mbit/s (the mean upload in Japan in 2014) and
	 * 180 at 88mbit/s (the mean upload in Hong Kong in 2014).*/
	public const double SCALING_CONSTANT = 3;
	/**
	 * Minimum number of peers. As a rough estimate, because the vast majority
	 * of requests complete in 5 hops, 10 peers give just one binary decision
	 * per hop. However the distribution of peers before the link length fix
 	 * showed that having 3 short distance peers still worked, since requests
 	 * preferentially go through higher capacity nodes with more FOAFs.
	 */
	public const int MIN_PEERS_FOR_SCALING = 4;
	/** The maximum possible distance between two nodes in the wrapping [0,1) location space. */
	public static readonly double MAX_DISTANCE = 0.5;
	/** The fraction of nodes which are only a short distance away. */
	public static readonly double SHORT_NODES_FRACTION = LONG_DISTANCE / MAX_DISTANCE;
	/** The estimated average number of nodes which are active at any given time. */
	public const int LAST_NETWORK_SIZE_ESTIMATE = 3000;
	/** The estimated number of nodes which are a short distance away. */
	public static readonly int AVAILABLE_SHORT_DISTANCE_NODES =
		(int) (LAST_NETWORK_SIZE_ESTIMATE * SHORT_NODES_FRACTION);
	/**
	 * Maximum number of peers.
	 *
	 * This is limited by the expected availability of nodes with short links to a given location.
	 * Above that number of peers, fast nodes will not be able to find enough peers with short
	 * links.
	 *
	 * @see freenet.node.OpennetManager.LinkLengthClass
	 */
	public static readonly int MAX_PEERS_FOR_SCALING =
		(int) (AVAILABLE_SHORT_DISTANCE_NODES / SHORT_PROPORTION);
	/** Maximum number of peers for purposes of FOAF attack/sanity check */
	public static readonly int PANIC_MAX_PEERS = MAX_PEERS_FOR_SCALING + 10;
	/** Stop trying to reconnect to an old-opennet-peer after a month. */
	public static readonly long MAX_TIME_ON_OLD_OPENNET_PEERS = ((long)(31) * 86400000);

	// This is only relevant while the connection is in the grace period.
	// Null means none of the above e.g. not in grace period.
	public partial class ConnectionType : JavaEnum<ConnectionType> {
	public static readonly ConnectionType PATH_FOLDING = new ConnectionType(0, "PATH_FOLDING");
	public static readonly ConnectionType ANNOUNCE = new ConnectionType(1, "ANNOUNCE");
	public static readonly ConnectionType RECONNECT = new ConnectionType(2, "RECONNECT");

	internal ConnectionType(int __ordinal, string __name) : base(__ordinal, __name) { }
}

	private readonly long creationTime;
	
	private bool stopping;

	public OpennetManager(Freenet.Node.Node node, NodeCryptoConfig opennetConfig, long startupTime, bool enableAnnouncement) {
		this.creationTime = Java.CurrentTimeMillis();
		this.node = node;
		crypto =
			new NodeCrypto(node, true, opennetConfig, startupTime, node.IsEnableARKs());

		timeLastDropped = new JavaEnumMap<ConnectionType,long>(typeof(ConnectionType));
		connectionAttempts = new JavaEnumMap<ConnectionType,long>(typeof(ConnectionType));
		connectionAttemptsAdded = new JavaEnumMap<ConnectionType,long>(typeof(ConnectionType));
		connectionAttemptsAddedPlentySpace = new JavaEnumMap<ConnectionType,long>(typeof(ConnectionType));
		connectionAttemptsRejectedByPerTypeEnforcement = new JavaEnumMap<ConnectionType,long>(typeof(ConnectionType));
		connectionAttemptsRejectedNoPeersDroppable = new JavaEnumMap<ConnectionType,long>(typeof(ConnectionType));
		successCount = new JavaEnumMap<ConnectionType,long>(typeof(ConnectionType));
		foreach (ConnectionType c in ConnectionType.Values()) {
			timeLastDropped.JPut(c, 0L);
			connectionAttempts.JPut(c, 0L);
			connectionAttemptsAdded.JPut(c, 0L);
			connectionAttemptsAddedPlentySpace.JPut(c, 0L);
			connectionAttemptsRejectedByPerTypeEnforcement.JPut(c, 0L);
			connectionAttemptsRejectedNoPeersDroppable.JPut(c, 0L);
			successCount.JPut(c, 0L);
		}

		FileInfo nodeFile = node.NodeDir().File("opennet-"+crypto.GetPortNumber());
		FileInfo backupNodeFile = node.NodeDir().File("opennet-"+crypto.GetPortNumber()+".bak");

		// Keep opennet crypto details in a separate file
		try {
			ReadFile(nodeFile);
		} catch (IOException e) {
			try {
				ReadFile(backupNodeFile);
			} catch (IOException e1) {
				crypto.InitCrypto();
			}
		}
		peersLRUByDistance = new JavaEnumMap<LinkLengthClass, LRUQueue<OpennetPeerNode>>(typeof(LinkLengthClass));
		foreach (LinkLengthClass l in LinkLengthClass.Values())
		    peersLRUByDistance.JPut(l, new LRUQueue<OpennetPeerNode>());
		oldPeers = new LRUQueue<OpennetPeerNode>();
		announcer = (enableAnnouncement ? new Announcer(this) : null);
	}

	public virtual void WriteFile() {
		FileInfo nodeFile = node.NodeDir().File("opennet-"+crypto.GetPortNumber());
		FileInfo backupNodeFile = node.NodeDir().File("opennet-"+crypto.GetPortNumber()+".bak");
		WriteFile(nodeFile, backupNodeFile);
	}

	private void WriteFile(FileInfo orig, FileInfo backup) {
		SimpleFieldSet fs = crypto.ExportPrivateFieldSet();

		if(orig.JExists()) backup.JDelete();

		Stream fos = null;
		TextWriter osr = null;
		TextWriter bw = null;
		try {
			fos = JavaIO.OpenWrite(backup);
			osr = JavaCharsets.NewWriter(fos, Encoding.UTF8);
			bw = JavaIO.Buffered(osr);
			fs.WriteTo(bw);

			bw.Close();
			FileUtil.MoveTo(backup, orig);
		} catch (IOException e) {
			Closer.Close(bw);
			Closer.Close(osr);
			Closer.Close(fos);
		}
	}

	private void ReadFile(FileInfo filename) {
		// REDFLAG: Any way to share this code with Node and NodePeer?
		Stream fis = JavaIO.OpenRead(filename);
		TextReader isr = JavaCharsets.NewReader(fis, Encoding.UTF8);
		TextReader br = isr;
		SimpleFieldSet fs = new SimpleFieldSet(br, false, true);
		br.Close();
		// Read contents
		string[] udp = fs.GetAll("physical.udp");
		if((udp != null) && (udp.Length > 0)) {
			foreach (string u in udp) {
				// Just keep the first one with the correct port number.
				Peer p;
				try {
					p = new Peer(u, false, true);
				} catch (HostnameSyntaxException e) {
					Logger.Error(this, "Invalid hostname or IP Address syntax error while loading opennet peer node reference: "+u);
					Console.Error.WriteLine("Invalid hostname or IP Address syntax error while loading opennet peer node reference: "+u);
					continue;
				} catch (PeerParseException e) {
					throw (IOException)new IOException().InitCause(e);
				}
				if(p.GetPort() == crypto.GetPortNumber()) {
					// DNSRequester doesn't deal with our own node
					node.GetIpDetector().SetOldIPAddress(p.GetFreenetAddress());
					break;
				}
			}
		}

		crypto.ReadCrypto(fs);
	}

	public virtual void Start() {
		lock (this) {
			stopping = false;
		}
		// Do this outside the constructor, since the constructor is called by the Node constructor, and callbacks may make assumptions about data structures being ready.
		node.GetPeers().TryReadPeers(node.NodeDir().File("openpeers-"+crypto.GetPortNumber()).ToString(), crypto, this, true, false);
		OpennetPeerNode[] nodes = node.GetPeers().GetOpennetPeers();
		JavaArrays.Sort(nodes, new Comparator_Anon1(this));
		foreach (OpennetPeerNode opn in nodes) {
		    // Drop any peers which don't have a location yet. That means we haven't connected to 
		    // them yet, and we need the location to decide which LRU to put them in ...
		    // This should only be a problem with old nodes; we will include the location in new 
		    // path folding noderefs...
		    if(Location.IsValid(opn.GetLocation()))
		        LruQueue(opn).Push(opn);
		    else
		        node.GetPeers().DisconnectAndRemove(opn, false, false, false);
		}
		if(logMINOR) {
			Logger.Minor(this, "My full compressed ref: "+crypto.MyCompressedFullRef().Length);
			Logger.Minor(this, "My full setup ref: "+crypto.MyCompressedSetupRef().Length);
			Logger.Minor(this, "My heavy setup ref: "+crypto.MyCompressedHeavySetupRef().Length);
		}
		DropAllExcessPeers();
		WriteFile();
		// Read old peers
		node.GetPeers().TryReadPeers(node.NodeDir().File("openpeers-old-"+crypto.GetPortNumber()).ToString(), crypto, this, true, true);
		crypto.Start();
		if(announcer!= null)
			announcer.Start();
	}

	/**
	 * Called when opennet is disabled
	 */
	public virtual void Stop(bool purge) {
		lock (this) {
			stopping = true;
		}
		if(announcer != null)
			announcer.Stop();
		crypto.Stop();
		if(purge)
			node.GetPeers().RemoveOpennetPeers();
		crypto.GetSocket().GetAddressTracker().SetPresumedInnocent();
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual bool Stopping() {
		return stopping;
	}
	
	private LRUQueue<OpennetPeerNode> LruQueue(LinkLengthClass distance) {
	    return peersLRUByDistance.JGet(distance);
	}
	
    private LRUQueue<OpennetPeerNode> LruQueue(OpennetPeerNode pn) {
        return LruQueue(pn.GetLinkLengthClass());
    }
    
	public virtual bool AlreadyHaveOpennetNode(SimpleFieldSet fs) {
		try {
			// FIXME OPT can we do this cheaper?
			// Maybe just parse the pubkey, and then compare it with the existing peers?
			OpennetPeerNode pn = new OpennetPeerNode(fs, node, crypto, this, false);
			if(LruQueue(pn).JContains(pn)) {
				if(logMINOR) Logger.Minor(this, "Not adding "+pn.UserToString()+" to opennet list as already there");
				return true;
			}
			// Don't check for self. That should be passed through too.
			return false;
		} catch (Exception t) {
			// Don't break the code flow in the caller which is normally a request.
			Logger.Error(this, "Caught "+t+" parsing opennet node from fieldset", t);
			return false;
		}
	}

	public virtual OpennetPeerNode AddNewOpennetNode(SimpleFieldSet fs, ConnectionType connectionType, bool allowExisting) {
		try {
		OpennetPeerNode pn = new OpennetPeerNode(fs, node, crypto, this, false);
		if(JavaArrays.Equals(pn.peerECDSAPubKeyHash, crypto.GetEcdsaPubKeyHash())) {
			if(logMINOR) Logger.Minor(this, "Not adding self as opennet peer");
			return null; // Equal to myself
		}
		LinkLengthClass distance = pn.GetLinkLengthClass();
		LRUQueue<OpennetPeerNode> peersLRU = LruQueue(distance);
		if(peersLRU.JContains(pn)) {
			if(logMINOR) Logger.Minor(this, "Not adding "+pn.UserToString()+" to opennet list as already there");
			if(allowExisting) {
				// However, we can reconnect.
				return peersLRU.JGet(pn);
			} else {
				return null;
			}
		}
		if(pn.IsUnroutableOlderVersion() && node.GetNodeUpdater() != null && node.GetNodeUpdater().DontAllowUOM()) {
			// We can't send the UOM to it, so we should not accept it.
			// Plus, some versions around 1320 had big problems with being connected both as a seednode and as an opennet peer.
			return null;
		}
		if(WantPeer(pn, true, false, false, connectionType, distance)) return pn;
		else return null;
		// Start at bottom. Node must prove itself.
		} catch (Exception t) {
			// Don't break the code flow in the caller which is normally a request.
			Logger.Error(this, "Caught "+t+" adding opennet node from fieldset", t);
			return null;
		}

	}

	/** When did we last offer our noderef to some other node? */
	private long timeLastOffered;

	internal virtual void ForceAddPeer(OpennetPeerNode nodeToAddNow, bool addAtLRU) {
	    LinkLengthClass distance = nodeToAddNow.GetLinkLengthClass();
        LRUQueue<OpennetPeerNode> peersLRU = LruQueue(distance);
		lock (this) {
			if(addAtLRU)
				peersLRU.PushLeast(nodeToAddNow);
			else
				peersLRU.Push(nodeToAddNow);
			oldPeers.JRemove(nodeToAddNow);
		}
		DropExcessPeers(distance);
	}

	public virtual bool WantPeer(OpennetPeerNode nodeToAddNow, bool addAtLRU, bool justChecking, bool oldOpennetPeer, ConnectionType connectionType) {
	    if(nodeToAddNow != null) {
	        if(!Location.IsValid(nodeToAddNow.GetLocation())) {
	            Logger.Error(this, "Added opennet node reference must include a valid location", new Exception("error"));
	            return false;
	        }
            // We have received a node reference, so we know whether it is long or short.
	        LinkLengthClass distance = nodeToAddNow.GetLinkLengthClass();
	        return WantPeer(nodeToAddNow, addAtLRU, justChecking, oldOpennetPeer, connectionType, distance);
	    } else {
	        // Initiate path folding if we want a long link *or* a short link.
	        // FIXME ideally we'd like to indicate whether we want long links or short links.
	        return WantPeer(nodeToAddNow, addAtLRU, justChecking, oldOpennetPeer, connectionType, LinkLengthClass.SHORT)
	             || WantPeer(nodeToAddNow, addAtLRU, justChecking, oldOpennetPeer, connectionType, LinkLengthClass.LONG);
	    }
	}
	
	/**
	 * Trim the peers list and possibly add a new node. Note that if we are not adding a new node,
	 * we will only return true every MIN_TIME_BETWEEN_OFFERS, to prevent problems caused by many
	 * pending offers being accepted simultaneously.
	 * @param nodeToAddNow Node to add. Can be null, which means the caller needs to know whether
	 * we have space for another node, without actually adding one. This happens e.g. when we are
	 * the data source and are trying to decide whether to send our noderef downstream for path
	 * folding. 
	 * @param addAtLRU If there is a node to add, add it at the bottom rather than the top. Normally
	 * we set this on new path folded nodes so that they will be replaced if during the trial period,
	 * plus the time it takes to get a new path folding offer, they don't have a successful request.
	 * @param justChecking If true, we want to know whether there is space for a node to be added
	 * RIGHT NOW. If false, the normal behaviour applies: if nodeToAddNow is passed in, we decide
	 * whether to add that node, if it's null, we decide whether to send an offer subject to the
	 * inter-offer time.
	 * @param oldOpennetPeer If true, we are trying to add an old-opennet-peer which has reconnected.
	 * There is a throttle, we accept no more than one old-opennet-peer every 30 seconds. On receiving
	 * a packet, we call once to decide whether to try to parse it against the old-opennet-peers, and
	 * then again to decide whether it is worth keeping; in the latter case if we decide not, the
	 * old-opennet-peer will be told to disconnect and go away, but normally we don't reach that point
	 * because of the first check.
	 * @param isLong True if the peer to add is distant. False otherwise.
	 * @return True if the node was added / should be added.
	 */
	public virtual bool WantPeer(OpennetPeerNode nodeToAddNow, bool addAtLRU, bool justChecking, bool oldOpennetPeer, ConnectionType connectionType, LinkLengthClass distance) {
	    LRUQueue<OpennetPeerNode> peersLRU = LruQueue(distance);
		bool notMany = false;
		bool noDisconnect;
		long now = Java.CurrentTimeMillis();
		if(logMINOR) Logger.Minor(this, "wantPeer("+(nodeToAddNow != null) + "," +addAtLRU+","+justChecking+","+oldOpennetPeer+","+connectionType+","+distance+")");
		bool outdated = nodeToAddNow == null ? false : nodeToAddNow.IsUnroutableOlderVersion();
		if(outdated && logMINOR) Logger.Minor(this, "Peer is outdated: "+nodeToAddNow.GetVersionNumber()+" for "+connectionType);
		if(outdated) {
			if(TooManyOutdatedPeers()) {
				if(logMINOR) Logger.Minor(this, "Rejecting TOO OLD peer from "+connectionType+" (too many already): "+nodeToAddNow);
				return false;
			}
		}
		if(nodeToAddNow != null && crypto.GetConfig().OneConnectionPerAddress()) {
			bool okay = false;
			bool any = false;
			Peer[] handshakeIPs = nodeToAddNow.GetHandshakeIPs();
			if(handshakeIPs != null) {
				foreach (Peer p in handshakeIPs) {
					if(p == null) continue;
					FreenetInetAddress addr = p.GetFreenetAddress();
					if(addr == null) continue;
					InetAddress a = addr.GetAddress(false);
					if(a == null) continue;
					if(a.IsAnyLocalAddress() || a.IsLinkLocalAddress() || IPUtil.IsSiteLocalAddress(a)) continue;
					any = true;
					if(crypto.AllowConnection(nodeToAddNow, addr))
						okay = true;
					else {
						// if NodeCrypto reject *any* address, reject peer
						okay = false;
						break;
					}
				}
			} else {
				Logger.Error(this, "Peer does not have any IP addresses???");
			}
			if(any && !okay) {
				Logger.Normal(this, "Rejecting peer as we are already connected to a peer with the same IP address");
				return false;
			}
		}
		int maxPeers = GetNumberOfConnectedPeersToAim(distance);
		if(logMINOR) Logger.Minor(this, "Peers target: "+maxPeers);
		lock (this) {
			if(nodeToAddNow != null &&
					peersLRU.JContains(nodeToAddNow)) {
				if(logMINOR)
					Logger.Minor(this, "Opennet peer already present in LRU: "+nodeToAddNow);
				return true;
			}
			if(nodeToAddNow != null)
				connectionAttempts.JPut(connectionType, connectionAttempts.JGet(connectionType)+1);
			if(GetSize(distance) < maxPeers || outdated) {
				if(nodeToAddNow != null) {
					if(logMINOR) Logger.Minor(this, "Added opennet peer "+nodeToAddNow+" as opennet peers list not full");
					if(addAtLRU)
						peersLRU.PushLeast(nodeToAddNow);
					else
						peersLRU.Push(nodeToAddNow);
					oldPeers.JRemove(nodeToAddNow);
					connectionAttemptsAddedPlentySpace.JPut(connectionType, connectionAttemptsAddedPlentySpace.JGet(connectionType)+1);
				} else {
					if(logMINOR) Logger.Minor(this, "Want peer because not enough opennet nodes");
				}
				if(nodeToAddNow == null && !justChecking)
					timeLastOffered = Java.CurrentTimeMillis();
				notMany = true;
				// Don't check timeLastAddedOldOpennetPeer, since we want it anyway. But do update it.
			}
			// Old opennet peers should only replace free slots / disconnected droppable nodes.
			// We can make offers regardless of timeLastOffered provided they are disconnected droppable peers.
			// And we only allow a connection to be dropped every 10 successful fetches.
			noDisconnect = successCount.JGet(connectionType) < MIN_SUCCESS_BETWEEN_DROP_CONNS || oldOpennetPeer || (nodeToAddNow == null && now - timeLastOffered <= MIN_TIME_BETWEEN_OFFERS) || now - timeLastDropped.JGet(connectionType) < DROP_CONNECTED_TIME;
		}
		if(nodeToAddNow != null)
			nodeToAddNow.SetAddedReason(connectionType);
		if(notMany) {
			if(nodeToAddNow != null) {
				node.GetPeers().AddPeer(nodeToAddNow, true, true); // Add to peers outside the OM lock
			}
			return true;
		}
		bool canAdd = true;
		List<OpennetPeerNode> dropList = new List<OpennetPeerNode>();
		maxPeers = GetNumberOfConnectedPeersToAim(distance);
		lock (this) {
			int size = GetSize(distance);
			if(size == maxPeers && nodeToAddNow == null) {
				// Allow an offer to be predicated on throwing out a connected node,
				// provided that we meet the other criteria e.g. time since last added,
				// node isn't too new.
				OpennetPeerNode toDrop = PeerToDrop(noDisconnect, false, nodeToAddNow != null, connectionType, maxPeers, distance, peersLRU);
				if(toDrop == null) {
					if(logMINOR)
						Logger.Minor(this, "No more peers to drop (in first bit), still "+peersLRU.Size()+" peers, cannot accept peer"+(nodeToAddNow == null ? "" : nodeToAddNow.ToString()));
					canAdd = false;
					if(nodeToAddNow != null)
						connectionAttemptsRejectedNoPeersDroppable.JPut(connectionType, connectionAttemptsRejectedNoPeersDroppable.JGet(connectionType)+1);
				} else {
					// Only check per-type limits if we are throwing out connected peers.
					// This is important for bootstrapping, given the low announcement limit.
					if(toDrop.IsConnected() && EnforcePerTypeGracePeriodLimits(maxPeers, connectionType, nodeToAddNow != null, peersLRU)) {
						if(nodeToAddNow != null)
							connectionAttemptsRejectedByPerTypeEnforcement.JPut(connectionType, connectionAttemptsRejectedByPerTypeEnforcement.JGet(connectionType)+1);
						return false;
					}
				}
			} else while(canAdd && (size = GetSize(distance)) > maxPeers - ((nodeToAddNow == null || outdated) ? 0 : 1)) {
				OpennetPeerNode toDrop;
				// can drop peers which are over the limit
				toDrop = PeerToDrop(noDisconnect, false, nodeToAddNow != null, connectionType, maxPeers, distance, peersLRU);
				if(toDrop == null) {
					if(logMINOR)
						Logger.Minor(this, "No more peers to drop, still "+peersLRU.Size()+" peers, cannot accept peer"+(nodeToAddNow == null ? "" : nodeToAddNow.ToString()));
					canAdd = false;
					if(nodeToAddNow != null)
						connectionAttemptsRejectedNoPeersDroppable.JPut(connectionType, connectionAttemptsRejectedNoPeersDroppable.JGet(connectionType)+1);
					break;
				}
				// Only check per-type limits if we are throwing out connected peers.
				// This is important for bootstrapping, given the low announcement limit.
				if(toDrop.IsConnected() && EnforcePerTypeGracePeriodLimits(maxPeers, connectionType, nodeToAddNow != null, peersLRU)) {
					if(nodeToAddNow != null)
						connectionAttemptsRejectedByPerTypeEnforcement.JPut(connectionType, connectionAttemptsRejectedByPerTypeEnforcement.JGet(connectionType)+1);
					return false;
				}
				if(nodeToAddNow != null || size > maxPeers) {
					if(logMINOR)
						Logger.Minor(this, "Drop opennet peer: "+toDrop+" (connected="+toDrop.IsConnected()+") of "+peersLRU.Size()+":"+GetSize(distance));
					peersLRU.JRemove(toDrop);
					dropList.JAdd(toDrop);
				}
			}
			if(canAdd && !justChecking) {
				if(nodeToAddNow != null) {
					successCount.JPut(connectionType, 0L);
					if(addAtLRU)
						peersLRU.PushLeast(nodeToAddNow);
					else
						peersLRU.Push(nodeToAddNow);
					if(logMINOR) Logger.Minor(this, "Added opennet peer "+nodeToAddNow+" after clearing "+dropList.Size()+" items - now have "+peersLRU.Size()+" opennet peers");
					oldPeers.JRemove(nodeToAddNow);
					if(!dropList.JIsEmpty()) {
						if(logMINOR) Logger.Minor(this, "Dropped opennet peer: "+dropList.JGet(0));
						timeLastDropped.JPut(connectionType, now);
					}
					connectionAttemptsAdded.JPut(connectionType, connectionAttemptsAdded.JGet(connectionType)+1);
				} else {
					// Do not update timeLastDropped, anything dropped was over the limit so doesn't count (because nodeToAddNow == null).
					if(!justChecking) {
						timeLastOffered = now;
						if(logMINOR)
							Logger.Minor(this, "Sending offer");
					}
				}
			}
		}
		if(nodeToAddNow != null && canAdd && !node.GetPeers().AddPeer(nodeToAddNow, true, true)) {
			if(logMINOR)
				Logger.Minor(this, "Already in global peers list: "+nodeToAddNow+" when adding opennet node");
			// Just because it's in the global peers list doesn't mean its in the LRU, it may be an old-opennet-peers reconnection.
			// In which case we add it to the global peers list *before* adding it here.
		}
		foreach (OpennetPeerNode pn in dropList) {
			if(logMINOR) Logger.Minor(this, "Dropping LRU opennet peer: "+pn);
			pn.SetAddedReason(null);
			node.GetPeers().DisconnectAndRemove(pn, true, true, true);
		}
		return canAdd;
	}
	
	private int MaxOutdatedPeers() {
		return Math.Max((int)5, GetNumberOfConnectedPeersToAimIncludingDarknet() / 4);
	}
	
	private bool TooManyOutdatedPeers() {
	    // This does not check whether they are short or long as it is irrelevant for outdated peers.
		int maxTooOldPeers = MaxOutdatedPeers();
		int count = 0;
		OpennetPeerNode[] peers = node.GetPeers().GetOpennetPeers();
		foreach (OpennetPeerNode pn in peers) {
			if(pn.IsUnroutableOlderVersion()) {
				count++;
				if(count >= maxTooOldPeers)
					return true;
			}
		}
		return false;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private bool EnforcePerTypeGracePeriodLimits(int maxPeers, ConnectionType type, bool addingPeer, LRUQueue<OpennetPeerNode> peersLRU) {
		if(type == null) {
			if(logMINOR) Logger.Minor(this, "No type set, not enforcing per type limits");
		}

		// We do NOT want to have all our peers in grace periods!
		// For opennet to work, we need LRU. For LRU to work it needs a choice.
		// If everything is in a grace period, then we have no choice - we replace the one node that comes out of its grace period as soon as it does.
		// So first calculate an overall limit on the number of peers in grace periods.

		// Heuristic: Half rounded down.
		int maxGracePeriodPeers = maxPeers / 2;

		int announceMax;
		int reconnectMax;
		int pathFoldingMax;
		// Same total global number of slots as 1242/1243.
		announceMax = reconnectMax = (maxGracePeriodPeers / 5) + 1;
		pathFoldingMax = maxGracePeriodPeers - announceMax - reconnectMax;
		if(pathFoldingMax < 2) return false;
		if(logMINOR) Logger.Minor(this, "Per type grace period limits: total peers: "+maxPeers+" announce "+announceMax+" reconnect "+reconnectMax+" path folding "+pathFoldingMax);
		int myLimit;
		if(type == ConnectionType.PATH_FOLDING)
			myLimit = pathFoldingMax;
		else if(type == ConnectionType.ANNOUNCE)
			myLimit = announceMax;
		else
			myLimit = reconnectMax;
		int count = 0;
		OpennetPeerNode[] peers = peersLRU.JToArray<OpennetPeerNode>();
		foreach (OpennetPeerNode pn in peers) {
			if(pn.GetAddedReason() != type) continue;
			if(!pn.IsConnected()) continue;
			if(pn.IsDroppable(false)) continue;
			if(++count >= myLimit) {
				if(logMINOR) Logger.Minor(this, "Per type grace period limit rejected peer of type "+type+" count is "+count+" limit is "+myLimit);
				return true;
			}
		}
		if(logMINOR) Logger.Minor(this, "Per type grace period limit allowed connection of type "+type+" count is "+count+" limit is "+myLimit+" addingPeer="+addingPeer);
		return false;
	}
	
	internal virtual void DropAllExcessPeers() {
        foreach (LinkLengthClass l in LinkLengthClass.Values()) DropExcessPeers(l);
	}

	internal virtual void DropExcessPeers(LinkLengthClass distance) {
	    LRUQueue<OpennetPeerNode> peersLRU = LruQueue(distance);
		int maxPeers = GetNumberOfConnectedPeersToAim(distance);
		while(peersLRU.Size() > maxPeers) {
			if(logMINOR)
	            Logger.Minor(this, "Dropping opennet peers: currently "+peersLRU.Size()+" of "+maxPeers+" for "+distance+" distance links");
            OpennetPeerNode toDrop;
			toDrop = PeerToDrop(false, false, false, null, maxPeers, distance, peersLRU);
			if(toDrop == null) toDrop = PeerToDrop(false, true, false, null, maxPeers, distance, peersLRU);
			if(toDrop == null) return;
			lock (this) {
				peersLRU.JRemove(toDrop);
			}
			if(logMINOR)
				Logger.Minor(this, "Dropping "+toDrop);
			node.GetPeers().DisconnectAndRemove(toDrop, true, true, true);
		}
	}

	// A TOO OLD peer does not count towards the limit, even if it is not connected.
	// It can however be dumped if it doesn't connect in a reasonable time, and if
	// it upgrades, it may not have the usual grace period.
	
	/**
	 * How many opennet peers do we have?
	 * Connected but out of date nodes don't count towards the connection limit. Let them connect for
	 * long enough to auto-update. They will be disconnected eventually, and then removed:
	 * @see OpennetPeerNode#shouldDisconnectAndRemoveNow()
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual int GetSize(LinkLengthClass distance) {
		int x = 0;
		for (IEnumeration<OpennetPeerNode> e = LruQueue(distance).Elements(); e.HasMoreElements();) {
			OpennetPeerNode pn = e.NextElement();
			if(!pn.IsUnroutableOlderVersion()) x++;
		}
		return x;
	}

	private OpennetPeerNode PeerToDrop(bool noDisconnect, bool force, bool addingNode, ConnectionType connectionType, int maxPeers, LinkLengthClass distance, LRUQueue<OpennetPeerNode> peersLRU) {
		if(GetSize(distance) < maxPeers) {
			// Don't drop any peers
			if(logMINOR) Logger.Minor(this, "peerToDrop(): Not dropping any peer (force="+force+" addingNode="+addingNode+") because don't need to");
			return null;
		}
		lock (this) {
			JavaEnumMap<NOT_DROP_REASON, int> map = null;
			if(addingNode) map = new JavaEnumMap<NOT_DROP_REASON, int>(typeof(NOT_DROP_REASON));
			// Do we want it?
			OpennetPeerNode[] peers = peersLRU.ToArrayOrdered(new OpennetPeerNode[peersLRU.Size()]);
			foreach (OpennetPeerNode pn in peers) {
				if(pn == null) continue;
				bool tooOld = pn.IsUnroutableOlderVersion();
				if(pn.IsConnected() && tooOld) {
					// Doesn't count towards the opennet peers limit, so no point dropping it.
					continue;
				}
				NOT_DROP_REASON reason = pn.IsDroppableWithReason(false);
				if(map != null) {
					int x = map.JGet(reason);
					if(x == null)
						map.JPut(reason, 1);
					else
						map.JPut(reason, x+1);
				}
				// Over the limit does not force us to drop TOO OLD peers since they don't count towards the limit.
				if((reason != NOT_DROP_REASON.DROPPABLE) && ((!force) || tooOld)) {
					continue;
				}
				// LOCKING: Always take the OpennetManager lock first
				if(!pn.IsConnected()) {
					if(logMINOR)
						Logger.Minor(this, "Possibly dropping opennet peer "+pn+" as is disconnected (reason="+reason+" force="+force+" tooOld="+tooOld);
					pn.SetWasDropped();
					return pn;
				}
			}
			if(noDisconnect) {
				if(addingNode && logMINOR) {
					Logger.Minor(this, "Not disconnecting");
					if(map != null)
						foreach (KeyValuePair<NOT_DROP_REASON, int> entry in map) {
							Logger.Minor(this, ""+entry.GetKey()+" : "+entry.GetValue());
						}
				}
				return null;
			}
			if(map != null) map.Clear();
			foreach (OpennetPeerNode pn in peers) {
				if(pn == null) continue;
				bool tooOld = pn.IsUnroutableOlderVersion();
				if(pn.IsConnected() && tooOld) {
					// Doesn't count anyway.
					continue;
				}
				NOT_DROP_REASON reason = pn.IsDroppableWithReason(false);
				if(map != null) {
					int x = map.JGet(reason);
					if(x == null)
						map.JPut(reason, 1);
					else
						map.JPut(reason, x+1);
				}
				// Over the limit does not force us to drop TOO OLD peers since they don't count towards the limit.
				if((reason != NOT_DROP_REASON.DROPPABLE) && ((!force) || tooOld)) {
					continue;
				}
				if(logMINOR)
					Logger.Minor(this, "Possibly dropping opennet peer "+pn+" "+
							((connectionType == null) ? "" : ((Java.CurrentTimeMillis() - timeLastDropped.JGet(connectionType))+" ms since last dropped peer of type "+connectionType)));
				pn.SetWasDropped();
				return pn;
			}
			if(addingNode && logMINOR) {
				Logger.Minor(this, "Nothing to drop");
				if(map != null)
					foreach (KeyValuePair<NOT_DROP_REASON, int> entry in map) {
						Logger.Minor(this, ""+entry.GetKey()+" : "+entry.GetValue());
					}
			}
		}
		return null;
	}

	public virtual void OnSuccess(OpennetPeerNode pn) {
	    LinkLengthClass distance = pn.GetLinkLengthClass();
	    LRUQueue<OpennetPeerNode> peersLRU = LruQueue(distance);
		lock (this) {
			foreach (ConnectionType type in ConnectionType.Values())
				successCount.JPut(type, successCount.JGet(type)+1);
			if(peersLRU.JContains(pn)) {
				peersLRU.Push(pn);
				if(logMINOR) Logger.Minor(this, "Opennet peer "+pn+" promoted to top of LRU because of successful request");
				return;
			} else {
				if(logMINOR) Logger.Minor(this, "Success on opennet peer which isn't in the LRU!: "+pn, new Exception("debug"));
				// Re-add it: nasty race condition when we have few peers
			}
		}
		if(!WantPeer(pn, false, false, false, ConnectionType.RECONNECT, distance)) // Start at top as it just succeeded
			node.GetPeers().DisconnectAndRemove(pn, true, false, true);
	}

	public virtual void OnRemove(OpennetPeerNode pn) {
		long now = Java.CurrentTimeMillis();
        LRUQueue<OpennetPeerNode> peersLRU = LruQueue(pn);
		lock (this) {
			peersLRU.JRemove(pn);
			if(pn.IsDroppable(true) && !pn.GrabWasDropped()) {
				if(logMINOR) Logger.Minor(this, "onRemove() for "+pn);
				if(pn.TimeLastConnected(now) > 0) {
					// Don't even add it if it never connected.
					oldPeers.Push(pn);
					while (oldPeers.Size() > MAX_OLD_PEERS)
						oldPeers.Pop();
				}
			}
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual OpennetPeerNode[] GetOldPeers() {
		return oldPeers.ToArrayOrdered(new OpennetPeerNode[oldPeers.Size()]);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual OpennetPeerNode[] GetUnsortedOldPeers() {
		return oldPeers.JToArray<OpennetPeerNode>();
	}

	/**
	 * Add an old opennet node - a node which might try to reconnect, and which we should accept
	 * if we are desperate.
	 * @param pn The node to add to the old opennet nodes LRU.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void AddOldOpennetNode(OpennetPeerNode pn) {
		oldPeers.Push(pn);
	}

	internal virtual string GetOldPeersFilename() {
		return node.NodeDir().File("openpeers-old-"+crypto.GetPortNumber()).ToString();
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual int CountOldOpennetPeers() {
		return oldPeers.Size();
	}

	internal virtual OpennetPeerNode RandomOldOpennetNode() {
		OpennetPeerNode[] nodes = GetUnsortedOldPeers();
		if(nodes.Length == 0) return null;
		return nodes[node.GetRandom().NextInt(nodes.Length)];
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void PurgeOldOpennetPeer(OpennetPeerNode source) {
		oldPeers.JRemove(source);
	}

	public virtual int GetNumberOfConnectedPeersToAimIncludingDarknet() {
		int max = node.GetMaxOpennetPeers();
		if(ENABLE_PEERS_PER_KB_OUTPUT) {
			int obwLimit = node.GetOutputBandwidthLimit();
			int targetPeers = (int)JavaMath.Round(Math.Sqrt(obwLimit * SCALING_CONSTANT / 1000.0));
			if(targetPeers < MIN_PEERS_FOR_SCALING)
				targetPeers = MIN_PEERS_FOR_SCALING;
			targetPeers = AddMorePeersIfSlowPeersCannotSupplyEnoughBandwidthPerConnection(targetPeers);
			// limit to max peers
			targetPeers = Math.Min(MAX_PEERS_FOR_SCALING, targetPeers);
			if(max > targetPeers) {
				max = targetPeers; // Allow user to reduce it.
			}
		}
		return max;
	}

	/**
	 * A fast peer requires inbound bandwidth per connection proportional to the number of target peers.
	 * But a peer with fewer than sqrt(targetPeers) connections does not have enough bandwidth
	 * to support a connection to such a fast peer.
	 *
	 * Therefore a fast peer needs more peers than given by the square-root scaling.
	 *
	 * To calculate the missing bandwidth, we have to make an assumption: How many peers are too slow?
	 * We assume that 50% of the peers have the lowest possible peer count.
	 *
	 * We need targetPeers packets per peer. We assume that half the peers have the minimum peer count.
	 * To stay in the 50% slow nodes model, we assume that half the peers of the slow peer are slow,
	 * the other half are as fast as we are. We receive targetPeers / (minPeers + targetPeers)
	 * of the packages the slow peer receives.
	 *
	 * For each additional peer, we receive one additional packet from fast peers
	 * and receivedFraction * MIN_PEERS_FOR_SCALING * MIN_PEERS_FOR_SCALING from slow peers.
	 *
	 * @param targetPeers the target peers from square root scaling
	 * @return increased estimate to provide enough bandwidth for the fast peer.
	 */
	private int AddMorePeersIfSlowPeersCannotSupplyEnoughBandwidthPerConnection(int targetPeers) {
		double receivedFraction = ((double) targetPeers) / (MIN_PEERS_FOR_SCALING + targetPeers);
		double packetsFromSlowPeer = receivedFraction * MIN_PEERS_FOR_SCALING * MIN_PEERS_FOR_SCALING;
		if (targetPeers <= packetsFromSlowPeer) {
			return targetPeers;
		}
		double missingPacketsPerSlowPeer = targetPeers - packetsFromSlowPeer;
		double missingPackets = ASSUMPTION_50_PERCENT_SLOW_PEERS * targetPeers * missingPacketsPerSlowPeer;
		double additionalPacketsPerAddedPeer = ASSUMPTION_50_PERCENT_SLOW_PEERS * targetPeers + packetsFromSlowPeer;
		// always compensate for the missing packets. The worst nodes to be underused are the fast ones.
		return targetPeers + 1 + (int) (missingPackets / additionalPacketsPerAddedPeer);
	}

	/** Get the target number of opennet peers. Do not call while holding locks. */
	public virtual int GetNumberOfConnectedPeersToAim(LinkLengthClass distance) {
	    if(distance == null) throw new ArgumentException();
	    int target = GetNumberOfConnectedPeersToAim();
	    return distance.GetTargetPeers(target);
	}
	
	public virtual int GetNumberOfConnectedPeersToAim() {
		int max = GetNumberOfConnectedPeersToAimIncludingDarknet();
		return max - node.GetPeers().CountConnectedDarknetPeers();
	}

	public virtual void SendOpennetRef(bool isReply, long uid, PeerNode peer, byte[] noderef, IByteCounter ctr) {
		SendOpennetRef(isReply, uid, peer, noderef, ctr, null);
	}
	
	/**
	 * Send our opennet noderef to a node.
	 * @param isReply If true, send an FNPOpennetConnectReply, else send an FNPOpennetConnectDestination.
	 * @param uid The unique ID of the request chain involved.
	 * @param peer The node to send the noderef to. Not necessarily an OpennetPeerNode, as path 
	 * folding and possibly announcement can pass through darknet.
	 * @param cs The full compressed noderef to send.
	 * @throws NotConnectedException If the peer becomes disconnected while we are trying to send the noderef.
	 */
	public virtual bool SendOpennetRef(bool isReply, long uid, PeerNode peer, byte[] noderef, IByteCounter ctr, IAllSentCallback cb) {
		byte[] padded = new byte[PaddedSize(noderef.Length)];
		if(noderef.Length > padded.Length) {
			Logger.Error(this, "Noderef too big: "+noderef.Length+" bytes");
			return false;
		}
		Array.Copy(noderef, 0, padded, 0, noderef.Length);
		Util.RandomBytes(node.GetFastWeakRandom(), padded, noderef.Length, padded.Length-noderef.Length);
		long xferUID = node.GetRandom().NextLong();
		Message msg2 = isReply ? DMT.CreateFNPOpennetConnectReplyNew(uid, xferUID, noderef.Length, padded.Length) :
			DMT.CreateFNPOpennetConnectDestinationNew(uid, xferUID, noderef.Length, padded.Length);
		peer.SendAsync(msg2, null, ctr);
		return InnerSendOpennetRef(xferUID, padded, peer, ctr, cb);
	}

	/**
	 * Just the actual transfer.
	 * @param xferUID The transfer UID
	 * @param padded The length of the data to transfer.
	 * @param peer The peer to send it to.
	 * @param cb 
	 * @throws NotConnectedException If the peer is not connected, or we lose the connection to the peer,
	 * or it restarts.
	 */
	private bool InnerSendOpennetRef(long xferUID, byte[] padded, PeerNode peer, IByteCounter ctr, IAllSentCallback cb) {
		ByteArrayRandomAccessBuffer raf = new ByteArrayRandomAccessBuffer(padded);
		raf.SetReadOnly();
		PartiallyReceivedBulk prb =
			new PartiallyReceivedBulk(node.GetUSM(), padded.Length, Node.PACKET_SIZE, raf, true);
		try {
			BulkTransmitter bt =
				new BulkTransmitter(prb, peer, xferUID, true, ctr, true, cb);
			return bt.Send();
		} catch (DisconnectedException e) {
			throw new NotConnectedException(e);
		}
	}

	public virtual long StartSendAnnouncementRequest(long uid, PeerNode peer, byte[] noderef, IByteCounter ctr,
			double target, short htl) {
		long xferUID = node.GetRandom().NextLong();
		Message msg = DMT.CreateFNPOpennetAnnounceRequest(uid, xferUID, noderef.Length,
				PaddedSize(noderef.Length), target, htl);
		peer.SendAsync(msg, null, ctr);
		return xferUID;
	}

	public virtual void FinishSentAnnouncementRequest(PeerNode peer, byte[] noderef, IByteCounter ctr,
			long xferUID) {
		byte[] padded = new byte[PaddedSize(noderef.Length)];
		Array.Copy(noderef, 0, padded, 0, noderef.Length);
		Util.RandomBytes(node.GetFastWeakRandom(), padded, noderef.Length, padded.Length-noderef.Length);
		InnerSendOpennetRef(xferUID, padded, peer, ctr, null);
	}

	private int PaddedSize(int length) {
		if(length < PADDED_NODEREF_SIZE) return PADDED_NODEREF_SIZE;
		Logger.Normal(this, "Large noderef: "+length);
		if(length > MAX_OPENNET_NODEREF_LENGTH)
			throw new ArgumentException("Too big noderef: "+length+" limit is "+MAX_OPENNET_NODEREF_LENGTH);
		return ((length >>> 10) + ((length & 1023) == 0 ? 0 : 1)) << 10;
	}

	public virtual void SendAnnouncementReply(long uid, PeerNode peer, byte[] noderef, IByteCounter ctr)
	{
		byte[] padded = new byte[PADDED_NODEREF_SIZE];
		if(noderef.Length > padded.Length) {
			Logger.Error(this, "Noderef too big: "+noderef.Length+" bytes");
			return;
		}
		Array.Copy(noderef, 0, padded, 0, noderef.Length);
		long xferUID = node.GetRandom().NextLong();
		Message msg = DMT.CreateFNPOpennetAnnounceReply(uid, xferUID, noderef.Length,
				padded.Length);
		peer.SendAsync(msg, null, ctr);
		InnerSendOpennetRef(xferUID, padded, peer, ctr, null);
	}

	public partial interface INoderefCallback {
		/** Got a noderef. */
		void GotNoderef(byte[] noderef);
		/** Timed out waiting for a noderef. */
		void TimedOut();
		/** Got an ack - didn't timeout but there won't be a noderef. 
		 * @param timedOutMessage */
		void Acked(bool timedOutMessage);
	}
	
	public partial class SyncNoderefCallback : INoderefCallback {

		internal byte[] returned;
		internal bool finished;
		internal bool timedOut;
		
		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void TimedOut() {
			timedOut = true;
			finished = true;
			Monitor.PulseAll(this);
		}
		
		public virtual void Acked(bool timedOutMessage) {
			GotNoderef(null);
		}
		
		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void GotNoderef(byte[] noderef) {
			returned = noderef;
			finished = true;
			Monitor.PulseAll(this);
		}
		
		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual byte[] WaitForResult() {
			while(!finished)
				try {
					Monitor.Wait(this);
				} catch (ThreadInterruptedException e) {
					// Ignore
				}
			if(timedOut) throw new WaitedTooLongForOpennetNoderefException();
			return returned;
		}
		
	}
	
	public partial class WaitedTooLongForOpennetNoderefException : Exception {
		
	}
	
	/**
	 * Wait for an opennet noderef.
	 * @param isReply If true, wait for an FNPOpennetConnectReply[New], if false wait for an FNPOpennetConnectDestination[New].
	 * @param uid The UID of the parent request.
	 * @return An opennet noderef.
	 */
	public static byte[] WaitForOpennetNoderef(bool isReply, PeerNode source, long uid, IByteCounter ctr, Freenet.Node.Node node) {
		SyncNoderefCallback cb = new SyncNoderefCallback();
		if(logMINOR) Logger.Minor(typeof(OpennetManager), "Waiting for opennet noderef on "+uid+" from "+source+" reply="+isReply);
		WaitForOpennetNoderef(isReply, source, uid, ctr, cb, node);
		return cb.WaitForResult();
	}
	
	public static void WaitForOpennetNoderef(bool isReply, PeerNode source, long uid, IByteCounter ctr, INoderefCallback callback, Freenet.Node.Node node) {
		// FIXME remove back compat code
		MessageFilter mf =
			MessageFilter.Create().SetSource(source).SetField(DMT.UID, uid).
			SetTimeout(RequestSender.OPENNET_TIMEOUT).
			SetType(isReply ? DMT.FNPOpennetConnectReplyNew : DMT.FNPOpennetConnectDestinationNew);
		// Also waiting for an ack
		MessageFilter mfAck =
			MessageFilter.Create().SetSource(source).SetField(DMT.UID, uid).
			SetTimeout(RequestSender.OPENNET_TIMEOUT).SetType(DMT.FNPOpennetCompletedAck);
		// Also waiting for an upstream timed out.
		MessageFilter mfAckTimeout =
			MessageFilter.Create().SetSource(source).SetField(DMT.UID, uid).
			SetTimeout(RequestSender.OPENNET_TIMEOUT).SetType(DMT.FNPOpennetCompletedTimeout);
		
		mf = mfAck.Or(mfAckTimeout.Or(mf));
		try {
			node.GetUSM().AddAsyncFilter(mf, new SlowAsyncMessageFilterCallback_Anon1(callback, ctr, isReply, node, source, uid), ctr);
		} catch (DisconnectedException e) {
			callback.GotNoderef(null);
		}
	}

	internal static byte[] InnerWaitForOpennetNoderef(long xferUID, int paddedLength, int realLength, PeerNode source, bool isReply, long uid, bool sendReject, IByteCounter ctr, Freenet.Node.Node node) {
		byte[] buf = new byte[paddedLength];
		ByteArrayRandomAccessBuffer raf = new ByteArrayRandomAccessBuffer(buf);
		PartiallyReceivedBulk prb = new PartiallyReceivedBulk(node.GetUSM(), buf.Length, Node.PACKET_SIZE, raf, false);
		BulkReceiver br = new BulkReceiver(prb, source, xferUID, ctr);
		if (logMINOR) {
			Logger.Minor(typeof(OpennetManager), "Receiving noderef (reply="+isReply+") as bulk transfer for request uid "+uid+" with transfer "+xferUID+" from "+source);
		}
		if (!br.Receive()) {
			if (source.IsConnected()) {
				string msg = "Failed to receive noderef bulk transfer : "
					+RetrievalException.GetErrString(prb.GetAbortReason())+" : "
					+prb.GetAbortDescription()+" from "+source;
				if (prb.GetAbortReason() != RetrievalException.SENDER_DISCONNECTED) {
					Logger.Warning(typeof(OpennetManager), msg);
				} else {
					Logger.Normal(typeof(OpennetManager), msg);
				}
				if (sendReject) RejectRef(uid, source, DMT.NODEREF_REJECTED_TRANSFER_FAILED, ctr);
			}
			return null;
		}
		byte[] noderef = JavaArrays.CopyOf(buf, realLength);
		return noderef;
	}

	public static void RejectRef(long uid, PeerNode source, int reason, IByteCounter ctr) {
		Message msg = DMT.CreateFNPOpennetNoderefRejected(uid, reason);
		try {
			source.SendAsync(msg, null, ctr);
		} catch (NotConnectedException e) {
			// Ignore
		}
	}

	public static SimpleFieldSet ValidateNoderef(byte[] noderef, int offset, int length, PeerNode from, bool forceOpennetEnabled) {
    	SimpleFieldSet @ref;
		try {
			@ref = PeerNode.CompressedNoderefToFieldSet(noderef, 0, noderef.Length);
		} catch (FSParseException e) {
			Logger.Error(typeof(OpennetManager), "Invalid noderef: "+e, e);
			return null;
		}
		if(forceOpennetEnabled)
			@ref.JPut("opennet", true);

		if(!OpennetPeerNode.ValidateRef(@ref)) {
			Logger.Error(typeof(OpennetManager), "Could not parse opennet noderef from "+from);
			return null;
		}

		if (@ref != null) {
			string identity = @ref.JGet("identity");
			if (identity != null) // N2N_MESSAGE_TYPE_DIFFNODEREF don't have identity
				RegisterKnownIdentity(identity);
		}
		return @ref;
	}

	/** Do an announcement !!
	 * @param target The location to announce to. In 0.7 we don't try to prevent nodes from choosing their
	 * announcement location, because it is easy for them to get the location they want later on anyway,
	 * and we can do a much more effective announcement this way. */
	public virtual void Announce(double target, IAnnouncementCallback cb) {
		AnnounceSender sender = new AnnounceSender(target, this, node, cb, null);
		node.GetExecutor().Execute(sender, "Announcement to "+target);
	}

	public virtual long GetCreationTime() {
		return creationTime;
	}


	private static readonly long MAX_AGE = ((long)(7) * 86400000);
	private static readonly TimeSortedHashtable<string> knownIds = new TimeSortedHashtable<string>();

	private static void RegisterKnownIdentity(string d) {
		if (logMINOR)
			Logger.Minor(typeof(OpennetManager), "Known Id: " + d);
		long now = Java.CurrentTimeMillis();

		lock (knownIds) {
			if(logMINOR) Logger.Minor(typeof(OpennetManager), "Adding Id " + d + " knownIds size " + knownIds.Size());
			knownIds.Push(d, now);
			if(logMINOR) Logger.Minor(typeof(OpennetManager), "Added Id " + d + " knownIds size " + knownIds.Size());
			knownIds.RemoveBefore(now - MAX_AGE);
			if(logMINOR) Logger.Minor(typeof(OpennetManager), "Added and pruned location " + d + " knownIds size " + knownIds.Size());
		}
		if(logMINOR) Logger.Minor(typeof(OpennetManager), "Estimated opennet size(session): " + knownIds.Size());
	}
    //Return the estimated network size based on locations seen after timestamp or for the whole session if -1
	public virtual int GetNetworkSizeEstimate(long timestamp) {
		return knownIds.CountValuesAfter(timestamp);
	}

	public virtual int GetAnnouncementThreshold() {
		return announcer.GetAnnouncementThreshold();
	}

	/** Notification that a peer was disconnected. Query the Announcer,
	 * it may need to rerun. */
	public virtual void OnDisconnect(PeerNode node2) {
		if(announcer != null)
			announcer.MaybeSendAnnouncementOffThread();
	}

	public virtual void DrawOpennetStatsBox(HTMLNode box) {
		HTMLNode table = box.AddChild("table", "border", "0");
		HTMLNode row = table.AddChild("tr");

		row.AddChild("th");
		foreach (ConnectionType type in ConnectionType.Values()) {
			row.AddChild("th", type.Name());
		}

		row = table.AddChild("tr");
		row.AddChild("td", "Connection attempts");
		foreach (ConnectionType type in ConnectionType.Values()) {
			row.AddChild("td", JavaString.ValueOf(connectionAttempts.JGet(type)));
		}

		row = table.AddChild("tr");
		row.AddChild("td", "Connections accepted");
		foreach (ConnectionType type in ConnectionType.Values()) {
			row.AddChild("td", JavaString.ValueOf(connectionAttemptsAdded.JGet(type)));
		}

		row = table.AddChild("tr");
		row.AddChild("td", "Accepted (free slots)");
		foreach (ConnectionType type in ConnectionType.Values()) {
			row.AddChild("td", JavaString.ValueOf(connectionAttemptsAddedPlentySpace.JGet(type)));
		}

		row = table.AddChild("tr");
		row.AddChild("td", "Rejected (per-type grace periods)");
		foreach (ConnectionType type in ConnectionType.Values()) {
			row.AddChild("td", JavaString.ValueOf(connectionAttemptsRejectedByPerTypeEnforcement.JGet(type)));
		}

		row = table.AddChild("tr");
		row.AddChild("td", "Rejected (no droppable peers)");
		foreach (ConnectionType type in ConnectionType.Values()) {
			row.AddChild("td", JavaString.ValueOf(connectionAttemptsRejectedNoPeersDroppable.JGet(type)));
		}

	}

	public virtual bool WaitingForUpdater() {
		return announcer.IsWaitingForUpdater();
	}
	
	public virtual void Reannounce() {
		announcer.Reannounce();
	}

	public virtual void DrawSeedStatsBox(HTMLNode content) {
		seedTracker.DrawSeedStats(content);
	}

	/** Called when a connection completes. If it's an opennet peer, we may need to drop a peer
	 * to make space. If it's a darknet peer, the connection limit for opennet peers may have
	 * decreased so again we may need to drop a peer. */
    public virtual void OnConnectedPeer(PeerNode pn) {
        if(pn is OpennetPeerNode) {
            DropExcessPeers(((OpennetPeerNode)pn).GetLinkLengthClass());
        } else {
            // The peer count target may have decreased, so we may need to drop an opennet peer.
            DropAllExcessPeers();
        }
    }

    public virtual Freenet.Node.Node GetNode() {
        return node;
    }

    public virtual NodeCrypto GetCrypto() {
        return crypto;
    }

    public virtual Announcer GetAnnouncer() {
        return announcer;
    }

    public virtual SeedAnnounceTracker GetSeedTracker() {
        return seedTracker;
    }


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}

	public partial class Comparator_Anon1 : IComparer<OpennetPeerNode> {
	internal OpennetManager outer;

		internal Comparator_Anon1(OpennetManager outer) : base() { this.outer = outer; }

			public virtual int Compare(OpennetPeerNode pn1, OpennetPeerNode pn2) {
				if(pn1 == pn2) return 0;
				long lastSuccess1 = pn1.TimeLastSuccess();
				long lastSuccess2 = pn2.TimeLastSuccess();

				if(lastSuccess1 > lastSuccess2) return 1;
				if(lastSuccess2 > lastSuccess1) return -1;

				bool neverConnected1 = pn1.NeverConnected();
				bool neverConnected2 = pn2.NeverConnected();
				if(neverConnected1 && (!neverConnected2))
					return -1;
				if((!neverConnected1) && neverConnected2)
					return 1;
				// a-b not opposite sign to b-a possible in a corner case (a=0 b=Integer.MIN_VALUE).
				if(pn1.hashCode > pn2.hashCode) return 1;
				else if(pn1.hashCode < pn2.hashCode) return -1;
				Logger.Error(this, "Two OpennetPeerNodes with the same hashcode: "+pn1+" vs "+pn2);
				return Fields.CompareObjectID(pn1, pn2);
			}
		
	}

	public partial class SlowAsyncMessageFilterCallback_Anon1 : ISlowAsyncMessageFilterCallback {
		internal INoderefCallback callback;
		internal IByteCounter ctr;
		internal bool isReply;
		internal Freenet.Node.Node node;
		internal PeerNode source;
		internal long uid;
		internal SlowAsyncMessageFilterCallback_Anon1(INoderefCallback callback, IByteCounter ctr, bool isReply, Freenet.Node.Node node, PeerNode source, long uid) { this.callback = callback; this.ctr = ctr; this.isReply = isReply; this.node = node; this.source = source; this.uid = uid; }

				
				internal bool completed;

				public virtual void OnMatched(Message msg) {
					if (msg.GetSpec() == DMT.FNPOpennetCompletedAck || 
							msg.GetSpec() == DMT.FNPOpennetCompletedTimeout) {
						lock (this) {
							if(completed) return;
							completed = true;
						}
						callback.Acked(msg.GetSpec() == DMT.FNPOpennetCompletedTimeout);
					} else {
						// Noderef bulk transfer
						long xferUID = msg.GetLong(DMT.TRANSFER_UID);
						int paddedLength = msg.GetInt(DMT.PADDED_LENGTH);
						int realLength = msg.GetInt(DMT.NODEREF_LENGTH);
						Complete(InnerWaitForOpennetNoderef(xferUID, paddedLength, realLength, source, isReply, uid, false, ctr, node));
					}
				}

				public virtual bool ShouldTimeout() {
					return false;
				}

				public virtual void OnTimeout() {
					lock (this) {
						if(completed) return;
						completed = true;
					}
					callback.TimedOut();
				}

				public virtual void OnDisconnect(IPeerContext ctx) {
					Complete(null);
				}

				public virtual void OnRestarted(IPeerContext ctx) {
					Complete(null);
				}

				public virtual int GetPriority() {
					return NativeThread.NORM_PRIORITY;
				}
				
				internal virtual void Complete(byte[] buf) {
					lock (this) {
						if(completed) return;
						completed = true;
					}
					callback.GotNoderef(buf);
				}
				
			
	}
}
