using Freenet.Compat;
using Freenet.Keys;
using Freenet.Node;
using Freenet.Store.SaltedHash;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Store.Tests;

/// <summary>Tests the slot filter mechanism.</summary>
[Collection("PersistenceTime")]
public class SaltedHashSlotFilterTest : IDisposable
{
    private const int TEST_COUNT = 20;
    private const int ACCEPTABLE_FALSE_POSITIVES = 2;
    private const int STORE_SIZE = TEST_COUNT * 5;

    private readonly JavaRandom weakPRNG = new(12340);
    private readonly PooledExecutor exec = new();
    private readonly ITicker ticker;
    private readonly List<string> dirs = [];

    public SaltedHashSlotFilterTest()
    {
        ticker = new TrivialTicker(exec);
        ResizablePersistentIntBuffer.SetPersistenceTime(-1);
        exec.Start();
    }

    public void Dispose()
    {
        SaltedHashFreenetStore.NO_CLEANER_SLEEP = false;
        ResizablePersistentIntBuffer.SetPersistenceTime(-1);
        foreach (string d in dirs)
            try { Directory.Delete(d, true); } catch (IOException) { }
    }

    private string GetStorePath()
    {
        string d = StoreTestUtil.TempDir();
        dirs.Add(d);
        return d;
    }

    private SaltedHashFreenetStore<CHKBlock> Open(string f, CHKStore store, int size, bool slotFilter) =>
        SaltedHashFreenetStore<CHKBlock>.Construct(f, "testCachingFreenetStoreCHK", store, weakPRNG, size, slotFilter, SemiOrderedShutdownHook.Get(), true, true, ticker, null);

    private static int PopulateStore(CHKStore store, SaltedHashFreenetStore<CHKBlock> saltStore, int numKeys)
    {
        int falsePositives = 0;
        for (int i = 0; i < numKeys; i++)
        {
            string testValue = "test" + i;
            ClientCHKBlock block = StoreTestUtil.EncodeBlockCHK(testValue);
            ClientCHK key = block.GetClientKey();
            byte[] routingKey = key.GetRoutingKey();
            if (saltStore.ProbablyInStore(routingKey)) falsePositives++;
            store.Put(block.GetBlock(), false);
            assertTrue(saltStore.ProbablyInStore(routingKey));
            CHKBlock? verifyBlock = store.Fetch(key.GetNodeCHK(), false, false, null);
            assertEquals(testValue, StoreTestUtil.DecodeBlockCHK(verifyBlock!, key));
        }
        return falsePositives;
    }

    private static void CheckStore(CHKStore store, SaltedHashFreenetStore<CHKBlock> saltStore, int numKeys, bool requireAll = false)
    {
        bool atLeastOneKey = false;
        for (int i = 0; i < numKeys; i++)
        {
            string value = "test" + i;
            ClientCHKBlock block = StoreTestUtil.EncodeBlockCHK(value);
            ClientCHK key = block.GetClientKey();
            byte[] routingKey = key.GetRoutingKey();
            CHKBlock? verifyBlock = store.Fetch(key.GetNodeCHK(), false, false, null);
            if (!requireAll && verifyBlock == null) continue;
            assertTrue(saltStore.ProbablyInStore(routingKey));
            assertEquals(value, StoreTestUtil.DecodeBlockCHK(verifyBlock!, key));
            atLeastOneKey = true;
        }
        assertTrue("At least one key should have been present", atLeastOneKey);
    }

    [Fact]
    public void TestCHKPresent_writeImmediately() => CheckCHKPresent(-1, TEST_COUNT, ACCEPTABLE_FALSE_POSITIVES, STORE_SIZE);

    /// <summary>Much longer than the test will take.</summary>
    [Fact]
    public void TestCHKPresent_veryLongPersistanceTime() => CheckCHKPresent(600 * 1000, TEST_COUNT, ACCEPTABLE_FALSE_POSITIVES, STORE_SIZE);

    /// <summary>Check that it doesn't reuse slots if it can avoid it.</summary>
    [Fact]
    public void TestCHKPresent_noReuseSlots() =>
        CheckCHKPresent(-1, SaltedHashFreenetStore<CHKBlock>.OPTION_MAX_PROBE, 1, SaltedHashFreenetStore<CHKBlock>.OPTION_MAX_PROBE);

    [Fact]
    public void TestCHKPresent_smallStoreSpace() => CheckCHKPresent(-1, 10, 1, 20);

    private void CheckCHKPresent(int persistenceTime, int testCount, int acceptableFalsePositives, int storeSize)
    {
        ResizablePersistentIntBuffer.SetPersistenceTime(persistenceTime);
        string f = GetStorePath();
        var store = new CHKStore();
        using SaltedHashFreenetStore<CHKBlock> saltStore = Open(f, store, storeSize, true);
        saltStore.Start(null, true);
        int falsePositives = PopulateStore(store, saltStore, testCount);
        assertTrue(falsePositives <= acceptableFalsePositives);
        CheckStore(store, saltStore, testCount, true);
    }

    [Fact]
    public void TestCHKPresentWithClose_writeImmediately() => CheckCHKPresentWithClose(-1);

    [Fact]
    public void TestCHKPresentWithClose_veryLongPersistanceTime() => CheckCHKPresentWithClose(600 * 1000);

    private void CheckCHKPresentWithClose(int persistenceTime)
    {
        ResizablePersistentIntBuffer.SetPersistenceTime(persistenceTime);
        string f = GetStorePath();
        var store = new CHKStore();
        using (SaltedHashFreenetStore<CHKBlock> saltStore = Open(f, store, STORE_SIZE, true))
        {
            saltStore.Start(null, true);
            assertTrue(PopulateStore(store, saltStore, TEST_COUNT) <= ACCEPTABLE_FALSE_POSITIVES);
        }
        store = new CHKStore();
        using (SaltedHashFreenetStore<CHKBlock> saltStore = Open(f, store, STORE_SIZE, true))
        {
            saltStore.Start(null, true);
            CheckStore(store, saltStore, TEST_COUNT);
        }
    }

    [Fact]
    public void TestCHKPresentWithAbort()
    {
        ResizablePersistentIntBuffer.SetPersistenceTime(1000);
        string f = GetStorePath();
        var store = new CHKStore();
        using (SaltedHashFreenetStore<CHKBlock> saltStore = Open(f, store, STORE_SIZE, true))
        {
            saltStore.Start(null, true);
            assertTrue(PopulateStore(store, saltStore, TEST_COUNT) <= ACCEPTABLE_FALSE_POSITIVES);
            saltStore.Close(true);
        }
        store = new CHKStore();
        using (SaltedHashFreenetStore<CHKBlock> saltStore = Open(f, store, STORE_SIZE, true))
        {
            saltStore.Start(null, true);
            CheckStore(store, saltStore, TEST_COUNT);
        }
    }

    [Fact]
    public void TestCHKDelayedTurnOnSlotFilters()
    {
        ResizablePersistentIntBuffer.SetPersistenceTime(1000);
        string f = GetStorePath();
        var store = new CHKStore();
        using (SaltedHashFreenetStore<CHKBlock> saltStore = Open(f, store, STORE_SIZE, false))
        {
            saltStore.Start(null, true);
            assertEquals(TEST_COUNT, PopulateStore(store, saltStore, TEST_COUNT));
        }
        store = new CHKStore();
        // Now turn on slot filters. Does it still work?
        using (SaltedHashFreenetStore<CHKBlock> saltStore = Open(f, store, STORE_SIZE, true))
        {
            saltStore.Start(null, true);
            CheckStore(store, saltStore, TEST_COUNT);
        }
    }

    [Fact]
    public void TestCHKDelayedTurnOnSlotFiltersWithCleaner()
    {
        ResizablePersistentIntBuffer.SetPersistenceTime(1000);
        string f = GetStorePath();
        var store = new CHKStore();
        using (SaltedHashFreenetStore<CHKBlock> saltStore = Open(f, store, STORE_SIZE, false))
        {
            saltStore.Start(null, true);
            assertEquals(TEST_COUNT, PopulateStore(store, saltStore, TEST_COUNT));
        }
        store = new CHKStore();
        SaltedHashFreenetStore.NO_CLEANER_SLEEP = true;
        using (SaltedHashFreenetStore<CHKBlock> saltStore = Open(f, store, STORE_SIZE, true))
        {
            saltStore.Start(null, true);
            saltStore.TestingWaitForCleanerDone(50, 100);
            CheckStore(store, saltStore, TEST_COUNT);
        }
    }
}
