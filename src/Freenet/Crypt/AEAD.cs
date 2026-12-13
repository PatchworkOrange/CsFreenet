using Freenet.Client.Async;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Support.Api;
using Freenet.Support.IO;

#pragma warning disable CS0618 // OCBBlockCipher_v149 is obsolete except for exactly this format.

namespace Freenet.Crypt;

/// <summary>The AEAD MAC did not verify (the data was corrupted or tampered with). Converted from freenet.crypt.AEADVerificationFailedException.</summary>
public class AEADVerificationFailedException : IOException
{
}

/// <summary>
/// Encrypts and authenticates a stream with AES-OCB: writes the 16-byte nonce, then the
/// ciphertext, then a 16-byte MAC on close. Converted from freenet.crypt.AEADOutputStream.
/// </summary>
public class AEADOutputStream : FilterOutputStream
{
    private readonly OCBBlockCipher_v149 cipher;

    public AEADOutputStream(Stream os, byte[] key, byte[] nonce, IBCBlockCipher hashCipher, IBCBlockCipher mainCipher) : base(os)
    {
        os.Write(nonce, 0, nonce.Length);
        cipher = new OCBBlockCipher_v149(hashCipher, mainCipher);
        cipher.Init(true, key, MAC_SIZE_BITS, nonce);
    }

    public override void WriteByte(byte b) => Write([b], 0, 1);

    public override void Write(byte[] buf, int offset, int length)
    {
        var output = new byte[cipher.GetUpdateOutputSize(length)];
        cipher.ProcessBytes(buf, offset, length, output, 0);
        @out.Write(output, 0, output.Length);
    }

    private bool closed;

    protected override void Dispose(bool disposing)
    {
        if (!disposing || closed) return;
        closed = true;
        var output = new byte[cipher.GetOutputSize(0)];
        try
        {
            cipher.DoFinal(output, 0);
        }
        catch (InvalidCipherTextException e)
        {
            throw new InvalidOperationException("Impossible: " + e);
        }
        @out.Write(output, 0, output.Length);
        @out.Dispose();
    }

    internal const int MAC_SIZE_BITS = 128;
    internal const int MAC_SIZE_BYTES = MAC_SIZE_BITS / 8;
    internal const int AES_BLOCK_SIZE = 16;

    /// <summary>The bytes added by encryption: the nonce plus the MAC.</summary>
    public const int AES_OVERHEAD = AES_BLOCK_SIZE + MAC_SIZE_BYTES;

    public static AEADOutputStream CreateAES(Stream os, byte[] key, JavaSecureRandom random) => InnerCreateAES(os, key, random);

    internal static AEADOutputStream InnerCreateAES(Stream os, byte[] key, JavaRandom random)
    {
        IBCBlockCipher mainCipher = BlockCiphers.Aes();
        IBCBlockCipher hashCipher = BlockCiphers.Aes();
        var nonce = new byte[mainCipher.GetBlockSize()];
        random.NextBytes(nonce);
        nonce[0] &= 0x7F;
        return new AEADOutputStream(os, key, nonce, hashCipher, mainCipher);
    }

    public override string ToString() => "AEADOutputStream:" + @out;
}

/// <summary>
/// Decrypts and verifies a stream written by <see cref="AEADOutputStream"/>. The MAC is checked
/// at end of stream (or on close); a mismatch throws <see cref="AEADVerificationFailedException"/>.
/// Converted from freenet.crypt.AEADInputStream.
/// </summary>
public class AEADInputStream : FilterInputStream
{
    private const int MAC_SIZE_BITS = AEADOutputStream.MAC_SIZE_BITS;
    private readonly OCBBlockCipher_v149 cipher;
    private bool finished;
    private bool closed;

    public AEADInputStream(Stream @is, byte[] key, IBCBlockCipher hashCipher, IBCBlockCipher mainCipher) : base(@is)
    {
        var nonce = new byte[mainCipher.GetBlockSize()];
        new DataInputStream(@is, leaveOpen: true).ReadFully(nonce);
        cipher = new OCBBlockCipher_v149(hashCipher, mainCipher);
        cipher.Init(false, key, MAC_SIZE_BITS, nonce);
        excess = new byte[mainCipher.GetBlockSize()];
        excessEnd = 0;
        excessPtr = 0;
    }

    public int GetIVSize() => cipher.GetUnderlyingCipher().GetBlockSize() / 8;

    private readonly byte[] excess;
    private int excessEnd;
    private int excessPtr;

    public override int ReadByte()
    {
        var buf = new byte[1];
        int length = Read(buf, 0, 1);
        return length > 0 ? buf[0] : -1;
    }

    public override int Read(byte[] buf, int offset, int length)
    {
        while (true)
        {
            if (length <= 0) return 0;
            if (excessEnd != 0)
            {
                int n = System.Math.Min(length, excessEnd - excessPtr);
                if (n > 0)
                {
                    Array.Copy(excess, excessPtr, buf, offset, n);
                    excessPtr += n;
                    if (excessEnd == excessPtr)
                    {
                        excessEnd = 0;
                        excessPtr = 0;
                    }
                    return n;
                }
            }
            if (finished) return 0;
            var temp = new byte[length];
            int read = @in.Read(temp, 0, length);
            if (read <= 0)
            {
                // End of the underlying stream: verify the MAC and flush the final partial block.
                try
                {
                    excessEnd = cipher.DoFinal(excess, 0);
                }
                catch (InvalidCipherTextException)
                {
                    throw new AEADVerificationFailedException();
                }
                finished = true;
                if (excessEnd > 0) continue;
                return 0;
            }
            int outLength = cipher.GetUpdateOutputSize(read);
            if (outLength > length)
            {
                var outputTemp = new byte[outLength];
                cipher.ProcessBytes(temp, 0, read, outputTemp, 0);
                Array.Copy(outputTemp, 0, buf, offset, length);
                excessEnd = outLength - length;
                Array.Copy(outputTemp, length, excess, 0, excessEnd);
                return length;
            }
            int decryptedBytes = cipher.ProcessBytes(temp, 0, read, buf, offset);
            if (decryptedBytes > 0) return decryptedBytes;
            // Not a full block yet: read more. (Java returned to the loop the same way.)
        }
    }

    public override int Available()
    {
        int e = excessEnd - excessPtr;
        if (e > 0) return e;
        if (finished) return 0;
        return base.Available();
    }

    public override long Skip(long n)
    {
        long skipped = 0;
        var temp = new byte[excess.Length];
        while (n > 0)
        {
            int excessLeft = excessEnd - excessPtr;
            if (excessLeft > 0)
            {
                if (n < excessLeft)
                {
                    excessPtr += (int)n;
                    return skipped + n;
                }
                n -= excessLeft;
                skipped += excessLeft;
                excessEnd = 0;
                excessPtr = 0;
                continue;
            }
            int read = Read(temp, 0, (int)System.Math.Min(n, temp.Length));
            if (read <= 0) return skipped;
            skipped += read;
            n -= read;
        }
        return skipped;
    }

    /// <summary>Closing reads (and verifies) the rest of the stream, so the MAC is always checked.</summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing && !closed)
        {
            closed = true;
            try
            {
                if (!finished) Skip(long.MaxValue);
            }
            finally
            {
                @in.Dispose();
            }
        }
    }

    public static AEADInputStream CreateAES(Stream @is, byte[] key)
    {
        IBCBlockCipher mainCipher = BlockCiphers.Aes();
        IBCBlockCipher hashCipher = BlockCiphers.Aes();
        return new AEADInputStream(@is, key, hashCipher, mainCipher);
    }
}

/// <summary>A bucket encrypted with AES-OCB (AEAD streams). Converted from freenet.crypt.AEADCryptBucket.</summary>
public class AEADCryptBucket : IBucket
{
    private readonly IBucket underlying;
    private readonly byte[] key;
    private volatile bool readOnly;

    internal const int OVERHEAD = AEADOutputStream.AES_OVERHEAD;

    public AEADCryptBucket(IBucket underlying, byte[] key)
    {
        this.underlying = underlying;
        this.key = (byte[])key.Clone();
    }

    protected AEADCryptBucket() { }

    public Stream GetOutputStream() => new BufferedStream(GetOutputStreamUnbuffered(), 8192);

    public Stream GetOutputStreamUnbuffered()
    {
        if (readOnly) throw new IOException("Read only");
        Stream os = underlying.GetOutputStreamUnbuffered();
        return AEADOutputStream.CreateAES(os, key, NodeStarter.GetGlobalSecureRandom());
    }

    public Stream GetInputStream() => new BufferedStream(GetInputStreamUnbuffered(), 8192);

    public Stream GetInputStreamUnbuffered()
    {
        Stream @is = underlying.GetInputStreamUnbuffered();
        return AEADInputStream.CreateAES(@is, key);
    }

    public string GetName() => "AEADEncrypted:" + underlying.GetName();

    public long Size() => underlying.Size() - OVERHEAD;

    public bool IsReadOnly() => readOnly;

    public void SetReadOnly() => readOnly = true;

    public void Free() => underlying.Free();

    public IBucket CreateShadow()
    {
        IBucket undershadow = underlying.CreateShadow();
        var ret = new AEADCryptBucket(undershadow, key);
        ret.SetReadOnly();
        return ret;
    }

    public void OnResume(ClientContext context) => underlying.OnResume(context);

    public const int MAGIC = unchecked((int)0xb25b32d6);
    internal const int VERSION = 1;

    public void StoreTo(DataOutputStream dos)
    {
        dos.WriteInt(MAGIC);
        dos.WriteInt(VERSION);
        dos.WriteByte(key.Length);
        dos.Write(key);
        dos.WriteBoolean(readOnly);
        underlying.StoreTo(dos);
    }

    public AEADCryptBucket(DataInputStream dis, FilenameGenerator fg, IPersistentFileTracker persistentFileTracker, MasterSecret masterKey)
    {
        int version = dis.ReadInt();
        if (version != VERSION) throw new StorageFormatException("Unknown version " + version);
        int keyLength = dis.ReadSByte();
        if (keyLength < 0 || !(keyLength == 16 || keyLength == 24 || keyLength == 32))
            throw new StorageFormatException("Unknown key length " + keyLength); // FIXME validate this in a more permanent way
        key = new byte[keyLength];
        dis.ReadFully(key);
        readOnly = dis.ReadBoolean();
        underlying = BucketTools.RestoreFrom(dis, fg, persistentFileTracker, masterKey);
    }
}
