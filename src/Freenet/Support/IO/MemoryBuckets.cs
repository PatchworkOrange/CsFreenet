using Freenet.Client.Async;
using Freenet.Compat;
using Freenet.Support.Api;

namespace Freenet.Support.IO;

/// <summary>A bucket that stores data in memory. Converted from freenet.support.io.ArrayBucket.</summary>
public class ArrayBucket : IRandomAccessBucket
{
    private volatile byte[] data;
    private readonly string name;
    private volatile bool readOnly;
    private bool freed;

    public ArrayBucket() : this("ArrayBucket") { }

    /// <summary>Wraps the given array (not copied, as in Java).</summary>
    public ArrayBucket(byte[] initdata) : this("ArrayBucket")
    {
        data = initdata;
    }

    public ArrayBucket(string name)
    {
        data = [];
        this.name = name;
    }

    public Stream GetOutputStream()
    {
        if (readOnly) throw new IOException("Read only");
        if (freed) throw new IOException("Already freed");
        return new ArrayBucketOutputStream(this);
    }

    public Stream GetInputStream()
    {
        if (freed) throw new IOException("Already freed");
        return new MemoryStream(data, writable: false);
    }

    public override string ToString() => Java.Utf8.GetString(data);

    public long Size() => data.Length;

    public string GetName() => name;

    /// <summary>Collects the data and stores it in the bucket when closed.</summary>
    private sealed class ArrayBucketOutputStream : MemoryStream
    {
        private readonly ArrayBucket owner;
        private bool hasBeenClosed;

        internal ArrayBucketOutputStream(ArrayBucket owner)
        {
            this.owner = owner;
        }

        protected override void Dispose(bool disposing)
        {
            lock (this)
            {
                if (disposing && !hasBeenClosed)
                {
                    owner.data = ToArray();
                    hasBeenClosed = true;
                    if (owner.readOnly)
                    {
                        base.Dispose(disposing);
                        throw new IOException("Read only");
                    }
                }
            }
            base.Dispose(disposing);
        }
    }

    public bool IsReadOnly() => readOnly;

    public void SetReadOnly() => readOnly = true;

    public void Free()
    {
        freed = true;
        data = null;
    }

    /// <summary>A copy of the data.</summary>
    public byte[] ToByteArray()
    {
        if (freed) throw new IOException("Already freed");
        return (byte[])data.Clone();
    }

    public IRandomAccessBucket CreateShadow() => null;

    IBucket IBucket.CreateShadow() => CreateShadow();

    public void OnResume(ClientContext context) { }

    public void StoreTo(DataOutputStream dos) => throw new NotSupportedException();

    public ILockableRandomAccessBuffer ToRandomAccessBuffer()
    {
        readOnly = true;
        return new ByteArrayRandomAccessBuffer(data, 0, data.Length, true);
    }

    public Stream GetInputStreamUnbuffered() => GetInputStream();

    public Stream GetOutputStreamUnbuffered() => GetOutputStream();
}

/// <summary>A bucket that discards writes and reads as empty (but reports a fixed size). Converted from freenet.support.io.NullBucket.</summary>
public class NullBucket : IRandomAccessBucket
{
    public static readonly Stream nullOut = new NullOutputStream();
    public static readonly Stream nullIn = new NullInputStream();

    public readonly long length;

    public NullBucket() : this(0) { }

    public NullBucket(long length)
    {
        this.length = length;
    }

    public Stream GetOutputStream() => nullOut;
    public Stream GetOutputStreamUnbuffered() => nullOut;
    public Stream GetInputStream() => nullIn;
    public Stream GetInputStreamUnbuffered() => nullIn;
    public long Size() => length;
    public string GetName() => "President George W. NullBucket";
    public bool IsReadOnly() => false;
    public void SetReadOnly() { }
    public void Free() { }
    public IRandomAccessBucket CreateShadow() => new NullBucket();
    IBucket IBucket.CreateShadow() => CreateShadow();
    public void OnResume(ClientContext context) { }
    public void StoreTo(DataOutputStream dos) => throw new NotSupportedException();
    public ILockableRandomAccessBuffer ToRandomAccessBuffer() => new NullRandomAccessBuffer(length);
}

/// <summary>A RandomAccessBuffer backed by a byte array. Converted from freenet.support.io.ByteArrayRandomAccessBuffer.</summary>
public class ByteArrayRandomAccessBuffer : ILockableRandomAccessBuffer
{
    private readonly byte[] data;
    private bool readOnly;
    private bool closed;

    /// <summary>Wraps the array (not copied).</summary>
    public ByteArrayRandomAccessBuffer(byte[] padded)
    {
        data = padded;
    }

    public ByteArrayRandomAccessBuffer(int size)
    {
        data = new byte[size];
    }

    /// <summary>Copies the given range of the array.</summary>
    public ByteArrayRandomAccessBuffer(byte[] initialContents, int offset, int size, bool readOnly)
    {
        data = initialContents[offset..(offset + size)];
        this.readOnly = readOnly;
    }

    protected ByteArrayRandomAccessBuffer() { }

    public void Close() => closed = true;

    public void Pread(long fileOffset, byte[] buf, int bufOffset, int length)
    {
        lock (this)
        {
            if (closed) throw new IOException("Closed");
            if (fileOffset < 0) throw new ArgumentException("Cannot read before zero");
            if (fileOffset + length > data.Length)
                throw new IOException("Cannot read after end: trying to read from " + fileOffset + " to " + (fileOffset + length) + " on block length " + data.Length);
            Array.Copy(data, (int)fileOffset, buf, bufOffset, length);
        }
    }

    public void Pwrite(long fileOffset, byte[] buf, int bufOffset, int length)
    {
        lock (this)
        {
            if (closed) throw new IOException("Closed");
            if (fileOffset < 0) throw new ArgumentException("Cannot write before zero");
            if (fileOffset + length > data.Length)
                throw new IOException("Cannot write after end: trying to write from " + fileOffset + " to " + (fileOffset + length) + " on block length " + data.Length);
            if (readOnly) throw new IOException("Read-only");
            Array.Copy(buf, bufOffset, data, (int)fileOffset, length);
        }
    }

    public long Size() => data.Length;

    public void SetReadOnly()
    {
        lock (this) readOnly = true;
    }

    public bool IsReadOnly()
    {
        lock (this) return readOnly;
    }

    public RAFLock LockOpen() => new NoopLock();

    public void Free() { }

    internal byte[] GetBuffer() => data;

    public void OnResume(ClientContext context) { }

    public void StoreTo(DataOutputStream dos) => throw new NotSupportedException();

    internal sealed class NoopLock : RAFLock
    {
        protected override void InnerUnlock() { }
    }
}

/// <summary>A RandomAccessBuffer of zeros that ignores writes. Converted from freenet.support.io.NullRandomAccessBuffer.</summary>
public class NullRandomAccessBuffer : ILockableRandomAccessBuffer
{
    internal readonly long length;

    public NullRandomAccessBuffer(long length)
    {
        this.length = length;
    }

    public long Size() => length;

    public void Pread(long fileOffset, byte[] buf, int bufOffset, int length) => Array.Clear(buf, bufOffset, length);

    public void Pwrite(long fileOffset, byte[] buf, int bufOffset, int length) { }

    public void Close() { }

    public void Free() { }

    public RAFLock LockOpen() => new ByteArrayRandomAccessBuffer.NoopLock();

    public void OnResume(ClientContext context) => throw new NotSupportedException();

    public void StoreTo(DataOutputStream dos) => throw new NotSupportedException();

    public override int GetHashCode() => 0;

    public override bool Equals(object o) => o != null && o.GetType() == GetType();
}
