using Freenet.Compat;
using Freenet.Node;
using Freenet.Support;

namespace Freenet.Crypt;

/// <summary>Base for the converted Java crypto enums (name/ordinal semantics).</summary>

/// <summary>Converted from freenet.crypt.UnsupportedTypeException (extends IllegalArgumentException).</summary>
public class UnsupportedTypeException : ArgumentException
{
    public UnsupportedTypeException(object type, string s)
        : base("Unsupported " + Loader.DotNetToJavaName(type.GetType()) + " " + type + " used. " + s) { }

    public UnsupportedTypeException(object type) : this(type, "") { }
}

/// <summary>Keys and IVs used by Freenet's symmetric crypto. Converted from freenet.crypt.KeyType.</summary>
public sealed class KeyType : JavaEnum<KeyType>
{
    public static readonly KeyType Rijndael128 = new(0, nameof(Rijndael128), "RIJNDAEL", 128);
    public static readonly KeyType Rijndael256 = new(1, nameof(Rijndael256), "RIJNDAEL", 256);
    public static readonly KeyType AES128 = new(2, nameof(AES128), "AES", 128);
    public static readonly KeyType AES256 = new(3, nameof(AES256), "AES", 256);
    public static readonly KeyType HMACSHA256 = new(4, nameof(HMACSHA256), "HMACSHA256", 256);
    public static readonly KeyType HMACSHA384 = new(5, nameof(HMACSHA384), "HMACSHA384", 384);
    public static readonly KeyType HMACSHA512 = new(6, nameof(HMACSHA512), "HMACSHA512", 512);
    public static readonly KeyType POLY1305AES = new(7, nameof(POLY1305AES), "POLY1305-AES", 256, 128);
    public static readonly KeyType ChaCha128 = new(8, nameof(ChaCha128), "CHACHA", 128, 64);
    public static readonly KeyType ChaCha256 = new(9, nameof(ChaCha256), "CHACHA", 256, 64);

    private static readonly KeyType[] all = [Rijndael128, Rijndael256, AES128, AES256, HMACSHA256, HMACSHA384, HMACSHA512, POLY1305AES, ChaCha128, ChaCha256];

    public readonly string alg;
    /// <summary>Key size in bits.</summary>
    public readonly int keySize;
    /// <summary>IV size in bits.</summary>
    public readonly int ivSize;

    private KeyType(int ordinal, string name, string alg, int keySize) : this(ordinal, name, alg, keySize, keySize) { }

    private KeyType(int ordinal, string name, string alg, int keySize, int ivSize) : base(ordinal, name)
    {
        this.alg = alg;
        this.keySize = keySize;
        this.ivSize = ivSize;
    }

    public static KeyType[] Values() => (KeyType[])all.Clone();

    public static KeyType ValueOf(string name) => all.FirstOrDefault(k => k.Name() == name) ?? throw new ArgumentException("No enum constant KeyType." + name);
}

/// <summary>Asymmetric key pair types. Converted from freenet.crypt.KeyPairType.</summary>
public sealed class KeyPairType : JavaEnum<KeyPairType>
{
    [Obsolete] public static readonly KeyPairType DSA = new(0, nameof(DSA), "DSA", "DSA", 128);
    public static readonly KeyPairType ECP256 = new(1, nameof(ECP256), "EC", "secp256r1", 91);
    public static readonly KeyPairType ECP384 = new(2, nameof(ECP384), "EC", "secp384r1", 120);
    public static readonly KeyPairType ECP521 = new(3, nameof(ECP521), "EC", "secp521r1", 158);

    private static readonly KeyPairType[] all = [DSA, ECP256, ECP384, ECP521];

    public readonly string alg;
    public readonly string specName;
    public readonly int modulusSize;

    private KeyPairType(int ordinal, string name, string alg, string specName, int modulusSize) : base(ordinal, name)
    {
        this.alg = alg;
        this.specName = specName;
        this.modulusSize = modulusSize;
    }

    internal System.Security.Cryptography.ECCurve Curve => specName switch
    {
        "secp256r1" => System.Security.Cryptography.ECCurve.NamedCurves.nistP256,
        "secp384r1" => System.Security.Cryptography.ECCurve.NamedCurves.nistP384,
        "secp521r1" => System.Security.Cryptography.ECCurve.NamedCurves.nistP521,
        _ => throw new UnsupportedTypeException(this),
    };

    public static KeyPairType[] Values() => (KeyPairType[])all.Clone();
}

/// <summary>MAC algorithms. Converted from freenet.crypt.MACType.</summary>
public sealed class MACType : JavaEnum<MACType>
{
    public static readonly MACType HMACSHA256 = new(0, nameof(HMACSHA256), 1, "HmacSHA256", -1, KeyType.HMACSHA256);
    public static readonly MACType HMACSHA384 = new(1, nameof(HMACSHA384), 2, "HmacSHA384", -1, KeyType.HMACSHA384);
    public static readonly MACType HMACSHA512 = new(2, nameof(HMACSHA512), 2, "HmacSHA512", -1, KeyType.HMACSHA512);
    public static readonly MACType Poly1305AES = new(3, nameof(Poly1305AES), 2, "POLY1305-AES", 16, KeyType.POLY1305AES);

    private static readonly MACType[] all = [HMACSHA256, HMACSHA384, HMACSHA512, Poly1305AES];

    public readonly int bitmask;
    public readonly string mac;
    /// <summary>IV length in bytes, or -1 if the MAC takes no IV.</summary>
    public readonly int ivlen;
    public readonly KeyType keyType;

    private MACType(int ordinal, string name, int bitmask, string mac, int ivlen, KeyType type) : base(ordinal, name)
    {
        this.bitmask = bitmask;
        this.mac = mac;
        this.ivlen = ivlen;
        keyType = type;
    }

    public static MACType[] Values() => (MACType[])all.Clone();

    /// <summary>Returns an instance of the MAC for this type.</summary>
    public Mac Get() => Mac.GetInstance(mac);
}

/// <summary>Encryption algorithms for CryptByteBuffer; the bitmasks are persisted. Converted from freenet.crypt.CryptByteBufferType.</summary>
public sealed class CryptByteBufferType : JavaEnum<CryptByteBufferType>
{
    [Obsolete] public static readonly CryptByteBufferType RijndaelECB = new(0, nameof(RijndaelECB), 1, KeyType.Rijndael256, null, null, false);
    [Obsolete] public static readonly CryptByteBufferType RijndaelECB128 = new(1, nameof(RijndaelECB128), 2, KeyType.Rijndael256, 128, null, false);
    [Obsolete] public static readonly CryptByteBufferType RijndaelPCFB = new(2, nameof(RijndaelPCFB), 8, KeyType.Rijndael256, null, 32, true);
    public static readonly CryptByteBufferType AESCTR = new(3, nameof(AESCTR), 16, KeyType.AES256, null, 16, true, "AES/CTR/NOPADDING");
    public static readonly CryptByteBufferType ChaCha128 = new(4, nameof(ChaCha128), 32, KeyType.ChaCha128, null, 8, true, "CHACHA");
    public static readonly CryptByteBufferType ChaCha256 = new(5, nameof(ChaCha256), 64, KeyType.ChaCha256, null, 8, true, "CHACHA");

    private static readonly CryptByteBufferType[] all = [RijndaelECB, RijndaelECB128, RijndaelPCFB, AESCTR, ChaCha128, ChaCha256];

    public readonly int bitmask;
    /// <summary>Block size in bits.</summary>
    public readonly int blockSize;
    /// <summary>IV size in bytes, or null if the type takes no IV.</summary>
    public readonly int? ivSize;
    public readonly string algName;
    public readonly string cipherName;
    public readonly KeyType keyType;
    public readonly bool isStreamCipher;

    private CryptByteBufferType(int ordinal, string name, int bitmask, KeyType keyType, int? blockSize, int? ivSize, bool isStreamCipher, string algName = null)
        : base(ordinal, name)
    {
        this.bitmask = bitmask;
        this.keyType = keyType;
        cipherName = keyType.alg;
        this.blockSize = blockSize ?? keyType.keySize;
        this.ivSize = ivSize;
        this.algName = algName ?? name;
        this.isStreamCipher = isStreamCipher;
    }

    public static CryptByteBufferType[] Values() => (CryptByteBufferType[])all.Clone();

    public static CryptByteBufferType ValueOf(string name) => all.FirstOrDefault(k => k.Name() == name) ?? throw new ArgumentException("No enum constant CryptByteBufferType." + name);

    public bool HasIV() => ivSize != null;
}

/// <summary>Key generation, conversion and derivation. Converted from freenet.crypt.KeyGenUtils.</summary>
public static class KeyGenUtils
{
    /// <summary>Generates a public/private key pair for the given (EC) type.</summary>
    public static KeyPair GenKeyPair(KeyPairType type)
    {
        if (type == KeyPairType.DSA) throw new UnsupportedTypeException(type);
        using var ec = System.Security.Cryptography.ECDsa.Create(type.Curve);
        return new KeyPair(new PublicKey(ec.ExportSubjectPublicKeyInfo()), new PrivateKey(ec.ExportPkcs8PrivateKey()));
    }

    /// <summary>Converts an X.509-encoded public key to a PublicKey.</summary>
    /// <exception cref="ArgumentException">If the key is bogus.</exception>
    public static PublicKey GetPublicKey(KeyPairType type, byte[] pub)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (type == KeyPairType.DSA) throw new UnsupportedTypeException(type);
        ArgumentNullException.ThrowIfNull(pub);
        try
        {
            using var ec = System.Security.Cryptography.ECDsa.Create();
            ec.ImportSubjectPublicKeyInfo(pub, out _);
            return new PublicKey(ec.ExportSubjectPublicKeyInfo());
        }
        catch (System.Security.Cryptography.CryptographicException e)
        {
            throw new ArgumentException(e.Message, e); // Indicates passed in key is bogus
        }
    }

    public static PublicKey GetPublicKey(KeyPairType type, ByteBuffer pub) => GetPublicKey(type, Fields.CopyToArray(pub));

    /// <summary>A KeyPair with only the public key.</summary>
    public static KeyPair GetPublicKeyPair(KeyPairType type, byte[] pub) => GetKeyPair(GetPublicKey(type, pub), null);

    public static KeyPair GetPublicKeyPair(KeyPairType type, ByteBuffer pub) => GetPublicKeyPair(type, Fields.CopyToArray(pub));

    /// <summary>Converts X.509 public and PKCS#8 private key bytes into a KeyPair.</summary>
    public static KeyPair GetKeyPair(KeyPairType type, byte[] pub, byte[] pri)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (type == KeyPairType.DSA) throw new UnsupportedTypeException(type);
        ArgumentNullException.ThrowIfNull(pri);
        PublicKey pubK = GetPublicKey(type, pub);
        try
        {
            using var ec = System.Security.Cryptography.ECDsa.Create();
            ec.ImportPkcs8PrivateKey(pri, out _);
            return GetKeyPair(pubK, new PrivateKey((byte[])pri.Clone()));
        }
        catch (System.Security.Cryptography.CryptographicException e)
        {
            throw new ArgumentException(e.Message, e);
        }
    }

    public static KeyPair GetKeyPair(KeyPairType type, ByteBuffer pub, ByteBuffer pri) =>
        GetKeyPair(type, Fields.CopyToArray(pub), Fields.CopyToArray(pri));

    public static KeyPair GetKeyPair(PublicKey pubK, PrivateKey privK) => new(pubK, privK);

    /// <summary>Generates a random secret key for the given type.</summary>
    public static SecretKey GenSecretKey(KeyType type)
    {
        byte[] k = type == KeyType.POLY1305AES ? Poly1305KeyGenerator.GenerateKey() : GenRandomBytes(type.keySize >> 3);
        return new SecretKeySpec(k, type.alg);
    }

    /// <summary>Wraps key bytes as a SecretKey of the given type (HMAC keys may be any length).</summary>
    public static SecretKey GetSecretKey(KeyType type, byte[] key)
    {
        if (!type.Name().StartsWith("HMAC", StringComparison.Ordinal) && key.Length != type.keySize >> 3)
            throw new ArgumentException("Key size does not match KeyType");
        return new SecretKeySpec(key, type.alg);
    }

    public static SecretKey GetSecretKey(KeyType type, ByteBuffer key) => GetSecretKey(type, Fields.CopyToArray(key));

    private static byte[] GenRandomBytes(int length)
    {
        var randBytes = new byte[length];
        NodeStarter.GetGlobalSecureRandom().NextBytes(randBytes);
        return randBytes;
    }

    /// <summary>Generates a random nonce of the given length.</summary>
    public static ByteBuffer GenNonce(int length) => ByteBuffer.Wrap(GenRandomBytes(length));

    /// <summary>Generates a random IV of the given length (bytes).</summary>
    public static IvParameterSpec GenIV(int length) => new(GenRandomBytes(length));

    public static IvParameterSpec GetIvParameterSpec(byte[] iv, int offset, int length) => new(iv, offset, length);

    public static IvParameterSpec GetIvParameterSpec(ByteBuffer iv) => new(Fields.CopyToArray(iv));

    /// <summary>
    /// HMAC-SHA512(kdfKey, javaClassName(c) + kdfString). The class name is the Java one
    /// (e.g. "freenet.crypt.MasterSecret"), so keys derived from an existing node's master
    /// secret are identical.
    /// </summary>
    private static ByteBuffer DeriveBytes(SecretKey kdfKey, Type c, string kdfString)
    {
        if (kdfString == null) throw new NullReferenceException();
        var kdf = new MessageAuthCode(MACType.HMACSHA512, kdfKey);
        return kdf.GenMac(Java.GetUtf8Bytes(Loader.DotNetToJavaName(c) + kdfString));
    }

    private static ByteBuffer DeriveBytesTruncated(SecretKey kdfKey, Type c, string kdfString, int len)
    {
        var key = new byte[len];
        DeriveBytes(kdfKey, c, kdfString).Get(key);
        return ByteBuffer.Wrap(key);
    }

    /// <summary>Derives a SecretKey of the given type from a KDF key, the calling class and a string.</summary>
    public static SecretKey DeriveSecretKey(SecretKey kdfKey, Type c, string kdfString, KeyType type) =>
        GetSecretKey(type, DeriveBytesTruncated(kdfKey, c, kdfString, type.keySize >> 3));

    /// <summary>Derives an IV of the given type's IV size from a KDF key, the calling class and a string.</summary>
    public static IvParameterSpec DeriveIvParameterSpec(SecretKey kdfKey, Type c, string kdfString, KeyType ivType) =>
        GetIvParameterSpec(DeriveBytesTruncated(kdfKey, c, kdfString, ivType.ivSize >> 3));
}

/// <summary>MACs over byte data (HMAC-SHA2 or Poly1305-AES). Converted from freenet.crypt.MessageAuthCode.</summary>
public sealed class MessageAuthCode
{
    private readonly MACType type;
    private readonly Mac mac;
    private readonly SecretKey key;
    private IvParameterSpec iv;

    private MessageAuthCode(MACType type, SecretKey key, bool genIV, IvParameterSpec iv)
    {
        this.type = type;
        mac = type.Get();
        this.key = key;
        if (type.ivlen != -1)
        {
            CheckPoly1305Key(key.GetEncoded());
            if (genIV) GenIV();
            else SetIV(iv);
            mac.Init(key, this.iv);
        }
        else
        {
            mac.Init(key);
        }
    }

    /// <summary>Creates an instance of MessageAuthCode that will use the specified algorithm and key.</summary>
    public MessageAuthCode(MACType type, SecretKey cryptoKey) : this(type, cryptoKey, false, null) { }

    public MessageAuthCode(MACType type, byte[] cryptoKey) : this(type, KeyGenUtils.GetSecretKey(type.keyType, cryptoKey)) { }

    public MessageAuthCode(MACType type, ByteBuffer cryptoKey) : this(type, Fields.CopyToArray(cryptoKey)) { }

    /// <summary>Creates an instance with a generated key (and IV if needed).</summary>
    public MessageAuthCode(MACType type) : this(type, KeyGenUtils.GenSecretKey(type.keyType), true, null) { }

    public MessageAuthCode(MACType type, SecretKey key, IvParameterSpec iv) : this(type, key, false, iv) { }

    public MessageAuthCode(MACType type, byte[] key, IvParameterSpec iv) : this(type, KeyGenUtils.GetSecretKey(type.keyType, key), iv) { }

    private void CheckPoly1305Key(byte[] encodedKey)
    {
        if (type != MACType.Poly1305AES) throw new UnsupportedTypeException(type);
        Poly1305KeyGenerator.CheckKey(encodedKey);
    }

    public void AddByte(byte input) => mac.Update(input);

    public void AddBytes(params byte[][] input)
    {
        foreach (byte[] b in input)
        {
            if (b == null) throw new NullReferenceException();
            mac.Update(b);
        }
    }

    public void AddBytes(ByteBuffer input) => mac.Update(input);

    public void AddBytes(byte[] input, int offset, int len)
    {
        if (input == null) throw new NullReferenceException();
        mac.Update(input, offset, len);
    }

    /// <summary>Generates the MAC of all the bytes in the buffer added with addBytes methods, then resets.</summary>
    public ByteBuffer GenMac() => ByteBuffer.Wrap(mac.DoFinal());

    /// <summary>Generates the MAC of only the specified bytes.</summary>
    public ByteBuffer GenMac(params byte[][] input)
    {
        mac.Reset();
        AddBytes(input);
        return GenMac();
    }

    public ByteBuffer GenMac(ByteBuffer input)
    {
        mac.Reset();
        AddBytes(input);
        return GenMac();
    }

    /// <summary>Constant-time comparison of two MACs.</summary>
    public static bool Verify(byte[] mac1, byte[] mac2)
    {
        if (ReferenceEquals(mac1, mac2)) return true;
        if (mac1 == null || mac2 == null) return false;
        return Compat.MessageDigest.IsEqual(mac1, mac2);
    }

    public static bool Verify(ByteBuffer mac1, ByteBuffer mac2) => Compat.MessageDigest.IsEqual(Fields.CopyToArray(mac1), Fields.CopyToArray(mac2));

    public bool VerifyData(byte[] otherMac, params byte[][] data) => Verify(Fields.CopyToArray(GenMac(data)), otherMac);

    public bool VerifyData(ByteBuffer otherMac, ByteBuffer data) => Verify(GenMac(data), otherMac);

    public SecretKey GetKey() => key;

    public IvParameterSpec GetIv()
    {
        if (type.ivlen == -1) throw new UnsupportedTypeException(type);
        return iv;
    }

    public void SetIV(IvParameterSpec iv)
    {
        if (type.ivlen == -1) throw new UnsupportedTypeException(type);
        this.iv = iv;
        mac.Init(key, iv);
    }

    public IvParameterSpec GenIV()
    {
        if (type.ivlen == -1) throw new UnsupportedTypeException(type);
        SetIV(KeyGenUtils.GenIV(type.ivlen));
        return iv;
    }
}

/// <summary>
/// Encrypts/decrypts byte data with a given algorithm, key and IV. Stream ciphers keep their state
/// between calls. Converted from freenet.crypt.CryptByteBuffer.
/// </summary>
public sealed class CryptByteBuffer
{
    private readonly CryptByteBufferType type;
    private readonly SecretKey key;
    private IvParameterSpec iv;
    private Cipher encryptCipher;
    private Cipher decryptCipher;
    private IBlockCipher blockCipher;
    private PCFBMode encryptPCFB;
    private PCFBMode decryptPCFB;

    public CryptByteBuffer(CryptByteBufferType type, SecretKey key, IvParameterSpec iv)
    {
        if (iv != null && !type.HasIV()) throw new UnsupportedTypeException(type, "This type does not take an IV.");
        this.type = type;
        this.key = key;
        if (iv != null) this.iv = iv;
        if (type.cipherName == "RIJNDAEL")
        {
            if (iv == null && type.HasIV()) this.iv = KeyGenUtils.GenIV(type.ivSize.Value);
            blockCipher = new Ciphers.Rijndael(type.keyType.keySize, type.blockSize);
            blockCipher.Initialize(key.GetEncoded());
            if (type == CryptByteBufferType.RijndaelPCFB)
            {
                encryptPCFB = PCFBMode.Create(blockCipher, this.iv.GetIV());
                decryptPCFB = PCFBMode.Create(blockCipher, this.iv.GetIV());
            }
        }
        else
        {
            encryptCipher = Cipher.GetInstance(type.algName);
            decryptCipher = Cipher.GetInstance(type.algName);
            if (this.iv == null && type.HasIV()) GenIV();
            else
            {
                encryptCipher.Init(Cipher.ENCRYPT_MODE, this.key, this.iv);
                decryptCipher.Init(Cipher.DECRYPT_MODE, this.key, this.iv);
            }
        }
    }

    /// <summary>Creates an instance that will generate its own IV if it requires one.</summary>
    public CryptByteBuffer(CryptByteBufferType type, SecretKey key) : this(type, key, (IvParameterSpec)null) { }

    public CryptByteBuffer(CryptByteBufferType type, byte[] key) : this(type, KeyGenUtils.GetSecretKey(type.keyType, key)) { }

    public CryptByteBuffer(CryptByteBufferType type, ByteBuffer key) : this(type, Fields.CopyToArray(key)) { }

    public CryptByteBuffer(CryptByteBufferType type, SecretKey key, byte[] iv, int offset)
        : this(type, key, new IvParameterSpec(iv, offset, type.ivSize ?? throw new UnsupportedTypeException(type, "This type does not take an IV."))) { }

    public CryptByteBuffer(CryptByteBufferType type, SecretKey key, byte[] iv) : this(type, key, iv, 0) { }

    public CryptByteBuffer(CryptByteBufferType type, SecretKey key, ByteBuffer iv) : this(type, key, Fields.CopyToArray(iv), 0) { }

    public CryptByteBuffer(CryptByteBufferType type, byte[] key, byte[] iv, int offset) : this(type, KeyGenUtils.GetSecretKey(type.keyType, key), iv, offset) { }

    public CryptByteBuffer(CryptByteBufferType type, byte[] key, byte[] iv) : this(type, key, iv, 0) { }

    public CryptByteBuffer(CryptByteBufferType type, ByteBuffer key, ByteBuffer iv) : this(type, Fields.CopyToArray(key), Fields.CopyToArray(iv), 0) { }

    private bool IsRijndael => type.cipherName == "RIJNDAEL";

    /// <summary>Encrypts the specified section of input into output (may be the same array, at the same offset).</summary>
    public void Encrypt(byte[] input, int offset, int len, byte[] output, int outputOffset)
    {
        if (offset + len > input.Length) throw new ArgumentException();
        if (ReferenceEquals(input, output) && offset != outputOffset)
        {
            byte[] temp = input[offset..(offset + len)];
            Encrypt(temp, 0, temp.Length);
            Array.Copy(temp, 0, output, outputOffset, len);
            return;
        }
        if (type == CryptByteBufferType.RijndaelPCFB)
        {
            Array.Copy(input, offset, output, outputOffset, len);
            encryptPCFB.BlockEncipher(output, outputOffset, len);
        }
        else if (IsRijndael)
        {
            if (offset == 0 && len == input.Length && outputOffset == 0 && len == output.Length)
                blockCipher.Encipher(input, output);
            else
            {
                var result = new byte[len];
                blockCipher.Encipher(input[offset..(offset + len)], result);
                Array.Copy(result, 0, output, outputOffset, len);
            }
        }
        else
        {
            int copied = encryptCipher.Update(input, offset, len, output, outputOffset);
            if (copied != len) throw new InvalidOperationException("Not a stream cipher???");
        }
    }

    public void Encrypt(byte[] input, int offset, int len) => Encrypt(input, offset, len, input, offset);

    public byte[] EncryptCopy(byte[] input, int offset, int len)
    {
        byte[] output = input[offset..(offset + len)];
        Encrypt(input, offset, len, output, 0);
        return output;
    }

    public byte[] EncryptCopy(byte[] input) => EncryptCopy(input, 0, input.Length);

    public ByteBuffer EncryptCopy(ByteBuffer input) =>
        ByteBuffer.Wrap(EncryptCopy(input.Array(), input.ArrayOffset() + input.Position(), input.Remaining()));

    /// <summary>Encrypts min(input.remaining, output.remaining) bytes from input to output, advancing both.</summary>
    public void Encrypt(ByteBuffer input, ByteBuffer output)
    {
        int moved = System.Math.Min(input.Remaining(), output.Remaining());
        Encrypt(input.Array(), input.ArrayOffset() + input.Position(), moved, output.Array(), output.ArrayOffset() + output.Position());
        input.Position(input.Position() + moved);
        output.Position(output.Position() + moved);
    }

    /// <summary>Decrypts the specified section of input into output (may be the same array, at the same offset).</summary>
    public void Decrypt(byte[] input, int offset, int len, byte[] output, int outputOffset)
    {
        if (offset + len > input.Length) throw new ArgumentException();
        if (ReferenceEquals(input, output) && offset != outputOffset)
        {
            byte[] temp = input[offset..(offset + len)];
            Decrypt(temp, 0, temp.Length);
            Array.Copy(temp, 0, output, outputOffset, len);
            return;
        }
        if (type == CryptByteBufferType.RijndaelPCFB)
        {
            Array.Copy(input, offset, output, outputOffset, len);
            decryptPCFB.BlockDecipher(output, outputOffset, len);
        }
        else if (IsRijndael)
        {
            if (offset == 0 && len == input.Length && outputOffset == 0 && len == output.Length)
                blockCipher.Decipher(input, output);
            else
            {
                var result = new byte[len];
                blockCipher.Decipher(input[offset..(offset + len)], result);
                Array.Copy(result, 0, output, outputOffset, len);
            }
        }
        else
        {
            int copied = decryptCipher.Update(input, offset, len, output, outputOffset);
            if (copied != len) throw new InvalidOperationException("Not a stream cipher???");
        }
    }

    public void Decrypt(byte[] input, int offset, int len) => Decrypt(input, offset, len, input, offset);

    public byte[] DecryptCopy(byte[] input, int offset, int len)
    {
        byte[] output = input[offset..(offset + len)];
        Decrypt(input, offset, len, output, 0);
        return output;
    }

    public byte[] DecryptCopy(byte[] input) => DecryptCopy(input, 0, input.Length);

    public ByteBuffer DecryptCopy(ByteBuffer input) =>
        ByteBuffer.Wrap(DecryptCopy(input.Array(), input.ArrayOffset() + input.Position(), input.Remaining()));

    public void Decrypt(ByteBuffer input, ByteBuffer output)
    {
        int moved = System.Math.Min(input.Remaining(), output.Remaining());
        Decrypt(input.Array(), input.ArrayOffset() + input.Position(), moved, output.Array(), output.ArrayOffset() + output.Position());
        input.Position(input.Position() + moved);
        output.Position(output.Position() + moved);
    }

    /// <summary>Changes the current IV (and resets the stream cipher state).</summary>
    public void SetIV(IvParameterSpec iv)
    {
        if (!type.HasIV()) throw new UnsupportedTypeException(type);
        this.iv = iv;
        encryptCipher.Init(Cipher.ENCRYPT_MODE, key, this.iv);
        decryptCipher.Init(Cipher.DECRYPT_MODE, key, this.iv);
    }

    /// <summary>Generates a new IV to be used and returns it.</summary>
    public IvParameterSpec GenIV()
    {
        if (!type.HasIV()) throw new UnsupportedTypeException(type);
        iv = KeyGenUtils.GenIV(type.ivSize.Value);
        encryptCipher.Init(Cipher.ENCRYPT_MODE, key, iv);
        decryptCipher.Init(Cipher.DECRYPT_MODE, key, iv);
        return iv;
    }

    public IvParameterSpec GetIV()
    {
        if (!type.HasIV()) throw new UnsupportedTypeException(type);
        return iv;
    }
}

/// <summary>
/// A master secret (512-bit HMAC-SHA512 key) from which keys and IVs are derived; used to
/// encrypt persistent temp files. Converted from freenet.crypt.MasterSecret.
/// </summary>
public sealed class MasterSecret : IEquatable<MasterSecret>
{
    private readonly SecretKey masterKey;

    public MasterSecret()
    {
        masterKey = KeyGenUtils.GenSecretKey(KeyType.HMACSHA512);
    }

    public MasterSecret(byte[] secret)
    {
        if (secret.Length != 64) throw new ArgumentException();
        masterKey = KeyGenUtils.GetSecretKey(KeyType.HMACSHA512, secret);
    }

    /// <summary>Derive a key of the given type; same result as the Java node for the same secret.</summary>
    public SecretKey DeriveKey(KeyType type) => KeyGenUtils.DeriveSecretKey(masterKey, GetType(), type.Name() + " key", type);

    /// <summary>Derive an IV of the given type's IV size.</summary>
    public IvParameterSpec DeriveIv(KeyType type) => KeyGenUtils.DeriveIvParameterSpec(masterKey, GetType(), type.Name() + " iv", type);

    public override int GetHashCode() => 31 + (masterKey?.GetHashCode() ?? 0);

    public bool Equals(MasterSecret other) => other != null && masterKey.Equals(other.masterKey);

    public override bool Equals(object obj) => ReferenceEquals(this, obj) || (obj is MasterSecret m && Equals(m));
}
