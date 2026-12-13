using System.Numerics;
using Freenet.Compat;
using Freenet.Crypt.Ciphers;
using Freenet.Support;
using Freenet.Support.Mathematics;
using MessageDigest = Freenet.Compat.MessageDigest;

namespace Freenet.Crypt;

/// <summary>Miscellaneous crypto utilities. Converted from freenet.crypt.Util.</summary>
public static class Util
{
    internal const int BUFFER_SIZE = 32768;

    /// <summary>Java benchmarked JCA providers per digest algorithm; .NET always uses the platform implementation.</summary>
    public static readonly IReadOnlyDictionary<string, string> mdProviders = new Dictionary<string, string>
    {
        ["SHA1"] = "System.Security.Cryptography",
        ["MD5"] = "System.Security.Cryptography",
        ["SHA-256"] = "System.Security.Cryptography",
        ["SHA-384"] = "System.Security.Cryptography",
        ["SHA-512"] = "System.Security.Cryptography",
    };

    /// <summary>Big-endian conversion of ints to bytes.</summary>
    public static void FillByteArrayFromInts(int[] ints, byte[] bytes)
    {
        int ic = 0;
        foreach (int i in ints)
        {
            bytes[ic++] = (byte)(i >> 24);
            bytes[ic++] = (byte)(i >> 16);
            bytes[ic++] = (byte)(i >> 8);
            bytes[ic++] = (byte)i;
        }
    }

    /// <summary>Big-endian conversion of longs to bytes.</summary>
    public static void FillByteArrayFromLongs(long[] ints, byte[] bytes)
    {
        int ic = 0;
        foreach (long l in ints)
        {
            bytes[ic++] = (byte)(l >> 56);
            bytes[ic++] = (byte)(l >> 48);
            bytes[ic++] = (byte)(l >> 40);
            bytes[ic++] = (byte)(l >> 32);
            bytes[ic++] = (byte)(l >> 24);
            bytes[ic++] = (byte)(l >> 16);
            bytes[ic++] = (byte)(l >> 8);
            bytes[ic++] = (byte)l;
        }
    }

    public static readonly BigInteger TWO = new(2);

    /// <summary>The MPI (2-byte bit length followed by the magnitude) encoding of a positive number.</summary>
    public static byte[] MPIbytes(BigInteger num)
    {
        int len = num.BitLength();
        var bytes = new byte[2 + ((len + 8) >> 3)];
        byte[] tb = num.ToJavaByteArray();
        Array.Copy(tb, 0, bytes, 2, bytes.Length - 2);
        bytes[0] = (byte)(len >> 8);
        bytes[1] = (byte)len;
        return bytes;
    }

    public static void WriteMPI(BigInteger num, Stream @out)
    {
        byte[] b = MPIbytes(num);
        @out.Write(b, 0, b.Length);
    }

    public static BigInteger ReadMPI(Stream @in)
    {
        int b1 = @in.ReadByte();
        int b2 = @in.ReadByte();
        if (b1 == -1 || b2 == -1) throw new EOFException();
        var data = new byte[(((b1 << 8) + b2) + 8) >> 3];
        ReadFully(@in, data, 0, data.Length);
        return Java.PositiveBigInteger(data);
    }

    /// <summary>Hashes a byte array (the digest is reset afterwards).</summary>
    public static byte[] HashBytes(MessageDigest d, byte[] b) => HashBytes(d, b, 0, b.Length);

    public static byte[] HashBytes(MessageDigest d, byte[] b, int offset, int length)
    {
        d.Update(b, offset, length);
        return d.Digest();
    }

    /// <summary>Hashes the UTF-8 encoding of a string.</summary>
    public static byte[] HashString(MessageDigest d, string s)
    {
        byte[] sbytes = Java.GetUtf8Bytes(s);
        d.Update(sbytes, 0, sbytes.Length);
        return d.Digest();
    }

    /// <summary>XOR of two arrays; the result is as long as the longer one, with the excess left zero (as in Java).</summary>
    public static byte[] Xor(byte[] b1, byte[] b2)
    {
        int maxl = System.Math.Max(b1.Length, b2.Length);
        var rv = new byte[maxl];
        int minl = System.Math.Min(b1.Length, b2.Length);
        for (int i = 0; i < minl; i++) rv[i] = (byte)(b1[i] ^ b2[i]);
        return rv;
    }

    public static void RandomBytes(JavaSecureRandom r, byte[] buf) => r.NextBytes(buf);

    public static void RandomBytes(JavaSecureRandom r, byte[] buf, int from, int len) => RandomBytesSlowNextInt(r, buf, from, len);

    private static void RandomBytesSlowNextInt(JavaRandom r, byte[] buf, int from, int len)
    {
        if (from == 0 && len == buf.Length)
        {
            r.NextBytes(buf);
            return;
        }
        var tmp = new byte[len];
        r.NextBytes(tmp);
        Array.Copy(tmp, 0, buf, from, len);
    }

    public static void RandomBytes(JavaRandom r, byte[] buf) => RandomBytes(r, buf, 0, buf.Length);

    /// <summary>Fill part of an array with random bytes. Uses the faster nextInt() path for MersenneTwister, matching Java's output order.</summary>
    public static void RandomBytes(JavaRandom r, byte[] buf, int from, int len)
    {
        if (r is not MersenneTwister)
        {
            RandomBytesSlowNextInt(r, buf, from, len);
            return;
        }
        int to = from + len;
        while (from + 4 <= to)
        {
            int rnd = r.NextInt();
            buf[from++] = (byte)rnd; rnd >>= 8;
            buf[from++] = (byte)rnd; rnd >>= 8;
            buf[from++] = (byte)rnd; rnd >>= 8;
            buf[from++] = (byte)rnd;
        }
        if (to > from)
        {
            for (int rnd = r.NextInt(); from < to; rnd >>= 8) buf[from++] = (byte)rnd;
        }
    }

    [Obsolete("use Freenet.Support.Fields instead")]
    public static bool ByteArrayEqual(byte[] a, byte[] b, int offset, int length) => Fields.ByteArrayEqual(a, b, offset, offset, length);

    /// <summary>Creates a large key from a smaller key using SHA-1, as in PGP: hash(0*n || entropy) for n = 1, 2, ...</summary>
    public static void MakeKey(byte[] entropy, byte[] key, int offset, int len)
    {
        MessageDigest ctx = HashType.SHA1.Get();
        int ctxLength = ctx.GetDigestLength();
        int ic = 0;
        while (len > 0)
        {
            ic++;
            for (int i = 0; i < ic; i++) ctx.Update((byte)0);
            ctx.Update(entropy, 0, entropy.Length);
            int bc;
            if (len > ctxLength)
            {
                ctx.Digest(key, offset, ctxLength);
                bc = ctxLength;
            }
            else
            {
                byte[] hash = ctx.Digest();
                bc = System.Math.Min(len, hash.Length);
                Array.Copy(hash, 0, key, offset, bc);
            }
            offset += bc;
            len -= bc;
        }
        Array.Clear(entropy);
    }

    /// <summary>Instantiate a cipher in Freenet.Crypt.Ciphers by its (Java) class name, e.g. "Rijndael".</summary>
    public static IBlockCipher GetCipherByName(string name)
    {
        try
        {
            return (IBlockCipher)Loader.GetInstance("freenet.crypt.ciphers." + name);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            return null;
        }
    }

    /// <summary>Instantiate a cipher by name with a key size argument.</summary>
    public static IBlockCipher GetCipherByName(string name, int keySize)
    {
        try
        {
            return (IBlockCipher)Loader.GetInstance("freenet.crypt.ciphers." + name, [typeof(int)], [keySize]);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            return null;
        }
    }

    /// <returns>log2 of n, rounded up.</returns>
    public static int Log2(long n)
    {
        int log2 = 0;
        while (log2 < 63 && 1L << log2 < n) ++log2;
        return log2;
    }

    public static void ReadFully(Stream @in, byte[] b) => ReadFully(@in, b, 0, b.Length);

    public static void ReadFully(Stream @in, byte[] b, int off, int length)
    {
        int total = 0;
        while (total < length)
        {
            int got = @in.Read(b, off + total, length - total);
            if (got <= 0) throw new EOFException();
            total += got;
        }
    }

    /// <summary>Converts a key digest to a double in [0, 1]: |first 8 bytes as little-endian long| / Long.MAX_VALUE.</summary>
    public static double KeyDigestAsNormalizedDouble(byte[] digest)
    {
        long asLong = Fields.BytesToLong(digest);
        asLong = asLong == long.MinValue ? long.MinValue : System.Math.Abs(asLong);
        // Math.abs(Long.MIN_VALUE) == Long.MIN_VALUE in Java
        if (asLong == long.MinValue) asLong = long.MaxValue;
        return asLong / (double)long.MaxValue;
    }
}
