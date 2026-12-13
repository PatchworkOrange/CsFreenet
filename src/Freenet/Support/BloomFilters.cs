using System.IO.MemoryMappedFiles;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.Support.Mathematics;

namespace Freenet.Support;

/// <summary>
/// The bytes behind a bloom filter: a slice of an array (java.nio heap ByteBuffer) or a
/// memory-mapped file (MappedByteBuffer).
/// </summary>
public abstract class BloomFilterStorage : IDisposable
{
    public abstract int Capacity { get; }

    public abstract byte Get(int index);

    public abstract void Put(int index, byte b);

    public abstract void CopyTo(byte[] buf, int offset);

    public abstract void CopyFrom(BloomFilterStorage other);

    /// <summary>Flushes a mapped file to disk; nothing for memory.</summary>
    public virtual void Force() { }

    public virtual void Dispose() { }
}

internal sealed class ArrayBloomFilterStorage(byte[] array, int offset, int length) : BloomFilterStorage
{
    public ArrayBloomFilterStorage(int length) : this(new byte[length], 0, length) { }

    public override int Capacity => length;

    public override byte Get(int index)
    {
        if ((uint)index >= (uint)length) throw new IndexOutOfRangeException();
        return array[offset + index];
    }

    public override void Put(int index, byte b)
    {
        if ((uint)index >= (uint)length) throw new IndexOutOfRangeException();
        array[offset + index] = b;
    }

    public override void CopyTo(byte[] buf, int off) => Array.Copy(array, offset, buf, off, length);

    public override void CopyFrom(BloomFilterStorage other)
    {
        if (other.Capacity > length) throw new InvalidOperationException("BufferOverflowException");
        other.CopyTo(array, offset);
    }
}

internal sealed class MappedBloomFilterStorage : BloomFilterStorage
{
    private readonly MemoryMappedFile mmf;
    private readonly MemoryMappedViewAccessor view;
    private readonly int length;

    public MappedBloomFilterStorage(string path, int length)
    {
        this.length = length;
        using (var fs = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
            fs.SetLength(length);
        mmf = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, length, MemoryMappedFileAccess.ReadWrite);
        view = mmf.CreateViewAccessor(0, length, MemoryMappedFileAccess.ReadWrite);
    }

    public override int Capacity => length;

    public override byte Get(int index)
    {
        if ((uint)index >= (uint)length) throw new IndexOutOfRangeException();
        return view.ReadByte(index);
    }

    public override void Put(int index, byte b)
    {
        if ((uint)index >= (uint)length) throw new IndexOutOfRangeException();
        view.Write(index, b);
    }

    public override void CopyTo(byte[] buf, int offset) => view.ReadArray(0, buf, offset, length);

    public override void CopyFrom(BloomFilterStorage other)
    {
        if (other.Capacity > length) throw new InvalidOperationException("BufferOverflowException");
        var tmp = new byte[other.Capacity];
        other.CopyTo(tmp, 0);
        view.WriteArray(0, tmp, 0, tmp.Length);
    }

    public override void Force() => view.Flush();

    public override void Dispose()
    {
        view.Dispose();
        mmf.Dispose();
    }
}

/// <summary>
/// A bloom filter whose k bit positions come from a MersenneTwister seeded with the key, so the
/// bits match the Java node's exactly (filters are exchanged between peers).
/// </summary>
public abstract class BloomFilter
{
    protected BloomFilterStorage? filter;

    /// <summary>Number of hash functions.</summary>
    protected readonly int k;
    protected readonly int length;

    protected ReaderWriterLockSlim @lock = new(LockRecursionPolicy.SupportsRecursion);

    public void Init()
    {
        @lock = new ReaderWriterLockSlim(LockRecursionPolicy.SupportsRecursion);
    }

    public static BloomFilter CreateFilter(int length, int k, bool counting)
    {
        if (length == 0) return new NullBloomFilter(length, k);
        if (counting) return new CountingBloomFilter(length, k);
        return new BinaryBloomFilter(length, k);
    }

    public static BloomFilter CreateFilter(string file, int length, int k, bool counting)
    {
        if (length == 0) return new NullBloomFilter(length, k);
        if (counting) return new CountingBloomFilter(file, length, k);
        return new BinaryBloomFilter(file, length, k);
    }

    protected BloomFilter(int length, int k)
    {
        if (length < 0) throw new ArgumentException("Filter must have postitive or zero length");
        if (k < 0) throw new ArgumentException("Filter must have postitive or zero hashes");
        if (length % 8 != 0) length -= length % 8;
        // A zero-length filter is all false positives: no hashing.
        if (length == 0) k = 0;
        this.length = length;
        this.k = k;
    }

    public virtual void AddKey(byte[] key)
    {
        JavaRandom hashes = GetHashes(key);
        @lock.EnterWriteLock();
        try
        {
            for (int i = 0; i < k; i++) SetBit(hashes.NextInt(length));
        }
        finally
        {
            @lock.ExitWriteLock();
        }
        forkedFilter?.AddKey(key);
    }

    /// <summary>Adds to the forked filter only.</summary>
    public void AddKeyForked(byte[] key) => forkedFilter?.AddKey(key);

    public virtual bool CheckFilter(byte[] key)
    {
        JavaRandom hashes = GetHashes(key);
        @lock.EnterReadLock();
        try
        {
            for (int i = 0; i < k; i++)
                if (!GetBit(hashes.NextInt(length))) return false;
        }
        finally
        {
            @lock.ExitReadLock();
        }
        return true;
    }

    public virtual void RemoveKey(byte[] key)
    {
        JavaRandom hashes = GetHashes(key);
        @lock.EnterWriteLock();
        try
        {
            for (int i = 0; i < k; i++) UnsetBit(hashes.NextInt(length));
        }
        finally
        {
            @lock.ExitWriteLock();
        }
        forkedFilter?.RemoveKey(key);
    }

    protected internal abstract bool GetBit(int offset);

    protected internal abstract void SetBit(int offset);

    protected internal abstract void UnsetBit(int offset);

    public virtual void UnsetAll()
    {
        int x = filter!.Capacity;
        for (int i = 0; i < x; i++) filter.Put(i, 0);
    }

    protected virtual JavaRandom GetHashes(byte[] key) => MersenneTwister.CreateUnsynchronized(key);

    protected BloomFilter? forkedFilter;

    /// <summary>Creates an empty in-memory (or temp-file) copy; updates go to both until Merge().</summary>
    public abstract void Fork(int k);

    public virtual void Merge()
    {
        @lock.EnterWriteLock();
        try
        {
            if (forkedFilter == null) return;
            forkedFilter.@lock.EnterWriteLock();
            try
            {
                filter!.CopyFrom(forkedFilter.filter!);
                forkedFilter.Close();
                // As in Java, the forked filter is closed but its lock is still released below.
            }
            finally
            {
                forkedFilter.@lock.ExitWriteLock();
            }
            forkedFilter = null;
        }
        finally
        {
            @lock.ExitWriteLock();
        }
    }

    public virtual void Discard()
    {
        @lock.EnterWriteLock();
        try
        {
            if (forkedFilter == null) return;
            forkedFilter.Close();
            forkedFilter = null;
        }
        finally
        {
            @lock.ExitWriteLock();
        }
    }

    /// <summary>The optimal k for a filter of filterLength bits holding maxKey keys, in [1, 64].</summary>
    public static int OptimialK(int filterLength, long maxKey)
    {
        if (filterLength == 0) return 0;
        long kk = (long)System.Math.Floor(System.Math.Log(2) * filterLength / maxKey + 0.5); // Java Math.round
        if (kk > 64) kk = 64;
        if (kk < 1) kk = 1;
        return (int)kk;
    }

    public int GetK() => k;

    protected bool needRebuild;

    /// <summary>Whether the backing file was missing or the wrong size (then clears the flag).</summary>
    public bool NeedRebuild()
    {
        bool _needRebuild = needRebuild;
        needRebuild = false;
        return _needRebuild;
    }

    public void Force() => filter?.Force();

    public virtual void Close()
    {
        if (filter != null)
        {
            Force();
            filter.Dispose();
        }
        filter = null;
        forkedFilter = null;
    }

    ~BloomFilter()
    {
        // As Java's finalize(): flush a mapped file. Only safe for the storage itself.
        try
        {
            filter?.Force();
        }
        catch
        {
            // ignore during finalization
        }
    }

    public int GetSizeBytes() => filter!.Capacity;

    public int GetLength() => length;

    public int GetFilledCount()
    {
        int x = 0;
        for (int i = 0; i < length; i++)
            if (GetBit(i)) x++;
        return x;
    }

    public int CopyTo(byte[] buf, int offset)
    {
        @lock.EnterReadLock();
        try
        {
            int capacity = filter!.Capacity;
            filter.CopyTo(buf, offset);
            return capacity;
        }
        finally
        {
            @lock.ExitReadLock();
        }
    }

    public void WriteTo(Stream cos)
    {
        var tmp = new byte[filter!.Capacity];
        filter.CopyTo(tmp, 0);
        cos.Write(tmp, 0, tmp.Length);
    }

    /// <summary>Opens (creating or resizing) a file-backed filter; sets needRebuild if it was missing or the wrong size.</summary>
    protected BloomFilterStorage OpenFile(string file, int fileLength)
    {
        if (!File.Exists(file) || new FileInfo(file).Length != fileLength) needRebuild = true;
        return new MappedBloomFilterStorage(file, fileLength);
    }

    /// <summary>A temp file for a forked filter, deleted when the process exits.</summary>
    protected static string CreateForkTempFile()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), "bloom-" + Guid.NewGuid().ToString("N") + ".tmp");
        File.Create(tempFile).Dispose();
        DeleteOnExitRegistry.Register(tempFile);
        return tempFile;
    }
}

/// <summary>One bit per position.</summary>
public class BinaryBloomFilter : BloomFilter
{
    protected internal BinaryBloomFilter(int length, int k) : base(length, k)
    {
        filter = new ArrayBloomFilterStorage(this.length / 8);
    }

    protected internal BinaryBloomFilter(string file, int length, int k) : base(length, k)
    {
        filter = OpenFile(file, length / 8);
    }

    /// <summary>A filter over a slice of an existing buffer (shared, not copied).</summary>
    public BinaryBloomFilter(ByteBuffer slice, int length, int k) : base(length, k)
    {
        filter = new ArrayBloomFilterStorage(slice.Array(), slice.ArrayOffset(), slice.Capacity());
    }

    public override void RemoveKey(byte[] key)
    {
        // Can't remove from a binary filter.
    }

    protected internal override bool GetBit(int offset) => (filter!.Get(offset / 8) & (1 << (offset % 8))) != 0;

    protected internal override void SetBit(int offset)
    {
        byte b = filter!.Get(offset / 8);
        b |= (byte)(1 << (offset % 8));
        filter.Put(offset / 8, b);
    }

    protected internal override void UnsetBit(int offset)
    {
    }

    public override void Fork(int k)
    {
        @lock.EnterWriteLock();
        try
        {
            try
            {
                forkedFilter = new BinaryBloomFilter(CreateForkTempFile(), length, k);
            }
            catch (IOException)
            {
                forkedFilter = new BinaryBloomFilter(length, k);
            }
        }
        finally
        {
            @lock.ExitWriteLock();
        }
    }
}

/// <summary>A 2-bit saturating counter per position, so keys can be removed.</summary>
public class CountingBloomFilter : BloomFilter
{
    private bool warnOnRemoveFromEmpty;

    public void SetWarnOnRemoveFromEmpty() => warnOnRemoveFromEmpty = true;

    public CountingBloomFilter(int length, int k) : base(length, k)
    {
        filter = new ArrayBloomFilterStorage(this.length / 4);
    }

    protected internal CountingBloomFilter(string file, int length, int k) : base(length, k)
    {
        filter = OpenFile(file, length / 4);
    }

    public CountingBloomFilter(int length, int k, byte[] buffer) : base(length, k)
    {
        System.Diagnostics.Debug.Assert(buffer.Length == length / 4);
        filter = new ArrayBloomFilterStorage(buffer, 0, buffer.Length);
    }

    protected internal override bool GetBit(int offset)
    {
        int b = filter!.Get(offset / 4);
        return ((b >> (offset % 4 * 2)) & 3) != 0;
    }

    protected internal override void SetBit(int offset)
    {
        int b = filter!.Get(offset / 4);
        int shift = offset % 4 * 2;
        int v = (b >> shift) & 3;
        if (v == 3) return; // saturated
        b &= ~(3 << shift);
        b |= (v + 1) << shift;
        filter.Put(offset / 4, (byte)b);
    }

    protected internal override void UnsetBit(int offset)
    {
        int b = filter!.Get(offset / 4);
        int shift = offset % 4 * 2;
        int v = (b >> shift) & 3;
        if (v == 0 && warnOnRemoveFromEmpty)
            Logger.Error(this, "Unsetting bit but already unset - probable double remove, can cause false negatives, is very bad!", new Exception("error"));
        if (v == 0 || v == 3) return; // underflow / saturated
        b &= ~(3 << shift);
        b |= (v - 1) << shift;
        filter.Put(offset / 4, (byte)b);
    }

    public override void Fork(int k)
    {
        @lock.EnterWriteLock();
        try
        {
            try
            {
                forkedFilter = new CountingBloomFilter(CreateForkTempFile(), length, k);
            }
            catch (IOException)
            {
                forkedFilter = new CountingBloomFilter(length, k);
            }
        }
        finally
        {
            @lock.ExitWriteLock();
        }
    }
}

/// <summary>A zero-length filter: everything matches.</summary>
public class NullBloomFilter : BloomFilter
{
    protected internal NullBloomFilter(int length, int k) : base(length, k) { }

    public override bool CheckFilter(byte[] key) => true;

    public override void AddKey(byte[] key) { }

    public override void RemoveKey(byte[] key) { }

    protected internal override bool GetBit(int offset) => true;

    protected internal override void SetBit(int offset) { }

    protected internal override void UnsetBit(int offset) { }

    public override void Fork(int k) { }

    public override void Discard() { }

    public override void Merge() { }
}
