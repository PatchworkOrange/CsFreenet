namespace Freenet.Compat.SevenZip;

/// <summary>Shared LZMA constants and state helpers. (SevenZip.Compression.LZMA.Base)</summary>
internal static class LzmaBase
{
    public const int kNumRepDistances = 4;
    public const int kNumStates = 12;

    public static int StateInit() => 0;

    public static int StateUpdateChar(int index) => index < 4 ? 0 : index < 10 ? index - 3 : index - 6;

    public static int StateUpdateMatch(int index) => index < 7 ? 7 : 10;

    public static int StateUpdateRep(int index) => index < 7 ? 8 : 11;

    public static int StateUpdateShortRep(int index) => index < 7 ? 9 : 11;

    public static bool StateIsCharState(int index) => index < 7;

    public const int kNumPosSlotBits = 6;
    public const int kDicLogSizeMin = 0;
    public const int kNumLenToPosStatesBits = 2;
    public const int kNumLenToPosStates = 1 << kNumLenToPosStatesBits;
    public const int kMatchMinLen = 2;

    public static int GetLenToPosState(int len)
    {
        len -= kMatchMinLen;
        return len < kNumLenToPosStates ? len : kNumLenToPosStates - 1;
    }

    public const int kNumAlignBits = 4;
    public const int kAlignTableSize = 1 << kNumAlignBits;
    public const int kAlignMask = kAlignTableSize - 1;
    public const int kStartPosModelIndex = 4;
    public const int kEndPosModelIndex = 14;
    public const int kNumPosModels = kEndPosModelIndex - kStartPosModelIndex;
    public const int kNumFullDistances = 1 << (kEndPosModelIndex / 2);
    public const int kNumLitPosStatesBitsEncodingMax = 4;
    public const int kNumLitContextBitsMax = 8;
    public const int kNumPosStatesBitsMax = 4;
    public const int kNumPosStatesMax = 1 << kNumPosStatesBitsMax;
    public const int kNumPosStatesBitsEncodingMax = 4;
    public const int kNumPosStatesEncodingMax = 1 << kNumPosStatesBitsEncodingMax;
    public const int kNumLowLenBits = 3;
    public const int kNumMidLenBits = 3;
    public const int kNumHighLenBits = 8;
    public const int kNumLowLenSymbols = 1 << kNumLowLenBits;
    public const int kNumMidLenSymbols = 1 << kNumMidLenBits;
    public const int kNumLenSymbols = kNumLowLenSymbols + kNumMidLenSymbols + (1 << kNumHighLenBits);
    public const int kMatchMaxLen = kMatchMinLen + kNumLenSymbols - 1;
}

/// <summary>
/// The LZMA encoder of the 7-Zip LZMA SDK for Java (SevenZip.Compression.LZMA.Encoder), which
/// Freenet uses for the LZMA and LZMA_NEW codecs. Ported unchanged so the compressed bytes (and
/// so the CHKs) match a Java node's.
/// </summary>
public sealed class LzmaEncoder
{
    public const int EMatchFinderTypeBT2 = 0;
    public const int EMatchFinderTypeBT4 = 1;

    private const int kIfinityPrice = 0xFFFFFFF;

    private static readonly byte[] g_FastPos = MakeFastPos();

    private static byte[] MakeFastPos()
    {
        var g = new byte[1 << 11];
        const int kFastSlots = 22;
        int c = 2;
        g[0] = 0;
        g[1] = 1;
        for (int slotFast = 2; slotFast < kFastSlots; slotFast++)
        {
            int k = 1 << ((slotFast >> 1) - 1);
            for (int j = 0; j < k; j++, c++) g[c] = (byte)slotFast;
        }
        return g;
    }

    private static int GetPosSlot(int pos)
    {
        if (pos < 1 << 11) return g_FastPos[pos];
        if (pos < 1 << 21) return g_FastPos[pos >> 10] + 20;
        return g_FastPos[pos >> 20] + 40;
    }

    private static int GetPosSlot2(int pos)
    {
        if (pos < 1 << 17) return g_FastPos[pos >> 6] + 12;
        if (pos < 1 << 27) return g_FastPos[pos >> 16] + 32;
        return g_FastPos[pos >> 26] + 52;
    }

    private int _state = LzmaBase.StateInit();
    private byte _previousByte;
    private readonly int[] _repDistances = new int[LzmaBase.kNumRepDistances];

    private void BaseInit()
    {
        _state = LzmaBase.StateInit();
        _previousByte = 0;
        for (int i = 0; i < LzmaBase.kNumRepDistances; i++) _repDistances[i] = 0;
    }

    private const int kDefaultDictionaryLogSize = 22;
    private const int kNumFastBytesDefault = 0x20;

    private sealed class LiteralEncoder
    {
        internal sealed class Encoder2
        {
            internal readonly short[] m_Encoders = new short[0x300];

            public void Init() => RangeEncoder.InitBitModels(m_Encoders);

            public void Encode(RangeEncoder rangeEncoder, byte symbol)
            {
                int context = 1;
                for (int i = 7; i >= 0; i--)
                {
                    int bit = (symbol >> i) & 1;
                    rangeEncoder.Encode(m_Encoders, context, bit);
                    context = (context << 1) | bit;
                }
            }

            public void EncodeMatched(RangeEncoder rangeEncoder, byte matchByte, byte symbol)
            {
                int context = 1;
                bool same = true;
                for (int i = 7; i >= 0; i--)
                {
                    int bit = (symbol >> i) & 1;
                    int state = context;
                    if (same)
                    {
                        int matchBit = (matchByte >> i) & 1;
                        state += (1 + matchBit) << 8;
                        same = matchBit == bit;
                    }
                    rangeEncoder.Encode(m_Encoders, state, bit);
                    context = (context << 1) | bit;
                }
            }

            public int GetPrice(bool matchMode, byte matchByte, byte symbol)
            {
                int price = 0;
                int context = 1;
                int i = 7;
                if (matchMode)
                {
                    for (; i >= 0; i--)
                    {
                        int matchBit = (matchByte >> i) & 1;
                        int bit = (symbol >> i) & 1;
                        price += RangeEncoder.GetPrice(m_Encoders[((1 + matchBit) << 8) + context], bit);
                        context = (context << 1) | bit;
                        if (matchBit != bit)
                        {
                            i--;
                            break;
                        }
                    }
                }
                for (; i >= 0; i--)
                {
                    int bit = (symbol >> i) & 1;
                    price += RangeEncoder.GetPrice(m_Encoders[context], bit);
                    context = (context << 1) | bit;
                }
                return price;
            }
        }

        private Encoder2[] m_Coders;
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
            m_Coders = new Encoder2[numStates];
            for (int i = 0; i < numStates; i++) m_Coders[i] = new Encoder2();
        }

        public void Init()
        {
            int numStates = 1 << (m_NumPrevBits + m_NumPosBits);
            for (int i = 0; i < numStates; i++) m_Coders[i].Init();
        }

        public Encoder2 GetSubCoder(int pos, byte prevByte) => m_Coders[((pos & m_PosMask) << m_NumPrevBits) + (prevByte >>> (8 - m_NumPrevBits))];
    }

    private class LenEncoder
    {
        private readonly short[] _choice = new short[2];
        private readonly BitTreeEncoder[] _lowCoder = new BitTreeEncoder[LzmaBase.kNumPosStatesEncodingMax];
        private readonly BitTreeEncoder[] _midCoder = new BitTreeEncoder[LzmaBase.kNumPosStatesEncodingMax];
        private readonly BitTreeEncoder _highCoder = new(LzmaBase.kNumHighLenBits);

        public LenEncoder()
        {
            for (int posState = 0; posState < LzmaBase.kNumPosStatesEncodingMax; posState++)
            {
                _lowCoder[posState] = new BitTreeEncoder(LzmaBase.kNumLowLenBits);
                _midCoder[posState] = new BitTreeEncoder(LzmaBase.kNumMidLenBits);
            }
        }

        public void Init(int numPosStates)
        {
            RangeEncoder.InitBitModels(_choice);
            for (int posState = 0; posState < numPosStates; posState++)
            {
                _lowCoder[posState].Init();
                _midCoder[posState].Init();
            }
            _highCoder.Init();
        }

        public virtual void Encode(RangeEncoder rangeEncoder, int symbol, int posState)
        {
            if (symbol < LzmaBase.kNumLowLenSymbols)
            {
                rangeEncoder.Encode(_choice, 0, 0);
                _lowCoder[posState].Encode(rangeEncoder, symbol);
            }
            else
            {
                symbol -= LzmaBase.kNumLowLenSymbols;
                rangeEncoder.Encode(_choice, 0, 1);
                if (symbol < LzmaBase.kNumMidLenSymbols)
                {
                    rangeEncoder.Encode(_choice, 1, 0);
                    _midCoder[posState].Encode(rangeEncoder, symbol);
                }
                else
                {
                    rangeEncoder.Encode(_choice, 1, 1);
                    _highCoder.Encode(rangeEncoder, symbol - LzmaBase.kNumMidLenSymbols);
                }
            }
        }

        public void SetPrices(int posState, int numSymbols, int[] prices, int st)
        {
            int a0 = RangeEncoder.GetPrice0(_choice[0]);
            int a1 = RangeEncoder.GetPrice1(_choice[0]);
            int b0 = a1 + RangeEncoder.GetPrice0(_choice[1]);
            int b1 = a1 + RangeEncoder.GetPrice1(_choice[1]);
            int i;
            for (i = 0; i < LzmaBase.kNumLowLenSymbols; i++)
            {
                if (i >= numSymbols) return;
                prices[st + i] = a0 + _lowCoder[posState].GetPrice(i);
            }
            for (; i < LzmaBase.kNumLowLenSymbols + LzmaBase.kNumMidLenSymbols; i++)
            {
                if (i >= numSymbols) return;
                prices[st + i] = b0 + _midCoder[posState].GetPrice(i - LzmaBase.kNumLowLenSymbols);
            }
            for (; i < numSymbols; i++)
                prices[st + i] = b1 + _highCoder.GetPrice(i - LzmaBase.kNumLowLenSymbols - LzmaBase.kNumMidLenSymbols);
        }
    }

    private const int kNumLenSpecSymbols = LzmaBase.kNumLowLenSymbols + LzmaBase.kNumMidLenSymbols;

    private sealed class LenPriceTableEncoder : LenEncoder
    {
        private readonly int[] _prices = new int[LzmaBase.kNumLenSymbols << LzmaBase.kNumPosStatesBitsEncodingMax];
        private int _tableSize;
        private readonly int[] _counters = new int[LzmaBase.kNumPosStatesEncodingMax];

        public void SetTableSize(int tableSize) => _tableSize = tableSize;

        public int GetPrice(int symbol, int posState) => _prices[posState * LzmaBase.kNumLenSymbols + symbol];

        private void UpdateTable(int posState)
        {
            SetPrices(posState, _tableSize, _prices, posState * LzmaBase.kNumLenSymbols);
            _counters[posState] = _tableSize;
        }

        public void UpdateTables(int numPosStates)
        {
            for (int posState = 0; posState < numPosStates; posState++) UpdateTable(posState);
        }

        public override void Encode(RangeEncoder rangeEncoder, int symbol, int posState)
        {
            base.Encode(rangeEncoder, symbol, posState);
            if (--_counters[posState] == 0) UpdateTable(posState);
        }
    }

    private const int kNumOpts = 1 << 12;

    private sealed class Optimal
    {
        public int State;
        public bool Prev1IsChar;
        public bool Prev2;
        public int PosPrev2;
        public int BackPrev2;
        public int Price;
        public int PosPrev;
        public int BackPrev;
        public int Backs0, Backs1, Backs2, Backs3;

        public void MakeAsChar()
        {
            BackPrev = -1;
            Prev1IsChar = false;
        }

        public void MakeAsShortRep()
        {
            BackPrev = 0;
            Prev1IsChar = false;
        }

        public bool IsShortRep() => BackPrev == 0;
    }

    private readonly Optimal[] _optimum = new Optimal[kNumOpts];
    private LzBinTree _matchFinder;
    private readonly RangeEncoder _rangeEncoder = new();

    private readonly short[] _isMatch = new short[LzmaBase.kNumStates << LzmaBase.kNumPosStatesBitsMax];
    private readonly short[] _isRep = new short[LzmaBase.kNumStates];
    private readonly short[] _isRepG0 = new short[LzmaBase.kNumStates];
    private readonly short[] _isRepG1 = new short[LzmaBase.kNumStates];
    private readonly short[] _isRepG2 = new short[LzmaBase.kNumStates];
    private readonly short[] _isRep0Long = new short[LzmaBase.kNumStates << LzmaBase.kNumPosStatesBitsMax];

    private readonly BitTreeEncoder[] _posSlotEncoder = new BitTreeEncoder[LzmaBase.kNumLenToPosStates];
    private readonly short[] _posEncoders = new short[LzmaBase.kNumFullDistances - LzmaBase.kEndPosModelIndex];
    private readonly BitTreeEncoder _posAlignEncoder = new(LzmaBase.kNumAlignBits);

    private readonly LenPriceTableEncoder _lenEncoder = new();
    private readonly LenPriceTableEncoder _repMatchLenEncoder = new();
    private readonly LiteralEncoder _literalEncoder = new();

    private readonly int[] _matchDistances = new int[LzmaBase.kMatchMaxLen * 2 + 2];

    private int _numFastBytes = kNumFastBytesDefault;
    private int _longestMatchLength;
    private int _numDistancePairs;
    private int _additionalOffset;
    private int _optimumEndIndex;
    private int _optimumCurrentIndex;
    private bool _longestMatchWasFound;

    private readonly int[] _posSlotPrices = new int[1 << (LzmaBase.kNumPosSlotBits + LzmaBase.kNumLenToPosStatesBits)];
    private readonly int[] _distancesPrices = new int[LzmaBase.kNumFullDistances << LzmaBase.kNumLenToPosStatesBits];
    private readonly int[] _alignPrices = new int[LzmaBase.kAlignTableSize];
    private int _alignPriceCount;

    private int _distTableSize = kDefaultDictionaryLogSize * 2;

    private int _posStateBits = 2;
    private int _posStateMask = 4 - 1;
    private int _numLiteralPosStateBits;
    private int _numLiteralContextBits = 3;

    private int _dictionarySize = 1 << kDefaultDictionaryLogSize;
    private int _dictionarySizePrev = -1;
    private int _numFastBytesPrev = -1;

    private long nowPos64;
    private bool _finished;
    private Stream _inStream;

    private int _matchFinderType = EMatchFinderTypeBT4;
    private bool _writeEndMark;
    private bool _needReleaseMFStream;

    public LzmaEncoder()
    {
        for (int i = 0; i < kNumOpts; i++) _optimum[i] = new Optimal();
        for (int i = 0; i < LzmaBase.kNumLenToPosStates; i++) _posSlotEncoder[i] = new BitTreeEncoder(LzmaBase.kNumPosSlotBits);
    }

    private void Create()
    {
        if (_matchFinder == null)
        {
            var bt = new LzBinTree();
            int numHashBytes = 4;
            if (_matchFinderType == EMatchFinderTypeBT2) numHashBytes = 2;
            bt.SetType(numHashBytes);
            _matchFinder = bt;
        }
        _literalEncoder.Create(_numLiteralPosStateBits, _numLiteralContextBits);

        if (_dictionarySize == _dictionarySizePrev && _numFastBytesPrev == _numFastBytes) return;
        _matchFinder.Create(_dictionarySize, kNumOpts, _numFastBytes, LzmaBase.kMatchMaxLen + 1);
        _dictionarySizePrev = _dictionarySize;
        _numFastBytesPrev = _numFastBytes;
    }

    private void SetWriteEndMarkerMode(bool writeEndMarker) => _writeEndMark = writeEndMarker;

    private void Init()
    {
        BaseInit();
        _rangeEncoder.Init();

        RangeEncoder.InitBitModels(_isMatch);
        RangeEncoder.InitBitModels(_isRep0Long);
        RangeEncoder.InitBitModels(_isRep);
        RangeEncoder.InitBitModels(_isRepG0);
        RangeEncoder.InitBitModels(_isRepG1);
        RangeEncoder.InitBitModels(_isRepG2);
        RangeEncoder.InitBitModels(_posEncoders);

        _literalEncoder.Init();
        for (int i = 0; i < LzmaBase.kNumLenToPosStates; i++) _posSlotEncoder[i].Init();

        _lenEncoder.Init(1 << _posStateBits);
        _repMatchLenEncoder.Init(1 << _posStateBits);

        _posAlignEncoder.Init();

        _longestMatchWasFound = false;
        _optimumEndIndex = 0;
        _optimumCurrentIndex = 0;
        _additionalOffset = 0;
    }

    private int ReadMatchDistances()
    {
        int lenRes = 0;
        _numDistancePairs = _matchFinder.GetMatches(_matchDistances);
        if (_numDistancePairs > 0)
        {
            lenRes = _matchDistances[_numDistancePairs - 2];
            if (lenRes == _numFastBytes)
                lenRes += _matchFinder.GetMatchLen(lenRes - 1, _matchDistances[_numDistancePairs - 1], LzmaBase.kMatchMaxLen - lenRes);
        }
        _additionalOffset++;
        return lenRes;
    }

    private void MovePos(int num)
    {
        if (num > 0)
        {
            _matchFinder.Skip(num);
            _additionalOffset += num;
        }
    }

    private int GetRepLen1Price(int state, int posState) =>
        RangeEncoder.GetPrice0(_isRepG0[state]) + RangeEncoder.GetPrice0(_isRep0Long[(state << LzmaBase.kNumPosStatesBitsMax) + posState]);

    private int GetPureRepPrice(int repIndex, int state, int posState)
    {
        int price;
        if (repIndex == 0)
        {
            price = RangeEncoder.GetPrice0(_isRepG0[state]);
            price += RangeEncoder.GetPrice1(_isRep0Long[(state << LzmaBase.kNumPosStatesBitsMax) + posState]);
        }
        else
        {
            price = RangeEncoder.GetPrice1(_isRepG0[state]);
            if (repIndex == 1)
            {
                price += RangeEncoder.GetPrice0(_isRepG1[state]);
            }
            else
            {
                price += RangeEncoder.GetPrice1(_isRepG1[state]);
                price += RangeEncoder.GetPrice(_isRepG2[state], repIndex - 2);
            }
        }
        return price;
    }

    private int GetRepPrice(int repIndex, int len, int state, int posState)
    {
        int price = _repMatchLenEncoder.GetPrice(len - LzmaBase.kMatchMinLen, posState);
        return price + GetPureRepPrice(repIndex, state, posState);
    }

    private int GetPosLenPrice(int pos, int len, int posState)
    {
        int price;
        int lenToPosState = LzmaBase.GetLenToPosState(len);
        if (pos < LzmaBase.kNumFullDistances) price = _distancesPrices[lenToPosState * LzmaBase.kNumFullDistances + pos];
        else price = _posSlotPrices[(lenToPosState << LzmaBase.kNumPosSlotBits) + GetPosSlot2(pos)] + _alignPrices[pos & LzmaBase.kAlignMask];
        return price + _lenEncoder.GetPrice(len - LzmaBase.kMatchMinLen, posState);
    }

    private int Backward(int cur)
    {
        _optimumEndIndex = cur;
        int posMem = _optimum[cur].PosPrev;
        int backMem = _optimum[cur].BackPrev;
        do
        {
            if (_optimum[cur].Prev1IsChar)
            {
                _optimum[posMem].MakeAsChar();
                _optimum[posMem].PosPrev = posMem - 1;
                if (_optimum[cur].Prev2)
                {
                    _optimum[posMem - 1].Prev1IsChar = false;
                    _optimum[posMem - 1].PosPrev = _optimum[cur].PosPrev2;
                    _optimum[posMem - 1].BackPrev = _optimum[cur].BackPrev2;
                }
            }
            int posPrev = posMem;
            int backCur = backMem;

            backMem = _optimum[posPrev].BackPrev;
            posMem = _optimum[posPrev].PosPrev;

            _optimum[posPrev].BackPrev = backCur;
            _optimum[posPrev].PosPrev = cur;
            cur = posPrev;
        } while (cur > 0);
        backRes = _optimum[0].BackPrev;
        _optimumCurrentIndex = _optimum[0].PosPrev;
        return _optimumCurrentIndex;
    }

    private readonly int[] reps = new int[LzmaBase.kNumRepDistances];
    private readonly int[] repLens = new int[LzmaBase.kNumRepDistances];
    private int backRes;

    private int GetOptimum(int position)
    {
        if (_optimumEndIndex != _optimumCurrentIndex)
        {
            int lenRes = _optimum[_optimumCurrentIndex].PosPrev - _optimumCurrentIndex;
            backRes = _optimum[_optimumCurrentIndex].BackPrev;
            _optimumCurrentIndex = _optimum[_optimumCurrentIndex].PosPrev;
            return lenRes;
        }
        _optimumCurrentIndex = _optimumEndIndex = 0;

        int lenMain, numDistancePairs;
        if (!_longestMatchWasFound)
        {
            lenMain = ReadMatchDistances();
        }
        else
        {
            lenMain = _longestMatchLength;
            _longestMatchWasFound = false;
        }
        numDistancePairs = _numDistancePairs;

        int numAvailableBytes = _matchFinder.GetNumAvailableBytes() + 1;
        if (numAvailableBytes < 2)
        {
            backRes = -1;
            return 1;
        }
        if (numAvailableBytes > LzmaBase.kMatchMaxLen) numAvailableBytes = LzmaBase.kMatchMaxLen;

        int repMaxIndex = 0;
        int i;
        for (i = 0; i < LzmaBase.kNumRepDistances; i++)
        {
            reps[i] = _repDistances[i];
            repLens[i] = _matchFinder.GetMatchLen(0 - 1, reps[i], LzmaBase.kMatchMaxLen);
            if (repLens[i] > repLens[repMaxIndex]) repMaxIndex = i;
        }
        if (repLens[repMaxIndex] >= _numFastBytes)
        {
            backRes = repMaxIndex;
            int lenRes = repLens[repMaxIndex];
            MovePos(lenRes - 1);
            return lenRes;
        }

        if (lenMain >= _numFastBytes)
        {
            backRes = _matchDistances[numDistancePairs - 1] + LzmaBase.kNumRepDistances;
            MovePos(lenMain - 1);
            return lenMain;
        }

        byte currentByte = _matchFinder.GetIndexByte(0 - 1);
        byte matchByte = _matchFinder.GetIndexByte(0 - _repDistances[0] - 1 - 1);

        if (lenMain < 2 && currentByte != matchByte && repLens[repMaxIndex] < 2)
        {
            backRes = -1;
            return 1;
        }

        _optimum[0].State = _state;

        int posState = position & _posStateMask;

        _optimum[1].Price = RangeEncoder.GetPrice0(_isMatch[(_state << LzmaBase.kNumPosStatesBitsMax) + posState]) +
                            _literalEncoder.GetSubCoder(position, _previousByte).GetPrice(!LzmaBase.StateIsCharState(_state), matchByte, currentByte);
        _optimum[1].MakeAsChar();

        int matchPrice = RangeEncoder.GetPrice1(_isMatch[(_state << LzmaBase.kNumPosStatesBitsMax) + posState]);
        int repMatchPrice = matchPrice + RangeEncoder.GetPrice1(_isRep[_state]);

        if (matchByte == currentByte)
        {
            int shortRepPrice = repMatchPrice + GetRepLen1Price(_state, posState);
            if (shortRepPrice < _optimum[1].Price)
            {
                _optimum[1].Price = shortRepPrice;
                _optimum[1].MakeAsShortRep();
            }
        }

        int lenEnd = lenMain >= repLens[repMaxIndex] ? lenMain : repLens[repMaxIndex];

        if (lenEnd < 2)
        {
            backRes = _optimum[1].BackPrev;
            return 1;
        }

        _optimum[1].PosPrev = 0;

        _optimum[0].Backs0 = reps[0];
        _optimum[0].Backs1 = reps[1];
        _optimum[0].Backs2 = reps[2];
        _optimum[0].Backs3 = reps[3];

        int len = lenEnd;
        do
        {
            _optimum[len--].Price = kIfinityPrice;
        } while (len >= 2);

        for (i = 0; i < LzmaBase.kNumRepDistances; i++)
        {
            int repLen = repLens[i];
            if (repLen < 2) continue;
            int price = repMatchPrice + GetPureRepPrice(i, _state, posState);
            do
            {
                int curAndLenPrice = price + _repMatchLenEncoder.GetPrice(repLen - 2, posState);
                Optimal optimum = _optimum[repLen];
                if (curAndLenPrice < optimum.Price)
                {
                    optimum.Price = curAndLenPrice;
                    optimum.PosPrev = 0;
                    optimum.BackPrev = i;
                    optimum.Prev1IsChar = false;
                }
            } while (--repLen >= 2);
        }

        int normalMatchPrice = matchPrice + RangeEncoder.GetPrice0(_isRep[_state]);

        len = repLens[0] >= 2 ? repLens[0] + 1 : 2;
        if (len <= lenMain)
        {
            int offs = 0;
            while (len > _matchDistances[offs]) offs += 2;
            for (;; len++)
            {
                int distance = _matchDistances[offs + 1];
                int curAndLenPrice = normalMatchPrice + GetPosLenPrice(distance, len, posState);
                Optimal optimum = _optimum[len];
                if (curAndLenPrice < optimum.Price)
                {
                    optimum.Price = curAndLenPrice;
                    optimum.PosPrev = 0;
                    optimum.BackPrev = distance + LzmaBase.kNumRepDistances;
                    optimum.Prev1IsChar = false;
                }
                if (len == _matchDistances[offs])
                {
                    offs += 2;
                    if (offs == numDistancePairs) break;
                }
            }
        }

        int cur = 0;

        while (true)
        {
            cur++;
            if (cur == lenEnd) return Backward(cur);
            int newLen = ReadMatchDistances();
            numDistancePairs = _numDistancePairs;
            if (newLen >= _numFastBytes)
            {
                _longestMatchLength = newLen;
                _longestMatchWasFound = true;
                return Backward(cur);
            }
            position++;
            int posPrev = _optimum[cur].PosPrev;
            int state;
            if (_optimum[cur].Prev1IsChar)
            {
                posPrev--;
                if (_optimum[cur].Prev2)
                {
                    state = _optimum[_optimum[cur].PosPrev2].State;
                    if (_optimum[cur].BackPrev2 < LzmaBase.kNumRepDistances) state = LzmaBase.StateUpdateRep(state);
                    else state = LzmaBase.StateUpdateMatch(state);
                }
                else
                {
                    state = _optimum[posPrev].State;
                }
                state = LzmaBase.StateUpdateChar(state);
            }
            else
            {
                state = _optimum[posPrev].State;
            }
            if (posPrev == cur - 1)
            {
                if (_optimum[cur].IsShortRep()) state = LzmaBase.StateUpdateShortRep(state);
                else state = LzmaBase.StateUpdateChar(state);
            }
            else
            {
                int pos;
                if (_optimum[cur].Prev1IsChar && _optimum[cur].Prev2)
                {
                    posPrev = _optimum[cur].PosPrev2;
                    pos = _optimum[cur].BackPrev2;
                    state = LzmaBase.StateUpdateRep(state);
                }
                else
                {
                    pos = _optimum[cur].BackPrev;
                    if (pos < LzmaBase.kNumRepDistances) state = LzmaBase.StateUpdateRep(state);
                    else state = LzmaBase.StateUpdateMatch(state);
                }
                Optimal opt = _optimum[posPrev];
                if (pos < LzmaBase.kNumRepDistances)
                {
                    if (pos == 0)
                    {
                        reps[0] = opt.Backs0;
                        reps[1] = opt.Backs1;
                        reps[2] = opt.Backs2;
                        reps[3] = opt.Backs3;
                    }
                    else if (pos == 1)
                    {
                        reps[0] = opt.Backs1;
                        reps[1] = opt.Backs0;
                        reps[2] = opt.Backs2;
                        reps[3] = opt.Backs3;
                    }
                    else if (pos == 2)
                    {
                        reps[0] = opt.Backs2;
                        reps[1] = opt.Backs0;
                        reps[2] = opt.Backs1;
                        reps[3] = opt.Backs3;
                    }
                    else
                    {
                        reps[0] = opt.Backs3;
                        reps[1] = opt.Backs0;
                        reps[2] = opt.Backs1;
                        reps[3] = opt.Backs2;
                    }
                }
                else
                {
                    reps[0] = pos - LzmaBase.kNumRepDistances;
                    reps[1] = opt.Backs0;
                    reps[2] = opt.Backs1;
                    reps[3] = opt.Backs2;
                }
            }
            _optimum[cur].State = state;
            _optimum[cur].Backs0 = reps[0];
            _optimum[cur].Backs1 = reps[1];
            _optimum[cur].Backs2 = reps[2];
            _optimum[cur].Backs3 = reps[3];
            int curPrice = _optimum[cur].Price;

            currentByte = _matchFinder.GetIndexByte(0 - 1);
            matchByte = _matchFinder.GetIndexByte(0 - reps[0] - 1 - 1);

            posState = position & _posStateMask;

            int curAnd1Price = curPrice + RangeEncoder.GetPrice0(_isMatch[(state << LzmaBase.kNumPosStatesBitsMax) + posState]) +
                               _literalEncoder.GetSubCoder(position, _matchFinder.GetIndexByte(0 - 2)).GetPrice(!LzmaBase.StateIsCharState(state), matchByte, currentByte);

            Optimal nextOptimum = _optimum[cur + 1];

            bool nextIsChar = false;
            if (curAnd1Price < nextOptimum.Price)
            {
                nextOptimum.Price = curAnd1Price;
                nextOptimum.PosPrev = cur;
                nextOptimum.MakeAsChar();
                nextIsChar = true;
            }

            matchPrice = curPrice + RangeEncoder.GetPrice1(_isMatch[(state << LzmaBase.kNumPosStatesBitsMax) + posState]);
            repMatchPrice = matchPrice + RangeEncoder.GetPrice1(_isRep[state]);

            if (matchByte == currentByte && !(nextOptimum.PosPrev < cur && nextOptimum.BackPrev == 0))
            {
                int shortRepPrice = repMatchPrice + GetRepLen1Price(state, posState);
                if (shortRepPrice <= nextOptimum.Price)
                {
                    nextOptimum.Price = shortRepPrice;
                    nextOptimum.PosPrev = cur;
                    nextOptimum.MakeAsShortRep();
                    nextIsChar = true;
                }
            }

            int numAvailableBytesFull = _matchFinder.GetNumAvailableBytes() + 1;
            numAvailableBytesFull = System.Math.Min(kNumOpts - 1 - cur, numAvailableBytesFull);
            numAvailableBytes = numAvailableBytesFull;

            if (numAvailableBytes < 2) continue;
            if (numAvailableBytes > _numFastBytes) numAvailableBytes = _numFastBytes;
            if (!nextIsChar && matchByte != currentByte)
            {
                // try Literal + rep0
                int t = System.Math.Min(numAvailableBytesFull - 1, _numFastBytes);
                int lenTest2 = _matchFinder.GetMatchLen(0, reps[0], t);
                if (lenTest2 >= 2)
                {
                    int state2 = LzmaBase.StateUpdateChar(state);

                    int posStateNext = (position + 1) & _posStateMask;
                    int nextRepMatchPrice = curAnd1Price + RangeEncoder.GetPrice1(_isMatch[(state2 << LzmaBase.kNumPosStatesBitsMax) + posStateNext]) +
                                            RangeEncoder.GetPrice1(_isRep[state2]);
                    {
                        int offset = cur + 1 + lenTest2;
                        while (lenEnd < offset) _optimum[++lenEnd].Price = kIfinityPrice;
                        int curAndLenPrice = nextRepMatchPrice + GetRepPrice(0, lenTest2, state2, posStateNext);
                        Optimal optimum = _optimum[offset];
                        if (curAndLenPrice < optimum.Price)
                        {
                            optimum.Price = curAndLenPrice;
                            optimum.PosPrev = cur + 1;
                            optimum.BackPrev = 0;
                            optimum.Prev1IsChar = true;
                            optimum.Prev2 = false;
                        }
                    }
                }
            }

            int startLen = 2; // speed optimization

            for (int repIndex = 0; repIndex < LzmaBase.kNumRepDistances; repIndex++)
            {
                int lenTest = _matchFinder.GetMatchLen(0 - 1, reps[repIndex], numAvailableBytes);
                if (lenTest < 2) continue;
                int lenTestTemp = lenTest;
                do
                {
                    while (lenEnd < cur + lenTest) _optimum[++lenEnd].Price = kIfinityPrice;
                    int curAndLenPrice = repMatchPrice + GetRepPrice(repIndex, lenTest, state, posState);
                    Optimal optimum = _optimum[cur + lenTest];
                    if (curAndLenPrice < optimum.Price)
                    {
                        optimum.Price = curAndLenPrice;
                        optimum.PosPrev = cur;
                        optimum.BackPrev = repIndex;
                        optimum.Prev1IsChar = false;
                    }
                } while (--lenTest >= 2);
                lenTest = lenTestTemp;

                if (repIndex == 0) startLen = lenTest + 1;

                // if (_maxMode)
                if (lenTest < numAvailableBytesFull)
                {
                    int t = System.Math.Min(numAvailableBytesFull - 1 - lenTest, _numFastBytes);
                    int lenTest2 = _matchFinder.GetMatchLen(lenTest, reps[repIndex], t);
                    if (lenTest2 >= 2)
                    {
                        int state2 = LzmaBase.StateUpdateRep(state);

                        int posStateNext = (position + lenTest) & _posStateMask;
                        int curAndLenCharPrice = repMatchPrice + GetRepPrice(repIndex, lenTest, state, posState) +
                                                 RangeEncoder.GetPrice0(_isMatch[(state2 << LzmaBase.kNumPosStatesBitsMax) + posStateNext]) +
                                                 _literalEncoder.GetSubCoder(position + lenTest, _matchFinder.GetIndexByte(lenTest - 1 - 1)).GetPrice(
                                                     true, _matchFinder.GetIndexByte(lenTest - 1 - (reps[repIndex] + 1)), _matchFinder.GetIndexByte(lenTest - 1));
                        state2 = LzmaBase.StateUpdateChar(state2);
                        posStateNext = (position + lenTest + 1) & _posStateMask;
                        int nextMatchPrice = curAndLenCharPrice + RangeEncoder.GetPrice1(_isMatch[(state2 << LzmaBase.kNumPosStatesBitsMax) + posStateNext]);
                        int nextRepMatchPrice = nextMatchPrice + RangeEncoder.GetPrice1(_isRep[state2]);

                        // for(; lenTest2 >= 2; lenTest2--)
                        {
                            int offset = lenTest + 1 + lenTest2;
                            while (lenEnd < cur + offset) _optimum[++lenEnd].Price = kIfinityPrice;
                            int curAndLenPrice = nextRepMatchPrice + GetRepPrice(0, lenTest2, state2, posStateNext);
                            Optimal optimum = _optimum[cur + offset];
                            if (curAndLenPrice < optimum.Price)
                            {
                                optimum.Price = curAndLenPrice;
                                optimum.PosPrev = cur + lenTest + 1;
                                optimum.BackPrev = 0;
                                optimum.Prev1IsChar = true;
                                optimum.Prev2 = true;
                                optimum.PosPrev2 = cur;
                                optimum.BackPrev2 = repIndex;
                            }
                        }
                    }
                }
            }

            if (newLen > numAvailableBytes)
            {
                newLen = numAvailableBytes;
                for (numDistancePairs = 0; newLen > _matchDistances[numDistancePairs]; numDistancePairs += 2)
                {
                }
                _matchDistances[numDistancePairs] = newLen;
                numDistancePairs += 2;
            }
            if (newLen >= startLen)
            {
                normalMatchPrice = matchPrice + RangeEncoder.GetPrice0(_isRep[state]);
                while (lenEnd < cur + newLen) _optimum[++lenEnd].Price = kIfinityPrice;

                int offs = 0;
                while (startLen > _matchDistances[offs]) offs += 2;

                for (int lenTest = startLen;; lenTest++)
                {
                    int curBack = _matchDistances[offs + 1];
                    int curAndLenPrice = normalMatchPrice + GetPosLenPrice(curBack, lenTest, posState);
                    Optimal optimum = _optimum[cur + lenTest];
                    if (curAndLenPrice < optimum.Price)
                    {
                        optimum.Price = curAndLenPrice;
                        optimum.PosPrev = cur;
                        optimum.BackPrev = curBack + LzmaBase.kNumRepDistances;
                        optimum.Prev1IsChar = false;
                    }

                    if (lenTest == _matchDistances[offs])
                    {
                        if (lenTest < numAvailableBytesFull)
                        {
                            int t = System.Math.Min(numAvailableBytesFull - 1 - lenTest, _numFastBytes);
                            int lenTest2 = _matchFinder.GetMatchLen(lenTest, curBack, t);
                            if (lenTest2 >= 2)
                            {
                                int state2 = LzmaBase.StateUpdateMatch(state);

                                int posStateNext = (position + lenTest) & _posStateMask;
                                int curAndLenCharPrice = curAndLenPrice +
                                                         RangeEncoder.GetPrice0(_isMatch[(state2 << LzmaBase.kNumPosStatesBitsMax) + posStateNext]) +
                                                         _literalEncoder.GetSubCoder(position + lenTest, _matchFinder.GetIndexByte(lenTest - 1 - 1)).GetPrice(
                                                             true, _matchFinder.GetIndexByte(lenTest - (curBack + 1) - 1), _matchFinder.GetIndexByte(lenTest - 1));
                                state2 = LzmaBase.StateUpdateChar(state2);
                                posStateNext = (position + lenTest + 1) & _posStateMask;
                                int nextMatchPrice = curAndLenCharPrice + RangeEncoder.GetPrice1(_isMatch[(state2 << LzmaBase.kNumPosStatesBitsMax) + posStateNext]);
                                int nextRepMatchPrice = nextMatchPrice + RangeEncoder.GetPrice1(_isRep[state2]);

                                int offset = lenTest + 1 + lenTest2;
                                while (lenEnd < cur + offset) _optimum[++lenEnd].Price = kIfinityPrice;
                                curAndLenPrice = nextRepMatchPrice + GetRepPrice(0, lenTest2, state2, posStateNext);
                                optimum = _optimum[cur + offset];
                                if (curAndLenPrice < optimum.Price)
                                {
                                    optimum.Price = curAndLenPrice;
                                    optimum.PosPrev = cur + lenTest + 1;
                                    optimum.BackPrev = 0;
                                    optimum.Prev1IsChar = true;
                                    optimum.Prev2 = true;
                                    optimum.PosPrev2 = cur;
                                    optimum.BackPrev2 = curBack + LzmaBase.kNumRepDistances;
                                }
                            }
                        }
                        offs += 2;
                        if (offs == numDistancePairs) break;
                    }
                }
            }
        }
    }

    private void WriteEndMarker(int posState)
    {
        if (!_writeEndMark) return;

        _rangeEncoder.Encode(_isMatch, (_state << LzmaBase.kNumPosStatesBitsMax) + posState, 1);
        _rangeEncoder.Encode(_isRep, _state, 0);
        _state = LzmaBase.StateUpdateMatch(_state);
        int len = LzmaBase.kMatchMinLen;
        _lenEncoder.Encode(_rangeEncoder, len - LzmaBase.kMatchMinLen, posState);
        int posSlot = (1 << LzmaBase.kNumPosSlotBits) - 1;
        int lenToPosState = LzmaBase.GetLenToPosState(len);
        _posSlotEncoder[lenToPosState].Encode(_rangeEncoder, posSlot);
        int footerBits = 30;
        int posReduced = (1 << footerBits) - 1;
        _rangeEncoder.EncodeDirectBits(posReduced >> LzmaBase.kNumAlignBits, footerBits - LzmaBase.kNumAlignBits);
        _posAlignEncoder.ReverseEncode(_rangeEncoder, posReduced & LzmaBase.kAlignMask);
    }

    private void Flush(int nowPos)
    {
        ReleaseMFStream();
        WriteEndMarker(nowPos & _posStateMask);
        _rangeEncoder.FlushData();
        _rangeEncoder.FlushStream();
    }

    private void CodeOneBlock(long[] inSize, long[] outSize, bool[] finished)
    {
        inSize[0] = 0;
        outSize[0] = 0;
        finished[0] = true;

        if (_inStream != null)
        {
            _matchFinder.SetStream(_inStream);
            _matchFinder.Init();
            _needReleaseMFStream = true;
            _inStream = null;
        }

        if (_finished) return;
        _finished = true;

        long progressPosValuePrev = nowPos64;
        if (nowPos64 == 0)
        {
            if (_matchFinder.GetNumAvailableBytes() == 0)
            {
                Flush((int)nowPos64);
                return;
            }

            ReadMatchDistances();
            int posState = (int)nowPos64 & _posStateMask;
            _rangeEncoder.Encode(_isMatch, (_state << LzmaBase.kNumPosStatesBitsMax) + posState, 0);
            _state = LzmaBase.StateUpdateChar(_state);
            byte curByte = _matchFinder.GetIndexByte(0 - _additionalOffset);
            _literalEncoder.GetSubCoder((int)nowPos64, _previousByte).Encode(_rangeEncoder, curByte);
            _previousByte = curByte;
            _additionalOffset--;
            nowPos64++;
        }
        if (_matchFinder.GetNumAvailableBytes() == 0)
        {
            Flush((int)nowPos64);
            return;
        }
        while (true)
        {
            int len = GetOptimum((int)nowPos64);
            int pos = backRes;
            int posState = (int)nowPos64 & _posStateMask;
            int complexState = (_state << LzmaBase.kNumPosStatesBitsMax) + posState;
            if (len == 1 && pos == -1)
            {
                _rangeEncoder.Encode(_isMatch, complexState, 0);
                byte curByte = _matchFinder.GetIndexByte(0 - _additionalOffset);
                LiteralEncoder.Encoder2 subCoder = _literalEncoder.GetSubCoder((int)nowPos64, _previousByte);
                if (!LzmaBase.StateIsCharState(_state))
                {
                    byte matchByte = _matchFinder.GetIndexByte(0 - _repDistances[0] - 1 - _additionalOffset);
                    subCoder.EncodeMatched(_rangeEncoder, matchByte, curByte);
                }
                else
                {
                    subCoder.Encode(_rangeEncoder, curByte);
                }
                _previousByte = curByte;
                _state = LzmaBase.StateUpdateChar(_state);
            }
            else
            {
                _rangeEncoder.Encode(_isMatch, complexState, 1);
                if (pos < LzmaBase.kNumRepDistances)
                {
                    _rangeEncoder.Encode(_isRep, _state, 1);
                    if (pos == 0)
                    {
                        _rangeEncoder.Encode(_isRepG0, _state, 0);
                        if (len == 1) _rangeEncoder.Encode(_isRep0Long, complexState, 0);
                        else _rangeEncoder.Encode(_isRep0Long, complexState, 1);
                    }
                    else
                    {
                        _rangeEncoder.Encode(_isRepG0, _state, 1);
                        if (pos == 1)
                        {
                            _rangeEncoder.Encode(_isRepG1, _state, 0);
                        }
                        else
                        {
                            _rangeEncoder.Encode(_isRepG1, _state, 1);
                            _rangeEncoder.Encode(_isRepG2, _state, pos - 2);
                        }
                    }
                    if (len == 1)
                    {
                        _state = LzmaBase.StateUpdateShortRep(_state);
                    }
                    else
                    {
                        _repMatchLenEncoder.Encode(_rangeEncoder, len - LzmaBase.kMatchMinLen, posState);
                        _state = LzmaBase.StateUpdateRep(_state);
                    }
                    int distance = _repDistances[pos];
                    if (pos != 0)
                    {
                        for (int i = pos; i >= 1; i--) _repDistances[i] = _repDistances[i - 1];
                        _repDistances[0] = distance;
                    }
                }
                else
                {
                    _rangeEncoder.Encode(_isRep, _state, 0);
                    _state = LzmaBase.StateUpdateMatch(_state);
                    _lenEncoder.Encode(_rangeEncoder, len - LzmaBase.kMatchMinLen, posState);
                    pos -= LzmaBase.kNumRepDistances;
                    int posSlot = GetPosSlot(pos);
                    int lenToPosState = LzmaBase.GetLenToPosState(len);
                    _posSlotEncoder[lenToPosState].Encode(_rangeEncoder, posSlot);

                    if (posSlot >= LzmaBase.kStartPosModelIndex)
                    {
                        int footerBits = (posSlot >> 1) - 1;
                        int baseVal = (2 | (posSlot & 1)) << footerBits;
                        int posReduced = pos - baseVal;

                        if (posSlot < LzmaBase.kEndPosModelIndex)
                        {
                            BitTreeEncoder.ReverseEncode(_posEncoders, baseVal - posSlot - 1, _rangeEncoder, footerBits, posReduced);
                        }
                        else
                        {
                            _rangeEncoder.EncodeDirectBits(posReduced >> LzmaBase.kNumAlignBits, footerBits - LzmaBase.kNumAlignBits);
                            _posAlignEncoder.ReverseEncode(_rangeEncoder, posReduced & LzmaBase.kAlignMask);
                            _alignPriceCount++;
                        }
                    }
                    int distance = pos;
                    for (int i = LzmaBase.kNumRepDistances - 1; i >= 1; i--) _repDistances[i] = _repDistances[i - 1];
                    _repDistances[0] = distance;
                    _matchPriceCount++;
                }
                _previousByte = _matchFinder.GetIndexByte(len - 1 - _additionalOffset);
            }
            _additionalOffset -= len;
            nowPos64 += len;
            if (_additionalOffset == 0)
            {
                // if (!_fastMode)
                if (_matchPriceCount >= 1 << 7) FillDistancesPrices();
                if (_alignPriceCount >= LzmaBase.kAlignTableSize) FillAlignPrices();
                inSize[0] = nowPos64;
                outSize[0] = _rangeEncoder.GetProcessedSizeAdd();
                if (_matchFinder.GetNumAvailableBytes() == 0)
                {
                    Flush((int)nowPos64);
                    return;
                }

                if (nowPos64 - progressPosValuePrev >= 1 << 12)
                {
                    _finished = false;
                    finished[0] = false;
                    return;
                }
            }
        }
    }

    private void ReleaseMFStream()
    {
        if (_matchFinder != null && _needReleaseMFStream)
        {
            _matchFinder.ReleaseStream();
            _needReleaseMFStream = false;
        }
    }

    private void SetOutStream(Stream outStream) => _rangeEncoder.SetStream(outStream);

    private void ReleaseOutStream() => _rangeEncoder.ReleaseStream();

    private void ReleaseStreams()
    {
        ReleaseMFStream();
        ReleaseOutStream();
    }

    private void SetStreams(Stream inStream, Stream outStream, long inSize, long outSize)
    {
        _inStream = inStream;
        _finished = false;
        Create();
        SetOutStream(outStream);
        Init();

        // if (!_fastMode)
        {
            FillDistancesPrices();
            FillAlignPrices();
        }

        _lenEncoder.SetTableSize(_numFastBytes + 1 - LzmaBase.kMatchMinLen);
        _lenEncoder.UpdateTables(1 << _posStateBits);
        _repMatchLenEncoder.SetTableSize(_numFastBytes + 1 - LzmaBase.kMatchMinLen);
        _repMatchLenEncoder.UpdateTables(1 << _posStateBits);

        nowPos64 = 0;
    }

    private readonly long[] processedInSize = new long[1];
    private readonly long[] processedOutSize = new long[1];
    private readonly bool[] finished = new bool[1];

    /// <summary>Compress inStream to outStream (inSize and outSize are unused, as in the SDK).</summary>
    public void Code(Stream inStream, Stream outStream, long inSize, long outSize, ICodeProgress progress)
    {
        _needReleaseMFStream = false;
        try
        {
            SetStreams(inStream, outStream, inSize, outSize);
            while (true)
            {
                CodeOneBlock(processedInSize, processedOutSize, finished);
                if (finished[0]) return;
                progress?.SetProgress(processedInSize[0], processedOutSize[0]);
            }
        }
        finally
        {
            ReleaseStreams();
        }
    }

    public const int kPropSize = 5;
    private readonly byte[] properties = new byte[kPropSize];

    /// <summary>Write the 5 property bytes (lc/lp/pb and the dictionary size).</summary>
    public void WriteCoderProperties(Stream outStream)
    {
        properties[0] = (byte)((_posStateBits * 5 + _numLiteralPosStateBits) * 9 + _numLiteralContextBits);
        for (int i = 0; i < 4; i++) properties[1 + i] = (byte)(_dictionarySize >> (8 * i));
        outStream.Write(properties, 0, kPropSize);
    }

    private readonly int[] tempPrices = new int[LzmaBase.kNumFullDistances];
    private int _matchPriceCount;

    private void FillDistancesPrices()
    {
        for (int i = LzmaBase.kStartPosModelIndex; i < LzmaBase.kNumFullDistances; i++)
        {
            int posSlot = GetPosSlot(i);
            int footerBits = (posSlot >> 1) - 1;
            int baseVal = (2 | (posSlot & 1)) << footerBits;
            tempPrices[i] = BitTreeEncoder.ReverseGetPrice(_posEncoders, baseVal - posSlot - 1, footerBits, i - baseVal);
        }

        for (int lenToPosState = 0; lenToPosState < LzmaBase.kNumLenToPosStates; lenToPosState++)
        {
            int posSlot;
            BitTreeEncoder encoder = _posSlotEncoder[lenToPosState];

            int st = lenToPosState << LzmaBase.kNumPosSlotBits;
            for (posSlot = 0; posSlot < _distTableSize; posSlot++) _posSlotPrices[st + posSlot] = encoder.GetPrice(posSlot);
            for (posSlot = LzmaBase.kEndPosModelIndex; posSlot < _distTableSize; posSlot++)
                _posSlotPrices[st + posSlot] += ((posSlot >> 1) - 1 - LzmaBase.kNumAlignBits) << RangeEncoder.kNumBitPriceShiftBits;

            int st2 = lenToPosState * LzmaBase.kNumFullDistances;
            int i;
            for (i = 0; i < LzmaBase.kStartPosModelIndex; i++) _distancesPrices[st2 + i] = _posSlotPrices[st + i];
            for (; i < LzmaBase.kNumFullDistances; i++) _distancesPrices[st2 + i] = _posSlotPrices[st + GetPosSlot(i)] + tempPrices[i];
        }
        _matchPriceCount = 0;
    }

    private void FillAlignPrices()
    {
        for (int i = 0; i < LzmaBase.kAlignTableSize; i++) _alignPrices[i] = _posAlignEncoder.ReverseGetPrice(i);
        _alignPriceCount = 0;
    }

    public bool SetAlgorithm(int algorithm) => true; // _fastMode = (algorithm == 0); _maxMode = (algorithm >= 2);

    public bool SetDictionarySize(int dictionarySize)
    {
        const int kDicLogSizeMaxCompress = 29;
        if (dictionarySize < 1 << LzmaBase.kDicLogSizeMin || dictionarySize > 1 << kDicLogSizeMaxCompress) return false;
        _dictionarySize = dictionarySize;
        int dicLogSize;
        for (dicLogSize = 0; dictionarySize > 1 << dicLogSize; dicLogSize++)
        {
        }
        _distTableSize = dicLogSize * 2;
        return true;
    }

    public bool SetNumFastBytes(int numFastBytes)
    {
        if (numFastBytes < 5 || numFastBytes > LzmaBase.kMatchMaxLen) return false;
        _numFastBytes = numFastBytes;
        return true;
    }

    public bool SetMatchFinder(int matchFinderIndex)
    {
        if (matchFinderIndex < 0 || matchFinderIndex > 2) return false;
        int matchFinderIndexPrev = _matchFinderType;
        _matchFinderType = matchFinderIndex;
        if (_matchFinder != null && matchFinderIndexPrev != _matchFinderType)
        {
            _dictionarySizePrev = -1;
            _matchFinder = null;
        }
        return true;
    }

    public bool SetLcLpPb(int lc, int lp, int pb)
    {
        if (lp < 0 || lp > LzmaBase.kNumLitPosStatesBitsEncodingMax || lc < 0 || lc > LzmaBase.kNumLitContextBitsMax || pb < 0 || pb > LzmaBase.kNumPosStatesBitsEncodingMax)
            return false;
        _numLiteralPosStateBits = lp;
        _numLiteralContextBits = lc;
        _posStateBits = pb;
        _posStateMask = (1 << _posStateBits) - 1;
        return true;
    }

    public void SetEndMarkerMode(bool endMarkerMode) => _writeEndMark = endMarkerMode;
}
