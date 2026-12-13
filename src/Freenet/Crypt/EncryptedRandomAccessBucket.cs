using System.Buffers.Binary;
using Freenet.Client.Async;
using Freenet.Compat;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.IO;

namespace Freenet.Crypt;

/// <summary>
/// A bucket stored in the same format as <see cref="EncryptedRandomAccessBuffer"/> (header then
/// ChaCha-encrypted data), written and read as streams. Converted from freenet.crypt.EncryptedRandomAccessBucket.
/// </summary>
public class EncryptedRandomAccessBucket : IRandomAccessBucket
{
    private readonly EncryptedRandomAccessBufferType type;
    private readonly IRandomAccessBucket underlying;
    private byte[] cipherKey, cipherIV;
    private SecretKey headerMacKey;
    private volatile bool isFreed;
    private SecretKey unencryptedBaseKey;
    private SecretKey headerEncKey;
    private byte[] headerEncIV;
    private int version;
    private MasterSecret masterKey;

    private const long END_MAGIC = 0x2c158a6c7772acd3L;
    private const int VERSION_AND_MAGIC_LENGTH = 12;

    public EncryptedRandomAccessBucket(EncryptedRandomAccessBufferType type, IRandomAccessBucket underlying, MasterSecret masterKey)
    {
        this.type = type;
        this.underlying = underlying;
        this.masterKey = masterKey;
        BaseSetup(masterKey);
    }

    private void BaseSetup(MasterSecret masterSecret)
    {
        headerEncKey = masterSecret.DeriveKey(type.encryptKey);
        headerMacKey = masterSecret.DeriveKey(type.macKey);
        version = type.bitmask;
    }

    private ChaChaEngine SetupWrite(Stream os)
    {
        headerEncIV = KeyGenUtils.GenIV(type.encryptType.ivSize.Value).GetIV();
        unencryptedBaseKey = KeyGenUtils.GenSecretKey(type.encryptKey);
        WriteHeader(os);
        SetupKeys();
        ChaChaEngine cipherWrite = type.Get();
        cipherWrite.Init(true, cipherKey, cipherIV);
        return cipherWrite;
    }

    private void WriteHeader(Stream os)
    {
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
        var mac = new MessageAuthCode(type.macType, headerMacKey);
        byte[] macResult = Fields.CopyToArray(mac.GenMac(headerEncIV, unencryptedBaseKey.GetEncoded(), ver));
        Array.Copy(macResult, 0, header, offset, macResult.Length);
        offset += macResult.Length;

        Array.Copy(ver, 0, header, offset, ver.Length);
        offset += ver.Length;
        BinaryPrimitives.WriteInt64BigEndian(header.AsSpan(offset), END_MAGIC);
        os.Write(header, 0, header.Length);
    }

    private ChaChaEngine SetupRead(Stream @is)
    {
        var fullHeader = new byte[type.headerLen];
        try
        {
            new DataInputStream(@is, leaveOpen: true).ReadFully(fullHeader);
        }
        catch (EOFException)
        {
            throw new IOException("Underlying RandomAccessBuffer is not long enough to include the footer.");
        }
        int readVersion = BinaryPrimitives.ReadInt32BigEndian(fullHeader.AsSpan(fullHeader.Length - VERSION_AND_MAGIC_LENGTH));
        long magic = BinaryPrimitives.ReadInt64BigEndian(fullHeader.AsSpan(fullHeader.Length - 8));
        if (END_MAGIC != magic) throw new IOException("This is not an EncryptedRandomAccessBuffer!");
        if (readVersion != version) throw new IOException("Version of the underlying RandomAccessBuffer is incompatible with this ERATType");
        if (!VerifyHeader(fullHeader)) throw new GeneralSecurityException("MAC is incorrect");
        SetupKeys();
        ChaChaEngine cipherRead = type.Get();
        cipherRead.Init(false, cipherKey, cipherIV);
        return cipherRead;
    }

    private bool VerifyHeader(byte[] fullHeader)
    {
        int offset = 0;
        headerEncIV = new byte[type.encryptType.ivSize.Value];
        Array.Copy(fullHeader, offset, headerEncIV, 0, headerEncIV.Length);
        offset += headerEncIV.Length;

        int keySize = type.encryptKey.keySize >> 3;
        var encryptedKey = new byte[keySize];
        Array.Copy(fullHeader, offset, encryptedKey, 0, keySize);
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
        Array.Copy(fullHeader, offset, mac, 0, type.macLen);
        var ver = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(ver, version);
        var authcode = new MessageAuthCode(type.macType, headerMacKey);
        return authcode.VerifyData(mac, headerEncIV, unencryptedBaseKey.GetEncoded(), ver);
    }

    /// <summary>The data keys are derived exactly as EncryptedRandomAccessBuffer derives them (its class name is part of the KDF input).</summary>
    private void SetupKeys()
    {
        cipherKey = KeyGenUtils.DeriveSecretKey(unencryptedBaseKey, typeof(EncryptedRandomAccessBuffer), "underlyingKey", type.encryptKey).GetEncoded();
        cipherIV = KeyGenUtils.DeriveIvParameterSpec(unencryptedBaseKey, typeof(EncryptedRandomAccessBuffer), "underlyingIV", type.encryptKey).GetIV();
    }

    private sealed class MyOutputStream : FilterOutputStream
    {
        private readonly ChaChaEngine cipherWrite;

        internal MyOutputStream(Stream @out, ChaChaEngine cipher) : base(@out)
        {
            cipherWrite = cipher;
        }

        public override void WriteByte(byte x) => Write([x], 0, 1);

        public override void Write(byte[] buf, int offset, int length)
        {
            var ciphertext = new byte[length];
            cipherWrite.ProcessBytes(buf, offset, length, ciphertext, 0);
            @out.Write(ciphertext, 0, length);
        }
    }

    public Stream GetOutputStreamUnbuffered()
    {
        if (isFreed) throw new IOException("This RandomAccessBuffer has already been closed. This should not happen.");
        Stream uos = underlying.GetOutputStreamUnbuffered();
        try
        {
            return new MyOutputStream(uos, SetupWrite(uos));
        }
        catch (GeneralSecurityException e)
        {
            Logger.Error(this, "Unable to create encrypted bucket: " + e, e);
            throw new IOException(e.Message, e);
        }
    }

    private sealed class MyInputStream : FilterInputStream
    {
        private readonly ChaChaEngine cipherRead;

        internal MyInputStream(Stream @in, ChaChaEngine cipher) : base(@in)
        {
            cipherRead = cipher;
        }

        public override int ReadByte()
        {
            var buf = new byte[1];
            return Read(buf, 0, 1) > 0 ? buf[0] : -1;
        }

        public override int Read(byte[] buf, int offset, int length)
        {
            int readBytes = @in.Read(buf, offset, length);
            if (readBytes <= 0) return readBytes;
            cipherRead.ProcessBytes(buf, offset, readBytes, buf, offset);
            return readBytes;
        }
    }

    public Stream GetInputStreamUnbuffered()
    {
        if (Size() == 0) return new NullInputStream();
        if (isFreed) throw new IOException("This RandomAccessBuffer has already been closed. This should not happen.");
        Stream @is = underlying.GetInputStreamUnbuffered();
        try
        {
            return new MyInputStream(@is, SetupRead(@is));
        }
        catch (GeneralSecurityException e)
        {
            Logger.Error(this, "Unable to read encrypted bucket: " + e, e);
            throw new IOException(e.Message, e);
        }
    }

    public string GetName() => Loader.DotNetToJavaName(GetType()) + ":" + underlying.GetName();

    public long Size()
    {
        long size = underlying.Size();
        return size == 0 ? 0 : size - type.headerLen;
    }

    public bool IsReadOnly() => underlying.IsReadOnly();

    public void SetReadOnly() => underlying.SetReadOnly();

    public void Free()
    {
        if (isFreed) return;
        isFreed = true;
        underlying.Free();
    }

    public IRandomAccessBucket CreateShadow()
    {
        IRandomAccessBucket copy = underlying.CreateShadow();
        return new EncryptedRandomAccessBucket(type, copy, masterKey);
    }

    IBucket IBucket.CreateShadow() => CreateShadow();

    public ILockableRandomAccessBuffer ToRandomAccessBuffer()
    {
        if (underlying.Size() < type.headerLen) throw new IOException("Converting empty bucket");
        underlying.SetReadOnly();
        ILockableRandomAccessBuffer r = underlying.ToRandomAccessBuffer();
        try
        {
            return new EncryptedRandomAccessBuffer(type, r, masterKey, false);
        }
        catch (GeneralSecurityException e)
        {
            Logger.Error(this, "Unable to convert encrypted bucket: " + e, e);
            throw new IOException(e.Message, e);
        }
    }

    public Stream GetOutputStream() => new BufferedStream(GetOutputStreamUnbuffered(), 8192);

    public Stream GetInputStream() => new BufferedStream(GetInputStreamUnbuffered(), 8192);

    public void OnResume(ClientContext context)
    {
        underlying.OnResume(context);
        masterKey = context.GetPersistentMasterSecret();
        BaseSetup(masterKey);
    }

    public const int MAGIC = unchecked((int)0xd8ba4c7e);

    public void StoreTo(DataOutputStream dos)
    {
        dos.WriteInt(MAGIC);
        dos.WriteInt(type.bitmask);
        underlying.StoreTo(dos);
    }

    public EncryptedRandomAccessBucket(DataInputStream dis, FilenameGenerator fg, IPersistentFileTracker persistentFileTracker, MasterSecret masterKey2)
    {
        type = EncryptedRandomAccessBufferType.GetByBitmask(dis.ReadInt()) ?? throw new ResumeFailedException("Unknown EncryptedRandomAccessBucket type");
        underlying = BucketTools.RestoreFrom(dis, fg, persistentFileTracker, masterKey2) as IRandomAccessBucket
                     ?? throw new StorageFormatException("Underlying bucket is not random access");
        // Java only ran baseSetup here, leaving masterKey null until onResume (so CreateShadow and
        // ToRandomAccessBuffer failed on a freshly restored bucket); keeping it is harmless.
        masterKey = masterKey2;
        BaseSetup(masterKey2);
    }

    public override int GetHashCode()
    {
        const int prime = 31;
        int result = 1;
        result = prime * result + type.GetHashCode();
        result = prime * result + underlying.GetHashCode();
        return result;
    }

    public override bool Equals(object obj)
    {
        if (ReferenceEquals(this, obj)) return true;
        if (obj == null || GetType() != obj.GetType()) return false;
        var other = (EncryptedRandomAccessBucket)obj;
        return type == other.type && underlying.Equals(other.underlying);
    }

    public IRandomAccessBucket GetUnderlying() => underlying;
}
