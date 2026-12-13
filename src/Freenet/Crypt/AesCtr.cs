using System.Security.Cryptography;

namespace Freenet.Crypt;

/// <summary>
/// AES in CTR mode on the platform AES (what the Java node got from the JCA as
/// "AES/CTR/NOPADDING"): keystream block i is AES(IV + i), the 128-bit counter incremented
/// big-endian. Equivalent to <see cref="CTRBlockCipher"/> over Rijndael(256, 128), but uses
/// AES-NI.
/// </summary>
public sealed class AesCtr : IDisposable
{
    private readonly Aes aes;
    private readonly byte[] counter = new byte[16];
    private readonly byte[] keystream = new byte[16 * 64];
    private int keystreamPos;
    private int keystreamLen;

    public AesCtr(byte[] key, byte[] iv, int ivOffset)
    {
        aes = Aes.Create();
        aes.Key = key;
        Array.Copy(iv, ivOffset, counter, 0, 16);
    }

    private void Refill()
    {
        // Fill the buffer with consecutive counter blocks, then encrypt them all at once.
        for (int b = 0; b < keystream.Length; b += 16)
        {
            Array.Copy(counter, 0, keystream, b, 16);
            for (int i = 15; i >= 0; i--)
                if (++counter[i] != 0) break;
        }
        aes.EncryptEcb(keystream, keystream, PaddingMode.None);
        keystreamPos = 0;
        keystreamLen = keystream.Length;
    }

    /// <summary>Encrypts or decrypts (symmetric) length bytes.</summary>
    public void Process(byte[] input, int inOff, int length, byte[] output, int outOff)
    {
        while (length > 0)
        {
            if (keystreamPos == keystreamLen) Refill();
            int n = System.Math.Min(length, keystreamLen - keystreamPos);
            for (int i = 0; i < n; i++) output[outOff + i] = (byte)(input[inOff + i] ^ keystream[keystreamPos + i]);
            keystreamPos += n;
            inOff += n;
            outOff += n;
            length -= n;
        }
    }

    public void Dispose() => aes.Dispose();
}
