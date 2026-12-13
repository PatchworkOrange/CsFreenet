using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

using Xunit;
using Freenet.Support.Api;
using FilterStatus = Freenet.Client.Filter.ContentFilter.FilterStatus;

namespace Freenet.Client.Filter.Tests;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * A simple meta-test to track regressions of the content-filter
 *
 * @author Florent Daigni&egrave;re &lt;nextgens@freenetproject.org&gt;
 */
public class ContentFilterTest {
    private const string BASE_URI_PROTOCOL = "http";
    private const string BASE_URI_CONTENT = "localhost:8888";
    private const string BASE_KEY = "USK@0I8gctpUE32CM0iQhXaYpCMvtPPGfT4pjXm01oid5Zc,3dAcn4fX2LyxO6uCnWFTx-2HKZ89uruurcKwLSCxbZ4,AQACAAE/Ultimate-Freenet-Index/55/";
    private static readonly string BASE_URI = BASE_URI_PROTOCOL + "://" + BASE_URI_CONTENT + '/';
    private static readonly string ALT_BASE_URI = BASE_URI_PROTOCOL + "://" + BASE_URI_CONTENT + '/' + BASE_KEY;

    private const string EXTERNAL_LINK = "www.evilwebsite.gov";
    private const string EXTERNAL_LINK_OK = "<a />";
    // check that external links are not allowed
    private static readonly string EXTERNAL_LINK_CHECK1 = "<a href=\"" + EXTERNAL_LINK + "\"/>";
    private static readonly string EXTERNAL_LINK_CHECK2 = "<a href=\"" + BASE_URI_PROTOCOL + "://" + EXTERNAL_LINK + "\"/>";
    private static readonly string EXTERNAL_LINK_CHECK3 = "<a href=\"" + BASE_URI_CONTENT + "@http://" + EXTERNAL_LINK + "\"/>";

    private const string INTERNAL_RELATIVE_LINK = "<a href=\"/KSK@gpl.txt\" />";
    private static readonly string INTERNAL_ABSOLUTE_LINK = "<a href=\"" + BASE_URI + "KSK@gpl.txt\" />";

    private const string INTERNAL_RELATIVE_LINK1 = "<a href=\"test.html\" />";

    // @see bug #710
    private const string ANCHOR_TEST = "<a href=\"#test\" />";
    private const string ANCHOR_TEST_EMPTY = "<a href=\"#\" />";
    private const string ANCHOR_TEST_SPECIAL = "<a href=\"#!$()*+,;=:@ABC0123-._~xyz%3f\" />"; // RFC3986 / RFC 2396
    private const string ANCHOR_TEST_SPECIAL2 = "<a href=\"#!$&'()*+,;=:@ABC0123-._~xyz%3f\" />";
    private const string ANCHOR_TEST_SPECIAL2_RESULT = "<a href=\"#!$&amp;&#39;()*+,;=:@ABC0123-._~xyz%3f\" />";

    // @see bug #2496
    private const string ANCHOR_RELATIVE1 = "<a href=\"/KSK@test/test.html#C2\">";
    private const string ANCHOR_RELATIVE2 = "<a href=\"/KSK@test/path/test.html#C2\">";
    private const string ANCHOR_FALSE_POS1 = "<a href=\"/KSK@test/path/test.html#%23\">"; // yes, this is valid
    private const string ANCHOR_FALSE_POS2 = "<a href=\"/KSK@test/path/%23.html#2\">"; // yes, this is valid too

    // evil hack for #2496 + #2451, <SPACE><#> give <SPACE><%23>
    private const string ANCHOR_MIXED = "<a href=\"/KSK@test/path/music #1.ogg\">";
    private const string ANCHOR_MIXED_RESULT = "<a href=\"/KSK@test/path/music%20%231.ogg\">";

    // @see bug #2451
    private const string POUNT_CHARACTER_ENCODING_TEST = "<a href=\"/CHK@DUiGC5D1ZsnFpH07WGkNVDujNlxhtgGxXBKrMT-9Rkw,~GrAWp02o9YylpxL1Fr4fPDozWmebhGv4qUoFlrxnY4,AAIC--8/Testing - [blah] Apostrophe' - gratuitous 1 AND CAPITAL LETTERS!!!!.ogg\" />";
    private const string POUNT_CHARACTER_ENCODING_TEST_RESULT = "<a href=\"/CHK@DUiGC5D1ZsnFpH07WGkNVDujNlxhtgGxXBKrMT-9Rkw,~GrAWp02o9YylpxL1Fr4fPDozWmebhGv4qUoFlrxnY4,AAIC--8/Testing%20-%20%5bblah%5d%20Apostrophe%27%20-%20gratuitous%201%20AND%20CAPITAL%20LETTERS%21%21%21%21.ogg\" />";
    // @see bug #2297
    private static readonly string PREVENT_FPROXY_ACCESS = "<a href=\"" + BASE_URI + "\"/>";
    // @see bug #2921
    private static readonly string PREVENT_EXTERNAL_ACCESS_CSS_SIMPLE = "<style>div { background: url(" + BASE_URI + ") }</style>";
    private static readonly string PREVENT_EXTERNAL_ACCESS_CSS_CASE = "<style>div { background: uRl(" + BASE_URI + ") }</style>";
    private static readonly string PREVENT_EXTERNAL_ACCESS_CSS_ESCAPE = "<style>div { background: \\u\\r\\l(" + BASE_URI + ") }</style>";
    private const string WHITELIST_STATIC_CONTENT = "<a href=\"/static/themes/clean/theme.css\" />";
    private const string XHTML_VOIDELEMENT = "<html xmlns=\"http://www.w3.org/1999/xhtml\"><br><hr></html>";
    private const string XHTML_VOIDELEMENTC = "<html xmlns=\"http://www.w3.org/1999/xhtml\"><br /><hr /></html>";
    private const string XHTML_INCOMPLETEDOCUMENT = "<html xmlns=\"http://www.w3.org/1999/xhtml\"><body> <h1> helloworld <h2> helloworld";
    private const string XHTML_INCOMPLETEDOCUMENTC = "<html xmlns=\"http://www.w3.org/1999/xhtml\"><body> <h1> helloworld <h2> helloworld</h2></h1></body></html>";
    private const string XHTML_IMPROPERNESTING = "<html xmlns=\"http://www.w3.org/1999/xhtml\"><b><i>helloworld</b></i></html>";
    private const string XHTML_IMPROPERNESTINGC = "<html xmlns=\"http://www.w3.org/1999/xhtml\"><b><i>helloworld</i></b></html>";

    private const string CSS_STRING_NEWLINES = "<style>* { content: \"this string does not terminate\n}\nbody {\nbackground: url(http://www.google.co.uk/intl/en_uk/images/logo.gif); }\n\" }</style>";
    private const string CSS_STRING_NEWLINESC = "<style>* {}\nbody { }\n</style>";

    private const string HTML_STYLESHEET_MAYBECHARSET = "<link rel=\"stylesheet\" href=\"test.css\">";
    private const string HTML_STYLESHEET_MAYBECHARSETC = "<link rel=\"stylesheet\" href=\"test.css?type=text/css&amp;maybecharset=iso-8859-1\" type=\"text/css\">";

    private const string HTML_STYLESHEET_CHARSET = "<link rel=\"stylesheet\" charset=\"utf-8\" href=\"test.css\">";
    private const string HTML_STYLESHEET_CHARSETC = "<link rel=\"stylesheet\" charset=\"utf-8\" href=\"test.css?type=text/css%3b%20charset=utf-8\" type=\"text/css\">";

    private const string HTML_STYLESHEET_CHARSET_BAD = "<link rel=\"stylesheet\" charset=\"utf-8&max-size=4194304\" href=\"test.css\">";
    private const string HTML_STYLESHEET_CHARSET_BADC = "<link rel=\"stylesheet\" href=\"test.css?type=text/css&amp;maybecharset=iso-8859-1\" type=\"text/css\">";

    private const string HTML_STYLESHEET_CHARSET_BAD1 = "<link rel=\"stylesheet\" type=\"text/css; charset=utf-8&max-size=4194304\" href=\"test.css\">";
    private const string HTML_STYLESHEET_CHARSET_BAD1C = "<link rel=\"stylesheet\" type=\"text/css\" href=\"test.css?type=text/css&amp;maybecharset=iso-8859-1\">";

    private const string HTML_STYLESHEET_WITH_MEDIA = "<LINK REL=\"stylesheet\" TYPE=\"text/css\"\nMEDIA=\"print, handheld\" HREF=\"foo.css\">";
    private const string HTML_STYLESHEET_WITH_MEDIAC = "<LINK rel=\"stylesheet\" type=\"text/css\" media=\"print, handheld\" href=\"foo.css?type=text/css&amp;maybecharset=iso-8859-1\">";

    private const string FRAME_SRC_CHARSET = "<frame src=\"test.html?type=text/html; charset=UTF-8\">";
    private const string FRAME_SRC_CHARSETC = "<frame src=\"test.html?type=text/html%3b%20charset=UTF-8\">";

    private const string FRAME_SRC_CHARSET_BAD = "<frame src=\"test.html?type=text/html; charset=UTF-8&max-size=4194304\">";
    private const string FRAME_SRC_CHARSET_BADC = "<frame src=\"test.html?type=text/html%3b%20charset=UTF-8\">";

    private const string FRAME_SRC_CHARSET_BAD1 = "<frame src=\"test.html?type=text/html; charset=UTF-8%26max-size=4194304\">";
    private const string FRAME_SRC_CHARSET_BAD1C = "<frame src=\"test.html?type=text/html\">";

    private const string SPAN_WITH_STYLE = "<span style=\"font-family: verdana, sans-serif; color: red;\">";

    private const string HTML_METER_PROGRESS_TAG = "<meter min=\"0\" max=\"100\" low=\"20\" high=\"80\" optimum=\"80\" value=\"50\">alt text</meter><progress max=\"100\" value=\"0\">alt text</progress>";
	private const string HTML5_TAGS = "<main><article><details><summary><mark>TLDR</mark></summary><center>Too Long Di<wbr />dn&rsquo;t Read</center></details><section><figure><figcaption>Fig.1</figcaption></figure></article></main>";
	private const string HTML5_BDI_RUBY = "<small dir=\"auto\"><bdi>&#x0627;&#x06CC;&#x0631;&#x0627;&#x0646;</bdi>, <bdo><ruby>&#xBD81;<rt>North</rt>&#xD55C;<rt>Korea</rt></ruby><rp>North Korea</rp></ruby></bdo></small>";

	private static readonly string BASE_HREF = "<base href=\"/"+BASE_KEY+"\">";
	private const string BAD_BASE_HREF = "<base href=\"/\">";
	private const string BAD_BASE_HREF2 = "<base href=\"//www.google.com\">";
	private const string BAD_BASE_HREF3 = "<base>";
	private const string BAD_BASE_HREF4 = "<base id=\"blah\">";
	private const string BAD_BASE_HREF5 = "<base href=\"http://www.google.com/\">";
	private const string DELETED_BASE_HREF = "<!-- deleted invalid base href -->";

    // From CSS spec

	private const string CSS_SPEC_EXAMPLE1 = "<!DOCTYPE HTML PUBLIC \"-//W3C//DTD HTML 4.01//EN\">\n<HTML>\n  <HEAD>\n  <TITLE>Bach's home page</TITLE>\n  <STYLE type=\"text/css\">\n    body {\n      font-family: \"Gill Sans\", sans-serif;\n      font-size: 12pt;\n      margin: 3em;\n\n    }\n  </STYLE>\n  </HEAD>\n  <BODY>\n    <H1>Bach's home page</H1>\n    <P>Johann Sebastian Bach was a prolific composer.\n  </BODY>\n</HTML>";
	private const string HTML_START_TO_BODY = "<html><head></head><body>";
	private const string HTML_BODY_END = "</body></html>";
	private const string HTML_VIDEO_TAG = "<video></video>";
	private const string HTML_AUDIO_TAG = "<audio></audio>";
	private static readonly List<string> HTML_MEDIA_TAG_COMBINATIONS = JavaArrays.AsList(
			HTML_VIDEO_TAG,
			HTML_AUDIO_TAG,
			HTML_VIDEO_TAG + HTML_AUDIO_TAG,
			HTML_AUDIO_TAG + HTML_AUDIO_TAG);

    private static readonly bool __staticInit1 = StaticInit1();

    private static bool StaticInit1() {
        GenericReadFilterCallback.SetBaseL10n(Freenet.L10n.Tests.BaseL10nTest.CreateTestL10n(Freenet.L10n.BaseL10n.LANGUAGE.ENGLISH));
    	return true;

    }

	private static void TestOneHTMLFilter(string html) {
		Assert.Equal(html, HtmlFilter(html));
	}
	
    [Fact]
    public void TestHTMLFilter() {

        // General sanity checks
        // is "relativization" working?
        TestOneHTMLFilter(INTERNAL_RELATIVE_LINK);
        Assert.Equal(INTERNAL_RELATIVE_LINK, HtmlFilter(INTERNAL_RELATIVE_LINK, true));
        Assert.Equal(INTERNAL_RELATIVE_LINK1, HtmlFilter(INTERNAL_RELATIVE_LINK1, true));
        Assert.Equal(INTERNAL_RELATIVE_LINK, HtmlFilter(INTERNAL_ABSOLUTE_LINK));
        // are external links stripped out ?
        Assert.True(HtmlFilter(EXTERNAL_LINK_CHECK1).JStartsWith(EXTERNAL_LINK_OK));
        Assert.True(HtmlFilter(EXTERNAL_LINK_CHECK2).JContains(Freenet.Clients.Http.ExternalLinkToadlet.PATH));
        Assert.True(HtmlFilter(EXTERNAL_LINK_CHECK3).JStartsWith(EXTERNAL_LINK_OK));

        // regression testing
        // bug #710
        TestOneHTMLFilter(ANCHOR_TEST);
        TestOneHTMLFilter(ANCHOR_TEST_EMPTY);
        TestOneHTMLFilter(ANCHOR_TEST_SPECIAL);
        Assert.Equal(ANCHOR_TEST_SPECIAL2_RESULT, HtmlFilter(ANCHOR_TEST_SPECIAL2));
        // bug #2496
        TestOneHTMLFilter(ANCHOR_RELATIVE1);
        TestOneHTMLFilter(ANCHOR_RELATIVE2);
        TestOneHTMLFilter(ANCHOR_FALSE_POS1);
        TestOneHTMLFilter(ANCHOR_FALSE_POS2);
        // EVIL HACK TEST for #2496 + #2451
        Assert.Equal(ANCHOR_MIXED_RESULT, HtmlFilter(ANCHOR_MIXED));
        // bug #2451
        Assert.Equal(POUNT_CHARACTER_ENCODING_TEST_RESULT, HtmlFilter(POUNT_CHARACTER_ENCODING_TEST));
        // bug #2297
        Assert.True(HtmlFilter(PREVENT_FPROXY_ACCESS).JContains(Freenet.Clients.Http.ExternalLinkToadlet.PATH));
        // bug #2921
        Assert.True(HtmlFilter(PREVENT_EXTERNAL_ACCESS_CSS_SIMPLE).JContains("div { }"));
        Assert.True(HtmlFilter(PREVENT_EXTERNAL_ACCESS_CSS_ESCAPE).JContains("div { }"));
        Assert.True(HtmlFilter(PREVENT_EXTERNAL_ACCESS_CSS_CASE).JContains("div { }"));
        TestOneHTMLFilter(WHITELIST_STATIC_CONTENT);
        Assert.Equal(XHTML_VOIDELEMENTC, HtmlFilter(XHTML_VOIDELEMENT));
        Assert.Equal(XHTML_INCOMPLETEDOCUMENTC, HtmlFilter(XHTML_INCOMPLETEDOCUMENT));
        Assert.Equal(XHTML_IMPROPERNESTINGC, HtmlFilter(XHTML_IMPROPERNESTING));

        Assert.Equal(CSS_STRING_NEWLINESC, HtmlFilter(CSS_STRING_NEWLINES));

        Assert.Equal(HTML_STYLESHEET_MAYBECHARSETC, HtmlFilter(HTML_STYLESHEET_MAYBECHARSET, true));
        Assert.Equal(HTML_STYLESHEET_CHARSETC, HtmlFilter(HTML_STYLESHEET_CHARSET, true));
        Assert.Equal(HTML_STYLESHEET_CHARSET_BADC, HtmlFilter(HTML_STYLESHEET_CHARSET_BAD, true));
        Assert.Equal(HTML_STYLESHEET_CHARSET_BAD1C, HtmlFilter(HTML_STYLESHEET_CHARSET_BAD1, true));
        Assert.Equal(HTML_STYLESHEET_WITH_MEDIAC, HtmlFilter(HTML_STYLESHEET_WITH_MEDIA, true));

        Assert.Equal(FRAME_SRC_CHARSETC, HtmlFilter(FRAME_SRC_CHARSET, true));
        Assert.Equal(FRAME_SRC_CHARSET_BADC, HtmlFilter(FRAME_SRC_CHARSET_BAD, true));
        Assert.Equal(FRAME_SRC_CHARSET_BAD1C, HtmlFilter(FRAME_SRC_CHARSET_BAD1, true));

        TestOneHTMLFilter(CSS_SPEC_EXAMPLE1);

        TestOneHTMLFilter(SPAN_WITH_STYLE);
        TestOneHTMLFilter(HTML_METER_PROGRESS_TAG);
        TestOneHTMLFilter(HTML5_TAGS);
        TestOneHTMLFilter(HTML5_BDI_RUBY);

        TestOneHTMLFilter(BASE_HREF);
        Assert.Equal(DELETED_BASE_HREF, HtmlFilter(BAD_BASE_HREF));
        Assert.Equal(DELETED_BASE_HREF, HtmlFilter(BAD_BASE_HREF2));
        Assert.Equal(DELETED_BASE_HREF, HtmlFilter(BAD_BASE_HREF3));
        Assert.Equal(DELETED_BASE_HREF, HtmlFilter(BAD_BASE_HREF4));
        Assert.Equal(DELETED_BASE_HREF, HtmlFilter(BAD_BASE_HREF5));

    }

    [Fact]
    public void TestM3UPlayerAddition() {
		// m3u filter is added when there is a video or audio tag
		foreach (string content in HTML_MEDIA_TAG_COMBINATIONS) {
			string expected = HTML_START_TO_BODY
					+ content
					+ HTMLFilter.M3uPlayerScriptTagContent()
					+ HTML_BODY_END;
			string unparsed = HTML_START_TO_BODY
					+ content
					+ HTML_BODY_END;
			// m3u filter is added
			Assert.Equal(expected, HtmlFilter(unparsed));
			// ensure that that’s a script tag
			string expectedStart = HTML_START_TO_BODY + content + "<script";
			Assert.StartsWith(expectedStart, HtmlFilter(unparsed));
		}
	}

    private const string META_TIME_ONLY = "<meta http-equiv=\"refresh\" content=\"5\">";
    private const string META_TIME_ONLY_WRONG_CASE = "<meta http-equiv=\"RefResH\" content=\"5\">";
    private const string META_TIME_ONLY_TOO_SHORT = "<meta http-equiv=\"refresh\" content=\"0\">";
    private const string META_TIME_ONLY_NEGATIVE = "<meta http-equiv=\"refresh\" content=\"-5\">";

    private const string META_TIME_ONLY_BADNUM1 = "<meta http-equiv=\"refresh\" content=\"5.5\">";
    private const string META_TIME_ONLY_BADNUM2 = "<meta http-equiv=\"refresh\" content=\"\">";
    private const string META_TIME_ONLY_BADNUM_OUT = "<!-- doesn't parse as number in meta refresh -->";

    private const string META_CHARSET = "<html><head><meta charset=\"UTF-8\" />";
    private static readonly string META_CHARSET_LOWER = "<!DOCTYPE html>\n"
        + "<html lang=\"de\">\n"
        + "<head>\n"
        + "<!-- 2022-12-08 Do 01:20 -->\n"
        + "<meta charset=\"utf-8\" />\n"
        + "<title>Some Title</title>";
    private static readonly string META_CHARSET_LOWER_RES = "<!DOCTYPE html>\n"
        + "<html lang=\"de\">\n"
        + "<head>\n"
        + "<!--  2022-12-08 Do 01:20  -->\n" // comment has additional spaces after content filter
        + "<meta charset=\"utf-8\" />\n"
        + "<title>Some Title</title>";

    private const string META_VALID_REDIRECT = "<meta http-equiv=\"refresh\" content=\"30; url=/KSK@gpl.txt\">";
    private const string META_VALID_REDIRECT_NOSPACE = "<meta http-equiv=\"refresh\" content=\"30;url=/KSK@gpl.txt\">";

    private const string META_BOGUS_REDIRECT1 = "<meta http-equiv=\"refresh\" content=\"30; url=/\">";
    private const string META_BOGUS_REDIRECT2 = "<meta http-equiv=\"refresh\" content=\"30; url=/plugins\">";
    private const string META_BOGUS_REDIRECT3 = "<meta http-equiv=\"refresh\" content=\"30; url=http://www.google.com\">";
    private const string META_BOGUS_REDIRECT4 = "<meta http-equiv=\"refresh\" content=\"30; url=//www.google.com\">";
    private const string META_BOGUS_REDIRECT5 = "<meta http-equiv=\"refresh\" content=\"30; url=\"/KSK@gpl.txt\"\">";
    private const string META_BOGUS_REDIRECT6 = "<meta http-equiv=\"refresh\" content=\"30; /KSK@gpl.txt\">";
    private const string META_BOGUS_REDIRECT1_OUT = "<!-- GenericReadFilterCallback.malformedRelativeURL-->";
    private const string META_BOGUS_REDIRECT3_OUT = "<meta http-equiv=\"refresh\" content=\"30; url=/external-link/?_CHECKED_HTTP_=http://www.google.com\">";
    private const string META_BOGUS_REDIRECT4_OUT = "<!-- GenericReadFilterCallback.deletedURI-->";
    private const string META_BOGUS_REDIRECT_NO_URL = "<!-- no url but doesn't parse as number in meta refresh -->";

    [Fact]
    public void TestMetaRefresh() {
        HTMLFilter.metaRefreshSamePageMinInterval = 5;
        HTMLFilter.metaRefreshRedirectMinInterval = 30;
        Assert.Equal(META_TIME_ONLY, HeadFilter(META_TIME_ONLY));
        Assert.Equal(META_TIME_ONLY, HeadFilter(META_TIME_ONLY_WRONG_CASE));
        Assert.Equal(META_TIME_ONLY, HeadFilter(META_TIME_ONLY_TOO_SHORT));
        Assert.Equal("", HeadFilter(META_TIME_ONLY_NEGATIVE));
        Assert.Equal(META_TIME_ONLY_BADNUM_OUT, HeadFilter(META_TIME_ONLY_BADNUM1));
        Assert.Equal(META_TIME_ONLY_BADNUM_OUT, HeadFilter(META_TIME_ONLY_BADNUM2));
        Assert.Equal(META_VALID_REDIRECT, HeadFilter(META_VALID_REDIRECT));
        Assert.Equal(META_VALID_REDIRECT, HeadFilter(META_VALID_REDIRECT_NOSPACE));
        Assert.Equal(META_BOGUS_REDIRECT1_OUT, HeadFilter(META_BOGUS_REDIRECT1));
        Assert.Equal(META_BOGUS_REDIRECT1_OUT, HeadFilter(META_BOGUS_REDIRECT2));
        Assert.Equal(META_BOGUS_REDIRECT3_OUT, HeadFilter(META_BOGUS_REDIRECT3));
        Assert.Equal(META_BOGUS_REDIRECT4_OUT, HeadFilter(META_BOGUS_REDIRECT4));
        Assert.Equal(META_BOGUS_REDIRECT1_OUT, HeadFilter(META_BOGUS_REDIRECT5));
        Assert.Equal(META_BOGUS_REDIRECT_NO_URL, HeadFilter(META_BOGUS_REDIRECT6));
        HTMLFilter.metaRefreshSamePageMinInterval = -1;
        HTMLFilter.metaRefreshRedirectMinInterval = -1;
        Assert.Equal("", HeadFilter(META_TIME_ONLY));
        Assert.Equal("", HeadFilter(META_TIME_ONLY_WRONG_CASE));
        Assert.Equal("", HeadFilter(META_TIME_ONLY_TOO_SHORT));
        Assert.Equal("", HeadFilter(META_TIME_ONLY_NEGATIVE));
        Assert.Equal("", HeadFilter(META_TIME_ONLY_BADNUM1));
        Assert.Equal("", HeadFilter(META_TIME_ONLY_BADNUM2));
        Assert.Equal("", HeadFilter(META_VALID_REDIRECT));
        Assert.Equal("", HeadFilter(META_VALID_REDIRECT_NOSPACE));
        Assert.Equal("", HeadFilter(META_BOGUS_REDIRECT1));
        Assert.Equal("", HeadFilter(META_BOGUS_REDIRECT2));
        Assert.Equal("", HeadFilter(META_BOGUS_REDIRECT3));
        Assert.Equal("", HeadFilter(META_BOGUS_REDIRECT4));
        Assert.Equal("", HeadFilter(META_BOGUS_REDIRECT5));
        Assert.Equal("", HeadFilter(META_BOGUS_REDIRECT6));
    }

    private string HeadFilter(string data) {
        string s = HtmlFilter("<head>" + data + "</head>");
        if (s == null) {
            return s;
        }

		Assert.StartsWith("<head>", s);
		Assert.EndsWith("</head>", s);

        s = s.JSubstring("<head>".Length);
        s = s.JSubstring(0, s.Length - "</head>".Length);
        return s;
    }

    [Fact]
    public void TestThatHtml5MetaCharsetIsPreserved() {
        Assert.Equal(META_CHARSET, HtmlFilter(META_CHARSET));
        Assert.Equal(META_CHARSET_LOWER_RES, HtmlFilter(META_CHARSET_LOWER));
    }

    [Fact]
    public void TestEvilCharset() {
        // This is why we need to disallow characters before <html> !!
        string s = "<html><body><a href=\"http://www.google.com/\">Blah</a>";
        string end = "</body></html>";
        string alt = "<html><head><meta http-equiv=\"Content-Type\" content=\"text/html; charset=UTF-16\"></head><body><a href=\"http://www.freenetproject.org/\">Blah</a></body></html>";
        if ((s.Length + end.Length) % 2 == 1) {
            s += " ";
        }
        s = s + end;
        byte[] buf = s.JGetBytesUtf8();
        byte[] utf16bom = new byte[]{(byte) 0xFE, (byte) 0xFF};
        byte[] bufUTF16 = Encoding.BigEndianUnicode.GetBytes(alt); // Java "UTF-16" encodes big-endian with a BOM
        bufUTF16 = utf16bom.Concat(bufUTF16).ToArray();
        byte[] total = new byte[buf.Length + utf16bom.Length + bufUTF16.Length];
        Array.Copy(utf16bom, 0, total, 0, utf16bom.Length);
        Array.Copy(buf, 0, total, utf16bom.Length, buf.Length);
        Array.Copy(bufUTF16, 0, total, utf16bom.Length + buf.Length, bufUTF16.Length);
        HTMLFilter filter = new HTMLFilter();
        var failures = new List<Exception>();
        try {
            ArrayBucket @out = new ArrayBucket();
            filter.ReadFilter(new ArrayBucket(total).GetInputStream(), @out.GetOutputStream(), "UTF-16", null, null, null);
            failures.Add(new Exception("Filter accepted dangerous UTF8 text with BOM as UTF16! (HTMLFilter)"));
        } catch (DataFilterException) {
            // Ok.
        }
        try {
            ArrayBucket @out = new ArrayBucket();
            FilterStatus fo = ContentFilter.Filter(new ArrayBucket(total).GetInputStream(), @out.GetOutputStream(), "text/html", null, null, null);
            failures.Add(new Exception("Filter accepted dangerous UTF8 text with BOM as UTF16! (ContentFilter) - Detected charset: " + fo.charset));
        } catch (DataFilterException) {
            // Ok.
        }
        if (failures.Count > 0) throw failures[0];
    }

    public static string HtmlFilter(string data) {
        if (data.JStartsWith("<html")) return HtmlFilter(data, false);
        if (data.JStartsWith("<?")) return HtmlFilter(data, false);
        string s = HtmlFilter("<html>" + data + "</html>", false);
        Assert.True(s.JStartsWith("<html>"));
        s = s.JSubstring("<html>".Length);
        Assert.True(s.JEndsWith("</html>"), "s = \"" + s + "\"");
        s = s.JSubstring(0, s.Length - "</html>".Length);
        return s;
    }

    public static string HtmlFilter(string data, bool alt) {
        string typeName = "text/html";
        JavaURI baseURI = new JavaURI(alt ? ALT_BASE_URI : BASE_URI);
        byte[] dataToFilter = data.JGetBytesUtf8();
        ArrayBucket input = new ArrayBucket(dataToFilter);
        ArrayBucket output = new ArrayBucket();
        try {
            using (Stream outputStream = output.GetOutputStream()) using (Stream inputStream = input.GetInputStream()) {
                ContentFilter.Filter(inputStream, outputStream, typeName, baseURI, null, null, null, null);
            }
        } finally {
            input.Free();
        }
        string returnValue = output.ToString();
        output.Free();
        return returnValue;
    }

    [Fact]
    public void TestLowerCaseExtensions() {
        foreach (FilterMIMEType type in ContentFilter.mimeTypesByName.Values) {
            string ext = type.primaryExtension;
            if (ext != null) {
                Assert.Equal(ext, ext.JToLowerCase());
            }
            string[] exts = type.alternateExtensions;
            if (ext != null) {
                foreach (string s in exts) {
                    Assert.Equal(s, s.JToLowerCase());
                }
            }
        }
    }

    private const string ARIA_ROLE_TEST = "<span role=\"caption\" />";

    [Fact]
    public void TestARIAProperties() {
        Assert.Equal(ARIA_ROLE_TEST, HtmlFilter(ARIA_ROLE_TEST));
    }


}
