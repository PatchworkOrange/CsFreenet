using System.Text;

namespace Freenet.Compat;

/// <summary>Growable bit set equivalent to java.util.BitSet (the subset Freenet uses).</summary>
public sealed class BitSet : IEquatable<BitSet>
{
    private ulong[] words;

    public BitSet() : this(64) { }

    public BitSet(int nbits)
    {
        if (nbits < 0) throw new ArgumentOutOfRangeException(nameof(nbits));
        words = new ulong[System.Math.Max(1, (nbits + 63) >> 6)];
    }

    private void Ensure(int wordIndex)
    {
        if (wordIndex >= words.Length) Array.Resize(ref words, System.Math.Max(words.Length * 2, wordIndex + 1));
    }

    public bool Get(int index)
    {
        if (index < 0) throw new IndexOutOfRangeException();
        int w = index >> 6;
        return w < words.Length && (words[w] & (1UL << (index & 63))) != 0;
    }

    public void Set(int index)
    {
        if (index < 0) throw new IndexOutOfRangeException();
        int w = index >> 6;
        Ensure(w);
        words[w] |= 1UL << (index & 63);
    }

    public void Set(int index, bool value)
    {
        if (value) Set(index);
        else Clear(index);
    }

    public void Clear(int index)
    {
        if (index < 0) throw new IndexOutOfRangeException();
        int w = index >> 6;
        if (w >= words.Length) return;
        words[w] &= ~(1UL << (index & 63));
    }

    public void Clear() => Array.Clear(words);

    /// <summary>Sets bits [fromIndex, toIndex) to the value.</summary>
    public void Set(int fromIndex, int toIndex, bool value)
    {
        if (fromIndex < 0 || toIndex < fromIndex) throw new IndexOutOfRangeException();
        if (!value)
        {
            Clear(fromIndex, toIndex);
            return;
        }
        if (toIndex > fromIndex) Ensure((toIndex - 1) >> 6);
        for (int i = fromIndex; i < toIndex;)
        {
            if ((i & 63) == 0 && toIndex - i >= 64)
            {
                words[i >> 6] = ulong.MaxValue;
                i += 64;
            }
            else
            {
                words[i >> 6] |= 1UL << (i & 63);
                i++;
            }
        }
    }

    /// <summary>Clears bits [fromIndex, toIndex); toIndex may be int.MaxValue.</summary>
    public void Clear(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || toIndex < fromIndex) throw new IndexOutOfRangeException();
        long end = System.Math.Min((long)toIndex, (long)words.Length * 64);
        for (long i = fromIndex; i < end;)
        {
            int w = (int)(i >> 6);
            if ((i & 63) == 0 && i + 64 <= end)
            {
                words[w] = 0;
                i += 64;
            }
            else
            {
                words[w] &= ~(1UL << (int)(i & 63));
                i++;
            }
        }
    }

    public BitSet Clone()
    {
        var b = new BitSet(0);
        b.words = (ulong[])words.Clone();
        return b;
    }

    /// <summary>java.util.BitSet.valueOf(byte[]): little-endian, bit 0 is the low bit of byte 0.</summary>
    public static BitSet ValueOf(byte[] bytes)
    {
        var b = new BitSet(bytes.Length * 8);
        for (int i = 0; i < bytes.Length; i++) b.words[i >> 3] |= (ulong)bytes[i] << ((i & 7) * 8);
        return b;
    }

    /// <summary>java.util.BitSet.toByteArray(): the minimal little-endian bytes holding all set bits.</summary>
    public byte[] ToByteArray()
    {
        int len = (Length() + 7) / 8;
        var r = new byte[len];
        for (int i = 0; i < len; i++) r[i] = (byte)(words[i >> 3] >> ((i & 7) * 8));
        return r;
    }

    public int NextClearBit(int fromIndex)
    {
        if (fromIndex < 0) throw new IndexOutOfRangeException();
        int i = fromIndex;
        while (Get(i)) i++;
        return i;
    }

    public int PreviousSetBit(int fromIndex)
    {
        if (fromIndex < 0)
        {
            if (fromIndex == -1) return -1;
            throw new IndexOutOfRangeException();
        }
        for (int i = System.Math.Min(fromIndex, words.Length * 64 - 1); i >= 0; i--) if (Get(i)) return i;
        return -1;
    }

    public void Flip(int index) => Set(index, !Get(index));

    public void Flip(int fromIndex, int toIndex)
    {
        for (int i = fromIndex; i < toIndex; i++) Flip(i);
    }

    /// <summary>Number of bits of space actually in use (a multiple of 64).</summary>
    public int Size() => words.Length * 64;

    public bool Intersects(BitSet set)
    {
        for (int i = System.Math.Min(words.Length, set.words.Length) - 1; i >= 0; i--)
            if ((words[i] & set.words[i]) != 0) return true;
        return false;
    }

    public bool IsEmpty() => Length() == 0;

    /// <summary>Index of the highest set bit plus one.</summary>
    public int Length()
    {
        for (int i = words.Length - 1; i >= 0; i--)
            if (words[i] != 0) return i * 64 + (64 - System.Numerics.BitOperations.LeadingZeroCount(words[i]));
        return 0;
    }

    public int Cardinality()
    {
        int c = 0;
        foreach (ulong w in words) c += System.Numerics.BitOperations.PopCount(w);
        return c;
    }

    public int NextSetBit(int fromIndex)
    {
        if (fromIndex < 0) throw new IndexOutOfRangeException();
        for (int i = fromIndex; i < words.Length * 64; i++) if (Get(i)) return i;
        return -1;
    }

    public bool Equals(BitSet other)
    {
        if (other == null) return false;
        int n = System.Math.Max(words.Length, other.words.Length);
        for (int i = 0; i < n; i++)
        {
            ulong a = i < words.Length ? words[i] : 0, b = i < other.words.Length ? other.words[i] : 0;
            if (a != b) return false;
        }
        return true;
    }

    public override bool Equals(object obj) => obj is BitSet b && Equals(b);

    public override int GetHashCode()
    {
        long h = 1234;
        for (int i = words.Length; --i >= 0;) h ^= (long)words[i] * (i + 1);
        return (int)((h >> 32) ^ h);
    }

    /// <summary>Same format as Java: "{1, 4, 7}".</summary>
    public override string ToString()
    {
        var sb = new StringBuilder("{");
        bool first = true;
        for (int i = NextSetBit(0); i >= 0; i = NextSetBit(i + 1))
        {
            if (!first) sb.Append(", ");
            sb.Append(i);
            first = false;
        }
        return sb.Append('}').ToString();
    }
}
