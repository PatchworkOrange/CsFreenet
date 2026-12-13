using Freenet.Client.Async;
using Freenet.Compat;
using Freenet.Support.Api;

namespace Freenet.Support.IO;

/// <summary>
/// A file-backed RandomAccessBuffer that shares a limited pool of open file handles: unlocked
/// buffers may have their handle closed and reopened later. Converted from
/// freenet.support.io.PooledFileRandomAccessBuffer.
/// </summary>
public class PooledFileRandomAccessBuffer : ILockableRandomAccessBuffer
{
    private static volatile bool logMINOR;

    static PooledFileRandomAccessBuffer()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(PooledFileRandomAccessBuffer))));
    }

    /// <summary>Tracks open handles; buffers that are open but not locked are "closable" (LRU order).</summary>
    internal sealed class FDTracker
    {
        internal int maxOpenFDs;
        internal int totalOpenFDs;
        internal readonly LinkedHashSet<PooledFileRandomAccessBuffer> closables = new();

        internal FDTracker(int maxOpenFDs)
        {
            this.maxOpenFDs = maxOpenFDs;
        }

        internal void SetMaxFDs(int max)
        {
            lock (this)
            {
                if (max <= 0) throw new ArgumentException();
                maxOpenFDs = max;
            }
        }

        internal int GetOpenFDs()
        {
            lock (this) return totalOpenFDs;
        }

        internal int GetClosableFDs()
        {
            lock (this) return closables.Count;
        }
    }

    /// <summary>Minimal insertion-ordered set (Java's LinkedHashSet).</summary>
    internal sealed class LinkedHashSet<T> where T : class
    {
        private readonly LinkedList<T> list = new();
        private readonly Dictionary<T, LinkedListNode<T>> map = new(ReferenceEqualityComparer.Instance);

        public int Count => map.Count;

        public bool Add(T item)
        {
            if (map.ContainsKey(item)) return false;
            map[item] = list.AddLast(item);
            return true;
        }

        public bool Remove(T item)
        {
            if (!map.Remove(item, out var node)) return false;
            list.Remove(node);
            return true;
        }

        public T PollFirst()
        {
            var first = list.First;
            if (first == null) return null;
            list.RemoveFirst();
            map.Remove(first.Value);
            return first.Value;
        }
    }

    private static readonly FDTracker DEFAULT_FDTRACKER = new(100);

    private readonly FDTracker fds;

    /// <summary>The file.</summary>
    public readonly string file;
    private readonly bool readOnly;
    /// <summary>&gt;0 means locked; we will wait until we get the lock if necessary.</summary>
    private int lockLevel;
    /// <summary>The handle, or null if currently closed.</summary>
    private FileStream raf;
    private readonly long length;
    private bool closed;
    /// <summary>-1 = not persistent-temp. Otherwise the ID. We need the ID so we can move files if the prefix changes.</summary>
    private readonly long persistentTempID;
    private bool secureDelete;
    private readonly bool deleteOnFree;

    /// <param name="file">File to open (created if missing unless readOnly).</param>
    /// <param name="forceLength">If &gt;= 0, set the length of the file to this (extending with zeros).</param>
    /// <param name="seedRandom">Unused (kept for API compatibility).</param>
    public PooledFileRandomAccessBuffer(string file, bool readOnly, long forceLength, JavaRandom seedRandom, long persistentTempID, bool deleteOnFree)
        : this(file, readOnly, forceLength, seedRandom, persistentTempID, deleteOnFree, DEFAULT_FDTRACKER) { }

    internal PooledFileRandomAccessBuffer(string file, bool readOnly, long forceLength, JavaRandom seedRandom, long persistentTempID, bool deleteOnFree, FDTracker fds)
    {
        this.file = file;
        this.readOnly = readOnly;
        this.persistentTempID = persistentTempID;
        this.deleteOnFree = deleteOnFree;
        this.fds = fds;
        lockLevel = 0;
        RAFLock @lock = LockOpen();
        try
        {
            long currentLength = raf.Length;
            if (forceLength >= 0 && forceLength != currentLength)
            {
                if (readOnly) throw new IOException("Read only but wrong length");
                // Java called fallocate() first; SetLength allocates (sparse or not, depending on the platform).
                raf.SetLength(forceLength);
                currentLength = forceLength;
            }
            length = currentLength;
            @lock.Unlock();
        }
        catch (IOException)
        {
            lock (fds)
            {
                raf.Dispose();
                raf = null;
                fds.totalOpenFDs--;
                lockLevel = 0;
            }
            throw;
        }
    }

    /// <summary>Create a file with the given initial contents.</summary>
    public PooledFileRandomAccessBuffer(string file, string mode, byte[] initialContents, int offset, int size, long persistentTempID, bool deleteOnFree, bool readOnly)
    {
        this.file = file;
        this.readOnly = readOnly;
        length = size;
        this.persistentTempID = persistentTempID;
        this.deleteOnFree = deleteOnFree;
        fds = DEFAULT_FDTRACKER;
        lockLevel = 0;
        RAFLock @lock = LockOpen(true);
        try
        {
            raf.Write(initialContents, offset, size);
            @lock.Unlock();
        }
        catch (IOException)
        {
            lock (fds)
            {
                raf.Dispose();
                raf = null;
                fds.totalOpenFDs--;
                lockLevel = 0;
            }
            throw;
        }
    }

    protected PooledFileRandomAccessBuffer()
    {
        persistentTempID = -1;
    }

    public long Size() => length;

    public void Pread(long fileOffset, byte[] buf, int bufOffset, int length)
    {
        if (fileOffset < 0) throw new ArgumentException();
        RAFLock @lock = LockOpen();
        try
        {
            lock (this)
            {
                raf.Seek(fileOffset, SeekOrigin.Begin);
                JavaFile.ReadFully(raf, buf, bufOffset, length);
            }
        }
        finally
        {
            @lock.Unlock();
        }
    }

    public void Pwrite(long fileOffset, byte[] buf, int bufOffset, int length)
    {
        if (fileOffset < 0) throw new ArgumentException();
        if (readOnly) throw new IOException("Read only");
        RAFLock @lock = LockOpen();
        try
        {
            if (fileOffset + length > this.length) throw new IOException("Length limit exceeded");
            lock (this)
            {
                raf.Seek(fileOffset, SeekOrigin.Begin);
                raf.Write(buf, bufOffset, length);
            }
        }
        finally
        {
            @lock.Unlock();
        }
    }

    public void Close()
    {
        if (logMINOR) Logger.Minor(this, "Closing " + this, new Exception("debug"));
        lock (fds)
        {
            if (lockLevel != 0) throw new InvalidOperationException("Must unlock first!");
            closed = true;
            fds.closables.Remove(this);
            CloseRAF();
        }
    }

    public RAFLock LockOpen() => LockOpen(false);

    private sealed class PooledLock : RAFLock
    {
        private readonly PooledFileRandomAccessBuffer owner;

        internal PooledLock(PooledFileRandomAccessBuffer owner)
        {
            this.owner = owner;
        }

        protected override void InnerUnlock() => owner.Unlock();
    }

    private RAFLock LockOpen(bool forceWrite)
    {
        var @lock = new PooledLock(this);
        lock (fds)
        {
            while (true)
            {
                fds.closables.Remove(this);
                if (closed) throw new IOException("Already closed " + this);
                if (raf != null)
                {
                    lockLevel++; // Already open, may or may not be already locked.
                    return @lock;
                }
                if (fds.totalOpenFDs < fds.maxOpenFDs)
                {
                    raf = JavaFile.OpenRandomAccess(file, readOnly && !forceWrite);
                    lockLevel++;
                    fds.totalOpenFDs++;
                    return @lock;
                }
                PooledFileRandomAccessBuffer closable = fds.closables.PollFirst();
                if (closable != null)
                {
                    closable.CloseRAF();
                    continue;
                }
                Monitor.Wait(fds);
            }
        }
    }

    protected internal void CloseRAF()
    {
        lock (fds)
        {
            if (lockLevel != 0) throw new InvalidOperationException();
            if (raf == null) return;
            try
            {
                raf.Dispose();
            }
            catch (IOException e)
            {
                Logger.Error(this, "Error closing " + this + " : " + e, e);
            }
            raf = null;
            fds.totalOpenFDs--;
        }
    }

    private void Unlock()
    {
        lock (fds)
        {
            lockLevel--;
            if (lockLevel > 0) return;
            fds.closables.Add(this);
            Monitor.Pulse(fds);
        }
    }

    public void SetSecureDelete(bool secureDelete) => this.secureDelete = secureDelete;

    public void Free()
    {
        Close();
        if (!deleteOnFree) return;
        if (secureDelete)
        {
            try
            {
                FileUtil.SecureDelete(file);
            }
            catch (IOException e)
            {
                Logger.Error(this, "Unable to delete " + file + " : " + e, e);
                Console.Error.WriteLine("Unable to delete temporary file " + file);
            }
        }
        else
        {
            JavaFile.Delete(file);
        }
    }

    internal bool IsOpen()
    {
        lock (fds) return raf != null;
    }

    internal bool IsLocked()
    {
        lock (fds) return lockLevel != 0;
    }

    public void OnResume(ClientContext context)
    {
        if (!File.Exists(file)) throw new ResumeFailedException("File does not exist: " + file);
        if (length > JavaFile.Length(file)) throw new ResumeFailedException("Bad length");
        if (persistentTempID != -1) context.persistentFileTracker.Register(file);
    }

    public override string ToString() => base.ToString() + ":" + file;

    internal const int MAGIC = 0x297c550a;
    internal const int VERSION = 1;

    public void StoreTo(DataOutputStream dos)
    {
        dos.WriteInt(MAGIC);
        dos.WriteInt(VERSION);
        dos.WriteUTF(file);
        dos.WriteBoolean(readOnly);
        dos.WriteLong(length);
        dos.WriteLong(persistentTempID);
        dos.WriteBoolean(deleteOnFree);
        if (deleteOnFree) dos.WriteBoolean(secureDelete);
    }

    internal PooledFileRandomAccessBuffer(DataInputStream dis, FilenameGenerator fg, IPersistentFileTracker persistentFileTracker)
    {
        int version = dis.ReadInt();
        if (version != VERSION) throw new StorageFormatException("Bad version");
        string f = dis.ReadUTF();
        readOnly = dis.ReadBoolean();
        length = dis.ReadLong();
        persistentTempID = dis.ReadLong();
        deleteOnFree = dis.ReadBoolean();
        secureDelete = deleteOnFree && dis.ReadBoolean();
        fds = DEFAULT_FDTRACKER;
        if (length < 0) throw new StorageFormatException("Bad length");
        if (persistentTempID != -1)
        {
            // File must exist!
            if (!File.Exists(f))
            {
                // Maybe moved after the last checkpoint?
                f = fg.GetFilename(persistentTempID);
                if (File.Exists(f))
                {
                    persistentFileTracker.Register(f);
                    file = f;
                    return;
                }
            }
            file = fg.MaybeMove(f, persistentTempID);
            if (!File.Exists(f)) throw new ResumeFailedException("Persistent tempfile lost " + f);
        }
        else
        {
            file = f;
            if (!File.Exists(f)) throw new ResumeFailedException("Lost file " + f);
        }
    }

    public override int GetHashCode()
    {
        const int prime = 31;
        int result = 1;
        result = prime * result + (deleteOnFree ? 1231 : 1237);
        result = prime * result + (file == null ? 0 : file.GetHashCode());
        result = prime * result + (int)(length ^ (long)((ulong)length >> 32));
        result = prime * result + (int)(persistentTempID ^ (long)((ulong)persistentTempID >> 32));
        result = prime * result + (readOnly ? 1231 : 1237);
        result = prime * result + (secureDelete ? 1231 : 1237);
        return result;
    }

    public override bool Equals(object obj)
    {
        if (ReferenceEquals(this, obj)) return true;
        if (obj == null || GetType() != obj.GetType()) return false;
        var other = (PooledFileRandomAccessBuffer)obj;
        return deleteOnFree == other.deleteOnFree && file == other.file && length == other.length &&
               persistentTempID == other.persistentTempID && readOnly == other.readOnly && secureDelete == other.secureDelete;
    }
}

/// <summary>A RandomAccessBuffer over a file kept open. Converted from freenet.support.io.FileRandomAccessBuffer.</summary>
public partial class FileRandomAccessBuffer : ILockableRandomAccessBuffer
{
    internal FileStream raf;
    internal readonly string file;
    private bool closed;
    private readonly long length;
    private readonly bool readOnly;
    private bool secureDelete;

    public FileRandomAccessBuffer(FileStream raf, string filename, bool readOnly)
    {
        this.raf = raf;
        file = filename;
        length = raf.Length;
        this.readOnly = readOnly;
    }

    /// <summary>Open the file, setting its length.</summary>
    public FileRandomAccessBuffer(string filename, long length, bool readOnly)
    {
        raf = JavaFile.OpenRandomAccess(filename, readOnly);
        raf.SetLength(length);
        this.length = length;
        file = filename;
        this.readOnly = readOnly;
    }

    public FileRandomAccessBuffer(string filename, bool readOnly)
    {
        raf = JavaFile.OpenRandomAccess(filename, readOnly);
        length = raf.Length;
        file = filename;
        this.readOnly = readOnly;
    }

    public void Pread(long fileOffset, byte[] buf, int bufOffset, int length)
    {
        if (fileOffset < 0) throw new ArgumentException();
        if (fileOffset + length > this.length)
            throw new IOException("Length limit exceeded reading " + length + " bytes from " + fileOffset + " of " + this.length);
        lock (this)
        {
            raf.Seek(fileOffset, SeekOrigin.Begin);
            JavaFile.ReadFully(raf, buf, bufOffset, length);
        }
    }

    public void Pwrite(long fileOffset, byte[] buf, int bufOffset, int length)
    {
        if (fileOffset < 0) throw new ArgumentException();
        if (fileOffset + length > this.length)
            throw new IOException("Length limit exceeded writing " + length + " bytes from " + fileOffset + " of " + this.length);
        if (readOnly) throw new IOException("Read only");
        lock (this)
        {
            raf.Seek(fileOffset, SeekOrigin.Begin);
            raf.Write(buf, bufOffset, length);
        }
    }

    public long Size() => length;

    public void Close()
    {
        lock (this)
        {
            if (closed) return;
            closed = true;
        }
        try
        {
            raf.Dispose();
        }
        catch (IOException e)
        {
            Logger.Error(this, "Could not close " + raf + " : " + e + " for " + this, e);
        }
    }

    public RAFLock LockOpen() => new ByteArrayRandomAccessBuffer.NoopLock();

    public void Free()
    {
        Close();
        if (secureDelete)
        {
            try
            {
                FileUtil.SecureDelete(file);
            }
            catch (IOException e)
            {
                Logger.Error(this, "Unable to delete " + file + " : " + e, e);
                Console.Error.WriteLine("Unable to delete temporary file " + file);
            }
        }
        else
        {
            JavaFile.Delete(file);
        }
    }

    public void SetSecureDelete(bool secureDelete) => this.secureDelete = secureDelete;

    public void OnResume(ClientContext context)
    {
        if (!File.Exists(file)) throw new ResumeFailedException("File does not exist any more");
        if (JavaFile.Length(file) != length) throw new ResumeFailedException("File is wrong length");
        try
        {
            raf = JavaFile.OpenRandomAccess(file, readOnly);
        }
        catch (FileNotFoundException)
        {
            throw new ResumeFailedException("File does not exist any more");
        }
    }

    internal const int MAGIC = unchecked((int)0xdd0f4ab2);
    internal const int VERSION = 1;

    public void StoreTo(DataOutputStream dos)
    {
        dos.WriteInt(MAGIC);
        dos.WriteInt(VERSION);
        dos.WriteUTF(file);
        dos.WriteBoolean(readOnly);
        dos.WriteLong(length);
        dos.WriteBoolean(secureDelete);
    }

    public FileRandomAccessBuffer(DataInputStream dis)
    {
        int version = dis.ReadInt();
        if (version != VERSION) throw new StorageFormatException("Bad version");
        file = dis.ReadUTF();
        readOnly = dis.ReadBoolean();
        length = dis.ReadLong();
        secureDelete = dis.ReadBoolean();
        if (length < 0) throw new StorageFormatException("Bad length");
        if (!File.Exists(file)) throw new ResumeFailedException("File does not exist");
        if (length > JavaFile.Length(file)) throw new ResumeFailedException("Bad length");
        raf = JavaFile.OpenRandomAccess(file, readOnly);
    }

    public override int GetHashCode()
    {
        const int prime = 31;
        int result = 1;
        result = prime * result + (file == null ? 0 : file.GetHashCode());
        result = prime * result + (int)(length ^ (long)((ulong)length >> 32));
        result = prime * result + (readOnly ? 1231 : 1237);
        result = prime * result + (secureDelete ? 1231 : 1237);
        return result;
    }

    public override bool Equals(object obj)
    {
        if (ReferenceEquals(this, obj)) return true;
        if (obj == null || GetType() != obj.GetType()) return false;
        var other = (FileRandomAccessBuffer)obj;
        return file == other.file && length == other.length && readOnly == other.readOnly && secureDelete == other.secureDelete;
    }
}
