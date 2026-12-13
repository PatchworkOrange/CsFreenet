using Freenet.Compat;
using Freenet.Support.Api;

namespace Freenet.Support.IO;

/// <summary>Prepend or strip a fixed header on a stream. Converted from freenet.support.io.HeaderStreams.</summary>
public static class HeaderStreams
{
    /// <summary>An input stream that yields the header bytes and then the stream's bytes.</summary>
    public static FilterInputStream AugInput(byte[] hd, Stream s) => new AugInputStream(hd, s);

    /// <summary>An output stream that checks the first bytes written equal the header (throwing if not), and passes the rest on.</summary>
    public static Stream DimOutput(byte[] hd, Stream s) => new DimOutputStream(hd, s);

    private sealed class AugInputStream : FilterInputStream
    {
        private readonly byte[] hd;
        private int i;

        internal AugInputStream(byte[] hd, Stream s) : base(s)
        {
            this.hd = hd;
        }

        public override int Available() => (hd.Length - i) + base.Available();

        public override int ReadByte() => i < hd.Length ? hd[i++] & 0xff : @in.ReadByte();

        public override int Read(byte[] buf, int off, int len)
        {
            int prev = i;
            for (; i < hd.Length && len > 0; i++, len--, off++) buf[off] = hd[i];
            return (i - prev) + (len > 0 ? @in.Read(buf, off, len) : 0);
        }

        public override long Skip(long len)
        {
            int prev = i;
            for (; i < hd.Length && len > 0; i++, len--) { }
            if (len <= 0) return i - prev;
            long skipped = @in is FilterInputStream f ? f.Skip(len) : SkipBy(@in, len);
            return (i - prev) + skipped;
        }

        private static long SkipBy(Stream s, long n)
        {
            var buf = new byte[(int)System.Math.Min(n, 8192)];
            long left = n;
            while (left > 0)
            {
                int r = s.Read(buf, 0, (int)System.Math.Min(buf.Length, left));
                if (r <= 0) break;
                left -= r;
            }
            return n - left;
        }
    }

    private sealed class DimOutputStream : FilterOutputStream
    {
        private readonly byte[] hd;
        private int i;

        internal DimOutputStream(byte[] hd, Stream s) : base(s)
        {
            this.hd = hd;
        }

        public override void WriteByte(byte b)
        {
            if (i < hd.Length)
            {
                if ((sbyte)b != (sbyte)hd[i]) throw new IOException("byte " + i + ": expected '" + (sbyte)hd[i] + "'; got '" + b + "'.");
                i++;
            }
            else
            {
                @out.WriteByte(b);
            }
        }

        public override void Write(byte[] buf, int off, int len)
        {
            for (; i < hd.Length && len > 0; i++, len--, off++)
            {
                if (buf[off] != hd[i]) throw new IOException("byte " + i + ": expected '" + (sbyte)hd[i] + "'; got '" + (sbyte)buf[off] + "'.");
            }
            @out.Write(buf, off, len);
        }
    }
}

/// <summary>Reads individual bits, or integers of any bit length, from a stream. Converted from freenet.support.io.BitInputStream.</summary>
public class BitInputStream : IDisposable
{
    private readonly Stream @in;
    private readonly ByteOrder streamBitOrder;
    private int bitsBuffer;
    private byte bitsLeft;

    public BitInputStream(Stream @in) : this(@in, ByteOrder.BIG_ENDIAN) { }

    public BitInputStream(Stream @in, ByteOrder bitOrder)
    {
        this.@in = @in ?? throw new ArgumentNullException(nameof(@in));
        streamBitOrder = bitOrder ?? throw new ArgumentNullException(nameof(bitOrder));
    }

    public void Dispose() => @in.Dispose();

    public void Close() => Dispose();

    /// <summary>Read a single bit (0 or 1).</summary>
    public int ReadBit()
    {
        if (bitsLeft == 0)
        {
            if ((bitsBuffer = @in.ReadByte()) < 0) throw new EOFException();
            bitsLeft = 8;
        }
        int bitIdx = streamBitOrder == ByteOrder.BIG_ENDIAN ? --bitsLeft : 8 - bitsLeft--;
        return (bitsBuffer >> bitIdx) & 1;
    }

    public int ReadInt(int length) => ReadInt(length, streamBitOrder);

    /// <summary>Read an integer of the given number of bits.</summary>
    public int ReadInt(int length, ByteOrder bitOrder)
    {
        if (length == 0) return 0;
        if (length < 0) throw new ArgumentException("Invalid length: " + length + " (must be positive)");
        if (bitsLeft == 0)
        {
            switch (length)
            {
                case 8:
                {
                    int b;
                    if ((b = @in.ReadByte()) < 0) throw new EOFException();
                    return b;
                }
                case 16:
                {
                    int b, b2;
                    if (((b = @in.ReadByte()) | (b2 = @in.ReadByte())) < 0) throw new EOFException();
                    return bitOrder == ByteOrder.BIG_ENDIAN ? b << 8 | b2 : b | b2 << 8;
                }
                case 24:
                {
                    int b, b2, b3;
                    if (((b = @in.ReadByte()) | (b2 = @in.ReadByte()) | (b3 = @in.ReadByte())) < 0) throw new EOFException();
                    return bitOrder == ByteOrder.BIG_ENDIAN ? b << 16 | b2 << 8 | b3 : b | b2 << 8 | b3 << 16;
                }
                case 32:
                {
                    int b, b2, b3, b4;
                    if (((b = @in.ReadByte()) | (b2 = @in.ReadByte()) | (b3 = @in.ReadByte()) | (b4 = @in.ReadByte())) < 0) throw new EOFException();
                    return bitOrder == ByteOrder.BIG_ENDIAN ? b << 24 | b2 << 16 | b3 << 8 | b4 : b | b2 << 8 | b3 << 16 | b4 << 24;
                }
            }
        }
        int value = 0;
        if (bitOrder == ByteOrder.BIG_ENDIAN)
        {
            for (int i = 0; i < length; i++) value = value << 1 | ReadBit();
        }
        else
        {
            if (length % 8 == 0) throw new NotSupportedException("Not implemented, yet");
            for (int i = 0; i < length; i++) value |= ReadBit() << i;
        }
        return value;
    }

    public void ReadFully(byte[] b)
    {
        if (bitsLeft == 0)
        {
            // Java used a single in.read(b); read fully so short reads from .NET streams don't fail spuriously.
            int off = 0;
            while (off < b.Length)
            {
                int r = @in.Read(b, off, b.Length - off);
                if (r <= 0) throw new EOFException();
                off += r;
            }
            return;
        }
        for (int i = 0; i < b.Length; i++) b[i] = (byte)ReadInt(8);
    }

    /// <summary>Skip n bits.</summary>
    public long Skip(long n)
    {
        if (n <= 0) return 0;
        long remaining = n;
        if (bitsLeft > 0)
        {
            if (bitsLeft > remaining)
            {
                ReadInt((int)remaining);
                return remaining;
            }
            remaining -= bitsLeft;
            ReadInt(bitsLeft);
        }
        while (remaining >= 8)
        {
            if (@in.ReadByte() == -1) return n - remaining;
            remaining -= 8;
        }
        while (remaining > 0)
        {
            try
            {
                ReadBit();
                remaining--;
            }
            catch (EOFException)
            {
                return n - remaining;
            }
        }
        // (Java returns 'remaining' here, which is always 0 at this point.)
        return remaining;
    }
}

/// <summary>Buffers everything written, then on close writes the length (as a long) followed by the data. Converted from freenet.support.io.PrependLengthOutputStream.</summary>
public class PrependLengthOutputStream : FilterOutputStream
{
    private readonly IBucket temp;
    private readonly Stream origOS;
    private readonly int offset;
    private readonly bool closeUnderlying;
    private bool aborted;
    private bool closed;

    /// <param name="offset">Subtracted from the length written (bytes already written that the length should not count).</param>
    public static PrependLengthOutputStream Create(Stream @out, IBucketFactory bf, int offset, bool closeUnderlying)
    {
        IBucket temp = bf.MakeBucket(-1);
        Stream os = temp.GetOutputStream();
        return new PrependLengthOutputStream(os, temp, @out, offset, closeUnderlying);
    }

    private PrependLengthOutputStream(Stream os, IBucket temp, Stream origOS, int offset, bool closeUnderlying) : base(os)
    {
        this.temp = temp;
        this.origOS = origOS;
        this.offset = offset;
        this.closeUnderlying = closeUnderlying;
    }

    public override void Write(byte[] buf, int offset, int length) => @out.Write(buf, offset, length);

    /// <summary>Write a zero length instead of the data on close. Returns false if already closed.</summary>
    public bool Abort()
    {
        if (closed) return false;
        aborted = true;
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        if (!disposing || closed) return;
        @out.Dispose();
        var dos = new DataOutputStream(origOS, leaveOpen: !closeUnderlying);
        if (aborted)
        {
            dos.WriteLong(0);
        }
        else
        {
            dos.WriteLong(temp.Size() - offset);
            BucketTools.CopyTo(temp, dos, long.MaxValue);
        }
        temp.Free();
        closed = true;
        dos.Flush();
        if (closeUnderlying) dos.Dispose();
    }
}
