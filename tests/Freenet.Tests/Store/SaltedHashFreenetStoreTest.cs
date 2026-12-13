using System.Text;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Node;
using Freenet.Store.SaltedHash;
using Freenet.Support;
using Freenet.Support.IO;
using Xunit;
using static Freenet.Tests.JUnit;
using SHA256 = Freenet.Crypt.SHA256;

namespace Freenet.Store.Tests;

[Collection("PersistenceTime")]
public class SaltedHashFreenetStoreTest : IDisposable
{
    private readonly JavaRandom weakPRNG = new(12340);
    private readonly PooledExecutor exec = new();
    private readonly ITicker ticker;
    private readonly List<string> dirs = [];

    public SaltedHashFreenetStoreTest()
    {
        ticker = new TrivialTicker(exec);
        exec.Start();
        ResizablePersistentIntBuffer.SetPersistenceTime(-1);
    }

    public void Dispose()
    {
        foreach (string d in dirs)
            try { Directory.Delete(d, true); } catch (IOException) { }
    }

    private string NewFolder()
    {
        string d = StoreTestUtil.TempDir();
        dirs.Add(d);
        return d;
    }

    /// <summary>Simple test with CHK without slot filter.</summary>
    [Fact]
    public void TestSimpleCHK()
    {
        string f = NewFolder();
        var store = new CHKStore();
        SaltedHashFreenetStore<CHKBlock> saltStore = SaltedHashFreenetStore<CHKBlock>.Construct(f, "testSaltedHashFreenetStoreCHK", store, weakPRNG, 10, false, SemiOrderedShutdownHook.Get(), true, true, ticker, null);
        saltStore.Start(null, true);
        for (int i = 0; i < 5; i++)
        {
            string test = "test" + i;
            ClientCHKBlock block = StoreTestUtil.EncodeBlockCHK(test);
            store.Put(block.GetBlock(), false);
            ClientCHK key = block.GetClientKey();
            CHKBlock? verify = store.Fetch(key.GetNodeCHK(), false, false, null);
            assertEquals(test, StoreTestUtil.DecodeBlockCHK(verify!, key));
        }
        saltStore.Close();
    }

    /// <summary>Simple test with SSK without slot filter.</summary>
    [Fact]
    public void TestSimpleSSK()
    {
        string f = NewFolder();
        const int keys = 5;
        var pk = new PubkeyStore();
        _ = new RAMFreenetStore<DSAPublicKey>(pk, keys);
        IGetPubkey pubkeyCache = new SimpleGetPubkey(pk);
        var store = new SSKStore(pubkeyCache);
        SaltedHashFreenetStore<SSKBlock> saltStore = SaltedHashFreenetStore<SSKBlock>.Construct(f, "testSaltedHashFreenetStoreSSK", store, weakPRNG, 20, false, SemiOrderedShutdownHook.Get(), true, true, ticker, null);
        saltStore.Start(null, true);
        RandomSource random = new DummyRandomSource(12345);
        for (int i = 0; i < 5; i++)
        {
            string test = "test" + i;
            ClientSSKBlock block = StoreTestUtil.EncodeBlockSSK(test, random);
            var sskBlock = (SSKBlock)block.GetBlock();
            store.Put(sskBlock, false, false);
            ClientSSK key = block.GetClientKey();
            var ssk = (NodeSSK)key.GetNodeKey(true);
            pubkeyCache.CacheKey(ssk.GetPubKeyHash(), ssk.GetPubKey()!, false, false, false, false, false);
            SSKBlock? verify = store.Fetch(ssk, false, false, false, false, null);
            assertEquals(test, StoreTestUtil.DecodeBlockSSK(verify!, key));
        }
        saltStore.Close();
    }

    [Fact]
    public void TestOnCollisionsSSK()
    {
        // Slot filters off: straight to disk, because ProbablyInStore() always returns true.
        CheckOnCollisionsSSK(false);
        // Slot filters on: same result.
        CheckOnCollisionsSSK(true);
    }

    private void CheckOnCollisionsSSK(bool useSlotFilter)
    {
        string f = NewFolder();
        const int keys = 5;
        var pk = new PubkeyStore();
        _ = new RAMFreenetStore<DSAPublicKey>(pk, keys);
        IGetPubkey pubkeyCache = new SimpleGetPubkey(pk);
        var store = new SSKStore(pubkeyCache);
        SaltedHashFreenetStore<SSKBlock> saltStore = SaltedHashFreenetStore<SSKBlock>.Construct(f, "testSaltedHashFreenetStoreOnCloseSSK", store, weakPRNG, 10, useSlotFilter, SemiOrderedShutdownHook.Get(), true, true, ticker, null);
        saltStore.Start(null, true);
        RandomSource random = new DummyRandomSource(12345);
        byte[] ckey = new byte[32];
        random.NextBytes(ckey);
        DSAGroup g = Global.DSAgroupBigA;
        var privKey = new DSAPrivateKey(g, random);
        var pubKey = new DSAPublicKey(g, privKey);
        byte[] pkHash = SHA256.Digest(pubKey.AsBytes());
        var ik = new InsertableClientSSK("myDOC", pkHash, pubKey, privKey, ckey, Key.ALGO_AES_PCFB_256_SHA256);

        var bucket = new SimpleReadOnlyArrayBucket(Encoding.UTF8.GetBytes("test"));
        ClientSSKBlock block = ik.Encode(bucket, false, false, -1, bucket.Size(), random, null);
        var sskBlock = (SSKBlock)block.GetBlock();
        store.Put(sskBlock, false, false);
        // The same block: no collision.
        store.Put(sskBlock, false, false);

        var bucket1 = new SimpleReadOnlyArrayBucket(Encoding.UTF8.GetBytes("test1"));
        ClientSSKBlock block1 = ik.Encode(bucket1, false, false, -1, bucket1.Size(), random, null);
        var sskBlock1 = (SSKBlock)block1.GetBlock();
        // Different content, same key: a collision.
        Assert.Throws<KeyCollisionException>(() => store.Put(sskBlock1, false, false));
        // With overwrite set, no collision.
        store.Put(sskBlock1, true, false);

        ClientSSK key = block1.GetClientKey();
        pubkeyCache.CacheKey(sskBlock.GetKey().GetPubKeyHash(), sskBlock.GetKey().GetPubKey()!, false, false, false, false, false);
        var ssk = (NodeSSK)key.GetNodeKey(true);
        SSKBlock? verify = store.Fetch(ssk, false, false, false, false, null);
        assertEquals("test1", StoreTestUtil.DecodeBlockSSK(verify!, key));
        saltStore.Close();
    }

    /// <summary>New: the store survives a close and reopen, and resizes keep the blocks.</summary>
    [Fact]
    public void ReopenAndResize()
    {
        string f = NewFolder();
        var store = new CHKStore();
        var saltStore = SaltedHashFreenetStore<CHKBlock>.Construct(f, "reopen", store, weakPRNG, 50, true, SemiOrderedShutdownHook.Get(), true, true, ticker, null);
        saltStore.Start(null, true);
        var blocks = new List<ClientCHKBlock>();
        for (int i = 0; i < 10; i++)
        {
            ClientCHKBlock block = StoreTestUtil.EncodeBlockCHK("block" + i);
            store.Put(block.GetBlock(), false);
            blocks.Add(block);
        }
        assertEquals(10L, saltStore.KeyCount());
        assertTrue(saltStore.ProbablyInStore(blocks[3].GetBlock().GetRoutingKey()));
        saltStore.Close();
        assertTrue(File.Exists(Path.Combine(f, "reopen.config")));
        // Salt, sizes, key count, generation, flags, reserved, then the four statistics: 96 bytes.
        assertEquals(96L, new FileInfo(Path.Combine(f, "reopen.config")).Length);

        // Reopen with a bigger size: resized on start, blocks kept.
        var store2 = new CHKStore();
        var saltStore2 = SaltedHashFreenetStore<CHKBlock>.Construct(f, "reopen", store2, weakPRNG, 100, true, SemiOrderedShutdownHook.Get(), true, true, ticker, null);
        saltStore2.Start(null, true);
        assertEquals(100L, saltStore2.GetMaxKeys());
        for (int i = 0; i < 10; i++)
        {
            ClientCHK key = blocks[i].GetClientKey();
            CHKBlock? verify = store2.Fetch(key.GetNodeCHK(), false, false, null);
            assertNotNull(verify);
            assertEquals("block" + i, StoreTestUtil.DecodeBlockCHK(verify!, key));
        }
        // An unknown key is a miss.
        assertNull(store2.Fetch(StoreTestUtil.EncodeBlockCHK("never stored").GetClientKey().GetNodeCHK(), false, false, null));
        assertTrue(saltStore2.Misses() >= 1);
        saltStore2.Close();
        assertEquals(100L * 0x80, new FileInfo(Path.Combine(f, "reopen.metadata")).Length);
        // CHK: 36 header + 32768 data padded to 512 bytes.
        assertEquals(100L * ((36 + 32768 + 511) & ~511), new FileInfo(Path.Combine(f, "reopen.hd")).Length);
    }

    /// <summary>New: an encrypted (client cache) store needs the same master key to read back.</summary>
    [Fact]
    public void MasterKeyEncryptsTheSalt()
    {
        string f = NewFolder();
        byte[] masterKey = new byte[32];
        new JavaRandom(5).NextBytes(masterKey);
        var store = new CHKStore();
        var s1 = SaltedHashFreenetStore<CHKBlock>.Construct(f, "cache", store, weakPRNG, 10, true, SemiOrderedShutdownHook.Get(), true, true, ticker, masterKey);
        s1.Start(null, true);
        ClientCHKBlock block = StoreTestUtil.EncodeBlockCHK("secret");
        store.Put(block.GetBlock(), false);
        s1.Close();
        var store2 = new CHKStore();
        var s2 = SaltedHashFreenetStore<CHKBlock>.Construct(f, "cache", store2, weakPRNG, 10, true, SemiOrderedShutdownHook.Get(), true, true, ticker, masterKey);
        s2.Start(null, true);
        assertNotNull(store2.Fetch(block.GetClientKey().GetNodeCHK(), false, false, null));
        s2.Close();
        // With another master key the salt is wrong, so nothing is found.
        byte[] other = (byte[])masterKey.Clone();
        other[0] ^= 1;
        var store3 = new CHKStore();
        var s3 = SaltedHashFreenetStore<CHKBlock>.Construct(f, "cache", store3, weakPRNG, 10, true, SemiOrderedShutdownHook.Get(), true, true, ticker, other);
        s3.Start(null, true);
        assertNull(store3.Fetch(block.GetClientKey().GetNodeCHK(), false, false, null));
        s3.Close();
    }
}
