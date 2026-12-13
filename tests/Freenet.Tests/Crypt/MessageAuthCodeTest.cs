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
public class MessageAuthCodeTest{
    static private MACType[] types = MACType.Values();
    static private byte[][] keys = new byte[][] { Hex.Decode("0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b"), 
        Hex.Decode("0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b"),
        Hex.Decode("0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b"),
        Hex.Decode("e285000e6080a701a410040f4814470b568d149b821f99d41319e6410094a760")};
    static private byte[] hmacMessage = Java.GetUtf8Bytes("Hi There");
    static private byte[][] messages = new byte[][] { hmacMessage, hmacMessage, hmacMessage,
        Hex.Decode("66f75c0e0c7a406586")};
    static private IvParameterSpec[] IVs = new IvParameterSpec[] { null, null, null, new IvParameterSpec(Hex.Decode("166450152e2394835606a9d1dd2cdc8b"))};
    static private byte[][] trueMacs = new byte[][] { Hex.Decode("b0344c61d8db38535ca8afceaf0bf12b881dc200c9833da726e9376c2e32cff7"),
        Hex.Decode("afd03944d84895626b0825f4ab46907f15f9dadbe4101ec682aa034c7cebc59cfaea9ea9076ede7"
                + "f4af152e8b2fa9cb6"),
        Hex.Decode("87aa7cdea5ef619d4ff0b4241a1d6cb02379f4e2ce4ec2787ad0b30545e17cdedaa833b7d6b8a70"
                + "2038b274eaea3f4e4be9d914eeb61f1702e696c203a126854"),
        Hex.Decode("1644272eee3b30b7f82568425e817756")};
    static private byte[][] falseMacs = new byte[][] { Hex.Decode("4bb5e21dd13001ed5faccfcfdaf8a854881dc200c9833da726e9376c2e32cff7"),
        Hex.Decode("4bb5e21dd13001ed5faccfcfdaf8a854881dc200c9833da726e9376c2e32cff7faea9ea9076ede7"
                + "f4af152e8b2fa9cb6"),
        Hex.Decode("4bb5e21dd13001ed5faccfcfdaf8a854881dc200c9833da726e9376c2e32cff7faea9ea9076ede7"
                + "2038b274eaea3f4e4be9d914eeb61f1702e696c203a126854"),
        Hex.Decode("881dc200c9833da726e9376c2e32cff7")};

    static MessageAuthCodeTest() {
    }

    [Fact]
    public void TestAddByte() {
        for(int i = 0; i < types.Length; i++){
            MessageAuthCode mac;
            if(types[i].ivlen != -1){
                mac = new MessageAuthCode(types[i], keys[i], IVs[i]);
            } else{
                mac = new MessageAuthCode(types[i], keys[i]);
            }

            for (int j = 0; j < messages[i].Length; j++){
                mac.AddByte(messages[i][j]);
            }
            assertArrayEquals("MACType: "+types[i].Name(), Fields.CopyToArray(mac.GenMac()), trueMacs[i]);
        }
    }

    [Fact]
    public void TestAddByteNullInput() {
        for(int i = 0; i < types.Length; i++){
            MessageAuthCode mac;
            if(types[i].ivlen != -1){
                mac = new MessageAuthCode(types[i], keys[i], IVs[i]);
            } else{
                mac = new MessageAuthCode(types[i], keys[i]);
            }

            bool throwNull = false;
            object nullByte = null; // Java: Byte = null, unboxed below
            try{
                mac.AddByte((byte)nullByte);
            }catch(NullReferenceException e){
                throwNull = true;
            }

            assertTrue("MACType: "+types[i].Name(), throwNull);
        }
    }

    [Fact]
    public void TestAddBytesByteBuffer() {
        for(int i = 0; i < types.Length; i++){
            MessageAuthCode mac;
            if(types[i].ivlen != -1){
                mac = new MessageAuthCode(types[i], keys[i], IVs[i]);
            } else{
                mac = new MessageAuthCode(types[i], keys[i]);
            }
            ByteBuffer byteBuffer = ByteBuffer.Wrap(messages[i]);

            mac.AddBytes(byteBuffer);
            assertArrayEquals("MACType: "+types[i].Name(), mac.GenMac().Array(), trueMacs[i]);
        }
    }

    [Fact] /* expected: ArgumentException */
    public void TestAddBytesByteBufferNullInput() {
		JavaExceptions.Expect("ArgumentException", () => {
        int i = 0;
        MessageAuthCode mac;
        mac = new MessageAuthCode(types[i], keys[i]);

        ByteBuffer byteBuffer = null;
        mac.AddBytes(byteBuffer);
    });
	}

    [Fact]
    public void TestAddBytesByteArrayIntInt() {
        for(int i = 0; i < types.Length; i++){
            MessageAuthCode mac;
            if(types[i].ivlen != -1){
                mac = new MessageAuthCode(types[i], keys[i], IVs[i]);
            } else{
                mac = new MessageAuthCode(types[i], keys[i]);
            }
            mac.AddBytes(messages[i], 0, messages[i].Length/2);
            mac.AddBytes(messages[i], messages[i].Length/2, 
                    messages[i].Length-messages[i].Length/2);

            assertArrayEquals("MACType: "+types[i].Name(), mac.GenMac().Array(), trueMacs[i]);
        }
    }

    [Fact]
    public void TestAddBytesByteArrayIntIntNullInput() {
        for(int i = 0; i < types.Length; i++){
            MessageAuthCode mac;
            if(types[i].ivlen != -1){
                mac = new MessageAuthCode(types[i], keys[i], IVs[i]);
            } else{
                mac = new MessageAuthCode(types[i], keys[i]);
            }

            bool throwNull = false;
            byte[] nullArray = null;
            try{
                mac.AddBytes(nullArray, 0, messages[i].Length);
            }catch(NullReferenceException e){
                throwNull = true;
            }

            assertTrue("MACType: "+types[i].Name(), throwNull);
        }
    }

    [Fact]
    public void TestAddBytesByteArrayIntIntOffsetOutOfBounds() {
        for(int i = 0; i < types.Length; i++){
            MessageAuthCode mac;
            if(types[i].ivlen != -1){
                mac = new MessageAuthCode(types[i], keys[i], IVs[i]);
            } else{
                mac = new MessageAuthCode(types[i], keys[i]);
            }

            bool throwNull = false;
            try{
                mac.AddBytes(messages[i], -3, messages[i].Length-3);
            }catch(ArgumentException e){
                throwNull = true;
            }

            assertTrue("MACType: "+types[i].Name(), throwNull);
        }
    }

    [Fact]
    public void TestAddBytesByteArrayIntIntLengthOutOfBounds() {
        for(int i = 0; i < types.Length; i++){
            MessageAuthCode mac;
            if(types[i].ivlen != -1){
                mac = new MessageAuthCode(types[i], keys[i], IVs[i]);
            } else{
                mac = new MessageAuthCode(types[i], keys[i]);
            }

            bool throwNull = false;
            try{
                mac.AddBytes(messages[i], 0, messages[i].Length+3);
            }catch(ArgumentException e){
                throwNull = true;
            }

            assertTrue("MACType: "+types[i].Name(), throwNull);
        }
    }

    [Fact]
    //tests .GenMac() and .AddBytes(byte[]...] as well
    public void TestGetMacByteArrayArray() {
        for(int i = 0; i < types.Length; i++){
            MessageAuthCode mac;
            if(types[i].ivlen != -1){
                mac = new MessageAuthCode(types[i], keys[i], IVs[i]);
            }
            else{
                mac = new MessageAuthCode(types[i], keys[i]);
            }
            byte[] result = mac.GenMac(messages[i]).Array();
            assertTrue("MACType: "+types[i].Name(), MessageAuthCode.Verify(result, trueMacs[i]));
        }
    }

    [Fact]
    public void TestGetMacByteArrayArrayReset() {
        for(int i = 0; i < types.Length; i++){
            MessageAuthCode mac;
            if(types[i].ivlen != -1){
                mac = new MessageAuthCode(types[i], keys[i], IVs[i]);
            }
            else{
                mac = new MessageAuthCode(types[i], keys[i]);
            }
            mac.AddBytes(messages[i]);
            byte[] result = mac.GenMac(messages[i]).Array();
            assertArrayEquals("MACType: "+types[i].Name(), result, trueMacs[i]);
        }
    }

    [Fact]
    public void TestGetMacByteArrayArrayNullInput() {
        for(int i = 0; i < types.Length; i++){
            MessageAuthCode mac;
            if(types[i].ivlen != -1){
                mac = new MessageAuthCode(types[i], keys[i], IVs[i]);
            }
            else{
                mac = new MessageAuthCode(types[i], keys[i]);
            }

            bool throwNull = false;
            byte[] nullArray = null;
            try{
                mac.GenMac(nullArray);
            }catch(NullReferenceException e){
                throwNull = true;
            }

            assertTrue("MACType: "+types[i].Name(), throwNull);
        }
    }

    [Fact] /* expected: NullReferenceException */
    public void TestGetMacByteArrayArrayNullMatrixElementInput() {
		JavaExceptions.Expect("NullReferenceException", () => {
        MessageAuthCode mac = new MessageAuthCode(types[3], keys[3], IVs[3]);
        byte[][] nullMatrix = new byte[][] {messages[3], null};
        mac.GenMac(nullMatrix);
    });
	}

    [Fact]
    public void TestVerify() {
        assertTrue(MessageAuthCode.Verify(trueMacs[3], trueMacs[3]));
    }

    [Fact]
    public void TestVerifyFalse() {
        assertFalse(MessageAuthCode.Verify(trueMacs[3], falseMacs[3]));
    }

    [Fact]
    public void TestVerifyNullInput1() {
        byte[] nullArray = null;
        assertFalse(MessageAuthCode.Verify(nullArray, trueMacs[3]));
    }

    [Fact]
    public void TestVerifyNullInput2() {
        byte[] nullArray = null;
        assertFalse(MessageAuthCode.Verify(trueMacs[1], nullArray));
    }

    [Fact]
    public void TestVerifyData() {
        for(int i = 0; i < types.Length; i++){
            Console.WriteLine(types[i].Name());
            MessageAuthCode mac;
            if(types[i].ivlen != -1){
                mac = new MessageAuthCode(types[i], keys[i], IVs[i]);
            }
            else{
                mac = new MessageAuthCode(types[i], keys[i]);
            }
            assertTrue("MACType: "+types[i].Name(), mac.VerifyData(trueMacs[i], messages[i]));
        }
    }

    [Fact]
    public void TestVerifyDataFalse() {
        for(int i = 0; i < types.Length; i++){
            MessageAuthCode mac;
            if(types[i].ivlen != -1){
                mac = new MessageAuthCode(types[i], keys[i], IVs[i]);
            }
            else{
                mac = new MessageAuthCode(types[i], keys[i]);
            }
            assertFalse("MACType: "+types[i].Name(), mac.VerifyData(falseMacs[i], messages[i]));
        }
    }

    [Fact]
    public void TestVerifyDataNullInput1() {
        for(int i = 0; i < types.Length; i++){
            MessageAuthCode mac;
            if(types[i].ivlen != -1){
                mac = new MessageAuthCode(types[i], keys[i], IVs[i]);
            }
            else{
                mac = new MessageAuthCode(types[i], keys[i]);
            }
            byte[] nullArray = null;
            assertFalse("MACType: "+types[i].Name(), mac.VerifyData(nullArray, messages[i]));
        }
    }

    [Fact]
    public void TestVerifyDataNullInput2() {
        for(int i = 0; i < types.Length; i++){
            MessageAuthCode mac;
            if(types[i].ivlen != -1){
                mac = new MessageAuthCode(types[i], keys[i], IVs[i]);
            }
            else{
                mac = new MessageAuthCode(types[i], keys[i]);
            }
            bool throwNull = false;
            byte[] nullArray = null;
            try{
                mac.VerifyData(trueMacs[i], nullArray);
            }catch(NullReferenceException e){
                throwNull = true;
            }
            assertTrue("MACType: "+types[i].Name(), throwNull);
        }
    }

    [Fact]
    public void TestGetKey() {
        for(int i = 0; i < types.Length; i++){
            MessageAuthCode mac;
            if(types[i].ivlen != -1){
                mac = new MessageAuthCode(types[i], keys[i], IVs[i]);
            }
            else{
                mac = new MessageAuthCode(types[i], keys[i]);
            }
            assertArrayEquals("MACType: "+types[i].Name(), mac.GetKey().GetEncoded(), keys[i]);
        }
    }

    [Fact]
    public void TestGetIV() {
        MessageAuthCode mac = new MessageAuthCode(types[3], keys[3], IVs[3]);
        assertArrayEquals(mac.GetIv().GetIV(), IVs[3].GetIV());
    }

    [Fact] /* expected: UnsupportedTypeException */
    public void TestGetIVUnsupportedTypeException() {
		JavaExceptions.Expect("UnsupportedTypeException", () => {
        MessageAuthCode mac = new MessageAuthCode(types[0], keys[0]);
        mac.GetIv();
    });
	}

    [Fact]
    public void TestSetIVIvParameterSpec() {
        MessageAuthCode mac = new MessageAuthCode(types[3], keys[3], IVs[3]);
        mac.GenIV();
        mac.SetIV(IVs[3]);
        assertArrayEquals(IVs[3].GetIV(), mac.GetIv().GetIV());
    }

    [Fact] /* expected: InvalidAlgorithmParameterException */
    public void TestSetIVIvParameterSpecNullInput() {
		JavaExceptions.Expect("InvalidAlgorithmParameterException", () => {
        IvParameterSpec nullInput = null;
        MessageAuthCode mac = new MessageAuthCode(types[3], keys[3], IVs[3]);
        mac.SetIV(nullInput);
    });
	}

    [Fact] /* expected: UnsupportedTypeException */
    public void TestSetIVIvParameterSpecUnsupportedTypeException() {
		JavaExceptions.Expect("UnsupportedTypeException", () => {
        MessageAuthCode mac = new MessageAuthCode(types[0], keys[0]);
        mac.SetIV(IVs[1]);
    });
	}

    [Fact]
    public void TestGenIV() {
        MessageAuthCode mac = new MessageAuthCode(types[3], keys[3], IVs[3]);
        assertNotNull(mac.GenIV());
    }

    [Fact]
    public void TestGenIVLength() {
        MessageAuthCode mac = new MessageAuthCode(types[3], keys[3], IVs[3]);
        assertEquals(mac.GenIV().GetIV().Length, types[3].ivlen);
    }

    [Fact] /* expected: UnsupportedTypeException */
    public void TestGenIVUnsupportedTypeException() {
		JavaExceptions.Expect("UnsupportedTypeException", () => {
        MessageAuthCode mac = new MessageAuthCode(types[0], keys[0]);
        mac.GenIV();
    });
	}
}
