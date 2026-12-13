using System.Numerics;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Crypt.Tests;

/// <summary>
/// New test (no Java equivalent): checks the BouncyCastle-compatible deterministic DSA signer
/// against RFC 6979 signatures computed independently with pycryptodome for Freenet's global group.
/// </summary>
public class DSASignerTest
{
    private static readonly BigInteger X = Java.ParseHexBigInteger("1234567890abcdef1234567890abcdef1234567890abcdef1234567890abcd");

    private static readonly string[][] VECTORS =
    [
        ["freenet", "067e2c44674123a41ecfee941262071196848cef2d8c26c4af7c47d7bff95613", "170f6ea7e479915509117762ac552812de3c13b7b04bf9715657f96fed311c03"],
        ["hello world", "8ede52c4f1eee3c42596b1f8fa6c6c8723a23c27d2e032254d82bfbe76174f0a", "1bb0c4d435b49e057b13b78d80e8050c098ee17682aaf754cbf11a895030f8c9"],
        ["", "607c168e46c33fdbcee123692e9f474c0499e57e1a1edeba8cc3c3b78a650fa4", "6a60b3a4adceb3175dba88bb09991df6e0615e03ee1e5449c4797e7855a35712"],
    ];

    [Fact]
    public void DeterministicSignaturesMatchRfc6979Reference()
    {
        var parameters = Global.GetDSAgroupBigAParameters();
        BigInteger y = BigInteger.ModPow(parameters.G, X, parameters.P);
        foreach (var v in VECTORS)
        {
            byte[] hash = SHA256.Digest(Java.GetUtf8Bytes(v[0]));
            var signer = new DSASigner(true);
            signer.InitSign(X, parameters);
            BigInteger[] sig = signer.GenerateSignature(hash);
            assertEquals(Java.ParseHexBigInteger(v[1]), sig[0]);
            assertEquals(Java.ParseHexBigInteger(v[2]), sig[1]);

            var verifier = new DSASigner();
            verifier.InitVerify(y, parameters);
            assertTrue(verifier.VerifySignature(hash, sig[0], sig[1]));
            assertFalse(verifier.VerifySignature(hash, sig[0], sig[1] + 1));
        }
    }

    [Fact]
    public void RandomKSignaturesVerify()
    {
        var parameters = Global.GetDSAgroupBigAParameters();
        var priv = new DSAPrivateKey(Global.DSAgroupBigA, new DummyRandomSource(42));
        var pub = new DSAPublicKey(Global.DSAgroupBigA, priv);
        byte[] hash = SHA256.Digest(Java.GetUtf8Bytes("test"));
        var signer = new DSASigner();
        signer.InitSign(priv.GetX(), parameters);
        var sig = signer.GenerateSignature(hash);
        var verifier = new DSASigner();
        verifier.InitVerify(pub.GetY(), parameters);
        assertTrue(verifier.VerifySignature(hash, sig[0], sig[1]));
        // Round-trip the public key through its byte form
        assertEquals(pub, DSAPublicKey.Create(pub.AsBytes()));
        assertEquals(pub.AsBytes().Length <= DSAPublicKey.PADDED_SIZE, true);
    }
}
