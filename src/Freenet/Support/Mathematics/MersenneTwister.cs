using Freenet.Compat;

namespace Freenet.Support.Mathematics;

/// <summary>
/// MT19937 pseudo-random generator exposed through the java.util.Random API.
/// <para>
/// Freenet's class extends org.spaceroots.mantissa.random.MersenneTwister from freenet-ext.jar;
/// that base (Luc Maisonobe's implementation of Matsumoto &amp; Nishimura's algorithm, the same
/// code later adopted by Apache Commons Math) is folded into this class so the output sequence
/// for a given seed is identical to the Java node.
/// </para>
/// The public methods are synchronized like the Java class; use <see cref="CreateUnsynchronized"/>
/// for a faster single-threaded instance.
/// </summary>
public class MersenneTwister : JavaRandom
{
    private const int N = 624;
    private const int M = 397;
    private static readonly int[] MAG01 = { 0x0, unchecked((int)0x9908b0df) };

    private readonly int[] mt = new int[N];
    private int mti;
    protected readonly object syncLock = new();

    /// <summary>Creates a generator seeded from the current time and the object's identity hash.</summary>
    public MersenneTwister() : base(0)
    {
        UnsynchronizedSetSeed(Java.CurrentTimeMillis() + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this));
    }

    public MersenneTwister(int seed) : base(0)
    {
        UnsynchronizedSetSeed(seed);
    }

    public MersenneTwister(int[] seed) : base(0)
    {
        UnsynchronizedSetSeed(seed);
    }

    public MersenneTwister(long seed) : base(0)
    {
        UnsynchronizedSetSeed(seed);
    }

    /// <summary>Deprecated: use <see cref="CreateSynchronized"/> or <see cref="CreateUnsynchronized"/>.</summary>
    [Obsolete]
    public MersenneTwister(byte[] seed) : base(0)
    {
        UnsynchronizedSetSeed(Fields.BytesToInts(seed, 0, seed.Length));
    }

    public virtual void SetSeed(int seed)
    {
        lock (syncLock) UnsynchronizedSetSeed(seed);
    }

    public virtual void SetSeed(int[] seed)
    {
        lock (syncLock) UnsynchronizedSetSeed(seed);
    }

    public override void SetSeed(long seed)
    {
        lock (syncLock) UnsynchronizedSetSeed(seed);
    }

    public virtual void SetSeed(byte[] seed)
    {
        lock (syncLock) UnsynchronizedSetSeed(Fields.BytesToInts(seed, 0, seed.Length));
    }

    protected override int Next(int bits)
    {
        lock (syncLock) return UnsynchronizedNext(bits);
    }

    /// <summary>Create a thread-safe generator from a byte seed (converted to ints big-endian).</summary>
    public static MersenneTwister CreateSynchronized(byte[] seed) => new(Fields.BytesToInts(seed));

    /// <summary>Create a generator that is not thread-safe, but faster.</summary>
    public static MersenneTwister CreateUnsynchronized(byte[] seed) => new Unsynchronized(seed);

    private sealed class Unsynchronized : MersenneTwister
    {
        internal Unsynchronized(byte[] seed) : base(Fields.BytesToInts(seed)) { }

        protected override int Next(int bits) => UnsynchronizedNext(bits);
        public override void SetSeed(int seed) => UnsynchronizedSetSeed(seed);
        public override void SetSeed(int[] seed) => UnsynchronizedSetSeed(seed);
        public override void SetSeed(long seed) => UnsynchronizedSetSeed(seed);
        public override void SetSeed(byte[] seed) => UnsynchronizedSetSeed(Fields.BytesToInts(seed));
    }

    // ---- mantissa MersenneTwister core ----

    internal void UnsynchronizedSetSeed(int seed)
    {
        // we use a long masked by 0xffffffffL as a poor man unsigned int
        long longMT = seed;
        mt[0] = (int)longMT;
        for (mti = 1; mti < N; ++mti)
        {
            // See Knuth TAOCP Vol2. 3rd Ed. P.106 for multiplier.
            longMT = (1812433253L * (longMT ^ (longMT >> 30)) + mti) & 0xffffffffL;
            mt[mti] = (int)longMT;
        }
        ClearGaussian();
    }

    internal void UnsynchronizedSetSeed(int[] seed)
    {
        if (seed == null)
        {
            UnsynchronizedSetSeed(Java.CurrentTimeMillis() + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this));
            return;
        }

        UnsynchronizedSetSeed(19650218);
        int i = 1;
        int j = 0;

        for (int k = Math.Max(N, seed.Length); k != 0; k--)
        {
            long l0 = (mt[i] & 0x7fffffffL) | ((mt[i] < 0) ? 0x80000000L : 0x0L);
            long l1 = (mt[i - 1] & 0x7fffffffL) | ((mt[i - 1] < 0) ? 0x80000000L : 0x0L);
            long l = (l0 ^ ((l1 ^ (l1 >> 30)) * 1664525L)) + seed[j] + j; // non linear
            mt[i] = (int)(l & 0xffffffffL);
            i++;
            j++;
            if (i >= N)
            {
                mt[0] = mt[N - 1];
                i = 1;
            }
            if (j >= seed.Length) j = 0;
        }

        for (int k = N - 1; k != 0; k--)
        {
            long l0 = (mt[i] & 0x7fffffffL) | ((mt[i] < 0) ? 0x80000000L : 0x0L);
            long l1 = (mt[i - 1] & 0x7fffffffL) | ((mt[i - 1] < 0) ? 0x80000000L : 0x0L);
            long l = (l0 ^ ((l1 ^ (l1 >> 30)) * 1566083941L)) - i; // non linear
            mt[i] = (int)(l & 0xffffffffL);
            i++;
            if (i >= N)
            {
                mt[0] = mt[N - 1];
                i = 1;
            }
        }

        mt[0] = unchecked((int)0x80000000); // MSB is 1; assuring non-zero initial array
        ClearGaussian();
    }

    internal void UnsynchronizedSetSeed(long seed)
    {
        UnsynchronizedSetSeed(new[] { (int)((ulong)seed >> 32), (int)(seed & 0xffffffffL) });
    }

    internal int UnsynchronizedNext(int bits)
    {
        int y;

        if (mti >= N)
        {
            // generate N words at one time
            int mtNext = mt[0];
            for (int k = 0; k < N - M; ++k)
            {
                int mtCurr = mtNext;
                mtNext = mt[k + 1];
                y = (mtCurr & unchecked((int)0x80000000)) | (mtNext & 0x7fffffff);
                mt[k] = mt[k + M] ^ (int)((uint)y >> 1) ^ MAG01[y & 0x1];
            }
            for (int k = N - M; k < N - 1; ++k)
            {
                int mtCurr = mtNext;
                mtNext = mt[k + 1];
                y = (mtCurr & unchecked((int)0x80000000)) | (mtNext & 0x7fffffff);
                mt[k] = mt[k + (M - N)] ^ (int)((uint)y >> 1) ^ MAG01[y & 0x1];
            }
            y = (mtNext & unchecked((int)0x80000000)) | (mt[0] & 0x7fffffff);
            mt[N - 1] = mt[M - 1] ^ (int)((uint)y >> 1) ^ MAG01[y & 0x1];

            mti = 0;
        }

        y = mt[mti++];

        // tempering
        y ^= (int)((uint)y >> 11);
        y ^= (y << 7) & unchecked((int)0x9d2c5680);
        y ^= (y << 15) & unchecked((int)0xefc60000);
        y ^= (int)((uint)y >> 18);

        return (int)((uint)y >> (32 - bits));
    }
}
