using System.Numerics;
using System.Text;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Tests;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * Test case for {@link freenet.support.Fields} class.
 *
 * @author stuart martin &lt;wavey@freenetproject.org&gt;
 */
public class FieldsTest {

	[Fact]
	public void TestHexToLong(){

		long l1 = Fields.HexToLong("0");
		assertEquals(l1, 0);

		l1 = Fields.HexToLong("000000");
		assertEquals(l1, 0);

		l1 = Fields.HexToLong("1");
		assertEquals(l1, 1);

		l1 = Fields.HexToLong("a");
		assertEquals(l1, 10);

		l1 = Fields.HexToLong("ff");
		assertEquals(l1, 255);

		l1 = Fields.HexToLong("ffffffff");
		assertEquals(l1, 4294967295L);

		l1 = Fields.HexToLong("7fffffffffffffff");
		assertEquals(l1, long.MaxValue);

		l1 = Fields.HexToLong("8000000000000000");
		assertEquals(l1, long.MinValue);

		l1 = Fields.HexToLong("FFfffFfF"); // mix case
		assertEquals(l1, 4294967295L);

		try {
			l1 = Fields.HexToLong("abcdef123456789aa"); // 17 chars
			fail();
		}
		catch(FormatException e){
			// expect this
		}

		try {
			l1 = Fields.HexToLong("DeADC0dER"); // invalid char
			fail();
		}
		catch(FormatException e){
			// expect this
		}

		// see javadoc
		l1 = Fields.HexToLong(Java.LongToHexString(20));
		assertEquals(20, l1);

		l1 = Fields.HexToLong(Java.LongToHexString(long.MinValue));
		assertEquals(long.MinValue, l1);

		// see javadoc
		try {
			string longAsString = Java.LongToString(-1, 16);
			l1 = Fields.HexToLong(longAsString);
			fail();
		}
		catch(FormatException e) {
			// expect this
		}
	}

	[Fact]
	public void TestHexToInt() {

		int i1 = Fields.HexToInt("0");
		assertEquals(i1, 0);

		i1 = Fields.HexToInt("000000");
		assertEquals(i1, 0);

		i1 = Fields.HexToInt("1");
		assertEquals(i1, 1);

		i1 = Fields.HexToInt("a");
		assertEquals(i1, 10);

		i1 = Fields.HexToInt("ff");
		assertEquals(i1, 255);

		i1 = Fields.HexToInt("80000000");
		assertEquals(i1, int.MinValue);

		i1 = Fields.HexToInt("0000000080000000"); // 16 chars
		assertEquals(i1, int.MinValue);

		i1 = Fields.HexToInt("7fffffff");
		assertEquals(i1, int.MaxValue);

		try {
			i1 = Fields.HexToInt("0123456789abcdef0"); // 17 chars
			fail();
		}
		catch(FormatException e){
			// expect this
		}

		try {
			i1 = Fields.HexToInt("C0dER"); // invalid char
			fail();
		}
		catch(FormatException e){
			// expect this
		}

		// see javadoc
		i1 = Fields.HexToInt(Java.IntToHexString(20));
		assertEquals(20, i1);

		i1 = Fields.HexToInt(Java.LongToHexString(int.MinValue));
		assertEquals(int.MinValue, i1);

		// see javadoc
		try {
			string integerAsString = Java.LongToString(-1, 16);
			i1 = Fields.HexToInt(integerAsString);
			fail();
		}
		catch(FormatException e) {
			// expect this
		}
	}

	[Fact]
	public void TestStringToBool() {
		assertTrue(Fields.StringToBool("true"));
		assertTrue(Fields.StringToBool("TRUE"));
		assertFalse(Fields.StringToBool("false"));
		assertFalse(Fields.StringToBool("FALSE"));

		try {
			Fields.StringToBool("Free Tibet");
			fail();
		}
		catch(FormatException e) {
			// expect this
		}

		try {
			Fields.StringToBool(null);
			fail();
		}
		catch(FormatException e) {
			// expect this
		}
	}

	[Fact]
	public void TestStringToBoolWithDefault() {
		assertTrue(Fields.StringToBool("true", false));
		assertFalse(Fields.StringToBool("false", true));
		assertTrue(Fields.StringToBool("TruE", false));
		assertFalse(Fields.StringToBool("faLSE", true));
		assertTrue(Fields.StringToBool("trueXXX", true));
		assertFalse(Fields.StringToBool("XXXFalse", false));
		assertTrue(Fields.StringToBool(null, true));
	}

	[Fact]
	public void TestBoolToString() {
		assertEquals(Fields.BoolToString(true), "true");
		assertEquals(Fields.BoolToString(false), "false");
	}

	[Fact]
	public void TestCommaListFromString() {
		string[] expected = new string[] {"one", "two", "three", "four"};
		string[] actual = Fields.CommaList("one,two,     three    ,  four");

		for(int i = 0; i < expected.Length; i++) {
			assertEquals(expected[i], actual[i]);
		}

		// null
		assertNull(Fields.CommaList((string)null));

		// no items
		expected = new string[] {};
		actual = Fields.CommaList("");

		assertTrue(expected.Length == actual.Length);
	}

	[Fact]
	public void TestStringArrayToCommaList() {

		string[] input = new string[] { "one", "two", "three", "four" };

		string expected = "one,two,three,four";
		string actual = Fields.CommaList(input);

		assertEquals(expected, actual);

		// empty
		input = new string[] {};

		expected = "";
		actual = Fields.CommaList(input);

		assertEquals(expected, actual);
	}

	[Fact]
	public void TestHashcodeForByteArray() {
		byte[] input = new byte[] { 0, 1, 2, 3, 4, 5, 6, 7 };

		assertEquals(67372036, Fields.HashCode(input));

		// empty
		input = new byte[] {};

		assertEquals(0, Fields.HashCode(input));
	}

	[Fact]
	public void TestLongHashcode() {

		byte[] b1 = new byte[] { 1, 1, 2, 2, 3, 3 };
		byte[] b2 = new byte[] { 2, 2, 3, 3, 4, 4 };
		byte[] b3 = new byte[] { 1, 1, 2, 2, 3, 3 };

		long l1 = Fields.LongHashCode(b1);
		long l2 = Fields.LongHashCode(b2);
		long l3 = Fields.LongHashCode(b3);

		assertFalse(l1.Equals(l2));
		assertFalse(l2.Equals(l3));
		assertTrue(l3.Equals(l1)); // should be same due to Fields.longHashcode
	}

	[Fact]
	public void TestIntsToBytes() {
		int[] longs = new int[] {};
		DoRoundTripIntsArrayToBytesArray(longs);

		longs = new int[] {int.MinValue};
		DoRoundTripIntsArrayToBytesArray(longs);

		longs = new int[] {0, int.MaxValue, int.MinValue};
		DoRoundTripIntsArrayToBytesArray(longs);

		longs = new int[] {33685760, 51511577};
		DoRoundTripIntsArrayToBytesArray(longs);
	}

	private void DoRoundTripIntsArrayToBytesArray(int[] ints) {
		byte[] bytes = Fields.IntsToBytes(ints);
		Assert.True((bytes.Length == ints.Length * 4));
		int[] outLongs = Fields.BytesToInts(bytes);
		for(int i = 0; i < ints.Length; i++) {
			assertTrue(outLongs[i] == ints[i]);
		}
		assertEquals(outLongs.Length, ints.Length);
	}

	[Fact]
	public void TestBytesToLongsException() {
		byte[] bytes = new byte[3];
		try {
			Fields.BytesToLongs(bytes, 0, bytes.Length);
			fail();
		}
		catch(ArgumentException e){
			// expect this
		}
	}

	[Fact]
	public void TestBytesToInt() {

		byte[] bytes = new byte[] { 0, 1, 2, 2 };

		int outLong = Fields.BytesToInt(bytes, 0);
		assertEquals(outLong, 33685760);

		DoTestRoundTripBytesArrayToInt(bytes);

		bytes = new byte[] {};
		try{
			DoTestRoundTripBytesArrayToInt(bytes);
			fail();
		}
		catch(ArgumentException e) {
			//expect this
		}

		bytes = new byte[] {1, 1, 1, 1};
		DoTestRoundTripBytesArrayToInt(bytes);
	}

	private void DoTestRoundTripBytesArrayToInt(byte[] inBytes) {

		int outLong = Fields.BytesToInt(inBytes, 0);
		byte[] outBytes = Fields.IntToBytes(outLong);
		for(int i = 0; i < inBytes.Length; i++) {
			assertEquals(outBytes[i], inBytes[i]);
		}
		assertEquals(outBytes.Length, inBytes.Length);
	}

	[Fact]
	public void TestLongsToBytes() {
		long[] longs = new long[] {};
		DoRoundTripLongsArrayToBytesArray(longs);

		longs = new long[] {long.MinValue};
		DoRoundTripLongsArrayToBytesArray(longs);

		longs = new long[] {0L, long.MaxValue, long.MinValue};
		DoRoundTripLongsArrayToBytesArray(longs);

		longs = new long[] {3733393793879837L};
		DoRoundTripLongsArrayToBytesArray(longs);
	}

	private void DoRoundTripLongsArrayToBytesArray(long[] longs) {
		byte[] bytes = Fields.LongsToBytes(longs);
		Assert.True((bytes.Length == longs.Length * 8));
		long[] outLongs = Fields.BytesToLongs(bytes);
		for(int i = 0; i < longs.Length; i++) {
			assertTrue(outLongs[i] == longs[i]);
		}
		assertEquals(outLongs.Length, longs.Length);
	}

	[Fact]
	public void TestBytesToLongException() {
		byte[] bytes = new byte[3];
		try {
			Fields.BytesToLongs(bytes, 0, bytes.Length);
			fail();
		}
		catch(ArgumentException e){
			// expect this
		}
	}

	[Fact]
	public void TestBytesToLong() {

		byte[] bytes = new byte[] { 0, 1, 2, 2, 1, 3, 6, 7 };

		long outLong = Fields.BytesToLong(bytes);
		assertEquals(outLong, 506095310989295872L);

		DoTestRoundTripBytesArrayToLong(bytes);

		bytes = new byte[] {};
		try{
			DoTestRoundTripBytesArrayToLong(bytes);
			fail();
		}
		catch(ArgumentException e) {
			//expect this
		}

		bytes = new byte[] {1, 1, 1, 1, 1, 1, 1, 1};
		DoTestRoundTripBytesArrayToLong(bytes);

	}

	private void DoTestRoundTripBytesArrayToLong(byte[] inBytes) {

		long outLong = Fields.BytesToLong(inBytes);
		byte[] outBytes = Fields.LongToBytes(outLong);
		for(int i = 0; i < inBytes.Length; i++) {
			assertEquals(outBytes[i], inBytes[i]);
		}
		assertEquals(outBytes.Length, inBytes.Length);
	}

	[Fact]
	public void TestTrimLines() {
		assertEquals("", Fields.TrimLines(""));
		assertEquals("", Fields.TrimLines("\n"));
		assertEquals("a\n", Fields.TrimLines("a"));
		assertEquals("a\n", Fields.TrimLines("a\n"));
		assertEquals("a\n", Fields.TrimLines(" a\n"));
		assertEquals("a\n", Fields.TrimLines(" a \n"));
		assertEquals("a\n", Fields.TrimLines(" a\n"));
		assertEquals("a\n", Fields.TrimLines("\na"));
		assertEquals("a\n", Fields.TrimLines("\na\n"));
		assertEquals("a\nb\n", Fields.TrimLines("a\nb"));
	}
	
	[Fact]
	public void TestGetDigits() {
		assertEquals(1, Fields.GetDigits("1.0", 0, true));
		assertEquals(0, Fields.GetDigits("1.0", 0, false));
		assertEquals(1, Fields.GetDigits("1.0", 1, false));
		assertEquals(0, Fields.GetDigits("1.0", 1, true));
		assertEquals(1, Fields.GetDigits("1.0", 2, true));
		assertEquals(0, Fields.GetDigits("1.0", 2, false));
		JavaRandom r = new JavaRandom(88888);
		for(int i=0;i<1024;i++) {
			int digits = r.NextInt(20)+1;
			int nonDigits = r.NextInt(20)+1;
			int digits2 = r.NextInt(20)+1;
			string s = GenerateDigits(r, digits) + GenerateNonDigits(r, nonDigits) + GenerateDigits(r, digits2);
			assertEquals(0, Fields.GetDigits(s, 0, false));
			assertEquals(digits, Fields.GetDigits(s, 0, true));
			assertEquals(nonDigits, Fields.GetDigits(s, digits, false));
			assertEquals(0, Fields.GetDigits(s, digits, true));
			assertEquals(digits2, Fields.GetDigits(s, digits+nonDigits, true));
			assertEquals(0, Fields.GetDigits(s, digits+nonDigits, false));
		}
	}

	private string GenerateDigits(JavaRandom r, int count) {
		System.Text.StringBuilder sb = new System.Text.StringBuilder(count);
		for(int i=0;i<count;i++) {
			char c = '0';
			c = (char)(c + r.NextInt(10));
			sb.Append(c);
		}
		return sb.ToString();
	}
	
	private string GenerateNonDigits(JavaRandom r, int count) {
		string ALPHABET = "abcdefghijklmnopqrstuvwxyz";
		string NONDIGITS = "./\\_=+:"+ALPHABET+ALPHABET.ToUpperInvariant();
		System.Text.StringBuilder sb = new System.Text.StringBuilder(count);
		for(int i=0;i<count;i++)
			sb.Append(NONDIGITS[r.NextInt(NONDIGITS.Length)]);
		return sb.ToString();
	}
	
	[Fact]
	public void TestCompareVersion() {
		CheckCompareVersionLessThan("1.0", "1.1");
		CheckCompareVersionLessThan("1.0", "1.01");
		CheckCompareVersionLessThan("1.0", "2.0");
		CheckCompareVersionLessThan("1.0", "11.0");
		CheckCompareVersionLessThan("1.0", "1.0.1");
		CheckCompareVersionLessThan("1", "1.1");
		CheckCompareVersionLessThan("1", "2");
		CheckCompareVersionLessThan("test 1.0", "test 1.1");
		CheckCompareVersionLessThan("best 1.0", "test 1.0");
		CheckCompareVersionLessThan("test 1.0", "testing 1.0");
		CheckCompareVersionLessThan("1.0", "test 1.0");
	}

	private void CheckCompareVersionLessThan(string a, string b) {
		CheckCompareVersionEquals(a, a);
		CheckCompareVersionEquals(b, b);
		Assert.True((Fields.CompareVersion(a, b) < 0));
		Assert.True((Fields.CompareVersion(b, a) > 0));
	}

	private void CheckCompareVersionEquals(string a, string b) {
		assertEquals(0, Fields.CompareVersion(a, b));
	}

	public void TestStringToLongOverflow() {
		try {
			Fields.ParseLong("9999999999GiB");
			fail("Missing overflow exception");
		} catch (FormatException e) {
			assertEquals("long overflow", e.Message);
		}
	}
}
