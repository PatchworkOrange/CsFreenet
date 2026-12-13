using System.Numerics;
using System.Text;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Tests;
using Freenet.Support;
using Freenet.Crypt;
using Freenet.Crypt.Ciphers;
using MessageDigest = Freenet.Compat.MessageDigest;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Crypt.Tests;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public class HashTest {
	static private byte[] helloWorld = Java.GetUtf8Bytes("hello world");
	static private byte[] nullArray = null;
	static private HashType[] types = new HashType[] {HashType.MD5, HashType.ED2K, HashType.SHA1, 
	    HashType.TTH, HashType.SHA256, HashType.SHA384, HashType.SHA512};
	static private string[] trueHashes = new string[] {
		"5eb63bbbe01eeed093cb22bb8f5acdc3",
		"aa010fbc1d14c795d86ef98c95479d17",
		"2aae6c35c94fcfb415dbe95f408b9ce91ee846ed",
		"ca1158e471d147bb714a6b1b8a537ff756f7abe1b63dc11d",
		"b94d27b9934d3e08a52e52d7da7dabfac484efe37a5380ee9088f7ace2efcde9",
		"fdbd8e75a67f29f701a4e040385e2e23986303ea10239211af907fcbb83578b3"
		+ "e417cb71ce646efd0819dd8c088de1bd",
		"309ecc489c12d6eb4cc40f50c902f2b4d0ed77ee511a7c7a9bcd3ca86d4cd86f"
		+ "989dd35bc5ff499670da34255b45b0cfd830e81f605dcf7dc5542e93ae9cd76f"
	};
	static private string[] falseHashes = new string[] {
		"aa010fbc1d14c795d86ef98c95479d17",
		"5eb63bbbe01eeed093cb22bb8f5acdc3",
		"309ecc489c12d6eb4cc40f50c902f2b4d0ed77ee",
		"2aae6c35c94fcfb415dbe95f408b9ce91ee846edb63dc11d",
		"ca1158e471d147bb714a6b1b8a537ff756f7abe1b63dc11d9088f7ace2efcde9",
		"b94d27b9934d3e08a52e52d7da7dabfac484efe37a5380ee9088f7ace2efcde9e417cb71ce646efd0819dd8c08"
		+ "8de1bd",
		"fdbd8e75a67f29f701a4e040385e2e23986303ea10239211af907fcbb83578b3e417cb71ce646efd0819dd8c08"
		+ "8de1bdd830e81f605dcf7dc5542e93ae9cd76f"
	};
	
	[Fact]
	// This also tests addBytes(byte[]...) and getHash()
	public void TestGetHashByteArrayArray() {
		for(int i = 0; i < types.Length; i++){
			Hash hash = new Hash(types[i]);
			byte[] abcResult = hash.GenHash(helloWorld);
			byte[] expectedABCResult = Hex.Decode(trueHashes[i]);
			assertArrayEquals("HashType: "+types[i].Name(), abcResult, expectedABCResult);
		}
	}

	[Fact]
	// This also tests addBytes(byte[]...) and getHash()
	public void TestGetHashByteArrayArrayReset() {
		for(int i = 0; i < types.Length; i++){
			Hash hash = new Hash(types[i]);
			byte[] abcResult = hash.GenHash(helloWorld);
			byte[] abcResult2 = hash.GenHash(helloWorld);
			assertArrayEquals("HashType: "+types[i].Name(), abcResult, abcResult2);
		}
	}


	[Fact]
	// This also tests addBytes(byte[]...) and getHash()
	public void TestGetHashByteArrayArraySameAsMessageDigest() {
		for(int i = 0; i < types.Length; i++){
			Hash hash = new Hash(types[i]);
			MessageDigest md = types[i].Get();
			byte[] mdResult = md.Digest(helloWorld);
			byte[] hashResult = hash.GenHash(helloWorld);
			assertArrayEquals("HashType: "+types[i].Name(), mdResult, hashResult);
		}
	}

	[Fact]
	// This also tests addBytes(byte[]...) and getHash()
	public void TestGetHashByteArrayArrayNullInput() {
		for(int i = 0; i < types.Length; i++){
			Hash hash = new Hash(types[i]);
			
			bool throwNull = false;
			try{
				hash.GenHash(nullArray);
			}catch(NullReferenceException e){
				throwNull = true;
			}
			assertTrue("HashType: "+types[i].Name(), throwNull);
		}
	}

	[Fact]
	// This also tests addBytes(byte[]...)
	public void TestGetHashByteArrayArrayNullMatrixElementInput() {
		for(int i = 0; i < types.Length; i++){
			Hash hash = new Hash(types[i]);
			bool throwNulls = false;
			byte[][] nullMatrix = new byte[][] {helloWorld, null};
			try{
				hash.GenHash(nullMatrix);
			}catch(NullReferenceException e){
				throwNulls = true;
			}
			assertTrue("HashType: "+types[i].Name(), throwNulls);
		}
	}

	[Fact]
	// tests getHashResult() as well
	public void TestGetHashResultHashResultByteArray() {
		for(int i = 0; i < types.Length; i++){
			HashResult hash2 = new HashResult(types[i], Hex.Decode(trueHashes[i]));
			Hash hash = new Hash(types[i]);
			HashResult hash1 = hash.GenHashResult(helloWorld);
			assertTrue("HashType: "+types[i].Name(), Hash.Verify(hash1, hash2));
		}
	}

	[Fact]
	public void TestGetHashHex(){
		for(int i = 0; i < types.Length; i++){
			Hash hash = new Hash(types[i]);
			hash.AddBytes(helloWorld);
			string hexHash = hash.GenHexHash();
			assertEquals("HashType: "+types[i].Name(), trueHashes[i], hexHash);
		}
	}

	[Fact]
	public void TestAddByteByte(){
		for(int i = 0; i < types.Length; i++){
			Hash hash = new Hash(types[i]);

			for (int j = 0; j < helloWorld.Length; j++){
				hash.AddByte(helloWorld[j]);
			}
			assertArrayEquals("HashType: "+types[i].Name(), 
			        Hex.Decode(trueHashes[i]), hash.GenHash());	
		}
	}

	[Fact]
	public void TestAddByteByteNullInput(){
		for(int i = 0; i < types.Length; i++){
			Hash hash = new Hash(types[i]);
			bool throwNull = false;
			object nullByte = null; // Java: Byte nullByte = null, unboxed below
			try{
				hash.AddByte((byte)nullByte);
			}catch(NullReferenceException e){
				throwNull = true;
			}
			assertTrue("HashType: "+types[i].Name(), throwNull);
		}
	}

	[Fact]
	public void TestAddBytesByteBuffer(){
		for(int i = 0; i < types.Length; i++){
			ByteBuffer byteBuffer = ByteBuffer.Wrap(helloWorld);
			Hash hash = new Hash(types[i]); 
			hash.AddBytes(byteBuffer);
			assertArrayEquals("HashType: "+types[i].Name(), 
			        Hex.Decode(trueHashes[i]), hash.GenHash());
		}
	}

	[Fact]
	public void TestAddBytesByteBufferNullInput(){
		for(int i = 0; i < types.Length; i++){
			Hash hash = new Hash(types[i]); 
			bool throwNull = false;
			ByteBuffer nullBuffer = null;
			try{
				hash.AddBytes(nullBuffer);
			}catch(NullReferenceException e){
				throwNull = true;
			}
			assertTrue("HashType: "+types[i].Name(), throwNull);
		}
	}

	[Fact]
	public void TestAddByteByteArrayIntInt(){
		for(int i = 0; i < types.Length; i++){
			Hash hash = new Hash(types[i]);
			hash.AddBytes(helloWorld, 0, helloWorld.Length/2);
			hash.AddBytes(helloWorld, helloWorld.Length/2, helloWorld.Length-helloWorld.Length/2);
			assertArrayEquals("HashType: "+types[i].Name(), 
			        Hex.Decode(trueHashes[i]), hash.GenHash());	
		}
	}

	[Fact]
	public void TestAddByteByteArrayIntIntNullInput(){
		for(int i = 0; i < types.Length; i++){
			Hash hash = new Hash(types[i]);
			bool throwNull = false;
			byte[] nullArray = null;
			try{
				hash.AddBytes(nullArray, 0, helloWorld.Length);
			}catch(ArgumentException e){
				throwNull = true;
			}
			assertTrue("HashType: "+types[i].Name(), throwNull);
		}
	}

	[Fact]
	public void TestAddByteByteArrayIntIntOffsetOutOfBounds(){
		for(int i = 0; i < types.Length; i++){
			Hash hash = new Hash(types[i]);
			bool throwOutOfBounds = false;
			try{
				hash.AddBytes(helloWorld, -3, helloWorld.Length-3);
			}catch(IndexOutOfRangeException e){
				throwOutOfBounds = true;
			}
			assertTrue("HashType: "+types[i].Name(), throwOutOfBounds);
		}
	}

	[Fact]
	public void TestAddByteByteArrayIntIntLengthOutOfBounds(){
		for(int i = 0; i < types.Length; i++){
			Hash hash = new Hash(types[i]);
			bool throwOutOfBounds = false;
			try{
				hash.AddBytes(helloWorld, 0, helloWorld.Length+3);
			}catch(ArgumentException e){
				throwOutOfBounds = true;
			}
			assertTrue("HashType: "+types[i].Name(), throwOutOfBounds);
		}
	}

	[Fact]
	public void TestVerifyByteArrayByteArray() {
		for(int i = 0; i < types.Length; i++){
			Hash hash = new Hash(types[i]);
			assertTrue("HashType: "+types[i].Name(), 
			        hash.Verify(Hex.Decode(trueHashes[i]), helloWorld));
		}
	}

	[Fact]
	public void TestVerifyByteArrayByteArrayFalse() {
		for(int i = 0; i < types.Length; i++){
			Hash hash = new Hash(types[i]);
			assertFalse("HashType: "+types[i].Name(), 
			        hash.Verify(Hex.Decode(falseHashes[i]), helloWorld));
		}
	}

	[Fact]
	public void TestVerifyByteArrayByteArrayWrongSizeMac() {
		for(int i = 0; i < types.Length; i++){
			Hash hash = new Hash(types[i]);
			
			assertFalse("HashType: "+types[i].Name(), hash.Verify(helloWorld, helloWorld));
		}
	}

	[Fact]
	public void TestVerifyByteArrayByteArrayNullInputPos1() {
		for(int i = 0; i < types.Length; i++){
			Hash hash = new Hash(types[i]);
			bool throwResult = false;
            bool valid = true;
			try{
				valid = hash.Verify(nullArray, helloWorld);
			}catch(NullReferenceException e){
				throwResult = true;
			}
			assertTrue("HashType: "+types[i].Name(), throwResult || !valid);
		}
	}

	[Fact]
	public void TestVerifyByteArrayByteArrayNullInputPos2() {
		for(int i = 0; i < types.Length; i++){
			Hash hash = new Hash(types[i]);
			bool throwResult = false;
			try{
				hash.Verify(helloWorld, nullArray);
			}catch(NullReferenceException e){
				throwResult = true;
			}
			assertTrue("HashType: "+types[i].Name(), throwResult);
		}
	}

	[Fact]
	public void TestVerifyHashResultByteArray() {
		for(int i = 0; i < types.Length; i++){
			byte[] hash1 = helloWorld;
			HashResult hashResult = new HashResult(types[i], Hex.Decode(trueHashes[i]));

			assertTrue("HashType: "+types[i].Name(), Hash.Verify(hashResult, hash1));
		}
	}

	[Fact]
	public void TestVerifyHashResultByteArrayFalse() {
		for(int i = 0; i < types.Length; i++){
			byte[] hash1 = helloWorld;
			HashResult hashResult = new HashResult(types[i], Hex.Decode(falseHashes[i]));

			assertFalse("HashType: "+types[i].Name(), Hash.Verify(hashResult, hash1));
		}
	}

	[Fact]
	public void TestVerifyHashResultByteArrayWrongSizeMac() {
		for(int i = 0; i < types.Length; i++){
			byte[] hash1 = helloWorld;
			HashResult hashResult = new HashResult(types[i], hash1, true);

			assertFalse("HashType: "+types[i].Name(), Hash.Verify(hashResult, hash1));
		}
	}

	[Fact]
	public void TestVerifyHashResultByteArrayNullInputPos1() {
		for(int i = 0; i < types.Length; i++){
			byte[] hashResult = Hex.Decode(trueHashes[i]);
			bool throwResult = false;
			HashResult nullResult = null;
			try{
				Hash.Verify(nullResult, hashResult);
			}catch(NullReferenceException e){
				throwResult = true;
			}
			assertTrue("HashType: "+types[i].Name(), throwResult);
		}
	}

	[Fact]
	public void TestVerifyHashResultByteArrayNullInputPos2() {
		for(int i = 0; i < types.Length; i++){
			HashResult hash1 = new HashResult(types[i], Hex.Decode(trueHashes[i]));
			bool throwResult = false;
			try{
				Hash.Verify(hash1, nullArray);
			}catch(NullReferenceException e){
				throwResult = true;
			}
			assertTrue("HashType: "+types[i].Name(), throwResult);
		}
	}

	[Fact]
	public void TestVerifyHashResultHashResult() {
		for(int i = 0; i < types.Length; i++){
			HashResult hash = new HashResult(types[i], Hex.Decode(trueHashes[i]));

			assertTrue("HashType: "+types[i].Name(), Hash.Verify(hash, hash));
		}
	}

	[Fact]
	public void TestVerifyHashResultHashResultFalse() {
		for(int i = 0; i < types.Length; i++){
			HashResult hash1 = new HashResult(types[i], Hex.Decode(trueHashes[i]));
			HashResult hash2 = new HashResult(types[i], Hex.Decode(falseHashes[i]));

			assertFalse("HashType: "+types[i].Name(), Hash.Verify(hash1, hash2));
		}
	}

	[Fact]
	public void TestVerifyHashResultHashResultNullInputPos1() {
		for(int i = 0; i < types.Length; i++){
			HashResult hash = new HashResult(types[i], Hex.Decode(trueHashes[i]));
			bool throwResult = false;
			HashResult nullResult = null;
			try{
				Hash.Verify(nullResult, hash);
			}catch(NullReferenceException e){
				throwResult = true;
			}
			assertTrue("HashType: "+types[i].Name(), throwResult);
		}
	}

	[Fact]
	public void TestVerifyHashResultHashResultNullInputPos2() {
		for(int i = 0; i < types.Length; i++){
			HashResult hash = new HashResult(types[i], Hex.Decode(trueHashes[i]));
			HashResult nullResult = null;

			assertFalse("HashType: "+types[i].Name(), Hash.Verify(hash, nullResult));
		}
	}
}
