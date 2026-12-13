using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Store;
using Freenet.Support;
using MessageDigest = Freenet.Compat.MessageDigest;

namespace Freenet.Crypt;

/// <summary>Converted from freenet.crypt.CryptoElement.</summary>
public interface ICryptoElement
{
    string ToLongString();
}

/// <summary>Converted from freenet.crypt.CryptFormatException.</summary>
public class CryptFormatException : Exception
{
    public CryptFormatException(string message) : base(message) { }
    public CryptFormatException(IOException e) : base(e.Message, e) { }
    public CryptFormatException(string message, Exception cause) : base(message, cause) { }
}

/// <summary>Base class for keys; fingerprints are SHA-1 over the MPIs of the key's numbers. Converted from freenet.crypt.CryptoKey.</summary>
public abstract class CryptoKey : ICryptoElement
{
    internal CryptoKey() { }

    /// <summary>Reads a key written as a modified-UTF-8 Java class name followed by the key; dispatches to that type's static Read(Stream).</summary>
    public static CryptoKey Read(Stream i)
    {
        var dis = new DataInputStream(i, leaveOpen: true);
        string type = dis.ReadUTF();
        try
        {
            Type keyClass = Loader.Load(type);
            var m = keyClass.GetMethod("Read", [typeof(Stream)]) ?? throw new MissingMethodException(type, "Read");
            return (CryptoKey)m.Invoke(null, [dis]);
        }
        catch (System.Reflection.TargetInvocationException e) when (e.InnerException is CryptFormatException or IOException)
        {
            throw e.InnerException;
        }
        catch (Exception e) when (e is not CryptFormatException and not IOException)
        {
            Logger.Error(typeof(CryptoKey), "Unknown exception while reading CryptoKey", e);
            return null;
        }
    }

    public abstract string KeyType();

    public abstract byte[] Fingerprint();

    public abstract byte[] AsBytes();

    public abstract string ToLongString();

    protected byte[] Fingerprint(BigInteger[] quantities)
    {
        MessageDigest shactx = HashType.SHA1.Get();
        foreach (var quantity in quantities)
        {
            byte[] mpi = Util.MPIbytes(quantity);
            shactx.Update(mpi, 0, mpi.Length);
        }
        return shactx.Digest();
    }

    public string VerboseToString() => ToString() + '\t' + FingerprintToString();

    public override string ToString()
    {
        var b = new StringBuilder(KeyType().Length + 1 + 4);
        b.Append(KeyType()).Append('/');
        HexUtil.BytesToHexAppend(Fingerprint(), 16, 4, b);
        return b.ToString();
    }

    public string FingerprintToString()
    {
        string fphex = HexUtil.BytesToHex(Fingerprint());
        var b = new StringBuilder(40 + 10);
        b.Append(fphex, 0, 4).Append(' ').Append(fphex, 4, 4).Append(' ').Append(fphex, 8, 4).Append(' ')
            .Append(fphex, 12, 4).Append(' ').Append(fphex, 16, 4).Append("  ").Append(fphex, 20, 4).Append(' ')
            .Append(fphex, 24, 4).Append(' ').Append(fphex, 28, 4).Append(' ').Append(fphex, 32, 4).Append(' ')
            .Append(fphex, 36, 4);
        return b.ToString();
    }
}

/// <summary>Holds DSA group parameters (p, q, g). Converted from freenet.crypt.DSAGroup.</summary>
public class DSAGroup : CryptoKey
{
    protected const int Q_BIT_LENGTH = 256;

    private readonly BigInteger p, q, g;

    public DSAGroup(BigInteger p, BigInteger q, BigInteger g)
    {
        this.p = p;
        this.q = q;
        this.g = g;
        if (p.Sign != 1 || q.Sign != 1 || g.Sign != 1) throw new ArgumentException();
    }

    private DSAGroup(DSAGroup group)
    {
        p = group.p;
        q = group.q;
        g = group.g; // BigInteger is immutable
    }

    protected DSAGroup() { }

    /// <summary>Reads three MPIs (p, q, g). Returns Global.DSAgroupBigA if it matches.</summary>
    public static CryptoKey Read(Stream i)
    {
        BigInteger p = Util.ReadMPI(i);
        BigInteger q = Util.ReadMPI(i);
        BigInteger g = Util.ReadMPI(i);
        try
        {
            var group = new DSAGroup(p, q, g);
            return group.Equals(Global.DSAgroupBigA) ? Global.DSAgroupBigA : group;
        }
        catch (ArgumentException e)
        {
            throw new CryptFormatException("Invalid group: " + e, e);
        }
    }

    public override string KeyType() => "DSA.g-" + p.BitLength();

    public BigInteger GetP() => p;
    public BigInteger GetQ() => q;
    public BigInteger GetG() => g;

    public override byte[] Fingerprint() => Fingerprint([p, q, g]);

    public override byte[] AsBytes()
    {
        byte[] pb = Util.MPIbytes(p);
        byte[] qb = Util.MPIbytes(q);
        byte[] gb = Util.MPIbytes(g);
        var tb = new byte[pb.Length + qb.Length + gb.Length];
        Array.Copy(pb, 0, tb, 0, pb.Length);
        Array.Copy(qb, 0, tb, pb.Length, qb.Length);
        Array.Copy(gb, 0, tb, pb.Length + qb.Length, gb.Length);
        return tb;
    }

    public override bool Equals(object o) =>
        ReferenceEquals(this, o) || (o is DSAGroup d && p.Equals(d.p) && q.Equals(d.q) && g.Equals(d.g));

    public bool Equals(DSAGroup o) => ReferenceEquals(this, o) || (o != null && p.Equals(o.p) && q.Equals(o.q) && g.Equals(o.g));

    public override int GetHashCode() => p.GetHashCode() ^ q.GetHashCode() ^ g.GetHashCode();

    public SimpleFieldSet AsFieldSet()
    {
        var fs = new SimpleFieldSet(true);
        fs.PutSingle("p", Base64.Encode(p.ToJavaByteArray()));
        fs.PutSingle("q", Base64.Encode(q.ToJavaByteArray()));
        fs.PutSingle("g", Base64.Encode(g.ToJavaByteArray()));
        return fs;
    }

    public static DSAGroup Create(SimpleFieldSet fs)
    {
        string myP = fs.Get("p");
        string myQ = fs.Get("q");
        string myG = fs.Get("g");
        if (myP == null || myQ == null || myG == null) throw new FSParseException("The given SFS doesn't contain required fields!");
        var dg = new DSAGroup(Java.PositiveBigInteger(Base64.Decode(myP)), Java.PositiveBigInteger(Base64.Decode(myQ)), Java.PositiveBigInteger(Base64.Decode(myG)));
        return dg.Equals(Global.DSAgroupBigA) ? Global.DSAgroupBigA : dg;
    }

    public override string ToString() => ReferenceEquals(this, Global.DSAgroupBigA) ? "Global.DSAgroupBigA" : base.ToString();

    public override string ToLongString()
    {
        if (ReferenceEquals(this, Global.DSAgroupBigA)) return "Global.DSAgroupBigA";
        return "p=" + HexUtil.BiToHex(p) + ", q=" + HexUtil.BiToHex(q) + ", g=" + HexUtil.BiToHex(g);
    }

    public DSAGroup CloneKey() => ReferenceEquals(this, Global.DSAgroupBigA) ? this : new DSAGroup(this);
}

/// <summary>Freenet's global DSA group (2048-bit p, 256-bit q) and helpers. Converted from freenet.crypt.Global.</summary>
public static class Global
{
    public const int GROUP_INDEX_BIG_A = 1;

    /// <summary>2048-bit DSA group (FIPS 186-3, generated by the Freenet developers).</summary>
    public static readonly DSAGroup DSAgroupBigA = new(
        Java.ParseHexBigInteger("008608ac4f55361337f2a3e38ab1864ff3c98d66411d8d2afc9c526320c541f65078e86bc78494a5d73e4a9a67583f941f2993ed6c97dbc795dd88f0915c9cfbffc7e5373cde13e3c7ca9073b9106eb31bf82272ed0057f984a870a19f8a83bfa707d16440c382e62d3890473ea79e9d50c4ac6b1f1d30b10c32a02f685833c6278fc29eb3439c5333885614a115219b3808c92a37a0f365cd5e61b5861761dad9eff0ce23250f558848f8db932b87a3bd8d7a2f7cf99c75822bdc2fb7c1a1d78d0bcf81488ae0de5269ff853ab8b8f1f2bf3e6c0564573f612808f68dbfef49d5c9b4a705794cf7a424cd4eb1e0260552e67bfc1fa37b4a1f78b757ef185e86e9"),
        Java.ParseHexBigInteger("00b143368abcd51f58d6440d5417399339a4d15bef096a2c5d8e6df44f52d6d379"),
        Java.ParseHexBigInteger("51a45ab670c1c9fd10bd395a6805d33339f5675e4b0d35defc9fa03aa5c2bf4ce9cfcdc256781291bfff6d546e67d47ae4e160f804ca72ec3c5492709f5f80f69e6346dd8d3e3d8433b6eeef63bce7f98574185c6aff161c9b536d76f873137365a4246cf414bfe8049ee11e31373cd0a6558e2950ef095320ce86218f992551cc292224114f3b60146d22dd51f8125c9da0c028126ffa85efd4f4bfea2c104453329cc1268a97e9a835c14e4a9a43c6a1886580e35ad8f1de230e1af32208ef9337f1924702a4514e95dc16f30f0c11e714a112ee84a9d8d6c9bc9e74e336560bb5cd4e91eabf6dad26bf0ca04807f8c31a2fc18ea7d45baab7cc997b53c356"));

    internal static readonly BigInteger SIGNATURE_MASK = BigInteger.Pow(Util.TWO, 255) - BigInteger.One;

    /// <summary>Truncate a hash to 255 bits (so it is less than q). Returns BigInteger.toByteArray() of the result.</summary>
    public static byte[] TruncateHash(byte[] message)
    {
        BigInteger m = Java.PositiveBigInteger(message) & SIGNATURE_MASK;
        return m.ToJavaByteArray();
    }

    /// <summary>Equivalent of BouncyCastle's DSAParameters for the global group.</summary>
    public static DSAParameters GetDSAgroupBigAParameters() => new(DSAgroupBigA.GetP(), DSAgroupBigA.GetQ(), DSAgroupBigA.GetG());
}

/// <summary>A DSA private key x. Converted from freenet.crypt.DSAPrivateKey.</summary>
public class DSAPrivateKey : CryptoKey
{
    private readonly BigInteger x;

    public DSAPrivateKey(BigInteger x, DSAGroup g)
    {
        this.x = x;
        if (x.Sign != 1 || x.CompareTo(g.GetQ()) > -1 || x.CompareTo(BigInteger.Zero) < 1) throw new ArgumentException();
    }

    /// <summary>Generate a random private key, 0 &lt; x &lt; q, from 256 random bits (Java's new BigInteger(256, r)).</summary>
    public DSAPrivateKey(DSAGroup g, JavaRandom r)
    {
        BigInteger tempX;
        do
        {
            tempX = Java.RandomBigInteger(256, r);
        } while (tempX.CompareTo(g.GetQ()) > -1 || tempX.CompareTo(BigInteger.Zero) < 1);
        x = tempX;
    }

    protected DSAPrivateKey() { }

    public override string KeyType() => "DSA.s";

    public BigInteger GetX() => x;

    public static CryptoKey Read(Stream i, DSAGroup g) => new DSAPrivateKey(Util.ReadMPI(i), g);

    public override string ToLongString() => "x=" + HexUtil.BiToHex(x);

    public override byte[] AsBytes() => Util.MPIbytes(x);

    public override byte[] Fingerprint() => Fingerprint([x]);

    public SimpleFieldSet AsFieldSet()
    {
        var fs = new SimpleFieldSet(true);
        fs.PutSingle("x", Base64.Encode(x.ToJavaByteArray()));
        return fs;
    }

    public static DSAPrivateKey Create(SimpleFieldSet fs, DSAGroup group)
    {
        BigInteger y = Java.PositiveBigInteger(Base64.Decode(fs.Get("x")));
        if (y.BitLength() > 512) throw new IllegalBase64Exception("Probably a pubkey");
        return new DSAPrivateKey(y, group);
    }
}

/// <summary>A DSA public key y (with its group). Stored in the pubkey store keyed by SHA-256 of its bytes. Converted from freenet.crypt.DSAPublicKey.</summary>
public class DSAPublicKey : CryptoKey, IStorableBlock, IEquatable<DSAPublicKey>
{
    private readonly BigInteger y;
    public const int PADDED_SIZE = 1024;
    public const int HASH_LENGTH = 32;

    /// <summary>Null means Global.DSAgroupBigA (saves memory, as in Java).</summary>
    private readonly DSAGroup group;

    private volatile byte[] fingerprint;

    public DSAPublicKey(DSAGroup g, BigInteger y)
    {
        if (y.Sign != 1) throw new ArgumentException();
        this.y = y;
        if (ReferenceEquals(g, Global.DSAgroupBigA)) g = null;
        group = g;
        if (y.CompareTo(GetGroup().GetP()) > 0) throw new ArgumentException("y must be < p but y=" + y + " p=" + GetGroup().GetP());
    }

    /// <summary>Use this constructor if you have a Hex:ed version of y already available, will save some conversions and string allocations.</summary>
    public DSAPublicKey(DSAGroup g, string yAsHexString)
    {
        y = Java.ParseHexBigInteger(yAsHexString);
        if (y.Sign != 1) throw new ArgumentException();
        if (ReferenceEquals(g, Global.DSAgroupBigA)) g = null;
        group = g;
    }

    public DSAPublicKey(DSAGroup g, DSAPrivateKey p) : this(g, BigInteger.ModPow(g.GetG(), p.GetX(), g.GetP())) { }

    /// <summary>Read a group then y from the stream.</summary>
    public DSAPublicKey(Stream @is)
    {
        var g = (DSAGroup)DSAGroup.Read(@is);
        if (ReferenceEquals(g, Global.DSAgroupBigA)) g = null;
        group = g;
        y = Util.ReadMPI(@is);
        if (y.CompareTo(GetGroup().GetP()) > 0) throw new ArgumentException("y must be < p but y=" + y + " p=" + GetGroup().GetP());
    }

    public DSAPublicKey(byte[] pubkeyBytes) : this(new MemoryStream(pubkeyBytes)) { }

    private DSAPublicKey(DSAPublicKey key)
    {
        fingerprint = null; // regen when needed
        y = key.y;
        group = key.group?.CloneKey();
    }

    public static DSAPublicKey Create(byte[] pubkeyAsBytes)
    {
        try
        {
            return new DSAPublicKey(new MemoryStream(pubkeyAsBytes));
        }
        catch (IOException e)
        {
            throw new CryptFormatException(e);
        }
    }

    protected DSAPublicKey() { }

    public BigInteger GetY() => y;
    public BigInteger GetP() => GetGroup().GetP();
    public BigInteger GetQ() => GetGroup().GetQ();
    public BigInteger GetG() => GetGroup().GetG();

    public override string KeyType() => "DSA.p";

    public DSAGroup GetGroup() => group ?? Global.DSAgroupBigA;

    public static CryptoKey Read(Stream i) => new DSAPublicKey(i);

    /// <summary>BigInteger.intValue(): the low 32 bits.</summary>
    public int KeyId() => (int)(uint)(y & uint.MaxValue);

    public override string ToLongString() => "y=" + HexUtil.BiToHex(y);

    public override byte[] AsBytes()
    {
        byte[] groupBytes = GetGroup().AsBytes();
        byte[] ybytes = Util.MPIbytes(y);
        var bytes = new byte[groupBytes.Length + ybytes.Length];
        Array.Copy(groupBytes, 0, bytes, 0, groupBytes.Length);
        Array.Copy(ybytes, 0, bytes, groupBytes.Length, ybytes.Length);
        return bytes;
    }

    public byte[] AsBytesHash() => SHA256.Digest(AsBytes());

    public byte[] AsPaddedBytes()
    {
        byte[] asBytes = AsBytes();
        if (asBytes.Length == PADDED_SIZE) return asBytes;
        if (asBytes.Length > PADDED_SIZE) throw new InvalidOperationException("Cannot fit key in " + PADDED_SIZE + " - real size is " + asBytes.Length);
        var padded = new byte[PADDED_SIZE];
        Array.Copy(asBytes, padded, asBytes.Length);
        return padded;
    }

    public override byte[] Fingerprint()
    {
        byte[] fp = fingerprint;
        if (fp == null)
        {
            fp = Fingerprint([y]);
            fingerprint = fp;
        }
        return fp;
    }

    public bool Equals(DSAPublicKey o) => ReferenceEquals(this, o) || (o != null && y.Equals(o.y) && GetGroup().Equals(o.GetGroup()));

    public override int GetHashCode() => y.GetHashCode() ^ GetGroup().GetHashCode();

    public override bool Equals(object o)
    {
        if (ReferenceEquals(this, o)) return true;
        if (o == null || o.GetType() != GetType()) return false;
        return Equals((DSAPublicKey)o);
    }

    public int CompareTo(object other) => other is DSAPublicKey k ? GetY().CompareTo(k.GetY()) : -1;

    public SimpleFieldSet AsFieldSet()
    {
        var fs = new SimpleFieldSet(true);
        fs.PutSingle("y", Base64.Encode(y.ToJavaByteArray()));
        return fs;
    }

    public static DSAPublicKey Create(SimpleFieldSet set, DSAGroup group)
    {
        BigInteger x;
        try
        {
            x = Java.PositiveBigInteger(Base64.Decode(set.Get("y")));
        }
        catch (IllegalBase64Exception e)
        {
            throw new FSParseException(e);
        }
        try
        {
            return new DSAPublicKey(group, x);
        }
        catch (ArgumentException e)
        {
            throw new FSParseException(e);
        }
    }

    public byte[] GetFullKey() => AsBytesHash();

    public byte[] GetRoutingKey() => AsBytesHash();

    public DSAPublicKey CloneKey() => new(this);
}

/// <summary>DSA domain parameters (BouncyCastle's org.bouncycastle.crypto.params.DSAParameters).</summary>
public sealed class DSAParameters
{
    public BigInteger P { get; }
    public BigInteger Q { get; }
    public BigInteger G { get; }

    public DSAParameters(BigInteger p, BigInteger q, BigInteger g)
    {
        P = p;
        Q = q;
        G = g;
    }

    public BigInteger GetP() => P;
    public BigInteger GetQ() => Q;
    public BigInteger GetG() => G;
}

/// <summary>
/// DSA signer, an exact port of BouncyCastle's DSASigner (1.59) as Freenet uses it: the message is
/// a pre-computed hash, truncated to q's bit length. With <see cref="DSASigner(bool)"/>(true) the
/// nonce k is deterministic (RFC 6979 with HMAC-SHA256, BouncyCastle's HMacDSAKCalculator), so
/// signing the same data with the same key yields the same signature as on the Java node.
/// </summary>
public sealed class DSASigner
{
    private readonly bool deterministic;
    private DSAParameters parameters;
    private BigInteger x; // private key when signing
    private BigInteger y; // public key when verifying
    private bool forSigning;

    /// <summary>Random k (Java: new DSASigner()).</summary>
    public DSASigner() : this(false) { }

    /// <summary>Deterministic RFC 6979 k when true (Java: new DSASigner(new HMacDSAKCalculator(new SHA256Digest()))).</summary>
    public DSASigner(bool deterministicHmacSha256K)
    {
        deterministic = deterministicHmacSha256K;
    }

    /// <summary>Initialise for signing with a private key.</summary>
    public void InitSign(BigInteger privateX, DSAParameters p)
    {
        forSigning = true;
        x = privateX;
        parameters = p;
    }

    /// <summary>Initialise for verification with a public key.</summary>
    public void InitVerify(BigInteger publicY, DSAParameters p)
    {
        forSigning = false;
        y = publicY;
        parameters = p;
    }

    /// <summary>Generate a signature for the given message (a hash). Returns {r, s}.</summary>
    public BigInteger[] GenerateSignature(byte[] message)
    {
        if (!forSigning) throw new InvalidOperationException("not initialised for signing");
        BigInteger q = parameters.Q;
        BigInteger m = CalculateE(q, message);
        BigInteger k = deterministic ? new HMacDSAKCalculator(q, x, message).NextK() : RandomK(q);
        // BouncyCastle blinds the exponent with a multiple of q; g has order q, so the result is identical.
        BigInteger r = BigInteger.ModPow(parameters.G, k, parameters.P) % q;
        BigInteger kInv = ModInverse(k, q);
        BigInteger s = Mod(kInv * (m + x * r), q);
        return [r, s];
    }

    /// <summary>Verify a signature (r, s) of the message (a hash).</summary>
    public bool VerifySignature(byte[] message, BigInteger r, BigInteger s)
    {
        if (forSigning) throw new InvalidOperationException("not initialised for verification");
        BigInteger q = parameters.Q;
        BigInteger m = CalculateE(q, message);
        if (r.Sign <= 0 || q.CompareTo(r) <= 0) return false;
        if (s.Sign <= 0 || q.CompareTo(s) <= 0) return false;
        BigInteger w = ModInverse(s, q);
        BigInteger u1 = Mod(m * w, q);
        BigInteger u2 = Mod(r * w, q);
        BigInteger p = parameters.P;
        BigInteger v = Mod(BigInteger.ModPow(parameters.G, u1, p) * BigInteger.ModPow(y, u2, p), p) % q;
        return v.Equals(r);
    }

    private static BigInteger CalculateE(BigInteger n, byte[] message)
    {
        int bits = n.BitLength();
        if (bits >= message.Length * 8) return Java.PositiveBigInteger(message);
        var trunc = new byte[bits / 8];
        Array.Copy(message, 0, trunc, 0, trunc.Length);
        return Java.PositiveBigInteger(trunc);
    }

    private static BigInteger RandomK(BigInteger q)
    {
        int qBitLength = q.BitLength();
        BigInteger k;
        do
        {
            var bytes = RandomNumberGenerator.GetBytes((qBitLength + 7) / 8);
            int excess = bytes.Length * 8 - qBitLength;
            if (excess > 0) bytes[0] &= (byte)((1 << (8 - excess)) - 1);
            k = Java.PositiveBigInteger(bytes);
        } while (k.Sign <= 0 || k >= q);
        return k;
    }

    internal static BigInteger Mod(BigInteger a, BigInteger m)
    {
        BigInteger r = a % m;
        return r.Sign < 0 ? r + m : r;
    }

    internal static BigInteger ModInverse(BigInteger a, BigInteger m)
    {
        // Extended Euclid
        BigInteger t = 0, newT = 1, r = m, newR = Mod(a, m);
        while (!newR.IsZero)
        {
            BigInteger quotient = BigInteger.Divide(r, newR);
            (t, newT) = (newT, t - quotient * newT);
            (r, newR) = (newR, r - quotient * newR);
        }
        if (r > 1) throw new ArithmeticException("BigInteger not invertible.");
        return t.Sign < 0 ? t + m : t;
    }
}

/// <summary>RFC 6979 deterministic k generation with HMAC-SHA256 (BouncyCastle HMacDSAKCalculator).</summary>
internal sealed class HMacDSAKCalculator
{
    private readonly BigInteger n;
    private readonly byte[] K = new byte[32];
    private readonly byte[] V = new byte[32];

    internal HMacDSAKCalculator(BigInteger n, BigInteger d, byte[] message)
    {
        this.n = n;
        Array.Fill(V, (byte)0x01);
        Array.Fill(K, (byte)0x00);

        int size = (n.BitLength() + 7) / 8;
        var x = new byte[size];
        byte[] dVal = AsUnsignedByteArray(d);
        Array.Copy(dVal, 0, x, x.Length - dVal.Length, dVal.Length);

        var m = new byte[size];
        BigInteger mInt = BitsToInt(message);
        if (mInt.CompareTo(n) >= 0) mInt -= n;
        byte[] mVal = AsUnsignedByteArray(mInt);
        Array.Copy(mVal, 0, m, m.Length - mVal.Length, mVal.Length);

        Mac(K, [V, [0x00], x, m]).CopyTo(K, 0);
        Mac(K, [V]).CopyTo(V, 0);
        Mac(K, [V, [0x01], x, m]).CopyTo(K, 0);
        Mac(K, [V]).CopyTo(V, 0);
    }

    internal BigInteger NextK()
    {
        var t = new byte[(n.BitLength() + 7) / 8];
        while (true)
        {
            int tOff = 0;
            while (tOff < t.Length)
            {
                Mac(K, [V]).CopyTo(V, 0);
                int len = System.Math.Min(t.Length - tOff, V.Length);
                Array.Copy(V, 0, t, tOff, len);
                tOff += len;
            }
            BigInteger k = BitsToInt(t);
            if (k.Sign > 0 && k.CompareTo(n) < 0) return k;
            Mac(K, [V, [0x00]]).CopyTo(K, 0);
            Mac(K, [V]).CopyTo(V, 0);
        }
    }

    private static byte[] Mac(byte[] key, byte[][] parts)
    {
        using var h = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
        foreach (var p in parts) h.AppendData(p);
        return h.GetHashAndReset();
    }

    private BigInteger BitsToInt(byte[] t)
    {
        BigInteger v = Java.PositiveBigInteger(t);
        if (t.Length * 8 > n.BitLength()) v >>= t.Length * 8 - n.BitLength();
        return v;
    }

    private static byte[] AsUnsignedByteArray(BigInteger value)
    {
        byte[] bytes = value.ToJavaByteArray();
        if (bytes[0] == 0 && bytes.Length > 1) return bytes[1..];
        return bytes;
    }
}
