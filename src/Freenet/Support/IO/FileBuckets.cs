using Freenet.Client.Async;
using Freenet.Compat;
using Freenet.Support.Api;

namespace Freenet.Support.IO;

/// <summary>
/// Base class for buckets backed by a file. Writes normally go to a temp file that is renamed over
/// the target when the stream is closed. Converted from freenet.support.io.BaseFileBucket.
/// </summary>
public abstract class BaseFileBucket : IRandomAccessBucket
{
    private static volatile bool logMINOR;
    private static volatile bool logDEBUG;

    static BaseFileBucket()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() =>
        {
            logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(BaseFileBucket));
            logDEBUG = Logger.ShouldLog(LogLevel.DEBUG, typeof(BaseFileBucket));
        }));
        tempDir = Path.GetTempPath();
    }

    /// <summary>Incremented each time an output stream is opened; writes to an older stream fail.</summary>
    protected long fileRestartCounter;
    private bool freed;
    private List<IDisposable> streams;
    protected static string tempDir;

    protected BaseFileBucket(string file, bool deleteOnExit)
    {
        if (file == null) throw new ArgumentNullException(nameof(file));
        if (deleteOnExit) SetDeleteOnExit(file);
    }

    protected BaseFileBucket() { }

    /// <summary>Java's File.deleteOnExit(): delete the file when the process exits.</summary>
    protected void SetDeleteOnExit(string file) => DeleteOnExitRegistry.Register(file);

    public virtual Stream GetOutputStreamUnbuffered()
    {
        lock (this)
        {
            string file = GetFile();
            if (freed) throw new IOException("File already freed: " + this);
            if (IsReadOnly()) throw new IOException("Bucket is read-only: " + this);
            if (CreateFileOnly() && // Fail if file already exists
                fileRestartCounter == 0 && // Ignore if we're just clobbering our own file after a previous getOutputStream()
                !JavaFile.CreateNewFile(file))
                throw new FileExistsException(file);
            if (TempFileAlreadyExists() && !File.Exists(file))
                throw new FileDoesNotExistException(file);
            if (streams != null && streams.Count > 0)
                Logger.Error(this, "Streams open on " + this + " while opening an output stream!: " + string.Join(", ", streams), new Exception("debug"));
            bool rename = !TempFileAlreadyExists();
            string tempfile = rename ? GetTempfile() : file;
            long streamNumber = ++fileRestartCounter;
            var os = new FileBucketOutputStream(this, tempfile, streamNumber);
            if (logDEBUG) Logger.Debug(this, "Creating " + os, new Exception("debug"));
            AddStream(os);
            return os;
        }
    }

    public virtual Stream GetOutputStream() => new BufferedStream(GetOutputStreamUnbuffered(), 8192);

    private void AddStream(IDisposable stream)
    {
        lock (this)
        {
            streams ??= new List<IDisposable>(1);
            streams.Add(stream);
        }
    }

    private void RemoveStream(IDisposable stream)
    {
        lock (this)
        {
            if (streams == null) return;
            streams.Remove(stream);
            if (streams.Count == 0) streams = null;
        }
    }

    /// <summary>If true, the file already exists, so write to it directly rather than via a temp file and rename.</summary>
    protected abstract bool TempFileAlreadyExists();

    /// <summary>If true, fail to open an output stream if the file already exists.</summary>
    protected abstract bool CreateFileOnly();

    protected abstract bool DeleteOnExit();

    protected abstract bool DeleteOnFree();

    internal bool DeleteOnFreeForTest() => DeleteOnFree();

    /// <summary>Create a temporary file in the same directory as the target.</summary>
    protected virtual string GetTempfile()
    {
        string file = GetFile();
        string dir = Path.GetDirectoryName(Path.GetFullPath(file));
        string f = FileUtil.CreateTempFile(Path.GetFileName(file), ".freenet-tmp", dir);
        if (DeleteOnExit()) DeleteOnExitRegistry.Register(f);
        return f;
    }

    /// <summary>Writes to the temp file, checking the bucket hasn't been restarted or freed; renames on close.</summary>
    internal sealed class FileBucketOutputStream : Stream
    {
        private readonly BaseFileBucket bucket;
        private readonly long restartCount;
        private readonly string tempfile;
        private readonly FileStream fs;
        private bool closed;

        internal FileBucketOutputStream(BaseFileBucket bucket, string tempfile, long restartCount)
        {
            this.bucket = bucket;
            fs = new FileStream(tempfile, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, 1);
            if (logMINOR) Logger.Minor(typeof(FileBucketOutputStream), "Writing to " + tempfile + " for " + bucket.GetFile() + " : " + this);
            this.tempfile = tempfile;
            this.restartCount = restartCount;
        }

        private void ConfirmWriteSynchronized()
        {
            lock (bucket)
            {
                if (bucket.fileRestartCounter > restartCount) throw new InvalidOperationException("writing to file after restart");
                if (bucket.freed) throw new IOException("writing to file after it has been freed");
            }
            if (bucket.IsReadOnly()) throw new IOException("File is read-only");
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => !closed;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Flush() => fs.Flush();

        public override void Write(byte[] b, int off, int len)
        {
            lock (bucket)
            {
                ConfirmWriteSynchronized();
                fs.Write(b, off, len);
            }
        }

        public override void WriteByte(byte b)
        {
            lock (bucket)
            {
                ConfirmWriteSynchronized();
                fs.WriteByte(b);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (!disposing) { base.Dispose(disposing); return; }
            string file;
            lock (this)
            {
                if (closed) return;
                closed = true;
                file = bucket.GetFile();
            }
            bool renaming = !bucket.TempFileAlreadyExists();
            bucket.RemoveStream(this);
            if (logMINOR) Logger.Minor(this, "Closing " + bucket);
            try
            {
                fs.Dispose();
            }
            catch (IOException e)
            {
                if (logMINOR) Logger.Minor(this, "Failed closing " + bucket + " : " + e, e);
                if (renaming) JavaFile.Delete(tempfile);
                throw;
            }
            finally
            {
                base.Dispose(disposing);
            }
            if (renaming && !FileUtil.MoveTo(tempfile, file))
            {
                JavaFile.Delete(tempfile);
                if (logMINOR) Logger.Minor(this, "Deleted, cannot rename file for " + this);
                throw new IOException("Cannot rename file");
            }
        }

        public override string ToString() => base.ToString() + ":" + bucket;
    }

    /// <summary>Reads the file; deregisters itself from the bucket when closed.</summary>
    internal sealed class FileBucketInputStream : FileStream
    {
        private readonly BaseFileBucket bucket;
        private bool closed;

        internal FileBucketInputStream(BaseFileBucket bucket, string f)
            : base(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1)
        {
            this.bucket = bucket;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                lock (this)
                {
                    if (closed) return;
                    closed = true;
                }
                bucket.RemoveStream(this);
            }
            base.Dispose(disposing);
        }

        public override string ToString() => base.ToString() + ":" + bucket;
    }

    public Stream GetInputStreamUnbuffered()
    {
        lock (this)
        {
            if (freed) throw new IOException("File already freed: " + this);
            string file = GetFile();
            if (!File.Exists(file))
            {
                Logger.Normal(this, "File does not exist: " + file + " for " + this);
                return new NullInputStream();
            }
            var @is = new FileBucketInputStream(this, file);
            AddStream(@is);
            if (logDEBUG) Logger.Debug(this, "Creating " + @is, new Exception("debug"));
            return @is;
        }
    }

    public Stream GetInputStream() => new BufferedStream(GetInputStreamUnbuffered(), 8192);

    public string GetName()
    {
        lock (this) return Path.GetFileName(GetFile());
    }

    public long Size()
    {
        lock (this) return JavaFile.Length(GetFile());
    }

    protected void DeleteFile()
    {
        lock (this)
        {
            if (logMINOR) Logger.Minor(this, "Deleting " + GetFile() + " for " + this, new Exception("debug"));
            JavaFile.Delete(GetFile());
        }
    }

    public static string GetTempDir()
    {
        lock (typeof(BaseFileBucket)) return tempDir;
    }

    public static void SetTempDir(string dirName)
    {
        lock (typeof(BaseFileBucket))
        {
            if (!Directory.Exists(dirName)) throw new ArgumentException("Bad Temp Directory: " + Path.GetFullPath(dirName));
            tempDir = dirName;
        }
    }

    /// <summary>Split the file into read-only slices of at most splitSize bytes.</summary>
    public IBucket[] Split(int splitSize)
    {
        lock (this)
        {
            long length = Size();
            if (length > ((long)int.MaxValue) * splitSize) throw new ArgumentException("Way too big!: " + length + " for " + splitSize);
            int bucketCount = (int)(length / splitSize);
            if (length % splitSize > 0) bucketCount++;
            var buckets = new IBucket[bucketCount];
            string file = GetFile();
            for (int i = 0; i < buckets.Length; i++)
            {
                long startAt = 1L * i * splitSize;
                long endAt = System.Math.Min(startAt + splitSize * 1L, length);
                buckets[i] = new ReadOnlyFileSliceBucket(file, startAt, endAt - startAt);
            }
            return buckets;
        }
    }

    public void Free() => Free(false);

    public void Free(bool forceFree)
    {
        IDisposable[] toClose;
        if (logMINOR) Logger.Minor(this, "Freeing " + this, new Exception("debug"));
        lock (this)
        {
            if (freed) return;
            freed = true;
            toClose = streams?.ToArray();
            streams = null;
        }
        if (toClose != null)
        {
            Logger.Error(this, "Streams open free()ing " + this + " : " + string.Join(", ", (object[])toClose), new Exception("debug"));
            foreach (var strm in toClose)
            {
                try { strm.Dispose(); }
                catch (Exception t) { Logger.Error(this, "Caught closing stream in free(): " + t, t); }
            }
        }
        string file = GetFile();
        if ((DeleteOnFree() || forceFree) && File.Exists(file))
        {
            Logger.Debug(this, "Deleting bucket " + file, new Exception("debug"));
            DeleteFile();
            if (File.Exists(file)) Logger.Error(this, "Delete failed on bucket " + file, new Exception("debug"));
        }
    }

    public override string ToString()
    {
        lock (this)
        {
            string f = GetFile();
            return base.ToString() + ':' + (f ?? "???") + ":streams=" + (streams?.Count ?? 0);
        }
    }

    /// <summary>The file this bucket is stored in.</summary>
    public abstract string GetFile();

    public virtual void OnResume(ClientContext context) { }

    public const int MAGIC = unchecked((int)0xc4b7533d);
    internal const int VERSION = 1;

    public virtual void StoreTo(DataOutputStream dos)
    {
        dos.WriteInt(MAGIC);
        dos.WriteInt(VERSION);
        dos.WriteBoolean(freed);
    }

    protected BaseFileBucket(DataInputStream dis)
    {
        int magic = dis.ReadInt();
        if (magic != MAGIC) throw new StorageFormatException("Bad magic");
        int version = dis.ReadInt();
        if (version != VERSION) throw new StorageFormatException("Bad version");
        freed = dis.ReadBoolean();
    }

    public virtual ILockableRandomAccessBuffer ToRandomAccessBuffer()
    {
        if (freed) throw new IOException("Already freed");
        SetReadOnly();
        long size = Size();
        if (size == 0) throw new IOException("Must not be empty");
        return new PooledFileRandomAccessBuffer(GetFile(), true, size, null, GetPersistentTempID(), DeleteOnFree());
    }

    protected virtual long GetPersistentTempID() => -1;

    public abstract bool IsReadOnly();

    public abstract void SetReadOnly();

    public abstract IRandomAccessBucket CreateShadow();

    IBucket IBucket.CreateShadow() => CreateShadow();
}

/// <summary>Java's File.deleteOnExit(): files deleted when the process exits.</summary>
internal static class DeleteOnExitRegistry
{
    private static readonly HashSet<string> files = [];
    private static bool hooked;

    public static void Register(string file)
    {
        lock (files)
        {
            files.Add(Path.GetFullPath(file));
            if (hooked) return;
            hooked = true;
            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                lock (files)
                    foreach (var f in files) JavaFile.Delete(f);
            };
        }
    }
}

/// <summary>A bucket that stores data in a named file. Converted from freenet.support.io.FileBucket.</summary>
public partial class FileBucket : BaseFileBucket
{
    protected readonly string file;
    protected bool readOnly;
    protected bool deleteOnFree;
    protected readonly bool deleteOnExit;
    protected readonly bool createFileOnly;

    /// <param name="file">The file to read and write to.</param>
    /// <param name="readOnly">If true, any attempt to write to the bucket will result in an IOException.</param>
    /// <param name="createFileOnly">If true, create the file if it doesn't exist, but if it does exist, throw a FileExistsException on any write operation.</param>
    /// <param name="deleteOnExit">If true, delete the file on a clean exit of the process.</param>
    /// <param name="deleteOnFree">If true, delete the file on finalization (Free()).</param>
    public FileBucket(string file, bool readOnly, bool createFileOnly, bool deleteOnExit, bool deleteOnFree) : base(file, deleteOnExit)
    {
        if (file == null) throw new ArgumentNullException(nameof(file));
        this.readOnly = readOnly;
        this.createFileOnly = createFileOnly;
        this.file = Path.GetFullPath(file);
        this.deleteOnFree = deleteOnFree;
        this.deleteOnExit = deleteOnExit;
        fileRestartCounter = 0;
    }

    protected FileBucket() { }

    public override string GetFile()
    {
        lock (this) return file;
    }

    public override bool IsReadOnly()
    {
        lock (this) return readOnly;
    }

    public override void SetReadOnly()
    {
        lock (this) readOnly = true;
    }

    protected override bool CreateFileOnly() => createFileOnly;
    protected override bool DeleteOnExit() => deleteOnExit;
    protected override bool DeleteOnFree() => deleteOnFree;

    /// <summary>A read-only bucket on the same file that won't delete it.</summary>
    public override IRandomAccessBucket CreateShadow() => new FileBucket(file, true, false, false, false);

    protected override bool TempFileAlreadyExists() => false;

    public new const int MAGIC = unchecked((int)0x8fe6e41b);
    internal new const int VERSION = 1;

    public override void StoreTo(DataOutputStream dos)
    {
        dos.WriteInt(MAGIC);
        base.StoreTo(dos);
        dos.WriteInt(VERSION);
        dos.WriteUTF(file);
        dos.WriteBoolean(readOnly);
        dos.WriteBoolean(deleteOnFree);
        if (deleteOnExit) throw new InvalidOperationException("Must not free on exit if persistent");
        dos.WriteBoolean(createFileOnly);
    }

    protected internal FileBucket(DataInputStream dis) : base(dis)
    {
        int version = dis.ReadInt();
        if (version != VERSION) throw new StorageFormatException("Bad version");
        file = dis.ReadUTF();
        readOnly = dis.ReadBoolean();
        deleteOnFree = dis.ReadBoolean();
        deleteOnExit = false;
        createFileOnly = dis.ReadBoolean();
    }

    public override int GetHashCode()
    {
        const int prime = 31;
        int result = 1;
        result = prime * result + (createFileOnly ? 1231 : 1237);
        result = prime * result + (deleteOnExit ? 1231 : 1237);
        result = prime * result + (deleteOnFree ? 1231 : 1237);
        result = prime * result + (file == null ? 0 : file.GetHashCode());
        result = prime * result + (readOnly ? 1231 : 1237);
        return result;
    }

    public override bool Equals(object obj)
    {
        if (ReferenceEquals(this, obj)) return true;
        if (obj == null || GetType() != obj.GetType()) return false;
        var other = (FileBucket)obj;
        return createFileOnly == other.createFileOnly && deleteOnExit == other.deleteOnExit && deleteOnFree == other.deleteOnFree &&
               file == other.file && readOnly == other.readOnly;
    }
}

/// <summary>A bucket stored in a generated temp file. Converted from freenet.support.io.TempFileBucket.</summary>
public class TempFileBucket : BaseFileBucket
{
    internal long filenameID;
    protected FilenameGenerator generator;
    private bool readOnly;
    private readonly bool deleteOnFree;
    private string file;
    private bool resumed;

    private static volatile bool logDEBUG;

    static TempFileBucket()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logDEBUG = Logger.ShouldLog(LogLevel.DEBUG, typeof(TempFileBucket))));
    }

    /// <param name="id">The filename id (the file is generator.GetFilename(id)); it must already exist.</param>
    public TempFileBucket(long id, FilenameGenerator generator) : this(id, generator, true)
    {
        file = generator.GetFilename(id);
    }

    protected TempFileBucket(long id, FilenameGenerator generator, bool deleteOnFree) : base(generator.GetFilename(id), false)
    {
        filenameID = id;
        this.generator = generator;
        this.deleteOnFree = deleteOnFree;
        file = generator.GetFilename(id);
        if (logDEBUG) Logger.Debug(this, "Initializing TempFileBucket(" + GetFile());
    }

    protected TempFileBucket() { }

    protected override bool CreateFileOnly() => false;
    protected override bool DeleteOnFree() => deleteOnFree;

    public override string GetFile() => file ?? generator.GetFilename(filenameID);

    public override bool IsReadOnly() => readOnly;
    public override void SetReadOnly() => readOnly = true;
    protected override bool DeleteOnExit() => false;

    public override IRandomAccessBucket CreateShadow()
    {
        var ret = new TempFileBucket(filenameID, generator, false);
        ret.SetReadOnly();
        if (!File.Exists(GetFile())) Logger.Error(this, "File does not exist when creating shadow: " + GetFile());
        return ret;
    }

    protected virtual void InnerResume(ClientContext context)
    {
        generator = context.persistentFG;
        if (file == null)
        {
            file = generator.GetFilename(filenameID);
            CheckExists(file);
        }
        else
        {
            if (!File.Exists(file))
            {
                string f = generator.GetFilename(filenameID);
                if (File.Exists(f)) file = f;
            }
            CheckExists(file);
            file = generator.MaybeMove(file, filenameID);
        }
    }

    public sealed override void OnResume(ClientContext context)
    {
        if (!Persistent()) throw new NotSupportedException();
        lock (this)
        {
            if (resumed) return;
            resumed = true;
        }
        base.OnResume(context);
        InnerResume(context);
    }

    private static void CheckExists(string file)
    {
        try
        {
            if (!(JavaFile.CreateNewFile(file) || File.Exists(file)))
                throw new ResumeFailedException("Tempfile " + file + " does not exist and cannot be created");
        }
        catch (IOException)
        {
            throw new ResumeFailedException("Tempfile cannot be created");
        }
    }

    protected virtual bool Persistent() => false;

    protected override bool TempFileAlreadyExists() => true;

    internal new const int VERSION = 1;

    public override void StoreTo(DataOutputStream dos)
    {
        dos.WriteInt(Magic());
        base.StoreTo(dos);
        dos.WriteInt(VERSION);
        dos.WriteLong(filenameID);
        dos.WriteBoolean(readOnly);
        dos.WriteBoolean(deleteOnFree);
        dos.WriteUTF(file);
    }

    protected virtual int Magic() => throw new NotSupportedException();

    protected TempFileBucket(DataInputStream dis) : base(dis)
    {
        int version = dis.ReadInt();
        if (version != VERSION) throw new StorageFormatException("Bad version");
        filenameID = dis.ReadLong();
        if (filenameID == -1) throw new StorageFormatException("Bad filename ID");
        readOnly = dis.ReadBoolean();
        deleteOnFree = dis.ReadBoolean();
        file = dis.ReadUTF();
    }

    public override int GetHashCode()
    {
        const int prime = 31;
        int result = 1;
        result = prime * result + (deleteOnFree ? 1231 : 1237);
        result = prime * result + (int)(filenameID ^ (long)((ulong)filenameID >> 32));
        result = prime * result + (readOnly ? 1231 : 1237);
        return result;
    }

    public override bool Equals(object obj)
    {
        if (ReferenceEquals(this, obj)) return true;
        if (obj == null || GetType() != obj.GetType()) return false;
        var other = (TempFileBucket)obj;
        return deleteOnFree == other.deleteOnFree && filenameID == other.filenameID && readOnly == other.readOnly;
    }
}

/// <summary>A read-only bucket over a slice of a file. Converted from freenet.support.io.ReadOnlyFileSliceBucket.</summary>
public class ReadOnlyFileSliceBucket : IBucket
{
    private readonly string file;
    private readonly long startAt;
    private readonly long length;

    public ReadOnlyFileSliceBucket(string f, long startAt, long length)
    {
        file = f;
        this.startAt = startAt;
        this.length = length;
    }

    public Stream GetOutputStream() => throw new IOException("Bucket is read-only");
    public Stream GetOutputStreamUnbuffered() => throw new IOException("Bucket is read-only");
    public Stream GetInputStream() => new BufferedStream(GetInputStreamUnbuffered(), 8192);
    public Stream GetInputStreamUnbuffered() => new MyInputStream(this);
    public string GetName() => "ROFS:" + Path.GetFullPath(file) + ':' + startAt + ':' + length;
    public long Size() => length;
    public bool IsReadOnly() => true;
    public void SetReadOnly() { }

    private sealed class MyInputStream : Stream
    {
        private readonly ReadOnlyFileSliceBucket b;
        private readonly FileStream f;
        private long ptr; // relative to startAt

        internal MyInputStream(ReadOnlyFileSliceBucket b)
        {
            this.b = b;
            try
            {
                f = JavaFile.OpenRandomAccess(b.file, true);
            }
            catch (FileNotFoundException e)
            {
                throw new ReadOnlyFileSliceBucketException(e);
            }
            f.Seek(b.startAt, SeekOrigin.Begin);
            if (f.Length < b.startAt + b.length)
            {
                f.Dispose();
                throw new ReadOnlyFileSliceBucketException("File truncated? Length " + f.Length + " but start at " + b.startAt + " for " + b.length + " bytes");
            }
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int ReadByte()
        {
            if (ptr >= b.length) return -1;
            int x = f.ReadByte();
            if (x != -1) ptr++;
            return x;
        }

        public override int Read(byte[] buf, int offset, int len)
        {
            if (ptr >= b.length) return 0;
            len = (int)System.Math.Min(len, b.length - ptr);
            int x = f.Read(buf, offset, len);
            ptr += x;
            return x;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) f.Dispose();
            base.Dispose(disposing);
        }
    }

    public class ReadOnlyFileSliceBucketException : IOException
    {
        public ReadOnlyFileSliceBucketException(FileNotFoundException e) : base("File not found: " + e.Message, e) { }
        public ReadOnlyFileSliceBucketException(string s) : base(s) { }
    }

    public void Free() { }

    public IBucket CreateShadow() => new ReadOnlyFileSliceBucket(file, startAt, length);

    public void OnResume(ClientContext context) { }

    internal const int MAGIC = 0x99e54c4;
    internal const int VERSION = 1;

    public void StoreTo(DataOutputStream dos)
    {
        dos.WriteInt(MAGIC);
        dos.WriteInt(VERSION);
        dos.WriteUTF(file);
        dos.WriteLong(startAt);
        dos.WriteLong(length);
    }

    protected internal ReadOnlyFileSliceBucket(DataInputStream dis)
    {
        int version = dis.ReadInt();
        if (version != VERSION) throw new StorageFormatException("Bad version");
        file = dis.ReadUTF();
        startAt = dis.ReadLong();
        if (startAt < 0) throw new StorageFormatException("Bad start at");
        length = dis.ReadLong();
        if (length < 0) throw new StorageFormatException("Bad length");
        if (!File.Exists(file)) throw new StorageFormatException("File does not exist any more");
        if (JavaFile.Length(file) < startAt + length) throw new StorageFormatException("Slice does not fit in file");
    }
}
