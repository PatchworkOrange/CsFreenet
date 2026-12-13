// Port of Onion Networks' pure Java FEC library (com.onionnetworks.fec, in freenet-ext), itself
// derived from Luigi Rizzo's Vandermonde Reed-Solomon code (fec.c). The arithmetic is unchanged:
// check blocks must be bit-identical to the Java node's, as other nodes fetch them by hash.
//
// (c) Copyright 2001 Onion Networks, (c) Copyright 2000 OpenCola; Luigi Rizzo's code is (c) 1997-98
// Luigi Rizzo. See the LICENSE in the original distribution.

namespace Freenet.Client.OnionFec;

/// <summary>A slice of a byte array (com.onionnetworks.util.Buffer).</summary>
public sealed class FecBuffer
{
    public readonly byte[] b;
    public readonly int off;
    public readonly int len;

    public FecBuffer(byte[] b) : this(b, 0, b.Length) { }

    public FecBuffer(byte[] b, int off, int len)
    {
        if (off < 0 || len < 0 || off + len > b.Length) throw new ArgumentOutOfRangeException(nameof(off));
        this.b = b;
        this.off = off;
        this.len = len;
    }
}

/// <summary>Galois field arithmetic and the matrix operations of the Vandermonde FEC code.</summary>
public sealed class FECMath
{
    public readonly int gfBits;
    public readonly int gfSize;

    /// <summary>Primitive polynomials - see Lin &amp; Costello, Appendix A, and Lee &amp; Messerschmitt, p. 453.</summary>
    public static readonly string?[] prim_polys =
    [
        null, // 0 no code
        null, // 1 no code
        "111", // 2 1+x+x^2
        "1101", // 3 1+x+x^3
        "11001", // 4 1+x+x^4
        "101001", // 5 1+x^2+x^5
        "1100001", // 6 1+x+x^6
        "10010001", // 7 1 + x^3 + x^7
        "101110001", // 8 1+x^2+x^3+x^4+x^8
        "1000100001", // 9 1+x^4+x^9
        "10010000001", // 10 1+x^3+x^10
        "101000000001", // 11 1+x^2+x^11
        "1100101000001", // 12 1+x+x^4+x^6+x^12
        "11011000000001", // 13 1+x+x^3+x^4+x^13
        "110000100010001", // 14 1+x+x^6+x^10+x^14
        "1100000000000001", // 15 1+x+x^15
        "11010000000010001", // 16 1+x+x^3+x^12+x^16
    ];

    public readonly char[] gf_exp;
    public readonly int[] gf_log;
    public readonly char[] inverse;
    /// <summary>Multiplication table, for gfBits &lt;= 8.</summary>
    public char[][]? gf_mul_table;

    public FECMath() : this(8) { }

    public FECMath(int gfBits)
    {
        this.gfBits = gfBits;
        gfSize = (1 << gfBits) - 1;
        gf_exp = new char[2 * gfSize];
        gf_log = new int[gfSize + 1];
        inverse = new char[gfSize + 1];
        if (gfBits < 2 || gfBits > 16) throw new ArgumentException("gfBits must be 2 .. 16");
        GenerateGF();
        if (gfBits <= 8) InitMulTable();
    }

    private void GenerateGF()
    {
        string primPoly = prim_polys[gfBits]!;
        char mask = (char)1; // x ** 0 = 1
        gf_exp[gfBits] = (char)0; // updated at the end of the first loop
        // The first gfBits powers of alpha are simply bits shifted to the left.
        int i;
        for (i = 0; i < gfBits; i++, mask = (char)(mask << 1))
        {
            gf_exp[i] = mask;
            gf_log[gf_exp[i]] = i;
            if (primPoly[i] == '1') gf_exp[gfBits] ^= mask;
        }
        gf_log[gf_exp[gfBits]] = gfBits;
        // alpha ** (i+1) is alpha ** i shifted left, reduced by alpha ** gfBits.
        mask = (char)(1 << (gfBits - 1));
        for (i = gfBits + 1; i < gfSize; i++)
        {
            if (gf_exp[i - 1] >= mask) gf_exp[i] = (char)(gf_exp[gfBits] ^ ((gf_exp[i - 1] ^ mask) << 1));
            else gf_exp[i] = (char)(gf_exp[i - 1] << 1);
            gf_log[gf_exp[i]] = i;
        }
        // log(0) is not defined, so use a special value.
        gf_log[0] = gfSize;
        for (i = 0; i < gfSize; i++) gf_exp[i + gfSize] = gf_exp[i];
        // 0 has no inverse.
        inverse[0] = (char)0;
        inverse[1] = (char)1;
        for (i = 2; i <= gfSize; i++) inverse[i] = gf_exp[gfSize - gf_log[i]];
    }

    private void InitMulTable()
    {
        gf_mul_table = new char[gfSize + 1][];
        for (int i = 0; i < gfSize + 1; i++)
        {
            gf_mul_table[i] = new char[gfSize + 1];
            for (int j = 0; j < gfSize + 1; j++) gf_mul_table[i][j] = gf_exp[Modnn(gf_log[i] + gf_log[j])];
        }
        for (int j = 0; j < gfSize + 1; j++) gf_mul_table[0][j] = gf_mul_table[j][0] = (char)0;
    }

    /// <summary>x % gfSize without a slow divide.</summary>
    public char Modnn(int x)
    {
        while (x >= gfSize)
        {
            x -= gfSize;
            x = (x >> gfBits) + (x & gfSize);
        }
        return (char)x;
    }

    public char Mul(char x, char y)
    {
        if (gfBits <= 8) return gf_mul_table![x][y];
        if (x == 0 || y == 0) return (char)0;
        return gf_exp[gf_log[x] + gf_log[y]];
    }

    public static char[] CreateGFMatrix(int rows, int cols) => new char[rows * cols];

    /// <summary>dst[] = dst[] + c * src[] over chars.</summary>
    public void AddMul(char[] dst, int dstPos, char[] src, int srcPos, char c, int len)
    {
        if (c == 0) return;
        int i = dstPos;
        int j = srcPos;
        int lim = dstPos + len;
        if (gfBits <= 8)
        {
            char[] gf_mulc = gf_mul_table![c];
            for (; i < lim; i++, j++) dst[i] ^= gf_mulc[src[j]];
        }
        else
        {
            int mulcPos = gf_log[c];
            for (; i < lim; i++, j++)
            {
                int y = src[j];
                if (y != 0) dst[i] ^= gf_exp[mulcPos + gf_log[y]];
            }
        }
    }

    /// <summary>dst[] = dst[] + c * src[] over bytes (8-bit field only). The hot loop of encoding and decoding.</summary>
    public void AddMul(byte[] dst, int dstPos, byte[] src, int srcPos, byte c, int len)
    {
        if (c == 0) return;
        char[] gf_mulc = gf_mul_table![c];
        Span<byte> d = dst.AsSpan(dstPos, len);
        ReadOnlySpan<byte> s = src.AsSpan(srcPos, len);
        for (int i = 0; i < d.Length; i++) d[i] ^= (byte)gf_mulc[s[i]];
    }

    /// <summary>C = AB where A is n*k, B is k*m, C is n*m.</summary>
    public void MatMul(char[] a, int aStart, char[] b, int bStart, char[] c, int cStart, int n, int k, int m)
    {
        for (int row = 0; row < n; row++)
        {
            for (int col = 0; col < m; col++)
            {
                int posA = row * k;
                int posB = col;
                char acc = (char)0;
                for (int i = 0; i < k; i++, posA++, posB += m) acc ^= Mul(a[aStart + posA], b[bStart + posB]);
                c[cStart + row * m + col] = acc;
            }
        }
    }

    public static bool IsIdentity(char[] m, int k)
    {
        int pos = 0;
        for (int row = 0; row < k; row++)
            for (int col = 0; col < k; col++, pos++)
                if ((row == col && m[pos] != 1) || (row != col && m[pos] != 0)) return false;
        return true;
    }

    /// <summary>Inverts a k*k matrix in place (Gauss-Jordan, from Numerical Recipes in C).</summary>
    public void InvertMatrix(char[] src, int k)
    {
        int[] indxc = new int[k];
        int[] indxr = new int[k];
        int[] ipiv = new int[k];
        char[] id_row = CreateGFMatrix(1, k);
        for (int col = 0; col < k; col++)
        {
            // Zeroing column 'col': look for a non-zero element, first on the diagonal.
            int irow = -1;
            int icol = -1;
            bool foundPiv = false;
            if (ipiv[col] != 1 && src[col * k + col] != 0)
            {
                irow = col;
                icol = col;
                foundPiv = true;
            }
            if (!foundPiv)
            {
                for (int row = 0; row < k && !foundPiv; row++)
                {
                    if (ipiv[row] == 1) continue;
                    for (int ix = 0; ix < k; ix++)
                    {
                        if (ipiv[ix] == 0)
                        {
                            if (src[row * k + ix] != 0)
                            {
                                irow = row;
                                icol = ix;
                                foundPiv = true;
                                break;
                            }
                        }
                        else if (ipiv[ix] > 1)
                        {
                            throw new ArgumentException("singular matrix");
                        }
                    }
                }
            }
            if (!foundPiv && icol == -1) throw new ArgumentException("XXX pivot not found!");
            ipiv[icol] = ipiv[icol] + 1;
            // Swap rows irow and icol, so that afterwards the diagonal element will be correct.
            if (irow != icol)
            {
                for (int ix = 0; ix < k; ix++)
                {
                    char tmp = src[irow * k + ix];
                    src[irow * k + ix] = src[icol * k + ix];
                    src[icol * k + ix] = tmp;
                }
            }
            indxr[col] = irow;
            indxc[col] = icol;
            int pivotRowPos = icol * k;
            char c = src[pivotRowPos + icol];
            if (c == 0) throw new ArgumentException("singular matrix 2");
            if (c != 1)
            {
                c = inverse[c];
                src[pivotRowPos + icol] = (char)1;
                for (int ix = 0; ix < k; ix++) src[pivotRowPos + ix] = Mul(c, src[pivotRowPos + ix]);
            }
            // Remove multiples of the selected row from all rows (unless it is the identity row).
            id_row[icol] = (char)1;
            if (!src.AsSpan(pivotRowPos, k).SequenceEqual(id_row.AsSpan(0, k)))
            {
                for (int p = 0, ix = 0; ix < k; ix++, p += k)
                {
                    if (ix == icol) continue;
                    c = src[p + icol];
                    src[p + icol] = (char)0;
                    AddMul(src, p, src, pivotRowPos, c, k);
                }
            }
            id_row[icol] = (char)0;
        }
        for (int col = k - 1; col >= 0; col--)
        {
            if (indxr[col] < 0 || indxr[col] >= k) Console.Error.WriteLine("AARGH, indxr[col] " + indxr[col]);
            else if (indxc[col] < 0 || indxc[col] >= k) Console.Error.WriteLine("AARGH, indxc[col] " + indxc[col]);
            else if (indxr[col] != indxc[col])
            {
                for (int row = 0; row < k; row++)
                {
                    char tmp = src[row * k + indxc[col]];
                    src[row * k + indxc[col]] = src[row * k + indxr[col]];
                    src[row * k + indxr[col]] = tmp;
                }
            }
        }
    }

    /// <summary>
    /// Fast inversion of a Vandermonde matrix (only its second column, the p_i, is used). From
    /// Numerical Recipes in C, sec. 2.8, revised by Rizzo.
    /// </summary>
    public void InvertVandermonde(char[] src, int k)
    {
        if (k == 1) return; // degenerate case, matrix must be p^0 = 1
        char[] c = CreateGFMatrix(1, k);
        char[] b = CreateGFMatrix(1, k);
        char[] p = CreateGFMatrix(1, k);
        for (int j = 1, i = 0; i < k; i++, j += k)
        {
            c[i] = (char)0;
            p[i] = src[j];
        }
        // Coefficients of P(x) = Prod (x - p_i), built recursively; c[k] = 1 implicitly.
        c[k - 1] = p[0]; // really -p(0), but x = -x in GF(2^m)
        for (int i = 1; i < k; i++)
        {
            char p_i = p[i];
            for (int j = k - 1 - (i - 1); j < k - 1; j++) c[j] ^= Mul(p_i, c[j + 1]);
            c[k - 1] ^= p_i;
        }
        for (int row = 0; row < k; row++)
        {
            // synthetic division etc.
            char xx = p[row];
            char t = (char)1;
            b[k - 1] = (char)1; // this is in fact c[k]
            for (int i = k - 2; i >= 0; i--)
            {
                b[i] = (char)(c[i + 1] ^ Mul(xx, b[i + 1]));
                t = (char)(Mul(xx, t) ^ b[i]);
            }
            for (int col = 0; col < k; col++) src[col * k + row] = Mul(inverse[t], b[col]);
        }
    }

    /// <summary>The systematic encoding matrix (n*k): identity on top, then Vandermonde rows times the inverse of its top.</summary>
    public char[] CreateEncodeMatrix(int k, int n)
    {
        if (k > gfSize + 1 || n > gfSize + 1 || k > n)
            throw new ArgumentException("Invalid parameters n=" + n + ",k=" + k + ",gfSize=" + gfSize);
        char[] encMatrix = CreateGFMatrix(n, k);
        // Start with a Vandermonde matrix of powers of field elements, starting from 0. The first row is special.
        char[] tmpMatrix = CreateGFMatrix(n, k);
        tmpMatrix[0] = (char)1;
        for (int pos = k, row = 0; row < n - 1; row++, pos += k)
            for (int col = 0; col < k; col++) tmpMatrix[pos + col] = gf_exp[Modnn(row * col)];
        // Invert the top k*k, multiply the bottom n-k rows by the inverse, and put the identity on top.
        InvertVandermonde(tmpMatrix, k);
        MatMul(tmpMatrix, k * k, tmpMatrix, 0, encMatrix, k * k, n - k, k, k);
        Array.Clear(encMatrix, 0, k * k);
        for (int i = 0, col = 0; col < k; col++, i += k + 1) encMatrix[i] = (char)1;
        return encMatrix;
    }

    /// <summary>The decoding matrix: the inverse of the encoding matrix rows for the given packet indexes.</summary>
    internal char[] CreateDecodeMatrix(char[] encMatrix, int[] index, int k, int n)
    {
        char[] matrix = CreateGFMatrix(k, k);
        for (int i = 0, pos = 0; i < k; i++, pos += k) Array.Copy(encMatrix, index[i] * k, matrix, pos, k);
        InvertMatrix(matrix, k);
        return matrix;
    }
}

/// <summary>Base of the FEC codes. All codes are systematic: the first k packets are the source packets.</summary>
public abstract class FECCode
{
    protected readonly int k, n;

    protected FECCode(int k, int n)
    {
        this.k = k;
        this.n = n;
    }

    protected abstract void Encode(byte[][] src, int[] srcOff, byte[][] repair, int[] repairOff, int[] index, int packetLength);

    protected abstract void Decode(byte[][] pkts, int[] pktsOff, int[] index, int packetLength, bool shuffled);

    /// <summary>Encodes the packets with the given indexes (k..n-1 for check packets) into repair.</summary>
    public void Encode(FecBuffer[] src, FecBuffer[] repair, int[] index)
    {
        var srcBufs = new byte[src.Length][];
        var srcOffs = new int[src.Length];
        var repairBufs = new byte[repair.Length][];
        var repairOffs = new int[repair.Length];
        for (int i = 0; i < srcBufs.Length; i++)
        {
            srcBufs[i] = src[i].b;
            srcOffs[i] = src[i].off;
        }
        for (int i = 0; i < repairBufs.Length; i++)
        {
            repairBufs[i] = repair[i].b;
            repairOffs[i] = repair[i].off;
        }
        Encode(srcBufs, srcOffs, repairBufs, repairOffs, index, src[0].len);
    }

    /// <summary>Decodes k packets (with their indexes) in place: afterwards packet i is source packet i.</summary>
    public void Decode(FecBuffer[] pkts, int[] index)
    {
        CopyShuffle(pkts, index, k);
        var bufs = new byte[pkts.Length][];
        var offs = new int[pkts.Length];
        for (int i = 0; i < bufs.Length; i++)
        {
            bufs[i] = pkts[i].b;
            offs[i] = pkts[i].off;
        }
        Decode(bufs, offs, index, pkts[0].len, true);
    }

    /// <summary>Moves source packets (index &lt; k) to their own positions, copying the data.</summary>
    protected static void CopyShuffle(FecBuffer[] pkts, int[] index, int k)
    {
        byte[]? b = null;
        for (int i = 0; i < k;)
        {
            if (index[i] >= k || index[i] == i)
            {
                i++;
                continue;
            }
            int c = index[i];
            if (index[c] == c) throw new ArgumentException("Shuffle Error: Duplicate indexes at " + i);
            int tmp = index[i];
            index[i] = index[c];
            index[c] = tmp;
            b ??= new byte[pkts[0].len];
            Array.Copy(pkts[i].b, pkts[i].off, b, 0, b.Length);
            Array.Copy(pkts[c].b, pkts[c].off, pkts[i].b, pkts[i].off, b.Length);
            Array.Copy(b, 0, pkts[c].b, pkts[c].off, b.Length);
        }
    }

    /// <summary>The same, swapping references rather than copying.</summary>
    protected static void Shuffle(byte[][] pkts, int[] pktsOff, int[] index, int k)
    {
        for (int i = 0; i < k;)
        {
            if (index[i] >= k || index[i] == i)
            {
                i++;
                continue;
            }
            int c = index[i];
            if (index[c] == c) throw new ArgumentException("Shuffle error at " + i);
            (pkts[i], pkts[c]) = (pkts[c], pkts[i]);
            (pktsOff[i], pktsOff[c]) = (pktsOff[c], pktsOff[i]);
            (index[i], index[c]) = (index[c], index[i]);
        }
    }
}

/// <summary>The pure (managed) 8-bit Vandermonde code (com.onionnetworks.fec.PureCode).</summary>
public class PureCode : FECCode
{
    public const int FEC_MAGIC = unchecked((int)0xFECC0DEC);
    protected static readonly FECMath fecMath = new(8);
    protected readonly char[] encMatrix;

    public PureCode(int k, int n) : this(k, n, fecMath.CreateEncodeMatrix(k, n)) { }

    public PureCode(int k, int n, char[] encMatrix) : base(k, n)
    {
        this.encMatrix = encMatrix;
    }

    protected override void Encode(byte[][] src, int[] srcOff, byte[][] repair, int[] repairOff, int[] index, int packetLength)
    {
        for (int i = 0; i < repair.Length; i++) Encode(src, srcOff, repair[i], repairOff[i], index[i], packetLength);
    }

    protected void Encode(byte[][] src, int[] srcOff, byte[] repair, int repairOff, int index, int packetLength)
    {
        if (index < k)
        {
            // Systematic: a direct copy.
            Array.Copy(src[index], srcOff[index], repair, repairOff, packetLength);
            return;
        }
        int pos = index * k;
        Array.Clear(repair, repairOff, packetLength);
        for (int i = 0; i < k; i++) fecMath.AddMul(repair, repairOff, src[i], srcOff[i], (byte)encMatrix[pos + i], packetLength);
    }

    protected override void Decode(byte[][] pkts, int[] pktsOff, int[] index, int packetLength, bool shuffled)
    {
        if (!shuffled) Shuffle(pkts, pktsOff, index, k);
        char[] decMatrix = fecMath.CreateDecodeMatrix(encMatrix, index, k, n);
        var tmpPkts = new byte[k][];
        for (int row = 0; row < k; row++)
        {
            if (index[row] < k) continue;
            tmpPkts[row] = new byte[packetLength];
            for (int col = 0; col < k; col++) fecMath.AddMul(tmpPkts[row], 0, pkts[col], pktsOff[col], (byte)decMatrix[row * k + col], packetLength);
        }
        for (int row = 0; row < k; row++)
        {
            if (index[row] < k) continue; // only copy those actually decoded
            Array.Copy(tmpPkts[row], 0, pkts[row], pktsOff[row], packetLength);
            index[row] = row;
        }
    }

    public override string ToString() => "PureCode[k=" + k + ",n=" + n + "]";
}
