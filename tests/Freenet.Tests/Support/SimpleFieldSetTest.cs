using System.Numerics;
using System.Text;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Tests;
using Freenet.Support.IO;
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
 * Test case for {@link freenet.support.SimpleFieldSet} class.
 * 
 * @author Alberto Bacchelli &lt;sback@freenetproject.org&gt;
 */
public class SimpleFieldSetTest {

	private static char KEY_VALUE_SEPARATOR = '=';
	
	/* A double string array used across all tests 
	 * it must not be changed in order to perform tests
	 * correctly */
	private static string[][] SAMPLE_STRING_PAIRS = new string[][] {  
		//directSubset
		new string[] {"foo","bar"},			
		new string[] {"foo.bar","foobar"},	
		new string[] {"foo.bar.foo","foobar"},
		new string[] {"foo.bar.boo.far","foobar"},
		new string[] {"foo2","foobar.fooboo.foofar.foofoo"},
		new string[] {"foo3",KEY_VALUE_SEPARATOR+"bar"} };
	
	private static string SAMPLE_END_MARKER = "END";
	
	/**
	 * Tests putSingle(string,string) method
	 * trying to store a key with two paired
	 * multi_level_chars (i.e. "..").
	 */
	[Fact]
	public void TestSimpleFieldSetPutSingle_StringString_WithTwoPairedMultiLevelChars() {
		SimpleFieldSet methodSFS = new SimpleFieldSet(true);
		string methodKey = "foo..bar.";
		string methodValue = "foobar";
		methodSFS.PutSingle(methodKey,methodValue);
		assertEquals(methodSFS.Subset("foo").Subset("").Subset("bar").Get(""),methodValue);
		assertEquals(methodSFS.Get(methodKey),methodValue);
	}
	
	/**
	 * Tests putAppend(string,string) method
	 * trying to store a key with two paired
	 * multi_level_chars (i.e. "..").
	 */
	[Fact]
	public void TestSimpleFieldSetPutAppend_StringString_WithTwoPairedMultiLevelChars() {
		SimpleFieldSet methodSFS = new SimpleFieldSet(true);
		string methodKey = "foo..bar";
		string methodValue = "foobar";
		methodSFS.PutAppend(methodKey,methodValue);
		assertEquals(methodSFS.Get(methodKey),methodValue);
	}
	
	/**
	 * Tests put() and get() methods
	 * using a normal Map behaviour
	 * and without MULTI_LEVEL_CHARs
	 */
	[Fact]
	public void TestSimpleFieldSetPutAndGet_NoMultiLevel(){
		string[][] methodPairsArray = new string[][] { 
				new string[] {"A","a"},new string[] {"B","b"},new string[] {"C","c"},new string[] {"D","d"},new string[] {"E","e"},new string[] {"F","f"} };
		assertTrue(CheckPutAndGetPairs(methodPairsArray));
	}
	
	/**
	 * Tests put() and get() methods
	 * using a normal Map behaviour
	 * and with MULTI_LEVEL_CHARs
	 */
	[Fact]
	public void TestSimpleFieldSetPutAndGet_MultiLevel(){
		string[][] methodPairsArray_DoubleLevel = new string[][] { 
				new string[] {"A.A","aa"},
				new string[] {"A.B","ab"},
				new string[] {"A.C","ac"},
				new string[] {"A.D","ad"},
				new string[] {"A.E","ae"},
				new string[] {"A.F","af"} };
		string[][] methodPairsArray_MultiLevel = new string[][] { 
				new string[] {"A.A.A.A","aa"},
				new string[] {"A.B.A","ab"},
				new string[] {"A.C.Cc","ac"},
				new string[] {"A.D.F","ad"},
				new string[] {"A.E.G","ae"},
				new string[] {"A.F.J.II.UI.BOO","af"} };
		assertTrue(CheckPutAndGetPairs(methodPairsArray_DoubleLevel));
		assertTrue(CheckPutAndGetPairs(methodPairsArray_MultiLevel));
	}
	
	
	/**
	 * It puts key-value pairs in a SimpleFieldSet
	 * and verify if it can do the correspondant
	 * get correctly.
	 * @param aPairsArray
	 * @return true if it is correct
	 */
	private bool CheckPutAndGetPairs(string[][] aPairsArray) {
		bool retValue = true;
		SimpleFieldSet methodSFS = new SimpleFieldSet(true);
		//putting values
		for (int i = 0; i < aPairsArray.Length; i++)
			methodSFS.PutSingle(aPairsArray[i][0], aPairsArray[i][1]);
		for (int i = 0; i < aPairsArray.Length; i++)		//getting values
			retValue &= methodSFS.Get(aPairsArray[i][0]).Equals(aPairsArray[i][1]);
		retValue &= CheckSimpleFieldSetSize(methodSFS, aPairsArray.Length);
		return retValue;
	}
	
	/**
	 * Tests subset(string) method
	 * putting two levels keys and
	 * fetching it through subset() method
	 * on the first level and then get()
	 * on the second
	 */
	[Fact]
	public void TestSimpleFieldSetSubset_String() {
		SimpleFieldSet methodSFS = new SimpleFieldSet(true);
		string[][] methodPairsArray_MultiLevel = new string[][] { 
				new string[] {"A","A","aa"},
				new string[] {"A","B","ab"},
				new string[] {"A","C","ac"},
				new string[] {"A","D","ad"},
				new string[] {"A","E","ae"},
				new string[] {"A","F","af"} };
		//putting values
		for (int i = 0; i < methodPairsArray_MultiLevel.Length; i++)
			methodSFS.PutSingle(methodPairsArray_MultiLevel[i][0] 
			                    + SimpleFieldSet.MULTI_LEVEL_CHAR 
			                    + methodPairsArray_MultiLevel[i][1], 
			                    methodPairsArray_MultiLevel[i][2]);
		//getting subsets and then values
		for (int i = 0; i < methodPairsArray_MultiLevel.Length; i++)
			assertEquals(
					methodSFS.Subset(
							methodPairsArray_MultiLevel[i][0]).Get(methodPairsArray_MultiLevel[i][1]),
					methodPairsArray_MultiLevel[i][2]);
		assertTrue(CheckSimpleFieldSetSize(methodSFS,methodPairsArray_MultiLevel.Length));
	}
	
	/**
	 * Tests putAllOverwrite(SimpleFieldSet) method
	 * trying to overwrite a whole SimpleFieldSet
	 * with another with same keys but different
	 * values
	 */
	[Fact]
	public void TestPutAllOverwrite() {
		string methodAppendedString = "buu";
		SimpleFieldSet methodSFS = SfsFromSampleStringPairs();
		SimpleFieldSet methodNewSFS = this.SfsFromStringPairs(methodAppendedString);
		methodSFS.PutAllOverwrite(methodNewSFS);
		for (int i=0; i < SAMPLE_STRING_PAIRS.Length; i++)
			assertEquals(methodSFS.Get(SAMPLE_STRING_PAIRS[i][0]),
					SAMPLE_STRING_PAIRS[i][1]+methodAppendedString);
		SimpleFieldSet nullSFS = new SimpleFieldSet(false);
		nullSFS.PutAllOverwrite(methodNewSFS);
		for (int i=0; i < SAMPLE_STRING_PAIRS.Length; i++)
			assertEquals(nullSFS.Get(SAMPLE_STRING_PAIRS[i][0]),
					SAMPLE_STRING_PAIRS[i][1]+methodAppendedString);
	}
	
	/**
	 * Tests put(string,SimpleFieldSet) method
	 */
	[Fact]
	public void TestPut_StringSimpleFieldSet() {
		string methodKey = "prefix";
		SimpleFieldSet methodSFS = new SimpleFieldSet(true);
		methodSFS.Put(methodKey,SfsFromSampleStringPairs());
		for (int i=0; i < SAMPLE_STRING_PAIRS.Length; i++)
			assertEquals(
					methodSFS.Get(methodKey+SimpleFieldSet.MULTI_LEVEL_CHAR+SAMPLE_STRING_PAIRS[i][0]),
					SAMPLE_STRING_PAIRS[i][1]);
	}
	
	/**
	 * Tests put(string,SimpleFieldSet) method
	 */
	[Fact]
	public void TestTPut_StringSimpleFieldSet() {
		string methodKey = "prefix";
		SimpleFieldSet methodSFS = new SimpleFieldSet(true);
		methodSFS.Tput(methodKey,SfsFromSampleStringPairs());
		for (int i=0; i < SAMPLE_STRING_PAIRS.Length; i++)
			assertEquals(methodSFS.Get(methodKey+SimpleFieldSet.MULTI_LEVEL_CHAR+SAMPLE_STRING_PAIRS[i][0]),
					SAMPLE_STRING_PAIRS[i][1]);
	}
	
	/**
	 * Tests put(string,SimpleFieldSet) and
	 * tput(string,SimpleFieldSet) trying to
	 * add empty data structures
	 */
	[Fact]
	public void TestPutAndTPut_WithEmpty() {
		SimpleFieldSet methodEmptySFS = new SimpleFieldSet(true);
		SimpleFieldSet methodSampleSFS = SfsFromSampleStringPairs();
		try {
			methodSampleSFS.Put("sample",methodEmptySFS);
			fail("Expected Exception Error Not Thrown!"); } 
        catch (ArgumentException anException) {
            assertNotNull(anException); }
        try {
        	methodSampleSFS.Tput("sample",methodSampleSFS); }
        catch (ArgumentException aException) {
        	fail("Not expected exception thrown : " + aException.Message); }			
	}
	
	/**
	 * It creates a SFS from the SAMPLE_STRING_PAIRS
	 * and putting a suffix after every value
	 * @param aSuffix to put after every value
	 * @return the SimpleFieldSet created
	 */
	private SimpleFieldSet SfsFromStringPairs(string aSuffix) {
		SimpleFieldSet methodSFS = new SimpleFieldSet(true);
		//creating new
		for (int i = 0; i < SAMPLE_STRING_PAIRS.Length; i++) 
			methodSFS.PutSingle(SAMPLE_STRING_PAIRS[i][0],
					SAMPLE_STRING_PAIRS[i][1]+aSuffix);
		return methodSFS;
	}
	
	/**
	 * Tests put(string,bool) and getBoolean(string,bool)
	 * methods consistency.
	 * The default value (returned if the key is not found) is set to "false"
	 * and the real value is always set to "true", so
	 * we are sure if it finds the right value or not
	 * (and does not use the default).
	 */
	[Fact]
	public void TestPut_StringBoolean() {
		SimpleFieldSet methodSFS = new SimpleFieldSet(true);
		int length = 15;
		for(int i = 0; i < length; i++)
			methodSFS.Put(Convert.ToString(i),true);
		for (int i = 0; i < length; i++)
			assertEquals(methodSFS.GetBoolean(Convert.ToString(i),false),true);
		assertTrue(CheckSimpleFieldSetSize(methodSFS,length));
	}
	
	
	/**
	 * Checks if the provided SimpleFieldSet
	 * has the right size
	 * @param aSimpleFieldSet
	 * @param expectedSize
	 * @return true if the size is the expected
	 */
	private bool CheckSimpleFieldSetSize(SimpleFieldSet aSimpleFieldSet, int expectedSize) {
		int actualSize = 0;
		IJavaIterator<string> methodKeyIterator = aSimpleFieldSet.KeyIterator();
		while (methodKeyIterator.HasNext()) {
			methodKeyIterator.Next();
			actualSize++; }
		return expectedSize == actualSize;
	}
	
	/**
	 * Tests put(string,int) and 
	 * [getInt(string),getInt(string,int)]
	 * methods consistency.
	 * The default value (returned if the key is not found)
	 * is set to a not present int value, so we are sure 
	 * if it finds the right value or not 
	 * (and does not use the default).
	 */
	[Fact]
	public void TestPut_StringInt() {
		SimpleFieldSet methodSFS = new SimpleFieldSet(true);
		int[][] methodPairsArray = new int[][] { new int[] {1,1},new int[] {2,2},new int[] {3,3},new int[] {4,4} };
		for (int i = 0; i < methodPairsArray.Length; i++)
			methodSFS.Put(Convert.ToString(methodPairsArray[i][0]), methodPairsArray[i][1]);
		
		assertTrue(CheckSimpleFieldSetSize(methodSFS,methodPairsArray.Length));
		
		for (int i = 0; i < methodPairsArray.Length; i++) {
			try {
				assertEquals(methodSFS.GetInt(Convert.ToString(methodPairsArray[i][0])),
						methodPairsArray[i][1]);
				assertEquals(methodSFS.GetInt(Convert.ToString(methodPairsArray[i][0]),5),
						methodPairsArray[i][1]);
			} catch (FSParseException aException) {
				fail("Not expected exception thrown : " + aException.Message); }
		}
	}
	
	/**
	 * Tests put(string,long) and 
	 * [getLong(string),getLong(string,long)]
	 * methods consistency.
	 * The default value (returned if the key is not found)
	 * is set to a not present long value, so we are sure 
	 * if it finds the right value or not 
	 * (and does not use the default).
	 */
	[Fact]
	public void TestPut_StringLong() {
		SimpleFieldSet methodSFS = new SimpleFieldSet(true);
		long[][] methodPairsArray = new long[][] { new long[] {1,1},new long[] {2,2},new long[] {3,3},new long[] {4,4} };
		for (int i = 0; i < methodPairsArray.Length; i++)
			methodSFS.Put(Convert.ToString(methodPairsArray[i][0]), methodPairsArray[i][1]);
		
		assertTrue(CheckSimpleFieldSetSize(methodSFS,methodPairsArray.Length));
		
		for (int i = 0; i < methodPairsArray.Length; i++) {
			try {
				assertEquals(methodSFS.GetLong(Convert.ToString(methodPairsArray[i][0])),
						methodPairsArray[i][1]);
				assertEquals(methodSFS.GetLong(Convert.ToString(methodPairsArray[i][0]),5),
						methodPairsArray[i][1]);
			} catch (FSParseException aException) {
				fail("Not expected exception thrown : " + aException.Message); }
		}
	}
	
	/**
	 * Tests put(string,char) and 
	 * [getChar(string),getChar(string,char)]
	 * methods consistency.
	 * The default value (returned if the key is not found)
	 * is set to a not present char value, so we are sure 
	 * if it finds the right value or not 
	 * (and does not use the default).
	 */
	[Fact]
	public void TestPut_StringChar() {
		SimpleFieldSet methodSFS = new SimpleFieldSet(true);
		char[][] methodPairsArray = new char[][] { new char[] {'1','1'},new char[] {'2','2'},new char[] {'3','3'},new char[] {'4','4'} };
		for (int i = 0; i < methodPairsArray.Length; i++)
			methodSFS.Put(Convert.ToString(methodPairsArray[i][0]), methodPairsArray[i][1]);
		
		assertTrue(CheckSimpleFieldSetSize(methodSFS,methodPairsArray.Length));
		
		for (int i = 0; i < methodPairsArray.Length; i++) {
			try {
				assertEquals(methodSFS.GetChar(Convert.ToString(methodPairsArray[i][0])),
						methodPairsArray[i][1]);
				assertEquals(methodSFS.GetChar(Convert.ToString(methodPairsArray[i][0]),'5'),
						methodPairsArray[i][1]);
			} catch (FSParseException aException) {
				fail("Not expected exception thrown : " + aException.Message); }
		}
	}
	
	/**
	 * Tests put(string,short) and 
	 * [getShort(string)|getShort(string,short)]
	 * methods consistency.
	 * The default value (returned if the key is not found)
	 * is set to a not present short value, so we are sure 
	 * if it finds the right value or not 
	 * (and does not use the default).
	 */
	[Fact]
	public void TestPut_StringShort() {
		SimpleFieldSet methodSFS = new SimpleFieldSet(true);
		short[][] methodPairsArray = new short[][] { new short[] {1,1},new short[] {2,2},new short[] {3,3},new short[] {4,4} };
		for (int i = 0; i < methodPairsArray.Length; i++)
			methodSFS.Put(Convert.ToString(methodPairsArray[i][0]), methodPairsArray[i][1]);
		
		assertTrue(CheckSimpleFieldSetSize(methodSFS,methodPairsArray.Length));
		
		for (int i = 0; i < methodPairsArray.Length; i++) {
			try {
				assertEquals(methodSFS.GetShort(Convert.ToString(methodPairsArray[i][0])),
						methodPairsArray[i][1]);
				assertEquals(methodSFS.GetShort(Convert.ToString(methodPairsArray[i][0]),(short)5),
						methodPairsArray[i][1]);
			} catch (FSParseException aException) {
				fail("Not expected exception thrown : " + aException.Message); }
		}
	}
	
	/**
	 * Tests put(string,double) and 
	 * [getDouble(string)|getDouble(string,double)]
	 * methods consistency.
	 * The default value (returned if the key is not found)
	 * is set to a not present double value, so we are sure 
	 * if it finds the right value or not 
	 * (and does not use the default).
	 */
	[Fact]
	public void TestPut_StringDouble() {
		SimpleFieldSet methodSFS = new SimpleFieldSet(true);
		double[][] methodPairsArray = new double[][] { new double[] {1,1},new double[] {2,2},new double[] {3,3},new double[] {4,4} };
		for (int i = 0; i < methodPairsArray.Length; i++)
			methodSFS.Put(Java.DoubleToString(methodPairsArray[i][0]), methodPairsArray[i][1]);
		
		assertTrue(CheckSimpleFieldSetSize(methodSFS,methodPairsArray.Length));
		
		for (int i = 0; i < methodPairsArray.Length; i++) {
			try {
				//there is no assertEquals(Double,Double) so we are obliged to do this way -_-
				assertEquals(
						JavaDouble.Compare((methodSFS.GetDouble(Java.DoubleToString(methodPairsArray[i][0]))),
											methodPairsArray[i][1]),0);
				assertEquals(
						JavaDouble.Compare(methodSFS.GetDouble(Java.DoubleToString(methodPairsArray[i][0]),5),
											methodPairsArray[i][1]),0);
			} catch (FSParseException aException) {
				fail("Not expected exception thrown : " + aException.Message); }
		}
	}
	
	/**
	 * Generates a string for the SFS parser in the canonical form:
	 *  key=value
	 *  END
	 * @param aStringPairsArray
	 * @return a string ready to be read by a SFS parser
	 */
	private string SfsReadyString(string[][] aStringPairsArray) {
		
		StringBuilder methodStringToReturn = new StringBuilder();
		for(int i = 0; i < aStringPairsArray.Length; i++)
			methodStringToReturn.Append(aStringPairsArray[i][0]).Append(KEY_VALUE_SEPARATOR).Append(aStringPairsArray[i][1]).Append('\n');
		methodStringToReturn.Append(SAMPLE_END_MARKER);
		return methodStringToReturn.ToString();
	}
	
	/**
	 * Tests SimpleFieldSet(string,bool,bool) constructor,
	 * with simple and border cases of the canonical form.
	 */
	[Fact]
	public void TestSimpleFieldSet_StringBooleanBoolean() {
		string[][] methodStringPairs = SAMPLE_STRING_PAIRS;
		string methodStringToParse = SfsReadyString(methodStringPairs);
		try {
			SimpleFieldSet methodSFS = new SimpleFieldSet(methodStringToParse,false,false,false);
			for (int i=0; i < methodStringPairs.Length; i++)
				assertEquals(methodSFS.Get(methodStringPairs[i][0]),
						methodStringPairs[i][1]);
		} catch (IOException aException) {
			fail("Not expected exception thrown : " + aException.Message); }
	}
	
	/**
	 * Tests SimpleFieldSet(TextReader,bool,bool) constructor,
	 * with simple and border cases of the canonical form.
	 */
	[Fact]
	public void TestSimpleFieldSet_BufferedReaderBooleanBoolean() {
		string[][] methodStringPairs = SAMPLE_STRING_PAIRS;
        TextReader methodBufferedReader = 
        	(new StringReader(SfsReadyString(methodStringPairs)));
		try {
			SimpleFieldSet methodSFS = new SimpleFieldSet(methodBufferedReader,false,false);
			for (int i=0; i < methodStringPairs.Length; i++)
				assertEquals(methodSFS.Get(methodStringPairs[i][0]),
						methodStringPairs[i][1]);
		} catch (IOException aException) {
			fail("Not expected exception thrown : " + aException.Message); }
	}
	
	/**
	 * Generates a SimpleFieldSet using the 
	 * SAMPLE_STRING_PAIRS and sfs put method
	 * @return a SimpleFieldSet
	 */
	private SimpleFieldSet SfsFromSampleStringPairs() {
		SimpleFieldSet methodSFS = new SimpleFieldSet(true);
		for (int i = 0; i < SAMPLE_STRING_PAIRS.Length; i++)
			methodSFS.PutSingle(SAMPLE_STRING_PAIRS[i][0],
					SAMPLE_STRING_PAIRS[i][1]);
		assertTrue(CheckSimpleFieldSetSize(methodSFS,
				SAMPLE_STRING_PAIRS.Length));
		return methodSFS;
	}
	
	/**
	 * Tests SimpleFieldSet(SimpleFieldSet) constructor,
	 * with simple and border cases of the canonical form.
	 */
	[Fact]
	public void TestSimpleFieldSet_SimpleFieldSet() {
		SimpleFieldSet methodSFS = new SimpleFieldSet(SfsFromSampleStringPairs());
		string[][] methodStringPairs = SAMPLE_STRING_PAIRS;
		for (int i=0; i < methodStringPairs.Length; i++)
			assertEquals(methodSFS.Get(methodStringPairs[i][0]),
					methodStringPairs[i][1]);
	}
	
	/**
	 * Tests {get,set}EndMarker(string) methods
	 * using them after a string parsing
	 */
	[Fact]
	public void TestEndMarker() {
		string methodEndMarker = "ANOTHER-ENDING";
		string methodStringToParse = SfsReadyString(SAMPLE_STRING_PAIRS);
		try {
			SimpleFieldSet methodSFS = new SimpleFieldSet(methodStringToParse,false,false,false);
			assertEquals(methodSFS.GetEndMarker(),SAMPLE_END_MARKER);
			methodSFS.SetEndMarker(methodEndMarker);
			assertEquals(methodSFS.GetEndMarker(),methodEndMarker);
		} catch (IOException aException) {
			fail("Not expected exception thrown : " + aException.Message); }
	}
	
	/**
	 * Tests isEmpty() method.
	 */
	[Fact]
	public void TestIsEmpty() {
		SimpleFieldSet methodSFS = SfsFromSampleStringPairs();
		assertFalse(methodSFS.IsEmpty());
		methodSFS = new SimpleFieldSet(true);
		assertTrue(methodSFS.IsEmpty());
	}
	
	/**
	 * Tests directSubsetNameIterator() method.
	 * It uses SAMPLE_STRING_PAIRS and for this reason
	 * the expected subset is "foo".
	 */
	[Fact]
	public void TestDirectSubsetNameIterator() {
		SimpleFieldSet methodSFS = SfsFromSampleStringPairs();
		string expectedSubset = SAMPLE_STRING_PAIRS[0][0];	//"foo"
		IJavaIterator<string> methodIter = methodSFS.DirectSubsetNameIterator();
		while (methodIter.HasNext())
			assertEquals(methodIter.Next(), expectedSubset);
		methodSFS = new SimpleFieldSet(true);
		methodIter = methodSFS.DirectSubsetNameIterator();
		assertNull(methodIter);
	}
	
	/**
	 * Tests nameOfDirectSubsets() method.
	 */
	[Fact]
	public void TestNamesOfDirectSubsets() {
		string[] expectedResult = new string[] {SAMPLE_STRING_PAIRS[0][0]};
		SimpleFieldSet methodSFS = SfsFromSampleStringPairs();
		assertTrue(JavaArrays.Equals(methodSFS.NamesOfDirectSubsets(),expectedResult));

		methodSFS = new SimpleFieldSet(true);
		assertTrue(JavaArrays.Equals(methodSFS.NamesOfDirectSubsets(), new string[0]));
	}
	
	/**
	 * Test the putOverwrite(string,string) method.
	 */
	[Fact]
	public void TestPutOverwrite_String() {
		string methodKey = "foo.bar";
		string[] methodValues = new string[] {"boo","bar","zoo"};
		string expectedResult = "zoo";
		SimpleFieldSet methodSFS = new SimpleFieldSet(true);
		for (int i = 0 ; i < methodValues.Length; i++)
			methodSFS.PutOverwrite(methodKey,methodValues[i]);
		assertEquals(methodSFS.Get(methodKey),expectedResult);
	}
	
	/**
	 * Test the putOverwrite(string,string[]) method.
	 */
	[Fact]
	public void TestPutOverwrite_StringArray() {
		string methodKey = "foo.bar";
		string[] methodValues = new string[] {"boo","bar","zoo"};
		SimpleFieldSet methodSFS = new SimpleFieldSet(true);
		methodSFS.PutOverwrite(methodKey,methodValues);
		assertTrue(JavaArrays.Equals(methodSFS.GetAll(methodKey),methodValues));
	}
	
	/**
	 * Test the putAppend(string,string) method.
	 */
	[Fact]
	public void TestPutAppend() {
		string methodKey = "foo.bar";
		string[] methodValues = new string[] {"boo","bar","zoo"};
		string expectedResult = "boo"+SimpleFieldSet.MULTI_VALUE_CHAR
								+"bar"+SimpleFieldSet.MULTI_VALUE_CHAR
								+"zoo";
		SimpleFieldSet methodSFS = new SimpleFieldSet(true);
		for (int i = 0 ; i < methodValues.Length; i++)
			methodSFS.PutAppend(methodKey,methodValues[i]);
		assertEquals(methodSFS.Get(methodKey),expectedResult);
	}
	
	/**
	 * Tests the getAll(string) method.
	 */
	[Fact]
	public void TestGetAll() {
		string methodKey = "foo.bar";
		string[] methodValues = new string[] {"boo","bar","zoo"};
		SimpleFieldSet methodSFS = new SimpleFieldSet(true);
		for (int i = 0 ; i < methodValues.Length; i++)
			methodSFS.PutAppend(methodKey,methodValues[i]);
		assertTrue(JavaArrays.Equals(methodSFS.GetAll(methodKey),methodValues));
	}
	
	/**
	 * Tests the getIntArray(string) method
	 */
	[Fact]
	public void TestGetIntArray() {
		SimpleFieldSet methodSFS = new SimpleFieldSet(true);
		string keyPrefix = "foo";
		for (int i = 0; i<15; i++)
			methodSFS.PutAppend(keyPrefix,Convert.ToString(i));
		int[] result = methodSFS.GetIntArray(keyPrefix);
		for (int i = 0; i<15; i++)
			assertTrue(result[i]==i);
		
	}
	
	/**
	 * Tests the getDoubleArray(string) method
	 */
	[Fact]
	public void TestGetDoubleArray() {
		SimpleFieldSet methodSFS = new SimpleFieldSet(true);
		string keyPrefix = "foo";
		for (int i = 0; i<15; i++)
			methodSFS.PutAppend(keyPrefix,Convert.ToString((double)i));
		double[] result = methodSFS.GetDoubleArray(keyPrefix);
		for (int i = 0; i<15; i++)
			assertTrue(result[i]== (i));
		
	}
	
	/**
	 * Tests removeValue(string) method
	 */
	[Fact]
	public void TestRemoveValue() {
		SimpleFieldSet methodSFS = SfsFromSampleStringPairs();
		methodSFS.RemoveValue("foo");
		assertNull(methodSFS.Get(SAMPLE_STRING_PAIRS[0][0]));
		for(int i=1;i<SAMPLE_STRING_PAIRS.Length;i++)
			assertEquals(methodSFS.Get(SAMPLE_STRING_PAIRS[i][0]),
					SAMPLE_STRING_PAIRS[i][1]);
	}
	
	/**
	 * Tests removeSubset(string) method
	 */
	[Fact]
	public void TestRemoveSubset() {
		SimpleFieldSet methodSFS = SfsFromSampleStringPairs();
		methodSFS.RemoveSubset("foo");
		for(int i = 1; i< 4; i++)
			assertNull(methodSFS.Get(SAMPLE_STRING_PAIRS[i][0]));
		assertEquals(methodSFS.Get(SAMPLE_STRING_PAIRS[0][0]),
				SAMPLE_STRING_PAIRS[0][1]);
		for(int i = 4; i< 6; i++)
			assertEquals(methodSFS.Get(SAMPLE_STRING_PAIRS[i][0]),
					SAMPLE_STRING_PAIRS[i][1]);
	}

	/**
	 * Searches for a key in a given string[][] array.
	 * We consider that keys are stored in string[x][0] 
	 * @param aStringPairsArray
	 * @param aPrefix that could be put before found key
	 * @param aKey to be searched
	 * @return true if there is the key
	 */
	private bool IsAKey(string[][] aStringPairsArray, string aPrefix, string aKey) {
		for (int i=0; i<aStringPairsArray.Length; i++)
			if (aKey.Equals(aPrefix+aStringPairsArray[i][0])) 
				return true;
		return false;
	}
	
	/**
	 * Verifies if all keys in a string[][]
	 * (We consider that keys are stored in string[x][0])
	 * are the same that the Iterator provides.
	 * In this way both hasNext() and next() methods
	 * are tested.
	 * @param aStringPairsArray
	 * @param aPrefix that could be put before found key
	 * @param aIterator
	 * @return true if they have the same key set
	 */
	private bool AreAllContainedKeys(string[][] aStringPairsArray, string aPrefix, IJavaIterator<string> aIterator) {
		bool retValue = true;
		int actualLength = 0;
		while (aIterator.HasNext()) {
			actualLength++;
			retValue &= IsAKey(aStringPairsArray,aPrefix,aIterator.Next());
		}
		retValue &= (actualLength==aStringPairsArray.Length);
		return retValue;
	}

	/**
	 * Tests the Iterator given for the
	 * SimpleFieldSet class.
	 * It tests hasNext() and next() methods.
	 */
	[Fact]
	public void TestKeyIterator() {
		SimpleFieldSet methodSFS = SfsFromSampleStringPairs();
		IJavaIterator<string> itr = methodSFS.KeyIterator();
		assertTrue(AreAllContainedKeys(SAMPLE_STRING_PAIRS,"",itr));
	}
	
	/**
	 * Tests the Iterator created using prefix 
	 * given for the SimpleFieldSet class
	 */
	[Fact]
	public void TestKeyIterator_String() {
		string methodPrefix = "bob";
		SimpleFieldSet methodSFS = SfsFromSampleStringPairs();
		IJavaIterator<string> itr = methodSFS.KeyIterator(methodPrefix);
		assertTrue(AreAllContainedKeys(SAMPLE_STRING_PAIRS,methodPrefix,itr));	
	}
        
        /**
	 * Tests the toplevelIterator given for the
	 * SimpleFieldSet class.
	 * It tests hasNext() and next() methods.
         * 
         * TODO: improve the test
	 */
	[Fact]
	public void TestToplevelKeyIterator() {
		SimpleFieldSet methodSFS = SfsFromSampleStringPairs();
		IJavaIterator<string> itr = methodSFS.ToplevelKeyIterator();
		
        for(int i=0; i<3; i++) {
            assertTrue(itr.HasNext());
            assertTrue(IsAKey(SAMPLE_STRING_PAIRS, "", (string)itr.Next()));
        }
        assertFalse(itr.HasNext());
	}

	[Fact]
	public void TestKeyIterationPastEnd() {
		Console.WriteLine("Starting iterator test");

		SimpleFieldSet sfs = new SimpleFieldSet(true);
		sfs.PutOverwrite("test", "test");

		IJavaIterator<string> keyIterator = sfs.KeyIterator();
		assertEquals("test", keyIterator.Next());

		try {
			string s = keyIterator.Next();
			fail("Expected InvalidOperationException, but got " + s);
		} catch(InvalidOperationException e) {
			//Expected
		}
	}
	
	[Fact]
	public void TestBase64() {
		CheckBase64("test", " ", "IA");
		foreach (string[] s in SAMPLE_STRING_PAIRS) {
			string evilValue = "="+s[1];
			string base64 = Base64.EncodeUTF8(evilValue);
			CheckBase64(s[0], evilValue, base64);
		}
	}
	
	private void CheckBase64(string key, string value, string base64Value) {
		SimpleFieldSet sfs = new SimpleFieldSet(true);
		sfs.PutSingle(key, value);
		assertEquals(sfs.ToOrderedString(), key+"="+value+"\nEnd\n");
		StringWriter sw = new StringWriter();
		sfs.WriteTo(sw, "", false, true);
		string written = sw.ToString();
		assertEquals(written, key+"=="+base64Value+"\nEnd\n");
		ILineReader r = Readers.FromBufferedReader((new StringReader(written)));
		SimpleFieldSet sfsCheck = new SimpleFieldSet(r, 1024, 1024, true, false, true, true);
		assertEquals(sfsCheck.Get(key), value);
	}
	
	[Fact]
	public void TestEmptyValue() {
		string written = "foo.blah=\nEnd\n";
		ILineReader r = Readers.FromBufferedReader((new StringReader(written)));
		SimpleFieldSet sfsCheck = new SimpleFieldSet(r, 1024, 1024, true, false, true, false);
		assertTrue(sfsCheck.Get("foo.blah").Length == 0);
		r = Readers.FromBufferedReader((new StringReader(written)));
		sfsCheck = new SimpleFieldSet(r, 1024, 1024, true, false, true, true);
		assertTrue(sfsCheck.Get("foo.blah").Length == 0);
	}
	
	[Fact]
	public void TestSplit() {
	    assertTrue(JavaArrays.Equals(SimpleFieldSet.Split("blah"), new string[] { "blah" }));
	    assertTrue(JavaArrays.Equals(SimpleFieldSet.Split("blah; blah"), new string[] { "blah", " blah" }));
	    assertTrue(JavaArrays.Equals(SimpleFieldSet.Split("blah;1;2"), new string[] { "blah", "1", "2" }));
	    assertTrue(JavaArrays.Equals(SimpleFieldSet.Split("blah;1;2;"), new string[] { "blah", "1", "2", "" }));
	    assertTrue(JavaArrays.Equals(SimpleFieldSet.Split("blah;1;2;;"), new string[] { "blah", "1", "2", "", "" }));
        assertTrue(JavaArrays.Equals(SimpleFieldSet.Split(";blah;1;2;;"), new string[] { "", "blah", "1", "2", "", "" }));
        assertTrue(JavaArrays.Equals(SimpleFieldSet.Split(";;blah;1;2;;"), new string[] { "", "", "blah", "1", "2", "", "" }));
        assertTrue(JavaArrays.Equals(SimpleFieldSet.Split(";;;"), new string[] { "", "", "" }));
	}

	// This fixes https://freenet.mantishub.io/view.php?id=7197.
	[Fact]
	public void DirectSubsetsReturnsEmptyMapWhenSubsetsIsNotInitialized() {
		SimpleFieldSet simpleFieldSet = new SimpleFieldSet(true);
		assertTrue(simpleFieldSet.DirectSubsets().Count == 0);
	}

}
