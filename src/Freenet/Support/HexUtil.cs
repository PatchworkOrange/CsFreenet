using System.Numerics;
using System.Text;
using Freenet.Compat;

namespace Freenet.Support;

/// <summary>Number in hexadecimal format are used throughout Freenet. Converted from freenet.support.HexUtil.</summary>
public static class HexUtil
{
    private static readonly bool logDEBUG = Logger.ShouldLog(LogLevel.DEBUG, typeof(HexUtil));

    /// <summary>Converts a byte array into a string of lower case hex chars.</summary>
    public static string BytesToHex(byte[] bs, int off, int length)
    {
        if (bs.Length < off + length)
            throw new ArgumentException("Total length: " + bs.Length + ", offset: " + off + ", length: " + length);
        var sb = new StringBuilder(length * 2);
        BytesToHexAppend(bs, off, length, sb);
        return sb.ToString();
    }

    public static void BytesToHexAppend(byte[] bs, int off, int length, StringBuilder sb)
    {
        if (bs.Length < off + length) throw new ArgumentException();
        sb.EnsureCapacity(sb.Length + length * 2);
        for (int i = off; i < off + length; i++)
        {
            sb.Append(Java.ForDigit((bs[i] >> 4) & 0xf, 16));
            sb.Append(Java.ForDigit(bs[i] & 0xf, 16));
        }
    }

    public static string BytesToHex(byte[] bs) => BytesToHex(bs, 0, bs.Length);

    public static byte[] HexToBytes(string s) => HexToBytes(s, 0);

    public static byte[] HexToBytes(string s, int off)
    {
        var bs = new byte[off + (1 + s.Length) / 2];
        HexToBytes(s, bs, off);
        return bs;
    }

    /// <summary>Converts a String of hex characters into an array of bytes.</summary>
    /// <param name="s">A string of hex characters (upper case or lower) of even length.</param>
    /// <param name="out">A byte array of length at least s.length()/2 + off</param>
    /// <param name="off">The first byte to write of the array</param>
    public static void HexToBytes(string s, byte[] @out, int off)
    {
        int slen = s.Length;
        if (slen % 2 != 0) s = '0' + s;
        if (@out.Length < off + slen / 2)
            throw new IndexOutOfRangeException("Output buffer too small for input (" + @out.Length + '<' + off + slen / 2 + ')');
        // Safe to assume the string is even length
        for (int i = 0; i < slen; i += 2)
        {
            int b1 = Java.Digit(s[i], 16);
            int b2 = Java.Digit(s[i + 1], 16);
            if (b1 < 0 || b2 < 0) throw new FormatException();
            @out[off + i / 2] = (byte)(b1 << 4 | b2);
        }
    }

    /// <summary>Pack the bits in ba into a byte[].</summary>
    public static byte[] BitsToBytes(BitSet ba, int size)
    {
        int bytesAlloc = CountBytesForBits(size);
        var b = new byte[bytesAlloc];
        StringBuilder sb = null;
        if (logDEBUG) sb = new StringBuilder(8 * bytesAlloc);
        for (int i = 0; i < b.Length; i++)
        {
            short s = 0;
            for (int j = 0; j < 8; j++)
            {
                int idx = i * 8 + j;
                bool val = idx <= size - 1 && ba.Get(idx);
                s |= (short)(val ? (1 << j) : 0);
                if (logDEBUG) sb.Append(val ? '1' : '0');
            }
            if (s > 255) throw new InvalidOperationException("WTF? s = " + s);
            b[i] = (byte)s;
        }
        if (logDEBUG)
            Logger.Debug(typeof(HexUtil), "bytes: " + bytesAlloc + " returned from bitsToBytes(" + ba + ',' + size + "): " + BytesToHex(b) + " for " + sb);
        return b;
    }

    /// <summary>Pack the bits in ba into a byte[] then convert that to a hex string and return it.</summary>
    public static string BitsToHexString(BitSet ba, int size) => BytesToHex(BitsToBytes(ba, size));

    /// <returns>The hex representation of a BigInteger's two's complement bytes (BigInteger.toByteArray).</returns>
    public static string ToHexString(BigInteger i) => BytesToHex(i.ToJavaByteArray());

    public static int CountBytesForBits(int size) => (size + 7) / 8; // Brackets matter here! == ((size+7)/8)

    public static void BytesToBits(byte[] b, BitSet ba, int maxSize)
    {
        if (logDEBUG) Logger.Debug(typeof(HexUtil), "bytesToBits(" + BytesToHex(b) + ",ba," + maxSize);
        int x = 0;
        foreach (byte bi in b)
        {
            for (int j = 0; j < 8; j++)
            {
                if (x > maxSize) break;
                int mask = 1 << j;
                bool value = (mask & (sbyte)bi) != 0;
                ba.Set(x, value);
                x++;
            }
        }
    }

    /// <summary>Read a hex string of bits and write it into a bitset.</summary>
    public static void HexToBits(string s, BitSet ba, int length)
    {
        byte[] b = HexToBytes(s);
        BytesToBits(b, ba, length);
    }

    /// <summary>Write a (reasonably short) BigInteger to a stream: 2-byte length then BigInteger.toByteArray().</summary>
    public static void WriteBigInteger(BigInteger integer, IDataOutput @out)
    {
        if (integer.Sign == -1) throw new InvalidOperationException("Negative BigInteger!");
        byte[] buf = integer.ToJavaByteArray();
        if (buf.Length > short.MaxValue) throw new InvalidOperationException("Too long: " + buf.Length);
        @out.WriteShort((short)buf.Length);
        @out.Write(buf);
    }

    /// <summary>Read a (reasonably short) BigInteger from a DataInputStream.</summary>
    public static BigInteger ReadBigInteger(IDataInput dis)
    {
        short i = dis.ReadShort();
        if (i < 0) throw new IOException("Invalid BigInteger length: " + i);
        var buf = new byte[i];
        dis.ReadFully(buf);
        return Java.PositiveBigInteger(buf);
    }

    /// <summary>Turn a BigInteger into a hex string. BigInteger.toString(16) NPEs on Sun JDK 1.4.2_05, hence this.</summary>
    public static string BiToHex(BigInteger bi) => BytesToHex(bi.ToJavaByteArray());
}
