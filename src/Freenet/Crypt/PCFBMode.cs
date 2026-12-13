namespace Freenet.Crypt;

/// <summary>
/// Control mechanism for the Periodic Cipher Feed Back mode. This is a CFB variant used
/// apparently by a number of programs, including PGP. Converted from freenet.crypt.PCFBMode.
/// <para>Thread safety: no; use one instance per stream.</para>
/// </summary>
public class PCFBMode
{
    /// <summary>The underlying block cipher.</summary>
    protected readonly IBlockCipher c;

    /// <summary>The register, with which data is XOR'ed.</summary>
    protected readonly byte[] feedback_register;

    /// <summary>When this reaches the end of the register, it is refilled.</summary>
    protected int registerPointer;

    [Obsolete]
    public static PCFBMode Create(IBlockCipher c) => new(c);

    public static PCFBMode Create(IBlockCipher c, byte[] iv) => Create(c, iv, 0);

    public static PCFBMode Create(IBlockCipher c, byte[] iv, int offset) => new(c, iv, offset);

    protected PCFBMode(IBlockCipher c)
    {
        this.c = c;
        feedback_register = new byte[c.GetBlockSize() >> 3];
        registerPointer = feedback_register.Length;
    }

    protected PCFBMode(IBlockCipher c, byte[] iv, int offset) : this(c)
    {
        Array.Copy(iv, offset, feedback_register, 0, feedback_register.Length);
    }

    /// <summary>Resets the PCFBMode to an initial IV.</summary>
    public void Reset(byte[] iv)
    {
        Array.Copy(iv, 0, feedback_register, 0, feedback_register.Length);
        registerPointer = feedback_register.Length;
    }

    /// <summary>Resets the PCFBMode to an initial IV.</summary>
    public void Reset(byte[] iv, int offset)
    {
        Array.Copy(iv, offset, feedback_register, 0, feedback_register.Length);
        registerPointer = feedback_register.Length;
    }

    /// <summary>Writes the initialization vector to the stream. Though the IV is not secret, it should be transmitted before it is used.</summary>
    public void WriteIV(RandomSource rs, Stream @out)
    {
        rs.NextBytes(feedback_register);
        @out.Write(feedback_register, 0, feedback_register.Length);
    }

    /// <summary>Reads the initialization vector from the given stream.</summary>
    public void ReadIV(Stream @in) => Util.ReadFully(@in, feedback_register);

    /// <summary>Returns the length of the IV.</summary>
    public int LengthIV() => feedback_register.Length;

    public static int LengthIV(IBlockCipher c) => c.GetBlockSize() >> 3;

    /// <summary>Deciphers one byte of data, by XOR'ing the ciphertext byte with one byte from the encrypted IV.</summary>
    public int Decipher(int b)
    {
        if (registerPointer == feedback_register.Length) RefillBuffer();
        int rv = (feedback_register[registerPointer] ^ (byte)b) & 0xff;
        feedback_register[registerPointer++] = (byte)b;
        return rv;
    }

    /// <summary>NOTE: As a sideeffect, this will decrypt the data in the array.</summary>
    public void BlockDecipher(byte[] buf, int off, int len)
    {
        int feedbackLength = feedback_register.Length;
        if (registerPointer != 0)
        {
            int l = System.Math.Min(feedbackLength - registerPointer, len);
            len -= l;
            while (l-- > 0)
            {
                byte b = buf[off];
                buf[off++] ^= feedback_register[registerPointer];
                feedback_register[registerPointer++] = b;
            }
            if (len == 0) return;
            RefillBuffer();
        }
        while (len > feedbackLength)
        {
            len -= feedbackLength;
            while (registerPointer < feedbackLength)
            {
                byte b = buf[off];
                buf[off++] ^= feedback_register[registerPointer];
                feedback_register[registerPointer++] = b;
            }
            RefillBuffer();
        }
        while (len-- > 0)
        {
            byte b = buf[off];
            buf[off++] ^= feedback_register[registerPointer];
            feedback_register[registerPointer++] = b;
        }
    }

    /// <summary>Encipher one byte of data, by XOR'ing the plaintext byte with one byte from the encrypted IV.</summary>
    public int Encipher(int b)
    {
        if (registerPointer == feedback_register.Length) RefillBuffer();
        feedback_register[registerPointer] ^= (byte)b;
        return feedback_register[registerPointer++] & 0xff;
    }

    /// <summary>NOTE: As a sideeffect, this will encrypt the data in the array.</summary>
    public void BlockEncipher(byte[] buf, int off, int len)
    {
        int feedbackLength = feedback_register.Length;
        if (registerPointer != 0)
        {
            int l = System.Math.Min(feedbackLength - registerPointer, len);
            for (len -= l; l-- > 0; off++) buf[off] = feedback_register[registerPointer++] ^= buf[off];
            if (len == 0) return;
            RefillBuffer();
        }
        while (len > feedbackLength)
        {
            len -= feedbackLength;
            for (; registerPointer < feedbackLength; off++) buf[off] = feedback_register[registerPointer++] ^= buf[off];
            RefillBuffer();
        }
        for (; len-- > 0; off++) buf[off] = feedback_register[registerPointer++] ^= buf[off];
    }

    /// <summary>Encrypts the feedback register.</summary>
    protected void RefillBuffer()
    {
        // Encrypt feedback into result
        c.Encipher(feedback_register, feedback_register);
        registerPointer = 0;
    }
}

/// <summary>
/// Implements the Segmented Integer Counter (SIC) mode on top of a simple block cipher. Based on
/// the BouncyCastle SICBlockCipher. Converted from freenet.crypt.CTRBlockCipher.
/// </summary>
public class CTRBlockCipher
{
    private readonly IBlockCipher cipher;
    private readonly int blockSize;
    private readonly byte[] IV;
    private readonly byte[] counter;
    private readonly byte[] counterOut;
    private int blockOffset;

    public CTRBlockCipher(IBlockCipher c)
    {
        cipher = c;
        blockSize = cipher.GetBlockSize() / 8;
        IV = new byte[blockSize];
        counter = new byte[blockSize];
        counterOut = new byte[blockSize];
        blockOffset = IV.Length;
    }

    /// <summary>Return the underlying block cipher that we are wrapping.</summary>
    public IBlockCipher GetUnderlyingCipher() => cipher;

    /// <summary>Initialise with an IV of exactly one block.</summary>
    public void Init(byte[] iv, int offset, int length)
    {
        if (length != IV.Length) throw new ArgumentException();
        Array.Copy(iv, offset, IV, 0, IV.Length);
        Array.Copy(IV, 0, counter, 0, counter.Length);
        ProcessBlock();
    }

    public void Init(byte[] iv) => Init(iv, 0, iv.Length);

    public int GetBlockSize() => cipher.GetBlockSize();

    public byte ProcessByte(byte @in)
    {
        if (blockOffset == counterOut.Length) ProcessBlock();
        return (byte)(@in ^ counterOut[blockOffset++]);
    }

    /// <summary>Encrypt or decrypt (it is symmetric) length bytes from input to output.</summary>
    public void ProcessBytes(byte[] input, int offsetIn, int length, byte[] output, int offsetOut)
    {
        // XOR the plaintext with counterOut until we run out of blockOffset, then processBlock() to get a new counterOut.
        if (blockOffset != 0)
        {
            int len = System.Math.Min(blockSize - blockOffset, length);
            length -= len;
            while (len-- > 0) output[offsetOut++] = (byte)(input[offsetIn++] ^ counterOut[blockOffset++]);
            if (length == 0) return;
            ProcessBlock();
        }
        System.Diagnostics.Debug.Assert(blockOffset == 0);
        while (length > blockSize)
        {
            length -= blockSize;
            while (blockOffset < blockSize) output[offsetOut++] = (byte)(input[offsetIn++] ^ counterOut[blockOffset++]);
            ProcessBlock();
        }
        System.Diagnostics.Debug.Assert(blockOffset == 0 && length <= blockSize);
        if (length == 0) return;
        while (length-- > 0) output[offsetOut++] = (byte)(input[offsetIn++] ^ counterOut[blockOffset++]);
    }

    /// <summary>Generate a new block of keystream and increment the (big-endian) counter.</summary>
    private void ProcessBlock()
    {
        // FIXME our crypto implementations don't support out of band operation.
        Array.Copy(counter, 0, counterOut, 0, counter.Length);
        cipher.Encipher(counterOut, counterOut);
        // Increment the counter
        for (int i = counter.Length; i-- > 0 && ++counter[i] == 0;) { }
        blockOffset = 0;
    }
}
