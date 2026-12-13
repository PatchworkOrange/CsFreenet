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
public class KeyGenUtilsTest {
    private static int trueLength = 16;
    private static int falseLength = -1;
    private static KeyType[] keyTypes = KeyType.Values();
    private static byte[][] trueSecretKeys = new byte[][] {
        HexUtil.HexToBytes("20e86dc31ebf2c0e37670e30f8f45c57"),
        HexUtil.HexToBytes("8c6c2e0a60b3b73e9dbef076b68b686bacc9d20081e8822725d14b10b5034f48"),
        HexUtil.HexToBytes("33a4a38b71c8e350d3a98357d1bc9ecd"),
        HexUtil.HexToBytes("be56dbec20bff9f6f343800367287b48c0c28bf47f14b46aad3a32e4f24f0f5e"),
        HexUtil.HexToBytes("0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b"),
        HexUtil.HexToBytes("0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b"),
        HexUtil.HexToBytes("0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b"),
        HexUtil.HexToBytes("a92e3fa63e8cbe50869fb352d883911271bf2b0e9048ad04c013b20e901f5806"),
        HexUtil.HexToBytes("45d6c9656b3b115263ba12739e90dcc1"),
        HexUtil.HexToBytes("f468986cbaeecabd4cf242607ac602b51a1adaf4f9a4fc5b298970cbda0b55c6")
    };

    private static byte[][] trueLengthSecretKeys = new byte[][] {
        HexUtil.HexToBytes("20e86dc31ebf2c0e37670e30f8f45c57"),
        HexUtil.HexToBytes("8c6c2e0a60b3b73e9dbef076b68b686bacc9d20081e8822725d14b10b5034f48"),
        HexUtil.HexToBytes("33a4a38b71c8e350d3a98357d1bc9ecd"),
        HexUtil.HexToBytes("be56dbec20bff9f6f343800367287b48c0c28bf47f14b46aad3a32e4f24f0f5e"),
        HexUtil.HexToBytes("2e3e4a8f7c896ebf95fc3a59f283ca1e2808d984ad9043e710f74c4a8f4c8372"),
        HexUtil.HexToBytes("c9f1731f7e996603c6e1f8f72da8a66e51dd8bbc2465f1a9f4d32f800c41ac28"
                + "f99fe0c1d811678f91300cf33e527436"),
        HexUtil.HexToBytes("2ada39975c02c442e5ebc34832cde05e718acb28e15cdf80c8ab1da9c05bb53c"
                        + "0b026c88a32aee65a924c9ea0b4e6cf5d2d434489d8bb82dfe7876919f690a56"),
        HexUtil.HexToBytes("a92e3fa63e8cbe50869fb352d883911271bf2b0e9048ad04c013b20e901f5806"),
        HexUtil.HexToBytes("45d6c9656b3b115263ba12739e90dcc1"),
        HexUtil.HexToBytes("f468986cbaeecabd4cf242607ac602b51a1adaf4f9a4fc5b298970cbda0b55c6")
    };

    private static KeyPairType[] trueKeyPairTypes = new KeyPairType[] {KeyPairType.ECP256, 
        KeyPairType.ECP384, KeyPairType.ECP521};
    private static KeyPairType falseKeyPairType = KeyPairType.DSA;
    private static byte[][] truePublicKeys = new byte[][] {
        HexUtil.HexToBytes("3059301306072a8648ce3d020106082a8648ce3d030107034200040126491fbe391419f"
                + "cdca058122a8520a816d3b7af9bc3a3af038e455b311b8234e5915ae2da11550a9f0ff9da5c65257"
                + "c95c2bd3d5c21bcf16f6c15a94a50cb"),
        HexUtil.HexToBytes("3076301006072a8648ce3d020106052b81040022036200043a095518fc49cfaf6feb5af"
                + "01cf71c02ebfff4fe581d93c6e252c8c607e6568db7267e0b958c4a262a6e6fa7c18572c3af59cd1"
                + "6535a28759d04488bae6c3014bbb4b89c25cbe3b76d7b540dabb13aed5793eb3ce572811b560bb18"
                + "b00a5ac93"),
        HexUtil.HexToBytes("30819b301006072a8648ce3d020106052b8104002303818600040076083359c8b0b34a9"
                + "03461e435188cb90f7501bcb7ed97e8c506c5b60ff21178a625f80f5729ed4746d8e83b28145a51b"
                + "9495880bf41b8ff0746ea0fe684832cc100ef1b01793c84abf64f31452d95bf0ef43d32440d8bc0d"
                + "67501fcffaf51ae4956e5ff22f3baffea5edddbebbeed0ec3b4af28d18568aaf97b5cd026f675388"
                + "1e0c4")
    };
    private static PublicKey[] publicKeys = new PublicKey[truePublicKeys.Length];
    private static byte[][] truePrivateKeys = new byte[][] {
        HexUtil.HexToBytes("3041020100301306072a8648ce3d020106082a8648ce3d030107042730250201010420f"
                + "8cb4b29aa51153ba811461e93fd1b2e69a127972f7100c5e246a3b2dcdd1b1c"),
        HexUtil.HexToBytes("304e020100301006072a8648ce3d020106052b81040022043730350201010430b88fe05"
                + "d03b20dca95f19cb0fbabdfef1211452b29527ccac2ea37236d31ab6e7cada08315c62912b5c17cd"
                + "f2d87fa3d"),
        HexUtil.HexToBytes("3060020100301006072a8648ce3d020106052b8104002304493047020101044201b4f57"
                + "3157d51f2e64a8b465fa92e52bae3529270951d448c18e4967beaa04b1f1fedb0e7a1e26f2eefb30"
                + "566a479e1194358670b044fae438d11717eb2a795c3a8")
    };
    private static PrivateKey[] privateKeys = new PrivateKey[truePublicKeys.Length];

    private static byte[] trueIV = new byte[16];

    private static string kdfInput = "testKey";

    static KeyGenUtilsTest() {
        // Java-generated X.509 / PKCS#8 encodings: importing them checks compatibility with existing node files.
        for(int i = 0; i < trueKeyPairTypes.Length; i++){
            KeyPair kp = KeyGenUtils.GetKeyPair(trueKeyPairTypes[i], truePublicKeys[i], truePrivateKeys[i]);
            publicKeys[i] = kp.GetPublic();
            privateKeys[i] = kp.GetPrivate();
        }
    }

    [Fact]
    public void TestGenKeyPair() {
        foreach (KeyPairType type in trueKeyPairTypes){
            assertNotNull("KeyPairType: "+type.Name(), KeyGenUtils.GenKeyPair(type));
        }
    }

    [Fact]
    public void TestGenKeyPairPublicKeyLength() {
        for(int i = 0; i < trueKeyPairTypes.Length; i++){
            KeyPairType type = trueKeyPairTypes[i];
            byte[] publicKey = KeyGenUtils.GenKeyPair(type).GetPublic().GetEncoded();
            assertEquals("KeyPairType: "+type.Name(), truePublicKeys[i].Length, publicKey.Length);
        }
    }

    [Fact] /* expected: UnsupportedTypeException */
    public void TestGenKeyPairDSAType() {
		JavaExceptions.Expect("UnsupportedTypeException", () => {
        KeyGenUtils.GenKeyPair(falseKeyPairType);
    });
	}

    [Fact] /* expected: NullReferenceException */
    public void TestGenKeyPairNullInput() {
		JavaExceptions.Expect("NullReferenceException", () => {
        KeyGenUtils.GenKeyPair(null);
    });
	}

    [Fact]
    public void TestGetPublicKey() {
        for(int i = 0; i < trueKeyPairTypes.Length; i++){
            KeyPairType type = trueKeyPairTypes[i];
            PublicKey key = KeyGenUtils.GetPublicKey(type, truePublicKeys[i]);
            assertArrayEquals("KeyPairType: "+type.Name(), key.GetEncoded(), truePublicKeys[i]);
        }
    }

    [Fact] /* expected: UnsupportedTypeException */
    public void TestGetPublicKeyDSAType() {
		JavaExceptions.Expect("UnsupportedTypeException", () => {
        byte[] nullArray = null;
        KeyGenUtils.GetPublicKey(falseKeyPairType, nullArray);
    });
	}

    [Fact] /* expected: NullReferenceException */
    public void TestGetPublicKeyNullInput1() {
		JavaExceptions.Expect("NullReferenceException", () => {
        KeyGenUtils.GetPublicKey(null, truePublicKeys[0]);
    });
	}

    [Fact] /* expected: NullReferenceException */
    public void TestGetPublicKeyNullInput2() {
		JavaExceptions.Expect("NullReferenceException", () => {
        byte[] nullArray = null;
        KeyGenUtils.GetPublicKey(trueKeyPairTypes[0], nullArray);
    });
	}

    [Fact]
    public void TestGetPublicKeyPair() {
        for(int i = 0; i < trueKeyPairTypes.Length; i++){
            KeyPairType type = trueKeyPairTypes[i];
            KeyPair key = KeyGenUtils.GetPublicKeyPair(type, truePublicKeys[i]);
            assertArrayEquals("KeyPairType: "+type.Name(), key.GetPublic().GetEncoded(), 
                    truePublicKeys[i]);
            assertNull("KeyPairType: "+type.Name(), key.GetPrivate());
        }
    }

    [Fact]
    public void TestGetPublicKeyPairNotNull() {
        for(int i = 0; i < trueKeyPairTypes.Length; i++){
            KeyPairType type = trueKeyPairTypes[i];
            assertNotNull("KeyPairType: "+type.Name(), KeyGenUtils.GetPublicKey(type, 
                    truePublicKeys[i]));
        }
    }

    [Fact] /* expected: UnsupportedTypeException */
    public void TestGetPublicKeyPairDSAType() {
		JavaExceptions.Expect("UnsupportedTypeException", () => {
        byte[] nullArray = null;
        KeyGenUtils.GetPublicKeyPair(falseKeyPairType, nullArray);
    });
	}

    [Fact] /* expected: NullReferenceException */
    public void TestGetPublicKeyPairNullInput1() {
		JavaExceptions.Expect("NullReferenceException", () => {
        KeyGenUtils.GetPublicKeyPair(null, truePublicKeys[0]);
    });
	}

    [Fact] /* expected: NullReferenceException */
    public void TestGetPublicKeyPairNullInput2() {
		JavaExceptions.Expect("NullReferenceException", () => {
        byte[] nullArray = null;
        KeyGenUtils.GetPublicKeyPair(trueKeyPairTypes[0], nullArray);
    });
	}

    [Fact]
    public void TestGetKeyPairKeyPairTypeByteArrayByteArray() {
        for(int i = 0; i < trueKeyPairTypes.Length; i++){
            KeyPairType type = trueKeyPairTypes[i];
            assertNotNull("KeyPairType: "+type.Name(), 
                    KeyGenUtils.GetKeyPair(type, truePublicKeys[i], truePrivateKeys[i]));
        }
    }

    [Fact] /* expected: UnsupportedTypeException */
    public void TestGetKeyPairKeyPairTypeByteArrayDSAType() {
		JavaExceptions.Expect("UnsupportedTypeException", () => {
        byte[] nullArray = null;
        KeyGenUtils.GetKeyPair(falseKeyPairType, nullArray, nullArray);
    });
	}

    [Fact] /* expected: NullReferenceException */
    public void TestGetKeyPairKeyPairTypeByteArrayNullInput1() {
		JavaExceptions.Expect("NullReferenceException", () => {
        KeyGenUtils.GetKeyPair(null, truePublicKeys[0], truePrivateKeys[0]);
    });
	}

    [Fact] /* expected: NullReferenceException */
    public void TestGetKeyPairKeyPairTypeByteArrayNullInput2() {
		JavaExceptions.Expect("NullReferenceException", () => {
        KeyGenUtils.GetKeyPair(trueKeyPairTypes[0], null, truePrivateKeys[0]);
    });
	}

    [Fact] /* expected: NullReferenceException */
    public void TestGetKeyPairKeyPairTypeByteArrayNullInput3() {
		JavaExceptions.Expect("NullReferenceException", () => {
        KeyGenUtils.GetKeyPair(trueKeyPairTypes[0], truePublicKeys[0], null);
    });
	}

    [Fact]
    public void TestGetKeyPairPublicKeyPrivateKey() {
        for(int i = 0; i < trueKeyPairTypes.Length; i++){
            assertNotNull("KeyPairType: "+trueKeyPairTypes[i].Name(), 
                    KeyGenUtils.GetKeyPair(publicKeys[i], privateKeys[i]));
        }
    }

    [Fact]
    public void TestGetKeyPairPublicKeyPrivateKeySamePublic() {
        for(int i = 0; i < trueKeyPairTypes.Length; i++){
            KeyPair pair = KeyGenUtils.GetKeyPair(publicKeys[i], privateKeys[i]);
            assertEquals("KeyPairType: "+trueKeyPairTypes[i].Name(), 
                    pair.GetPublic(), publicKeys[i]);
        }
    }

    [Fact]
    public void TestGetKeyPairPublicKeyPrivateKeySamePrivate() {
        for(int i = 0; i < trueKeyPairTypes.Length; i++){
            KeyPair pair = KeyGenUtils.GetKeyPair(publicKeys[i], privateKeys[i]);
            assertEquals("KeyPairType: "+trueKeyPairTypes[i].Name(), 
                    pair.GetPrivate(), privateKeys[i]);
        }
    }

    [Fact]
    public void TestGenSecretKey() {
        foreach (KeyType type in keyTypes){
            assertNotNull("KeyType: "+type.Name(), KeyGenUtils.GenSecretKey(type));
        }
    }

    [Fact]
    public void TestGenSecretKeyKeySize() {
        foreach (KeyType type in keyTypes){
            byte[] key = KeyGenUtils.GenSecretKey(type).GetEncoded();
            Console.WriteLine(key.Length);
            int keySizeBytes = type.keySize >> 3;
        assertEquals("KeyType: "+type.Name(), keySizeBytes, key.Length);
        }
    }

    [Fact] /* expected: NullReferenceException */
    public void TestGenSecretKeyNullInput() {
		JavaExceptions.Expect("NullReferenceException", () => {
        KeyGenUtils.GenSecretKey(null);
    });
	}

    [Fact]
    public void TestGetSecretKey() {
        for(int i = 0; i < keyTypes.Length; i++){
            KeyType type = keyTypes[i];
            SecretKey newKey = KeyGenUtils.GetSecretKey(type, trueLengthSecretKeys[i]);
            assertArrayEquals("KeyType: "+type.Name(), trueLengthSecretKeys[i], newKey.GetEncoded());
        }
    }

    [Fact] /* expected: NullReferenceException */
    public void TestGetSecretKeyNullInput1() {
		JavaExceptions.Expect("NullReferenceException", () => {
        byte[] nullArray = null;
        KeyGenUtils.GetSecretKey(keyTypes[1], nullArray);
    });
	}

    [Fact] /* expected: NullReferenceException */
    public void TestGetSecretKeyNullInput2() {
		JavaExceptions.Expect("NullReferenceException", () => {
        KeyGenUtils.GetSecretKey(null, trueSecretKeys[0]);
    });
	}

    [Fact]
    public void TestGenNonceLength() {
        assertEquals(KeyGenUtils.GenNonce(trueLength).Capacity(), trueLength);
    }

    [Fact] /* expected: NegativeArraySizeException */
    public void TestGenNonceNegativeLength() {
		JavaExceptions.Expect("NegativeArraySizeException", () => {
        KeyGenUtils.GenNonce(falseLength);
    });
	}

    [Fact]
    public void TestGenIV() {
        assertEquals(KeyGenUtils.GenIV(trueLength).GetIV().Length, trueLength);
    }

    [Fact] /* expected: NegativeArraySizeException */
    public void TestGenIVNegativeLength() {
		JavaExceptions.Expect("NegativeArraySizeException", () => {
        KeyGenUtils.GenIV(falseLength);
    });
	}

    [Fact]
    public void TestGetIvParameterSpecLength() {
        assertEquals(KeyGenUtils.GetIvParameterSpec(new byte[16], 0, trueLength).GetIV().Length, 
                trueLength);
    }

    [Fact] /* expected: ArgumentException */
    public void TestGetIvParameterSpecNullInput() {
		JavaExceptions.Expect("ArgumentException", () => {
        KeyGenUtils.GetIvParameterSpec(null, 0, trueIV.Length);
    });
	}

    [Fact] /* expected: IndexOutOfRangeException */
    public void TestGetIvParameterSpecOffsetOutOfBounds() {
		JavaExceptions.Expect("IndexOutOfRangeException", () => {
        KeyGenUtils.GetIvParameterSpec(trueIV, -4, trueIV.Length);
    });
	}

    [Fact] /* expected: ArgumentException */
    public void TestGetIvParameterSpecLengthOutOfBounds() {
		JavaExceptions.Expect("ArgumentException", () => {
        KeyGenUtils.GetIvParameterSpec(trueIV, 0, trueIV.Length+20);
    });
	}
    
    [Fact]
    public void TestDeriveSecretKey() {
        SecretKey kdfKey = KeyGenUtils.GetSecretKey(KeyType.HMACSHA512, trueLengthSecretKeys[6]);
        SecretKey buf1 = KeyGenUtils.DeriveSecretKey(kdfKey, typeof(KeyGenUtils), kdfInput, 
                KeyType.HMACSHA512);
        SecretKey buf2 = KeyGenUtils.DeriveSecretKey(kdfKey, typeof(KeyGenUtils), kdfInput, 
                KeyType.HMACSHA512);
        assertNotNull(buf1);
        assertTrue(buf1.Equals(buf2));
    }
    
    [Fact]
    public void TestDeriveSecretKeyLength() {
        foreach (KeyType type in keyTypes){
            SecretKey kdfKey = KeyGenUtils.GetSecretKey(KeyType.HMACSHA512, trueLengthSecretKeys[6]);
            SecretKey buf1 = KeyGenUtils.DeriveSecretKey(kdfKey, typeof(KeyGenUtils), kdfInput, type);

            assertEquals(buf1.GetEncoded().Length, type.keySize >> 3);
        }
    }

    [Fact] /* expected: InvalidKeyException */
    public void TestDeriveSecretKeyNullInput1() {
		JavaExceptions.Expect("InvalidKeyException", () => {
        SecretKey kdfKey = null;
        KeyGenUtils.DeriveSecretKey(kdfKey, typeof(KeyGenUtils), kdfInput, KeyType.ChaCha128);
    });
	}

    [Fact] /* expected: NullReferenceException */
    public void TestDeriveSecretKeyNullInput2() {
		JavaExceptions.Expect("NullReferenceException", () => {
        SecretKey kdfKey = KeyGenUtils.GetSecretKey(KeyType.HMACSHA512, trueLengthSecretKeys[6]);
        KeyGenUtils.DeriveSecretKey(kdfKey, null, kdfInput, KeyType.ChaCha128);
    });
	}

    [Fact] /* expected: NullReferenceException */
    public void TestDeriveSecretKeyNullInput3() {
		JavaExceptions.Expect("NullReferenceException", () => {
        SecretKey kdfKey = KeyGenUtils.GetSecretKey(KeyType.HMACSHA512, trueLengthSecretKeys[6]);
        KeyGenUtils.DeriveSecretKey(kdfKey, typeof(KeyGenUtils), null, KeyType.ChaCha128);
    });
	}

    [Fact] /* expected: NullReferenceException */
    public void TestDeriveSecretKeyNullInput4() {
		JavaExceptions.Expect("NullReferenceException", () => {
        SecretKey kdfKey = KeyGenUtils.GetSecretKey(KeyType.HMACSHA512, trueLengthSecretKeys[6]);
        KeyGenUtils.DeriveSecretKey(kdfKey, typeof(KeyGenUtils), kdfInput, null);
    });
	}

    [Fact]
    public void TestDeriveIvParameterSpec() {
        SecretKey kdfKey = KeyGenUtils.GetSecretKey(KeyType.HMACSHA512, trueLengthSecretKeys[6]);
        IvParameterSpec buf1 = 
                KeyGenUtils.DeriveIvParameterSpec(kdfKey, typeof(KeyGenUtils), kdfInput, 
                        KeyType.ChaCha128);
        IvParameterSpec buf2 = 
                KeyGenUtils.DeriveIvParameterSpec(kdfKey, typeof(KeyGenUtils), kdfInput, 
                        KeyType.ChaCha128);
        assertNotNull(buf1);
        assertArrayEquals(buf1.GetIV(), buf2.GetIV());
    }
    
    [Fact]
    public void TestDeriveIvParameterSpecLength() {
        foreach (KeyType type in keyTypes){
            SecretKey kdfKey = KeyGenUtils.GetSecretKey(KeyType.HMACSHA512, trueLengthSecretKeys[6]);
            IvParameterSpec buf1 = KeyGenUtils.DeriveIvParameterSpec(kdfKey, typeof(KeyGenUtils), 
                    kdfInput, type);

            assertEquals(buf1.GetIV().Length, type.ivSize >> 3);
        }
    }

    [Fact] /* expected: InvalidKeyException */
    public void TestDeriveIvParameterSpecNullInput1() {
		JavaExceptions.Expect("InvalidKeyException", () => {
        SecretKey kdfKey = null;
        KeyGenUtils.DeriveIvParameterSpec(kdfKey, typeof(KeyGenUtils), kdfInput, KeyType.ChaCha128);
    });
	}

    [Fact] /* expected: NullReferenceException */
    public void TestDeriveIvParameterSpecNullInput2() {
		JavaExceptions.Expect("NullReferenceException", () => {
        SecretKey kdfKey = KeyGenUtils.GetSecretKey(KeyType.HMACSHA512, trueLengthSecretKeys[6]);
        KeyGenUtils.DeriveIvParameterSpec(kdfKey, null, kdfInput, KeyType.ChaCha128);
    });
	}

    [Fact] /* expected: NullReferenceException */
    public void TestDeriveIvParameterSpecNullInput3() {
		JavaExceptions.Expect("NullReferenceException", () => {
        SecretKey kdfKey = KeyGenUtils.GetSecretKey(KeyType.HMACSHA512, trueLengthSecretKeys[6]);
        KeyGenUtils.DeriveIvParameterSpec(kdfKey, typeof(KeyGenUtils), null, KeyType.ChaCha128);
    });
	}

    [Fact] /* expected: NullReferenceException */
    public void TestDeriveIvParameterSpecNullInput4() {
		JavaExceptions.Expect("NullReferenceException", () => {
        SecretKey kdfKey = KeyGenUtils.GetSecretKey(KeyType.HMACSHA512, trueLengthSecretKeys[6]);
        KeyGenUtils.DeriveIvParameterSpec(kdfKey, typeof(KeyGenUtils), kdfInput, null);
    });
	}
}
