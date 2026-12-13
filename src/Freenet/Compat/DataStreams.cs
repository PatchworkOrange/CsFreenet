using System.Buffers.Binary;
using System.Text;

namespace Freenet.Compat;

/// <summary>Equivalent of java.io.DataInput: big-endian primitives and modified UTF-8.</summary>
public interface IDataInput
{
    void ReadFully(byte[] b);
    void ReadFully(byte[] b, int off, int len);
    int SkipBytes(int n);
    bool ReadBoolean();
    byte ReadByte();
    sbyte ReadSByte();
    int ReadUnsignedByte();
    short ReadShort();
    int ReadUnsignedShort();
    char ReadChar();
    int ReadInt();
    long ReadLong();
    float ReadFloat();
    double ReadDouble();
    string ReadUTF();
}

/// <summary>Equivalent of java.io.DataOutput: big-endian primitives and modified UTF-8.</summary>
public interface IDataOutput
{
    void Write(int b);
    void Write(byte[] b);
    void Write(byte[] b, int off, int len);
    void WriteBoolean(bool v);
    void WriteByte(int v);
    void WriteShort(int v);
    void WriteChar(int v);
    void WriteInt(int v);
    void WriteLong(long v);
    void WriteFloat(float v);
    void WriteDouble(double v);
    void WriteBytes(string s);
    void WriteChars(string s);
    void WriteUTF(string s);
}

/// <summary>Raised where Java would throw java.io.EOFException.</summary>
public class EOFException : IOException
{
    public EOFException() : base("End of stream") { }
    public EOFException(string message) : base(message) { }
}

/// <summary>Raised where Java would throw java.io.UTFDataFormatException.</summary>
public class UTFDataFormatException : IOException
{
    public UTFDataFormatException(string message) : base(message) { }
}

/// <summary>
/// java.io.DataInputStream over a .NET stream. Reads are big-endian, exactly as on the
/// Java side, so data written by either node can be read by the other.
/// </summary>
public class DataInputStream : Stream, IDataInput
{
    protected readonly Stream input;
    private readonly bool leaveOpen;
    private readonly byte[] scratch = new byte[8];

    public DataInputStream(Stream input, bool leaveOpen = false)
    {
        this.input = input ?? throw new ArgumentNullException(nameof(input));
        this.leaveOpen = leaveOpen;
    }

    public Stream BaseStream => input;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count) => input.Read(buffer, offset, count);
    public override int Read(Span<byte> buffer) => input.Read(buffer);

    /// <summary>Java InputStream.read(): returns -1 at end of stream.</summary>
    public int ReadOne() => input.ReadByte();

    public void ReadFully(byte[] b) => ReadFully(b, 0, b.Length);

    public void ReadFully(byte[] b, int off, int len)
    {
        if (len < 0) throw new ArgumentOutOfRangeException(nameof(len));
        int n = 0;
        while (n < len)
        {
            int count = input.Read(b, off + n, len - n);
            if (count <= 0) throw new EOFException();
            n += count;
        }
    }

    public void ReadFully(Span<byte> b)
    {
        int n = 0;
        while (n < b.Length)
        {
            int count = input.Read(b.Slice(n));
            if (count <= 0) throw new EOFException();
            n += count;
        }
    }

    public int SkipBytes(int n)
    {
        int total = 0;
        var buf = new byte[Math.Min(Math.Max(n, 0), 8192)];
        while (total < n)
        {
            int r = input.Read(buf, 0, Math.Min(buf.Length, n - total));
            if (r <= 0) break;
            total += r;
        }
        return total;
    }

    public bool ReadBoolean()
    {
        int ch = input.ReadByte();
        if (ch < 0) throw new EOFException();
        return ch != 0;
    }

    public new byte ReadByte()
    {
        int ch = input.ReadByte();
        if (ch < 0) throw new EOFException();
        return (byte)ch;
    }

    public sbyte ReadSByte() => (sbyte)ReadByte();

    public int ReadUnsignedByte() => ReadByte();

    public short ReadShort()
    {
        ReadFully(scratch, 0, 2);
        return BinaryPrimitives.ReadInt16BigEndian(scratch);
    }

    public int ReadUnsignedShort()
    {
        ReadFully(scratch, 0, 2);
        return BinaryPrimitives.ReadUInt16BigEndian(scratch);
    }

    public char ReadChar() => (char)ReadUnsignedShort();

    public int ReadInt()
    {
        ReadFully(scratch, 0, 4);
        return BinaryPrimitives.ReadInt32BigEndian(scratch);
    }

    public long ReadLong()
    {
        ReadFully(scratch, 0, 8);
        return BinaryPrimitives.ReadInt64BigEndian(scratch);
    }

    public float ReadFloat() => BitConverter.Int32BitsToSingle(ReadInt());

    public double ReadDouble() => BitConverter.Int64BitsToDouble(ReadLong());

    public string ReadUTF() => ReadUTF(this);

    /// <summary>DataInputStream.readUTF(DataInput): modified UTF-8 with a 2-byte length prefix.</summary>
    public static string ReadUTF(IDataInput input)
    {
        int utflen = input.ReadUnsignedShort();
        var bytearr = new byte[utflen];
        input.ReadFully(bytearr, 0, utflen);
        return ModifiedUtf8.Decode(bytearr);
    }

    /// <summary>
    /// DataInputStream.readLine() (deprecated in Java, but used by Freenet): reads bytes as
    /// Latin-1 chars until \n, \r or \r\n.
    /// </summary>
    public string ReadLine()
    {
        var sb = new StringBuilder();
        while (true)
        {
            int c = input.ReadByte();
            if (c < 0) return sb.Length == 0 ? null : sb.ToString();
            if (c == '\n') return sb.ToString();
            if (c == '\r')
            {
                if (input.CanSeek)
                {
                    int c2 = input.ReadByte();
                    if (c2 != '\n' && c2 >= 0) input.Seek(-1, SeekOrigin.Current);
                }
                else
                {
                    // Without pushback we cannot un-read; Freenet's protocol lines are \n-terminated.
                }
                return sb.ToString();
            }
            sb.Append((char)c);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !leaveOpen) input.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>java.io.DataOutputStream over a .NET stream (big-endian).</summary>
public class DataOutputStream : Stream, IDataOutput
{
    protected readonly Stream output;
    private readonly bool leaveOpen;
    private readonly byte[] scratch = new byte[8];
    private long written;

    public DataOutputStream(Stream output, bool leaveOpen = false)
    {
        this.output = output ?? throw new ArgumentNullException(nameof(output));
        this.leaveOpen = leaveOpen;
    }

    public Stream BaseStream => output;

    /// <summary>DataOutputStream.size(): bytes written so far (saturating at int.MaxValue).</summary>
    public int Size() => written > int.MaxValue ? int.MaxValue : (int)written;

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => output.Flush();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count)
    {
        output.Write(buffer, offset, count);
        written += count;
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        output.Write(buffer);
        written += buffer.Length;
    }

    /// <summary>Java OutputStream.write(int): writes the low 8 bits.</summary>
    public void Write(int b)
    {
        output.WriteByte((byte)b);
        written++;
    }

    public void Write(byte[] b) => Write(b, 0, b.Length);

    public override void WriteByte(byte value) => Write(value);

    public void WriteBoolean(bool v) => Write(v ? 1 : 0);

    public void WriteByte(int v) => Write(v);

    public void WriteShort(int v)
    {
        BinaryPrimitives.WriteInt16BigEndian(scratch, (short)v);
        Write(scratch, 0, 2);
    }

    public void WriteChar(int v) => WriteShort(v);

    public void WriteInt(int v)
    {
        BinaryPrimitives.WriteInt32BigEndian(scratch, v);
        Write(scratch, 0, 4);
    }

    public void WriteLong(long v)
    {
        BinaryPrimitives.WriteInt64BigEndian(scratch, v);
        Write(scratch, 0, 8);
    }

    public void WriteFloat(float v) => WriteInt(BitConverter.SingleToInt32Bits(v));

    public void WriteDouble(double v)
    {
        // Java's writeDouble uses doubleToLongBits, which canonicalises NaN.
        long bits = double.IsNaN(v) ? 0x7ff8000000000000L : BitConverter.DoubleToInt64Bits(v);
        WriteLong(bits);
    }

    public void WriteBytes(string s)
    {
        foreach (char c in s) Write((byte)c);
    }

    public void WriteChars(string s)
    {
        foreach (char c in s) WriteChar(c);
    }

    public void WriteUTF(string s) => WriteUTF(s, this);

    /// <summary>DataOutputStream.writeUTF: modified UTF-8 with a 2-byte length prefix.</summary>
    public static int WriteUTF(string str, IDataOutput output)
    {
        byte[] encoded = ModifiedUtf8.Encode(str);
        if (encoded.Length > 65535)
            throw new UTFDataFormatException("encoded string too long: " + encoded.Length + " bytes");
        output.WriteShort(encoded.Length);
        output.Write(encoded, 0, encoded.Length);
        return encoded.Length + 2;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            try { output.Flush(); } catch (ObjectDisposedException) { }
            if (!leaveOpen) output.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>Java's "modified UTF-8" as used by DataInput/DataOutput.</summary>
public static class ModifiedUtf8
{
    public static byte[] Encode(string str)
    {
        int utflen = 0;
        foreach (char c in str)
        {
            if (c >= 0x0001 && c <= 0x007F) utflen++;
            else if (c > 0x07FF) utflen += 3;
            else utflen += 2;
        }
        var bytearr = new byte[utflen];
        int count = 0;
        foreach (char c in str)
        {
            if (c >= 0x0001 && c <= 0x007F)
            {
                bytearr[count++] = (byte)c;
            }
            else if (c > 0x07FF)
            {
                bytearr[count++] = (byte)(0xE0 | ((c >> 12) & 0x0F));
                bytearr[count++] = (byte)(0x80 | ((c >> 6) & 0x3F));
                bytearr[count++] = (byte)(0x80 | (c & 0x3F));
            }
            else
            {
                bytearr[count++] = (byte)(0xC0 | ((c >> 6) & 0x1F));
                bytearr[count++] = (byte)(0x80 | (c & 0x3F));
            }
        }
        return bytearr;
    }

    public static string Decode(byte[] bytearr) => Decode(bytearr, 0, bytearr.Length);

    public static string Decode(byte[] bytearr, int offset, int utflen)
    {
        var chararr = new char[utflen];
        int count = offset, end = offset + utflen;
        int chararrCount = 0;
        while (count < end)
        {
            int c = bytearr[count];
            if (c > 127) break;
            count++;
            chararr[chararrCount++] = (char)c;
        }
        while (count < end)
        {
            int c = bytearr[count];
            switch (c >> 4)
            {
                case 0: case 1: case 2: case 3: case 4: case 5: case 6: case 7:
                    count++;
                    chararr[chararrCount++] = (char)c;
                    break;
                case 12: case 13:
                {
                    count += 2;
                    if (count > end) throw new UTFDataFormatException("malformed input: partial character at end");
                    int char2 = bytearr[count - 1];
                    if ((char2 & 0xC0) != 0x80) throw new UTFDataFormatException("malformed input around byte " + (count - offset));
                    chararr[chararrCount++] = (char)(((c & 0x1F) << 6) | (char2 & 0x3F));
                    break;
                }
                case 14:
                {
                    count += 3;
                    if (count > end) throw new UTFDataFormatException("malformed input: partial character at end");
                    int char2 = bytearr[count - 2];
                    int char3 = bytearr[count - 1];
                    if (((char2 & 0xC0) != 0x80) || ((char3 & 0xC0) != 0x80))
                        throw new UTFDataFormatException("malformed input around byte " + (count - 1 - offset));
                    chararr[chararrCount++] = (char)(((c & 0x0F) << 12) | ((char2 & 0x3F) << 6) | (char3 & 0x3F));
                    break;
                }
                default:
                    throw new UTFDataFormatException("malformed input around byte " + (count - offset));
            }
        }
        return new string(chararr, 0, chararrCount);
    }
}
