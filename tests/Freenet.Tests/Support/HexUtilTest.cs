using System.Numerics;
using System.Text;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Tests;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

/*
 * This program is free software; you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation; either version 2 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA 02111-1307, USA.
 */
/**
 * Test case for {@link freenet.support.HexUtil} class.
 * 
 * @author Alberto Bacchelli &lt;sback@freenetproject.org&gt;
 */
public class HexUtilTest {

	/**
	 * Test the bytesToHex(byte[]) method
	 * against every possible single byte value.
	 */
	[Fact]
	public void TestBytesToHex_byte() {
		byte[] methodByteArray = new byte[1];
		string expectedResult;
		for (int i = 255; i >= 0; i--) {
			methodByteArray[0] = (byte)i;
			/* int.toHexString works with int so it doesn't return always a two digit hex. 
			   For this reason we need the next "switch case". */
			expectedResult = (i <= 15?
					"0" + (Java.IntToHexString(i)):
					(Java.IntToHexString(i)));
			assertEquals(expectedResult,HexUtil.BytesToHex(methodByteArray));}
	}
	
	/**
	 * Test the hexToBytes(string) method
	 * against the hex representation of
	 * every possible single byte.
	 * The starting offset is always 0.
	 */
	[Fact]
	public void TestHexToBytes_String() {
		byte[] expectedByteArray = new byte[1];
		string methodHexString;
		for (int i = 255; i >= 0; i--) {
			expectedByteArray[0] = (byte)i;
			/* int.toHexString works with int so it doesn't return always a two digit hex. 
			   For this reason we need the next "switch case". */
			methodHexString = (i <= 15?
					"0" + (Java.IntToHexString(i)):
					(Java.IntToHexString(i)));
			assertTrue(JavaArrays.Equals(expectedByteArray,HexUtil.HexToBytes(methodHexString)));}
	}
	
	/**
	 * Test the hexToBytes(string,int) method
	 * against the hex representation of
	 * every possible single byte.
	 * The starting offset is always 0.
	 */
	[Fact]
	public void TestHexToBytes_StringInt() {
		byte[] expectedByteArray = new byte[1];
		string methodHexString;
		for (int i = 255; i >= 0; i--) {
			expectedByteArray[0] = (byte)i;
			/* int.toHexString works with int so it doesn't return always a two digit hex. 
			   For this reason we need the next "switch case". */
			methodHexString = (i <= 15?
					"0" + (Java.IntToHexString(i)):
					(Java.IntToHexString(i)));
			assertTrue(JavaArrays.Equals(expectedByteArray,HexUtil.HexToBytes(methodHexString,0)));}
	}
	
	/**
	 * Test the hexToBytes(string,byte[],int) method
	 * against the hex representation of
	 * every possible single byte.
	 */
	[Fact]
	public void TestHexToBytes_StringByteInt() {
		byte[] expectedByteArray = new byte[1];
		byte[] outputArray = new byte[1];
		string methodHexString;
		for (int i = 255; i >= 0; i--) {
			expectedByteArray[0] = (byte)i;
			/* int.toHexString works with int so it doesn't return always a two digit hex. 
			   For this reason we need the next "switch case". */
			methodHexString = (i <= 15?
					"0" + (Java.IntToHexString(i)):
					(Java.IntToHexString(i)));
			HexUtil.HexToBytes(methodHexString,outputArray,0);
			assertTrue(JavaArrays.Equals(expectedByteArray,outputArray));}
	}
	
	/**
	 * Test the bitsToByte(BitSet,int) method
	 * against the bit representation of
	 * every possible single byte.
	 */
	[Fact]
	public void TestBitsToBytes_BitSetInt() {
		byte[] expectedByteArray = new byte[1];
		byte[] outputArray = new byte[1];
		BitSet methodBitSet = new BitSet(8);
		for (int i = 0; i < 256; i++) {
			outputArray = HexUtil.BitsToBytes(methodBitSet, 8);
			expectedByteArray[0] = (byte)i;
			assertTrue(JavaArrays.Equals(expectedByteArray,outputArray));
			AddOne(methodBitSet);
		}
	}
	
	/**
	 * It adds 1 to a given BitSet 
	 * @param aBitSet
	 */
	private void AddOne(BitSet aBitSet) {
		int bitSetIndex = 0;
		while (aBitSet.Get(bitSetIndex)==true) {
			aBitSet.Flip(bitSetIndex);
			bitSetIndex++;
		}
		aBitSet.Flip(bitSetIndex);
	}
	
	/**
	 * Test countBytesForBits(int) method
	 * against all possible values until 256 bytes
	 */
	[Fact]
	public void TestCountBytesForBits_int() {
		//border case
		assertEquals(HexUtil.CountBytesForBits(0),0);
		for (int expectedBytesCount = 1; expectedBytesCount < 256; expectedBytesCount++)
			for (int bits = (expectedBytesCount-1)*8+1; bits <= (expectedBytesCount)*8; bits++)
				assertEquals(HexUtil.CountBytesForBits(bits),expectedBytesCount);
	}
	
	/**
	 * Test bytesToBits(byte[],BitSet,int) method
	 * against all possible single byte value.
	 * It uses HexUtil.BitsToBytes() method for the check,
	 * so be sure that method works correctly!
	 */
	[Fact]
	public void TestBytesToBits_byteBitSetInt() {
		byte[] methodByteArray = new byte[1];
		BitSet methodBitSet = new BitSet(8);
		for (int i = 0; i < 255; i++) {
			methodByteArray[0] = (byte)i;
			HexUtil.BytesToBits(methodByteArray,methodBitSet,7);
			assertTrue(JavaArrays.Equals(methodByteArray,HexUtil.BitsToBytes(methodBitSet,8)));}
	}
	
	/**
	 * Test biToHex(BigInteger) method
	 * comparing its results to results provided
	 * by different scientific valid calculators.
	 */
	[Fact]
	public void TestBiToHex_BigInteger() {
		BigInteger methodBigInteger = BigInteger.Parse("999999999999999");
		string expectedHexValue = "038d7ea4c67fff";
		assertEquals(HexUtil.BiToHex(methodBigInteger),expectedHexValue);
		methodBigInteger = BigInteger.Zero;
		expectedHexValue = "00";
		assertEquals(HexUtil.BiToHex(methodBigInteger),expectedHexValue);
		methodBigInteger = BigInteger.Parse("72057594037927935");
		expectedHexValue = "00ffffffffffffff";
		assertEquals(HexUtil.BiToHex(methodBigInteger),expectedHexValue);
	}
	
	/**
	 * Test bitsToHexString(BitSet,int) method
	 * comparing its results to results provided
	 * by different scientific valid calculators.
	 */
	[Fact]
	public void TestBitsToHexString() {
		BitSet methodBitSet = new BitSet(8);
		string expectedString = "00";
		assertEquals(HexUtil.BitsToHexString(methodBitSet,8),expectedString);
		methodBitSet.Set(0,7,true); /*0x7f*/
		expectedString = "7f";
		assertEquals(HexUtil.BitsToHexString(methodBitSet,8),expectedString);
		methodBitSet.Set(0,9,true); /*0xff*/
		expectedString = "ff";
		assertEquals(HexUtil.BitsToHexString(methodBitSet,8),expectedString);
	}
	
	/**
	 * Tests hexToBits(string,BitSet,int) method
	 */
	[Fact]
	public void TestHexToBits() {
		string methodStringToStore = "00";
		BitSet methodBitSet = new BitSet(8);
		HexUtil.HexToBits(methodStringToStore,methodBitSet,methodBitSet.Size());
		assertTrue(methodBitSet.Cardinality()==0);		
		BitSet expectedBitSet = new BitSet(8);
		expectedBitSet.Set(0,7,true); /*0x7f*/
		methodStringToStore = "7f";
		methodBitSet = new BitSet(8);
		HexUtil.HexToBits(methodStringToStore,methodBitSet,methodBitSet.Size());
		assertTrue(methodBitSet.Intersects(expectedBitSet));
		expectedBitSet.Set(0,9,true); /*0xff*/
		methodStringToStore = "ff";
		methodBitSet = new BitSet(8);
		HexUtil.HexToBits(methodStringToStore,methodBitSet,methodBitSet.Size());
		assertTrue(methodBitSet.Intersects(expectedBitSet));
	}
	
	/**
	 * Tests writeBigInteger(BigInteger,DataOutputStream)
	 * and readBigInteger(DataInputStream) comparing a
	 * BigInteger after writing it to a Stream and
	 * reading it from the writing result.
	 */
	[Fact]
	public void TestWriteAndReadBigInteger() {
		BigInteger methodBigInteger = BigInteger.Parse("999999999999999");
		MemoryStream methodByteArrayOutStream = new MemoryStream();
		DataOutputStream methodDataOutStream = new DataOutputStream(methodByteArrayOutStream);
		try {
			HexUtil.WriteBigInteger(methodBigInteger,methodDataOutStream);
			MemoryStream methodByteArrayInStream = 
				new MemoryStream(methodByteArrayOutStream.ToArray());
			DataInputStream methodDataInStream = new DataInputStream(methodByteArrayInStream);
			assertTrue(methodBigInteger.CompareTo(HexUtil.ReadBigInteger(methodDataInStream))==0);
		} catch (IOException aException) {
			fail("Not expected exception thrown : " + aException.Message); }
	}
	
	/**
	 * Test bytesToHex(byte[],int,int) method
	 * with a too long starting offset. The tested
	 * method should raise an exception.
	 */
	[Fact]
	public void TestBytesToHex_byteIntInt_WithLongOffset() {
        try {
        	int arrayLength = 3;
        	byte[] methodBytesArray = new byte[arrayLength];
    		HexUtil.BytesToHex(methodBytesArray,arrayLength+1,1);
            fail("Expected Exception Error Not Thrown!"); } 
        catch (ArgumentException anException) {
            assertNotNull(anException); }
    }
	
	/**
	 * Test bytesToHex(byte[],int,int) method
	 * with asking to read too many bytes. The tested
	 * method should raise an exception.
	 */
	[Fact]
	public void TestBytesToHex_byteIntInt_WithLongReading() {
        try {
        	int arrayLength = 3;
        	byte[] methodBytesArray = new byte[arrayLength];
    		HexUtil.BytesToHex(methodBytesArray,0,arrayLength+1);
            fail("Expected Exception Error Not Thrown!"); } 
        catch (ArgumentException anException) {
            assertNotNull(anException); }
    }
	
	/**
	 * Test bytesToHex(byte[],int,int) method
	 * with a 0 length.
	 */
	[Fact]
	public void TestBytesToHex_byteIntInt_WithZeroLength() {
		int length = 0;
		byte[] methodBytesArray = new byte[] {1,2,3};		//a non-zero bytes array
		assertEquals("",HexUtil.BytesToHex(methodBytesArray,0,length));
	}
	
	/**
	 * Test hexToBytes(string,byte[],int) method
	 * with a too long offset.
	 * The method should raise an exception.
	 */
	[Fact]
	public void TestHexToBytes_StringByteInt_WithLongOffset() {
        try {
        	string methodString = "0";
        	byte[] methodByteArray = new byte[1];
    		HexUtil.HexToBytes(methodString,methodByteArray,methodByteArray.Length);
            fail("Expected Exception Error Not Thrown!"); } 
        catch (IndexOutOfRangeException anException) {
            assertNotNull(anException); }
    }
	
	/**
	 * Test hexToBytes(string,byte[],int) method
	 * with a too short byte[] to put the result.
	 * The method should raise an exception.
	 */
	[Fact]
	public void TestHexToBytes_StringByteInt_WithShortArray() {
        try {
        	string methodString = "0000";
        	byte[] methodByteArray = new byte[1];
    		HexUtil.HexToBytes(methodString,methodByteArray,0);
            fail("Expected Exception Error Not Thrown!"); } 
        catch (IndexOutOfRangeException anException) {
            assertNotNull(anException); }
    }
	
	/**
	 * Test all hexToBytes() methods
	 * with a not valid character.
	 * The method should raise an exception. 
	 */
	[Fact]
	public void TestHexToBytes_WithBadDigit() {
		string methodString = "00%0";
		try {
        	byte[] methodByteArray = new byte[methodString.Length];
    		HexUtil.HexToBytes(methodString,methodByteArray,0);
            fail("Expected Exception Error Not Thrown!"); } 
        catch (FormatException anException) {
            assertNotNull(anException); }
        try {
    		HexUtil.HexToBytes(methodString,0);
            fail("Expected Exception Error Not Thrown!"); } 
        catch (FormatException anException) {
            assertNotNull(anException); }
        try {
    		HexUtil.HexToBytes(methodString);
            fail("Expected Exception Error Not Thrown!"); } 
        catch (FormatException anException) {
            assertNotNull(anException); }
    }
	
	/**
	 * Test the bitsToByte(BitSet,int) method
	 * using a size smaller than the actual number
	 * of bits in the BitSet.
	 */
	[Fact]
	public void TestBitsToBytes_WithShortSize() {
		byte[] expectedByteArray = new byte[1];
		byte[] outputArray = new byte[1];
		BitSet methodBitSet = new BitSet(8);

		/* 0x01 */
		methodBitSet.Flip(0);
		expectedByteArray[0] = unchecked((byte)(1));
		/* 0x01 & 0x00 == 0x01 */
		outputArray = HexUtil.BitsToBytes(methodBitSet,0);
		assertFalse(JavaArrays.Equals(expectedByteArray,outputArray));
		/* 0x01 & 0x01 == 0x01 */
		outputArray = HexUtil.BitsToBytes(methodBitSet,1);
		assertTrue(JavaArrays.Equals(expectedByteArray,outputArray));
		
		/* 0x80 */
		methodBitSet.Flip(7);
		/* 0x08 */
		methodBitSet.Flip(3);
		expectedByteArray[0] = unchecked((byte)(128))+8+1;
		/* 0x89 & 0x08 == 0x89 */
		outputArray = HexUtil.BitsToBytes(methodBitSet,3);
		assertFalse(JavaArrays.Equals(expectedByteArray,outputArray));
		/* 0x89 & 0xff == 0x89 */
		outputArray = HexUtil.BitsToBytes(methodBitSet,8);
		assertTrue(JavaArrays.Equals(expectedByteArray,outputArray));
	}

	/* Checks that offset == array length is allowed, which is needed for
	 * handling zero length arrays */
	[Fact]
	public void TestBytesToHexZeroLength() {
		assertEquals("", HexUtil.BytesToHex(new byte[0], 0, 0));
		assertEquals("", HexUtil.BytesToHex(new byte[2], 2, 0));
	}
}
