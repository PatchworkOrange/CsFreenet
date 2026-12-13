using System.Buffers.Binary;
using MessageDigest = Freenet.Compat.MessageDigest;

namespace Freenet.Crypt;

/// <summary>
/// MD4 (RFC 1320). Needed for the eDonkey2000 hash; .NET has no MD4.
/// Replaces the MD4 used inside freenet-ext's org.bitpedia.collider.core.Ed2Handler.
/// </summary>
public sealed class MD4 : MessageDigest
{
    private readonly uint[] state = new uint[4];
    private readonly byte[] buffer = new byte[64];
    private long count;

    public MD4() : base("MD4")
    {
        EngineReset();
    }

    protected override void EngineReset()
    {
        state[0] = 0x67452301;
        state[1] = 0xefcdab89;
        state[2] = 0x98badcfe;
        state[3] = 0x10325476;
        count = 0;
    }

    protected override int EngineGetDigestLength() => 16;

    protected override void EngineUpdate(byte input) => EngineUpdate(new[] { input }, 0, 1);

    protected override void EngineUpdate(byte[] input, int offset, int len)
    {
        int bufPos = (int)(count & 63);
        count += len;
        if (bufPos > 0)
        {
            int n = System.Math.Min(64 - bufPos, len);
            Array.Copy(input, offset, buffer, bufPos, n);
            offset += n;
            len -= n;
            bufPos += n;
            if (bufPos < 64) return;
            Transform(buffer, 0);
        }
        while (len >= 64)
        {
            Transform(input, offset);
            offset += 64;
            len -= 64;
        }
        if (len > 0) Array.Copy(input, offset, buffer, 0, len);
    }

    protected override byte[] EngineDigest()
    {
        long bits = count << 3;
        int bufPos = (int)(count & 63);
        int padLen = bufPos < 56 ? 56 - bufPos : 120 - bufPos;
        var pad = new byte[padLen + 8];
        pad[0] = 0x80;
        BinaryPrimitives.WriteInt64LittleEndian(pad.AsSpan(padLen), bits);
        EngineUpdate(pad, 0, pad.Length);
        var result = new byte[16];
        for (int i = 0; i < 4; i++) BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(i * 4), state[i]);
        EngineReset();
        return result;
    }

    private static uint F(uint x, uint y, uint z) => (x & y) | (~x & z);
    private static uint G(uint x, uint y, uint z) => (x & y) | (x & z) | (y & z);
    private static uint H(uint x, uint y, uint z) => x ^ y ^ z;
    private static uint Rol(uint x, int s) => (x << s) | (x >> (32 - s));

    private void Transform(byte[] block, int offset)
    {
        Span<uint> x = stackalloc uint[16];
        for (int i = 0; i < 16; i++) x[i] = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(offset + i * 4));
        uint a = state[0], b = state[1], c = state[2], d = state[3];

        int[] r1 = { 3, 7, 11, 19 };
        for (int i = 0; i < 16; i += 4)
        {
            a = Rol(a + F(b, c, d) + x[i], r1[0]);
            d = Rol(d + F(a, b, c) + x[i + 1], r1[1]);
            c = Rol(c + F(d, a, b) + x[i + 2], r1[2]);
            b = Rol(b + F(c, d, a) + x[i + 3], r1[3]);
        }
        int[] r2 = { 3, 5, 9, 13 };
        for (int i = 0; i < 4; i++)
        {
            a = Rol(a + G(b, c, d) + x[i] + 0x5a827999, r2[0]);
            d = Rol(d + G(a, b, c) + x[i + 4] + 0x5a827999, r2[1]);
            c = Rol(c + G(d, a, b) + x[i + 8] + 0x5a827999, r2[2]);
            b = Rol(b + G(c, d, a) + x[i + 12] + 0x5a827999, r2[3]);
        }
        int[] order3 = { 0, 2, 1, 3 };
        int[] r3 = { 3, 9, 11, 15 };
        foreach (int i in order3)
        {
            a = Rol(a + H(b, c, d) + x[i] + 0x6ed9eba1, r3[0]);
            d = Rol(d + H(a, b, c) + x[i + 8] + 0x6ed9eba1, r3[1]);
            c = Rol(c + H(d, a, b) + x[i + 4] + 0x6ed9eba1, r3[2]);
            b = Rol(b + H(c, d, a) + x[i + 12] + 0x6ed9eba1, r3[3]);
        }
        state[0] += a;
        state[1] += b;
        state[2] += c;
        state[3] += d;
    }
}

/// <summary>
/// eDonkey2000 hash: MD4 of the data if it is shorter than one 9,728,000-byte chunk, otherwise
/// MD4 of the concatenated MD4s of each chunk. Converted from freenet.crypt.Ed2MessageDigest,
/// which wrapped freenet-ext's org.bitpedia.collider.core.Ed2Handler.
/// <para>
/// For data that is an exact multiple of the chunk size this follows the original eDonkey
/// client (Bitcollider's behaviour): the hash list ends with the MD4 of an empty final chunk.
/// </para>
/// </summary>
public class Ed2MessageDigest : MessageDigest
{
    public const int CHUNK_SIZE = 9_728_000;

    private readonly MD4 chunkHash = new();
    private readonly MemoryStream chunkHashes = new();
    private long chunkPos;
    private long total;

    public Ed2MessageDigest() : base("ED2K") { }

    protected override int EngineGetDigestLength() => 16;

    protected override void EngineReset()
    {
        chunkHash.Reset();
        chunkHashes.SetLength(0);
        chunkPos = 0;
        total = 0;
    }

    protected override void EngineUpdate(byte input) => EngineUpdate(new[] { input }, 0, 1);

    protected override void EngineUpdate(byte[] input, int offset, int len)
    {
        total += len;
        while (len > 0)
        {
            int n = (int)System.Math.Min(len, CHUNK_SIZE - chunkPos);
            chunkHash.Update(input, offset, n);
            chunkPos += n;
            offset += n;
            len -= n;
            if (chunkPos == CHUNK_SIZE)
            {
                byte[] h = chunkHash.Digest();
                chunkHashes.Write(h, 0, h.Length);
                chunkPos = 0;
            }
        }
    }

    protected override byte[] EngineDigest()
    {
        byte[] last = chunkHash.Digest(); // hash of the (possibly empty) final partial chunk
        byte[] result;
        if (total < CHUNK_SIZE)
        {
            result = last;
        }
        else
        {
            chunkHashes.Write(last, 0, last.Length);
            var md4 = new MD4();
            md4.Update(chunkHashes.ToArray());
            result = md4.Digest();
        }
        EngineReset();
        return result;
    }
}

/// <summary>
/// The Tiger hash function (Anderson &amp; Biham, 1996), 192-bit output, original 0x01 padding.
/// The S-boxes are generated at start-up with the authors' published generation procedure.
/// </summary>
public sealed class Tiger : MessageDigest
{
    private static readonly ulong[] T = GenerateSBoxes();

    private ulong a, b, c;
    private readonly byte[] buffer = new byte[64];
    private long count;

    public Tiger() : base("Tiger")
    {
        EngineReset();
    }

    protected override void EngineReset()
    {
        a = 0x0123456789ABCDEFUL;
        b = 0xFEDCBA9876543210UL;
        c = 0xF096A5B4C3B2E187UL;
        count = 0;
    }

    protected override int EngineGetDigestLength() => 24;

    protected override void EngineUpdate(byte input) => EngineUpdate(new[] { input }, 0, 1);

    protected override void EngineUpdate(byte[] input, int offset, int len)
    {
        int bufPos = (int)(count & 63);
        count += len;
        if (bufPos > 0)
        {
            int n = System.Math.Min(64 - bufPos, len);
            Array.Copy(input, offset, buffer, bufPos, n);
            offset += n;
            len -= n;
            bufPos += n;
            if (bufPos < 64) return;
            Compress(buffer, 0);
        }
        while (len >= 64)
        {
            Compress(input, offset);
            offset += 64;
            len -= 64;
        }
        if (len > 0) Array.Copy(input, offset, buffer, 0, len);
    }

    protected override byte[] EngineDigest()
    {
        long bits = count << 3;
        int bufPos = (int)(count & 63);
        int padLen = bufPos < 56 ? 56 - bufPos : 120 - bufPos;
        var pad = new byte[padLen + 8];
        pad[0] = 0x01; // original Tiger padding
        BinaryPrimitives.WriteInt64LittleEndian(pad.AsSpan(padLen), bits);
        EngineUpdate(pad, 0, pad.Length);
        var result = new byte[24];
        BinaryPrimitives.WriteUInt64LittleEndian(result.AsSpan(0), a);
        BinaryPrimitives.WriteUInt64LittleEndian(result.AsSpan(8), b);
        BinaryPrimitives.WriteUInt64LittleEndian(result.AsSpan(16), c);
        EngineReset();
        return result;
    }

    private void Compress(byte[] block, int offset)
    {
        Span<ulong> x = stackalloc ulong[8];
        for (int i = 0; i < 8; i++) x[i] = BinaryPrimitives.ReadUInt64LittleEndian(block.AsSpan(offset + i * 8));
        CompressState(T, x, ref a, ref b, ref c);
    }

    private static void Round(ulong[] t, ref ulong a, ref ulong b, ref ulong c, ulong x, ulong mul)
    {
        c ^= x;
        a -= t[(int)(c & 0xFF)] ^ t[256 + (int)((c >> 16) & 0xFF)] ^ t[512 + (int)((c >> 32) & 0xFF)] ^ t[768 + (int)((c >> 48) & 0xFF)];
        b += t[768 + (int)((c >> 8) & 0xFF)] ^ t[512 + (int)((c >> 24) & 0xFF)] ^ t[256 + (int)((c >> 40) & 0xFF)] ^ t[(int)((c >> 56) & 0xFF)];
        b *= mul;
    }

    private static void Pass(ulong[] t, ref ulong a, ref ulong b, ref ulong c, Span<ulong> x, ulong mul)
    {
        Round(t, ref a, ref b, ref c, x[0], mul);
        Round(t, ref b, ref c, ref a, x[1], mul);
        Round(t, ref c, ref a, ref b, x[2], mul);
        Round(t, ref a, ref b, ref c, x[3], mul);
        Round(t, ref b, ref c, ref a, x[4], mul);
        Round(t, ref c, ref a, ref b, x[5], mul);
        Round(t, ref a, ref b, ref c, x[6], mul);
        Round(t, ref b, ref c, ref a, x[7], mul);
    }

    private static void KeySchedule(Span<ulong> x)
    {
        x[0] -= x[7] ^ 0xA5A5A5A5A5A5A5A5UL;
        x[1] ^= x[0];
        x[2] += x[1];
        x[3] -= x[2] ^ ((~x[1]) << 19);
        x[4] ^= x[3];
        x[5] += x[4];
        x[6] -= x[5] ^ ((~x[4]) >> 23);
        x[7] ^= x[6];
        x[0] += x[7];
        x[1] -= x[0] ^ ((~x[7]) << 19);
        x[2] ^= x[1];
        x[3] += x[2];
        x[4] -= x[3] ^ ((~x[2]) >> 23);
        x[5] ^= x[4];
        x[6] += x[5];
        x[7] -= x[6] ^ 0x0123456789ABCDEFUL;
    }

    private static void CompressState(ulong[] t, Span<ulong> x, ref ulong a, ref ulong b, ref ulong c)
    {
        ulong aa = a, bb = b, cc = c;
        Pass(t, ref a, ref b, ref c, x, 5);
        KeySchedule(x);
        Pass(t, ref c, ref a, ref b, x, 7);
        KeySchedule(x);
        Pass(t, ref b, ref c, ref a, x, 9);
        a ^= aa;
        b -= bb;
        c += cc;
    }

    /// <summary>Tiger S-box generation, as published by the authors (sboxes.c, 5 passes).</summary>
    private static ulong[] GenerateSBoxes()
    {
        byte[] str = System.Text.Encoding.ASCII.GetBytes("Tiger - A Fast New Hash Function, by Ross Anderson and Eli Biham");
        var table = new ulong[1024];
        var tb = new byte[1024 * 8]; // byte view of table (little-endian words)
        for (int i = 0; i < 1024; i++)
            for (int col = 0; col < 8; col++)
                tb[i * 8 + col] = (byte)(i & 255);

        ulong[] state = { 0x0123456789ABCDEFUL, 0xFEDCBA9876543210UL, 0xF096A5B4C3B2E187UL };
        Span<ulong> x = stackalloc ulong[8];
        int abc = 2;
        for (int cnt = 0; cnt < 5; cnt++)
        {
            for (int i = 0; i < 256; i++)
            {
                for (int sb = 0; sb < 1024; sb += 256)
                {
                    abc++;
                    if (abc == 3)
                    {
                        abc = 0;
                        // The compression uses the table being generated.
                        for (int w = 0; w < 1024; w++) table[w] = BinaryPrimitives.ReadUInt64LittleEndian(tb.AsSpan(w * 8));
                        for (int w = 0; w < 8; w++) x[w] = BinaryPrimitives.ReadUInt64LittleEndian(str.AsSpan(w * 8));
                        CompressState(table, x, ref state[0], ref state[1], ref state[2]);
                    }
                    for (int col = 0; col < 8; col++)
                    {
                        int other = (int)((state[abc] >> (col * 8)) & 0xFF);
                        int p = (sb + i) * 8 + col, q = (sb + other) * 8 + col;
                        (tb[p], tb[q]) = (tb[q], tb[p]);
                    }
                }
            }
        }
        for (int w = 0; w < 1024; w++) table[w] = BinaryPrimitives.ReadUInt64LittleEndian(tb.AsSpan(w * 8));
        return table;
    }
}

/// <summary>
/// Tiger Tree Hash (THEX): 1024-byte leaves hashed as Tiger(0x00 || leaf), internal nodes as
/// Tiger(0x01 || left || right), unpaired nodes promoted. Replaces freenet-ext's
/// org.bitpedia.util.TigerTree.
/// </summary>
public class TigerTree : MessageDigest
{
    public const int BLOCKSIZE = 1024;

    private readonly Tiger tiger = new();
    private readonly byte[] block = new byte[BLOCKSIZE];
    private int blockPos;
    private readonly List<byte[]> nodes = new();
    private long total;

    public TigerTree() : base("tree-tiger") { }

    protected override int EngineGetDigestLength() => 24;

    protected override void EngineReset()
    {
        blockPos = 0;
        nodes.Clear();
        total = 0;
    }

    protected override void EngineUpdate(byte input) => EngineUpdate(new[] { input }, 0, 1);

    protected override void EngineUpdate(byte[] input, int offset, int len)
    {
        total += len;
        while (len > 0)
        {
            int n = System.Math.Min(len, BLOCKSIZE - blockPos);
            Array.Copy(input, offset, block, blockPos, n);
            blockPos += n;
            offset += n;
            len -= n;
            if (blockPos == BLOCKSIZE)
            {
                AddLeaf(BLOCKSIZE);
                blockPos = 0;
            }
        }
    }

    private void AddLeaf(int length)
    {
        tiger.Update(0x00);
        tiger.Update(block, 0, length);
        nodes.Add(tiger.Digest());
    }

    protected override byte[] EngineDigest()
    {
        if (blockPos > 0 || total == 0) AddLeaf(blockPos);
        List<byte[]> level = new(nodes);
        while (level.Count > 1)
        {
            var next = new List<byte[]>((level.Count + 1) / 2);
            for (int i = 0; i < level.Count; i += 2)
            {
                if (i + 1 < level.Count)
                {
                    tiger.Update(0x01);
                    tiger.Update(level[i]);
                    tiger.Update(level[i + 1]);
                    next.Add(tiger.Digest());
                }
                else next.Add(level[i]);
            }
            level = next;
        }
        byte[] result = level[0];
        EngineReset();
        return result;
    }
}
