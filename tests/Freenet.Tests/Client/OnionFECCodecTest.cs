using Freenet.Client.OnionFec;
using Freenet.Compat;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Client.Tests;

/// <summary>Port of OnionFECCodecTest (post-db4o high level FEC API).</summary>
public class OnionFECCodecTest
{
    private const int BLOCK_SIZE = 4096;

    private readonly OnionFECCodec codec = new();
    private byte[][] originalDataBlocks = null!;
    private byte[][] dataBlocks = null!;
    private byte[][] originalCheckBlocks = null!;
    private byte[][] checkBlocks = null!;
    private bool[] checkBlocksPresent = null!;
    private bool[] dataBlocksPresent = null!;
    private readonly JavaRandom random = new(21482106);

    [Fact]
    public void testDecodeRandomSubset()
    {
        int iterations = 10;
        for (int i = 0; i < iterations; i++) Inner(128, 128, random);
        for (int i = 0; i < iterations; i++) Inner(127, 129, random);
        for (int i = 0; i < iterations; i++) Inner(129, 127, random);
    }

    [Fact]
    public void testEncodeThrowsOnNotPaddedLastBlock()
    {
        int data = 128, check = 128;
        originalDataBlocks = CreateOriginalDataBlocks(random, data);
        originalDataBlocks[data - 1] = new byte[BLOCK_SIZE / 2];
        checkBlocks = SetupCheckBlocks(check);
        dataBlocks = Copy(originalDataBlocks);
        checkBlocksPresent = new bool[checkBlocks.Length];
        assertThrows<ArgumentException>(() => codec.Encode(dataBlocks, checkBlocks, checkBlocksPresent, BLOCK_SIZE));
    }

    [Fact]
    public void testDecodeThrowsOnNotPaddedLastBlock()
    {
        Setup(128, 128, random);
        DeleteRandomBlocks(random);
        dataBlocks[127] = new byte[BLOCK_SIZE / 2];
        assertThrows<ArgumentException>(() => codec.Encode(dataBlocks, checkBlocks, checkBlocksPresent, BLOCK_SIZE));
    }

    [Fact]
    public void testDecodeAlreadyDecoded()
    {
        Setup(128, 128, random);
        DeleteAllCheckBlocks();
        Decode();
    }

    [Fact]
    public void testDecodeNoneDecoded()
    {
        Setup(128, 128, random);
        DeleteAllDataBlocks();
        Decode();
    }

    [Fact]
    public void testManyCheckFewData()
    {
        Inner(2, 253, random);
        Inner(5, 250, random);
        Inner(50, 200, random);
        Inner(2, 3, random);
    }

    [Fact]
    public void testManyDataFewCheck()
    {
        Inner(200, 55, random);
        Inner(253, 2, random);
    }

    [Fact]
    public void testRandomDataCheckCounts()
    {
        for (int i = 0; i < 10; i++)
        {
            int data = random.NextInt(252) + 2;
            int maxCheck = 255 - data;
            int check = random.NextInt(maxCheck) + 1;
            Inner(data, check, random);
        }
    }

    private void Inner(int data, int check, JavaRandom r)
    {
        Setup(data, check, r);
        DeleteRandomBlocks(r);
        Decode();
    }

    private void Setup(int data, int check, JavaRandom r)
    {
        originalDataBlocks = CreateOriginalDataBlocks(r, data);
        checkBlocks = SetupCheckBlocks(check);
        dataBlocks = Copy(originalDataBlocks);
        checkBlocksPresent = new bool[checkBlocks.Length];
        codec.Encode(dataBlocks, checkBlocks, checkBlocksPresent, BLOCK_SIZE);
        AssertBlockArrayEquals(originalDataBlocks, dataBlocks);
        originalCheckBlocks = Copy(checkBlocks);
        dataBlocksPresent = new bool[dataBlocks.Length];
        Array.Fill(dataBlocksPresent, true);
        Array.Fill(checkBlocksPresent, true);
    }

    private void Decode()
    {
        bool[] oldData = (bool[])dataBlocksPresent.Clone();
        bool[] oldCheck = (bool[])checkBlocksPresent.Clone();
        codec.Decode(dataBlocks, checkBlocks, dataBlocksPresent, checkBlocksPresent, BLOCK_SIZE);
        AssertBlockArrayEquals(originalDataBlocks, dataBlocks);
        assertArrayEquals(oldData, dataBlocksPresent);
        assertArrayEquals(oldCheck, checkBlocksPresent);
        Array.Fill(dataBlocksPresent, true);
        codec.Encode(dataBlocks, checkBlocks, checkBlocksPresent, BLOCK_SIZE);
        AssertBlockArrayEquals(originalCheckBlocks, checkBlocks);
        assertArrayEquals(oldCheck, checkBlocksPresent);
    }

    private void DeleteRandomBlocks(JavaRandom r)
    {
        int dropped = 0;
        int data = dataBlocks.Length, check = checkBlocks.Length;
        while (dropped < check)
        {
            int blockNo = r.NextInt(data + check);
            if (blockNo < data)
            {
                if (!dataBlocksPresent[blockNo]) continue;
                Array.Clear(dataBlocks[blockNo]);
                dataBlocksPresent[blockNo] = false;
            }
            else
            {
                blockNo -= data;
                if (!checkBlocksPresent[blockNo]) continue;
                Array.Clear(checkBlocks[blockNo]);
                checkBlocksPresent[blockNo] = false;
            }
            dropped++;
        }
    }

    private static byte[][] CreateOriginalDataBlocks(JavaRandom r, int count)
    {
        var blocks = new byte[count][];
        for (int i = 0; i < count; i++) { blocks[i] = new byte[BLOCK_SIZE]; r.NextBytes(blocks[i]); }
        return blocks;
    }

    private static byte[][] SetupCheckBlocks(int count)
    {
        var blocks = new byte[count][];
        for (int i = 0; i < count; i++) blocks[i] = new byte[BLOCK_SIZE];
        return blocks;
    }

    private static byte[][] Copy(byte[][] blocks) => blocks.Select(b => (byte[])b.Clone()).ToArray();

    private static void AssertBlockArrayEquals(byte[][] a, byte[][] b)
    {
        assertEquals(a.Length, b.Length);
        for (int i = 0; i < a.Length; i++) assertArrayEquals(a[i], b[i]);
    }

    private void DeleteAllDataBlocks()
    {
        for (int i = 0; i < dataBlocks.Length; i++) { Array.Clear(dataBlocks[i]); dataBlocksPresent[i] = false; }
    }

    private void DeleteAllCheckBlocks()
    {
        for (int i = 0; i < checkBlocks.Length; i++) { Array.Clear(checkBlocks[i]); checkBlocksPresent[i] = false; }
    }
}

/// <summary>Port of CodeTest (low level Onion FEC). Only the pure C# code exists, so it is paired with itself.</summary>
public class CodeTest
{
    public static readonly FECMath fecMath = new(8);
    public const int KK = 192;
    public const int PACKET_SIZE = 4096;
    private static readonly JavaRandom rand = new(0x5eed);

    private static void EncodeDecode(FECCode encode, FECCode decode, int[] index)
    {
        byte[] src = new byte[KK * PACKET_SIZE];
        lock (rand) rand.NextBytes(src);
        FecBuffer[] srcBufs = CreateBuffers(src);
        byte[] repair = new byte[KK * PACKET_SIZE];
        FecBuffer[] repairBufs = CreateBuffers(repair);
        encode.Encode(srcBufs, repairBufs, index);
        decode.Decode(repairBufs, index);
        assertArrayEquals(src, repair);
    }

    [Fact]
    public void testSimpleRev()
    {
        int lim = fecMath.gfSize + 1;
        FECCode code = new PureCode(KK, lim), code2 = new PureCode(KK, lim);
        int[] index = new int[KK];
        for (int i = 0; i < KK; i++) index[i] = lim - i - 1;
        EncodeDecode(code, code2, (int[])index.Clone());
        EncodeDecode(code2, code, (int[])index.Clone());
    }

    [Fact]
    public void testSimple()
    {
        int lim = fecMath.gfSize + 1;
        FECCode code = new PureCode(KK, lim), code2 = new PureCode(KK, lim);
        int[] index = new int[KK];
        for (int i = 0; i < KK; i++) index[i] = KK - i;
        EncodeDecode(code, code2, (int[])index.Clone());
        EncodeDecode(code2, code, (int[])index.Clone());
    }

    [Fact]
    public void testShifted()
    {
        int lim = fecMath.gfSize + 1;
        FECCode code = new PureCode(KK, lim), code2 = new PureCode(KK, lim);
        int[] index = new int[KK];
        int max_i0 = KK / 2;
        if (max_i0 + KK > lim) max_i0 = lim - KK;
        for (int s = max_i0 - 2; s <= max_i0; s++)
        {
            for (int i = 0; i < KK; i++) index[i] = i + s;
            EncodeDecode(code, code2, (int[])index.Clone());
            EncodeDecode(code2, code, (int[])index.Clone());
        }
    }

    private static FecBuffer[] CreateBuffers(byte[] src)
    {
        var bufs = new FecBuffer[KK];
        for (int i = 0; i < bufs.Length; i++) bufs[i] = new FecBuffer(src, i * PACKET_SIZE, PACKET_SIZE);
        return bufs;
    }
}

/// <summary>
/// Golden vectors produced by an independent Python implementation of the Rizzo
/// Vandermonde code over GF(2^8)/0x11D (polynomial arithmetic + Gauss-Jordan, no shared
/// tables). Check blocks must match byte-for-byte or splitfiles won't interoperate.
/// </summary>
public class OnionFecGoldenVectorTest
{
    private static readonly string[] Vectors =
    {
        "3 5 16 124,135,194,173,0,137,252,189,188,108,135,108,157,248,139,148,248,26,86,248,131,130,46,12,53,73,220,13,222,232,96,3",
        "10 20 8 153,59,232,171,108,114,149,123,172,191,206,85,83,144,206,53,82,6,212,40,102,92,175,192,65,36,246,201,80,232,47,70,189,104,112,208,143,149,162,253,31,107,207,146,84,2,168,129,108,11,103,255,25,212,67,155,4,151,103,241,199,147,123,219,201,185,192,242,158,39,66,179,203,195,242,87,98,232,118,37",
        "128 256 4 144,203,116,49,200,80,37,140,76,91,27,97,12,39,90,179,103,84,191,37,19,47,103,157,181,74,52,211,102,61,32,144,80,184,14,236,254,108,7,225,89,218,0,141,40,255,134,225,65,225,81,31,176,52,101,75,46,45,11,33,159,12,159,143,12,198,170,224,228,20,14,233,40,108,198,71,192,146,69,41,231,227,143,193,240,171,85,248,166,195,231,234,16,146,218,183,53,36,118,18,164,141,180,251,157,31,16,99,136,245,96,170,208,61,135,168,27,28,108,225,206,141,173,18,139,15,116,95,64,99,59,124,178,159,19,95,78,149,81,91,135,27,23,150,203,48,239,92,1,165,47,194,110,246,212,142,58,247,63,4,87,182,37,55,20,90,246,183,42,125,180,245,244,50,96,228,110,153,75,192,152,183,84,198,231,93,240,205,219,237,13,42,210,60,235,17,40,212,247,53,161,157,202,179,173,10,6,98,187,251,222,195,225,26,235,200,254,90,130,186,121,122,87,144,226,155,186,146,67,95,73,213,157,28,152,36,184,48,114,113,100,135,206,53,72,12,167,185,20,39,73,165,69,78,218,23,203,39,177,117,130,208,102,173,67,226,15,108,31,195,12,223,113,141,255,90,190,49,245,34,26,189,3,230,74,214,49,198,120,113,14,54,106,240,45,49,61,183,252,172,168,53,100,42,189,231,131,24,101,174,132,39,66,142,155,91,189,120,157,213,78,37,211,4,103,13,110,54,65,115,183,242,128,170,200,84,8,239,110,5,64,81,239,103,26,188,73,59,153,255,204,70,174,165,58,130,78,75,157,111,156,21,79,44,154,46,225,77,36,164,97,41,193,129,199,181,111,170,105,249,192,162,103,17,221,1,88,176,47,104,232,176,118,148,38,34,214,78,67,151,192,185,51,139,125,223,114,114,75,57,198,138,8,13,31,58,110,67,131,148,11,25,81,152,36,68,82,178,246,207,208,25,85,174,118,202,249,137,162,126,10,225,64,40,105,57,83,30,30,234,200,80,98,50,61,54,248,87,115,113,20,61,208,41,50,94,167,150,154,100,44,46,101,0,115,155,224,81,109,179,59,57,182,172,32,21,91,133,59,36,208,69,114,227,117,220,162,254,159,171,89,115,83,133,5,124,32,71,75,44,4,3",
        "2 255 4 62,71,76,81,124,135,138,157,248,26,27,24,237,61,36,15,199,115,90,33,147,239,166,125,59,202,67,197,118,128,148,168,236,20,39,114,197,33,92,219,151,75,170,148,51,159,91,10,102,42,164,43,204,93,71,105,133,179,156,237,23,114,55,248,46,237,124,210,92,206,234,134,184,136,219,46,109,4,185,99,218,1,125,249,169,11,232,208,79,31,223,130,158,55,177,38,33,103,109,115,66,199,200,217,132,154,159,144,21,32,49,2,42,73,112,59,84,155,242,73,168,34,235,173,77,77,217,120,154,147,189,207,41,50,117,188,82,109,248,90,164,211,255,139,85,178,241,52,170,112,237,87,73,233,213,145,146,198,165,0,57,152,69,63,114,36,152,65,228,65,63,189,213,139,108,88,183,2,202,143,115,13,155,60,230,19,57,71,209,47,96,177,191,87,210,64,99,167,171,191,198,90,89,92,145,189,160,135,63,110,79,44,126,213,140,103,252,190,23,241,229,104,60,192,215,217,106,162,179,166,198,102,123,88,131,243,246,185,9,196,241,102,0,170,255,197,18,118,227,158,54,211,219,40,126,132,171,89,238,42,75,187,211,107,150,98,169,233,49,205,93,240,98,142,168,194,196,8,95,166,149,25,172,110,55,59,87,227,110,127,188,228,220,247,119,234,165,250,252,246,87,224,247,206,174,212,225,190,65,188,205,94,130,108,149,131,25,209,37,36,50,182,88,119,100,120,162,209,200,249,75,128,141,230,132,34,7,216,7,123,14,164,28,201,28,92,42,176,56,177,70,66,112,118,158,187,224,229,51,84,221,222,116,151,167,168,250,12,83,68,251,39,166,129,249,113,81,22,253,221,162,37,245,152,89,67,229,18,178,143,197,27,121,10,133,9,242,29,5,45,249,51,24,101,239,111,34,245,195,215,86,200,155,186,190,178,43,96,115,70,86,201,244,179,172,134,231,68,69,24,193,183,138,57,141,76,9,123,21,167,18,255,56,108,36,234,98,231,72,192,214,236,144,148,163,250,61,60,73,214,122,113,128,142,244,235,15,62,245,194,12,67,247,144,10,185,243,52,6,80,251,97,30,159,235,203,46,28,203,130,78,7,139,16,142,49,11,41,19,93,22,91,52,133,44,191,122,40,88,106,230,111,176,221,195,225,125,174,137,224,250,72,29,226,233,153,40,230,207,38,66,238,131,69,150,254,27,131,35,222,54,18,84,158,108,45,186,30,216,83,123,3,173,175,228,57,71,74,199,77,142,157,129,165,1,46,13,104,2,85,8,239,4,163,2,252,8,82,22,218,16,173,62,150,32,78,110,14,64,149,206,35,128,62,147,121,29,117,41,205,58,227,64,184,116,210,146,82,232,176,43,155,205,116,68,20,135,225,154,23,19,214,59,17,38,184,100,29,76,100,218,5,152,193,187,53,45,150,121,85,90,56,224,149,180,121,207,8,117,251,145,47,234,226,45,97,201,208,72,253,143,180,130,216,3,124,11,146,6,241,4,6,12,246,26,51,24,248,38,89,48,228,94,141,96,220,174,56,192,172,83,79,157,76,180,161,39,145,103,96,78,54,220,255,156,101,183,220,37,195,97,154,74,146,208,22,148,48,175,19,53,105,81,25,106,219,176,13,212,162,111,37,181,80,204,117,119,169,151,213,238,70,33,136,193,133,80,50,159,30,178,91,35,53,107,137,70,99,196,48,140,207,135,95,5,138,1,129,10,0,16,32,20,9,50,127,40,27,118,193,80,63,254,160,160,119,243,98,93,231,233,251,186,218,221,212,105,160,181,138,210,84,101,54,185,161,216,83,111,86,191,153,222,165,113,16,161,94,240,31,95,181,239,1,190,126,209,61,97,245,173,69,194,254,85,181,153,232,184,72,47,196,127,175,94,156,236,124,188,44,215,199,101,81,161,172,202,171,77,122,137,66,136,203,15,141,31,180,30,14,44,74,60,21,74,171,120,35,134,116,240,79,3,215,253,151,20,140,231,58,58,58,211,125,102,75,187,243,222,169,107,242,179,112,214,240,105,223,177,244,192,156,127,252,143,26,254,236,17,11,225,204,48,41,223,140,114,109,163,12,246,229,91,17,227,232,182,43,201,242,113,95,157,198,226,183,53,174,217,122,120,126,175,253,226,195,67,238,203,164,134,200,153,106,17,132,61,235,34,28,104,244,68,49,194,202,136,107,139,182,13,223,25,78,26,170,32,163,52,64,82,100,104,137,182,247,208,6,99,204,189,5,212,186,103,3,167,86,206,15,65,147",
    };

    private static byte DataByte(int block, int pos) => (byte)((block * 31 + pos * 7 + (block * pos) % 13) & 0xFF);

    [Fact]
    public void PureCodeMatchesReference()
    {
        foreach (string line in Vectors)
        {
            string[] parts = line.Split(' ');
            int k = int.Parse(parts[0]), n = int.Parse(parts[1]), L = int.Parse(parts[2]);
            byte[] expected = parts[3].Split(',').Select(s => (byte)int.Parse(s)).ToArray();

            var data = new byte[k][];
            for (int b = 0; b < k; b++) { data[b] = new byte[L]; for (int p = 0; p < L; p++) data[b][p] = DataByte(b, p); }
            int m = n - k;
            var check = new byte[m][];
            for (int i = 0; i < m; i++) check[i] = new byte[L];

            var code = new PureCode(k, n);
            int[] index = new int[m];
            for (int i = 0; i < m; i++) index[i] = k + i;
            code.Encode(data.Select(d => new FecBuffer(d)).ToArray(), check.Select(c => new FecBuffer(c)).ToArray(), index);
            assertArrayEquals("k=" + k + " n=" + n, expected, check.SelectMany(c => c).ToArray());

            // The high level codec must agree too.
            var check2 = new byte[m][];
            for (int i = 0; i < m; i++) check2[i] = new byte[L];
            new OnionFECCodec().Encode(data.Select(d => (byte[])d.Clone()).ToArray(), check2, new bool[m], L);
            assertArrayEquals("codec k=" + k + " n=" + n, expected, check2.SelectMany(c => c).ToArray());
        }
    }
}
