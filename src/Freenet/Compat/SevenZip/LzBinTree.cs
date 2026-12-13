namespace Freenet.Compat.SevenZip;

/// <summary>
/// The LZ input window and binary-tree match finder (BT2/BT4) of the 7-Zip LZMA SDK for Java
/// (SevenZip.Compression.LZ.InWindow and BinTree), ported unchanged so the encoder makes exactly
/// the same choices as Freenet's Java build.
/// </summary>
internal sealed class LzBinTree
{
    // ---- InWindow ----
    private byte[] _bufferBase;
    private Stream _stream;
    private int _posLimit;
    private bool _streamEndWasReached;
    private int _pointerToLastSafePosition;
    private int _bufferOffset;
    private int _blockSize;
    private int _pos;
    private int _keepSizeBefore;
    private int _keepSizeAfter;
    private int _streamPos;

    private void MoveBlock()
    {
        int offset = _bufferOffset + _pos - _keepSizeBefore;
        // we need one additional byte, since MovePos moves on 1 byte.
        if (offset > 0) offset--;
        int numBytes = _bufferOffset + _streamPos - offset;
        // check negative offset ????
        for (int i = 0; i < numBytes; i++) _bufferBase[i] = _bufferBase[offset + i];
        _bufferOffset -= offset;
    }

    private void ReadBlock()
    {
        if (_streamEndWasReached) return;
        while (true)
        {
            int size = -_bufferOffset + _blockSize - _streamPos;
            if (size == 0) return;
            int numReadBytes = _stream.Read(_bufferBase, _bufferOffset + _streamPos, size);
            if (numReadBytes <= 0)
            {
                _posLimit = _streamPos;
                int pointerToPostion = _bufferOffset + _posLimit;
                if (pointerToPostion > _pointerToLastSafePosition) _posLimit = _pointerToLastSafePosition - _bufferOffset;
                _streamEndWasReached = true;
                return;
            }
            _streamPos += numReadBytes;
            if (_streamPos >= _pos + _keepSizeAfter) _posLimit = _streamPos - _keepSizeAfter;
        }
    }

    private void FreeBuffer() => _bufferBase = null;

    private void CreateWindow(int keepSizeBefore, int keepSizeAfter, int keepSizeReserv)
    {
        _keepSizeBefore = keepSizeBefore;
        _keepSizeAfter = keepSizeAfter;
        int blockSize = keepSizeBefore + keepSizeAfter + keepSizeReserv;
        if (_bufferBase == null || _blockSize != blockSize)
        {
            FreeBuffer();
            _blockSize = blockSize;
            _bufferBase = new byte[_blockSize];
        }
        _pointerToLastSafePosition = _blockSize - keepSizeAfter;
    }

    public void SetStream(Stream stream) => _stream = stream;

    public void ReleaseStream() => _stream = null;

    private void InitWindow()
    {
        _bufferOffset = 0;
        _pos = 0;
        _streamPos = 0;
        _streamEndWasReached = false;
        ReadBlock();
    }

    private void MovePosWindow()
    {
        _pos++;
        if (_pos > _posLimit)
        {
            int pointerToPostion = _bufferOffset + _pos;
            if (pointerToPostion > _pointerToLastSafePosition) MoveBlock();
            ReadBlock();
        }
    }

    public byte GetIndexByte(int index) => _bufferBase[_bufferOffset + _pos + index];

    /// <summary>Length of the match at index with the given distance (index + limit can be beyond the available bytes).</summary>
    public int GetMatchLen(int index, int distance, int limit)
    {
        if (_streamEndWasReached && _pos + index + limit > _streamPos) limit = _streamPos - (_pos + index);
        distance++;
        int pby = _bufferOffset + _pos + index;
        int i;
        for (i = 0; i < limit && _bufferBase[pby + i] == _bufferBase[pby + i - distance]; i++)
        {
        }
        return i;
    }

    public int GetNumAvailableBytes() => _streamPos - _pos;

    private void ReduceOffsetsWindow(int subValue)
    {
        _bufferOffset += subValue;
        _posLimit -= subValue;
        _pos -= subValue;
        _streamPos -= subValue;
    }

    // ---- BinTree ----
    private int _cyclicBufferPos;
    private int _cyclicBufferSize;
    private int _matchMaxLen;
    private int[] _son;
    private int[] _hash;
    private int _cutValue = 0xFF;
    private int _hashMask;
    private int _hashSizeSum;
    private bool HASH_ARRAY = true;

    private const int kHash2Size = 1 << 10;
    private const int kHash3Size = 1 << 16;
    private const int kBT2HashSize = 1 << 16;
    private const int kStartMaxLen = 1;
    private const int kHash3Offset = kHash2Size;
    private const int kEmptyHashValue = 0;
    private const int kMaxValForNormalize = (1 << 30) - 1;

    private int kNumHashDirectBytes;
    private int kMinMatchCheck = 4;
    private int kFixHashSize = kHash2Size + kHash3Size;

    public void SetType(int numHashBytes)
    {
        HASH_ARRAY = numHashBytes > 2;
        if (HASH_ARRAY)
        {
            kNumHashDirectBytes = 0;
            kMinMatchCheck = 4;
            kFixHashSize = kHash2Size + kHash3Size;
        }
        else
        {
            kNumHashDirectBytes = 2;
            kMinMatchCheck = 2 + 1;
            kFixHashSize = 0;
        }
    }

    public void Init()
    {
        InitWindow();
        for (int i = 0; i < _hashSizeSum; i++) _hash[i] = kEmptyHashValue;
        _cyclicBufferPos = 0;
        ReduceOffsetsWindow(-1);
    }

    public void MovePos()
    {
        if (++_cyclicBufferPos >= _cyclicBufferSize) _cyclicBufferPos = 0;
        MovePosWindow();
        if (_pos == kMaxValForNormalize) Normalize();
    }

    public bool Create(int historySize, int keepAddBufferBefore, int matchMaxLen, int keepAddBufferAfter)
    {
        if (historySize > kMaxValForNormalize - 256) return false;
        _cutValue = 16 + (matchMaxLen >> 1);
        int windowReservSize = (historySize + keepAddBufferBefore + matchMaxLen + keepAddBufferAfter) / 2 + 256;
        CreateWindow(historySize + keepAddBufferBefore, matchMaxLen + keepAddBufferAfter, windowReservSize);
        _matchMaxLen = matchMaxLen;
        int cyclicBufferSize = historySize + 1;
        if (_cyclicBufferSize != cyclicBufferSize) _son = new int[(_cyclicBufferSize = cyclicBufferSize) * 2];
        int hs = kBT2HashSize;
        if (HASH_ARRAY)
        {
            hs = historySize - 1;
            hs |= hs >> 1;
            hs |= hs >> 2;
            hs |= hs >> 4;
            hs |= hs >> 8;
            hs >>= 1;
            hs |= 0xFFFF;
            if (hs > 1 << 24) hs >>= 1;
            _hashMask = hs;
            hs++;
            hs += kFixHashSize;
        }
        if (hs != _hashSizeSum) _hash = new int[_hashSizeSum = hs];
        return true;
    }

    private static readonly int[] CrcTable = MakeCrcTable();

    private static int[] MakeCrcTable()
    {
        var t = new int[256];
        for (int i = 0; i < 256; i++)
        {
            int r = i;
            for (int j = 0; j < 8; j++) r = (r & 1) != 0 ? (r >>> 1) ^ unchecked((int)0xEDB88320) : r >>> 1;
            t[i] = r;
        }
        return t;
    }

    public int GetMatches(int[] distances)
    {
        int lenLimit;
        if (_pos + _matchMaxLen <= _streamPos)
        {
            lenLimit = _matchMaxLen;
        }
        else
        {
            lenLimit = _streamPos - _pos;
            if (lenLimit < kMinMatchCheck)
            {
                MovePos();
                return 0;
            }
        }

        int offset = 0;
        int matchMinPos = _pos > _cyclicBufferSize ? _pos - _cyclicBufferSize : 0;
        int cur = _bufferOffset + _pos;
        int maxLen = kStartMaxLen; // to avoid items for len < hashSize;
        int hashValue, hash2Value = 0, hash3Value = 0;
        byte[] buf = _bufferBase;

        if (HASH_ARRAY)
        {
            int temp = CrcTable[buf[cur]] ^ buf[cur + 1];
            hash2Value = temp & (kHash2Size - 1);
            temp ^= buf[cur + 2] << 8;
            hash3Value = temp & (kHash3Size - 1);
            hashValue = (temp ^ (CrcTable[buf[cur + 3]] << 5)) & _hashMask;
        }
        else
        {
            hashValue = buf[cur] ^ (buf[cur + 1] << 8);
        }

        int curMatch = _hash[kFixHashSize + hashValue];
        if (HASH_ARRAY)
        {
            int curMatch2 = _hash[hash2Value];
            int curMatch3 = _hash[kHash3Offset + hash3Value];
            _hash[hash2Value] = _pos;
            _hash[kHash3Offset + hash3Value] = _pos;
            if (curMatch2 > matchMinPos && buf[_bufferOffset + curMatch2] == buf[cur])
            {
                distances[offset++] = maxLen = 2;
                distances[offset++] = _pos - curMatch2 - 1;
            }
            if (curMatch3 > matchMinPos && buf[_bufferOffset + curMatch3] == buf[cur])
            {
                if (curMatch3 == curMatch2) offset -= 2;
                distances[offset++] = maxLen = 3;
                distances[offset++] = _pos - curMatch3 - 1;
                curMatch2 = curMatch3;
            }
            if (offset != 0 && curMatch2 == curMatch)
            {
                offset -= 2;
                maxLen = kStartMaxLen;
            }
        }

        _hash[kFixHashSize + hashValue] = _pos;

        int ptr0 = (_cyclicBufferPos << 1) + 1;
        int ptr1 = _cyclicBufferPos << 1;
        int len0, len1;
        len0 = len1 = kNumHashDirectBytes;

        if (kNumHashDirectBytes != 0 && curMatch > matchMinPos &&
            buf[_bufferOffset + curMatch + kNumHashDirectBytes] != buf[cur + kNumHashDirectBytes])
        {
            distances[offset++] = maxLen = kNumHashDirectBytes;
            distances[offset++] = _pos - curMatch - 1;
        }

        int count = _cutValue;
        while (true)
        {
            if (curMatch <= matchMinPos || count-- == 0)
            {
                _son[ptr0] = _son[ptr1] = kEmptyHashValue;
                break;
            }
            int delta = _pos - curMatch;
            int cyclicPos = (delta <= _cyclicBufferPos ? _cyclicBufferPos - delta : _cyclicBufferPos - delta + _cyclicBufferSize) << 1;

            int pby1 = _bufferOffset + curMatch;
            int len = System.Math.Min(len0, len1);
            if (buf[pby1 + len] == buf[cur + len])
            {
                while (++len != lenLimit)
                    if (buf[pby1 + len] != buf[cur + len]) break;
                if (maxLen < len)
                {
                    distances[offset++] = maxLen = len;
                    distances[offset++] = delta - 1;
                    if (len == lenLimit)
                    {
                        _son[ptr1] = _son[cyclicPos];
                        _son[ptr0] = _son[cyclicPos + 1];
                        break;
                    }
                }
            }
            if (buf[pby1 + len] < buf[cur + len])
            {
                _son[ptr1] = curMatch;
                ptr1 = cyclicPos + 1;
                curMatch = _son[ptr1];
                len1 = len;
            }
            else
            {
                _son[ptr0] = curMatch;
                ptr0 = cyclicPos;
                curMatch = _son[ptr0];
                len0 = len;
            }
        }
        MovePos();
        return offset;
    }

    public void Skip(int num)
    {
        do
        {
            int lenLimit;
            if (_pos + _matchMaxLen <= _streamPos)
            {
                lenLimit = _matchMaxLen;
            }
            else
            {
                lenLimit = _streamPos - _pos;
                if (lenLimit < kMinMatchCheck)
                {
                    MovePos();
                    continue;
                }
            }

            int matchMinPos = _pos > _cyclicBufferSize ? _pos - _cyclicBufferSize : 0;
            int cur = _bufferOffset + _pos;
            byte[] buf = _bufferBase;

            int hashValue;
            if (HASH_ARRAY)
            {
                int temp = CrcTable[buf[cur]] ^ buf[cur + 1];
                int hash2Value = temp & (kHash2Size - 1);
                _hash[hash2Value] = _pos;
                temp ^= buf[cur + 2] << 8;
                int hash3Value = temp & (kHash3Size - 1);
                _hash[kHash3Offset + hash3Value] = _pos;
                hashValue = (temp ^ (CrcTable[buf[cur + 3]] << 5)) & _hashMask;
            }
            else
            {
                hashValue = buf[cur] ^ (buf[cur + 1] << 8);
            }

            int curMatch = _hash[kFixHashSize + hashValue];
            _hash[kFixHashSize + hashValue] = _pos;

            int ptr0 = (_cyclicBufferPos << 1) + 1;
            int ptr1 = _cyclicBufferPos << 1;
            int len0, len1;
            len0 = len1 = kNumHashDirectBytes;

            int count = _cutValue;
            while (true)
            {
                if (curMatch <= matchMinPos || count-- == 0)
                {
                    _son[ptr0] = _son[ptr1] = kEmptyHashValue;
                    break;
                }
                int delta = _pos - curMatch;
                int cyclicPos = (delta <= _cyclicBufferPos ? _cyclicBufferPos - delta : _cyclicBufferPos - delta + _cyclicBufferSize) << 1;
                int pby1 = _bufferOffset + curMatch;
                int len = System.Math.Min(len0, len1);
                if (buf[pby1 + len] == buf[cur + len])
                {
                    while (++len != lenLimit)
                        if (buf[pby1 + len] != buf[cur + len]) break;
                    if (len == lenLimit)
                    {
                        _son[ptr1] = _son[cyclicPos];
                        _son[ptr0] = _son[cyclicPos + 1];
                        break;
                    }
                }
                if (buf[pby1 + len] < buf[cur + len])
                {
                    _son[ptr1] = curMatch;
                    ptr1 = cyclicPos + 1;
                    curMatch = _son[ptr1];
                    len1 = len;
                }
                else
                {
                    _son[ptr0] = curMatch;
                    ptr0 = cyclicPos;
                    curMatch = _son[ptr0];
                    len0 = len;
                }
            }
            MovePos();
        } while (--num != 0);
    }

    private static void NormalizeLinks(int[] items, int numItems, int subValue)
    {
        for (int i = 0; i < numItems; i++)
        {
            int value = items[i];
            if (value <= subValue) value = kEmptyHashValue;
            else value -= subValue;
            items[i] = value;
        }
    }

    private void Normalize()
    {
        int subValue = _pos - _cyclicBufferSize;
        NormalizeLinks(_son, _cyclicBufferSize * 2, subValue);
        NormalizeLinks(_hash, _hashSizeSum, subValue);
        ReduceOffsetsWindow(subValue);
    }

    public void SetCutValue(int cutValue) => _cutValue = cutValue;
}

/// <summary>The LZ output window. (SevenZip.Compression.LZ.OutWindow)</summary>
internal sealed class LzOutWindow
{
    private byte[] _buffer;
    private int _pos;
    private int _windowSize;
    private int _streamPos;
    private Stream _stream;

    public void Create(int windowSize)
    {
        if (_buffer == null || _windowSize != windowSize) _buffer = new byte[windowSize];
        _windowSize = windowSize;
        _pos = 0;
        _streamPos = 0;
    }

    public void SetStream(Stream stream)
    {
        ReleaseStream();
        _stream = stream;
    }

    public void ReleaseStream()
    {
        Flush();
        _stream = null;
    }

    public void Init(bool solid)
    {
        if (!solid)
        {
            _streamPos = 0;
            _pos = 0;
        }
    }

    public void Flush()
    {
        int size = _pos - _streamPos;
        if (size == 0) return;
        _stream.Write(_buffer, _streamPos, size);
        if (_pos >= _windowSize) _pos = 0;
        _streamPos = _pos;
    }

    public void CopyBlock(int distance, int len)
    {
        int pos = _pos - distance - 1;
        if (pos < 0) pos += _windowSize;
        for (; len != 0; len--)
        {
            if (pos >= _windowSize) pos = 0;
            _buffer[_pos++] = _buffer[pos++];
            if (_pos >= _windowSize) Flush();
        }
    }

    public void PutByte(byte b)
    {
        _buffer[_pos++] = b;
        if (_pos >= _windowSize) Flush();
    }

    public byte GetByte(int distance)
    {
        int pos = _pos - distance - 1;
        if (pos < 0) pos += _windowSize;
        return _buffer[pos];
    }
}
