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
using Curves = Freenet.Crypt.ECDSA.Curves;
using LocalAddressException = Freenet.IO.Comm.Peer.LocalAddressException;
using PeerLoadStats = Freenet.Node.NodeStats.PeerLoadStats;
using RequestType = Freenet.Node.NodeStats.RequestType;
using RunningRequestsSnapshot = Freenet.Node.NodeStats.RunningRequestsSnapshot;
using ConnectionType = Freenet.Node.OpennetManager.ConnectionType;
using IPeerStatusChangeListener = Freenet.Node.PeerManager.IPeerStatusChangeListener;
using Version = Freenet.Node.Version;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

/**
 * @author amphibian
 *
 * Represents a peer we are connected to. One of the major issues
 * is that we can rekey, or a node can go down and come back up
 * while we are connected to it, and we want to reinitialize the
 * packet numbers when this happens. Hence we separate a lot of
 * code into SessionKey, which handles all communications to and
 * from this peer over the duration of a single key.
 * 
 * LOCKING: Can hold PeerManager and then lock PeerNode. Cannot hold
 * PeerNode and then lock PeerManager.
 */
public abstract partial class PeerNode : IUSKRetrieverCallback, IBasePeerNode, IPeerNodeUnlocked {

	private string lastGoodVersion;
	/**
	 * True if this peer has a build number older than our last-known-good build number.
	 * Note that even if this is true, the node can still be 'connected'.
	 */
	protected internal bool unroutableOlderVersion;
	/**
	 * True if this peer reports that our build number is before their last-known-good build number.
	 * Note that even if this is true, the node can still be 'connected'.
	 */
	protected internal bool unroutableNewerVersion;
	protected internal bool disableRouting;
	protected internal bool disableRoutingHasBeenSetLocally;
	protected internal bool disableRoutingHasBeenSetRemotely;
	/*
	* Buffer of Ni,Nr,g^i,g^r,ID
	*/
	private byte[] jfkBuffer;
	//TODO: sync ?

	protected internal byte[] jfkKa;
	protected internal byte[] incommingKey;
	protected internal byte[] jfkKe;
	protected internal byte[] outgoingKey;
	protected internal byte[] jfkMyRef;
	protected internal byte[] hmacKey;
	protected internal byte[] ivKey;
	protected internal byte[] ivNonce;
	protected internal int ourInitialSeqNum;
	protected internal int theirInitialSeqNum;
	protected internal int ourInitialMsgID;
	protected internal int theirInitialMsgID;
	// The following is used only if we are the initiator

	protected internal long jfkContextLifetime = 0;
	/** My low-level address for SocketManager purposes */
	private Peer detectedPeer;
	/** My OutgoingPacketMangler i.e. the object which encrypts packets sent to this node */
	private readonly IOutgoingPacketMangler outgoingMangler;
	/**
	 * Advertised addresses
	 *
	 * @deprecated Use {@link #getNominalPeer()} instead
	 */
	protected internal IList<Peer> nominalPeer;
	/** The PeerNode's report of our IP address */
	private Peer remoteDetectedPeer;
	/** Is this a testnet node? */
	public readonly bool testnetEnabled;
	/** Packets sent/received on the current preferred key */
	private SessionKey currentTracker;
	/** Previous key - has a separate packet number space */
	private SessionKey previousTracker;
	/** When did we last rekey (promote the unverified tracker to new) ? */
	private long timeLastRekeyed;
	/** How much data did we send with the current tracker ? */
	private long totalBytesExchangedWithCurrentTracker = 0;
	/** Are we rekeying ? */
	private bool isRekeying;
	/** Unverified tracker - will be promoted to currentTracker if
	* we receive packets on it
	*/
	private SessionKey unverifiedTracker;
	/** When did we last send a packet? */
	private long timeLastSentPacket;
	/** When did we last receive a packet? */
	private long timeLastReceivedPacket;
	/** When did we last receive a non-auth packet? */
	private long timeLastReceivedDataPacket;
	/** When did we last receive an ack? */
	private long timeLastReceivedAck;
	/** When was isRoutingCompatible() last true? */
	private long timeLastRoutable;
	/** Time added or restarted (reset on startup unlike peerAddedTime) */
	private long timeAddedOrRestarted;
	
	private long countSelectionsSinceConnected = 0;
	// 30%; yes it's alchemy too! and probably *way* too high to serve any purpose
	public const int SELECTION_PERCENTAGE_WARNING = 30;
	// Minimum number of routable peers to have for the selection code to have any effect
	public const int SELECTION_MIN_PEERS = 5;

	/** Is the peer connected? If currentTracker == null then we have no way to send packets 
	 * (though we may be able to receive them on the other trackers), and are disconnected. So we
	 * MUST set isConnected to false when currentTracker = null, but the other way around isn't
	 * always true. LOCKING: Locks itself, safe to read atomically, however we should take (this) 
	 * when setting it. */
	private readonly BooleanLastTrueTracker isConnected;
	
	// FIXME use a BooleanLastTrueTracker. Be careful as isRoutable() depends on more than this flag!
	private bool isRoutable;

	/** Used by maybeOnConnect */
	private bool wasDisconnected;
	
	/** Were we removed from the routing table? 
	 * Used as a cache to avoid accessing PeerManager if not needed. */
	private bool removed;
	
	/**
	* ARK fetcher.
	*/
	private USKRetriever arkFetcher;
	/** My ARK SSK public key; edition is the next one, not the current one,
	* so this is what we want to fetch. */
	private USK myARK;
	/** Number of handshake attempts since last successful connection or ARK fetch */
	private int handshakeCount;
	/** After this many failed handshakes, we start the ARK fetcher. */
	private const int MAX_HANDSHAKE_COUNT = 2;
	internal PeerLocation location;
	/** Node "identity". This is a random 32 byte block of data, which may be derived from the 
	 * node's public key. It cannot be changed, and is only used for the outer keyed obfuscation 
	 * on connection setup packets in FNPPacketMangler. */
	internal byte[] identity;
	internal string identityAsBase64String;
	/** Hash of node identity. Used in setup key. */
	internal byte[] identityHash;
	/** Hash of hash of node identity. Used in setup key. */
	internal byte[] identityHashHash;
	/** Semi-unique ID used to help in mapping the network (see the code that uses it). Note this is for diagnostic
	* purposes only and should be removed along with the code that uses it eventually - FIXME */
	internal long swapIdentifier;
	/** Negotiation types supported */
	internal int[] negTypes;
	/** Integer hash of the peer's public key. Used as hashCode(). */
	internal int hashCode;
	/** The Node we serve */
	internal Freenet.Node.Node node;
	/** The PeerManager we serve */
	internal PeerManager peers;
	/** MessageItem's to send ASAP.
	 * LOCKING: Lock on self, always take that lock last. Sometimes used inside PeerNode.this lock. */
	private readonly PeerMessageQueue messageQueue;
	/** When did we last receive a SwapRequest? */
	private long timeLastReceivedSwapRequest;
	/** Average interval between SwapRequest's */
	private readonly IRunningAverage swapRequestsInterval;
	/** When did we last receive a probe request? */
	private long timeLastReceivedProbeRequest;
	/** Average interval between probe requests */
	private readonly IRunningAverage probeRequestsInterval;
	/** Should we decrement HTL when it is at the maximum?
	* This decision is made once per node to prevent giving
	* away information that can make correlation attacks much
	* easier.
	*/
	internal bool decrementHTLAtMaximum;
	/** Should we decrement HTL when it is at the minimum (1)? */
	internal bool decrementHTLAtMinimum;

	/** Time at which we should send the next handshake request */
	protected internal long sendHandshakeTime;
	/** Version of the node */
	private string version;
	/** Total bytes received since startup */
	private long totalInputSinceStartup;
	/** Total bytes sent since startup */
	private long totalOutputSinceStartup;
	/** Peer node public key; changing this means new noderef */
	public readonly ECPublicKey peerECDSAPubKey;
    /** FIXME: Used by the N2NChat plugin because the getter is protected! */
	public readonly byte[] peerECDSAPubKeyHash;
	private bool isSignatureVerificationSuccessfull;
	/** Incoming setup key. Used to decrypt incoming auth packets.
	* Specifically: K_node XOR H(setupKey).
	*/
	internal byte[] incomingSetupKey;
	/** Outgoing setup key. Used to encrypt outgoing auth packets.
	* Specifically: setupKey XOR H(K_node).
	*/
	internal byte[] outgoingSetupKey;
	/** Incoming setup cipher (see above) */
	internal IBlockCipher incomingSetupCipher;
	/** Outgoing setup cipher (see above) */
	internal IBlockCipher outgoingSetupCipher;
	/** Anonymous-connect cipher. This is used in link setup if
	 * we are trying to get a connection to this node even though
	 * it doesn't know us, e.g. as a seednode. */
	internal IBlockCipher anonymousInitiatorSetupCipher;
	/** The context object for the currently running negotiation. */
	private KeyAgreementSchemeContext ctx;
	/** The other side's boot ID. This is a random number generated
	* at startup. LOCKING: It is far too dangerous to hold the main (this) lock while accessing 
	* bootID given that we ask for it in the messaging code and so on. This is essentially a "the 
	* other side restarted" flag, so there isn't really a consistency issue with the rest of 
	* PeerNode. So it's okay to effectively use a separate lock for it. */
	private readonly AtomicLong bootID;
	/** Our boot ID. This is set to a random number on startup, and then reset whenever
	 * we dump the in-flight messages and call disconnected() on their clients, i.e.
	 * whenever we call disconnected(true, ...) */
	private long myBootID;
	/** myBootID at the time of the last successful completed handshake. */
	private long myLastSuccessfulBootID;

	/** If true, this means last time we tried, we got a bogus noderef */
	private bool bogusNoderef;
	/** The time at which we last completed a connection setup. */
	private long connectedTime;
	/** The status of this peer node in terms of Node.PEER_NODE_STATUS_* */
	public int peerNodeStatus = PeerManager.PEER_NODE_STATUS_DISCONNECTED;

	/** Holds a String-Long pair that shows which message types (as name) have been send to this peer. */
	private readonly Dictionary<string, long> localNodeSentMessageTypes = new Dictionary<string, long>();
	/** Holds a String-Long pair that shows which message types (as name) have been received by this peer. */
	private readonly Dictionary<string, long> localNodeReceivedMessageTypes = new Dictionary<string, long>();

	/** Hold collected IP addresses for handshake attempts, populated by DNSRequestor */
	private Peer[] handshakeIPs;
	/** The last time we attempted to update handshakeIPs */
	private long lastAttemptedHandshakeIPUpdateTime;
	/** True if we have never connected to this peer since it was added to this node */
	protected internal bool neverConnected;
	/** When this peer was added to this node.
	 * This is used differently by opennet and darknet nodes.
	 * Darknet nodes clear it after connecting but persist it across restarts, and clear it on restart unless the peer has never connected, or if it is more than 30 days ago.
	 * Opennet nodes clear it after the post-connect grace period elapses, and don't persist it across restarts.
	 */
	protected internal long peerAddedTime = 1;
	/** Average proportion of requests which are rejected or timed out */
	private readonly TimeDecayingRunningAverage pRejected;

	/** Bytes received at/before startup */
	private readonly long bytesInAtStartup;
	/** Bytes sent at/before startup */
	private readonly long bytesOutAtStartup;

	/** Times had routable connection when checked */
	private long hadRoutableConnectionCount;
	/** Times checked for routable connection */
	private long routableConnectionCheckCount;
	/** Delta between our clock and his clock (positive = his clock is fast, negative = our clock is fast) */
	private long clockDelta;
	/** Percentage uptime of this node, 0 if they haven't said */
	private byte uptime;

	/** If the clock delta is more than this constant, we don't talk to the node. Reason: It may not be up to date,
	* it will have difficulty resolving date-based content etc. */
	private static readonly long MAX_CLOCK_DELTA = ((long)(1) * 86400000);
	/** 1 hour after the node is disconnected, if it is still disconnected and hasn't connected in that time,
	 * clear the message queue */
	private static readonly long CLEAR_MESSAGE_QUEUE_AFTER = ((long)(1) * 3600000);
	/** A WeakReference to this object. Can be taken whenever a node object needs to refer to this object for a
	 * long time, but without preventing it from being GC'ed. */
	internal WeakReference<PeerNode> myRef;
	/** The node is being disconnected, but it may take a while. */
	private bool disconnecting;
	/** When did we last disconnect? Not Disconnected because a discrete event */
	internal long timeLastDisconnect;
	/** Previous time of disconnection */
	internal long timePrevDisconnect;

	// Burst-only mode
	/** True if we are currently sending this peer a burst of handshake requests */
	private bool isBursting;
	/** Number of handshake attempts (while in ListenOnly mode) since the beginning of this burst */
	private int listeningHandshakeBurstCount;
	/** Total number of handshake attempts (while in ListenOnly mode) to be in this burst */
	private int listeningHandshakeBurstSize;

	/** The set of the listeners that needs to be notified when status changes. It uses WeakReference, so there is no need to deregister*/
	private readonly WeakHashSet<PeerManager.IPeerStatusChangeListener> listeners = JavaCollections.SynchronizedSet(new WeakHashSet<IPeerStatusChangeListener>());

	// NodeCrypto for the relevant node reference for this peer's type (Darknet or Opennet at this time))
	protected internal readonly NodeCrypto crypto;

	/**
	 * Some alchemy we use in PeerNode.shouldBeExcludedFromPeerList()
	 */
	public static readonly long BLACK_MAGIC_BACKOFF_PRUNING_TIME = ((long)(5) * 60000);
	public static readonly double BLACK_MAGIC_BACKOFF_PRUNING_PERCENTAGE = 0.9;

	/**
	 * For FNP link setup:
	 *  The initiator has to ensure that nonces send back by the
	 *  responder in message2 match what was chosen in message 1
	 */
	protected internal readonly JavaLinkedList<byte[]> jfkNoncesSent = new JavaLinkedList<byte[]>();
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(PeerNode));
	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(PeerNode));

	private static readonly bool __staticInit1 = StaticInit1();

	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;

	}

	private IPacketFormat packetFormat;

	/**
	 * Non-cryptographic random source scoped to this PeerNode. Thread-safe.
	 */
	protected internal readonly JavaRandom random;
	
	protected internal SimpleFieldSet fullFieldSet;

	protected internal virtual bool IgnoreLastGoodVersion() {
		return false;
	}

	/**
	* Create a PeerNode from a SimpleFieldSet containing a
	* node reference for one. Does not add self to PeerManager.
	* @param fs The node reference to parse.
	* @param node2 The running Node we are part of.
	* @param fromLocal True if the noderef was read from the stored peers file and can contain
	* local metadata, and won't be signed. Otherwise, it is a new node reference from elsewhere,
	* should not contain metadata, and will be signed. 
	* @throws PeerTooOldException If the peer is so old that it can no longer be parsed, e.g. 
	* because it hasn't been connected since the last major crypto change. */
	public PeerNode(SimpleFieldSet fs, Freenet.Node.Node node2, NodeCrypto crypto, bool fromLocal) 
	                { this.detectedPeer = null; this.isRekeying = false; this.wasDisconnected = true; this.firstHandshake = true; this.resendByteCounter = Anon.Of(new Anon_ByteCounter(), __a => { __a.receivedBytes_ = (x) => {
			// Ignore
		}; __a.sentBytes_ = (x) => {
			lock (this) {
				resendBytesSent += x;
			}
			node.GetNodeStats().resendByteCounter.SentBytes(x);
		}; __a.sentPayload_ = (x) => {
			// Ignore
		}; }); this.outputLoadTrackerRealTime = new OutputLoadTracker(this, true); this.outputLoadTrackerBulk = new OutputLoadTracker(this, false);
		bool noSig = false;
		if(fromLocal || FromAnonymousInitiator()) noSig = true;
		myRef = new WeakReference<PeerNode>(this);
		this.checkStatusAfterBackoff = new PeerNodeBackoffStatusChecker(myRef);
		this.outgoingMangler = crypto.GetPacketMangler();
		this.node = node2;
		this.crypto = crypto;
		; // Assert(crypto.IsOpennet() == IsOpennetForNoderef())
		this.random = node.CreateRandom();
		this.peers = node.GetPeers();
		this.backedOffPercent = new TimeDecayingRunningAverage(0.0, 180000, 0.0, 1.0, node);
		this.backedOffPercentRT = new TimeDecayingRunningAverage(0.0, 180000, 0.0, 1.0, node);
		this.backedOffPercentBulk = new TimeDecayingRunningAverage(0.0, 180000, 0.0, 1.0, node);
		this.myBootID = node2.GetBootId();
		this.bootID = new AtomicLong();
		version = fs.JGet("version");
		Version.SeenVersion(version);
		try {
			simpleVersion = Version.GetArbitraryBuildNumber(version);
		} catch (VersionParseException e2) {
			throw new FSParseException("Invalid version "+version+" : "+e2);
		}
		string locationString = fs.JGet("location");

		location = new PeerLocation(locationString);
		
		disableRouting = disableRoutingHasBeenSetLocally = false;
		disableRoutingHasBeenSetRemotely = false; // Assume so

		lastGoodVersion = fs.JGet("lastGoodVersion");
		UpdateVersionRoutablity();

		testnetEnabled = fs.GetBoolean("testnet", false);
		if(testnetEnabled) {
			string err = "Ignoring incompatible testnet node " + fs.ToOrderedString();
			Logger.Error(this, err);
			throw new PeerParseException(err);
		}

		negTypes = fs.GetIntArray("auth.negTypes");
		if(negTypes == null || negTypes.Length == 0) {
			if(FromAnonymousInitiator())
				negTypes = outgoingMangler.SupportedNegTypes(false); // Assume compatible. Anonymous initiator = short-lived, and we already connected so we know we are.
			else
				throw new FSParseException("No negTypes!");
		}

		if(fs.GetBoolean("opennet", false) != IsOpennetForNoderef())
			throw new FSParseException("Trying to parse a darknet peer as opennet or an opennet peer as darknet isOpennet="+IsOpennetForNoderef()+" boolean = "+fs.GetBoolean("opennet", false)+" string = \""+fs.JGet("opennet")+"\"");

		/* Read the ECDSA key material for the peer */
		SimpleFieldSet sfs = fs.Subset("ecdsa.P256");
		if(sfs == null) {
		    JavaDate gc = new JavaDate(new DateTimeOffset(2013, 7, 20, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds());
		    throw new PeerTooOldException("No ECC support", 1449, gc);
		}
		byte[] pub;
		try {
			pub = Base64.Decode(sfs.JGet("pub"));
		} catch (IllegalBase64Exception e) {
			Logger.Error(this, "Caught " + e + " parsing ECC pubkey", e);
			throw new FSParseException(e);
		}
		if (pub.Length > ECDSA.Curves.P256.modulusSize)
			throw new FSParseException("ecdsa.P256.pub is not the right size!");
		ECPublicKey key = ECDSA.GetPublicKey(pub, ECDSA.Curves.P256);
		if(key == null)
			throw new FSParseException("ecdsa.P256.pub is invalid!");
		this.peerECDSAPubKey = key;
		peerECDSAPubKeyHash = SHA256.Digest(peerECDSAPubKey.GetEncoded());

		if(noSig || VerifyReferenceSignature(fs)) {
			this.isSignatureVerificationSuccessfull = true;
		}

		// Identifier

			string identityString = fs.JGet("identity");
			if(identityString == null && IsDarknet())
				throw new PeerParseException("No identity!");
			try {
				if(identityString != null) {
					identity = Base64.Decode(identityString);
				} else {
					// We might be talking to a pre-1471 node
					// We need to generate it from the DSA key
					sfs = fs.Subset("dsaPubKey");
					identity = SHA256.Digest(DSAPublicKey.Create(sfs, Global.DSAgroupBigA).AsBytes());
				}
			} catch (Exception e) when (e is FormatException || e is IllegalBase64Exception) {
				throw new FSParseException(e);
			}

		if(identity == null)
			throw new FSParseException("No identity");
		identityAsBase64String = Base64.Encode(identity);
		identityHash = SHA256.Digest(identity);
		identityHashHash = SHA256.Digest(identityHash);
		swapIdentifier = Fields.BytesToLong(identityHashHash);
		hashCode = Fields.HashCode(peerECDSAPubKeyHash);

		// Setup incoming and outgoing setup ciphers
		byte[] nodeKey = crypto.GetIdentityHash();
		byte[] nodeKeyHash = crypto.GetIdentityHashHash();

		int digestLength = SHA256.GetDigestLength();
		incomingSetupKey = new byte[digestLength];
		for(int i = 0; i < incomingSetupKey.Length; i++)
			incomingSetupKey[i] = (byte) (nodeKey[i] ^ identityHashHash[i]);
		outgoingSetupKey = new byte[digestLength];
		for(int i = 0; i < outgoingSetupKey.Length; i++)
			outgoingSetupKey[i] = (byte) (nodeKeyHash[i] ^ identityHash[i]);
		if(logMINOR)
			Logger.Minor(this, "Keys:\nIdentity:  " + HexUtil.BytesToHex(crypto.GetMyIdentity()) +
				"\nThisIdent: " + HexUtil.BytesToHex(identity) +
				"\nNode:      " + HexUtil.BytesToHex(nodeKey) +
				"\nNode hash: " + HexUtil.BytesToHex(nodeKeyHash) +
				"\nThis:      " + HexUtil.BytesToHex(identityHash) +
				"\nThis hash: " + HexUtil.BytesToHex(identityHashHash));

		try {
			incomingSetupCipher = new Rijndael(256, 256);
			incomingSetupCipher.Initialize(incomingSetupKey);
			outgoingSetupCipher = new Rijndael(256, 256);
			outgoingSetupCipher.Initialize(outgoingSetupKey);
			anonymousInitiatorSetupCipher = new Rijndael(256, 256);
			anonymousInitiatorSetupCipher.Initialize(identityHash);
		} catch(UnsupportedCipherException e1) {
			Logger.Error(this, "Caught: " + e1);
			throw new Exception(e1.Message, e1);
		}

		nominalPeer = new List<Peer>();
		try {
			string[] physical = fs.GetAll("physical.udp");
			if(physical == null) {
				// Leave it empty
			} else {
				foreach (string phys in physical) {
					Peer p;
					try {
						p = new Peer(phys, true, true);
					} catch(HostnameSyntaxException e) {
						if(fromLocal)
							Logger.Error(this, "Invalid hostname or IP Address syntax error while parsing peer reference in local peers list: " + phys);
						Console.Error.WriteLine("Invalid hostname or IP Address syntax error while parsing peer reference: " + phys);
						continue;
					} catch (PeerParseException e) {
						if(fromLocal)
							Logger.Error(this, "Invalid hostname or IP Address syntax error while parsing peer reference in local peers list: " + phys);
						Console.Error.WriteLine("Invalid hostname or IP Address syntax error while parsing peer reference: " + phys);
						continue;
					} catch (UnknownHostException e) {
						if(fromLocal)
							Logger.Error(this, "Invalid hostname or IP Address syntax error while parsing peer reference in local peers list: " + phys);
						Console.Error.WriteLine("Invalid hostname or IP Address syntax error while parsing peer reference: " + phys);
						continue;
					}
					if(!nominalPeer.JContains(p))
						nominalPeer.JAdd(p);
				}
			}
		} catch(Exception e1) {
			throw new FSParseException(e1);
		}
		if(nominalPeer.JIsEmpty()) {
			Logger.Normal(this, "No IP addresses found for identity '" + identityAsBase64String + "', possibly at location '" + location + ": " + UserToString());
		}
		UpdateShortToString();

		// Don't create trackers until we have a key
		currentTracker = null;
		previousTracker = null;

		timeLastSentPacket = -1;
		timeLastReceivedPacket = -1;
		timeLastReceivedSwapRequest = -1;
		timeLastRoutable = -1;
		timeAddedOrRestarted = Java.CurrentTimeMillis();

		swapRequestsInterval = new SimpleRunningAverage(50, Node.MIN_INTERVAL_BETWEEN_INCOMING_SWAP_REQUESTS);
		probeRequestsInterval = new SimpleRunningAverage(50, Node.MIN_INTERVAL_BETWEEN_INCOMING_PROBE_REQUESTS);

		messageQueue = new PeerMessageQueue(random);

		decrementHTLAtMaximum = random.NextFloat() < Node.DECREMENT_AT_MAX_PROB;
		decrementHTLAtMinimum = random.NextFloat() < Node.DECREMENT_AT_MIN_PROB;

		pingNumber = random.NextLong();

		// A SimpleRunningAverage would be a bad choice because it would cause oscillations.
		// So go for a filter.
		pingAverage =
			// Short average otherwise we will reject for a *REALLY* long time after any spike.
			new TimeDecayingRunningAverage(1, ((long)(30) * 1000), 0, NodePinger.CRAZY_MAX_PING_TIME, node);

		// TDRA for probability of rejection
		pRejected =
			new TimeDecayingRunningAverage(0, ((long)(4) * 60000), 0.0, 1.0, node);

		// ARK stuff.

		ParseARK(fs, true, false);

		// Now for the metadata.
		// The metadata sub-fieldset contains data about the node which is not part of the node reference.
		// It belongs to this node, not to the node being described.
		// Therefore, if we are parsing a remotely supplied ref, ignore it.

		long now = Java.CurrentTimeMillis();
		if(fromLocal) {

			SimpleFieldSet metadata = fs.Subset("metadata");

			if(metadata != null) {
				
				location.SetPeerLocations(fs.GetAll("peersLocation"));
				
				// Don't be tolerant of nonexistant domains; this should be an IP address.
				Peer p;
				try {
					string detectedUDPString = metadata.JGet("detected.udp");
					p = null;
					if(detectedUDPString != null)
						p = new Peer(detectedUDPString, false);
				} catch(UnknownHostException e) {
					p = null;
					Logger.Error(this, "detected.udp = " + metadata.JGet("detected.udp") + " - " + e, e);
				} catch(PeerParseException e) {
					p = null;
					Logger.Error(this, "detected.udp = " + metadata.JGet("detected.udp") + " - " + e, e);
				}
				if(p != null)
					detectedPeer = p;
				UpdateShortToString();
				timeLastReceivedPacket = metadata.GetLong("timeLastReceivedPacket", -1);
				long timeLastConnected = metadata.GetLong("timeLastConnected", -1);
				timeLastRoutable = metadata.GetLong("timeLastRoutable", -1);
				if(timeLastConnected < 1 && timeLastReceivedPacket > 1)
					timeLastConnected = timeLastReceivedPacket;
				isConnected = new BooleanLastTrueTracker(timeLastConnected);
				if(timeLastRoutable < 1 && timeLastReceivedPacket > 1)
					timeLastRoutable = timeLastReceivedPacket;
				peerAddedTime = metadata.GetLong("peerAddedTime",
						0 // missing peerAddedTime is normal: Not only do exported refs not include it, opennet peers don't either.
						);
				neverConnected = metadata.GetBoolean("neverConnected", false);
				MaybeClearPeerAddedTimeOnRestart(now);
				hadRoutableConnectionCount = metadata.GetLong("hadRoutableConnectionCount", 0);
				routableConnectionCheckCount = metadata.GetLong("routableConnectionCheckCount", 0);
			} else {
				isConnected = new BooleanLastTrueTracker();
			}
		} else {
			isConnected = new BooleanLastTrueTracker();
			neverConnected = true;
			peerAddedTime = now;
		}
		// populate handshakeIPs so handshakes can start ASAP
		lastAttemptedHandshakeIPUpdateTime = 0;

		listeningHandshakeBurstCount = 0;
		listeningHandshakeBurstSize = Node.MIN_BURSTING_HANDSHAKE_BURST_SIZE
			+ random.NextInt(Node.RANDOMIZED_BURSTING_HANDSHAKE_BURST_SIZE);

		if(IsBurstOnly()) {
			Logger.Minor(this, "First BurstOnly mode handshake in "+(sendHandshakeTime - now)+"ms for "+ShortToString()+" (count: "+listeningHandshakeBurstCount+", size: "+listeningHandshakeBurstSize+ ')');
		}

		if(fromLocal)
			InnerCalcNextHandshake(false, false, now); // Let them connect so we can recognise we are NATed

		else
			sendHandshakeTime = now;  // Be sure we're ready to handshake right away

		bytesInAtStartup = fs.GetLong("totalInput", 0);
		bytesOutAtStartup = fs.GetLong("totalOutput", 0);
		
		if(fromLocal) {
			SimpleFieldSet f = fs.Subset("full");
			if(fullFieldSet == null && f != null)
				fullFieldSet = f;
		}
		// If we got here, odds are we should consider writing to the peer-file
		WritePeers();
		
	// status may have changed from PEER_NODE_STATUS_DISCONNECTED to PEER_NODE_STATUS_NEVER_CONNECTED
	}

	/** @return True if the node has just connected and given us a noderef, and we did not know 
	 * it beforehand. This makes it a temporary connection. At the moment this only happens on 
	 * seednodes. */
	protected internal virtual bool FromAnonymousInitiator() {
	    return false;
	}

	internal abstract bool DontKeepFullFieldSet();

	protected internal abstract void MaybeClearPeerAddedTimeOnRestart(long now);

	private bool ParseARK(SimpleFieldSet fs, bool onStartup, bool forDiffNodeRef) {
		USK ark = null;
		long arkNo = 0;
		try {
			string arkPubKey = fs.JGet("ark.pubURI");
			arkNo = fs.GetLong("ark.number", -1);
			if(arkPubKey == null && arkNo <= -1) {
				// ark.pubURI and ark.number are always optional as a pair
				return false;
			} else if(arkPubKey != null && arkNo > -1) {
				if(onStartup) arkNo++;
				// this is the number of the ref we are parsing.
				// we want the number of the next edition.
				// on startup we want to fetch the old edition in case there's been a corruption.
				FreenetURI uri = new FreenetURI(arkPubKey);
				ClientSSK ssk = new ClientSSK(uri);
				ark = new USK(ssk, arkNo);
			} else if(forDiffNodeRef && arkPubKey == null && myARK != null && arkNo > -1) {
				// get the ARK URI from the previous ARK and the edition from the SFS
				ark = myARK.Copy(arkNo);
			} else if(forDiffNodeRef && arkPubKey != null && myARK != null && arkNo <= -1) {
				// the SFS must contain an edition if it contains a arkPubKey
				Logger.Error(this, "Got a differential node reference from " + this + " with an arkPubKey but no ARK edition");
				return false;
			} else return false;
		} catch(MalformedURLException e) {
			Logger.Error(this, "Couldn't parse ARK info for " + this + ": " + e, e);
		} catch(FormatException e) {
			Logger.Error(this, "Couldn't parse ARK info for " + this + ": " + e, e);
		}

		lock (this) {
			if(ark != null) {
				if((myARK == null) || ((myARK != ark) && !myARK.JEquals(ark))) {
					myARK = ark;
					return true;
				}
			}
		}
		return false;
	}

	/**
	* Get my low-level address. This is the address that packets have been received from from this node.
	*
	* Normally this is the address that packets have been received from from this node.
	* However, if ignoreSourcePort is set, we will search for a similar address with a different port
	* number in the node reference.
	*/
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual Peer GetPeer() {
		if (detectedPeer == null && !nominalPeer.JIsEmpty()) {
			SortNominalPeer();
			detectedPeer = nominalPeer.JGet(0);
			UpdateShortToString();
		}
		return detectedPeer;
	}

	private void SortNominalPeer() {
		nominalPeer.JSort(Peer.PEER_COMPARATOR);
	}

	public virtual IList<Peer> GetNominalPeer() {
		return nominalPeer;
	}

	/**
	* Returns an array with the advertised addresses and the detected one
	*/
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] protected internal virtual Peer[] GetHandshakeIPs() {
		return handshakeIPs;
	}

	private string HandshakeIPsToString() {
		Peer[] localHandshakeIPs;
		lock (this) {
			localHandshakeIPs = handshakeIPs;
		}
		JavaArrays.Sort(localHandshakeIPs, Peer.PEER_COMPARATOR);
		if(localHandshakeIPs == null)
			return "null";
		StringBuilder toOutputString = new StringBuilder(1024);
		toOutputString.Append("[ ");
		if (localHandshakeIPs.Length != 0) {
			foreach (Peer localHandshakeIP in localHandshakeIPs) {
				if(localHandshakeIP == null) {
					toOutputString.Append("null, ");
					continue;
				}
				toOutputString.Append('\'');
				// Actually do the DNS request for the member Peer of localHandshakeIPs
				toOutputString.Append(localHandshakeIP.GetAddress(false));
				toOutputString.Append('\'');
				toOutputString.Append(", ");
			}
			// assert(toOutputString.length() >= 2) -- always true as localHandshakeIPs.length != 0
			// remove last ", "
			toOutputString.JDeleteCharAt(toOutputString.Length-1);
			toOutputString.JDeleteCharAt(toOutputString.Length-1);
		}
		toOutputString.Append(" ]");
		return toOutputString.ToString();
	}

	/**
	* Do the maybeUpdateHandshakeIPs DNS requests, but only if ignoreHostnames is false
	* This method should only be called by maybeUpdateHandshakeIPs.
	* Also removes dupes post-lookup.
	*/
	private Peer[] UpdateHandshakeIPs(Peer[] localHandshakeIPs, bool ignoreHostnames) {
		foreach (Peer localHandshakeIP in localHandshakeIPs) {
			if(ignoreHostnames) {
				// Don't do a DNS request on the first cycle through PeerNodes by DNSRequest
				// upon startup (I suspect the following won't do anything, but just in case)
				if(logMINOR)
					Logger.Debug(this, "updateHandshakeIPs: calling getAddress(false) on Peer '" + localHandshakeIP + "' for " + ShortToString() + " (" + ignoreHostnames + ')');
				localHandshakeIP.GetAddress(false);
			} else {
				// Actually do the DNS request for the member Peer of localHandshakeIPs
				if(logMINOR)
					Logger.Debug(this, "updateHandshakeIPs: calling getHandshakeAddress() on Peer '" + localHandshakeIP + "' for " + ShortToString() + " (" + ignoreHostnames + ')');
				localHandshakeIP.GetHandshakeAddress();
			}
		}
		return JavaArrays.Stream(localHandshakeIPs).Distinct().ToArray();
	}

	/**
	* Do occasional DNS requests, but ignoreHostnames should be true
	* on PeerNode construction
	*/
	public virtual void MaybeUpdateHandshakeIPs(bool ignoreHostnames) {
		long now = Java.CurrentTimeMillis();
		Peer localDetectedPeer = null;
		lock (this) {
			localDetectedPeer = GetPeer();
			if((now - lastAttemptedHandshakeIPUpdateTime) < ((long)(5) * 60000)) {
				//Logger.minor(this, "Looked up recently (localDetectedPeer = "+localDetectedPeer + " : "+((localDetectedPeer == null) ? "" : localDetectedPeer.getAddress(false).toString()));
				return;
			}
			// We want to come back right away for DNS requesting if this is our first time through
			if(!ignoreHostnames)
				lastAttemptedHandshakeIPUpdateTime = now;
		}
		if(logMINOR)
			Logger.Minor(this, "Updating handshake IPs for peer '" + ShortToString() + "' (" + ignoreHostnames + ')');
		Peer[] myNominalPeer;

		// Don't synchronize while doing lookups which may take a long time!
		lock (this) {
			myNominalPeer = nominalPeer.JToArray<Peer>();
		}

		Peer[] localHandshakeIPs;
		if(myNominalPeer.Length == 0) {
			if(localDetectedPeer == null) {
				lock (this) {
					handshakeIPs = null;
				}
				if(logMINOR)
					Logger.Minor(this, "1: maybeUpdateHandshakeIPs got a result of: " + HandshakeIPsToString());
				return;
			}
			localHandshakeIPs = new Peer[]{localDetectedPeer};
			localHandshakeIPs = UpdateHandshakeIPs(localHandshakeIPs, ignoreHostnames);
			lock (this) {
				handshakeIPs = localHandshakeIPs;
			}
			if(logMINOR)
				Logger.Minor(this, "2: maybeUpdateHandshakeIPs got a result of: " + HandshakeIPsToString());
			return;
		}

		// Hack for two nodes on the same IP that can't talk over inet for routing reasons
		FreenetInetAddress localhost = node.GetFreenetLocalhostAddress();
		Peer[] nodePeers = outgoingMangler.GetPrimaryIPAddress();

		IList<Peer> localPeers = null;
		lock (this) {
			localPeers = new List<Peer>(nominalPeer);
		}

		bool addedLocalhost = false;
		Peer detectedDuplicate = null;
		foreach (Peer p in myNominalPeer) {
			if(p == null)
				continue;
			if(localDetectedPeer != null) {
				if((p != localDetectedPeer) && p.JEquals(localDetectedPeer)) {
					// Equal but not the same object; need to update the copy.
					detectedDuplicate = p;
				}
			}
			FreenetInetAddress addr = p.GetFreenetAddress();
			if(addr.JEquals(localhost)) {
				if(addedLocalhost)
					continue;
				addedLocalhost = true;
			}
			foreach (Peer nodePeer in nodePeers) {
				// REDFLAG - Two lines so we can see which variable is null when it NPEs
				FreenetInetAddress myAddr = nodePeer.GetFreenetAddress();
				if(myAddr.JEquals(addr)) {
					if(!addedLocalhost)
						localPeers.JAdd(new Peer(localhost, p.GetPort()));
					addedLocalhost = true;
				}
			}
			if(localPeers.JContains(p))
				continue;
			localPeers.JAdd(p);
		}

		localHandshakeIPs = localPeers.JToArray<Peer>();
		localHandshakeIPs = UpdateHandshakeIPs(localHandshakeIPs, ignoreHostnames);
		lock (this) {
			handshakeIPs = localHandshakeIPs;
			if((detectedDuplicate != null) && detectedDuplicate.JEquals(localDetectedPeer))
				localDetectedPeer = detectedPeer = detectedDuplicate;
			UpdateShortToString();
		}
		if(logMINOR) {
			if(localDetectedPeer != null)
				Logger.Minor(this, "3: detectedPeer = " + localDetectedPeer + " (" + localDetectedPeer.GetAddress(false) + ')');
			Logger.Minor(this, "3: maybeUpdateHandshakeIPs got a result of: " + HandshakeIPsToString());
		}
	}

	/**
	* Returns this peer's current keyspace location, or -1 if it is unknown.
	*/
	public virtual double GetLocation() {
		return location.GetLocation();
	}

	public virtual bool ShouldBeExcludedFromPeerList() {
		long now = Java.CurrentTimeMillis();
		lock (this) {
			if(BLACK_MAGIC_BACKOFF_PRUNING_PERCENTAGE < backedOffPercent.CurrentValue())
				return true;
			else if(BLACK_MAGIC_BACKOFF_PRUNING_TIME + now < GetRoutingBackedOffUntilMax())
				return true;
			else
				return false;
		}
	}

	/** Returns an array copy of locations of this PeerNode's peers, or null if unknown. */
	internal virtual double[] GetPeersLocationArray() {
		return location.GetPeersLocationArray();
	}

	/**
	 * Finds the closest non-excluded peer.
	 * @param exclude the set of locations to exclude, may be null
	 * @return the closest non-excluded peer's location, or NaN if none is found
	 */
	public virtual double GetClosestPeerLocation(double l, ISet<double> exclude) {
		return location.GetClosestPeerLocation(l, exclude);
	}

	public virtual long GetLocSetTime() {
		return location.GetLocationSetTime();
	}

	/**
	* Returns a unique node identifier (usefull to compare two peernodes).
	*/
	public virtual int GetIdentityHash() {
		return hashCode;
	}

	/**
	 * Returns true if the last-known build number for this peer is to old to allow traffic to be routed to it.
	 * This does not give any indication as to the connection status of the peer.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool IsUnroutableOlderVersion() {
		return unroutableOlderVersion;
	}

	/**
	 * Returns true if this (or another) peer has reported to us that our build number is too old for data to be routed
	 * to us. In turn, we will not route data to them either. Does not strictly indicate that the peer is connected.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool IsUnroutableNewerVersion() {
		return unroutableNewerVersion;
	}

	/**
	* Returns true if requests can be routed through this peer. True if the peer's location is known, presently
	* connected, and routing-compatible. That is, ignoring backoff, the peer's location is known, build number
	* is compatible, and routing has not been explicitly disabled.
	*
	* Note possible deadlocks! PeerManager calls this, we call
	* PeerManager in e.g. verified.
	*/
	public virtual bool IsRoutable() {
		if((!IsConnected()) || (!IsRoutingCompatible())) return false;
		return location.IsValidLocation();
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual bool IsInMandatoryBackoff(long now, bool realTime) {
		long mandatoryBackoffUntil = realTime ? mandatoryBackoffUntilRT : mandatoryBackoffUntilBulk;
		if((mandatoryBackoffUntil > -1 && now < mandatoryBackoffUntil)) {
			if(logMINOR) Logger.Minor(this, "In mandatory backoff");
			return true;
		}
		return false;
	}
	
	/**
	 * Returns true if (apart from actually knowing the peer's location), it is presumed that this peer could route requests.
	 * True if this peer's build number is not 'too-old' or 'too-new', actively connected, and not marked as explicity disabled.
	 * Does not reflect any 'backoff' logic.
	 */
	public virtual bool IsRoutingCompatible() {
		long now = Java.CurrentTimeMillis(); // no System.currentTimeMillis in synchronized
		lock (this) {
			if(isRoutable && !disableRouting) {
				timeLastRoutable = now;
				return true;
			}
			if(logMINOR) Logger.Minor(this, "Not routing compatible");
			return false;
		}
	}

	public virtual bool IsConnected() {
		return isConnected.IsTrue();
	}

	/**
	* Send a message, off-thread, to this node.
	* @param msg The message to be sent.
	* @param cb The callback to be called when the packet has been sent, or null.
	* @param ctr A callback to tell how many bytes were used to send this message.
	*/
	public virtual MessageItem SendAsync(Message msg, IAsyncMessageCallback cb, IByteCounter ctr) {
		if(ctr == null)
			Logger.Error(this, "ByteCounter null, so bandwidth usage cannot be logged. Refusing to send.", new Exception("debug"));
		if(logMINOR)
			Logger.Minor(this, "Sending async: " + msg + " : " + cb + " on " + this+" for "+node.GetDarknetPortNumber()+" priority "+msg.GetPriority());
		if(!IsConnected()) {
			if(cb != null)
				cb.Disconnected();
			throw new NotConnectedException();
		}
		if(msg.GetSource() != null) {
			Logger.Error(this, "Messages should NOT be relayed as-is, they should always be re-created to clear any sub-messages etc, see comments in Message.java!: "+msg, new Exception("error"));
		}
		AddToLocalNodeSentMessagesToStatistic(msg);
		MessageItem item = new MessageItem(msg, cb == null ? null : new IAsyncMessageCallback[]{cb}, ctr);
		long now = Java.CurrentTimeMillis();
		ReportBackoffStatus(now);
		int maxSize = GetMaxPacketSize();
		int x = messageQueue.QueueAndEstimateSize(item, maxSize);
		if(x > maxSize || !node.IsEnablePacketCoalescing()) {
			// If there is a packet's worth to send, wake up the packetsender.
			WakeUpSender();
		}
		// Otherwise we do not need to wake up the PacketSender
		// It will wake up before the maximum coalescing delay (100ms) because
		// it wakes up every 100ms *anyway*.
		return item;
	}
	
	public virtual void WakeUpSender() {
		if(logMINOR) Logger.Minor(this, "Waking up PacketSender");
		node.GetPacketSender().WakeUp();
	}

	public virtual bool UnqueueMessage(MessageItem message) {
		if(logMINOR) Logger.Minor(this, "Unqueueing message on "+this+" : "+message);
		return messageQueue.RemoveMessage(message);
	}

	public virtual long GetMessageQueueLengthBytes() {
		return messageQueue.GetMessageQueueLengthBytes();
	}

	/**
	 * Returns the number of milliseconds that it is estimated to take to transmit the currently queued packets.
	 */
	public virtual long GetProbableSendQueueTime() {
		double bandwidth = (GetThrottle().GetBandwidth()+1.0);
		if(ShouldThrottle())
			bandwidth = Math.Min(bandwidth, node.GetOutputBandwidthLimit() / 2);
		long length = GetMessageQueueLengthBytes();
		return (long)(1000.0*length/bandwidth);
	}

	/**
	* @return The last time we received a packet.
	*/
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long LastReceivedPacketTime() {
		return timeLastReceivedPacket;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long LastReceivedDataPacketTime() {
		return timeLastReceivedDataPacket;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long LastReceivedAckTime() {
		return timeLastReceivedAck;
	}

	public virtual long TimeLastConnected(long now) {
		return isConnected.GetTimeLastTrue(now);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long TimeLastRoutable() {
		return timeLastRoutable;
	}

	public virtual void MaybeRekey() {
		long now = Java.CurrentTimeMillis();
		bool shouldDisconnect = false;
		bool shouldReturn = false;
		bool shouldRekey = false;
		long timeWhenRekeyingShouldOccur = 0;

		lock (this) {
			timeWhenRekeyingShouldOccur = timeLastRekeyed + FNPPacketMangler.SESSION_KEY_REKEYING_INTERVAL;
			shouldDisconnect = (timeWhenRekeyingShouldOccur + FNPPacketMangler.MAX_SESSION_KEY_REKEYING_DELAY < now) && isRekeying;
			shouldReturn = isRekeying || !IsConnected();
			shouldRekey = (timeWhenRekeyingShouldOccur < now);
			if((!shouldRekey) && totalBytesExchangedWithCurrentTracker > FNPPacketMangler.AMOUNT_OF_BYTES_ALLOWED_BEFORE_WE_REKEY) {
				shouldRekey = true;
				timeWhenRekeyingShouldOccur = now;
			}
		}

		if(shouldDisconnect) {
			string time = TimeUtil.FormatTime(FNPPacketMangler.MAX_SESSION_KEY_REKEYING_DELAY);
			Console.Error.WriteLine("The peer (" + this + ") has been asked to rekey " + time + " ago... force disconnect.");
			Logger.Error(this, "The peer (" + this + ") has been asked to rekey " + time + " ago... force disconnect.");
			ForceDisconnect();
		} else if (shouldReturn || HasLiveHandshake(now)) {
			return;
		} else if(shouldRekey) {
			StartRekeying();
		}
	}

	public virtual void StartRekeying() {
		long now = Java.CurrentTimeMillis();
		lock (this) {
			if(isRekeying) return;
			isRekeying = true;
			sendHandshakeTime = now; // Immediately
			ctx = null;
		}
		Logger.Normal(this, "We are asking for the key to be renewed (" + this.GetPeer() + ')');
	}

	/**
	* @return The time this PeerNode was added to the node (persistent across restarts).
	*/
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetPeerAddedTime() {
		return peerAddedTime;
	}

	/**
	* @return The time elapsed since this PeerNode was added to the node, or the node started up.
	*/
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long TimeSinceAddedOrRestarted() {
		return Java.CurrentTimeMillis() - timeAddedOrRestarted;
	}
	
	/**
	* Disconnected e.g. due to not receiving a packet for ages.
	* @param dumpMessageQueue If true, clear the messages-to-send queue, and
	* change the bootID so even if we reconnect the other side will know that
	* a disconnect happened. If false, don't clear the messages yet. They 
	* will be cleared after an hour if the peer is disconnected at that point.
	* @param dumpTrackers If true, dump the SessionKey's (i.e. dump the
	* cryptographic data so we don't understand any packets they send us).
	* <br>
	* Possible arguments:<ul>
	* <li>true, true => dump everything, immediate disconnect</li>
	* <li>true, false => dump messages but keep trackers so we can 
	* acknowledge messages on their end for a while.</li>
	* <li>false, false => tell the rest of the node that we have 
	* disconnected but do not immediately drop messages, continue to 
	* respond to their messages.</li>
	* <li>false, true => dump crypto but keep messages. DOES NOT MAKE 
	* SENSE!!! DO NOT USE!!! </ul>
	* @return True if the node was connected, false if it was not.
	*/
	public virtual bool Disconnected(bool dumpMessageQueue, bool dumpTrackers) {
		; // Assert(!((!dumpMessageQueue) && dumpTrackers)) // Invalid combination!
		long now = Java.CurrentTimeMillis();
		if(IsRealConnection())
			Logger.Normal(this, "Disconnected " + this, new Exception("debug"));
		else if(logMINOR)
			Logger.Minor(this, "Disconnected "+this, new Exception("debug"));
		node.GetUSM().OnDisconnect(this);
		if(dumpMessageQueue)
			node.GetTracker().OnRestartOrDisconnect(this);
		node.GetFailureTable().OnDisconnect(this);
		node.GetPeers().Disconnected(this);
		node.GetNodeUpdater().Disconnected(this);
		bool ret;
		SessionKey cur, prev, unv;
		MessageItem[] messagesTellDisconnected = null;
		IList<MessageItem> moreMessagesTellDisconnected = null;
		IPacketFormat oldPacketFormat = null;
		lock (this) {
			disconnecting = false;
			// Force renegotiation.
			ret = isConnected.JSet(false, now);
			isRoutable = false;
			isRekeying = false;
			// Prevent sending packets to the node until that happens.
			cur = currentTracker;
			prev = previousTracker;
			unv = unverifiedTracker;
			if(dumpTrackers) {
				currentTracker = null;
				previousTracker = null;
				unverifiedTracker = null;
			}
			// Else DO NOT clear trackers, because hopefully it's a temporary connectivity glitch.
			sendHandshakeTime = now;
			countFailedRevocationTransfers = 0;
			timePrevDisconnect = timeLastDisconnect;
			timeLastDisconnect = now;
			if(dumpMessageQueue) {
				// Reset the boot ID so that we get different trackers next time.
				myBootID = random.NextLong();
				messagesTellDisconnected = GrabQueuedMessageItems();
				oldPacketFormat = packetFormat;
				packetFormat = null;
			}
		}
		if(oldPacketFormat != null) {
			moreMessagesTellDisconnected = oldPacketFormat.OnDisconnect();
		}
		if(messagesTellDisconnected != null) {
			if(logMINOR)
				Logger.Minor(this, "Messages to dump: "+messagesTellDisconnected.Length);
			foreach (MessageItem mi in messagesTellDisconnected) {
				mi.OnDisconnect();
			}
		}
		if(moreMessagesTellDisconnected != null) {
			if(logMINOR)
				Logger.Minor(this, "Messages to dump: "+moreMessagesTellDisconnected.Size());
			foreach (MessageItem mi in moreMessagesTellDisconnected) {
				mi.OnDisconnect();
			}
		}
		if(cur != null) cur.Disconnected();
		if(prev != null) prev.Disconnected();
		if(unv != null) unv.Disconnected();
		if(_lastThrottle != null)
			_lastThrottle.MaybeDisconnected();
		node.GetLocationManager().LostOrRestartedNode(this);
		if(peers.HavePeer(this))
			SetPeerNodeStatus(now);
		if(!dumpMessageQueue) {
			// Wait for a while and then drop the messages if we haven't
			// reconnected.
			node.GetTicker().QueueTimedJob(new Runnable_Anon1(this, now), CLEAR_MESSAGE_QUEUE_AFTER);
		}
		// Tell opennet manager even if this is darknet, because we may need more opennet peers now.
		OpennetManager om = node.GetOpennet();
		if(om != null)
			om.OnDisconnect(this);
		outputLoadTrackerRealTime.FailSlotWaiters(true);
		outputLoadTrackerBulk.FailSlotWaiters(true);
		return ret;
	}

	public virtual void ForceDisconnect() {
		Logger.Error(this, "Forcing disconnect on " + this, new Exception("debug"));
		Disconnected(true, true); // always dump trackers, maybe dump messages
	}

	/**
	* Grab all queued Message's.
	* @return Null if no messages are queued, or an array of
	* Message's.
	*/
	public virtual MessageItem[] GrabQueuedMessageItems() {
		return messageQueue.GrabQueuedMessageItems();
	}

	/**
	* @return The time at which we must send a packet, even if
	* it means it will only contains ack requests etc., or
	* Long.MAX_VALUE if we have no pending ack request/acks/etc.
	* Note that if this is less than now, it may not be entirely
	* accurate i.e. we definitely must send a packet, but don't
	* rely on it to tell you exactly how overdue we are.
	*/
	public virtual long GetNextUrgentTime(long now) {
		long t = long.MaxValue;
		SessionKey cur;
		SessionKey prev;
		IPacketFormat pf;
		lock (this) {
			if(!IsConnected()) return long.MaxValue;
			cur = currentTracker;
			prev = previousTracker;
			pf = packetFormat;
			if(cur == null && prev == null) return long.MaxValue;
		}
		if(pf != null) {
			bool canSend = cur != null && pf.CanSend(cur);
			if(canSend) { // New messages are only sent on cur.
				long l = messageQueue.GetNextUrgentTime(t, 0); // Need an accurate value even if in the past.
				if(t >= now && l < now && logMINOR)
					Logger.Minor(this, "Next urgent time from message queue less than now");
				else if(logDEBUG)
					Logger.Debug(this, "Next urgent time is "+(l-now)+"ms on "+this);
				t = l;
			}
			long l_1 = pf.TimeNextUrgent(canSend, now);
			if(l_1 < now && logMINOR)
				Logger.Minor(this, "Next urgent time from packet format less than now on "+this);
			t = Math.Min(t, l_1);
		}
		return t;
	}

	/**
	* @return The time at which we last sent a packet.
	*/
	public virtual long LastSentPacketTime() {
		return timeLastSentPacket;
	}

	/**
	* @return True, if we are disconnected and it has been a
	* sufficient time period since we last sent a handshake
	* attempt.
	*/
	public virtual bool ShouldSendHandshake() {
		long now = Java.CurrentTimeMillis();
		bool tempShouldSendHandshake = false;
		lock (this) {
			if(disconnecting) return false;
			if (now > sendHandshakeTime) {
				MaybeUpdateHandshakeIPs(true);
				tempShouldSendHandshake = ((now > sendHandshakeTime) && (GetHandshakeIPs() != null) && (
						isRekeying
								|| !IsConnected()));
			}
		}
		if(logMINOR) Logger.Minor(this, "shouldSendHandshake(): initial = "+tempShouldSendHandshake);
		if(tempShouldSendHandshake && (HasLiveHandshake(now)))
			tempShouldSendHandshake = false;
		if(tempShouldSendHandshake) {
			if(IsBurstOnly()) {
				lock (this) {
					isBursting = true;
				}
				SetPeerNodeStatus(Java.CurrentTimeMillis());
			} else
				return true;
		}
		if(logMINOR) Logger.Minor(this, "shouldSendHandshake(): final = "+tempShouldSendHandshake);
		return tempShouldSendHandshake;
	}
	
	public virtual long TimeSendHandshake(long now) {
		if(HasLiveHandshake(now)) return long.MaxValue;
		lock (this) {
			if(disconnecting) return long.MaxValue;
			if(handshakeIPs == null) return long.MaxValue;
			if(!(isRekeying || !IsConnected())) return long.MaxValue;
			return sendHandshakeTime;
		}
	}

	/**
	* Does the node have a live handshake in progress?
	* @param now The current time.
	*/
	public virtual bool HasLiveHandshake(long now) {
		KeyAgreementSchemeContext c = null;
		lock (this) {
			c = ctx;
		}
		if(c != null && logDEBUG)
			Logger.Minor(this, "Last used (handshake): " + (now - c.LastUsedTime()));
		return !((c == null) || (now - c.LastUsedTime() > Node.HANDSHAKE_TIMEOUT));
	}
	internal bool firstHandshake;

	/**
	 * Set sendHandshakeTime, and return whether to fetch the ARK.
	 */
	protected internal virtual bool InnerCalcNextHandshake(bool successfulHandshakeSend, bool dontFetchARK, long now) {
		if(IsBurstOnly())
			return CalcNextHandshakeBurstOnly(now);
		lock (this) {
			long delay;
			if(unroutableOlderVersion || unroutableNewerVersion || disableRouting) {
				// Let them know we're here, but have no hope of routing general data to them.
				delay = Node.MIN_TIME_BETWEEN_VERSION_SENDS + random.NextInt(Node.RANDOMIZED_TIME_BETWEEN_VERSION_SENDS);
			} else if(InvalidVersion() && !firstHandshake) {
				delay = Node.MIN_TIME_BETWEEN_VERSION_PROBES + random.NextInt(Node.RANDOMIZED_TIME_BETWEEN_VERSION_PROBES);
			} else {
				delay = Node.MIN_TIME_BETWEEN_HANDSHAKE_SENDS + random.NextInt(Node.RANDOMIZED_TIME_BETWEEN_HANDSHAKE_SENDS);
			}
			// FIXME proper multi-homing support!
			delay /= (handshakeIPs == null ? 1 : handshakeIPs.Length);
			if(delay < 3000) delay = 3000;
			sendHandshakeTime = now + delay;
			if(logMINOR) Logger.Minor(this, "Next handshake in "+delay+" on "+this);

			if(successfulHandshakeSend)
				firstHandshake = false;
			handshakeCount++;
			return handshakeCount == MAX_HANDSHAKE_COUNT;
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private bool CalcNextHandshakeBurstOnly(long now) {
		bool fetchARKFlag = false;
		listeningHandshakeBurstCount++;
		if(IsBurstOnly()) {
			if(listeningHandshakeBurstCount >= listeningHandshakeBurstSize) {
				listeningHandshakeBurstCount = 0;
				fetchARKFlag = true;
			}
		}
		long delay;
		if(listeningHandshakeBurstCount == 0) {  // 0 only if we just reset it above
			delay = Node.MIN_TIME_BETWEEN_BURSTING_HANDSHAKE_BURSTS
				+ random.NextInt(Node.RANDOMIZED_TIME_BETWEEN_BURSTING_HANDSHAKE_BURSTS);
			listeningHandshakeBurstSize = Node.MIN_BURSTING_HANDSHAKE_BURST_SIZE
					+ random.NextInt(Node.RANDOMIZED_BURSTING_HANDSHAKE_BURST_SIZE);
			isBursting = false;
		} else {
			delay = Node.MIN_TIME_BETWEEN_HANDSHAKE_SENDS
				+ random.NextInt(Node.RANDOMIZED_TIME_BETWEEN_HANDSHAKE_SENDS);
		}
		// FIXME proper multi-homing support!
		delay /= (handshakeIPs == null ? 1 : handshakeIPs.Length);
		if(delay < 3000) delay = 3000;

		sendHandshakeTime = now + delay;
		if(logMINOR) Logger.Minor(this, "Next BurstOnly mode handshake in "+(sendHandshakeTime - now)+"ms for "+ShortToString()+" (count: "+listeningHandshakeBurstCount+", size: "+listeningHandshakeBurstSize+ ") on "+this, new Exception("double-called debug"));
		return fetchARKFlag;
	}

	protected internal virtual void CalcNextHandshake(bool successfulHandshakeSend, bool dontFetchARK, bool notRegistered) {
		long now = Java.CurrentTimeMillis();
		bool fetchARKFlag = false;
		fetchARKFlag = InnerCalcNextHandshake(successfulHandshakeSend, dontFetchARK, now);
		if(!notRegistered)
			SetPeerNodeStatus(now);  // Because of isBursting being set above and it can't hurt others
		// Don't fetch ARKs for peers we have verified (through handshake) to be incompatible with us
		if(fetchARKFlag && !dontFetchARK) {
			long arkFetcherStartTime1 = Java.CurrentTimeMillis();
			StartARKFetcher();
			long arkFetcherStartTime2 = Java.CurrentTimeMillis();
			if((arkFetcherStartTime2 - arkFetcherStartTime1) > 500)
				Logger.Normal(this, "arkFetcherStartTime2 is more than half a second after arkFetcherStartTime1 (" + (arkFetcherStartTime2 - arkFetcherStartTime1) + ") working on " + ShortToString());
		}
	}

	/** If the outgoingMangler allows bursting, we still don't want to burst *all the time*, because it may be mistaken
	 * in its detection of a port forward. So from time to time we will aggressively handshake anyway. This flag is set
	 * once every UPDATE_BURST_NOW_PERIOD. */
	private bool burstNow;
	private long timeSetBurstNow;
	internal static readonly long UPDATE_BURST_NOW_PERIOD = ((long)(5) * 60000);
	/** Burst only 19 in 20 times if definitely port forwarded. Save entropy by writing this as 20 not 0.95. */
	internal const int P_BURST_IF_DEFINITELY_FORWARDED = 20;

	public virtual bool IsBurstOnly() {
		AddressTracker.Status status = outgoingMangler.GetConnectivityStatus();
		if(status == AddressTracker.Status.DONT_KNOW) return false;
		if(status == AddressTracker.Status.DEFINITELY_NATED || status == AddressTracker.Status.MAYBE_NATED) return false;

		// For now. FIXME try it with a lower probability when we're sure that the packet-deltas mechanisms works.
		if(status == AddressTracker.Status.MAYBE_PORT_FORWARDED) return false;
		long now = Java.CurrentTimeMillis();
		if(now - timeSetBurstNow > UPDATE_BURST_NOW_PERIOD) {
			burstNow = (random.NextInt(P_BURST_IF_DEFINITELY_FORWARDED) == 0);
			timeSetBurstNow = now;
		}
		return burstNow;
	}

	/**
	* Call this method when a handshake request has been
	* sent.
	*/
	public virtual void SentHandshake(bool notRegistered) {
		if(logMINOR)
			Logger.Minor(this, "sentHandshake(): " + this);
		CalcNextHandshake(true, false, notRegistered);
	}

	/**
	* Call this method when a handshake request could not be sent (i.e. no IP address available)
	* sent.
	*/
	public virtual void CouldNotSendHandshake(bool notRegistered) {
		if(logMINOR)
			Logger.Minor(this, "couldNotSendHandshake(): " + this);
		CalcNextHandshake(false, false, notRegistered);
	}

	/**
	* @return The maximum time between received packets.
	*/
	public virtual long MaxTimeBetweenReceivedPackets() {
		return Node.MAX_PEER_INACTIVITY;
	}

	/**
	* @return The maximum time between received packets.
	*/
	public virtual long MaxTimeBetweenReceivedAcks() {
		return Node.MAX_PEER_INACTIVITY;
	}

	/**
	* Low-level ping this node.
	* @return True if we received a reply inside 2000ms.
	* (If we have heavy packet loss, it can take that long to resend).
	*/
	public virtual bool Ping(int pingID) {
		Message ping = DMT.CreateFNPPing(pingID);
		node.GetUSM().Send(this, ping, node.GetDispatcher().pingCounter);
		Message msg;
		try {
			msg = node.GetUSM().WaitFor(MessageFilter.Create().SetTimeout(2000).SetType(DMT.FNPPong).SetField(DMT.PING_SEQNO, pingID), null);
		} catch(DisconnectedException e) {
			throw new NotConnectedException("Disconnected while waiting for pong");
		}
		return msg != null;
	}

	/**
	* Decrement the HTL (or not), in accordance with our
	* probabilistic HTL rules. Whether to decrement is determined once for
	* each connection, rather than for every request, because if we don't
	* we would get a predictable fraction of requests with each HTL - this
	* pattern could give away a lot of information close to the originator.
	* Although it's debatable whether it's worth worrying about given all
	* the other information they have if close by ...
	* @param htl The old HTL.
	* @return The new HTL.
	*/
	public virtual short DecrementHTL(short htl) {
		short max = node.MaxHTL();
		if(htl > max)
			htl = max;
		if(htl <= 0)
			return 0;
		if(htl == max) {
			if(decrementHTLAtMaximum || node.IsDisableProbabilisticHTLs())
				htl--;
			return htl;
		}
		if(htl == 1) {
			if(decrementHTLAtMinimum || node.IsDisableProbabilisticHTLs())
				htl--;
			return htl;
		}
		htl--;
		return htl;
	}

	/**
	* Enqueue a message to be sent to this node and wait up to a minute for it to be transmitted
	* and acknowledged.
	*/
	public virtual void SendSync(Message req, IByteCounter ctr, bool realTime) {
		SyncMessageCallback cb = new SyncMessageCallback(this);
		MessageItem item = SendAsync(req, cb, ctr);
		cb.WaitForSend(((long)(1) * 60000));
		if (!cb.done) {
			Logger.Warning(this, "Waited too long for a blocking send for " + req + " to " + this, new Exception("error"));
			this.LocalRejectedOverload("SendSyncTimeout", realTime);
			// Try to unqueue it, since it presumably won't be of any use now.
			if(!messageQueue.RemoveMessage(item)) {
				cb.WaitForSend(((long)(10) * 1000));
				if(!cb.done) {
					Logger.Error(this, "Waited too long for blocking send and then could not unqueue for "+req+" to "+this, new Exception("error"));
					// Can't cancel yet can't send, something seriously wrong.
					// Treat as fatal timeout as probably their fault.
					// FIXME: We have already waited more than the no-messages timeout, but should we wait that period again???
					FatalTimeout();
					// Then throw the error.
				} else {
					return;
				}
			}
			throw new SyncSendWaitedTooLongException();
		}
	}

	public partial class SyncMessageCallback : IAsyncMessageCallback {
	internal PeerNode outer;
	internal SyncMessageCallback(PeerNode outer) { this.outer = outer; }


		internal bool done = false;
		internal bool disconnected = false;
		internal bool sent = false;

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void WaitForSend(long maxWaitInterval) {
			long now = Java.CurrentTimeMillis();
			long end = now + maxWaitInterval;
			while((now = Java.CurrentTimeMillis()) < end) {
				if(done) {
					if(disconnected)
						throw new NotConnectedException();
					return;
				}
				int waitTime = (int) (Math.Min(end - now, int.MaxValue));
				try {
					Monitor.Wait(this, (int)Math.Min(int.MaxValue, waitTime));
				} catch(ThreadInterruptedException e) {
				// Ignore
				}
			}
		}

		public virtual void Acknowledged() {
			lock (this) {
				if(!done) {
					if (!sent) {
						// Can happen due to lag.
						Logger.Normal(this, "Acknowledged but not sent?! on " + this + " for " + outer+" - lag ???");
					}
				} else
					return;
				done = true;
				Monitor.PulseAll(this);
			}
		}

		public virtual void Disconnected() {
			lock (this) {
				done = true;
				disconnected = true;
				Monitor.PulseAll(this);
			}
		}

		public virtual void FatalError() {
			lock (this) {
				done = true;
				Monitor.PulseAll(this);
			}
		}

		public virtual void Sent() {
			// It might have been lost, we wait until it is acked.
			lock (this) {
				sent = true;
			}
		}
	}

	/**
	 * Determines the degree of the peer via the locations of its peers it provides.
	 * @return The number of peers this peer reports having, or 0 if this peer does not provide that information.
	 */
	public virtual int GetDegree() {
		return location.GetDegree();
	}

	public virtual void UpdateLocation(double newLoc, double[] newLocs) {
		bool anythingChanged = location.UpdateLocation(newLoc, newLocs);
		node.GetPeers().UpdatePMUserAlert();
		if(anythingChanged)
		    WritePeers();
		SetPeerNodeStatus(Java.CurrentTimeMillis());
	}

	/** Write the peers list affecting this node. */
	protected internal abstract void WritePeers();

    /**
	* Should we reject a swap request?
	*/
	public virtual bool ShouldRejectSwapRequest() {
		long now = Java.CurrentTimeMillis();
		lock (this) {
			if(timeLastReceivedSwapRequest > 0) {
				long timeSinceLastTime = now - timeLastReceivedSwapRequest;
				swapRequestsInterval.Report(timeSinceLastTime);
				double averageInterval = swapRequestsInterval.CurrentValue();
				if(averageInterval >= Node.MIN_INTERVAL_BETWEEN_INCOMING_SWAP_REQUESTS) {
					timeLastReceivedSwapRequest = now;
					return false;
				} else return true;
			}
			timeLastReceivedSwapRequest = now;
		}
		return false;
	}

	/**
	* Should we reject a swap request?
	*/
	public virtual bool ShouldRejectProbeRequest() {
		long now = Java.CurrentTimeMillis();
		lock (this) {
			if(timeLastReceivedProbeRequest > 0) {
				long timeSinceLastTime = now - timeLastReceivedProbeRequest;
				probeRequestsInterval.Report(timeSinceLastTime);
				double averageInterval = probeRequestsInterval.CurrentValue();
				if(averageInterval >= Node.MIN_INTERVAL_BETWEEN_INCOMING_PROBE_REQUESTS) {
					timeLastReceivedProbeRequest = now;
					return false;
				} else return true;
			}
			timeLastReceivedProbeRequest = now;
		}
		return false;
	}

	/**
	* IP on the other side appears to have changed...
	* @param newPeer The new address of the peer.
	*/
	public virtual void ChangedIP(Peer newPeer) {
		SetDetectedPeer(newPeer);
	}

	private void SetDetectedPeer(Peer newPeer) {
		// Also, we need to call .equals() to propagate any DNS lookups that have been done if the two have the same domain.
		Peer p = newPeer;
		newPeer = newPeer.DropHostName();
		if(newPeer == null) {
			Logger.Error(this, "Impossible: No address for detected peer! "+p+" on "+this);
			return;
		}
		lock (this) {
			Peer oldPeer = GetPeer();
			if((newPeer != null) && ((oldPeer == null) || !oldPeer.JEquals(newPeer))) {
				this.detectedPeer = newPeer;
				UpdateShortToString();
				// IP has changed, it is worth looking up the DNS address again.
				this.lastAttemptedHandshakeIPUpdateTime = 0;
				if(!IsConnected())
					return;
			} else
				return;
		}
		GetThrottle().MaybeDisconnected();
		SendIPAddressMessage();
	}

	/**
	* @return The current primary SessionKey, or null if we
	* don't have one.
	*/
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual SessionKey GetCurrentKeyTracker() {
		return currentTracker;
	}

	/**
	* @return The previous primary SessionKey, or null if we
	* don't have one.
	*/
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual SessionKey GetPreviousKeyTracker() {
		return previousTracker;
	}

	/**
	* @return The unverified SessionKey, if any, or null if we
	* don't have one. The caller MUST call verified(KT) if a
	* decrypt succeeds with this KT.
	*/
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual SessionKey GetUnverifiedKeyTracker() {
		return unverifiedTracker;
	}

	private string shortToString;
	private void UpdateShortToString() {
		shortToString = base.ToString() + '@' + detectedPeer + '@' + HexUtil.BytesToHex(peerECDSAPubKeyHash);
	}

	/**
	* @return short version of toString()
	* *** Note that this is not synchronized! It is used by logging in code paths that
	* will deadlock if it is synchronized! ***
	*/
	public virtual string ShortToString() {
		return shortToString;
	}

	public override string ToString() {
		// FIXME?
		return ShortToString()+'@'+JavaNum.ToHexString(base.GetHashCode());
	}

	/**
	* Update timeLastReceivedPacket
	* @throws NotConnectedException
	* @param dontLog If true, don't log an error or throw an exception if we are not connected. This
	* can be used in handshaking when the connection hasn't been verified yet.
	* @param dataPacket If this is a real packet, as opposed to a handshake packet.
	*/
	public virtual void ReceivedPacket(bool dontLog, bool dataPacket) {
		lock (this) {
			if((!IsConnected()) && (!dontLog)) {
				// Don't log if we are disconnecting, because receiving packets during disconnecting is normal.
				// That includes receiving packets after we have technically disconnected already.
				// A race condition involving forceCancelDisconnecting causing a mistaken log message anyway
				// is conceivable, but unlikely...
				if((unverifiedTracker == null) && (currentTracker == null) && !disconnecting)
					Logger.Error(this, "Received packet while disconnected!: " + this, new Exception("error"));
				else
					if(logMINOR)
						Logger.Minor(this, "Received packet while disconnected on " + this + " - recently disconnected() ?");
			} else {
				if(logMINOR) Logger.Minor(this, "Received packet on "+this);
			}
		}
		long now = Java.CurrentTimeMillis();
		lock (this) {
			timeLastReceivedPacket = now;
			if(dataPacket)
				timeLastReceivedDataPacket = now;
		}
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void ReceivedAck(long now) {
		if(timeLastReceivedAck < now)
			timeLastReceivedAck = now;
	}

	/**
	* Update timeLastSentPacket
	*/
	public virtual void SentPacket() {
		timeLastSentPacket = Java.CurrentTimeMillis();
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual KeyAgreementSchemeContext GetKeyAgreementSchemeContext() {
		return ctx;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void SetKeyAgreementSchemeContext(KeyAgreementSchemeContext ctx2) {
		this.ctx = ctx2;
		if(logMINOR)
			Logger.Minor(this, "setKeyAgreementSchemeContext(" + ctx2 + ") on " + this);
	}

	/**
	* Called when we have completed a handshake, and have a new session key.
	* Creates a new tracker and demotes the old one. Deletes the old one if
	* the bootID isn't recognized, since if the node has restarted we cannot
	* recover old messages. In more detail:
	* <ul>
	* <li>Process the new noderef (check if it's valid, pick up any new information etc).</li>
	* <li>Handle version conflicts (if the node is too old, or we are too old, we mark it as
	* non-routable, but some messages will still be exchanged e.g. Update Over Mandatory stuff).</li>
	* <li>Deal with key trackers (if we just got message 4, the new key tracker becomes current;
	* if we just got message 3, it's possible that our message 4 will be lost in transit, so we
	* make the new tracker unverified. It will be promoted to current if we get a packet on it..
	* if the node has restarted, we dump the old key trackers, otherwise current becomes previous).</li>
	* <li>Complete the connection process: update the node's status, send initial messages, update
	* the last-received-packet timestamp, etc.</li>
	* @param thisBootID The boot ID of the peer we have just connected to.
	* This is simply a random number regenerated on every startup of the node.
	* We use it to determine whether the node has restarted since we last saw
	* it.
	* @param data Byte array from which to read the new noderef.
	* @param offset Offset to start reading at.
	* @param length Number of bytes to read.
	* @param encKey The new session key.
	* @param replyTo The IP the handshake came in on.
	* @param trackerID The tracker ID proposed by the other side. If -1, create a new tracker. If any
	* other value, check whether we have it, and if we do, return that, otherwise return the ID of the
	* new tracker.
	* @param isJFK4 If true, we are processing a JFK(4) and must respect the tracker ID chosen by the
	* responder. If false, we are processing a JFK(3) and we can either reuse the suggested tracker ID,
	* which the other side is able to reuse, or we can create a new tracker ID.
	* @param jfk4SameAsOld If true, the responder chose to use the tracker ID that we provided. If
	* we don't have it now the connection fails.
	* @return The ID of the new PacketTracker. If this is different to the passed-in trackerID, then
	* it's a new tracker. -1 to indicate failure.
	*/
	public virtual long CompletedHandshake(long thisBootID, byte[] data, int offset, int length, IBlockCipher outgoingCipher, byte[] outgoingKey, IBlockCipher incommingCipher, byte[] incommingKey, Peer replyTo, bool unverified, int negType, long trackerID, bool isJFK4, bool jfk4SameAsOld, byte[] hmacKey, IBlockCipher ivCipher, byte[] ivNonce, int ourInitialSeqNum, int theirInitialSeqNum, int ourInitialMsgID, int theirInitialMsgID) {
		long now = Java.CurrentTimeMillis();
		if(logMINOR) Logger.Minor(this, "Tracker ID "+trackerID+" isJFK4="+isJFK4+" jfk4SameAsOld="+jfk4SameAsOld);
		if(trackerID < 0) trackerID = Math.Abs(random.NextLong());

		// Update sendHandshakeTime; don't send another handshake for a while.
		// If unverified, "a while" determines the timeout; if not, it's just good practice to avoid a race below.
		if(!(IsSeed() && this is SeedServerPeerNode))
                    CalcNextHandshake(true, true, false);
		StopARKFetcher();
		try {
			// First, the new noderef
			ProcessNewNoderef(data, offset, length);
		} catch(FSParseException e1) {
			lock (this) {
				bogusNoderef = true;
				// Disconnect, something broke
				isConnected.JSet(false, now);
			}
			Logger.Error(this, "Failed to parse new noderef for " + this + ": " + e1, e1);
			node.GetPeers().Disconnected(this);
			return -1;
		}
		bool routable = true;
		bool newer = false;
		bool older = false;
		if(IsSeed()) {
                        routable = false;
                        if(logMINOR) Logger.Minor(this, "Not routing traffic to " + this + " it's for announcement.");
                } else if(bogusNoderef) {
			Logger.Normal(this, "Not routing traffic to " + this + " - bogus noderef");
			routable = false;
			//FIXME: It looks like bogusNoderef will just be set to false a few lines later...
		} else if(ReverseInvalidVersion()) {
			Logger.Normal(this, "Not routing traffic to " + this + " - reverse invalid version " + Version.GetVersionString() + " for peer's lastGoodversion: " + GetLastGoodVersion());
			newer = true;
		} else
			newer = false;
		if(ForwardInvalidVersion()) {
			Logger.Normal(this, "Not routing traffic to " + this + " - invalid version " + GetVersion());
			older = true;
			routable = false;
		} else if(Math.Abs(clockDelta) > MAX_CLOCK_DELTA) {
			Logger.Normal(this, "Not routing traffic to " + this + " - clock problems");
			routable = false;
		} else
			older = false;
		ChangedIP(replyTo);
		bool bootIDChanged = false;
		bool wasARekey = false;
		SessionKey oldPrev = null;
		SessionKey oldCur = null;
		SessionKey newTracker;
		MessageItem[] messagesTellDisconnected = null;
		IPacketFormat oldPacketFormat = null;
		lock (this) {
			disconnecting = false;
			// FIXME this shouldn't happen, does it?
			if(currentTracker != null) {
				if(JavaArrays.Equals(outgoingKey, currentTracker.outgoingKey)
						&& JavaArrays.Equals(incommingKey, currentTracker.incommingKey)) {
					Logger.Error(this, "completedHandshake() with identical key to current, maybe replayed JFK(4)?");
					return -1;
				}
			}
			if(previousTracker != null) {
				if(JavaArrays.Equals(outgoingKey, previousTracker.outgoingKey)
						&& JavaArrays.Equals(incommingKey, previousTracker.incommingKey)) {
					Logger.Error(this, "completedHandshake() with identical key to previous, maybe replayed JFK(4)?");
					return -1;
				}
			}
			if(unverifiedTracker != null) {
				if(JavaArrays.Equals(outgoingKey, unverifiedTracker.outgoingKey)
						&& JavaArrays.Equals(incommingKey, unverifiedTracker.incommingKey)) {
					Logger.Error(this, "completedHandshake() with identical key to unverified, maybe replayed JFK(4)?");
					return -1;
				}
			}
			handshakeCount = 0;
			bogusNoderef = false;
			// Don't reset the uptime if we rekey
			if(!IsConnected()) {
				connectedTime = now;
				countSelectionsSinceConnected = 0;
				sentInitialMessages = false;
			} else
				wasARekey = true;
			disableRouting = disableRoutingHasBeenSetLocally || disableRoutingHasBeenSetRemotely;
			isRoutable = routable;
			unroutableNewerVersion = newer;
			unroutableOlderVersion = older;
			long oldBootID;
			oldBootID = bootID.GetAndSet(thisBootID);
			bootIDChanged = oldBootID != thisBootID;
			if(myLastSuccessfulBootID != this.myBootID) {
				// If our own boot ID changed, because we forcibly disconnected, 
				// we need to use a new tracker. This is equivalent to us having restarted,
				// from the point of view of the other side, but since we haven't we need
				// to track it here.
				bootIDChanged = true;
				myLastSuccessfulBootID = myBootID;
			}
			if(bootIDChanged && wasARekey) {
				// This can happen if the other side thought we disconnected but we didn't think they did.
				Logger.Normal(this, "Changed boot ID while rekeying! from " + oldBootID + " to " + thisBootID + " for " + GetPeer());
				wasARekey = false;
				connectedTime = now;
				countSelectionsSinceConnected = 0;
				sentInitialMessages = false;
			} else if(bootIDChanged && logMINOR)
				Logger.Minor(this, "Changed boot ID from " + oldBootID + " to " + thisBootID + " for " + GetPeer());
			if(bootIDChanged) {
				oldPrev = previousTracker;
				oldCur = currentTracker;
				previousTracker = null;
				currentTracker = null;
				// Messages do not persist across restarts.
				// Generally they would be incomprehensible, anything that isn't should be sent as
				// connection initial messages by maybeOnConnect().
				messagesTellDisconnected = GrabQueuedMessageItems();
				this.offeredMainJarVersion = 0;
				oldPacketFormat = packetFormat;
				packetFormat = null;
			} else {
				// else it's a rekey
			}
			newTracker = new SessionKey(this, outgoingCipher, outgoingKey, incommingCipher, incommingKey, ivCipher, ivNonce, hmacKey, new NewPacketFormatKeyContext(ourInitialSeqNum, theirInitialSeqNum), trackerID);
			if(logMINOR) Logger.Minor(this, "New key tracker in completedHandshake: "+newTracker+" for "+ShortToString()+" neg type "+negType);
			if(unverified) {
				if(unverifiedTracker != null) {
					// Keep the old unverified tracker if possible.
					if(previousTracker == null)
						previousTracker = unverifiedTracker;
				}
				unverifiedTracker = newTracker;
			} else {
				oldPrev = previousTracker;
				previousTracker = currentTracker;
				currentTracker = newTracker;
				// Keep the old unverified tracker.
				// In case of a race condition (two setups between A and B complete at the same time),
				// we might want to keep the unverified tracker rather than the previous tracker.
				neverConnected = false;
				MaybeClearPeerAddedTimeOnConnect();
			}
			isConnected.JSet(currentTracker != null, now);
			ctx = null;
			isRekeying = false;
			timeLastRekeyed = now - (unverified ? 0 : FNPPacketMangler.MAX_SESSION_KEY_REKEYING_DELAY / 2);
			totalBytesExchangedWithCurrentTracker = 0;
			// This has happened in the past, and caused problems, check for it.
			if(currentTracker != null && previousTracker != null &&
					JavaArrays.Equals(currentTracker.outgoingKey, previousTracker.outgoingKey) &&
					JavaArrays.Equals(currentTracker.incommingKey, previousTracker.incommingKey))
				Logger.Error(this, "currentTracker key equals previousTracker key: cur "+currentTracker+" prev "+previousTracker);
			if(previousTracker != null && unverifiedTracker != null &&
					JavaArrays.Equals(previousTracker.outgoingKey, unverifiedTracker.outgoingKey) &&
					JavaArrays.Equals(previousTracker.incommingKey, unverifiedTracker.incommingKey))
				Logger.Error(this, "previousTracker key equals unverifiedTracker key: prev "+previousTracker+" unv "+unverifiedTracker);
			timeLastSentPacket = now;
			if(packetFormat == null) {
				packetFormat = new NewPacketFormat(this, ourInitialMsgID, theirInitialMsgID);
			}
			// Completed setup counts as received data packet, for purposes of avoiding spurious disconnections.
			timeLastReceivedPacket = now;
			timeLastReceivedDataPacket = now;
			timeLastReceivedAck = now;
		}
		if(messagesTellDisconnected != null) {
			foreach (MessageItem item in messagesTellDisconnected) {
				item.OnDisconnect();
			}
		}

		if(bootIDChanged) {
			node.GetLocationManager().LostOrRestartedNode(this);
			node.GetUSM().OnRestart(this);
			node.GetTracker().OnRestartOrDisconnect(this);
		}
		if(oldPrev != null) oldPrev.Disconnected();
		if(oldCur != null) oldCur.Disconnected();
		if(oldPacketFormat != null) {
			IList<MessageItem> tellDisconnect = oldPacketFormat.OnDisconnect();
			if(tellDisconnect != null)
				foreach (MessageItem item in tellDisconnect) {
					item.OnDisconnect();
				}
		}
		PacketThrottle throttle;
		lock (this) {
			throttle = _lastThrottle;
		}
		if(throttle != null) throttle.MaybeDisconnected();
		Logger.Normal(this, "Completed handshake with " + this + " on " + replyTo + " - current: " + currentTracker +
			" old: " + previousTracker + " unverified: " + unverifiedTracker + " bootID: " + thisBootID + (bootIDChanged ? "(changed) " : "") + " for " + ShortToString());

		SetPeerNodeStatus(now);

		if(newer || older || !IsConnected())
			node.GetPeers().Disconnected(this);
		else if(!wasARekey) {
			node.GetPeers().AddConnectedPeer(this);
			MaybeOnConnect();
		}
		
		crypto.MaybeBootConnection(this, replyTo.GetFreenetAddress());

		return trackerID;
	}

	protected internal abstract void MaybeClearPeerAddedTimeOnConnect();

	public virtual long GetBootID() {
		return bootID.Get();
	}
	private readonly object arkFetcherSync = new object();

	internal virtual void StartARKFetcher() {
		// FIXME any way to reduce locking here?
		if(!node.IsEnableARKs()) return;
		lock (arkFetcherSync) {
			if(myARK == null) {
				Logger.Minor(this, "No ARK for " + this + " !!!!");
				return;
			}
			if(arkFetcher == null) {
				Logger.Minor(this, "Starting ARK fetcher for " + this + " : " + myARK);
				arkFetcher = node.GetClientCore().GetUskManager().SubscribeContent(myARK, this, true, node.GetArkFetcherContext(), RequestStarter.IMMEDIATE_SPLITFILE_PRIORITY_CLASS, node.GetNonPersistentClientRT());
			}
		}
	}

	protected internal virtual void StopARKFetcher() {
		if(!node.IsEnableARKs()) return;
		Logger.Minor(this, "Stopping ARK fetcher for " + this + " : " + myARK);
		// FIXME any way to reduce locking here?
		USKRetriever ret;
		lock (arkFetcherSync) {
			if(arkFetcher == null) {
				if(logMINOR) Logger.Minor(this, "ARK fetcher not running for "+this);
				return;
			}
			ret = arkFetcher;
			arkFetcher = null;
		}
		USKRetriever unsub = ret;
		node.GetExecutor().Execute(() => node.GetClientCore().GetUskManager().UnsubscribeContent(myARK, unsub, true));
	}


	// Both at IMMEDIATE_SPLITFILE_PRIORITY_CLASS because we want to compete with FMS, not
	// wipe it out!

	public virtual short GetPollingPriorityNormal() {
		return RequestStarter.IMMEDIATE_SPLITFILE_PRIORITY_CLASS;
	}

	public virtual short GetPollingPriorityProgress() {
		return RequestStarter.IMMEDIATE_SPLITFILE_PRIORITY_CLASS;
	}

	internal bool sentInitialMessages;

	internal virtual void MaybeSendInitialMessages() {
		lock (this) {
			if(sentInitialMessages)
				return;
			if(currentTracker != null)
				sentInitialMessages = true;
			else
				return;
		}

		SendInitialMessages();
	}

	/**
	* Send any high level messages that need to be sent on connect.
	*/
	protected internal virtual void SendInitialMessages() {
		Message locMsg = DMT.CreateFNPLocChangeNotificationNew(node.GetLocationManager().GetLocation(), node.GetPeers().GetPeerLocationDoubles(true));
		Message ipMsg = DMT.CreateFNPDetectedIPAddress(GetPeer());
		Message timeMsg = DMT.CreateFNPTime(Java.CurrentTimeMillis());
		Message dRoutingMsg = DMT.CreateRoutingStatus(!disableRoutingHasBeenSetLocally);
		Message uptimeMsg = DMT.CreateFNPUptime((byte)(int)(100*node.GetUptimeEstimator().GetUptime()));

		try {
			if(IsRealConnection())
				SendAsync(locMsg, null, node.GetNodeStats().initialMessagesCtr);
			SendAsync(ipMsg, null, node.GetNodeStats().initialMessagesCtr);
			SendAsync(timeMsg, null, node.GetNodeStats().initialMessagesCtr);
			SendAsync(dRoutingMsg, null, node.GetNodeStats().initialMessagesCtr);
			SendAsync(uptimeMsg, null, node.GetNodeStats().initialMessagesCtr);
		} catch(NotConnectedException e) {
			Logger.Error(this, "Completed handshake with " + GetPeer() + " but disconnected (" + isConnected + ':' + currentTracker + "!!!: " + e, e);
		}

		SendConnectedDiffNoderef();
	}

	private void SendIPAddressMessage() {
		Message ipMsg = DMT.CreateFNPDetectedIPAddress(GetPeer());
		try {
			SendAsync(ipMsg, null, node.GetNodeStats().changedIPCtr);
		} catch(NotConnectedException e) {
			Logger.Normal(this, "Sending IP change message to " + this + " but disconnected: " + e, e);
		}
	}

	/**
	* Called when a packet is successfully decrypted on a given
	* SessionKey for this node. Will promote the unverifiedTracker
	* if necessary.
	*/
	public virtual void Verified(SessionKey tracker) {
		long now = Java.CurrentTimeMillis();
		SessionKey completelyDeprecatedTracker;
		lock (this) {
			if(tracker == unverifiedTracker) {
				if(logMINOR)
					Logger.Minor(this, "Promoting unverified tracker " + tracker + " for " + GetPeer());
				completelyDeprecatedTracker = previousTracker;
				previousTracker = currentTracker;
				currentTracker = unverifiedTracker;
				unverifiedTracker = null;
				isConnected.JSet(true, now);
				neverConnected = false;
				MaybeClearPeerAddedTimeOnConnect();
				ctx = null;
			} else
				return;
		}
		MaybeSendInitialMessages();
		SetPeerNodeStatus(now);
		node.GetPeers().AddConnectedPeer(this);
		MaybeOnConnect();
		if(completelyDeprecatedTracker != null) {
			completelyDeprecatedTracker.Disconnected();
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private bool InvalidVersion() {
		return bogusNoderef || ForwardInvalidVersion() || ReverseInvalidVersion();
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private bool ForwardInvalidVersion() {
		return !Version.CheckGoodVersion(version);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private bool ReverseInvalidVersion() {
		if(IgnoreLastGoodVersion()) return false;
		return !Version.CheckArbitraryGoodVersion(Version.GetVersionString(), lastGoodVersion);
	}

	/**
	 * The same as isUnroutableOlderVersion, but not synchronized.
	 */
	public virtual bool PublicInvalidVersion() {
		return unroutableOlderVersion;
	}

	/**
	 * The same as inUnroutableNewerVersion.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool PublicReverseInvalidVersion() {
		return unroutableNewerVersion;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool DontRoute() {
		return disableRouting;
	}

	/**
	* Process a differential node reference
	* The identity must not change, or we throw.
	*/
	public virtual void ProcessDiffNoderef(SimpleFieldSet fs) {
		ProcessNewNoderef(fs, false, true, false);
		// Send UOMAnnouncement only *after* we know what the other side's version.
		if(IsRealConnection())
		    node.GetNodeUpdater().MaybeSendUOMAnnounce(this);
	}

	/**
	* Process a new nodereference, in compressed form.
	* The identity must not change, or we throw.
	*/
	private void ProcessNewNoderef(byte[] data, int offset, int length) {
		SimpleFieldSet fs = CompressedNoderefToFieldSet(data, offset, length);
		ProcessNewNoderef(fs, false, false, false);
	}

	internal static SimpleFieldSet CompressedNoderefToFieldSet(byte[] data, int offset, int length) {
		if(length <= 5)
			throw new FSParseException("Too short");
		int firstByte = data[offset];
		offset++;
		length--;
		if((firstByte & 0x2) == 2) { // DSAcompressed group; legacy
			offset++;
			length--;
		}
		// Is it compressed?
		if((firstByte & 1) == 1) {
			try {
				// Gzipped
				Inflater i = new Inflater();
				i.SetInput(data, offset, length);
				// We shouldn't ever need a 4096 bytes long ref!
				byte[] output = new byte[4096];
				length = i.Inflate(output, 0, output.Length);
				// Finished
				data = output;
				offset = 0;
				if(logMINOR)
					Logger.Minor(typeof(PeerNode), "We have decompressed a "+length+" bytes big reference.");
			} catch(DataFormatException e) {
				throw new FSParseException("Invalid compressed data");
			}
		}
		if(logMINOR)
			Logger.Minor(typeof(PeerNode), "Reference: " + HexUtil.BytesToHex(data, offset, length) + '(' + length + ')');

		// Now decode it
		MemoryStream bais = new MemoryStream(data, offset, length);
		TextReader isr = JavaCharsets.NewReader(bais, Encoding.UTF8);
		TextReader br = isr;
		try {
			return new SimpleFieldSet(br, false, true);
		} catch(IOException e) {
			throw (FSParseException)new FSParseException("Impossible: " + e).InitCause(e);
		}
	}

	/**
	* Process a new nodereference, as a SimpleFieldSet.
	*/
	protected internal virtual void ProcessNewNoderef(SimpleFieldSet fs, bool forARK, bool forDiffNodeRef, bool forFullNodeRef) {
		if(logMINOR)
			Logger.Minor(this, "Parsing: \n" + fs);
		bool changedAnything = InnerProcessNewNoderef(fs, forARK, forDiffNodeRef, forFullNodeRef) || forARK;
		if(changedAnything && !IsSeed())
		    WritePeers();
		// FIXME should this be urgent if IPs change? Dunno.
	}

	/**
	* The synchronized part of processNewNoderef
	* @throws FSParseException
	*/
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] protected internal virtual bool InnerProcessNewNoderef(SimpleFieldSet fs, bool forARK, bool forDiffNodeRef, bool forFullNodeRef) {
		
		bool shouldUpdatePeerCounts = false;
		
		if(forFullNodeRef) {
		    // Check the signature.
			try {
				if(!VerifyReferenceSignature(fs))
	                throw new FSParseException("Invalid signature");
			} catch (ReferenceSignatureVerificationException e) {
                throw new FSParseException("Invalid signature");
            }
		}
		
		// Anything may be omitted for a differential node reference
		bool changedAnything = false;
		if(!forDiffNodeRef && fs.GetBoolean("testnet", false)) {
			string err = "Preventing connection to node " + GetPeer() +" - testnet is enabled!";
			Logger.Error(this, err);
			throw new FSParseException(err);
		}
		string s = fs.JGet("opennet");
		if(s == null && forFullNodeRef)
			throw new FSParseException("No opennet ref");
		else if(s != null) {
			try {
				bool b = Fields.StringToBool(s);
				if(b != IsOpennetForNoderef())
					throw new FSParseException("Changed opennet status?!?!?!? expected="+IsOpennetForNoderef()+" but got "+b+" ("+s+") on "+this);
			} catch (FormatException e) {
				throw new FSParseException("Cannot parse opennet=\""+s+"\"", e);
			}
		}
			string identityString = fs.JGet("identity");
			if(identityString == null && forFullNodeRef) {
				if(IsDarknet())
					throw new FSParseException("No identity!");
				else if(logMINOR)
					Logger.Minor(this, "didn't send an identity;"
					  + " let's assume it's pre-1471");
			} else if(identityString != null) {
				try {
					byte[] id = Base64.Decode(identityString);
					if (!JavaArrays.Equals(id, identity))
						throw new FSParseException("Changing the identity");
				} catch (Exception e) when (e is FormatException || e is IllegalBase64Exception) {
					throw new FSParseException(e);
				}
			}
		
		string newVersion = fs.JGet("version");
		if(newVersion == null) {
			// Version may be ommitted for an ARK.
			if(!forARK && !forDiffNodeRef)
				throw new FSParseException("No version");
		} else {
			if(!newVersion.JEquals(version))
				changedAnything = true;
			version = newVersion;
			if(version != null) {
				try {
					simpleVersion = Version.GetArbitraryBuildNumber(version);
				} catch (VersionParseException e) {
					Logger.Error(this, "Bad version: " + version + " : " + e, e);
				}
			}
			Version.SeenVersion(newVersion);
		}
		string newLastGoodVersion = fs.JGet("lastGoodVersion");
		if(newLastGoodVersion != null) {
			// Can be null if anon auth or if forDiffNodeRef.
			lastGoodVersion = newLastGoodVersion;
		} else if(forFullNodeRef)
			throw new FSParseException("No lastGoodVersion");

		UpdateVersionRoutablity();

		string locationString = fs.JGet("location");
		if(locationString != null) {
			double newLoc = Location.GetLocation(locationString);
			if (!Location.IsValid(newLoc)) {
				if(logMINOR)
					Logger.Minor(this, "Invalid or null location, waiting for FNPLocChangeNotification: locationString=" + locationString);
			} else {
				double oldLoc = location.SetLocation(newLoc);
				if(!Location.Equals(oldLoc, newLoc)) {
					if(!Location.IsValid(oldLoc))
						shouldUpdatePeerCounts = true;
					changedAnything = true;
				}
			}
		}
		try {
			string[] physical= fs.GetAll("physical.udp");
			if(physical != null) {
				IList<Peer> oldNominalPeer = nominalPeer;

				nominalPeer = new List<Peer>(physical.Length);

				Peer[] oldPeers = oldNominalPeer.JToArray<Peer>();

				foreach (string phys in physical) {
					Peer p;
					try {
						p = new Peer(phys, true, true);
					} catch (Exception e) when (e is HostnameSyntaxException || e is PeerParseException || e is UnknownHostException) {
						Logger.Error(this, "Invalid hostname or IP Address syntax error while parsing new peer reference: " + phys);
						continue;
					}
					if(!nominalPeer.JContains(p)) {
						if(oldNominalPeer.JContains(p)) {
							// Do nothing
							// .contains() will .equals() on each, and equals() will propagate the looked-up IP if necessary.
							// This is obviously O(n^2), but it doesn't matter, there will be very few peers.
						}
						nominalPeer.JAdd(p);
					}
				}
				SortNominalPeer();
				// XXX should we trigger changedAnything on *any* change, or on just *addition* of new addresses
				if(!JavaArrays.Equals(oldPeers, nominalPeer.JToArray<Peer>())) {
					changedAnything = true;
					if(logMINOR) Logger.Minor(this, "Got new physical.udp for "+this+" : "+JavaArrays.ToString(nominalPeer.ToArray()));
					// Look up the DNS names if any ASAP
					lastAttemptedHandshakeIPUpdateTime = 0;
					// Clear nonces to prevent leak. Will kill any in-progress connect attempts, but that is okay because
					// either we got an ARK which changed our peers list, or we just connected.
					jfkNoncesSent.Clear();
				}

			} else if(forARK || forFullNodeRef) {
				// Connection setup doesn't include a physical.udp.
				// Differential noderefs only include it on the first one after connect.
				Logger.Error(this, "ARK noderef has no physical.udp for "+this+" : forDiffNodeRef="+forDiffNodeRef+" forARK="+forARK);
				if(forFullNodeRef)
					throw new FSParseException("ARK noderef has no physical.udp");
			}
		} catch(Exception e1) {
			Logger.Error(this, "Caught "+e1, e1);
			throw new FSParseException(e1);
		}

		if(logMINOR)
			Logger.Minor(this, "Parsed successfully; changedAnything = " + changedAnything);

		int[] newNegTypes = fs.GetIntArray("auth.negTypes");

		bool refHadNegTypes = false;

		if(newNegTypes == null || newNegTypes.Length == 0) {
			newNegTypes = new int[]{0};
		} else {
			refHadNegTypes = true;
		}
		if(!forDiffNodeRef || refHadNegTypes) {
			if(!JavaArrays.Equals(negTypes, newNegTypes)) {
				changedAnything = true;
				negTypes = newNegTypes;
			}
		}

		/* Read the ECDSA key material for the peer */
		SimpleFieldSet sfs = fs.Subset("ecdsa.P256");
		if(sfs != null) {
			byte[] pub;
			try {
				pub = Base64.Decode(sfs.JGet("pub"));
			} catch (IllegalBase64Exception e) {
				Logger.Error(this, "Caught " + e + " parsing ECC pubkey", e);
				throw new FSParseException(e);
			}
			if (pub.Length > ECDSA.Curves.P256.modulusSize)
				throw new FSParseException("ecdsa.P256.pub is not the right size!");
			ECPublicKey key = ECDSA.GetPublicKey(pub, ECDSA.Curves.P256);
			if (key == null)
				throw new FSParseException("ecdsa.P256.pub is invalid!");
			if (!key.JEquals(peerECDSAPubKey)) {
				Logger.Error(this, "Tried to change ECDSA key on " + UserToString()
						   + " - did neighbour try to downgrade? Rejecting...");
				throw new FSParseException("Changing ECDSA key not allowed!");
			}
		}

		if(ParseARK(fs, false, forDiffNodeRef))
			changedAnything = true;
		if(shouldUpdatePeerCounts) {
			node.GetExecutor().Execute(new Runnable(() => {
					node.GetPeers().UpdatePMUserAlert();
				}));

		}
		return changedAnything;
	}

	/**
	 * Get a PeerNodeStatus for this node.
	 * @param noHeavy If true, avoid any expensive operations e.g. the message count hashtables.
	 */
	public abstract PeerNodeStatus GetStatus(bool noHeavy);

	public virtual string GetTMCIPeerInfo() {
		long now = Java.CurrentTimeMillis();
		int idle = -1;
		lock (this) {
			idle = (int) ((now - timeLastReceivedPacket) / 1000);
		}
		if((GetPeerNodeStatus() == PeerManager.PEER_NODE_STATUS_NEVER_CONNECTED) && (GetPeerAddedTime() > 1))
			idle = (int) ((now - GetPeerAddedTime()) / 1000);
		return JavaString.ValueOf(GetPeer()) + '\t' + GetIdentityString() + '\t' + GetLocation() + '\t' + GetPeerNodeStatusString() + '\t' + idle;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual string GetVersion() {
		return version;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private string GetLastGoodVersion() {
		return lastGoodVersion;
	}

	private int simpleVersion;

	public virtual int GetSimpleVersion() {
		return simpleVersion;
	}

	/**
	* Write the peer's noderef to disk
	*/
	public virtual void Write(TextWriter w) {
		SimpleFieldSet fs = ExportFieldSet();
		SimpleFieldSet meta = ExportMetadataFieldSet(Java.CurrentTimeMillis());
		if(!meta.JIsEmpty())
			fs.JPut("metadata", meta);
		fs.WriteTo(w);
	}

	/**
	 * (both metadata + normal fieldset but atomically)
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual SimpleFieldSet ExportDiskFieldSet() {
		SimpleFieldSet fs = ExportFieldSet();
		SimpleFieldSet meta = ExportMetadataFieldSet(Java.CurrentTimeMillis());
		if(!meta.JIsEmpty())
			fs.JPut("metadata", meta);
		if(fullFieldSet != null)
			fs.JPut("full", fullFieldSet);
		return fs;
	}

	/**
	* Export metadata about the node as a SimpleFieldSet
	*/
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual SimpleFieldSet ExportMetadataFieldSet(long now) {
		SimpleFieldSet fs = new SimpleFieldSet(true);
		if(GetPeer() != null)
			fs.PutSingle("detected.udp", GetPeer().ToStringPrefNumeric());
		if(LastReceivedPacketTime() > 0)
			fs.JPut("timeLastReceivedPacket", timeLastReceivedPacket);
		if(LastReceivedAckTime() > 0)
			fs.JPut("timeLastReceivedAck", timeLastReceivedAck);
		long timeLastConnected = isConnected.GetTimeLastTrue(now);
		if(timeLastConnected > 0)
			fs.JPut("timeLastConnected", timeLastConnected);
		if(TimeLastRoutable() > 0)
			fs.JPut("timeLastRoutable", timeLastRoutable);
		if(GetPeerAddedTime() > 0 && ShouldExportPeerAddedTime())
			fs.JPut("peerAddedTime", peerAddedTime);
		if(neverConnected)
			fs.PutSingle("neverConnected", "true");
		if(hadRoutableConnectionCount > 0)
			fs.JPut("hadRoutableConnectionCount", hadRoutableConnectionCount);
		if(routableConnectionCheckCount > 0)
			fs.JPut("routableConnectionCheckCount", routableConnectionCheckCount);
		double[] peerLocs = GetPeersLocationArray();
		if(peerLocs != null)
			fs.JPut("peersLocation", peerLocs);
		return fs;
	}

	// Opennet peers don't persist or export the peer added time.
	protected internal abstract bool ShouldExportPeerAddedTime();

	/**
	* Export volatile data about the node as a SimpleFieldSet
	*/
	public virtual SimpleFieldSet ExportVolatileFieldSet() {
		SimpleFieldSet fs = new SimpleFieldSet(true);
		long now = Java.CurrentTimeMillis();
		lock (this) {
			fs.JPut("averagePingTime", AveragePingTime());
			long idle = now - LastReceivedPacketTime();
			if(idle > ((long)(60) * 1000) && -1 != LastReceivedPacketTime())

				fs.JPut("idle", idle);
			if(peerAddedTime > 1)
				fs.JPut("peerAddedTime", peerAddedTime);
			fs.PutSingle("lastRoutingBackoffReasonRT", lastRoutingBackoffReasonRT);
			fs.PutSingle("lastRoutingBackoffReasonBulk", lastRoutingBackoffReasonBulk);
			fs.JPut("routingBackoffPercent", backedOffPercent.CurrentValue() * 100);
			fs.JPut("routingBackoffRT", Math.Max(Math.Max(routingBackedOffUntilRT, transferBackedOffUntilRT) - now, 0));
			fs.JPut("routingBackoffBulk", Math.Max(Math.Max(routingBackedOffUntilBulk, transferBackedOffUntilBulk) - now, 0));
			fs.JPut("routingBackoffLengthRT", routingBackoffLengthRT);
			fs.JPut("routingBackoffLengthBulk", routingBackoffLengthBulk);
			fs.JPut("overloadProbability", GetPRejected() * 100);
			fs.JPut("percentTimeRoutableConnection", GetPercentTimeRoutableConnection() * 100);
		}
		fs.PutSingle("status", GetPeerNodeStatusString());
		return fs;
	}

	/**
	* Export the peer's noderef as a SimpleFieldSet
	*/
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual SimpleFieldSet ExportFieldSet() {
		SimpleFieldSet fs = new SimpleFieldSet(true);
		if(GetLastGoodVersion() != null)
			fs.PutSingle("lastGoodVersion", lastGoodVersion);
		foreach (Peer peer in nominalPeer) {
			fs.PutAppend("physical.udp", peer.ToString());
		}
		fs.JPut("auth.negTypes", negTypes);
		fs.PutSingle("identity", GetIdentityString());
		fs.JPut("location", GetLocation());
		fs.JPut("testnet", testnetEnabled);
		fs.PutSingle("version", version);
		fs.JPut("ecdsa", ECDSA.Curves.P256.GetSFS(peerECDSAPubKey));

		if(myARK != null) {
			// Decrement it because we keep the number we would like to fetch, not the last one fetched.
			fs.JPut("ark.number", myARK.suggestedEdition - 1);
			fs.PutSingle("ark.pubURI", myARK.GetBaseSSK().ToString(false, false));
		}
		fs.JPut("opennet", IsOpennetForNoderef());
		fs.JPut("seed", IsSeed());
		fs.JPut("totalInput", GetTotalInputBytes());
		fs.JPut("totalOutput", GetTotalOutputBytes());
		return fs;
	}

	/** @return True if the node is a full darknet peer ("Friend"), which should usually be in
	 * the darknet routing table. */
	public abstract bool IsDarknet();

	/** @return True if the node is a full opennet peer ("Stranger"), which should usually be in
	 * the OpennetManager and opennet routing table. */
	public abstract bool IsOpennet();
	
	/** @return Expected value of "opennet=" in the noderef. This returns true if the node is an
	 * actual opennet peer, but also if the node is a seed client or seed server, even though they
	 * are never part of the routing table. This also determines whether we use the opennet or
	 * darknet NodeCrypto. */
	public abstract bool IsOpennetForNoderef();

	/** @return True if the node is a seed client or seed server. These are never in the routing
	 * table, but their noderefs should still say opennet=true. */
	public abstract bool IsSeed();
	
	/**
	* @return The time at which we last connected (or reconnected).
	*/
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long TimeLastConnectionCompleted() {
		return connectedTime;
	}

	public bool Equals(object o) {
		if(o == this)
			return true;
		if(o is PeerNode) {
			PeerNode pn = (PeerNode) o;
			return JavaArrays.Equals(pn.peerECDSAPubKeyHash, peerECDSAPubKeyHash);
		} else
			return false;
	}

	public int GetHashCode() {
		return hashCode;
	}

	public virtual bool IsRoutingBackedOff(long ignoreBackoffUnder, bool realTime) {
		long now = Java.CurrentTimeMillis();
		double pingTime;
		lock (this) {
			long routingBackedOffUntil = realTime ? routingBackedOffUntilRT : routingBackedOffUntilBulk;
			if(now < routingBackedOffUntil) {
				if(routingBackedOffUntil - now >= ignoreBackoffUnder) return true;
			}
			long transferBackedOffUntil = realTime ? transferBackedOffUntilRT : transferBackedOffUntilBulk;
			if(now < transferBackedOffUntil) {
				if(transferBackedOffUntil - now >= ignoreBackoffUnder) return true;
			}
			if(IsInMandatoryBackoff(now, realTime)) return true;
			pingTime = AveragePingTime();
		}
		if(pingTime > MaxPeerPingTime()) return true;
		return false;
	}
	
	public virtual bool IsRoutingBackedOff(bool realTime) {
		long now = Java.CurrentTimeMillis();
		double pingTime;
		lock (this) {
			long routingBackedOffUntil = realTime ? routingBackedOffUntilRT : routingBackedOffUntilBulk;
			long transferBackedOffUntil = realTime ? transferBackedOffUntilRT : transferBackedOffUntilBulk;
			if(now < routingBackedOffUntil || now < transferBackedOffUntil) return true;
			pingTime = AveragePingTime();
		}
		if(pingTime > MaxPeerPingTime()) return true;
		return false;
	}
	
	public virtual bool IsRoutingBackedOffEither() {
		long now = Java.CurrentTimeMillis();
		double pingTime;
		lock (this) {
			long routingBackedOffUntil = Math.Max(routingBackedOffUntilRT, routingBackedOffUntilBulk);
			long transferBackedOffUntil = Math.Max(transferBackedOffUntilRT, transferBackedOffUntilBulk);
			if(now < routingBackedOffUntil || now < transferBackedOffUntil) return true;
			pingTime = AveragePingTime();
		}
		if(pingTime > MaxPeerPingTime()) return true;
		return false;
	}
	
	internal long routingBackedOffUntilRT = -1;
	internal long routingBackedOffUntilBulk = -1;
	/** Initial nominal routing backoff length */
	internal static readonly int INITIAL_ROUTING_BACKOFF_LENGTH = (int) ((long)(1) * 1000);
	/** How much to multiply by during fast routing backoff */

	internal const int BACKOFF_MULTIPLIER = 2;
	/** Maximum upper limit to routing backoff slow or fast */
	internal static readonly int MAX_ROUTING_BACKOFF_LENGTH = (int) ((long)(8) * 60000);
	/** Current nominal routing backoff length */

	// Transfer Backoff

	internal long transferBackedOffUntilRT = -1;
	internal long transferBackedOffUntilBulk = -1;
	internal static readonly int INITIAL_TRANSFER_BACKOFF_LENGTH = (int) ((long)(30) * 1000); // 60 seconds, but it starts at twice this.
	internal const int TRANSFER_BACKOFF_MULTIPLIER = 2;
	internal static readonly int MAX_TRANSFER_BACKOFF_LENGTH = (int) ((long)(8) * 60000);

	internal int transferBackoffLengthRT = INITIAL_TRANSFER_BACKOFF_LENGTH;
	internal int transferBackoffLengthBulk = INITIAL_TRANSFER_BACKOFF_LENGTH;

	internal int routingBackoffLengthRT = INITIAL_ROUTING_BACKOFF_LENGTH;
	internal int routingBackoffLengthBulk = INITIAL_ROUTING_BACKOFF_LENGTH;
	/** Last backoff reason */
	internal string lastRoutingBackoffReasonRT;
	internal string lastRoutingBackoffReasonBulk;
	/** Previous backoff reason (used by setPeerNodeStatus)*/
	internal string previousRoutingBackoffReasonRT;
	internal string previousRoutingBackoffReasonBulk;
	/* percent of time this peer is backed off */
	private readonly IRunningAverage backedOffPercent;
	private readonly IRunningAverage backedOffPercentRT;
	private readonly IRunningAverage backedOffPercentBulk;
	/* time of last sample */
	private long lastSampleTime = long.MaxValue;
	
	// Separate, mandatory backoff mechanism for when nodes are consistently sending unexpected soft rejects.
	// E.g. when load management predicts GUARANTEED and yet we are rejected.
	// This can happen when the peer's view of how many of our requests are running is different to our view.
	// But there has not been a timeout, so we haven't called fatalTimeout() and reconnected.
	
	// FIXME 3 different kinds of backoff? Can we get rid of some???
	
	internal long mandatoryBackoffUntilRT = -1;
	internal int mandatoryBackoffLengthRT = INITIAL_MANDATORY_BACKOFF_LENGTH;
	internal long mandatoryBackoffUntilBulk = -1;
	internal int mandatoryBackoffLengthBulk = INITIAL_MANDATORY_BACKOFF_LENGTH;
	internal static readonly int INITIAL_MANDATORY_BACKOFF_LENGTH = (int) ((long)(1) * 1000);
	internal const int MANDATORY_BACKOFF_MULTIPLIER = 2;
	internal static readonly int MAX_MANDATORY_BACKOFF_LENGTH = (int) ((long)(5) * 60000);

	/** When load management predicts that a peer will definitely accept the request, both
	 * before it was sent and after we got the rejected, we go into mandatory backoff. */
	public virtual void EnterMandatoryBackoff(string reason, bool realTime) {
		long now = Java.CurrentTimeMillis();
		lock (this) {
			long mandatoryBackoffUntil = realTime ? mandatoryBackoffUntilRT : mandatoryBackoffUntilBulk;
			int mandatoryBackoffLength = realTime ? mandatoryBackoffLengthRT : mandatoryBackoffLengthBulk;
			if(mandatoryBackoffUntil > -1 && mandatoryBackoffUntil > now) return;
			Logger.Error(this, "Entering mandatory backoff for "+this + (realTime ? " (realtime)" : " (bulk)"));
			mandatoryBackoffUntil = now + (mandatoryBackoffLength / 2) +
				random.NextInt(mandatoryBackoffLength / 2);
			mandatoryBackoffLength *= MANDATORY_BACKOFF_MULTIPLIER;
			node.GetNodeStats().ReportMandatoryBackoff(reason, mandatoryBackoffUntil - now, realTime);
			if(realTime) {
				mandatoryBackoffLengthRT = mandatoryBackoffLength;
				mandatoryBackoffUntilRT = mandatoryBackoffUntil;
			} else {
				mandatoryBackoffLengthBulk = mandatoryBackoffLength;
				mandatoryBackoffUntilBulk = mandatoryBackoffUntil;
			}
			SetLastBackoffReason(reason, realTime);
		}
		if(realTime)
			outputLoadTrackerRealTime.FailSlotWaiters(true);
		else
			outputLoadTrackerBulk.FailSlotWaiters(true);
	}
	
	/** Called when a request is accepted. We don't wait for completion, unlike 
	 * successNotOverload(). */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void ResetMandatoryBackoff(bool realTime) {
		if(realTime)
			mandatoryBackoffLengthRT = INITIAL_MANDATORY_BACKOFF_LENGTH;
		else
			mandatoryBackoffLengthBulk = INITIAL_MANDATORY_BACKOFF_LENGTH;
	}
	
	/**
	 * Track the percentage of time a peer spends backed off
	 */
	private void ReportBackoffStatus(long now) {
		lock (this) {
			if(now > lastSampleTime) { // don't report twice in the same millisecond
				double report = 0.0;
				if(now > routingBackedOffUntilRT) { // not backed off
					if(lastSampleTime > routingBackedOffUntilRT) { // last sample after last backoff
						backedOffPercentRT.Report(0.0);
						report = 0.0;
					}else {
						if(routingBackedOffUntilRT > 0) {
							report = (double) (routingBackedOffUntilRT - lastSampleTime) / (double) (now - lastSampleTime);
							backedOffPercentRT.Report(report);
						}
					}
				} else {
					report = 0.0;
					backedOffPercentRT.Report(1.0);
				}
				
				if(now > routingBackedOffUntilBulk) { // not backed off
					if(lastSampleTime > routingBackedOffUntilBulk) { // last sample after last backoff
						report = 0.0;
						backedOffPercentBulk.Report(0.0);
					}else {
						if(routingBackedOffUntilBulk > 0) {
							double myReport = (double) (routingBackedOffUntilBulk - lastSampleTime) / (double) (now - lastSampleTime);
							backedOffPercentBulk.Report(myReport);
							if(report > myReport) report = myReport;
						}
					}
				} else {
					backedOffPercentBulk.Report(1.0);
				}
				backedOffPercent.Report(report);
			}
			lastSampleTime = now;
		}
	}

	/**
	 * Got a local RejectedOverload.
	 * Back off this node for a while.
	 */
	public virtual void LocalRejectedOverload(string reason, bool realTime) {
		; // assert reason.JIndexOf(' ') == -1
		pRejected.Report(1.0);
		if(logMINOR)
			Logger.Minor(this, "Local rejected overload (" + reason + ") on " + this + " : pRejected=" + pRejected.CurrentValue());
		long now = Java.CurrentTimeMillis();
		Peer peer = GetPeer();
		ReportBackoffStatus(now);
		// We need it because of nested locking on getStatus()
		lock (this) {
			// Don't back off any further if we are already backed off
			long routingBackedOffUntil = realTime ? routingBackedOffUntilRT : routingBackedOffUntilBulk;
			int routingBackoffLength = realTime ? routingBackoffLengthRT : routingBackoffLengthBulk;
			if(now > routingBackedOffUntil) {
				routingBackoffLength = routingBackoffLength * BACKOFF_MULTIPLIER;
				if(routingBackoffLength > MAX_ROUTING_BACKOFF_LENGTH)
					routingBackoffLength = MAX_ROUTING_BACKOFF_LENGTH;
				int x = random.NextInt(routingBackoffLength);
				routingBackedOffUntil = now + x;
				node.GetNodeStats().ReportRoutingBackoff(reason, x, realTime);
				if(logMINOR) {
					string reasonWrapper = "";
					if(!reason.JIsEmpty())
						reasonWrapper = " because of '" + reason + '\'';
					Logger.Minor(this, "Backing off" + reasonWrapper + ": routingBackoffLength=" + routingBackoffLength + ", until " + x + "ms on " + peer);
				}
				if(realTime) {
					routingBackedOffUntilRT = routingBackedOffUntil;
					routingBackoffLengthRT = routingBackoffLength;
				} else {
					routingBackedOffUntilBulk = routingBackedOffUntil;
					routingBackoffLengthBulk = routingBackoffLength;
				}
			} else {
				if(logMINOR)
					Logger.Minor(this, "Ignoring localRejectedOverload: " + (routingBackedOffUntil - now) + "ms remaining on routing backoff on " + peer);
				return;
			}
			SetLastBackoffReason(reason, realTime);
		}
		SetPeerNodeStatus(now);
		if(realTime)
			outputLoadTrackerRealTime.FailSlotWaiters(true);
		else
			outputLoadTrackerBulk.FailSlotWaiters(true);
	}

	/**
	 * Didn't get RejectedOverload.
	 * Reset routing backoff.
	 */
	public virtual void SuccessNotOverload(bool realTime) {
		pRejected.Report(0.0);
		if(logMINOR)
			Logger.Minor(this, "Success not overload on " + this + " : pRejected=" + pRejected.CurrentValue());
		Peer peer = GetPeer();
		long now = Java.CurrentTimeMillis();
		ReportBackoffStatus(now);
		lock (this) {
			// Don't un-backoff if still backed off
			long until;
			if(now > (until = realTime ? routingBackedOffUntilRT : routingBackedOffUntilBulk)) {
				if(realTime)
					routingBackoffLengthRT = INITIAL_ROUTING_BACKOFF_LENGTH;
				else
					routingBackoffLengthBulk = INITIAL_ROUTING_BACKOFF_LENGTH;
				if(logMINOR)
					Logger.Minor(this, "Resetting routing backoff on " + peer);
			} else {
				if(logMINOR)
					Logger.Minor(this, "Ignoring successNotOverload: " + (until - now) + "ms remaining on routing backoff on " + peer);
				return;
			}
		}
		SetPeerNodeStatus(now);
	}

	/**
	 * A transfer failed.
	 * Back off this node for a while.
	 */
	public virtual void TransferFailed(string reason, bool realTime) {
		; // assert reason.JIndexOf(' ') == -1
		pRejected.Report(1.0);
		if(logMINOR)
			Logger.Minor(this, "Transfer failed (" + reason + ") on " + this + " : pRejected=" + pRejected.CurrentValue());
		long now = Java.CurrentTimeMillis();
		Peer peer = GetPeer();
		ReportBackoffStatus(now);
		// We need it because of nested locking on getStatus()
		lock (this) {
			// Don't back off any further if we are already backed off
			long transferBackedOffUntil = realTime ? transferBackedOffUntilRT : transferBackedOffUntilBulk;
			int transferBackoffLength = realTime ? transferBackoffLengthRT : transferBackoffLengthBulk;
			if(now > transferBackedOffUntil) {
				transferBackoffLength = transferBackoffLength * TRANSFER_BACKOFF_MULTIPLIER;
				if(transferBackoffLength > MAX_TRANSFER_BACKOFF_LENGTH)
					transferBackoffLength = MAX_TRANSFER_BACKOFF_LENGTH;
				int x = random.NextInt(transferBackoffLength);
				transferBackedOffUntil = now + x;
				node.GetNodeStats().ReportTransferBackoff(reason, x, realTime);
				if(logMINOR) {
					string reasonWrapper = "";
					if(!reason.JIsEmpty())
						reasonWrapper = " because of '" + reason + '\'';
					Logger.Minor(this, "Backing off (transfer)" + reasonWrapper + ": transferBackoffLength=" + transferBackoffLength + ", until " + x + "ms on " + peer);
				}
				if(realTime) {
					transferBackedOffUntilRT = transferBackedOffUntil;
					transferBackoffLengthRT = transferBackoffLength;
				} else {
					transferBackedOffUntilBulk = transferBackedOffUntil;
					transferBackoffLengthBulk = transferBackoffLength;
				}
			} else {
				if(logMINOR)
					Logger.Minor(this, "Ignoring transfer failure: " + (transferBackedOffUntil - now) + "ms remaining on transfer backoff on " + peer);
				return;
			}
			SetLastBackoffReason(reason, realTime);
		}
		if(realTime)
			outputLoadTrackerRealTime.FailSlotWaiters(true);
		else
			outputLoadTrackerBulk.FailSlotWaiters(true);
		SetPeerNodeStatus(now);
	}

	/**
	 * A transfer succeeded.
	 * Reset backoff.
	 */
	public virtual void TransferSuccess(bool realTime) {
		pRejected.Report(0.0);
		if(logMINOR)
			Logger.Minor(this, "Transfer success on " + this + " : pRejected=" + pRejected.CurrentValue());
		Peer peer = GetPeer();
		long now = Java.CurrentTimeMillis();
		ReportBackoffStatus(now);
		lock (this) {
			// Don't un-backoff if still backed off
			long until;
			if(now > (until = realTime ? transferBackedOffUntilRT : transferBackedOffUntilBulk)) {
				if(realTime)
					transferBackoffLengthRT = INITIAL_TRANSFER_BACKOFF_LENGTH;
				else
					transferBackoffLengthBulk = INITIAL_TRANSFER_BACKOFF_LENGTH;
				if(logMINOR)
					Logger.Minor(this, "Resetting transfer backoff on " + peer);
			} else {
				if(logMINOR)
					Logger.Minor(this, "Ignoring transfer success: " + (until - now) + "ms remaining on transfer backoff on " + peer);
				return;
			}
		}
		SetPeerNodeStatus(now);
	}


	// Relatively few as we only get one every 200ms*#nodes
	// We want to get reasonably early feedback if it's dropping all of them...

	internal const int MAX_PINGS = 5;
	internal long pingNumber;
	private readonly IRunningAverage pingAverage;

	/**
	 * @return The probability of a request sent to this peer being rejected (locally)
	 * due to overload, or timing out after being accepted.
	 */
	public virtual double GetPRejected() {
		return pRejected.CurrentValue();
	}

	public virtual double AveragePingTime() {
		return pingAverage.CurrentValue();
	}
	
	private bool reportedRTT;
	private double SRTT = 1000;
	private double RTTVAR = 0;
	private double RTO = 1000;
	
	/** Calculated as per RFC 2988 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual double AveragePingTimeCorrected() {
		return RTO;
	}

	public virtual void ReportThrottledPacketSendTime(long timeDiff, bool realTime) {
		// FIXME do we need this?
		if(logMINOR)
			Logger.Minor(this, "Reporting throttled packet send time: " + timeDiff + " to " + GetPeer()+" ("+(realTime?"realtime":"bulk")+")");
	}

	public virtual void SetRemoteDetectedPeer(Peer p) {
		this.remoteDetectedPeer = p;
	}

	public virtual Peer GetRemoteDetectedPeer() {
		return remoteDetectedPeer;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetRoutingBackoffLength(bool realTime) {
		return realTime ? routingBackoffLengthRT : routingBackoffLengthBulk;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetRoutingBackedOffUntil(bool realTime) {
		return Math.Max(realTime ? mandatoryBackoffUntilRT : mandatoryBackoffUntilBulk,
				Math.Max(                               
						realTime ? routingBackedOffUntilRT : routingBackedOffUntilBulk, 
								realTime ? transferBackedOffUntilRT : transferBackedOffUntilBulk));
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetRoutingBackedOffUntilMax() {
		return Math.Max(Math.Max(mandatoryBackoffUntilRT, mandatoryBackoffUntilBulk),
				Math.Max(
						Math.Max(routingBackedOffUntilRT, routingBackedOffUntilBulk),
						Math.Max(transferBackedOffUntilRT, transferBackedOffUntilBulk)));
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetRoutingBackedOffUntilRT() {
		return Math.Max(routingBackedOffUntilRT, transferBackedOffUntilRT);
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetRoutingBackedOffUntilBulk() {
		return Math.Max(routingBackedOffUntilBulk, transferBackedOffUntilBulk);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual string GetLastBackoffReason(bool realTime) {
		return realTime ? lastRoutingBackoffReasonRT : lastRoutingBackoffReasonBulk;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual string GetPreviousBackoffReason(bool realTime) {
		return realTime ? previousRoutingBackoffReasonRT : previousRoutingBackoffReasonBulk;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void SetLastBackoffReason(string s, bool realTime) {
		if(realTime)
			lastRoutingBackoffReasonRT = s;
		else
			lastRoutingBackoffReasonBulk = s;
	}

	public virtual void AddToLocalNodeSentMessagesToStatistic(Message m) {
		string messageSpecName;
		long count;

		messageSpecName = m.GetSpec().GetName();
		// Synchronize to make increments atomic.
		lock (localNodeSentMessageTypes) {
			count = localNodeSentMessageTypes.JGet(messageSpecName);
			if(count == null)
				count = 1L;
			else
				count = count + 1;
			localNodeSentMessageTypes.JPut(messageSpecName, count);
		}
	}

	public virtual void AddToLocalNodeReceivedMessagesFromStatistic(Message m) {
		string messageSpecName;
		long count;

		messageSpecName = m.GetSpec().GetName();
		// Synchronize to make increments atomic.
		lock (localNodeReceivedMessageTypes) {
			count = localNodeReceivedMessageTypes.JGet(messageSpecName);
			if(count == null)
				count = 1L;
			else
				count = count + 1;
			localNodeReceivedMessageTypes.JPut(messageSpecName, count);
		}
	}

	public virtual Dictionary<string,long> GetLocalNodeSentMessagesToStatistic() {
		// Must be synchronized *during the copy*
		lock (localNodeSentMessageTypes) {
			return new Dictionary<string,long>(localNodeSentMessageTypes);
		}
	}

	public virtual Dictionary<string,long> GetLocalNodeReceivedMessagesFromStatistic() {
		// Must be synchronized *during the copy*
		lock (localNodeReceivedMessageTypes) {
			return new Dictionary<string,long>(localNodeReceivedMessageTypes);
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual USK GetARK() {
		return myARK;
	}

	public virtual void GotARK(SimpleFieldSet fs, long fetchedEdition) {
		try {
			lock (this) {
				handshakeCount = 0;
				// edition +1 because we store the ARK edition that we want to fetch.
				if(myARK.suggestedEdition < fetchedEdition + 1)
					myARK = myARK.Copy(fetchedEdition + 1);
			}
			ProcessNewNoderef(fs, true, false, false);
		} catch(FSParseException e) {
			Logger.Error(this, "Invalid ARK update: " + e, e);
			// This is ok as ARKs are limited to 4K anyway.
			Logger.Error(this, "Data was: \n" + fs.ToString());
			lock (this) {
				handshakeCount = PeerNode.MAX_HANDSHAKE_COUNT;
			}
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual int GetPeerNodeStatus() {
		return peerNodeStatus;
	}

	public virtual string GetPeerNodeStatusString() {
		int status = GetPeerNodeStatus();
		return GetPeerNodeStatusString(status);
	}

	public static string GetPeerNodeStatusString(int status) {
		switch(status) {
			case PeerManager.PEER_NODE_STATUS_CONNECTED:
				return "CONNECTED";
			case PeerManager.PEER_NODE_STATUS_ROUTING_BACKED_OFF:
				return "BACKED OFF";
			case PeerManager.PEER_NODE_STATUS_TOO_NEW:
				return "TOO NEW";
			case PeerManager.PEER_NODE_STATUS_TOO_OLD:
				return "TOO OLD";
			case PeerManager.PEER_NODE_STATUS_DISCONNECTED:
				return "DISCONNECTED";
			case PeerManager.PEER_NODE_STATUS_NEVER_CONNECTED:
				return "NEVER CONNECTED";
			case PeerManager.PEER_NODE_STATUS_DISABLED:
				return "DISABLED";
			case PeerManager.PEER_NODE_STATUS_CLOCK_PROBLEM:
				return "CLOCK PROBLEM";
			case PeerManager.PEER_NODE_STATUS_CONN_ERROR:
				return "CONNECTION ERROR";
			case PeerManager.PEER_NODE_STATUS_ROUTING_DISABLED:
				return "ROUTING DISABLED";
			case PeerManager.PEER_NODE_STATUS_LISTEN_ONLY:
				return "LISTEN ONLY";
			case PeerManager.PEER_NODE_STATUS_LISTENING:
				return "LISTENING";
			case PeerManager.PEER_NODE_STATUS_BURSTING:
				return "BURSTING";
			case PeerManager.PEER_NODE_STATUS_DISCONNECTING:
				return "DISCONNECTING";
			case PeerManager.PEER_NODE_STATUS_NO_LOAD_STATS:
				return "NO LOAD STATS";
			default:
				return "UNKNOWN STATUS";
		}
	}

	public virtual string GetPeerNodeStatusCSSClassName() {
		int status = GetPeerNodeStatus();
		return GetPeerNodeStatusCSSClassName(status);
	}

	public static string GetPeerNodeStatusCSSClassName(int status) {
		switch(status) {
			case PeerManager.PEER_NODE_STATUS_CONNECTED:
				return "peer_connected";
			case PeerManager.PEER_NODE_STATUS_ROUTING_BACKED_OFF:
				return "peer_backed_off";
			case PeerManager.PEER_NODE_STATUS_TOO_NEW:
				return "peer_too_new";
			case PeerManager.PEER_NODE_STATUS_TOO_OLD:
				return "peer_too_old";
			case PeerManager.PEER_NODE_STATUS_DISCONNECTED:
				return "peer_disconnected";
			case PeerManager.PEER_NODE_STATUS_NEVER_CONNECTED:
				return "peer_never_connected";
			case PeerManager.PEER_NODE_STATUS_DISABLED:
				return "peer_disabled";
			case PeerManager.PEER_NODE_STATUS_ROUTING_DISABLED:
				return "peer_routing_disabled";
			case PeerManager.PEER_NODE_STATUS_BURSTING:
				return "peer_bursting";
			case PeerManager.PEER_NODE_STATUS_CLOCK_PROBLEM:
				return "peer_clock_problem";
			case PeerManager.PEER_NODE_STATUS_LISTENING:
				return "peer_listening";
			case PeerManager.PEER_NODE_STATUS_LISTEN_ONLY:
				return "peer_listen_only";
			case PeerManager.PEER_NODE_STATUS_DISCONNECTING:
				return "peer_disconnecting";
			case PeerManager.PEER_NODE_STATUS_NO_LOAD_STATS:
				return "peer_no_load_stats";
			default:
				return "peer_unknown_status";
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] protected internal virtual int GetPeerNodeStatus(long now, long routingBackedOffUntilRT, long routingBackedOffUntilBulk, bool overPingTime, bool noLoadStats) {
		if(disconnecting)
			return PeerManager.PEER_NODE_STATUS_DISCONNECTING;
		bool isConnected = IsConnected();
		if(IsRoutable()) {  // Function use also updates timeLastConnected and timeLastRoutable
			if(noLoadStats)
				peerNodeStatus = PeerManager.PEER_NODE_STATUS_NO_LOAD_STATS;
			else {
				peerNodeStatus = PeerManager.PEER_NODE_STATUS_CONNECTED;
				if(overPingTime && (lastRoutingBackoffReasonRT == null || now >= routingBackedOffUntilRT)) {
					lastRoutingBackoffReasonRT = "TooHighPing";
				}
				if(now < routingBackedOffUntilRT || overPingTime || IsInMandatoryBackoff(now, true)) {
					peerNodeStatus = PeerManager.PEER_NODE_STATUS_ROUTING_BACKED_OFF;
					if(!lastRoutingBackoffReasonRT.JEquals(previousRoutingBackoffReasonRT) || (previousRoutingBackoffReasonRT == null)) {
						if(previousRoutingBackoffReasonRT != null) {
							peers.RemovePeerNodeRoutingBackoffReason(previousRoutingBackoffReasonRT, this, true);
						}
						peers.AddPeerNodeRoutingBackoffReason(lastRoutingBackoffReasonRT, this, true);
						previousRoutingBackoffReasonRT = lastRoutingBackoffReasonRT;
					}
				} else {
					if(previousRoutingBackoffReasonRT != null) {
						peers.RemovePeerNodeRoutingBackoffReason(previousRoutingBackoffReasonRT, this, true);
						previousRoutingBackoffReasonRT = null;
					}
				}
				if(overPingTime && (lastRoutingBackoffReasonBulk == null || now >= routingBackedOffUntilBulk)) {
					lastRoutingBackoffReasonBulk = "TooHighPing";
				}
				
				if(now < routingBackedOffUntilBulk || overPingTime || IsInMandatoryBackoff(now, false)) {
					peerNodeStatus = PeerManager.PEER_NODE_STATUS_ROUTING_BACKED_OFF;
					if(!lastRoutingBackoffReasonBulk.JEquals(previousRoutingBackoffReasonBulk) || (previousRoutingBackoffReasonBulk == null)) {
						if(previousRoutingBackoffReasonBulk != null) {
							peers.RemovePeerNodeRoutingBackoffReason(previousRoutingBackoffReasonBulk, this, false);
						}
						peers.AddPeerNodeRoutingBackoffReason(lastRoutingBackoffReasonBulk, this, false);
						previousRoutingBackoffReasonBulk = lastRoutingBackoffReasonBulk;
					}
				} else {
					if(previousRoutingBackoffReasonBulk != null) {
						peers.RemovePeerNodeRoutingBackoffReason(previousRoutingBackoffReasonBulk, this, false);
						previousRoutingBackoffReasonBulk = null;
					}
				}
			}
		} else if(isConnected && bogusNoderef)
			peerNodeStatus = PeerManager.PEER_NODE_STATUS_CONN_ERROR;
		else if(isConnected && unroutableNewerVersion)
			peerNodeStatus = PeerManager.PEER_NODE_STATUS_TOO_NEW;
		else if(isConnected && unroutableOlderVersion)
			peerNodeStatus = PeerManager.PEER_NODE_STATUS_TOO_OLD;
		else if(isConnected && disableRouting)
			peerNodeStatus = PeerManager.PEER_NODE_STATUS_ROUTING_DISABLED;
		else if(isConnected && Math.Abs(clockDelta) > MAX_CLOCK_DELTA)
			peerNodeStatus = PeerManager.PEER_NODE_STATUS_CLOCK_PROBLEM;
		else if(neverConnected)
			peerNodeStatus = PeerManager.PEER_NODE_STATUS_NEVER_CONNECTED;
		else if(isBursting)
			return PeerManager.PEER_NODE_STATUS_BURSTING;
		else
			peerNodeStatus = PeerManager.PEER_NODE_STATUS_DISCONNECTED;
		if(!isConnected && (previousRoutingBackoffReasonRT != null)) {
			peers.RemovePeerNodeRoutingBackoffReason(previousRoutingBackoffReasonRT, this, true);
			previousRoutingBackoffReasonRT = null;
		}
		if(!isConnected && (previousRoutingBackoffReasonBulk != null)) {
			peers.RemovePeerNodeRoutingBackoffReason(previousRoutingBackoffReasonBulk, this, false);
			previousRoutingBackoffReasonBulk = null;
		}
		return peerNodeStatus;
	}

	public virtual int SetPeerNodeStatus(long now) {
		return SetPeerNodeStatus(now, false);
	}

	public virtual int SetPeerNodeStatus(long now, bool noLog) {
		long localRoutingBackedOffUntilRT = GetRoutingBackedOffUntil(true);
		long localRoutingBackedOffUntilBulk = GetRoutingBackedOffUntil(false);
		int oldPeerNodeStatus;
		long threshold = MaxPeerPingTime();
		bool noLoadStats = NoLoadStats();
		lock (this) {
			oldPeerNodeStatus = peerNodeStatus;
			peerNodeStatus = GetPeerNodeStatus(now, localRoutingBackedOffUntilRT, localRoutingBackedOffUntilBulk, AveragePingTime() > threshold, noLoadStats);

			if(peerNodeStatus != oldPeerNodeStatus && RecordStatus()) {
				peers.ChangePeerNodeStatus(this, oldPeerNodeStatus, peerNodeStatus, noLog);
			}

		}
		if(logMINOR) Logger.Minor(this, "Peer node status now "+peerNodeStatus+" was "+oldPeerNodeStatus);
		if(peerNodeStatus!=oldPeerNodeStatus){
			if(oldPeerNodeStatus == PeerManager.PEER_NODE_STATUS_ROUTING_BACKED_OFF) {
				outputLoadTrackerRealTime.MaybeNotifySlotWaiter();
				outputLoadTrackerBulk.MaybeNotifySlotWaiter();
			}
			NotifyPeerNodeStatusChangeListeners();
		}
		if(peerNodeStatus == PeerManager.PEER_NODE_STATUS_ROUTING_BACKED_OFF) {
			long delta = Math.Max(localRoutingBackedOffUntilRT, localRoutingBackedOffUntilBulk) - now + 1;
			if(delta > 0)
				node.GetTicker().QueueTimedJob(checkStatusAfterBackoff, "Update status for "+this, delta, true, true);
		}
		return peerNodeStatus;
	}
	
	/** @return True if either bulk or realtime has not yet received a valid peer load 
	 * stats message. If so, we will not be able to route requests to the node under new 
	 * load management. */
	private bool NoLoadStats() {
		if(node.EnableNewLoadManagement(false) || node.EnableNewLoadManagement(true)) {
			if(outputLoadTrackerRealTime.GetLastIncomingLoadStats() == null) {
				if(IsRoutable())
					Logger.Normal(this, "No realtime load stats on "+this);
				return true;
			}
			if(outputLoadTrackerBulk.GetLastIncomingLoadStats() == null) {
				if(IsRoutable())
					Logger.Normal(this, "No bulk load stats on "+this);
				return true;
			}
		}
		return false;
	}
	
	private readonly IRunnable checkStatusAfterBackoff;

	public abstract bool RecordStatus();

	public virtual string GetIdentityString() {
		return identityAsBase64String;
	}

	public virtual bool IsFetchingARK() {
		return arkFetcher != null;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual int GetHandshakeCount() {
		return handshakeCount;
	}

	/**
	 * Queries the Version class to determine if this peers advertised build-number is either too-old or
	 * to new for the routing of requests.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void UpdateVersionRoutablity() {
			unroutableOlderVersion = ForwardInvalidVersion();
			unroutableNewerVersion = ReverseInvalidVersion();
	}

	/**
	 * Will return true if routing to this node is either explictly disabled, or disabled due to
	 * noted incompatiblity in build-version numbers.
	 * Logically: "not(isRoutable())", but will return false even if disconnected (meaning routing is not disabled).
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool NoLongerRoutable() {
		return unroutableNewerVersion || unroutableOlderVersion || disableRouting;
	}

	internal virtual void Invalidate(long now) {
		lock (this) {
			isRoutable = false;
		}
		Logger.Normal(this, "Invalidated " + this);
		SetPeerNodeStatus(Java.CurrentTimeMillis());
	}

	public virtual void MaybeOnConnect() {
		if(wasDisconnected && IsConnected()) {
			lock (this) {
				wasDisconnected = false;
			}
			OnConnect();
		} else if(!IsConnected()) {
			lock (this) {
				wasDisconnected = true;
			}
		}
	}

	/**
	 * A method to be called once at the beginning of every time isConnected() is true
	 */
	protected internal virtual void OnConnect() {
		lock (this) {
			uomCount = 0;
			lastSentUOM = -1;
			sendingUOMMainJar = false;
			sendingUOMLegacyExtJar = false;
		}
		OpennetManager om = node.GetOpennet();
		if(om != null) {
		    // OpennetManager must be notified of a new connection even if it is a darknet peer.
		    om.OnConnectedPeer(this);
		}
	}

	public virtual void OnFound(USK origUSK, long edition, FetchResult result) {
		if(IsConnected() || myARK.suggestedEdition > edition) {
			result.AsBucket().Free();
			return;
		}

		byte[] data;
		try {
			data = result.AsByteArray();
		} catch(IOException e) {
			Logger.Error(this, "I/O error reading fetched ARK: " + e, e);
			result.AsBucket().Free();
			return;
		}

		string @ref = Encoding.UTF8.GetString(data);

		SimpleFieldSet fs;
		try {
			fs = new SimpleFieldSet(@ref, false, true, false);
			if(logMINOR)
				Logger.Minor(this, "Got ARK for " + this);
			GotARK(fs, edition);
		} catch(IOException e) {
			// Corrupt ref.
			Logger.Error(this, "Corrupt ARK reference? Fetched " + myARK.Copy(edition) + " got while parsing: " + e + " from:\n" + @ref, e);
		}
		result.AsBucket().Free();

	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool NoContactDetails() {
		return handshakeIPs == null || handshakeIPs.Length == 0;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void ReportIncomingBytes(int length) {
		totalInputSinceStartup += length;
		totalBytesExchangedWithCurrentTracker += length;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void ReportOutgoingBytes(int length) {
		totalOutputSinceStartup += length;
		totalBytesExchangedWithCurrentTracker += length;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetTotalInputBytes() {
		return bytesInAtStartup + totalInputSinceStartup;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetTotalOutputBytes() {
		return bytesOutAtStartup + totalOutputSinceStartup;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetTotalInputSinceStartup() {
		return totalInputSinceStartup;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetTotalOutputSinceStartup() {
		return totalOutputSinceStartup;
	}

	public virtual bool IsSignatureVerificationSuccessfull() {
		return isSignatureVerificationSuccessfull;
	}

	public virtual void CheckRoutableConnectionStatus() {
		lock (this) {
			if(IsRoutable())
				hadRoutableConnectionCount += 1;
			routableConnectionCheckCount += 1;
			// prevent the average from moving too slowly by capping the checkcount to 200000,
			// which, at 7 seconds between counts, works out to about 2 weeks.  This also prevents
			// knowing how long we've had a particular peer long term.
			if(routableConnectionCheckCount >= 200000) {
				// divide both sides by the same amount to keep the same ratio
				hadRoutableConnectionCount = hadRoutableConnectionCount / 2;
				routableConnectionCheckCount = routableConnectionCheckCount / 2;
			}
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual double GetPercentTimeRoutableConnection() {
		if(hadRoutableConnectionCount == 0)
			return 0.0;
		return ((double) hadRoutableConnectionCount) / routableConnectionCheckCount;
	}

	public virtual int GetVersionNumber() {
		return Version.GetArbitraryBuildNumber(GetVersion(), -1);
	}

	private readonly PacketThrottle _lastThrottle = new PacketThrottle(Node.PACKET_SIZE);

	public virtual PacketThrottle GetThrottle() {
		return _lastThrottle;
	}

	/**
	 * Select the most appropriate negType, taking the user's preference into account
	 * order matters
	 *
	 * @param mangler
	 * @return -1 if no common negType has been found
	 */
	public virtual int SelectNegType(IOutgoingPacketMangler mangler) {
		int[] hisNegTypes;
		int[] myNegTypes = mangler.SupportedNegTypes(false);
		lock (this) {
			hisNegTypes = negTypes;
		}
		int bestNegType = -1;
		foreach (int negType in myNegTypes) {
			foreach (int hisNegType in hisNegTypes) {
				if(hisNegType == negType) {
					bestNegType = negType;
					break;
				}
			}
		}
		return bestNegType;
	}

	public virtual string UserToString() {
		return JavaString.ValueOf(GetPeer());
	}

	public virtual void SetTimeDelta(long delta) {
		lock (this) {
			clockDelta = delta;
			if(Math.Abs(clockDelta) > MAX_CLOCK_DELTA)
				isRoutable = false;
		}
		SetPeerNodeStatus(Java.CurrentTimeMillis());
	}

	public virtual long GetClockDelta() {
		return clockDelta;
	}

	/** Offer a key to this node */
	public virtual void Offer(Key key) {
		byte[] keyBytes = key.GetFullKey();
		// FIXME maybe the authenticator should be shorter than 32 bytes to save memory?
		byte[] authenticator = HMAC.MacWithSHA256(node.GetFailureTable().offerAuthenticatorKey, keyBytes);
		Message msg = DMT.CreateFNPOfferKey(key, authenticator);
		try {
			SendAsync(msg, null, node.GetNodeStats().sendOffersCtr);
		} catch(NotConnectedException e) {
		// Ignore
		}
	}

	public virtual IOutgoingPacketMangler GetOutgoingMangler() {
		return outgoingMangler;
	}

	public virtual ISocketHandler GetSocketHandler() {
		return outgoingMangler.GetSocketHandler();
	}

	/** Is this peer disabled? I.e. has the user explicitly disabled it? */
	public virtual bool IsDisabled() {
		return false;
	}

	/** Is this peer allowed local addresses? If false, we will never connect to this peer via
	 * a local address even if it advertises them.
	 */
	public virtual bool AllowLocalAddresses() {
		return this.outgoingMangler.AlwaysAllowLocalAddresses();
	}

	/** Is this peer set to ignore source address? If so, we will always reply to the peer's official
	 * address, even if we get packets from somewhere else. @see DarknetPeerNode.isIgnoreSourcePort().
	 */
	public virtual bool IsIgnoreSource() {
		return false;
	}

	/**
	 * Create a DarknetPeerNode or an OpennetPeerNode as appropriate
	 * @throws PeerTooOldException 
	 */
	public static PeerNode Create(SimpleFieldSet fs, Freenet.Node.Node node2, NodeCrypto crypto, OpennetManager opennet, PeerManager manager) {
		if(crypto.IsOpennet())
			return new OpennetPeerNode(fs, node2, crypto, opennet, true);
		else
			return new DarknetPeerNode(fs, node2, crypto, true, null, null);
	}

	public virtual bool NeverConnected() {
		return neverConnected;
	}

	/** Called when a request or insert succeeds. Used by opennet. */
	public abstract void OnSuccess(bool insert, bool ssk);

	/** Called when a delayed disconnect is occurring. Tell the node that it is being 
	 * disconnected, but that the process may take a while. After this point, requests
	 * will not be accepted from the peer nor routed to it. 
	 * @param dumpMessageQueue If true, immediately dump the message queue, since we are
	 * closing the connection due to some low level trouble e.g. not acknowledging. 
	 * We will continue to try to send anything already in flight, and it is possible to
	 * send more messages after this point, for instance the message telling it we are
	 * disconnecting, but see above - no requests will be routed across this connection. 
	 * @return True if we have already started disconnecting, false otherwise. */
	public virtual bool NotifyDisconnecting(bool dumpMessageQueue) {
		MessageItem[] messagesTellDisconnected = null;
		lock (this) {
			if(disconnecting) return true;
			disconnecting = true;
			jfkNoncesSent.Clear();
			if(dumpMessageQueue) {
				// Reset the boot ID so that we get different trackers next time.
				myBootID = random.NextLong();
				messagesTellDisconnected = GrabQueuedMessageItems();
			}
		}
		SetPeerNodeStatus(Java.CurrentTimeMillis());
		if(messagesTellDisconnected != null) {
			if(logMINOR)
				Logger.Minor(this, "Messages to dump: "+messagesTellDisconnected.Length);
			foreach (MessageItem mi in messagesTellDisconnected) {
				mi.OnDisconnect();
			}
		}
		return false;
	}

	/** Called to cancel a delayed disconnect. Always succeeds even if the node was not being
	 * disconnected. */
	public virtual void ForceCancelDisconnecting() {
		lock (this) {
			removed = false;
			if(!disconnecting)
				return;
			disconnecting = false;
		}
		SetPeerNodeStatus(Java.CurrentTimeMillis(), true);
	}

	/** Called when the peer is removed from the PeerManager */
	public virtual void OnRemove() {
		lock (this) {
			removed = true;
		}
		node.GetTicker().RemoveQueuedJob(checkStatusAfterBackoff);
		Disconnected(true, true);
		StopARKFetcher();
	}
	
	/** @return True if we have been removed from the peers list. */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual bool CachedRemoved() {
		return removed;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool IsDisconnecting() {
		return disconnecting;
	}

	protected internal virtual byte[] GetJFKBuffer() {
		return jfkBuffer;
	}

	protected internal virtual void SetJFKBuffer(byte[] bufferJFK) {
		this.jfkBuffer = bufferJFK;
	}

	internal const int MAX_SIMULTANEOUS_ANNOUNCEMENTS = 1;
	internal const int MAX_ANNOUNCE_DELAY = 1000;
	private long timeLastAcceptedAnnouncement;
	private long[] runningAnnounceUIDs = new long[0];

	/** Protection against too many simultaneous announcements over a single
	 * connection.
	 * @param uid The announcement UID.
	 * @return True if we should accept the announcement. False to reject it.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool ShouldAcceptAnnounce(long uid) {
		long now = Java.CurrentTimeMillis();
		if(runningAnnounceUIDs.Length < MAX_SIMULTANEOUS_ANNOUNCEMENTS &&
				now - timeLastAcceptedAnnouncement > MAX_ANNOUNCE_DELAY) {
			long[] newList = new long[runningAnnounceUIDs.Length + 1];
			if(runningAnnounceUIDs.Length > 0)
				Array.Copy(runningAnnounceUIDs, 0, newList, 0, runningAnnounceUIDs.Length);
			newList[runningAnnounceUIDs.Length] = uid;
			runningAnnounceUIDs = newList;
			timeLastAcceptedAnnouncement = now;
			return true;
		} else {
			return false;
		}
	}

	/** Report that an announcement finished. */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool CompletedAnnounce(long uid) {
		if(runningAnnounceUIDs.Length < 1) return false;
		long[] newList = new long[runningAnnounceUIDs.Length - 1];
		int x = 0;
		foreach (long l in runningAnnounceUIDs) {
			if(l == uid) continue;
			if(x == newList.Length) {
				Logger.Warning(this, "UID not found in completedAnnounce, should not happen", new Exception("debug"));
				// uid was not found in runningAnnounceUIDs
				return false;
			}
			newList[x++] = l;
		}
		if(x < newList.Length) {
			Logger.Error(this, "Duplicated UID, should not happen", new Exception("debug"));
			newList = JavaArrays.CopyOf(newList, x);
		}
		runningAnnounceUIDs = newList;
		return true;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long TimeLastDisconnect() {
		return timeLastDisconnect;
	}

	/** Does this peernode want to be returned by for example PeerManager.getByPeer() ?
	 * False = seednode etc, never going to be routable. */
	public abstract bool IsRealConnection();

	/** Can we accept announcements from this node? */
	public abstract bool CanAcceptAnnouncements();

	public virtual bool HandshakeUnknownInitiator() {
		return false;
	}

	public virtual int HandshakeSetupType() {
		return -1;
	}

	private WeakReference<IPeerContext>? weakRefCtx;
	private WeakReference<IPeerNodeUnlocked>? weakRefUnlocked;
	WeakReference<IPeerContext> IPeerContext.GetWeakRef() => weakRefCtx ??= new WeakReference<IPeerContext>(this);
	WeakReference<IPeerNodeUnlocked> IPeerNodeUnlocked.GetWeakRef() => weakRefUnlocked ??= new WeakReference<IPeerNodeUnlocked>(this);

	public virtual WeakReference<PeerNode> GetWeakRef() {
		return myRef;
	}

	/**
	 * Get a single address to send a handshake to.
	 * The current code doesn't work well with multiple simulataneous handshakes.
	 * Alternates between valid values.
	 * (FIXME!)
	 */
	public virtual Peer GetHandshakeIP() {
		Peer[] localHandshakeIPs;
		if(!ShouldSendHandshake()) {
			if(logMINOR) Logger.Minor(this, "Not sending handshake to "+detectedPeer+" because pn.shouldSendHandshake() returned false");
			return null;
		}
		long firstTime = Java.CurrentTimeMillis();
		localHandshakeIPs = GetHandshakeIPs();
		long secondTime = Java.CurrentTimeMillis();
		if((secondTime - firstTime) > 1000)
			Logger.Error(this, "getHandshakeIPs() took more than a second to execute ("+(secondTime - firstTime)+") working on "+UserToString());
		if(localHandshakeIPs.Length == 0) {
			long thirdTime = Java.CurrentTimeMillis();
			if((thirdTime - secondTime) > 1000)
				Logger.Error(this, "couldNotSendHandshake() (after getHandshakeIPs()) took more than a second to execute ("+(thirdTime - secondTime)+") working on "+UserToString());
			return null;
		}
		long loopTime1 = Java.CurrentTimeMillis();
		IList<Peer> validIPs = new List<Peer>(localHandshakeIPs.Length);
		bool allowLocalAddresses = AllowLocalAddresses();
		foreach (Peer peer in localHandshakeIPs) {
			FreenetInetAddress addr = peer.GetFreenetAddress();
			if(peer.GetAddress(false) == null) {
				if(logMINOR) Logger.Minor(this, "Not sending handshake to "+peer+" for "+GetPeer()+" because the DNS lookup failed or it's a currently unsupported IPv6 address");
				continue;
			}
			if(!peer.IsRealInternetAddress(false, false, allowLocalAddresses)) {
				if(logMINOR) Logger.Minor(this, "Not sending handshake to "+peer+" for "+GetPeer()+" because it's not a real Internet address and metadata.allowLocalAddresses is not true");
				continue;
			}
			if(!IsConnected()) {
				// If we are connected, we are rekeying.
				// We have separate code to boot out connections.
				if(!outgoingMangler.AllowConnection(this, addr)) {
					if(logMINOR)
						Logger.Minor(this, "Not sending handshake packet to "+peer+" for "+this);
					continue;
				}
			}
			validIPs.JAdd(peer);
		}
		Peer ret;
		if(validIPs.JIsEmpty()) {
			ret = null;
		} else if(validIPs.Size() == 1) {
			ret = validIPs.JGet(0);
		} else {
			// Don't need to synchronize for this value as we're only called from one thread anyway.
			handshakeIPAlternator %= validIPs.Size();
			ret = validIPs.JGet(handshakeIPAlternator);
			handshakeIPAlternator++;
		}
		long loopTime2 = Java.CurrentTimeMillis();
		if((loopTime2 - loopTime1) > 1000)
			Logger.Normal(this, "loopTime2 is more than a second after loopTime1 ("+(loopTime2 - loopTime1)+") working on "+UserToString());
		return ret;
	}

	private int handshakeIPAlternator;

	public virtual void SendNodeToNodeMessage(SimpleFieldSet fs, int n2nType, bool includeSentTime, long now, bool queueOnNotConnected) {
		fs.PutOverwrite("n2nType", JavaString.ValueOf(n2nType));
		if(includeSentTime) {
			fs.JPut("sentTime", now);
		}
		Message n2nm = DMT.CreateNodeToNodeMessage(
			n2nType,
			fs.ToString().JGetBytesUtf8()
		);
		UnqueueMessageOnAckCallback cb = null;
		if (IsDarknet() && queueOnNotConnected) {
			int fileNumber = QueueN2NM(fs);
			cb = new UnqueueMessageOnAckCallback((DarknetPeerNode)this, fileNumber);
		}
		try {
			SendAsync(n2nm, cb, node.GetNodeStats().nodeToNodeCounter);
		} catch (NotConnectedException e) {
			if(includeSentTime) {
				fs.RemoveValue("sentTime");
			}
		}
	}

	/**
	 * A method to queue an N2NM in a extra peer data file, only implemented by DarknetPeerNode.
	 *
	 * Returns the fileNumber of the created n2nm, -1 if no file was created.
	 */
	public virtual int QueueN2NM(SimpleFieldSet fs) {
		return -1; // Do nothing in the default impl
	}

	/**
	 * Return the relevant local node reference related to this peer's type
	 */
	protected internal virtual SimpleFieldSet GetLocalNoderef() {
		return crypto.ExportPublicFieldSet();
	}

	/**
	 * A method to be called after completing a handshake to send the
	 * newly connected peer, as a differential node reference, the
	 * parts of our node reference not needed for handshake.
	 * Should only be called by completedHandshake() after we're happy
	 * with the connection
	 * 
	 * FIXME this should be sent when our noderef changes.
	 */
	protected internal virtual void SendConnectedDiffNoderef() {
		SimpleFieldSet fs = new SimpleFieldSet(true);
		SimpleFieldSet nfs = GetLocalNoderef();
		if(null == nfs) return;
		string s;
		s = nfs.JGet("ark.pubURI");
		if(null != s) {
			fs.PutOverwrite("ark.pubURI", s);
		}
		s = nfs.JGet("ark.number");
		if(null != s) {
			fs.PutOverwrite("ark.number", s);
		}
		if(IsDarknet() && null != (s = nfs.JGet("myName"))) {
			fs.PutOverwrite("myName", s);
		}
		string[] physicalUDPEntries = nfs.GetAll("physical.udp");
		if(physicalUDPEntries != null) {
			fs.PutOverwrite("physical.udp", physicalUDPEntries);
		}
		if(!fs.JIsEmpty()) {
			if(logMINOR) Logger.Minor(this, "fs is '" + fs.ToString() + "'");
			SendNodeToNodeMessage(fs, Node.N2N_MESSAGE_TYPE_DIFFNODEREF, false, 0, false);
		} else {
			if(logMINOR) Logger.Minor(this, "fs is empty");
		}
	}

	public virtual bool ShouldThrottle() {
		return ShouldThrottle(GetPeer(), node);
	}

	public static bool ShouldThrottle(Peer peer, Freenet.Node.Node node) {
		if(node.IsThrottleLocalData()) return true;
		if(peer == null) return true; // presumably
		InetAddress addr = peer.GetAddress(false);
		if(addr == null) return true; // presumably
		return IPUtil.IsValidAddress(addr, false);
	}

	internal static readonly long MAX_RTO = ((long)(60) * 1000);
	internal const long MIN_RTO = 50;
	private int consecutiveRTOBackoffs;

	// Clock generally has 20ms granularity or better, right?
	// FIXME determine the clock granularity.
	private const int CLOCK_GRANULARITY = 20;
	
	public virtual void ReportPing(long t) {
		this.pingAverage.Report(t);
		lock (this) {
			consecutiveRTOBackoffs = 0;
			// Update RTT according to RFC 2988.
			if(!reportedRTT) {
				double oldRTO = RTO;
				// Initialize
				SRTT = t;
				RTTVAR = t / 2;
				RTO = SRTT + Math.Max(CLOCK_GRANULARITY, RTTVAR * 4);
				// RFC 2988 specifies a 1 second minimum RTT, mostly due to legacy issues,
				// but given that Freenet is mostly used on very slow upstream links, it 
				// probably makes sense for us too for now, to avoid excessive retransmits.
				// FIXME !!!
				if(RTO < MIN_RTO)
					RTO = MIN_RTO;
				if(RTO > MAX_RTO)
					RTO = MAX_RTO;
				reportedRTT = true;
				if(logMINOR) Logger.Minor(this, "Received first packet on "+ShortToString()+" setting RTO to "+RTO);
				if(oldRTO > RTO) {
					// After resetting RTO and starting from scratch,
					// RTO is lower again, so the old time may have
					// been inflated by temorary failure.
					if(logMINOR) Logger.Minor(this, "Received first packet after backing off on resend. RTO is "+RTO+" but was "+oldRTO);
				}
			} else {
				// Update
				RTTVAR = 0.75 * RTTVAR + 0.25 * Math.Abs(SRTT - t);
				SRTT = 0.875 * SRTT + 0.125 * t;
				RTO = SRTT + Math.Max(CLOCK_GRANULARITY, RTTVAR * 4);
				// RFC 2988 specifies a 1 second minimum RTT, mostly due to legacy issues,
				// but given that ping times inside a country (where we expect most friend-connections)
				// are at a max of 50ms in 2025, we use 50ms to reduce the effect of packet loss.
				if(RTO < MIN_RTO)
					RTO = MIN_RTO;
				if(RTO > MAX_RTO)
					RTO = MAX_RTO;
			}
			if(logMINOR) Logger.Minor(this, "Reported ping "+t+" avg is now "+pingAverage.CurrentValue()+" RTO is "+RTO+" SRTT is "+SRTT+" RTTVAR is "+RTTVAR+" for "+ShortToString());
		}
	}
	
	/**
	 * RFC 2988:
	 *    Note that a TCP implementation MAY clear SRTT and RTTVAR after
	 *    backing off the timer multiple times as it is likely that the
	 *    current SRTT and RTTVAR are bogus in this situation.  Once SRTT and
	 *    RTTVAR are cleared they should be initialized with the next RTT
	 *    sample taken per (2.2) rather than using (2.3).
	 */
	internal const int MAX_CONSECUTIVE_RTO_BACKOFFS = 5;
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void BackoffOnResend() {
		if(RTO >= MAX_RTO) {
			Logger.Error(this, "Major packet loss on "+this+" - RTO is already at limit and still losing packets!");
		}
		RTO = RTO * 2;
		if(RTO > MAX_RTO)
			RTO = MAX_RTO;
		consecutiveRTOBackoffs++;
		if(consecutiveRTOBackoffs > MAX_CONSECUTIVE_RTO_BACKOFFS) {
			Logger.Warning(this, "Resetting RTO for "+this+" after "+consecutiveRTOBackoffs+" consecutive backoffs due to packet loss");
			consecutiveRTOBackoffs = 0;
			reportedRTT = false;
		}
		if(logMINOR) Logger.Minor(this, "Backed off on resend, RTO is now "+RTO+" for "+ShortToString()+" consecutive RTO backoffs is "+consecutiveRTOBackoffs);
	}

	private long resendBytesSent;

	public readonly IByteCounter resendByteCounter;

	public virtual long GetResendBytesSent() {
		return resendBytesSent;
	}

	/**
	 * Should this peer be disconnected and removed immediately?
	 */
	public virtual bool ShouldDisconnectAndRemoveNow() {
		return false;
	}

	public virtual void SetUptime(byte uptime2) {
		this.uptime = uptime2;
	}

	public virtual short GetUptime() {
		return (short) (uptime & 0xFF);
	}

	public virtual void IncrementNumberOfSelections(long time) {
		// TODO: reimplement with a bit field to spare memory
		lock (this) {
			countSelectionsSinceConnected++;
		}
	}

	/**
	 * @return The rate at which this peer has been selected since it connected.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual double SelectionRate() {
		long timeSinceConnected = Java.CurrentTimeMillis() - this.connectedTime;
		// Avoid bias due to short uptime.
		if(timeSinceConnected < ((long)(10) * 1000)) return 0.0;
		return countSelectionsSinceConnected / (double) timeSinceConnected;
	}

	private long offeredMainJarVersion;

	public virtual void SetMainJarOfferedVersion(long mainJarVersion) {
		offeredMainJarVersion = mainJarVersion;
	}

	public virtual long GetMainJarOfferedVersion() {
		return offeredMainJarVersion;
	}

	/**
	 * Maybe send something. A SINGLE PACKET.
	 * Don't send everything at once, for two reasons:
	 * 1. It is possible for a node to have a very long backlog.
	 * 2. Sometimes sending a packet can take a long time.
	 * 3. In the near future PacketSender will be responsible for output bandwidth
	 * throttling.
	 * So it makes sense to send a single packet and round-robin.
	 * @param now
	 * @param ackOnly
	 * @throws BlockedTooLongException
	 */
	public virtual bool MaybeSendPacket(long now, bool ackOnly) {
		IPacketFormat pf;
		lock (this) {
			if(packetFormat == null) return false;
			pf = packetFormat;
		}
		return pf.MaybeSendPacket(now, ackOnly);
	}

	/**
	 * @return The ID of a reusable PacketTracker if there is one, otherwise -1.
	 */
	public virtual long GetReusableTrackerID() {
		SessionKey cur;
		lock (this) {
			cur = currentTracker;
		}
		if(cur == null) {
			if(logMINOR) Logger.Minor(this, "getReusableTrackerID(): cur = null on "+this);
			return -1;
		}
		if(logMINOR) Logger.Minor(this, "getReusableTrackerID(): "+cur.trackerID+" on "+this);
		return cur.trackerID;
	}

	private long lastFailedRevocationTransfer;
	/** Reset on disconnection */
	private int countFailedRevocationTransfers;

	public virtual void FailedRevocationTransfer() {
		// Something odd happened, possibly a disconnect, maybe looking up the DNS names will help?
		lastAttemptedHandshakeIPUpdateTime = Java.CurrentTimeMillis();
		countFailedRevocationTransfers++;
	}

	public virtual int CountFailedRevocationTransfers() {
		return countFailedRevocationTransfers;
	}

	/** Registers a listener that will be notified when status changes. Only the WeakReference of it is stored, so there is no need for deregistering
	 * @param listener - The listener to be registered*/
	public virtual void RegisterPeerNodeStatusChangeListener(PeerManager.IPeerStatusChangeListener listener){
		listeners.JAdd(listener);
	}

	/** Notifies the listeners that status has been changed*/
	private void NotifyPeerNodeStatusChangeListeners(){
		lock (listeners) {
			foreach (PeerManager.IPeerStatusChangeListener l in listeners){
				l.OnPeerStatusChange();
			}
		}
	}


	public virtual bool IsLowUptime() {
		return GetUptime() < Node.MIN_UPTIME_STORE_KEY;
	}

	public virtual void SetAddedReason(ConnectionType connectionType) {
		// Do nothing.
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual ConnectionType GetAddedReason() {
		return null;
	}
	
	private readonly object routedToLock = new object();
	
	internal virtual void RemoveUIDsFromMessageQueues(long[] list) {
		this.messageQueue.RemoveUIDsFromMessageQueues(list);
	}

	public partial class IncomingLoadSummaryStats {
		public IncomingLoadSummaryStats(int totalRequests,
				double outputBandwidthPeerLimit,
				double inputBandwidthPeerLimit,
				double outputBandwidthTotalLimit,
				double inputBandwidthTotalLimit,
				double usedOutput,
				double usedInput,
				double othersUsedOutput,
				double othersUsedInput) {
			runningRequestsTotal = totalRequests;
			peerCapacityOutputBytes = (int)outputBandwidthPeerLimit;
			peerCapacityInputBytes = (int)inputBandwidthPeerLimit;
			totalCapacityOutputBytes = (int)outputBandwidthTotalLimit;
			totalCapacityInputBytes = (int)inputBandwidthTotalLimit;
			usedCapacityOutputBytes = (int) usedOutput;
			usedCapacityInputBytes = (int) usedInput;
			othersUsedCapacityOutputBytes = (int) othersUsedOutput;
			othersUsedCapacityInputBytes = (int) othersUsedInput;
		}
		
		public readonly int runningRequestsTotal;
		public readonly int peerCapacityOutputBytes;
		public readonly int peerCapacityInputBytes;
		public readonly int totalCapacityOutputBytes;
		public readonly int totalCapacityInputBytes;
		public readonly int usedCapacityOutputBytes;
		public readonly int usedCapacityInputBytes;
		public readonly int othersUsedCapacityOutputBytes;
		public readonly int othersUsedCapacityInputBytes;
	}
	
	public partial class RequestLikelyAcceptedState : JavaEnum<RequestLikelyAcceptedState> {
	public static readonly RequestLikelyAcceptedState GUARANTEED = new RequestLikelyAcceptedState(0, "GUARANTEED");
	public static readonly RequestLikelyAcceptedState LIKELY = new RequestLikelyAcceptedState(1, "LIKELY");
	public static readonly RequestLikelyAcceptedState UNLIKELY = new RequestLikelyAcceptedState(2, "UNLIKELY");
	public static readonly RequestLikelyAcceptedState UNKNOWN = new RequestLikelyAcceptedState(3, "UNKNOWN");

	internal RequestLikelyAcceptedState(int __ordinal, string __name) : base(__ordinal, __name) { }
}
	
	// FIXME add LOW_CAPACITY/BROKEN. Set this when the published capacity is way below the median.
	// FIXME will need to calculate the median first!
	
	internal OutputLoadTracker outputLoadTrackerRealTime;
	internal OutputLoadTracker outputLoadTrackerBulk;
	
	public virtual OutputLoadTracker GetOutputLoadTracker(bool realTime) {
		return realTime ? outputLoadTrackerRealTime : outputLoadTrackerBulk;
	}

	public virtual void ReportLoadStatus(PeerLoadStats stat) {
		GetOutputLoadTracker(stat.realTime).ReportLoadStatus(stat);
		node.GetExecutor().Execute(checkStatusAfterBackoff);
	}
	
	public partial class SlotWaiter {
		
		internal PeerNode source;
		internal readonly HashSet<PeerNode> waitingFor;
		internal PeerNode acceptedBy;
		internal RequestLikelyAcceptedState acceptedState;
		internal UIDTag tag;
		internal bool offeredKey;
		internal RequestType requestType;
		internal bool failed;
		internal SlotWaiterFailedException fe;
		internal bool realTime;
		
		// FIXME the counter is a quick hack to ensure that the original ordering is preserved
		// even after failures (transfer failures, backoffs).
		// The real solution, which would likely result in simpler code as well as saving 
		// a thread, is to make the wait loop in RequestSender asynchronous i.e. to not
		// block at all there, but process the waiters in order in a callback when we get
		// such a failure.
		
		internal long counter;
		static private long waiterCounter;
		
		internal SlotWaiter(UIDTag tag, RequestType type, bool offeredKey, bool realTime, PeerNode source) {
			this.tag = tag;
			this.requestType = type;
			this.offeredKey = offeredKey;
			this.waitingFor = new HashSet<PeerNode>();
			this.realTime = realTime;
			this.source = source;
			lock (typeof(SlotWaiter)) {
				counter = waiterCounter++;
			}
		}
		
		/**
		 * Add another node to wait for.
		 * @return True unless queueing the slot was impossible due to a problem with the PeerNode.
		 * So we return true when there is a successful queueing, and we also return true when there is
		 * a race condition and the waiter has already completed.
		 */
		public virtual bool AddWaitingFor(PeerNode peer) {
			bool cantQueue = (!peer.IsRoutable()) || peer.IsInMandatoryBackoff(Java.CurrentTimeMillis(), realTime);
			lock (this) {
				if(acceptedBy != null) {
					if(logMINOR) Logger.Minor(this, "Not adding "+peer.shortToString+" because already matched on "+this);
					return true;
				}
				if(failed) {
					if(logMINOR) Logger.Minor(this, "Not adding "+peer.shortToString+" because already failed on "+this);
					return true;
				}
				if(waitingFor.JContains(peer)) return true;
				// Race condition if contains() && cantQueue (i.e. it was accepted then it became backed off), but probably not serious.
				if(cantQueue) return false;
				waitingFor.JAdd(peer);
				tag.SetWaitingForSlot();
			}
			if(!peer.GetOutputLoadTracker(realTime).QueueSlotWaiter(this)) {
				lock (this) {
					waitingFor.JRemove(peer);
					if(acceptedBy != null || failed) return true;
				}
				return false;
			} else return true;
		}
		
		/** First part of wake-up callback. If this returns null, we have already woken up,
		 * but if it returns a PeerNode[], the SlotWaiter has been woken up, and the caller
		 * **must** call unregister() with the returned data.
		 * @param peer The peer waking up the SlotWaiter.
		 * @param state The accept state we are waking up with.
		 * @return Null if already woken up or not waiting for this peer, otherwise an
		 * array of all the PeerNode's the slot was registered on, which *must* be passed
		 * to unregister() as soon as the caller has unlocked everything that reasonably
		 * can be unlocked. */
		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual PeerNode[] InnerOnWaited(PeerNode peer, RequestLikelyAcceptedState state) {
			if(logMINOR) Logger.Minor(this, "Waking slot waiter "+this+" on "+peer);
			if(acceptedBy != null) {
				if(logMINOR) Logger.Minor(this, "Already accepted on "+this);
				if(acceptedBy != peer) {
					if(offeredKey)
						tag.RemoveFetchingOfferedKeyFrom(peer);
					else
						tag.RemoveRoutingTo(peer);
				}
				return null;
			}
			if(!waitingFor.JContains(peer)) {
				if(logMINOR) Logger.Minor(this, "Not waiting for peer "+peer+" on "+this);
				if(acceptedBy != peer) {
					if(offeredKey)
						tag.RemoveFetchingOfferedKeyFrom(peer);
					else
						tag.RemoveRoutingTo(peer);
				}
				return null;
			}
			acceptedBy = peer;
			acceptedState = state;
			if(!tag.AddRoutedTo(peer, offeredKey)) {
				Logger.Normal(this, "onWaited for "+this+" added on "+tag+" but already added - race condition?");
			}
			Monitor.PulseAll(this);
			// Because we are no longer in the slot queue we must remove it.
			// If we want to wait for it again it must be re-queued.
			PeerNode[] toUnreg = waitingFor.JToArray<PeerNode>();
			waitingFor.Clear();
			tag.ClearWaitingForSlot();
			return toUnreg;
		}
		
		/** Caller should not hold locks while calling this.
		 * @param exclude Only set this if you have already removed the slot waiter. */
		internal virtual void Unregister(PeerNode exclude, PeerNode[] all) {
			if(all == null) return;
			foreach (PeerNode p in all)
				if(p != exclude) p.GetOutputLoadTracker(realTime).UnqueueSlotWaiter(this);
		}
		
		/** Some sort of failure.
		 * @param reallyFailed If true, we can't route to the node, or should reconsider 
		 * routing to it, due to e.g. backoff or disconnection. If false, this is 
		 * something like the node is now regarded as low capacity so we should consider
		 * other nodes, but still allow this one.
		 */
		internal virtual void OnFailed(PeerNode peer, bool reallyFailed) {
			if(logMINOR) Logger.Minor(this, "onFailed() on "+this+" reallyFailed="+reallyFailed);
			lock (this) {
				if(acceptedBy != null) {
					if(logMINOR) Logger.Minor(this, "Already matched on "+this);
					return;
				}
				// Always wake up.
				// Whether it's a backoff or a disconnect, we probably want to add another peer.
				// FIXME get rid of parameter.
				failed = true;
				fe = new SlotWaiterFailedException(peer, reallyFailed);
				tag.ClearWaitingForSlot();
				Monitor.PulseAll(this);
			}
		}
		
		public virtual HashSet<PeerNode> WaitingForList() {
			lock (this) {
				return new HashSet<PeerNode>(waitingFor);
			}
		}
		
		/** Wait for any of the PeerNode's we have queued on to accept (locally
		 * i.e. to allocate a local slot to) this request.
		 * @param maxWait The time to wait for. Can be 0, but if it is 0, this
		 * is a "peek", i.e. if we return null, the queued slots remain live.
		 * Whereas if maxWait is not 0, we will unregister when we timeout.
		 * @param timeOutIsFatal If true, if we timeout, count it for each node
		 * involved as a fatal timeout.
		 * @return A matched node, or null.
		 * @throws SlotWaiterFailedException If a peer actually failed.
		 */
		public virtual PeerNode WaitForAny(long maxWait, bool timeOutIsFatal) {
			// If waitingFor is non-empty after this function returns, we can
			// be accepted when we shouldn't be accepted. So always ensure that
			// the state is clean when returning, by clearing waitingFor and
			// calling unregister().
			PeerNode[] all;
			PeerNode ret = null;
			bool grabbed = false;
			SlotWaiterFailedException f = null;
			lock (this) {
				if(ShouldGrab()) {
					if(logMINOR) Logger.Minor(this, "Already matched on "+this);
					ret = Grab();
					grabbed = true;
				}
				if(fe != null) {
					f = fe;
					fe = null;
					grabbed = true;
				}
				all = waitingFor.JToArray<PeerNode>();
				if(ret != null)
					waitingFor.Clear();
				if(grabbed || all.Length == 0)
					tag.ClearWaitingForSlot();
			}
			if(grabbed) {
				Unregister(ret, all);
				if(f != null && ret == null) throw f;
				return ret;
			}
			// grab() above will have set failed = false if necessary.
			// acceptedBy = null because ret = null, and it won't change after that because waitingFor is empty.
			if(all.Length == 0) {
				if(logMINOR) Logger.Minor(this, "None to wait for on "+this);
				return null;
			}
			// Double-check before blocking, prevent race condition.
			long now = Java.CurrentTimeMillis();
			bool anyValid = false;
			foreach (PeerNode p in all) {
				if((!p.IsRoutable()) || p.IsInMandatoryBackoff(now, realTime)) {
					if(logMINOR) Logger.Minor(this, "Peer is not valid in waitForAny(): "+p);
					continue;
				}
				anyValid = true;
				RequestLikelyAcceptedState accept = p.GetOutputLoadTracker(realTime).TryRouteTo(tag, RequestLikelyAcceptedState.LIKELY, offeredKey);
				if(accept != null) {
					if(logMINOR) Logger.Minor(this, "tryRouteTo() pre-wait check returned "+accept);
					PeerNode[] unreg;
					PeerNode other = null;
					lock (this) {
						if(logMINOR) Logger.Minor(this, "tryRouteTo() succeeded to "+p+" on "+this+" with "+accept+" - checking whether we have already accepted.");
						unreg = InnerOnWaited(p, accept);
						if(unreg == null) {
							// Recover from race condition.
							if(ShouldGrab()) other = Grab();
						}
						if(other == null) {
							if(logMINOR) Logger.Minor(this, "Trying the original tryRouteTo() on "+this);
							// Having set the acceptedBy etc, clear it now.
							acceptedBy = null;
							failed = false;
							fe = null;
						}						
						tag.ClearWaitingForSlot();
					}
					Unregister(null, unreg);
					if(other != null) {
						Logger.Normal(this, "Race condition: tryRouteTo() succeeded on "+p.ShortToString()+" but already matched on "+other.ShortToString()+" on "+this);
						tag.RemoveRoutingTo(p);
						return other;
					}
					p.GetOutputLoadTracker(realTime).ReportAllocated(IsLocal());
					// p != null so in this one instance we're going to ignore fe.
					return p;
				}
			}
			if(maxWait == 0) return null;
			// Don't need to clear waiting here because we are still waiting.
			if(!anyValid) {
				lock (this) {
					if(fe != null) {
						f = fe;
						fe = null;
					}
					if(ShouldGrab()) ret = Grab();
					all = waitingFor.JToArray<PeerNode>();
					waitingFor.Clear();
					failed = false;
					acceptedBy = null;
				}
				if(logMINOR) Logger.Minor(this, "None valid to wait for on "+this);
				Unregister(ret, all);
				if(f != null && ret == null) throw f;
				tag.ClearWaitingForSlot();
				return ret;
			}
			lock (this) {
				if(logMINOR) Logger.Minor(this, "Waiting for any node to wake up "+this+" : "+JavaArrays.ToString(waitingFor.ToArray())+" (for up to "+maxWait+"ms)");
				long waitStart = Java.CurrentTimeMillis();
				long deadline = waitStart + maxWait;
				bool timedOut = false;
				while(acceptedBy == null && (!waitingFor.JIsEmpty()) && !failed) {
					try {
						if(maxWait == long.MaxValue)
							Monitor.Wait(this);
						else {
							int wait = (int)Math.Min(int.MaxValue, deadline - Java.CurrentTimeMillis());
							if(wait > 0) Monitor.Wait(this, (int)Math.Min(int.MaxValue, wait));
							if(logMINOR) Logger.Minor(this, "Maximum wait time exceeded on "+this);
							if(ShouldGrab()) {
								// Race condition resulting in stalling
								// All we have to do is break.
								break;
							} else {
								// Bigger problem.
								// No external entity called us, so waitingFor have not been unregistered.
								timedOut = true;
								all = waitingFor.JToArray<PeerNode>();
								waitingFor.Clear();
								break;
								// Now no callers will succeed.
								// But we still need to unregister the waitingFor's or they will stick around until they are matched, and then, if we are unlucky, will lock a slot on the RequestTag forever and thus cause a catastrophic stall of the whole peer.
							}
						}
					} catch (ThreadInterruptedException e) {
						// Ignore
					}
				}
				if(!timedOut) {
					long waitEnd = Java.CurrentTimeMillis();
					if(waitEnd - waitStart > (realTime ? 6000 : 60000)) {
						Logger.Warning(this, "Waited "+(waitEnd - waitStart)+"ms for "+this);
					} else if(waitEnd - waitStart > (realTime ? 1000 : 10000)) {
						Logger.Normal(this, "Waited "+(waitEnd - waitStart)+"ms for "+this);
					} else {
						if(logMINOR) Logger.Minor(this, "Waited "+(waitEnd - waitStart)+"ms for "+this);
					}
				}
				if(logMINOR) Logger.Minor(this, "Returning after waiting: accepted by "+acceptedBy+" waiting for "+waitingFor.Size()+" failed "+failed+" on "+this);
				ret = acceptedBy;
				acceptedBy = null; // Allow for it to wait again if necessary
				all = waitingFor.JToArray<PeerNode>();
				waitingFor.Clear();
				failed = false;
				fe = null;
				tag.ClearWaitingForSlot();
			}
			if(timeOutIsFatal && all != null) {
				foreach (PeerNode pn in all) {
					pn.GetOutputLoadTracker(realTime).ReportFatalTimeoutInWait(IsLocal());
				}
			}
			Unregister(ret, all);
			return ret;
		}
		
		internal virtual bool IsLocal() {
			return source == null;
		}
		
		internal virtual bool ShouldGrab() {
			return acceptedBy != null || waitingFor.JIsEmpty() || failed;
		}

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual PeerNode Grab() {
			if(logMINOR) Logger.Minor(this, "Returning in first check: accepted by "+acceptedBy+" waiting for "+waitingFor.Size()+" failed "+failed+" accepted state "+acceptedState);
			failed = false;
			PeerNode got = acceptedBy;
			acceptedBy = null; // Allow for it to wait again if necessary
			return got;
		}

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual RequestLikelyAcceptedState GetAcceptedState() {
			return acceptedState;
		}
		
		public override string ToString() {
			return base.ToString()+":"+counter+":"+requestType+":"+realTime;
		}
		
		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual int WaitingForCount() {
			return waitingFor.Size();
		}

	}
	
	public partial class SlotWaiterFailedException : Exception {
		internal PeerNode pn;
		internal bool fatal;
		internal SlotWaiterFailedException(PeerNode p, bool f) {
			this.pn = p;
			this.fatal = f;
			// FIXME OPTIMISATION: arrange for empty stack trace
		}
	}
	
	public partial class SlotWaiterList {
		
		internal readonly OrderedDictionary<PeerNode, JavaTreeMap<long, SlotWaiter>> lru =
			new OrderedDictionary<PeerNode, JavaTreeMap<long, SlotWaiter>>();

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void Put(SlotWaiter waiter) {
			PeerNode source = waiter.source;
			JavaTreeMap<long, SlotWaiter> map = lru.JGet(source);
			if(map == null) {
				lru.JPut(source, map = new JavaTreeMap<long, SlotWaiter>());
			}
			map.JPut(waiter.counter, waiter);
		}

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void Remove(SlotWaiter waiter) {
			PeerNode source = waiter.source;
			JavaTreeMap<long, SlotWaiter> map = lru.JGet(source);
			if(map == null) {
				if(logMINOR) Logger.Minor(this, "SlotWaiter "+waiter+" was not queued");
				return;
			}
			map.JRemove(waiter.counter);
			if(map.JIsEmpty())
				lru.JRemove(source);
		}

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool IsEmpty() {
			return lru.JIsEmpty();
		}

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual SlotWaiter RemoveFirst() {
			if(lru.JIsEmpty()) return null;
			// FIXME better to use LRUMap?
			// Would need to update it to use Iterator and other modern APIs in values(), and creating two objects here isn't THAT expensive on modern VMs...
			PeerNode source = lru.KeysIterator().Next();
			JavaTreeMap<long, SlotWaiter> map = lru.JGet(source);
			long key = map.FirstKey();
			SlotWaiter ret = map.JGet(key);
			map.JRemove(key);
			lru.JRemove(source);
			if(!map.JIsEmpty())
				lru.JPut(source, map);
			return ret;
		}

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual List<SlotWaiter> Values() {
			List<SlotWaiter> list = new List<SlotWaiter>();
			foreach (JavaTreeMap<long, SlotWaiter> map in lru.Values) {
				list.JAddAll(map.Values);
			}
			return list;
		}
		
		public override string ToString() {
			return base.ToString()+":peers="+lru.Size();
		}
		
		public bool JIsEmpty() => IsEmpty();
	public void JRemove(SlotWaiter waiter) => Remove(waiter);
	public void JPut(SlotWaiter waiter) => Put(waiter);
}
	

	/** cached RequestType.values(). Never modify or pass this array to outside code! */
	private static readonly RequestType[] RequestType_values = RequestType.Values();

	/** Uses the information we receive on the load on the target node to determine whether
	 * we can route to it and when we can route to it.
	 */
	public partial class OutputLoadTracker {
	internal PeerNode outer;

		
		internal bool realTime;
		
		internal PeerLoadStats lastIncomingLoadStats;
		
		internal bool dontSendUnlessGuaranteed;
		
		// These only count remote timeouts.
		// Strictly local and remote should be the same in new load management, but
		// local often produces more load than can be handled by our peers.
		// Fair sharing in SlotWaiterList ensures that this doesn't cause excessive
		// timeouts for others, but we want the stats that determine their RecentlyFailed
		// times to be based on remote requests only. Also, local requests by definition
		// do not cause downstream problems.
		internal long totalFatalTimeouts;
		internal long totalAllocated;
		
		public virtual void ReportLoadStatus(PeerLoadStats stat) {
			if(logMINOR) Logger.Minor(this, "Got load status : "+stat);
			lock (outer.routedToLock) {
				lastIncomingLoadStats = stat;
			}
			MaybeNotifySlotWaiter();
		}
		
		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void ReportFatalTimeoutInWait(bool local) {
			if(!local)
				totalFatalTimeouts++;
			outer.node.GetNodeStats().ReportFatalTimeoutInWait(local);
		}

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void ReportAllocated(bool local) {
			if(!local)
				totalAllocated++;
			outer.node.GetNodeStats().ReportAllocatedSlot(local);
		}
		
		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual double ProportionTimingOutFatallyInWait() {
			if(totalFatalTimeouts == 1 && totalAllocated == 0) return 0.5; // Limit impact if the first one is rejected.
			return (double)totalFatalTimeouts / ((double)(totalFatalTimeouts + totalAllocated));
		}

		public virtual PeerLoadStats GetLastIncomingLoadStats() {
			lock (outer.routedToLock) {
				return lastIncomingLoadStats;
			}
		}
		
		internal OutputLoadTracker(PeerNode outer, bool realTime) { this.outer = outer;
			this.realTime = realTime;
		}
		
		public virtual IncomingLoadSummaryStats GetIncomingLoadStats() {
			PeerLoadStats loadStats;
			lock (outer.routedToLock) {
				if(lastIncomingLoadStats == null) return null;
				loadStats = lastIncomingLoadStats;
			}
			RunningRequestsSnapshot runningRequests = outer.node.GetNodeStats().GetRunningRequestsTo(outer, loadStats.averageTransfersOutPerInsert, realTime);
			RunningRequestsSnapshot otherRunningRequests = loadStats.GetOtherRunningRequests();
			bool ignoreLocalVsRemoteBandwidthLiability = outer.node.GetNodeStats().IgnoreLocalVsRemoteBandwidthLiability();
			return new IncomingLoadSummaryStats(runningRequests.TotalRequests(),
					loadStats.outputBandwidthPeerLimit, loadStats.inputBandwidthPeerLimit,
					loadStats.outputBandwidthUpperLimit, loadStats.inputBandwidthUpperLimit,
					runningRequests.Calculate(ignoreLocalVsRemoteBandwidthLiability, false),
					runningRequests.Calculate(ignoreLocalVsRemoteBandwidthLiability, true),
					otherRunningRequests.Calculate(ignoreLocalVsRemoteBandwidthLiability, false),
					otherRunningRequests.Calculate(ignoreLocalVsRemoteBandwidthLiability, true));
		}
		
		/** Can we route the tag to this peer? If so (including if we are accepting because
		 * we don't have any load stats), and we haven't already, addRoutedTo() and return 
		 * the accepted state. Otherwise return null. */
		public virtual RequestLikelyAcceptedState TryRouteTo(UIDTag tag,
				RequestLikelyAcceptedState worstAcceptable, bool offeredKey) {
			PeerLoadStats loadStats;
			bool ignoreLocalVsRemote = outer.node.GetNodeStats().IgnoreLocalVsRemoteBandwidthLiability();
			if(!outer.IsRoutable()) return null;
			if(outer.IsInMandatoryBackoff(Java.CurrentTimeMillis(), realTime)) return null;
			lock (outer.routedToLock) {
				loadStats = lastIncomingLoadStats;
				if(loadStats == null) {
					Logger.Error(this, "Accepting because no load stats from "+outer.ShortToString()+" ("+outer.GetVersionNumber()+")");
					if(tag.AddRoutedTo(outer, offeredKey)) {
						// FIXME maybe wait a bit, check the other side's version first???
						return RequestLikelyAcceptedState.UNKNOWN;
					} else return null;
				}
				if(dontSendUnlessGuaranteed)
					worstAcceptable = RequestLikelyAcceptedState.GUARANTEED;
				// Requests already running to this node
				RunningRequestsSnapshot runningRequests = outer.node.GetNodeStats().GetRunningRequestsTo(outer, loadStats.averageTransfersOutPerInsert, realTime);
				runningRequests.Log(outer);
				// Requests running from its other peers
				RunningRequestsSnapshot otherRunningRequests = loadStats.GetOtherRunningRequests();
				RequestLikelyAcceptedState acceptState = GetRequestLikelyAcceptedState(runningRequests, otherRunningRequests, ignoreLocalVsRemote, loadStats);
				if(logMINOR) Logger.Minor(this, "Predicted acceptance state for request: "+acceptState+" must beat "+worstAcceptable);
				if(acceptState.Ordinal() > worstAcceptable.Ordinal()) return null;
				if(tag.AddRoutedTo(outer, offeredKey))
					return acceptState;
				else {
					if(logMINOR) Logger.Minor(this, "Already routed to peer");
					return null;
				}
			}
		}
		
		// FIXME on capacity changing so that we should add another node???
		// FIXME on backoff so that we should add another node???
		
		internal readonly JavaEnumMap<RequestType,SlotWaiterList> slotWaiters = new JavaEnumMap<RequestType,SlotWaiterList>(typeof(RequestType));
		
		internal virtual bool QueueSlotWaiter(SlotWaiter waiter) {
			if(!outer.IsRoutable()) {
				if(logMINOR) Logger.Minor(this, "Not routable, so not queueing");
				return false;
			}
			if(outer.IsInMandatoryBackoff(Java.CurrentTimeMillis(), realTime)) {
				if(logMINOR) Logger.Minor(this, "In mandatory backoff, so not queueing");
				return false;
			}
			bool noLoadStats = false;
			PeerNode[] all = null;
			bool queued = false;
			lock (outer.routedToLock) {
				noLoadStats = (this.lastIncomingLoadStats == null);
				if(!noLoadStats) {
					SlotWaiterList list = MakeSlotWaiters(waiter.requestType);
					list.JPut(waiter);
					if(logMINOR) Logger.Minor(this, "Queued slot "+waiter+" waiter for "+waiter.requestType+" on "+list+" on "+this+" for "+outer);
					queued = true;
				} else {
					if(logMINOR) Logger.Minor(this, "Not waiting for "+this+" as no load stats");
					all = waiter.InnerOnWaited(outer, RequestLikelyAcceptedState.UNKNOWN);
				}
			}
			if(all != null) {
				ReportAllocated(waiter.IsLocal());
				waiter.Unregister(null, all);
			} else if(queued) {
				if((!outer.IsRoutable()) || (outer.IsInMandatoryBackoff(Java.CurrentTimeMillis(), realTime))) {
					// Has lost connection etc since start of the method.
					if(logMINOR) Logger.Minor(this, "Queued but not routable or in mandatory backoff, failing");
					waiter.OnFailed(outer, true);
					return false;
				}
			}
			return true;
		}
		
		internal virtual SlotWaiterList MakeSlotWaiters(RequestType requestType) {
			SlotWaiterList slots = slotWaiters.JGet(requestType);
			if(slots == null) {
				slots = new SlotWaiterList();
				slotWaiters.JPut(requestType, slots);
			}
			return slots;
		}
		
		internal virtual void UnqueueSlotWaiter(SlotWaiter waiter) {
			lock (outer.routedToLock) {
				SlotWaiterList map = slotWaiters.JGet(waiter.requestType);
				if(map == null) return;
				map.JRemove(waiter);
			}
		}
		
		internal virtual void FailSlotWaiters(bool reallyFailed) {
			foreach (RequestType type in RequestType_values) {
				SlotWaiterList slots; 
				lock (outer.routedToLock) {
					slots = slotWaiters.JGet(type);
					if(slots == null) continue;
					slotWaiters.JRemove(type);
				}
				foreach (SlotWaiter w in slots.Values())
					w.OnFailed(outer, reallyFailed);
			}
		}
		
		internal int slotWaiterTypeCounter = 0;

		internal virtual void MaybeNotifySlotWaiter() {
			if(!outer.IsRoutable()) return;
			bool ignoreLocalVsRemote = outer.node.GetNodeStats().IgnoreLocalVsRemoteBandwidthLiability();
			if(logMINOR) Logger.Minor(this, "Maybe waking up slot waiters for "+this+" realtime="+realTime+" for "+outer.ShortToString());
			while(true) {
				bool foundNone = true;
				int typeNum;
				PeerLoadStats loadStats;
				lock (outer.routedToLock) {
					loadStats = lastIncomingLoadStats;
					if(slotWaiters.JIsEmpty()) {
						if(logMINOR) Logger.Minor(this, "No slot waiters for "+this);
						return;
					}
					typeNum = slotWaiterTypeCounter;
				}
				typeNum++;
				if(typeNum == RequestType_values.Length)
					typeNum = 0;
				for(int i=0;i<RequestType_values.Length;i++) {
					SlotWaiterList list;
					RequestType type = RequestType_values[typeNum];
					if(logMINOR) Logger.Minor(this, "Checking slot waiter list for "+type);
					SlotWaiter slot;
					RequestLikelyAcceptedState acceptState;
					PeerNode[] peersForSuccessfulSlot;
					lock (outer.routedToLock) {
						list = slotWaiters.JGet(type);
						if(list == null) {
							if(logMINOR) Logger.Minor(this, "No list");
							typeNum++;
							if(typeNum == RequestType_values.Length)
								typeNum = 0;
							continue;
						}
						if(list.JIsEmpty()) {
							if(logMINOR) Logger.Minor(this, "List empty");
							typeNum++;
							if(typeNum == RequestType_values.Length)
								typeNum = 0;
							continue;
						}
						if(logMINOR) Logger.Minor(this, "Checking slot waiters for "+type);
						foundNone = false;
						// Requests already running to this node
						RunningRequestsSnapshot runningRequests = outer.node.GetNodeStats().GetRunningRequestsTo(outer, loadStats.averageTransfersOutPerInsert, realTime);
						runningRequests.Log(outer);
						// Requests running from its other peers
						RunningRequestsSnapshot otherRunningRequests = loadStats.GetOtherRunningRequests();
						acceptState = GetRequestLikelyAcceptedState(runningRequests, otherRunningRequests, ignoreLocalVsRemote, loadStats);
						if(acceptState == null || acceptState == RequestLikelyAcceptedState.UNLIKELY) {
							if(logMINOR) Logger.Minor(this, "Accept state is "+acceptState+" - not waking up - type is "+type);
							return;
						}
						if(dontSendUnlessGuaranteed && acceptState != RequestLikelyAcceptedState.GUARANTEED) {
							if(logMINOR) Logger.Minor(this, "Not accepting until guaranteed for "+outer+" realtime="+realTime);
							return;
						}
						if(list.JIsEmpty()) continue;
						slot = list.RemoveFirst();
						if(logMINOR) Logger.Minor(this, "Accept state is "+acceptState+" for "+slot+" - waking up on "+this);
						peersForSuccessfulSlot = slot.InnerOnWaited(outer, acceptState);
						if(peersForSuccessfulSlot == null) continue;
						ReportAllocated(slot.IsLocal());
						slotWaiterTypeCounter = typeNum;
					}
					slot.Unregister(outer, peersForSuccessfulSlot);
					if(logMINOR) Logger.Minor(this, "Accept state is "+acceptState+" for "+slot+" - waking up");
					typeNum++;
					if(typeNum == RequestType_values.Length)
						typeNum = 0;
				}
				if(foundNone) {
					return;
				}
			}
		}
		
		/** LOCKING: Call inside routedToLock */
		internal virtual RequestLikelyAcceptedState GetRequestLikelyAcceptedState(RunningRequestsSnapshot runningRequests, RunningRequestsSnapshot otherRunningRequests, bool ignoreLocalVsRemote, PeerLoadStats stats) {
			RequestLikelyAcceptedState outputState = GetRequestLikelyAcceptedStateBandwidth(false, runningRequests, otherRunningRequests, ignoreLocalVsRemote, stats);
			RequestLikelyAcceptedState inputState = GetRequestLikelyAcceptedStateBandwidth(true, runningRequests, otherRunningRequests, ignoreLocalVsRemote, stats);
			RequestLikelyAcceptedState transfersState = GetRequestLikelyAcceptedStateTransfers(runningRequests, otherRunningRequests, ignoreLocalVsRemote, stats);
			RequestLikelyAcceptedState ret = inputState;
			
			if(outputState.Ordinal() > ret.Ordinal())
				ret = outputState;
			if(transfersState.Ordinal() > ret.Ordinal())
				ret = transfersState;
			return ret;
		}
		
		internal virtual RequestLikelyAcceptedState GetRequestLikelyAcceptedStateBandwidth(
				bool input,
				RunningRequestsSnapshot runningRequests,
				RunningRequestsSnapshot otherRunningRequests, bool ignoreLocalVsRemote, 
				PeerLoadStats stats) {
			double ourUsage = runningRequests.Calculate(ignoreLocalVsRemote, input);
			if(logMINOR) Logger.Minor(this, "Our usage is "+ourUsage+" peer limit is "+stats.PeerLimit(input)+" lower limit is "+stats.LowerLimit(input)+" realtime "+realTime+" input "+input);
			if(ourUsage < stats.PeerLimit(input))
				return RequestLikelyAcceptedState.GUARANTEED;
			otherRunningRequests.Log(outer);
			double theirUsage = otherRunningRequests.Calculate(ignoreLocalVsRemote, input);
			if(logMINOR) Logger.Minor(this, "Their usage is "+theirUsage);
			if(ourUsage + theirUsage < stats.LowerLimit(input))
				return RequestLikelyAcceptedState.LIKELY;
			else
				return RequestLikelyAcceptedState.UNLIKELY;
		}

		internal virtual RequestLikelyAcceptedState GetRequestLikelyAcceptedStateTransfers(
				RunningRequestsSnapshot runningRequests,
				RunningRequestsSnapshot otherRunningRequests, bool ignoreLocalVsRemote, 
				PeerLoadStats stats) {
			
			int ourUsage = runningRequests.TotalOutTransfers();
			int maxTransfersOutPeerLimit = Math.Min(stats.maxTransfersOutPeerLimit, stats.maxTransfersOut);
			if(logMINOR) Logger.Minor(this, "Our usage is "+ourUsage+" peer limit is "+maxTransfersOutPeerLimit
					+" lower limit is "+stats.maxTransfersOutLowerLimit+" realtime "+realTime);
			if(ourUsage < maxTransfersOutPeerLimit)
				return RequestLikelyAcceptedState.GUARANTEED;
			otherRunningRequests.Log(outer);
			int theirUsage = otherRunningRequests.TotalOutTransfers();
			if(logMINOR) Logger.Minor(this, "Their usage is "+theirUsage);
			if(ourUsage + theirUsage < stats.maxTransfersOutLowerLimit)
				return RequestLikelyAcceptedState.LIKELY;
			else
				return RequestLikelyAcceptedState.UNLIKELY;
		}

		public virtual void SetDontSendUnlessGuaranteed() {
			lock (outer.routedToLock) {
				if(!dontSendUnlessGuaranteed) {
					Logger.Error(this, "Setting don't-send-unless-guaranteed for "+outer+" realtime="+realTime);
					dontSendUnlessGuaranteed = true;
				}
			}
		}

		public virtual void ClearDontSendUnlessGuaranteed() {
			lock (outer.routedToLock) {
				if(dontSendUnlessGuaranteed) {
					Logger.Error(this, "Clearing don't-send-unless-guaranteed for "+outer+" realtime="+realTime);
					dontSendUnlessGuaranteed = false;
				}
			}
		}
	
	}
	
	public virtual void NoLongerRoutingTo(UIDTag tag, bool offeredKey) {
		if(offeredKey && !(tag is RequestTag))
			throw new ArgumentException("Only requests can have offeredKey=true");
		lock (routedToLock) {
			if(offeredKey)
				tag.RemoveFetchingOfferedKeyFrom(this);
			else
				tag.RemoveRoutingTo(this);
		}
		if(logMINOR) Logger.Minor(this, "No longer routing "+tag+" to "+this);
		GetOutputLoadTracker(tag.realTimeFlag).MaybeNotifySlotWaiter();
	}
	
	public virtual void PostUnlock(UIDTag tag) {
		GetOutputLoadTracker(tag.realTimeFlag).MaybeNotifySlotWaiter();
	}
	
	internal static SlotWaiter CreateSlotWaiter(UIDTag tag, RequestType type, bool offeredKey, bool realTime, PeerNode source) {
		return new SlotWaiter(tag, type, offeredKey, realTime, source);
	}

	public virtual IncomingLoadSummaryStats GetIncomingLoadStats(bool realTime) {
		return GetOutputLoadTracker(realTime).GetIncomingLoadStats();
	}

	/** A fatal timeout occurred, and we don't know whether the peer is still running the
	 * request we passed in for us. If it is, we cannot reuse that slot. So we need to
	 * query it periodically until it is no longer running it. If we cannot send the query
	 * or if we don't get a response, we disconnect via fatalTimeout() (with no arguments).
	 * @param tag The request which we routed to this peer. It may or may not still be
	 * running.
	 */
	public virtual void FatalTimeout(UIDTag tag, bool offeredKey) {
		// FIXME implement! For now we just disconnect (no-op).
		// A proper implementation requires new messages.
		NoLongerRoutingTo(tag, offeredKey);
		FatalTimeout();
	}
	
	/** After a fatal timeout - that is, a timeout that we reasonably believe originated
	 * on the node rather than downstream - we do not know whether or not the node thinks
	 * the request is still running. Hence load management will get really confused and 
	 * likely start to send requests over and over, which are repeatedly rejected.
	 * 
	 * So we have some alternatives: 
	 * 1) Lock the slot forever (or at least until the node reconnects). So every time a
	 * node times out, it loses a slot, and gradually it becomes completely catatonic.
	 * 2) Wait forever for an acknowledgement of the timeout. This may be worth 
	 * investigating. One problem with this is that the slot would still count towards our
	 * overall load management, which is surely a bad thing, although we could make it 
	 * only count towards this node. Also, if it doesn't arrive in a reasonable time maybe
	 * there has been a severe problem e.g. out of memory, bug etc; in that case, waiting
	 * forever may not be sensible.
	 * 3) Disconnect the node. This makes perfect sense for opennet. For darknet it's a 
	 * bit more problematic.
	 * 4) Turn off routing to the node, possibly for a limited period. This would need to
	 * include the effects of disconnection. It might open up some cheapish local DoS's.
	 * 
	 * For all nodes, at present, we disconnect. For darknet nodes, we log an error, and 
	 * allow them to reconnect. */
	public abstract void FatalTimeout();
	
	public abstract bool ShallWeRouteAccordingToOurPeersLocation(int htl);
	
	public virtual PeerMessageQueue GetMessageQueue() {
		return messageQueue;
	}

	public virtual bool HandleReceivedPacket(byte[] buf, int offset, int length, long now, Peer replyTo) {
		IPacketFormat pf;
		lock (this) {
			pf = packetFormat;
			if(pf == null) return false;
		}
		return pf.HandleReceivedPacket(buf, offset, length, now, replyTo);
	}

	public virtual void CheckForLostPackets() {
		IPacketFormat pf;
		lock (this) {
			pf = packetFormat;
			if(pf == null) return;
		}
		pf.CheckForLostPackets();
	}

	public virtual long TimeCheckForLostPackets() {
		IPacketFormat pf;
		lock (this) {
			pf = packetFormat;
			if(pf == null) return long.MaxValue;
		}
		return pf.TimeCheckForLostPackets();
	}

	/** Only called for new format connections, for which we don't care about PacketTracker */
	public virtual void DumpTracker(SessionKey brokenKey) {
		long now = Java.CurrentTimeMillis();
		lock (this) {
			if(currentTracker == brokenKey) {
				currentTracker = null;
				isConnected.JSet(false, now);
			} else if(previousTracker == brokenKey)
				previousTracker = null;
			else if(unverifiedTracker == brokenKey)
				unverifiedTracker = null;
		}
		// Update connected vs not connected status.
		IsConnected();
		SetPeerNodeStatus(Java.CurrentTimeMillis());
	}
	
	public virtual void HandleMessage(Message m) {
		node.GetUSM().CheckFilters(m, crypto.GetSocket());
	}

	public virtual void SendEncryptedPacket(byte[] data) {
		crypto.GetSocket().SendPacket(data, GetPeer(), AllowLocalAddresses());
	}
	
	public virtual int GetMaxPacketSize() {
		return crypto.GetSocket().GetMaxPacketSize();
	}
	
	public virtual bool ShouldPadDataPackets() {
		return crypto.GetConfig().PaddDataPackets();
	}
	
	public virtual void SentThrottledBytes(int count) {
		node.GetOutputThrottle().ForceGrab(count);
	}
	
	public virtual void OnNotificationOnlyPacketSent(int length) {
		node.GetNodeStats().ReportNotificationOnlyPacketSent(length);
	}
	
	public virtual void ResentBytes(int length) {
		resendByteCounter.SentBytes(length);
	}
	
	// FIXME move this to PacketFormat eventually.
	public virtual JavaRandom PaddingGen() {
		return random;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool MatchesPeerAndPort(Peer peer) {
		if(GetPeer() != null && GetPeer().LaxEquals(peer)) return true;
		if(nominalPeer != null) { // FIXME condition necessary???
			foreach (Peer p in nominalPeer) {
				if(p != null && p.LaxEquals(peer)) return true;
			}
		}
		return false;
	}

	/** Does this PeerNode match the given IP address? 
	 * @param strict If true, only match if the IP is actually in use. If false,
	 * also match from nominal IP addresses and domain names etc. */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool MatchesIP(FreenetInetAddress addr, bool strict) {
		if(GetPeer() != null) {
			FreenetInetAddress a = GetPeer().GetFreenetAddress();
			if(a != null) {
				if(strict ? a.JEquals(addr) : a.LaxEquals(addr))
					return true;
			}
		}
		if((!strict) && nominalPeer != null) {
			foreach (Peer p in nominalPeer) {
				if(p == null) continue;
				FreenetInetAddress a = p.GetFreenetAddress();
				if(a == null) continue;
				if(a.LaxEquals(addr)) return true;
			}
		}
		return false;
	}
	
	public virtual IDecodingMessageGroup StartProcessingDecryptedMessages(int size) {
		return new MyDecodingMessageGroup(this, size);
	}
	
	public partial class MyDecodingMessageGroup : IDecodingMessageGroup {
	internal PeerNode outer;


		internal readonly List<Message> messages;
		internal readonly List<Message> messagesWantSomething;
		
		public MyDecodingMessageGroup(PeerNode outer, int size) { this.outer = outer;
			messages = new List<Message>(size);
			messagesWantSomething = new List<Message>(size);
		}

		public virtual void ProcessDecryptedMessage(byte[] data, int offset,
				int length, int overhead) {
			Message m = outer.node.GetUSM().DecodeSingleMessage(data, offset, length, outer, overhead);
			if(m == null) {
				if(logMINOR) Logger.Minor(this, "Message not decoded from "+outer+" ("+outer.GetVersionNumber()+")");
				return;
			}
			if(DMT.IsPeerLoadStatusMessage(m)) {
				outer.HandleMessage(m);
				return;
			}
			if(DMT.IsLoadLimitedRequest(m)) {
				messagesWantSomething.JAdd(m);
			} else {
				messages.JAdd(m);
			}
		}

		public virtual void Complete() {
			foreach (Message msg in messages) {
				outer.HandleMessage(msg);
			}
			foreach (Message msg in messagesWantSomething) {
				outer.HandleMessage(msg);
			}
		}
		
	}
	
	public virtual bool IsLowCapacity(bool isRealtime) {
		PeerLoadStats stats = GetOutputLoadTracker(isRealtime).GetLastIncomingLoadStats();
		if(stats == null) return false;
		NodePinger pinger = node.GetNodeStats().nodePinger;
		if(pinger == null) return false; // FIXME possible?
		if(pinger.CapacityThreshold(isRealtime, true) > stats.PeerLimit(true)) return true;
		if(pinger.CapacityThreshold(isRealtime, false) > stats.PeerLimit(false)) return true;
		return false;
	}

	public virtual void ReportRoutedTo(double target, bool isLocal, bool realTime, PeerNode prev, ISet<PeerNode> routedTo, int htl) {
		double distance = Location.Distance(target, GetLocation());
		
		double myLoc = node.GetLocation();
		double prevLoc;
		if(prev != null)
			prevLoc = prev.GetLocation();
		else
			prevLoc = -1.0;

		ISet<double> excludeLocations = new HashSet<double>();
		excludeLocations.JAdd(myLoc);
		excludeLocations.JAdd(prevLoc);
		foreach (PeerNode routedToNode in routedTo) {
			excludeLocations.JAdd(routedToNode.GetLocation());
		}

		if (ShallWeRouteAccordingToOurPeersLocation(htl)) {
			double l = GetClosestPeerLocation(target, excludeLocations);
			if (!double.IsNaN(l)) {
				double newDiff = Location.Distance(l, target);
				if(newDiff < distance) {
					distance = newDiff;
				}
			}
			if(logMINOR)
				Logger.Minor(this, "The peer "+this+" has published his peer's locations and the closest we have found to the target is "+distance+" away.");
		}
		
		node.GetNodeStats().routingMissDistanceOverall.Report(distance);
		(isLocal ? node.GetNodeStats().routingMissDistanceLocal : node.GetNodeStats().routingMissDistanceRemote).Report(distance);
		(realTime ? node.GetNodeStats().routingMissDistanceRT : node.GetNodeStats().routingMissDistanceBulk).Report(distance);
		node.GetPeers().IncrementSelectionSamples(Java.CurrentTimeMillis(), this);
	}

	private long MaxPeerPingTime() {
		if(node == null)
			return NodeStats.DEFAULT_MAX_PING_TIME * 2;
		NodeStats stats = node.GetNodeStats();
		if(node.GetNodeStats() == null)
			return NodeStats.DEFAULT_MAX_PING_TIME * 2;
		else
			return stats.MaxPeerPingTime();
	}
	
	/** Whether we are sending the main jar to this peer */
	protected internal bool sendingUOMMainJar;
	/** Whether we are sending the ext jar (legacy) to this peer */
	protected internal bool sendingUOMLegacyExtJar;
	/** The number of UOM transfers in progress to this peer.
	 * Note that there are mechanisms in UOM to limit this. */
	private int uomCount;
	/** The time when we last had UOM transfers in progress to this peer,
	 * if uomCount == 0. */
	private long lastSentUOM;
	// FIXME consider limiting the individual dependencies. 
	// Not clear whether that would actually improve protection against DoS, given that transfer failures happen naturally anyway.
	
	/** Start sending a UOM jar to this peer.
	 * @return True unless it was already sending, in which case the caller
	 * should reject it. */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool SendingUOMJar(bool isExt) {
		if(isExt) {
			if(sendingUOMLegacyExtJar) return false;
			sendingUOMLegacyExtJar = true;
		} else {
			if(sendingUOMMainJar) return false;
			sendingUOMMainJar = true;
		}
		return true;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void FinishedSendingUOMJar(bool isExt) {
		if(isExt) {
			sendingUOMLegacyExtJar = false;
			if(!(sendingUOMMainJar || uomCount > 0))
				lastSentUOM = Java.CurrentTimeMillis();
		} else {
			sendingUOMMainJar = false;
			if(!(sendingUOMLegacyExtJar || uomCount > 0))
				lastSentUOM = Java.CurrentTimeMillis();
		}
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] protected internal virtual long TimeSinceSentUOM() {
		if(sendingUOMMainJar || sendingUOMLegacyExtJar) return 0;
		if(uomCount > 0) return 0;
		if(lastSentUOM <= 0) return long.MaxValue;
		return Java.CurrentTimeMillis() - lastSentUOM;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void IncrementUOMSends() {
		uomCount++;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void DecrementUOMSends() {
		uomCount--;
		if(uomCount == 0 && (!sendingUOMMainJar) && (!sendingUOMLegacyExtJar))
			lastSentUOM = Java.CurrentTimeMillis();
	}

	/** Get the boot ID for purposes of the other node. This is set to a random number on
	 * startup, but also whenever we disconnected(true,...) i.e. whenever we dump the 
	 * message queues and PacketFormat's. */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetOutgoingBootID() {
		return this.myBootID;
	}

	private long lastIncomingRekey;
	
	internal const long THROTTLE_REKEY = 1000;
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool ThrottleRekey() {
		long now = Java.CurrentTimeMillis();
		if(now - lastIncomingRekey < THROTTLE_REKEY) {
			Logger.Error(this, "Two rekeys initiated by other side within "+THROTTLE_REKEY+"ms");
			return true;
		}
		lastIncomingRekey = now;
		return false;
	}

	public virtual bool FullPacketQueued() {
		IPacketFormat pf;
		lock (this) {
			pf = packetFormat;
			if(pf == null) return false;
		}
		return pf.FullPacketQueued(GetMaxPacketSize());
	}

	public virtual long TimeSendAcks() {
		IPacketFormat pf;
		lock (this) {
			pf = packetFormat;
			if(pf == null) return long.MaxValue;
		}
		return pf.TimeSendAcks();
	}
	
	/** Calculate the maximum number of outgoing transfers to this peer that we
	 * will accept in requests and inserts. */
	public virtual int CalculateMaxTransfersOut(int timeout, double nonOverheadFraction) {
		// First get usable bandwidth.
		double bandwidth = (GetThrottle().GetBandwidth()+1.0);
		if(ShouldThrottle())
			bandwidth = Math.Min(bandwidth, node.GetOutputBandwidthLimit() / 2);
		bandwidth *= nonOverheadFraction;
		// Transfers are divided into packets. Packets are 1KB. There are 1-2
		// of these for SSKs and 32 of them for CHKs, but that's irrelevant here.
		// We are only concerned here with the time that a transfer will have to
		// wait after sending a packet for it to have an opportunity to send 
		// another one. Or equivalently the delay between starting and sending 
		// the first packet.
		double packetsPerSecond = bandwidth / 1024.0;
		return (int)Math.Max((int)1, Math.Min(packetsPerSecond * timeout, int.MaxValue));
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool HasFullNoderef() {
		return fullFieldSet != null;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual SimpleFieldSet GetFullNoderef() {
		return fullFieldSet;
	}

	private int consecutiveGuaranteedRejectsRT = 0;
	private int consecutiveGuaranteedRejectsBulk = 0;

	private const int CONSECUTIVE_REJECTS_MANDATORY_BACKOFF = 5;

	/** After 5 consecutive GUARANTEED soft rejections, we enter mandatory backoff.
	 * The reason why we don't immediately enter mandatory backoff is as follows:
	 * PROBLEM: Requests could have completed between the time when the request 
	 * was rejected and now.
	 * SOLUTION A: Tracking all possible requests which completed since the 
	 * request was sent. CON: This would be rather complex, and I'm not sure
	 * how well it would work when there are many requests in flight; would it
	 * even be possible without stopping sending requests after some arbitrary
	 * threshold? We might need a time element, and would probably need parameters...
	 * SOLUTION B: Enforcing a hard peer limit on both sides, as opposed to 
	 * accepting a request if the *current* usage, without the new request, is 
	 * over the limit. CON: This would break fairness between request types.
	 * 
	 * Of course, the problem with just using a counter is it may need to be 
	 * changed frequently ... FIXME create a better solution!
	 *
	 * Fortunately, this is pretty rare. It happens when e.g. we send an SSK,
	 * then we send a CHK, the messages are reordered and the CHK is accepted,
	 * and then the SSK is rejected. Both were GUARANTEED because if they 
	 * are accepted in order, thanks to the mechanism referred to in solution B,
	 * they will both be accepted.
	 */
	public virtual void RejectedGuaranteed(bool realTimeFlag) {
		lock (this) {
			if(realTimeFlag) {
				consecutiveGuaranteedRejectsRT++;
				if(consecutiveGuaranteedRejectsRT != CONSECUTIVE_REJECTS_MANDATORY_BACKOFF) {
					return;
				}
				consecutiveGuaranteedRejectsRT = 0;
			} else {
				consecutiveGuaranteedRejectsBulk++;
				if(consecutiveGuaranteedRejectsBulk != CONSECUTIVE_REJECTS_MANDATORY_BACKOFF) {
					return;
				}
				consecutiveGuaranteedRejectsBulk = 0;
			}
		}
		EnterMandatoryBackoff("Mandatory:RejectedGUARANTEED", realTimeFlag);
	}

	/** Accepting a request, even if it was not GUARANTEED, resets the counters
	 * for consecutive guaranteed rejections. @see rejectedGuaranteed(boolean realTimeFlag).
	 */
	public virtual void AcceptedAny(bool realTimeFlag) {
		lock (this) {
			if(realTimeFlag) {
				consecutiveGuaranteedRejectsRT = 0;
			} else {
				consecutiveGuaranteedRejectsBulk = 0;
			}
		}
	}
	
	/** @return The largest throttle window size of any of our throttles.
	 * This is just for guesstimating how many blocks we can have in flight. */
	public virtual int GetThrottleWindowSize() {
		PacketThrottle throttle = GetThrottle();
		if(throttle != null) return (int)(Math.Min(throttle.GetWindowSize(), int.MaxValue));
		else return int.MaxValue;
	}
	
	private bool VerifyReferenceSignature(SimpleFieldSet fs) {
	    // Assume we failed at validating
	    bool failed = true;
	    string signatureP256 = fs.JGet("sigP256");
            try {
                // If we have:
                // - the new P256 signature AND the P256 pubkey
                // OR
                // - the old DSA signature the pubkey and the groups
                // THEN
                // verify the signatures
                fs.RemoveValue("sig");
                fs.RemoveValue("sigP256");
                byte[] toVerifyECDSA = fs.ToOrderedString().JGetBytesUtf8();
                

                bool isECDSAsigPresent = (signatureP256 != null && peerECDSAPubKey != null);
                bool verifyECDSA = false; // assume it failed.
                
                // Is there a new ECDSA sig?
                if(isECDSAsigPresent) {
                        fs.PutSingle("sigP256", signatureP256);
                        verifyECDSA = ECDSA.Verify(Curves.P256, peerECDSAPubKey, Base64.Decode(signatureP256), toVerifyECDSA);                       
                }

                // If there is no signature, FAIL
                // If there is an ECDSA signature, and it doesn't verify, FAIL
                bool hasNoSignature = (!isECDSAsigPresent);
                bool isECDSAsigInvalid = (isECDSAsigPresent && !verifyECDSA);
                failed = hasNoSignature || isECDSAsigInvalid;
                if(failed) {
                    string errCause = "";
                    if(hasNoSignature)
                        errCause += " (No signature)";
                    if(isECDSAsigInvalid)
                        errCause += " (ECDSA signature is invalid)";
                    if(failed)
                        errCause += " (VERIFICATION FAILED)";
                    Logger.Error(this, "The integrity of the reference has been compromised!" + errCause + " fs was\n" + fs.ToOrderedString());
                    this.isSignatureVerificationSuccessfull = false;
                    throw new ReferenceSignatureVerificationException("The integrity of the reference has been compromised!" + errCause);
                } else {
                    this.isSignatureVerificationSuccessfull = true;
                    if(!DontKeepFullFieldSet())
                        this.fullFieldSet = fs;
                }
            } catch(IllegalBase64Exception e) {
                Logger.Error(this, "Invalid reference: " + e, e);
                throw new ReferenceSignatureVerificationException("The node reference you added is invalid: It does not have a valid ECDSA signature.");
            }
		return !failed;
	}
	
	protected internal virtual byte[] GetPubKeyHash() {
	    return peerECDSAPubKeyHash;
	}

	internal virtual IRunningAverage GetBackedOffPercentRT() {
		return backedOffPercentRT;
	}

	internal virtual IRunningAverage GetBackedOffPercentBulk() {
		return backedOffPercentBulk;
	}


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}

	public partial class Runnable_Anon1 : IRunnable {
	internal PeerNode outer;

		internal long now;
		internal Runnable_Anon1(PeerNode outer, long now) : base() { this.outer = outer; this.now = now; }

				public virtual void Run() {
					if((!outer.IsConnected()) &&
							outer.timeLastDisconnect == now) {
						IPacketFormat oldPacketFormat = null;
						lock (this) {
							if(outer.IsConnected()) return;
							// Reset the boot ID so that we get different trackers next time.
							outer.myBootID = outer.random.NextLong();
							oldPacketFormat = outer.packetFormat;
							outer.packetFormat = null;
						}
						MessageItem[] messagesTellDisconnected = outer.GrabQueuedMessageItems();
						if(messagesTellDisconnected != null) {
							foreach (MessageItem mi in messagesTellDisconnected) {
								mi.OnDisconnect();
							}
						}
						if(oldPacketFormat != null) {
							IList<MessageItem> moreMessagesTellDisconnected = 
								oldPacketFormat.OnDisconnect();
							if(moreMessagesTellDisconnected != null) {
								if(logMINOR)
									Logger.Minor(this, "Messages to dump: "+moreMessagesTellDisconnected.Size());
								foreach (MessageItem mi in moreMessagesTellDisconnected) {
									mi.OnDisconnect();
								}
							}
						}
					}

				}
			
	}
}
