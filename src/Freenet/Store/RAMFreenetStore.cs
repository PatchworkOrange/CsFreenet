using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Node.Stats;
using Freenet.Node.UserAlerts;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.IO;

namespace Freenet.Store;

/// <summary>A store in RAM, with LRU eviction.</summary>
public class RAMFreenetStore<T> : IFreenetStore<T> where T : class, IStorableBlock
{
    private sealed class Block
    {
        internal byte[]? header;
        internal byte[]? data;
        internal byte[]? fullKey;
        internal bool oldBlock;
    }

    private readonly LRUMap<ByteArrayWrapper, Block> blocksByRoutingKey;
    private readonly StoreCallback<T> callback;
    private int maxKeys;
    private long hits;
    private long misses;
    private long writes;

    public RAMFreenetStore(StoreCallback<T> callback, int maxKeys)
    {
        this.callback = callback;
        blocksByRoutingKey = LRUMap<ByteArrayWrapper, Block>.CreateSafeMap(ByteArrayWrapper.FAST_COMPARATOR);
        this.maxKeys = maxKeys;
        callback.SetStore(this);
    }

    public T? Fetch(byte[] routingKey, byte[]? fullKey, bool dontPromote, bool canReadClientCache, bool canReadSlashdotCache, bool ignoreOldBlocks, BlockMetadata? meta)
    {
        lock (this)
        {
            var key = new ByteArrayWrapper(routingKey);
            Block? block = blocksByRoutingKey.Get(key);
            if (block == null)
            {
                misses++;
                return null;
            }
            if (ignoreOldBlocks && block.oldBlock)
            {
                Logger.Normal(this, "Ignoring old block");
                return null;
            }
            try
            {
                T ret = callback.Construct(block.data, block.header, routingKey, block.fullKey, canReadClientCache, canReadSlashdotCache, meta, null);
                hits++;
                if (!dontPromote) blocksByRoutingKey.Push(key, block);
                if (meta != null && block.oldBlock) meta.SetOldBlock();
                return ret;
            }
            catch (KeyVerifyException)
            {
                blocksByRoutingKey.RemoveKey(key);
                misses++;
                return null;
            }
        }
    }

    public long GetMaxKeys() { lock (this) return maxKeys; }
    public long Hits() { lock (this) return hits; }
    public long KeyCount() { lock (this) return blocksByRoutingKey.Size(); }
    public long Misses() { lock (this) return misses; }

    public void Put(T block, byte[] data, byte[] header, bool overwrite, bool isOldBlock)
    {
        lock (this)
        {
            byte[] routingkey = block.GetRoutingKey();
            byte[] fullKey = block.GetFullKey();
            writes++;
            var key = new ByteArrayWrapper(routingkey);
            Block? oldBlock = blocksByRoutingKey.Get(key);
            bool storeFullKeys = callback.StoreFullKeys();
            if (oldBlock != null)
            {
                if (callback.CollisionPossible())
                {
                    bool equals = oldBlock.data.AsSpan().SequenceEqual(data) && oldBlock.header.AsSpan().SequenceEqual(header) &&
                        (!storeFullKeys || oldBlock.fullKey.AsSpan().SequenceEqual(fullKey));
                    if (equals)
                    {
                        if (!isOldBlock) oldBlock.oldBlock = false;
                        return;
                    }
                    if (!overwrite) throw new KeyCollisionException();
                    oldBlock.data = data;
                    oldBlock.header = header;
                    if (storeFullKeys) oldBlock.fullKey = fullKey;
                    oldBlock.oldBlock = isOldBlock;
                    return;
                }
                if (!isOldBlock) oldBlock.oldBlock = false;
                return;
            }
            var storeBlock = new Block { data = data, header = header, oldBlock = isOldBlock };
            if (storeFullKeys) storeBlock.fullKey = fullKey;
            blocksByRoutingKey.Push(key, storeBlock);
            while (blocksByRoutingKey.Size() > maxKeys) blocksByRoutingKey.PopKey();
        }
    }

    public void SetMaxKeys(long maxStoreKeys, bool shrinkNow)
    {
        lock (this)
        {
            maxKeys = (int)Math.Min(int.MaxValue, maxStoreKeys);
            // Always shrink now: we would shrink on the next Put() anyway.
            while (blocksByRoutingKey.Size() > maxKeys) blocksByRoutingKey.PopKey();
        }
    }

    public long Writes() => writes;

    public long GetBloomFalsePositive() => -1;

    public bool ProbablyInStore(byte[] routingKey) => blocksByRoutingKey.Get(new ByteArrayWrapper(routingKey)) != null;

    public void Clear() => blocksByRoutingKey.Clear();

    /// <summary>Copies every block into another store (e.g. moving the client cache to an encrypted on-disk store).</summary>
    public void MigrateTo(StoreCallback<T> target, bool canReadClientCache)
    {
        IEnumeration<ByteArrayWrapper> keys = blocksByRoutingKey.Keys();
        while (keys.HasMoreElements())
        {
            ByteArrayWrapper routingKeyWrapped = keys.NextElement();
            byte[] routingKey = routingKeyWrapped.Get();
            Block block = blocksByRoutingKey.Get(routingKeyWrapped)!;
            T ret;
            try
            {
                ret = callback.Construct(block.data, block.header, routingKey, block.fullKey, canReadClientCache, false, null, null);
            }
            catch (KeyVerifyException e)
            {
                Logger.Error(this, "Caught while migrating: " + e, e);
                continue;
            }
            try
            {
                target.GetStore()!.Put(ret, block.data!, block.header!, false, block.oldBlock);
            }
            catch (KeyCollisionException)
            {
                // Ignore
            }
        }
    }

    public StoreAccessStats? GetSessionAccessStats() => StoreAccessStats.From(() => hits, () => misses, () => 0, () => writes);
    public StoreAccessStats? GetTotalAccessStats() => null;
    public bool Start(ITicker ticker, bool longStart) => false;
    public void SetUserAlertManager(UserAlertManager userAlertManager) { }
    public IFreenetStore<T> GetUnderlyingStore() => this;
    public void Close() { }
    public void Dispose() { }
}

/// <summary>
/// A short-term store for popular ("slashdotted") content, in temp buckets, whose blocks expire
/// after a lifetime without access.
/// </summary>
public class SlashdotStore<T> : IFreenetStore<T> where T : class, IStorableBlock
{
    private static volatile bool logDEBUG;

    static SlashdotStore()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logDEBUG = Logger.ShouldLog(LogLevel.DEBUG, typeof(SlashdotStore<T>))));
    }

    private sealed class DiskBlock
    {
        internal IBucket data = null!;
        internal long lastAccessed;
    }

    private readonly IBucketFactory bf;
    private long maxLifetime;
    private readonly long purgePeriod;
    private readonly ITicker ticker;
    private readonly LRUMap<ByteArrayWrapper, DiskBlock> blocksByRoutingKey;
    private readonly StoreCallback<T> callback;
    private int maxKeys;
    private long hits;
    private long misses;
    private long writes;
    private readonly int headerSize;
    private readonly int dataSize;
    private readonly int fullKeySize;

    public SlashdotStore(StoreCallback<T> callback, int maxKeys, long maxLifetime, long purgePeriod, ITicker ticker, IBucketFactory tbf)
    {
        this.callback = callback;
        blocksByRoutingKey = LRUMap<ByteArrayWrapper, DiskBlock>.CreateSafeMap(ByteArrayWrapper.FAST_COMPARATOR);
        this.maxKeys = maxKeys;
        bf = tbf;
        this.ticker = ticker;
        this.maxLifetime = maxLifetime;
        this.purgePeriod = purgePeriod;
        callback.SetStore(this);
        headerSize = callback.HeaderLength();
        dataSize = callback.DataLength();
        fullKeySize = callback.FullKeyLength();
        ticker.QueueTimedJob(new PurgeJob(this), maxLifetime + purgePeriod);
    }

    private sealed class PurgeJob(SlashdotStore<T> store) : IRunnable
    {
        public void Run()
        {
            try
            {
                store.PurgeOldData();
            }
            finally
            {
                store.ticker.QueueTimedJob(this, store.purgePeriod);
            }
        }
    }

    public T? Fetch(byte[] routingKey, byte[]? fullKey, bool dontPromote, bool canReadClientCache, bool canReadSlashdotCache, bool ignoreOldBlocks, BlockMetadata? meta)
    {
        var key = new ByteArrayWrapper(routingKey);
        DiskBlock? block;
        long timeAccessed;
        lock (this)
        {
            block = blocksByRoutingKey.Get(key);
            if (block == null)
            {
                misses++;
                return null;
            }
            timeAccessed = block.lastAccessed;
        }
        byte[] fk = new byte[fullKeySize];
        byte[] header = new byte[headerSize];
        byte[] data = new byte[dataSize];
        using (Stream @in = block.data.GetInputStream())
        {
            var dis = new DataInputStream(@in);
            dis.ReadFully(fk);
            dis.ReadFully(header);
            dis.ReadFully(data);
        }
        try
        {
            T ret = callback.Construct(data, header, routingKey, fk, canReadClientCache, canReadSlashdotCache, null, null);
            lock (this)
            {
                hits++;
                if (!dontPromote)
                {
                    block.lastAccessed = Java.CurrentTimeMillis();
                    blocksByRoutingKey.Push(key, block);
                }
            }
            if (logDEBUG) Logger.Debug(this, "Block was last accessed " + (Java.CurrentTimeMillis() - timeAccessed) + "ms ago");
            return ret;
        }
        catch (KeyVerifyException)
        {
            block.data.Free();
            lock (this)
            {
                blocksByRoutingKey.RemoveKey(key);
                misses++;
            }
            return null;
        }
    }

    public long GetBloomFalsePositive() => -1;
    public long GetMaxKeys() => maxKeys;
    public long Hits() => hits;
    public long KeyCount() => blocksByRoutingKey.Size();
    public long Misses() => misses;
    public bool ProbablyInStore(byte[] routingKey) => blocksByRoutingKey.ContainsKey(new ByteArrayWrapper(routingKey));

    public void Put(T block, byte[] data, byte[] header, bool overwrite, bool isOldBlock)
    {
        byte[] routingkey = block.GetRoutingKey();
        byte[] fullKey = block.GetFullKey();
        IBucket bucket = bf.MakeBucket(fullKeySize + dataSize + headerSize);
        using (Stream os = bucket.GetOutputStream())
        {
            os.Write(fullKey);
            os.Write(header);
            os.Write(data);
        }
        var stored = new DiskBlock { data = bucket };
        PurgeOldData(new ByteArrayWrapper(routingkey), stored);
    }

    public void SetMaxKeys(long maxStoreKeys, bool shrinkNow)
    {
        if (maxStoreKeys > int.MaxValue) throw new ArgumentException();
        maxKeys = (int)maxStoreKeys;
        if (shrinkNow) PurgeOldData();
        else ticker.QueueTimedJob(new Runnable(PurgeOldData), 0); // Don't re-schedule
    }

    public long Writes() => writes;

    protected void PurgeOldData() => PurgeOldData(null, null);

    private void PurgeOldData(ByteArrayWrapper? key, DiskBlock? addFirst)
    {
        List<DiskBlock>? blocks = null;
        lock (this)
        {
            long now = Java.CurrentTimeMillis();
            if (addFirst != null)
            {
                addFirst.lastAccessed = now;
                DiskBlock? oldBlock = blocksByRoutingKey.Push(key!, addFirst);
                if (oldBlock != null) (blocks ??= []).Add(oldBlock);
                writes++;
            }
            while (!blocksByRoutingKey.IsEmpty())
            {
                DiskBlock block = blocksByRoutingKey.PeekValue()!;
                if (now - block.lastAccessed < maxLifetime && blocksByRoutingKey.Size() < maxKeys) break;
                (blocks ??= []).Add(block);
                blocksByRoutingKey.PopValue();
            }
        }
        if (blocks == null) return;
        foreach (DiskBlock block in blocks) block.data.Free();
    }

    public long GetLifetime() { lock (this) return maxLifetime; }

    public void SetLifetime(long val) { lock (this) maxLifetime = val; }

    public StoreAccessStats? GetSessionAccessStats() => StoreAccessStats.From(() => hits, () => misses, () => 0, () => writes);
    public StoreAccessStats? GetTotalAccessStats() => null;
    public bool Start(ITicker ticker, bool longStart) => false;
    public void SetUserAlertManager(UserAlertManager userAlertManager) { }
    public IFreenetStore<T> GetUnderlyingStore() => this;
    public void Close() { }
    public void Dispose() { }
}
