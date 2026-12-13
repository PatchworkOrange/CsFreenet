using Freenet.Client.Async;
using Freenet.Compat;
using Freenet.Support.IO;

namespace Freenet.Support.Api;

/// <summary>
/// A bucket is any arbitrary object can temporarily store data. In other words, it is the
/// equivalent of a temporary file, but it could be in RAM, on disk, encrypted, part of a file on
/// disk, etc. Converted from freenet.support.api.Bucket.
/// </summary>
public interface IBucket : IDisposable
{
    /// <summary>Returns an OutputStream that is used to put data in this Bucket, from the beginning. It is not possible to append data to a Bucket! Buffered if appropriate.</summary>
    Stream GetOutputStream();

    /// <summary>Get an OutputStream which is not buffered.</summary>
    Stream GetOutputStreamUnbuffered();

    /// <summary>Returns an InputStream that reads data from this Bucket. If there is no data in this bucket, null is returned. Buffered if appropriate.</summary>
    Stream GetInputStream();

    /// <summary>Get an InputStream which is not buffered.</summary>
    Stream GetInputStreamUnbuffered();

    /// <summary>Returns a name for the bucket, may be used to identify them in certain in certain situations.</summary>
    string GetName();

    /// <summary>Returns the amount of data currently in this bucket in bytes.</summary>
    long Size();

    /// <summary>Is the bucket read-only?</summary>
    bool IsReadOnly();

    /// <summary>Make the bucket read-only. Irreversible.</summary>
    void SetReadOnly();

    /// <summary>Free the bucket, if supported. Note that you must call free() even if you haven't used the bucket (haven't called getOutputStream()) for some kinds of Bucket's, as they may have allocated space (e.g. created a temporary file).</summary>
    void Free();

    /// <summary>Create a shallow read-only copy of this bucket, using different objects but using the same external storage. If this is not possible, return null. Note that if the underlying bucket is deleted, the copy will become invalid and probably throw an IOException on read, or possibly return too-short data etc. In some use cases e.g. on fproxy, this is acceptable.</summary>
    IBucket CreateShadow();

    /// <summary>Called after restarting. The Bucket should do any necessary housekeeping after resuming, e.g. registering itself with the appropriate persistent bucket tracker to avoid being garbage-collected. May be called twice, so the Bucket may need to track this internally.</summary>
    /// <exception cref="ResumeFailedException"/>
    void OnResume(ClientContext context);

    /// <summary>Write enough data to reconstruct the Bucket, or throw UnsupportedOperationException (NotSupportedException). Used for recovering in emergencies, should be versioned if necessary.</summary>
    void StoreTo(DataOutputStream dos);

    /// <summary>Java has no IDisposable; Dispose() calls Free() so 'using' works on buckets.</summary>
    void IDisposable.Dispose() => Free();
}

/// <summary>A Bucket which can be converted to a LockableRandomAccessBuffer without copying. Converted from freenet.support.api.RandomAccessBucket.</summary>
public interface IRandomAccessBucket : IBucket
{
    /// <summary>Convert the RandomAccessBucket to a LockableRandomAccessBuffer. Must have been already written, and must not be freed or have any other streams open. After this call, the RandomAccessBucket is effectively freed, and the LockableRandomAccessBuffer has the same data.</summary>
    ILockableRandomAccessBuffer ToRandomAccessBuffer();

    new IRandomAccessBucket CreateShadow();
}

/// <summary>Converted from freenet.support.api.BucketFactory.</summary>
public interface IBucketFactory
{
    /// <summary>Create a bucket.</summary>
    /// <param name="size">The maximum size of the data, or -1 if we don't know. Some buckets will throw IOException if you go over this length.</param>
    IRandomAccessBucket MakeBucket(long size);
}

/// <summary>A file-like buffer supporting positioned reads and writes. Converted from freenet.support.api.RandomAccessBuffer.</summary>
public interface IRandomAccessBuffer : IDisposable
{
    long Size();

    /// <summary>Read a block of data from a specific location in the file. Guaranteed to read the whole range or to throw, so no need to return a length.</summary>
    /// <exception cref="IOException">On a disk I/O error, or reading past the end.</exception>
    void Pread(long fileOffset, byte[] buf, int bufOffset, int length);

    /// <summary>Write a block of data to a specific location in the file.</summary>
    void Pwrite(long fileOffset, byte[] buf, int bufOffset, int length);

    /// <summary>Close the buffer (but not delete it).</summary>
    void Close();

    /// <summary>Free the underlying resources. May not be supported, e.g. if this is a wrapper.</summary>
    void Free();

    void IDisposable.Dispose() => Close();
}

/// <summary>A RandomAccessBuffer which can be locked open (keeping the underlying file open). Converted from freenet.support.api.LockableRandomAccessBuffer.</summary>
public interface ILockableRandomAccessBuffer : IRandomAccessBuffer
{
    /// <summary>Keep the RAF open. Does not prevent others from writing to it.</summary>
    RAFLock LockOpen();

    void OnResume(ClientContext context);

    /// <summary>Write enough data to reconstruct the buffer, or throw NotSupportedException.</summary>
    void StoreTo(DataOutputStream dos);
}

/// <summary>A lock on an open LockableRandomAccessBuffer. Converted from LockableRandomAccessBuffer.RAFLock.</summary>
public abstract class RAFLock
{
    private bool locked;

    protected RAFLock()
    {
        locked = true;
    }

    public void Unlock()
    {
        lock (this)
        {
            if (!locked) throw new InvalidOperationException("Already unlocked");
            locked = false;
        }
        InnerUnlock();
    }

    protected abstract void InnerUnlock();
}

/// <summary>Converted from freenet.support.api.LockableRandomAccessBufferFactory.</summary>
public interface ILockableRandomAccessBufferFactory
{
    ILockableRandomAccessBuffer MakeRAF(long size);

    ILockableRandomAccessBuffer MakeRAF(byte[] initialContents, int offset, int size, bool readOnly);
}
