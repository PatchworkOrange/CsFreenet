using Freenet.Client.Async;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Support.Api;

namespace Freenet.Support.IO;

/// <summary>
/// A persistent bucket whose actual freeing is delayed until after the next commit (so a crash
/// can't leave the database referring to deleted data). Converted from freenet.support.io.DelayedFreeBucket.
/// </summary>
public class DelayedFreeBucket : IBucket, IDelayedFree
{
    private IPersistentFileTracker factory;
    private readonly IBucket bucket;
    private bool freed;
    private bool migrated;
    private readonly long createdCommitID;

    private static volatile bool logMINOR;

    static DelayedFreeBucket()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(DelayedFreeBucket))));
    }

    public bool ToFree()
    {
        lock (this) return freed;
    }

    public DelayedFreeBucket(IPersistentFileTracker factory, IBucket bucket)
    {
        this.factory = factory;
        this.bucket = bucket ?? throw new ArgumentNullException(nameof(bucket));
        createdCommitID = factory.CommitID();
    }

    private void Check()
    {
        lock (this)
        {
            if (migrated) throw new IOException("Already migrated to a RandomAccessBucket");
            if (freed) throw new IOException("Already freed");
        }
    }

    public Stream GetOutputStream() { Check(); return bucket.GetOutputStream(); }
    public Stream GetOutputStreamUnbuffered() { Check(); return bucket.GetOutputStreamUnbuffered(); }
    public Stream GetInputStream() { Check(); return bucket.GetInputStream(); }
    public Stream GetInputStreamUnbuffered() { Check(); return bucket.GetInputStreamUnbuffered(); }
    public string GetName() => bucket.GetName();
    public long Size() => bucket.Size();
    public bool IsReadOnly() => bucket.IsReadOnly();
    public void SetReadOnly() => bucket.SetReadOnly();

    public IBucket GetUnderlying()
    {
        lock (this)
        {
            if (freed || migrated) return null;
            return bucket;
        }
    }

    public void Free()
    {
        lock (this)
        {
            if (freed || migrated) return;
            freed = true;
        }
        if (logMINOR) Logger.Minor(this, "Freeing " + this + " underlying=" + bucket, new Exception("debug"));
        factory.DelayedFree(this, createdCommitID);
    }

    public override string ToString() => base.ToString() + ":" + bucket;

    public IBucket CreateShadow() => bucket.CreateShadow();

    public void RealFree() => bucket.Free();

    public void OnResume(ClientContext context)
    {
        factory = context.persistentBucketFactory;
        bucket.OnResume(context);
    }

    internal const int MAGIC = 0x4e9c9a03;
    internal const int VERSION = 1;

    public void StoreTo(DataOutputStream dos)
    {
        dos.WriteInt(MAGIC);
        dos.WriteInt(VERSION);
        bucket.StoreTo(dos);
    }

    protected internal DelayedFreeBucket(DataInputStream dis, FilenameGenerator fg, IPersistentFileTracker persistentFileTracker, MasterSecret masterKey)
    {
        int version = dis.ReadInt();
        if (version != VERSION) throw new StorageFormatException("Bad version");
        bucket = BucketTools.RestoreFrom(dis, fg, persistentFileTracker, masterKey);
    }

    /// <summary>Migrate to a DelayedFreeRandomAccessBucket if the underlying bucket supports it (else null).</summary>
    public IRandomAccessBucket ToRandomAccessBucket()
    {
        lock (this)
        {
            if (freed) throw new IOException("Already freed");
            if (bucket is IRandomAccessBucket rab)
            {
                migrated = true;
                return new DelayedFreeRandomAccessBucket(factory, rab);
            }
            return null;
        }
    }
}

/// <summary>A DelayedFreeBucket over a RandomAccessBucket. Converted from freenet.support.io.DelayedFreeRandomAccessBucket.</summary>
public class DelayedFreeRandomAccessBucket : IRandomAccessBucket, IDelayedFree
{
    private IPersistentFileTracker factory;
    private readonly IRandomAccessBucket bucket;
    private bool freed;
    private readonly long createdCommitID;

    private static volatile bool logMINOR;

    static DelayedFreeRandomAccessBucket()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(DelayedFreeRandomAccessBucket))));
    }

    public bool ToFree() => freed;

    public DelayedFreeRandomAccessBucket(IPersistentFileTracker factory, IRandomAccessBucket bucket)
    {
        this.factory = factory;
        this.bucket = bucket ?? throw new ArgumentNullException(nameof(bucket));
        createdCommitID = factory.CommitID();
    }

    private void Check()
    {
        lock (this)
        {
            if (freed) throw new IOException("Already freed");
        }
    }

    public Stream GetOutputStream() { Check(); return bucket.GetOutputStream(); }
    public Stream GetOutputStreamUnbuffered() { Check(); return bucket.GetOutputStreamUnbuffered(); }
    public Stream GetInputStream() { Check(); return bucket.GetInputStream(); }
    public Stream GetInputStreamUnbuffered() { Check(); return bucket.GetInputStreamUnbuffered(); }
    public string GetName() => bucket.GetName();
    public long Size() => bucket.Size();
    public bool IsReadOnly() => bucket.IsReadOnly();
    public void SetReadOnly() => bucket.SetReadOnly();

    public IBucket GetUnderlying()
    {
        lock (this) return freed ? null : bucket;
    }

    public void Free()
    {
        lock (this)
        {
            if (freed) return;
            freed = true;
        }
        if (logMINOR) Logger.Minor(this, "Freeing " + this + " underlying=" + bucket, new Exception("debug"));
        factory.DelayedFree(this, createdCommitID);
    }

    public override string ToString() => base.ToString() + ":" + bucket;

    public IRandomAccessBucket CreateShadow() => bucket.CreateShadow();

    IBucket IBucket.CreateShadow() => CreateShadow();

    public void RealFree() => bucket.Free();

    public void OnResume(ClientContext context)
    {
        factory = context.persistentBucketFactory;
        bucket.OnResume(context);
    }

    internal const int MAGIC = unchecked((int)0xa28f2a2d);
    internal const int VERSION = 1;

    public void StoreTo(DataOutputStream dos)
    {
        dos.WriteInt(MAGIC);
        dos.WriteInt(VERSION);
        bucket.StoreTo(dos);
    }

    protected internal DelayedFreeRandomAccessBucket(DataInputStream dis, FilenameGenerator fg, IPersistentFileTracker persistentFileTracker, MasterSecret masterKey)
    {
        int version = dis.ReadInt();
        if (version != VERSION) throw new StorageFormatException("Bad version");
        bucket = BucketTools.RestoreFrom(dis, fg, persistentFileTracker, masterKey) as IRandomAccessBucket
                 ?? throw new StorageFormatException("Underlying bucket is not random access");
    }

    public ILockableRandomAccessBuffer ToRandomAccessBuffer()
    {
        Check();
        SetReadOnly();
        return new DelayedFreeRandomAccessBuffer(bucket.ToRandomAccessBuffer(), factory);
    }
}

/// <summary>A RandomAccessBuffer whose freeing is delayed until after the next commit. Converted from freenet.support.io.DelayedFreeRandomAccessBuffer.</summary>
public class DelayedFreeRandomAccessBuffer : ILockableRandomAccessBuffer, IDelayedFree
{
    internal readonly ILockableRandomAccessBuffer underlying;
    private bool freed;
    private IPersistentFileTracker factory;
    private readonly long createdCommitID;

    public DelayedFreeRandomAccessBuffer(ILockableRandomAccessBuffer raf, IPersistentFileTracker factory)
    {
        underlying = raf;
        createdCommitID = factory.CommitID();
        this.factory = factory;
    }

    public long Size() => underlying.Size();

    private void Check()
    {
        lock (this)
        {
            if (freed) throw new IOException("Already freed");
        }
    }

    public void Pread(long fileOffset, byte[] buf, int bufOffset, int length)
    {
        Check();
        underlying.Pread(fileOffset, buf, bufOffset, length);
    }

    public void Pwrite(long fileOffset, byte[] buf, int bufOffset, int length)
    {
        Check();
        underlying.Pwrite(fileOffset, buf, bufOffset, length);
    }

    public void Close()
    {
        lock (this)
        {
            if (freed) return;
        }
        underlying.Close();
    }

    public void Free()
    {
        lock (this)
        {
            if (freed) return;
            freed = true;
        }
        factory.DelayedFree(this, createdCommitID);
    }

    public RAFLock LockOpen()
    {
        Check();
        return underlying.LockOpen();
    }

    public void OnResume(ClientContext context)
    {
        factory = context.persistentBucketFactory;
        underlying.OnResume(context);
    }

    internal const int MAGIC = 0x3fb645de;

    public void StoreTo(DataOutputStream dos)
    {
        dos.WriteInt(MAGIC);
        underlying.StoreTo(dos);
    }

    public DelayedFreeRandomAccessBuffer(DataInputStream dis, FilenameGenerator fg, IPersistentFileTracker persistentFileTracker, MasterSecret masterSecret)
    {
        underlying = BucketTools.RestoreRAFFrom(dis, fg, persistentFileTracker, masterSecret);
        factory = persistentFileTracker;
    }

    public bool ToFree() => freed;

    public ILockableRandomAccessBuffer GetUnderlying() => freed ? null : underlying;

    public void RealFree() => underlying.Free();

    public override int GetHashCode() => underlying.GetHashCode();

    public override bool Equals(object obj) =>
        ReferenceEquals(this, obj) || (obj != null && GetType() == obj.GetType() && underlying.Equals(((DelayedFreeRandomAccessBuffer)obj).underlying));
}
