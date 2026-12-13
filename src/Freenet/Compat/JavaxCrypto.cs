using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace Freenet.Compat;

/// <summary>java.security.InvalidAlgorithmParameterException (bad IV or parameters).</summary>
public class InvalidAlgorithmParameterException : CryptographicException
{
    public InvalidAlgorithmParameterException(string message) : base(message) { }
}

/// <summary>javax.crypto.SecretKey.</summary>
public abstract class SecretKey
{
    public abstract string GetAlgorithm();
    public abstract byte[] GetEncoded();
    public virtual string GetFormat() => "RAW";
}

/// <summary>javax.crypto.spec.SecretKeySpec: raw key bytes plus an algorithm name; equality by value.</summary>
public sealed class SecretKeySpec : SecretKey, IEquatable<SecretKeySpec>
{
    private readonly byte[] key;
    private readonly string algorithm;

    public SecretKeySpec(byte[] key, string algorithm)
    {
        if (key == null || algorithm == null) throw new ArgumentException("Missing argument");
        if (key.Length == 0) throw new ArgumentException("Empty key");
        this.key = (byte[])key.Clone();
        this.algorithm = algorithm;
    }

    public SecretKeySpec(byte[] key, int offset, int len, string algorithm) : this(key.AsSpan(offset, len).ToArray(), algorithm) { }

    public override string GetAlgorithm() => algorithm;

    public override byte[] GetEncoded() => (byte[])key.Clone();

    public bool Equals(SecretKeySpec other) =>
        other != null && string.Equals(algorithm, other.algorithm, StringComparison.OrdinalIgnoreCase) &&
        CryptographicOperations.FixedTimeEquals(key, other.key);

    public override bool Equals(object obj) => obj is SecretKeySpec s && Equals(s);

    public override int GetHashCode()
    {
        // Same formula as Java's SecretKeySpec.hashCode().
        int retval = 0;
        for (int i = 1; i < key.Length; i++) retval += (sbyte)key[i] * i;
        return algorithm.Equals("TripleDES", StringComparison.OrdinalIgnoreCase)
            ? retval ^ Java.StringHashCode("desede")
            : retval ^ Java.StringHashCode(algorithm.ToLowerInvariant());
    }
}

/// <summary>javax.crypto.spec.IvParameterSpec.</summary>
public sealed class IvParameterSpec
{
    private readonly byte[] iv;

    public IvParameterSpec(byte[] iv) : this(iv, 0, iv.Length) { }

    public IvParameterSpec(byte[] iv, int offset, int len)
    {
        if (iv == null) throw new ArgumentException("IV missing");
        // Same checks and exception kinds as Java's IvParameterSpec.
        if (iv.Length - offset < len) throw new ArgumentException("IV buffer too short for given offset/length combination");
        if (len < 0) throw new IndexOutOfRangeException("len is negative");
        if (offset < 0) throw new IndexOutOfRangeException("offset is negative");
        this.iv = iv.AsSpan(offset, len).ToArray();
    }

    public byte[] GetIV() => (byte[])iv.Clone();
}

/// <summary>java.security.PublicKey (encoded as X.509 SubjectPublicKeyInfo).</summary>
public class PublicKey
{
    private readonly byte[] encoded;
    private readonly string algorithm;

    public PublicKey(byte[] x509Encoded, string algorithm = "EC")
    {
        encoded = x509Encoded;
        this.algorithm = algorithm;
    }

    public byte[] GetEncoded() => (byte[])encoded.Clone();
    public string GetAlgorithm() => algorithm;
    public string GetFormat() => "X.509";

    public override bool Equals(object obj) => obj is PublicKey k && encoded.AsSpan().SequenceEqual(k.encoded);
    public override int GetHashCode() => Java.ArraysHashCode(encoded);
}

/// <summary>java.security.PrivateKey (encoded as PKCS#8).</summary>
public class PrivateKey
{
    private readonly byte[] encoded;
    private readonly string algorithm;

    public PrivateKey(byte[] pkcs8Encoded, string algorithm = "EC")
    {
        encoded = pkcs8Encoded;
        this.algorithm = algorithm;
    }

    public byte[] GetEncoded() => (byte[])encoded.Clone();
    public string GetAlgorithm() => algorithm;
    public string GetFormat() => "PKCS#8";

    public override bool Equals(object obj) => obj is PrivateKey k && CryptographicOperations.FixedTimeEquals(encoded, k.encoded);
    public override int GetHashCode() => Java.ArraysHashCode(encoded);
}

/// <summary>java.security.KeyPair.</summary>
public sealed class KeyPair
{
    private readonly PublicKey pub;
    private readonly PrivateKey priv;

    public KeyPair(PublicKey publicKey, PrivateKey privateKey)
    {
        pub = publicKey;
        priv = privateKey;
    }

    public PublicKey GetPublic() => pub;
    public PrivateKey GetPrivate() => priv;
}

/// <summary>
/// javax.crypto.Cipher for the transformations Freenet uses: "AES/CTR/NOPADDING" (128-bit
/// big-endian counter, as in the JCE), "AES/ECB/NOPADDING", and BouncyCastle's "CHACHA"
/// (Bernstein's original ChaCha20: 64-bit nonce, 64-bit block counter).
/// </summary>
public sealed class Cipher
{
    public const int ENCRYPT_MODE = 1;
    public const int DECRYPT_MODE = 2;

    private enum Kind { AesCtr, AesEcb, ChaCha }

    private readonly Kind kind;
    private readonly string transformation;
    private int mode;
    private Aes aes;
    private byte[] counter;
    private readonly byte[] keystream = new byte[64];
    private int ksPos;
    private int ksLen;
    private uint[] chachaState;

    private Cipher(Kind kind, string transformation)
    {
        this.kind = kind;
        this.transformation = transformation;
    }

    public static Cipher GetInstance(string transformation) => GetInstance(transformation, (object)null);

    /// <summary>The provider argument is accepted for source compatibility and ignored.</summary>
    public static Cipher GetInstance(string transformation, object provider) => transformation.ToUpperInvariant() switch
    {
        "AES/CTR/NOPADDING" => new Cipher(Kind.AesCtr, transformation),
        "AES/ECB/NOPADDING" or "AES" => new Cipher(Kind.AesEcb, transformation),
        "CHACHA" => new Cipher(Kind.ChaCha, transformation),
        _ => throw new ArgumentException("Cannot find any provider supporting " + transformation),
    };

    public string GetAlgorithm() => transformation;

    public int GetBlockSize() => kind == Kind.ChaCha ? 0 : 16;

    public void Init(int opmode, SecretKey key) => Init(opmode, key, null);

    public void Init(int opmode, SecretKey key, IvParameterSpec iv)
    {
        mode = opmode;
        byte[] k = key.GetEncoded();
        switch (kind)
        {
            case Kind.AesCtr:
                if (iv == null) throw new InvalidAlgorithmParameterException("IV required for CTR mode");
                aes?.Dispose();
                aes = Aes.Create();
                aes.Key = k;
                counter = iv.GetIV();
                if (counter.Length != 16) throw new InvalidAlgorithmParameterException("Wrong IV length: must be 16 bytes long");
                ksPos = ksLen = 0;
                break;
            case Kind.AesEcb:
                aes?.Dispose();
                aes = Aes.Create();
                aes.Key = k;
                break;
            case Kind.ChaCha:
                if (iv == null) throw new InvalidAlgorithmParameterException("ChaCha requires exactly 8 bytes of IV");
                chachaState = ChaChaInit(k, iv.GetIV());
                ksPos = ksLen = 0;
                break;
        }
    }

    public byte[] Update(byte[] input) => Update(input, 0, input.Length);

    public byte[] Update(byte[] input, int off, int len)
    {
        var o = new byte[len];
        Update(input, off, len, o, 0);
        return o;
    }

    public int Update(byte[] input, int off, int len, byte[] output, int outOff)
    {
        if (output.Length - outOff < len) throw new ArgumentException("ShortBufferException: output buffer too short");
        if (kind == Kind.AesEcb)
        {
            if (len % 16 != 0) throw new CryptographicException("Input length not multiple of 16 bytes");
            byte[] r = mode == ENCRYPT_MODE
                ? aes.EncryptEcb(input.AsSpan(off, len), PaddingMode.None)
                : aes.DecryptEcb(input.AsSpan(off, len), PaddingMode.None);
            r.CopyTo(output, outOff);
            return r.Length;
        }
        // Stream modes: input may alias output.
        for (int i = 0; i < len; i++)
        {
            if (ksPos == ksLen) RefillKeystream();
            output[outOff + i] = (byte)(input[off + i] ^ keystream[ksPos++]);
        }
        return len;
    }

    /// <summary>Process the remaining bytes of input into output (advancing both positions).</summary>
    public int Update(ByteBuffer input, ByteBuffer output)
    {
        int n = input.Remaining();
        if (output.Remaining() < n) throw new ArgumentException("ShortBufferException");
        var inBuf = new byte[n];
        input.Get(inBuf);
        var outBuf = new byte[n];
        int done = Update(inBuf, 0, n, outBuf, 0);
        output.Put(outBuf, 0, done);
        return done;
    }

    public byte[] DoFinal() => [];
    public byte[] DoFinal(byte[] input) => Update(input);
    public byte[] DoFinal(byte[] input, int off, int len) => Update(input, off, len);
    public int DoFinal(byte[] input, int off, int len, byte[] output, int outOff) => Update(input, off, len, output, outOff);
    public int DoFinal(byte[] output, int outOff) => 0;

    private void RefillKeystream()
    {
        if (kind == Kind.AesCtr)
        {
            aes.EncryptEcb(counter, keystream.AsSpan(0, 16), PaddingMode.None);
            for (int j = 15; j >= 0 && ++counter[j] == 0; j--) { }
            ksLen = 16;
        }
        else
        {
            ChaChaBlock(chachaState, keystream);
            if (++chachaState[12] == 0) ++chachaState[13];
            ksLen = 64;
        }
        ksPos = 0;
    }

    private static readonly uint[] Sigma = { 0x61707865, 0x3320646e, 0x79622d32, 0x6b206574 }; // "expand 32-byte k"
    private static readonly uint[] Tau = { 0x61707865, 0x3120646e, 0x79622d36, 0x6b206574 }; // "expand 16-byte k"

    internal static uint[] ChaChaInit(byte[] key, byte[] iv)
    {
        if (key.Length != 16 && key.Length != 32) throw new InvalidKeyException("ChaCha requires 128 bit or 256 bit key");
        if (iv.Length != 8) throw new InvalidAlgorithmParameterException("ChaCha requires exactly 8 bytes of IV");
        var s = new uint[16];
        uint[] c = key.Length == 32 ? Sigma : Tau;
        Array.Copy(c, s, 4);
        for (int i = 0; i < 4; i++) s[4 + i] = BinaryPrimitives.ReadUInt32LittleEndian(key.AsSpan(i * 4));
        for (int i = 0; i < 4; i++) s[8 + i] = BinaryPrimitives.ReadUInt32LittleEndian(key.AsSpan(key.Length - 16 + i * 4));
        s[12] = 0;
        s[13] = 0;
        s[14] = BinaryPrimitives.ReadUInt32LittleEndian(iv.AsSpan(0));
        s[15] = BinaryPrimitives.ReadUInt32LittleEndian(iv.AsSpan(4));
        return s;
    }

    internal static void ChaChaBlock(uint[] input, byte[] output)
    {
        Span<uint> x = stackalloc uint[16];
        for (int i = 0; i < 16; i++) x[i] = input[i];
        for (int i = 0; i < 10; i++)
        {
            QR(x, 0, 4, 8, 12); QR(x, 1, 5, 9, 13); QR(x, 2, 6, 10, 14); QR(x, 3, 7, 11, 15);
            QR(x, 0, 5, 10, 15); QR(x, 1, 6, 11, 12); QR(x, 2, 7, 8, 13); QR(x, 3, 4, 9, 14);
        }
        for (int i = 0; i < 16; i++) BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(i * 4), x[i] + input[i]);
    }

    private static void QR(Span<uint> x, int a, int b, int c, int d)
    {
        x[a] += x[b]; x[d] = BitOperations.RotateLeft(x[d] ^ x[a], 16);
        x[c] += x[d]; x[b] = BitOperations.RotateLeft(x[b] ^ x[c], 12);
        x[a] += x[b]; x[d] = BitOperations.RotateLeft(x[d] ^ x[a], 8);
        x[c] += x[d]; x[b] = BitOperations.RotateLeft(x[b] ^ x[c], 7);
    }
}

/// <summary>
/// javax.crypto.Mac for "HmacSHA256", "HmacSHA384", "HmacSHA512" and BouncyCastle's
/// "POLY1305-AES" (key = clamped r (16 bytes) || AES key (16 bytes), 16-byte nonce).
/// </summary>
public sealed class Mac
{
    private readonly string algorithm;
    private IncrementalHash hmac;
    private MemoryStream polyData;
    private byte[] polyKey, polyNonce;

    private Mac(string algorithm)
    {
        this.algorithm = algorithm;
    }

    public static Mac GetInstance(string algorithm) => algorithm.ToUpperInvariant() switch
    {
        "HMACSHA256" or "HMACSHA384" or "HMACSHA512" or "POLY1305-AES" => new Mac(algorithm),
        _ => throw new ArgumentException("Algorithm " + algorithm + " not available"),
    };

    public string GetAlgorithm() => algorithm;

    public int GetMacLength() => algorithm.ToUpperInvariant() switch
    {
        "HMACSHA256" => 32,
        "HMACSHA384" => 48,
        "HMACSHA512" => 64,
        _ => 16,
    };

    public void Init(SecretKey key) => Init(key, null);

    public void Init(SecretKey key, IvParameterSpec iv)
    {
        if (key == null) throw new InvalidKeyException("Missing key");
        byte[] k = key.GetEncoded();
        switch (algorithm.ToUpperInvariant())
        {
            case "HMACSHA256": hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, k); break;
            case "HMACSHA384": hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA384, k); break;
            case "HMACSHA512": hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA512, k); break;
            default:
                if (k.Length != 32) throw new InvalidKeyException("Poly1305 key must be 256 bits.");
                if (iv == null || iv.GetIV().Length != 16) throw new InvalidAlgorithmParameterException("Poly1305-AES requires a 128 bit IV.");
                Poly1305KeyGenerator.CheckKey(k);
                polyKey = k;
                polyNonce = iv.GetIV();
                polyData = new MemoryStream();
                break;
        }
    }

    public void Update(byte input) => Update(new[] { input }, 0, 1);

    public void Update(byte[] input) => Update(input, 0, input.Length);

    public void Update(byte[] input, int off, int len)
    {
        if (hmac != null) hmac.AppendData(input, off, len);
        else polyData.Write(input, off, len);
    }

    public void Update(ByteBuffer input)
    {
        if (input == null) throw new ArgumentException("Buffer must not be null");
        var b = new byte[input.Remaining()];
        input.Get(b);
        Update(b);
    }

    public byte[] DoFinal()
    {
        if (hmac != null) return hmac.GetHashAndReset();
        byte[] tag = Poly1305Aes(polyKey, polyNonce, polyData.ToArray());
        polyData.SetLength(0);
        return tag;
    }

    public byte[] DoFinal(byte[] input)
    {
        Update(input);
        return DoFinal();
    }

    public void Reset()
    {
        if (hmac != null) hmac.GetHashAndReset();
        else polyData?.SetLength(0);
    }

    private static readonly BigInteger P1305 = (BigInteger.One << 130) - 5;

    private static byte[] Poly1305Aes(byte[] key, byte[] nonce, byte[] msg)
    {
        // r = key[0..15] (clamped), s = AES_{key[16..31]}(nonce)
        var r = new BigInteger(key.AsSpan(0, 16), isUnsigned: true, isBigEndian: false);
        byte[] sBytes;
        using (var aes = Aes.Create())
        {
            aes.Key = key.AsSpan(16, 16).ToArray();
            sBytes = aes.EncryptEcb(nonce, PaddingMode.None);
        }
        var s = new BigInteger(sBytes, isUnsigned: true, isBigEndian: false);
        BigInteger h = BigInteger.Zero;
        for (int i = 0; i < msg.Length; i += 16)
        {
            int n = System.Math.Min(16, msg.Length - i);
            var block = new byte[n + 1];
            Array.Copy(msg, i, block, 0, n);
            block[n] = 1;
            var c = new BigInteger(block, isUnsigned: true, isBigEndian: false);
            h = (h + c) * r % P1305;
        }
        BigInteger tag = (h + s) & ((BigInteger.One << 128) - 1);
        var outBytes = new byte[16];
        byte[] t = tag.ToByteArray(isUnsigned: true, isBigEndian: false);
        Array.Copy(t, outBytes, System.Math.Min(16, t.Length));
        return outBytes;
    }
}

/// <summary>BouncyCastle's Poly1305KeyGenerator: generates and checks clamped Poly1305-AES keys (r first, AES key second).</summary>
public static class Poly1305KeyGenerator
{
    private const byte R_MASK_LOW_2 = 0xFC;
    private const byte R_MASK_HIGH_4 = 0x0F;

    public static byte[] GenerateKey()
    {
        byte[] key = RandomNumberGenerator.GetBytes(32);
        Clamp(key);
        return key;
    }

    /// <summary>Modifies an existing 32 byte key value to comply with the requirements of the Poly1305 key.</summary>
    public static void Clamp(byte[] key)
    {
        if (key.Length != 32) throw new ArgumentException("Poly1305 key must be 256 bits.");
        key[3] &= R_MASK_HIGH_4;
        key[7] &= R_MASK_HIGH_4;
        key[11] &= R_MASK_HIGH_4;
        key[15] &= R_MASK_HIGH_4;
        key[4] &= R_MASK_LOW_2;
        key[8] &= R_MASK_LOW_2;
        key[12] &= R_MASK_LOW_2;
    }

    /// <summary>Checks a 32 byte key for compliance with the Poly1305 key requirements.</summary>
    /// <exception cref="ArgumentException">If the key is invalid.</exception>
    public static void CheckKey(byte[] key)
    {
        if (key.Length != 32) throw new ArgumentException("Poly1305 key must be 256 bits.");
        CheckMask(key[3], R_MASK_HIGH_4);
        CheckMask(key[7], R_MASK_HIGH_4);
        CheckMask(key[11], R_MASK_HIGH_4);
        CheckMask(key[15], R_MASK_HIGH_4);
        CheckMask(key[4], R_MASK_LOW_2);
        CheckMask(key[8], R_MASK_LOW_2);
        CheckMask(key[12], R_MASK_LOW_2);
    }

    private static void CheckMask(byte b, byte mask)
    {
        if ((b & ~mask) != 0) throw new ArgumentException("Invalid format for r portion of Poly1305 key.");
    }
}
