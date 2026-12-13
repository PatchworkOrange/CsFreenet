using System.Text;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Store;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Freenet.Support.Mathematics;
using Freenet.Support.Tests;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Store.Tests;

internal static class StoreTestUtil
{
    public static ClientCHKBlock EncodeBlockCHK(string test)
    {
        byte[] data = Encoding.UTF8.GetBytes(test);
        var bucket = new SimpleReadOnlyArrayBucket(data);
        return ClientCHKBlock.Encode(bucket, false, false, -1, bucket.Size(), null, null, 0);
    }

    public static string DecodeBlockCHK(CHKBlock verify, ClientCHK key)
    {
        var cb = new ClientCHKBlock(verify, key);
        IBucket output = cb.Decode(new ArrayBucketFactory(), 32768, false);
        return Encoding.UTF8.GetString(BucketTools.ToByteArray(output));
    }

    public static ClientSSKBlock EncodeBlockSSK(string test, JavaRandom random)
    {
        byte[] data = Encoding.UTF8.GetBytes(test);
        var bucket = new SimpleReadOnlyArrayBucket(data);
        InsertableClientSSK ik = InsertableClientSSK.CreateRandom((RandomSource)random, test);
        return ik.Encode(bucket, false, false, -1, bucket.Size(), (RandomSource)random, null);
    }

    public static string DecodeBlockSSK(SSKBlock verify, ClientSSK key)
    {
        var cb = ClientSSKBlock.Construct(verify, key);
        IBucket output = cb.Decode(new ArrayBucketFactory(), 32768, false);
        return Encoding.UTF8.GetString(BucketTools.ToByteArray(output));
    }

    public static string TempDir()
    {
        string d = Path.Combine(Path.GetTempPath(), "fnstore" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }
}

public class PubkeyStoreTest
{
    [Fact]
    public void TestSimple()
    {
        const int keys = 10;
        var pk = new PubkeyStore();
        _ = new RAMFreenetStore<DSAPublicKey>(pk, keys);
        DSAGroup group = Global.DSAgroupBigA;
        JavaRandom random = new MersenneTwister(1010101);
        var map = new Dictionary<ByteArrayWrapper, DSAPublicKey>();
        for (int i = 0; i < keys; i++)
        {
            var privKey = new DSAPrivateKey(group, random);
            var key = new DSAPublicKey(group, privKey);
            byte[] hash = key.AsBytesHash();
            map[new ByteArrayWrapper(hash)] = key.CloneKey();
            pk.Put(hash, key, false);
            assertTrue(pk.Fetch(hash, false, false, null)!.Equals(key));
        }
        int x = 0;
        foreach (var entry in map)
        {
            x++;
            assertTrue(pk.Fetch(entry.Key.Get(), false, false, null)!.Equals(entry.Value));
        }
        assertEquals(keys, x);
    }
}

public class SimplePubkeyCacheTest
{
    [Fact]
    public void TestSimple()
    {
        const int keys = 10;
        var pk = new PubkeyStore();
        _ = new RAMFreenetStore<DSAPublicKey>(pk, keys);
        IGetPubkey pubkeys = new SimpleGetPubkey(pk);
        DSAGroup group = Global.DSAgroupBigA;
        JavaRandom random = new MersenneTwister(1010101);
        var map = new Dictionary<ByteArrayWrapper, DSAPublicKey>();
        for (int i = 0; i < keys; i++)
        {
            var privKey = new DSAPrivateKey(group, random);
            var key = new DSAPublicKey(group, privKey);
            byte[] hash = key.AsBytesHash();
            map[new ByteArrayWrapper(hash)] = key.CloneKey();
            pubkeys.CacheKey(hash, key, false, false, false, false, false);
            assertTrue(pubkeys.GetKey(hash, false, false, null)!.Equals(key));
        }
        foreach (var entry in map) assertTrue(pubkeys.GetKey(entry.Key.Get(), false, false, null)!.Equals(entry.Value));
    }
}

public class SlashdotStoreTest : IDisposable
{
    private readonly JavaRandom weakPRNG = new(12340);
    private readonly PooledExecutor exec = new();
    private readonly string dir = StoreTestUtil.TempDir();
    private readonly TempBucketFactory tbf;

    public SlashdotStoreTest()
    {
        var fg = new FilenameGenerator(weakPRNG, true, dir, "temp-");
        tbf = new TempBucketFactory(exec, fg, 4096, 65536, weakPRNG, false, 2 * 1024 * 1024, null!);
        exec.Start();
    }

    public void Dispose()
    {
        try { Directory.Delete(dir, true); } catch (IOException) { }
    }

    [Fact]
    public void TestSimple()
    {
        var store = new CHKStore();
        _ = new SlashdotStore<CHKBlock>(store, 10, 30 * 1000, 5 * 1000, new TrivialTicker(exec), tbf);
        string test = "test";
        ClientCHKBlock block = StoreTestUtil.EncodeBlockCHK(test);
        store.Put(block.GetBlock(), false);
        ClientCHK key = block.GetClientKey();
        CHKBlock? verify = store.Fetch(key.GetNodeCHK(), false, false, null);
        assertEquals(test, StoreTestUtil.DecodeBlockCHK(verify!, key));
    }

    private sealed class PurgeableSlashdotStore(StoreCallback<CHKBlock> cb, ITicker t, IBucketFactory bf) : SlashdotStore<CHKBlock>(cb, 10, 0, 100, t, bf)
    {
        public void Purge() => PurgeOldData();
    }

    [Fact]
    public void TestDeletion()
    {
        var store = new CHKStore();
        var st = new SpeedyTicker();
        var ss = new PurgeableSlashdotStore(store, st, tbf);
        ClientCHKBlock block = StoreTestUtil.EncodeBlockCHK("test");
        store.Put(block.GetBlock(), false);
        // Do the same as what the ticker would have done...
        ss.Purge();
        ClientCHK key = block.GetClientKey();
        assertNull(store.Fetch(key.GetNodeCHK(), false, false, null));
    }
}

/// <summary>A store whose writes can be blocked, to test the caching store.</summary>
public class WriteBlockableFreenetStore<T> : ProxyFreenetStore<T> where T : class, IStorableBlock
{
    private bool blocked;
    private int countBlocked;
    private readonly object sync = new();

    public WriteBlockableFreenetStore(IFreenetStore<T> backDatastore, bool initialValue) : base(backDatastore)
    {
        blocked = initialValue;
    }

    public override void Put(T block, byte[] data, byte[] header, bool overwrite, bool oldBlock)
    {
        WaitForUnblocked();
        base.Put(block, data, header, overwrite, oldBlock);
    }

    internal void WaitForUnblocked()
    {
        lock (sync)
        {
            countBlocked++;
            Monitor.PulseAll(sync);
            try
            {
                while (blocked) Monitor.Wait(sync);
            }
            finally
            {
                countBlocked--;
            }
        }
    }

    public void SetBlocked(bool b)
    {
        lock (sync)
        {
            blocked = b;
            Monitor.PulseAll(sync);
        }
    }

    public void Unblock() => SetBlocked(false);

    public void Block() => SetBlocked(true);

    public int CountBlocked()
    {
        lock (sync) return countBlocked;
    }

    public void WaitForSomeBlocked(int minBlocked)
    {
        lock (sync)
        {
            while (countBlocked < minBlocked) Monitor.Wait(sync);
        }
    }

    public void WaitForSomeBlocked() => WaitForSomeBlocked(1);
}

/// <summary>Usually WriteBlockableFreenetStore is more appropriate.</summary>
public class SleepingFreenetStore<T>(int delay, IFreenetStore<T> underlying) : ProxyFreenetStore<T>(underlying) where T : class, IStorableBlock
{
    public override void Put(T block, byte[] data, byte[] header, bool overwrite, bool oldBlock)
    {
        Thread.Sleep(delay);
        base.Put(block, data, header, overwrite, oldBlock);
    }
}

public class MasterKeysTest
{
    [Fact]
    public void CreateReadChangePassword()
    {
        string dir = StoreTestUtil.TempDir();
        try
        {
            string file = Path.Combine(dir, "master.keys");
            JavaRandom random = new MersenneTwister(77);
            Freenet.Node.MasterKeys.ITERATE_TIME = 50;
            Freenet.Node.MasterKeys created = Freenet.Node.MasterKeys.Read(file, random, "");
            // Version, iterations, salt, IV, then flags + keys + secret + hash, encrypted.
            assertEquals(4L + 8 + 32 + 32 + 8 + 32 + 32 + 64 + 12, new FileInfo(file).Length);
            Freenet.Node.MasterKeys again = Freenet.Node.MasterKeys.Read(file, random, "");
            assertArrayEquals(created.GetClientCacheMasterKey(), again.GetClientCacheMasterKey());
            assertEquals(created.CreateDatabaseKey(), again.CreateDatabaseKey());
            again.ChangePassword(file, "secret", random);
            Assert.Throws<Freenet.Node.MasterKeysWrongPasswordException>(() => Freenet.Node.MasterKeys.Read(file, random, "wrong"));
            Freenet.Node.MasterKeys withPassword = Freenet.Node.MasterKeys.Read(file, random, "secret");
            assertArrayEquals(created.GetClientCacheMasterKey(), withPassword.GetClientCacheMasterKey());
            assertArrayEquals(created.CreateDatabaseKey().GetKeyForClientLayer(), withPassword.CreateDatabaseKey().GetKeyForClientLayer());
            File.WriteAllBytes(file, new byte[10]);
            Assert.Throws<Freenet.Node.MasterKeysFileSizeException>(() => Freenet.Node.MasterKeys.Read(file, random, ""));
        }
        finally
        {
            Freenet.Node.MasterKeys.ITERATE_TIME = 1000;
            Directory.Delete(dir, true);
        }
    }
}
