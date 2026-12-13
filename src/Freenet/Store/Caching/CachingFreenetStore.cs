using Freenet.Compat;
using Freenet.Keys;
using Freenet.Node;
using Freenet.Support;

namespace Freenet.Store.Caching;

/// <summary>
/// Holds writes in RAM for a while (up to the tracker's size and period) before passing them to
/// the underlying store, so that bursts of writes don't stall on disk.
/// </summary>
public class CachingFreenetStore<T> : ProxyFreenetStore<T>, ICachingFreenetStore where T : class, IStorableBlock
{
    private static volatile bool logMINOR;

    static CachingFreenetStore()
    {
        Logger.RegisterClass(typeof(CachingFreenetStore<T>));
    }

    /// <summary>If true, puts go straight to the underlying store.</summary>
    private bool shuttingDown;
    private int closeCalled;
    private readonly LRUMap<ByteArrayWrapper, Block> blocksByRoutingKey;
    private readonly StoreCallback<T> callback;
    private readonly bool collisionPossible;
    private readonly ReaderWriterLockSlim configLock = new(LockRecursionPolicy.SupportsRecursion);
    private readonly CachingFreenetStoreTracker tracker;
    private readonly int sizeBlock;

    private sealed class Block
    {
        internal T block = null!;
        internal byte[] data = null!;
        internal byte[] header = null!;
        internal bool overwrite;
        internal bool isOldBlock;
    }

    public CachingFreenetStore(StoreCallback<T> callback, IFreenetStore<T> backDatastore, CachingFreenetStoreTracker tracker) : base(backDatastore)
    {
        this.callback = callback;
        blocksByRoutingKey = LRUMap<ByteArrayWrapper, Block>.CreateSafeMap(ByteArrayWrapper.FAST_COMPARATOR);
        collisionPossible = callback.CollisionPossible();
        this.tracker = tracker;
        sizeBlock = callback.GetTotalBlockSize();
        callback.SetStore(this);
        // The salted hash store has its own shutdown job.
        SemiOrderedShutdownHook.Get().AddEarlyJob(InnerClose, "Close CachingFreenetStore");
    }

    private Block? GetCached(ByteArrayWrapper key)
    {
        configLock.EnterReadLock();
        try
        {
            return blocksByRoutingKey.Get(key);
        }
        finally
        {
            configLock.ExitReadLock();
        }
    }

    public override T? Fetch(byte[] routingKey, byte[]? fullKey, bool dontPromote, bool canReadClientCache, bool canReadSlashdotCache, bool ignoreOldBlocks, BlockMetadata? meta)
    {
        Block? block = GetCached(new ByteArrayWrapper(routingKey));
        if (block != null)
        {
            try
            {
                return callback.Construct(block.data, block.header, routingKey, block.block.GetFullKey(), canReadClientCache, canReadSlashdotCache, meta, null);
            }
            catch (KeyVerifyException e)
            {
                Logger.Error(this, "Error in fetching for CachingFreenetStore: " + e, e);
            }
        }
        return backDatastore.Fetch(routingKey, fullKey, dontPromote, canReadClientCache, canReadSlashdotCache, ignoreOldBlocks, meta);
    }

    public override bool ProbablyInStore(byte[] routingKey) => GetCached(new ByteArrayWrapper(routingKey)) != null || backDatastore.ProbablyInStore(routingKey);

    public override void Put(T block, byte[] data, byte[] header, bool overwrite, bool isOldBlock)
    {
        byte[] routingKey = block.GetRoutingKey();
        var key = new ByteArrayWrapper(routingKey);
        var storeBlock = new Block { block = block, data = data, header = header, overwrite = overwrite, isOldBlock = isOldBlock };
        bool cacheIt = true;
        configLock.EnterWriteLock();
        try
        {
            if (!shuttingDown)
            {
                Block? previousBlock = blocksByRoutingKey.Get(key);
                if (!collisionPossible || overwrite)
                {
                    if (previousBlock == null) cacheIt = tracker.Add(sizeBlock);
                    if (cacheIt) blocksByRoutingKey.Push(key, storeBlock);
                }
                else
                {
                    // Already cached: the same block is fine, a different one is a collision.
                    if (previousBlock != null)
                    {
                        if (block.Equals(previousBlock.block)) return;
                        throw new KeyCollisionException();
                    }
                    // If it is probably in the store, let the store check for a collision.
                    if (backDatastore.ProbablyInStore(routingKey))
                    {
                        cacheIt = false;
                    }
                    else
                    {
                        cacheIt = tracker.Add(sizeBlock);
                        if (cacheIt) blocksByRoutingKey.Push(key, storeBlock);
                    }
                }
            }
            else
            {
                cacheIt = false;
            }
        }
        finally
        {
            configLock.ExitWriteLock();
        }
        if (!cacheIt) backDatastore.Put(block, data, header, overwrite, isOldBlock);
    }

    /// <summary>Writes the least recently used block to the store; returns its size, 0 if it changed meanwhile, -1 if empty.</summary>
    public long PushLeastRecentlyBlock()
    {
        Block? block;
        ByteArrayWrapper? key;
        configLock.EnterWriteLock();
        try
        {
            block = blocksByRoutingKey.PeekValue();
            if (block == null) return -1;
            key = blocksByRoutingKey.PeekKey();
        }
        finally
        {
            configLock.ExitWriteLock();
        }
        try
        {
            backDatastore.Put(block.block, block.data, block.header, block.overwrite, block.isOldBlock);
        }
        catch (IOException e)
        {
            Logger.Error(this, "Error in pushAll for CachingFreenetStore: " + e, e);
        }
        catch (KeyCollisionException e)
        {
            if (logMINOR) Logger.Minor(this, "KeyCollisionException in pushAll for CachingFreenetStore: " + e, e);
        }
        configLock.EnterWriteLock();
        try
        {
            Block? current = blocksByRoutingKey.Get(key!);
            if (current != null && current.block.Equals(block.block) && blocksByRoutingKey.RemoveKey(key!)) return sizeBlock;
        }
        finally
        {
            configLock.ExitWriteLock();
        }
        return 0;
    }

    public override bool Start(ITicker ticker, bool longStart)
    {
        tracker.RegisterCachingFS(this);
        return backDatastore.Start(ticker, longStart);
    }

    public override void Close()
    {
        if (Interlocked.CompareExchange(ref closeCalled, 1, 0) == 0)
        {
            InnerClose();
            backDatastore.Close();
        }
    }

    private void InnerClose()
    {
        configLock.EnterWriteLock();
        try
        {
            shuttingDown = true;
            tracker.UnregisterCachingFS(this);
        }
        finally
        {
            configLock.ExitWriteLock();
        }
    }

    public bool IsEmpty()
    {
        configLock.EnterReadLock();
        try
        {
            return blocksByRoutingKey.IsEmpty();
        }
        finally
        {
            configLock.ExitReadLock();
        }
    }
}

/// <summary>What the tracker needs from a caching store, whatever its block type.</summary>
public interface ICachingFreenetStore
{
    long PushLeastRecentlyBlock();
}

/// <summary>Tracks the total size of all caching stores and writes them out when needed.</summary>
public class CachingFreenetStoreTracker
{
    private static volatile bool logMINOR;
    private static readonly int numberOfKeysToWrite = 20;
    private static readonly double lowerThreshold = 0.9;

    private readonly long maxSize;
    private readonly long period;
    private readonly List<ICachingFreenetStore> cachingStores = [];
    private readonly ITicker ticker;
    private bool queuedJob;
    private bool runningJob;
    private long size;

    static CachingFreenetStoreTracker()
    {
        Logger.RegisterClass(typeof(CachingFreenetStoreTracker));
    }

    public CachingFreenetStoreTracker(long maxSize, long period, ITicker ticker)
    {
        this.maxSize = maxSize;
        this.period = period;
        this.ticker = ticker ?? throw new ArgumentException();
    }

    public void RegisterCachingFS(ICachingFreenetStore fs)
    {
        lock (cachingStores) cachingStores.Add(fs);
    }

    /// <summary>Writes out all of the store's blocks, then forgets it.</summary>
    public void UnregisterCachingFS(ICachingFreenetStore fs)
    {
        while (true)
        {
            long sizeBlock = fs.PushLeastRecentlyBlock();
            lock (this)
            {
                if (sizeBlock == -1) break;
                size -= sizeBlock;
            }
        }
        lock (cachingStores) cachingStores.Remove(fs);
    }

    /// <summary>Reserves space for a block; false if over the limit (the caller then writes directly).</summary>
    public bool Add(long sizeBlock)
    {
        lock (this)
        {
            bool justStartedPush = false;
            if (size + sizeBlock > maxSize * lowerThreshold)
            {
                PushOffThreadNow();
                justStartedPush = true;
            }
            // Over the limit: the caller must write directly. A delayed write is probably scheduled already.
            if (size + sizeBlock > maxSize) return false;
            size += sizeBlock;
            // Write everything after the maximum delay, unless a write is already scheduled before that.
            if (!justStartedPush) PushOffThreadDelayed();
            return true;
        }
    }

    private void PushOffThreadNow()
    {
        lock (this)
        {
            if (runningJob) return;
            runningJob = true;
        }
        ticker.QueueTimedJob(new Runnable(() =>
        {
            try
            {
                PushAllCachingStores();
            }
            finally
            {
                lock (this) runningJob = false;
            }
        }), 0);
    }

    private void PushOffThreadDelayed()
    {
        // Caller holds the lock. (Java synchronized on the Runnable inside the job, not on the
        // tracker; the tracker is locked here.)
        if (queuedJob) return;
        queuedJob = true;
        ticker.QueueTimedJob(new Runnable(() =>
        {
            lock (this)
            {
                if (runningJob) return;
                runningJob = true;
            }
            try
            {
                PushAllCachingStores();
            }
            finally
            {
                lock (this)
                {
                    queuedJob = false;
                    runningJob = false;
                }
            }
        }), period);
    }

    protected internal virtual void PushAllCachingStores()
    {
        while (true)
        {
            // Re-read the list each pass, in case new stores have been added.
            ICachingFreenetStore[] snapshot;
            lock (cachingStores) snapshot = cachingStores.ToArray();
            bool pushedAny = false;
            foreach (ICachingFreenetStore cfs in snapshot)
            {
                for (int k = 0; k < numberOfKeysToWrite; k++)
                {
                    long sizeBlock = cfs.PushLeastRecentlyBlock();
                    if (sizeBlock == -1) break;
                    pushedAny = true;
                    lock (this)
                    {
                        size -= sizeBlock;
                        if (size < 0)
                        {
                            Logger.Error(this, "Cache broken: Size = " + size);
                            size = 0;
                        }
                        if (size == 0) return;
                    }
                }
            }
            // Java loops forever here if the size never reaches 0 with nothing left to push.
            if (!pushedAny) return;
        }
    }

    public long GetSizeOfCache()
    {
        lock (this) return size;
    }
}
