using Freenet.Client.Async;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Crypt.Ciphers;
using Freenet.Support.Api;
using Freenet.Support.Mathematics;

namespace Freenet.Support.IO;

/// <summary>
/// A proxy Bucket which adds: encryption with the supplied cipher (Rijndael-256 in PCFB mode) and
/// a random, ephemeral key; and padding to the next power of two (at least minSize) with random
/// data. Converted from freenet.support.io.PaddedEphemerallyEncryptedBucket.
/// </summary>
public class PaddedEphemerallyEncryptedBucket : IBucket
{
    private readonly IBucket bucket;
    private readonly int minPaddedSize;
    private readonly byte[] key;
    private readonly byte[] iv;
    private byte[] randomSeed;
    private long dataLength;
    private bool readOnly;
    private int lastOutputStream;

    private static volatile bool logMINOR;

    static PaddedEphemerallyEncryptedBucket()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(PaddedEphemerallyEncryptedBucket))));
    }

    /// <param name="bucket">An empty bucket to store the encrypted, padded data in.</param>
    /// <param name="minSize">Minimum padded size.</param>
    /// <param name="strongPRNG">Generates the key and IV.</param>
    /// <param name="weakPRNG">Seeds the padding generator.</param>
    public PaddedEphemerallyEncryptedBucket(IBucket bucket, int minSize, RandomSource strongPRNG, JavaRandom weakPRNG)
    {
        this.bucket = bucket;
        if (bucket.Size() != 0) throw new ArgumentException("Bucket must be empty");
        var tempKey = new byte[32];
        randomSeed = new byte[32];
        weakPRNG.NextBytes(randomSeed);
        strongPRNG.NextBytes(tempKey);
        key = tempKey;
        iv = new byte[32];
        strongPRNG.NextBytes(iv);
        minPaddedSize = minSize;
        readOnly = false;
        lastOutputStream = 0;
        dataLength = 0;
    }

    /// <summary>A read-only copy of orig over a new underlying bucket (a shadow).</summary>
    public PaddedEphemerallyEncryptedBucket(PaddedEphemerallyEncryptedBucket orig, IBucket newBucket)
    {
        dataLength = orig.dataLength;
        key = (byte[])orig.key.Clone();
        randomSeed = null; // Will be read-only
        SetReadOnly();
        bucket = newBucket;
        minPaddedSize = orig.minPaddedSize;
        iv = orig.iv == null ? null : orig.iv[..32];
    }

    protected PaddedEphemerallyEncryptedBucket() { }

    public Stream GetOutputStream() => new BufferedStream(GetOutputStreamUnbuffered(), 8192);

    public Stream GetOutputStreamUnbuffered()
    {
        if (readOnly) throw new IOException("Read only");
        Stream os = bucket.GetOutputStreamUnbuffered();
        lock (this) dataLength = 0;
        return new PaddedEphemerallyEncryptedOutputStream(this, os, ++lastOutputStream);
    }

    private sealed class PaddedEphemerallyEncryptedOutputStream : Stream
    {
        private readonly PaddedEphemerallyEncryptedBucket b;
        private readonly PCFBMode pcfb;
        private readonly Stream @out;
        private readonly int streamNumber;
        private bool closed;

        internal PaddedEphemerallyEncryptedOutputStream(PaddedEphemerallyEncryptedBucket b, Stream @out, int streamNumber)
        {
            this.b = b;
            this.@out = @out;
            b.dataLength = 0;
            this.streamNumber = streamNumber;
            pcfb = b.GetPCFB();
        }

        private void Check()
        {
            lock (b)
            {
                if (closed) throw new IOException("Already closed!");
                if (streamNumber != b.lastOutputStream) throw new InvalidOperationException("Writing to old stream in " + b.GetName());
            }
        }

        public override void WriteByte(byte v)
        {
            Check();
            int toWrite = pcfb.Encipher(v);
            lock (b)
            {
                @out.WriteByte((byte)toWrite);
                b.dataLength++;
            }
        }

        public override void Write(byte[] buf, int offset, int length)
        {
            Check();
            if (length == 0) return;
            byte[] enc = buf[offset..(offset + length)];
            pcfb.BlockEncipher(enc, 0, enc.Length);
            lock (b)
            {
                @out.Write(enc, 0, enc.Length);
                b.dataLength += enc.Length;
            }
        }

        /// <summary>Pads with MersenneTwister output (seeded from the weak PRNG) up to the padded length.</summary>
        protected override void Dispose(bool disposing)
        {
            if (!disposing || closed) { base.Dispose(disposing); return; }
            try
            {
                JavaRandom random = MersenneTwister.CreateUnsynchronized(b.randomSeed);
                lock (b)
                {
                    if (streamNumber != b.lastOutputStream)
                    {
                        Logger.Normal(this, "Not padding out to length because have been superceded: " + b.GetName());
                        return;
                    }
                    long finalLength = b.PaddedLength();
                    long padding = finalLength - b.dataLength;
                    int sz = 65536;
                    if (padding < sz) sz = (int)padding;
                    var buf = new byte[sz];
                    long writtenPadding = 0;
                    while (writtenPadding < padding)
                    {
                        int left = (int)System.Math.Min(padding - writtenPadding, buf.Length);
                        random.NextBytes(buf);
                        @out.Write(buf, 0, left);
                        writtenPadding += left;
                    }
                }
            }
            finally
            {
                closed = true;
                @out.Flush();
                @out.Dispose();
                base.Dispose(disposing);
            }
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => !closed;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => @out.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    public Stream GetInputStream() => new BufferedStream(GetInputStreamUnbuffered(), 8192);

    public Stream GetInputStreamUnbuffered() => new PaddedEphemerallyEncryptedInputStream(this, bucket.GetInputStreamUnbuffered());

    private sealed class PaddedEphemerallyEncryptedInputStream : FilterInputStream
    {
        private readonly PaddedEphemerallyEncryptedBucket b;
        private readonly PCFBMode pcfb;
        private long ptr;

        internal PaddedEphemerallyEncryptedInputStream(PaddedEphemerallyEncryptedBucket b, Stream @in) : base(@in)
        {
            this.b = b;
            pcfb = b.GetPCFB();
        }

        public override int ReadByte()
        {
            if (ptr >= b.dataLength) return -1;
            int x = @in.ReadByte();
            if (x == -1) return x;
            ptr++;
            return pcfb.Decipher(x);
        }

        public override int Available() => System.Math.Max((int)System.Math.Min(b.dataLength - ptr, int.MaxValue), 0);

        public override int Read(byte[] buf, int offset, int length)
        {
            if (length + offset > buf.Length || offset < 0 || length < 0)
                throw new IndexOutOfRangeException("a=" + offset + ", b=" + length + ", length " + buf.Length);
            int x = Available();
            if (x <= 0) return 0;
            length = System.Math.Min(length, x);
            int readBytes = @in.Read(buf, offset, length);
            if (readBytes <= 0) return readBytes;
            ptr += readBytes;
            pcfb.BlockDecipher(buf, offset, readBytes);
            return readBytes;
        }
    }

    public long PaddedLength()
    {
        lock (this) return PaddedLength(dataLength, minPaddedSize);
    }

    public const int MIN_PADDED_SIZE = 1024;

    /// <summary>The next power of two times minPaddedSize that is at least dataLength.</summary>
    public static long PaddedLength(long dataLength, long minPaddedSize)
    {
        long size = dataLength;
        if (size < minPaddedSize) size = minPaddedSize;
        if (size == minPaddedSize) return size;
        long min = minPaddedSize;
        long max = minPaddedSize << 1;
        while (true)
        {
            if (max < 0) throw new InvalidOperationException("Impossible size: " + size + " - min=" + min + ", max=" + max);
            if (size < min) throw new InvalidOperationException("???");
            if (size >= min && size <= max)
            {
                if (logMINOR) Logger.Minor(typeof(PaddedEphemerallyEncryptedBucket), "Padded: " + max + " was: " + dataLength);
                return max;
            }
            min = max;
            max <<= 1;
        }
    }

    private Rijndael GetRijndael()
    {
        lock (this)
        {
            var aes = new Rijndael(256, 256);
            aes.Initialize(key);
            return aes;
        }
    }

    public PCFBMode GetPCFB()
    {
        Rijndael aes = GetRijndael();
        return iv != null ? PCFBMode.Create(aes, iv) : PCFBMode.Create(aes);
    }

    public string GetName() => "Encrypted:" + bucket.GetName();

    public override string ToString() => base.ToString() + ':' + bucket;

    public long Size()
    {
        lock (this) return dataLength;
    }

    public bool IsReadOnly() => readOnly;

    public void SetReadOnly() => readOnly = true;

    public IBucket GetUnderlying() => bucket;

    public void Free() => bucket.Free();

    public byte[] GetKey() => key;

    public IBucket CreateShadow()
    {
        IBucket newUnderlying = bucket.CreateShadow();
        return newUnderlying == null ? null : new PaddedEphemerallyEncryptedBucket(this, newUnderlying);
    }

    public void OnResume(ClientContext context)
    {
        randomSeed = new byte[32];
        context.fastWeakRandom.NextBytes(randomSeed);
        bucket.OnResume(context);
    }

    public const int MAGIC = 0x66c71fc9;
    internal const int VERSION = 1;

    public void StoreTo(DataOutputStream dos)
    {
        dos.WriteInt(MAGIC);
        dos.WriteInt(VERSION);
        dos.WriteInt(minPaddedSize);
        dos.Write(key);
        if (iv != null)
        {
            dos.WriteBoolean(true);
            dos.Write(iv);
        }
        else
        {
            dos.WriteBoolean(false);
        }
        dos.WriteLong(dataLength);
        dos.WriteBoolean(readOnly);
        bucket.StoreTo(dos);
    }

    protected internal PaddedEphemerallyEncryptedBucket(DataInputStream dis, FilenameGenerator fg, IPersistentFileTracker persistentFileTracker, MasterSecret masterKey)
    {
        int version = dis.ReadInt();
        if (version != VERSION) throw new StorageFormatException("Bad version");
        minPaddedSize = dis.ReadInt();
        key = new byte[32];
        dis.ReadFully(key);
        if (dis.ReadBoolean())
        {
            iv = new byte[32];
            dis.ReadFully(iv);
        }
        dataLength = dis.ReadLong();
        readOnly = dis.ReadBoolean();
        bucket = BucketTools.RestoreFrom(dis, fg, persistentFileTracker, masterKey);
    }
}
