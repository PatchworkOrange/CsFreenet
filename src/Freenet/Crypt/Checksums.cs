using Freenet.Client.Async;
using Freenet.Compat;
using Freenet.Compat.Zip;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.IO;

namespace Freenet.Crypt;

public class ChecksumFailedException : Exception
{
}

/// <summary>Writes and checks checksums (currently only CRC32, 4 bytes little-endian) on persistent data.</summary>
public abstract class ChecksumChecker
{
    public const int CHECKSUM_CRC = 1;

    public abstract int ChecksumLength();

    /// <summary>A stream that writes the data, then the checksum when closed (not covering the first skipPrefix bytes).</summary>
    public abstract Stream ChecksumWriter(Stream os, int skipPrefix);

    public Stream ChecksumWriter(Stream os) => ChecksumWriter(os, 0);

    /// <summary>A stream writing an 8-byte length, the data and a checksum of the data.</summary>
    public PrependLengthOutputStream ChecksumWriterWithLength(Stream dos, IBucketFactory bf) =>
        PrependLengthOutputStream.Create(ChecksumWriter(dos, 8), bf, 0, true);

    public abstract byte[] AppendChecksum(byte[] data);

    public void VerifyChecksum(byte[] data, int offset, int length, byte[] checksum)
    {
        if (!CheckChecksum(data, offset, length, checksum)) throw new ChecksumFailedException();
    }

    public abstract bool CheckChecksum(byte[] data, int offset, int length, byte[] checksum);

    public abstract byte[] GenerateChecksum(byte[] bufToChecksum, int offset, int length);

    public byte[] GenerateChecksum(byte[] bufToChecksum) => GenerateChecksum(bufToChecksum, 0, bufToChecksum.Length);

    public abstract int GetChecksumTypeID();

    /// <summary>Copies length bytes (-1: to the end) and verifies the checksum that follows.</summary>
    public abstract void CopyAndStripChecksum(Stream @is, Stream os, long length);

    /// <summary>Reads length bytes and their checksum; zeroes the buffer if it fails.</summary>
    public abstract void ReadAndChecksum(IDataInput @is, byte[] buf, int offset, int length);

    /// <summary>Reads data written by ChecksumWriterWithLength into a bucket, verifies it and returns a stream over it (freeing the bucket on close).</summary>
    public Stream ChecksumReaderWithLength(Stream dis, IBucketFactory bf, long maxLength)
    {
        long length = new DataInputStream(dis, leaveOpen: true).ReadLong();
        if (length < 0 || length > maxLength) throw new IOException("Bad length: " + length + "; maxLength: " + maxLength);
        IBucket bucket = bf.MakeBucket(length);
        using (Stream os = bucket.GetOutputStream())
        {
            CopyAndStripChecksum(dis, os, length);
        }
        return ReadBucketAndFreeInputStream.Create(bucket);
    }

    public void WriteAndChecksum(Stream os, byte[] buf, int offset, int length)
    {
        os.Write(buf, offset, length);
        os.Write(GenerateChecksum(buf, offset, length));
    }

    public void WriteAndChecksum(Stream oos, byte[] buf) => WriteAndChecksum(oos, buf, 0, buf.Length);

    public int LengthAndChecksumOverhead() => 8 + ChecksumLength();

    public static ChecksumChecker Create(int checksumID) =>
        checksumID == CHECKSUM_CRC ? new CRCChecksumChecker() : throw new ArgumentException("Bad checksum ID");
}

/// <summary>
/// Passes data through, computing a CRC32; on close writes the checksum (if asked), but does not
/// close the underlying stream (as in Java).
/// </summary>
public class ChecksumOutputStream : FilterOutputStream
{
    internal readonly CRC32 crc;
    private bool closed;
    private readonly bool writeChecksum;
    private readonly int skipPrefix;
    private int bytesInsidePrefix;

    public ChecksumOutputStream(Stream @out, CRC32 crc, bool writeChecksum, int skipPrefix) : base(@out)
    {
        this.crc = crc;
        this.writeChecksum = writeChecksum;
        this.skipPrefix = skipPrefix;
    }

    public override void WriteByte(byte b)
    {
        if (bytesInsidePrefix >= skipPrefix) crc.Update(b);
        else bytesInsidePrefix++;
        @out.WriteByte(b);
    }

    public override void Write(byte[] buf, int offset, int length)
    {
        int chop = System.Math.Min(skipPrefix - bytesInsidePrefix, length);
        if (chop <= 0)
        {
            crc.Update(buf, offset, length);
        }
        else if (length - chop > 0)
        {
            crc.Update(buf, offset + chop, length - chop);
            bytesInsidePrefix = skipPrefix;
        }
        else
        {
            bytesInsidePrefix += length;
        }
        @out.Write(buf, offset, length);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && writeChecksum)
        {
            lock (this)
            {
                if (closed) return; // (Java throws "Already closed"; .NET may dispose twice)
                closed = true;
            }
            @out.Write(Fields.IntToBytes((int)crc.GetValue()));
        }
        // The underlying stream is deliberately left open.
    }

    public long GetValue() => crc.GetValue();
}

public class CRCChecksumChecker : ChecksumChecker
{
    public override int ChecksumLength() => 4;

    public override Stream ChecksumWriter(Stream os, int prefix) => new ChecksumOutputStream(os, new CRC32(), true, prefix);

    public override bool CheckChecksum(byte[] data, int offset, int length, byte[] checksum)
    {
        if (checksum.Length != 4) throw new ArgumentException("checksum must be 4 bytes");
        var crc = new CRC32();
        crc.Update(data, offset, length);
        return (int)crc.GetValue() == Fields.BytesToInt(checksum);
    }

    public override byte[] AppendChecksum(byte[] data)
    {
        byte[] output = new byte[data.Length + 4];
        Array.Copy(data, output, data.Length);
        var crc = new CRC32();
        crc.Update(data, 0, data.Length);
        Array.Copy(Fields.IntToBytes((int)crc.GetValue()), 0, output, data.Length, 4);
        return output;
    }

    public override byte[] GenerateChecksum(byte[] data, int offset, int length)
    {
        var crc = new CRC32();
        crc.Update(data, offset, length);
        return Fields.IntToBytes((int)crc.GetValue());
    }

    public override int GetChecksumTypeID() => CHECKSUM_CRC;

    public override void CopyAndStripChecksum(Stream @is, Stream destination, long length)
    {
        var crc = new CRC32();
        long remaining = length;
        byte[] buffer = new byte[FileUtil.BUFFER_SIZE];
        var source = new DataInputStream(@is, leaveOpen: true);
        while (remaining == -1 || remaining > 0)
        {
            int toRead = remaining > FileUtil.BUFFER_SIZE || remaining == -1 ? FileUtil.BUFFER_SIZE : (int)remaining;
            int read = source.Read(buffer, 0, toRead);
            if (read == 0)
            {
                // End of stream (.NET returns 0 where Java returns -1).
                if (length == -1) return;
                throw new EOFException("stream reached eof");
            }
            crc.Update(buffer, 0, read);
            destination.Write(buffer, 0, read);
            if (remaining > 0) remaining -= read;
        }
        byte[] checksum = new byte[ChecksumLength()];
        source.ReadFully(checksum);
        byte[] myChecksum = Fields.IntToBytes((int)crc.GetValue());
        if (!checksum.AsSpan().SequenceEqual(myChecksum)) throw new ChecksumFailedException();
    }

    public override void ReadAndChecksum(IDataInput @is, byte[] buf, int offset, int length)
    {
        @is.ReadFully(buf, offset, length);
        byte[] checksum = new byte[ChecksumLength()];
        @is.ReadFully(checksum);
        if (!CheckChecksum(buf, offset, length, checksum))
        {
            Array.Fill(buf, (byte)0, offset, length);
            throw new ChecksumFailedException();
        }
    }
}

/// <summary>Computes several hashes at once over everything passed through.</summary>
internal sealed class MultiHashDigester
{
    private sealed class Digester(HashType hashType)
    {
        private readonly MessageDigest digest = hashType.Get();

        public HashResult GetResult() => new(hashType, digest.Digest());

        public void Update(byte[] input, int offset, int len) => digest.Update(input, offset, len);
    }

    private readonly List<Digester> digesters;

    private MultiHashDigester(List<Digester> digesters)
    {
        this.digesters = digesters;
    }

    internal void Update(byte[] input, int offset, int len)
    {
        foreach (var d in digesters) d.Update(input, offset, len);
    }

    internal List<HashResult> GetResults() => digesters.Select(d => d.GetResult()).ToList();

    internal static MultiHashDigester FromBitmask(long bitmask) =>
        new(HashType.Values().Where(t => (bitmask & t.bitmask) == t.bitmask).Select(t => new Digester(t)).ToList());
}

/// <summary>Hashes everything written through it with the hash types in a bitmask.</summary>
public class MultiHashOutputStream : FilterOutputStream
{
    private readonly MultiHashDigester digester;

    public MultiHashOutputStream(Stream proxy, long generateHashes) : base(proxy)
    {
        digester = MultiHashDigester.FromBitmask(generateHashes);
    }

    public override void WriteByte(byte b)
    {
        @out.WriteByte(b);
        digester.Update([b], 0, 1);
    }

    public override void Write(byte[] buf, int off, int len)
    {
        @out.Write(buf, off, len);
        digester.Update(buf, off, len);
    }

    public HashResult[] GetResults() => digester.GetResults().ToArray();
}

/// <summary>Hashes everything read through it with the hash types in a bitmask.</summary>
public class MultiHashInputStream : SkipShieldingInputStream
{
    private readonly MultiHashDigester digester;
    private long readBytes;

    public MultiHashInputStream(Stream proxy, long generateHashes) : base(proxy)
    {
        digester = MultiHashDigester.FromBitmask(generateHashes);
    }

    public override int Read(byte[] buf, int off, int len)
    {
        int ret = @in.Read(buf, off, len);
        if (ret <= 0) return ret;
        digester.Update(buf, off, ret);
        readBytes += ret;
        return ret;
    }

    public override int ReadByte()
    {
        int ret = @in.ReadByte();
        if (ret < 0) return ret;
        digester.Update([(byte)ret], 0, 1);
        readBytes++;
        return ret;
    }

    public bool MarkSupported() => false;

    public void Mark(int readlimit) { }

    public void Reset() => throw new IOException("mark/reset not supported");

    public HashResult[] GetResults() => digester.GetResults().ToArray();

    public long GetReadBytes() => readBytes;
}
