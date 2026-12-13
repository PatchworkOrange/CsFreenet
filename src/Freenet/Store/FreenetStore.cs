using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Node.Stats;
using Freenet.Node.UserAlerts;
using Freenet.Support;

namespace Freenet.Store;

/// <summary>A datastore for one kind of block (CHK, SSK or public key).</summary>
public interface IFreenetStore<T> : IDisposable where T : class, IStorableBlock
{
    /// <summary>Retrieves a block; null if not found.</summary>
    /// <param name="dontPromote">Don't promote the block to the top of the LRU.</param>
    /// <param name="ignoreOldBlocks">Treat blocks stored before build 1224 as not found.</param>
    T? Fetch(byte[] routingKey, byte[]? fullKey, bool dontPromote, bool canReadClientCache, bool canReadSlashdotCache, bool ignoreOldBlocks, BlockMetadata? meta);

    /// <summary>Stores a block. Throws KeyCollisionException if a different block with the same key exists and overwrite is false.</summary>
    void Put(T block, byte[] data, byte[] header, bool overwrite, bool oldBlock);

    void SetMaxKeys(long maxStoreKeys, bool shrinkNow);

    long GetMaxKeys();

    long Hits();

    long Misses();

    long Writes();

    long KeyCount();

    long GetBloomFalsePositive();

    /// <summary>Is the key possibly in the store (the slot filter)? Never a false negative.</summary>
    bool ProbablyInStore(byte[] routingKey);

    StoreAccessStats? GetSessionAccessStats();

    StoreAccessStats? GetTotalAccessStats();

    /// <summary>Starts any background maintenance. Returns true if the store was started with a long start (resize etc).</summary>
    bool Start(ITicker ticker, bool longStart);

    void Close();

    void SetUserAlertManager(UserAlertManager userAlertManager);

    IFreenetStore<T> GetUnderlyingStore();
}

public static class FreenetStore
{
    public enum StoreType
    {
        CHK,
        PUBKEY,
        SSK,
    }
}

/// <summary>A block with the same key but different contents is already in the store.</summary>
public class KeyCollisionException : LightweightException
{
}

/// <summary>Describes a kind of block to a store: sizes, and how to rebuild the block from the stored bytes.</summary>
/// <summary>Type-erased view of a StoreCallback (Java uses the raw type StoreCallback).</summary>
public interface IStoreCallback
{
    int DataLength();
    int HeaderLength();
    int RoutingKeyLength();
    int FullKeyLength();
    long GetMaxKeys();
    void SetMaxKeys(long maxStoreKeys, bool shrinkNow);
    long Hits();
    long Misses();
    long Writes();
    long KeyCount();
    long GetBloomFalsePositive();
    StoreAccessStats? GetSessionAccessStats();
    StoreAccessStats? GetTotalAccessStats();
    int GetTotalBlockSize();
}

public abstract class StoreCallback<T> : IStoreCallback where T : class, IStorableBlock
{
    /// <summary>Length of the data in each block.</summary>
    public abstract int DataLength();

    /// <summary>Length of the headers in each block.</summary>
    public abstract int HeaderLength();

    /// <summary>Length of the routing key.</summary>
    public abstract int RoutingKeyLength();

    /// <summary>Whether full keys are stored, so that the block can be reconstructed from the store alone.</summary>
    public abstract bool StoreFullKeys();

    /// <summary>Whether Construct() needs the full key.</summary>
    public abstract bool ConstructNeedsKey();

    /// <summary>Length of the full key (0 if not stored).</summary>
    public abstract int FullKeyLength();

    /// <summary>Can two different blocks have the same key (SSKs)?</summary>
    public abstract bool CollisionPossible();

    protected IFreenetStore<T>? store;

    public void SetStore(IFreenetStore<T> store) => this.store = store;

    public IFreenetStore<T>? GetStore() => store;

    /// <summary>Rebuilds a block from stored data; throws KeyVerifyException if it doesn't verify.</summary>
    public abstract T Construct(byte[]? data, byte[]? headers, byte[]? routingKey, byte[]? fullKey, bool canReadClientCache, bool canReadSlashdotCache, BlockMetadata? meta, DSAPublicKey? knownPubKey);

    public void SetMaxKeys(long maxStoreKeys, bool shrinkNow) => store!.SetMaxKeys(maxStoreKeys, shrinkNow);

    public long GetMaxKeys() => store!.GetMaxKeys();

    public long Hits() => store!.Hits();

    public long Misses() => store!.Misses();

    public long Writes() => store!.Writes();

    public long KeyCount() => store!.KeyCount();

    public long GetBloomFalsePositive() => store!.GetBloomFalsePositive();

    /// <summary>Generates a routing key from a full key.</summary>
    public abstract byte[] RoutingKeyFromFullKey(byte[] keyBuf);

    public StoreAccessStats? GetSessionAccessStats() => store!.GetSessionAccessStats();

    public StoreAccessStats? GetTotalAccessStats() => store!.GetTotalAccessStats();

    public int GetTotalBlockSize() => DataLength() + HeaderLength() + FullKeyLength() + RoutingKeyLength();
}

/// <summary>An IGetPubkey that reads and writes a PubkeyStore.</summary>
public class SimpleGetPubkey : IGetPubkey
{
    internal readonly PubkeyStore store;

    public SimpleGetPubkey(PubkeyStore store)
    {
        this.store = store;
    }

    public DSAPublicKey? GetKey(byte[] hash, bool canReadClientCache, bool forULPR, BlockMetadata? meta)
    {
        try
        {
            return store.Fetch(hash, false, false, meta);
        }
        catch (IOException e)
        {
            Logger.Error(this, "Caught " + e + " fetching pubkey for " + HexUtil.BytesToHex(hash));
            return null;
        }
    }

    public void CacheKey(byte[] hash, DSAPublicKey key, bool deep, bool canWriteClientCache, bool canWriteDatastore, bool forULPR, bool writeLocalToDatastore)
    {
        try
        {
            store.Put(hash, key, false);
        }
        catch (IOException e)
        {
            Logger.Error(this, "Caught " + e + " storing pubkey for " + HexUtil.BytesToHex(hash));
        }
    }
}

public class CHKStore : StoreCallback<CHKBlock>
{
    public override bool CollisionPossible() => false;

    public override CHKBlock Construct(byte[]? data, byte[]? headers, byte[]? routingKey, byte[]? fullKey, bool canReadClientCache, bool canReadSlashdotCache, BlockMetadata? meta, DSAPublicKey? ignored)
    {
        if (data == null || headers == null) throw new CHKVerifyException("Need either data and headers");
        return CHKBlock.Construct(data, headers, NodeCHK.CryptoAlgorithmFromFullKey(fullKey!));
    }

    public CHKBlock? Fetch(NodeCHK chk, bool dontPromote, bool ignoreOldBlocks, BlockMetadata? meta) =>
        store!.Fetch(chk.GetRoutingKey(), chk.GetFullKey(), dontPromote, false, false, ignoreOldBlocks, meta);

    public void Put(CHKBlock b, bool isOldBlock)
    {
        try
        {
            store!.Put(b, b.GetRawData(), b.GetRawHeaders(), false, isOldBlock);
        }
        catch (KeyCollisionException e)
        {
            Logger.Error(this, "Impossible for CHKStore: " + e, e);
        }
    }

    public override int DataLength() => CHKBlock.DATA_LENGTH;
    public override int FullKeyLength() => NodeCHK.FULL_KEY_LENGTH;
    public override int HeaderLength() => CHKBlock.TOTAL_HEADERS_LENGTH;
    public override int RoutingKeyLength() => NodeCHK.KEY_LENGTH;
    public override bool StoreFullKeys() => true;
    public override bool ConstructNeedsKey() => false;
    public override byte[] RoutingKeyFromFullKey(byte[] keyBuf) => NodeCHK.RoutingKeyFromFullKey(keyBuf);
}

public class SSKStore : StoreCallback<SSKBlock>
{
    private readonly IGetPubkey pubkeyCache;

    public SSKStore(IGetPubkey pubkeyCache)
    {
        this.pubkeyCache = pubkeyCache;
    }

    public override SSKBlock Construct(byte[]? data, byte[]? headers, byte[]? routingKey, byte[]? fullKey, bool canReadClientCache, bool canReadSlashdotCache, BlockMetadata? meta, DSAPublicKey? knownPublicKey)
    {
        if (data == null || headers == null) throw new SSKVerifyException("Need data and headers");
        if (fullKey == null) throw new SSKVerifyException("Need full key to reconstruct an SSK");
        NodeSSK key = NodeSSK.Construct(fullKey);
        if (knownPublicKey != null) key.SetPubKey(knownPublicKey);
        else if (!key.GrabPubkey(pubkeyCache, canReadClientCache, canReadSlashdotCache, meta)) throw new SSKVerifyException("No pubkey found");
        return new SSKBlock(data, headers, key, false);
    }

    public SSKBlock? Fetch(NodeSSK chk, bool dontPromote, bool canReadClientCache, bool canReadSlashdotCache, bool ignoreOldBlocks, BlockMetadata? meta) =>
        store!.Fetch(chk.GetRoutingKey(), chk.GetFullKey(), dontPromote, canReadClientCache, canReadSlashdotCache, ignoreOldBlocks, meta);

    public void Put(SSKBlock b, bool overwrite, bool isOldBlock) => store!.Put(b, b.GetRawData(), b.GetRawHeaders(), overwrite, isOldBlock);

    public override int DataLength() => SSKBlock.DATA_LENGTH;
    public override int FullKeyLength() => NodeSSK.FULL_KEY_LENGTH;
    public override int HeaderLength() => SSKBlock.TOTAL_HEADERS_LENGTH;
    public override int RoutingKeyLength() => NodeSSK.ROUTING_KEY_LENGTH;
    public override bool StoreFullKeys() => true;
    public override bool CollisionPossible() => true;
    public override bool ConstructNeedsKey() => true;
    public override byte[] RoutingKeyFromFullKey(byte[] keyBuf) => NodeSSK.RoutingKeyFromFullKey(keyBuf);
}

public class PubkeyStore : StoreCallback<DSAPublicKey>
{
    public override bool CollisionPossible() => false;

    public override DSAPublicKey Construct(byte[]? data, byte[]? headers, byte[]? routingKey, byte[]? fullKey, bool canReadClientCache, bool canReadSlashdotCache, BlockMetadata? meta, DSAPublicKey? ignored)
    {
        if (data == null) throw new PubkeyVerifyException("Need data to construct pubkey");
        try
        {
            return DSAPublicKey.Create(data);
        }
        catch (CryptFormatException e)
        {
            throw new PubkeyVerifyException(e);
        }
    }

    public DSAPublicKey? Fetch(byte[] hash, bool dontPromote, bool ignoreOldBlocks, BlockMetadata? meta) =>
        store!.Fetch(hash, null, dontPromote, false, false, ignoreOldBlocks, meta);

    private static readonly byte[] empty = [];

    public void Put(byte[] hash, DSAPublicKey key, bool isOldBlock)
    {
        try
        {
            store!.Put(key, key.AsPaddedBytes(), empty, false, isOldBlock);
        }
        catch (KeyCollisionException e)
        {
            Logger.Error(this, "Impossible for PubkeyStore: " + e, e);
        }
    }

    public override int DataLength() => DSAPublicKey.PADDED_SIZE;
    public override int FullKeyLength() => DSAPublicKey.HASH_LENGTH;
    public override int HeaderLength() => 0;
    public override int RoutingKeyLength() => DSAPublicKey.HASH_LENGTH;
    public override bool StoreFullKeys() => false;
    public override bool ConstructNeedsKey() => false;
    public override byte[] RoutingKeyFromFullKey(byte[] keyBuf) => keyBuf;
}

/// <summary>Passes everything to another store.</summary>
public class ProxyFreenetStore<T> : IFreenetStore<T> where T : class, IStorableBlock
{
    protected readonly IFreenetStore<T> backDatastore;

    public ProxyFreenetStore(IFreenetStore<T> backDatastore)
    {
        this.backDatastore = backDatastore;
    }

    public virtual long GetBloomFalsePositive() => backDatastore.GetBloomFalsePositive();
    public virtual long GetMaxKeys() => backDatastore.GetMaxKeys();
    public virtual long Hits() => backDatastore.Hits();
    public virtual long KeyCount() => backDatastore.KeyCount();
    public virtual long Misses() => backDatastore.Misses();
    public virtual void SetMaxKeys(long maxStoreKeys, bool shrinkNow) => backDatastore.SetMaxKeys(maxStoreKeys, shrinkNow);
    public virtual long Writes() => backDatastore.Writes();
    public virtual StoreAccessStats? GetSessionAccessStats() => backDatastore.GetSessionAccessStats();
    public virtual StoreAccessStats? GetTotalAccessStats() => backDatastore.GetTotalAccessStats();
    public virtual void SetUserAlertManager(UserAlertManager userAlertManager) => backDatastore.SetUserAlertManager(userAlertManager);
    public virtual IFreenetStore<T> GetUnderlyingStore() => backDatastore;

    public virtual T? Fetch(byte[] routingKey, byte[]? fullKey, bool dontPromote, bool canReadClientCache, bool canReadSlashdotCache, bool ignoreOldBlocks, BlockMetadata? meta) =>
        backDatastore.Fetch(routingKey, fullKey, dontPromote, canReadClientCache, canReadSlashdotCache, ignoreOldBlocks, meta);

    public virtual void Put(T block, byte[] data, byte[] header, bool overwrite, bool oldBlock) => backDatastore.Put(block, data, header, overwrite, oldBlock);
    public virtual bool ProbablyInStore(byte[] routingKey) => backDatastore.ProbablyInStore(routingKey);
    public virtual bool Start(ITicker ticker, bool longStart) => backDatastore.Start(ticker, longStart);
    public virtual void Close() => backDatastore.Close();
    public void Dispose() => Close();
}

/// <summary>A store that stores nothing.</summary>
public class NullFreenetStore<T> : IFreenetStore<T> where T : class, IStorableBlock
{
    public NullFreenetStore(StoreCallback<T> callback)
    {
        callback.SetStore(this);
    }

    public T? Fetch(byte[] routingKey, byte[]? fullKey, bool dontPromote, bool canReadClientCache, bool canReadSlashdotCache, bool ignoreOldBlocks, BlockMetadata? meta) => null;
    public long GetBloomFalsePositive() => 0;
    public long GetMaxKeys() => 0;
    public long Hits() => 0;
    public long KeyCount() => 0;
    public long Misses() => 0;
    public bool ProbablyInStore(byte[] routingKey) => false;
    public void Put(T block, byte[] data, byte[] header, bool overwrite, bool oldBlock) { }
    public void SetMaxKeys(long maxStoreKeys, bool shrinkNow) { }
    public long Writes() => 0;
    public StoreAccessStats? GetSessionAccessStats() => StoreAccessStats.From(() => 0, () => 0, () => 0, () => 0);
    public StoreAccessStats? GetTotalAccessStats() => null;
    public bool Start(ITicker ticker, bool longStart) => false;
    public void SetUserAlertManager(UserAlertManager userAlertManager) { }
    public IFreenetStore<T> GetUnderlyingStore() => this;
    public void Close() { }
    public void Dispose() { }
}
