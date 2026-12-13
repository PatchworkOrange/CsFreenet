using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

using Xunit;
using ParsedTag = Freenet.Client.Filter.HTMLFilter.ParsedTag;
using TagVerifier = Freenet.Client.Filter.HTMLFilter.TagVerifier;

namespace Freenet.Client.Filter.Tests;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public class TagVerifierTest {
	private const string BASE_URI_PROTOCOL = "http";
	private const string BASE_URI_CONTENT = "localhost:8888";
	private const string BASE_KEY = "USK@0I8gctpUE32CM0iQhXaYpCMvtPPGfT4pjXm01oid5Zc,3dAcn4fX2LyxO6uCnWFTx-2HKZ89uruurcKwLSCxbZ4,AQACAAE/Ultimate-Freenet-Index/55/";
	private static readonly string ALT_BASE_URI = BASE_URI_PROTOCOL+"://"+BASE_URI_CONTENT+'/'+BASE_KEY;
	
	string tagname;
	IDictionary<string, string> attributes;
	ParsedTag htmlTag;
	TagVerifier verifier;
	HTMLFilter filter;
	HTMLFilter.HTMLParseContext pc;

	public TagVerifierTest() => SetUp();

	public void SetUp() {
		filter = new HTMLFilter();
		attributes = new OrderedDictionary<string, string>();
		pc = new HTMLFilter.HTMLParseContext(filter, null, null, "utf-8", new GenericReadFilterCallback(new JavaURI(ALT_BASE_URI), null, null, null), false);
	}

	// @After
	public void TearDown() {
		filter = null;
		attributes = null;
		pc = null;
		tagname = null;
		verifier = null;
		htmlTag = null;
	}

	[Fact]
	public void TestHTMLTagWithInvalidNS() {
		tagname = "html";
		verifier = HTMLFilter.allowedTagsVerifiers.JGet(tagname);

		//Place an invalid namespace into the tag
		attributes.JPut("xmlns", "http://www.w3.org/1909/xhtml");
		//Place a unparsed attribute into the tag
		attributes.JPut("version", "-//W3C//DTD HTML 4.01 Transitional//EN");

		htmlTag = new ParsedTag(tagname, attributes);
		string HTML_INVALID_XMLNS = "<html version=\"-//W3C//DTD HTML 4.01 Transitional//EN\" />";

		Assert.Equal(HTML_INVALID_XMLNS, verifier.Sanitize(htmlTag, pc).ToString());
	}

	[Fact]
	public void TestLinkTag() {
		tagname = "link";
		verifier = HTMLFilter.allowedTagsVerifiers.JGet(tagname);

		attributes.JPut("rel", "stylesheet");
		attributes.JPut("type", "text/css");
		attributes.JPut("target", "_blank");
		attributes.JPut("media", "print, handheld");
		attributes.JPut("href", "foo.css");

		htmlTag = new ParsedTag(tagname, attributes);

		string LINK_STYLESHEET = "<link rel=\"stylesheet\" type=\"text/css\" target=\"_blank\" media=\"print, handheld\" href=\"foo.css?type=text/css&amp;maybecharset=utf-8\" />";

		Assert.Equal(LINK_STYLESHEET, verifier.Sanitize(htmlTag, pc).ToString());
	}

	[Fact]
	public void TestMetaTagHTMLContentType() {
		tagname = "meta";
		verifier = HTMLFilter.allowedTagsVerifiers.JGet(tagname);

		attributes.JPut("http-equiv","Content-type");
		attributes.JPut("content","text/html; charset=UTF-8");
		htmlTag = new ParsedTag(tagname, attributes);

		Assert.Equal(htmlTag.ToString(), verifier.Sanitize(htmlTag, pc).ToString());
	}

	[Fact]
	public void TestMetaTagXHTMLContentType() {
		tagname = "meta";
		verifier = HTMLFilter.allowedTagsVerifiers.JGet(tagname);

		attributes.JPut("http-equiv","Content-type");
		attributes.JPut("content","application/xhtml+xml; charset=UTF-8");
		htmlTag = new ParsedTag(tagname, attributes);

		Assert.Equal(htmlTag.ToString(), verifier.Sanitize(htmlTag, pc).ToString());
	}

	[Fact]
	public void TestMetaTagSpider() {
		tagname = "meta";
		verifier = HTMLFilter.allowedTagsVerifiers.JGet(tagname);

		attributes.JPut("name","robots");
		attributes.JPut("content","none, noindex, nofollow, noarchive, nosnippet, nocache");
		htmlTag = new ParsedTag(tagname, attributes);

		Assert.Equal(htmlTag.ToString(), verifier.Sanitize(htmlTag, pc).ToString());

		attributes.JPut("name","robots");
		attributes.JPut("content","noindex,invalid");
		htmlTag = new ParsedTag(tagname, attributes);

		ParsedTag htmlTagFiltered;
		attributes.JPut("content","noindex");
		htmlTagFiltered = new ParsedTag(tagname, attributes);
		Assert.Equal(htmlTagFiltered.ToString(), verifier.Sanitize(htmlTag, pc).ToString());
	}

	[Fact]
	public void TestMetaTagUnknownContentType() {
		tagname = "meta";
		verifier = HTMLFilter.allowedTagsVerifiers.JGet(tagname);

		attributes.JPut("http-equiv","Content-type");
		attributes.JPut("content","want/fishsticks; charset=UTF-8");
		htmlTag = new ParsedTag(tagname, attributes);

		Assert.ThrowsAny<DataFilterException>(() => verifier.Sanitize(htmlTag, pc));
	}

	[Fact]
	public void TestBodyTag() {
		tagname = "body";
		verifier = HTMLFilter.allowedTagsVerifiers.JGet(tagname);

		attributes.JPut("bgcolor", "pink");
		//Let's pretend the following is malicious JavaScript
		attributes.JPut("onload", "evil_scripting_magic");

		htmlTag = new ParsedTag(tagname, attributes);

		string BODY_TAG = "<body bgcolor=\"pink\" />";

		Assert.Equal(BODY_TAG, verifier.Sanitize(htmlTag, pc).ToString());
	}

	[Fact]
	public void TestFormTag() {
		tagname = "form";
		verifier = HTMLFilter.allowedTagsVerifiers.JGet(tagname);

		attributes.JPut("method", "POST");
		//Place a bad charset into the tag. This will get replaced with utf-8
		attributes.JPut("accept-charset", "iso-8859-1");
		attributes.JPut("action", "/library/");

		htmlTag = new ParsedTag(tagname, attributes);
		string FORM_TAG = "<form method=\"POST\" accept-charset=\"UTF-8\" action=\"/library/\" enctype=\"multipart/form-data\" />";

		Assert.Equal(FORM_TAG, verifier.Sanitize(htmlTag, pc).ToString());
	}

	[Fact]
	public void TestInvalidFormMethod() {
		tagname = "form";
		verifier = HTMLFilter.allowedTagsVerifiers.JGet(tagname);

		attributes.JPut("method", "INVALID_METHOD");
		attributes.JPut("action", "/library/");

		htmlTag = new ParsedTag(tagname, attributes);

		Assert.Null(verifier.Sanitize(htmlTag, pc));
	}

	[Fact]
	public void TestValidInputTag() {
		string[] types = new string[]{
			"TEXT",
			"password",
			"Checkbox",
			"radio",
			"SUBMIT",
			"rEsEt",
			// no ! file
			"hidden",
			"image",
			"button",
			"email",
			"number",
			"search",
			"tel",
			"url"
		};

		tagname = "input";
		verifier = HTMLFilter.allowedTagsVerifiers.JGet(tagname);

		htmlTag = new ParsedTag(tagname, attributes);
		Assert.Equal(htmlTag.ToString(), verifier.Sanitize(htmlTag, pc).ToString());

		foreach (string t in types) {
			attributes.JPut("type", t);
			htmlTag = new ParsedTag(tagname, attributes);
			Assert.Equal(htmlTag.ToString(), verifier.Sanitize(htmlTag, pc).ToString());
		}
	}

	[Fact]
	public void TestInvalidInputTag() {
		string[] types = new string[]{
			"file",
			"FILE",
			"INVALID_TYPE",
		};

		tagname = "input";
		verifier = HTMLFilter.allowedTagsVerifiers.JGet(tagname);

		foreach (string t in types) {
			attributes.JPut("type", t);
			htmlTag = new ParsedTag(tagname, attributes);
			Assert.Null(verifier.Sanitize(htmlTag, pc));
		}
	}
}
