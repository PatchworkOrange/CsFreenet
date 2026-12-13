using System.Globalization;
using Freenet.Compat;
using Freenet.Support;
using MessageDigest = Freenet.Compat.MessageDigest;

namespace Freenet.Crypt;

/// <summary>
/// An implementation of the Yarrow PRNG, by Counterpane (Schneier, Kelsey, Ferguson), using SHA-1
/// and Rijndael by default. Converted from freenet.crypt.Yarrow. Given the same seed file and
/// entropy, the output stream is identical to the Java node's.
/// </summary>
public partial class Yarrow : RandomSource, IPersistentRandomSource
{
    private static volatile bool logMINOR;

    static Yarrow()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(Yarrow))));
    }

    private const bool DEBUG = false;

    /// <summary>Security parameters.</summary>
    private const int Pg = 10;

    private readonly JavaSecureRandom sr;

    /// <summary>A file to which seed data should be dumped periodically (path; null if none).</summary>
    public readonly string seedfile;

    public Yarrow() : this("prng.seed", "SHA1", "Rijndael", true, true) { }

    public Yarrow(bool canBlock) : this("prng.seed", "SHA1", "Rijndael", true, canBlock) { }

    public Yarrow(string seed) : this(seed, "SHA1", "Rijndael", true, true) { }

    public Yarrow(string seed, string digest, string cipher, bool updateSeed, bool canBlock)
        : this(seed, digest, cipher, updateSeed, canBlock, true) { }

    internal Yarrow(string seed, string digest, string cipher, bool updateSeed, bool canBlock, bool reseedOnStartup)
    {
        sr = new JavaSecureRandom();
        try
        {
            Accumulator_init(digest);
            Reseed_init(digest);
            Generator_init(cipher);
        }
        catch (ArgumentException e)
        {
            Logger.Error(this, "Could not init pools trying to getInstance(" + digest + "): " + e, e);
            throw new InvalidOperationException("Cannot initialize Yarrow!: " + e, e);
        }
        // Dont try to update the seedfile if we know that it wont be possible anyways
        seedfile = updateSeed && seed != "/dev/urandom" ? seed : null;
        if (reseedOnStartup)
        {
            Entropy_init(seed, reseedOnStartup);
            SeedFromExternalStuff(canBlock);
            // Now, fast pool reseed, then slow pool reseed to ensure that the slow pool is as random as possible
            Fast_pool_reseed();
            Slow_pool_reseed();
        }
        else
        {
            Read_seed(seed);
        }
    }

    private void SeedFromExternalStuff(bool canBlock)
    {
        var buf = new byte[32];
        if (Path.DirectorySeparatorChar == '/')
        {
            if (File.Exists("/dev/hwrng"))
            {
                try
                {
                    using var dis = new DataInputStream(new FileStream("/dev/hwrng", FileMode.Open, FileAccess.Read));
                    dis.ReadFully(buf);
                    ConsumeBytes(buf);
                    dis.ReadFully(buf);
                    ConsumeBytes(buf);
                }
                catch (Exception t)
                {
                    Logger.Normal(this, "Can't read /dev/hwrng even though exists and is readable: " + t, t);
                }
            }
            // Read some bits from /dev/urandom
            try
            {
                using var dis = new DataInputStream(new FileStream("/dev/urandom", FileMode.Open, FileAccess.Read));
                dis.ReadFully(buf);
                ConsumeBytes(buf);
                dis.ReadFully(buf);
                ConsumeBytes(buf);
            }
            catch (Exception t)
            {
                Logger.Normal(this, "Can't read /dev/urandom: " + t, t);
                // We can't read it; let's skip /dev/random and seed from SecureRandom.generateSeed()
                canBlock = true;
            }
            if (canBlock)
            {
                // Read some bits from /dev/random
                try
                {
                    using var dis = new DataInputStream(new FileStream("/dev/random", FileMode.Open, FileAccess.Read));
                    dis.ReadFully(buf);
                    ConsumeBytes(buf);
                    dis.ReadFully(buf);
                    ConsumeBytes(buf);
                }
                catch (Exception t)
                {
                    Logger.Normal(this, "Can't read /dev/random: " + t, t);
                }
            }
        }
        else
        {
            // Force generateSeed(), since we can't read random data from anywhere else.
            // Anyway, Windows's CAPI won't block.
            canBlock = true;
        }
        if (canBlock)
        {
            // SecureRandom hopefully acts as a proxy for CAPI on Windows
            buf = sr.GenerateSeed(32);
            ConsumeBytes(buf);
            buf = sr.GenerateSeed(32);
            ConsumeBytes(buf);
        }
        // A little more consumption of the free and total memory
        ConsumeString(Java.LongToHexString(GC.GetTotalMemory(false)));
        ConsumeString(Java.LongToHexString(Environment.WorkingSet));
    }

    private void Entropy_init(string seed, bool reseedOnStartup)
    {
        if (reseedOnStartup)
        {
            var startupEntropy = new EntropySource();
            // Consume the environment (Java: System properties)
            foreach (System.Collections.DictionaryEntry kv in Environment.GetEnvironmentVariables())
            {
                ConsumeString(kv.Key?.ToString() ?? "");
                ConsumeString(kv.Value?.ToString() ?? "");
            }
            ConsumeString(Environment.MachineName + Environment.OSVersion + Environment.ProcessId);
            // Consume the local IP address
            try
            {
                ConsumeString(System.Net.Dns.GetHostName());
            }
            catch (Exception)
            {
                // Ignore
            }
            ReadStartupEntropy(startupEntropy);
        }
        Read_seed(seed);
    }

    protected virtual void ReadStartupEntropy(EntropySource startupEntropy)
    {
        // Consume the current time
        AcceptEntropy(startupEntropy, Java.CurrentTimeMillis(), 0);
        AcceptEntropy(startupEntropy, Java.NanoTime(), 0);
        // Free and total memory
        AcceptEntropy(startupEntropy, GC.GetTotalMemory(false), 0);
        AcceptEntropy(startupEntropy, Environment.WorkingSet, 0);
    }

    /// <summary>Seed handling: read up to 32 longs of entropy from the seed file.</summary>
    private void Read_seed(string filename)
    {
        try
        {
            using var dis = new DataInputStream(new BufferedStream(new FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)));
            var seedFile = new EntropySource();
            for (int i = 0; i < 32; i++) AcceptEntropy(seedFile, dis.ReadLong(), 64);
        }
        catch (EOFException)
        {
            // Short or empty seed file: use what we have.
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (e is not FileNotFoundException && e is not DirectoryNotFoundException)
                Logger.Error(this, "IOE trying to read the seedfile from disk : " + e.Message);
            else
                Logger.Error(this, "IOE trying to read the seedfile from disk : " + e.Message);
        }
        Fast_pool_reseed();
    }

    private long timeLastWroteSeed = -1;

    private void Write_seed(string filename) => Write_seed(filename, false);

    public void Write_seed(bool force) => Write_seed(seedfile, force);

    private void Write_seed(string filename, bool force)
    {
        if (filename == null) return;
        if (!force)
        {
            lock (this)
            {
                long now = Java.CurrentTimeMillis();
                if (now - timeLastWroteSeed <= 60 * 60 * 1000L) return; // once per hour
                timeLastWroteSeed = now;
            }
        }
        try
        {
            using var dos = new DataOutputStream(new BufferedStream(new FileStream(filename, FileMode.Create, FileAccess.Write)));
            for (int i = 0; i < 32; i++) dos.WriteLong(NextLong());
            dos.Flush();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Logger.Error(this, "IOE while saving the seed file! : " + e.Message);
        }
    }

    // Generation Systems
    private IBlockCipher cipher_ctx;
    private byte[] output_buffer, counter, allZeroString, tmp;
    private int output_count, fetch_counter;

    private void Generator_init(string cipher)
    {
        cipher_ctx = Util.GetCipherByName(cipher);
        output_buffer = new byte[cipher_ctx.GetBlockSize() / 8];
        counter = new byte[cipher_ctx.GetBlockSize() / 8];
        allZeroString = new byte[cipher_ctx.GetBlockSize() / 8];
        tmp = new byte[cipher_ctx.GetKeySize() / 8];
        fetch_counter = output_buffer.Length;
    }

    private void CounterInc()
    {
        for (int i = counter.Length - 1; i >= 0; i--)
            if (++counter[i] != 0) break;
    }

    private void GenerateOutput()
    {
        CounterInc();
        output_buffer = new byte[counter.Length];
        cipher_ctx.Encipher(counter, output_buffer);
        if (output_count++ > Pg)
        {
            output_count = 0;
            NextBytes(tmp);
            Rekey(tmp);
        }
    }

    private void Rekey(byte[] key)
    {
        cipher_ctx.Initialize(key);
        counter = new byte[allZeroString.Length];
        cipher_ctx.Encipher(allZeroString, counter);
        Array.Clear(key);
    }

    // Fetches count bytes of randomness into the shared buffer, returning an offset to the bytes
    private int GetBytes(int count)
    {
        lock (this)
        {
            if (fetch_counter + count > output_buffer.Length)
            {
                fetch_counter = 0;
                GenerateOutput();
                return GetBytes(count);
            }
            int rv = fetch_counter;
            fetch_counter += count;
            return rv;
        }
    }

    internal static readonly int[][] bitTable =
    [
        [0, 0x0],
        [1, 0x1], [1, 0x3], [1, 0x7], [1, 0xf], [1, 0x1f], [1, 0x3f], [1, 0x7f], [1, 0xff],
        [2, 0x1ff], [2, 0x3ff], [2, 0x7ff], [2, 0xfff], [2, 0x1fff], [2, 0x3fff], [2, 0x7fff], [2, 0xffff],
        [3, 0x1ffff], [3, 0x3ffff], [3, 0x7ffff], [3, 0xfffff], [3, 0x1fffff], [3, 0x3fffff], [3, 0x7fffff], [3, 0xffffff],
        [4, 0x1ffffff], [4, 0x3ffffff], [4, 0x7ffffff], [4, 0xfffffff], [4, 0x1fffffff], [4, 0x3fffffff], [4, 0x7fffffff], [4, unchecked((int)0xffffffff)],
    ];

    // This may *look* more complicated than in is, but in fact it is loop unrolled, cache and operation optimized.
    // So don't try to simplify it... Thanks. (It also mirrors Java's signed-byte arithmetic exactly.)
    protected override int Next(int bits)
    {
        lock (this)
        {
            int[] parameters = bitTable[bits];
            int offset = GetBytes(parameters[0]);
            int val = (sbyte)output_buffer[offset];
            if (parameters[0] == 4)
                val += ((sbyte)output_buffer[offset + 1] << 24) + ((sbyte)output_buffer[offset + 2] << 16) + ((sbyte)output_buffer[offset + 3] << 8);
            else if (parameters[0] == 3)
                val += ((sbyte)output_buffer[offset + 1] << 16) + ((sbyte)output_buffer[offset + 2] << 8);
            else if (parameters[0] == 2)
                val += (sbyte)output_buffer[offset + 2] << 8;
            return val & parameters[1];
        }
    }

    // Entropy Accumulator
    private MessageDigest fast_pool, slow_pool;
    private int fast_entropy, slow_entropy;
    private bool fast_select;
    private Dictionary<EntropySource, int[]> entropySeen;

    private void Accumulator_init(string digest)
    {
        fast_pool = MessageDigest.GetInstance(digest);
        slow_pool = MessageDigest.GetInstance(digest);
        entropySeen = new Dictionary<EntropySource, int[]>(ReferenceEqualityComparer.Instance);
    }

    public override int AcceptEntropy(EntropySource source, long data, int entropyGuess) => AcceptEntropy(source, data, entropyGuess, 1.0);

    public override int AcceptEntropyBytes(EntropySource source, byte[] buf, int offset, int length, double bias)
    {
        int totalRealEntropy = 0;
        for (int i = 0; i < length; i += 8)
        {
            long thingy = 0;
            int bytes = 0;
            // NOTE: as in the Java code, this reads from the start of buf (offset is not applied).
            for (int j = 0; j < System.Math.Min(length, i + 8); j++)
            {
                thingy = (thingy << 8) + buf[j];
                bytes++;
            }
            totalRealEntropy += AcceptEntropy(source, thingy, bytes * 8, bias);
        }
        return totalRealEntropy;
    }

    private int AcceptEntropy(EntropySource source, long data, int entropyGuess, double bias) =>
        Accept_entropy(data, source, Java.D2I(bias * System.Math.Min(32, System.Math.Min(EstimateEntropy(source, data), entropyGuess))));

    private int Accept_entropy(long data, EntropySource source, int actualEntropy)
    {
        bool performedPoolReseed = false;
        byte[] b =
        [
            (byte)data, (byte)(data >> 8), (byte)(data >> 16), (byte)(data >> 24),
            (byte)(data >> 32), (byte)(data >> 40), (byte)(data >> 48), (byte)(data >> 56),
        ];
        lock (this)
        {
            fast_select = !fast_select;
            MessageDigest pool = fast_select ? fast_pool : slow_pool;
            pool.Update(b);
            if (fast_select)
            {
                fast_entropy += actualEntropy;
                if (fast_entropy > FAST_THRESHOLD)
                {
                    Fast_pool_reseed();
                    performedPoolReseed = true;
                }
            }
            else
            {
                slow_entropy += actualEntropy;
                if (source != null)
                {
                    if (!entropySeen.TryGetValue(source, out int[] contributedEntropy))
                    {
                        contributedEntropy = [actualEntropy];
                        entropySeen[source] = contributedEntropy;
                    }
                    else contributedEntropy[0] += actualEntropy;

                    if (slow_entropy >= SLOW_THRESHOLD * 2)
                    {
                        int kc = 0;
                        foreach (var e in entropySeen)
                        {
                            int[] v = e.Value;
                            if (v[0] > SLOW_THRESHOLD)
                            {
                                kc++;
                                if (kc >= SLOW_K)
                                {
                                    Slow_pool_reseed();
                                    performedPoolReseed = true;
                                    break;
                                }
                            }
                        }
                    }
                }
            }
        }
        if (performedPoolReseed && seedfile != null)
        {
            // Dont do this while synchronized on 'this' since TimeUtil.sleepUntil() might block!
            if (logMINOR) Logger.Minor(this, "Writing seedfile");
            Write_seed(seedfile);
            if (logMINOR) Logger.Minor(this, "Written seedfile");
        }
        return actualEntropy;
    }

    private static int EstimateEntropy(EntropySource source, long newVal)
    {
        int delta = unchecked((int)(newVal - source.lastVal));
        int delta2 = delta - source.lastDelta;
        source.lastDelta = delta;
        int delta3 = delta2 - source.lastDelta2;
        source.lastDelta2 = delta2;
        if (delta < 0) delta = -delta;
        if (delta2 < 0) delta2 = -delta2;
        if (delta3 < 0) delta3 = -delta3;
        if (delta > delta2) delta = delta2;
        if (delta > delta3) delta = delta3;
        // Delta is now minimum absolute delta. Round down by 1 bit on general principles, and limit entropy entered to 11 bits.
        delta >>= 1;
        delta &= (1 << 12) - 1;
        // Smear msbit right to make an n-bit mask
        delta |= delta >> 8;
        delta |= delta >> 4;
        delta |= delta >> 2;
        delta |= delta >> 1;
        // Remove one bit to make this a logarithm
        delta >>= 1;
        // Count the bits set in the word
        delta -= (delta >> 1) & 0x555;
        delta = (delta & 0x333) + ((delta >> 2) & 0x333);
        delta += delta >> 4;
        delta += delta >> 8;
        source.lastVal = newVal;
        return delta & 15;
    }

    public override int AcceptTimerEntropy(EntropySource timer) => AcceptTimerEntropy(timer, 1.0);

    public override int AcceptTimerEntropy(EntropySource timer, double bias)
    {
        long now = Java.CurrentTimeMillis();
        return AcceptEntropy(timer, now - timer.lastVal, 32, bias);
    }

    /// <summary>If entropy estimation is supported, this method will block until the specified number of bits of entropy are available. If estimation isn't supported, this method will return immediately.</summary>
    public override void WaitForEntropy(int bits) { }

    // Reseed Control
    private const int Pt = 5;
    private MessageDigest reseed_ctx;

    private void Reseed_init(string digest) => reseed_ctx = MessageDigest.GetInstance(digest);

    private void Fast_pool_reseed()
    {
        byte[] v0 = fast_pool.Digest();
        byte[] vi = v0;
        for (byte i = 0; i < Pt; i++)
        {
            reseed_ctx.Update(vi, 0, vi.Length);
            reseed_ctx.Update(v0, 0, v0.Length);
            reseed_ctx.Update(i);
            vi = reseed_ctx.Digest();
        }
        // vPt=vi
        Util.MakeKey(vi, tmp, 0, tmp.Length);
        Rekey(tmp);
        Array.Clear(v0); // blank out for security
        fast_entropy = 0;
    }

    private void Slow_pool_reseed()
    {
        byte[] slow_hash = slow_pool.Digest();
        fast_pool.Update(slow_hash, 0, slow_hash.Length);
        Fast_pool_reseed();
        slow_entropy = 0;
        entropySeen.Clear();
    }

    // Constants
    private const int FAST_THRESHOLD = 100, SLOW_THRESHOLD = 160, SLOW_K = 2;

    public override void Close() { }

    private void ConsumeString(string str) => ConsumeBytes(Java.GetUtf8Bytes(str));

    private void ConsumeBytes(byte[] bytes)
    {
        if (fast_select) fast_pool.Update(bytes, 0, bytes.Length);
        else slow_pool.Update(bytes, 0, bytes.Length);
        fast_select = !fast_select;
    }
}
