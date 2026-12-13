using System.Numerics;
using System.Text;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Tests;
using Freenet.Support;
using Freenet.Crypt;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Crypt.Tests;

public class ECDSATest {
    public ECDSATest() { SetUp(); }

    
    ECDSA.Curves curveToTest;
    ECDSA ecdsa;

        public void SetUp() {
        curveToTest = ECDSA.Curves.P256;
        ecdsa = new ECDSA(curveToTest);
    }

    [Fact]
    public void TestGetPublicKey() {
        ECPublicKey pub = ecdsa.GetPublicKey();
        assertNotNull(pub);
        assertTrue(pub.GetEncoded().Length <= curveToTest.modulusSize);
    }
    
    [Fact]
    public void TestSign() {
        byte[] sig= ecdsa.Sign(Java.GetUtf8Bytes("test"));
        assertNotNull(sig);
        assertTrue(sig.Length > 0);
    }
    
    [Fact]
    public void TestSignToNetworkFormat() {
        byte[] toSign = Java.GetUtf8Bytes("test");
        byte[] sig= ecdsa.SignToNetworkFormat(toSign);
        assertNotNull(sig);
        assertEquals(sig.Length, curveToTest.maxSigSize);
    }
    
    [Fact]
    public void TestVerify() {
        string toSign = "test";
        byte[] sig= ecdsa.Sign(Java.GetUtf8Bytes(toSign));
        assertTrue(ecdsa.Verify(sig, Java.GetUtf8Bytes(toSign)));
        assertFalse(ecdsa.Verify(sig, Java.GetUtf8Bytes("")));
    }
    
    [Fact]
    public void TestAsFieldSet() {
        SimpleFieldSet privSFS = ecdsa.AsFieldSet(true);
        assertNotNull(privSFS.GetSubset(curveToTest.Name()));
        assertNotNull(privSFS.Get(curveToTest.Name()+".pub"));
        assertNotNull(privSFS.Get(curveToTest.Name()+".pri"));

        // Ensure we don't leak the privkey when we don't intend to
        SimpleFieldSet pubSFS = ecdsa.AsFieldSet(false);
        assertNotNull(pubSFS.GetSubset(curveToTest.Name()));
        assertNotNull(pubSFS.Get(curveToTest.Name()+".pub"));
        assertNull(pubSFS.Get(curveToTest.Name()+".pri"));
    }
    
    [Fact]
    public void TestSerializeUnserialize() {
        SimpleFieldSet sfs = ecdsa.AsFieldSet(true);
        ECDSA ecdsa2 = new ECDSA(sfs.GetSubset(curveToTest.Name()), curveToTest);
        assertEquals(ecdsa.GetPublicKey(), ecdsa2.GetPublicKey());
    }
}
