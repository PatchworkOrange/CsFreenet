using System.Text;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Node;
using Freenet.Store.SaltedHash;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Store.Tests;

/// <summary>Migration from a RAMFreenetStore to a SaltedHashFreenetStore, and the salted store's persistence and resizing.</summary>
[Collection("PersistenceTime")]
public class RAMSaltMigrationTest : IDisposable
{
    private readonly RandomSource strongPRNG = new DummyRandomSource(43210);
    private readonly JavaRandom weakPRNG = new(12340);
    private readonly PooledExecutor exec = new();
    private readonly ITicker ticker;
    private readonly List<string> dirs = [];

    public RAMSaltMigrationTest()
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

    private SaltedHashFreenetStore<CHKBlock> Open(string f, CHKStore store, int size, bool slotFilter, byte[]? masterKey = null) =>
        SaltedHashFreenetStore<CHKBlock>.Construct(f, "teststore", store, weakPRNG, size, slotFilter, SemiOrderedShutdownHook.Get(), true, true, ticker, masterKey);

    private static ClientCHKBlock EncodeBlock(string test, bool newFormat)
    {
        var bucket = new SimpleReadOnlyArrayBucket(Encoding.UTF8.GetBytes(test));
        return ClientCHKBlock.Encode(bucket, false, false, -1, bucket.Size(), null, null, newFormat ? Key.ALGO_AES_CTR_256_SHA256 : Key.ALGO_AES_PCFB_256_SHA256);
    }

    private static string DecodeBlock(CHKBlock verify, ClientCHK key) => StoreTestUtil.DecodeBlockCHK(verify, key);

    /// <summary>Inserts test blocks; returns the number of collisions.</summary>
    private static int InsertStandardTestBlocksIntoStore(int keycount, CHKStore store, List<string> values, List<ClientCHKBlock> blocks)
    {
        int collisions = 0;
        for (int i = 0; i < keycount; i++)
        {
            string value = "test" + i;
            ClientCHKBlock block = EncodeBlock(value, true);
            store.Put(block.GetBlock(), true);
            values.Add(value);
            blocks.Add(block);
            // A collision during the put: the size did not increase.
            if (store.KeyCount() + collisions == i) collisions++;
        }
        return collisions;
    }

    /// <summary>Probes all inserted keys to see which are actually there after collisions.</summary>
    private static void ProbeStoreBlocks(CHKStore store, List<string> values, List<ClientCHKBlock> blocks, List<string> storedValues, List<ClientCHKBlock> storedBlocks)
    {
        for (int i = 0; i < values.Count; i++)
        {
            if (store.Fetch(blocks[i].GetClientKey().GetNodeCHK(), false, false, null) != null)
            {
                storedValues.Add(values[i]);
                storedBlocks.Add(blocks[i]);
            }
        }
        assertTrue("Inserts failed, not a single key stored", storedValues.Count != 0);
    }

    private static void CheckStandardTestBlocks(CHKStore store, List<string> storedValues, List<ClientCHKBlock> storedBlocks, bool expectAll)
    {
        int numberOfHits = 0;
        for (int i = 0; i < storedBlocks.Count; i++)
        {
            string value = storedValues[i];
            ClientCHK key = storedBlocks[i].GetClientKey();
            CHKBlock? verify = store.Fetch(key.GetNodeCHK(), false, false, null);
            if (expectAll) assertNotNull("Expect all keys to be in store. Not found: " + value, verify);
            else if (verify == null) continue;
            assertEquals(value, DecodeBlock(verify!, key));
            numberOfHits++;
        }
        assertTrue("Not all keys in store were a hit", numberOfHits > 0);
    }

    [Fact]
    public void TestRAMStore_newFormat() => CheckRAMStore(true);

    [Fact]
    public void TestRAMStore_oldFormat() => CheckRAMStore(false);

    private static void CheckRAMStore(bool newFormat)
    {
        var store = new CHKStore();
        store.SetStore(new RAMFreenetStore<CHKBlock>(store, 10));
        ClientCHKBlock block = EncodeBlock("test", newFormat);
        store.Put(block.GetBlock(), false);
        ClientCHK key = block.GetClientKey();
        assertEquals("test", DecodeBlock(store.Fetch(key.GetNodeCHK(), false, false, null)!, key));
    }

    [Fact]
    public void TestRAMStoreOldBlocks()
    {
        var store = new CHKStore();
        store.SetStore(new RAMFreenetStore<CHKBlock>(store, 10));
        ClientCHKBlock block = EncodeBlock("test", false);
        store.Put(block.GetBlock(), true);
        ClientCHK key = block.GetClientKey();
        assertEquals("test", DecodeBlock(store.Fetch(key.GetNodeCHK(), false, false, null)!, key));
        // ignoreOldBlocks works.
        assertNull(store.Fetch(key.GetNodeCHK(), false, true, null));
        // A put with oldBlock = false unsets the flag.
        store.Put(block.GetBlock(), false);
        assertEquals("test", DecodeBlock(store.Fetch(key.GetNodeCHK(), false, true, null)!, key));
    }

    [Fact]
    public void TestSaltedStore_oldFormat() => CheckSaltedStore(false);

    [Fact]
    public void TestSaltedStore_newFormat() => CheckSaltedStore(true);

    private void CheckSaltedStore(bool newFormat)
    {
        var store = new CHKStore();
        using var saltStore = Open(GetStorePath(), store, 10, false);
        saltStore.Start(null, true);
        for (int i = 0; i < 5; i++)
        {
            string test = "test" + i;
            ClientCHKBlock block = EncodeBlock(test, newFormat);
            store.Put(block.GetBlock(), false);
            ClientCHK key = block.GetClientKey();
            assertEquals(test, DecodeBlock(store.Fetch(key.GetNodeCHK(), false, false, null)!, key));
        }
    }

    private void InnerTestSaltedStoreWithClose(int persistenceTime)
    {
        ResizablePersistentIntBuffer.SetPersistenceTime(persistenceTime);
        const int keycount = 5;
        var store = new CHKStore();
        string f = GetStorePath();
        var storedValues = new List<string>();
        var storedBlocks = new List<ClientCHKBlock>();
        using (var saltStore = Open(f, store, 10, false))
        {
            saltStore.Start(null, true);
            var values = new List<string>();
            var blocks = new List<ClientCHKBlock>();
            int collisions = InsertStandardTestBlocksIntoStore(keycount, store, values, blocks);
            ProbeStoreBlocks(store, values, blocks, storedValues, storedBlocks);
            assertEquals("Inserts minus collisions should equal the keys in the store. Collisions " + collisions, values.Count - collisions, storedBlocks.Count);
        }
        store = new CHKStore();
        using (Open(f, store, 10, false))
        {
            CheckStandardTestBlocks(store, storedValues, storedBlocks, true);
        }
    }

    /// <summary>Write straight through.</summary>
    [Fact]
    public void TestSaltedStoreWithClose_writeImmediately() => InnerTestSaltedStoreWithClose(-1);

    /// <summary>Write on shutdown.</summary>
    [Fact]
    public void TestSaltedStoreWithClose_writeOnShotdown() => InnerTestSaltedStoreWithClose(0);

    [Fact]
    public void TestSaltedStoreWithClose_waitLongerThanPersistenceTime() => InnerTestSaltedStoreWithClose(1000);

    /// <summary>Longer interval than the delay: written on shutdown.</summary>
    [Fact]
    public void TestSaltedStoreWithClose_noWaitWithPersincenceTime_relayOnClose() => InnerTestSaltedStoreWithClose(5000);

    private void CheckBlocks(CHKStore store, bool write, bool expectFailure)
    {
        for (int i = 0; i < 5; i++)
        {
            string test = "test" + i;
            // Mix old and new formats in the same store.
            ClientCHKBlock block = EncodeBlock(test, (i & 1) == 1);
            if (write) store.Put(block.GetBlock(), false);
            ClientCHK key = block.GetClientKey();
            CHKBlock? verify = store.Fetch(key.GetNodeCHK(), false, false, null);
            if (expectFailure) assertNull(verify);
            else assertEquals(test, DecodeBlock(verify!, key));
        }
    }

    /// <summary>If the slot filter is given time to write, forcing unknown slots to known-empty still works.</summary>
    [Fact]
    public void TestSaltedStoreWithClose_withPersincenceTimeAndLongerWait_forceKownEmpty()
    {
        ResizablePersistentIntBuffer.SetPersistenceTime(1000);
        string f = GetStorePath();
        var store = new CHKStore();
        using (var saltStore = Open(f, store, 10, true))
        {
            saltStore.Start(ticker, true);
            CheckBlocks(store, false, true); // Make sure it's clear.
            CheckBlocks(store, true, false);
            Thread.Sleep(2000);
        }
        store = new CHKStore();
        using (var saltStore = Open(f, store, 10, true))
        {
            saltStore.Start(ticker, true);
            saltStore.ForceValidEmpty();
            CheckBlocks(store, false, false);
        }
    }

    [Fact]
    public void TestSaltedStoreOldBlock_noSlotFilters_bloomZero() => CheckSaltedStoreOldBlocks(5, 10, false);

    [Fact]
    public void TestSaltedStoreOldBlock_noSlotFilters_bloom50() => CheckSaltedStoreOldBlocks(5, 10, false);

    [Fact]
    public void TestSaltedStoreOldBlock_withSlotFilters_bloomZero() => CheckSaltedStoreOldBlocks(5, 10, true);

    private void CheckSaltedStoreOldBlocks(int keycount, int size, bool useSlotFilter)
    {
        ResizablePersistentIntBuffer.SetPersistenceTime(1000);
        var store = new CHKStore();
        using var saltStore = Open(GetStorePath(), store, size, useSlotFilter);
        saltStore.Start(null, true);
        var values = new List<string>();
        var blocks = new List<ClientCHKBlock>();
        int collisions = InsertStandardTestBlocksIntoStore(keycount, store, values, blocks);
        var storedValues = new List<string>();
        var storedBlocks = new List<ClientCHKBlock>();
        ProbeStoreBlocks(store, values, blocks, storedValues, storedBlocks);
        assertEquals("Inserts minus collisions should equal the keys in the store. Collisions " + collisions, values.Count - collisions, storedBlocks.Count);
        for (int i = 0; i < storedValues.Count; i++)
        {
            ClientCHKBlock block = storedBlocks[i];
            ClientCHK key = block.GetClientKey();
            assertEquals(storedValues[i], DecodeBlock(store.Fetch(key.GetNodeCHK(), false, false, null)!, key));
            // ignoreOldBlocks works.
            assertNull(store.Fetch(key.GetNodeCHK(), false, true, null));
            // A put with oldBlock = false unsets the flag.
            store.Put(block.GetBlock(), false);
            assertEquals(storedValues[i], DecodeBlock(store.Fetch(key.GetNodeCHK(), false, true, null)!, key));
        }
    }

    [Fact]
    public void TestSaltedStoreResize_noUseSlotFilter_writeImmediately_noAbort_openNewSize() => CheckSaltedStoreResize(5, 10, 20, false, -1, false, true);

    [Fact]
    public void TestSaltedStoreResize_useSlotFilter_writeImmediately_noAbort_openNewSize() => CheckSaltedStoreResize(5, 10, 20, true, -1, false, true);

    /// <summary>Will write to disk on shutdown.</summary>
    [Fact]
    public void TestSaltedStoreResize_useSlotFilter_1h_noAbort_openNewSize() => CheckSaltedStoreResize(5, 10, 20, true, 60000, false, true);

    /// <summary>Using the old size makes it resize back on startup.</summary>
    [Fact]
    public void TestSaltedStoreResize_useSlotFilter_1h_noAbort_noOpenNewSize() => CheckSaltedStoreResize(5, 10, 20, true, 60000, false, false);

    /// <summary>The slot filter is forced to disk after resizing, so abort still works with a long write time.</summary>
    [Fact]
    public void TestSaltedStoreResize_useSlotFilter_1h_abort_openNewSize() => CheckSaltedStoreResize(5, 10, 20, true, 60000, true, true);

    [Fact]
    public void TestSaltedStoreResize_useSlotFilter_1h_abort_noOpenNewSize() => CheckSaltedStoreResize(5, 10, 20, true, 60000, true, false);

    private void CheckSaltedStoreResize(int keycount, int size, int newSize, bool useSlotFilter, int persistenceTime, bool abort, bool openNewSize)
    {
        string f = GetStorePath();
        ResizablePersistentIntBuffer.SetPersistenceTime(persistenceTime);
        var store = new CHKStore();
        SaltedHashFreenetStore.NO_CLEANER_SLEEP = true;
        var storedValues = new List<string>();
        var storedBlocks = new List<ClientCHKBlock>();
        using (var saltStore = Open(f, store, size, useSlotFilter))
        {
            saltStore.Start(ticker, true);
            var values = new List<string>();
            var blocks = new List<ClientCHKBlock>();
            int collisions = InsertStandardTestBlocksIntoStore(keycount, store, values, blocks);
            saltStore.SetMaxKeys(newSize, true);
            ProbeStoreBlocks(store, values, blocks, storedValues, storedBlocks);
            assertEquals("Inserts minus collisions should equal the keys in the store. Collisions " + collisions, values.Count - collisions, storedBlocks.Count);
            saltStore.Close(abort);
        }
        store = new CHKStore();
        using (var saltStore = Open(f, store, openNewSize ? newSize : size, useSlotFilter))
        {
            saltStore.Start(ticker, true);
            // With the new size all previously found keys must be there; reopening at the old size
            // resizes again, which can lose keys to new collisions.
            CheckStandardTestBlocks(store, storedValues, storedBlocks, openNewSize);
        }
    }

    [Fact]
    public void TestMigrate() => CheckMigrate(null);

    [Fact]
    public void TestMigrateKeyed()
    {
        byte[] storeKey = new byte[32];
        strongPRNG.NextBytes(storeKey);
        CheckMigrate(storeKey);
    }

    private void CheckMigrate(byte[]? storeKey)
    {
        var store = new CHKStore();
        var ramStore = new RAMFreenetStore<CHKBlock>(store, 10);
        store.SetStore(ramStore);
        ClientCHKBlock block = EncodeBlock("test", true);
        store.Put(block.GetBlock(), false);
        ClientCHK key = block.GetClientKey();
        assertEquals("test", DecodeBlock(store.Fetch(key.GetNodeCHK(), false, false, null)!, key));
        var newStore = new CHKStore();
        using var saltStore = Open(GetStorePath(), newStore, 10, false, storeKey);
        saltStore.Start(null, true);
        ramStore.MigrateTo(newStore, false);
        assertEquals("test", DecodeBlock(newStore.Fetch(key.GetNodeCHK(), false, false, null)!, key));
    }
}
