using Freenet.Compat;
using Freenet.Support;
using Freenet.Tests;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

public class URIPreEncoderTest {

	private string prtblAscii = new string(UTFUtil.PRINTABLE_ASCII);
	private string stressedUTF_8Chars = new string(UTFUtil.STRESSED_UTF);
	public static string allChars = new string(UTFUtil.ALL_CHARACTERS);
	
	private bool ContainsOnlyValidChars(string aString) {
		char eachChar;
		for (int i = 0; i < aString.Length; i++) {
			eachChar = aString[i];
			if (URIPreEncoder.allowedChars.IndexOf(eachChar) < 0)
				return false;
		}
		return true;
	}
	
	
	[Fact]
	public void TestEncode() {
		string toEncode = prtblAscii+stressedUTF_8Chars;
		string encoded = URIPreEncoder.Encode(toEncode);
		assertTrue(ContainsOnlyValidChars(encoded));
		
		encoded = URIPreEncoder.Encode(allChars);
		assertTrue(ContainsOnlyValidChars(encoded));
	}

	
	[Fact]
	public void TestEncodeURI() {
	}

}
