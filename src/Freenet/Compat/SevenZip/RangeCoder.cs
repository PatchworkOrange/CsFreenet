namespace Freenet.Compat.SevenZip;

/// <summary>Progress callback for <see cref="LzmaEncoder.Code"/>. (SevenZip.ICodeProgress)</summary>
public interface ICodeProgress
{
    void SetProgress(long inSize, long outSize);
}

/// <summary>The LZMA range encoder. (SevenZip.Compression.RangeCoder.Encoder)</summary>
internal sealed class RangeEncoder
{
    internal const int kTopMask = ~((1 << 24) - 1);
    internal const int kNumBitModelTotalBits = 11;
    internal const int kBitModelTotal = 1 << kNumBitModelTotalBits;
    internal const int kNumMoveBits = 5;
    internal const int kNumMoveReducingBits = 2;
    internal const int kNumBitPriceShiftBits = 6;

    private Stream stream;
    private long low;
    private uint range;
    private int cacheSize;
    private int cache;
    private long position;

    public void SetStream(Stream s) => stream = s;

    public void ReleaseStream() => stream = null;

    public void Init()
    {
        position = 0;
        low = 0;
        range = 0xFFFFFFFF;
        cacheSize = 1;
        cache = 0;
    }

    public void FlushData()
    {
        for (int i = 0; i < 5; i++) ShiftLow();
    }

    public void FlushStream() => stream.Flush();

    public void ShiftLow()
    {
        int lowHi = (int)((ulong)low >> 32);
        if (lowHi != 0 || low < 0xFF000000L)
        {
            position += cacheSize;
            int temp = cache;
            do
            {
                stream.WriteByte((byte)(temp + lowHi));
                temp = 0xFF;
            } while (--cacheSize != 0);
            cache = (int)((uint)low >> 24);
        }
        cacheSize++;
        low = (low & 0xFFFFFF) << 8;
    }

    public void EncodeDirectBits(int v, int numTotalBits)
    {
        for (int i = numTotalBits - 1; i >= 0; i--)
        {
            range >>= 1;
            if (((v >>> i) & 1) == 1) low += range;
            if ((range & 0xFF000000) == 0)
            {
                range <<= 8;
                ShiftLow();
            }
        }
    }

    public long GetProcessedSizeAdd() => cacheSize + position + 4;

    public static void InitBitModels(short[] probs)
    {
        for (int i = 0; i < probs.Length; i++) probs[i] = kBitModelTotal >>> 1;
    }

    public void Encode(short[] probs, int index, int symbol)
    {
        int prob = probs[index];
        uint newBound = (range >> kNumBitModelTotalBits) * (uint)prob;
        if (symbol == 0)
        {
            range = newBound;
            probs[index] = (short)(prob + ((kBitModelTotal - prob) >>> kNumMoveBits));
        }
        else
        {
            low += newBound;
            range -= newBound;
            probs[index] = (short)(prob - (prob >>> kNumMoveBits));
        }
        if ((range & 0xFF000000) == 0)
        {
            range <<= 8;
            ShiftLow();
        }
    }

    private static readonly int[] ProbPrices = MakeProbPrices();

    private static int[] MakeProbPrices()
    {
        var p = new int[kBitModelTotal >>> kNumMoveReducingBits];
        const int kNumBits = kNumBitModelTotalBits - kNumMoveReducingBits;
        for (int i = kNumBits - 1; i >= 0; i--)
        {
            int start = 1 << (kNumBits - i - 1);
            int end = 1 << (kNumBits - i);
            for (int j = start; j < end; j++)
                p[j] = (i << kNumBitPriceShiftBits) + (((end - j) << kNumBitPriceShiftBits) >>> (kNumBits - i - 1));
        }
        return p;
    }

    public static int GetPrice(int prob, int symbol) => ProbPrices[(((prob - symbol) ^ (-symbol)) & (kBitModelTotal - 1)) >>> kNumMoveReducingBits];

    public static int GetPrice0(int prob) => ProbPrices[prob >>> kNumMoveReducingBits];

    public static int GetPrice1(int prob) => ProbPrices[(kBitModelTotal - prob) >>> kNumMoveReducingBits];
}

/// <summary>The LZMA range decoder. (SevenZip.Compression.RangeCoder.Decoder)</summary>
internal sealed class RangeDecoder
{
    private const int kNumBitModelTotalBits = 11;
    private const int kBitModelTotal = 1 << kNumBitModelTotalBits;
    private const int kNumMoveBits = 5;

    private uint range;
    private uint code;
    private Stream stream;

    public void SetStream(Stream s) => stream = s;

    public void ReleaseStream() => stream = null;

    /// <summary>Java's InputStream.read(): a byte, or -1 (all ones once shifted in) at end of stream.</summary>
    private uint ReadByte() => (uint)stream.ReadByte();

    public void Init()
    {
        code = 0;
        range = 0xFFFFFFFF;
        for (int i = 0; i < 5; i++) code = (code << 8) | ReadByte();
    }

    public int DecodeDirectBits(int numTotalBits)
    {
        int result = 0;
        for (int i = numTotalBits; i != 0; i--)
        {
            range >>= 1;
            uint t = (code - range) >> 31;
            code -= range & (t - 1);
            result = (result << 1) | (int)(1 - t);
            if ((range & 0xFF000000) == 0)
            {
                code = (code << 8) | ReadByte();
                range <<= 8;
            }
        }
        return result;
    }

    public int DecodeBit(short[] probs, int index)
    {
        int prob = probs[index];
        uint newBound = (range >> kNumBitModelTotalBits) * (uint)prob;
        if (code < newBound)
        {
            range = newBound;
            probs[index] = (short)(prob + ((kBitModelTotal - prob) >>> kNumMoveBits));
            if ((range & 0xFF000000) == 0)
            {
                code = (code << 8) | ReadByte();
                range <<= 8;
            }
            return 0;
        }
        range -= newBound;
        code -= newBound;
        probs[index] = (short)(prob - (prob >>> kNumMoveBits));
        if ((range & 0xFF000000) == 0)
        {
            code = (code << 8) | ReadByte();
            range <<= 8;
        }
        return 1;
    }

    public static void InitBitModels(short[] probs)
    {
        for (int i = 0; i < probs.Length; i++) probs[i] = kBitModelTotal >>> 1;
    }
}

/// <summary>SevenZip.Compression.RangeCoder.BitTreeEncoder.</summary>
internal sealed class BitTreeEncoder
{
    internal readonly short[] Models;
    private readonly int NumBitLevels;

    public BitTreeEncoder(int numBitLevels)
    {
        NumBitLevels = numBitLevels;
        Models = new short[1 << numBitLevels];
    }

    public void Init() => RangeEncoder.InitBitModels(Models);

    public void Encode(RangeEncoder rangeEncoder, int symbol)
    {
        int m = 1;
        for (int bitIndex = NumBitLevels; bitIndex != 0;)
        {
            bitIndex--;
            int bit = (symbol >>> bitIndex) & 1;
            rangeEncoder.Encode(Models, m, bit);
            m = (m << 1) | bit;
        }
    }

    public void ReverseEncode(RangeEncoder rangeEncoder, int symbol)
    {
        int m = 1;
        for (int i = 0; i < NumBitLevels; i++)
        {
            int bit = symbol & 1;
            rangeEncoder.Encode(Models, m, bit);
            m = (m << 1) | bit;
            symbol >>= 1;
        }
    }

    public int GetPrice(int symbol)
    {
        int price = 0;
        int m = 1;
        for (int bitIndex = NumBitLevels; bitIndex != 0;)
        {
            bitIndex--;
            int bit = (symbol >>> bitIndex) & 1;
            price += RangeEncoder.GetPrice(Models[m], bit);
            m = (m << 1) + bit;
        }
        return price;
    }

    public int ReverseGetPrice(int symbol)
    {
        int price = 0;
        int m = 1;
        for (int i = NumBitLevels; i != 0; i--)
        {
            int bit = symbol & 1;
            symbol >>>= 1;
            price += RangeEncoder.GetPrice(Models[m], bit);
            m = (m << 1) | bit;
        }
        return price;
    }

    public static int ReverseGetPrice(short[] models, int startIndex, int numBitLevels, int symbol)
    {
        int price = 0;
        int m = 1;
        for (int i = numBitLevels; i != 0; i--)
        {
            int bit = symbol & 1;
            symbol >>>= 1;
            price += RangeEncoder.GetPrice(models[startIndex + m], bit);
            m = (m << 1) | bit;
        }
        return price;
    }

    public static void ReverseEncode(short[] models, int startIndex, RangeEncoder rangeEncoder, int numBitLevels, int symbol)
    {
        int m = 1;
        for (int i = 0; i < numBitLevels; i++)
        {
            int bit = symbol & 1;
            rangeEncoder.Encode(models, startIndex + m, bit);
            m = (m << 1) | bit;
            symbol >>= 1;
        }
    }
}

/// <summary>SevenZip.Compression.RangeCoder.BitTreeDecoder.</summary>
internal sealed class BitTreeDecoder
{
    private readonly short[] Models;
    private readonly int NumBitLevels;

    public BitTreeDecoder(int numBitLevels)
    {
        NumBitLevels = numBitLevels;
        Models = new short[1 << numBitLevels];
    }

    public void Init() => RangeDecoder.InitBitModels(Models);

    public int Decode(RangeDecoder rangeDecoder)
    {
        int m = 1;
        for (int bitIndex = NumBitLevels; bitIndex != 0; bitIndex--) m = (m << 1) + rangeDecoder.DecodeBit(Models, m);
        return m - (1 << NumBitLevels);
    }

    public int ReverseDecode(RangeDecoder rangeDecoder)
    {
        int m = 1;
        int symbol = 0;
        for (int bitIndex = 0; bitIndex < NumBitLevels; bitIndex++)
        {
            int bit = rangeDecoder.DecodeBit(Models, m);
            m <<= 1;
            m += bit;
            symbol |= bit << bitIndex;
        }
        return symbol;
    }

    public static int ReverseDecode(short[] models, int startIndex, RangeDecoder rangeDecoder, int numBitLevels)
    {
        int m = 1;
        int symbol = 0;
        for (int bitIndex = 0; bitIndex < numBitLevels; bitIndex++)
        {
            int bit = rangeDecoder.DecodeBit(models, startIndex + m);
            m <<= 1;
            m += bit;
            symbol |= bit << bitIndex;
        }
        return symbol;
    }
}
