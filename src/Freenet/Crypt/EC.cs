using System.Security.Cryptography;
using System.Text;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Support;

namespace Freenet.Crypt;

/// <summary>
/// An EC public key, held in its X.509 SubjectPublicKeyInfo encoding (what Java's
/// ECPublicKey.getEncoded() returns: named curve, uncompressed point). This is the form
/// exchanged on the wire and stored in node references.
/// </summary>
public sealed class ECPublicKey : IEquatable<ECPublicKey>
{
    private readonly byte[] encoded;

    internal ECPublicKey(byte[] encoded)
    {
        this.encoded = encoded;
    }

    /// <summary>The X.509 SubjectPublicKeyInfo encoding.</summary>
    public byte[] GetEncoded() => (byte[])encoded.Clone();

    public string GetAlgorithm() => "EC";

    public string GetFormat() => "X.509";

    internal ECDsa ToECDsa()
    {
        var k = ECDsa.Create();
        k.ImportSubjectPublicKeyInfo(encoded, out _);
        return k;
    }

    internal ECDiffieHellman ToECDiffieHellman()
    {
        var k = ECDiffieHellman.Create();
        k.ImportSubjectPublicKeyInfo(encoded, out _);
        return k;
    }

    public bool Equals(ECPublicKey other) => other != null && encoded.AsSpan().SequenceEqual(other.encoded);

    public override bool Equals(object obj) => obj is ECPublicKey k && Equals(k);

    public override int GetHashCode() => Fields.HashCode(encoded);
}

/// <summary>
/// ECDSA signatures on NIST curves, DER-encoded as in Java ("SHA256withECDSA" etc).
/// Converted from freenet.crypt.ECDSA.
/// <para>
/// Java signed with BouncyCastle's deterministic "ECDDSA" (RFC 6979) to protect against a weak
/// RNG; here the platform ECDSA with the OS CSPRNG is used. Both produce standard signatures
/// that each side verifies, so this does not affect interoperability.
/// </para>
/// </summary>
public class ECDSA
{
    /// <summary>The supported curves (a Java enum).</summary>
    public sealed class Curves
    {
        // rfc5903 or rfc6460: it's the same curve.
        public static readonly Curves P256 = new(0, nameof(P256), "secp256r1", ECCurve.NamedCurves.nistP256, HashAlgorithmName.SHA256, "SHA256withECDSA", 91, 72);
        public static readonly Curves P384 = new(1, nameof(P384), "secp384r1", ECCurve.NamedCurves.nistP384, HashAlgorithmName.SHA384, "SHA384withECDSA", 120, 104);
        public static readonly Curves P521 = new(2, nameof(P521), "secp521r1", ECCurve.NamedCurves.nistP521, HashAlgorithmName.SHA512, "SHA512withECDSA", 158, 139);

        private static readonly Curves[] all = [P256, P384, P521];

        /// <summary>The curve name as Java's ECGenParameterSpec has it.</summary>
        public readonly string spec;
        internal readonly ECCurve curve;
        internal readonly HashAlgorithmName hash;
        public readonly string defaultHashAlgorithm;
        /// <summary>Expected size of a DER encoded pubkey in bytes.</summary>
        public readonly int modulusSize;
        /// <summary>Maximum (padded) size of a DER-encoded signature (network-format).</summary>
        public readonly int maxSigSize;
        private readonly int ordinal;
        private readonly string name;

        private Curves(int ordinal, string name, string spec, ECCurve curve, HashAlgorithmName hash, string defaultHashAlgorithm, int modulusSize, int maxSigSize)
        {
            this.ordinal = ordinal;
            this.name = name;
            this.spec = spec;
            this.curve = curve;
            this.hash = hash;
            this.defaultHashAlgorithm = defaultHashAlgorithm;
            this.modulusSize = modulusSize;
            this.maxSigSize = maxSigSize;
            Logger.Normal(this, spec + ": using System.Security.Cryptography for KeyPairGenerator(EC), KeyFactory(EC) and Signature(" + defaultHashAlgorithm + ")");
        }

        public static Curves[] Values() => (Curves[])all.Clone();

        public static Curves ValueOf(string name) => all.FirstOrDefault(c => c.name == name) ?? throw new ArgumentException("No enum constant ECDSA.Curves." + name);

        public string Name() => name;

        public int Ordinal() => ordinal;

        internal ECDsa GenerateKeyPair() => ECDsa.Create(curve);

        public SimpleFieldSet GetSFS(ECPublicKey pub)
        {
            var ecdsaSFS = new SimpleFieldSet(true);
            var curveSFS = new SimpleFieldSet(true);
            curveSFS.PutSingle("pub", Base64.Encode(pub.GetEncoded()));
            ecdsaSFS.Put(name, curveSFS);
            return ecdsaSFS;
        }

        public override string ToString() => spec;
    }

    public readonly Curves curve;
    private readonly ECDsa key;
    private readonly ECPublicKey publicKey;

    /// <summary>Initialize the ECDSA object: from scratch.</summary>
    public ECDSA(Curves curve)
    {
        this.curve = curve;
        key = curve.GenerateKeyPair();
        publicKey = new ECPublicKey(key.ExportSubjectPublicKeyInfo());
    }

    /// <summary>Initialize the ECDSA object: from an SFS generated by asFieldSet() ("pub" X.509, "pri" PKCS#8).</summary>
    public ECDSA(SimpleFieldSet sfs, Curves curve)
    {
        try
        {
            byte[] pub = Base64.Decode(sfs.Get("pub"));
            if (pub.Length > curve.modulusSize) throw new InvalidKeyException("Public key too long");
            ECPublicKey pubK = GetPublicKey(pub, curve) ?? throw new InvalidKeyException("Bad public key");
            byte[] pri = Base64.Decode(sfs.Get("pri"));
            key = ECDsa.Create();
            key.ImportPkcs8PrivateKey(pri, out _);
            publicKey = pubK;
        }
        catch (Exception e) when (e is not FSParseException)
        {
            throw new FSParseException(e);
        }
        this.curve = curve;
    }

    /// <summary>Sign data and return a DER-encoded signature (at most curve.maxSigSize bytes).</summary>
    public byte[] Sign(params byte[][] data)
    {
        byte[] message = Concat(data);
        while (true)
        {
            byte[] result = key.SignData(message, curve.hash, DSASignatureFormat.Rfc3279DerSequence);
            if (result.Length <= curve.maxSigSize) return result;
            Logger.Error(this, "DER encoded signature used " + result.Length + " bytes, more than expected " + curve.maxSigSize + " - re-signing...");
        }
    }

    /// <summary>Sign data and return a fixed-length DER-encoded signature, zero-padded to curve.maxSigSize.</summary>
    public byte[] SignToNetworkFormat(params byte[][] data)
    {
        byte[] plainsig = Sign(data);
        int targetLength = curve.maxSigSize;
        if (plainsig.Length != targetLength)
        {
            if (plainsig.Length > targetLength) throw new InvalidOperationException("Too long!");
            var newData = new byte[targetLength];
            Array.Copy(plainsig, 0, newData, 0, plainsig.Length);
            plainsig = newData;
        }
        return plainsig;
    }

    public bool Verify(byte[] signature, params byte[][] data) => Verify(curve, GetPublicKey(), signature, data);

    public bool Verify(byte[] signature, int sigoffset, int siglen, params byte[][] data) =>
        Verify(curve, GetPublicKey(), signature, sigoffset, siglen, data);

    public static bool Verify(Curves curve, ECPublicKey key, byte[] signature, params byte[][] data) =>
        Verify(curve, key, signature, 0, signature.Length, data);

    /// <summary>Length of the DER sequence at the start of the (possibly zero-padded) signature.</summary>
    /// <exception cref="CryptographicException">If the signature header is malformed (Java: SignatureException).</exception>
    private static int ActualSignatureLength(byte[] signature, int sigOff, int sigLen)
    {
        if (sigLen < 2 || signature[sigOff] != 0x30) throw new CryptographicException("Not a sequence");
        int length = signature[1 + sigOff];
        if (length == 0x80) throw new CryptographicException("Indefinite length");
        if (length <= 127) return length + 2;
        int size = length & 0x7F;
        if (size > 4) throw new CryptographicException("Header too big");
        if (sigLen < size + 2) throw new CryptographicException("Header out of bounds");
        length = 0;
        for (int i = 0; i < size; i++)
        {
            length <<= 8;
            length += signature[i + sigOff + 2];
        }
        if (length < 0) throw new CryptographicException("Negative sequence length");
        if (length > sigLen - 2 - size) throw new CryptographicException("Sequence out of bounds");
        return length + 2 + size;
    }

    public static bool Verify(Curves curve, ECPublicKey key, byte[] signature, int sigoffset, int siglen, params byte[][] data)
    {
        if (key == null || curve == null || signature == null || data == null) return false;
        try
        {
            using ECDsa k = key.ToECDsa();
            siglen = ActualSignatureLength(signature, sigoffset, siglen);
            return k.VerifyData(Concat(data), signature.AsSpan(sigoffset, siglen), curve.hash, DSASignatureFormat.Rfc3279DerSequence);
        }
        catch (CryptographicException e)
        {
            Logger.Error(typeof(ECDSA), "SignatureException : " + e.Message, e);
            return false;
        }
    }

    public ECPublicKey GetPublicKey() => publicKey;

    /// <summary>Create a public key from its X.509 encoding, or null if it is invalid.</summary>
    public static ECPublicKey GetPublicKey(byte[] data, Curves curve)
    {
        try
        {
            using var k = ECDsa.Create();
            k.ImportSubjectPublicKeyInfo(data, out _);
            return new ECPublicKey(k.ExportSubjectPublicKeyInfo());
        }
        catch (CryptographicException e)
        {
            Logger.Error(typeof(ECDSA), "InvalidKeySpecException : " + e.Message, e);
            return null;
        }
    }

    /// <summary>Returns an SFS containing: "pub" (the public key, X.509, Base64) and optionally "pri" (PKCS#8, Base64), under the curve's name.</summary>
    public SimpleFieldSet AsFieldSet(bool includePrivate)
    {
        var fs = new SimpleFieldSet(true);
        var fsCurve = new SimpleFieldSet(true);
        fsCurve.PutSingle("pub", Base64.Encode(publicKey.GetEncoded()));
        if (includePrivate) fsCurve.PutSingle("pri", Base64.Encode(key.ExportPkcs8PrivateKey()));
        fs.Put(curve.Name(), fsCurve);
        return fs;
    }

    internal static byte[] Concat(byte[][] data)
    {
        int total = 0;
        foreach (var d in data) total += d.Length;
        var all = new byte[total];
        int pos = 0;
        foreach (var d in data)
        {
            System.Buffer.BlockCopy(d, 0, all, pos, d.Length);
            pos += d.Length;
        }
        return all;
    }
}

/// <summary>Elliptic-curve Diffie-Hellman on NIST curves. Converted from freenet.crypt.ECDH.</summary>
public class ECDH
{
    public sealed class Curves
    {
        // rfc5903 or rfc6460: it's the same curve.
        public static readonly Curves P256 = new(0, nameof(P256), "secp256r1", ECCurve.NamedCurves.nistP256, 91, 32);
        public static readonly Curves P384 = new(1, nameof(P384), "secp384r1", ECCurve.NamedCurves.nistP384, 120, 48);
        public static readonly Curves P521 = new(2, nameof(P521), "secp521r1", ECCurve.NamedCurves.nistP521, 158, 66);

        private static readonly Curves[] all = [P256, P384, P521];

        public readonly string spec;
        internal readonly ECCurve curve;
        /// <summary>Expected size of a DER encoded pubkey in bytes.</summary>
        public readonly int modulusSize;
        /// <summary>Expected size of the derived secret in bytes.</summary>
        public readonly int derivedSecretSize;
        private readonly int ordinal;
        private readonly string name;

        private Curves(int ordinal, string name, string spec, ECCurve curve, int modulusSize, int derivedSecretSize)
        {
            this.ordinal = ordinal;
            this.name = name;
            this.spec = spec;
            this.curve = curve;
            this.modulusSize = modulusSize;
            this.derivedSecretSize = derivedSecretSize;
            Logger.Normal(this, spec + ": using System.Security.Cryptography for KeyPairGenerator(EC), KeyFactory(EC) and KeyAgreement(ECDH)");
        }

        public static Curves[] Values() => (Curves[])all.Clone();

        public static Curves ValueOf(string name) => all.FirstOrDefault(c => c.name == name) ?? throw new ArgumentException("No enum constant ECDH.Curves." + name);

        public string Name() => name;

        public int Ordinal() => ordinal;

        internal ECDiffieHellman GenerateKeyPair() => ECDiffieHellman.Create(curve);

        public override string ToString() => spec;
    }

    public readonly Curves curve;
    private readonly ECDiffieHellman key;
    private readonly ECPublicKey publicKey;

    /// <summary>Initialize the ECDH object with a fresh key pair.</summary>
    public ECDH(Curves curve)
    {
        this.curve = curve;
        key = curve.GenerateKeyPair();
        publicKey = new ECPublicKey(key.ExportSubjectPublicKeyInfo());
    }

    /// <summary>Completes the ECDH exchange: the X coordinate of the shared point (Java KeyAgreement "ECDH" generateSecret()), or null on error.</summary>
    public byte[] GetAgreedSecret(ECPublicKey pubkey)
    {
        try
        {
            using ECDiffieHellman other = pubkey.ToECDiffieHellman();
            return key.DeriveRawSecretAgreement(other.PublicKey);
        }
        catch (CryptographicException e)
        {
            Logger.Error(this, "InvalidKeyException : " + e.Message, e);
            return null;
        }
    }

    public ECPublicKey GetPublicKey() => publicKey;

    /// <summary>Returns an ECPublicKey from bytes obtained using ECPublicKey.getEncoded(), or null.</summary>
    public static ECPublicKey GetPublicKey(byte[] data, Curves curve)
    {
        try
        {
            using var k = ECDiffieHellman.Create();
            k.ImportSubjectPublicKeyInfo(data, out _);
            return new ECPublicKey(k.ExportSubjectPublicKeyInfo());
        }
        catch (CryptographicException e)
        {
            Logger.Error(typeof(ECDH), "InvalidKeySpecException : " + e.Message, e);
            return null;
        }
    }

    /// <summary>Initialize the key pair generator in the constructor. Called early in startup (no-op here: .NET has no slow provider initialization).</summary>
    public static void BlockingInit() { }

    public byte[] GetPublicKeyNetworkFormat()
    {
        byte[] ret = publicKey.GetEncoded();
        if (ret.Length == curve.modulusSize) return ret;
        if (ret.Length > curve.modulusSize)
            throw new InvalidOperationException("Encoded public key too long: should be " + curve.modulusSize + " bytes but is " + ret.Length);
        Logger.Warning(this, "Padding public key from " + ret.Length + " to " + curve.modulusSize + " bytes");
        // NOTE: the Java code builds a padded copy but returns the unpadded array; kept for wire compatibility.
        return ret;
    }
}

/// <summary>Converted from freenet.crypt.KeyAgreementSchemeContext.</summary>
public abstract class KeyAgreementSchemeContext
{
    protected long lastUsedTime;
    public byte[] ecdsaSig;
    public readonly long lifetime = Compat.Java.CurrentTimeMillis();

    public long LastUsedTime()
    {
        lock (this) return lastUsedTime;
    }

    public void SetECDSASignature(byte[] sig) => ecdsaSig = sig;

    public abstract byte[] GetPublicKeyNetworkFormat();
}

/// <summary>An ECDH key pair used for a connection setup. Converted from freenet.crypt.ECDHLightContext.</summary>
public class ECDHLightContext : KeyAgreementSchemeContext
{
    private static volatile bool logMINOR;
    private static volatile bool logDEBUG;

    static ECDHLightContext()
    {
        Logger.RegisterClass(typeof(ECDHLightContext));
    }

    public readonly ECDH ecdh;

    public override string ToString() => base.ToString();

    public ECDHLightContext(ECDH.Curves curve)
    {
        ecdh = new ECDH(curve);
        lastUsedTime = Compat.Java.CurrentTimeMillis();
    }

    public ECPublicKey GetPublicKey() => ecdh.GetPublicKey();

    /// <summary>Calculate the shared secret ("HMAC key") with the peer's public exponential.</summary>
    public byte[] GetHMACKey(ECPublicKey peerExponential)
    {
        lock (this) lastUsedTime = Compat.Java.CurrentTimeMillis();
        byte[] sharedKey = ecdh.GetAgreedSecret(peerExponential);
        if (logMINOR)
        {
            Logger.Minor(this, "Curve in use: " + ecdh.curve);
            if (logDEBUG)
            {
                Logger.Debug(this, "My exponential: " + HexUtil.BytesToHex(ecdh.GetPublicKey().GetEncoded()));
                Logger.Debug(this, "Peer's exponential: " + HexUtil.BytesToHex(peerExponential.GetEncoded()));
                Logger.Debug(this, "SharedSecret = " + HexUtil.BytesToHex(sharedKey));
            }
        }
        return sharedKey;
    }

    public override byte[] GetPublicKeyNetworkFormat() => ecdh.GetPublicKeyNetworkFormat();
}
