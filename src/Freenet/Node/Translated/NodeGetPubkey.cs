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
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

/**
 * Public Key Store (with LRU memory cache)
 */
public partial class NodeGetPubkey : IGetPubkey {
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(NodeGetPubkey));

	
	// Debugging stuff
	private const bool USE_RAM_PUBKEYS_CACHE = true;
	private const int MAX_MEMORY_CACHED_PUBKEYS = 1000;
	
	private readonly LRUMap<ByteArrayWrapper, DSAPublicKey> cachedPubKeys;

	private PubkeyStore pubKeyDatastore;
	private PubkeyStore pubKeyDatacache;
	private PubkeyStore pubKeyClientcache;
	private PubkeyStore pubKeySlashdotcache;
	
	private readonly Freenet.Node.Node node;
	
	internal NodeGetPubkey(Freenet.Node.Node node) {
		cachedPubKeys = LRUMap<ByteArrayWrapper, DSAPublicKey>.CreateSafeMap(ByteArrayWrapper.FAST_COMPARATOR);
		this.node = node;
	}

	internal virtual void SetDataStore(PubkeyStore pubKeyDatastore, PubkeyStore pubKeyDatacache) {
		this.pubKeyDatastore = pubKeyDatastore;
		this.pubKeyDatacache = pubKeyDatacache;
	}

	/* (non-Javadoc)
	 * @see freenet.node.GetPubkey#getKey(byte[], boolean, boolean, freenet.store.BlockMetadata)
	 */
	public virtual DSAPublicKey GetKey(byte[] hash, bool canReadClientCache, bool forULPR, BlockMetadata meta) {
		bool ignoreOldBlocks = !node.GetWriteLocalToDatastore();
		if(canReadClientCache) ignoreOldBlocks = false;
		ByteArrayWrapper w = new ByteArrayWrapper(hash);
		if (logMINOR)
			Logger.Minor(this, "Getting pubkey: " + HexUtil.BytesToHex(hash));

		if (USE_RAM_PUBKEYS_CACHE) {
			lock (cachedPubKeys) {
				DSAPublicKey key = cachedPubKeys.JGet(w);
				if (key != null) {
					cachedPubKeys.Push(w, key);
					if (logMINOR)
						Logger.Minor(this, "Got " + HexUtil.BytesToHex(hash) + " from in-memory cache");
					return key;
				}
			}
		}
		try {
			DSAPublicKey key = null;
			if(pubKeyClientcache != null && canReadClientCache)
				key = pubKeyClientcache.Fetch(hash, false, false, meta);
			if(node.GetOldPKClientCache() != null && canReadClientCache && key == null) {
				PubkeyStore pks = node.GetOldPKClientCache();
				if(pks != null) key = pks.Fetch(hash, false, false, meta);
				if(key != null && logMINOR)
					Logger.Minor(this, "Got "+HexUtil.BytesToHex(hash)+" from old client cache");
			}
			// We can *read* from the datastore even if nearby, but we cannot promote in that case.
			if(key == null) {
				key = pubKeyDatastore.Fetch(hash, false, ignoreOldBlocks, meta);
				if(key != null && logMINOR)
					Logger.Minor(this, "Got "+HexUtil.BytesToHex(hash)+" from store");
			}
			if(key == null) {
				PubkeyStore pks = node.GetOldPK();
				if(pks != null) key = pks.Fetch(hash, false, ignoreOldBlocks, meta);
				if(key != null && logMINOR)
					Logger.Minor(this, "Got "+HexUtil.BytesToHex(hash)+" from old store");
			}
			if (key == null) {
				key = pubKeyDatacache.Fetch(hash, false, ignoreOldBlocks, meta);
				if(key != null && logMINOR)
					Logger.Minor(this, "Got "+HexUtil.BytesToHex(hash)+" from cache");
			}
			if(key == null) {
				PubkeyStore pks = node.GetOldPKCache();
				if(pks != null) key = pks.Fetch(hash, false, ignoreOldBlocks, meta);
				if(key != null && logMINOR)
					Logger.Minor(this, "Got "+HexUtil.BytesToHex(hash)+" from old cache");
			}
			if(key == null && pubKeySlashdotcache != null && forULPR) {
				key = pubKeySlashdotcache.Fetch(hash, false, ignoreOldBlocks, meta);
				if (logMINOR)
					Logger.Minor(this, "Got " + HexUtil.BytesToHex(hash) + " from slashdot cache");
			}
			if (key != null) {
				// Just put into the in-memory cache
				CacheKey(hash, key, false, false, false, false, false);
			}
			return key;
		} catch (IOException e) {
			// FIXME deal with disk full, access perms etc; tell user about it.
			Logger.Error(this, "Error accessing pubkey store: " + e, e);
			return null;
		}
	}

	/* (non-Javadoc)
	 * @see freenet.node.GetPubkey#cacheKey(byte[], freenet.crypt.DSAPublicKey, boolean, boolean, boolean, boolean, boolean)
	 */
	public virtual void CacheKey(byte[] hash, DSAPublicKey key, bool deep, bool canWriteClientCache, bool canWriteDatastore, bool forULPR, bool writeLocalToDatastore) {
		if (logMINOR)
			Logger.Minor(this, "Cache key: " + HexUtil.BytesToHex(hash) + " : " + key);
		ByteArrayWrapper w = new ByteArrayWrapper(hash);
		lock (cachedPubKeys) {
			DSAPublicKey key2 = cachedPubKeys.JGet(w);
			if ((key2 != null) && !key2.JEquals(key))
				throw new ArgumentException("Wrong hash?? Already have different key with same hash!");
			cachedPubKeys.Push(w, key);
			while (cachedPubKeys.Size() > MAX_MEMORY_CACHED_PUBKEYS)
				cachedPubKeys.PopKey();
		}
		try {
			if (canWriteClientCache && !(canWriteDatastore || writeLocalToDatastore)) {
				if(pubKeyClientcache != null) {
					pubKeyClientcache.JPut(hash, key, false);
				}
			}
			if (forULPR && !(canWriteDatastore || writeLocalToDatastore)) {
				if(pubKeySlashdotcache!= null) {
					pubKeySlashdotcache.JPut(hash, key, false);
				}
			}
			// Cannot write to the store or cache if request started nearby.
			if(!(canWriteDatastore || writeLocalToDatastore)) return;
			if (deep) {
				pubKeyDatastore.JPut(hash, key, !canWriteDatastore);
			}
			pubKeyDatacache.JPut(hash, key, !canWriteDatastore);
		} catch (IOException e) {
			// FIXME deal with disk full, access perms etc; tell user about it.
			Logger.Error(this, "Error accessing pubkey store: " + e, e);
		}
	}

	public virtual void SetLocalDataStore(PubkeyStore pubKeyClientcache) {
		this.pubKeyClientcache = pubKeyClientcache;
	}
	
	public virtual void SetLocalSlashdotcache(PubkeyStore pubKeySlashdotcache) {
		this.pubKeySlashdotcache = pubKeySlashdotcache;
	}
}
