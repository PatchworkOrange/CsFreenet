using System.Buffers.Binary;

namespace Freenet.Compat;

/// <summary>
/// Minimal java.nio.ByteBuffer (heap, big-endian) supporting the operations Freenet uses:
/// position/limit/capacity/mark, relative and absolute get/put, slice, duplicate, flip, wrap.
/// </summary>
public sealed class ByteBuffer
{
    private readonly byte[] hb;
    private readonly int offset;
    private readonly int capacity;
    private int position;
    private int limit;
    private int mark = -1;
    private readonly bool readOnly;

    private ByteBuffer(byte[] hb, int offset, int capacity, int position, int limit, bool readOnly)
    {
        this.hb = hb;
        this.offset = offset;
        this.capacity = capacity;
        this.position = position;
        this.limit = limit;
        this.readOnly = readOnly;
    }

    public static ByteBuffer Allocate(int capacity) => new(new byte[capacity], 0, capacity, 0, capacity, false);

    /// <summary>Java's direct buffers are off-heap; here every buffer is a heap buffer.</summary>
    public static ByteBuffer AllocateDirect(int capacity) => Allocate(capacity);

    public static ByteBuffer Wrap(byte[] array) => Wrap(array, 0, array.Length);

    public static ByteBuffer Wrap(byte[] array, int off, int length)
    {
        if (off < 0 || length < 0 || off + length > array.Length) throw new IndexOutOfRangeException();
        return new ByteBuffer(array, 0, array.Length, off, off + length, false);
    }

    public int Capacity() => capacity;
    public int Position() => position;
    public int Limit() => limit;
    public int Remaining() => System.Math.Max(limit - position, 0);
    public bool HasRemaining() => position < limit;
    public bool HasArray() => !readOnly;
    public bool IsReadOnly() => readOnly;

    public byte[] Array()
    {
        if (readOnly) throw new InvalidOperationException("ReadOnlyBufferException");
        return hb;
    }

    public int ArrayOffset() => offset;

    public ByteBuffer Position(int newPosition)
    {
        if (newPosition > limit || newPosition < 0) throw new ArgumentException("newPosition");
        if (mark > newPosition) mark = -1;
        position = newPosition;
        return this;
    }

    public ByteBuffer Limit(int newLimit)
    {
        if (newLimit > capacity || newLimit < 0) throw new ArgumentException("newLimit");
        limit = newLimit;
        if (position > limit) position = limit;
        if (mark > limit) mark = -1;
        return this;
    }

    public ByteBuffer Mark() { mark = position; return this; }

    public ByteBuffer Reset()
    {
        if (mark < 0) throw new InvalidOperationException("InvalidMarkException");
        position = mark;
        return this;
    }

    public ByteBuffer Clear() { position = 0; limit = capacity; mark = -1; return this; }
    public ByteBuffer Flip() { limit = position; position = 0; mark = -1; return this; }
    public ByteBuffer Rewind() { position = 0; mark = -1; return this; }

    public ByteBuffer Slice() => new(hb, offset + position, Remaining(), 0, Remaining(), readOnly);

    public ByteBuffer Duplicate() => new(hb, offset, capacity, position, limit, readOnly) { mark = mark };

    public ByteBuffer AsReadOnlyBuffer() => new(hb, offset, capacity, position, limit, true) { mark = mark };

    /// <summary>The remaining bytes as a span (no copy).</summary>
    public Span<byte> RemainingSpan() => hb.AsSpan(offset + position, Remaining());

    private int NextGetIndex(int nb = 1)
    {
        if (limit - position < nb) throw new InvalidOperationException("BufferUnderflowException");
        int p = position;
        position += nb;
        return offset + p;
    }

    private int NextPutIndex(int nb = 1)
    {
        if (readOnly) throw new InvalidOperationException("ReadOnlyBufferException");
        if (limit - position < nb) throw new InvalidOperationException("BufferOverflowException");
        int p = position;
        position += nb;
        return offset + p;
    }

    private int CheckIndex(int i, int nb = 1)
    {
        if (i < 0 || nb > limit - i) throw new IndexOutOfRangeException();
        return offset + i;
    }

    public byte Get() => hb[NextGetIndex()];
    public byte Get(int index) => hb[CheckIndex(index)];

    public ByteBuffer Get(byte[] dst) => Get(dst, 0, dst.Length);

    public ByteBuffer Get(byte[] dst, int off, int length)
    {
        int idx = NextGetIndex(length);
        Buffer.BlockCopy(hb, idx, dst, off, length);
        return this;
    }

    public ByteBuffer Put(byte b) { hb[NextPutIndex()] = b; return this; }
    public ByteBuffer Put(int index, byte b) { if (readOnly) throw new InvalidOperationException(); hb[CheckIndex(index)] = b; return this; }
    public ByteBuffer Put(byte[] src) => Put(src, 0, src.Length);

    public ByteBuffer Put(byte[] src, int off, int length)
    {
        int idx = NextPutIndex(length);
        Buffer.BlockCopy(src, off, hb, idx, length);
        return this;
    }

    public ByteBuffer Put(ByteBuffer src)
    {
        if (src == this) throw new ArgumentException("The source buffer is this buffer");
        int n = src.Remaining();
        int idx = NextPutIndex(n);
        src.RemainingSpan().CopyTo(hb.AsSpan(idx, n));
        src.position += n;
        return this;
    }

    public short GetShort() => BinaryPrimitives.ReadInt16BigEndian(hb.AsSpan(NextGetIndex(2), 2));
    public short GetShort(int index) => BinaryPrimitives.ReadInt16BigEndian(hb.AsSpan(CheckIndex(index, 2), 2));
    public int GetInt() => BinaryPrimitives.ReadInt32BigEndian(hb.AsSpan(NextGetIndex(4), 4));
    public int GetInt(int index) => BinaryPrimitives.ReadInt32BigEndian(hb.AsSpan(CheckIndex(index, 4), 4));
    public long GetLong() => BinaryPrimitives.ReadInt64BigEndian(hb.AsSpan(NextGetIndex(8), 8));
    public long GetLong(int index) => BinaryPrimitives.ReadInt64BigEndian(hb.AsSpan(CheckIndex(index, 8), 8));

    public ByteBuffer PutShort(short v) { BinaryPrimitives.WriteInt16BigEndian(hb.AsSpan(NextPutIndex(2), 2), v); return this; }
    public ByteBuffer PutInt(int v) { BinaryPrimitives.WriteInt32BigEndian(hb.AsSpan(NextPutIndex(4), 4), v); return this; }
    public ByteBuffer PutLong(long v) { BinaryPrimitives.WriteInt64BigEndian(hb.AsSpan(NextPutIndex(8), 8), v); return this; }

    public override bool Equals(object obj)
    {
        if (obj is not ByteBuffer that) return false;
        if (Remaining() != that.Remaining()) return false;
        return RemainingSpan().SequenceEqual(that.RemainingSpan());
    }

    public override int GetHashCode()
    {
        int h = 1;
        for (int i = limit - 1; i >= position; i--) h = unchecked(31 * h + (sbyte)Get(i));
        return h;
    }

    public override string ToString() => $"java.nio.HeapByteBuffer[pos={position} lim={limit} cap={capacity}]";
}

/// <summary>java.nio.ByteOrder.</summary>
public sealed class ByteOrder
{
    public static readonly ByteOrder BIG_ENDIAN = new("BIG_ENDIAN");
    public static readonly ByteOrder LITTLE_ENDIAN = new("LITTLE_ENDIAN");

    private readonly string name;

    private ByteOrder(string name)
    {
        this.name = name;
    }

    public static ByteOrder NativeOrder() => BitConverter.IsLittleEndian ? LITTLE_ENDIAN : BIG_ENDIAN;

    public override string ToString() => name;
}
