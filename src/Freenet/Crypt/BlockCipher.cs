namespace Freenet.Crypt;

/// <summary>Defines the interface that must be implemented by symmetric block ciphers used in Freenet. Converted from freenet.crypt.BlockCipher.</summary>
public interface IBlockCipher
{
    /// <summary>Initializes the cipher context with the given key. This might entail performing pre-encryption calculation of subkeys, S-Boxes, etc.</summary>
    void Initialize(byte[] key);

    /// <summary>Returns the key size, in bits, of the given block-cipher.</summary>
    int GetKeySize();

    /// <summary>Returns the block size, in bits, of the given block-cipher.</summary>
    int GetBlockSize();

    /// <summary>Enciphers the contents of block where block must be equal to getBlockSize()/8. The result is placed in result.</summary>
    void Encipher(byte[] block, byte[] result);

    /// <summary>Deciphers the contents of block where block must be equal to getBlockSize()/8. The result is placed in result.</summary>
    void Decipher(byte[] block, byte[] result);
}

/// <summary>Converted from freenet.crypt.UnsupportedCipherException.</summary>
public class UnsupportedCipherException : Exception
{
    public UnsupportedCipherException() { }
    public UnsupportedCipherException(string s) : base(s) { }
}
