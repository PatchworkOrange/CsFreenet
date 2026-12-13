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
public class CryptByteBufferTest {
    private static CryptByteBufferType[] cipherTypes = CryptByteBufferType.Values();

    private static string ivPlainText = "6bc1bee22e409f96e93d7e117393172a"
            + "ae2d8a571e03ac9c9eb76fac45af8e5130c81c46a35ce411e5fbc1191a0a52ef"
            + "f69f2445df4f9b17ad2b417be66c3710";

    private static string[] plainText = new string[] { "0123456789abcdef1123456789abcdef2123456789abcdef3123456789abcdef",
        "0123456789abcdef1123456789abcdef", 
        ivPlainText, ivPlainText, ivPlainText, ivPlainText};

    private static byte[][] keys = new byte[][] { Hex.Decode("deadbeefcafebabe0123456789abcdefcafebabedeadbeefcafebabe01234567"),
        Hex.Decode("deadbeefcafebabe0123456789abcdefcafebabedeadbeefcafebabe01234567"),
        Hex.Decode("603deb1015ca71be2b73aef0857d77811f352c073b6108d72d9810a30914dff4"),
        Hex.Decode("603deb1015ca71be2b73aef0857d77811f352c073b6108d72d9810a30914dff4"),
        Hex.Decode("8c123cffb0297a71ae8388109a6527dd"),
        Hex.Decode("a63add96a3d5975e2dad2f904ff584a32920e8aa54263254161362d1fb785790")};
    private static byte[][] ivs = new byte[][] { null,
        null,
        Hex.Decode("f0f1f2f3f4f5f6f7f8f9fafbfcfdfefff0f1f2f3f4f5f6f7f8f9fafbfcfdfeff"),
        Hex.Decode("f0f1f2f3f4f5f6f7f8f9fafbfcfdfeff"),
        Hex.Decode("73c3c8df749084bb"),
        Hex.Decode("7b471cf26ee479fb")};

    static CryptByteBufferTest() {
    }

    [Fact]
    public void TestSuccessfulRoundTripByteArray() {
        for(int i = 0; i < cipherTypes.Length; i++){
            CryptByteBufferType type = cipherTypes[i];
            CryptByteBuffer crypt;

            if(ivs[i] == null){
                crypt = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
            }
            byte[] decipheredtext = crypt.DecryptCopy(crypt.EncryptCopy(Hex.Decode(plainText[i])));
            assertArrayEquals("CryptByteBufferType: "+type.Name(), 
                    Hex.Decode(plainText[i]), decipheredtext);
        }
    }
    
    [Fact]
    public void TestRoundOneByte() {
        for(int i = 0; i < cipherTypes.Length; i++){
            CryptByteBufferType type = cipherTypes[i];
            CryptByteBuffer crypt1;
            CryptByteBuffer crypt2;
            
            if(!type.isStreamCipher) continue;

            if(ivs[i] == null){
                crypt1 = new CryptByteBuffer(type, keys[i]);
                crypt2 = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt1 = new CryptByteBuffer(type, keys[i], ivs[i]);
                crypt2 = new CryptByteBuffer(type, keys[i], ivs[i]);
            }
            
            byte[] origPlaintext = Hex.Decode(plainText[i]);
            byte[] origCiphertext = crypt1.EncryptCopy(origPlaintext);
            // Now encrypt one byte at a time.
            byte[] buf = JavaArrays.Clone(origPlaintext);
            for(int j=0;j<buf.Length;j++) {
                crypt2.Encrypt(buf, j, 1);
                string message = "Encrypted bytes in position " + j + " do not match.";
                assertEquals(message, buf[j], origCiphertext[j]);
            }
            for(int j=0;j<buf.Length;j++) {
                crypt2.Decrypt(buf, j, 1);
                string message = "Decrypted bytes in position " + j + " do not match.";
                assertEquals(message, buf[j], origPlaintext[j]);
            }
        }            
    }

    [Fact]
    public void TestRoundRandomLengthBytes() {
        JavaRandom random = new JavaRandom(0xAAAAAAAA);
        for(int i = 0; i < cipherTypes.Length; i++){
            CryptByteBufferType type = cipherTypes[i];
            CryptByteBuffer crypt1;
            CryptByteBuffer crypt2;
            
            if(!type.isStreamCipher) continue;

            if(ivs[i] == null){
                crypt1 = new CryptByteBuffer(type, keys[i]);
                crypt2 = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt1 = new CryptByteBuffer(type, keys[i], ivs[i]);
                crypt2 = new CryptByteBuffer(type, keys[i], ivs[i]);
            }
            
            byte[] origPlaintext = Hex.Decode(plainText[i]);
            byte[] origCiphertext = crypt1.EncryptCopy(origPlaintext);
            
            // Now encrypt one byte at a time.
            byte[] buf = JavaArrays.Clone(origPlaintext);
            int j=0;
            while(j < buf.Length) {
                int r = buf.Length - j;
                int copy = 1 + (r == 1 ? 0 : random.NextInt(r-1));
                crypt2.Encrypt(buf, j, copy);
                j += copy;
            }
            assertArrayEquals(buf, origCiphertext);
            j = 0;
            while(j < buf.Length) {
                int r = buf.Length - j;
                int copy = 1 + (r == 1 ? 0 : random.NextInt(r-1));
                crypt2.Decrypt(buf, j, copy);
                j += copy;
            }
            assertArrayEquals(buf, origPlaintext);
        }            
    }

    [Fact]
    public void TestSuccessfulRoundTripInPlace() {
        for(int i = 0; i < cipherTypes.Length; i++){
            CryptByteBufferType type = cipherTypes[i];
            CryptByteBuffer crypt;

            if(ivs[i] == null){
                crypt = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
            }
            byte[] buffer = Hex.Decode(plainText[i]);
            byte[] plaintextCopy = JavaArrays.Clone(buffer);
            crypt.Encrypt(buffer, 0, buffer.Length);
            assertThat(buffer, not(equalTo(plaintextCopy)));
            crypt.Decrypt(buffer, 0, buffer.Length);
            assertThat("CryptByteBufferType: "+type.Name(),
                    plaintextCopy, equalTo(buffer));
        }
    }

    [Fact]
    public void TestSuccessfulRoundTripInPlaceOffset() {
        int header = 5;
        int footer = 5;
        for(int i = 0; i < cipherTypes.Length; i++){
            CryptByteBufferType type = cipherTypes[i];
            CryptByteBuffer crypt;

            if(ivs[i] == null){
                crypt = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
            }
            byte[] originalPlaintext = Hex.Decode(plainText[i]);
            byte[] buffer = new byte[header+originalPlaintext.Length+footer];
            byte[] copyBuffer = JavaArrays.Clone(buffer);
            Array.Copy(originalPlaintext, 0, buffer, header, originalPlaintext.Length);
            crypt.Encrypt(buffer, footer, originalPlaintext.Length);
            assertThat(buffer, not(equalTo(copyBuffer)));
            crypt.Decrypt(buffer, footer, originalPlaintext.Length);
            assertArrayEquals("CryptByteBufferType: "+type.Name(), 
                    originalPlaintext, JavaArrays.CopyOfRange(buffer, footer, footer+originalPlaintext.Length));
        }
    }

    [Fact]
    public void TestSuccessfulRoundTripOutOfPlaceOffset() {
        int inHeader = 5;
        int inFooter = 5;
        int outHeader = 33;
        int outFooter = 33;
        for(int i = 0; i < cipherTypes.Length; i++){
            CryptByteBufferType type = cipherTypes[i];
            CryptByteBuffer crypt;

            if(ivs[i] == null){
                crypt = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
            }
            byte[] originalPlaintext = Hex.Decode(plainText[i]);
            byte[] buffer = new byte[inHeader+originalPlaintext.Length+inFooter];
            Array.Copy(originalPlaintext, 0, buffer, inHeader, originalPlaintext.Length);
            byte[] copyBuffer = JavaArrays.Clone(buffer);
            
            byte[] outBuffer = new byte[outHeader + originalPlaintext.Length + outFooter];
            crypt.Encrypt(buffer, inFooter, originalPlaintext.Length, outBuffer, outHeader);
            assertThat(buffer, equalTo(copyBuffer));
            copyBuffer = JavaArrays.Clone(outBuffer);
            crypt.Decrypt(outBuffer, outHeader, originalPlaintext.Length, buffer, inFooter);
            assertThat(copyBuffer, equalTo(outBuffer));
            
            assertArrayEquals("CryptByteBufferType: "+type.Name(), 
                    originalPlaintext, JavaArrays.CopyOfRange(buffer, inFooter, inFooter+originalPlaintext.Length));
        }
    }

    [Fact]
    public void TestSuccessfulRoundTripByteArrayReset() {
            for(int i = 0; i < cipherTypes.Length; i++){
                CryptByteBufferType type = cipherTypes[i];
                CryptByteBuffer crypt;
                byte[] originalData = Hex.Decode(plainText[i]);
                int len = originalData.Length;
                ByteBuffer plain = ByteBuffer.Wrap(originalData);
                if(ivs[i] == null){
                    crypt = new CryptByteBuffer(type, keys[i]);
                } else {
                    crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
                }
                ByteBuffer ciphertext1 = crypt.EncryptCopy(plain);
                ByteBuffer ciphertext2 = crypt.EncryptCopy(plain);
                ByteBuffer ciphertext3 = crypt.EncryptCopy(plain);
                assertEquals(ciphertext1.Capacity(), len);
                assertEquals(ciphertext2.Capacity(), len);
                assertEquals(ciphertext3.Capacity(), len);
                assertEquals(ciphertext1.Remaining(), len);
                assertEquals(ciphertext2.Remaining(), len);
                assertEquals(ciphertext3.Remaining(), len);
                
                if(type.isStreamCipher) {
                    // Once we have initialised the cipher, it is treated as a stream.
                    // Repeated encryption of the same data will return different ciphertext, 
                    // as it is treated as a later point in the stream.
                    assertThat(ciphertext1, not(equalTo(ciphertext2)));
                    assertThat(ciphertext1, not(equalTo(ciphertext3)));
                    assertThat(ciphertext2, not(equalTo(ciphertext3)));
                }
                
                ByteBuffer decipheredtext1 = crypt.DecryptCopy(ciphertext1);
                ByteBuffer decipheredtext2 = crypt.DecryptCopy(ciphertext2);
                ByteBuffer decipheredtext3 = crypt.DecryptCopy(ciphertext3);
                assertThat("CryptByteBufferType: "+type.Name(), plain, equalTo(decipheredtext1));
                assertThat("CryptByteBufferType: "+type.Name(), plain, equalTo(decipheredtext2));
                assertThat("CryptByteBufferType: "+type.Name(), plain, equalTo(decipheredtext3));
            }
    }

    [Fact]
    public void TestEncryptWrapByteBuffer() {
        int header = 5;
        int footer = 5;
        for(int i = 0; i < cipherTypes.Length; i++){
            CryptByteBufferType type = cipherTypes[i];
            CryptByteBuffer crypt, crypt2;
            byte[] origPlaintext = Hex.Decode(plainText[i]);
            byte[] buf = new byte[origPlaintext.Length+header+footer];
            Array.Copy(origPlaintext, 0, buf, header, origPlaintext.Length);
            byte[] cloneBuf = JavaArrays.Clone(buf);
            if(ivs[i] == null){
                crypt = new CryptByteBuffer(type, keys[i]);
                crypt2 = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
                crypt2 = new CryptByteBuffer(type, keys[i], ivs[i]);
            }
            ByteBuffer plaintext = ByteBuffer.Wrap(buf, header, origPlaintext.Length);
            ByteBuffer ciphertext = crypt.EncryptCopy(plaintext);
            assertThat(buf, equalTo(cloneBuf)); // Plaintext not modified.
            assertEquals(ciphertext.Remaining(), origPlaintext.Length);
            byte[] altCiphertext = crypt2.EncryptCopy(origPlaintext);
            byte[] ciphertextBytes = new byte[origPlaintext.Length];
            ciphertext.Get(ciphertextBytes);
            ciphertext.Position(0);
            assertThat(altCiphertext, equalTo(ciphertextBytes));
            ByteBuffer deciphered = crypt.DecryptCopy(ciphertext);
            assertThat(deciphered, equalTo(plaintext));
            byte[] data = new byte[origPlaintext.Length];
            deciphered.Get(data);
            assertThat(data, equalTo(origPlaintext));
        }
    }
    
    [Fact]
    public void TestEncryptByteBufferToByteBuffer() {
        int header = 5;
        int footer = 5;
        for(int i = 0; i < cipherTypes.Length; i++){
            CryptByteBufferType type = cipherTypes[i];
            CryptByteBuffer crypt;
            byte[] origPlaintext = Hex.Decode(plainText[i]);
            byte[] buf = new byte[origPlaintext.Length+header+footer];
            Array.Copy(origPlaintext, 0, buf, header, origPlaintext.Length);
            byte[] cloneBuf = JavaArrays.Clone(buf);
            if(ivs[i] == null){
                crypt = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
            }
            ByteBuffer plaintext = ByteBuffer.Wrap(buf, header, origPlaintext.Length);
            byte[] ciphertextBuf = new byte[origPlaintext.Length+header+footer];
            byte[] copyCiphertextBuf = JavaArrays.Clone(ciphertextBuf);
            ByteBuffer ciphertext = ByteBuffer.Wrap(ciphertextBuf, header, origPlaintext.Length);
            crypt.Encrypt(plaintext, ciphertext);
            assertEquals(plaintext.Position(), header+origPlaintext.Length);
            assertEquals(ciphertext.Position(), header+origPlaintext.Length);
            assertThat(buf, equalTo(cloneBuf)); // Plaintext not modified.
            plaintext.Position(header);
            ciphertext.Position(header);
            assertThat(ciphertextBuf, not(equalTo(copyCiphertextBuf)));
            Array.Fill(buf, unchecked((byte)(0)));
            assertThat(buf, not(equalTo(cloneBuf)));
            crypt.Decrypt(ciphertext, plaintext);
            assertThat(buf, equalTo(cloneBuf));
        }
    }

    [Fact]
    public void TestEncryptByteBufferToByteBufferDirect() {
        for(int i = 0; i < cipherTypes.Length; i++){
            CryptByteBufferType type = cipherTypes[i];
            CryptByteBuffer crypt;
            byte[] origPlaintext = Hex.Decode(plainText[i]);
            if(ivs[i] == null){
                crypt = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
            }
            ByteBuffer plaintext = ByteBuffer.AllocateDirect(origPlaintext.Length);
            plaintext.Put(origPlaintext);
            plaintext.Position(0);
            ByteBuffer ciphertext = ByteBuffer.AllocateDirect(origPlaintext.Length);
            crypt.Encrypt(plaintext, ciphertext);
            assertEquals(plaintext.Position(), origPlaintext.Length);
            assertEquals(ciphertext.Position(), origPlaintext.Length);
            plaintext.Position(0);
            ciphertext.Position(0);
            byte[] ciphertextCopy = new byte[origPlaintext.Length];
            ciphertext.Get(ciphertextCopy);
            ciphertext.Position(0);
            assertFalse(JavaArrays.Equals(origPlaintext, ciphertextCopy));
            crypt.Decrypt(ciphertext, plaintext);
            assertEquals(plaintext.Position(), origPlaintext.Length);
            assertEquals(ciphertext.Position(), origPlaintext.Length);
            assertEquals(plaintext, ciphertext);
            plaintext.Position(0);
            byte[] finalPlaintext = new byte[origPlaintext.Length];
            plaintext.Get(finalPlaintext);
            assertArrayEquals(finalPlaintext, origPlaintext);
        }
    }

    [Fact]
    public void TestDecryptWrapByteBuffer() {
        int header = 5;
        int footer = 5;
        for(int i = 0; i < cipherTypes.Length; i++){
            CryptByteBufferType type = cipherTypes[i];
            CryptByteBuffer crypt;
            byte[] origPlaintext = Hex.Decode(plainText[i]);
            byte[] buf = JavaArrays.Clone(origPlaintext);
            if(ivs[i] == null){
                crypt = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
            }
            ByteBuffer plaintext = ByteBuffer.Wrap(buf);
            ByteBuffer ciphertext = crypt.EncryptCopy(plaintext);
            assertThat(buf, equalTo(origPlaintext)); // Plaintext not modified.
            assertEquals(ciphertext.Remaining(), origPlaintext.Length);
            byte[] decryptBuf = new byte[header+origPlaintext.Length+footer];
            ciphertext.Get(decryptBuf, header, origPlaintext.Length);
            byte[] copyOfDecryptBuf = JavaArrays.Clone(decryptBuf);
            ByteBuffer toDecipher = ByteBuffer.Wrap(decryptBuf, header, origPlaintext.Length);
            ByteBuffer deciphered = crypt.DecryptCopy(toDecipher);
            assertThat(decryptBuf, equalTo(copyOfDecryptBuf));
            assertThat(deciphered, equalTo(plaintext));
            byte[] data = new byte[origPlaintext.Length];
            deciphered.Get(data);
            assertThat(data, equalTo(origPlaintext));
        }
    }

    [Fact]
    public void TestEncryptDirectByteBuffer() {
        for(int i = 0; i < cipherTypes.Length; i++){
            CryptByteBufferType type = cipherTypes[i];
            CryptByteBuffer crypt;
            byte[] origPlaintext = Hex.Decode(plainText[i]);
            ByteBuffer plaintext = ByteBuffer.AllocateDirect(origPlaintext.Length);
            plaintext.Clear();
            plaintext.Put(origPlaintext);
            plaintext.Clear();
            if(ivs[i] == null){
                crypt = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
            }
            ByteBuffer ciphertext = crypt.EncryptCopy(plaintext);
            plaintext.Clear();
            byte[] copyPlaintext = new byte[origPlaintext.Length];
            plaintext.Get(copyPlaintext);
            assertThat(origPlaintext, equalTo(copyPlaintext)); // Plaintext not modified.
            plaintext.Clear();
            assertEquals(ciphertext.Remaining(), origPlaintext.Length);
            ByteBuffer deciphered = crypt.DecryptCopy(ciphertext);
            assertThat(deciphered, equalTo(plaintext));
            byte[] data = new byte[origPlaintext.Length];
            deciphered.Get(data);
            assertThat(data, equalTo(origPlaintext));
        }
    }

    [Fact]
    public void TestSuccessfulRoundTripByteArrayNewInstance() {
        for(int i = 0; i < cipherTypes.Length; i++){
            CryptByteBufferType type = cipherTypes[i];
            CryptByteBuffer crypt;
            byte[] plain = Hex.Decode(plainText[i]);
            if(ivs[i] == null){
                crypt = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
            }
            byte[] ciphertext = crypt.EncryptCopy(plain);
            byte[] ciphertext2 = crypt.EncryptCopy(plain);
            byte[] ciphertext3 = crypt.EncryptCopy(plain);
            
            if(type.isStreamCipher) {
                assertFalse(JavaArrays.Equals(ciphertext, ciphertext2));
                assertFalse(JavaArrays.Equals(ciphertext, ciphertext3));
                assertFalse(JavaArrays.Equals(ciphertext2, ciphertext3));
            }

            if(ivs[i] == null){
                crypt = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
            }
            byte[] decipheredtext = crypt.DecryptCopy(ciphertext);
            assertArrayEquals("CryptByteBufferType: "+type.Name(), plain, decipheredtext);
            decipheredtext = crypt.DecryptCopy(ciphertext2);
            assertArrayEquals("CryptByteBufferType2: "+type.Name(), plain, decipheredtext);
            decipheredtext = crypt.DecryptCopy(ciphertext3);
            assertArrayEquals("CryptByteBufferType3: "+type.Name(), plain, decipheredtext);
        }
    }

//    [Fact]
//    public void testSuccessfulRoundTripBitSet() {
//        for(int i = 0; i < cipherTypes.Length; i++){
//            CryptByteBufferType type = cipherTypes[i];
//            CryptByteBuffer crypt;
//            byte[] plain = Hex.Decode(plainText[i]);
//            if(ivs[i] == null){
//                crypt = new CryptByteBuffer(type, keys[i]);
//            } else {
//                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
//            }
//            BitSet plaintext = BitSet.ValueOf(plain);
//            BitSet ciphertext = crypt.Encrypt(plaintext);
//            BitSet decipheredtext = crypt.Decrypt(ciphertext);
//            assertTrue("CryptByteBufferType: "+type.Name(), plaintext.Equals(decipheredtext));
//        }
//    }

    [Fact]
    public void TestEncryptByteArrayNullInput() {
        for(int i = 0; i < cipherTypes.Length; i++){
            CryptByteBufferType type = cipherTypes[i];
            CryptByteBuffer crypt;
            if(ivs[i] == null){
                crypt = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
            }

            byte[] nullArray = null;
            try{
                crypt.EncryptCopy(nullArray);
                fail("CryptByteBufferType: "+type.Name()+": Expected NullReferenceException");
            }catch(NullReferenceException e){}
        }
    }

    // FIXME
//    [Fact]
//    public void testEncryptBitSetNullInput() {
//        for(int i = 0; i < cipherTypes.Length; i++){
//            CryptByteBufferType type = cipherTypes[i];
//            CryptByteBuffer crypt;
//            if(ivs[i] == null){
//                crypt = new CryptByteBuffer(type, keys[i]);
//            } else {
//                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
//            }
//
//            BitSet nullSet = null;
//            try{
//                crypt.Encrypt(nullSet);
//                fail("CryptByteBufferType: "+type.Name()+": Expected NullReferenceException");
//            }catch(NullReferenceException e){}
//        }
//    }

    [Fact]
    public void TestEncryptByteArrayIntIntNullInput() {
        for(int i = 0; i < cipherTypes.Length; i++){
            CryptByteBufferType type = cipherTypes[i];
            CryptByteBuffer crypt;
            if(ivs[i] == null){
                crypt = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
            }

            byte[] nullArray = null;
            try{
                crypt.EncryptCopy(nullArray, 0, plainText[i].Length);
                fail("CryptByteBufferType: "+type.Name()+": Expected ArgumentException or "
                        + "NullReferenceException");
            }catch(ArgumentException e) {
            }catch(NullReferenceException e){}
        } 
    }

    [Fact]
    public void TestEncryptByteArrayIntIntOffsetOutOfBounds() {
        for(int i = 0; i < cipherTypes.Length; i++){
            CryptByteBufferType type = cipherTypes[i];
            CryptByteBuffer crypt;
            if(ivs[i] == null){
                crypt = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
            }

            try{
                crypt.EncryptCopy(Hex.Decode(plainText[i]), -3, plainText[i].Length-3);
                fail("CryptByteBufferType: "+type.Name()+": Expected ArgumentException or "
                        + "IndexOutOfRangeException");
            }catch(ArgumentException e) {
            }catch(IndexOutOfRangeException e){
            }
        } 
    }

    [Fact]
    public void TestEncryptByteArrayIntIntLengthOutOfBounds() {
        for(int i = 0; i < cipherTypes.Length; i++){
            CryptByteBufferType type = cipherTypes[i];
            CryptByteBuffer crypt;
            if(ivs[i] == null){
                crypt = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
            }

            try{
                crypt.EncryptCopy(Hex.Decode(plainText[i]), 0, plainText[i].Length+3);
                fail("CryptByteBufferType: "+type.Name()+": Expected ArgumentException or "
                        + "IndexOutOfRangeException");
            }catch(ArgumentException e) {
            } catch(IndexOutOfRangeException e){}
        } 
    }

    [Fact]
    public void TestDecryptByteArrayNullInput() {
        for(int i = 0; i < cipherTypes.Length; i++){
            CryptByteBufferType type = cipherTypes[i];
            CryptByteBuffer crypt;
            if(ivs[i] == null){
                crypt = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
            }

            byte[] nullArray = null;
            try{
                crypt.DecryptCopy(nullArray);
                fail("CryptByteBufferType: "+type.Name()+": Expected NullReferenceException");
            }catch(NullReferenceException e){}
        }
    }

    // FIXME
//    [Fact]
//    public void testDecryptBitSetNullInput() {
//        for(int i = 0; i < cipherTypes.Length; i++){
//            CryptByteBufferType type = cipherTypes[i];
//            CryptByteBuffer crypt;
//            if(ivs[i] == null){
//                crypt = new CryptByteBuffer(type, keys[i]);
//            } else {
//                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
//            }
//
//            BitSet nullSet = null;
//            try{
//                crypt.Decrypt(nullSet);
//                fail("CryptByteBufferType: "+type.Name()+": Expected NullReferenceException");
//            }catch(NullReferenceException e){}
//        }
//    }

    [Fact]
    public void TestDecryptByteArrayIntIntNullInput() {
        for(int i = 0; i < cipherTypes.Length; i++){
            CryptByteBufferType type = cipherTypes[i];
            CryptByteBuffer crypt;
            if(ivs[i] == null){
                crypt = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
            }

            byte[] nullArray = null;
            try{
                crypt.DecryptCopy(nullArray, 0, plainText[i].Length);
                fail("CryptByteBufferType: "+type.Name()+": Expected ArgumentException or "
                        + "NullReferenceException");
            }catch(NullReferenceException e) {
            } catch(ArgumentException e){
            }
        } 
    }

    [Fact]
    public void TestDecryptByteArrayIntIntOffsetOutOfBounds() {
        for(int i = 0; i < cipherTypes.Length; i++){
            CryptByteBufferType type = cipherTypes[i];
            CryptByteBuffer crypt;
            if(ivs[i] == null){
                crypt = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
            }

            try{
                crypt.DecryptCopy(Hex.Decode(plainText[i]), -3, plainText[i].Length-3);
                fail("CryptByteBufferType: "+type.Name()+": Expected ArgumentException or "
                        + "IndexOutOfRangeException");
            }catch(ArgumentException e) {
            } catch (IndexOutOfRangeException e){
            }
        } 
    }

    [Fact]
    public void TestDecryptByteArrayIntIntLengthOutOfBounds() {
        for(int i = 0; i < cipherTypes.Length; i++){
            CryptByteBufferType type = cipherTypes[i];
            CryptByteBuffer crypt;
            if(ivs[i] == null){
                crypt = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
            }

            try{
                crypt.DecryptCopy(Hex.Decode(plainText[i]), 0, plainText[i].Length+3);
                fail("CryptByteBufferType: "+type.Name()+": Expected ArgumentException or "
                        + "IndexOutOfRangeException");
            }catch(ArgumentException e) {
            } catch (IndexOutOfRangeException e){
            }
        } 
    }

    [Fact]
    public void TestGetIV() {
        int i = 4;
        CryptByteBuffer crypt = new CryptByteBuffer(cipherTypes[i], keys[i], ivs[i]);
        assertArrayEquals(crypt.GetIV().GetIV(), ivs[i]);
    }

    [Fact]
    public void TestSetIVIvParameterSpec() {
        int i = 4;
        CryptByteBuffer crypt = new CryptByteBuffer(cipherTypes[i], keys[i], ivs[i]);
        crypt.GenIV();
        crypt.SetIV(new IvParameterSpec(ivs[i]));
        assertArrayEquals(ivs[i], crypt.GetIV().GetIV());
    }

    [Fact] 
    public void TestSetIVIvParameterSpecNullInput() {
        IvParameterSpec nullInput = null;
        int i = 4;
        CryptByteBuffer crypt = new CryptByteBuffer(cipherTypes[i], keys[i], ivs[i]);
        try{
            crypt.SetIV(nullInput);
            fail("Expected InvalidAlgorithmParameterException");
        } catch (InvalidAlgorithmParameterException e){}
    }

    [Fact] /* expected: UnsupportedTypeException */
    public void TestSetIVIvParameterSpecUnsupportedTypeException() {
		JavaExceptions.Expect("UnsupportedTypeException", () => {
        int i = 0;
        CryptByteBuffer crypt = new CryptByteBuffer(cipherTypes[i], keys[i]);
        crypt.SetIV(new IvParameterSpec(ivs[4]));
        fail("Expected UnsupportedTypeException");
    });
	}

    [Fact]
    public void TestGenIV() {
        int i = 4;
        CryptByteBuffer crypt = new CryptByteBuffer(cipherTypes[i], keys[i], ivs[i]);
        assertNotNull(crypt.GenIV());
    }

    [Fact]
    public void TestGenIVLength() {
        int i = 4;
        CryptByteBuffer crypt = new CryptByteBuffer(cipherTypes[i], keys[i], ivs[i]);
        assertEquals(crypt.GenIV().GetIV().Length, cipherTypes[i].ivSize.Value);
    }

    [Fact] /* expected: UnsupportedTypeException */
    public void TestGenIVUnsupportedTypeException() {
		JavaExceptions.Expect("UnsupportedTypeException", () => {
        int i = 1;
        CryptByteBuffer crypt = new CryptByteBuffer(cipherTypes[i], keys[i]);
        crypt.GenIV();
        fail("Expected UnsupportedTypeException");
    });
	}
    
    [Fact]
    public void TestOverlappingEncode() {
        for(int i = 0; i < cipherTypes.Length; i++){
            CryptByteBufferType type = cipherTypes[i];
            CryptByteBuffer crypt, crypt2;

            if(ivs[i] == null){
                crypt = new CryptByteBuffer(type, keys[i]);
                crypt2 = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
                crypt2 = new CryptByteBuffer(type, keys[i], ivs[i]);
            }
            byte[] originalPlaintext = Hex.Decode(plainText[i]);
            byte[] originalCiphertext = crypt2.EncryptCopy(originalPlaintext);
            byte[] buf = new byte[originalPlaintext.Length+1];
            Array.Copy(originalPlaintext, 0, buf, 0, originalPlaintext.Length);
            crypt.Encrypt(buf, 0, originalPlaintext.Length, buf, 1);
            assertArrayEquals(originalCiphertext, JavaArrays.CopyOfRange(buf, 1, buf.Length));
        }
    }

    [Fact]
    public void TestOverlappingDecode() {
        for(int i = 0; i < cipherTypes.Length; i++){
            CryptByteBufferType type = cipherTypes[i];
            CryptByteBuffer crypt, crypt2;

            if(ivs[i] == null){
                crypt = new CryptByteBuffer(type, keys[i]);
                crypt2 = new CryptByteBuffer(type, keys[i]);
            } else {
                crypt = new CryptByteBuffer(type, keys[i], ivs[i]);
                crypt2 = new CryptByteBuffer(type, keys[i], ivs[i]);
            }
            byte[] originalPlaintext = Hex.Decode(plainText[i]);
            byte[] originalCiphertext = crypt2.EncryptCopy(originalPlaintext);
            byte[] buf = new byte[originalPlaintext.Length+1];
            Array.Copy(originalCiphertext, 0, buf, 0, originalCiphertext.Length);
            crypt.Decrypt(buf, 0, originalCiphertext.Length, buf, 1);
            assertArrayEquals(originalPlaintext, JavaArrays.CopyOfRange(buf, 1, buf.Length));
        }
    }

}
