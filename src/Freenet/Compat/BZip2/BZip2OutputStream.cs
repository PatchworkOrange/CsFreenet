namespace Freenet.Compat.BZip2;

/// <summary>
/// A bzip2 compressor producing the same bytes as libbzip2 1.0.8 (compress.c, huffman.c and the
/// input handling of bzlib.c), as used through Apache Commons Compress's
/// BZip2CompressorOutputStream by Freenet's Java node. Writes the full stream including the "BZh9"
/// header. Equivalent to org.apache.commons.compress.compressors.bzip2.BZip2CompressorOutputStream.
/// </summary>
public sealed class BZip2OutputStream : Stream
{
    private const int BZ_RUNA = 0;
    private const int BZ_RUNB = 1;
    private const int BZ_N_GROUPS = 6;
    private const int BZ_G_SIZE = 50;
    private const int BZ_N_ITERS = 4;
    private const int BZ_MAX_ALPHA_SIZE = 258;
    private const int BZ_MAX_SELECTORS = 2 + 900000 / BZ_G_SIZE;
    private const int BZ_LESSER_ICOST = 0;
    private const int BZ_GREATER_ICOST = 15;

    /// <summary>libbzip2 limits code lengths to 17 bits (older versions and Commons Compress may use 20).</summary>
    internal static int HuffmanMaxLen = 17;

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

    private readonly Stream output;
    private readonly int blockSize100k;
    private readonly int nblockMAX;
    private readonly int workFactor;

    private readonly byte[] block;
    private readonly ushort[] quadrant;
    private readonly int[] ptr;
    private readonly ushort[] mtfv;
    private readonly BZip2BlockSort sorter;

    private int nblock;
    private uint blockCRC;
    private uint combinedCRC;
    private readonly bool[] inUse = new bool[256];
    private int nInUse;
    private readonly byte[] unseqToSeq = new byte[256];
    private readonly int[] mtfFreq = new int[BZ_MAX_ALPHA_SIZE];
    private int nMTF;
    private readonly byte[] selector = new byte[BZ_MAX_SELECTORS];
    private readonly byte[] selectorMtf = new byte[BZ_MAX_SELECTORS];
    private readonly byte[][] len = Jagged(BZ_N_GROUPS, BZ_MAX_ALPHA_SIZE);
    private readonly int[][] code = JaggedInt(BZ_N_GROUPS, BZ_MAX_ALPHA_SIZE);
    private readonly int[][] rfreq = JaggedInt(BZ_N_GROUPS, BZ_MAX_ALPHA_SIZE);
    private readonly uint[][] len_pack = JaggedUInt(BZ_MAX_ALPHA_SIZE, 4);
    private int blockNo;
    private int origPtr;

    // run-length state (state_in_ch == 256 means none)
    private int state_in_ch = 256;
    private int state_in_len;

    // bit writer
    private uint bsBuff;
    private int bsLive;
    private readonly MemoryStream zbits = new();

    private bool finished;
    private bool closed;

    private static byte[][] Jagged(int a, int b) => Enumerable.Range(0, a).Select(_ => new byte[b]).ToArray();
    private static int[][] JaggedInt(int a, int b) => Enumerable.Range(0, a).Select(_ => new int[b]).ToArray();
    private static uint[][] JaggedUInt(int a, int b) => Enumerable.Range(0, a).Select(_ => new uint[b]).ToArray();

    public const int MAX_BLOCKSIZE = 9;

    public BZip2OutputStream(Stream output) : this(output, MAX_BLOCKSIZE) { }

    public BZip2OutputStream(Stream output, int blockSize100k, int workFactor = 30)
    {
        if (blockSize100k < 1 || blockSize100k > 9) throw new ArgumentException("blockSize(" + blockSize100k + ") should be between 1 and 9");
        this.output = output;
        this.blockSize100k = blockSize100k;
        this.workFactor = workFactor == 0 ? 30 : workFactor;
        int n = 100000 * blockSize100k;
        nblockMAX = n - 19;
        block = new byte[n + BZip2BlockSort.BZ_N_OVERSHOOT];
        quadrant = new ushort[n + BZip2BlockSort.BZ_N_OVERSHOOT];
        ptr = new int[n];
        mtfv = new ushort[n + 1];
        sorter = new BZip2BlockSort(n);
        PrepareNewBlock();
    }

    private void PrepareNewBlock()
    {
        nblock = 0;
        blockCRC = 0xffffffff;
        Array.Clear(inUse);
        blockNo++;
    }

    private void UpdateCrc(byte ch) => blockCRC = (blockCRC << 8) ^ crc32Table[(blockCRC >> 24) ^ ch];

    private void AddPairToBlock()
    {
        byte ch = (byte)state_in_ch;
        for (int i = 0; i < state_in_len; i++) UpdateCrc(ch);
        inUse[state_in_ch] = true;
        switch (state_in_len)
        {
            case 1:
                block[nblock++] = ch;
                break;
            case 2:
                block[nblock++] = ch;
                block[nblock++] = ch;
                break;
            case 3:
                block[nblock++] = ch;
                block[nblock++] = ch;
                block[nblock++] = ch;
                break;
            default:
                inUse[state_in_len - 4] = true;
                block[nblock++] = ch;
                block[nblock++] = ch;
                block[nblock++] = ch;
                block[nblock++] = ch;
                block[nblock++] = (byte)(state_in_len - 4);
                break;
        }
    }

    private void FlushRL()
    {
        if (state_in_ch < 256) AddPairToBlock();
        state_in_ch = 256;
        state_in_len = 0;
    }

    private void AddCharToBlock(int zchh)
    {
        if (zchh != state_in_ch && state_in_len == 1)
        {
            // fast track the common case
            byte ch = (byte)state_in_ch;
            UpdateCrc(ch);
            inUse[state_in_ch] = true;
            block[nblock++] = ch;
            state_in_ch = zchh;
        }
        else if (zchh != state_in_ch || state_in_len == 255)
        {
            if (state_in_ch < 256) AddPairToBlock();
            state_in_ch = zchh;
            state_in_len = 1;
        }
        else
        {
            state_in_len++;
        }
    }

    public override void Write(byte[] buf, int offset, int count)
    {
        if (finished) throw new IOException("Stream closed");
        int end = offset + count;
        while (offset < end)
        {
            if (nblock >= nblockMAX)
            {
                CompressBlock(false);
                PrepareNewBlock();
            }
            AddCharToBlock(buf[offset++]);
        }
    }

    public override void WriteByte(byte value) => Write([value], 0, 1);

    /// <summary>Write the last block and the end-of-stream marker (does not close the underlying stream).</summary>
    public void Finish()
    {
        if (finished) return;
        if (nblock >= nblockMAX)
        {
            CompressBlock(false);
            PrepareNewBlock();
        }
        FlushRL();
        CompressBlock(true);
        finished = true;
    }

    // ---------------- bit stream ----------------

    private void BsNeedW()
    {
        while (bsLive >= 8)
        {
            zbits.WriteByte((byte)(bsBuff >> 24));
            bsBuff <<= 8;
            bsLive -= 8;
        }
    }

    private void BsW(int n, uint v)
    {
        BsNeedW();
        bsBuff |= v << (32 - bsLive - n);
        bsLive += n;
    }

    private void BsPutUInt32(uint u)
    {
        BsW(8, (u >> 24) & 0xff);
        BsW(8, (u >> 16) & 0xff);
        BsW(8, (u >> 8) & 0xff);
        BsW(8, u & 0xff);
    }

    private void BsPutUChar(byte c) => BsW(8, c);

    private void BsFinishWrite()
    {
        while (bsLive > 0)
        {
            zbits.WriteByte((byte)(bsBuff >> 24));
            bsBuff <<= 8;
            bsLive -= 8;
        }
    }

    private void FlushZBits()
    {
        if (zbits.Length == 0) return;
        output.Write(zbits.GetBuffer(), 0, (int)zbits.Length);
        zbits.SetLength(0);
    }

    // ---------------- compress.c ----------------

    private void MakeMapsE()
    {
        nInUse = 0;
        for (int i = 0; i < 256; i++)
        {
            if (inUse[i])
            {
                unseqToSeq[i] = (byte)nInUse;
                nInUse++;
            }
        }
    }

    private void GenerateMTFValues()
    {
        var yy = new byte[256];
        int i, j;
        int zPend;
        int wr;
        int EOB;

        MakeMapsE();
        EOB = nInUse + 1;

        for (i = 0; i <= EOB; i++) mtfFreq[i] = 0;

        wr = 0;
        zPend = 0;
        for (i = 0; i < nInUse; i++) yy[i] = (byte)i;

        for (i = 0; i < nblock; i++)
        {
            byte ll_i;
            j = ptr[i] - 1;
            if (j < 0) j += nblock;
            ll_i = unseqToSeq[block[j]];

            if (yy[0] == ll_i)
            {
                zPend++;
            }
            else
            {
                if (zPend > 0)
                {
                    zPend--;
                    while (true)
                    {
                        if ((zPend & 1) != 0)
                        {
                            mtfv[wr] = BZ_RUNB;
                            wr++;
                            mtfFreq[BZ_RUNB]++;
                        }
                        else
                        {
                            mtfv[wr] = BZ_RUNA;
                            wr++;
                            mtfFreq[BZ_RUNA]++;
                        }
                        if (zPend < 2) break;
                        zPend = (zPend - 2) / 2;
                    }
                    zPend = 0;
                }
                {
                    byte rtmp = yy[1];
                    yy[1] = yy[0];
                    int ryy_j = 1;
                    byte rll_i = ll_i;
                    while (rll_i != rtmp)
                    {
                        ryy_j++;
                        byte rtmp2 = rtmp;
                        rtmp = yy[ryy_j];
                        yy[ryy_j] = rtmp2;
                    }
                    yy[0] = rtmp;
                    j = ryy_j;
                    mtfv[wr] = (ushort)(j + 1);
                    wr++;
                    mtfFreq[j + 1]++;
                }
            }
        }

        if (zPend > 0)
        {
            zPend--;
            while (true)
            {
                if ((zPend & 1) != 0)
                {
                    mtfv[wr] = BZ_RUNB;
                    wr++;
                    mtfFreq[BZ_RUNB]++;
                }
                else
                {
                    mtfv[wr] = BZ_RUNA;
                    wr++;
                    mtfFreq[BZ_RUNA]++;
                }
                if (zPend < 2) break;
                zPend = (zPend - 2) / 2;
            }
        }

        mtfv[wr] = (ushort)EOB;
        wr++;
        mtfFreq[EOB]++;

        nMTF = wr;
    }

    private void SendMTFValues()
    {
        int v, t, i, j, gs, ge, totc, bt, bc, iter;
        int nSelectors = 0, alphaSize, minLen, maxLen, selCtr;
        int nGroups;
        var cost = new ushort[BZ_N_GROUPS];
        var fave = new int[BZ_N_GROUPS];

        alphaSize = nInUse + 2;
        for (t = 0; t < BZ_N_GROUPS; t++)
            for (v = 0; v < alphaSize; v++)
                len[t][v] = BZ_GREATER_ICOST;

        // Decide how many coding tables to use
        if (nMTF <= 0) throw new InvalidOperationException("bzip2 internal error 3001");
        if (nMTF < 200) nGroups = 2;
        else if (nMTF < 600) nGroups = 3;
        else if (nMTF < 1200) nGroups = 4;
        else if (nMTF < 2400) nGroups = 5;
        else nGroups = 6;

        // Generate an initial set of coding tables
        {
            int nPart, remF, tFreq, aFreq;

            nPart = nGroups;
            remF = nMTF;
            gs = 0;
            while (nPart > 0)
            {
                tFreq = remF / nPart;
                ge = gs - 1;
                aFreq = 0;
                while (aFreq < tFreq && ge < alphaSize - 1)
                {
                    ge++;
                    aFreq += mtfFreq[ge];
                }

                if (ge > gs && nPart != nGroups && nPart != 1 && (nGroups - nPart) % 2 == 1)
                {
                    aFreq -= mtfFreq[ge];
                    ge--;
                }

                for (v = 0; v < alphaSize; v++)
                {
                    if (v >= gs && v <= ge) len[nPart - 1][v] = BZ_LESSER_ICOST;
                    else len[nPart - 1][v] = BZ_GREATER_ICOST;
                }

                nPart--;
                gs = ge + 1;
                remF -= aFreq;
            }
        }

        // Iterate up to BZ_N_ITERS times to improve the tables.
        for (iter = 0; iter < BZ_N_ITERS; iter++)
        {
            for (t = 0; t < nGroups; t++) fave[t] = 0;

            for (t = 0; t < nGroups; t++)
                for (v = 0; v < alphaSize; v++)
                    rfreq[t][v] = 0;

            // Set up an auxiliary length table which is used to fast-track the common case
            // (nGroups == 6).
            if (nGroups == 6)
            {
                for (v = 0; v < alphaSize; v++)
                {
                    len_pack[v][0] = ((uint)len[1][v] << 16) | len[0][v];
                    len_pack[v][1] = ((uint)len[3][v] << 16) | len[2][v];
                    len_pack[v][2] = ((uint)len[5][v] << 16) | len[4][v];
                }
            }

            nSelectors = 0;
            totc = 0;
            gs = 0;
            while (true)
            {
                // Set group start & end marks.
                if (gs >= nMTF) break;
                ge = gs + BZ_G_SIZE - 1;
                if (ge >= nMTF) ge = nMTF - 1;

                // Calculate the cost of this group as coded by each of the coding tables.
                for (t = 0; t < nGroups; t++) cost[t] = 0;

                if (nGroups == 6 && 50 == ge - gs + 1)
                {
                    uint cost01 = 0, cost23 = 0, cost45 = 0;
                    for (int nn = 0; nn < 50; nn++)
                    {
                        ushort icv = mtfv[gs + nn];
                        cost01 += len_pack[icv][0];
                        cost23 += len_pack[icv][1];
                        cost45 += len_pack[icv][2];
                    }
                    cost[0] = (ushort)(cost01 & 0xffff);
                    cost[1] = (ushort)(cost01 >> 16);
                    cost[2] = (ushort)(cost23 & 0xffff);
                    cost[3] = (ushort)(cost23 >> 16);
                    cost[4] = (ushort)(cost45 & 0xffff);
                    cost[5] = (ushort)(cost45 >> 16);
                }
                else
                {
                    // slow version which correctly handles all situations
                    for (i = gs; i <= ge; i++)
                    {
                        ushort icv = mtfv[i];
                        for (t = 0; t < nGroups; t++) cost[t] += len[t][icv];
                    }
                }

                // Find the coding table which is best for this group, and record its identity in
                // the selector table.
                bc = 999999999;
                bt = -1;
                for (t = 0; t < nGroups; t++)
                {
                    if (cost[t] < bc)
                    {
                        bc = cost[t];
                        bt = t;
                    }
                }
                totc += bc;
                fave[bt]++;
                selector[nSelectors] = (byte)bt;
                nSelectors++;

                // Increment the symbol frequencies for the selected table.
                for (i = gs; i <= ge; i++) rfreq[bt][mtfv[i]]++;

                gs = ge + 1;
            }

            // Recompute the tables based on the accumulated frequencies.
            for (t = 0; t < nGroups; t++) HbMakeCodeLengths(len[t], rfreq[t], alphaSize, HuffmanMaxLen);
        }

        if (!(nGroups < 8)) throw new InvalidOperationException("bzip2 internal error 3002");
        if (!(nSelectors < 32768 && nSelectors <= BZ_MAX_SELECTORS)) throw new InvalidOperationException("bzip2 internal error 3003");

        // Compute MTF values for the selectors.
        {
            var pos = new byte[BZ_N_GROUPS];
            byte ll_i, tmp2, tmp;
            for (i = 0; i < nGroups; i++) pos[i] = (byte)i;
            for (i = 0; i < nSelectors; i++)
            {
                ll_i = selector[i];
                j = 0;
                tmp = pos[j];
                while (ll_i != tmp)
                {
                    j++;
                    tmp2 = tmp;
                    tmp = pos[j];
                    pos[j] = tmp2;
                }
                pos[0] = tmp;
                selectorMtf[i] = (byte)j;
            }
        }

        // Assign actual codes for the tables.
        for (t = 0; t < nGroups; t++)
        {
            minLen = 32;
            maxLen = 0;
            for (i = 0; i < alphaSize; i++)
            {
                if (len[t][i] > maxLen) maxLen = len[t][i];
                if (len[t][i] < minLen) minLen = len[t][i];
            }
            if (maxLen > HuffmanMaxLen) throw new InvalidOperationException("bzip2 internal error 3004");
            if (minLen < 1) throw new InvalidOperationException("bzip2 internal error 3005");
            HbAssignCodes(code[t], len[t], minLen, maxLen, alphaSize);
        }

        // Transmit the mapping table.
        {
            var inUse16 = new bool[16];
            for (i = 0; i < 16; i++)
            {
                inUse16[i] = false;
                for (j = 0; j < 16; j++)
                    if (inUse[i * 16 + j]) inUse16[i] = true;
            }

            for (i = 0; i < 16; i++) BsW(1, inUse16[i] ? 1u : 0u);

            for (i = 0; i < 16; i++)
                if (inUse16[i])
                    for (j = 0; j < 16; j++)
                        BsW(1, inUse[i * 16 + j] ? 1u : 0u);
        }

        // Now the selectors.
        BsW(3, (uint)nGroups);
        BsW(15, (uint)nSelectors);
        for (i = 0; i < nSelectors; i++)
        {
            for (j = 0; j < selectorMtf[i]; j++) BsW(1, 1);
            BsW(1, 0);
        }

        // Now the coding tables.
        for (t = 0; t < nGroups; t++)
        {
            int curr = len[t][0];
            BsW(5, (uint)curr);
            for (i = 0; i < alphaSize; i++)
            {
                while (curr < len[t][i])
                {
                    BsW(2, 2);
                    curr++; // 10
                }
                while (curr > len[t][i])
                {
                    BsW(2, 3);
                    curr--; // 11
                }
                BsW(1, 0);
            }
        }

        // And finally, the block data proper
        selCtr = 0;
        gs = 0;
        while (true)
        {
            if (gs >= nMTF) break;
            ge = gs + BZ_G_SIZE - 1;
            if (ge >= nMTF) ge = nMTF - 1;
            int sel = selector[selCtr];
            if (sel >= nGroups) throw new InvalidOperationException("bzip2 internal error 3006");
            byte[] lenSel = len[sel];
            int[] codeSel = code[sel];
            for (i = gs; i <= ge; i++) BsW(lenSel[mtfv[i]], (uint)codeSel[mtfv[i]]);
            gs = ge + 1;
            selCtr++;
        }
        if (selCtr != nSelectors) throw new InvalidOperationException("bzip2 internal error 3007");
    }

    private void CompressBlock(bool isLastBlock)
    {
        if (nblock > 0)
        {
            blockCRC = ~blockCRC;
            combinedCRC = (combinedCRC << 1) | (combinedCRC >> 31);
            combinedCRC ^= blockCRC;
            origPtr = sorter.BlockSort(ptr, block, quadrant, nblock, workFactor);
        }

        if (blockNo == 1)
        {
            bsLive = 0;
            bsBuff = 0;
            BsPutUChar((byte)'B');
            BsPutUChar((byte)'Z');
            BsPutUChar((byte)'h');
            BsPutUChar((byte)('0' + blockSize100k));
        }

        if (nblock > 0)
        {
            BsPutUChar(0x31);
            BsPutUChar(0x41);
            BsPutUChar(0x59);
            BsPutUChar(0x26);
            BsPutUChar(0x53);
            BsPutUChar(0x59);

            // Now the block's CRC, so it is in a known place.
            BsPutUInt32(blockCRC);

            // Now a single bit indicating (non-)randomisation. As of version 0.9.5, we use a
            // better sorting algorithm which makes randomisation unnecessary.
            BsW(1, 0);

            BsW(24, (uint)origPtr);
            GenerateMTFValues();
            SendMTFValues();
        }

        // If this is the last block, add the stream trailer.
        if (isLastBlock)
        {
            BsPutUChar(0x17);
            BsPutUChar(0x72);
            BsPutUChar(0x45);
            BsPutUChar(0x38);
            BsPutUChar(0x50);
            BsPutUChar(0x90);
            BsPutUInt32(combinedCRC);
            BsFinishWrite();
        }
        FlushZBits();
    }

    // ---------------- huffman.c ----------------

    private static int WEIGHTOF(int zz0) => zz0 & unchecked((int)0xffffff00);
    private static int DEPTHOF(int zz1) => zz1 & 0x000000ff;
    private static int ADDWEIGHTS(int zw1, int zw2) => (WEIGHTOF(zw1) + WEIGHTOF(zw2)) | (1 + System.Math.Max(DEPTHOF(zw1), DEPTHOF(zw2)));

    internal static void HbMakeCodeLengths(byte[] len, int[] freq, int alphaSize, int maxLen)
    {
        // Nodes and heap entries run from 1. Entry 0 for both the heap and nodes is a sentinel.
        int nNodes, nHeap, n1, n2, i, j, k;
        bool tooLong;

        var heap = new int[BZ_MAX_ALPHA_SIZE + 2];
        var weight = new int[BZ_MAX_ALPHA_SIZE * 2];
        var parent = new int[BZ_MAX_ALPHA_SIZE * 2];

        for (i = 0; i < alphaSize; i++) weight[i + 1] = (freq[i] == 0 ? 1 : freq[i]) << 8;

        while (true)
        {
            nNodes = alphaSize;
            nHeap = 0;

            heap[0] = 0;
            weight[0] = 0;
            parent[0] = -2;

            for (i = 1; i <= alphaSize; i++)
            {
                parent[i] = -1;
                nHeap++;
                heap[nHeap] = i;
                UpHeap(heap, weight, nHeap);
            }

            while (nHeap > 1)
            {
                n1 = heap[1];
                heap[1] = heap[nHeap];
                nHeap--;
                DownHeap(heap, weight, nHeap, 1);
                n2 = heap[1];
                heap[1] = heap[nHeap];
                nHeap--;
                DownHeap(heap, weight, nHeap, 1);
                nNodes++;
                parent[n1] = parent[n2] = nNodes;
                weight[nNodes] = ADDWEIGHTS(weight[n1], weight[n2]);
                parent[nNodes] = -1;
                nHeap++;
                heap[nHeap] = nNodes;
                UpHeap(heap, weight, nHeap);
            }

            tooLong = false;
            for (i = 1; i <= alphaSize; i++)
            {
                j = 0;
                k = i;
                while (parent[k] >= 0)
                {
                    k = parent[k];
                    j++;
                }
                len[i - 1] = (byte)j;
                if (j > maxLen) tooLong = true;
            }

            if (!tooLong) break;

            // 17 Oct 04: keep-going condition for the following loop used to be 'i < alphaSize',
            // which missed the last element, theoretically leading to the possibility of the
            // compressor looping. (libbzip2's own note.)
            for (i = 1; i <= alphaSize; i++)
            {
                j = weight[i] >> 8;
                j = 1 + (j / 2);
                weight[i] = j << 8;
            }
        }
    }

    private static void UpHeap(int[] heap, int[] weight, int z)
    {
        int zz = z, tmp = heap[zz];
        while (weight[tmp] < weight[heap[zz >> 1]])
        {
            heap[zz] = heap[zz >> 1];
            zz >>= 1;
        }
        heap[zz] = tmp;
    }

    private static void DownHeap(int[] heap, int[] weight, int nHeap, int z)
    {
        int zz = z, yy, tmp = heap[zz];
        while (true)
        {
            yy = zz << 1;
            if (yy > nHeap) break;
            if (yy < nHeap && weight[heap[yy + 1]] < weight[heap[yy]]) yy++;
            if (weight[tmp] < weight[heap[yy]]) break;
            heap[zz] = heap[yy];
            zz = yy;
        }
        heap[zz] = tmp;
    }

    private static void HbAssignCodes(int[] code, byte[] length, int minLen, int maxLen, int alphaSize)
    {
        int vec = 0;
        for (int n = minLen; n <= maxLen; n++)
        {
            for (int i = 0; i < alphaSize; i++)
            {
                if (length[i] == n)
                {
                    code[i] = vec;
                    vec++;
                }
            }
            vec <<= 1;
        }
    }

    // ---------------- Stream ----------------

    public override void Flush() => output.Flush();

    protected override void Dispose(bool disposing)
    {
        if (disposing && !closed)
        {
            closed = true;
            Finish();
            output.Dispose();
        }
        base.Dispose(disposing);
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => !finished;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
