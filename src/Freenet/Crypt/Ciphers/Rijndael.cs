using Freenet.Compat;
using Freenet.Support;

namespace Freenet.Crypt.Ciphers;

/// <summary>
/// Interfaces with the Rijndael (AES candidate) implementation. 128/192/256-bit keys and
/// 128/256-bit blocks. Converted from freenet.crypt.ciphers.Rijndael.
/// <para>
/// Java chose a JCA provider for AES/CTR by benchmark (SunJCE vs BouncyCastle). In .NET the
/// platform AES (AES-NI accelerated, always supports 256-bit keys) is the provider, so
/// <see cref="AesCtrProvider"/> is always available.
/// </para>
/// </summary>
public class Rijndael : IBlockCipher
{
    private object sessionKey;
    private readonly int keysize, blocksize;

    /// <summary>Name of the AES/CTR provider ("JCA provider" in Java); non-null means hardware/platform AES is used for CTR mode.</summary>
    public static readonly string AesCtrProvider = "System.Security.Cryptography";

    public static string GetProviderName() => AesCtrProvider;

    /// <summary>Create a Rijndael instance.</summary>
    /// <param name="keysize">The key size in bits: 128, 192 or 256.</param>
    /// <param name="blocksize">The block size in bits: 128 or 256.</param>
    /// <exception cref="UnsupportedCipherException">If the key or block size is not supported.</exception>
    public Rijndael(int keysize, int blocksize)
    {
        if (!(keysize == 128 || keysize == 192 || keysize == 256)) throw new UnsupportedCipherException("Invalid keysize");
        if (!(blocksize == 128 || blocksize == 256)) throw new UnsupportedCipherException("Invalid blocksize");
        this.keysize = keysize;
        this.blocksize = blocksize;
    }

    /// <summary>For Crypt.Util's static initialiser: 128-bit key and block.</summary>
    public Rijndael()
    {
        keysize = 128;
        blocksize = 128;
    }

    public int GetBlockSize() => blocksize;

    public int GetKeySize() => keysize;

    public void Initialize(byte[] key)
    {
        try
        {
            var nkey = new byte[keysize >> 3];
            Array.Copy(key, 0, nkey, 0, nkey.Length);
            sessionKey = Rijndael_Algorithm.MakeKey(nkey, blocksize / 8);
        }
        catch (InvalidKeyException e)
        {
            Console.Error.WriteLine(e);
            Logger.Error(this, "Invalid key");
        }
    }

    public void Encipher(byte[] block, byte[] result)
    {
        if (block.Length != blocksize / 8) throw new ArgumentException();
        Rijndael_Algorithm.BlockEncrypt(block, result, 0, sessionKey, blocksize / 8);
    }

    public void Decipher(byte[] block, byte[] result)
    {
        if (block.Length != blocksize / 8) throw new ArgumentException();
        Rijndael_Algorithm.BlockDecrypt(block, result, 0, sessionKey, blocksize / 8);
    }
}
