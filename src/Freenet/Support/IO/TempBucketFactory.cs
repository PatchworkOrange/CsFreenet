using Freenet.Client.Async;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Support.Api;

namespace Freenet.Support.IO;

/// <summary>
/// Temporary Bucket and RandomAccessBuffer factory: keeps small buckets in RAM (within a total
/// limit) and migrates them to (optionally encrypted) disk files when they grow, get old, or RAM
/// runs short. Converted from freenet.support.io.TempBucketFactory.
/// </summary>
public class TempBucketFactory : IBucketFactory, ILockableRandomAccessBufferFactory
{
    public const long defaultIncrement = 4096;
    public const float DEFAULT_FACTOR = 1.25F;

    private readonly FilenameGenerator filenameGenerator;
    private readonly PooledFileRandomAccessBufferFactory underlyingDiskRAFFactory;
    private readonly DiskSpaceCheckingRandomAccessBufferFactory diskRAFFactory;
    private long minDiskSpace;
    private long bytesInUse;
    private readonly IExecutor executor;
    private volatile bool reallyEncrypt;
    private readonly MasterSecret secret;

    /// <summary>How big can the defaultSize be for us to consider using RAMBuckets?</summary>
    private long maxRAMBucketSize;

    /// <summary>How much memory do we dedicate to the RAMBucketPool? (in bytes)</summary>
    private long maxRamUsed;

    /// <summary>How old is a long-lived RAMBucket?</summary>
    private static readonly long RAMBUCKET_MAX_AGE = (long)TimeSpan.FromMinutes(5).TotalMilliseconds;

    /// <summary>How many times the maxRAMBucketSize can a RAMBucket be before it gets migrated?</summary>
    internal const int RAMBUCKET_CONVERSION_FACTOR = 4;

    private static volatile bool logMINOR;

    static TempBucketFactory()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(TempBucketFactory))));
    }

    internal interface IMigratable
    {
        long CreationTime();

        bool MigrateToDisk();
    }

    /// <summary>A bucket that starts in RAM and may move to disk. Converted from TempBucketFactory.TempBucket.</summary>
    public class TempBucket : IRandomAccessBucket, IMigratable
    {
        private readonly TempBucketFactory factory;

        /// <summary>The underlying bucket itself.</summary>
        private IRandomAccessBucket currentBucket;

        /// <summary>We have to account the size of the underlying bucket ourself in order to be able to access it fast.</summary>
        private long currentSize;

        /// <summary>Has an OutputStream been opened at some point?</summary>
        private bool hasWritten;

        /// <summary>A link to the "real" underlying outputStream, even if we migrated.</summary>
        private Stream os;

        /// <summary>All the open-streams to reset or close on migration or free().</summary>
        private readonly List<TempBucketInputStream> tbis;

        /// <summary>An identifier used to know when to deprecate the InputStreams.</summary>
        private short osIndex;

        /// <summary>A timestamp used to evaluate the age of the bucket and maybe consider it for a migration.</summary>
        public readonly long creationTime;

        private bool hasBeenFreed;

        public TempBucket(TempBucketFactory factory, long now, IRandomAccessBucket cur)
        {
            this.factory = factory;
            currentBucket = cur ?? throw new ArgumentNullException(nameof(cur));
            creationTime = now;
            osIndex = 0;
            tbis = new List<TempBucketInputStream>(1);
            weakRef = new WeakReference<IMigratable>(this);
            if (logMINOR) Logger.Minor(typeof(TempBucket), "Created " + this, new Exception("debug"));
        }

        private void CloseInputStreams(bool forFree)
        {
            lock (this)
            {
                for (int i = tbis.Count - 1; i >= 0; i--)
                {
                    TempBucketInputStream @is = tbis[i];
                    if (forFree)
                    {
                        tbis.RemoveAt(i);
                        try { @is.Close(); }
                        catch (IOException e) { Logger.Error(this, "Caught " + e + " closing " + @is); }
                    }
                    else
                    {
                        try
                        {
                            @is.MaybeResetInputStream();
                        }
                        catch (IOException)
                        {
                            tbis.Remove(@is);
                            Closer.Close(@is);
                        }
                    }
                }
            }
        }

        /// <summary>Migrate from a RAM bucket to a file bucket (copying the data). Returns false if it wasn't in RAM.</summary>
        public bool MigrateToDisk()
        {
            IBucket toMigrate;
            long size;
            lock (this)
            {
                if (!IsRAMBucket() || hasBeenFreed) return false; // Nothing to migrate! We don't want to switch back to ram, do we?
                toMigrate = currentBucket;
                IRandomAccessBucket tempFB = factory.MakeFileBucket();
                size = currentSize;
                if (os != null)
                {
                    os.Flush();
                    os.Dispose();
                    // DO NOT INCREMENT THE osIndex HERE!
                    os = tempFB.GetOutputStreamUnbuffered();
                    if (size > 0) BucketTools.CopyTo(toMigrate, os, size);
                }
                else if (size > 0)
                {
                    using Stream temp = tempFB.GetOutputStreamUnbuffered();
                    BucketTools.CopyTo(toMigrate, temp, size);
                }
                if (toMigrate.IsReadOnly()) tempFB.SetReadOnly();

                CloseInputStreams(false);

                currentBucket = tempFB;
                // We need streams to be reset to point to the new bucket
            }
            if (logMINOR) Logger.Minor(this, "We have migrated " + toMigrate.GetHashCode());
            lock (factory.ramBucketQueue) factory.ramBucketQueue.Remove(GetReference());
            // We can free it on-thread as it's a rambucket
            toMigrate.Free();
            // Might have changed already so we can't rely on currentSize!
            factory.HasFreed(size);
            return true;
        }

        public bool IsRAMBucket()
        {
            lock (this) return currentBucket is ArrayBucket;
        }

        public Stream GetOutputStream() => new BufferedStream(GetOutputStreamUnbuffered(), 8192);

        public Stream GetOutputStreamUnbuffered()
        {
            lock (this)
            {
                if (os != null) throw new IOException("Only one OutputStream per bucket on " + this + " !");
                if (hasBeenFreed) throw new IOException("Already freed");
                // Hence we don't need to reset currentSize / _hasTaken() if a bucket is reused.
                // FIXME we should migrate to the new bucket size.
                hasWritten = true;
                Stream tos = new TempBucketOutputStream(this, ++osIndex);
                if (logMINOR) Logger.Minor(this, "Got " + tos + " for " + this, new Exception());
                return tos;
            }
        }

        private sealed class TempBucketOutputStream : Stream
        {
            private readonly TempBucket b;
            private long lastCheckedSize;
            private const long CHECK_DISK_EVERY = 4096;
            private bool closed;

            internal TempBucketOutputStream(TempBucket b, short idx)
            {
                this.b = b;
                b.os ??= b.currentBucket.GetOutputStreamUnbuffered();
            }

            private void MaybeMigrateRamBucket(long futureSize)
            {
                if (closed) return;
                var f = b.factory;
                if (b.IsRAMBucket())
                {
                    bool shouldMigrate = false;
                    bool isOversized = false;
                    if (futureSize >= System.Math.Min(int.MaxValue, f.maxRAMBucketSize * RAMBUCKET_CONVERSION_FACTOR))
                    {
                        isOversized = true;
                        shouldMigrate = true;
                    }
                    else if ((futureSize - b.currentSize) + f.bytesInUse >= f.maxRamUsed)
                    {
                        shouldMigrate = true;
                    }
                    if (shouldMigrate)
                    {
                        if (logMINOR)
                        {
                            if (isOversized)
                                Logger.Minor(this, "The bucket " + b + " is over " + SizeUtil.FormatSize(f.maxRAMBucketSize * RAMBUCKET_CONVERSION_FACTOR) + ": we will force-migrate it to disk.");
                            else
                                Logger.Minor(this, "The bucketpool is full: force-migrate before we go over the limit");
                        }
                        b.MigrateToDisk();
                    }
                }
                else if (futureSize - lastCheckedSize >= CHECK_DISK_EVERY)
                {
                    // Do not use the disk space checker as it would be counted twice.
                    if (DiskSpaceCheckingRandomAccessBufferFactory.GetUsableSpace(f.filenameGenerator.GetDir()) + (futureSize - b.currentSize) < Volatile.Read(ref f.minDiskSpace))
                        throw new InsufficientDiskSpaceException();
                    lastCheckedSize = futureSize;
                }
            }

            public override void WriteByte(byte v)
            {
                lock (b)
                {
                    if (b.hasBeenFreed) throw new IOException("Already freed");
                    long futureSize = b.currentSize + 1;
                    MaybeMigrateRamBucket(futureSize);
                    b.os.WriteByte(v);
                    b.currentSize = futureSize;
                    if (b.IsRAMBucket()) b.factory.HasTaken(1); // We need to re-check because it might have changed!
                }
            }

            public override void Write(byte[] buf, int off, int len)
            {
                lock (b)
                {
                    if (b.hasBeenFreed) throw new IOException("Already freed");
                    long futureSize = b.currentSize + len;
                    MaybeMigrateRamBucket(futureSize);
                    b.os.Write(buf, off, len);
                    b.currentSize = futureSize;
                    if (b.IsRAMBucket()) b.factory.HasTaken(len); // We need to re-check because it might have changed!
                }
            }

            public override void Flush()
            {
                lock (b)
                {
                    if (b.hasBeenFreed) return;
                    MaybeMigrateRamBucket(b.currentSize);
                    if (!closed) b.os.Flush();
                }
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    lock (b)
                    {
                        if (closed) return;
                        MaybeMigrateRamBucket(b.currentSize);
                        b.os.Flush();
                        b.os.Dispose();
                        // DO NOT NULL os OUT HERE!
                        // TempBucketOutputStream is not the only place it's used: migrateToDisk opens a new one.
                        b.os = null;
                        closed = true;
                    }
                }
                base.Dispose(disposing);
            }

            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => !closed;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
        }

        public Stream GetInputStream() => new BufferedStream(GetInputStreamUnbuffered(), 8192);

        public Stream GetInputStreamUnbuffered()
        {
            lock (this)
            {
                if (!hasWritten) throw new IOException("No OutputStream has been openned! Why would you want an InputStream then?");
                if (hasBeenFreed) throw new IOException("Already freed");
                var @is = new TempBucketInputStream(this, osIndex);
                tbis.Add(@is);
                if (logMINOR) Logger.Minor(this, "Got " + @is + " for " + this, new Exception());
                return @is;
            }
        }

        private sealed class TempBucketInputStream : FilterInputStream
        {
            private readonly TempBucket b;

            /// <summary>Position in the stream (to resume after a migration).</summary>
            private long index;

            /// <summary>Will change if a new OutputStream is opened: used to detect deprecation.</summary>
            private readonly short idx;

            internal TempBucketInputStream(TempBucket b, short idx) : base(b.currentBucket.GetInputStreamUnbuffered())
            {
                this.b = b;
                this.idx = idx;
            }

            internal void MaybeResetInputStream()
            {
                if (idx != b.osIndex)
                {
                    Close();
                }
                else
                {
                    Closer.Close(@in);
                    @in = b.currentBucket.GetInputStreamUnbuffered();
                    long toSkip = index;
                    var buf = new byte[(int)System.Math.Min(toSkip, 65536)];
                    while (toSkip > 0)
                    {
                        int r = @in.Read(buf, 0, (int)System.Math.Min(buf.Length, toSkip));
                        if (r <= 0) throw new IOException("Unable to skip to " + index + " after migration");
                        toSkip -= r;
                    }
                }
            }

            public override int ReadByte()
            {
                lock (b)
                {
                    if (b.hasBeenFreed) throw new IOException("Already freed");
                    int toReturn = @in.ReadByte();
                    if (toReturn != -1) index++;
                    return toReturn;
                }
            }

            public override int Read(byte[] buf, int off, int len)
            {
                lock (b)
                {
                    if (b.hasBeenFreed) throw new IOException("Already freed");
                    int toReturn = @in.Read(buf, off, len);
                    if (toReturn > 0) index += toReturn;
                    return toReturn;
                }
            }

            public override long Skip(long n)
            {
                lock (b)
                {
                    if (b.hasBeenFreed) throw new IOException("Already freed");
                    return base.Skip(n); // Reads through Read(), which counts the bytes.
                }
            }

            public override int Available()
            {
                lock (b)
                {
                    if (b.hasBeenFreed) throw new IOException("Already freed");
                    return base.Available();
                }
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    lock (b)
                    {
                        Closer.Close(@in);
                        b.tbis.Remove(this);
                    }
                }
            }
        }

        public string GetName()
        {
            lock (this) return currentBucket.GetName();
        }

        public long Size()
        {
            lock (this) return currentSize;
        }

        public bool IsReadOnly()
        {
            lock (this) return currentBucket.IsReadOnly();
        }

        public void SetReadOnly()
        {
            lock (this) currentBucket.SetReadOnly();
        }

        public void Free()
        {
            IBucket cur;
            lock (this)
            {
                if (hasBeenFreed) return;
                hasBeenFreed = true;
                Closer.Close(os);
                CloseInputStreams(true);
                if (IsRAMBucket())
                {
                    // If it's in memory we must free before removing from the queue.
                    currentBucket.Free();
                    factory.HasFreed(currentSize);
                    lock (factory.ramBucketQueue) factory.ramBucketQueue.Remove(GetReference());
                    return;
                }
                // Better to free outside the lock if it's not in-memory.
                cur = currentBucket;
            }
            cur.Free();
        }

        internal void OnFreed()
        {
            lock (this) hasBeenFreed = true;
        }

        public IRandomAccessBucket CreateShadow() => currentBucket.CreateShadow();

        IBucket IBucket.CreateShadow() => CreateShadow();

        private readonly WeakReference<IMigratable> weakRef;

        internal WeakReference<IMigratable> GetReference() => weakRef;

        ~TempBucket()
        {
            try
            {
                if (!hasBeenFreed)
                {
                    Logger.Error(this, "TempBucket not freed, size=" + currentSize + ", isRAMBucket=" + (currentBucket is ArrayBucket) + " : " + this);
                    Free();
                }
            }
            catch (Exception) { }
        }

        public long CreationTime() => creationTime;

        public void OnResume(ClientContext context) => throw new InvalidOperationException();

        public void StoreTo(DataOutputStream dos) => throw new NotSupportedException(); // Not persistent.

        public ILockableRandomAccessBuffer ToRandomAccessBuffer()
        {
            lock (this)
            {
                if (hasBeenFreed) throw new IOException("Already freed");
                if (os != null) throw new IOException("Can't migrate with open OutputStream's");
                if (tbis.Count > 0) throw new IOException("Can't migrate with open InputStream's");
                SetReadOnly();
                var raf = new TempRandomAccessBuffer(factory, currentBucket.ToRandomAccessBuffer(), creationTime, !IsRAMBucket(), this);
                if (IsRAMBucket())
                {
                    lock (factory.ramBucketQueue)
                    {
                        factory.ramBucketQueue.Remove(GetReference());
                        factory.ramBucketQueue.AddLast(raf.GetReference());
                    }
                }
                currentBucket = new RAFBucket(raf);
                return raf;
            }
        }

        internal IBucket GetUnderlying()
        {
            lock (this) return currentBucket;
        }
    }

    // Storage accounting disabled by default.
    public TempBucketFactory(IExecutor executor, FilenameGenerator filenameGenerator, long maxBucketSizeKeptInRam, long maxRamUsed, JavaRandom weakPRNG,
                             bool reallyEncrypt, long minDiskSpace, MasterSecret masterSecret)
    {
        this.filenameGenerator = filenameGenerator;
        this.maxRamUsed = maxRamUsed;
        maxRAMBucketSize = maxBucketSizeKeptInRam;
        this.reallyEncrypt = reallyEncrypt;
        this.executor = executor;
        underlyingDiskRAFFactory = new PooledFileRandomAccessBufferFactory(filenameGenerator, weakPRNG);
        underlyingDiskRAFFactory.EnableCrypto(reallyEncrypt);
        this.minDiskSpace = minDiskSpace;
        diskRAFFactory = new DiskSpaceCheckingRandomAccessBufferFactory(underlyingDiskRAFFactory, filenameGenerator.GetDir(), minDiskSpace - maxRamUsed);
        secret = masterSecret;
    }

    public IRandomAccessBucket MakeBucket(long size) => MakeBucket(size, DEFAULT_FACTOR, defaultIncrement);

    public IRandomAccessBucket MakeBucket(long size, float factor) => MakeBucket(size, factor, defaultIncrement);

    private void HasTaken(long size)
    {
        lock (this) bytesInUse += size;
    }

    private void HasFreed(long size)
    {
        lock (this) bytesInUse -= size;
    }

    public long GetRamUsed()
    {
        lock (this) return bytesInUse;
    }

    public void SetMaxRamUsed(long size)
    {
        lock (this) maxRamUsed = size;
    }

    public long GetMaxRamUsed()
    {
        lock (this) return maxRamUsed;
    }

    public void SetMaxRAMBucketSize(long size)
    {
        lock (this)
        {
            maxRAMBucketSize = size;
            diskRAFFactory.SetMinDiskSpace(minDiskSpace - maxRamUsed);
        }
    }

    public long GetMaxRAMBucketSize()
    {
        lock (this) return maxRAMBucketSize;
    }

    public void SetEncryption(bool value)
    {
        reallyEncrypt = value;
        underlyingDiskRAFFactory.EnableCrypto(value);
    }

    public void SetMinDiskSpace(long min)
    {
        lock (this)
        {
            Volatile.Write(ref minDiskSpace, min);
            diskRAFFactory.SetMinDiskSpace(minDiskSpace - maxRamUsed);
        }
    }

    public bool IsEncrypting() => reallyEncrypt;

    internal const double MAX_USAGE_LOW = 0.8;
    internal const double MAX_USAGE_HIGH = 0.9;

    public static readonly EncryptedRandomAccessBufferType CRYPT_TYPE = EncryptedRandomAccessBufferType.ChaCha128;

    /// <summary>Create a temp bucket (in RAM if small enough and there is room).</summary>
    public TempBucket MakeBucket(long size, float factor, long increment)
    {
        bool useRAMBucket = false;
        long now = Java.CurrentTimeMillis();
        lock (this)
        {
            if (size > 0 && size <= maxRAMBucketSize && bytesInUse < maxRamUsed && bytesInUse + size <= maxRamUsed) useRAMBucket = true;
            if (bytesInUse >= maxRamUsed * MAX_USAGE_HIGH && !runningCleaner)
            {
                runningCleaner = true;
                executor.Execute(cleaner);
            }
        }
        // Do we exceed the max size?
        IRandomAccessBucket realBucket = useRAMBucket ? new ArrayBucket() : MakeFileBucket();
        var toReturn = new TempBucket(this, now, realBucket);
        if (useRAMBucket)
        {
            // No need to consider them for migration if they can't be migrated
            lock (ramBucketQueue) ramBucketQueue.AddLast(toReturn.GetReference());
        }
        else if (size != -1 && size != long.MaxValue)
        {
            // Check disk space.
            if (DiskSpaceCheckingRandomAccessBufferFactory.GetUsableSpace(filenameGenerator.GetDir()) + size < Volatile.Read(ref minDiskSpace))
                throw new InsufficientDiskSpaceException();
        }
        return toReturn;
    }

    internal bool runningCleaner;

    private IRunnable cleaner => cleanerJob ??= new Runnable(RunCleaner, "TempBucketFactory cleaner");
    private IRunnable cleanerJob;

    private void RunCleaner()
    {
        bool saidSo = false;
        try
        {
            long now = Java.CurrentTimeMillis();
            // First migrate all the old buckets.
            while (true)
            {
                try
                {
                    CleanBucketQueue(now, false);
                }
                catch (InsufficientDiskSpaceException)
                {
                    if (!saidSo)
                    {
                        Logger.Error(this, "Insufficient disk space to migrate in-RAM buckets to disk!");
                        Console.Error.WriteLine("Out of disk space!");
                        saidSo = true;
                    }
                    Thread.Sleep(1000);
                    continue;
                }
                break;
            }
            saidSo = false;
            // Then migrate the oldest buckets until we are below the low water mark.
            while (true)
            {
                lock (this)
                {
                    if (bytesInUse <= maxRamUsed * MAX_USAGE_LOW) return;
                }
                try
                {
                    if (!CleanBucketQueue(Java.CurrentTimeMillis(), true)) return;
                }
                catch (InsufficientDiskSpaceException)
                {
                    if (!saidSo)
                    {
                        Logger.Error(this, "Insufficient disk space to migrate in-RAM buckets to disk!");
                        Console.Error.WriteLine("Out of disk space!");
                        saidSo = true;
                    }
                    Thread.Sleep(1000);
                }
            }
        }
        finally
        {
            lock (this) runningCleaner = false;
        }
    }

    /// <summary>Migrate old (or with force, the oldest) RAM buckets to disk. Returns true if anything was migrated.</summary>
    private bool CleanBucketQueue(long now, bool force)
    {
        bool shouldContinue = true;
        // create a new list to avoid race-conditions
        List<IMigratable> toMigrate = null;
        if (logMINOR) Logger.Minor(this, "Starting cleanBucketQueue");
        do
        {
            lock (ramBucketQueue)
            {
                WeakReference<IMigratable> tmpBucketRef = ramBucketQueue.First?.Value;
                if (tmpBucketRef == null)
                {
                    shouldContinue = false;
                }
                else if (!tmpBucketRef.TryGetTarget(out IMigratable tmpBucket))
                {
                    ramBucketQueue.Remove(tmpBucketRef);
                    continue; // ugh. this is freed
                }
                else if (tmpBucket.CreationTime() + RAMBUCKET_MAX_AGE > now && !force)
                {
                    shouldContinue = false;
                }
                else
                {
                    if (logMINOR)
                        Logger.Minor(this, "The bucket " + tmpBucket + " is " + TimeUtil.FormatTime(now - tmpBucket.CreationTime()) + " old: we will force-migrate it to disk.");
                    ramBucketQueue.Remove(tmpBucketRef);
                    toMigrate ??= [];
                    toMigrate.Add(tmpBucket);
                    force = false;
                }
            }
        } while (shouldContinue);

        if (toMigrate == null || toMigrate.Count == 0) return false;
        if (logMINOR) Logger.Minor(this, "We are going to migrate " + toMigrate.Count + " RAMBuckets");
        foreach (IMigratable tmpBucket in toMigrate)
        {
            try
            {
                tmpBucket.MigrateToDisk();
            }
            catch (InsufficientDiskSpaceException)
            {
                throw;
            }
            catch (IOException e)
            {
                Logger.Error(tmpBucket, "An IOE occured while migrating long-lived buckets:" + e.Message, e);
            }
        }
        return true;
    }

    /// <summary>RAM buckets and buffers, oldest first (weak references so leaked buckets can be collected).</summary>
    private readonly LinkedList<WeakReference<IMigratable>> ramBucketQueue = new();

    private IRandomAccessBucket MakeFileBucket()
    {
        IRandomAccessBucket ret = new TempFileBucketDeleteOnFree(filenameGenerator.MakeRandomFilename(), filenameGenerator);
        // Do we want it to be encrypted?
        if (reallyEncrypt)
        {
            ret = new PaddedRandomAccessBucket(ret);
            ret = new EncryptedRandomAccessBucket(CRYPT_TYPE, ret, secret);
        }
        return ret;
    }

    /// <summary>new TempFileBucket(id, generator, true): the protected constructor, exposed for the factory.</summary>
    private sealed class TempFileBucketDeleteOnFree : TempFileBucket
    {
        internal TempFileBucketDeleteOnFree(long id, FilenameGenerator generator) : base(id, generator, true) { }
    }

    /// <summary>A RandomAccessBuffer that starts in RAM and can be migrated to disk. Converted from TempBucketFactory.TempRandomAccessBuffer.</summary>
    internal class TempRandomAccessBuffer : SwitchableProxyRandomAccessBuffer, IMigratable
    {
        private readonly TempBucketFactory factory;
        protected bool hasMigrated;

        /// <summary>If false, there is in-memory storage that needs to be freed.</summary>
        private bool hasFreedRAM;

        private readonly long creationTime;

        /// <summary>The TempBucket this was converted from, if any.</summary>
        private readonly TempBucket original;

        internal TempRandomAccessBuffer(TempBucketFactory factory, int size, long time) : base(new ByteArrayRandomAccessBuffer(size), size)
        {
            this.factory = factory;
            creationTime = time;
            weakRef = new WeakReference<IMigratable>(this);
        }

        internal TempRandomAccessBuffer(TempBucketFactory factory, byte[] initialContents, int offset, int size, long time, bool readOnly)
            : base(new ByteArrayRandomAccessBuffer(initialContents, offset, size, readOnly), size)
        {
            this.factory = factory;
            creationTime = time;
            weakRef = new WeakReference<IMigratable>(this);
        }

        internal TempRandomAccessBuffer(TempBucketFactory factory, ILockableRandomAccessBuffer underlying, long creationTime, bool migrated, TempBucket tempBucket)
            : base(underlying, underlying.Size())
        {
            this.factory = factory;
            this.creationTime = creationTime;
            hasMigrated = hasFreedRAM = migrated;
            original = tempBucket;
            weakRef = new WeakReference<IMigratable>(this);
        }

        protected override ILockableRandomAccessBuffer InnerMigrate(ILockableRandomAccessBuffer underlying)
        {
            var b = (ByteArrayRandomAccessBuffer)underlying;
            byte[] buf = b.GetBuffer();
            return factory.diskRAFFactory.MakeRAF(buf, 0, (int)size, b.IsReadOnly());
        }

        public override void Free()
        {
            if (!InnerFree()) return;
            if (logMINOR) Logger.Minor(this, "Freed " + this, new Exception("debug"));
            original?.OnFreed();
        }

        protected override void AfterFreeUnderlying()
        {
            // Called when the in-RAM storage has been freed.
            lock (this)
            {
                if (hasFreedRAM) return;
                hasFreedRAM = true;
            }
            factory.HasFreed(size);
            lock (factory.ramBucketQueue) factory.ramBucketQueue.Remove(GetReference());
        }

        private readonly WeakReference<IMigratable> weakRef;

        internal WeakReference<IMigratable> GetReference() => weakRef;

        public long CreationTime() => creationTime;

        public bool MigrateToDisk()
        {
            lock (this)
            {
                if (hasMigrated) return false;
                hasMigrated = true;
            }
            Migrate();
            return true;
        }

        public bool HasMigrated()
        {
            lock (this) return hasMigrated;
        }

        public override void OnResume(ClientContext context) => throw new NotSupportedException();

        public override void StoreTo(DataOutputStream dos) => throw new NotSupportedException();

        ~TempRandomAccessBuffer()
        {
            try
            {
                if (original != null) return; // TempBucket's responsibility if there was one.
                if (!HasBeenFreed())
                {
                    Logger.Error(this, "TempRandomAccessBuffer not freed, size=" + Size() + " : " + this);
                    Free();
                }
            }
            catch (Exception) { }
        }
    }

    public ILockableRandomAccessBuffer MakeRAF(long size)
    {
        if (size < 0) throw new ArgumentException();
        if (size > int.MaxValue) return diskRAFFactory.MakeRAF(size);

        long now = Java.CurrentTimeMillis();
        TempRandomAccessBuffer raf = null;
        lock (this)
        {
            if (size > 0 && size <= maxRAMBucketSize && bytesInUse < maxRamUsed && bytesInUse + size <= maxRamUsed)
            {
                raf = new TempRandomAccessBuffer(this, (int)size, now);
                bytesInUse += size;
            }
            if (bytesInUse >= maxRamUsed * MAX_USAGE_HIGH && !runningCleaner)
            {
                runningCleaner = true;
                executor.Execute(cleaner);
            }
        }

        if (raf != null)
        {
            lock (ramBucketQueue) ramBucketQueue.AddLast(raf.GetReference());
            return raf;
        }

        bool encrypt = reallyEncrypt;
        long realSize = size;
        long paddedSize = size;
        if (encrypt)
        {
            realSize += CRYPT_TYPE.headerLen;
            paddedSize = PaddedEphemerallyEncryptedBucket.PaddedLength(realSize, PaddedEphemerallyEncryptedBucket.MIN_PADDED_SIZE);
        }
        ILockableRandomAccessBuffer ret = diskRAFFactory.MakeRAF(paddedSize);
        if (encrypt)
        {
            if (realSize != paddedSize) ret = new PaddedRandomAccessBuffer(ret, realSize);
            try
            {
                ret = new EncryptedRandomAccessBuffer(CRYPT_TYPE, ret, secret, true);
            }
            catch (System.Security.Cryptography.CryptographicException e)
            {
                Logger.Error(this, "Cannot create encrypted tempfile: " + e, e);
            }
        }
        return ret;
    }

    public ILockableRandomAccessBuffer MakeRAF(byte[] initialContents, int offset, int size, bool readOnly)
    {
        if (size < 0) throw new ArgumentException();

        long now = Java.CurrentTimeMillis();
        TempRandomAccessBuffer raf = null;
        lock (this)
        {
            if (size > 0 && size <= maxRAMBucketSize && bytesInUse < maxRamUsed && bytesInUse + size <= maxRamUsed)
            {
                raf = new TempRandomAccessBuffer(this, initialContents, offset, size, now, readOnly);
                bytesInUse += size;
            }
            if (bytesInUse >= maxRamUsed * MAX_USAGE_HIGH && !runningCleaner)
            {
                runningCleaner = true;
                executor.Execute(cleaner);
            }
        }

        if (raf != null)
        {
            lock (ramBucketQueue) ramBucketQueue.AddLast(raf.GetReference());
            return raf;
        }
        if (reallyEncrypt)
        {
            // FIXME do the encryption in memory? Test it ...
            ILockableRandomAccessBuffer ret = MakeRAF(size);
            ret.Pwrite(0, initialContents, offset, size);
            if (readOnly) ret = new ReadOnlyRandomAccessBuffer(ret);
            return ret;
        }
        return diskRAFFactory.MakeRAF(initialContents, offset, size, readOnly);
    }

    public DiskSpaceCheckingRandomAccessBufferFactory GetUnderlyingRAFFactory() => diskRAFFactory;
}
