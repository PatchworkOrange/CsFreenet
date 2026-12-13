using Freenet.Client.Async;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Support.Api;

namespace Freenet.Support.IO;

/// <summary>Checks free disk space every bufferSize bytes written. Converted from freenet.support.io.DiskSpaceCheckingOutputStream.</summary>
public class DiskSpaceCheckingOutputStream : FilterOutputStream
{
    private readonly string file;
    private readonly IDiskSpaceChecker checker;
    private readonly int bufferSize;
    private long written;
    private long lastChecked;

    public DiskSpaceCheckingOutputStream(Stream @out, IDiskSpaceChecker checker, string file, int bufferSize) : base(@out)
    {
        this.checker = checker;
        this.file = file;
        this.bufferSize = bufferSize;
    }

    public override void WriteByte(byte i) => Write([i], 0, 1);

    public override void Write(byte[] buf, int offset, int length)
    {
        lock (this)
        {
            if (written + length - lastChecked >= bufferSize)
            {
                if (!checker.CheckDiskSpace(file, length, bufferSize)) throw new InsufficientDiskSpaceException();
                lastChecked = written;
            }
            @out.Write(buf, offset, length);
            written += length;
        }
    }
}

/// <summary>A temp file bucket that survives restarts. Converted from freenet.support.io.PersistentTempFileBucket.</summary>
public class PersistentTempFileBucket : TempFileBucket
{
    internal IPersistentFileTracker tracker;

    private static volatile bool logMINOR;

    static PersistentTempFileBucket()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(PersistentTempFileBucket))));
    }

    public PersistentTempFileBucket(long id, FilenameGenerator generator, IPersistentFileTracker tracker) : this(id, generator, tracker, true) { }

    protected PersistentTempFileBucket(long id, FilenameGenerator generator, IPersistentFileTracker tracker, bool deleteOnFree)
        : base(id, generator, deleteOnFree)
    {
        this.tracker = tracker;
    }

    protected PersistentTempFileBucket() { }

    protected override bool DeleteOnExit() => false;

    internal const int BUFFER_SIZE = 4096;

    public override Stream GetOutputStreamUnbuffered()
    {
        Stream os = base.GetOutputStreamUnbuffered();
        return new DiskSpaceCheckingOutputStream(os, tracker, GetFile(), BUFFER_SIZE);
    }

    public override Stream GetOutputStream() => new BufferedStream(GetOutputStreamUnbuffered(), BUFFER_SIZE);

    public override IRandomAccessBucket CreateShadow()
    {
        var ret = new PersistentTempFileBucket(filenameID, generator, tracker, false);
        ret.SetReadOnly();
        if (!File.Exists(GetFile())) Logger.Error(this, "File does not exist when creating shadow: " + GetFile());
        return ret;
    }

    protected override void InnerResume(ClientContext context)
    {
        base.InnerResume(context);
        if (logMINOR) Logger.Minor(this, "Resuming " + this, new Exception("debug"));
        tracker = context.persistentFileTracker;
        tracker.Register(GetFile());
    }

    protected override bool Persistent() => true;

    public new const int MAGIC = 0x2ffdd4cf;

    protected override int Magic() => MAGIC;

    protected internal PersistentTempFileBucket(DataInputStream dis) : base(dis) { }

    protected override long GetPersistentTempID() => filenameID;
}

/// <summary>A proxy bucket whose Free() does nothing. Converted from freenet.support.io.NoFreeBucket.</summary>
public class NoFreeBucket : IBucket
{
    internal readonly IBucket proxy;

    public NoFreeBucket(IBucket orig)
    {
        proxy = orig;
    }

    protected NoFreeBucket() { }

    public Stream GetOutputStream() => proxy.GetOutputStream();
    public Stream GetOutputStreamUnbuffered() => proxy.GetOutputStreamUnbuffered();
    public Stream GetInputStream() => proxy.GetInputStream();
    public Stream GetInputStreamUnbuffered() => proxy.GetInputStreamUnbuffered();
    public string GetName() => proxy.GetName();
    public long Size() => proxy.Size();
    public bool IsReadOnly() => proxy.IsReadOnly();
    public void SetReadOnly() => proxy.SetReadOnly();
    public void Free() { }
    public IBucket CreateShadow() => proxy.CreateShadow();
    public void OnResume(ClientContext context) => proxy.OnResume(context);

    internal const int MAGIC = unchecked((int)0xa88da5c2);

    public void StoreTo(DataOutputStream dos)
    {
        dos.WriteInt(MAGIC);
        proxy.StoreTo(dos);
    }

    protected internal NoFreeBucket(DataInputStream dis, FilenameGenerator fg, IPersistentFileTracker persistentFileTracker, MasterSecret masterKey)
    {
        proxy = BucketTools.RestoreFrom(dis, fg, persistentFileTracker, masterKey);
    }
}

/// <summary>A read-only bucket view of a RandomAccessBuffer. Converted from freenet.support.io.RAFBucket.</summary>
public class RAFBucket : IRandomAccessBucket
{
    private readonly ILockableRandomAccessBuffer underlying;
    internal readonly long size;

    public RAFBucket(ILockableRandomAccessBuffer underlying)
    {
        this.underlying = underlying;
        size = underlying.Size();
    }

    public Stream GetOutputStream() => throw new IOException("Not supported");
    public Stream GetOutputStreamUnbuffered() => throw new IOException("Not supported");
    public Stream GetInputStream() => new BufferedStream(GetInputStreamUnbuffered(), 8192);
    public Stream GetInputStreamUnbuffered() => new RAFInputStream(underlying, 0, underlying.Size());
    public string GetName() => null;
    public long Size() => size;
    public bool IsReadOnly() => true;
    public void SetReadOnly() { }
    public void Free() => underlying.Free();
    public IRandomAccessBucket CreateShadow() => null;
    IBucket IBucket.CreateShadow() => CreateShadow();
    public void OnResume(ClientContext context) => underlying.OnResume(context);

    internal const int MAGIC = unchecked((int)0x892a708a);

    public void StoreTo(DataOutputStream dos)
    {
        dos.WriteInt(MAGIC);
        underlying.StoreTo(dos);
    }

    internal RAFBucket(DataInputStream dis, FilenameGenerator fg, IPersistentFileTracker persistentFileTracker, MasterSecret masterKey)
    {
        underlying = BucketTools.RestoreRAFFrom(dis, fg, persistentFileTracker, masterKey);
        size = underlying.Size();
    }

    public ILockableRandomAccessBuffer ToRandomAccessBuffer() => underlying;
}

/// <summary>A read-only view of a RandomAccessBuffer. Converted from freenet.support.io.ReadOnlyRandomAccessBuffer.</summary>
public class ReadOnlyRandomAccessBuffer : ILockableRandomAccessBuffer
{
    private readonly ILockableRandomAccessBuffer underlying;

    public ReadOnlyRandomAccessBuffer(ILockableRandomAccessBuffer underlying)
    {
        this.underlying = underlying;
    }

    public ReadOnlyRandomAccessBuffer(DataInputStream dis, FilenameGenerator fg, IPersistentFileTracker persistentFileTracker, MasterSecret masterSecret)
    {
        underlying = BucketTools.RestoreRAFFrom(dis, fg, persistentFileTracker, masterSecret);
    }

    public long Size() => underlying.Size();
    public void Pread(long fileOffset, byte[] buf, int bufOffset, int length) => underlying.Pread(fileOffset, buf, bufOffset, length);
    public void Pwrite(long fileOffset, byte[] buf, int bufOffset, int length) => throw new IOException("Read only");
    public void Close() => underlying.Close();
    public void Free() => underlying.Free();
    public RAFLock LockOpen() => underlying.LockOpen();
    public void OnResume(ClientContext context) => underlying.OnResume(context);

    internal const int MAGIC = 0x648d24da;

    public void StoreTo(DataOutputStream dos)
    {
        dos.WriteInt(MAGIC);
        underlying.StoreTo(dos);
    }

    public override int GetHashCode() => underlying.GetHashCode();

    public override bool Equals(object obj) =>
        ReferenceEquals(this, obj) || (obj != null && GetType() == obj.GetType() && underlying.Equals(((ReadOnlyRandomAccessBuffer)obj).underlying));
}

/// <summary>Restricts a larger RandomAccessBuffer to its first realSize bytes. Converted from freenet.support.io.PaddedRandomAccessBuffer.</summary>
public class PaddedRandomAccessBuffer : ILockableRandomAccessBuffer
{
    internal readonly ILockableRandomAccessBuffer raf;
    internal readonly long realSize;

    public PaddedRandomAccessBuffer(ILockableRandomAccessBuffer raf, long realSize)
    {
        this.raf = raf;
        this.realSize = realSize;
    }

    public long Size() => realSize;

    public void Pread(long fileOffset, byte[] buf, int bufOffset, int length)
    {
        if (fileOffset + length > realSize) throw new IOException("Length limit exceeded");
        raf.Pread(fileOffset, buf, bufOffset, length);
    }

    public void Pwrite(long fileOffset, byte[] buf, int bufOffset, int length)
    {
        if (fileOffset + length > realSize) throw new IOException("Length limit exceeded");
        raf.Pwrite(fileOffset, buf, bufOffset, length);
    }

    public void Close() => raf.Close();
    public void Free() => raf.Free();
    public RAFLock LockOpen() => raf.LockOpen();
    public void OnResume(ClientContext context) => raf.OnResume(context);

    internal const int MAGIC = 0x1eaaf330;

    public void StoreTo(DataOutputStream dos)
    {
        dos.WriteInt(MAGIC);
        dos.WriteLong(realSize);
        raf.StoreTo(dos);
    }

    public PaddedRandomAccessBuffer(DataInputStream dis, FilenameGenerator fg, IPersistentFileTracker persistentFileTracker, MasterSecret masterSecret)
    {
        realSize = dis.ReadLong();
        if (realSize < 0) throw new StorageFormatException("Negative length");
        raf = BucketTools.RestoreRAFFrom(dis, fg, persistentFileTracker, masterSecret);
        if (realSize > raf.Size()) throw new ResumeFailedException("Padded file is smaller than expected length");
    }

    public override int GetHashCode()
    {
        const int prime = 31;
        int result = 1;
        result = prime * result + raf.GetHashCode();
        result = prime * result + (int)(realSize ^ (long)((ulong)realSize >> 32));
        return result;
    }

    public override bool Equals(object obj)
    {
        if (ReferenceEquals(this, obj)) return true;
        if (obj == null || GetType() != obj.GetType()) return false;
        var other = (PaddedRandomAccessBuffer)obj;
        return raf.Equals(other.raf) && realSize == other.realSize;
    }
}

/// <summary>
/// Pads the underlying bucket with zeros to the next power of two (minimum 1KiB) on close, while
/// remembering and reporting the real size. Converted from freenet.support.io.PaddedBucket.
/// </summary>
public class PaddedBucket : IBucket
{
    private protected readonly IBucket underlying;
    private protected long size;
    private protected bool outputStreamOpen;
    private protected bool readOnly;

    public PaddedBucket(IBucket underlying) : this(underlying, 0) { }

    /// <param name="size">The real size of the data already in the underlying bucket.</param>
    public PaddedBucket(IBucket underlying, long size)
    {
        this.underlying = underlying;
        this.size = size;
    }

    protected PaddedBucket() { }

    public Stream GetOutputStream()
    {
        Stream os;
        lock (this)
        {
            if (outputStreamOpen) throw new IOException("Already have an OutputStream for " + this);
            os = underlying.GetOutputStream();
            outputStreamOpen = true;
            size = 0;
        }
        return new MyOutputStream(this, os);
    }

    public Stream GetOutputStreamUnbuffered()
    {
        Stream os;
        lock (this)
        {
            if (outputStreamOpen) throw new IOException("Already have an OutputStream for " + this);
            os = underlying.GetOutputStreamUnbuffered();
            outputStreamOpen = true;
            size = 0;
        }
        return new MyOutputStream(this, os);
    }

    private sealed class MyOutputStream : FilterOutputStream
    {
        private readonly PaddedBucket b;
        private bool closed;

        internal MyOutputStream(PaddedBucket b, Stream os) : base(os)
        {
            this.b = b;
        }

        public override void WriteByte(byte v)
        {
            @out.WriteByte(v);
            lock (b) b.size++;
        }

        public override void Write(byte[] buf, int offset, int length)
        {
            lock (b)
            {
                if (closed) throw new IOException("Already closed");
            }
            @out.Write(buf, offset, length);
            lock (b) b.size += length;
        }

        protected override void Dispose(bool disposing)
        {
            if (!disposing) return;
            try
            {
                long padding;
                lock (b)
                {
                    if (closed) return;
                    closed = true;
                    padding = PaddedLength(b.size) - b.size;
                }
                FileUtil.Fill(@out, padding);
                @out.Dispose();
            }
            finally
            {
                lock (b) b.outputStreamOpen = false;
            }
        }

        public override string ToString() => "TrivialPaddedBucketOutputStream:" + @out + "(" + b + ")";
    }

    private const long MIN_PADDED_SIZE = 1024;

    internal static long PaddedLength(long size)
    {
        if (size < MIN_PADDED_SIZE) size = MIN_PADDED_SIZE;
        if (size == MIN_PADDED_SIZE) return size;
        long min = MIN_PADDED_SIZE;
        long max = MIN_PADDED_SIZE << 1;
        while (true)
        {
            if (max < 0) throw new InvalidOperationException("Impossible size: " + size + " - min=" + min + ", max=" + max);
            if (size < min) throw new InvalidOperationException("???");
            if (size >= min && size <= max) return max;
            min = max;
            max <<= 1;
        }
    }

    public Stream GetInputStream() => new MyInputStream(this, underlying.GetInputStream());

    public Stream GetInputStreamUnbuffered() => new MyInputStream(this, underlying.GetInputStreamUnbuffered());

    /// <summary>Reads only the first 'size' bytes (not the padding).</summary>
    private sealed class MyInputStream : FilterInputStream
    {
        private readonly PaddedBucket b;
        private long counter;

        internal MyInputStream(PaddedBucket b, Stream @is) : base(@is)
        {
            this.b = b;
        }

        public override int ReadByte()
        {
            var buf = new byte[1];
            int length = Read(buf, 0, 1);
            return length > 0 ? buf[0] : -1;
        }

        public override int Read(byte[] buf, int offset, int length)
        {
            lock (b)
            {
                if (length <= 0) return 0;
                if (counter >= b.size) return 0;
                if (counter + length >= b.size) length = (int)System.Math.Min(length, b.size - counter);
            }
            int ret = @in.Read(buf, offset, length);
            lock (b)
            {
                if (ret > 0) counter += ret;
            }
            return ret;
        }

        // Skipping goes through Read(), so it is limited to the real size. (Java's skip() computed the limit wrongly.)

        public override int Available()
        {
            lock (this)
            {
                long max = b.size - counter;
                int ret = base.Available();
                if (max < ret) ret = (int)max;
                return System.Math.Max(ret, 0);
            }
        }
    }

    public string GetName() => "Padded:" + underlying.GetName();

    public long Size()
    {
        lock (this) return size;
    }

    public bool IsReadOnly()
    {
        lock (this) return readOnly;
    }

    public void SetReadOnly()
    {
        lock (this) readOnly = true;
    }

    public void Free() => underlying.Free();

    public virtual IBucket CreateShadow()
    {
        IBucket shadow = underlying.CreateShadow();
        var ret = new PaddedBucket(shadow, size);
        ret.SetReadOnly();
        return ret;
    }

    public void OnResume(ClientContext context) => underlying.OnResume(context);

    internal const int MAGIC = unchecked((int)0xdaff6185);
    internal const int VERSION = 1;

    private protected virtual int Magic => MAGIC;

    public void StoreTo(DataOutputStream dos)
    {
        dos.WriteInt(Magic);
        dos.WriteInt(VERSION);
        dos.WriteLong(size);
        dos.WriteBoolean(readOnly);
        underlying.StoreTo(dos);
    }

    protected internal PaddedBucket(DataInputStream dis, FilenameGenerator fg, IPersistentFileTracker persistentFileTracker, MasterSecret masterKey)
    {
        int version = dis.ReadInt();
        if (version != VERSION) throw new StorageFormatException("Bad version");
        size = dis.ReadLong();
        readOnly = dis.ReadBoolean();
        underlying = BucketTools.RestoreFrom(dis, fg, persistentFileTracker, masterKey);
    }
}

/// <summary>A PaddedBucket over a RandomAccessBucket. Converted from freenet.support.io.PaddedRandomAccessBucket.</summary>
public class PaddedRandomAccessBucket : PaddedBucket, IRandomAccessBucket
{
    public PaddedRandomAccessBucket(IRandomAccessBucket underlying) : base(underlying, 0) { }

    public PaddedRandomAccessBucket(IRandomAccessBucket underlying, long size) : base(underlying, size) { }

    protected PaddedRandomAccessBucket() { }

    public override PaddedRandomAccessBucket CreateShadow()
    {
        IRandomAccessBucket shadow = ((IRandomAccessBucket)underlying).CreateShadow();
        var ret = new PaddedRandomAccessBucket(shadow, size);
        ret.SetReadOnly();
        return ret;
    }

    IRandomAccessBucket IRandomAccessBucket.CreateShadow() => CreateShadow();

    internal new const int MAGIC = unchecked((int)0x95c42e34);

    private protected override int Magic => MAGIC;

    protected internal PaddedRandomAccessBucket(DataInputStream dis, FilenameGenerator fg, IPersistentFileTracker persistentFileTracker, MasterSecret masterKey)
        : base(dis, fg, persistentFileTracker, masterKey)
    {
        if (underlying is not IRandomAccessBucket) throw new StorageFormatException("Underlying bucket is not random access");
    }

    public ILockableRandomAccessBuffer ToRandomAccessBuffer()
    {
        lock (this)
        {
            if (outputStreamOpen) throw new IOException("Must close first");
            readOnly = true;
        }
        underlying.SetReadOnly();
        ILockableRandomAccessBuffer u = ((IRandomAccessBucket)underlying).ToRandomAccessBuffer();
        return new PaddedRandomAccessBuffer(u, size);
    }

    public IRandomAccessBucket GetUnderlying() => (IRandomAccessBucket)underlying;
}
