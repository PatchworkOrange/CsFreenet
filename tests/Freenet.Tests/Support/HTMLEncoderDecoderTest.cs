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
 * Test case for {@link freenet.support.HTMLEncoder} and 
 * {@link freenet.support.HTMLDecoder} classes.
 * 
 * @author Alberto Bacchelli &lt;sback@freenetproject.org&gt;
 */
public class HTMLEncoderDecoderTest {
	
	private static char WHITESPACE = '\u0020';
	private static char TAB = '\t';
	private static char UNIX_NEWLINE = '\n';
	private static char MAC_NEWLINE = '\r';
	private static char CONTROL = '\u000c';
	private static char ZEROWIDTHSPACE = '\u200b';
	
	/**
	 * Tests decode(string) method
	 * trying to decode entity by entity
	 */
	[Fact]
	public void TestDecodeSingleEntities() {
		for (int i =0; i<UTFUtil.HTML_ENTITIES_UTF.Length; i++)
			assertEquals(HTMLDecoder.Decode(UTFUtil.HTML_ENTITIES_UTF[i][1]),UTFUtil.HTML_ENTITIES_UTF[i][0]);
	}
	
	/**
	 * Tests decode(string) method
	 * trying to decode a long string
	 * with all possible entity appended
	 */
	[Fact]
	public void TestDecodeAppendedEntities() {
		StringBuilder toDecode = new StringBuilder();
		StringBuilder expected = new StringBuilder();
		for (int i =0; i<UTFUtil.HTML_ENTITIES_UTF.Length; i++) {
			toDecode.Append(UTFUtil.HTML_ENTITIES_UTF[i][1]);
			expected.Append(UTFUtil.HTML_ENTITIES_UTF[i][0]);
		}
		assertEquals(HTMLDecoder.Decode(toDecode.ToString()),expected.ToString());
	}
	
	/**
	 * Tests decode(string) method
	 * trying to decode incomplete entities.
	 * The incomplete entity must remain
	 * the same as before encoding
	 */
	[Fact]
	public void TestDecodeIncomplete() {
		//without ending semicolon
		assertEquals(HTMLDecoder.Decode("&Phi"),"&Phi");
		//an Entity without a char, 
		//which means a not existing Entity 
		assertEquals(HTMLDecoder.Decode("&Ph;"),"&Ph;");
		//without ash
		assertEquals(HTMLDecoder.Decode("&1234;"),"&1234;");
		//without ampersand
		assertEquals(HTMLDecoder.Decode("Phi;"),"Phi;");
		//emtpy string
		assertEquals(HTMLDecoder.Decode(""),"");
	}
	
	/**
	 * Tests compact(string) method
	 * trying to compact string with
	 * repeated whitespaces of every kind
	 * (e.g. tabs,newline,space).
	 */
	[Fact]
	public void TestCompactRepeated(){
		StringBuilder[] strBuffer = new StringBuilder[6];
		for (int i = 0; i < strBuffer.Length; i++)
			strBuffer[i] = new StringBuilder();
		
		for (int i=0;i<100;i++) {
			//adding different "whitespaces"
			strBuffer[0].Append(WHITESPACE);
			strBuffer[1].Append(TAB);
			strBuffer[2].Append(UNIX_NEWLINE);
			strBuffer[3].Append(MAC_NEWLINE);
			strBuffer[4].Append(CONTROL);
			strBuffer[5].Append(ZEROWIDTHSPACE);
			
			for (int j = 0; j < strBuffer.Length; j++)
				assertEquals(" ",
						HTMLDecoder.Compact(strBuffer[j].ToString()));
		}
	}
	
	/**
	 * Tests compact(string) method
	 * with each kind of "whitespace"
	 */
	[Fact]
	public void TestCompactMixed(){
		string toCompact = "\u0020"+"\t"+"\n"+"\r"+"\u200b"+"\u000c";
		assertEquals(HTMLDecoder.Compact(toCompact)," ");
	}
	
	/**
	 * Tests isWhiteSpace() method
	 * against all possible HTML white space
	 * type
	 */
	[Fact]
	public void TestIsWhiteSpace() {
		assertTrue(HTMLDecoder.IsWhitespace(WHITESPACE));
		assertTrue(HTMLDecoder.IsWhitespace(TAB));
		assertTrue(HTMLDecoder.IsWhitespace(UNIX_NEWLINE));
		assertTrue(HTMLDecoder.IsWhitespace(MAC_NEWLINE));
		assertTrue(HTMLDecoder.IsWhitespace(CONTROL));
		assertTrue(HTMLDecoder.IsWhitespace(ZEROWIDTHSPACE));
	}


}
