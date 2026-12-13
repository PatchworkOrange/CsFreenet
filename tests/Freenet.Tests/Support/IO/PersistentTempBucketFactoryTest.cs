using Freenet.Client.Async;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Support.Api;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.IO.Tests;

/// <summary>
/// PersistentTempBucketFactory: delayed freeing across commits, cleaning up unregistered files at
/// startup, and save/restore/resume of the encrypted bucket chain. (No Java test existed.)
/// </summary>
public class PersistentTempBucketFactoryTest : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("ptbf").FullName;

    public void Dispose()
    {
        try { Directory.Delete(dir, true); } catch (Exception) { }
    }

    private sealed class AlwaysSpace : IDiskSpaceChecker
    {
        public bool CheckDiskSpace(string file, int toWrite, int bufferSize) => true;
    }

    private PersistentTempBucketFactory Make(bool encrypt, MasterSecret secret)
    {
        var f = new PersistentTempBucketFactory(dir, "freenet-temp-", new DummyRandomSource(1), new JavaRandom(2), encrypt);
        f.SetDiskSpaceChecker(new AlwaysSpace());
        f.SetMasterSecret(secret);
        return f;
    }

    [Fact]
    public void TestDelayedFree()
    {
        var f = Make(false, new MasterSecret());
        f.CompletedInit();
        IRandomAccessBucket b = f.MakeBucket(-1);
        using (var os = b.GetOutputStream()) os.Write(new byte[100]);
        assertEquals(1, Directory.GetFiles(dir).Length);
        // Freed in the same commit it was created in: deleted at once.
        b.Free();
        assertEquals(0, Directory.GetFiles(dir).Length);

        IRandomAccessBucket b2 = f.MakeBucket(-1);
        using (var os = b2.GetOutputStream()) os.Write(new byte[100]);
        assertNull(f.GrabBucketsToFree()); // nothing yet; doesn't advance the commit
        // Advance the commit by freeing something created earlier.
        IRandomAccessBucket b3 = f.MakeBucket(-1);
        using (var os = b3.GetOutputStream()) os.Write(new byte[1]);
        IDelayedFree[] none = f.GrabBucketsToFree();
        assertNull(none);
        assertEquals(1L, f.CommitID());
    }

    [Fact]
    public void TestCrossCommitFreeAndStartupCleanup()
    {
        var secret = new MasterSecret();
        var f = Make(true, secret);
        f.CompletedInit();
        IRandomAccessBucket keep = f.MakeBucket(-1);
        var data = new byte[3000];
        new JavaRandom(9).NextBytes(data);
        using (var os = keep.GetOutputStream()) os.Write(data);
        IRandomAccessBucket drop = f.MakeBucket(-1);
        using (var os = drop.GetOutputStream()) os.Write(new byte[10]);

        // Persist "keep".
        var ms = new MemoryStream();
        var dos = new DataOutputStream(ms);
        keep.StoreTo(dos);
        dos.Flush();

        // Simulate a commit boundary, then free "drop": it must wait for the next commit.
        typeof(PersistentTempBucketFactory).GetField("commitID", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(f, 2L);
        drop.Free();
        assertEquals(2, Directory.GetFiles(dir).Length);
        IDelayedFree[] toFree = f.GrabBucketsToFree();
        assertEquals(1, toFree.Length);
        assertEquals(3L, f.CommitID());
        f.FinishDelayedFree(toFree);
        assertEquals(1, Directory.GetFiles(dir).Length);

        // "Restart": a stray file is deleted, the registered one is kept.
        File.WriteAllBytes(Path.Combine(dir, "freenet-temp-stray"), [1, 2, 3]);
        var f2 = Make(true, secret);
        var restored = (IRandomAccessBucket)BucketTools.RestoreFrom(new DataInputStream(new MemoryStream(ms.ToArray())), f2.fg, f2, secret);
        var context = new ClientContext { persistentFG = f2.fg, persistentFileTracker = f2, persistentBucketFactory = f2 };
        context.SetPersistentMasterSecret(secret);
        restored.OnResume(context);
        f2.CompletedInit();
        assertEquals(1, Directory.GetFiles(dir).Length);
        assertEquals(data.Length, restored.Size());
        assertArrayEquals(data, BucketTools.ToByteArray(restored));
    }
}
