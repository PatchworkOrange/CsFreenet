using Freenet.Client.Async;
using Freenet.Compat;
using Freenet.Support.Api;

namespace Freenet.Support.IO;

/// <summary>
/// Hands out any number of read-only "reader" buckets over one underlying bucket, and frees the
/// underlying bucket when the last reader is freed. Converted from freenet.support.io.MultiReaderBucket.
/// </summary>
public class MultiReaderBucket
{
    private readonly IBucket bucket;
    private List<IBucket> readers;
    private bool closed;

    private static volatile bool logMINOR;

    static MultiReaderBucket()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(MultiReaderBucket))));
    }

    public MultiReaderBucket(IBucket underlying)
    {
        bucket = underlying;
    }

    protected MultiReaderBucket() { }

    /// <summary>Get a reader bucket, or null if the underlying bucket has already been freed.</summary>
    public IBucket GetReaderBucket()
    {
        lock (this)
        {
            if (closed) return null;
            var d = new ReaderBucket(this);
            readers ??= new List<IBucket>(1);
            readers.Add(d);
            if (logMINOR) Logger.Minor(this, "getReaderBucket() returning " + d + " for " + this + " for " + bucket);
            return d;
        }
    }

    internal sealed class ReaderBucket : IBucket
    {
        private readonly MultiReaderBucket owner;
        private bool freed;

        internal ReaderBucket(MultiReaderBucket owner)
        {
            this.owner = owner;
        }

        public void Free()
        {
            if (logMINOR) Logger.Minor(this, "ReaderBucket " + this + " for " + owner + " free()ing for " + owner.bucket);
            lock (owner)
            {
                if (freed) return;
                freed = true;
                // ListUtils.removeBySwapLast
                int idx = owner.readers.IndexOf(this);
                if (idx >= 0)
                {
                    int last = owner.readers.Count - 1;
                    owner.readers[idx] = owner.readers[last];
                    owner.readers.RemoveAt(last);
                }
                if (owner.readers.Count > 0) return;
                owner.readers = null;
                if (owner.closed) return;
                owner.closed = true;
            }
            owner.bucket.Free();
        }

        internal bool IsDead
        {
            get { lock (owner) return freed || owner.closed; }
        }

        public Stream GetInputStream()
        {
            if (IsDead) throw new IOException("Already freed");
            return new ReaderBucketInputStream(this, true);
        }

        public Stream GetInputStreamUnbuffered()
        {
            if (IsDead) throw new IOException("Already freed");
            return new ReaderBucketInputStream(this, false);
        }

        private sealed class ReaderBucketInputStream : FilterInputStream
        {
            private readonly ReaderBucket rb;

            internal ReaderBucketInputStream(ReaderBucket rb, bool buffer)
                : base(buffer ? rb.owner.bucket.GetInputStream() : rb.owner.bucket.GetInputStreamUnbuffered())
            {
                this.rb = rb;
            }

            public override int ReadByte()
            {
                if (rb.IsDead) throw new IOException("Already closed");
                return @in.ReadByte();
            }

            public override int Read(byte[] data, int offset, int length)
            {
                if (rb.IsDead) throw new IOException("Already closed");
                return @in.Read(data, offset, length);
            }
        }

        public string GetName() => owner.bucket.GetName();
        public Stream GetOutputStream() => throw new IOException("Read only");
        public Stream GetOutputStreamUnbuffered() => throw new IOException("Read only");
        public bool IsReadOnly() => true;
        public void SetReadOnly() { }
        public long Size() => owner.bucket.Size();

        ~ReaderBucket()
        {
            try { Free(); } catch (Exception) { }
        }

        public IBucket CreateShadow() => null;
        public void OnResume(ClientContext context) => throw new NotSupportedException(); // Not persistent.
        public void StoreTo(DataOutputStream dos) => throw new NotSupportedException();
    }
}

/// <summary>
/// A RandomAccessBuffer that can switch its underlying storage (e.g. from RAM to disk) while in
/// use. Converted from freenet.support.io.SwitchableProxyRandomAccessBuffer.
/// </summary>
internal abstract class SwitchableProxyRandomAccessBuffer : ILockableRandomAccessBuffer
{
    internal readonly long size;
    private ILockableRandomAccessBuffer underlying;
    private int lockOpenCount;
    private RAFLock underlyingLock;
    private bool closed;
    private readonly ReaderWriterLockSlim rwlock = new(LockRecursionPolicy.SupportsRecursion);

    protected SwitchableProxyRandomAccessBuffer(ILockableRandomAccessBuffer initialWrap, long size)
    {
        underlying = initialWrap;
        this.size = size;
        if (underlying.Size() < size) throw new IOException("Underlying must be >= size given");
    }

    public long Size() => size;

    public void Pread(long fileOffset, byte[] buf, int bufOffset, int length)
    {
        if (fileOffset < 0) throw new ArgumentException();
        if (fileOffset + length > size) throw new IOException("Tried to read past end of file");
        rwlock.EnterReadLock();
        try
        {
            if (underlying == null || closed) throw new IOException("Already closed");
            underlying.Pread(fileOffset, buf, bufOffset, length);
        }
        finally
        {
            rwlock.ExitReadLock();
        }
    }

    public void Pwrite(long fileOffset, byte[] buf, int bufOffset, int length)
    {
        if (fileOffset < 0) throw new ArgumentException();
        if (fileOffset + length > size) throw new IOException("Tried to write past end of file");
        rwlock.EnterReadLock();
        try
        {
            if (underlying == null || closed) throw new IOException("Already closed");
            underlying.Pwrite(fileOffset, buf, bufOffset, length);
        }
        finally
        {
            rwlock.ExitReadLock();
        }
    }

    public void Close()
    {
        rwlock.EnterWriteLock();
        try
        {
            if (underlying == null || closed) return;
            closed = true;
            underlying.Close();
        }
        finally
        {
            rwlock.ExitWriteLock();
        }
    }

    public virtual void Free() => InnerFree();

    /// <summary>Free the underlying buffer; returns false if it was already freed.</summary>
    protected bool InnerFree()
    {
        rwlock.EnterWriteLock();
        try
        {
            closed = true; // Effectively ...
            if (underlying == null) return false;
            underlying.Free();
            underlying = null;
        }
        finally
        {
            rwlock.ExitWriteLock();
        }
        AfterFreeUnderlying();
        return true;
    }

    public bool HasBeenFreed()
    {
        rwlock.EnterReadLock();
        try { return underlying == null; }
        finally { rwlock.ExitReadLock(); }
    }

    /// <summary>Called after freeing the underlying buffer (outside the lock), e.g. to update the RAM accounting.</summary>
    protected virtual void AfterFreeUnderlying() { }

    private sealed class ProxyLock : RAFLock
    {
        private readonly SwitchableProxyRandomAccessBuffer owner;

        internal ProxyLock(SwitchableProxyRandomAccessBuffer owner)
        {
            this.owner = owner;
        }

        protected override void InnerUnlock() => owner.ExternalUnlock();
    }

    public RAFLock LockOpen()
    {
        rwlock.EnterWriteLock();
        try
        {
            if (closed || underlying == null) throw new IOException("Already closed");
            var l = new ProxyLock(this);
            lockOpenCount++;
            if (lockOpenCount == 1) underlyingLock = underlying.LockOpen();
            return l;
        }
        finally
        {
            rwlock.ExitWriteLock();
        }
    }

    protected void ExternalUnlock()
    {
        rwlock.EnterWriteLock();
        try
        {
            lockOpenCount--;
            if (lockOpenCount == 0)
            {
                underlyingLock.Unlock();
                underlyingLock = null;
            }
        }
        finally
        {
            rwlock.ExitWriteLock();
        }
    }

    /// <summary>Copy the data to a new underlying buffer (from InnerMigrate) and switch to it.</summary>
    protected void Migrate()
    {
        rwlock.EnterWriteLock();
        try
        {
            if (closed) return;
            if (underlying == null) throw new IOException("Already freed");
            ILockableRandomAccessBuffer successor = InnerMigrate(underlying) ?? throw new NullReferenceException();
            RAFLock newLock = null;
            if (lockOpenCount > 0)
            {
                try
                {
                    newLock = successor.LockOpen();
                }
                catch (IOException)
                {
                    successor.Close();
                    successor.Free();
                    throw;
                }
            }
            if (lockOpenCount > 0) underlyingLock.Unlock();
            underlying.Close();
            underlying.Free();
            underlying = successor;
            underlyingLock = newLock;
        }
        finally
        {
            rwlock.ExitWriteLock();
        }
        AfterFreeUnderlying();
    }

    /// <summary>Create a new buffer with the same contents.</summary>
    protected abstract ILockableRandomAccessBuffer InnerMigrate(ILockableRandomAccessBuffer underlying);

    internal ILockableRandomAccessBuffer GetUnderlying()
    {
        lock (this) return underlying;
    }

    public abstract void OnResume(ClientContext context);

    public abstract void StoreTo(DataOutputStream dos);
}

/// <summary>Creates a PooledFileRandomAccessBuffer on an existing empty file. Converted from freenet.support.io.FileRandomAccessBufferFactory.</summary>
public interface IFileRandomAccessBufferFactory
{
    PooledFileRandomAccessBuffer CreateNewRAF(string file, long size, JavaRandom random);
}

/// <summary>Refuses to create buffers that would leave less than minDiskSpace free. Converted from freenet.support.io.DiskSpaceCheckingRandomAccessBufferFactory.</summary>
public partial class DiskSpaceCheckingRandomAccessBufferFactory : ILockableRandomAccessBufferFactory, IDiskSpaceChecker, IFileRandomAccessBufferFactory
{
    private readonly ILockableRandomAccessBufferFactory underlying;
    private readonly string dir;
    private long minDiskSpace;

    /// <summary>Java used one static fair lock so concurrent checks don't all see the same free space.</summary>
    private static readonly object @lock = new();

    public DiskSpaceCheckingRandomAccessBufferFactory(ILockableRandomAccessBufferFactory underlying, string dir, long minDiskSpace)
    {
        this.underlying = underlying;
        this.dir = dir;
        this.minDiskSpace = minDiskSpace;
    }

    public void SetMinDiskSpace(long min)
    {
        if (min < 0) throw new ArgumentException();
        Volatile.Write(ref minDiskSpace, min);
    }

    private long MinDiskSpace => Volatile.Read(ref minDiskSpace);

    /// <summary>File.getUsableSpace() of the directory.</summary>
    internal static long GetUsableSpace(string dir)
    {
        try
        {
            return new DriveInfo(Path.GetFullPath(dir)).AvailableFreeSpace;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    public ILockableRandomAccessBuffer MakeRAF(long size)
    {
        lock (@lock)
        {
            if (GetUsableSpace(dir) > size + MinDiskSpace) return underlying.MakeRAF(size);
            throw new InsufficientDiskSpaceException();
        }
    }

    public ILockableRandomAccessBuffer MakeRAF(byte[] initialContents, int offset, int size, bool readOnly)
    {
        lock (@lock)
        {
            if (GetUsableSpace(dir) > size + MinDiskSpace) return underlying.MakeRAF(initialContents, offset, size, readOnly);
            throw new InsufficientDiskSpaceException();
        }
    }

    public override string ToString() => base.ToString() + ":" + underlying;

    public PooledFileRandomAccessBuffer CreateNewRAF(string file, long size, JavaRandom random)
    {
        PooledFileRandomAccessBuffer ret = null;
        lock (@lock)
        {
            try
            {
                if (!File.Exists(file)) throw new IOException("File does not exist");
                if (JavaFile.Length(file) != 0) throw new IOException("File is wrong length");
                if (GetUsableSpace(dir) > size + MinDiskSpace)
                {
                    ret = new PooledFileRandomAccessBuffer(file, false, size, random, -1, true);
                    return ret;
                }
                throw new InsufficientDiskSpaceException();
            }
            finally
            {
                if (ret == null) JavaFile.Delete(file);
            }
        }
    }

    public bool CheckDiskSpace(string file, int toWrite, int bufferSize)
    {
        if (!FileUtil.IsParent(dir, file))
        {
            Logger.Error(this, "Not checking disk space because " + file + " is not child of " + dir);
            return true;
        }
        lock (@lock)
        {
            return GetUsableSpace(dir) - (toWrite + bufferSize) >= MinDiskSpace;
        }
    }
}

/// <summary>Creates PooledFileRandomAccessBuffers on new temp files. Converted from freenet.support.io.PooledFileRandomAccessBufferFactory.</summary>
public class PooledFileRandomAccessBufferFactory : ILockableRandomAccessBufferFactory
{
    private readonly FilenameGenerator fg;
    private readonly JavaRandom seedRandom;
    private volatile bool enableCrypto;

    public PooledFileRandomAccessBufferFactory(FilenameGenerator filenameGenerator, JavaRandom seedRandom)
    {
        fg = filenameGenerator;
        this.seedRandom = seedRandom;
    }

    public void EnableCrypto(bool enable) => enableCrypto = enable;

    public ILockableRandomAccessBuffer MakeRAF(long size)
    {
        long id = fg.MakeRandomFilename();
        string file = fg.GetFilename(id);
        ILockableRandomAccessBuffer ret = null;
        try
        {
            ret = new PooledFileRandomAccessBuffer(file, false, size, enableCrypto ? seedRandom : null, id, true);
            return ret;
        }
        finally
        {
            if (ret == null) JavaFile.Delete(file);
        }
    }

    public ILockableRandomAccessBuffer MakeRAF(byte[] initialContents, int offset, int size, bool readOnly)
    {
        long id = fg.MakeRandomFilename();
        string file = fg.GetFilename(id);
        ILockableRandomAccessBuffer ret = null;
        try
        {
            ret = new PooledFileRandomAccessBuffer(file, "rw", initialContents, offset, size, id, true, readOnly);
            return ret;
        }
        finally
        {
            if (ret == null) JavaFile.Delete(file);
        }
    }
}
