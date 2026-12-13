using System.IO.Compression;

namespace Freenet.Compat.Zip;

/// <summary>java.util.zip.CRC32.</summary>
public sealed class CRC32
{
    private static readonly uint[] table = MakeTable();
    private uint crc = 0xFFFFFFFF;

    private static uint[] MakeTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }

    public void Update(byte[] b, int off, int len)
    {
        uint c = crc;
        for (int i = 0; i < len; i++) c = table[(c ^ b[off + i]) & 0xff] ^ (c >> 8);
        crc = c;
    }

    public void Update(int b) => Update([(byte)b], 0, 1);

    public long GetValue() => ~crc & 0xFFFFFFFFL;

    public void Reset() => crc = 0xFFFFFFFF;
}

/// <summary>
/// java.util.zip.GZIPOutputStream: a 10-byte header (no name or time, OS byte 255 as modern JDKs
/// write it), zlib-identical deflate data at the default level, then CRC-32 and length.
/// <see cref="Flush"/> does not force out partial deflate blocks (Java's default syncFlush=false).
/// </summary>
public class GZIPOutputStream : Stream
{
    private static readonly byte[] header = [0x1f, 0x8b, 8, 0, 0, 0, 0, 0, 0, 0xff];

    private readonly Stream @out;
    private readonly ZlibDeflater def;
    private readonly CRC32 crc = new();
    private long length;
    private bool finished;
    private bool closed;

    public GZIPOutputStream(Stream @out)
    {
        this.@out = @out;
        @out.Write(header, 0, header.Length);
        def = new ZlibDeflater(@out, ZlibDeflater.Z_DEFAULT_COMPRESSION);
    }

    public override void Write(byte[] buf, int off, int len)
    {
        if (finished) throw new IOException("write beyond end of stream");
        def.Write(buf, off, len);
        crc.Update(buf, off, len);
        length += len;
    }

    public override void WriteByte(byte value) => Write([value], 0, 1);

    /// <summary>Write the remaining compressed data and the trailer, without closing the underlying stream.</summary>
    public void Finish()
    {
        if (finished) return;
        def.Finish();
        var trailer = new byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(trailer, (uint)crc.GetValue());
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(trailer.AsSpan(4), (uint)length);
        @out.Write(trailer, 0, 8);
        finished = true;
    }

    public override void Flush() => @out.Flush();

    protected override void Dispose(bool disposing)
    {
        if (disposing && !closed)
        {
            closed = true;
            Finish();
            @out.Dispose();
        }
        base.Dispose(disposing);
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => !finished;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}

/// <summary>
/// java.util.zip.GZIPInputStream over .NET's decoder (any valid gzip data decodes the same way).
/// Corrupt data raises <see cref="ZipException"/> (an IOException), as in Java.
/// </summary>
public class GZIPInputStream : Stream
{
    private readonly GZipStream inner;

    public GZIPInputStream(Stream @in)
    {
        inner = new GZipStream(@in, CompressionMode.Decompress);
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        try
        {
            return inner.Read(buffer, offset, count);
        }
        catch (InvalidDataException e)
        {
            throw new ZipException(e.Message, e);
        }
    }

    public override int ReadByte()
    {
        var b = new byte[1];
        return Read(b, 0, 1) > 0 ? b[0] : -1;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) inner.Dispose();
        base.Dispose(disposing);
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

/// <summary>java.util.zip.ZipException.</summary>
public class ZipException : IOException
{
    public ZipException(string message) : base(message) { }
    public ZipException(string message, Exception inner) : base(message, inner) { }
}
