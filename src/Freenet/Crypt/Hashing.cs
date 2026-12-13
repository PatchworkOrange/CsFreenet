using System.Security.Cryptography;
using Freenet.Compat;
using Freenet.Support;
using MessageDigest = Freenet.Compat.MessageDigest;

namespace Freenet.Crypt;

/// <summary>
/// Hash algorithms used by Freenet. The bitmask values are part of the metadata format.
/// Converted from freenet.crypt.HashType (a Java enum; here a class with the same static members).
/// </summary>
public sealed class HashType
{
    public static readonly HashType SHA1 = new(0, nameof(SHA1), 1, "SHA1", 20);
    public static readonly HashType MD5 = new(1, nameof(MD5), 2, "MD5", 16);
    public static readonly HashType SHA256 = new(2, nameof(SHA256), 4, "SHA-256", 32);
    public static readonly HashType SHA384 = new(3, nameof(SHA384), 8, "SHA-384", 48);
    public static readonly HashType SHA512 = new(4, nameof(SHA512), 16, "SHA-512", 64);
    public static readonly HashType ED2K = new(5, nameof(ED2K), 32, null, 16);
    public static readonly HashType TTH = new(6, nameof(TTH), 64, null, 24);

    private static readonly HashType[] all = [SHA1, MD5, SHA256, SHA384, SHA512, ED2K, TTH];

    /// <summary>Bitmask for aggregation (metadata format).</summary>
    public readonly int bitmask;

    /// <summary>Name for MessageDigest purposes. Can be null if no MessageDigest is available.</summary>
    public readonly string javaName;

    /// <summary>Digest length in bytes.</summary>
    public readonly int hashLength;

    private readonly int ordinal;
    private readonly string name;

    private HashType(int ordinal, string name, int bitmask, string javaName, int hashLength)
    {
        this.ordinal = ordinal;
        this.name = name;
        this.bitmask = bitmask;
        this.javaName = javaName;
        this.hashLength = hashLength;
    }

    public static HashType[] Values() => (HashType[])all.Clone();

    public int Ordinal() => ordinal;

    public string Name() => name;

    public override string ToString() => name;

    public static HashType ValueOf(string name) =>
        all.FirstOrDefault(h => h.name == name) ?? throw new ArgumentException("No enum constant HashType." + name);

    /// <summary>Get a new MessageDigest for this hash type.</summary>
    public MessageDigest Get()
    {
        if (this == ED2K) return new Ed2MessageDigest();
        if (this == TTH) return new TigerTree();
        return MessageDigest.GetInstance(javaName);
    }

    [Obsolete]
    public void Recycle(MessageDigest md) { }
}

/// <summary>Converted from freenet.crypt.SHA256: SHA-256 helpers.</summary>
public static class SHA256
{
    /// <summary>Hash the whole stream (closing it), updating md.</summary>
    public static void Hash(Stream @is, MessageDigest md)
    {
        try
        {
            var buf = new byte[4096];
            int readBytes;
            while ((readBytes = @is.Read(buf, 0, buf.Length)) > 0) md.Update(buf, 0, readBytes);
        }
        finally
        {
            @is.Dispose();
        }
    }

    /// <summary>Create a new SHA-256 MessageDigest.</summary>
    public static MessageDigest GetMessageDigest() => HashType.SHA256.Get();

    [Obsolete]
    public static void ReturnMessageDigest(MessageDigest md256) { }

    public static byte[] Digest(byte[] data) => System.Security.Cryptography.SHA256.HashData(data);

    public static int GetDigestLength() => HashType.SHA256.hashLength;
}

/// <summary>HMAC helpers. Converted from freenet.crypt.HMAC (a Java enum with one value).</summary>
public sealed class HMAC
{
    public static readonly HMAC SHA2_256 = new("HmacSHA256", 32);

    internal readonly string algo;
    public readonly int digestSize;

    public static HMAC[] Values() => [SHA2_256];

    private HMAC(string name, int size)
    {
        algo = name;
        digestSize = size;
    }

    public static byte[] Mac(HMAC hash, byte[] key, byte[] data)
    {
        if (key.Length != hash.digestSize)
            throw new ArgumentException("Wrong keysize! We're not doing key stretching " + key.Length + " expected " + hash.digestSize);
        return HMACSHA256.HashData(key, data);
    }

    public static bool Verify(HMAC hash, byte[] key, byte[] data, byte[] mac) => MessageDigest.IsEqual(mac, Mac(hash, key, data));

    public static byte[] MacWithSHA256(byte[] K, byte[] text) => Mac(SHA2_256, K, text);

    public static bool VerifyWithSHA256(byte[] K, byte[] text, byte[] mac) => Verify(SHA2_256, K, text, mac);
}

/// <summary>Converted from freenet.crypt.EntropySource: tracks the last value/deltas of an entropy source.</summary>
public class EntropySource
{
    public long lastVal;
    public int lastDelta, lastDelta2;
}

/// <summary>Interface for a pseudo-random number generator which also accepts entropy. Converted from freenet.crypt.RandomSource.</summary>
public abstract class RandomSource : JavaRandom
{
    protected RandomSource() { }

    /// <summary>Returns a 32 bit random floating point number. With this method, all possible float values are approximately as likely to occur.</summary>
    public float NextFullFloat() => BitConverter.Int32BitsToSingle(NextInt());

    /// <summary>Returns a 64 bit random double. With this method, all possible double values are approximately as likely to occur.</summary>
    public double NextFullDouble() => BitConverter.Int64BitsToDouble(NextLong());

    /// <summary>Accepts entropy data from a source.</summary>
    public abstract int AcceptEntropy(EntropySource source, long data, int entropyGuess);

    /// <summary>Accepts entropy in the form of timing data from a source.</summary>
    public abstract int AcceptTimerEntropy(EntropySource timer);

    /// <summary>Accepts entropy in the form of timing data from a source, with a bias.</summary>
    public abstract int AcceptTimerEntropy(EntropySource fnpTimingSource, double bias);

    /// <summary>Accepts larger amounts of entropy data from a source.</summary>
    public abstract int AcceptEntropyBytes(EntropySource myPacketDataSource, byte[] buf, int offset, int length, double bias);

    /// <summary>If entropy estimation is supported, this method will block until the specified number of bits of entropy are available.</summary>
    public virtual void WaitForEntropy(int bits) { }

    /// <summary>If the RandomSource has any resources it wants to close, it can do so when this method is called.</summary>
    public abstract void Close();

    protected override int Next(int bits)
    {
        lock (this) return base.Next(bits);
    }
}

/// <summary>A RandomSource backed by java.util.Random's LCG; for tests only. Converted from freenet.crypt.DummyRandomSource.</summary>
public class DummyRandomSource : RandomSource
{
    public DummyRandomSource() { }

    public DummyRandomSource(long seed)
    {
        SetSeed(seed);
    }

    public override int AcceptEntropy(EntropySource source, long data, int entropyGuess) => 0;
    public override int AcceptTimerEntropy(EntropySource timer) => 0;
    public override int AcceptTimerEntropy(EntropySource fnpTimingSource, double bias) => 0;
    public override int AcceptEntropyBytes(EntropySource myPacketDataSource, byte[] buf, int offset, int length, double bias) => 0;
    public override void Close() { }
}

/// <summary>Converted from freenet.crypt.PersistentRandomSource.</summary>
public interface IPersistentRandomSource
{
    void Write_seed(bool force);
}

/// <summary>Convenience wrapper around a MessageDigest of a given HashType. Converted from freenet.crypt.Hash.</summary>
public sealed class Hash
{
    private readonly HashType type;
    private MessageDigest digest;

    /// <summary>Creates an instance of Hash using the specified hashing algorithm.</summary>
    public Hash(HashType type)
    {
        this.type = type;
        digest = type.Get();
    }

    /// <summary>Generates the hash of all the bytes added so far, and resets.</summary>
    public byte[] GenHash()
    {
        byte[] result = digest.Digest();
        if (type == HashType.ED2K) digest.Reset();
        else if (type == HashType.TTH) digest = type.Get();
        return result;
    }

    /// <summary>Generates the hash of only the given input (anything added earlier is discarded).</summary>
    public byte[] GenHash(params byte[][] input)
    {
        digest.Reset();
        AddBytes(input);
        return GenHash();
    }

    public HashResult GenHashResult() => new(type, GenHash());

    public HashResult GenHashResult(params byte[][] input)
    {
        digest.Reset();
        AddBytes(input);
        return GenHashResult();
    }

    public string GenHexHash() => HexUtil.BytesToHex(GenHash());

    public void AddByte(byte input) => digest.Update(input);

    public void AddBytes(params byte[][] input)
    {
        foreach (byte[] b in input) digest.Update(b);
    }

    /// <summary>Adds the remaining bytes of the buffer (advancing its position).</summary>
    public void AddBytes(ByteBuffer input)
    {
        int n = input.Remaining();
        var tmp = new byte[n];
        input.Get(tmp);
        digest.Update(tmp, 0, n);
    }

    public void AddBytes(byte[] input, int offset, int len) => digest.Update(input, offset, len);

    /// <summary>Generates the hash of the data and compares it (in constant time) to hash.</summary>
    public bool Verify(byte[] hash, params byte[][] data) => MessageDigest.IsEqual(hash, GenHash(data));

    public static bool Verify(HashResult hash1, HashResult hash2) => hash1.Equals(hash2);

    public static bool Verify(HashResult hash, params byte[][] input)
    {
        HashType type = hash.type;
        var h = new Hash(type);
        return Verify(hash, new HashResult(type, h.GenHash(input)));
    }
}

/// <summary>A hash value with its type; serialized in Metadata as a bitmask followed by the hashes. Converted from freenet.crypt.HashResult.</summary>
public class HashResult : IComparable<HashResult>, IEquatable<HashResult>
{
    /// <summary>The type of hash.</summary>
    public readonly HashType type;

    /// <summary>The result of the hash. Immutable.</summary>
    private readonly byte[] result;

    public HashResult(HashType hashType, byte[] bs) : this(hashType, bs, false) { }

    protected internal HashResult(HashType hashType, byte[] bs, bool testing)
    {
        type = hashType;
        result = bs;
        if (!testing) System.Diagnostics.Debug.Assert(bs.Length == type.hashLength);
    }

    protected HashResult() { }

    /// <summary>Read a set of hashes: a 4-byte bitmask, then each present hash in HashType order. Returns null if the bitmask is 0.</summary>
    public static HashResult[] ReadHashes(IDataInput dis)
    {
        int bitmask = dis.ReadInt();
        if (bitmask == 0) return null;
        var values = HashType.Values();
        int count = values.Count(h => (bitmask & h.bitmask) == h.bitmask);
        var results = new HashResult[count];
        int x = 0;
        foreach (var h in values)
            if ((bitmask & h.bitmask) == h.bitmask) results[x++] = ReadFrom(h, dis);
        return results;
    }

    private static HashResult ReadFrom(HashType h, IDataInput dis)
    {
        var buf = new byte[h.hashLength];
        dis.ReadFully(buf);
        return new HashResult(h, buf);
    }

    /// <summary>Write the hashes (sorted by type) with their bitmask.</summary>
    /// <exception cref="ArgumentException">If there are multiple hashes of the same type.</exception>
    public static void Write(HashResult[] hashes, IDataOutput dos)
    {
        hashes ??= [];
        int bitmask = 0;
        foreach (var hash in hashes) bitmask |= hash.type.bitmask;
        dos.WriteInt(bitmask);
        Array.Sort(hashes);
        HashType prev = null;
        foreach (var h in hashes)
        {
            if (prev == h.type || (prev != null && prev.bitmask == h.type.bitmask)) throw new ArgumentException("Multiple hashes of the same type!");
            prev = h.type;
        }
        foreach (var h in hashes) h.WriteTo(dos);
    }

    public void WriteTo(IDataOutput dos) => dos.Write(result);

    public void WriteTo(Stream dos) => dos.Write(result, 0, result.Length);

    public int CompareTo(HashResult h)
    {
        if (type.bitmask == h.type.bitmask) return 0;
        return type.bitmask > h.type.bitmask ? 1 : -1;
    }

    public static long MakeBitmask(HashResult[] hashes)
    {
        long l = 0;
        foreach (var hash in hashes) l |= (long)hash.type.bitmask;
        return l;
    }

    public static bool StrictEquals(HashResult[] results, HashResult[] hashes)
    {
        if (results.Length != hashes.Length)
        {
            Logger.Error(typeof(HashResult), "Hashes not equal: " + results.Length + " hashes vs " + hashes.Length + " hashes");
            return false;
        }
        for (int i = 0; i < results.Length; i++)
        {
            if (results[i].type != hashes[i].type)
            {
                Logger.Error(typeof(HashResult), "Hashes not the same type: " + results[i].type.Name() + " vs " + hashes[i].type.Name());
                return false;
            }
            if (!results[i].result.AsSpan().SequenceEqual(hashes[i].result))
            {
                Logger.Error(typeof(HashResult), "Hash " + results[i].type.Name() + " not equal");
                return false;
            }
        }
        return true;
    }

    public static bool Contains(HashResult[] hashes, HashType type) => hashes.Any(res => res.type == type);

    public static byte[] Get(HashResult[] hashes, HashType type) => hashes.FirstOrDefault(res => res.type == type)?.result;

    public static HashResult[] Copy(HashResult[] hashes) => hashes?.Select(h => h.Clone()).ToArray();

    public HashResult Clone() => (HashResult)MemberwiseClone();

    public string HashAsHex() => HexUtil.BytesToHex(result);

    public bool Equals(HashResult other) => other != null && type == other.type && MessageDigest.IsEqual(result, other.result);

    public override bool Equals(object otherObject) => otherObject is HashResult h && Equals(h);

    // Java combined the array's identity hash; content-based hashing keeps Equals/GetHashCode consistent.
    public override int GetHashCode() => HashCode.Combine(type.bitmask, Fields.HashCode(result));
}
