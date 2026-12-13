namespace Freenet.Compat.SevenZip;

/// <summary>The LZMA decoder of the 7-Zip LZMA SDK for Java. (SevenZip.Compression.LZMA.Decoder)</summary>
public sealed class LzmaDecoder
{
    private sealed class LenDecoder
    {
        private readonly short[] m_Choice = new short[2];
        private readonly BitTreeDecoder[] m_LowCoder = new BitTreeDecoder[LzmaBase.kNumPosStatesMax];
        private readonly BitTreeDecoder[] m_MidCoder = new BitTreeDecoder[LzmaBase.kNumPosStatesMax];
        private readonly BitTreeDecoder m_HighCoder = new(LzmaBase.kNumHighLenBits);
        private int m_NumPosStates;

        public void Create(int numPosStates)
        {
            for (; m_NumPosStates < numPosStates; m_NumPosStates++)
            {
                m_LowCoder[m_NumPosStates] = new BitTreeDecoder(LzmaBase.kNumLowLenBits);
                m_MidCoder[m_NumPosStates] = new BitTreeDecoder(LzmaBase.kNumMidLenBits);
            }
        }

        public void Init()
        {
            RangeDecoder.InitBitModels(m_Choice);
            for (int posState = 0; posState < m_NumPosStates; posState++)
            {
                m_LowCoder[posState].Init();
                m_MidCoder[posState].Init();
            }
            m_HighCoder.Init();
        }

        public int Decode(RangeDecoder rangeDecoder, int posState)
        {
            if (rangeDecoder.DecodeBit(m_Choice, 0) == 0) return m_LowCoder[posState].Decode(rangeDecoder);
            int symbol = LzmaBase.kNumLowLenSymbols;
            if (rangeDecoder.DecodeBit(m_Choice, 1) == 0) symbol += m_MidCoder[posState].Decode(rangeDecoder);
            else symbol += LzmaBase.kNumMidLenSymbols + m_HighCoder.Decode(rangeDecoder);
            return symbol;
        }
    }

    private sealed class LiteralDecoder
    {
        internal sealed class Decoder2
        {
            private readonly short[] m_Decoders = new short[0x300];

            public void Init() => RangeDecoder.InitBitModels(m_Decoders);

            public byte DecodeNormal(RangeDecoder rangeDecoder)
            {
                int symbol = 1;
                do
                {
                    symbol = (symbol << 1) | rangeDecoder.DecodeBit(m_Decoders, symbol);
                } while (symbol < 0x100);
                return (byte)symbol;
            }

            public byte DecodeWithMatchByte(RangeDecoder rangeDecoder, byte matchByte)
            {
                int symbol = 1;
                int mb = matchByte;
                do
                {
                    int matchBit = (mb >> 7) & 1;
                    mb <<= 1;
                    int bit = rangeDecoder.DecodeBit(m_Decoders, ((1 + matchBit) << 8) + symbol);
                    symbol = (symbol << 1) | bit;
                    if (matchBit != bit)
                    {
                        while (symbol < 0x100) symbol = (symbol << 1) | rangeDecoder.DecodeBit(m_Decoders, symbol);
                        break;
                    }
                } while (symbol < 0x100);
                return (byte)symbol;
            }
        }

        private Decoder2[] m_Coders;
        private int m_NumPrevBits;
        private int m_NumPosBits;
        private int m_PosMask;

        public void Create(int numPosBits, int numPrevBits)
        {
            if (m_Coders != null && m_NumPrevBits == numPrevBits && m_NumPosBits == numPosBits) return;
            m_NumPosBits = numPosBits;
            m_PosMask = (1 << numPosBits) - 1;
            m_NumPrevBits = numPrevBits;
            int numStates = 1 << (m_NumPrevBits + m_NumPosBits);
            m_Coders = new Decoder2[numStates];
            for (int i = 0; i < numStates; i++) m_Coders[i] = new Decoder2();
        }

        public void Init()
        {
            int numStates = 1 << (m_NumPrevBits + m_NumPosBits);
            for (int i = 0; i < numStates; i++) m_Coders[i].Init();
        }

        public Decoder2 GetDecoder(int pos, byte prevByte) => m_Coders[((pos & m_PosMask) << m_NumPrevBits) + (prevByte >>> (8 - m_NumPrevBits))];
    }

    private readonly LzOutWindow m_OutWindow = new();
    private readonly RangeDecoder m_RangeDecoder = new();

    private readonly short[] m_IsMatchDecoders = new short[LzmaBase.kNumStates << LzmaBase.kNumPosStatesBitsMax];
    private readonly short[] m_IsRepDecoders = new short[LzmaBase.kNumStates];
    private readonly short[] m_IsRepG0Decoders = new short[LzmaBase.kNumStates];
    private readonly short[] m_IsRepG1Decoders = new short[LzmaBase.kNumStates];
    private readonly short[] m_IsRepG2Decoders = new short[LzmaBase.kNumStates];
    private readonly short[] m_IsRep0LongDecoders = new short[LzmaBase.kNumStates << LzmaBase.kNumPosStatesBitsMax];

    private readonly BitTreeDecoder[] m_PosSlotDecoder = new BitTreeDecoder[LzmaBase.kNumLenToPosStates];
    private readonly short[] m_PosDecoders = new short[LzmaBase.kNumFullDistances - LzmaBase.kEndPosModelIndex];

    private readonly BitTreeDecoder m_PosAlignDecoder = new(LzmaBase.kNumAlignBits);

    private readonly LenDecoder m_LenDecoder = new();
    private readonly LenDecoder m_RepLenDecoder = new();

    private readonly LiteralDecoder m_LiteralDecoder = new();

    private int m_DictionarySize = -1;
    private int m_DictionarySizeCheck = -1;

    private int m_PosStateMask;

    public LzmaDecoder()
    {
        for (int i = 0; i < LzmaBase.kNumLenToPosStates; i++) m_PosSlotDecoder[i] = new BitTreeDecoder(LzmaBase.kNumPosSlotBits);
    }

    private bool SetDictionarySize(int dictionarySize)
    {
        if (dictionarySize < 0) return false;
        if (m_DictionarySize != dictionarySize)
        {
            m_DictionarySize = dictionarySize;
            m_DictionarySizeCheck = System.Math.Max(m_DictionarySize, 1);
            m_OutWindow.Create(System.Math.Max(m_DictionarySizeCheck, 1 << 12));
        }
        return true;
    }

    private bool SetLcLpPb(int lc, int lp, int pb)
    {
        if (lc > LzmaBase.kNumLitContextBitsMax || lp > 4 || pb > LzmaBase.kNumPosStatesBitsMax) return false;
        m_LiteralDecoder.Create(lp, lc);
        int numPosStates = 1 << pb;
        m_LenDecoder.Create(numPosStates);
        m_RepLenDecoder.Create(numPosStates);
        m_PosStateMask = numPosStates - 1;
        return true;
    }

    private void Init()
    {
        m_OutWindow.Init(false);

        RangeDecoder.InitBitModels(m_IsMatchDecoders);
        RangeDecoder.InitBitModels(m_IsRep0LongDecoders);
        RangeDecoder.InitBitModels(m_IsRepDecoders);
        RangeDecoder.InitBitModels(m_IsRepG0Decoders);
        RangeDecoder.InitBitModels(m_IsRepG1Decoders);
        RangeDecoder.InitBitModels(m_IsRepG2Decoders);
        RangeDecoder.InitBitModels(m_PosDecoders);

        m_LiteralDecoder.Init();
        for (int i = 0; i < LzmaBase.kNumLenToPosStates; i++) m_PosSlotDecoder[i].Init();
        m_LenDecoder.Init();
        m_RepLenDecoder.Init();
        m_PosAlignDecoder.Init();
        m_RangeDecoder.Init();
    }

    /// <summary>
    /// Decode up to outSize bytes (negative = until the end marker). Returns false if the data is
    /// corrupt; as in the SDK, bytes still in the window are then not flushed to outStream.
    /// </summary>
    public bool Code(Stream inStream, Stream outStream, long outSize)
    {
        m_RangeDecoder.SetStream(inStream);
        m_OutWindow.SetStream(outStream);
        Init();

        int state = LzmaBase.StateInit();
        int rep0 = 0, rep1 = 0, rep2 = 0, rep3 = 0;

        long nowPos64 = 0;
        byte prevByte = 0;
        while (outSize < 0 || nowPos64 < outSize)
        {
            int posState = (int)nowPos64 & m_PosStateMask;
            if (m_RangeDecoder.DecodeBit(m_IsMatchDecoders, (state << LzmaBase.kNumPosStatesBitsMax) + posState) == 0)
            {
                LiteralDecoder.Decoder2 decoder2 = m_LiteralDecoder.GetDecoder((int)nowPos64, prevByte);
                if (!LzmaBase.StateIsCharState(state)) prevByte = decoder2.DecodeWithMatchByte(m_RangeDecoder, m_OutWindow.GetByte(rep0));
                else prevByte = decoder2.DecodeNormal(m_RangeDecoder);
                m_OutWindow.PutByte(prevByte);
                state = LzmaBase.StateUpdateChar(state);
                nowPos64++;
            }
            else
            {
                int len;
                if (m_RangeDecoder.DecodeBit(m_IsRepDecoders, state) == 1)
                {
                    len = 0;
                    if (m_RangeDecoder.DecodeBit(m_IsRepG0Decoders, state) == 0)
                    {
                        if (m_RangeDecoder.DecodeBit(m_IsRep0LongDecoders, (state << LzmaBase.kNumPosStatesBitsMax) + posState) == 0)
                        {
                            state = LzmaBase.StateUpdateShortRep(state);
                            len = 1;
                        }
                    }
                    else
                    {
                        int distance;
                        if (m_RangeDecoder.DecodeBit(m_IsRepG1Decoders, state) == 0)
                        {
                            distance = rep1;
                        }
                        else
                        {
                            if (m_RangeDecoder.DecodeBit(m_IsRepG2Decoders, state) == 0)
                            {
                                distance = rep2;
                            }
                            else
                            {
                                distance = rep3;
                                rep3 = rep2;
                            }
                            rep2 = rep1;
                        }
                        rep1 = rep0;
                        rep0 = distance;
                    }
                    if (len == 0)
                    {
                        len = m_RepLenDecoder.Decode(m_RangeDecoder, posState) + LzmaBase.kMatchMinLen;
                        state = LzmaBase.StateUpdateRep(state);
                    }
                }
                else
                {
                    rep3 = rep2;
                    rep2 = rep1;
                    rep1 = rep0;
                    len = LzmaBase.kMatchMinLen + m_LenDecoder.Decode(m_RangeDecoder, posState);
                    state = LzmaBase.StateUpdateMatch(state);
                    int posSlot = m_PosSlotDecoder[LzmaBase.GetLenToPosState(len)].Decode(m_RangeDecoder);
                    if (posSlot >= LzmaBase.kStartPosModelIndex)
                    {
                        int numDirectBits = (posSlot >> 1) - 1;
                        rep0 = (2 | (posSlot & 1)) << numDirectBits;
                        if (posSlot < LzmaBase.kEndPosModelIndex)
                        {
                            rep0 += BitTreeDecoder.ReverseDecode(m_PosDecoders, rep0 - posSlot - 1, m_RangeDecoder, numDirectBits);
                        }
                        else
                        {
                            rep0 += m_RangeDecoder.DecodeDirectBits(numDirectBits - LzmaBase.kNumAlignBits) << LzmaBase.kNumAlignBits;
                            rep0 += m_PosAlignDecoder.ReverseDecode(m_RangeDecoder);
                            if (rep0 < 0)
                            {
                                if (rep0 == -1) break;
                                return false;
                            }
                        }
                    }
                    else
                    {
                        rep0 = posSlot;
                    }
                }
                if (rep0 >= nowPos64 || rep0 >= m_DictionarySizeCheck) return false;
                m_OutWindow.CopyBlock(rep0, len);
                nowPos64 += len;
                prevByte = m_OutWindow.GetByte(0);
            }
        }
        m_OutWindow.Flush();
        m_OutWindow.ReleaseStream();
        m_RangeDecoder.ReleaseStream();
        return true;
    }

    public bool SetDecoderProperties(byte[] properties)
    {
        if (properties.Length < 5) return false;
        int val = properties[0];
        int lc = val % 9;
        int remainder = val / 9;
        int lp = remainder % 5;
        int pb = remainder / 5;
        int dictionarySize = 0;
        for (int i = 0; i < 4; i++) dictionarySize += properties[1 + i] << (i * 8);
        if (!SetLcLpPb(lc, lp, pb)) return false;
        return SetDictionarySize(dictionarySize);
    }
}
