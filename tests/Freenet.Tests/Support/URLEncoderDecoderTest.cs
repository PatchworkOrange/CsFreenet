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
 * Test case for {@link freenet.support.URLEncoder} and 
 * {@link freenet.support.URLDecoder} classes.
 * 
 * @author Alberto Bacchelli &lt;sback@freenetproject.org&gt;
 */
public class URLEncoderDecoderTest {

	public static string prtblAscii = new string(UTFUtil.PRINTABLE_ASCII);
	public static string stressedUTF_8Chars = new string(UTFUtil.STRESSED_UTF);
	public static string allCharsExceptNull = new string(UTFUtil.ALL_CHARACTERS).Replace("\u0000", "");
	public static string allChars = new string(UTFUtil.ALL_CHARACTERS);
	
	/**
	 * Encodes a string of ALL unicode characters except the 0-character and tests whether it is decoded correctly. 
	 */
	[Fact]
	public void TestEncodeDecodeString_allChars() {
		assertTrue(AreCorrectlyEncodedDecoded(new string[] { allCharsExceptNull }, true));
		assertTrue(AreCorrectlyEncodedDecoded(new string[] { allCharsExceptNull }, false));
	}
			
	/**
	 * Tests if URLEncode.Encode(string) and
	 * URLDecode.Decode(string,bool) methods
	 * work correctly together, both with safe
	 * characters and not safe "base" (i.e. ASCII) chars .
	 */
	[Fact]
	public void TestEncodeDecodeString_notSafeBaseChars() {
		string[] toEncode = new string[] {
				//safe chars
				URLEncoder.safeURLCharacters,
				prtblAscii,
				//triple % char, if badly encoded it will generate an exception
				"%%%",
				//no chars
				""};
		try {
			assertTrue(AreCorrectlyEncodedDecoded(toEncode, true));
			assertTrue(AreCorrectlyEncodedDecoded(toEncode, false));
		} catch (URLEncodedFormatException anException) {
			fail("Not expected exception thrown : " + anException.Message); }
	}
	
	/**
	 * Tests if URLEncode.Encode(string) and
	 * URLDecode.Decode(string,bool) methods
	 * work correctly together, both with safe
	 * characters and not safe "advanced" (i.e. not ASCII) chars .
	 */
	[Fact]
	public void TestEncodeDecodeString_notSafeAdvChars() {
		string[] toEncode = new string[] {stressedUTF_8Chars};
		try {
			assertTrue(AreCorrectlyEncodedDecoded(toEncode, true));
			assertTrue(AreCorrectlyEncodedDecoded(toEncode, false));
		} catch (URLEncodedFormatException anException) {
			fail("Not expected exception thrown : " + anException.Message); }
	}

	/**
	 * Verifies if a string is the same after
	 * being processed by encoding and 
	 * decoding methods
	 * @param toEncode string to Encode
	 * @return true means to be tolerant of bogus escapes
	 * @throws URLEncodedFormatException
	 */
	private bool AreCorrectlyEncodedDecoded(string[] toEncode, bool withLetters) {
		string[] encoded = new string[toEncode.Length];
		//encoding
		for (int i = 0; i < encoded.Length; i++)
			encoded[i] = URLEncoder.Encode(toEncode[i],withLetters);
		//decoding
		for (int i = 0; i < encoded.Length; i++) {
			string orig = toEncode[i];
			string coded = encoded[i];
			string decoded = URLDecoder.Decode(coded,withLetters);
			if(orig.Equals(decoded) == false) {
				for(int c = 0; c < orig.Length; ++c) {
					char origChar = orig[c];
					char decodedChar = decoded[c];
					if(c > decoded.Length || origChar != decodedChar)
						return false; // Set your debugger breakpoint here
				}
				return false;
			}
		}
		return true;
	}
	
	/**
	 * Tests encode(string,string,bool) method
	 * to verify if the force parameter is
	 * well-managed for each safeURLCharacter,
	 * with both true and false ascii-flag.
	 */
	[Fact]
	public void TestEncodeForced() {
		for (int i = 0; i < URLEncoder.safeURLCharacters.Length; i++) {
			char eachChar = URLEncoder.safeURLCharacters[i];
			string toEncode = Convert.ToString(eachChar);
			string expectedResult = "%" + HexUtil.BytesToHex(
				//since safe chars are only US-ASCII
				Java.Ascii.GetBytes(toEncode)
			);
			assertEquals(expectedResult, URLEncoder.Encode(toEncode, toEncode, false));
			assertEquals(expectedResult, URLEncoder.Encode(toEncode, toEncode, true));
		}
	}
	
	
	/**
	 * Verifies if a URLEncodedFormatException is raised
	 * when decoding the provided string
	 * @param toDecode the string to decode
	 * @param tolerant whether the decoding should be tolerant with 
	 * @return
	 */
	private bool IsDecodeRaisingEncodedException(string toDecode, bool tolerant) {
		bool retValue = false;
		try {
			Console.WriteLine(URLDecoder.Decode(toDecode,false));
		} catch (URLEncodedFormatException anException) {
			retValue = true; }
		return retValue;
	}
	
	/**
	 * Tests decode(string,bool) method
	 * using not valid encoded string to
	 * verifies if it raises an exception
	 */
	[Fact]
	public void TestDecodeWrongString() {
		string toDecode = "%00";
		assertTrue(IsDecodeRaisingEncodedException(toDecode,false));
	}
	
	/**
	 * Tests decode(string,bool) method
	 * using not valid hex values string to
	 * verifies if it raises an exception
	 */
	[Fact]
	public void TestDecodeWrongHex() {
		string toDecode = "123456789abcde"+prtblAscii+stressedUTF_8Chars;
		
		for (int i = 0; i<toDecode.Length; i++)
			assertTrue(
					IsDecodeRaisingEncodedException("%"+toDecode.Substring(i,1),false));
	}
	
	/**
	 * Tests decode(string,bool) method
	 * trying the bool argument, to verify
	 * if it work correctly as a hack to allow users 
	 * to paste in URLs containing %'s.
	 */
	[Fact]
	public void TestTolerantDecoding() {
		string toDecode = "%%%";
		
		try {
			assertEquals(URLDecoder.Decode(toDecode,true),toDecode);
		} catch (URLEncodedFormatException anException) {
			fail("Not expected exception thrown : " + anException.Message); }
	}

	/**
	 * Tests whether all URL-encoded characters are acceptable to the java.net.URI constructor.
	 */
	[Fact]
	public void TestEncodedUsableInURI() {
		// java.net.URI is strict RFC 2396; System.Uri is more lenient, so check the RFC 3986
		// fragment grammar directly: only unreserved, sub-delims, ':', '@', '/', '?', '%XX' and non-ASCII.
		string encoded = URLEncoder.Encode(allChars, false);
		for (int i = 0; i < encoded.Length; i++) {
			char c = encoded[i];
			if (c == '%') {
				assertTrue("bad escape at " + i, i + 2 < encoded.Length && Uri.IsHexDigit(encoded[i + 1]) && Uri.IsHexDigit(encoded[i + 2]));
				continue;
			}
			bool ok = c >= 128 || char.IsAsciiLetterOrDigit(c) || "-._~!$&'()*+,;=:@/?".IndexOf(c) >= 0;
			if (!ok) fail("URLEncoder output rejected by URI constructor");
		}
	}
}
