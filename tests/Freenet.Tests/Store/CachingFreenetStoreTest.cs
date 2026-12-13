using System.Text;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Node;
using Freenet.Store.Caching;
using Freenet.Store.SaltedHash;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;
using SHA256 = Freenet.Crypt.SHA256;

namespace Freenet.Store.Tests;

[Collection("PersistenceTime")]
public class CachingFreenetStoreTest : IDisposable
{
    private readonly JavaRandom weakPRNG = new(12340);
    private readonly PooledExecutor exec = new();
    private readonly ITicker ticker;
    private readonly long cachingFreenetStoreMaxSize = Fields.ParseLong("1M");
    private readonly long cachingFreenetStorePeriod = Fields.ParseLong("300k");
    private readonly List<string> dirs = [];

    public CachingFreenetStoreTest()
    {
        ticker = new TrivialTicker(exec);
        ResizablePersistentIntBuffer.SetPersistenceTime(-1);
        exec.Start();
    }

    public void Dispose()
    {
        foreach (string d in dirs)
            try { Directory.Delete(d, true); } catch (IOException) { }
    }

    private string GetStorePath(string testname)
    {
        string d = StoreTestUtil.TempDir();
        dirs.Add(d);
        return Path.Combine(d, "CachingFreenetStoreTest_" + testname);
    }

    private SaltedHashFreenetStore<TB> Salt<TB>(string f, string name, StoreCallback<TB> store, int size, bool slotFilter) where TB : class, IStorableBlock =>
        SaltedHashFreenetStore<TB>.Construct(f, name, store, weakPRNG, size, slotFilter, SemiOrderedShutdownHook.Get(), true, true, ticker, null);

    private sealed class WaitableCachingFreenetStoreTracker(long max, long period, ITicker t) : CachingFreenetStoreTracker(max, period, t)
    {
        private readonly object sync = new();

        protected internal override void PushAllCachingStores()
        {
            base.PushAllCachingStores();
            lock (sync) Monitor.PulseAll(sync);
        }

        public void WaitForZero()
        {
            lock (sync)
            {
                while (GetSizeOfCache() > 0) Monitor.Wait(sync, 100);
            }
        }
    }

    private static InsertableClientSSK MakeSSK(RandomSource random, byte[] ckey, string docName = "myDOC")
    {
        DSAGroup g = Global.DSAgroupBigA;
        var privKey = new DSAPrivateKey(g, random);
        var pubKey = new DSAPublicKey(g, privKey);
        byte[] pkHash = SHA256.Digest(pubKey.AsBytes());
        return new InsertableClientSSK(docName, pkHash, pubKey, privKey, ckey, Key.ALGO_AES_PCFB_256_SHA256);
    }

    private static SSKBlock EncodeSSK(InsertableClientSSK ik, string text, RandomSource random)
    {
        var bucket = new SimpleReadOnlyArrayBucket(Encoding.UTF8.GetBytes(text));
        return (SSKBlock)ik.Encode(bucket, false, false, -1, bucket.Size(), random, null).GetBlock();
    }

    /// <summary>Simple test with CHK.</summary>
    [Fact]
    public void TestSimpleCHK()
    {
        var store = new CHKStore();
        using var saltStore = Salt(GetStorePath("testSimpleCHK"), "testCachingFreenetStoreCHK", store, 10, false);
        var tracker = new CachingFreenetStoreTracker(cachingFreenetStoreMaxSize, cachingFreenetStorePeriod, ticker);
        using var cachingStore = new CachingFreenetStore<CHKBlock>(store, saltStore, tracker);
        cachingStore.Start(null!, true);
        for (int i = 0; i < 5; i++)
        {
            string test = "test" + i;
            ClientCHKBlock block = StoreTestUtil.EncodeBlockCHK(test);
            store.Put(block.GetBlock(), false);
            ClientCHK key = block.GetClientKey();
            // In the cache, *not* the underlying store.
            assertNull(saltStore.Fetch(key.GetRoutingKey(), key.GetNodeCHK().GetFullKey(), false, false, false, false, null));
            CHKBlock? verify = store.Fetch(key.GetNodeCHK(), false, false, null);
            assertEquals(test, StoreTestUtil.DecodeBlockCHK(verify!, key));
        }
    }

    /// <summary>With a size limit of 0 (smaller than any key), writes pass straight through.</summary>
    [Fact]
    public void TestZeroSize()
    {
        var store = new CHKStore();
        using var saltStore = Salt(GetStorePath("testZeroSize"), "testCachingFreenetStoreCHK", store, 10, false);
        var tracker = new CachingFreenetStoreTracker(0, cachingFreenetStorePeriod, ticker);
        using var cachingStore = new CachingFreenetStore<CHKBlock>(store, saltStore, tracker);
        cachingStore.Start(null!, true);
        for (int i = 0; i < 5; i++)
        {
            string test = "test" + i;
            ClientCHKBlock block = StoreTestUtil.EncodeBlockCHK(test);
            store.Put(block.GetBlock(), false);
            ClientCHK key = block.GetClientKey();
            assertNotNull(saltStore.Fetch(key.GetRoutingKey(), key.GetNodeCHK().GetFullKey(), false, false, false, false, null));
            assertEquals(test, StoreTestUtil.DecodeBlockCHK(store.Fetch(key.GetNodeCHK(), false, false, null)!, key));
        }
    }

    /// <summary>Going over the maximum size pushes everything to the underlying store and the size reaches 0.</summary>
    [Fact]
    public void TestOverMaximumSize()
    {
        string test = "test0";
        ClientCHKBlock block = StoreTestUtil.EncodeBlockCHK(test);
        long sizeBlock = block.GetBlock().GetRawData().Length + block.GetBlock().GetRawHeaders().Length + block.GetBlock().GetFullKey().Length + block.GetBlock().GetRoutingKey().Length;
        int howManyBlocks = (int)(cachingFreenetStoreMaxSize / sizeBlock) + 1;
        var store = new CHKStore();
        using var saltStore = Salt(GetStorePath("testOverMaximumSize"), "testCachingFreenetStoreCHK", store, howManyBlocks * 5, false);
        var tracker = new WaitableCachingFreenetStoreTracker(cachingFreenetStoreMaxSize, cachingFreenetStorePeriod, ticker);
        using var cachingStore = new CachingFreenetStore<CHKBlock>(store, saltStore, tracker);
        cachingStore.Start(null!, true);
        var chkBlocks = new List<ClientCHKBlock> { block };
        var tests = new List<string> { test };
        store.Put(block.GetBlock(), false);
        for (int i = 1; i < howManyBlocks; i++)
        {
            test = "test" + i;
            tests.Add(test);
            block = StoreTestUtil.EncodeBlockCHK(test);
            store.Put(block.GetBlock(), false);
            chkBlocks.Add(block);
        }
        tracker.WaitForZero();
        bool atLeastOneKey = false;
        for (int i = 0; i < howManyBlocks; i++)
        {
            ClientCHK key = chkBlocks[i].GetClientKey();
            // The salted hash store is lossy: it might have been replaced in a collision.
            if (saltStore.Fetch(key.GetRoutingKey(), key.GetNodeCHK().GetFullKey(), false, false, false, false, null) == null) continue;
            assertEquals(tests[i], StoreTestUtil.DecodeBlockCHK(store.Fetch(key.GetNodeCHK(), false, false, null)!, key));
            atLeastOneKey = true;
        }
        assertTrue("At least one key should have matched", atLeastOneKey);
    }

    [Fact]
    public void TestCollisionsOverMaximumSize()
    {
        var pk = new PubkeyStore();
        _ = new RAMFreenetStore<DSAPublicKey>(pk, 10);
        IGetPubkey pubkeyCache = new SimpleGetPubkey(pk);
        var store = new SSKStore(pubkeyCache);
        int sskBlockSize = store.GetTotalBlockSize();
        // A cache with a size limit of 1.5 SSKs.
        using var saltStore = Salt(GetStorePath("testCollisionsOverMaximumSize"), "testCachingFreenetStoreSSK", store, 20, true);
        var tracker = new WaitableCachingFreenetStoreTracker(sskBlockSize * 3 / 2, cachingFreenetStorePeriod, ticker);
        using var cachingStore = new CachingFreenetStore<SSKBlock>(store, saltStore, tracker);
        cachingStore.Start(null!, true);
        RandomSource random = new DummyRandomSource(12345);
        byte[] ckey = new byte[32];
        random.NextBytes(ckey);
        InsertableClientSSK ik = MakeSSK(random, ckey);
        // Write one key to the store.
        SSKBlock sskBlock = EncodeSSK(ik, "test", random);
        pubkeyCache.CacheKey(sskBlock.GetKey().GetPubKeyHash(), sskBlock.GetPubKey(), false, false, false, false, false);
        store.Put(sskBlock, false, false);
        assertEquals((long)sskBlockSize, tracker.GetSizeOfCache());
        // A colliding key.
        SSKBlock colliding = EncodeSSK(ik, "test1", random);
        Assert.Throws<KeyCollisionException>(() => store.Put(colliding, false, false));
        store.Put(colliding, true, false);
        // Size is still one key.
        assertEquals((long)sskBlockSize, tracker.GetSizeOfCache());
        // A second key: triggers the write to disk.
        InsertableClientSSK ik2 = MakeSSK(random, ckey);
        SSKBlock sskBlock2 = EncodeSSK(ik2, "test1", random);
        pubkeyCache.CacheKey(sskBlock2.GetKey().GetPubKeyHash(), sskBlock2.GetPubKey(), false, false, false, false, false);
        store.Put(sskBlock2, false, false);
        tracker.WaitForZero();
        assertTrue(store.Fetch(colliding.GetKey(), false, false, false, false, null)!.Equals(colliding));
        assertTrue(store.Fetch(sskBlock2.GetKey(), false, false, false, false, null)!.Equals(sskBlock2));
    }

    /// <summary>
    /// PushLeastRecentlyBlock() with a collision: it grabs a block for key K, writes it, then finds
    /// a different block for K and returns 0 rather than removing it.
    /// </summary>
    [Fact]
    public void TestManualWriteCollision()
    {
        var pk = new PubkeyStore();
        _ = new RAMFreenetStore<DSAPublicKey>(pk, 10);
        IGetPubkey pubkeyCache = new SimpleGetPubkey(pk);
        var store = new SSKStore(pubkeyCache);
        int sskBlockSize = store.GetTotalBlockSize();
        using var saltStore = Salt(GetStorePath("testManualWriteCollision"), "testCachingFreenetStoreSSK", store, 20, true);
        // Don't let the write complete until we say so.
        var delayStore = new WriteBlockableFreenetStore<SSKBlock>(saltStore, true);
        var tracker = new CachingFreenetStoreTracker(sskBlockSize * 3, cachingFreenetStorePeriod, ticker);
        using var cachingStore = new CachingFreenetStore<SSKBlock>(store, delayStore, tracker);
        cachingStore.Start(null!, true);
        RandomSource random = new DummyRandomSource(12345);
        byte[] ckey = new byte[32];
        random.NextBytes(ckey);
        InsertableClientSSK ik = MakeSSK(random, ckey);
        // Nothing to write.
        assertEquals(0L, tracker.GetSizeOfCache());
        assertEquals(-1L, cachingStore.PushLeastRecentlyBlock());
        // One key in the cache; not written through.
        SSKBlock sskBlock = EncodeSSK(ik, "test", random);
        pubkeyCache.CacheKey(sskBlock.GetKey().GetPubKeyHash(), sskBlock.GetPubKey(), false, false, false, false, false);
        store.Put(sskBlock, false, false);
        Task<long> future = Task.Run(cachingStore.PushLeastRecentlyBlock);
        delayStore.WaitForSomeBlocked();
        // A colliding key: the write above must then return 0.
        SSKBlock sskBlock2 = EncodeSSK(ik, "test1", random);
        Assert.Throws<KeyCollisionException>(() => store.Put(sskBlock2, false, false));
        store.Put(sskBlock2, true, false);
        // Size is still one key.
        assertEquals((long)sskBlockSize, tracker.GetSizeOfCache());
        // Now let the write through.
        delayStore.SetBlocked(false);
        assertEquals(0L, future.Result);
        NodeSSK key = sskBlock.GetKey();
        assertTrue(saltStore.Fetch(key.GetRoutingKey(), key.GetFullKey(), false, false, false, false, null)!.Equals(sskBlock));
        assertTrue(store.Fetch(key, false, false, false, false, null)!.Equals(sskBlock2));
        // Still needs writing.
        assertEquals((long)sskBlockSize, cachingStore.PushLeastRecentlyBlock());
        assertTrue(store.Fetch(key, false, false, false, false, null)!.Equals(sskBlock2));
    }

    [Fact]
    public void TestSimpleSSK()
    {
        var pk = new PubkeyStore();
        var ram = new RAMFreenetStore<DSAPublicKey>(pk, 5);
        pk.SetStore(ram);
        IGetPubkey pubkeyCache = new SimpleGetPubkey(pk);
        var store = new SSKStore(pubkeyCache);
        using var saltStore = Salt(GetStorePath("testSimpleSSK"), "testCachingFreenetStoreSSK", store, 20, true);
        var tracker = new CachingFreenetStoreTracker(cachingFreenetStoreMaxSize, cachingFreenetStorePeriod, ticker);
        using var cachingStore = new CachingFreenetStore<SSKBlock>(store, saltStore, tracker);
        cachingStore.Start(null!, true);
        RandomSource random = new DummyRandomSource(12345);
        for (int i = 0; i < 5; i++)
        {
            string test = "test" + i;
            ClientSSKBlock block = StoreTestUtil.EncodeBlockSSK(test, random);
            store.Put((SSKBlock)block.GetBlock(), false, false);
            ClientSSK key = block.GetClientKey();
            var ssk = (NodeSSK)key.GetNodeKey(true);
            pubkeyCache.CacheKey(ssk.GetPubKeyHash(), ssk.GetPubKey()!, false, false, false, false, false);
            // In the cache, *not* the underlying store.
            assertNull(saltStore.Fetch(ssk.GetRoutingKey(), ssk.GetFullKey(), false, false, false, false, null));
            assertEquals(test, StoreTestUtil.DecodeBlockSSK(store.Fetch(ssk, false, false, false, false, null)!, key));
        }
    }

    /// <summary>Re-open after close: closing writes the cache out.</summary>
    [Fact]
    public void TestOnCloseCHK()
    {
        var store = new CHKStore();
        string f = GetStorePath("testOnCloseCHK");
        var tests = new List<string>();
        var chkBlocks = new List<ClientCHKBlock>();
        var tracker = new CachingFreenetStoreTracker(cachingFreenetStoreMaxSize, cachingFreenetStorePeriod, ticker);
        using (var saltStore = Salt(f, "testCachingFreenetStoreOnClose", store, 10, false))
        using (var cachingStore = new CachingFreenetStore<CHKBlock>(store, saltStore, tracker))
        {
            cachingStore.Start(null!, true);
            for (int i = 0; i < 5; i++)
            {
                string test = "test" + i;
                ClientCHKBlock block = StoreTestUtil.EncodeBlockCHK(test);
                store.Put(block.GetBlock(), false);
                tests.Add(test);
                chkBlocks.Add(block);
                assertNull(saltStore.Fetch(block.GetKey().GetRoutingKey(), block.GetKey().GetFullKey(), false, false, false, false, null));
            }
        }
        store = new CHKStore();
        using (var saltStore2 = Salt(f, "testCachingFreenetStoreOnClose", store, 10, false))
        using (var cachingStore = new CachingFreenetStore<CHKBlock>(store, saltStore2, tracker))
        {
            cachingStore.Start(null!, true);
            bool atLeastOneKey = false;
            for (int i = 0; i < 5; i++)
            {
                ClientCHKBlock block = chkBlocks[i];
                ClientCHK key = block.GetClientKey();
                CHKBlock? verify = store.Fetch(key.GetNodeCHK(), false, false, null);
                // Might be missing because of collisions in the store.
                if (verify == null) continue;
                assertEquals(tests[i], StoreTestUtil.DecodeBlockCHK(verify, key));
                assertNotNull(saltStore2.Fetch(block.GetKey().GetRoutingKey(), block.GetKey().GetFullKey(), false, false, false, false, null));
                atLeastOneKey = true;
            }
            assertTrue("At least one Key should have been present in the store", atLeastOneKey);
        }
    }

    /// <summary>Things are written to disk after the caching period expires.</summary>
    [Fact]
    public void TestTimeExpireCHK()
    {
        var store = new CHKStore();
        using var saltStore = Salt(GetStorePath("testTimeExpireCHK"), "testCachingFreenetStoreTimeExpire", store, 10, false);
        var tracker = new WaitableCachingFreenetStoreTracker(cachingFreenetStoreMaxSize, 100, ticker);
        using var cachingStore = new CachingFreenetStore<CHKBlock>(store, saltStore, tracker);
        cachingStore.Start(null!, true);
        var chkBlocks = new List<ClientCHKBlock>();
        for (int i = 0; i < 5; i++)
        {
            ClientCHKBlock block = StoreTestUtil.EncodeBlockCHK("test" + i);
            chkBlocks.Add(block);
            store.Put(block.GetBlock(), false);
            assertNull(saltStore.Fetch(block.GetKey().GetRoutingKey(), block.GetKey().GetFullKey(), false, false, false, false, null));
        }
        tracker.WaitForZero();
        bool atLeastOneKey = false;
        for (int i = 0; i < 5; i++)
        {
            ClientCHKBlock block = chkBlocks[i];
            ClientCHK key = block.GetClientKey();
            CHKBlock? verify = store.Fetch(key.GetNodeCHK(), false, false, null);
            if (verify == null) continue;
            assertEquals("test" + i, StoreTestUtil.DecodeBlockCHK(verify, key));
            assertNotNull(saltStore.Fetch(block.GetKey().GetRoutingKey(), block.GetKey().GetFullKey(), false, false, false, false, null));
            atLeastOneKey = true;
        }
        assertTrue("At least one Key should have been present in the store", atLeastOneKey);
    }
}
