namespace Freenet.Compat.BZip2;

/// <summary>
/// The Burrows-Wheeler block sort of libbzip2 1.0.8 (blocksort.c): mainSort with the fallback
/// sort for small or highly repetitive blocks. A direct port (the same algorithm Apache Commons
/// Compress's BlockSort was ported from).
/// </summary>
internal sealed class BZip2BlockSort
{
    internal const int BZ_N_RADIX = 2;
    internal const int BZ_N_QSORT = 12;
    internal const int BZ_N_SHELL = 18;
    internal const int BZ_N_OVERSHOOT = BZ_N_RADIX + BZ_N_QSORT + BZ_N_SHELL + 2;

    private readonly int[] ftab = new int[65537];
    private readonly uint[] eclass;
    private readonly uint[] bhtab;

    public BZip2BlockSort(int maxBlock)
    {
        eclass = new uint[maxBlock];
        bhtab = new uint[2 + maxBlock / 32 + 2];
    }

    // ---------------- fallback sort ----------------

    private static void FallbackSimpleSort(int[] fmap, uint[] eclass, int lo, int hi)
    {
        int i, j, tmp;
        uint ec_tmp;
        if (lo == hi) return;
        if (hi - lo > 3)
        {
            for (i = hi - 4; i >= lo; i--)
            {
                tmp = fmap[i];
                ec_tmp = eclass[tmp];
                for (j = i + 4; j <= hi && ec_tmp > eclass[fmap[j]]; j += 4) fmap[j - 4] = fmap[j];
                fmap[j - 4] = tmp;
            }
        }
        for (i = hi - 1; i >= lo; i--)
        {
            tmp = fmap[i];
            ec_tmp = eclass[tmp];
            for (j = i + 1; j <= hi && ec_tmp > eclass[fmap[j]]; j++) fmap[j - 1] = fmap[j];
            fmap[j - 1] = tmp;
        }
    }

    private const int FALLBACK_QSORT_SMALL_THRESH = 10;
    private const int FALLBACK_QSORT_STACK_SIZE = 100;

    private static void FallbackQSort3(int[] fmap, uint[] eclass, int loSt, int hiSt)
    {
        int unLo, unHi, ltLo, gtHi, n, m;
        int sp, lo, hi;
        uint med, r, r3;
        var stackLo = new int[FALLBACK_QSORT_STACK_SIZE];
        var stackHi = new int[FALLBACK_QSORT_STACK_SIZE];

        r = 0;
        sp = 0;
        stackLo[sp] = loSt;
        stackHi[sp] = hiSt;
        sp++;

        while (sp > 0)
        {
            if (sp >= FALLBACK_QSORT_STACK_SIZE - 1) throw new InvalidOperationException("bzip2 internal error 1004");
            sp--;
            lo = stackLo[sp];
            hi = stackHi[sp];
            if (hi - lo < FALLBACK_QSORT_SMALL_THRESH)
            {
                FallbackSimpleSort(fmap, eclass, lo, hi);
                continue;
            }

            // Random partitioning. Median of 3 sometimes fails to avoid bad cases.
            r = ((r * 7621) + 1) % 32768;
            r3 = r % 3;
            if (r3 == 0) med = eclass[fmap[lo]];
            else if (r3 == 1) med = eclass[fmap[(lo + hi) >> 1]];
            else med = eclass[fmap[hi]];

            unLo = ltLo = lo;
            unHi = gtHi = hi;

            while (true)
            {
                while (true)
                {
                    if (unLo > unHi) break;
                    n = (int)eclass[fmap[unLo]] - (int)med;
                    if (n == 0)
                    {
                        (fmap[unLo], fmap[ltLo]) = (fmap[ltLo], fmap[unLo]);
                        ltLo++;
                        unLo++;
                        continue;
                    }
                    if (n > 0) break;
                    unLo++;
                }
                while (true)
                {
                    if (unLo > unHi) break;
                    n = (int)eclass[fmap[unHi]] - (int)med;
                    if (n == 0)
                    {
                        (fmap[unHi], fmap[gtHi]) = (fmap[gtHi], fmap[unHi]);
                        gtHi--;
                        unHi--;
                        continue;
                    }
                    if (n < 0) break;
                    unHi--;
                }
                if (unLo > unHi) break;
                (fmap[unLo], fmap[unHi]) = (fmap[unHi], fmap[unLo]);
                unLo++;
                unHi--;
            }

            if (gtHi < ltLo) continue;

            n = System.Math.Min(ltLo - lo, unLo - ltLo);
            VSwap(fmap, lo, unLo - n, n);
            m = System.Math.Min(hi - gtHi, gtHi - unHi);
            VSwap(fmap, unLo, hi - m + 1, m);

            n = lo + unLo - ltLo - 1;
            m = hi - (gtHi - unHi) + 1;

            if (n - lo > hi - m)
            {
                stackLo[sp] = lo; stackHi[sp] = n; sp++;
                stackLo[sp] = m; stackHi[sp] = hi; sp++;
            }
            else
            {
                stackLo[sp] = m; stackHi[sp] = hi; sp++;
                stackLo[sp] = lo; stackHi[sp] = n; sp++;
            }
        }
    }

    private static void VSwap(int[] a, int p1, int p2, int n)
    {
        while (n > 0)
        {
            (a[p1], a[p2]) = (a[p2], a[p1]);
            p1++;
            p2++;
            n--;
        }
    }

    private void SET_BH(int zz) => bhtab[zz >> 5] |= 1u << (zz & 31);
    private void CLEAR_BH(int zz) => bhtab[zz >> 5] &= ~(1u << (zz & 31));
    private bool ISSET_BH(int zz) => (bhtab[zz >> 5] & (1u << (zz & 31))) != 0;
    private uint WORD_BH(int zz) => bhtab[zz >> 5];
    private static bool UNALIGNED_BH(int zz) => (zz & 0x01f) != 0;

    /// <summary>Sort by exponential-step bucket sorting (Manber-Myers style); used for small or very repetitive blocks.</summary>
    private void FallbackSort(int[] fmap, byte[] block, int nblock)
    {
        var ftab = new int[257];
        var ftabCopy = new int[256];
        int H, i, j, k, l, r, cc, cc1;
        int nNotDone;
        int nBhtab;

        // Initial 1-char radix sort to generate initial fmap and initial BH bits.
        for (i = 0; i < 257; i++) ftab[i] = 0;
        for (i = 0; i < nblock; i++) ftab[block[i]]++;
        for (i = 0; i < 256; i++) ftabCopy[i] = ftab[i];
        for (i = 1; i < 257; i++) ftab[i] += ftab[i - 1];

        for (i = 0; i < nblock; i++)
        {
            j = block[i];
            k = ftab[j] - 1;
            ftab[j] = k;
            fmap[k] = i;
        }

        nBhtab = 2 + nblock / 32;
        for (i = 0; i < nBhtab; i++) bhtab[i] = 0;
        for (i = 0; i < 256; i++) SET_BH(ftab[i]);

        // Inductively refine the buckets. Kind-of an "exponential radix sort" (!), inspired by
        // the Manber-Myers suffix array construction algorithm.

        // set sentinel bits for block-end detection
        for (i = 0; i < 32; i++)
        {
            SET_BH(nblock + 2 * i);
            CLEAR_BH(nblock + 2 * i + 1);
        }

        // the log(N) loop
        H = 1;
        while (true)
        {
            j = 0;
            for (i = 0; i < nblock; i++)
            {
                if (ISSET_BH(i)) j = i;
                k = fmap[i] - H;
                if (k < 0) k += nblock;
                eclass[k] = (uint)j;
            }

            nNotDone = 0;
            r = -1;
            while (true)
            {
                // find the next non-singleton bucket
                k = r + 1;
                while (ISSET_BH(k) && UNALIGNED_BH(k)) k++;
                if (ISSET_BH(k))
                {
                    while (WORD_BH(k) == 0xffffffff) k += 32;
                    while (ISSET_BH(k)) k++;
                }
                l = k - 1;
                if (l >= nblock) break;
                while (!ISSET_BH(k) && UNALIGNED_BH(k)) k++;
                if (!ISSET_BH(k))
                {
                    while (WORD_BH(k) == 0x00000000) k += 32;
                    while (!ISSET_BH(k)) k++;
                }
                r = k - 1;
                if (r >= nblock) break;

                // now [l, r] bracket current bucket
                if (r > l)
                {
                    nNotDone += r - l + 1;
                    FallbackQSort3(fmap, eclass, l, r);

                    // scan bucket and generate header bits
                    cc = -1;
                    for (i = l; i <= r; i++)
                    {
                        cc1 = (int)eclass[fmap[i]];
                        if (cc != cc1)
                        {
                            SET_BH(i);
                            cc = cc1;
                        }
                    }
                }
            }

            H *= 2;
            if (H > nblock || nNotDone == 0) break;
        }
        // (libbzip2 then reconstructs the block bytes, which it had overwritten with eclass; here
        // eclass is a separate array, so the block is untouched.)
    }

    // ---------------- main sort ----------------

    private static bool MainGtU(int i1, int i2, byte[] block, ushort[] quadrant, int nblock, ref int budget)
    {
        int k;
        byte c1, c2;
        ushort s1, s2;

        // 12 unrolled leading byte comparisons
        for (int u = 0; u < 12; u++)
        {
            c1 = block[i1];
            c2 = block[i2];
            if (c1 != c2) return c1 > c2;
            i1++;
            i2++;
        }

        k = nblock + 8;
        do
        {
            for (int u = 0; u < 8; u++)
            {
                c1 = block[i1];
                c2 = block[i2];
                if (c1 != c2) return c1 > c2;
                s1 = quadrant[i1];
                s2 = quadrant[i2];
                if (s1 != s2) return s1 > s2;
                i1++;
                i2++;
            }
            if (i1 >= nblock) i1 -= nblock;
            if (i2 >= nblock) i2 -= nblock;
            k -= 8;
            budget--;
        } while (k >= 0);

        return false;
    }

    // Knuth's increments seem to work better than Incerpi-Sedgewick here.
    private static readonly int[] incs = [1, 4, 13, 40, 121, 364, 1093, 3280, 9841, 29524, 88573, 265720, 797161, 2391484];

    private static void MainSimpleSort(int[] ptr, byte[] block, ushort[] quadrant, int nblock, int lo, int hi, int d, ref int budget)
    {
        int i, j, h, bigN, hp;
        int v;

        bigN = hi - lo + 1;
        if (bigN < 2) return;

        hp = 0;
        while (incs[hp] < bigN) hp++;
        hp--;

        for (; hp >= 0; hp--)
        {
            h = incs[hp];
            i = lo + h;
            while (true)
            {
                // copy 1..3, as in libbzip2's unrolling (budget is checked after each three)
                for (int u = 0; u < 3; u++)
                {
                    if (i > hi) goto nextH;
                    v = ptr[i];
                    j = i;
                    while (MainGtU(ptr[j - h] + d, v + d, block, quadrant, nblock, ref budget))
                    {
                        ptr[j] = ptr[j - h];
                        j = j - h;
                        if (j <= lo + h - 1) break;
                    }
                    ptr[j] = v;
                    i++;
                }
                if (budget < 0) return;
            }
            nextH: ;
        }
    }

    private static byte Mmed3(byte a, byte b, byte c)
    {
        byte t;
        if (a > b)
        {
            t = a;
            a = b;
            b = t;
        }
        if (b > c)
        {
            b = c;
            if (a > b) b = a;
        }
        return b;
    }

    private const int MAIN_QSORT_SMALL_THRESH = 20;
    private const int MAIN_QSORT_DEPTH_THRESH = BZ_N_RADIX + BZ_N_QSORT;
    private const int MAIN_QSORT_STACK_SIZE = 100;

    private static void MainQSort3(int[] ptr, byte[] block, ushort[] quadrant, int nblock, int loSt, int hiSt, int dSt, ref int budget)
    {
        int unLo, unHi, ltLo, gtHi, n, m, med;
        int sp, lo, hi, d;

        var stackLo = new int[MAIN_QSORT_STACK_SIZE];
        var stackHi = new int[MAIN_QSORT_STACK_SIZE];
        var stackD = new int[MAIN_QSORT_STACK_SIZE];

        var nextLo = new int[3];
        var nextHi = new int[3];
        var nextD = new int[3];

        sp = 0;
        stackLo[sp] = loSt; stackHi[sp] = hiSt; stackD[sp] = dSt; sp++;

        while (sp > 0)
        {
            if (sp >= MAIN_QSORT_STACK_SIZE - 2) throw new InvalidOperationException("bzip2 internal error 1001");

            sp--;
            lo = stackLo[sp];
            hi = stackHi[sp];
            d = stackD[sp];
            if (hi - lo < MAIN_QSORT_SMALL_THRESH || d > MAIN_QSORT_DEPTH_THRESH)
            {
                MainSimpleSort(ptr, block, quadrant, nblock, lo, hi, d, ref budget);
                if (budget < 0) return;
                continue;
            }

            med = Mmed3(block[ptr[lo] + d], block[ptr[hi] + d], block[ptr[(lo + hi) >> 1] + d]);

            unLo = ltLo = lo;
            unHi = gtHi = hi;

            while (true)
            {
                while (true)
                {
                    if (unLo > unHi) break;
                    n = block[ptr[unLo] + d] - med;
                    if (n == 0)
                    {
                        (ptr[unLo], ptr[ltLo]) = (ptr[ltLo], ptr[unLo]);
                        ltLo++;
                        unLo++;
                        continue;
                    }
                    if (n > 0) break;
                    unLo++;
                }
                while (true)
                {
                    if (unLo > unHi) break;
                    n = block[ptr[unHi] + d] - med;
                    if (n == 0)
                    {
                        (ptr[unHi], ptr[gtHi]) = (ptr[gtHi], ptr[unHi]);
                        gtHi--;
                        unHi--;
                        continue;
                    }
                    if (n < 0) break;
                    unHi--;
                }
                if (unLo > unHi) break;
                (ptr[unLo], ptr[unHi]) = (ptr[unHi], ptr[unLo]);
                unLo++;
                unHi--;
            }

            if (gtHi < ltLo)
            {
                stackLo[sp] = lo; stackHi[sp] = hi; stackD[sp] = d + 1; sp++;
                continue;
            }

            n = System.Math.Min(ltLo - lo, unLo - ltLo);
            VSwap(ptr, lo, unLo - n, n);
            m = System.Math.Min(hi - gtHi, gtHi - unHi);
            VSwap(ptr, unLo, hi - m + 1, m);

            n = lo + unLo - ltLo - 1;
            m = hi - (gtHi - unHi) + 1;

            nextLo[0] = lo; nextHi[0] = n; nextD[0] = d;
            nextLo[1] = m; nextHi[1] = hi; nextD[1] = d;
            nextLo[2] = n + 1; nextHi[2] = m - 1; nextD[2] = d + 1;

            if (nextHi[0] - nextLo[0] < nextHi[1] - nextLo[1]) NextSwap(nextLo, nextHi, nextD, 0, 1);
            if (nextHi[1] - nextLo[1] < nextHi[2] - nextLo[2]) NextSwap(nextLo, nextHi, nextD, 1, 2);
            if (nextHi[0] - nextLo[0] < nextHi[1] - nextLo[1]) NextSwap(nextLo, nextHi, nextD, 0, 1);

            stackLo[sp] = nextLo[0]; stackHi[sp] = nextHi[0]; stackD[sp] = nextD[0]; sp++;
            stackLo[sp] = nextLo[1]; stackHi[sp] = nextHi[1]; stackD[sp] = nextD[1]; sp++;
            stackLo[sp] = nextLo[2]; stackHi[sp] = nextHi[2]; stackD[sp] = nextD[2]; sp++;
        }
    }

    private static void NextSwap(int[] lo, int[] hi, int[] d, int a, int b)
    {
        (lo[a], lo[b]) = (lo[b], lo[a]);
        (hi[a], hi[b]) = (hi[b], hi[a]);
        (d[a], d[b]) = (d[b], d[a]);
    }

    private const int SETMASK = 1 << 21;
    private const int CLEARMASK = ~SETMASK;

    private int BIGFREQ(int b) => ftab[(b + 1) << 8] - ftab[b << 8];

    private void MainSort(int[] ptr, byte[] block, ushort[] quadrant, int nblock, ref int budget)
    {
        int i, j, k, ss, sb;
        var runningOrder = new int[256];
        var bigDone = new bool[256];
        var copyStart = new int[256];
        var copyEnd = new int[256];
        byte c1;
        int numQSorted;
        ushort s;

        // set up the 2-byte frequency table
        for (i = 65536; i >= 0; i--) ftab[i] = 0;

        j = block[0] << 8;
        i = nblock - 1;
        for (; i >= 3; i -= 4)
        {
            quadrant[i] = 0;
            j = (j >> 8) | (block[i] << 8);
            ftab[j]++;
            quadrant[i - 1] = 0;
            j = (j >> 8) | (block[i - 1] << 8);
            ftab[j]++;
            quadrant[i - 2] = 0;
            j = (j >> 8) | (block[i - 2] << 8);
            ftab[j]++;
            quadrant[i - 3] = 0;
            j = (j >> 8) | (block[i - 3] << 8);
            ftab[j]++;
        }
        for (; i >= 0; i--)
        {
            quadrant[i] = 0;
            j = (j >> 8) | (block[i] << 8);
            ftab[j]++;
        }

        for (i = 0; i < BZ_N_OVERSHOOT; i++)
        {
            block[nblock + i] = block[i];
            quadrant[nblock + i] = 0;
        }

        // Complete the initial radix sort
        for (i = 1; i <= 65536; i++) ftab[i] += ftab[i - 1];

        s = (ushort)(block[0] << 8);
        i = nblock - 1;
        for (; i >= 3; i -= 4)
        {
            s = (ushort)((s >> 8) | (block[i] << 8));
            j = ftab[s] - 1;
            ftab[s] = j;
            ptr[j] = i;
            s = (ushort)((s >> 8) | (block[i - 1] << 8));
            j = ftab[s] - 1;
            ftab[s] = j;
            ptr[j] = i - 1;
            s = (ushort)((s >> 8) | (block[i - 2] << 8));
            j = ftab[s] - 1;
            ftab[s] = j;
            ptr[j] = i - 2;
            s = (ushort)((s >> 8) | (block[i - 3] << 8));
            j = ftab[s] - 1;
            ftab[s] = j;
            ptr[j] = i - 3;
        }
        for (; i >= 0; i--)
        {
            s = (ushort)((s >> 8) | (block[i] << 8));
            j = ftab[s] - 1;
            ftab[s] = j;
            ptr[j] = i;
        }

        // Now ftab contains the first loc of every small bucket. Calculate the running order,
        // from smallest to largest big bucket.
        for (i = 0; i <= 255; i++)
        {
            bigDone[i] = false;
            runningOrder[i] = i;
        }

        {
            int vv;
            int h = 1;
            do h = 3 * h + 1; while (h <= 256);
            do
            {
                h = h / 3;
                for (i = h; i <= 255; i++)
                {
                    vv = runningOrder[i];
                    j = i;
                    while (BIGFREQ(runningOrder[j - h]) > BIGFREQ(vv))
                    {
                        runningOrder[j] = runningOrder[j - h];
                        j = j - h;
                        if (j <= h - 1) break;
                    }
                    runningOrder[j] = vv;
                }
            } while (h != 1);
        }

        // The main sorting loop.
        numQSorted = 0;

        for (i = 0; i <= 255; i++)
        {
            // Process big buckets, starting with the least full.
            ss = runningOrder[i];

            // Step 1: Complete the big bucket [ss] by quicksorting any unsorted small buckets
            // [ss, j], for j != ss.
            for (j = 0; j <= 255; j++)
            {
                if (j != ss)
                {
                    sb = (ss << 8) + j;
                    if ((ftab[sb] & SETMASK) == 0)
                    {
                        int lo = ftab[sb] & CLEARMASK;
                        int hi = (ftab[sb + 1] & CLEARMASK) - 1;
                        if (hi > lo)
                        {
                            MainQSort3(ptr, block, quadrant, nblock, lo, hi, BZ_N_RADIX, ref budget);
                            numQSorted += hi - lo + 1;
                            if (budget < 0) return;
                        }
                    }
                    ftab[sb] |= SETMASK;
                }
            }

            if (bigDone[ss]) throw new InvalidOperationException("bzip2 internal error 1006");

            // Step 2: Now scan this big bucket [ss] so as to synthesise the sorted order for
            // small buckets [t, ss] for all t, including, magically, the bucket [ss,ss] too.
            {
                for (j = 0; j <= 255; j++)
                {
                    copyStart[j] = ftab[(j << 8) + ss] & CLEARMASK;
                    copyEnd[j] = (ftab[(j << 8) + ss + 1] & CLEARMASK) - 1;
                }
                for (j = ftab[ss << 8] & CLEARMASK; j < copyStart[ss]; j++)
                {
                    k = ptr[j] - 1;
                    if (k < 0) k += nblock;
                    c1 = block[k];
                    if (!bigDone[c1]) ptr[copyStart[c1]++] = k;
                }
                for (j = (ftab[(ss + 1) << 8] & CLEARMASK) - 1; j > copyEnd[ss]; j--)
                {
                    k = ptr[j] - 1;
                    if (k < 0) k += nblock;
                    c1 = block[k];
                    if (!bigDone[c1]) ptr[copyEnd[c1]--] = k;
                }
            }

            if (!(copyStart[ss] - 1 == copyEnd[ss] || (copyStart[ss] == 0 && copyEnd[ss] == nblock - 1)))
                throw new InvalidOperationException("bzip2 internal error 1007");

            for (j = 0; j <= 255; j++) ftab[(j << 8) + ss] |= SETMASK;

            // Step 3: The [ss] big bucket is now done. Record this fact, and update the
            // quadrant descriptors.
            bigDone[ss] = true;

            if (i < 255)
            {
                int bbStart = ftab[ss << 8] & CLEARMASK;
                int bbSize = (ftab[(ss + 1) << 8] & CLEARMASK) - bbStart;
                int shifts = 0;

                while ((bbSize >> shifts) > 65534) shifts++;

                for (j = bbSize - 1; j >= 0; j--)
                {
                    int a2update = ptr[bbStart + j];
                    ushort qVal = (ushort)(j >> shifts);
                    quadrant[a2update] = qVal;
                    if (a2update < BZ_N_OVERSHOOT) quadrant[a2update + nblock] = qVal;
                }
                if (((bbSize - 1) >> shifts) > 65535) throw new InvalidOperationException("bzip2 internal error 1002");
            }
        }
    }

    /// <summary>
    /// Sort the block (block[0..nblock), with BZ_N_OVERSHOOT spare bytes after it) into ptr and
    /// return origPtr. quadrant needs nblock + BZ_N_OVERSHOOT entries.
    /// </summary>
    public int BlockSort(int[] ptr, byte[] block, ushort[] quadrant, int nblock, int workFactor)
    {
        if (nblock < 10000)
        {
            FallbackSort(ptr, block, nblock);
        }
        else
        {
            int wfact = workFactor;
            if (wfact < 1) wfact = 1;
            if (wfact > 100) wfact = 100;
            int budgetInit = nblock * ((wfact - 1) / 3);
            int budget = budgetInit;

            MainSort(ptr, block, quadrant, nblock, ref budget);
            if (budget < 0) FallbackSort(ptr, block, nblock);
        }

        for (int i = 0; i < nblock; i++)
            if (ptr[i] == 0) return i;
        throw new InvalidOperationException("bzip2 internal error 1003");
    }
}
