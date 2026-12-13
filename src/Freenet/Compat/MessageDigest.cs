using System.Security.Cryptography;

namespace Freenet.Compat;

/// <summary>
/// Equivalent of java.security.MessageDigest. Subclasses implement the Engine* methods, exactly
/// like Java's SPI, so Freenet's own digests (ED2K, TigerTree, ...) plug in the same way.
/// </summary>
public abstract class MessageDigest
{
    private readonly string algorithm;

    protected MessageDigest(string algorithm)
    {
        this.algorithm = algorithm;
    }

    public string GetAlgorithm() => algorithm;

    protected abstract void EngineUpdate(byte input);
    protected abstract void EngineUpdate(byte[] input, int offset, int len);
    protected abstract byte[] EngineDigest();
    protected abstract void EngineReset();
    protected virtual int EngineGetDigestLength() => 0;

    public void Update(byte input) => EngineUpdate(input);

    public void Update(byte[] input) => EngineUpdate(input, 0, input.Length);

    public void Update(byte[] input, int offset, int len)
    {
        if (input == null) throw new ArgumentException("No input buffer given");
        // Same exceptions as the JDK: a negative offset fails on array access, other bad ranges are rejected up front.
        if (offset < 0) throw new IndexOutOfRangeException("Index " + offset + " out of bounds for length " + input.Length);
        if (len < 0 || offset > input.Length - len) throw new ArgumentException("Bad offset or len");
        EngineUpdate(input, offset, len);
    }

    public void Update(ReadOnlySpan<byte> input) => EngineUpdate(input.ToArray(), 0, input.Length);

    /// <summary>Completes the hash computation and resets the digest.</summary>
    public byte[] Digest()
    {
        byte[] result = EngineDigest();
        return result;
    }

    /// <summary>Update with the input, then complete the hash.</summary>
    public byte[] Digest(byte[] input)
    {
        Update(input);
        return Digest();
    }

    /// <summary>Completes the hash computation into buf; returns the number of bytes written.</summary>
    /// <exception cref="CryptographicException">If len is smaller than the digest length (Java: DigestException).</exception>
    public int Digest(byte[] buf, int offset, int len)
    {
        byte[] d = EngineDigest();
        if (len < d.Length) throw new CryptographicException("partial digests not returned");
        if (buf.Length - offset < d.Length) throw new CryptographicException("insufficient space in the output buffer to store the digest");
        Array.Copy(d, 0, buf, offset, d.Length);
        return d.Length;
    }

    public void Reset() => EngineReset();

    public int GetDigestLength()
    {
        int l = EngineGetDigestLength();
        if (l != 0) return l;
        // Same fallback as Java: clone-free here, so report the known length or 0.
        return 0;
    }

    /// <summary>Constant-time comparison (MessageDigest.isEqual).</summary>
    public static bool IsEqual(byte[] digesta, byte[] digestb)
    {
        if (digesta == digestb) return true;
        if (digesta == null || digestb == null) return false;
        if (digesta.Length != digestb.Length) return false;
        return CryptographicOperations.FixedTimeEquals(digesta, digestb);
    }

    /// <summary>
    /// MessageDigest.getInstance for the platform algorithms: "SHA1"/"SHA-1", "MD5", "SHA-256",
    /// "SHA-384", "SHA-512".
    /// </summary>
    /// <exception cref="ArgumentException">For an unknown algorithm (Java: NoSuchAlgorithmException).</exception>
    public static MessageDigest GetInstance(string algorithm)
    {
        var (name, len) = algorithm.ToUpperInvariant() switch
        {
            "SHA1" or "SHA-1" or "SHA" => (HashAlgorithmName.SHA1, 20),
            "MD5" => (HashAlgorithmName.MD5, 16),
            "SHA-256" or "SHA256" => (HashAlgorithmName.SHA256, 32),
            "SHA-384" or "SHA384" => (HashAlgorithmName.SHA384, 48),
            "SHA-512" or "SHA512" => (HashAlgorithmName.SHA512, 64),
            _ => throw new ArgumentException(algorithm + " MessageDigest not available"),
        };
        return new PlatformDigest(algorithm, name, len);
    }

    private sealed class PlatformDigest : MessageDigest
    {
        private readonly IncrementalHash hash;
        private readonly int length;

        internal PlatformDigest(string algorithm, HashAlgorithmName name, int length) : base(algorithm)
        {
            hash = IncrementalHash.CreateHash(name);
            this.length = length;
        }

        protected override void EngineUpdate(byte input) => hash.AppendData(new[] { input });
        protected override void EngineUpdate(byte[] input, int offset, int len) => hash.AppendData(input, offset, len);
        protected override byte[] EngineDigest() => hash.GetHashAndReset();
        protected override void EngineReset() => hash.GetHashAndReset();
        protected override int EngineGetDigestLength() => length;
    }
}
