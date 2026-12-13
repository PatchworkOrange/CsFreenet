using System.Numerics;
using System.Text;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Tests;
using Freenet.Support;
using Freenet.Crypt;
using Xunit;
using static Freenet.Tests.JUnit;
using static Freenet.Tests.Hamcrest;

namespace Freenet.Crypt.Tests;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public class MasterSecretTest {
    private static KeyType[] types = KeyType.Values();
    
    [Fact]
    public void TestDeriveKey() {
        MasterSecret secret = new MasterSecret();
        foreach (KeyType type in types){
            assertNotNull(secret.DeriveKey(type));
        }
    }

    [Fact]
    public void TestDeriveKeyLength() {
        MasterSecret secret = new MasterSecret();
        foreach (KeyType type in types){
            assertEquals(secret.DeriveKey(type).GetEncoded().Length, type.keySize >> 3);
        }
    }
    

    [Fact] /* expected: NullReferenceException */
    public void TestDeriveKeyNullInput() {
		JavaExceptions.Expect("NullReferenceException", () => {
        MasterSecret secret = new MasterSecret();
        secret.DeriveKey(null);
    });
	}
    
    [Fact]
    public void TestDeriveIv() {
        MasterSecret secret = new MasterSecret();
        foreach (KeyType type in types){
            assertNotNull(secret.DeriveIv(type));
        }
    }

    [Fact]
    public void TestDeriveIvLength() {
        MasterSecret secret = new MasterSecret();
        foreach (KeyType type in types){
            assertEquals(secret.DeriveIv(type).GetIV().Length, type.ivSize >> 3);
        }
    }
    

    [Fact] /* expected: NullReferenceException */
    public void TestDeriveIvNullInput() {
		JavaExceptions.Expect("NullReferenceException", () => {
        MasterSecret secret = new MasterSecret();
        secret.DeriveIv(null);
    });
	}

}
