using System.Security.Cryptography;

namespace Freenet.Crypt;

/// <summary>
/// OCB mode as implemented by BouncyCastle 1.49 (copied into Freenet so the on-disk format of
/// the AEAD temp buckets never changes). Note the nonce handling: a 16-byte nonce keeps only the
/// top bit of its first byte (which the writer always clears), and shorter nonces are formatted as
/// in RFC 7253 with a 128-bit tag. Converted from freenet.crypt.OCBBlockCipher_v149.
/// </summary>
[Obsolete("Only for the existing AEAD stream format")]
public class OCBBlockCipher_v149
{
    private const int BLOCK_SIZE = 16;

    private readonly IBCBlockCipher hashCipher;
    private readonly IBCBlockCipher mainCipher;

    private bool forEncryption;
    private int macSize;
    private byte[] initialAssociatedText;

    private List<byte[]> L;
    private byte[] L_Asterisk, L_Dollar;
    private byte[] OffsetMAIN_0;

    private byte[] hashBlock, mainBlock;
    private int hashBlockPos, mainBlockPos;
    private long hashBlockCount, mainBlockCount;
    private byte[] OffsetHASH;
    private byte[] Sum;
    private byte[] OffsetMAIN;
    private byte[] Checksum;

    private byte[] macBlock;

    public OCBBlockCipher_v149(IBCBlockCipher hashCipher, IBCBlockCipher mainCipher)
    {
        if (hashCipher == null) throw new ArgumentException("'hashCipher' cannot be null");
        if (hashCipher.GetBlockSize() != BLOCK_SIZE) throw new ArgumentException("'hashCipher' must have a block size of " + BLOCK_SIZE);
        if (mainCipher == null) throw new ArgumentException("'mainCipher' cannot be null");
        if (mainCipher.GetBlockSize() != BLOCK_SIZE) throw new ArgumentException("'mainCipher' must have a block size of " + BLOCK_SIZE);
        if (hashCipher.GetAlgorithmName() != mainCipher.GetAlgorithmName())
            throw new ArgumentException("'hashCipher' and 'mainCipher' must be the same algorithm");
        this.hashCipher = hashCipher;
        this.mainCipher = mainCipher;
    }

    public IBCBlockCipher GetUnderlyingCipher() => mainCipher;

    public string GetAlgorithmName() => mainCipher.GetAlgorithmName() + "/OCB";

    /// <summary>Initialise (BouncyCastle's AEADParameters: key, MAC size in bits, nonce, optional associated text).</summary>
    public void Init(bool forEncryption, byte[] key, int macSizeBits, byte[] N, byte[] associatedText = null)
    {
        this.forEncryption = forEncryption;
        macBlock = null;
        initialAssociatedText = associatedText;
        if (macSizeBits < 64 || macSizeBits > 128 || macSizeBits % 8 != 0) throw new ArgumentException("Invalid value for MAC size: " + macSizeBits);
        macSize = macSizeBits / 8;

        hashBlock = new byte[16];
        mainBlock = new byte[forEncryption ? BLOCK_SIZE : BLOCK_SIZE + macSize];

        N ??= [];
        if (N.Length > 16 || (N.Length == 16 && (N[0] & 0x80) != 0))
            throw new ArgumentException("IV must be no more than 127 bits");

        hashCipher.Init(true, key);
        mainCipher.Init(forEncryption, key);

        L_Asterisk = new byte[16];
        hashCipher.ProcessBlock(L_Asterisk, 0, L_Asterisk, 0);
        L_Dollar = OCB_double(L_Asterisk);
        L = [OCB_double(L_Dollar)];

        var nonce = new byte[16];
        Array.Copy(N, 0, nonce, nonce.Length - N.Length, N.Length);
        if (N.Length == 16) nonce[0] &= 0x80;
        else nonce[15 - N.Length] = 1;

        int bottom = nonce[15] & 0x3F;

        var Ktop = new byte[16];
        nonce[15] &= 0xC0;
        hashCipher.ProcessBlock(nonce, 0, Ktop, 0);

        var Stretch = new byte[24];
        Array.Copy(Ktop, 0, Stretch, 0, 16);
        for (int i = 0; i < 8; ++i) Stretch[16 + i] = (byte)(Ktop[i] ^ Ktop[i + 1]);

        OffsetMAIN_0 = new byte[16];
        int bits = bottom % 8, bytes = bottom / 8;
        if (bits == 0)
        {
            Array.Copy(Stretch, bytes, OffsetMAIN_0, 0, 16);
        }
        else
        {
            for (int i = 0; i < 16; ++i)
            {
                int b1 = Stretch[bytes];
                int b2 = Stretch[++bytes];
                OffsetMAIN_0[i] = (byte)((b1 << bits) | (b2 >> (8 - bits)));
            }
        }

        hashBlockPos = 0;
        mainBlockPos = 0;
        hashBlockCount = 0;
        mainBlockCount = 0;
        OffsetHASH = new byte[16];
        Sum = new byte[16];
        OffsetMAIN = (byte[])OffsetMAIN_0.Clone();
        Checksum = new byte[16];

        if (initialAssociatedText != null) ProcessAADBytes(initialAssociatedText, 0, initialAssociatedText.Length);
    }

    public byte[] GetMac() => (byte[])macBlock?.Clone();

    public int GetOutputSize(int len)
    {
        int totalData = len + mainBlockPos;
        if (forEncryption) return totalData + macSize;
        return totalData < macSize ? 0 : totalData - macSize;
    }

    public int GetUpdateOutputSize(int len)
    {
        int totalData = len + mainBlockPos;
        if (!forEncryption)
        {
            if (totalData < macSize) return 0;
            totalData -= macSize;
        }
        return totalData - totalData % BLOCK_SIZE;
    }

    public void ProcessAADByte(byte input)
    {
        hashBlock[hashBlockPos] = input;
        if (++hashBlockPos == hashBlock.Length) ProcessHashBlock();
    }

    public void ProcessAADBytes(byte[] input, int off, int len)
    {
        for (int i = 0; i < len; ++i)
        {
            hashBlock[hashBlockPos] = input[off + i];
            if (++hashBlockPos == hashBlock.Length) ProcessHashBlock();
        }
    }

    public int ProcessByte(byte input, byte[] output, int outOff)
    {
        mainBlock[mainBlockPos] = input;
        if (++mainBlockPos == mainBlock.Length)
        {
            ProcessMainBlock(output, outOff);
            return BLOCK_SIZE;
        }
        return 0;
    }

    public int ProcessBytes(byte[] input, int inOff, int len, byte[] output, int outOff)
    {
        int resultLen = 0;
        for (int i = 0; i < len; ++i)
        {
            mainBlock[mainBlockPos] = input[inOff + i];
            if (++mainBlockPos == mainBlock.Length)
            {
                ProcessMainBlock(output, outOff + resultLen);
                resultLen += BLOCK_SIZE;
            }
        }
        return resultLen;
    }

    public int DoFinal(byte[] output, int outOff)
    {
        byte[] tag = null;
        if (!forEncryption)
        {
            if (mainBlockPos < macSize) throw new InvalidCipherTextException("data too short");
            mainBlockPos -= macSize;
            tag = new byte[macSize];
            Array.Copy(mainBlock, mainBlockPos, tag, 0, macSize);
        }

        if (hashBlockPos > 0)
        {
            OCB_extend(hashBlock, hashBlockPos);
            UpdateHASH(L_Asterisk);
        }

        if (mainBlockPos > 0)
        {
            if (forEncryption)
            {
                OCB_extend(mainBlock, mainBlockPos);
                Xor(Checksum, mainBlock);
            }
            Xor(OffsetMAIN, L_Asterisk);
            var Pad = new byte[16];
            hashCipher.ProcessBlock(OffsetMAIN, 0, Pad, 0);
            Xor(mainBlock, Pad);
            Array.Copy(mainBlock, 0, output, outOff, mainBlockPos);
            if (!forEncryption)
            {
                OCB_extend(mainBlock, mainBlockPos);
                Xor(Checksum, mainBlock);
            }
        }

        Xor(Checksum, OffsetMAIN);
        Xor(Checksum, L_Dollar);
        hashCipher.ProcessBlock(Checksum, 0, Checksum, 0);
        Xor(Checksum, Sum);

        macBlock = new byte[macSize];
        Array.Copy(Checksum, 0, macBlock, 0, macSize);

        int resultLen = mainBlockPos;
        if (forEncryption)
        {
            Array.Copy(macBlock, 0, output, outOff + resultLen, macSize);
            resultLen += macSize;
        }
        else if (!CryptographicOperations.FixedTimeEquals(macBlock, tag))
        {
            throw new InvalidCipherTextException("mac check in OCB failed");
        }

        Reset(false);
        return resultLen;
    }

    public void Reset() => Reset(true);

    protected static void Clear(byte[] bs)
    {
        if (bs != null) Array.Clear(bs);
    }

    protected byte[] GetLSub(int n)
    {
        while (n >= L.Count) L.Add(OCB_double(L[^1]));
        return L[n];
    }

    protected void ProcessHashBlock()
    {
        UpdateHASH(GetLSub(OCB_ntz(++hashBlockCount)));
        hashBlockPos = 0;
    }

    protected void ProcessMainBlock(byte[] output, int outOff)
    {
        if (forEncryption)
        {
            Xor(Checksum, mainBlock);
            mainBlockPos = 0;
        }
        Xor(OffsetMAIN, GetLSub(OCB_ntz(++mainBlockCount)));
        Xor(mainBlock, OffsetMAIN);
        mainCipher.ProcessBlock(mainBlock, 0, mainBlock, 0);
        Xor(mainBlock, OffsetMAIN);
        Array.Copy(mainBlock, 0, output, outOff, 16);
        if (!forEncryption)
        {
            Xor(Checksum, mainBlock);
            Array.Copy(mainBlock, BLOCK_SIZE, mainBlock, 0, macSize);
            mainBlockPos = macSize;
        }
    }

    protected void Reset(bool clearMac)
    {
        hashCipher.Reset();
        mainCipher.Reset();
        Clear(hashBlock);
        Clear(mainBlock);
        hashBlockPos = 0;
        mainBlockPos = 0;
        hashBlockCount = 0;
        mainBlockCount = 0;
        Clear(OffsetHASH);
        Clear(Sum);
        Array.Copy(OffsetMAIN_0, 0, OffsetMAIN, 0, 16);
        Clear(Checksum);
        if (clearMac) macBlock = null;
        if (initialAssociatedText != null) ProcessAADBytes(initialAssociatedText, 0, initialAssociatedText.Length);
    }

    protected void UpdateHASH(byte[] LSub)
    {
        Xor(OffsetHASH, LSub);
        Xor(hashBlock, OffsetHASH);
        hashCipher.ProcessBlock(hashBlock, 0, hashBlock, 0);
        Xor(Sum, hashBlock);
    }

    protected static byte[] OCB_double(byte[] block)
    {
        var result = new byte[16];
        int carry = ShiftLeft(block, result);
        // XOR 0x87 into the last byte only if a bit was carried out (constant time).
        result[15] ^= (byte)(0x87 >> ((1 - carry) << 3));
        return result;
    }

    protected static void OCB_extend(byte[] block, int pos)
    {
        block[pos] = 0x80;
        while (++pos < 16) block[pos] = 0;
    }

    protected static int OCB_ntz(long x)
    {
        if (x == 0) return 64;
        return System.Numerics.BitOperations.TrailingZeroCount(x);
    }

    protected static int ShiftLeft(byte[] block, byte[] output)
    {
        int i = 16;
        int bit = 0;
        while (--i >= 0)
        {
            int b = block[i];
            output[i] = (byte)((b << 1) | bit);
            bit = (b >> 7) & 1;
        }
        return bit;
    }

    protected static void Xor(byte[] block, byte[] val)
    {
        for (int i = 15; i >= 0; --i) block[i] ^= val[i];
    }
}
