using System.Security.Cryptography;

namespace Freenet.Compat;

/// <summary>
/// Exact port of java.util.Random. Freenet subclasses Random (MersenneTwister, RandomSource,
/// Yarrow, ...) and overrides <see cref="Next"/>, and several algorithms depend on the precise
/// derivation of nextInt(bound)/nextLong/nextBytes from next(bits), so this mirrors the JDK
/// bit for bit.
/// </summary>
public class JavaRandom
{
    private const long Multiplier = 0x5DEECE66DL;
    private const long Addend = 0xBL;
    private const long Mask = (1L << 48) - 1;
    private const double DoubleUnit = 1.0 / (1L << 53);

    private long seed;
    private readonly object seedLock = new();
    private double nextNextGaussian;
    private bool haveNextNextGaussian;

    private static long seedUniquifier = 8682522807148012L;

    private static long SeedUniquifier()
    {
        while (true)
        {
            long current = Interlocked.Read(ref seedUniquifier);
            long next = unchecked(current * 1181783497276652981L);
            if (Interlocked.CompareExchange(ref seedUniquifier, next, current) == current) return next;
        }
    }

    public JavaRandom() : this(SeedUniquifier() ^ Java.NanoTime()) { }

    public JavaRandom(long seed)
    {
        this.seed = InitialScramble(seed);
        // Like Java, the constructor calls the virtual SetSeed only for exact java.util.Random;
        // subclasses initialise their own state in their constructors.
    }

    private static long InitialScramble(long seed) => (seed ^ Multiplier) & Mask;

    /// <summary>Sets the seed of this random number generator using a single long seed.</summary>
    public virtual void SetSeed(long seed)
    {
        lock (seedLock)
        {
            this.seed = InitialScramble(seed);
            haveNextNextGaussian = false;
        }
    }

    /// <summary>Generates the next pseudorandom number (the low <paramref name="bits"/> bits are random).</summary>
    protected virtual int Next(int bits)
    {
        lock (seedLock)
        {
            seed = unchecked(seed * Multiplier + Addend) & Mask;
            return (int)((ulong)seed >> (48 - bits));
        }
    }

    /// <summary>Clears the cached nextGaussian value (used by subclasses when reseeding).</summary>
    protected void ClearGaussian()
    {
        haveNextNextGaussian = false;
    }

    public virtual void NextBytes(byte[] bytes) => NextBytes(bytes.AsSpan());

    public virtual void NextBytes(Span<byte> bytes)
    {
        for (int i = 0, len = bytes.Length; i < len;)
        {
            for (int rnd = NextInt(), n = Math.Min(len - i, 4); n-- > 0; rnd >>= 8)
                bytes[i++] = (byte)rnd;
        }
    }

    public virtual int NextInt() => Next(32);

    public virtual int NextInt(int bound)
    {
        if (bound <= 0) throw new ArgumentException("bound must be positive");
        int r = Next(31);
        int m = bound - 1;
        if ((bound & m) == 0) // i.e., bound is a power of 2
        {
            r = (int)((bound * (long)r) >> 31);
        }
        else
        {
            for (int u = r; u - (r = u % bound) + m < 0; u = Next(31)) { }
        }
        return r;
    }

    public virtual long NextLong() => unchecked(((long)Next(32) << 32) + Next(32));

    public virtual bool NextBoolean() => Next(1) != 0;

    public virtual float NextFloat() => Next(24) / ((float)(1 << 24));

    public virtual double NextDouble() => (((long)Next(26) << 27) + Next(27)) * DoubleUnit;

    public virtual double NextGaussian()
    {
        lock (seedLock)
        {
            if (haveNextNextGaussian)
            {
                haveNextNextGaussian = false;
                return nextNextGaussian;
            }
        }
        double v1, v2, s;
        do
        {
            v1 = 2 * NextDouble() - 1; // between -1 and 1
            v2 = 2 * NextDouble() - 1;
            s = v1 * v1 + v2 * v2;
        } while (s >= 1 || s == 0);
        double multiplier = Math.Sqrt(-2 * Math.Log(s) / s);
        lock (seedLock)
        {
            nextNextGaussian = v2 * multiplier;
            haveNextNextGaussian = true;
        }
        return v1 * multiplier;
    }

    /// <summary>Random.nextInt(origin, bound) style helper used by a few callers.</summary>
    public int NextInt(int origin, int bound)
    {
        if (origin >= bound) throw new ArgumentException("bound must be greater than origin");
        int n = bound - origin;
        if (n > 0) return NextInt(n) + origin;
        int r;
        do { r = NextInt(); } while (r < origin || r >= bound);
        return r;
    }
}

/// <summary>
/// Equivalent of java.security.SecureRandom backed by the OS CSPRNG. Next(bits) draws from the
/// OS generator; <see cref="GenerateSeed"/> returns fresh OS entropy.
/// </summary>
public class JavaSecureRandom : JavaRandom
{
    public JavaSecureRandom() : base(0) { }

    /// <summary>SecureRandom(seed): the OS generator cannot be seeded deterministically, so the seed is ignored (adds no entropy).</summary>
    public JavaSecureRandom(byte[] seed) : base(0) { }

    public override void SetSeed(long seed) { }

    public virtual void SetSeed(byte[] seed) { }

    protected override int Next(int bits)
    {
        Span<byte> b = stackalloc byte[4];
        RandomNumberGenerator.Fill(b);
        int next = (b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3];
        return (int)((uint)next >> (32 - bits));
    }

    public override void NextBytes(Span<byte> bytes) => RandomNumberGenerator.Fill(bytes);

    public virtual byte[] GenerateSeed(int numBytes) => RandomNumberGenerator.GetBytes(numBytes);
}
