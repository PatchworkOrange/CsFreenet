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
using static Freenet.Node.Stats.DataStoreKeyType;
using static Freenet.Node.Stats.DataStoreType;
using static Freenet.Support.IO.DatastoreUtil;
using static Freenet.Compat.TimeUnit;
using FRIEND_TRUST = Freenet.Node.DarknetPeerNode.FRIEND_TRUST;
using FRIEND_VISIBILITY = Freenet.Node.DarknetPeerNode.FRIEND_VISIBILITY;
using INodeDispatcherCallback = Freenet.Node.NodeDispatcher.INodeDispatcherCallback;
using ConnectionType = Freenet.Node.OpennetManager.ConnectionType;
using NETWORK_THREAT_LEVEL = Freenet.Node.SecurityLevels.NETWORK_THREAT_LEVEL;
using PHYSICAL_THREAT_LEVEL = Freenet.Node.SecurityLevels.PHYSICAL_THREAT_LEVEL;
using Version = Freenet.Node.Version;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/* Freenet 0.7 node. */
/**
 * @author amphibian
 */
public partial class Node : ITimeSkewDetectorCallback {

	public partial class MigrateOldStoreData : IRunnable {
	internal Freenet.Node.Node outer;


		internal readonly bool clientCache;

		public MigrateOldStoreData(Freenet.Node.Node outer, bool clientCache) { this.outer = outer;
			this.clientCache = clientCache;
			if(clientCache) {
				outer.oldCHKClientCache = outer.chkClientcache;
				outer.oldPKClientCache = outer.pubKeyClientcache;
				outer.oldSSKClientCache = outer.sskClientcache;
			} else {
				outer.oldCHK = outer.chkDatastore;
				outer.oldPK = outer.pubKeyDatastore;
				outer.oldSSK = outer.sskDatastore;
				outer.oldCHKCache = outer.chkDatastore;
				outer.oldPKCache = outer.pubKeyDatastore;
				outer.oldSSKCache = outer.sskDatastore;
			}
		}

		public virtual void Run() {
			Console.Error.WriteLine("Migrating old "+(clientCache ? "client cache" : "datastore"));
			if(clientCache) {
				outer.MigrateOldStore(outer.oldCHKClientCache, outer.chkClientcache, true);
								{ var __old = outer.oldCHKClientCache; lock (outer) { __old = outer.oldCHKClientCache; outer.oldCHKClientCache = null; } outer.CloseOldStore(__old); }
				outer.MigrateOldStore(outer.oldPKClientCache, outer.pubKeyClientcache, true);
				{ var __old = outer.oldPKClientCache; lock (outer) { __old = outer.oldPKClientCache; outer.oldPKClientCache = null; } outer.CloseOldStore(__old); }
				outer.MigrateOldStore(outer.oldSSKClientCache, outer.sskClientcache, true);
				{ var __old = outer.oldSSKClientCache; lock (outer) { __old = outer.oldSSKClientCache; outer.oldSSKClientCache = null; } outer.CloseOldStore(__old); }
			} else {
				outer.MigrateOldStore(outer.oldCHK, outer.chkDatastore, false);
				outer.oldCHK = null;
				outer.MigrateOldStore(outer.oldPK, outer.pubKeyDatastore, false);
				outer.oldPK = null;
				outer.MigrateOldStore(outer.oldSSK, outer.sskDatastore, false);
				outer.oldSSK = null;
				outer.MigrateOldStore(outer.oldCHKCache, outer.chkDatacache, false);
				outer.oldCHKCache = null;
				outer.MigrateOldStore(outer.oldPKCache, outer.pubKeyDatacache, false);
				outer.oldPKCache = null;
				outer.MigrateOldStore(outer.oldSSKCache, outer.sskDatacache, false);
				outer.oldSSKCache = null;
			}
			Console.Error.WriteLine("Finished migrating old "+(clientCache ? "client cache" : "datastore"));
		}

	}

	internal volatile CHKStore oldCHK;

	/**
	 * @deprecated Use {@link #getOldPK()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal volatile PubkeyStore oldPK;
	internal volatile SSKStore oldSSK;

	internal volatile CHKStore oldCHKCache;

	/**
	 * @deprecated Use {@link #getOldPKCache()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal volatile PubkeyStore oldPKCache;
	internal volatile SSKStore oldSSKCache;

	internal volatile CHKStore oldCHKClientCache;

	/**
	 * @deprecated Use {@link #getOldPKClientCache()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal volatile PubkeyStore oldPKClientCache;
	internal volatile SSKStore oldSSKClientCache;

	private void MigrateOldStore<T>(StoreCallback<T> old, StoreCallback<T> newStore, bool canReadClientCache) where T : class, IStorableBlock {
		IFreenetStore<T> store = old.GetStore();
		if(store is RAMFreenetStore<T>) {
			RAMFreenetStore<T> ramstore = (RAMFreenetStore<T>)store;
			try {
				ramstore.MigrateTo(newStore, canReadClientCache);
			} catch (IOException e) {
				Logger.Error(this, "Caught migrating old store: "+e, e);
			}
			ramstore.Clear();
		} else if(store is SaltedHashFreenetStore<T>) {
			Logger.Error(this, "Migrating from from a saltedhashstore not fully supported yet: will not keep old keys");
		}
	}


	public virtual void CloseOldStore<T>(StoreCallback<T> old) where T : class, IStorableBlock {
		IFreenetStore<T> store = old.GetStore();
		if(store is SaltedHashFreenetStore<T>) {
			SaltedHashFreenetStore<T> saltstore = (SaltedHashFreenetStore<T>) store;
			saltstore.Close();
			saltstore.Destruct();
		}
	}


	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(Node));
	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(Node));

	private static readonly bool __staticInit1 = StaticInit1();

	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;

	}
	private static MeaningfulNodeNameUserAlert nodeNameUserAlert;
	private static TimeSkewDetectedUserAlert timeSkewDetectedUserAlert;

	public partial class NodeNameCallback : StringCallback  {
	internal Freenet.Node.Node outer;

		internal NodeNameCallback(Freenet.Node.Node outer) { this.outer = outer;
		}
		public override string Get() {
			string name;
			lock (this) {
				name = outer.myName;
			}
			if(name.JStartsWith("Node id|")|| name.JEquals("MyFirstFreenetNode") || name.JStartsWith("Freenet node with no name #")){
				outer.clientCore.GetAlerts().Register(nodeNameUserAlert);
			}else{
				outer.clientCore.GetAlerts().Unregister(nodeNameUserAlert);
			}
			return name;
		}

		public override void Set(string val) {
			if(Get().JEquals(val)) return;
			else if(val.Length > 128)
				throw new InvalidConfigValueException("The given node name is too long ("+val+')');
			else if(val.JIsEmpty())
				val = "~none~";
			lock (this) {
				outer.myName = val;
			}
			// We'll broadcast the new name to our connected darknet peers via a differential node reference
			SimpleFieldSet fs = new SimpleFieldSet(true);
			fs.PutSingle("myName", outer.myName);
			outer.peers.LocallyBroadcastDiffNodeRef(fs, true, false);
			// We call the callback once again to ensure MeaningfulNodeNameUserAlert
			// has been unregistered ... see #1595
			Get();
		}
		public string JGet() => Get();
}

	public partial class StoreTypeCallback : StringCallback, IEnumerableOptionCallback {
	internal Freenet.Node.Node outer;
	internal StoreTypeCallback(Freenet.Node.Node outer) { this.outer = outer; }


		public override string Get() {
			lock (outer) {
				return outer.storeType;
			}
		}

		public override void Set(string val) {
			bool found = false;
			foreach (string p in GetPossibleValues()) {
				if (p.JEquals(val)) {
					found = true;
					break;
				}
			}
			if (!found)
				throw new InvalidConfigValueException("Invalid store type");

			string type;
			lock (outer) {
				type = outer.storeType;
			}
			if(type.JEquals("ram")) {
				lock (this) { // Serialise this part.
					outer.MakeStore(val);
				}
			} else {
				lock (outer) {
					outer.storeType = val;
				}
				throw new NodeNeedRestartException("Store type cannot be changed on the fly");
			}
		}

		public virtual string[] GetPossibleValues() {
			return new string[] { "salt-hash", "ram" };
		}
		public string JGet() => Get();
}

	public partial class ClientCacheTypeCallback : StringCallback, IEnumerableOptionCallback {
	internal Freenet.Node.Node outer;
	internal ClientCacheTypeCallback(Freenet.Node.Node outer) { this.outer = outer; }


		public override string Get() {
			lock (outer) {
				return outer.clientCacheType;
			}
		}

		public override void Set(string val) {
			bool found = false;
			foreach (string p in GetPossibleValues()) {
				if (p.JEquals(val)) {
					found = true;
					break;
				}
			}
			if (!found)
				throw new InvalidConfigValueException("Invalid store type");

			lock (this) { // Serialise this part.
				string suffix = outer.GetStoreSuffix();
				if (val.JEquals("salt-hash")) {
					byte[] key;
                    try {
                        lock (outer) {
                            if(outer.keys == null) throw new MasterKeysWrongPasswordException();
                            key = outer.keys.clientCacheMasterKey;
                            outer.clientCacheType = val;
                        }
                    } catch (MasterKeysWrongPasswordException e1) {
                        outer.SetClientCacheAwaitingPassword();
                        throw new InvalidConfigValueException("You must enter the password");
					}
					try {
						outer.InitSaltHashClientCacheFS(suffix, true, key);
					} catch (NodeInitException e) {
						Logger.Error(this, "Unable to create new store", e);
						Console.Error.WriteLine("Unable to create new store: "+e);
						e.PrintStackTrace();
						// FIXME l10n both on the NodeInitException and the wrapper message
						throw new InvalidConfigValueException("Unable to create new store: "+e);
					}
				} else if(val.JEquals("ram")) {
					outer.InitRAMClientCacheFS();
				} else /*if(val.equals("none")) */{
					outer.InitNoClientCacheFS();
				}
				
				lock (outer) {
					outer.clientCacheType = val;
				}
			}
		}

		public virtual string[] GetPossibleValues() {
			return new string[] { "salt-hash", "ram", "none" };
		}
		public string JGet() => Get();
}

	public partial class L10nCallback : StringCallback, IEnumerableOptionCallback {
		public override string Get() {
			return NodeL10n.GetBase().GetSelectedLanguage().fullName;
		}

		public override void Set(string val) {
			if(val == null || Get().JEqualsIgnoreCase(val)) return;
			try {
				NodeL10n.GetBase().SetLanguage(BaseL10n.LANGUAGE.MapToLanguage(val));
			} catch (MissingResourceException e) {
				throw new InvalidConfigValueException(e.Message);
			}
			PluginManager.SetLanguage(NodeL10n.GetBase().GetSelectedLanguage());
		}

		public virtual string[] GetPossibleValues() {
			return BaseL10n.LANGUAGE.ValuesWithFullNames();
		}
		public string JGet() => Get();
}

	/** Encryption key for client.dat.crypt or client.dat.bak.crypt */
	private DatabaseKey databaseKey;
	
	/** Encryption keys, if loaded, null if waiting for a password. We must be able to write them, 
	 * and they're all used elsewhere anyway, so there's no point trying not to keep them in memory. */
	private MasterKeys keys;

	/**
	 * Stats
	 * @deprecated Use {@link #getNodeStats()} instead of accessing this directly.
	 **/
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly NodeStats nodeStats;

	/**
	 * Config object for the whole node.
	 * @deprecated Use {@link #getConfig()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly PersistentConfig config;

	// Static stuff related to logger

	/** Directory to log to */
	internal static FileInfo logDir;
	/** Maximum size of gzipped logfiles */
	internal static long maxLogSize;
	/** Log config handler */
	public static LoggingConfigHandler logConfigHandler;

	public const int PACKETS_IN_BLOCK = 32;
	public const int PACKET_SIZE = 1024;
	public static readonly double DECREMENT_AT_MIN_PROB = 0.25;
	public static readonly double DECREMENT_AT_MAX_PROB = 0.5;
	// Send keepalives every 7-14 seconds. Will be acked and if necessary resent.
	// Old behaviour was keepalives every 14-28. Even that was adequate for a 30 second
	// timeout. Most nodes don't need to send keepalives because they are constantly busy,
	// this is only an issue for disabled darknet connections, very quiet private networks
	// etc.
	public static readonly long KEEPALIVE_INTERVAL = ((long)(7) * 1000);
	// If no activity for 30 seconds, node is dead
	// 35 seconds allows plenty of time for resends etc even if above is 14 sec as it is on older nodes.
	public static readonly long MAX_PEER_INACTIVITY = ((long)(35) * 1000);
	/** Time after which a handshake is assumed to have failed. */
	public static readonly int HANDSHAKE_TIMEOUT = (int) ((long)(4800) * 1); // Keep the below within the 30 second assumed timeout.
	// Inter-handshake time must be at least 2x handshake timeout
	public static readonly int MIN_TIME_BETWEEN_HANDSHAKE_SENDS = HANDSHAKE_TIMEOUT*2; // 10-20 secs
	public static readonly int RANDOMIZED_TIME_BETWEEN_HANDSHAKE_SENDS = HANDSHAKE_TIMEOUT*2; // avoid overlap when the two handshakes are at the same time
	public static readonly int MIN_TIME_BETWEEN_VERSION_PROBES = HANDSHAKE_TIMEOUT*4;
	public static readonly int RANDOMIZED_TIME_BETWEEN_VERSION_PROBES = HANDSHAKE_TIMEOUT*2; // 20-30 secs
	public static readonly int MIN_TIME_BETWEEN_VERSION_SENDS = HANDSHAKE_TIMEOUT*4;
	public static readonly int RANDOMIZED_TIME_BETWEEN_VERSION_SENDS = HANDSHAKE_TIMEOUT*2; // 20-30 secs
	public static readonly int MIN_TIME_BETWEEN_BURSTING_HANDSHAKE_BURSTS = HANDSHAKE_TIMEOUT*24; // 2-5 minutes
	public static readonly int RANDOMIZED_TIME_BETWEEN_BURSTING_HANDSHAKE_BURSTS = HANDSHAKE_TIMEOUT*36;
	public const int MIN_BURSTING_HANDSHAKE_BURST_SIZE = 1; // 1-4 handshake sends per burst
	public const int RANDOMIZED_BURSTING_HANDSHAKE_BURST_SIZE = 3;
	// If we don't receive any packets at all in this period, from any node, tell the user
	public static readonly long ALARM_TIME = ((long)(1) * 60000);

	internal static readonly long MIN_INTERVAL_BETWEEN_INCOMING_SWAP_REQUESTS = ((long)(900) * 1);
	internal static readonly long MIN_INTERVAL_BETWEEN_INCOMING_PROBE_REQUESTS = ((long)(1000) * 1);
	public const int SYMMETRIC_KEY_LENGTH = 32; // 256 bits - note that this isn't used everywhere to determine it

	/** Datastore directory */
	private readonly ProgramDirectory storeDir;

	/** Datastore properties */
	private string storeType;
	private bool storeUseSlotFilters;
	private bool storeSaltHashResizeOnStart;
	private int storeSaltHashSlotFilterPersistenceTime;

	/** Minimum total datastore size */
	public static readonly long MIN_STORE_SIZE = 32 * 1024 * 1024;
	/** Default datastore size (must be at least MIN_STORE_SIZE) */
	internal static readonly long DEFAULT_STORE_SIZE = 32 * 1024 * 1024;
	/** Minimum client cache size */
	internal const long MIN_CLIENT_CACHE_SIZE = 0;
	/** Default client cache size (must be at least MIN_CLIENT_CACHE_SIZE) */
	internal static readonly long DEFAULT_CLIENT_CACHE_SIZE = 10 * 1024 * 1024;
	/** Minimum slashdot cache size */
	internal const long MIN_SLASHDOT_CACHE_SIZE = 0;
	/** Default slashdot cache size (must be at least MIN_SLASHDOT_CACHE_SIZE) */
	internal static readonly long DEFAULT_SLASHDOT_CACHE_SIZE = 10 * 1024 * 1024;

	/** The number of bytes per key total in all the different datastores. All the datastores
	 * are always the same size in number of keys. */
	public static readonly int sizePerKey = CHKBlock.DATA_LENGTH + CHKBlock.TOTAL_HEADERS_LENGTH +
		DSAPublicKey.PADDED_SIZE + SSKBlock.DATA_LENGTH + SSKBlock.TOTAL_HEADERS_LENGTH;

	/** The maximum number of keys stored in each of the datastores, cache and store combined. */
	private long maxTotalKeys;
	internal long maxCacheKeys;
	internal long maxStoreKeys;
	/** The maximum size of the datastore. Kept to avoid rounding turning 5G into 5368698672 */
	private long maxTotalDatastoreSize;
	/** If true, store shrinks occur immediately even if they are over 10% of the store size. If false,
	 * we just set the storeSize and do an offline shrink on the next startup. Online shrinks do not
	 * preserve the most recently used data so are not recommended. */
	private bool storeForceBigShrinks;

	private readonly SemiOrderedShutdownHook shutdownHook;
	/** The CHK datastore. Long term storage; data should only be inserted here if
	 * this node is the closest location on the chain so far, and it is on an
	 * insert (because inserts will always reach the most specialized node; if we
	 * allow requests to store here, then we get pollution by inserts for keys not
	 * close to our specialization). These conclusions derived from Oskar's simulations. */
	private CHKStore chkDatastore;
	/** The SSK datastore. See description for chkDatastore. */
	private SSKStore sskDatastore;
	/** The store of DSAPublicKeys (by hash). See description for chkDatastore. */
	private PubkeyStore pubKeyDatastore;

	/** Client cache store type */
	private string clientCacheType;
	/** Client cache could not be opened so is a RAMFS until the correct password is entered */
	private bool clientCacheAwaitingPassword;
	private bool databaseAwaitingPassword;
	/** Client cache maximum cached keys for each type */
	internal long maxClientCacheKeys;
	/** Maximum size of the client cache. Kept to avoid rounding problems. */
	private long maxTotalClientCacheSize;

	/** The CHK datacache. Short term cache which stores everything that passes
	 * through this node. */
	private CHKStore chkDatacache;
	/** The SSK datacache. Short term cache which stores everything that passes
	 * through this node. */
	private SSKStore sskDatacache;
	/** The public key datacache (by hash). Short term cache which stores
	 * everything that passes through this node. */
	private PubkeyStore pubKeyDatacache;

	/** The CHK client cache. Caches local requests only. */
	private CHKStore chkClientcache;
	/** The SSK client cache. Caches local requests only. */
	private SSKStore sskClientcache;
	/** The pubkey client cache. Caches local requests only. */
	private PubkeyStore pubKeyClientcache;

	// These only cache keys for 30 minutes.

	// FIXME make the first two configurable
	private long maxSlashdotCacheSize;
	private int maxSlashdotCacheKeys;
	internal static readonly long PURGE_INTERVAL = ((long)(60) * 1000);

	private CHKStore chkSlashdotcache;
	private SlashdotStore<CHKBlock> chkSlashdotcacheStore;
	private SSKStore sskSlashdotcache;
	private SlashdotStore<SSKBlock> sskSlashdotcacheStore;
	private PubkeyStore pubKeySlashdotcache;
	private SlashdotStore<DSAPublicKey> pubKeySlashdotcacheStore;

	/** If false, only ULPRs will use the slashdot cache. If true, everything does. */
	private bool useSlashdotCache;
	/** If true, we write stuff to the datastore even though we shouldn't because the HTL is
	 * too high. However it is flagged as old so it won't be included in the Bloom filter for
	 * sharing purposes. */
	private bool writeLocalToDatastore;

	/**
	 * @deprecated Use {@link #getGetPubKey()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal NodeGetPubkey getPubKey;

	/**
	 * FetchContext for ARKs
	 * @deprecated Use {@link #getArkFetcherContext()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly FetchContext arkFetcherContext;

	/**
	 * IP detector
	 * @deprecated Use {@link #getIpDetector()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly NodeIPDetector ipDetector;

	/**
	 * For debugging/testing, set this to true to stop the
	 * probabilistic decrement at the edges of the HTLs.
	 * @deprecated Use {@link #isDisableProbabilisticHTLs()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal bool disableProbabilisticHTLs;

	/**
	 * @deprecated Use {@link #getTracker()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly RequestTracker tracker;

	/** Semi-unique ID for swap requests. Used to identify us so that the
	 * topology can be reconstructed. */
	public long swapIdentifier;
	private string myName;

	/**
	 * @deprecated Use {@link #getLocationManager()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly LocationManager lm;

	/**
	 * My peers
	 * @deprecated Use {@link #getPeers()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly PeerManager peers;

	/**
	 * Node-reference directory (node identity, peers, etc)
	 * @deprecated Use {@link #getNodeDir()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal ProgramDirectory nodeDir;
	/** Config directory (l10n overrides, etc) */
	internal ProgramDirectory cfgDir;
	/** User data directory (bookmarks, download lists, etc) */
	internal ProgramDirectory userDir;
	/** Run-time state directory (bootID, PRNG seed, etc) */
	internal ProgramDirectory runDir;
	/** Plugin directory */
	internal ProgramDirectory pluginDir;

	/** File to write crypto master keys into, possibly passworded */
	internal FileInfo masterKeysFile;
	/** Directory to put extra peer data into */
	internal FileInfo extraPeerDataDir;
	private volatile bool hasPanicked;

	/**
	 * Strong RNG
	 * @deprecated Use {@link #getRandom()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly RandomSource random;

	/** JCA-compliant strong RNG. WARNING: DO NOT CALL THIS ON THE MAIN NETWORK
	 * HANDLING THREADS! In some configurations it can block, potentially 
	 * forever, on nextBytes()!
	 * @deprecated Use {@link #getSecureRandom()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly JavaSecureRandom secureRandom;

	/**
	 * Weak but fast RNG
	 * @deprecated Use {@link #getFastWeakRandom()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly JavaRandom fastWeakRandom;

	/**
	 * The object which handles incoming messages and allows us to wait for them
	 * @deprecated Use {@link #getUSM()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal MessageCore usm;

	// Darknet stuff

	/**
	 * @deprecated Use {@link #getDarknetCrypto()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal NodeCrypto darknetCrypto;
	// Back compat
	private bool showFriendsVisibilityAlert;

	// Opennet stuff

	private readonly NodeCryptoConfig opennetCryptoConfig;

	/**
	 * @deprecated Use {@link #getOpennet()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal OpennetManager opennet;
	private volatile bool isAllowedToConnectToSeednodes;
	private int maxOpennetPeers;
	private bool acceptSeedConnections;
	private bool passOpennetRefsThroughDarknet;

	// General stuff

	/**
	 * @deprecated Use {@link #getExecutor()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly IExecutor executor;

	/**
	 * @deprecated Use {@link #getPacketSender()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly PacketSender ps;

	/**
	 * @deprecated Use {@link #getTicker()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly PrioritizedTicker ticker;

	/**
	 * @deprecated Use {@link #getDNSRequester()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal DNSRequester dnsr;

	/**
	 * @deprecated Use {@link #getDispatcher()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal NodeDispatcher dispatcher;

	/**
	 * @deprecated Use {@link #getUptimeEstimator()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly UptimeEstimator uptime;

	/**
	 * @deprecated Use {@link #getOutputThrottle()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly TokenBucket outputThrottle;

	/**
	 * @deprecated Use {@link #isThrottleLocalData()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public bool throttleLocalData;
	private int outputBandwidthLimit;
	private int inputBandwidthLimit;
	private long amountOfDataToCheckCompressionRatio;
	private int minimumCompressionPercentage;
	private bool connectionSpeedDetection;
	internal bool inputLimitDefault;

	/**
	 * @deprecated Use {@link #isEnableARKs()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal bool enableARKs;

	/**
	 * @deprecated Use {@link #isEnablePerNodeFailureTables()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal bool enablePerNodeFailureTables;

	/**
	 * @deprecated Use {@link #isEnableULPRDataPropagation()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal bool enableULPRDataPropagation;

	/**
	 * @deprecated Use {@link #isEnableSwapping()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal bool enableSwapping;
	private volatile bool publishOurPeersLocation;
	private volatile bool routeAccordingToOurPeersLocation;

	/**
	 * @deprecated Use {@link #isEnableSwapQueueing()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal bool enableSwapQueueing;

	/**
	 * @deprecated Use {@link #isEnablePacketCoalescing()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal bool enablePacketCoalescing;
	public static readonly short DEFAULT_MAX_HTL = (short)18;
	private short maxHTL;
	private bool skipWrapperWarning;
	private int maxPacketSize;
	/** Should inserts ignore low backoff times by default? */
	public const bool IGNORE_LOW_BACKOFF_DEFAULT = false;
	/** Definition of "low backoff times" for above. */
	public static readonly long LOW_BACKOFF = ((long)(30) * 1000);
	/** Should inserts be fairly blatently prioritised on accept by default? */
	public const bool PREFER_INSERT_DEFAULT = false;
	/** Should inserts fork when the HTL reaches cacheability? */
	public const bool FORK_ON_CACHEABLE_DEFAULT = true;

	/**
	 * @deprecated Use {@link #getCollector()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly IOStatisticCollector collector;
	/** Type identifier for fproxy node to node messages, as sent on DMT.nodeToNodeMessage's */
	public const int N2N_MESSAGE_TYPE_FPROXY = 1;
	/** Type identifier for differential node reference messages, as sent on DMT.nodeToNodeMessage's */
	public const int N2N_MESSAGE_TYPE_DIFFNODEREF = 2;
	/** Identifier within fproxy messages for simple, short text messages to be displayed on the homepage as useralerts */
	public const int N2N_TEXT_MESSAGE_TYPE_USERALERT = 1;
	/** Identifier within fproxy messages for an offer to transfer a file */
	public const int N2N_TEXT_MESSAGE_TYPE_FILE_OFFER = 2;
	/** Identifier within fproxy messages for accepting an offer to transfer a file */
	public const int N2N_TEXT_MESSAGE_TYPE_FILE_OFFER_ACCEPTED = 3;
	/** Identifier within fproxy messages for rejecting an offer to transfer a file */
	public const int N2N_TEXT_MESSAGE_TYPE_FILE_OFFER_REJECTED = 4;
	/** Identified within friend feed for the recommendation of a bookmark */
	public const int N2N_TEXT_MESSAGE_TYPE_BOOKMARK = 5;
	/** Identified within friend feed for the recommendation of a file */
	public const int N2N_TEXT_MESSAGE_TYPE_DOWNLOAD = 6;
	public const int EXTRA_PEER_DATA_TYPE_N2NTM = 1;
	public const int EXTRA_PEER_DATA_TYPE_PEER_NOTE = 2;
	public const int EXTRA_PEER_DATA_TYPE_QUEUED_TO_SEND_N2NM = 3;
	public const int EXTRA_PEER_DATA_TYPE_BOOKMARK = 4;
	public const int EXTRA_PEER_DATA_TYPE_DOWNLOAD = 5;
	public const int PEER_NOTE_TYPE_PRIVATE_DARKNET_COMMENT = 1;

	/** The bootID of the last time the node booted up. Or -1 if we don't know due to
	 * permissions problems, or we suspect that the node has been booted and not
	 * written the file e.g. if we can't write it. So if we want to compare data
	 * gathered in the last session and only recorded to disk on a clean shutdown
	 * to data we have now, we just include the lastBootID.
	 * @deprecated Use {@link #getLastBootId()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly long lastBootID;

	/**
	 * @deprecated Use {@link #getBootId()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly long bootID;

	/**
	 * @deprecated Use {@link #getStartupTime()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly long startupTime;

	private SimpleToadletServer toadlets;

	/**
	 * @deprecated Use {@link #getClientCore()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public NodeClientCore clientCore;

	// ULPRs, RecentlyFailed, per node failure tables, are all managed by FailureTable.

	/**
	 * @deprecated Use {@link #getFailureTable()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	internal FailureTable failureTable;

	/**
	 * The version we were before we restarted.
	 * @deprecated Use {@link #getLastVersion()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public int lastVersion;

	/**
	 * NodeUpdater
	 * @deprecated Use {@link #getNodeUpdater()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly NodeUpdateManager nodeUpdater;

	/**
	 * @deprecated Use {@link #getSecurityLevels()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly SecurityLevels securityLevels;

	/** Diagnostics */
	private readonly DefaultNodeDiagnostics nodeDiagnostics;

	/**
	 * Things that's needed to keep track of
	 * @deprecated Use {@link #getPluginManager()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly PluginManager pluginManager;

	// Helpers
	public readonly InetAddress localhostAddress;

	/**
	 * @deprecated Use {@link #getFreenetLocalhostAddress()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly FreenetInetAddress fLocalhostAddress;

	// The node starter
	private static NodeStarter nodeStarter;

	// The watchdog will be silenced until it's true
	private bool hasStarted;
	private bool isStopping;

	/**
	 * Minimum uptime for us to consider a node an acceptable place to store a key. We store a key
	 * to the datastore only if it's from an insert, and we are a sink, but when calculating whether
	 * we are a sink we ignore nodes which have less uptime (percentage) than this parameter.
	 */
	internal const int MIN_UPTIME_STORE_KEY = 40;

	private volatile bool isPRNGReady;

	private bool storePreallocate;
	
	private bool enableRoutedPing;

	private bool enableNodeDiagnostics;

	private bool peersOffersDismissed;

	private int datastoreTooSmallDismissed;

	/**
	 * Minimum bandwidth limit in bytes considered usable: 10 KiB. If there is an attempt to set a limit below this -
	 * excluding the reserved -1 for input bandwidth - the callback will throw. See the callbacks for
	 * outputBandwidthLimit and inputBandwidthLimit. 10 KiB are equivalent to 50 GiB traffic per month.
	 */
	private static readonly int minimumBandwidth = 10 * 1024;

	/** Quality of Service mark we will use for all outgoing packets (opennet/darknet) */
	private TrafficClass trafficClass;
	public virtual TrafficClass GetTrafficClass() {
		return trafficClass;
	}

	/*
	 * Gets minimum bandwidth in bytes considered usable.
	 *
	 * @see #minimumBandwidth
	 */
	public static int GetMinimumBandwidth() {
		return minimumBandwidth;
	}

	/**
	 * Dispatches a probe request with the specified settings
	 * @see freenet.node.probe.Probe#start(byte, long, Type, Listener)
	 */
	public virtual void StartProbe(byte htl, long uid, Freenet.Node.Probe.ProbeType type, IListener listener) {
		dispatcher.probe.Start(htl, uid, type, listener);
	}

	/**
	 * Read all storable settings (identity etc) from the node file.
	 * @param filename The name of the file to read from.
	 * @throws IOException throw when I/O error occur
	 */
	private void ReadNodeFile(string filename) {
		// REDFLAG: Any way to share this code with NodePeer?
		Stream fis = JavaIO.OpenRead(filename);
		TextReader isr = JavaCharsets.NewReader(fis, Encoding.UTF8);
		TextReader br = isr;
		SimpleFieldSet fs = new SimpleFieldSet(br, false, true);
		br.Close();
		// Read contents
		string[] udp = fs.GetAll("physical.udp");
		if((udp != null) && (udp.Length > 0)) {
			foreach (string udpAddr in udp) {
				// Just keep the first one with the correct port number.
				Peer p;
				try {
					p = new Peer(udpAddr, false, true);
				} catch (HostnameSyntaxException e) {
					Logger.Error(this, "Invalid hostname or IP Address syntax error while parsing our darknet node reference: "+udpAddr);
					Console.Error.WriteLine("Invalid hostname or IP Address syntax error while parsing our darknet node reference: "+udpAddr);
					continue;
				} catch (PeerParseException e) {
					throw (IOException)new IOException().InitCause(e);
				}
				if(p.GetPort() == GetDarknetPortNumber()) {
					// DNSRequester doesn't deal with our own node
					ipDetector.SetOldIPAddress(p.GetFreenetAddress());
					break;
				}
			}
		}

		darknetCrypto.ReadCrypto(fs);

		swapIdentifier = Fields.BytesToLong(darknetCrypto.GetIdentityHashHash());
		string loc = fs.JGet("location");
		double locD = Location.GetLocation(loc);
		if (locD == -1.0)
			throw new IOException("Invalid location: " + loc);
		lm.SetLocation(locD);
		myName = fs.JGet("myName");
		if(myName == null) {
			myName = NewName();
		}

		string verString = fs.JGet("version");
		if(verString == null) {
			Logger.Error(this, "No version!");
			Console.Error.WriteLine("No version!");
		} else {
			lastVersion = Version.GetArbitraryBuildNumber(verString, -1);
		}
	}

	public virtual void MakeStore(string val) {
		string suffix = GetStoreSuffix();
		if (val.JEquals("salt-hash")) {
			try {
				InitSaltHashFS(suffix, true, null);
			} catch (NodeInitException e) {
				Logger.Error(this, "Unable to create new store", e);
				Console.Error.WriteLine("Unable to create new store: "+e);
				e.PrintStackTrace();
				// FIXME l10n both on the NodeInitException and the wrapper message
				throw new InvalidConfigValueException("Unable to create new store: "+e);
			}
		} else {
			InitRAMFS();
		}

		lock (this) {
			storeType = val;
		}
	}


	private string NewName() {
		return "Freenet node with no name #"+random.NextLong();
	}

	private readonly object writeNodeFileSync = new object();

	public virtual void WriteNodeFile() {
		lock (writeNodeFileSync) {
			WriteNodeFile(nodeDir.File("node-"+GetDarknetPortNumber()), nodeDir.File("node-"+GetDarknetPortNumber()+".bak"));
		}
	}

	public virtual void WriteOpennetFile() {
		OpennetManager om = opennet;
		if(om != null) om.WriteFile();
	}

	private void WriteNodeFile(FileInfo orig, FileInfo backup) {
		SimpleFieldSet fs = darknetCrypto.ExportPrivateFieldSet();

		if(orig.JExists()) backup.JDelete();

		Stream fos = null;
		try {
			fos = JavaIO.OpenWrite(backup);
			fs.WriteTo(fos);
			fos.Close();
			fos = null;
			FileUtil.MoveTo(backup, orig);
		} catch (IOException ioe) {
			Logger.Error(this, "IOE :"+ioe.Message, ioe);
			return;
		} finally {
			Closer.Close(fos);
		}
	}

	private void InitNodeFileSettings() {
		Logger.Normal(this, "Creating new node file from scratch");
		// Don't need to set getDarknetPortNumber()
		// FIXME use a real IP!
		darknetCrypto.InitCrypto();
		swapIdentifier = Fields.BytesToLong(darknetCrypto.GetIdentityHashHash());
		myName = NewName();
	}

	/**
	 * Read the config file from the arguments.
	 * Then create a node.
	 * Anything that needs static init should ideally be in here.
	 * @param args
	 */
	public static void main(string[] args) {
		NodeStarter.Main(args);
	}

	public virtual bool IsUsingWrapper(){
		if(nodeStarter!=null && WrapperManager.IsControlledByNativeWrapper())
			return true;
		else
			return false;
	}

	public virtual NodeStarter GetNodeStarter(){
		return nodeStarter;
	}

	/**
	 * Create a Node from a Config object.
	 * @param config The Config object for this node.
	 * @param r The random number generator for this node. Passed in because we may want
	 * to use a non-secure RNG for e.g. one-JVM live-code simulations. Should be a Yarrow in
	 * a production node. Yarrow will be used if that parameter is null
	 * @param weakRandom The fast random number generator the node will use. If null a MT
	 * instance will be used, seeded from the secure PRNG.
	 * @param lc logging config Handler
	 * @param ns NodeStarter
	 * @param executor Executor
	 * @throws NodeInitException If the node initialization fails.
	 */
	 internal Node(PersistentConfig config, RandomSource r, RandomSource weakRandom, LoggingConfigHandler lc, NodeStarter ns, IExecutor executor) { this.isStopping = false; this.isPRNGReady = false; this.masterPasswordUserAlert = new UserAlert_Anon1(this); this.diffNoderefListener = Anon.Of(new Anon_NodeToNodeMessageListener(), __a => { __a.handleMessage_ = (data, fromDarknet, src, type) => {
			Logger.Normal(__a, "Received differential node reference node to node message from "+src.GetPeer());
			SimpleFieldSet fs = null;
			try {
				fs = new SimpleFieldSet(Encoding.UTF8.GetString(data), false, true, false);
			} catch (IOException e) {
				Logger.Error(__a, "IOException while parsing node to node message data", e);
				return;
			}
			if(fs.JGet("n2nType") != null) {
				fs.RemoveValue("n2nType");
			}
			try {
				src.ProcessDiffNoderef(fs);
			} catch (FSParseException e) {
				Logger.Error(__a, "FSParseException while parsing node to node message data", e);
				return;
			}
		}; }); this.fproxyN2NMListener = Anon.Of(new Anon_NodeToNodeMessageListener(), __a => { __a.handleMessage_ = (data, fromDarknet, src, type) => {
			if(!fromDarknet) {
				Logger.Error(__a, "Got N2NTM from non-darknet node ?!?!?!: from "+src);
				return;
			}
			DarknetPeerNode darkSource = (DarknetPeerNode) src;
			Logger.Normal(__a, "Received N2NTM from '"+darkSource.GetPeer()+"'");
			SimpleFieldSet fs = null;
			try {
				fs = new SimpleFieldSet(Encoding.UTF8.GetString(data), false, true, false);
			} catch (IOException e) {
				Logger.Error(__a, "IOException while parsing node to node message data", e);
				return;
			}
			fs.PutOverwrite("n2nType", JavaString.ValueOf(type));
			fs.PutOverwrite("receivedTime", JavaString.ValueOf(Java.CurrentTimeMillis()));
			fs.PutOverwrite("receivedAs", "nodeToNodeMessage");
			int fileNumber = darkSource.WriteNewExtraPeerDataFile( fs, EXTRA_PEER_DATA_TYPE_N2NTM);
			if( fileNumber == -1 ) {
				Logger.Error( __a, "Failed to write N2NTM to extra peer data file for peer "+darkSource.GetPeer());
			}
			// Keep track of the fileNumber so we can potentially delete the extra peer data file later, the file is authoritative
			try {
				HandleNodeToNodeTextMessageSimpleFieldSet(fs, darkSource, fileNumber);
			} catch (FSParseException e) {
				// Shouldn't happen
				throw new Exception(e.Message, e);
			}
		}; }); this.visibilityAlert = new SimpleUserAlert_Anon1(this);
		this.shutdownHook = SemiOrderedShutdownHook.Get();
		// Easy stuff
		string tmp = "Initializing Node using Freenet Build #"+Version.BuildNumber()+" r"+Version.CvsRevision()+" and freenet-ext Build #"+NodeStarter.extBuildNumber+" r"+NodeStarter.extRevisionNumber+" with "+JavaSystem.GetProperty("java.vendor")+" JVM version "+JavaSystem.GetProperty("java.version")+" running on "+JavaSystem.GetProperty("os.arch")+' '+JavaSystem.GetProperty("os.name")+' '+JavaSystem.GetProperty("os.version");
		Logger.Normal(this, tmp);
		Console.WriteLine(tmp);
		collector = new IOStatisticCollector();
		this.executor = executor;
		nodeStarter=ns;
		if(logConfigHandler != lc)
			logConfigHandler=lc;
		getPubKey = new NodeGetPubkey(this);
		startupTime = Java.CurrentTimeMillis();
		SimpleFieldSet oldConfig = config.GetSimpleFieldSet();
		// Setup node-specific configuration
		SubConfig nodeConfig = config.CreateSubConfig("node");
		SubConfig installConfig = config.CreateSubConfig("node.install");

		int sortOrder = 0;

		// Directory for node-related files other than store
		this.userDir = SetupProgramDir(installConfig, "userDir", ".",
		  "Node.userDir", "Node.userDirLong", nodeConfig);
		this.cfgDir = SetupProgramDir(installConfig, "cfgDir", GetUserDir().ToString(),
		  "Node.cfgDir", "Node.cfgDirLong", nodeConfig);
		this.nodeDir = SetupProgramDir(installConfig, "nodeDir", GetUserDir().ToString(),
		  "Node.nodeDir", "Node.nodeDirLong", nodeConfig);
		this.runDir = SetupProgramDir(installConfig, "runDir", GetUserDir().ToString(),
		  "Node.runDir", "Node.runDirLong", nodeConfig);
		this.pluginDir = SetupProgramDir(installConfig, "pluginDir",  UserDir().File("plugins").ToString(),
		  "Node.pluginDir", "Node.pluginDirLong", nodeConfig);

		// l10n stuffs
		nodeConfig.Register("l10n", System.Globalization.CultureInfo.CurrentCulture.TwoLetterISOLanguageName.JToLowerCase(), sortOrder++, false, true,
				"Node.l10nLanguage",
				"Node.l10nLanguageLong",
				new L10nCallback());

		try {
			new NodeL10n(BaseL10n.LANGUAGE.MapToLanguage(nodeConfig.GetString("l10n")), GetCfgDir());
		} catch (MissingResourceException e) {
			try {
				new NodeL10n(BaseL10n.LANGUAGE.MapToLanguage(nodeConfig.GetOption("l10n").GetDefault()), GetCfgDir());
			} catch (MissingResourceException e1) {
				new NodeL10n(BaseL10n.LANGUAGE.MapToLanguage(BaseL10n.LANGUAGE.GetDefault().shortCode), GetCfgDir());
			}
		}

		// FProxy config needs to be here too
		SubConfig fproxyConfig = config.CreateSubConfig("fproxy");
		try {
			toadlets = new SimpleToadletServer(fproxyConfig, new ArrayBucketFactory(), executor, this);
			fproxyConfig.FinishedInitialization();
			toadlets.Start();
		} catch (IOException e4) {
			Logger.Error(this, "Could not start web interface: "+e4, e4);
			Console.Error.WriteLine("Could not start web interface: "+e4);
			e4.PrintStackTrace();
			throw new NodeInitException(NodeInitException.EXIT_COULD_NOT_START_FPROXY, "Could not start FProxy: "+e4);
		} catch (InvalidConfigValueException e4) {
			Console.Error.WriteLine("Invalid config value, cannot start web interface: "+e4);
			e4.PrintStackTrace();
			throw new NodeInitException(NodeInitException.EXIT_COULD_NOT_START_FPROXY, "Could not start FProxy: "+e4);
		}
		
		NativeThread entropyGatheringThread = new NativeThread(new Runnable_Anon1(this), "Entropy Gathering Thread", NativeThread.MIN_PRIORITY, true);

		// Setup RNG if needed : DO NOT USE IT BEFORE THAT POINT!
		if (r == null) {
			// Preload required freenet.crypt.Util and freenet.crypt.Rijndael classes (selftest can delay Yarrow startup and trigger false lack-of-enthropy message)
			_ = Freenet.Crypt.Util.mdProviders.Count;
			Freenet.Crypt.Ciphers.Rijndael.GetProviderName();

			FileInfo seed = userDir.File("prng.seed");
			FileUtil.SetOwnerRW(seed);
			entropyGatheringThread.Start();
			// Can block.
			this.random = new Yarrow(seed);
			// http://bugs.sun.com/view_bug.do;jsessionid=ff625daf459fdffffffffcd54f1c775299e0?bug_id=4705093
			// This might block on /dev/random while doing new SecureRandom(). Once it's created, it won't block.
			ECDH.BlockingInit();
		} else {
			this.random = r;
			// if it's not null it's because we are running in the simulator
		}
		// This can block too.
		this.secureRandom = NodeStarter.GetGlobalSecureRandom();
		isPRNGReady = true;
		toadlets.GetStartupToadlet().SetIsPRNGReady();
		fastWeakRandom = weakRandom != null ? weakRandom : CreateRandom();

		nodeNameUserAlert = new MeaningfulNodeNameUserAlert(this);
		this.config = config;
		lm = new LocationManager(random, this);

		try {
			localhostAddress = InetAddress.GetByName("127.0.0.1");
		} catch (UnknownHostException e3) {
			// Does not do a reverse lookup, so this is impossible
			throw new Exception(e3.Message, e3);
		}
		fLocalhostAddress = new FreenetInetAddress(localhostAddress);

		this.securityLevels = new SecurityLevels(this, config);

		// Location of master key
		nodeConfig.Register("masterKeyFile", "master.keys", sortOrder++, true, true, "Node.masterKeyFile", "Node.masterKeyFileLong",
			new StringCallback_Anon1(this));
		string value = nodeConfig.GetString("masterKeyFile");
		FileInfo f;
		if (value.JEqualsIgnoreCase("none")) {
			f = null;
		} else {
			f = new FileInfo(value);

			if(f.JExists() && !(f.CanWrite() && f.CanRead()))
				throw new NodeInitException(NodeInitException.EXIT_CANT_WRITE_MASTER_KEYS, "Cannot read from and write to master keys file "+f);
		}
		masterKeysFile = f;
		FileUtil.SetOwnerRW(masterKeysFile);
		
		nodeConfig.Register("showFriendsVisibilityAlert", false, sortOrder++, true, false, "Node.showFriendsVisibilityAlert", "Node.showFriendsVisibilityAlert", new BooleanCallback_Anon1(this));
		
		showFriendsVisibilityAlert = nodeConfig.GetBoolean("showFriendsVisibilityAlert");

        byte[] clientCacheKey = null;
        
        MasterSecret persistentSecret = null;
        for(int i=0;i<2; i++) {

            try {
                if(securityLevels.physicalThreatLevel == PHYSICAL_THREAT_LEVEL.MAXIMUM) {
                    keys = MasterKeys.CreateRandom(secureRandom);
                } else {
                    keys = MasterKeys.JRead(masterKeysFile, secureRandom, "");
                }
                clientCacheKey = keys.clientCacheMasterKey;
                persistentSecret = keys.GetPersistentMasterSecret();
                databaseKey = keys.CreateDatabaseKey();
                if(securityLevels.GetPhysicalThreatLevel() == PHYSICAL_THREAT_LEVEL.HIGH) {
                    Console.Error.WriteLine("Physical threat level is set to HIGH but no password, resetting to NORMAL - probably timing glitch");
                    securityLevels.ResetPhysicalThreatLevel(PHYSICAL_THREAT_LEVEL.NORMAL);
                }
                break;
            } catch (MasterKeysWrongPasswordException e) {
                break;
            } catch (MasterKeysFileSizeException e) {
                Console.Error.WriteLine("Impossible: master keys file "+masterKeysFile+" too " + e.SizeToString() + "! Deleting to enable startup, but you will lose your client cache.");
                masterKeysFile.JDelete();
            } catch (IOException e) {
                break;
            }
        }

		// Boot ID
		bootID = random.NextLong();
		// Fixed length file containing boot ID. Accessed with random access file. So hopefully it will always be
		// written. Note that we set lastBootID to -1 if we can't _write_ our ID as well as if we can't read it,
		// because if we can't write it then we probably couldn't write it on the last bootup either.
		FileInfo bootIDFile = runDir.File("bootID");
		int BOOT_FILE_LENGTH = 64 / 4; // A long in padded hex bytes
		long oldBootID = -1;
		RandomAccessFile raf = null;
		try {
			raf = new RandomAccessFile(bootIDFile, "rw");
			if(raf.Length < BOOT_FILE_LENGTH) {
				oldBootID = -1;
			} else {
				byte[] buf = new byte[BOOT_FILE_LENGTH];
				raf.ReadFully(buf);
				string s = Encoding.Latin1.GetString(buf);
				try {
					oldBootID = Fields.BytesToLong(HexUtil.HexToBytes(s));
				} catch (FormatException e) {
					oldBootID = -1;
				}
				raf.Seek(0);
			}
			string s_1 = HexUtil.BytesToHex(Fields.LongToBytes(bootID));
			byte[] buf_1 = Encoding.Latin1.GetBytes(s_1);
			if(buf_1.Length != BOOT_FILE_LENGTH)
				Console.Error.WriteLine("Not 16 bytes for boot ID "+bootID+" - WTF??");
			raf.Write(buf_1);
		} catch (IOException e) {
			oldBootID = -1;
			// If we have an error in reading, *or in writing*, we don't reliably know the last boot ID.
		} finally {
			Closer.Close(raf);
		}
		lastBootID = oldBootID;

		nodeConfig.Register("disableProbabilisticHTLs", false, sortOrder++, true, false, "Node.disablePHTLS", "Node.disablePHTLSLong",
				new BooleanCallback_Anon2(this));

		disableProbabilisticHTLs = nodeConfig.GetBoolean("disableProbabilisticHTLs");

		nodeConfig.Register("maxHTL", DEFAULT_MAX_HTL, sortOrder++, true, false, "Node.maxHTL", "Node.maxHTLLong", new ShortCallback_Anon1(this), false);

		maxHTL = nodeConfig.GetShort("maxHTL");

		 
		 nodeConfig.Register("trafficClass", TrafficClass.GetDefault().Name(), sortOrder++, true, false,
				     "Node.trafficClass", "Node.trafficClassLong",
				     new TrafficClassCallback(this));
		 string trafficClassValue = nodeConfig.GetString("trafficClass");
		 try {
			 trafficClass = TrafficClass.FromNameOrValue(trafficClassValue);
		 } catch (ArgumentException e) {
			 Logger.Error(this, "Invalid trafficClass:"+trafficClassValue+" resetting the value to default.", e);
			 trafficClass = TrafficClass.GetDefault();
		 }

		// FIXME maybe these should persist? They need to be private.
		decrementAtMax = random.NextDouble() <= DECREMENT_AT_MAX_PROB;
		decrementAtMin = random.NextDouble() <= DECREMENT_AT_MIN_PROB;

		// Determine where to bind to

		usm = new MessageCore(executor);

		// FIXME maybe these configs should actually be under a node.ip subconfig?
		ipDetector = new NodeIPDetector(this);
		sortOrder = ipDetector.RegisterConfigs(nodeConfig, sortOrder);

		// ARKs enabled?

		nodeConfig.Register("enableARKs", true, sortOrder++, true, false, "Node.enableARKs", "Node.enableARKsLong", new BooleanCallback_Anon3(this));
		enableARKs = nodeConfig.GetBoolean("enableARKs");

		nodeConfig.Register("enablePerNodeFailureTables", true, sortOrder++, true, false, "Node.enablePerNodeFailureTables", "Node.enablePerNodeFailureTablesLong", new BooleanCallback_Anon4(this));
		enablePerNodeFailureTables = nodeConfig.GetBoolean("enablePerNodeFailureTables");

		nodeConfig.Register("enableULPRDataPropagation", true, sortOrder++, true, false, "Node.enableULPRDataPropagation", "Node.enableULPRDataPropagationLong", new BooleanCallback_Anon5(this));
		enableULPRDataPropagation = nodeConfig.GetBoolean("enableULPRDataPropagation");

		nodeConfig.Register("enableSwapping", true, sortOrder++, true, false, "Node.enableSwapping", "Node.enableSwappingLong", new BooleanCallback_Anon6(this));
		enableSwapping = nodeConfig.GetBoolean("enableSwapping");

		/*
		 * Publish our peers' locations is enabled, even in MAXIMUM network security and/or HIGH friends security,
		 * because a node which doesn't publish its peers' locations will get dramatically less traffic.
		 *
		 * Publishing our peers' locations does make us slightly more vulnerable to some attacks, but I don't think
		 * it's a big difference: swapping reveals the same information, it just doesn't update as quickly. This
		 * may help slightly, but probably not dramatically against a clever attacker.
		 *
		 * FIXME review this decision.
		 */
		nodeConfig.Register("publishOurPeersLocation", true, sortOrder++, true, false, "Node.publishOurPeersLocation", "Node.publishOurPeersLocationLong", new BooleanCallback_Anon7(this));
		publishOurPeersLocation = nodeConfig.GetBoolean("publishOurPeersLocation");

		nodeConfig.Register("routeAccordingToOurPeersLocation", true, sortOrder++, true, false, "Node.routeAccordingToOurPeersLocation", "Node.routeAccordingToOurPeersLocation", new BooleanCallback_Anon8(this));
		routeAccordingToOurPeersLocation = nodeConfig.GetBoolean("routeAccordingToOurPeersLocation");

		nodeConfig.Register("enableSwapQueueing", true, sortOrder++, true, false, "Node.enableSwapQueueing", "Node.enableSwapQueueingLong", new BooleanCallback_Anon9(this));
		enableSwapQueueing = nodeConfig.GetBoolean("enableSwapQueueing");

		nodeConfig.Register("enablePacketCoalescing", true, sortOrder++, true, false, "Node.enablePacketCoalescing", "Node.enablePacketCoalescingLong", new BooleanCallback_Anon10(this));
		enablePacketCoalescing = nodeConfig.GetBoolean("enablePacketCoalescing");

		// Determine the port number
		// @see #191
		if(oldConfig != null && "-1".JEquals(oldConfig.JGet("node.listenPort")))
			throw new NodeInitException(NodeInitException.EXIT_COULD_NOT_BIND_USM, "Your freenet.ini file is corrupted! 'listenPort=-1'");
		NodeCryptoConfig darknetConfig = new NodeCryptoConfig(nodeConfig, sortOrder++, false, securityLevels);
		sortOrder += NodeCryptoConfig.OPTION_COUNT;

		darknetCrypto = new NodeCrypto(this, false, darknetConfig, startupTime, enableARKs);

		// Must be created after darknetCrypto
		dnsr = new DNSRequester(this);
		ps = new PacketSender(this);
		ticker = new PrioritizedTicker(executor, GetDarknetPortNumber());
		if(executor is PooledExecutor)
			((PooledExecutor)executor).SetTicker(ticker);

		Logger.Normal(typeof(Node), "Creating node...");

		shutdownHook.AddEarlyJob(new Thread_Anon1(this));

		shutdownHook.AddEarlyJob(new Thread_Anon2(this));

		// Bandwidth limit

		nodeConfig.Register("outputBandwidthLimit", "15K", sortOrder++, false, true, "Node.outBWLimit", "Node.outBWLimitLong", new IntCallback_Anon1(this));

		int obwLimit = nodeConfig.GetInt("outputBandwidthLimit");
		if (obwLimit < minimumBandwidth) {
			obwLimit = minimumBandwidth; // upgrade slow nodes automatically
			Logger.Normal(typeof(Node), "Output bandwidth was lower than minimum bandwidth. Increased to minimum bandwidth.");
		}

		outputBandwidthLimit = obwLimit;
		try {
			BandwidthManager.CheckOutputBandwidthLimit(outputBandwidthLimit);
		} catch (InvalidConfigValueException e) {
			throw new NodeInitException(NodeInitException.EXIT_BAD_BWLIMIT, e.Message);
		}

		// Bucket size of 0.5 seconds' worth of bytes.
		// Add them at a rate determined by the obwLimit.
		// Maximum forced bytes 80%, in other words, 20% of the bandwidth is reserved for
		// block transfers, so we will use that 20% for block transfers even if more than 80% of the limit is used for non-limited data (resends etc).
		int bucketSize = obwLimit/2;
		// Must have at least space for ONE PACKET.
		// FIXME: make compatible with alternate transports.
		bucketSize = Math.Max(bucketSize, 2048);
		try {
		outputThrottle = new TokenBucket(bucketSize, TimeUnit.SECONDS.ToNanos(1) / obwLimit, obwLimit/2);
		} catch (ArgumentException e) {
			throw new NodeInitException(NodeInitException.EXIT_BAD_BWLIMIT, e.Message);
		}

		nodeConfig.Register("inputBandwidthLimit", "-1", sortOrder++, false, true, "Node.inBWLimit", "Node.inBWLimitLong",	new IntCallback_Anon2(this));

		int ibwLimit = nodeConfig.GetInt("inputBandwidthLimit");
		if(ibwLimit == -1) {
			inputLimitDefault = true;
			ibwLimit = obwLimit * 4;
		}
		else if (ibwLimit < minimumBandwidth) {
			ibwLimit = minimumBandwidth; // upgrade slow nodes automatically
			Logger.Normal(typeof(Node), "Input bandwidth was lower than minimum bandwidth. Increased to minimum bandwidth.");
		}
		inputBandwidthLimit = ibwLimit;
		try {
			BandwidthManager.CheckInputBandwidthLimit(inputBandwidthLimit);
		} catch (InvalidConfigValueException e) {
			throw new NodeInitException(NodeInitException.EXIT_BAD_BWLIMIT, e.Message);
		}

		nodeConfig.Register("amountOfDataToCheckCompressionRatio", "8MiB", sortOrder++,
				true, true, "Node.amountOfDataToCheckCompressionRatio",
				"Node.amountOfDataToCheckCompressionRatioLong", new LongCallback_Anon1(this), true);

		amountOfDataToCheckCompressionRatio = nodeConfig.GetLong("amountOfDataToCheckCompressionRatio");

		nodeConfig.Register("minimumCompressionPercentage", "10", sortOrder++,
				true, true, "Node.minimumCompressionPercentage",
				"Node.minimumCompressionPercentageLong", new IntCallback_Anon3(this), Dimension.NOT);

		minimumCompressionPercentage = nodeConfig.GetInt("minimumCompressionPercentage");

		// max time for single compressor makes the insert compression CPU dependent, so it should not have been used.
		nodeConfig.RegisterIgnoredOption("maxTimeForSingleCompressor");


		nodeConfig.Register("connectionSpeedDetection", true, sortOrder++,
			true, true, "Node.connectionSpeedDetection",
			"Node.connectionSpeedDetectionLong", new BooleanCallback_Anon11(this));

		connectionSpeedDetection = nodeConfig.GetBoolean("connectionSpeedDetection");

		nodeConfig.Register("throttleLocalTraffic", false, sortOrder++, true, false, "Node.throttleLocalTraffic", "Node.throttleLocalTrafficLong", new BooleanCallback_Anon12(this));

		throttleLocalData = nodeConfig.GetBoolean("throttleLocalTraffic");

		string s_2 = "Testnet mode DISABLED. You may have some level of anonymity. :)\n"+
		"Note that this version of Freenet is still a very early alpha, and may well have numerous bugs and design flaws.\n"+
		"In particular: YOU ARE WIDE OPEN TO YOUR IMMEDIATE PEERS! They can eavesdrop on your requests with relatively little difficulty at present (correlation attacks etc).";
		Logger.Normal(this, s_2);
		Console.Error.WriteLine(s_2);

		FileInfo nodeFile = nodeDir.File("node-"+GetDarknetPortNumber());
		FileInfo nodeFileBackup = nodeDir.File("node-"+GetDarknetPortNumber()+".bak");
		// After we have set up testnet and IP address, load the node file
		try {
			// FIXME should take file directly?
			ReadNodeFile(nodeFile.GetPath());
		} catch (IOException e) {
			try {
				Console.Error.WriteLine("Trying to read node file backup ...");
				ReadNodeFile(nodeFileBackup.GetPath());
			} catch (IOException e1) {
				if(nodeFile.JExists() || nodeFileBackup.JExists()) {
					Console.Error.WriteLine("No node file or cannot read, (re)initialising crypto etc");
					Console.Error.WriteLine(e1.ToString());
					e1.PrintStackTrace();
					Console.Error.WriteLine("After:");
					Console.Error.WriteLine(e.ToString());
					e.PrintStackTrace();
				} else {
					Console.Error.WriteLine("Creating new cryptographic keys...");
				}
				InitNodeFileSettings();
			}
		}

		// Then read the peers
		peers = new PeerManager(this, shutdownHook);
		
		tracker = new RequestTracker(peers, ticker);

		usm.SetDispatcher(dispatcher=new NodeDispatcher(this));

		uptime = new UptimeEstimator(runDir, ticker, darknetCrypto.GetIdentityHash());

		// ULPRs

		failureTable = new FailureTable(this);

		nodeStats = new NodeStats(this, sortOrder, config.CreateSubConfig("node.load"), obwLimit, ibwLimit, lastVersion);

		// clientCore needs new load management and other settings from stats.
		clientCore = new NodeClientCore(this, config, nodeConfig, installConfig, GetDarknetPortNumber(), sortOrder, oldConfig, fproxyConfig, toadlets, databaseKey, persistentSecret);
		toadlets.SetCore(clientCore);

		if (JVMVersion.IsEOL()) {
			clientCore.GetAlerts().Register(new JVMVersionAlert());
		}

		if(showFriendsVisibilityAlert)
			RegisterFriendsVisibilityAlert();
		
		// Node updater support

		Console.WriteLine("Initializing Node Updater");
		try {
			nodeUpdater = NodeUpdateManager.MaybeCreate(this, config);
		} catch (InvalidConfigValueException e) {
			e.PrintStackTrace();
			throw new NodeInitException(NodeInitException.EXIT_COULD_NOT_START_UPDATER, "Could not create Updater: "+e);
		}

		// Opennet

		SubConfig opennetConfig = config.CreateSubConfig("node.opennet");
		opennetConfig.Register("connectToSeednodes", true, 0, true, false, "Node.withAnnouncement", "Node.withAnnouncementLong", new BooleanCallback_Anon13(this));
		isAllowedToConnectToSeednodes = opennetConfig.GetBoolean("connectToSeednodes");

		// Can be enabled on the fly
		opennetConfig.Register("enabled", false, 0, true, true, "Node.opennetEnabled", "Node.opennetEnabledLong", new BooleanCallback_Anon14(this));
		bool opennetEnabled = opennetConfig.GetBoolean("enabled");

		opennetConfig.Register("maxOpennetPeers", OpennetManager.MAX_PEERS_FOR_SCALING, 1, true, false, "Node.maxOpennetPeers",
				"Node.maxOpennetPeersLong", new IntCallback_Anon4(this)
		, false);

		maxOpennetPeers = opennetConfig.GetInt("maxOpennetPeers");
		if(maxOpennetPeers > OpennetManager.MAX_PEERS_FOR_SCALING) {
			Logger.Error(this, "maxOpennetPeers may not be over "+OpennetManager.MAX_PEERS_FOR_SCALING);
			maxOpennetPeers = OpennetManager.MAX_PEERS_FOR_SCALING;
		}

		opennetCryptoConfig = new NodeCryptoConfig(opennetConfig, 2 /* 0 = enabled */, true, securityLevels);

		if(opennetEnabled) {
			opennet = new OpennetManager(this, opennetCryptoConfig, Java.CurrentTimeMillis(), isAllowedToConnectToSeednodes);
			// Will be started later
		} else {
			opennet = null;
		}

		securityLevels.AddNetworkThreatLevelListener(new SecurityLevelListener_Anon1(this));

		opennetConfig.Register("acceptSeedConnections", false, 2, true, true, "Node.acceptSeedConnectionsShort", "Node.acceptSeedConnections", new BooleanCallback_Anon15(this));

		acceptSeedConnections = opennetConfig.GetBoolean("acceptSeedConnections");

		if(acceptSeedConnections && opennet != null)
			opennet.GetCrypto().GetSocket().GetAddressTracker().SetHugeTracker();

		opennetConfig.FinishedInitialization();

		nodeConfig.Register("passOpennetPeersThroughDarknet", true, sortOrder++, true, false, "Node.passOpennetPeersThroughDarknet", "Node.passOpennetPeersThroughDarknetLong",
				new BooleanCallback_Anon16(this));

		passOpennetRefsThroughDarknet = nodeConfig.GetBoolean("passOpennetPeersThroughDarknet");

		this.extraPeerDataDir = userDir.File("extra-peer-data-"+GetDarknetPortNumber());
		if (!((extraPeerDataDir.JExists() && extraPeerDataDir.IsDirectory()) || (extraPeerDataDir.Mkdir()))) {
			string msg = "Could not find or create extra peer data directory";
			throw new NodeInitException(NodeInitException.EXIT_BAD_DIR, msg);
		}

		// Name
		nodeConfig.Register("name", myName, sortOrder++, false, true, "Node.nodeName", "Node.nodeNameLong",
						new NodeNameCallback(this));
		myName = nodeConfig.GetString("name");

		// Datastore
		nodeConfig.Register("storeForceBigShrinks", false, sortOrder++, true, false, "Node.forceBigShrink", "Node.forceBigShrinkLong",
				new BooleanCallback_Anon17(this));

		// Datastore

		nodeConfig.Register("storeType", "ram", sortOrder++, true, true, "Node.storeType", "Node.storeTypeLong", new StoreTypeCallback(this));

		storeType = nodeConfig.GetString("storeType");

		/*
		 * Very small initial store size, since the node will preallocate it when starting up for the first time,
		 * BLOCKING STARTUP, and since everyone goes through the wizard anyway...
		 */
		nodeConfig.Register("storeSize", DEFAULT_STORE_SIZE, sortOrder++, false, true, "Node.storeSize", "Node.storeSizeLong",
				new LongCallback_Anon2(this), true);

		maxTotalDatastoreSize = nodeConfig.GetLong("storeSize");

		if(maxTotalDatastoreSize < MIN_STORE_SIZE && !storeType.JEquals("ram")) { // totally arbitrary minimum!
			throw new NodeInitException(NodeInitException.EXIT_INVALID_STORE_SIZE, "Store size too small");
		}

		maxTotalKeys = maxTotalDatastoreSize / sizePerKey;
		
		nodeConfig.Register("storeUseSlotFilters", true, sortOrder++, true, false, "Node.storeUseSlotFilters", "Node.storeUseSlotFiltersLong", new BooleanCallback_Anon18(this));
		
		storeUseSlotFilters = nodeConfig.GetBoolean("storeUseSlotFilters");
		
		nodeConfig.Register("storeSaltHashSlotFilterPersistenceTime", ResizablePersistentIntBuffer.DEFAULT_PERSISTENCE_TIME, sortOrder++, true, false, 
				"Node.storeSaltHashSlotFilterPersistenceTime", "Node.storeSaltHashSlotFilterPersistenceTimeLong", new IntCallback_Anon5(this), false);
		storeSaltHashSlotFilterPersistenceTime = nodeConfig.GetInt("storeSaltHashSlotFilterPersistenceTime");

		nodeConfig.Register("storeSaltHashResizeOnStart", false, sortOrder++, true, false,
				"Node.storeSaltHashResizeOnStart", "Node.storeSaltHashResizeOnStartLong", new BooleanCallback_Anon19(this));
		storeSaltHashResizeOnStart = nodeConfig.GetBoolean("storeSaltHashResizeOnStart");

		this.storeDir = SetupProgramDir(installConfig, "storeDir", UserDir().File("datastore").GetPath(), "Node.storeDirectory", "Node.storeDirectoryLong", nodeConfig);
		installConfig.FinishedInitialization();

		string suffix = GetStoreSuffix();

		maxStoreKeys = maxTotalKeys / 2;
		maxCacheKeys = maxTotalKeys - maxStoreKeys;

		/*
		 * On Windows, setting the file length normally involves writing lots of zeros.
		 * So it's an uninterruptible system call that takes a loooong time. On OS/X,
		 * presumably the same is true. If the RNG is fast enough, this means that
		 * setting the length and writing random data take exactly the same amount
		 * of time. On most versions of Unix, holes can be created. However on all
		 * systems, predictable disk usage is a good thing. So lets turn it on by
		 * default for now, on all systems. The datastore can be read but mostly not
		 * written while the random data is being written.
		 */
		nodeConfig.Register("storePreallocate", true, sortOrder++, true, true, "Node.storePreallocate", "Node.storePreallocateLong",
				new BooleanCallback_Anon20(this)
		);
		storePreallocate = nodeConfig.GetBoolean("storePreallocate");

		if(JavaFile.separatorChar == '/' && !JavaSystem.GetProperty("os.name").JToLowerCase().JContains("mac os")) {
			securityLevels.AddPhysicalThreatLevelListener(new SecurityLevelListener_Anon2(this, nodeConfig));
		}

		securityLevels.AddPhysicalThreatLevelListener(new SecurityLevelListener_Anon3(this));

		if(securityLevels.physicalThreatLevel == PHYSICAL_THREAT_LEVEL.MAXIMUM) {
			try {
				KillMasterKeysFile();
			} catch (IOException e) {
				string msg = "Unable to securely delete old master.keys file when switching to MAXIMUM seclevel!!";
				Console.Error.WriteLine(msg);
				throw new NodeInitException(NodeInitException.EXIT_CANT_WRITE_MASTER_KEYS, msg);
			}
		}
		
		long defaultCacheSize;
		long memoryLimit = NodeStarter.GetMemoryLimitBytes();
		// This is tricky because systems with low memory probably also have slow disks, but using 
		// up too much memory can be catastrophic...
		// Total alchemy, FIXME!
		if(memoryLimit == long.MaxValue || memoryLimit < 0)
			defaultCacheSize = 1024*1024;
		else if(memoryLimit <= 128*1024*1024)
			defaultCacheSize = 0; // Turn off completely for very small memory.
		else {
			// 9 stores, total should be 5% of memory, up to maximum of 1MB per store at 308MB+
			defaultCacheSize = Math.Min(1024*1024, (memoryLimit - 128*1024*1024) / (20*9));
		}
		
		nodeConfig.Register("cachingFreenetStoreMaxSize", defaultCacheSize, sortOrder++, true, false, "Node.cachingFreenetStoreMaxSize", "Node.cachingFreenetStoreMaxSizeLong",
			new LongCallback_Anon3(this), true);
		
		cachingFreenetStoreMaxSize = nodeConfig.GetLong("cachingFreenetStoreMaxSize");
		if(cachingFreenetStoreMaxSize < 0)
			throw new NodeInitException(NodeInitException.EXIT_BAD_CONFIG, L10n("invalidMemoryCacheSize"));
		
		nodeConfig.Register("cachingFreenetStorePeriod", "300k", sortOrder++, true, false, "Node.cachingFreenetStorePeriod", "Node.cachingFreenetStorePeriod",
			new LongCallback_Anon4(this), true);
		
		cachingFreenetStorePeriod = nodeConfig.GetLong("cachingFreenetStorePeriod");
		
		if(cachingFreenetStoreMaxSize > 0 && cachingFreenetStorePeriod > 0) {
			cachingFreenetStoreTracker = new CachingFreenetStoreTracker(cachingFreenetStoreMaxSize, cachingFreenetStorePeriod, ticker);
		}

		bool shouldWriteConfig = false;

		if(storeType.JEquals("bdb-index")) {
			Console.Error.WriteLine("Old format Berkeley DB datastore detected.");
			Console.Error.WriteLine("This datastore format is no longer supported.");
			Console.Error.WriteLine("The old datastore will be securely deleted.");
			storeType = "salt-hash";
			shouldWriteConfig = true;
			DeleteOldBDBIndexStoreFiles();
		}
		if (storeType.JEquals("salt-hash")) {
			InitRAMFS();
			InitSaltHashFS(suffix, false, null);
		} else {
			InitRAMFS();
		}

		if(databaseAwaitingPassword) CreatePasswordUserAlert();

		// Client cache

		// Default is 10MB, in memory only. The wizard will change this.

		nodeConfig.Register("clientCacheType", "ram", sortOrder++, true, true, "Node.clientCacheType", "Node.clientCacheTypeLong", new ClientCacheTypeCallback(this));

		clientCacheType = nodeConfig.GetString("clientCacheType");

		nodeConfig.Register("clientCacheSize", DEFAULT_CLIENT_CACHE_SIZE, sortOrder++, false, true, "Node.clientCacheSize", "Node.clientCacheSizeLong",
				new LongCallback_Anon5(this), true);

		maxTotalClientCacheSize = nodeConfig.GetLong("clientCacheSize");

		if(maxTotalClientCacheSize < MIN_CLIENT_CACHE_SIZE) {
			throw new NodeInitException(NodeInitException.EXIT_INVALID_STORE_SIZE, "Client cache size too small");
		}

		maxClientCacheKeys = maxTotalClientCacheSize / sizePerKey;

		bool startedClientCache = false;

		if (clientCacheType.JEquals("salt-hash")) {
		    if(clientCacheKey == null) {
		        Console.Error.WriteLine("Cannot open client-cache, it is passworded");
		        SetClientCacheAwaitingPassword();
		    } else {
		        InitSaltHashClientCacheFS(suffix, false, clientCacheKey);
		        startedClientCache = true;
		    }
		} else if(clientCacheType.JEquals("none")) {
			InitNoClientCacheFS();
			startedClientCache = true;
		} else { // ram
			InitRAMClientCacheFS();
			startedClientCache = true;
		}
		if(!startedClientCache)
			InitRAMClientCacheFS();
		
		if(!clientCore.LoadedDatabase() && databaseKey != null)  {
			try {
				LateSetupDatabase(databaseKey);
			} catch (MasterKeysWrongPasswordException e2) {
				Console.Error.WriteLine("Impossible: "+e2);
				e2.PrintStackTrace();
			} catch (MasterKeysFileSizeException e2) {
				Console.Error.WriteLine("Impossible: "+e2);
				e2.PrintStackTrace();
			} catch (IOException e2) {
				Console.Error.WriteLine("Unable to load database: "+e2);
				e2.PrintStackTrace();
			}
		}

		nodeConfig.Register("useSlashdotCache", true, sortOrder++, true, false, "Node.useSlashdotCache", "Node.useSlashdotCacheLong", new BooleanCallback_Anon21(this));
		useSlashdotCache = nodeConfig.GetBoolean("useSlashdotCache");

		nodeConfig.Register("writeLocalToDatastore", false, sortOrder++, true, false, "Node.writeLocalToDatastore", "Node.writeLocalToDatastoreLong", new BooleanCallback_Anon22(this));

		writeLocalToDatastore = nodeConfig.GetBoolean("writeLocalToDatastore");

		// This is dangerous on opennet, but was enabled by default before if both security levels
		// were LOW. Upgrade to safe value; this setting only makes sense on small darknets.
		if (opennetEnabled) {
			writeLocalToDatastore = false;
		}

		nodeConfig.Register("slashdotCacheLifetime", ((long)(30) * 60000), sortOrder++, true, false, "Node.slashdotCacheLifetime", "Node.slashdotCacheLifetimeLong", new LongCallback_Anon6(this), false);

		long slashdotCacheLifetime = nodeConfig.GetLong("slashdotCacheLifetime");

		nodeConfig.Register("slashdotCacheSize", DEFAULT_SLASHDOT_CACHE_SIZE, sortOrder++, false, true, "Node.slashdotCacheSize", "Node.slashdotCacheSizeLong",
				new LongCallback_Anon7(this), true);

		maxSlashdotCacheSize = nodeConfig.GetLong("slashdotCacheSize");

		if(maxSlashdotCacheSize < MIN_SLASHDOT_CACHE_SIZE) {
			throw new NodeInitException(NodeInitException.EXIT_INVALID_STORE_SIZE, "Slashdot cache size too small");
		}

		maxSlashdotCacheKeys = (int) Math.Min(maxSlashdotCacheSize / sizePerKey, int.MaxValue);

		chkSlashdotcache = new CHKStore();
		chkSlashdotcacheStore = new SlashdotStore<CHKBlock>(chkSlashdotcache, maxSlashdotCacheKeys, slashdotCacheLifetime, PURGE_INTERVAL, ticker, this.clientCore.GetTempBucketFactory());
		pubKeySlashdotcache = new PubkeyStore();
		pubKeySlashdotcacheStore = new SlashdotStore<DSAPublicKey>(pubKeySlashdotcache, maxSlashdotCacheKeys, slashdotCacheLifetime, PURGE_INTERVAL, ticker, this.clientCore.GetTempBucketFactory());
		getPubKey.SetLocalSlashdotcache(pubKeySlashdotcache);
		sskSlashdotcache = new SSKStore(getPubKey);
		sskSlashdotcacheStore = new SlashdotStore<SSKBlock>(sskSlashdotcache, maxSlashdotCacheKeys, slashdotCacheLifetime, PURGE_INTERVAL, ticker, this.clientCore.GetTempBucketFactory());

		// MAXIMUM seclevel = no slashdot cache.

		securityLevels.AddNetworkThreatLevelListener(new SecurityLevelListener_Anon4(this));

		nodeConfig.Register("skipWrapperWarning", false, sortOrder++, true, false, "Node.skipWrapperWarning", "Node.skipWrapperWarningLong", new BooleanCallback_Anon23(this));

		skipWrapperWarning = nodeConfig.GetBoolean("skipWrapperWarning");

		nodeConfig.Register("maxPacketSize", 1280, sortOrder++, true, true, "Node.maxPacketSize", "Node.maxPacketSizeLong", new IntCallback_Anon6(this), true);

		maxPacketSize = nodeConfig.GetInt("maxPacketSize");
		
		nodeConfig.Register("enableRoutedPing", false, sortOrder++, true, false, "Node.enableRoutedPing", "Node.enableRoutedPingLong", new BooleanCallback_Anon24(this));
		enableRoutedPing = nodeConfig.GetBoolean("enableRoutedPing");

		nodeConfig.Register(
			"enableNodeDiagnostics",
			false,
			sortOrder++,
			true,
			false,
			"Node.enableDiagnostics",
			"Node.enableDiagnosticsLong",
			new BooleanCallback_Anon25(this)
		);
		enableNodeDiagnostics = nodeConfig.GetBoolean("enableNodeDiagnostics");

		nodeConfig.Register("datastoreTooSmallDismissed", -1, sortOrder++, true, false,
				"Node.datastoreTooSmallDismissed", "Node.datastoreTooSmallDismissedLong", new IntCallback_Anon7(this));
		datastoreTooSmallDismissed = nodeConfig.GetInt("datastoreTooSmallDismissed");

		UpdateMTU();

		// peers-offers/*.fref files
		PeersOffersFrefFilesConfiguration(nodeConfig, sortOrder++);
		if (!peersOffersDismissed && CheckPeersOffersFrefFiles())
			PeersOffersUserAlert.CreateAlert(this);

		/* Take care that no configuration options are registered after this point; they will not persist
		 * between restarts.
		 */
		nodeConfig.FinishedInitialization();
		if(shouldWriteConfig) config.Store();
		WriteNodeFile();

		// Initialize the plugin manager
		Logger.Normal(this, "Initializing Plugin Manager");
		Console.WriteLine("Initializing Plugin Manager");
		pluginManager = new PluginManager(this, lastVersion);

		shutdownHook.AddEarlyJob(new NativeThread_Anon1(this));

		// FIXME
		// Short timeouts and JVM timeouts with nothing more said than the above have been seen...
		// I don't know why... need a stack dump...
		// For now just give it an extra 2 minutes. If it doesn't start in that time,
		// it's likely (on reports so far) that a restart will fix it.
		// And we have to get a build out because ALL plugins are now failing to load,
		// including the absolutely essential (for most nodes) JSTUN and UPnP.
		WrapperManager.SignalStarting((int) ((long)(2) * 60000));

		FetchContext ctx = clientCore.MakeClient((short)0, true, false).GetFetchContext();

		ctx.allowSplitfiles = false;
		ctx.dontEnterImplicitArchives = true;
		ctx.maxArchiveRestarts = 0;
		ctx.maxMetadataSize = 256;
		ctx.maxNonSplitfileRetries = 10;
		ctx.maxOutputLength = 4096;
		ctx.maxRecursionLevel = 2;
		ctx.maxTempLength = 4096;

		this.arkFetcherContext = ctx;

		RegisterNodeToNodeMessageListener(N2N_MESSAGE_TYPE_FPROXY, fproxyN2NMListener);
		RegisterNodeToNodeMessageListener(Node.N2N_MESSAGE_TYPE_DIFFNODEREF, diffNoderefListener);

		// FIXME this is a hack
		// toadlet server should start after all initialized
		// see NodeClientCore line 437
		if (toadlets.IsEnabled()) {
			toadlets.FinishStart();
			toadlets.CreateFproxy();
			toadlets.RemoveStartupToadlet();
		}

		Logger.Normal(this, "Node constructor completed");
		Console.WriteLine("Node constructor completed");

		new BandwidthManager(this).Start();

		nodeDiagnostics = new DefaultNodeDiagnostics(this.nodeStats, this.ticker);
	}

	private void PeersOffersFrefFilesConfiguration(SubConfig nodeConfig, int configOptionSortOrder) {
	 	Freenet.Node.Node node = this;
		nodeConfig.Register("peersOffersDismissed", false, configOptionSortOrder, true, true,
				"Node.peersOffersDismissed", "Node.peersOffersDismissedLong", new BooleanCallback_Anon26(this, node));
		peersOffersDismissed = nodeConfig.GetBoolean("peersOffersDismissed");
	}

	private bool CheckPeersOffersFrefFiles() {
		FileInfo[] files = runDir.File("peers-offers").ListFiles();
		if (files != null && files.Length > 0) {
			foreach (FileInfo file in files) {
				if (file.IsFile()) {
					string filename = file.GetName();
					if (filename.JEndsWith(".fref"))
						return true;
				}
			}
		}
		return false;
	}

    /** Delete files from old BDB-index datastore. */
	private void DeleteOldBDBIndexStoreFiles() {
		FileInfo dbDir = storeDir.File("database-"+GetDarknetPortNumber());
		FileUtil.RemoveAll(dbDir);
		FileInfo dir = storeDir.Dir();
		FileInfo[] list = dir.ListFiles();
		foreach (FileInfo f in list) {
			string name = f.GetName();
			if(f.IsFile() && 
					name.JToLowerCase().JMatches("((chk)|(ssk)|(pubkey))-[0-9]*\\.((store)|(cache))(\\.((keys)|(lru)))?")) {
				Console.WriteLine("Deleting old datastore file \""+f+"\"");
				try {
					FileUtil.SecureDelete(f);
				} catch (IOException e) {
					Console.Error.WriteLine("Failed to delete old datastore file \""+f+"\": "+e);
					e.PrintStackTrace();
				}
			}
		}
	}

	/**
	** Sets up a program directory using the config value defined by the given
	** parameters.
	*/
	public virtual ProgramDirectory SetupProgramDir(SubConfig installConfig,
	  string cfgKey, string defaultValue, string shortdesc, string longdesc, string moveErrMsg,
	  SubConfig oldConfig) {
		ProgramDirectory dir = new ProgramDirectory(moveErrMsg);
		int sortOrder = ProgramDirectory.NextOrder();
		// forceWrite=true because currently it can't be changed on the fly, also for packages
		installConfig.Register(cfgKey, defaultValue, sortOrder, true, true, shortdesc, longdesc, dir.GetStringCallback());
		string dirName = installConfig.GetString(cfgKey);
		try {
			dir.Move(dirName);
		} catch (IOException e) {
			throw new NodeInitException(NodeInitException.EXIT_BAD_DIR, "could not set up directory: " + longdesc);
		}
		return dir;
	}

	protected internal virtual ProgramDirectory SetupProgramDir(SubConfig installConfig,
	  string cfgKey, string defaultValue, string shortdesc, string longdesc,
	  SubConfig oldConfig) {
		return SetupProgramDir(installConfig, cfgKey, defaultValue, shortdesc, longdesc, null, oldConfig);
	}

	public virtual void LateSetupDatabase(DatabaseKey databaseKey) {
	    if(clientCore.LoadedDatabase()) return;
		Console.WriteLine("Starting late database initialisation");

		try {
		    if(!clientCore.LateInitDatabase(databaseKey))
		        FailLateInitDatabase();
		} catch (NodeInitException e) {
		    FailLateInitDatabase();
		}
	}

	private void FailLateInitDatabase() {
		Console.Error.WriteLine("Failed late initialisation of database, closing...");
	}

	public virtual void KillMasterKeysFile() {
		MasterKeys.KillMasterKeys(masterKeysFile);
	}


	private void SetClientCacheAwaitingPassword() {
		CreatePasswordUserAlert();
		lock (this) {
			clientCacheAwaitingPassword = true;
		}
	}

	/** Called when the client layer needs the decryption password. */
    internal virtual void SetDatabaseAwaitingPassword() {
        lock (this) {
            databaseAwaitingPassword = true;
        }
    }

	private readonly IUserAlert masterPasswordUserAlert;
	private void CreatePasswordUserAlert() {
		this.clientCore.GetAlerts().Register(masterPasswordUserAlert);
	}

	private void InitRAMClientCacheFS() {
		chkClientcache = new CHKStore();
		new RAMFreenetStore<CHKBlock>(chkClientcache, (int) Math.Min(int.MaxValue, maxClientCacheKeys));
		pubKeyClientcache = new PubkeyStore();
		new RAMFreenetStore<DSAPublicKey>(pubKeyClientcache, (int) Math.Min(int.MaxValue, maxClientCacheKeys));
		sskClientcache = new SSKStore(getPubKey);
		new RAMFreenetStore<SSKBlock>(sskClientcache, (int) Math.Min(int.MaxValue, maxClientCacheKeys));
	}

	private void InitNoClientCacheFS() {
		chkClientcache = new CHKStore();
		new NullFreenetStore<CHKBlock>(chkClientcache);
		pubKeyClientcache = new PubkeyStore();
		new NullFreenetStore<DSAPublicKey>(pubKeyClientcache);
		sskClientcache = new SSKStore(getPubKey);
		new NullFreenetStore<SSKBlock>(sskClientcache);
	}

	private string GetStoreSuffix() {
		return "-" + GetDarknetPortNumber();
	}

	private void FinishInitSaltHashFS(string suffix, NodeClientCore clientCore) {
		if(clientCore.GetAlerts() == null) throw new NullReferenceException();
		chkDatastore.GetStore().SetUserAlertManager(clientCore.GetAlerts());
		chkDatacache.GetStore().SetUserAlertManager(clientCore.GetAlerts());
		pubKeyDatastore.GetStore().SetUserAlertManager(clientCore.GetAlerts());
		pubKeyDatacache.GetStore().SetUserAlertManager(clientCore.GetAlerts());
		sskDatastore.GetStore().SetUserAlertManager(clientCore.GetAlerts());
		sskDatacache.GetStore().SetUserAlertManager(clientCore.GetAlerts());
	}

	private void InitRAMFS() {
		chkDatastore = new CHKStore();
		new RAMFreenetStore<CHKBlock>(chkDatastore, (int) Math.Min(int.MaxValue, maxStoreKeys));
		chkDatacache = new CHKStore();
		new RAMFreenetStore<CHKBlock>(chkDatacache, (int) Math.Min(int.MaxValue, maxCacheKeys));
		pubKeyDatastore = new PubkeyStore();
		new RAMFreenetStore<DSAPublicKey>(pubKeyDatastore, (int) Math.Min(int.MaxValue, maxStoreKeys));
		pubKeyDatacache = new PubkeyStore();
		getPubKey.SetDataStore(pubKeyDatastore, pubKeyDatacache);
		new RAMFreenetStore<DSAPublicKey>(pubKeyDatacache, (int) Math.Min(int.MaxValue, maxCacheKeys));
		sskDatastore = new SSKStore(getPubKey);
		new RAMFreenetStore<SSKBlock>(sskDatastore, (int) Math.Min(int.MaxValue, maxStoreKeys));
		sskDatacache = new SSKStore(getPubKey);
		new RAMFreenetStore<SSKBlock>(sskDatacache, (int) Math.Min(int.MaxValue, maxCacheKeys));
	}

	private long cachingFreenetStoreMaxSize;
	private long cachingFreenetStorePeriod;
	private CachingFreenetStoreTracker cachingFreenetStoreTracker;

	private void InitSaltHashFS(string suffix, bool dontResizeOnStart, byte[] masterKey) {
		try {
			CHKStore chkDatastore = new CHKStore();
			IFreenetStore<CHKBlock> chkDataFS = MakeStore("CHK", true, chkDatastore, dontResizeOnStart, masterKey);
			CHKStore chkDatacache = new CHKStore();
			IFreenetStore<CHKBlock> chkCacheFS = MakeStore("CHK", false, chkDatacache, dontResizeOnStart, masterKey);
			((SaltedHashFreenetStore<CHKBlock>) chkCacheFS.GetUnderlyingStore()).SetAltStore(((SaltedHashFreenetStore<CHKBlock>) chkDataFS.GetUnderlyingStore()));
			PubkeyStore pubKeyDatastore = new PubkeyStore();
			IFreenetStore<DSAPublicKey> pubkeyDataFS = MakeStore("PUBKEY", true, pubKeyDatastore, dontResizeOnStart, masterKey);
			PubkeyStore pubKeyDatacache = new PubkeyStore();
			IFreenetStore<DSAPublicKey> pubkeyCacheFS = MakeStore("PUBKEY", false, pubKeyDatacache, dontResizeOnStart, masterKey);
			((SaltedHashFreenetStore<DSAPublicKey>) pubkeyCacheFS.GetUnderlyingStore()).SetAltStore(((SaltedHashFreenetStore<DSAPublicKey>) pubkeyDataFS.GetUnderlyingStore()));
			SSKStore sskDatastore = new SSKStore(getPubKey);
			IFreenetStore<SSKBlock> sskDataFS = MakeStore("SSK", true, sskDatastore, dontResizeOnStart, masterKey);
			SSKStore sskDatacache = new SSKStore(getPubKey);
			IFreenetStore<SSKBlock> sskCacheFS = MakeStore("SSK", false, sskDatacache, dontResizeOnStart, masterKey);
			((SaltedHashFreenetStore<SSKBlock>) sskCacheFS.GetUnderlyingStore()).SetAltStore(((SaltedHashFreenetStore<SSKBlock>) sskDataFS.GetUnderlyingStore()));
			
			bool delay =
				chkDataFS.Start(ticker, false) |
				chkCacheFS.Start(ticker, false) |
				pubkeyDataFS.Start(ticker, false) |
				pubkeyCacheFS.Start(ticker, false) |
				sskDataFS.Start(ticker, false) |
				sskCacheFS.Start(ticker, false);

			if(delay) {

				Console.Error.WriteLine("Delayed init of datastore");

				InitRAMFS();

				IRunnable migrate = new MigrateOldStoreData(this, false);

				this.GetTicker().QueueTimedJob(new Runnable_Anon2(this, chkCacheFS, chkDataFS, chkDatacache, chkDatastore, migrate, pubKeyDatacache, pubKeyDatastore, pubkeyCacheFS, pubkeyDataFS, sskCacheFS, sskDataFS, sskDatacache, sskDatastore, suffix), "Start store", 0, true, false); // Use Ticker to guarantee that this runs *after* constructors have completed.

			} else {

				this.chkDatastore = chkDatastore;
				this.chkDatacache = chkDatacache;
				this.pubKeyDatastore = pubKeyDatastore;
				this.pubKeyDatacache = pubKeyDatacache;
				getPubKey.SetDataStore(pubKeyDatastore, pubKeyDatacache);
				this.sskDatastore = sskDatastore;
				this.sskDatacache = sskDatacache;

				this.GetTicker().QueueTimedJob(new Runnable(() => {
						this.chkDatastore = chkDatastore;
						this.chkDatacache = chkDatacache;
						this.pubKeyDatastore = pubKeyDatastore;
						this.pubKeyDatacache = pubKeyDatacache;
						getPubKey.SetDataStore(pubKeyDatastore, pubKeyDatacache);
						this.sskDatastore = sskDatastore;
						this.sskDatacache = sskDatacache;

						FinishInitSaltHashFS(suffix, clientCore);
					}), "Start store", 0, true, false);
			}

		} catch (IOException e) {
			Console.Error.WriteLine("Could not open store: " + e);
			e.PrintStackTrace();
			throw new NodeInitException(NodeInitException.EXIT_STORE_OTHER, e.Message);
		}
    }

	private void InitSaltHashClientCacheFS(string suffix, bool dontResizeOnStart, byte[] clientCacheMasterKey) {

		try {
			CHKStore chkClientcache = new CHKStore();
			IFreenetStore<CHKBlock> chkDataFS = MakeClientcache("CHK", true, chkClientcache, dontResizeOnStart, clientCacheMasterKey);
			PubkeyStore pubKeyClientcache = new PubkeyStore();
			IFreenetStore<DSAPublicKey> pubkeyDataFS = MakeClientcache("PUBKEY", true, pubKeyClientcache, dontResizeOnStart, clientCacheMasterKey);
			SSKStore sskClientcache = new SSKStore(getPubKey);
			IFreenetStore<SSKBlock> sskDataFS = MakeClientcache("SSK", true, sskClientcache, dontResizeOnStart, clientCacheMasterKey);

			bool delay =
				chkDataFS.Start(ticker, false) |
				pubkeyDataFS.Start(ticker, false) |
				sskDataFS.Start(ticker, false);

			if(delay) {

				Console.Error.WriteLine("Delayed init of client-cache");

				InitRAMClientCacheFS();

				IRunnable migrate = new MigrateOldStoreData(this, true);

				GetTicker().QueueTimedJob(new Runnable_Anon3(this, chkClientcache, chkDataFS, migrate, pubKeyClientcache, pubkeyDataFS, sskClientcache, sskDataFS), "Migrate store", 0, true, false);
			} else {
				this.chkClientcache = chkClientcache;
				this.pubKeyClientcache = pubKeyClientcache;
				getPubKey.SetLocalDataStore(pubKeyClientcache);
				this.sskClientcache = sskClientcache;
			}

		} catch (IOException e) {
			Console.Error.WriteLine("Could not open store: " + e);
			e.PrintStackTrace();
			throw new NodeInitException(NodeInitException.EXIT_STORE_OTHER, e.Message);
		}
    }

	private IFreenetStore<T> MakeClientcache<T>(string type, bool isStore, StoreCallback<T> cb, bool dontResizeOnStart, byte[] clientCacheMasterKey) where T : class, IStorableBlock {
		IFreenetStore<T> store = MakeStore(type, "clientcache", maxClientCacheKeys, cb, dontResizeOnStart, clientCacheMasterKey);
		return store;
	}

	private IFreenetStore<T> MakeStore<T>(string type, bool isStore, StoreCallback<T> cb, bool dontResizeOnStart, byte[] clientCacheMasterKey) where T : class, IStorableBlock {
		string store = isStore ? "store" : "cache";
		long maxKeys = isStore ? maxStoreKeys : maxCacheKeys;
		return MakeStore(type, store, maxKeys, cb, dontResizeOnStart, clientCacheMasterKey);
	}

	private IFreenetStore<T> MakeStore<T>(string type, string store, long maxKeys, StoreCallback<T> cb, bool lateStart, byte[] clientCacheMasterKey) where T : class, IStorableBlock {
		Logger.Normal(this, "Initializing "+type+" Data"+store);
		Console.WriteLine("Initializing "+type+" Data"+store+" (" + maxStoreKeys + " keys)");

		SaltedHashFreenetStore<T> fs = SaltedHashFreenetStore<T>.Construct(GetStoreDir().FullName, type+"-"+store, cb,
		        random, maxKeys, storeUseSlotFilters, shutdownHook, storePreallocate, storeSaltHashResizeOnStart && !lateStart, lateStart ? ticker : null, clientCacheMasterKey);
		cb.SetStore(fs);
		if(cachingFreenetStoreMaxSize > 0)
			return new CachingFreenetStore<T>(cb, fs, cachingFreenetStoreTracker);
		else
			return fs;
	}

	public virtual void Start(bool noSwaps) {
		
		// IMPORTANT: Read the peers only after we have finished initializing Node.
		// Peer constructors are complex and can call methods on Node.
		peers.TryReadPeers(nodeDir.File("peers-"+GetDarknetPortNumber()).GetPath(), darknetCrypto, null, false, false);
		peers.UpdatePMUserAlert();
		
		dispatcher.Start(nodeStats); // must be before usm
		dnsr.Start();
		peers.Start(); // must be before usm
		nodeStats.Start();
		uptime.Start();
		failureTable.Start();

		darknetCrypto.Start();
		if(opennet != null)
			opennet.Start();
		ps.Start(nodeStats);
		ticker.Start();
		usm.Start(ticker);

		if(IsUsingWrapper()) {
			Logger.Normal(this, "Using wrapper correctly: "+nodeStarter);
			Console.WriteLine("Using wrapper correctly: "+nodeStarter);
		} else {
			// (no Java wrapper here: nothing to warn about)
		}
		Logger.Normal(this, "Freenet 0.7.5 Build #"+Version.BuildNumber()+" r"+Version.CvsRevision());
		Console.WriteLine("Freenet 0.7.5 Build #"+Version.BuildNumber()+" r"+Version.CvsRevision());
		Logger.Normal(this, "FNP port is on "+darknetCrypto.GetBindTo()+ ':' +GetDarknetPortNumber());
		Console.WriteLine("FNP port is on "+darknetCrypto.GetBindTo()+ ':' +GetDarknetPortNumber());
		// Start services

//		SubConfig pluginManagerConfig = new SubConfig("pluginmanager3", config);
//		pluginManager3 = new freenet.plugin_new.PluginManager(pluginManagerConfig);

		ipDetector.Start();

		// Start sending swaps
		lm.Start();

		// Node Updater
		try{
			Logger.Normal(this, "Starting the node updater");
			nodeUpdater.Start();
		}catch (Exception e) {
			e.PrintStackTrace();
			throw new NodeInitException(NodeInitException.EXIT_COULD_NOT_START_UPDATER, "Could not start Updater: "+e);
		}

		WarnIfNotUsingWrapper();

		if(!NativeThread.HAS_ENOUGH_NICE_LEVELS)
			clientCore.GetAlerts().Register(new NotEnoughNiceLevelsUserAlert());

		this.clientCore.Start(config);

		tracker.StartDeadUIDChecker();

		// After everything has been created, write the config file back to disk.
		if(config is FreenetFilePersistentConfig) {
			FreenetFilePersistentConfig cfg = (FreenetFilePersistentConfig) config;
			cfg.FinishedInit(this.ticker);
			cfg.SetHasNodeStarted();
		}
		config.Store();

		// Process any data in the extra peer data directory
		peers.ReadExtraPeerData();

		if (enableNodeDiagnostics) {
			nodeDiagnostics.Start();
		}

		Logger.Normal(this, "Started node");

		hasStarted = true;
	}

	private void WarnIfNotUsingWrapper() {
		if(!IsUsingWrapper() && !skipWrapperWarning) {
			clientCore.GetAlerts().Register(new SimpleUserAlert(true, L10n("notUsingWrapperTitle"), L10n("notUsingWrapper"), L10n("notUsingWrapperShort"), IUserAlert.WARNING));
		}
	}

	public static bool CheckForGCJCharConversionBug() {
		return false;
	}

	private string L10n(string key) {
		return NodeL10n.GetBase().GetString("Node."+key);
	}

	private string L10n(string key, string replacementValue) {
		return NodeL10n.GetBase().GetString("Node."+key, replacementValue);
	}

	private string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("Node."+key, pattern, value);
	}

	private string L10n(string key, string[] pattern, string[] value) {
		return NodeL10n.GetBase().GetString("Node."+key, pattern, value);
	}

	/**
	 * Export volatile data about the node as a SimpleFieldSet
	 */
	public virtual SimpleFieldSet ExportVolatileFieldSet() {
		return nodeStats.ExportVolatileFieldSet();
	}

	/**
	 * Do a routed ping of another node on the network by its location.
	 * @param loc2 The location of the other node to ping. It must match
	 * exactly.
	 * @param pubKeyHash The hash of the pubkey of the target node. We match
	 * by location; this is just a shortcut if we get close.
	 * @return The number of hops it took to find the node, if it was found.
	 * Otherwise -1.
	 */
	public virtual int RoutedPing(double loc2, byte[] pubKeyHash) {
		long uid = random.NextLong();
		int initialX = random.NextInt();
		Message m = DMT.CreateFNPRoutedPing(uid, loc2, maxHTL, initialX, pubKeyHash);
		Logger.Normal(this, "Message: "+m);

		dispatcher.HandleRouted(m, null);
		// FIXME: might be rejected
		MessageFilter mf1 = MessageFilter.Create().SetField(DMT.UID, uid).SetType(DMT.FNPRoutedPong).SetTimeout(5000);
		try {
			//MessageFilter mf2 = MessageFilter.create().setField(DMT.UID, uid).setType(DMT.FNPRoutedRejected).setTimeout(5000);
			// Ignore Rejected - let it be retried on other peers
			m = usm.WaitFor(mf1/*.or(mf2)*/, null);
		} catch (DisconnectedException e) {
			Logger.Normal(this, "Disconnected in waiting for pong");
			return -1;
		}
		if(m == null) return -1;
		if(m.GetSpec() == DMT.FNPRoutedRejected) return -1;
		return m.GetInt(DMT.COUNTER) - initialX;
	}

	/**
	 * Look for a block in the datastore, as part of a request.
	 * @param key The key to fetch.
	 * @param uid The UID of the request (for logging only).
	 * @param promoteCache Whether to promote the key if found.
	 * @param canReadClientCache If the request is local, we can read the client cache.
	 * @param canWriteClientCache If the request is local, and the client hasn't turned off
	 * writing to the client cache, we can write to the client cache.
	 * @param canWriteDatastore If the request HTL is too high, including if it is local, we
	 * cannot write to the datastore.
	 * @return A KeyBlock for the key requested or null.
	 */
	private IKeyBlock MakeRequestLocal(Key key, long uid, bool canReadClientCache, bool canWriteClientCache, bool canWriteDatastore, bool offersOnly) {
		IKeyBlock kb = null;

		if (key is NodeCHK) {
			kb = Fetch(key, false, canReadClientCache, canWriteClientCache, canWriteDatastore, null);
		} else if (key is NodeSSK) {
			NodeSSK sskKey = (NodeSSK) key;
			DSAPublicKey pubKey = sskKey.GetPubKey();
			if (pubKey == null) {
				pubKey = getPubKey.GetKey(sskKey.GetPubKeyHash(), canReadClientCache, offersOnly, null);
				if (logMINOR)
					Logger.Minor(this, "Fetched pubkey: " + pubKey);
				try {
					sskKey.SetPubKey(pubKey);
				} catch (SSKVerifyException e) {
					Logger.Error(this, "Error setting pubkey: " + e, e);
				}
			}
			if (pubKey != null) {
				if (logMINOR)
					Logger.Minor(this, "Got pubkey: " + pubKey);
				kb = Fetch(sskKey, canReadClientCache, canWriteClientCache, canWriteDatastore, false, null);
			} else {
				if (logMINOR)
					Logger.Minor(this, "Not found because no pubkey: " + uid);
			}
		} else
			throw new InvalidOperationException("Unknown key type: " + key.GetType());

		if (kb != null) {
			// Probably somebody waiting for it. Trip it.
			if (clientCore != null && clientCore.GetRequestStarters() != null) {
				if (kb is CHKBlock) {
					clientCore.GetRequestStarters().chkFetchSchedulerBulk.TripPendingKey(kb);
					clientCore.GetRequestStarters().chkFetchSchedulerRT.TripPendingKey(kb);
				} else {
					clientCore.GetRequestStarters().sskFetchSchedulerBulk.TripPendingKey(kb);
					clientCore.GetRequestStarters().sskFetchSchedulerRT.TripPendingKey(kb);
				}
			}
			failureTable.OnFound(kb);
			return kb;
		}

		return null;
	}

	/**
	 * Check the datastore, then if the key is not in the store,
	 * check whether another node is requesting the same key at
	 * the same HTL, and if all else fails, create a new
	 * RequestSender for the key/htl.
	 * @param closestLocation The closest location to the key so far.
	 * @param localOnly If true, only check the datastore.
	 * @return A KeyBlock if the data is in the store, otherwise
	 * a RequestSender, unless the HTL is 0, in which case NULL.
	 * RequestSender.
	 */
	public virtual object MakeRequestSender(Key key, short htl, long uid, RequestTag tag, PeerNode source, bool localOnly, bool ignoreStore, bool offersOnly, bool canReadClientCache, bool canWriteClientCache, bool realTimeFlag) {
		bool canWriteDatastore = CanWriteDatastoreRequest(htl);
		if(logMINOR) Logger.Minor(this, "makeRequestSender("+key+ ',' +htl+ ',' +uid+ ',' +source+") on "+GetDarknetPortNumber());
		// In store?
		if(!ignoreStore) {
			IKeyBlock kb = MakeRequestLocal(key, uid, canReadClientCache, canWriteClientCache, canWriteDatastore, offersOnly);
			if (kb != null)
				return kb;
		}
		if(localOnly) return null;
		if(logMINOR) Logger.Minor(this, "Not in store locally");

		// Transfer coalescing - match key only as HTL irrelevant
		RequestSender sender = key is NodeCHK ? 
			tracker.GetTransferringRequestSenderByKey((NodeCHK)key, realTimeFlag) : null;
		if(sender != null) {
			if(logMINOR) Logger.Minor(this, "Data already being transferred: "+sender);
			sender.SetTransferCoalesced();
			tag.SetSender(sender, true);
			return sender;
		}

		// HTL == 0 => Don't search further
		if(htl == 0) {
			if(logMINOR) Logger.Minor(this, "No HTL");
			return null;
		}

		sender = new RequestSender(key, null, htl, uid, tag, this, source, offersOnly, canWriteClientCache, canWriteDatastore, realTimeFlag);
		tag.SetSender(sender, false);
		sender.Start();
		if(logMINOR) Logger.Minor(this, "Created new sender: "+sender);
		return sender;
	}

	/** Can we write to the datastore for a given request?
	 * We do not write to the datastore until 2 hops below maximum. This is an average of 4
	 * hops from the originator. Thus, data returned from local requests is never cached,
	 * finally solving The Register's attack, Bloom filter sharing doesn't give away your local
	 * requests and inserts, and *anything starting at high HTL* is not cached, including stuff
	 * from other nodes which hasn't been decremented far enough yet, so it's not ONLY local
	 * requests that don't get cached. */
	internal virtual bool CanWriteDatastoreRequest(short htl) {
		return htl <= (maxHTL - 2);
	}

	/** Can we write to the datastore for a given insert?
	 * We do not write to the datastore until 3 hops below maximum. This is an average of 5
	 * hops from the originator. Thus, data sent by local inserts is never cached,
	 * finally solving The Register's attack, Bloom filter sharing doesn't give away your local
	 * requests and inserts, and *anything starting at high HTL* is not cached, including stuff
	 * from other nodes which hasn't been decremented far enough yet, so it's not ONLY local
	 * inserts that don't get cached. */
	internal virtual bool CanWriteDatastoreInsert(short htl) {
		return htl <= (maxHTL - 3);
	}

	/**
	 * Fetch a block from the datastore.
	 * @param key
	 * @param canReadClientCache
	 * @param canWriteClientCache
	 * @param canWriteDatastore
	 * @param forULPR
	 * @param mustBeMarkedAsPostCachingChanges If true, the key must have the
	 * ENTRY_NEW_BLOCK flag (if saltedhash), indicating that it a) has been added
	 * since the caching changes in 1224 (since we didn't delete the stores), and b)
	 * that it wasn't added due to low network security caching everything, unless we
	 * are currently in low network security mode. Only applies to main store.
	 */
	public virtual IKeyBlock Fetch(Key key, bool canReadClientCache, bool canWriteClientCache, bool canWriteDatastore, bool forULPR, BlockMetadata meta) {
		if(clientCore?.loopback != null) return clientCore.loopback.Get(key); // loopback
		if(key is NodeSSK)
			return Fetch((NodeSSK)key, false, canReadClientCache, canWriteClientCache, canWriteDatastore, forULPR, meta);
		else if(key is NodeCHK)
			return Fetch((NodeCHK)key, false, canReadClientCache, canWriteClientCache, canWriteDatastore, forULPR, meta);
		else throw new ArgumentException();
	}

	public virtual SSKBlock Fetch(NodeSSK key, bool dontPromote, bool canReadClientCache, bool canWriteClientCache, bool canWriteDatastore, bool forULPR, BlockMetadata meta) {
		double loc=key.ToNormalizedDouble();
		double dist=Location.Distance(lm.GetLocation(), loc);
		if(canReadClientCache) {
			try {
				SSKBlock block = sskClientcache.Fetch(key, dontPromote || !canWriteClientCache, canReadClientCache, forULPR, false, meta);
				if(block != null) {
					nodeStats.avgClientCacheSSKSuccess.Report(loc);
					if (dist > nodeStats.furthestClientCacheSSKSuccess)
					nodeStats.furthestClientCacheSSKSuccess=dist;
					if(logDEBUG) Logger.Debug(this, "Found key "+key+" in client-cache");
					return block;
				}
			} catch (IOException e) {
				Logger.Error(this, "Could not read from client cache: "+e, e);
			}
		}
		if(forULPR || useSlashdotCache || canReadClientCache) {
			try {
				SSKBlock block = sskSlashdotcache.Fetch(key, dontPromote, canReadClientCache, forULPR, false, meta);
				if(block != null) {
					nodeStats.avgSlashdotCacheSSKSuccess.Report(loc);
					if (dist > nodeStats.furthestSlashdotCacheSSKSuccess)
					nodeStats.furthestSlashdotCacheSSKSuccess=dist;
					if(logDEBUG) Logger.Debug(this, "Found key "+key+" in slashdot-cache");
					return block;
				}
			} catch (IOException e) {
				Logger.Error(this, "Could not read from slashdot/ULPR cache: "+e, e);
			}
		}
		bool ignoreOldBlocks = !writeLocalToDatastore;
		if(canReadClientCache) ignoreOldBlocks = false;
		if(logMINOR) DumpStoreHits();
		try {

			nodeStats.avgRequestLocation.Report(loc);
			SSKBlock block = sskDatastore.Fetch(key, dontPromote || !canWriteDatastore, canReadClientCache, forULPR, ignoreOldBlocks, meta);
			if(block == null) {
				SSKStore store = oldSSK;
				if(store != null)
					block = store.Fetch(key, dontPromote || !canWriteDatastore, canReadClientCache, forULPR, ignoreOldBlocks, meta);
			}
			if(block != null) {
				nodeStats.avgStoreSSKSuccess.Report(loc);
				if (dist > nodeStats.furthestStoreSSKSuccess)
					nodeStats.furthestStoreSSKSuccess=dist;
				if(logDEBUG) Logger.Debug(this, "Found key "+key+" in store");
				return block;
			}
			block=sskDatacache.Fetch(key, dontPromote || !canWriteDatastore, canReadClientCache, forULPR, ignoreOldBlocks, meta);
			if(block == null) {
				SSKStore store = oldSSKCache;
				if(store != null)
					block = store.Fetch(key, dontPromote || !canWriteDatastore, canReadClientCache, forULPR, ignoreOldBlocks, meta);
			}
			if (block != null) {
				nodeStats.avgCacheSSKSuccess.Report(loc);
				if (dist > nodeStats.furthestCacheSSKSuccess)
					nodeStats.furthestCacheSSKSuccess=dist;
				if(logDEBUG) Logger.Debug(this, "Found key "+key+" in cache");
			}
			return block;
		} catch (IOException e) {
			Logger.Error(this, "Cannot fetch data: "+e, e);
			return null;
		}
	}

	public virtual CHKBlock Fetch(NodeCHK key, bool dontPromote, bool canReadClientCache, bool canWriteClientCache, bool canWriteDatastore, bool forULPR, BlockMetadata meta) {
		double loc=key.ToNormalizedDouble();
		double dist=Location.Distance(lm.GetLocation(), loc);
		if(canReadClientCache) {
			try {
				CHKBlock block = chkClientcache.Fetch(key, dontPromote || !canWriteClientCache, false, meta);
				if(block != null) {
					nodeStats.avgClientCacheCHKSuccess.Report(loc);
					if (dist > nodeStats.furthestClientCacheCHKSuccess)
					nodeStats.furthestClientCacheCHKSuccess=dist;
					return block;
				}
			} catch (IOException e) {
				Logger.Error(this, "Could not read from client cache: "+e, e);
			}
		}
		if(forULPR || useSlashdotCache || canReadClientCache) {
			try {
				CHKBlock block = chkSlashdotcache.Fetch(key, dontPromote, false, meta);
				if(block != null) {
					nodeStats.avgSlashdotCacheCHKSucess.Report(loc);
					if (dist > nodeStats.furthestSlashdotCacheCHKSuccess)
					nodeStats.furthestSlashdotCacheCHKSuccess=dist;
					return block;
				}
			} catch (IOException e) {
				Logger.Error(this, "Could not read from slashdot/ULPR cache: "+e, e);
			}
		}
		bool ignoreOldBlocks = !writeLocalToDatastore;
		if(canReadClientCache) ignoreOldBlocks = false;
		if(logMINOR) DumpStoreHits();
		try {
			nodeStats.avgRequestLocation.Report(loc);
			CHKBlock block = chkDatastore.Fetch(key, dontPromote || !canWriteDatastore, ignoreOldBlocks, meta);
			if(block == null) {
				CHKStore store = oldCHK;
				if(store != null)
					block = store.Fetch(key, dontPromote || !canWriteDatastore, ignoreOldBlocks, meta);
			}
			if (block != null) {
				nodeStats.avgStoreCHKSuccess.Report(loc);
				if (dist > nodeStats.furthestStoreCHKSuccess)
					nodeStats.furthestStoreCHKSuccess=dist;
				return block;
			}
			block=chkDatacache.Fetch(key, dontPromote || !canWriteDatastore, ignoreOldBlocks, meta);
			if(block == null) {
				CHKStore store = oldCHKCache;
				if(store != null)
					block = store.Fetch(key, dontPromote || !canWriteDatastore, ignoreOldBlocks, meta);
			}
			if (block != null) {
				nodeStats.avgCacheCHKSuccess.Report(loc);
				if (dist > nodeStats.furthestCacheCHKSuccess)
					nodeStats.furthestCacheCHKSuccess=dist;
			}
			return block;
		} catch (IOException e) {
			Logger.Error(this, "Cannot fetch data: "+e, e);
			return null;
		}
	}

	internal virtual CHKStore GetChkDatacache() {
		return chkDatacache;
	}
	internal virtual CHKStore GetChkDatastore() {
		return chkDatastore;
	}
	internal virtual SSKStore GetSskDatacache() {
		return sskDatacache;
	}
	internal virtual SSKStore GetSskDatastore() {
		return sskDatastore;
	}

        internal virtual CHKStore GetChkSlashdotCache() {
            return chkSlashdotcache;
        }

        internal virtual CHKStore GetChkClientCache() {
            return chkClientcache;
        }

        internal virtual SSKStore GetSskSlashdotCache() {
            return sskSlashdotcache;
        }

        internal virtual SSKStore GetSskClientCache() {
            return sskClientcache;
        }

	/**
	 * This method returns all statistics info for our data store stats table
	 *
	 * @return map that has an entry for each data store instance type and corresponding stats
	 */
	public virtual IDictionary<DataStoreInstanceType, IDataStoreStats> GetDataStoreStats() {
		IDictionary<DataStoreInstanceType, IDataStoreStats> map = new OrderedDictionary<DataStoreInstanceType, IDataStoreStats>();

		map.JPut(new DataStoreInstanceType(CHK, STORE), new StoreCallbackStats(chkDatastore, nodeStats.ChkStoreStats()));
		map.JPut(new DataStoreInstanceType(CHK, CACHE), new StoreCallbackStats(chkDatacache, nodeStats.ChkCacheStats()));
		map.JPut(new DataStoreInstanceType(CHK, SLASHDOT), new StoreCallbackStats(chkSlashdotcache,nodeStats.ChkSlashDotCacheStats()));
		map.JPut(new DataStoreInstanceType(CHK, CLIENT), new StoreCallbackStats(chkClientcache, nodeStats.ChkClientCacheStats()));

		map.JPut(new DataStoreInstanceType(SSK, STORE), new StoreCallbackStats(sskDatastore, nodeStats.SskStoreStats()));
		map.JPut(new DataStoreInstanceType(SSK, CACHE), new StoreCallbackStats(sskDatacache, nodeStats.SskCacheStats()));
		map.JPut(new DataStoreInstanceType(SSK, SLASHDOT), new StoreCallbackStats(sskSlashdotcache, nodeStats.SskSlashDotCacheStats()));
		map.JPut(new DataStoreInstanceType(SSK, CLIENT), new StoreCallbackStats(sskClientcache, nodeStats.SskClientCacheStats()));

		map.JPut(new DataStoreInstanceType(PUB_KEY, STORE), new StoreCallbackStats(pubKeyDatastore, new NotAvailNodeStoreStats()));
		map.JPut(new DataStoreInstanceType(PUB_KEY, CACHE), new StoreCallbackStats(pubKeyDatacache, new NotAvailNodeStoreStats()));
		map.JPut(new DataStoreInstanceType(PUB_KEY, SLASHDOT), new StoreCallbackStats(pubKeySlashdotcache, new NotAvailNodeStoreStats()));
		map.JPut(new DataStoreInstanceType(PUB_KEY, CLIENT), new StoreCallbackStats(pubKeyClientcache, new NotAvailNodeStoreStats()));

		return map;
	}

	public virtual long GetMaxTotalKeys() {
		return maxTotalKeys;
	}

	internal long timeLastDumpedHits;

	public virtual void DumpStoreHits() {
		long now = Java.CurrentTimeMillis();
		if(now - timeLastDumpedHits > 5000) {
			timeLastDumpedHits = now;
		} else return;
		Logger.Minor(this, "Distribution of hits and misses over stores:\n"+
				"CHK Datastore: "+chkDatastore.Hits()+ '/' +(chkDatastore.Hits()+chkDatastore.Misses())+ '/' +chkDatastore.KeyCount()+
				"\nCHK Datacache: "+chkDatacache.Hits()+ '/' +(chkDatacache.Hits()+chkDatacache.Misses())+ '/' +chkDatacache.KeyCount()+
				"\nSSK Datastore: "+sskDatastore.Hits()+ '/' +(sskDatastore.Hits()+sskDatastore.Misses())+ '/' +sskDatastore.KeyCount()+
				"\nSSK Datacache: "+sskDatacache.Hits()+ '/' +(sskDatacache.Hits()+sskDatacache.Misses())+ '/' +sskDatacache.KeyCount());
	}

	public virtual void StoreShallow(CHKBlock block, bool canWriteClientCache, bool canWriteDatastore, bool forULPR) {
		Store(block, false, canWriteClientCache, canWriteDatastore, forULPR);
	}

	/**
	 * Store a datum.
	 * @param block
	 *      a KeyBlock
	 * @param deep If true, insert to the store rather than the cache. Do not set
	 * this to true unless the store results from an insert, and this node is the
	 * closest node to the target; see the description of chkDatastore.
	 */
	public virtual void Store(IKeyBlock block, bool deep, bool canWriteClientCache, bool canWriteDatastore, bool forULPR) {
		if(clientCore?.loopback != null) return; // loopback
		if(block is CHKBlock)
			Store((CHKBlock)block, deep, canWriteClientCache, canWriteDatastore, forULPR);
		else if(block is SSKBlock)
			Store((SSKBlock)block, deep, false, canWriteClientCache, canWriteDatastore, forULPR);
		else throw new ArgumentException("Unknown keytype ");
	}

	private void Store(CHKBlock block, bool deep, bool canWriteClientCache, bool canWriteDatastore, bool forULPR) {
		try {
			double loc = block.GetKey().ToNormalizedDouble();
			if (canWriteClientCache) {
				chkClientcache.JPut(block, false);
				nodeStats.avgClientCacheCHKLocation.Report(loc);
			}

			if ((forULPR || useSlashdotCache) && !(canWriteDatastore || writeLocalToDatastore)) {
				chkSlashdotcache.JPut(block, false);
				nodeStats.avgSlashdotCacheCHKLocation.Report(loc);
			}
			if (canWriteDatastore || writeLocalToDatastore) {

				if (deep) {
					chkDatastore.JPut(block, !canWriteDatastore);
					nodeStats.avgStoreCHKLocation.Report(loc);

				} else {
					chkDatacache.JPut(block, !canWriteDatastore);
					nodeStats.avgCacheCHKLocation.Report(loc);
				}
			}
			if (canWriteDatastore || forULPR || useSlashdotCache)
				failureTable.OnFound(block);
		} catch (IOException e) {
			Logger.Error(this, "Cannot store data: "+e, e);
		} catch (Exception t) {
			Console.Error.WriteLine(t);
			t.PrintStackTrace();
			Logger.Error(this, "Caught "+t+" storing data", t);
		}
		if(clientCore != null && clientCore.GetRequestStarters() != null) {
			clientCore.GetRequestStarters().chkFetchSchedulerBulk.TripPendingKey(block);
			clientCore.GetRequestStarters().chkFetchSchedulerRT.TripPendingKey(block);
		}
	}

	/** Store the block if this is a sink. Call for inserts. */
	public virtual void StoreInsert(SSKBlock block, bool deep, bool overwrite, bool canWriteClientCache, bool canWriteDatastore) {
		Store(block, deep, overwrite, canWriteClientCache, canWriteDatastore, false);
	}

	/** Store only to the cache, and not the store. Called by requests,
	 * as only inserts cause data to be added to the store. */
	public virtual void StoreShallow(SSKBlock block, bool canWriteClientCache, bool canWriteDatastore, bool fromULPR) {
		Store(block, false, canWriteClientCache, canWriteDatastore, fromULPR);
	}

	public virtual void Store(SSKBlock block, bool deep, bool overwrite, bool canWriteClientCache, bool canWriteDatastore, bool forULPR) {
		try {
			// Store the pubkey before storing the data, otherwise we can get a race condition and
			// end up deleting the SSK data.
			double loc = block.GetKey().ToNormalizedDouble();
			getPubKey.CacheKey((block.GetKey()).GetPubKeyHash(), (block.GetKey()).GetPubKey(), deep, canWriteClientCache, canWriteDatastore, forULPR || useSlashdotCache, writeLocalToDatastore);
			if(canWriteClientCache) {
				sskClientcache.JPut(block, overwrite, false);
				nodeStats.avgClientCacheSSKLocation.Report(loc);
			}
			if((forULPR || useSlashdotCache) && !(canWriteDatastore || writeLocalToDatastore)) {
				sskSlashdotcache.JPut(block, overwrite, false);
				nodeStats.avgSlashdotCacheSSKLocation.Report(loc);
			}
			if(canWriteDatastore || writeLocalToDatastore) {
				if(deep) {
					sskDatastore.JPut(block, overwrite, !canWriteDatastore);
					nodeStats.avgStoreSSKLocation.Report(loc);
				} else {
					sskDatacache.JPut(block, overwrite, !canWriteDatastore);
					nodeStats.avgCacheSSKLocation.Report(loc);
				}
			}
			if(canWriteDatastore || forULPR || useSlashdotCache)
				failureTable.OnFound(block);
		} catch (IOException e) {
			Logger.Error(this, "Cannot store data: "+e, e);
		} catch (KeyCollisionException e) {
			throw e;
		} catch (Exception t) {
			Console.Error.WriteLine(t);
			t.PrintStackTrace();
			Logger.Error(this, "Caught "+t+" storing data", t);
		}
		if(clientCore != null && clientCore.GetRequestStarters() != null) {
			clientCore.GetRequestStarters().sskFetchSchedulerBulk.TripPendingKey(block);
			clientCore.GetRequestStarters().sskFetchSchedulerRT.TripPendingKey(block);
		}
	}

	internal bool decrementAtMax;
	internal bool decrementAtMin;

	/**
	 * Decrement the HTL according to the policy of the given
	 * NodePeer if it is non-null, or do something else if it is
	 * null.
	 */
	public virtual short DecrementHTL(PeerNode source, short htl) {
		if(source != null)
			return source.DecrementHTL(htl);
		// Otherwise...
		if(htl >= maxHTL) htl = maxHTL;
		if(htl <= 0) {
			return 0;
		}
		if(htl == maxHTL) {
			if(decrementAtMax || disableProbabilisticHTLs) htl--;
			return htl;
		}
		if(htl == 1) {
			if(decrementAtMin || disableProbabilisticHTLs) htl--;
			return htl;
		}
		return --htl;
	}

	/**
	 * Fetch or create an CHKInsertSender for a given key/htl.
	 * @param key The key to be inserted.
	 * @param htl The current HTL. We can't coalesce inserts across
	 * HTL's.
	 * @param uid The UID of the caller's request chain, or a new
	 * one. This is obviously not used if there is already an
	 * CHKInsertSender running.
	 * @param source The node that sent the InsertRequest, or null
	 * if it originated locally.
	 * @param ignoreLowBackoff
	 * @param preferInsert
	 */
	public virtual CHKInsertSender MakeInsertSender(NodeCHK key, short htl, long uid, InsertTag tag, PeerNode source,
			byte[] headers, PartiallyReceivedBlock prb, bool fromStore, bool canWriteClientCache, bool forkOnCacheable, bool preferInsert, bool ignoreLowBackoff, bool realTimeFlag) {
		if(logMINOR) Logger.Minor(this, "makeInsertSender("+key+ ',' +htl+ ',' +uid+ ',' +source+",...,"+fromStore);
		CHKInsertSender @is = null;
		@is = new CHKInsertSender(key, uid, tag, headers, htl, source, this, prb, fromStore, canWriteClientCache, forkOnCacheable, preferInsert, ignoreLowBackoff,realTimeFlag);
		@is.Start();
		// CHKInsertSender adds itself to insertSenders
		return @is;
	}

	/**
	 * Fetch or create an SSKInsertSender for a given key/htl.
	 * @param key The key to be inserted.
	 * @param htl The current HTL. We can't coalesce inserts across
	 * HTL's.
	 * @param uid The UID of the caller's request chain, or a new
	 * one. This is obviously not used if there is already an
	 * SSKInsertSender running.
	 * @param source The node that sent the InsertRequest, or null
	 * if it originated locally.
	 * @param ignoreLowBackoff
	 * @param preferInsert
	 */
	public virtual SSKInsertSender MakeInsertSender(SSKBlock block, short htl, long uid, InsertTag tag, PeerNode source,
			bool fromStore, bool canWriteClientCache, bool canWriteDatastore, bool forkOnCacheable, bool preferInsert, bool ignoreLowBackoff, bool realTimeFlag) {
		NodeSSK key = block.GetKey();
		if(key.GetPubKey() == null) {
			throw new ArgumentException("No pub key when inserting");
		}

		getPubKey.CacheKey(key.GetPubKeyHash(), key.GetPubKey(), false, canWriteClientCache, canWriteDatastore, false, writeLocalToDatastore);
		Logger.Minor(this, "makeInsertSender("+key+ ',' +htl+ ',' +uid+ ',' +source+",...,"+fromStore);
		SSKInsertSender @is = null;
		@is = new SSKInsertSender(block, uid, tag, htl, source, this, fromStore, canWriteClientCache, forkOnCacheable, preferInsert, ignoreLowBackoff, realTimeFlag);
		@is.Start();
		return @is;
	}
	

	/**
	 * @return Some status information.
	 */
	public virtual string GetStatus() {
		StringBuilder sb = new StringBuilder();
		if (peers != null)
			sb.Append(peers.GetStatus());
		else
			sb.Append("No peers yet");
		sb.Append(tracker.GetNumTransferringRequestSenders());
		sb.Append('\n');
		return sb.ToString();
	}

	/**
	 * @return TMCI peer list
	 */
	public virtual string GetTMCIPeerList() {
		StringBuilder sb = new StringBuilder();
		if (peers != null)
			sb.Append(peers.GetTMCIPeerList());
		else
			sb.Append("No peers yet");
		return sb.ToString();
	}

	/** Length of signature parameters R and S */
	internal const int SIGNATURE_PARAMETER_LENGTH = 32;

	public virtual IClientKeyBlock FetchKey(ClientKey key, bool canReadClientCache, bool canWriteClientCache, bool canWriteDatastore) {
		if(key is ClientCHK)
			return Fetch((ClientCHK)key, canReadClientCache, canWriteClientCache, canWriteDatastore);
		else if(key is ClientSSK)
			return Fetch((ClientSSK)key, canReadClientCache, canWriteClientCache, canWriteDatastore);
		else
			throw new InvalidOperationException("Don't know what to do with "+key);
	}

	public virtual IClientKeyBlock Fetch(ClientSSK clientSSK, bool canReadClientCache, bool canWriteClientCache, bool canWriteDatastore) {
		DSAPublicKey key = clientSSK.GetPubKey();
		if(key == null) {
			key = getPubKey.GetKey(clientSSK.pubKeyHash, canReadClientCache, false, null);
		}
		if(key == null) return null;
		clientSSK.SetPublicKey(key);
		SSKBlock block = Fetch((NodeSSK)clientSSK.GetNodeKey(true), false, canReadClientCache, canWriteClientCache, canWriteDatastore, false, null);
		if(block == null) {
			if(logMINOR)
				Logger.Minor(this, "Could not find key for "+clientSSK);
			return null;
		}
		// Move the pubkey to the top of the LRU, and fix it if it
		// was corrupt.
		getPubKey.CacheKey(clientSSK.pubKeyHash, key, false, canWriteClientCache, canWriteDatastore, false, writeLocalToDatastore);
		return ClientSSKBlock.Construct(block, clientSSK);
	}

	private IClientKeyBlock Fetch(ClientCHK clientCHK, bool canReadClientCache, bool canWriteClientCache, bool canWriteDatastore) {
		CHKBlock block = Fetch(clientCHK.GetNodeCHK(), false, canReadClientCache, canWriteClientCache, canWriteDatastore, false, null);
		if(block == null) return null;
		return new ClientCHKBlock(block, clientCHK);
	}

	public virtual void Exit(int reason) {
		try {
			this.Park();
			Console.WriteLine("Goodbye.");
			Console.WriteLine(reason);
		} finally {
			Environment.Exit(reason);
		}
	}

	public virtual void Exit(string reason){
		try {
			this.Park();
			Console.WriteLine("Goodbye. from "+this+" ("+reason+ ')');
		} finally {
			Environment.Exit(0);
		}
	}

	/**
	 * Returns true if the node is shutting down.
	 * The packet receiver calls this for every packet, and boolean is atomic, so this method is not synchronized.
	 */
	public virtual bool IsStopping() {
		return isStopping;
	}

	/**
	 * Get the node into a state where it can be stopped safely
	 * May be called twice - once in exit (above) and then again
	 * from the wrapper triggered by calling System.exit(). Beware!
	 */
	public virtual void Park() {
		lock (this) {
			if(isStopping) return;
			isStopping = true;
		}

		try {
			Message msg = DMT.CreateFNPDisconnect(false, false, -1, new ShortBuffer(new byte[0]));
			peers.LocalBroadcast(msg, true, false, peers.ctrDisconn);
		} catch (Exception t) {
			try {
				// E.g. if we haven't finished startup
				Logger.Error(this, "Failed to tell peers we are going down: "+t, t);
			} catch (Exception t1) {
				// Ignore. We don't want to mess up the exit process!
			}
		}

		config.Store();

        if(random is IPersistentRandomSource) {
            ((IPersistentRandomSource) random).Write_seed(true);
        }
	}

	public virtual NodeUpdateManager GetNodeUpdater(){
		return nodeUpdater;
	}

	public virtual DarknetPeerNode[] GetDarknetConnections() {
		return peers.GetDarknetPeers();
	}

	public virtual bool AddPeerConnection(PeerNode pn) {
		bool retval = peers.AddPeer(pn);
		peers.WritePeersUrgent(pn.IsOpennet());
		return retval;
	}

	public virtual void RemovePeerConnection(PeerNode pn) {
		peers.DisconnectAndRemove(pn, true, false, false);
	}

	public virtual void OnConnectedPeer() {
		if(logMINOR) Logger.Minor(this, "onConnectedPeer()");
		ipDetector.OnConnectedPeer();
	}

	public virtual int GetFNPPort(){
		return this.GetDarknetPortNumber();
	}

	public virtual bool IsOudated() {
		return peers.IsOutdated();
	}

	private IDictionary<int, INodeToNodeMessageListener> n2nmListeners = new JavaHashMap<int, INodeToNodeMessageListener>();

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void RegisterNodeToNodeMessageListener(int type, INodeToNodeMessageListener listener) {
		n2nmListeners.JPut(type, listener);
	}

	/**
	 * Handle a received node to node message
	 */
	public virtual void ReceivedNodeToNodeMessage(Message m, PeerNode src) {
		int type = (int) m.GetObject(DMT.NODE_TO_NODE_MESSAGE_TYPE);
		ShortBuffer messageData = (ShortBuffer) m.GetObject(DMT.NODE_TO_NODE_MESSAGE_DATA);
		ReceivedNodeToNodeMessage(src, type, messageData, false);
	}

	public virtual void ReceivedNodeToNodeMessage(PeerNode src, int type, ShortBuffer messageData, bool partingMessage) {
		bool fromDarknet = src is DarknetPeerNode;

		INodeToNodeMessageListener listener = null;
		lock (this) {
			listener = n2nmListeners.JGet(type);
		}

		if(listener == null) {
			Logger.Error(this, "Unknown n2nm ID: "+type+" - discarding packet length "+messageData.GetLength());
			return;
		}

		listener.HandleMessage(messageData.GetData(), fromDarknet, src, type);
	}

	private INodeToNodeMessageListener diffNoderefListener;

	private INodeToNodeMessageListener fproxyN2NMListener;

	/**
	 * Handle a node to node text message SimpleFieldSet
	 * @throws FSParseException
	 */
	public virtual void HandleNodeToNodeTextMessageSimpleFieldSet(SimpleFieldSet fs, DarknetPeerNode source, int fileNumber) {
		if(logMINOR)
			Logger.Minor(this, "Got node to node message: \n"+fs);
		int overallType = fs.GetInt("n2nType");
		fs.RemoveValue("n2nType");
		if(overallType == Node.N2N_MESSAGE_TYPE_FPROXY) {
			HandleFproxyNodeToNodeTextMessageSimpleFieldSet(fs, source, fileNumber);
		} else {
			Logger.Error(this, "Received unknown node to node message type '"+overallType+"' from "+source.GetPeer());
		}
	}

	private void HandleFproxyNodeToNodeTextMessageSimpleFieldSet(SimpleFieldSet fs, DarknetPeerNode source, int fileNumber) {
		int type = fs.GetInt("type");
		if(type == Node.N2N_TEXT_MESSAGE_TYPE_USERALERT) {
			source.HandleFproxyN2NTM(fs, fileNumber);
		} else if(type == Node.N2N_TEXT_MESSAGE_TYPE_FILE_OFFER) {
			source.HandleFproxyFileOffer(fs, fileNumber);
		} else if(type == Node.N2N_TEXT_MESSAGE_TYPE_FILE_OFFER_ACCEPTED) {
			source.HandleFproxyFileOfferAccepted(fs, fileNumber);
		} else if(type == Node.N2N_TEXT_MESSAGE_TYPE_FILE_OFFER_REJECTED) {
			source.HandleFproxyFileOfferRejected(fs, fileNumber);
		} else if(type == Node.N2N_TEXT_MESSAGE_TYPE_BOOKMARK) {
			source.HandleFproxyBookmarkFeed(fs, fileNumber);
		} else if(type == Node.N2N_TEXT_MESSAGE_TYPE_DOWNLOAD) {
			source.HandleFproxyDownloadFeed(fs, fileNumber);
		} else {
			Logger.Error(this, "Received unknown fproxy node to node message sub-type '"+type+"' from "+source.GetPeer());
		}
	}

	public virtual string GetMyName() {
		return myName;
	}

	public virtual MessageCore GetUSM() {
		return usm;
	}

	public virtual LocationManager GetLocationManager() {
		return lm;
	}

	public virtual int GetSwaps() {
		return LocationManager.swaps;
	}

	public virtual int GetNoSwaps() {
		return LocationManager.noSwaps;
	}

	public virtual int GetStartedSwaps() {
		return LocationManager.startedSwaps;
	}

	public virtual int GetSwapsRejectedAlreadyLocked() {
		return LocationManager.swapsRejectedAlreadyLocked;
	}

	public virtual int GetSwapsRejectedNowhereToGo() {
		return LocationManager.swapsRejectedNowhereToGo;
	}

	public virtual int GetSwapsRejectedRateLimit() {
		return LocationManager.swapsRejectedRateLimit;
	}

	public virtual int GetSwapsRejectedRecognizedID() {
		return LocationManager.swapsRejectedRecognizedID;
	}

	public virtual PeerNode[] GetPeerNodes() {
		return peers.MyPeers();
	}

	public virtual PeerNode[] GetConnectedPeers() {
		return peers.ConnectedPeers();
	}

	/**
	 * Return a peer of the node given its ip and port, name or identity, as a String
	 */
	public virtual PeerNode GetPeerNode(string nodeIdentifier) {
		foreach (PeerNode pn in peers.MyPeers()) {
			Peer peer = pn.GetPeer();
			string nodeIpAndPort = "";
			if(peer != null) {
				nodeIpAndPort = peer.ToString();
			}
			string identity = pn.GetIdentityString();
			if(pn is DarknetPeerNode) {
				DarknetPeerNode dpn = (DarknetPeerNode) pn;
				string name = dpn.myName;
				if(identity.JEquals(nodeIdentifier) || nodeIpAndPort.JEquals(nodeIdentifier) || name.JEquals(nodeIdentifier)) {
					return pn;
				}
			} else {
				if(identity.JEquals(nodeIdentifier) || nodeIpAndPort.JEquals(nodeIdentifier)) {
					return pn;
				}
			}
		}
		return null;
	}

	public virtual bool IsHasStarted() {
		return hasStarted;
	}

	public virtual void QueueRandomReinsert(IKeyBlock block) {
		clientCore.QueueRandomReinsert(block);
	}

	public virtual string GetExtraPeerDataDir() {
		return extraPeerDataDir.GetPath();
	}

	public virtual bool NoConnectedPeers() {
		return !peers.AnyConnectedPeers();
	}

	public virtual double GetLocation() {
		return lm.GetLocation();
	}

	public virtual double GetLocationChangeSession() {
		return lm.GetLocChangeSession();
	}

	public virtual int GetAverageOutgoingSwapTime() {
		return lm.GetAverageSwapTime();
	}

	public virtual long GetSendSwapInterval() {
		return lm.GetSendSwapInterval();
	}

	public virtual int GetNumberOfRemotePeerLocationsSeenInSwaps() {
		return lm.numberOfRemotePeerLocationsSeenInSwaps;
	}

	public virtual bool IsAdvancedModeEnabled() {
		if(clientCore == null) return false;
		return clientCore.IsAdvancedModeEnabled();
	}

	public virtual bool IsFProxyJavascriptEnabled() {
		return clientCore.IsFProxyJavascriptEnabled();
	}

	// FIXME convert these kind of threads to Checkpointed's and implement a handler
	// using the PacketSender/Ticker. Would save a few threads.

	public virtual int GetNumARKFetchers() {
		int x = 0;
		foreach (PeerNode p in peers.MyPeers()) {
			if(p.IsFetchingARK()) x++;
		}
		return x;
	}

	// FIXME put this somewhere else
	private volatile object statsSync = new object();

	/** The total number of bytes of real data i.e.&nbsp;payload sent by the node */
	private long totalPayloadSent;

	public virtual void SentPayload(int len) {
		lock (statsSync) {
			totalPayloadSent += len;
		}
	}

	/**
	 * Get the total number of bytes of payload (real data) sent by the node
	 *
	 * @return Total payload sent in bytes
	 */
	public virtual long GetTotalPayloadSent() {
		lock (statsSync) {
			return totalPayloadSent;
		}
	}

	public virtual void SetName(string key) {
		 config.JGet("node").GetOption("name").SetValue(key);
	}

	public virtual ITicker GetTicker() {
		return ticker;
	}

	public virtual int GetUnclaimedFIFOSize() {
		return usm.GetUnclaimedFIFOSize();
	}

	/**
	 * Connect this node to another node (for purposes of testing)
	 */
	public virtual void ConnectToSeednode(SeedServerTestPeerNode node) {
		peers.AddPeer(node,false,false);
	}
	public virtual void Connect(Freenet.Node.Node node, FRIEND_TRUST trust, FRIEND_VISIBILITY visibility) {
		peers.Connect(node.darknetCrypto.ExportPublicFieldSet(), darknetCrypto.GetPacketMangler(), trust, visibility);
	}

	public virtual short MaxHTL() {
		return maxHTL;
	}

	public virtual int GetDarknetPortNumber() {
		return darknetCrypto.GetPortNumber();
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual int GetOutputBandwidthLimit() {
		return outputBandwidthLimit;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual int GetInputBandwidthLimit() {
		if(inputLimitDefault)
			return outputBandwidthLimit * 4;
		return inputBandwidthLimit;
	}

	/**
	 * @return total datastore size in bytes.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetStoreSize() {
		return maxTotalDatastoreSize;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void SetTimeSkewDetectedUserAlert() {
		if(timeSkewDetectedUserAlert == null) {
			timeSkewDetectedUserAlert = new TimeSkewDetectedUserAlert();
			clientCore.GetAlerts().Register(timeSkewDetectedUserAlert);
		}
	}

	public virtual FileInfo GetNodeDir() { return nodeDir.Dir(); }
	public virtual FileInfo GetCfgDir() { return cfgDir.Dir(); }
	public virtual FileInfo GetUserDir() { return userDir.Dir(); }
	public virtual FileInfo GetRunDir() { return runDir.Dir(); }
	public virtual FileInfo GetStoreDir() { return storeDir.Dir(); }
	public virtual FileInfo GetPluginDir() { return pluginDir.Dir(); }

	public virtual ProgramDirectory NodeDir() { return nodeDir; }
	public virtual ProgramDirectory CfgDir() { return cfgDir; }
	public virtual ProgramDirectory UserDir() { return userDir; }
	public virtual ProgramDirectory RunDir() { return runDir; }
	public virtual ProgramDirectory StoreDir() { return storeDir; }
	public virtual ProgramDirectory PluginDir() { return pluginDir; }


	public virtual DarknetPeerNode CreateNewDarknetNode(SimpleFieldSet fs, FRIEND_TRUST trust, FRIEND_VISIBILITY visibility) {
		return new DarknetPeerNode(fs, this, darknetCrypto, false, trust, visibility);
	}

	public virtual OpennetPeerNode CreateNewOpennetNode(SimpleFieldSet fs) {
		if(opennet == null) throw new OpennetDisabledException("Opennet is not currently enabled");
		return new OpennetPeerNode(fs, this, opennet.GetCrypto(), opennet, false);
	}

	public virtual SeedServerTestPeerNode CreateNewSeedServerTestPeerNode(SimpleFieldSet fs) {
		if(opennet == null) throw new OpennetDisabledException("Opennet is not currently enabled");
		return new SeedServerTestPeerNode(fs, this, opennet.GetCrypto(), true);
	}

	public virtual OpennetPeerNode AddNewOpennetNode(SimpleFieldSet fs, ConnectionType connectionType) {
		// FIXME: perhaps this should throw OpennetDisabledExcemption rather than returing false?
		if(opennet == null) return null;
		return opennet.AddNewOpennetNode(fs, connectionType, false);
	}

	public virtual byte[] GetOpennetPubKeyHash() {
		return opennet.GetCrypto().GetEcdsaPubKeyHash();
	}

	public virtual byte[] GetDarknetPubKeyHash() {
		return darknetCrypto.GetEcdsaPubKeyHash();
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool IsOpennetEnabled() {
		return opennet != null;
	}

	public virtual SimpleFieldSet ExportDarknetPublicFieldSet() {
		return darknetCrypto.ExportPublicFieldSet();
	}

	public virtual SimpleFieldSet ExportOpennetPublicFieldSet() {
		return opennet.GetCrypto().ExportPublicFieldSet();
	}

	public virtual SimpleFieldSet ExportDarknetPrivateFieldSet() {
		return darknetCrypto.ExportPrivateFieldSet();
	}

	public virtual SimpleFieldSet ExportOpennetPrivateFieldSet() {
		return opennet.GetCrypto().ExportPrivateFieldSet();
	}

	/**
	 * Should the IP detection code only use the IP address override and the bindTo information,
	 * rather than doing a full detection?
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool DontDetect() {
		// Only return true if bindTo is set on all ports which are in use
		if(!darknetCrypto.GetBindTo().IsRealInternetAddress(false, true, false)) return false;
		if(opennet != null) {
			if(opennet.GetCrypto().GetBindTo().IsRealInternetAddress(false, true, false)) return false;
		}
		return true;
	}

	public virtual int GetOpennetFNPPort() {
		if(opennet == null) return -1;
		return opennet.GetCrypto().GetPortNumber();
	}

	public virtual OpennetManager GetOpennet() {
		return opennet;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool PassOpennetRefsThroughDarknet() {
		return passOpennetRefsThroughDarknet;
	}

	/**
	 * Get the set of public ports that need to be forwarded. These are internal
	 * ports, not necessarily external - they may be rewritten by the NAT.
	 * @return A Set of ForwardPort's to be fed to port forward plugins.
	 */
	public virtual ISet<ForwardPort> GetPublicInterfacePorts() {
		HashSet<ForwardPort> set = new HashSet<ForwardPort>();
		// FIXME IPv6 support
		set.JAdd(new ForwardPort("darknet", false, ForwardPort.PROTOCOL_UDP_IPV4, darknetCrypto.GetPortNumber()));
		if(opennet != null) {
			NodeCrypto crypto = opennet.GetCrypto();
			if(crypto != null) {
				set.JAdd(new ForwardPort("opennet", false, ForwardPort.PROTOCOL_UDP_IPV4, crypto.GetPortNumber()));
			}
		}
		return set;
	}

	/**
	 * Get the time since the node was started in milliseconds.
	 *
	 * @return Uptime in milliseconds
	 */
	public virtual long GetUptime() {
		if(usm == null) return Java.CurrentTimeMillis() - startupTime; // minimal node
		return Java.CurrentTimeMillis() - usm.GetStartedTime();
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual UdpSocketHandler[] GetPacketSocketHandlers() {
		// FIXME better way to get these!
		if(opennet != null) {
			return new UdpSocketHandler[] { darknetCrypto.GetSocket(), opennet.GetCrypto().GetSocket() };
			// TODO Auto-generated method stub
		} else {
			return new UdpSocketHandler[] { darknetCrypto.GetSocket() };
		}
	}

	public virtual int GetMaxOpennetPeers() {
		return maxOpennetPeers;
	}

	public virtual void OnAddedValidIP() {
		OpennetManager om;
		lock (this) {
			om = opennet;
		}
		if(om != null) {
			Announcer announcer = om.GetAnnouncer();
			if(announcer != null) {
				announcer.MaybeSendAnnouncement();
			}
		}
	}

	public virtual bool IsSeednode() {
		return acceptSeedConnections;
	}

	/**
	 * Returns true if the packet receiver should try to decode/process packets that are not from a peer (i.e. from a seed connection)
	 * The packet receiver calls this upon receiving an unrecognized packet.
	 */
	public virtual bool WantAnonAuth(bool isOpennet) {
		if(isOpennet)
			return opennet != null && acceptSeedConnections;
		else
			return false;
	}

	// FIXME make this configurable
	// Probably should wait until we have non-opennet anon auth so we can add it to NodeCrypto.
	public virtual bool WantAnonAuthChangeIP(bool isOpennet) {
		return !isOpennet;
	}

	public virtual bool OpennetDefinitelyPortForwarded() {
		OpennetManager om;
		lock (this) {
			om = this.opennet;
		}
		if(om == null) return false;
		NodeCrypto crypto = om.GetCrypto();
		if(crypto == null) return false;
		return crypto.DefinitelyPortForwarded();
	}

	public virtual bool DarknetDefinitelyPortForwarded() {
		if(darknetCrypto == null) return false;
		return darknetCrypto.DefinitelyPortForwarded();
	}

	public virtual bool HasKey(Key key, bool canReadClientCache, bool forULPR) {
		// FIXME optimise!
		if(key is NodeCHK)
			return Fetch((NodeCHK)key, true, canReadClientCache, false, false, forULPR, null) != null;
		else
			return Fetch((NodeSSK)key, true, canReadClientCache, false, false, forULPR, null) != null;
	}

	/**
	 * Warning: does not announce change in location!
	 */
	public virtual void SetLocation(double loc) {
		lm.SetLocation(loc);
	}

	public virtual bool PeersWantKey(Key key) {
		return failureTable.PeersWantKey(key, null);
	}

	private SimpleUserAlert alertMTUTooSmall;

	/**
	 * @deprecated Use {@link #getNonPersistentClientBulk()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly IRequestClient nonPersistentClientBulk = new RequestClientBuilder().Build();

	/**
	 * @deprecated Use {@link #getNonPersistentClientRT()} instead of accessing this directly.
	 */
	/* It’s not the field that is deprecated but accessing it directly is. */
	public readonly IRequestClient nonPersistentClientRT = new RequestClientBuilder().RealTime().Build();

	public virtual void SetDispatcherHook(INodeDispatcherCallback cb) {
		this.dispatcher.SetHook(cb);
	}

	public virtual bool ShallWePublishOurPeersLocation() {
		return publishOurPeersLocation;
	}

	public virtual bool ShallWeRouteAccordingToOurPeersLocation(int htl) {
		return routeAccordingToOurPeersLocation && htl > 1;
	}

	/** Can be called to decrypt client.dat* etc, or can be called when switching from another 
	 * security level to HIGH. */
	public virtual void SetMasterPassword(string password, bool inFirstTimeWizard) {
		MasterKeys k;
		lock (this) {
		    if(keys == null) {
		        // Decrypting.
		        keys = MasterKeys.JRead(masterKeysFile, secureRandom, password);
		        databaseKey = keys.CreateDatabaseKey();
		    } else {
		        // Setting password when changing to HIGH from another mode.
		        keys.ChangePassword(masterKeysFile, password, secureRandom);
		        return;
		    }
		    k = keys;
		}
		SetPasswordInner(k, inFirstTimeWizard);
	}

	private void SetPasswordInner(MasterKeys keys, bool inFirstTimeWizard) {
	    MasterSecret secret = keys.GetPersistentMasterSecret();
        clientCore.SetupMasterSecret(secret);
		bool wantClientCache = false;
		bool wantDatabase = false;
		lock (this) {
			wantClientCache = clientCacheAwaitingPassword;
			wantDatabase = databaseAwaitingPassword;
			databaseAwaitingPassword = false;
		}
		if(wantClientCache)
			ActivatePasswordedClientCache(keys);
		if(wantDatabase)
			LateSetupDatabase(keys.CreateDatabaseKey());
	}


	private void ActivatePasswordedClientCache(MasterKeys keys) {
		lock (this) {
			if(clientCacheType.JEquals("ram")) {
				Console.Error.WriteLine("RAM client cache cannot be passworded!");
				return;
			}
			if(!clientCacheType.JEquals("salt-hash")) {
				Console.Error.WriteLine("Unknown client cache type, cannot activate passworded store: "+clientCacheType);
				return;
			}
		}
		IRunnable migrate = new MigrateOldStoreData(this, true);
		string suffix = GetStoreSuffix();
		try {
			InitSaltHashClientCacheFS(suffix, true, keys.clientCacheMasterKey);
		} catch (NodeInitException e) {
			Logger.Error(this, "Unable to activate passworded client cache", e);
			Console.Error.WriteLine("Unable to activate passworded client cache: "+e);
			e.PrintStackTrace();
			return;
		}

		lock (this) {
			clientCacheAwaitingPassword = false;
		}

		executor.Execute(migrate, "Migrate data from previous store");
	}

	public virtual void ChangeMasterPassword(string oldPassword, string newPassword, bool inFirstTimeWizard) {
		if(securityLevels.GetPhysicalThreatLevel() == PHYSICAL_THREAT_LEVEL.MAXIMUM)
			Logger.Error(this, "Changing password while physical threat level is at MAXIMUM???");
		if(masterKeysFile.JExists()) {
			keys.ChangePassword(masterKeysFile, newPassword, secureRandom);
			SetPasswordInner(keys, inFirstTimeWizard);
		} else {
			SetMasterPassword(newPassword, inFirstTimeWizard);
		}
	}

	public partial class AlreadySetPasswordException : Exception {

	   internal static long serialVersionUID = -7328456475029374032L;

	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual FileInfo GetMasterPasswordFile() {
		return masterKeysFile;
	}

	internal virtual bool HasPanicked() {
		return hasPanicked;
	}

	public virtual void Panic() {
		hasPanicked = true;
		clientCore.GetClientLayerPersister().Panic();
		clientCore.GetClientLayerPersister().KillAndWaitForNotRunning();
		try {
			MasterKeys.KillMasterKeys(GetMasterPasswordFile());
		} catch (IOException e) {
			Console.Error.WriteLine("Unable to wipe master passwords key file!");
			Console.Error.WriteLine("Please delete " + GetMasterPasswordFile()
					   + " to ensure that nobody can recover your old downloads.");
		}
		// persistent-temp will be cleaned on restart.
	}

	public virtual void FinishPanic() {
		WrapperManager.Restart();
		Environment.Exit(0);
	}


	public virtual bool AwaitingPassword() {
		if(clientCacheAwaitingPassword) return true;
		if(databaseAwaitingPassword) return true;
		return false;
	}

	public virtual bool WantEncryptedDatabase() {
	    return this.securityLevels.GetPhysicalThreatLevel() != PHYSICAL_THREAT_LEVEL.LOW;
	}
	
	public virtual bool WantNoPersistentDatabase() {
	    return this.securityLevels.GetPhysicalThreatLevel() == PHYSICAL_THREAT_LEVEL.MAXIMUM;
	}

	public virtual bool HasDatabase() {
	    return !clientCore.GetClientLayerPersister().IsKilledOrNotLoaded();
	}

        /**
         * @return canonical path of the database file in use.
         */
        public virtual string GetDatabasePath() {
            return clientCore.GetClientLayerPersister().GetWriteFilename().ToString();
        }

	/** Should we commit the block to the store rather than the cache?
	 *
	 * <p>We used to check whether we are a sink by checking whether any peer has
	 * a closer location than we do. Then we made low-uptime nodes exempt from
	 * this calculation: if we route to a low uptime node with a closer location,
	 * we want to store it anyway since he may go offline. The problem was that
	 * if we routed to a low-uptime node, and there was another option that wasn't
	 * low-uptime but was closer to the target than we were, then we would not
	 * store in the store. Also, routing isn't always by the closest peer location:
	 * FOAF and per-node failure tables change it. So now, we consider the nodes
	 * we have actually routed to:</p>
	 *
	 * <p>Store in datastore if our location is closer to the target than:</p><ol>
	 * <li>the source location (if any, and ignoring if low-uptime)</li>
	 * <li>the locations of the nodes we just routed to (ditto)</li>
	 * </ol>
	 *
	 * @param key
	 * @param source
	 * @param routedTo
	 * @return
	 */
	public virtual bool ShouldStoreDeep(Key key, PeerNode source, PeerNode[] routedTo) {
    	double myLoc = GetLocation();
    	double target = key.ToNormalizedDouble();
    	double myDist = Location.Distance(myLoc, target);

    	// First, calculate whether we would have stored it using the old formula.
    	if(logMINOR) Logger.Minor(this, "Should store for "+key+" ?");
    	// Don't sink store if any of the nodes we routed to, or our predecessor, is both high-uptime and closer to the target than we are.
    	if(source != null && !source.IsLowUptime()) {
    		if(Location.Distance(source, target) < myDist) {
    	    	if(logMINOR) Logger.Minor(this, "Not storing because source is closer to target for "+key+" : "+source);
    			return false;
    		}
    	}
    	foreach (PeerNode pn in routedTo) {
    		if(Location.Distance(pn, target) < myDist && !pn.IsLowUptime()) {
    	    	if(logMINOR) Logger.Minor(this, "Not storing because peer "+pn+" is closer to target for "+key+" his loc "+pn.GetLocation()+" my loc "+myLoc+" target is "+target);
    			return false;
    		} else {
    			if(logMINOR) Logger.Minor(this, "Should store maybe, peer "+pn+" loc = "+pn.GetLocation()+" my loc is "+myLoc+" target is "+target+" low uptime is "+pn.IsLowUptime());
    		}
    	}
    	if(logMINOR) Logger.Minor(this, "Should store returning true for "+key+" target="+target+" myLoc="+myLoc+" peers: "+routedTo.Length);
    	return true;
	}


	public virtual bool GetWriteLocalToDatastore() {
		return writeLocalToDatastore;
	}

	public virtual bool GetUseSlashdotCache() {
		return useSlashdotCache;
	}

	// FIXME remove the visibility alert after a few builds.

	public virtual void CreateVisibilityAlert() {
		lock (this) {
			if(showFriendsVisibilityAlert) return;
			showFriendsVisibilityAlert = true;
		}
		// Wait until startup completed.
		this.GetTicker().QueueTimedJob(new Runnable(() => {
				config.Store();
			}), 0);
		RegisterFriendsVisibilityAlert();
	}
	
	private IUserAlert visibilityAlert;
	
	private void RegisterFriendsVisibilityAlert() {
		if(clientCore == null || clientCore.GetAlerts() == null) {
			// Wait until startup completed.
			this.GetTicker().QueueTimedJob(new Runnable(() => {
					RegisterFriendsVisibilityAlert();
				}), 0);
			return;
		}
		clientCore.GetAlerts().Register(visibilityAlert);
	}
	
	private void UnregisterFriendsVisibilityAlert() {
		clientCore.GetAlerts().Unregister(visibilityAlert);
	}

	public virtual int GetMinimumMTU() {
		int mtu;
		lock (this) {
			mtu = maxPacketSize;
		}
		if(ipDetector != null) {
			int detected = ipDetector.GetMinimumDetectedMTU();
			if(detected < mtu) return detected;
		}
		return mtu;
	}


	public virtual void UpdateMTU() {
		this.darknetCrypto.GetSocket().CalculateMaxPacketSize();
		OpennetManager om = opennet;
		if(om != null) {
			om.GetCrypto().GetSocket().CalculateMaxPacketSize();
		}
	}


	public static bool IsTestnetEnabled() {
		return false;
	}

	/**
	 * Create a thread-safe random generator with a random seed for non-cryptographic use.
	 */
	public virtual MersenneTwister CreateRandom() {
		byte[] buf = new byte[16];
		random.NextBytes(buf);
		return MersenneTwister.CreateSynchronized(buf);
	}
	
	public virtual bool EnableNewLoadManagement(bool realTimeFlag) {
		NodeStats stats = this.nodeStats;
		if(stats == null) {
			Logger.Error(this, "Calling enableNewLoadManagement before Node constructor completes! FIX THIS!", new Exception("error"));
			return false;
		}
		return stats.EnableNewLoadManagement(realTimeFlag);
	}
	
	/** FIXME move to Probe.java? */
	public virtual bool EnableRoutedPing() {
		return enableRoutedPing;
	}


	public virtual bool UpdateIsUrgent() {
		OpennetManager om = GetOpennet();
		if(om != null) {
			if(om.GetAnnouncer() != null && om.GetAnnouncer().IsWaitingForUpdater())
				return true;
		}
		if(peers.GetPeerNodeStatusSize(PeerManager.PEER_NODE_STATUS_TOO_NEW, true) > PeerManager.OUTDATED_MIN_TOO_NEW_DARKNET)
			return true;
		return false;
	}


    public virtual byte[] GetPluginStoreKey(string storeIdentifier) {
        DatabaseKey key;
        lock (this) {
            key = databaseKey;
        }
        if(key != null)
            return key.GetPluginStoreKey(storeIdentifier);
        else
            return null;
    }

	public virtual PluginManager GetPluginManager() {
		return pluginManager;
	}


    internal virtual DatabaseKey GetDatabaseKey() {
        return databaseKey;
    }

    public virtual INodeDiagnostics GetNodeDiagnostics() {
        return nodeDiagnostics;
    }

    public virtual bool IsNodeDiagnosticsEnabled() {
        return enableNodeDiagnostics;
    }

    public virtual NodeStats GetNodeStats() {
        return nodeStats;
    }

    public virtual PersistentConfig GetConfig() {
        return config;
    }

    public virtual NodeGetPubkey GetGetPubKey() {
        return getPubKey;
    }

    public virtual NodeIPDetector GetIpDetector() {
        return ipDetector;
    }

    public virtual bool IsDisableProbabilisticHTLs() {
        return disableProbabilisticHTLs;
    }

    public virtual RequestTracker GetTracker() {
        return tracker;
    }

    public virtual PeerManager GetPeers() {
        return peers;
    }

    public virtual RandomSource GetRandom() {
        return random;
    }

    public virtual JavaSecureRandom GetSecureRandom() {
        return secureRandom;
    }

    public virtual JavaRandom GetFastWeakRandom() {
        return fastWeakRandom;
    }

    public virtual NodeCrypto GetDarknetCrypto() {
        return darknetCrypto;
    }

    public virtual IExecutor GetExecutor() {
        return executor;
    }

    public virtual PacketSender GetPacketSender() {
        return ps;
    }

    public virtual DNSRequester GetDNSRequester() {
        return dnsr;
    }

    public virtual NodeDispatcher GetDispatcher() {
        return dispatcher;
    }

    public virtual UptimeEstimator GetUptimeEstimator() {
        return uptime;
    }

    public virtual TokenBucket GetOutputThrottle() {
        return outputThrottle;
    }

    public virtual bool IsThrottleLocalData() {
        return throttleLocalData;
    }

    public virtual bool IsEnableARKs() {
        return enableARKs;
    }

    public virtual bool IsEnablePerNodeFailureTables() {
        return enablePerNodeFailureTables;
    }

    public virtual bool IsEnableULPRDataPropagation() {
        return enableULPRDataPropagation;
    }

    public virtual bool IsEnableSwapping() {
        return enableSwapping;
    }

    public virtual bool IsEnableSwapQueueing() {
        return enableSwapQueueing;
    }

    public virtual bool IsEnablePacketCoalescing() {
        return enablePacketCoalescing;
    }

    public virtual IOStatisticCollector GetCollector() {
        return collector;
    }

    public virtual NodeClientCore GetClientCore() {
        return clientCore;
    }

    public virtual FailureTable GetFailureTable() {
        return failureTable;
    }

    public virtual int GetLastVersion() {
        return lastVersion;
    }

    public virtual SecurityLevels GetSecurityLevels() {
        return securityLevels;
    }

    public virtual FreenetInetAddress GetFreenetLocalhostAddress() {
        return fLocalhostAddress;
    }

    public virtual FetchContext GetArkFetcherContext() {
        return arkFetcherContext;
    }

    public virtual long GetLastBootId() {
        return lastBootID;
    }

    public virtual long GetBootId() {
        return bootID;
    }

    public virtual long GetStartupTime() {
        return startupTime;
    }

    public virtual IRequestClient GetNonPersistentClientBulk() {
        return nonPersistentClientBulk;
    }

    public virtual IRequestClient GetNonPersistentClientRT() {
        return nonPersistentClientRT;
    }

    public virtual PubkeyStore GetOldPK() {
        return oldPK;
    }

    public virtual PubkeyStore GetOldPKCache() {
        return oldPKCache;
    }

    public virtual PubkeyStore GetOldPKClientCache() {
        return oldPKClientCache;
    }


	public partial class TrafficClassCallback : StringCallback, IEnumerableOptionCallback {
	internal Freenet.Node.Node outer;
	internal TrafficClassCallback(Freenet.Node.Node outer) { this.outer = outer; }

			 public override string Get() {
				 return outer.trafficClass.Name();
			 }

			 public override void Set(string tcName) {
				 try {
					 outer.trafficClass = TrafficClass.FromNameOrValue(tcName);
				 } catch (ArgumentException e) {
					 throw new InvalidConfigValueException(e);
				 }
				 throw new NodeNeedRestartException("TrafficClass cannot change on the fly");
			 }

			 public virtual string[] GetPossibleValues() {
				 List<string> array = new List<string>();
				 foreach (TrafficClass tc in TrafficClass.Values())
					 array.JAdd(tc.Name());
				 return array.JToArray<string>();
			 }
		 	public string JGet() => Get();
}

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}

	public partial class Runnable_Anon1 : IRunnable {
	internal Freenet.Node.Node outer;

		internal Runnable_Anon1(Freenet.Node.Node outer) : base() { this.outer = outer; }

			
			internal long tLastAdded = -1;

			internal virtual void Recurse(FileInfo f) {
				if(outer.isPRNGReady)
					return;
				ExtendTimeouts();
				FileInfo[] subDirs = f.ListFiles(Anon.Of(new Anon_FileFilter(), __a => { __a.accept_ = (pathname) => {
						return pathname.JExists() && pathname.CanRead() && pathname.IsDirectory();
					}; }));


				// @see http://bugs.sun.com/bugdatabase/view_bug.do?bug_id=5086412
				if(subDirs != null)
					foreach (FileInfo currentDir in subDirs)
						Recurse(currentDir);
			}

			public virtual void Run() {
				try {
					// Delay entropy generation helper hack if enough entropy available
					JavaThread.Sleep(100);
				} catch (ThreadInterruptedException e) {
				}
				if(outer.isPRNGReady)
					return;
				Console.WriteLine("Not enough entropy available.");
				Console.WriteLine("Trying to gather entropy (randomness) by reading the disk...");
				if(JavaFile.separatorChar == '/') {
					if(new FileInfo("/dev/hwrng").JExists())
						Console.WriteLine("/dev/hwrng exists - have you installed rng-tools?");
					else
						Console.WriteLine("You should consider installing a better random number generator e.g. haveged.");
				}
				ExtendTimeouts();
				foreach (FileInfo root in JavaFile.ListRoots()) {
					if(outer.isPRNGReady)
						return;
					Recurse(root);
				}
			}
			
			/** This is ridiculous, but for some users it can take more than an hour, and timing out sucks
			 * a few bytes and then times out again. :( */
			internal static readonly int EXTEND_BY = 60*60*1000;
			
			internal virtual void ExtendTimeouts() {
				long now = Java.CurrentTimeMillis();
				if(now - tLastAdded < EXTEND_BY/2) return;
				long target = tLastAdded + EXTEND_BY;
				while(target < now)
					target += EXTEND_BY;
				long extend = target - now;
				; // Assert(extend < int.MaxValue)
				; // Assert(extend > 0)
				WrapperManager.SignalStarting((int)extend);
				tLastAdded = now;
			}

		
	}

	public partial class StringCallback_Anon1 : StringCallback {
	internal Freenet.Node.Node outer;

		internal StringCallback_Anon1(Freenet.Node.Node outer) : base() { this.outer = outer; }


				public override string Get() {
					if(outer.masterKeysFile == null) return "none";
					else return outer.masterKeysFile.GetPath();
				}

				public override void Set(string val) {
					// FIXME l10n
					// FIXME wipe the old one and move
					throw new InvalidConfigValueException("Node.masterKeyFile cannot be changed on the fly, you must shutdown, wipe the old file and reconfigure");
				}

		
		public string JGet() => Get();
}

	public partial class BooleanCallback_Anon1 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon1(Freenet.Node.Node outer) : base() { this.outer = outer; }


			public override bool Get() {
				lock (outer) {
					return outer.showFriendsVisibilityAlert;
				}
			}

			public override void Set(bool val) {
				lock (this) {
					if(val == outer.showFriendsVisibilityAlert) return;
					if(val) return;
				}
				outer.UnregisterFriendsVisibilityAlert();
			}
			
			
			
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon2 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon2(Freenet.Node.Node outer) : base() { this.outer = outer; }


					public override bool Get() {
						return outer.disableProbabilisticHTLs;
					}

					public override void Set(bool val) {
						outer.disableProbabilisticHTLs = val;
					}

		
		public bool JGet() => Get();
}

	public partial class ShortCallback_Anon1 : ShortCallback {
	internal Freenet.Node.Node outer;

		internal ShortCallback_Anon1(Freenet.Node.Node outer) : base() { this.outer = outer; }


					public override short Get() {
						return outer.maxHTL;
					}

					public override void Set(short val) {
						if(val < 0) throw new InvalidConfigValueException("Impossible max HTL");
						outer.maxHTL = val;
					}
		
		public short JGet() => Get();
}

	public partial class BooleanCallback_Anon3 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon3(Freenet.Node.Node outer) : base() { this.outer = outer; }


			public override bool Get() {
				return outer.enableARKs;
			}

			public override void Set(bool val) {
				throw new InvalidConfigValueException("Cannot change on the fly");
			}

			public override bool IsReadOnly() {
				        return true;
			        }
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon4 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon4(Freenet.Node.Node outer) : base() { this.outer = outer; }


			public override bool Get() {
				return outer.enablePerNodeFailureTables;
			}

			public override void Set(bool val) {
				throw new InvalidConfigValueException("Cannot change on the fly");
			}

			public override bool IsReadOnly() {
				        return true;
			      }
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon5 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon5(Freenet.Node.Node outer) : base() { this.outer = outer; }


			public override bool Get() {
				return outer.enableULPRDataPropagation;
			}

			public override void Set(bool val) {
				throw new InvalidConfigValueException("Cannot change on the fly");
			}

			public override bool IsReadOnly() {
				        return true;
			        }
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon6 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon6(Freenet.Node.Node outer) : base() { this.outer = outer; }


			public override bool Get() {
				return outer.enableSwapping;
			}

			public override void Set(bool val) {
				throw new InvalidConfigValueException("Cannot change on the fly");
			}

			public override bool IsReadOnly() {
				        return true;
			        }
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon7 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon7(Freenet.Node.Node outer) : base() { this.outer = outer; }


			public override bool Get() {
				return outer.publishOurPeersLocation;
			}

			public override void Set(bool val) {
				outer.publishOurPeersLocation = val;
			}
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon8 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon8(Freenet.Node.Node outer) : base() { this.outer = outer; }


			public override bool Get() {
				return outer.routeAccordingToOurPeersLocation;
			}

			public override void Set(bool val) {
				outer.routeAccordingToOurPeersLocation = val;
			}
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon9 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon9(Freenet.Node.Node outer) : base() { this.outer = outer; }

			public override bool Get() {
				return outer.enableSwapQueueing;
			}

			public override void Set(bool val) {
				outer.enableSwapQueueing = val;
			}

		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon10 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon10(Freenet.Node.Node outer) : base() { this.outer = outer; }

			public override bool Get() {
				return outer.enablePacketCoalescing;
			}

			public override void Set(bool val) {
				outer.enablePacketCoalescing = val;
			}

		
		public bool JGet() => Get();
}

	public partial class Thread_Anon1 : JavaThread {
	internal Freenet.Node.Node outer;

		internal Thread_Anon1(Freenet.Node.Node outer) : base() { this.outer = outer; }

			public override void Run() {
				if (outer.opennet != null)
					outer.opennet.Stop(false);
			}
		
	}

	public partial class Thread_Anon2 : JavaThread {
	internal Freenet.Node.Node outer;

		internal Thread_Anon2(Freenet.Node.Node outer) : base() { this.outer = outer; }

			public override void Run() {
				outer.darknetCrypto.Stop();
			}
		
	}

	public partial class IntCallback_Anon1 : IntCallback {
	internal Freenet.Node.Node outer;

		internal IntCallback_Anon1(Freenet.Node.Node outer) : base() { this.outer = outer; }

			public override int Get() {
				//return BlockTransmitter.getHardBandwidthLimit();
				return outer.outputBandwidthLimit;
			}
			public override void Set(int obwLimit) {
				BandwidthManager.CheckOutputBandwidthLimit(obwLimit);
				try {
					outer.outputThrottle.ChangeNanosAndBucketSize(TimeUnit.SECONDS.ToNanos(1) / obwLimit, obwLimit/2);
				} catch (ArgumentException e) {
					throw new InvalidConfigValueException(e);
				}
				lock (outer) {
					outer.outputBandwidthLimit = obwLimit;
				}
			}
		
		public int JGet() => Get();
}

	public partial class IntCallback_Anon2 : IntCallback {
	internal Freenet.Node.Node outer;

		internal IntCallback_Anon2(Freenet.Node.Node outer) : base() { this.outer = outer; }

			public override int Get() {
				if(outer.inputLimitDefault) return -1;
				return outer.inputBandwidthLimit;
			}
			public override void Set(int ibwLimit) {
				lock (outer) {
					BandwidthManager.CheckInputBandwidthLimit(ibwLimit);

					if(ibwLimit == -1) {
						outer.inputLimitDefault = true;
						ibwLimit = outer.outputBandwidthLimit * 4;
					} else {
						outer.inputLimitDefault = false;
					}

					outer.inputBandwidthLimit = ibwLimit;
				}
			}
		
		public int JGet() => Get();
}

	public partial class LongCallback_Anon1 : LongCallback {
	internal Freenet.Node.Node outer;

		internal LongCallback_Anon1(Freenet.Node.Node outer) : base() { this.outer = outer; }

			public override long Get() {
				return outer.amountOfDataToCheckCompressionRatio;
			}
			public override void Set(long amountOfDataToCheckCompressionRatio) {
				lock (outer) {
					if (amountOfDataToCheckCompressionRatio < 0 || amountOfDataToCheckCompressionRatio > 100 * 1024 * 1024) {
						Logger.Normal(typeof(Node), "Amount of data to check for compression should be 100 MiB max, "
								+ amountOfDataToCheckCompressionRatio + " bytes selected");
						return;
					}

					outer.amountOfDataToCheckCompressionRatio = amountOfDataToCheckCompressionRatio;
				}
			}
		
		public long JGet() => Get();
}

	public partial class IntCallback_Anon3 : IntCallback {
	internal Freenet.Node.Node outer;

		internal IntCallback_Anon3(Freenet.Node.Node outer) : base() { this.outer = outer; }

			public override int Get() {
				return outer.minimumCompressionPercentage;
			}
			public override void Set(int minimumCompressionPercentage) {
				lock (outer) {
					if (minimumCompressionPercentage < 0 || minimumCompressionPercentage > 100) {
						Logger.Normal(typeof(Node), "Wrong minimum compression percentage: must be between 0 and 100, but is " + minimumCompressionPercentage);
						return;
					}

					outer.minimumCompressionPercentage = minimumCompressionPercentage;
				}
			}
		
		public int JGet() => Get();
}

	public partial class BooleanCallback_Anon11 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon11(Freenet.Node.Node outer) : base() { this.outer = outer; }

			public override bool Get() {
				return outer.connectionSpeedDetection;
			}
			public override void Set(bool connectionSpeedDetection) {
				lock (outer) {
					outer.connectionSpeedDetection = connectionSpeedDetection;
				}
			}
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon12 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon12(Freenet.Node.Node outer) : base() { this.outer = outer; }


			public override bool Get() {
				return outer.throttleLocalData;
			}

			public override void Set(bool val) {
				outer.throttleLocalData = val;
			}

		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon13 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon13(Freenet.Node.Node outer) : base() { this.outer = outer; }

			public override bool Get() {
				return outer.isAllowedToConnectToSeednodes;
			}
			public override void Set(bool val) {
				if (Get().JEquals(val))
					        return;
				lock (outer) {
					outer.isAllowedToConnectToSeednodes = val;
					if(outer.opennet != null)
						throw new NodeNeedRestartException(outer.L10n("connectToSeednodesCannotBeChangedMustDisableOpennetOrReboot"));
				}
			}
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon14 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon14(Freenet.Node.Node outer) : base() { this.outer = outer; }

			public override bool Get() {
				lock (outer) {
					return outer.opennet != null;
				}
			}
			public override void Set(bool val) {
				OpennetManager o;
				lock (outer) {
					if(val == (outer.opennet != null)) return;
					if(val) {
						try {
							o = outer.opennet = new OpennetManager(outer, outer.opennetCryptoConfig, Java.CurrentTimeMillis(), outer.isAllowedToConnectToSeednodes);
						} catch (NodeInitException e) {
							outer.opennet = null;
							throw new InvalidConfigValueException(e.Message);
						}
					} else {
						o = outer.opennet;
						outer.opennet = null;
					}
				}
				if(val) o.Start();
				else o.Stop(true);
				outer.ipDetector.ipDetectorManager.NotifyPortChange(outer.GetPublicInterfacePorts());
			}
		
		public bool JGet() => Get();
}

	public partial class IntCallback_Anon4 : IntCallback {
	internal Freenet.Node.Node outer;

		internal IntCallback_Anon4(Freenet.Node.Node outer) : base() { this.outer = outer; }

					public override int Get() {
						return outer.maxOpennetPeers;
					}
					public override void Set(int inputMaxOpennetPeers) {
						if(inputMaxOpennetPeers < 0) throw new InvalidConfigValueException(outer.L10n("mustBePositive"));
						if(inputMaxOpennetPeers > OpennetManager.MAX_PEERS_FOR_SCALING) throw new InvalidConfigValueException(outer.L10n("maxOpennetPeersMustBeTwentyOrLess", "maxpeers", JavaString.ValueOf(OpennetManager.MAX_PEERS_FOR_SCALING)));
						outer.maxOpennetPeers = inputMaxOpennetPeers;
						}
					
		public int JGet() => Get();
}

	public partial class SecurityLevelListener_Anon1 : ISecurityLevelListener<NETWORK_THREAT_LEVEL> {
	internal Freenet.Node.Node outer;

		internal SecurityLevelListener_Anon1(Freenet.Node.Node outer) { this.outer = outer; }


			public virtual void OnChange(NETWORK_THREAT_LEVEL oldLevel, NETWORK_THREAT_LEVEL newLevel) {
				if(newLevel == NETWORK_THREAT_LEVEL.HIGH
						|| newLevel == NETWORK_THREAT_LEVEL.MAXIMUM) {
					OpennetManager om;
					lock (outer) {
						om = outer.opennet;
						if(om != null)
							outer.opennet = null;
					}
					if(om != null) {
						om.Stop(true);
						outer.ipDetector.ipDetectorManager.NotifyPortChange(outer.GetPublicInterfacePorts());
					}
				} else if(newLevel == NETWORK_THREAT_LEVEL.NORMAL
						|| newLevel == NETWORK_THREAT_LEVEL.LOW) {
					OpennetManager o = null;
					lock (outer) {
						if(outer.opennet == null) {
							try {
								o = outer.opennet = new OpennetManager(outer, outer.opennetCryptoConfig, Java.CurrentTimeMillis(), outer.isAllowedToConnectToSeednodes);
							} catch (NodeInitException e) {
								outer.opennet = null;
								Logger.Error(this, "UNABLE TO ENABLE OPENNET: "+e, e);
								outer.clientCore.GetAlerts().Register(new SimpleUserAlert(false, outer.L10n("enableOpennetFailedTitle"), outer.L10n("enableOpennetFailed", "message", e.Message), outer.L10n("enableOpennetFailed", "message", e.Message), IUserAlert.ERROR));
							}
						}
					}
					if(o != null) {
						o.Start();
						outer.ipDetector.ipDetectorManager.NotifyPortChange(outer.GetPublicInterfacePorts());
					}
				}
				outer.config.Store();
			}

		
	}

	public partial class BooleanCallback_Anon15 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon15(Freenet.Node.Node outer) : base() { this.outer = outer; }


			public override bool Get() {
				return outer.acceptSeedConnections;
			}

			public override void Set(bool val) {
				outer.acceptSeedConnections = val;
			}

		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon16 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon16(Freenet.Node.Node outer) : base() { this.outer = outer; }


					public override bool Get() {
						lock (outer) {
							return outer.passOpennetRefsThroughDarknet;
						}
					}

					public override void Set(bool val) {
						lock (outer) {
							outer.passOpennetRefsThroughDarknet = val;
						}
					}

		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon17 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon17(Freenet.Node.Node outer) : base() { this.outer = outer; }


					public override bool Get() {
						lock (outer) {
							return outer.storeForceBigShrinks;
						}
					}

					public override void Set(bool val) {
						lock (outer) {
							outer.storeForceBigShrinks = val;
						}
					}

		
		public bool JGet() => Get();
}

	public partial class LongCallback_Anon2 : LongCallback {
	internal Freenet.Node.Node outer;

		internal LongCallback_Anon2(Freenet.Node.Node outer) : base() { this.outer = outer; }


					public override long Get() {
						return outer.maxTotalDatastoreSize;
					}

					public override void Set(long storeSize) {
						long maxDatastoreSize;
						if(storeSize < MIN_STORE_SIZE) {
							throw new InvalidConfigValueException(outer.L10n("invalidMinStoreSize"));
						}
						if(storeSize > (maxDatastoreSize = DatastoreUtil.MaxDatastoreSize())) {
							throw new InvalidConfigValueException(
									outer.L10n("invalidMaxStoreSize", JavaString.ValueOf(maxDatastoreSize / oneGiB)));
						}

						long newMaxStoreKeys = storeSize / sizePerKey;
						if(newMaxStoreKeys == outer.maxTotalKeys) return;
						// Update each datastore
						lock (outer) {
							outer.maxTotalDatastoreSize = storeSize;
							outer.maxTotalKeys = newMaxStoreKeys;
							outer.maxStoreKeys = outer.maxTotalKeys / 2;
							outer.maxCacheKeys = outer.maxTotalKeys - outer.maxStoreKeys;
						}
						try {
							outer.chkDatastore.SetMaxKeys(outer.maxStoreKeys, outer.storeForceBigShrinks);
							outer.chkDatacache.SetMaxKeys(outer.maxCacheKeys, outer.storeForceBigShrinks);
							outer.pubKeyDatastore.SetMaxKeys(outer.maxStoreKeys, outer.storeForceBigShrinks);
							outer.pubKeyDatacache.SetMaxKeys(outer.maxCacheKeys, outer.storeForceBigShrinks);
							outer.sskDatastore.SetMaxKeys(outer.maxStoreKeys, outer.storeForceBigShrinks);
							outer.sskDatacache.SetMaxKeys(outer.maxCacheKeys, outer.storeForceBigShrinks);
						} catch (IOException e) {
							// FIXME we need to be able to tell the user.
							Logger.Error(this, "Caught "+e+" resizing the datastore", e);
							Console.Error.WriteLine("Caught "+e+" resizing the datastore");
							e.PrintStackTrace();
						}
						//Perhaps a bit hackish...? Seems like this should be near it's definition in NodeStats.
						outer.nodeStats.avgStoreCHKLocation.ChangeMaxReports((int)outer.maxStoreKeys);
						outer.nodeStats.avgCacheCHKLocation.ChangeMaxReports((int)outer.maxCacheKeys);
						outer.nodeStats.avgSlashdotCacheCHKLocation.ChangeMaxReports((int)outer.maxCacheKeys);
						outer.nodeStats.avgClientCacheCHKLocation.ChangeMaxReports((int)outer.maxCacheKeys);

						outer.nodeStats.avgStoreSSKLocation.ChangeMaxReports((int)outer.maxStoreKeys);
						outer.nodeStats.avgCacheSSKLocation.ChangeMaxReports((int)outer.maxCacheKeys);
						outer.nodeStats.avgSlashdotCacheSSKLocation.ChangeMaxReports((int)outer.maxCacheKeys);
						outer.nodeStats.avgClientCacheSSKLocation.ChangeMaxReports((int)outer.maxCacheKeys);
					}
		
		public long JGet() => Get();
}

	public partial class BooleanCallback_Anon18 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon18(Freenet.Node.Node outer) : base() { this.outer = outer; }


			public override bool Get() {
				lock (outer) {
					return outer.storeUseSlotFilters;
				}
			}

			public override void Set(bool val) {
				lock (outer) {
					outer.storeUseSlotFilters = val;
				}
				
				// FIXME l10n
				throw new NodeNeedRestartException("Need to restart to change storeUseSlotFilters");
			}
			
		
		public bool JGet() => Get();
}

	public partial class IntCallback_Anon5 : IntCallback {
	internal Freenet.Node.Node outer;

		internal IntCallback_Anon5(Freenet.Node.Node outer) : base() { this.outer = outer; }


					public override int Get() {
						return outer.storeSaltHashSlotFilterPersistenceTime;
					}

					public override void Set(int val)
							{
						if(val >= -1) {
							ResizablePersistentIntBuffer.SetPersistenceTime(val);
							outer.storeSaltHashSlotFilterPersistenceTime = val;
						} else
							throw new InvalidConfigValueException(outer.L10n("slotFilterPersistenceTimeError"));
					}
			
		
		public int JGet() => Get();
}

	public partial class BooleanCallback_Anon19 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon19(Freenet.Node.Node outer) : base() { this.outer = outer; }

			public override bool Get() {
				return outer.storeSaltHashResizeOnStart;
			}

			public override void Set(bool val) {
				outer.storeSaltHashResizeOnStart = val;
			}
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon20 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon20(Freenet.Node.Node outer) : base() { this.outer = outer; }

					public override bool Get() {
	                    return outer.storePreallocate;
                    }

					public override void Set(bool val) {
						outer.storePreallocate = val;
						if (outer.storeType.JEquals("salt-hash")) {
							SetPreallocate(outer.chkDatastore, val);
							SetPreallocate(outer.chkDatacache, val);
							SetPreallocate(outer.pubKeyDatastore, val);
							SetPreallocate(outer.pubKeyDatacache, val);
							SetPreallocate(outer.sskDatastore, val);
							SetPreallocate(outer.sskDatacache, val);
						}
                    }

					internal virtual void SetPreallocate<TB>(StoreCallback<TB> datastore, bool val) where TB : class, IStorableBlock {
						// Avoid race conditions by checking first.
						if(datastore.GetStore() is SaltedHashFreenetStore<TB> store)
							store.SetPreallocate(val);
					}
		public bool JGet() => Get();
}

	public partial class SecurityLevelListener_Anon2 : ISecurityLevelListener<SecurityLevels.PHYSICAL_THREAT_LEVEL> {
	internal Freenet.Node.Node outer;

		internal SubConfig nodeConfig;
		internal SecurityLevelListener_Anon2(Freenet.Node.Node outer, SubConfig nodeConfig) { this.outer = outer; this.nodeConfig = nodeConfig; }


				public virtual void OnChange(PHYSICAL_THREAT_LEVEL oldLevel, PHYSICAL_THREAT_LEVEL newLevel) {
					try {
						if(newLevel == PHYSICAL_THREAT_LEVEL.LOW)
							nodeConfig.JSet("storePreallocate", false);
						else
							nodeConfig.JSet("storePreallocate", true);
					} catch (NodeNeedRestartException e) {
						// Ignore
					} catch (InvalidConfigValueException e) {
						// Ignore
					}
				}
			
	}

	public partial class SecurityLevelListener_Anon3 : ISecurityLevelListener<SecurityLevels.PHYSICAL_THREAT_LEVEL> {
	internal Freenet.Node.Node outer;

		internal SecurityLevelListener_Anon3(Freenet.Node.Node outer) { this.outer = outer; }


			public virtual void OnChange(PHYSICAL_THREAT_LEVEL oldLevel, PHYSICAL_THREAT_LEVEL newLevel) {
					if(newLevel == PHYSICAL_THREAT_LEVEL.MAXIMUM) {
						lock (this) {
							outer.clientCacheAwaitingPassword = false;
							outer.databaseAwaitingPassword = false;
						}
						try {
                            outer.KillMasterKeysFile();
						    outer.clientCore.GetClientLayerPersister().DisableWrite();
						    outer.clientCore.GetClientLayerPersister().WaitForNotWriting();
                            outer.clientCore.GetClientLayerPersister().DeleteAllFiles();
						} catch (IOException e) {
							outer.masterKeysFile.JDelete();
							Logger.Error(this, "Unable to securely delete "+outer.masterKeysFile);
							Console.Error.WriteLine(NodeL10n.GetBase().GetString("SecurityLevels.cantDeletePasswordFile", "filename", outer.masterKeysFile.GetAbsolutePath()));
							outer.clientCore.GetAlerts().Register(new SimpleUserAlert(true, NodeL10n.GetBase().GetString("SecurityLevels.cantDeletePasswordFileTitle"), NodeL10n.GetBase().GetString("SecurityLevels.cantDeletePasswordFile"), NodeL10n.GetBase().GetString("SecurityLevels.cantDeletePasswordFileTitle"), IUserAlert.CRITICAL_ERROR));
						}
					}
					if(oldLevel == PHYSICAL_THREAT_LEVEL.MAXIMUM && newLevel != PHYSICAL_THREAT_LEVEL.HIGH) {
					    // Not passworded.
					    // Create the master.keys.
					    // Keys must exist.
					    try {
					        MasterKeys keys;
					        lock (this) {
					            keys = outer.keys;
					        }
                            keys.ChangePassword(outer.masterKeysFile, "", outer.secureRandom);
                        } catch (IOException e) {
                            Logger.Error(this, "Unable to create encryption keys file: "+outer.masterKeysFile+" : "+e, e);
                            Console.Error.WriteLine("Unable to create encryption keys file: "+outer.masterKeysFile+" : "+e);
                            e.PrintStackTrace();
                        }
					}
				}

			
	}

	public partial class LongCallback_Anon3 : LongCallback {
	internal Freenet.Node.Node outer;

		internal LongCallback_Anon3(Freenet.Node.Node outer) : base() { this.outer = outer; }

				public override long Get() {
					lock (outer) {
						return outer.cachingFreenetStoreMaxSize;
					}
				}

				public override void Set(long val) {
					if(val < 0) throw new InvalidConfigValueException(outer.L10n("invalidMemoryCacheSize"));
					// Any positive value is legal. In particular, e.g. 1200 bytes would cause us to cache SSKs but not CHKs.
					lock (outer) {
						outer.cachingFreenetStoreMaxSize = val;
					}
					throw new NodeNeedRestartException("Caching Maximum Size cannot be changed on the fly");
				}
		
		public long JGet() => Get();
}

	public partial class LongCallback_Anon4 : LongCallback {
	internal Freenet.Node.Node outer;

		internal LongCallback_Anon4(Freenet.Node.Node outer) : base() { this.outer = outer; }

				public override long Get() {
					lock (outer) {
						return outer.cachingFreenetStorePeriod;
					}
				}

				public override void Set(long val) {
					lock (outer) {
						outer.cachingFreenetStorePeriod = val;
					}
					throw new NodeNeedRestartException("Caching Period cannot be changed on the fly");
				}
		
		public long JGet() => Get();
}

	public partial class LongCallback_Anon5 : LongCallback {
	internal Freenet.Node.Node outer;

		internal LongCallback_Anon5(Freenet.Node.Node outer) : base() { this.outer = outer; }


					public override long Get() {
						return outer.maxTotalClientCacheSize;
					}

					public override void Set(long storeSize) {
						if(storeSize < MIN_CLIENT_CACHE_SIZE)
							throw new InvalidConfigValueException(outer.L10n("invalidStoreSize"));
						long newMaxStoreKeys = storeSize / sizePerKey;
						if(newMaxStoreKeys == outer.maxClientCacheKeys) return;
						// Update each datastore
						lock (outer) {
							outer.maxTotalClientCacheSize = storeSize;
							outer.maxClientCacheKeys = newMaxStoreKeys;
						}
						try {
							outer.chkClientcache.SetMaxKeys(outer.maxClientCacheKeys, outer.storeForceBigShrinks);
							outer.pubKeyClientcache.SetMaxKeys(outer.maxClientCacheKeys, outer.storeForceBigShrinks);
							outer.sskClientcache.SetMaxKeys(outer.maxClientCacheKeys, outer.storeForceBigShrinks);
						} catch (IOException e) {
							// FIXME we need to be able to tell the user.
							Logger.Error(this, "Caught "+e+" resizing the clientcache", e);
							Console.Error.WriteLine("Caught "+e+" resizing the clientcache");
							e.PrintStackTrace();
						}
					}
		
		public long JGet() => Get();
}

	public partial class BooleanCallback_Anon21 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon21(Freenet.Node.Node outer) : base() { this.outer = outer; }


			public override bool Get() {
				return outer.useSlashdotCache;
			}

			public override void Set(bool val) {
				outer.useSlashdotCache = val;
			}

		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon22 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon22(Freenet.Node.Node outer) : base() { this.outer = outer; }


			public override bool Get() {
				return outer.writeLocalToDatastore;
			}

			public override void Set(bool val) {
				outer.writeLocalToDatastore = val;
			}

		
		public bool JGet() => Get();
}

	public partial class LongCallback_Anon6 : LongCallback {
	internal Freenet.Node.Node outer;

		internal LongCallback_Anon6(Freenet.Node.Node outer) : base() { this.outer = outer; }


			public override long Get() {
				return outer.chkSlashdotcacheStore.GetLifetime();
			}

			public override void Set(long val) {
				if(val < 0) throw new InvalidConfigValueException("Must be positive!");
				outer.chkSlashdotcacheStore.SetLifetime(val);
				outer.pubKeySlashdotcacheStore.SetLifetime(val);
				outer.sskSlashdotcacheStore.SetLifetime(val);
			}

		
		public long JGet() => Get();
}

	public partial class LongCallback_Anon7 : LongCallback {
	internal Freenet.Node.Node outer;

		internal LongCallback_Anon7(Freenet.Node.Node outer) : base() { this.outer = outer; }


					public override long Get() {
						return outer.maxSlashdotCacheSize;
					}

					public override void Set(long storeSize) {
						if(storeSize < MIN_SLASHDOT_CACHE_SIZE)
							throw new InvalidConfigValueException(outer.L10n("invalidStoreSize"));
						int newMaxStoreKeys = (int) Math.Min(storeSize / sizePerKey, int.MaxValue);
						if(newMaxStoreKeys == outer.maxSlashdotCacheKeys) return;
						// Update each datastore
						lock (outer) {
							outer.maxSlashdotCacheSize = storeSize;
							outer.maxSlashdotCacheKeys = newMaxStoreKeys;
						}
						try {
							outer.chkSlashdotcache.SetMaxKeys(outer.maxSlashdotCacheKeys, outer.storeForceBigShrinks);
							outer.pubKeySlashdotcache.SetMaxKeys(outer.maxSlashdotCacheKeys, outer.storeForceBigShrinks);
							outer.sskSlashdotcache.SetMaxKeys(outer.maxSlashdotCacheKeys, outer.storeForceBigShrinks);
						} catch (IOException e) {
							// FIXME we need to be able to tell the user.
							Logger.Error(this, "Caught "+e+" resizing the slashdotcache", e);
							Console.Error.WriteLine("Caught "+e+" resizing the slashdotcache");
							e.PrintStackTrace();
						}
					}
		
		public long JGet() => Get();
}

	public partial class SecurityLevelListener_Anon4 : ISecurityLevelListener<NETWORK_THREAT_LEVEL> {
	internal Freenet.Node.Node outer;

		internal SecurityLevelListener_Anon4(Freenet.Node.Node outer) { this.outer = outer; }


			public virtual void OnChange(NETWORK_THREAT_LEVEL oldLevel, NETWORK_THREAT_LEVEL newLevel) {
				if(newLevel == NETWORK_THREAT_LEVEL.MAXIMUM)
					outer.useSlashdotCache = false;
				else if(oldLevel == NETWORK_THREAT_LEVEL.MAXIMUM)
					outer.useSlashdotCache = true;
			}

		
	}

	public partial class BooleanCallback_Anon23 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon23(Freenet.Node.Node outer) : base() { this.outer = outer; }


			public override void Set(bool value) {
				outer.skipWrapperWarning = value;
			}

			public override bool Get() {
				return outer.skipWrapperWarning;
			}
		
		public bool JGet() => Get();
}

	public partial class IntCallback_Anon6 : IntCallback {
	internal Freenet.Node.Node outer;

		internal IntCallback_Anon6(Freenet.Node.Node outer) : base() { this.outer = outer; }


			public override int Get() {
				lock (outer) {
					return outer.maxPacketSize;
				}
			}

			public override void Set(int val) {
				lock (outer) {
					if(val == outer.maxPacketSize) return;
					if(val < UdpSocketHandler.MIN_MTU) throw new InvalidConfigValueException("Must be over 576");
					if(val > 1492) throw new InvalidConfigValueException("Larger than ethernet frame size unlikely to work!");
					outer.maxPacketSize = val;
				}
				outer.UpdateMTU();
			}

		
		public int JGet() => Get();
}

	public partial class BooleanCallback_Anon24 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon24(Freenet.Node.Node outer) : base() { this.outer = outer; }


			public override bool Get() {
				lock (outer) {
					return outer.enableRoutedPing;
				}
			}

			public override void Set(bool val) {
				lock (outer) {
					outer.enableRoutedPing = val;
				}
			}
			
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon25 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal BooleanCallback_Anon25(Freenet.Node.Node outer) : base() { this.outer = outer; }

				public override bool Get() {
					lock (outer) {
						return outer.enableNodeDiagnostics;
					}
				}

				public override void Set(bool val) {
					lock (outer) {
						outer.enableNodeDiagnostics = val;
						outer.nodeDiagnostics.Stop();

						if (outer.enableNodeDiagnostics) {
							outer.nodeDiagnostics.Start();
						}
					}
				}
			
		public bool JGet() => Get();
}

	public partial class IntCallback_Anon7 : IntCallback {
	internal Freenet.Node.Node outer;

		internal IntCallback_Anon7(Freenet.Node.Node outer) : base() { this.outer = outer; }


					public override int Get() {
						return outer.datastoreTooSmallDismissed;
					}

					public override void Set(int val) {
						outer.datastoreTooSmallDismissed = val;
					}
				
		public int JGet() => Get();
}

	public partial class NativeThread_Anon1 : NativeThread {
	internal Freenet.Node.Node outer;

		internal NativeThread_Anon1(Freenet.Node.Node outer) : base("Shutdown plugins", NativeThread.HIGH_PRIORITY, true) { this.outer = outer; }

			public override void RealRun() {
				outer.pluginManager.Stop(((long)(30) * 1000)); // FIXME make it configurable??
			}
		
	}

	public partial class BooleanCallback_Anon26 : BooleanCallback {
	internal Freenet.Node.Node outer;

		internal Freenet.Node.Node node;
		internal BooleanCallback_Anon26(Freenet.Node.Node outer, Freenet.Node.Node node) : base() { this.outer = outer; this.node = node; }


					public override bool Get() {
						return outer.peersOffersDismissed;
					}

					public override void Set(bool val) {
						if (val) {
							foreach (IUserAlert alert in outer.clientCore.GetAlerts().GetAlerts())
								if (alert is PeersOffersUserAlert)
									outer.clientCore.GetAlerts().Unregister(alert);
						} else
							PeersOffersUserAlert.CreateAlert(node);
						outer.peersOffersDismissed = val;
					}
				
		public bool JGet() => Get();
}

	public partial class UserAlert_Anon1 : IUserAlert {
	internal Freenet.Node.Node outer;

		internal UserAlert_Anon1(Freenet.Node.Node outer) { this.outer = outer; }


		internal long creationTime = Java.CurrentTimeMillis();

		public virtual string Anchor() {
			return "password";
		}

		public virtual string DismissButtonText() {
			return null;
		}

		public virtual long GetUpdatedTime() {
			return creationTime;
		}

		public virtual FCPMessage GetFCPMessage() {
			return new FeedMessage(GetTitle(), GetShortText(), GetText(), GetPriorityClass(), GetUpdatedTime());
		}

		public virtual HTMLNode GetHTMLText() {
			HTMLNode content = new HTMLNode("div");
			SecurityLevelsToadlet.GeneratePasswordFormPage(false, outer.clientCore.GetToadletContainer(), content, false, false, false, null, null);
			return content;
		}

		public virtual short GetPriorityClass() {
			return IUserAlert.ERROR;
		}

		public virtual string GetShortText() {
			return NodeL10n.GetBase().GetString("SecurityLevels.enterPassword");
		}

		public virtual string GetText() {
			return NodeL10n.GetBase().GetString("SecurityLevels.enterPassword");
		}

		public virtual string GetTitle() {
			return NodeL10n.GetBase().GetString("SecurityLevels.enterPassword");
		}

		public virtual bool IsEventNotification() {
			return false;
		}

		public virtual bool IsValid() {
			lock (outer) {
				return outer.clientCacheAwaitingPassword || outer.databaseAwaitingPassword;
			}
		}

		public virtual void IsValid(bool validity) {
			// Ignore
		}

		public virtual void OnDismiss() {
			// Ignore
		}

		public virtual bool ShouldUnregisterOnDismiss() {
			return false;
		}

		public virtual bool UserCanDismiss() {
			return false;
		}

	
	}

	public partial class Runnable_Anon2 : IRunnable {
	internal Freenet.Node.Node outer;

		internal IFreenetStore<CHKBlock> chkCacheFS;
		internal IFreenetStore<CHKBlock> chkDataFS;
		internal CHKStore chkDatacache;
		internal CHKStore chkDatastore;
		internal IRunnable migrate;
		internal PubkeyStore pubKeyDatacache;
		internal PubkeyStore pubKeyDatastore;
		internal IFreenetStore<DSAPublicKey> pubkeyCacheFS;
		internal IFreenetStore<DSAPublicKey> pubkeyDataFS;
		internal IFreenetStore<SSKBlock> sskCacheFS;
		internal IFreenetStore<SSKBlock> sskDataFS;
		internal SSKStore sskDatacache;
		internal SSKStore sskDatastore;
		internal string suffix;
		internal Runnable_Anon2(Freenet.Node.Node outer, IFreenetStore<CHKBlock> chkCacheFS, IFreenetStore<CHKBlock> chkDataFS, CHKStore chkDatacache, CHKStore chkDatastore, IRunnable migrate, PubkeyStore pubKeyDatacache, PubkeyStore pubKeyDatastore, IFreenetStore<DSAPublicKey> pubkeyCacheFS, IFreenetStore<DSAPublicKey> pubkeyDataFS, IFreenetStore<SSKBlock> sskCacheFS, IFreenetStore<SSKBlock> sskDataFS, SSKStore sskDatacache, SSKStore sskDatastore, string suffix) : base() { this.outer = outer; this.chkCacheFS = chkCacheFS; this.chkDataFS = chkDataFS; this.chkDatacache = chkDatacache; this.chkDatastore = chkDatastore; this.migrate = migrate; this.pubKeyDatacache = pubKeyDatacache; this.pubKeyDatastore = pubKeyDatastore; this.pubkeyCacheFS = pubkeyCacheFS; this.pubkeyDataFS = pubkeyDataFS; this.sskCacheFS = sskCacheFS; this.sskDataFS = sskDataFS; this.sskDatacache = sskDatacache; this.sskDatastore = sskDatastore; this.suffix = suffix; }


					public virtual void Run() {
						Console.Error.WriteLine("Starting delayed init of datastore");
						try {
							chkDataFS.Start(outer.ticker, true);
							chkCacheFS.Start(outer.ticker, true);
							pubkeyDataFS.Start(outer.ticker, true);
							pubkeyCacheFS.Start(outer.ticker, true);
							sskDataFS.Start(outer.ticker, true);
							sskCacheFS.Start(outer.ticker, true);
						} catch (IOException e) {
							Logger.Error(this, "Failed to start datastore: "+e, e);
							Console.Error.WriteLine("Failed to start datastore: "+e);
							e.PrintStackTrace();
							return;
						}

						outer.chkDatastore = chkDatastore;
						outer.chkDatacache = chkDatacache;
						outer.pubKeyDatastore = pubKeyDatastore;
						outer.pubKeyDatacache = pubKeyDatacache;
						outer.getPubKey.SetDataStore(pubKeyDatastore, pubKeyDatacache);
						outer.sskDatastore = sskDatastore;
						outer.sskDatacache = sskDatacache;

						outer.FinishInitSaltHashFS(suffix, outer.clientCore);

						Console.Error.WriteLine("Finishing delayed init of datastore");
						migrate.Run();
					}

				
	}

	public partial class Runnable_Anon3 : IRunnable {
	internal Freenet.Node.Node outer;

		internal CHKStore chkClientcache;
		internal IFreenetStore<CHKBlock> chkDataFS;
		internal IRunnable migrate;
		internal PubkeyStore pubKeyClientcache;
		internal IFreenetStore<DSAPublicKey> pubkeyDataFS;
		internal SSKStore sskClientcache;
		internal IFreenetStore<SSKBlock> sskDataFS;
		internal Runnable_Anon3(Freenet.Node.Node outer, CHKStore chkClientcache, IFreenetStore<CHKBlock> chkDataFS, IRunnable migrate, PubkeyStore pubKeyClientcache, IFreenetStore<DSAPublicKey> pubkeyDataFS, SSKStore sskClientcache, IFreenetStore<SSKBlock> sskDataFS) : base() { this.outer = outer; this.chkClientcache = chkClientcache; this.chkDataFS = chkDataFS; this.migrate = migrate; this.pubKeyClientcache = pubKeyClientcache; this.pubkeyDataFS = pubkeyDataFS; this.sskClientcache = sskClientcache; this.sskDataFS = sskDataFS; }


					public virtual void Run() {
						Console.Error.WriteLine("Starting delayed init of client-cache");
						try {
							chkDataFS.Start(outer.ticker, true);
							pubkeyDataFS.Start(outer.ticker, true);
							sskDataFS.Start(outer.ticker, true);
						} catch (IOException e) {
							Logger.Error(this, "Failed to start client-cache: "+e, e);
							Console.Error.WriteLine("Failed to start client-cache: "+e);
							e.PrintStackTrace();
							return;
						}
						outer.chkClientcache = chkClientcache;
						outer.pubKeyClientcache = pubKeyClientcache;
						outer.getPubKey.SetLocalDataStore(pubKeyClientcache);
						outer.sskClientcache = sskClientcache;

						Console.Error.WriteLine("Finishing delayed init of client-cache");
						migrate.Run();
					}
				
	}

	public partial class SimpleUserAlert_Anon1 : SimpleUserAlert {
	internal Freenet.Node.Node outer;

		internal SimpleUserAlert_Anon1(Freenet.Node.Node outer) : base(true, outer.L10n("pleaseSetPeersVisibilityAlertTitle"), outer.L10n("pleaseSetPeersVisibilityAlert"), outer.L10n("pleaseSetPeersVisibilityAlert"), IUserAlert.ERROR) { this.outer = outer; }

		
		public override void OnDismiss() {
			lock (outer) {
				outer.showFriendsVisibilityAlert = false;
			}
			outer.config.Store();
			outer.UnregisterFriendsVisibilityAlert();
		}
		
	
	}
}
