using System.Security.Cryptography;

namespace Freenet.Crypt;

/// <summary>BouncyCastle's InvalidCipherTextException (bad MAC or truncated ciphertext).</summary>
public class InvalidCipherTextException : Exception
{
    public InvalidCipherTextException(string message) : base(message) { }
}

/// <summary>
/// The subset of BouncyCastle's org.bouncycastle.crypto.BlockCipher used by Freenet (the raw
/// block cipher underneath the OCB mode). Not to be confused with Freenet's own
/// <see cref="IBlockCipher"/>.
/// </summary>
public interface IBCBlockCipher
{
    /// <summary>Initialise with a raw key (BouncyCastle's KeyParameter).</summary>
    void Init(bool forEncryption, byte[] key);

    string GetAlgorithmName();

    int GetBlockSize();

    /// <summary>Process one block. in and out may be the same array.</summary>
    int ProcessBlock(byte[] @in, int inOff, byte[] @out, int outOff);

    void Reset();
}

/// <summary>Block ciphers for the AEAD streams. Converted from freenet.crypt.BlockCiphers.</summary>
internal static class BlockCiphers
{
    /// <summary>A new, uninitialised AES block cipher (AES-NI accelerated through .NET, like Java's JCE path).</summary>
    public static IBCBlockCipher Aes() => new AesEcbBlockCipher();

    /// <summary>AES/ECB/NoPadding on single blocks. Equivalent to BouncyCastle's AESEngine (algorithm name "AES").</summary>
    internal sealed class AesEcbBlockCipher : IBCBlockCipher
    {
        private ICryptoTransform transform;
        private readonly byte[] buf = new byte[16];

        public void Init(bool forEncryption, byte[] key)
        {
            if (key == null || !(key.Length == 16 || key.Length == 24 || key.Length == 32))
                throw new ArgumentException("Key length not 128/192/256 bits.");
            using var aes = System.Security.Cryptography.Aes.Create();
            aes.Mode = CipherMode.ECB;
            aes.Padding = PaddingMode.None;
            aes.Key = key;
            transform?.Dispose();
            transform = forEncryption ? aes.CreateEncryptor() : aes.CreateDecryptor();
        }

        public string GetAlgorithmName() => "AES";

        public int GetBlockSize() => 16;

        public int ProcessBlock(byte[] @in, int inOff, byte[] @out, int outOff)
        {
            if (transform == null) throw new InvalidOperationException("AES engine not initialised");
            // OCB passes in == out; go through a temp buffer as the Java JCE wrapper did.
            transform.TransformBlock(@in, inOff, 16, buf, 0);
            Buffer.BlockCopy(buf, 0, @out, outOff, 16);
            return 16;
        }

        public void Reset() => Array.Clear(buf);
    }
}
