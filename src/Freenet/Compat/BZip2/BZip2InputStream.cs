namespace Freenet.Compat.BZip2;

/// <summary>
/// A bzip2 decompressor (org.apache.commons.compress.compressors.bzip2.BZip2CompressorInputStream):
/// reads one bzip2 stream starting with "BZh" and stops at its end-of-stream marker, verifying
/// the block and stream CRCs. Supports the old randomised blocks. Corrupt data raises IOException.
/// </summary>
public sealed class BZip2InputStream : Stream
{
    private const int MAX_ALPHA_SIZE = 258;
    private const int MAX_CODE_LEN = 23;
    private const int RUNA = 0;
    private const int RUNB = 1;
    private const int N_GROUPS = 6;
    private const int G_SIZE = 50;
    private const int MAX_SELECTORS = 2 + 900000 / G_SIZE;

    private static readonly int[] rNums =
    [
        619, 720, 127, 481, 931, 816, 813, 233, 566, 247, 985, 724, 205, 454, 863, 491, 741, 242, 949, 214, 
        733, 859, 335, 708, 621, 574, 73, 654, 730, 472, 419, 436, 278, 496, 867, 210, 399, 680, 480, 51, 
        878, 465, 811, 169, 869, 675, 611, 697, 867, 561, 862, 687, 507, 283, 482, 129, 807, 591, 733, 623, 
        150, 238, 59, 379, 684, 877, 625, 169, 643, 105, 170, 607, 520, 932, 727, 476, 693, 425, 174, 647, 
        73, 122, 335, 530, 442, 853, 695, 249, 445, 515, 909, 545, 703, 919, 874, 474, 882, 500, 594, 612, 
        641, 801, 220, 162, 819, 984, 589, 513, 495, 799, 161, 604, 958, 533, 221, 400, 386, 867, 600, 782, 
        382, 596, 414, 171, 516, 375, 682, 485, 911, 276, 98, 553, 163, 354, 666, 933, 424, 341, 533, 870, 
        227, 730, 475, 186, 263, 647, 537, 686, 600, 224, 469, 68, 770, 919, 190, 373, 294, 822, 808, 206, 
        184, 943, 795, 384, 383, 461, 404, 758, 839, 887, 715, 67, 618, 276, 204, 918, 873, 777, 604, 560, 
        951, 160, 578, 722, 79, 804, 96, 409, 713, 940, 652, 934, 970, 447, 318, 353, 859, 672, 112, 785, 
        645, 863, 803, 350, 139, 93, 354, 99, 820, 908, 609, 772, 154, 274, 580, 184, 79, 626, 630, 742, 
        653, 282, 762, 623, 680, 81, 927, 626, 789, 125, 411, 521, 938, 300, 821, 78, 343, 175, 128, 250, 
        170, 774, 972, 275, 999, 639, 495, 78, 352, 126, 857, 956, 358, 619, 580, 124, 737, 594, 701, 612, 
        669, 112, 134, 694, 363, 992, 809, 743, 168, 974, 944, 375, 748, 52, 600, 747, 642, 182, 862, 81, 
        344, 805, 988, 739, 511, 655, 814, 334, 249, 515, 897, 955, 664, 981, 649, 113, 974, 459, 893, 228, 
        433, 837, 553, 268, 926, 240, 102, 654, 459, 51, 686, 754, 806, 760, 493, 403, 415, 394, 687, 700, 
        946, 670, 656, 610, 738, 392, 760, 799, 887, 653, 978, 321, 576, 617, 626, 502, 894, 679, 243, 440, 
        680, 879, 194, 572, 640, 724, 926, 56, 204, 700, 707, 151, 457, 449, 797, 195, 791, 558, 945, 679, 
        297, 59, 87, 824, 713, 663, 412, 693, 342, 606, 134, 108, 571, 364, 631, 212, 174, 643, 304, 329, 
        343, 97, 430, 751, 497, 314, 983, 374, 822, 928, 140, 206, 73, 263, 980, 736, 876, 478, 430, 305, 
        170, 514, 364, 692, 829, 82, 855, 953, 676, 246, 369, 970, 294, 750, 807, 827, 150, 790, 288, 923, 
        804, 378, 215, 828, 592, 281, 565, 555, 710, 82, 896, 831, 547, 261, 524, 462, 293, 465, 502, 56, 
        661, 821, 976, 991, 658, 869, 905, 758, 745, 193, 768, 550, 608, 933, 378, 286, 215, 979, 792, 961, 
        61, 688, 793, 644, 986, 403, 106, 366, 905, 644, 372, 567, 466, 434, 645, 210, 389, 550, 919, 135, 
        780, 773, 635, 389, 707, 100, 626, 958, 165, 504, 920, 176, 193, 713, 857, 265, 203, 50, 668, 108, 
        645, 990, 626, 197, 510, 357, 358, 850, 858, 364, 936, 638
    ];

    private static readonly uint[] crc32Table = MakeCrcTable();

    private static uint[] MakeCrcTable()
    {
        var t = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i << 24;
            for (int j = 0; j < 8; j++) c = (c & 0x80000000) != 0 ? (c << 1) ^ 0x04c11db7 : c << 1;
            t[i] = c;
        }
        return t;
    }

    private readonly Stream input;
    private int blockSize100k;
    private uint bsBuff;
    private int bsLive;
    private uint computedCombinedCRC;
    private bool eos;
    private bool closed;

    // Current block
    private int[] tt;
    private int nblock;
    private int tPos;
    private int blockIndex;
    private uint blockCRC;
    private uint storedBlockCRC;
    private bool randomised;
    private int rNToGo, rTPos;

    // un-RLE state
    private int lastCh = -1;
    private int repeat;
    private int pendingRun;
    private int pendingCh;

    public BZip2InputStream(Stream input)
    {
        this.input = input;
        Init();
    }

    private int ReadRawByte()
    {
        int b = input.ReadByte();
        return b;
    }

    private uint BsR(int n)
    {
        while (bsLive < n)
        {
            int b = ReadRawByte();
            if (b < 0) throw new IOException("Unexpected end of stream");
            bsBuff = (bsBuff << 8) | (uint)b;
            bsLive += 8;
        }
        bsLive -= n;
        return (bsBuff >> bsLive) & ((1u << n) - 1);
    }

    private bool BsGetBit() => BsR(1) != 0;

    private uint BsGetUInt32() => (BsR(16) << 16) | BsR(16);

    private void Init()
    {
        int b = input.ReadByte(), z = input.ReadByte(), h = input.ReadByte();
        if (b != 'B' || z != 'Z' || h != 'h') throw new IOException("Stream is not in the BZip2 format");
        int level = input.ReadByte();
        if (level < '1' || level > '9') throw new IOException("BZip2 block size is invalid");
        blockSize100k = level - '0';
        tt = new int[blockSize100k * 100000];
        InitBlock();
    }

    private void InitBlock()
    {
        uint m1 = BsR(24), m2 = BsR(24);
        if (m1 == 0x177245 && m2 == 0x385090)
        {
            uint storedCombined = BsGetUInt32();
            if (storedCombined != computedCombinedCRC) throw new IOException("BZip2 CRC error");
            eos = true;
            return;
        }
        if (m1 != 0x314159 || m2 != 0x265359) throw new IOException("Bad block header");
        storedBlockCRC = BsGetUInt32();
        randomised = BsGetBit();
        int origPtr = (int)BsR(24);
        DecodeBlock(origPtr);
        blockCRC = 0xffffffff;
        lastCh = -1;
        repeat = 0;
        pendingRun = 0;
        rNToGo = 0;
        rTPos = 0;
    }

    private void DecodeBlock(int origPtr)
    {
        // Mapping table
        var inUse16 = new bool[16];
        var inUse = new bool[256];
        for (int i = 0; i < 16; i++) inUse16[i] = BsGetBit();
        for (int i = 0; i < 16; i++)
            if (inUse16[i])
                for (int j = 0; j < 16; j++)
                    if (BsGetBit()) inUse[i * 16 + j] = true;
        var seqToUnseq = new byte[256];
        int nInUse = 0;
        for (int i = 0; i < 256; i++)
            if (inUse[i]) seqToUnseq[nInUse++] = (byte)i;
        if (nInUse == 0) throw new IOException("BZip2: no symbols in use");
        int alphaSize = nInUse + 2;

        // Selectors
        int nGroups = (int)BsR(3);
        if (nGroups < 2 || nGroups > N_GROUPS) throw new IOException("BZip2: bad number of Huffman groups");
        int nSelectors = (int)BsR(15);
        if (nSelectors < 1) throw new IOException("BZip2: bad number of selectors");
        var selectorMtf = new byte[System.Math.Min(nSelectors, MAX_SELECTORS)];
        for (int i = 0; i < nSelectors; i++)
        {
            int j = 0;
            while (BsGetBit())
            {
                j++;
                if (j >= nGroups) throw new IOException("BZip2: bad selector");
            }
            // As libbzip2 1.0.8 does, ignore selectors beyond the maximum.
            if (i < MAX_SELECTORS) selectorMtf[i] = (byte)j;
        }
        nSelectors = System.Math.Min(nSelectors, MAX_SELECTORS);
        var selector = new byte[nSelectors];
        {
            var pos = new byte[N_GROUPS];
            for (int v = 0; v < nGroups; v++) pos[v] = (byte)v;
            for (int i = 0; i < nSelectors; i++)
            {
                int v = selectorMtf[i];
                byte tmp = pos[v];
                while (v > 0)
                {
                    pos[v] = pos[v - 1];
                    v--;
                }
                pos[0] = tmp;
                selector[i] = tmp;
            }
        }

        // Coding tables
        var len = new byte[nGroups][];
        for (int t = 0; t < nGroups; t++)
        {
            len[t] = new byte[alphaSize];
            int curr = (int)BsR(5);
            for (int i = 0; i < alphaSize; i++)
            {
                while (true)
                {
                    if (curr < 1 || curr > 20) throw new IOException("BZip2: bad code length");
                    if (!BsGetBit()) break;
                    if (!BsGetBit()) curr++;
                    else curr--;
                }
                len[t][i] = (byte)curr;
            }
        }

        // Decode tables
        var limit = new int[nGroups][];
        var @base = new int[nGroups][];
        var perm = new int[nGroups][];
        var minLens = new int[nGroups];
        for (int t = 0; t < nGroups; t++)
        {
            int minLen = 32, maxLen = 0;
            for (int i = 0; i < alphaSize; i++)
            {
                if (len[t][i] > maxLen) maxLen = len[t][i];
                if (len[t][i] < minLen) minLen = len[t][i];
            }
            limit[t] = new int[MAX_CODE_LEN];
            @base[t] = new int[MAX_CODE_LEN];
            perm[t] = new int[MAX_ALPHA_SIZE];
            HbCreateDecodeTables(limit[t], @base[t], perm[t], len[t], minLen, maxLen, alphaSize);
            minLens[t] = minLen;
        }

        // MTF / RLE2 decoding
        int EOB = nInUse + 1;
        int nblockMAX = 100000 * blockSize100k;
        var unzftab = new int[256];
        var yy = new byte[256];
        for (int i = 0; i < 256; i++) yy[i] = (byte)i;

        int groupNo = -1, groupPos = 0;
        int nb = 0;
        int es = -1, N = 1;
        int zt = 0, zn = 0;

        int NextSym()
        {
            if (groupPos == 0)
            {
                groupNo++;
                if (groupNo >= nSelectors) throw new IOException("BZip2: data error (selectors)");
                groupPos = G_SIZE;
                zt = selector[groupNo];
            }
            groupPos--;
            zn = minLens[zt];
            int zvec = (int)BsR(zn);
            while (true)
            {
                if (zn > 20) throw new IOException("BZip2: data error (code length)");
                if (zvec <= limit[zt][zn]) break;
                zn++;
                zvec = (zvec << 1) | (int)BsR(1);
            }
            int idx = zvec - @base[zt][zn];
            if (idx < 0 || idx >= MAX_ALPHA_SIZE) throw new IOException("BZip2: data error (symbol)");
            return perm[zt][idx];
        }

        int nextSym = NextSym();
        while (true)
        {
            if (nextSym == EOB) break;
            if (nextSym == RUNA || nextSym == RUNB)
            {
                es = -1;
                N = 1;
                do
                {
                    if (N >= 2 * 1024 * 1024) throw new IOException("BZip2: data error (run too long)");
                    if (nextSym == RUNA) es += N;
                    else es += 2 * N;
                    N *= 2;
                    nextSym = NextSym();
                } while (nextSym == RUNA || nextSym == RUNB);
                es++;
                byte uc = seqToUnseq[yy[0]];
                unzftab[uc] += es;
                if (nb + es > nblockMAX) throw new IOException("BZip2: data error (block overflow)");
                while (es > 0)
                {
                    tt[nb++] = uc;
                    es--;
                }
                continue;
            }
            if (nb >= nblockMAX) throw new IOException("BZip2: data error (block overflow)");
            {
                int nn = nextSym - 1;
                if (nn >= nInUse) throw new IOException("BZip2: data error (MTF index)");
                byte uc = yy[nn];
                Array.Copy(yy, 0, yy, 1, nn);
                yy[0] = uc;
                byte b = seqToUnseq[uc];
                unzftab[b]++;
                tt[nb++] = b;
            }
            nextSym = NextSym();
        }

        if (origPtr < 0 || origPtr >= nb) throw new IOException("BZip2: data error (origPtr)");

        // Inverse BWT
        var cftab = new int[257];
        cftab[0] = 0;
        for (int i = 1; i <= 256; i++) cftab[i] = unzftab[i - 1] + cftab[i - 1];
        for (int i = 0; i < nb; i++)
        {
            int uc = tt[i] & 0xff;
            tt[cftab[uc]] |= i << 8;
            cftab[uc]++;
        }
        tPos = tt[origPtr] >> 8;
        nblock = nb;
        blockIndex = 0;
    }

    private static void HbCreateDecodeTables(int[] limit, int[] @base, int[] perm, byte[] length, int minLen, int maxLen, int alphaSize)
    {
        int pp = 0;
        for (int i = minLen; i <= maxLen; i++)
            for (int j = 0; j < alphaSize; j++)
                if (length[j] == i) perm[pp++] = j;
        for (int i = 0; i < MAX_CODE_LEN; i++) @base[i] = 0;
        for (int i = 0; i < alphaSize; i++) @base[length[i] + 1]++;
        for (int i = 1; i < MAX_CODE_LEN; i++) @base[i] += @base[i - 1];
        for (int i = 0; i < MAX_CODE_LEN; i++) limit[i] = 0;
        int vec = 0;
        for (int i = minLen; i <= maxLen; i++)
        {
            vec += @base[i + 1] - @base[i];
            limit[i] = vec - 1;
            vec <<= 1;
        }
        for (int i = minLen + 1; i <= maxLen; i++) @base[i] = ((limit[i - 1] + 1) << 1) - @base[i];
    }

    /// <summary>The next byte of the BWT output (before RLE1 decoding), or -1 at the end of the block.</summary>
    private int NextBwtByte()
    {
        if (blockIndex >= nblock) return -1;
        tPos = tt[tPos];
        int ch = tPos & 0xff;
        tPos >>= 8;
        blockIndex++;
        if (randomised)
        {
            if (rNToGo == 0)
            {
                rNToGo = rNums[rTPos];
                rTPos++;
                if (rTPos == 512) rTPos = 0;
            }
            rNToGo--;
            ch ^= rNToGo == 1 ? 1 : 0;
        }
        return ch;
    }

    private void EndBlock()
    {
        blockCRC = ~blockCRC;
        if (blockCRC != storedBlockCRC) throw new IOException("BZip2 CRC error");
        computedCombinedCRC = (computedCombinedCRC << 1) | (computedCombinedCRC >> 31);
        computedCombinedCRC ^= blockCRC;
        InitBlock();
    }

    /// <summary>The next decompressed byte, or -1 at the end of the stream.</summary>
    private int ReadOne()
    {
        while (true)
        {
            if (eos) return -1;
            if (pendingRun > 0)
            {
                pendingRun--;
                blockCRC = (blockCRC << 8) ^ crc32Table[(blockCRC >> 24) ^ (uint)pendingCh];
                return pendingCh;
            }
            int ch = NextBwtByte();
            if (ch < 0)
            {
                EndBlock();
                continue;
            }
            if (repeat == 4)
            {
                // ch is a run length for the previous byte
                repeat = 0;
                lastCh = -1;
                if (ch > 0)
                {
                    pendingRun = ch;
                }
                continue;
            }
            if (ch == lastCh)
            {
                repeat++;
                if (repeat == 4) pendingCh = ch;
            }
            else
            {
                repeat = 1;
                lastCh = ch;
            }
            blockCRC = (blockCRC << 8) ^ crc32Table[(blockCRC >> 24) ^ (uint)ch];
            return ch;
        }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (closed) throw new IOException("Stream closed");
        int n = 0;
        while (n < count)
        {
            int b = ReadOne();
            if (b < 0) break;
            buffer[offset + n++] = (byte)b;
        }
        return n;
    }

    public override int ReadByte() => closed ? throw new IOException("Stream closed") : ReadOne();

    protected override void Dispose(bool disposing)
    {
        if (disposing && !closed)
        {
            closed = true;
            input.Dispose();
        }
        base.Dispose(disposing);
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
