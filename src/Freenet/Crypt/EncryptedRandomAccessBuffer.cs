using System.Buffers.Binary;
using Freenet.Client.Async;
using Freenet.Compat;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.IO;

namespace Freenet.Crypt;

/// <summary>
/// BouncyCastle's ChaChaEngine as a SkippingStreamCipher: Bernstein's ChaCha20 (64-bit nonce,
/// 64-bit block counter) whose keystream position can be moved anywhere.
/// </summary>
public sealed class ChaChaEngine
{
    private uint[] state;
    private readonly byte[] keystream = new byte[64];
    private long loadedBlock = -1;
    private long position;

    /// <summary>Initialise with a 16- or 32-byte key and an 8-byte IV (for a stream cipher encryption and decryption are the same).</summary>
    public void Init(bool forEncryption, byte[] key, byte[] iv)
    {
        state = Cipher.ChaChaInit(key, iv);
        loadedBlock = -1;
        position = 0;
    }

    public string GetAlgorithmName() => "ChaCha20";

    public long GetPosition() => position;

    /// <summary>Move the position by numberOfBytes (may be negative). Returns the amount moved.</summary>
    public long Skip(long numberOfBytes)
    {
        long newPos = position + numberOfBytes;
        if (newPos < 0) throw new ArgumentException("attempt to skip before start of stream");
        position = newPos;
        return numberOfBytes;
    }

    public long SeekTo(long pos)
    {
        Reset();
        return Skip(pos);
    }

    public void Reset() => position = 0;

    public byte ReturnByte(byte input)
    {
        var o = new byte[1];
        ProcessBytes([input], 0, 1, o, 0);
        return o[0];
    }

    public int ProcessBytes(byte[] @in, int inOff, int len, byte[] @out, int outOff)
    {
        if (state == null) throw new InvalidOperationException("ChaCha20 not initialised");
        int i = 0;
        while (i < len)
        {
            long block = position >> 6;
            int idx = (int)(position & 63);
            if (block != loadedBlock)
            {
                state[12] = (uint)block;
                state[13] = (uint)((ulong)block >> 32);
                Cipher.ChaChaBlock(state, keystream);
                loadedBlock = block;
            }
            int n = System.Math.Min(64 - idx, len - i);
            for (int j = 0; j < n; j++) @out[outOff + i + j] = (byte)(@in[inOff + i + j] ^ keystream[idx + j]);
            i += n;
            position += n;
        }
        return len;
    }
}

/// <summary>Converted from freenet.crypt.EncryptedRandomAccessBufferType.</summary>
public sealed class EncryptedRandomAccessBufferType : JavaEnum<EncryptedRandomAccessBufferType>
{
    public static readonly EncryptedRandomAccessBufferType ChaCha128 = new(0, nameof(ChaCha128), 1, 12, CryptByteBufferType.ChaCha128, MACType.HMACSHA256, 32);
    public static readonly EncryptedRandomAccessBufferType ChaCha256 = new(1, nameof(ChaCha256), 2, 12, CryptByteBufferType.ChaCha256, MACType.HMACSHA256, 32);

    private static readonly EncryptedRandomAccessBufferType[] all = [ChaCha128, ChaCha256];

    public readonly int bitmask;
    /// <summary>Header length in bytes: IV + encrypted key + MAC + version + magic.</summary>
    public readonly int headerLen;
    public readonly CryptByteBufferType encryptType;
    public readonly KeyType encryptKey;
    public readonly MACType macType;
    public readonly KeyType macKey;
    public readonly int macLen;

    private EncryptedRandomAccessBufferType(int ordinal, string name, int bitmask, int magAndVerLen, CryptByteBufferType type, MACType macType, int macLen)
        : base(ordinal, name)
    {
        this.bitmask = bitmask;
        encryptType = type;
        encryptKey = type.keyType;
        this.macType = macType;
        macKey = macType.keyType;
        this.macLen = macLen;
        headerLen = magAndVerLen + (encryptKey.keySize >> 3) + (encryptKey.ivSize >> 3) + macLen;
    }

    public ChaChaEngine Get() => new();

    public static EncryptedRandomAccessBufferType[] Values() => (EncryptedRandomAccessBufferType[])all.Clone();

    public static EncryptedRandomAccessBufferType GetByBitmask(int val) => all.FirstOrDefault(t => t.bitmask == val);
}

/// <summary>
/// A RandomAccessBuffer encrypted with ChaCha under a random key, which is itself stored in a
/// header, encrypted under a key derived from the master secret and authenticated with HMAC.
/// The on-disk layout matches the Java implementation. Converted from freenet.crypt.EncryptedRandomAccessBuffer.
/// </summary>
public sealed class EncryptedRandomAccessBuffer : ILockableRandomAccessBuffer
{
    private readonly object readLock = new();
    private readonly object writeLock = new();
    private readonly EncryptedRandomAccessBufferType type;
    private readonly ILockableRandomAccessBuffer underlyingBuffer;

    private ChaChaEngine cipherRead;
    private ChaChaEngine cipherWrite;
    private SecretKey headerMacKey;
    private volatile bool isClosed;
    private SecretKey unencryptedBaseKey;
    private SecretKey headerEncKey;
    private byte[] headerEncIV;
    private int version;

    private const long END_MAGIC = 0x2c158a6c7772acd3L;
    private const int VERSION_AND_MAGIC_LENGTH = 12;

    /// <param name="newFile">True to create a new header (with a fresh random key); false to read and verify the existing one.</param>
    public EncryptedRandomAccessBuffer(EncryptedRandomAccessBufferType type, ILockableRandomAccessBuffer underlying, MasterSecret masterKey, bool newFile)
    {
        this.type = type;
        underlyingBuffer = underlying;
        Setup(masterKey, newFile);
    }

    private void Setup(MasterSecret masterSecret, bool newFile)
    {
        cipherRead = type.Get();
        cipherWrite = type.Get();
        headerEncKey = masterSecret.DeriveKey(type.encryptKey);
        headerMacKey = masterSecret.DeriveKey(type.macKey);

        if (underlyingBuffer.Size() < type.headerLen)
            throw new IOException("Underlying RandomAccessBuffer is not long enough to include the footer.");

        var header = new byte[VERSION_AND_MAGIC_LENGTH];
        underlyingBuffer.Pread(type.headerLen - VERSION_AND_MAGIC_LENGTH, header, 0, VERSION_AND_MAGIC_LENGTH);
        int readVersion = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(0));
        long magic = BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(4));

        if (!newFile && END_MAGIC != magic) throw new IOException("This is not an EncryptedRandomAccessBuffer!");

        version = type.bitmask;
        if (newFile)
        {
            headerEncIV = KeyGenUtils.GenIV(type.encryptType.ivSize.Value).GetIV();
            unencryptedBaseKey = KeyGenUtils.GenSecretKey(type.encryptKey);
            WriteHeader();
        }
        else
        {
            if (readVersion != version) throw new IOException("Version of the underlying RandomAccessBuffer is incompatible with this ERATType");
            if (!VerifyHeader()) throw new GeneralSecurityException("MAC is incorrect");
        }

        byte[] cipherKey, cipherIV;
        try
        {
            cipherKey = KeyGenUtils.DeriveSecretKey(unencryptedBaseKey, GetType(), KdfInput.underlyingKey, type.encryptKey).GetEncoded();
            cipherIV = KeyGenUtils.DeriveIvParameterSpec(unencryptedBaseKey, GetType(), KdfInput.underlyingIV, type.encryptKey).GetIV();
        }
        catch (InvalidKeyException e)
        {
            throw new InvalidOperationException("Must be a bug", e);
        }
        cipherRead.Init(false, cipherKey, cipherIV);
        cipherWrite.Init(true, cipherKey, cipherIV);
    }

    public long Size() => underlyingBuffer.Size() - type.headerLen;

    public void Pread(long fileOffset, byte[] buf, int bufOffset, int length)
    {
        if (isClosed) throw new IOException("This RandomAccessBuffer has already been closed. It can no longer be read from.");
        if (fileOffset < 0) throw new ArgumentException("Cannot read before zero");
        if (fileOffset + length > Size())
            throw new IOException("Cannot read after end: trying to read from " + fileOffset + " to " + (fileOffset + length) + " on block length " + Size());
        var cipherText = new byte[length];
        underlyingBuffer.Pread(fileOffset + type.headerLen, cipherText, 0, length);
        lock (readLock)
        {
            cipherRead.Skip(fileOffset - cipherRead.GetPosition());
            cipherRead.ProcessBytes(cipherText, 0, length, buf, bufOffset);
        }
    }

    public void Pwrite(long fileOffset, byte[] buf, int bufOffset, int length)
    {
        if (isClosed) throw new IOException("This RandomAccessBuffer has already been closed. It can no longer be written to.");
        if (fileOffset < 0) throw new ArgumentException("Cannot read before zero");
        if (fileOffset + length > Size())
            throw new IOException("Cannot write after end: trying to write from " + fileOffset + " to " + (fileOffset + length) + " on block length " + Size());
        var cipherText = new byte[length];
        lock (writeLock)
        {
            cipherWrite.Skip(fileOffset - cipherWrite.GetPosition());
            cipherWrite.ProcessBytes(buf, bufOffset, length, cipherText, 0);
        }
        underlyingBuffer.Pwrite(fileOffset + type.headerLen, cipherText, 0, length);
    }

    public void Close()
    {
        if (!isClosed)
        {
            isClosed = true;
            underlyingBuffer.Close();
        }
    }

    public void Free()
    {
        Close();
        underlyingBuffer.Free();
    }

    /// <summary>Header: IV | encrypted base key | HMAC(IV, base key, version) | version | END_MAGIC.</summary>
    private void WriteHeader()
    {
        if (isClosed) throw new IOException("This RandomAccessBuffer has already been closed. This should not happen.");
        var header = new byte[type.headerLen];
        int offset = 0;

        Array.Copy(headerEncIV, 0, header, offset, headerEncIV.Length);
        offset += headerEncIV.Length;

        byte[] encryptedKey;
        try
        {
            var crypt = new CryptByteBuffer(type.encryptType, headerEncKey, headerEncIV);
            encryptedKey = crypt.EncryptCopy(unencryptedBaseKey.GetEncoded());
        }
        catch (Exception e) when (e is InvalidKeyException or InvalidAlgorithmParameterException)
        {
            throw new GeneralSecurityException("Something went wrong with key generation. please report", e);
        }
        Array.Copy(encryptedKey, 0, header, offset, encryptedKey.Length);
        offset += encryptedKey.Length;

        var ver = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(ver, version);
        try
        {
            var mac = new MessageAuthCode(type.macType, headerMacKey);
            byte[] macResult = Fields.CopyToArray(mac.GenMac(headerEncIV, unencryptedBaseKey.GetEncoded(), ver));
            Array.Copy(macResult, 0, header, offset, macResult.Length);
            offset += macResult.Length;
        }
        catch (InvalidKeyException e)
        {
            throw new GeneralSecurityException("Something went wrong with key generation. please report", e);
        }

        Array.Copy(ver, 0, header, offset, ver.Length);
        offset += ver.Length;
        BinaryPrimitives.WriteInt64BigEndian(header.AsSpan(offset), END_MAGIC);

        underlyingBuffer.Pwrite(0, header, 0, header.Length);
    }

    private bool VerifyHeader()
    {
        if (isClosed) throw new IOException("This RandomAccessBuffer has already been closed. This should not happen.");
        var footer = new byte[type.headerLen - VERSION_AND_MAGIC_LENGTH];
        int offset = 0;
        underlyingBuffer.Pread(0, footer, offset, type.headerLen - VERSION_AND_MAGIC_LENGTH);

        headerEncIV = new byte[type.encryptType.ivSize.Value];
        Array.Copy(footer, offset, headerEncIV, 0, headerEncIV.Length);
        offset += headerEncIV.Length;

        int keySize = type.encryptKey.keySize >> 3;
        var encryptedKey = new byte[keySize];
        Array.Copy(footer, offset, encryptedKey, 0, keySize);
        offset += keySize;
        try
        {
            var crypt = new CryptByteBuffer(type.encryptType, headerEncKey, headerEncIV);
            unencryptedBaseKey = KeyGenUtils.GetSecretKey(type.encryptKey, crypt.DecryptCopy(encryptedKey));
        }
        catch (Exception e) when (e is InvalidKeyException or InvalidAlgorithmParameterException)
        {
            throw new IOException("Error reading encryption keys from header.");
        }

        var mac = new byte[type.macLen];
        Array.Copy(footer, offset, mac, 0, type.macLen);

        var ver = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(ver, version);

        var authcode = new MessageAuthCode(type.macType, headerMacKey);
        return authcode.VerifyData(mac, headerEncIV, unencryptedBaseKey.GetEncoded(), ver);
    }

    /// <summary>The KDF strings (the Java enum constant names).</summary>
    private static class KdfInput
    {
        public const string underlyingKey = "underlyingKey";
        public const string underlyingIV = "underlyingIV";
    }

    public RAFLock LockOpen() => underlyingBuffer.LockOpen();

    public const int MAGIC = 0x39ea94c2;

    public void OnResume(ClientContext context)
    {
        underlyingBuffer.OnResume(context);
        try
        {
            Setup(context.GetPersistentMasterSecret(), false);
        }
        catch (IOException e)
        {
            Logger.Error(this, "Disk I/O error resuming: " + e, e);
            throw new ResumeFailedException(e);
        }
        catch (System.Security.Cryptography.CryptographicException e)
        {
            Logger.Error(this, "Impossible security error resuming - maybe we lost a codec?: " + e, e);
            throw new ResumeFailedException(e);
        }
    }

    public void StoreTo(DataOutputStream dos)
    {
        dos.WriteInt(MAGIC);
        dos.WriteInt(type.bitmask);
        underlyingBuffer.StoreTo(dos);
    }

    public static ILockableRandomAccessBuffer Create(DataInputStream dis, FilenameGenerator fg, IPersistentFileTracker persistentFileTracker, MasterSecret masterKey)
    {
        EncryptedRandomAccessBufferType type = EncryptedRandomAccessBufferType.GetByBitmask(dis.ReadInt())
                                               ?? throw new StorageFormatException("Unknown EncryptedRandomAccessBufferType");
        ILockableRandomAccessBuffer underlying = BucketTools.RestoreRAFFrom(dis, fg, persistentFileTracker, masterKey);
        try
        {
            return new EncryptedRandomAccessBuffer(type, underlying, masterKey, false);
        }
        catch (System.Security.Cryptography.CryptographicException e)
        {
            Logger.Error(typeof(EncryptedRandomAccessBuffer), "Crypto error resuming: " + e, e);
            throw new ResumeFailedException(e);
        }
    }

    public override int GetHashCode()
    {
        const int prime = 31;
        int result = 1;
        result = prime * result + (type == null ? 0 : type.GetHashCode());
        result = prime * result + (underlyingBuffer == null ? 0 : underlyingBuffer.GetHashCode());
        return result;
    }

    public override bool Equals(object obj)
    {
        if (ReferenceEquals(this, obj)) return true;
        if (obj == null || GetType() != obj.GetType()) return false;
        var other = (EncryptedRandomAccessBuffer)obj;
        return type == other.type && underlyingBuffer.Equals(other.underlyingBuffer);
    }
}
