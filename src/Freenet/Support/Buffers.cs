using System.Text;
using Freenet.Compat;
using Freenet.IO;

namespace Freenet.Support;

/// <summary>A fixed-size array of bits, serialised as a 4-byte bit count plus the bits (little-endian bit order).</summary>
public class BitArray : IWritableToDataOutputStream
{
    private int size;
    private readonly BitSet bits;

    public BitArray(byte[] data)
    {
        bits = BitSet.ValueOf(data);
        size = data.Length * 8;
    }

    public BitArray Copy() => new(this);

    /// <summary>Does not check the size: trusted data only.</summary>
    public BitArray(IDataInput dis) : this(dis, int.MaxValue) { }

    public BitArray(IDataInput dis, int maxSize)
    {
        size = dis.ReadInt();
        if (size <= 0 || size > maxSize) throw new IOException("Unacceptable bitarray size: " + size);
        byte[] inputBits = new byte[GetByteSize()];
        dis.ReadFully(inputBits);
        bits = BitSet.ValueOf(inputBits);
        TrimToSize();
    }

    public BitArray(int size)
    {
        this.size = size;
        bits = new BitSet(size);
    }

    public BitArray(BitArray src)
    {
        size = src.size;
        bits = src.bits.Clone();
    }

    public void SetBit(int pos, bool f)
    {
        CheckPos(pos);
        bits.Set(pos, f);
    }

    public bool BitAt(int pos)
    {
        CheckPos(pos);
        return bits.Get(pos);
    }

    internal static int UnsignedByteToInt(byte b) => b;

    public override string ToString()
    {
        var sb = new StringBuilder(size);
        for (int x = 0; x < size; x++) sb.Append(BitAt(x) ? '1' : '0');
        return sb.ToString();
    }

    public void WriteToDataOutputStream(DataOutputStream dos)
    {
        dos.WriteInt(size);
        byte[] outputBits = bits.ToByteArray();
        if (outputBits.Length != GetByteSize()) Array.Resize(ref outputBits, GetByteSize());
        dos.Write(outputBits);
    }

    public static int SerializedLength(int size) => ToByteSize(size) + 4;

    public int GetSize() => size;

    public override bool Equals(object? o) => o is BitArray ba && ba.GetSize() == GetSize() && bits.Equals(ba.bits);

    public override int GetHashCode() => bits.GetHashCode() ^ size;

    public void SetAllOnes() => bits.Set(0, size, true);

    public int FirstOne(int start) => bits.NextSetBit(start);

    public int FirstOne() => FirstOne(0);

    public int FirstZero(int start)
    {
        int result = bits.NextClearBit(start);
        return result >= size ? -1 : result;
    }

    public void SetSize(int size)
    {
        this.size = size;
        TrimToSize();
    }

    public int LastOne(int start) => bits.PreviousSetBit(start);

    private void TrimToSize() => bits.Clear(size, int.MaxValue);

    private int GetByteSize() => ToByteSize(size);

    private static int ToByteSize(int bitSize) => (bitSize + 7) / 8;

    private void CheckPos(int pos)
    {
        // As in Java, pos == size is accepted.
        if (pos > size || pos < 0) throw new IndexOutOfRangeException();
    }
}

/// <summary>A byte array slice serialised with a 4-byte length.</summary>
public class Buffer : IWritableToDataOutputStream
{
    public const string VERSION = "$Id: Buffer.java,v 1.2 2005/08/25 17:28:19 amphibian Exp $";

    private readonly byte[] _data;
    private readonly int _start;
    private readonly int _length;

    /// <summary>Reads a 4-byte length then that many bytes.</summary>
    public Buffer(IDataInput dis)
    {
        _length = dis.ReadInt();
        if (_length < 0) throw new ArgumentException("Negative Length: " + _length);
        if (_length > Serializer.MAX_ARRAY_LENGTH) throw new ArgumentException("Length larger than " + Serializer.MAX_ARRAY_LENGTH);
        _data = new byte[_length];
        _start = 0;
        dis.ReadFully(_data);
    }

    public Buffer(byte[] data)
    {
        _start = 0;
        _length = data.Length;
        _data = data;
    }

    public Buffer(byte[] data, int start, int length)
    {
        if (length < 0 || start < 0 || start + length > data.Length)
            throw new ArgumentException("Invalid Length: start=" + start + ", length=" + length);
        _start = start;
        _data = data;
        _length = length;
    }

    /// <summary>The data; a copy unless the buffer spans the whole array.</summary>
    public byte[] GetData() => _start == 0 && _length == _data.Length ? _data : _data.AsSpan(_start, _length).ToArray();

    public void CopyTo(byte[] array, int position) => Array.Copy(_data, _start, array, position, _length);

    public byte ByteAt(int pos)
    {
        if (pos >= _length) throw new IndexOutOfRangeException();
        return _data[pos + _start];
    }

    public void WriteToDataOutputStream(DataOutputStream stream)
    {
        stream.WriteInt(_length);
        stream.Write(_data, _start, _length);
    }

    public override string ToString()
    {
        if (_length > 50) return "Buffer {" + _length + '}';
        var b = new StringBuilder(_length * 3);
        b.Append('{').Append(_length).Append(':');
        for (int x = 0; x < _length; x++) b.Append((sbyte)ByteAt(x)).Append(' ');
        return b.ToString();
    }

    public override bool Equals(object? o)
    {
        if (ReferenceEquals(this, o)) return true;
        return o is Buffer buffer && _length == buffer._length && _start == buffer._start && _data.AsSpan().SequenceEqual(buffer._data);
    }

    public override int GetHashCode() => Fields.HashCode(_data) ^ _start ^ _length;

    public int GetLength() => _length;
}

/// <summary>A byte array slice (up to 32767 bytes) serialised with a 2-byte length.</summary>
public class ShortBuffer : IWritableToDataOutputStream
{
    public const string VERSION = "$Id: ShortBuffer.java,v 1.2 2005/08/25 17:28:19 amphibian Exp $";

    private readonly byte[] _data;
    private readonly int _start;
    private readonly short _length;

    public ShortBuffer(IDataInput dis)
    {
        _length = dis.ReadShort();
        if (_length < 0) throw new ArgumentException("Negative Length: " + _length);
        _data = new byte[_length];
        _start = 0;
        dis.ReadFully(_data);
    }

    public ShortBuffer()
    {
        _data = [];
        _start = 0;
        _length = 0;
    }

    public ShortBuffer(byte[] data)
    {
        if (data.Length > short.MaxValue) throw new ArgumentException("Too big: " + data.Length);
        _start = 0;
        _length = (short)data.Length;
        _data = data;
    }

    public ShortBuffer(byte[] data, int start, int length)
    {
        if (length > short.MaxValue || length < 0 || start < 0 || start + length > data.Length)
            throw new ArgumentException("Invalid Length: start=" + start + ", length=" + length);
        _start = start;
        _data = data;
        _length = (short)length;
    }

    public byte[] GetData() => _start == 0 && _length == _data.Length ? _data : _data.AsSpan(_start, _length).ToArray();

    public void CopyTo(byte[] array, int position) => Array.Copy(_data, _start, array, position, _length);

    public byte ByteAt(int pos)
    {
        if (pos >= _length) throw new IndexOutOfRangeException();
        return _data[pos + _start];
    }

    public void WriteToDataOutputStream(DataOutputStream stream)
    {
        stream.WriteShort(_length);
        stream.Write(_data, _start, _length);
    }

    public override string ToString()
    {
        if (_length > 50) return "Buffer {" + _length + '}';
        var b = new StringBuilder(_length * 3);
        b.Append('{').Append(_length).Append(':');
        for (int x = 0; x < _length; x++) b.Append((sbyte)ByteAt(x)).Append(' ');
        return b.ToString();
    }

    public override bool Equals(object? o)
    {
        if (ReferenceEquals(this, o)) return true;
        return o is ShortBuffer buffer && _length == buffer._length && _start == buffer._start && _data.AsSpan().SequenceEqual(buffer._data);
    }

    public override int GetHashCode() => Fields.HashCode(_data) ^ _start ^ (_length << 16);

    public int GetLength() => _length;
}

/// <summary>An immutable byte array usable as a dictionary key or in sorted collections.</summary>
public sealed class ByteArrayWrapper : IComparable<ByteArrayWrapper>
{
    private readonly byte[] data;
    private readonly int hashCode;

    /// <summary>Orders by hash code first, then by content: cheap and consistent, but not lexical.</summary>
    public static readonly IComparer<ByteArrayWrapper> FAST_COMPARATOR = Comparer<ByteArrayWrapper>.Create((a, b) =>
    {
        int c = a.hashCode.CompareTo(b.hashCode);
        return c != 0 ? c : a.CompareTo(b);
    });

    public ByteArrayWrapper(byte[] data)
    {
        this.data = (byte[])data.Clone();
        hashCode = Java.ArraysHashCode(this.data);
    }

    public override bool Equals(object? other)
    {
        if (ReferenceEquals(this, other)) return true;
        return other is ByteArrayWrapper b && hashCode == b.hashCode && data.AsSpan().SequenceEqual(b.data);
    }

    public override int GetHashCode() => hashCode;

    public byte[] Get() => (byte[])data.Clone();

    public int CompareTo(ByteArrayWrapper? other)
    {
        if (ReferenceEquals(this, other)) return 0;
        return Fields.CompareBytes(data, other!.data);
    }
}

/// <summary>An input stream and DataInput over a ByteBuffer.</summary>
public class ByteBufferInputStream : Stream, IDataInput
{
    protected ByteBuffer buf;

    public ByteBufferInputStream(byte[] array) : this(array, 0, array.Length) { }

    public ByteBufferInputStream(byte[] array, int offset, int length) : this(ByteBuffer.Wrap(array, offset, length)) { }

    public ByteBufferInputStream(ByteBuffer buf)
    {
        this.buf = buf;
    }

    /// <summary>Java read(): -1 at the end.</summary>
    public int ReadOne() => buf.HasRemaining() ? buf.Get() : -1;

    public override int Read(byte[] b, int off, int len)
    {
        int read = System.Math.Min(len, buf.Remaining());
        buf.Get(b, off, read);
        return read;
    }

    public int Remaining() => buf.Remaining();

    private void Need(int n)
    {
        if (buf.Remaining() < n) throw new EOFException();
    }

    public bool ReadBoolean()
    {
        Need(1);
        return buf.Get() != 0;
    }

    /// <summary>DataInput.readByte(): throws EOFException at the end.</summary>
    public new byte ReadByte()
    {
        Need(1);
        return buf.Get();
    }

    public sbyte ReadSByte() => (sbyte)ReadByte();

    public char ReadChar() => (char)ReadUnsignedShort();

    public double ReadDouble() => BitConverter.Int64BitsToDouble(ReadLong());

    public float ReadFloat() => BitConverter.Int32BitsToSingle(ReadInt());

    public void ReadFully(byte[] b) => ReadFully(b, 0, b.Length);

    public void ReadFully(byte[] b, int off, int len)
    {
        Need(len);
        buf.Get(b, off, len);
    }

    public int ReadInt()
    {
        Need(4);
        return buf.GetInt();
    }

    public long ReadLong()
    {
        Need(8);
        return buf.GetLong();
    }

    public short ReadShort()
    {
        Need(2);
        return buf.GetShort();
    }

    public int ReadUnsignedByte() => ReadByte();

    public int ReadUnsignedShort() => ReadShort() & 0xFFFF;

    public int SkipBytes(int n)
    {
        int skip = System.Math.Min(n, buf.Remaining());
        buf.Position(buf.Position() + skip);
        return skip;
    }

    public string ReadUTF() => DataInputStream.ReadUTF(this);

    [Obsolete("As in Java: reads bytes as Latin-1 up to a line end.")]
    public string? ReadLine() => new DataInputStream(this, leaveOpen: true).ReadLine();

    /// <summary>A stream over the next size bytes, which are skipped in this one.</summary>
    public ByteBufferInputStream Slice(int size)
    {
        if (buf.Remaining() < size) throw new EOFException();
        ByteBuffer bf2 = buf.Slice();
        bf2.Limit(size);
        SkipBytes(size);
        return new ByteBufferInputStream(bf2);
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
}
