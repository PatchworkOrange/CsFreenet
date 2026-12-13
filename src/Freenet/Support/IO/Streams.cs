using Freenet.Compat;
using Freenet.Support.Api;

namespace Freenet.Support.IO;

/// <summary>Converted from freenet.support.io.InsufficientDiskSpaceException.</summary>
public class InsufficientDiskSpaceException : IOException
{
    public InsufficientDiskSpaceException() { }
}

/// <summary>Converted from freenet.support.io.FileDoesNotExistException.</summary>
public class FileDoesNotExistException : IOException
{
    internal readonly string file;

    public FileDoesNotExistException(string f) : base("File does not exist: " + f)
    {
        file = f;
    }
}

/// <summary>Converted from freenet.support.io.FileExistsException.</summary>
public class FileExistsException : IOException
{
    public readonly string file;

    public FileExistsException(string f) : base("File exists: " + f)
    {
        file = f;
    }
}

/// <summary>Thrown when stored data (e.g. a bucket's storeTo() output) cannot be parsed. Converted from freenet.support.io.StorageFormatException.</summary>
public class StorageFormatException : Exception
{
    public StorageFormatException(string message) : base(message) { }
    public StorageFormatException(string message, IOException e) : base(message, e) { }
}

/// <summary>Converted from freenet.support.io.BucketArrayWrapper.</summary>
public class BucketArrayWrapper
{
    public IBucket[] buckets;
}

/// <summary>A bucket or buffer whose freeing is delayed until the next commit. Converted from freenet.support.io.DelayedFree.</summary>
public interface IDelayedFree
{
    bool ToFree();

    void RealFree();
}

/// <summary>Marker for buckets that must never be persisted. Converted from freenet.support.io.NotPersistentBucket.</summary>
public interface INotPersistentBucket : IBucket
{
}

/// <summary>Converted from freenet.support.io.DiskSpaceChecker.</summary>
public interface IDiskSpaceChecker
{
    /// <summary>Returns true if writing toWrite more bytes to file is allowed.</summary>
    bool CheckDiskSpace(string file, int toWrite, int bufferSize);
}

/// <summary>Tracks persistent temp files. Converted from freenet.support.io.PersistentFileTracker.</summary>
public interface IPersistentFileTracker : IDiskSpaceChecker
{
    void Register(string file);

    /// <summary>The current commit ID (used to delay freeing until the next commit).</summary>
    long CommitID();

    void DelayedFree(IDelayedFree bucket, long createdCommitID);

    /// <summary>Get the persistent temp files directory.</summary>
    string GetDir();

    FilenameGenerator GetGenerator();
}

/// <summary>A stream that is always at end. Converted from freenet.support.io.NullInputStream.</summary>
public class NullInputStream : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => 0;
    public override long Position { get => 0; set { } }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => 0;
    public override int ReadByte() => -1;
    public override long Seek(long offset, SeekOrigin origin) => 0;
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>A stream that discards everything written to it. Converted from freenet.support.io.NullOutputStream.</summary>
public class NullOutputStream : Stream
{
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) { }
    public override void WriteByte(byte value) { }
}

/// <summary>An endless stream of zero bytes. Converted from freenet.support.io.ZeroInputStream.</summary>
[Obsolete]
public class ZeroInputStream : NullInputStream
{
    public override int ReadByte() => 0;

    public override int Read(byte[] buf, int offset, int length)
    {
        Array.Clear(buf, offset, length);
        return length;
    }
}

/// <summary>A TextWriter that discards everything. Converted from freenet.support.io.NullWriter.</summary>
public class NullWriter : TextWriter
{
    public override System.Text.Encoding Encoding => Java.Utf8;
    public override void Write(char value) { }
    public override void Write(char[] buffer, int index, int count) { }
}

/// <summary>An output stream whose Close() only flushes, leaving the underlying stream open. Converted from freenet.support.io.NoCloseProxyOutputStream.</summary>
public class NoCloseProxyOutputStream : FilterOutputStream
{
    public NoCloseProxyOutputStream(Stream arg0) : base(arg0) { }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Flush();
        // Do not close the underlying stream.
    }
}

/// <summary>Counts the bytes written. Converted from freenet.support.io.CountedOutputStream.</summary>
public class CountedOutputStream : FilterOutputStream
{
    private long written;

    public CountedOutputStream(Stream arg0) : base(arg0) { }

    public override void WriteByte(byte x)
    {
        base.WriteByte(x);
        written++;
    }

    public override void Write(byte[] buf, int offset, int length)
    {
        @out.Write(buf, offset, length);
        written += length;
    }

    public long Written() => written;
}

/// <summary>Counts the bytes read. Converted from freenet.support.io.CountedInputStream.</summary>
public class CountedInputStream : FilterInputStream
{
    protected long count;

    public CountedInputStream(Stream @in) : base(@in)
    {
        if (@in == null) throw new InvalidOperationException("null fed to CountedInputStream");
    }

    public long Count() => count;

    public override int ReadByte()
    {
        int ret = base.ReadByte();
        if (ret != -1) ++count;
        return ret;
    }

    public override int Read(byte[] buf, int off, int len)
    {
        int ret = @in.Read(buf, off, len);
        if (ret > 0) count += ret;
        return ret;
    }

    public override long Skip(long n)
    {
        long l = base.Skip(n);
        // base.Skip reads through Read(), which already counted the bytes.
        return l;
    }
}

/// <summary>An InputStream over a region of a RandomAccessBuffer. Converted from freenet.support.io.RAFInputStream.</summary>
public class RAFInputStream : Stream
{
    private readonly IRandomAccessBuffer underlying;
    private readonly long rafLength;
    private long rafOffset;

    public RAFInputStream(IRandomAccessBuffer data, long offset, long size)
    {
        underlying = data;
        rafOffset = offset;
        rafLength = size;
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
        var buf = new byte[1];
        int length = Read(buf, 0, 1);
        return length > 0 ? buf[0] : -1;
    }

    /// <summary>As in Java, reading at the end throws EOFException rather than returning 0.</summary>
    public override int Read(byte[] buf, int offset, int length)
    {
        if (rafOffset >= rafLength) throw new EOFException();
        length = (int)System.Math.Min(length, rafLength - rafOffset);
        underlying.Pread(rafOffset, buf, offset, length);
        rafOffset += length;
        return length;
    }
}

/// <summary>Implements Skip() by reading, so filtered streams can't skip past data they need to see. Converted from freenet.support.io.SkipShieldingInputStream.</summary>
public class SkipShieldingInputStream : FilterInputStream
{
    private const int SKIP_BUFFER_MAX_BYTES = 16 * 1024;

    public SkipShieldingInputStream(Stream @in) : base(@in) { }

    public override long Skip(long n)
    {
        long remaining = n;
        if (remaining <= 0) return 0;
        var buffer = new byte[(int)System.Math.Min(SKIP_BUFFER_MAX_BYTES, n)];
        while (remaining > 0)
        {
            int nr = Read(buffer, 0, (int)System.Math.Min(buffer.Length, remaining));
            if (nr <= 0) break;
            remaining -= nr;
        }
        return n - remaining;
    }
}

/// <summary>Creates NullBuckets. Converted from freenet.support.io.NullBucketFactory.</summary>
public class NullBucketFactory : IBucketFactory
{
    public IRandomAccessBucket MakeBucket(long size) => new NullBucket();
}

/// <summary>Creates in-memory ArrayBuckets. Converted from freenet.support.io.ArrayBucketFactory.</summary>
public class ArrayBucketFactory : IBucketFactory
{
    public IRandomAccessBucket MakeBucket(long size) => new ArrayBucket();

    public void FreeBucket(IBucket b) => b.Free();
}

/// <summary>Creates in-memory byte array buffers. Converted from freenet.support.io.ByteArrayRandomAccessBufferFactory.</summary>
public class ByteArrayRandomAccessBufferFactory : ILockableRandomAccessBufferFactory
{
    public ILockableRandomAccessBuffer MakeRAF(long size)
    {
        if (size < 0) throw new ArgumentException();
        if (size > int.MaxValue) throw new IOException("Too big");
        return new ByteArrayRandomAccessBuffer(new byte[(int)size]);
    }

    public ILockableRandomAccessBuffer MakeRAF(byte[] initialContents, int offset, int size, bool readOnly)
    {
        if (size < 0) throw new ArgumentException();
        return new ByteArrayRandomAccessBuffer(initialContents[offset..(offset + size)], 0, size, readOnly);
    }
}
