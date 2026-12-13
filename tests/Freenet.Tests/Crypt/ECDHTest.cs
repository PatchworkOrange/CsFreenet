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

public class ECDHTest {
    public ECDHTest() { SetUp(); }

    
    ECDH.Curves curveToTest;
    ECDH alice;
    ECDH bob;
    
        public void SetUp() {
        
        curveToTest = ECDH.Curves.P256;
        alice = new ECDH(curveToTest);
        bob = new ECDH(curveToTest);
    }

    [Fact]
    public void TestGetAgreedSecret() {
        byte[] aliceS = alice.GetAgreedSecret(bob.GetPublicKey());
        byte[] bobS = bob.GetAgreedSecret(alice.GetPublicKey());
        assertNotNull(aliceS);
        assertNotNull(bobS);
        assertArrayEquals(aliceS, bobS);
        assertEquals(aliceS.Length, curveToTest.derivedSecretSize);
        assertEquals(bobS.Length, curveToTest.derivedSecretSize);
    }

    [Fact]
    public void TestGetPublicKey() {
        ECPublicKey aliceP = alice.GetPublicKey();
        ECPublicKey bobP = bob.GetPublicKey();
        
        assertNotNull(aliceP);
        assertNotSame(aliceP, bobP);
        assertEquals(aliceP.GetEncoded().Length, curveToTest.modulusSize);
        assertEquals(bobP.GetEncoded().Length, curveToTest.modulusSize);
    }
}
