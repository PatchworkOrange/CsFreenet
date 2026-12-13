using System.Collections;
using System.IO.Compression;

namespace Freenet.Compat;

/// <summary>java.io.ByteArrayOutputStream.</summary>
public class ByteArrayOutputStream : MemoryStream
{
    public ByteArrayOutputStream() { }

    public ByteArrayOutputStream(int size) : base(size) { }

    public byte[] ToByteArray() => ToArray();

    public int Size() => (int)Length;

    public void Reset() => SetLength(0);

    public override string ToString() => System.Text.Encoding.UTF8.GetString(GetBuffer(), 0, (int)Length);
}

/// <summary>java.util.zip.DataFormatException.</summary>
public class DataFormatException : Exception
{
    public DataFormatException() { }

    public DataFormatException(string message) : base(message) { }
}

/// <summary>A stream that forwards to another (ZLibStream is sealed).</summary>
public abstract class ForwardingStream : Stream
{
    protected readonly Stream inner;

    protected ForwardingStream(Stream inner) => this.inner = inner;

    public override bool CanRead => inner.CanRead;
    public override bool CanSeek => false;
    public override bool CanWrite => inner.CanWrite;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => inner.Flush();
    public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

    protected override void Dispose(bool disposing)
    {
        if (disposing) inner.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>java.util.zip.DeflaterOutputStream (zlib format, default level). Close() finishes and closes the target.</summary>
public class DeflaterOutputStream : ForwardingStream
{
    public DeflaterOutputStream(Stream output) : base(new ZLibStream(output, CompressionLevel.Optimal, false)) { }
}

/// <summary>java.util.zip.InflaterInputStream (zlib format).</summary>
public class InflaterInputStream : ForwardingStream
{
    public InflaterInputStream(Stream input) : base(new ZLibStream(input, CompressionMode.Decompress, false)) { }

    public override int Read(byte[] buffer, int offset, int count)
    {
        try { return inner.Read(buffer, offset, count); }
        catch (InvalidDataException e) { throw new IOException("ZipException: " + e.Message, e); }
    }
}

/// <summary>java.util.zip.Inflater (zlib format), for one-shot inflation of an input buffer.</summary>
public class Inflater
{
    private ZLibStream? z;
    private bool finished;

    public Inflater() { }

    public Inflater(bool nowrap)
    {
        if (nowrap) throw new NotSupportedException("raw deflate Inflater");
    }

    public void SetInput(byte[] b) => SetInput(b, 0, b.Length);

    public void SetInput(byte[] b, int off, int len)
    {
        z = new ZLibStream(new MemoryStream(b, off, len, false), CompressionMode.Decompress);
        finished = false;
    }

    /// <summary>Inflates up to len bytes into b; throws DataFormatException on corrupt input.</summary>
    public int Inflate(byte[] b, int off, int len)
    {
        if (z == null) return 0;
        int total = 0;
        try
        {
            while (total < len)
            {
                int n = z.Read(b, off + total, len - total);
                if (n <= 0) { finished = true; break; }
                total += n;
            }
        }
        catch (InvalidDataException e)
        {
            throw new DataFormatException(e.Message);
        }
        return total;
    }

    public int Inflate(byte[] b) => Inflate(b, 0, b.Length);

    public bool Finished() => finished;

    public void End() => z?.Dispose();
}

/// <summary>java.io.RandomAccessFile (big-endian primitives, as Java).</summary>
public class RandomAccessFile : IDisposable
{
    private readonly FileStream fs;

    public RandomAccessFile(FileInfo f, string mode) : this(f.FullName, mode) { }

    public RandomAccessFile(string path, string mode)
    {
        bool write = mode.Contains('w');
        fs = new FileStream(path, write ? FileMode.OpenOrCreate : FileMode.Open, write ? FileAccess.ReadWrite : FileAccess.Read, FileShare.ReadWrite);
    }

    /// <summary>length() (a property: the translator maps .length() to .Length).</summary>
    public long Length => fs.Length;

    public void SetLength(long l) => fs.SetLength(l);

    public long GetFilePointer() => fs.Position;

    public void Seek(long pos) => fs.Position = pos;

    public int Read(byte[] b, int off, int len) { int n = fs.Read(b, off, len); return n == 0 && len > 0 ? -1 : n; }

    public int Read(byte[] b) => Read(b, 0, b.Length);

    public void ReadFully(byte[] b) => ReadFully(b, 0, b.Length);

    public void ReadFully(byte[] b, int off, int len)
    {
        try { fs.ReadExactly(b, off, len); }
        catch (EndOfStreamException) { throw new EndOfStreamException(); }
    }

    public void Write(byte[] b) => fs.Write(b, 0, b.Length);

    public void Write(byte[] b, int off, int len) => fs.Write(b, off, len);

    /// <summary>DataInput.readLine: bytes as Latin-1 chars up to \n, \r or \r\n; null at end of file.</summary>
    public string? ReadLine()
    {
        var sb = new System.Text.StringBuilder();
        int c = 0;
        bool eol = false;
        while (!eol)
        {
            switch (c = fs.ReadByte())
            {
                case -1:
                case '\n':
                    eol = true;
                    break;
                case '\r':
                    eol = true;
                    long cur = fs.Position;
                    if (fs.ReadByte() != '\n') fs.Position = cur;
                    break;
                default:
                    sb.Append((char)c);
                    break;
            }
        }
        if (c == -1 && sb.Length == 0) return null;
        return sb.ToString();
    }

    public long ReadLong()
    {
        var b = new byte[8];
        ReadFully(b);
        return System.Buffers.Binary.BinaryPrimitives.ReadInt64BigEndian(b);
    }

    public void WriteLong(long v)
    {
        var b = new byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(b, v);
        Write(b);
    }

    public FileStream GetChannel() => fs;

    public void Close() => fs.Dispose();

    public void Dispose() => fs.Dispose();
}

/// <summary>java.util.ListIterator over an IList.</summary>
public sealed class ListIterator<T>
{
    private readonly IList<T> list;
    private int cursor;
    private int lastRet = -1;

    public ListIterator(IList<T> list, int index)
    {
        if (index < 0 || index > list.Count) throw new ArgumentOutOfRangeException(nameof(index));
        this.list = list;
        cursor = index;
    }

    public bool HasNext() => cursor < list.Count;

    public bool HasPrevious() => cursor > 0;

    public int NextIndex() => cursor;

    public int PreviousIndex() => cursor - 1;

    public T Next()
    {
        if (cursor >= list.Count) throw new InvalidOperationException("NoSuchElementException");
        lastRet = cursor;
        return list[cursor++];
    }

    public T Previous()
    {
        if (cursor <= 0) throw new InvalidOperationException("NoSuchElementException");
        lastRet = --cursor;
        return list[cursor];
    }

    public void Remove()
    {
        if (lastRet < 0) throw new InvalidOperationException();
        list.RemoveAt(lastRet);
        if (lastRet < cursor) cursor--;
        lastRet = -1;
    }

    public void Set(T x)
    {
        if (lastRet < 0) throw new InvalidOperationException();
        list[lastRet] = x;
    }

    public void Add(T x)
    {
        list.Insert(cursor++, x);
        lastRet = -1;
    }

    public void JAdd(T x) => Add(x);

    public void JRemove() => Remove();

    public void JSet(T x) => Set(x);
}

public static class ListIteratorExtensions
{
    public static ListIterator<T> ListIterator<T>(this IList<T> l) => new(l, 0);

    public static ListIterator<T> ListIterator<T>(this IList<T> l, int index) => new(l, index);
}

/// <summary>java.util.concurrent.CopyOnWriteArrayList: writes copy the array; iteration sees a snapshot.</summary>
public sealed class CopyOnWriteArrayList<T> : IList<T>
{
    private volatile T[] items = [];
    private readonly object writeLock = new();

    public CopyOnWriteArrayList() { }

    public CopyOnWriteArrayList(IEnumerable<T> e) => items = e.ToArray();

    public T this[int i] { get => items[i]; set { lock (writeLock) { var a = (T[])items.Clone(); a[i] = value; items = a; } } }

    public int Count => items.Length;

    public bool IsReadOnly => false;

    public void Add(T item) { lock (writeLock) { var a = new T[items.Length + 1]; items.CopyTo(a, 0); a[^1] = item; items = a; } }

    public bool AddIfAbsent(T item) { lock (writeLock) { if (Contains(item)) return false; Add(item); return true; } }

    public void Clear() { lock (writeLock) items = []; }

    public bool Contains(T item) => Array.IndexOf(items, item) >= 0;

    public void CopyTo(T[] array, int index) => items.CopyTo(array, index);

    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)items).GetEnumerator();

    public int IndexOf(T item) => Array.IndexOf(items, item);

    public void Insert(int index, T item) { lock (writeLock) { var l = items.ToList(); l.Insert(index, item); items = l.ToArray(); } }

    public bool Remove(T item) { lock (writeLock) { int i = IndexOf(item); if (i < 0) return false; RemoveAt(i); return true; } }

    public void RemoveAt(int index) { lock (writeLock) { var l = items.ToList(); l.RemoveAt(index); items = l.ToArray(); } }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>java.util.concurrent.CopyOnWriteArraySet: a set kept as a copy-on-write array (iteration sees a snapshot).</summary>
public sealed class CopyOnWriteArraySet<T> : ISet<T>
{
    private readonly CopyOnWriteArrayList<T> list = new();

    public int Count => list.Count;

    public bool IsReadOnly => false;

    public bool Add(T item) => list.AddIfAbsent(item);

    void ICollection<T>.Add(T item) => list.AddIfAbsent(item);

    public void Clear() => list.Clear();

    public bool Contains(T item) => list.Contains(item);

    public void CopyTo(T[] array, int index) => list.CopyTo(array, index);

    public bool Remove(T item) => list.Remove(item);

    public IEnumerator<T> GetEnumerator() => list.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public void ExceptWith(IEnumerable<T> other) { foreach (var x in other) Remove(x); }

    public void IntersectWith(IEnumerable<T> other) { var keep = new HashSet<T>(other); foreach (var x in list) if (!keep.Contains(x)) Remove(x); }

    public bool IsProperSubsetOf(IEnumerable<T> other) => new HashSet<T>(list).IsProperSubsetOf(other);

    public bool IsProperSupersetOf(IEnumerable<T> other) => new HashSet<T>(list).IsProperSupersetOf(other);

    public bool IsSubsetOf(IEnumerable<T> other) => new HashSet<T>(list).IsSubsetOf(other);

    public bool IsSupersetOf(IEnumerable<T> other) => new HashSet<T>(list).IsSupersetOf(other);

    public bool Overlaps(IEnumerable<T> other) => new HashSet<T>(list).Overlaps(other);

    public bool SetEquals(IEnumerable<T> other) => new HashSet<T>(list).SetEquals(other);

    public void SymmetricExceptWith(IEnumerable<T> other) { foreach (var x in other.Distinct().ToList()) if (!Remove(x)) Add(x); }

    public void UnionWith(IEnumerable<T> other) { foreach (var x in other) Add(x); }
}
