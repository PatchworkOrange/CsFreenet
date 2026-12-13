using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

using Xunit;
using Freenet.Support.Api;
using FilterStatus = Freenet.Client.Filter.ContentFilter.FilterStatus;

namespace Freenet.Client.Filter.Tests;

public class CSSParserTest {


	// FIXME should specify exact output values
	/** CSS1 Selectors: key is the input value, value is the expected output. */
	private static readonly IDictionary<string,string> CSS1_SELECTOR = new JavaHashMap<string,string>();
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		CSS1_SELECTOR.JPut("h1 {}","h1");
		CSS1_SELECTOR.JPut("h1:link {color:transparent}","");
		CSS1_SELECTOR.JPut("h1:visited {}","");
		CSS1_SELECTOR.JPut("h1.warning {}","h1.warning");
		CSS1_SELECTOR.JPut("h1#myid {}","h1#myid");
		CSS1_SELECTOR.JPut("h1 h2 {}","h1 h2");
		CSS1_SELECTOR.JPut("h1:active {}","h1:active");
		CSS1_SELECTOR.JPut("h1:hover {}","h1:hover");
		CSS1_SELECTOR.JPut("h1:focus {}" ,"h1:focus");
		CSS1_SELECTOR.JPut("h1:first-line {}" ,"h1:first-line");
		CSS1_SELECTOR.JPut("h1:first-letter {}" ,"h1:first-letter");
		CSS1_SELECTOR.JPut("input:checked {}" ,"input:checked");
		return true;
	}

	// FIXME should specify exact output values
	/** CSS2 Selectors: key is the input value, value is the expected output. */
	private static readonly IDictionary<string,string> CSS2_SELECTOR = new JavaHashMap<string,string>();
	private static readonly bool __staticInit2 = StaticInit2();
	private static bool StaticInit2() {
		CSS2_SELECTOR.JPut("* {}","*");
		CSS2_SELECTOR.JPut("h1[foo] {}","h1[foo]");
		CSS2_SELECTOR.JPut("h1[foo=\"bar\"] {}", "h1[foo=\"bar\"]");
		CSS2_SELECTOR.JPut("h1[foo=bar] {}", "h1[foo=bar] {}");
		CSS2_SELECTOR.JPut("h1[foo~=\"bar\"] {}", "h1[foo~=\"bar\"]");
		CSS2_SELECTOR.JPut("h1[foo|=\"en\"] {}","h1[foo|=\"en\"]");
		CSS2_SELECTOR.JPut("h1[foo^=\"en\"] {}","h1[foo^=\"en\"]");
		CSS2_SELECTOR.JPut("h1[foo$=\"en\"] {}","h1[foo$=\"en\"]");
		CSS2_SELECTOR.JPut("h1[foo*=\"en\"] {}","h1[foo*=\"en\"]");
		CSS2_SELECTOR.JPut("[foo|=\"en\"] {}","[foo|=\"en\"]");
		CSS2_SELECTOR.JPut("h1:first-child {}","h1:first-child");
		CSS2_SELECTOR.JPut("h1:lang(fr) {}","h1:lang(fr)");
		CSS2_SELECTOR.JPut("h1>h2 {}","h1>h2");
		CSS2_SELECTOR.JPut("h1+h2 {}", "h1+h2");
		CSS2_SELECTOR.JPut("div.foo {}", "div.foo");
		CSS2_SELECTOR.JPut("p.marine.pastoral { color: green }", "p.marine.pastoral");
		CSS2_SELECTOR.JPut("[lang=fr] {}", "[lang=fr] {}");
		CSS2_SELECTOR.JPut(".warning {}", ".warning {}");
		CSS2_SELECTOR.JPut("#myid {}", "#myid {}");
		CSS2_SELECTOR.JPut("h1#chapter1 {}", "h1#chapter1 {}");
		CSS2_SELECTOR.JPut("h1 em { color: blue;}", "h1 em { color: blue;}");
		CSS2_SELECTOR.JPut("div * p { color: blue;}", "div * p { color: blue;}");
		CSS2_SELECTOR.JPut("div p *[href] { color: blue;}", "div p *[href] { color: blue;}");
		CSS2_SELECTOR.JPut("body > P { line-height: 1.3 }", "body>P { line-height: 1.3 }");
		CSS2_SELECTOR.JPut("div ol>li p { color: green;}", "div ol>li p { color: green;}");
		CSS2_SELECTOR.JPut("h1 + h2 { margin-top: -5mm }", "h1+h2 { margin-top: -5mm }");
		CSS2_SELECTOR.JPut("h1 ~ h2 { margin-top: -5mm }", "h1 ~ h2 { margin-top: -5mm }");
		CSS2_SELECTOR.JPut("h1.opener + h2 { margin-top: -5mm }", "h1.opener+h2 { margin-top: -5mm }");
		CSS2_SELECTOR.JPut("span[class=example] { color: blue; }", "span[class=example] { color: blue; }");
		CSS2_SELECTOR.JPut("span[hello=\"Cleveland\"][goodbye=\"Columbus\"] { color: blue; }", "span[hello=\"Cleveland\"][goodbye=\"Columbus\"] { color: blue; }");
		CSS2_SELECTOR.JPut("div > p:first-child { text-indent: 0 }", "div>p:first-child { text-indent: 0 }");
		CSS2_SELECTOR.JPut("div > p:FIRST-CHILD { text-indent: 0 }", "div>p:FIRST-CHILD { text-indent: 0 }");
		CSS2_SELECTOR.JPut("p:first-child em { font-weight : bold }", "p:first-child em { font-weight: bold }");
		CSS2_SELECTOR.JPut("* > a:first-child {}", "*>a:first-child {}");
		// REDFLAG: link vs visited is safe for Freenet as there is no scripting.
		// If there was scripting it would not be safe, although datastore probing is probably the greater threat.
		CSS2_SELECTOR.JPut(":link { color: red }", "");
		CSS2_SELECTOR.JPut("a.external:visited { color: blue }", "");
		CSS2_SELECTOR.JPut("a:focus:hover { background: white }", "a:focus:hover { background: white }");
		CSS2_SELECTOR.JPut("p:first-line { text-transform: uppercase;}", "p:first-line { text-transform: uppercase;}");
		// CONFORMANCE: :first-line can only be attached to block-level, we don't enforce this, it is not dangerous.
		CSS2_SELECTOR.JPut("p:first-letter { font-size: 3em; font-weight: normal }", "p:first-letter { font-size: 3em; font-weight: normal }");

		// Spaces in a selector string
		CSS2_SELECTOR.JPut("h1[foo=\"bar bar\"] {}", "h1[foo=\"bar bar\"]");
		CSS2_SELECTOR.JPut("h1[foo=\"bar+bar\"] {}", "h1[foo=\"bar+bar\"]");
		CSS2_SELECTOR.JPut("h1[foo=\"bar\\\" bar\"] {}", "h1[foo=\"bar\\\" bar\"]");
		// Wierd one from the CSS spec
		CSS2_SELECTOR.JPut("p[example=\"public class foo\\\n{\\\n    private int x;\\\n\\\n    foo(int x) {\\\n        this.x = x;\\\n    }\\\n\\\n}\"] { color: red }",
				"p[example=\"public class foo{    private int x;    foo(int x) {        this.x = x;    }}\"] { color: red }");
		// Escaped anything inside an attribute selector. This is allowed.
		CSS2_SELECTOR.JPut("h1[foo=\"hello\\202 \"] {}", "h1[foo=\"hello\\202 \"] {}");
		// Escaped quotes inside a string inside an attribute selector. This is allowed.
		CSS2_SELECTOR.JPut("h1[foo=\"\\\"test\\\"\"] {}", "h1[foo=\"\\\"test\\\"\"] {}");
		CSS2_SELECTOR.JPut("a:focus:hover { background: white;}", "a:focus:hover { background: white;}");
		// Whitespace before > or +, and selector chaining.
		CSS2_SELECTOR.JPut("h1[foo] h2 > p + b { color: green;}", "h1[foo] h2>p+b { color: green;}");
		CSS2_SELECTOR.JPut("h1[foo] h2 > p + b:before { color: green;}", "h1[foo] h2>p+b:before { color: green;}");
		CSS2_SELECTOR.JPut("table          { border-collapse: collapse; border: 5px solid yellow; } *#col1         { border: 3px solid black; } td             { border: 1px solid red; padding: 1em; } td.cell5       { border: 5px dashed blue; } td.cell6       { border: 5px solid green; }",
				"table { border-collapse: collapse; border: 5px solid yellow; } *#col1 { border: 3px solid black; } td { border: 1px solid red; padding: 1em; } td.cell5 { border: 5px dashed blue; } td.cell6 { border: 5px solid green; }");
		CSS2_SELECTOR.JPut("td { border-right: hidden; border-bottom: hidden }", "td { border-right: hidden; border-bottom: hidden }");


		// CONFORMANCE: We combine pseudo-classes and pseudo-elements, so we allow pseudo-elements on earlier selectors. This is against the spec, CSS2 section 5.10.
		return true;
	}

	private static readonly HashSet<string> CSS2_BAD_SELECTOR = new HashSet<string>();
	private static readonly bool __staticInit3 = StaticInit3();
	private static bool StaticInit3() {
		// Doubled =
		CSS2_BAD_SELECTOR.JAdd("h1[foo=bar=bat] {}");
		CSS2_BAD_SELECTOR.JAdd("h1[foo~=bar~=bat] {}");
		CSS2_BAD_SELECTOR.JAdd("h1[foo|=bar|=bat] {}");
		// Escaping ]
		CSS2_BAD_SELECTOR.JAdd("h1[foo=bar\\] {}");
		CSS2_BAD_SELECTOR.JAdd("h1[foo=\"bar\\] {}");
		// Unclosed string
		CSS2_BAD_SELECTOR.JAdd("h1[foo=\"bar] {}");
		// illegal modifier
		CSS2_BAD_SELECTOR.JAdd("h1[foo,=bar] {}");

		CSS2_BAD_SELECTOR.JAdd("h1:langblahblah(fr) {}");
		// java.lang.StringIndexOutOfBoundsException
		CSS2_BAD_SELECTOR.JAdd("h1:golang {}");
		// missing argument
		CSS2_BAD_SELECTOR.JAdd("h1:lang {}");

		// THE FOLLOWING ARE VALID BUT DISALLOWED
		// ] inside string inside attribute selector: way too confusing for parsers.
		// FIXME one day we should escape the ] to make this both valid and easy to parse, rather than dropping it.
		CSS2_BAD_SELECTOR.JAdd("h1[foo=\"bar]\"] {}");
		CSS2_BAD_SELECTOR.JAdd("h1[foo=bar\\]] {}");
		// Closing an escape with \r\n. This is supported by verifying and splitting logic, but not by the tokeniser.
		// FIXME fix this.
		CSS2_BAD_SELECTOR.JAdd("h1[foo=\"hello\\202\r\n\"] {}");
		return true;
	}


	/** CSS3 Selectors: key is the input value, value is the expected output. */
	private static readonly IDictionary<string,string> CSS3_SELECTOR = new JavaHashMap<string,string>();
	private static readonly bool __staticInit4 = StaticInit4();
	private static bool StaticInit4() {
		CSS3_SELECTOR.JPut("tr:nth-child(odd) { background-color: red; }","tr:nth-child(odd) { background-color: red; }");
		CSS3_SELECTOR.JPut("tr:nth-child(even) { background-color: yellow; }","tr:nth-child(even) { background-color: yellow; }");
		CSS3_SELECTOR.JPut("tr:nth-child(1) {}","tr:nth-child(1)");
		CSS3_SELECTOR.JPut("tr:nth-child(-1) {}","tr:nth-child(-1)");
		CSS3_SELECTOR.JPut("tr:nth-child(+1) {}","tr:nth-child(+1)");
		CSS3_SELECTOR.JPut("tr:nth-child(10) {}","tr:nth-child(10)");
		CSS3_SELECTOR.JPut("tr:nth-child(100) {}","tr:nth-child(100)");
		CSS3_SELECTOR.JPut("tr:nth-child(n) {}","tr:nth-child(n)");
		CSS3_SELECTOR.JPut("tr:nth-child(-n) {}","tr:nth-child(-n)");
		CSS3_SELECTOR.JPut("tr:nth-child(-n+1) {}","tr:nth-child(-n+1)");
		CSS3_SELECTOR.JPut("tr:nth-child(n-1) {}","tr:nth-child(n-1)");
		CSS3_SELECTOR.JPut("tr:nth-child(-n-1) {}","tr:nth-child(-n-1)");
		CSS3_SELECTOR.JPut("tr:nth-child(-2n+1) {}","tr:nth-child(-2n+1)");
		CSS3_SELECTOR.JPut("tr:nth-child(-2n-1) {}","tr:nth-child(-2n-1)");
		CSS3_SELECTOR.JPut("tr:nth-child(2n) {}","tr:nth-child(2n)");
		CSS3_SELECTOR.JPut("tr:nth-child(10n) {}","tr:nth-child(10n)");
		CSS3_SELECTOR.JPut("tr:nth-child(n+1) {}","tr:nth-child(n+1)");
		CSS3_SELECTOR.JPut("tr:nth-child(n+10) {}","tr:nth-child(n+10)");
		CSS3_SELECTOR.JPut("tr:nth-child(2n+1) {}","tr:nth-child(2n+1)");
		CSS3_SELECTOR.JPut("tr:nth-child(2n-1) {}","tr:nth-child(2n-1)");
		CSS3_SELECTOR.JPut("tr:nth-child(999999) {}","tr:nth-child(999999)");  // FilterUtils.MAX_NTH
		CSS3_SELECTOR.JPut("tr:nth-child(-999999) {}","tr:nth-child(-999999)");  // -FilterUtils.MAX_NTH
		CSS3_SELECTOR.JPut("tr:nth-last-child(1) {}","tr:nth-last-child(1)");
		CSS3_SELECTOR.JPut("tr:nth-last-child(odd) {}","tr:nth-last-child(odd)");
		CSS3_SELECTOR.JPut("tr:nth-last-child(even) {}","tr:nth-last-child(even)");
		CSS3_SELECTOR.JPut("h1:nth-of-type(1) {}","h1:nth-of-type(1)");
		CSS3_SELECTOR.JPut("h1:nth-of-type(odd) {}","h1:nth-of-type(odd)");
		CSS3_SELECTOR.JPut("h1:nth-of-type(even) {}","h1:nth-of-type(even)");
		CSS3_SELECTOR.JPut("h1:nth-last-of-type(1) {}","h1:nth-last-of-type(1)");
		CSS3_SELECTOR.JPut("h1:nth-last-of-type(odd) {}","h1:nth-last-of-type(odd)");
		CSS3_SELECTOR.JPut("h1:nth-last-of-type(even) {}","h1:nth-last-of-type(even)");
		return true;
	}

	private static readonly HashSet<string> CSS3_BAD_SELECTOR = new HashSet<string>();
	private static readonly bool __staticInit5 = StaticInit5();
	private static bool StaticInit5() {
		CSS3_BAD_SELECTOR.JAdd("tr:nth-child() {}");
		CSS3_BAD_SELECTOR.JAdd("tr:nth-child(-) {}");
		CSS3_BAD_SELECTOR.JAdd("tr:nth-child(+) {}");
		// an+b only - allow nothing more.
		CSS3_BAD_SELECTOR.JAdd("tr:nth-child(2+n) {}");
		CSS3_BAD_SELECTOR.JAdd("tr:nth-child(2n+1+1) {}");
		CSS3_BAD_SELECTOR.JAdd("tr:nth-child(+-2n) {}");
		CSS3_BAD_SELECTOR.JAdd("tr:nth-child(-+2n) {}");
		CSS3_BAD_SELECTOR.JAdd("tr:nth-child(2n1) {}");
		CSS3_BAD_SELECTOR.JAdd("tr:nth-child(n3) {}");
		CSS3_BAD_SELECTOR.JAdd("tr:nth-child(n+n) {}");
		CSS3_BAD_SELECTOR.JAdd("tr:nth-child(2n+-1) {}");
		CSS3_BAD_SELECTOR.JAdd("tr:nth-child(2n-+1) {}");
		// Out of Integer range.
		CSS3_BAD_SELECTOR.JAdd("tr:nth-child(999999999999999) {}");
		CSS3_BAD_SELECTOR.JAdd("tr:nth-child(1000000) {}");  // FilterUtils.MAX_NTH + 1
		CSS3_BAD_SELECTOR.JAdd("tr:nth-child(-1000000) {}");  // -FilterUtils.MAX_NTH - 1
		CSS3_BAD_SELECTOR.JAdd("tr:nth-child(999999999999999n) {}");
		CSS3_BAD_SELECTOR.JAdd("tr:nth-child(n+999999999999999) {}");
		CSS3_BAD_SELECTOR.JAdd("tr:nth-child(999999999999999n+999999999999999) {}");
		CSS3_BAD_SELECTOR.JAdd("tr:nth-child(999999999999999n-999999999999999) {}");
		// Misbracketing.
		CSS3_BAD_SELECTOR.JAdd("h1:nth-of-type(1 {}");
		CSS3_BAD_SELECTOR.JAdd("h1:nth-of-type(1)) {}");
		CSS3_BAD_SELECTOR.JAdd("h1:nth-of-type((1) {}");
		CSS3_BAD_SELECTOR.JAdd("h1:nth-of-type(n+1 {}");
		CSS3_BAD_SELECTOR.JAdd("h1:nth-of-type(n+1)) {}");
		CSS3_BAD_SELECTOR.JAdd("h1:nth-of-type((n+1) {}");
		CSS3_BAD_SELECTOR.JAdd("h1:nth-of-type)n+1( {}");
		CSS3_BAD_SELECTOR.JAdd("h1:nth-of-type)(n+1)( {}");
		// Invalid whitespace.
		CSS3_BAD_SELECTOR.JAdd("tr:nth-child(2 n) {}");
		// Whitespace not supported at all.
		CSS3_BAD_SELECTOR.JAdd("tr:nth-child( n+2) {}");
		CSS3_BAD_SELECTOR.JAdd("tr:nth-child(n + 2) {}");
		// java.lang.StringIndexOutOfBoundsException
		CSS3_BAD_SELECTOR.JAdd("tr:tenth-child {}");
		CSS3_BAD_SELECTOR.JAdd("tr:tenth-child(2n+1) {}");
		return true;
	}

	private static readonly IDictionary<string,string> CSS_SELECTOR_LEVEL4 = new JavaHashMap<string,string>();
	private static readonly bool __staticInit6 = StaticInit6();
	private static bool StaticInit6() {
		CSS_SELECTOR_LEVEL4.JPut("div:dir(ltr) {}", "div:dir(ltr)");
		CSS_SELECTOR_LEVEL4.JPut("div:dir(rtl) {}", "div:dir(rtl)");
		CSS_SELECTOR_LEVEL4.JPut(":target {}", ":target");
		CSS_SELECTOR_LEVEL4.JPut(":any-link {}", ":any-link");
		CSS_SELECTOR_LEVEL4.JPut(":empty {}", ":empty");
		CSS_SELECTOR_LEVEL4.JPut(":focus-visible {}", ":focus-visible");
		CSS_SELECTOR_LEVEL4.JPut(":only-child {}", ":only-child");
		CSS_SELECTOR_LEVEL4.JPut(":only-of-type {}", ":only-of-type");
		CSS_SELECTOR_LEVEL4.JPut(":root {font-size: xxx-large;}", ":root {font-size: xxx-large;}");
		// forms
		CSS_SELECTOR_LEVEL4.JPut("input:default {}", "input:default");
		CSS_SELECTOR_LEVEL4.JPut("input:disabled {}", "input:disabled");
		CSS_SELECTOR_LEVEL4.JPut("input:enabled {}", "input:enabled");
		CSS_SELECTOR_LEVEL4.JPut("input:indeterminate {}", "input:indeterminate");
		CSS_SELECTOR_LEVEL4.JPut("input:in-range {}", "input:in-range");
		CSS_SELECTOR_LEVEL4.JPut("input:invalid {}", "input:invalid");
		CSS_SELECTOR_LEVEL4.JPut("input:optional {}", "input:optional");
		CSS_SELECTOR_LEVEL4.JPut("input:out-of-range {}", "input:out-of-range");
		CSS_SELECTOR_LEVEL4.JPut("input:placeholder-shown {}", "input:placeholder-shown");
		CSS_SELECTOR_LEVEL4.JPut("input:read-only {}", "input:read-only");
		CSS_SELECTOR_LEVEL4.JPut("input:read-write {}", "input:read-write");
		CSS_SELECTOR_LEVEL4.JPut("input:required {}", "input:required");
		return true;
	}

	private static readonly HashSet<string> CSS_BAD_SELECTOR_LEVEL4 = new HashSet<string>();
	private static readonly bool __staticInit7 = StaticInit7();
	private static bool StaticInit7() {
		// not dir
		CSS_BAD_SELECTOR_LEVEL4.JAdd("div:bidir(ltr) {}");
		// missing ltr or rtl
		CSS_BAD_SELECTOR_LEVEL4.JAdd("div:dir {}");
		// these selectors don't have arguments
		CSS_BAD_SELECTOR_LEVEL4.JAdd(":target() {}");
		CSS_BAD_SELECTOR_LEVEL4.JAdd(":any-link() {}");
		CSS_BAD_SELECTOR_LEVEL4.JAdd(":empty() {}");
		CSS_BAD_SELECTOR_LEVEL4.JAdd(":focus-visible() {}");
		CSS_BAD_SELECTOR_LEVEL4.JAdd(":only-child() {}");
		CSS_BAD_SELECTOR_LEVEL4.JAdd(":only-of-type() {}");
		CSS_BAD_SELECTOR_LEVEL4.JAdd(":root() {}");
		// these forms selectors don't have arguments
		CSS_BAD_SELECTOR_LEVEL4.JAdd("input:default() {}");
		CSS_BAD_SELECTOR_LEVEL4.JAdd("input:disabled() {}");
		CSS_BAD_SELECTOR_LEVEL4.JAdd("input:enabled() {}");
		CSS_BAD_SELECTOR_LEVEL4.JAdd("input:indeterminate() {}");
		CSS_BAD_SELECTOR_LEVEL4.JAdd("input:in-range() {}");
		CSS_BAD_SELECTOR_LEVEL4.JAdd("input:invalid() {}");
		CSS_BAD_SELECTOR_LEVEL4.JAdd("input:optional() {}");
		CSS_BAD_SELECTOR_LEVEL4.JAdd("input:out-of-range() {}");
		CSS_BAD_SELECTOR_LEVEL4.JAdd("input:placeholder-shown() {}");
		CSS_BAD_SELECTOR_LEVEL4.JAdd("input:read-only() {}");
		CSS_BAD_SELECTOR_LEVEL4.JAdd("input:read-write() {}");
		CSS_BAD_SELECTOR_LEVEL4.JAdd("input:required() {}");
		// banned
		CSS_BAD_SELECTOR_LEVEL4.JAdd(":defined {}");
		CSS_BAD_SELECTOR_LEVEL4.JAdd(":defined() {}");
		return true;
	}
	
	private const string CSS_STRING_NEWLINES = "* { content: \"this string does not terminate\n}\nbody {\nbackground: url(http://www.google.co.uk/intl/en_uk/images/logo.gif); }\n\" }";
	private const string CSS_STRING_NEWLINESC = "* {}\nbody { }\n";

	private const string CSS_BACKGROUND_URL = "* { background: url(/SSK@qd-hk0vHYg7YvK2BQsJMcUD5QSF0tDkgnnF6lnWUH0g,xTFOV9ddCQQk6vQ6G~jfL6IzRUgmfMcZJ6nuySu~NUc,AQACAAE/activelink-index-text-76/activelink.png); }";
	private const string CSS_BACKGROUND_URLC = "* { background: url(\"/SSK@qd-hk0vHYg7YvK2BQsJMcUD5QSF0tDkgnnF6lnWUH0g,xTFOV9ddCQQk6vQ6G~jfL6IzRUgmfMcZJ6nuySu~NUc,AQACAAE/activelink-index-text-76/activelink.png\"); }";

	private const string CSS_LCASE_BACKGROUND_URL = "* { background: url(/ssk@qd-hk0vHYg7YvK2BQsJMcUD5QSF0tDkgnnF6lnWUH0g,xTFOV9ddCQQk6vQ6G~jfL6IzRUgmfMcZJ6nuySu~NUc,AQACAAE/activelink-index-text-76/activelink.png); }\n";
	private const string CSS_LCASE_BACKGROUND_URLC = "* { background: url(\"/SSK@qd-hk0vHYg7YvK2BQsJMcUD5QSF0tDkgnnF6lnWUH0g,xTFOV9ddCQQk6vQ6G~jfL6IzRUgmfMcZJ6nuySu~NUc,AQACAAE/activelink-index-text-76/activelink.png\"); }\n";

	// not adding ?type=text/css is exploitable, so check for it.
	private const string CSS_IMPORT = "  @import url(\"/KSK@test\");\n@import url(\"/KSK@test2\");";
	private const string CSS_IMPORTC = "  @import url(\"/KSK@test?type=text/css&maybecharset=UTF-8\");\n@import url(\"/KSK@test2?type=text/css&maybecharset=UTF-8\");";

	private const string CSS_IMPORT_TYPE = "@import url(\"/KSK@test?type=text/plain\");";
	private const string CSS_IMPORT_TYPEC = "@import url(\"/KSK@test?type=text/css&maybecharset=UTF-8\");";

	private const string CSS_IMPORT2 = "@import url(\"/chk@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/1-1.html\") screen;";
	private const string CSS_IMPORT2C = "@import url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/1-1.html?type=text/css&maybecharset=UTF-8\") screen;";

	private const string CSS_IMPORT_MULTI_MEDIA = "@import url(\"/chk@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/1-1.html\") projection, tv;";
	private const string CSS_IMPORT_MULTI_MEDIAC = "@import url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/1-1.html?type=text/css&maybecharset=UTF-8\") projection, tv;";

	private const string CSS_IMPORT_MULTI_MEDIA_BOGUS = "@import url(\"/chk@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/1-1.html\") projection, tvvv;";
	private const string CSS_IMPORT_MULTI_MEDIA_BOGUSC = "@import url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/1-1.html?type=text/css&maybecharset=UTF-8\") projection;";

	private const string CSS_IMPORT_MULTI_MEDIA_ALL = "@import url(\"/chk@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/1-1.html\") all;";
	private const string CSS_IMPORT_MULTI_MEDIA_ALLC = "@import url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/1-1.html?type=text/css&maybecharset=UTF-8\") all;";

	private const string CSS_IMPORT_SPACE_IN_STRING = "@import url(\"/chk@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test page\") screen;";
	private const string CSS_IMPORT_SPACE_IN_STRINGC = "@import url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page?type=text/css&maybecharset=UTF-8\") screen;";

	private const string CSS_IMPORT_QUOTED_STUFF = "@import url(\"/chk@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test page \\) \\\\ \\' \\\" \") screen;";
	private const string CSS_IMPORT_QUOTED_STUFFC = "@import url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page%20%29%20%5c%20%27%20%22%20?type=text/css&maybecharset=UTF-8\") screen;";

	private const string CSS_IMPORT_QUOTED_STUFF2 = "@import url(/chk@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test page \\) \\\\ \\' \\\" ) screen;";
	private const string CSS_IMPORT_QUOTED_STUFF2C = "@import url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page%20%29%20%5c%20%27%20%22?type=text/css&maybecharset=UTF-8\") screen;";

	private const string CSS_IMPORT_NOURL_TWOMEDIAS = "@import \"/chk@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/1-1.html\" screen tty;";
	private const string CSS_IMPORT_NOURL_TWOMEDIASC = "@import url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/1-1.html?type=text/css&maybecharset=UTF-8\") screen, tty;";

	private const string CSS_IMPORT_BRACKET = "@import url(\"/KSK@thingy\\)\");";
	private const string CSS_IMPORT_BRACKETC = "@import url(\"/KSK@thingy%29?type=text/css&maybecharset=UTF-8\");";

	// Unquoted URL is invalid.
	private const string CSS_IMPORT_UNQUOTED = "@import style.css;";

	private const string CSS_LATE_IMPORT = "@import \"subs.css\";\nh1 { color: blue;}\n@import \"list.css\";";
	private const string CSS_LATE_IMPORTC = "@import url(\"subs.css?type=text/css&maybecharset=UTF-8\");\nh1 { color: blue;}\n";

	private const string CSS_LATE_IMPORT2 = "@import \"subs.css\";\n@media print {\n@import \"print-main.css\";\n\n}\nh1 { color: blue }";
	private const string CSS_LATE_IMPORT2C = "@import url(\"subs.css?type=text/css&maybecharset=UTF-8\");\n@media print {}\nh1 { color: blue }";

	private const string CSS_LATE_IMPORT3 = "@import \"subs.css\";\n@media print {\n@import \"print-main.css\";\nbody { font-size: 10pt;}\n}\nh1 { color: blue }";
	private const string CSS_LATE_IMPORT3C = "@import url(\"subs.css?type=text/css&maybecharset=UTF-8\");\n@media print {}\nh1 { color: blue }";

	// Quoted without url() is valid.
	private const string CSS_IMPORT_NOURL = "@import \"style.css\";";
	private const string CSS_IMPORT_NOURLC = "@import url(\"style.css?type=text/css&maybecharset=UTF-8\");";

	private const string CSS_ESCAPED_LINK = "* { background: url(\\00002f\\00002fwww.google.co.uk/intl/en_uk/images/logo.gif); }\n";
	private const string CSS_ESCAPED_LINKC = "* { }\n";

	private const string CSS_ESCAPED_LINK2 = "* { background: url(\\/\\/www.google.co.uk/intl/en_uk/images/logo.gif); }\n";
	private const string CSS_ESCAPED_LINK2C = "* { }\n";

	// CSS2.1 spec, 4.1.7
	private const string CSS_DELETE_INVALID_SELECTOR = "h1, h2 {color: green }\nh3, h4 & h5 {color: red }\nh6 {color: black }\n";
	private const string CSS_DELETE_INVALID_SELECTORC = "h1, h2 {color: green }\nh6 {color: black }\n";

	private const string LATE_CHARSET = "h3 { color:red;}\n@charset \"UTF-8\";";
	private const string LATE_CHARSETC = "h3 { color:red;}\n";

	private const string WRONG_CHARSET = "@charset \"UTF-16\";";
	private const string NONSENSE_CHARSET = "@charset \"idiot\";";

	private const string LATE_BOM = "h3 { color:red;}\n\ufeffh4 { color:blue;}";
	private const string LATE_BOMC = "h3 { color:red;}\nh4 { color:blue;}";

	private const string BOM = "\ufeffh3 { color:red;}";

	private const string COMMENT = "/* this is a comment */h1 { color: red;}";
	private const string COMMENTC = "h1 { color: red;}";

	private const string CSS_COMMA_WHITESPACE = "body { padding: 0px;\n}\n\nh1, h2, h3 {\nmargin: 0px;\n}";

	private const string CSS_BOGUS_AT_RULE = "@three-dee { h3 { color: red;} }\nh1 { color: blue;}";
	private const string CSS_BOGUS_AT_RULEC = "\nh1 { color: blue;}";

	private const string PRESERVE_CDO_CDC = "<!-- @import url(\"style.css\");\n<!-- @media screen { <!-- h3 { color: red;} } -->";
	private const string PRESERVE_CDO_CDCC = "<!-- @import url(\"style.css?type=text/css&maybecharset=UTF-8\");\n<!-- @media screen { <!-- h3 { color: red;}} -->";

	private const string BROKEN_BEFORE_IMPORT = "@import \"test\n@import \"test.css\";\n@import \"test2.css\";";
	private const string BROKEN_BEFORE_IMPORTC = "\n@import url(\"test2.css?type=text/css&maybecharset=UTF-8\");";

	private const string BROKEN_BEFORE_MEDIA = "@import \"test\n@media all { * { color: red }} @media screen { h1 { color: blue }}";
	private const string BROKEN_BEFORE_MEDIAC = " @media screen { h1 { color: blue }}";

	// Invalid media type

	private const string CSS_INVALID_MEDIA_CASCADE = "@media blah { h1, h2 { color: green;} }";

	private static readonly OrderedDictionary<string, string> propertyTests = new OrderedDictionary<string, string>();
	private static readonly bool __staticInit8 = StaticInit8();
	private static bool StaticInit8() {
		// Check that the last part of a double bar works
		propertyTests.JPut("@media speech { h1 { azimuth: behind }; }", "@media speech { h1 { azimuth: behind }}");

		propertyTests.JPut("h1 { color: red; rotation: 70minutes }", "h1 { color: red; }");
		propertyTests.JPut("@media screen { h1 { color: red; }\nh1[id=\"\n]}", "@media screen { h1 { color: red; }}");
		propertyTests.JPut("@media screen { h1 { color: red; }}", "@media screen { h1 { color: red; }}");
		propertyTests.JPut("p { color: green;\nfont-family: 'Courier New Times\ncolor: red;\ncolor: green;\n}", "p { color: green;\ncolor: green;\n}");
		propertyTests.JPut("p { font-family: 'Courier New Times\ncolor: red;\ncolor: green;\n}", "p {\ncolor: green;\n}");
		propertyTests.JPut("@media screen { h1[id=\"\n]}", "@media screen {}");
		propertyTests.JPut("img { float: left }", "img { float: left }");
		propertyTests.JPut("img { float: left here }", "img { }");
		propertyTests.JPut("img { background: \"red\" }", "img { }");
		propertyTests.JPut("img { border-width: 3 }", "img { }");
		// 4.2 Malformed declarations
		propertyTests.JPut("p { color:green }", "p { color:green }");
		propertyTests.JPut("p { color:green; color }", "p { color:green;  }");
		propertyTests.JPut("p { color:green; color: }", "p { color:green; }");
		propertyTests.JPut("p { color:red;   color:; color:green }", "p { color:red; color:green }");
		propertyTests.JPut("p { color:green; color{;color:maroon} }", "p { color:green;  }");
		// 4.2 Malformed statements, with a valid rule added on
		propertyTests.JPut("p @here {color: red}\ntd { color:red;}", "\ntd { color:red;}");
		propertyTests.JPut("@foo @bar;\ntd { color:red;}", "\ntd { color:red;}");
		propertyTests.JPut("}} {{ - }}", "");
		propertyTests.JPut(") ( {} ) p {color: red }", "");
		propertyTests.JPut(") ( {} ) p {color: red }\ntd { color:red;}", "\ntd { color:red;}");

		propertyTests.JPut("td { background-position:bottom;}\n", "td { background-position:bottom;}\n");
		propertyTests.JPut("td { background:repeat-x;}\n", "td { background:repeat-x;}\n");
		propertyTests.JPut("td { background: scroll transparent url(\"something.png\") }\n", "td { background: scroll transparent url(\"something.png\") }\n");
		propertyTests.JPut("td { background: scroll transparent url(\"something.png\") right }\n", "td { background: scroll transparent url(\"something.png\") right }\n");
		propertyTests.JPut("td { background: scroll transparent url(\"something.png\") right top }\n", "td { background: scroll transparent url(\"something.png\") right top }\n");
		propertyTests.JPut("td { background: scroll transparent url(\"something.png\") right top repeat }\n", "td { background: scroll transparent url(\"something.png\") right top repeat }\n");
		// Broken - extra slot at end, double bar only matches one element for each.
		propertyTests.JPut("td { background: scroll transparent url(\"something.png\") right top repeat url(\"something-else.png\") }\n", "td { }\n");

		// Double bar: recurse after recognising last element
		propertyTests.JPut("td { background:repeat-x none;}\n", "td { background:repeat-x none;}\n");
		propertyTests.JPut("td { background:repeat-x none transparent;}\n", "td { background:repeat-x none transparent;}\n");
		propertyTests.JPut("td { background:repeat-x none transparent scroll;}\n", "td { background:repeat-x none transparent scroll;}\n");

		propertyTests.JPut("td { background-position: bottom right }\n", "td { background-position: bottom right }\n");
		propertyTests.JPut("td { background-position: bottom right center }\n", "td { }\n");

		// Typo should not cause it to throw!
		propertyTests.JPut("td { background:no;}\n", "td {}\n");
		// This one was throwing NumberFormatException in double bar verifier
		propertyTests.JPut("td { background:repeat-x no;}\n", "td {}\n");
		propertyTests.JPut("td { background:repeat-x no transparent;}\n", "td {}\n");
		propertyTests.JPut("td { background:repeat-x no transparent scroll;}\n", "td {}\n");

		propertyTests.JPut("@media speech { h1 { azimuth: 30deg }; }", "@media speech { h1 { azimuth: 30deg }}");
		propertyTests.JPut("@media speech { h1 { azimuth: 0.877171rad }; }", "@media speech { h1 { azimuth: 0.877171rad }}");
		propertyTests.JPut("@media speech { h1 { azimuth: left-side behind }; }", "@media speech { h1 { azimuth: left-side behind }}");
		// Invalid combination
		propertyTests.JPut("@media speech { h1 { azimuth: left-side behind 30deg }; }", "@media speech { h1 { }}");
		propertyTests.JPut("@media speech { h1 { azimuth: inherit }; }", "@media speech { h1 { azimuth: inherit }}");
		// Wrong media type
		propertyTests.JPut("h1 { azimuth: inherit }", "h1 { }");

		// Partially bogus media
		propertyTests.JPut("@media screen, 3D {\n  P { color: green; }\n}", "@media screen {\n  P { color: green; }}");
		propertyTests.JPut("@media screen, tv {\n  P { color: green; }\n}", "@media screen, tv {\n  P { color: green; }}");

		propertyTests.JPut("td { background-attachment: scroll}", "td { background-attachment: scroll}");
		propertyTests.JPut("td { background-color: rgb(255, 255, 255)}", "td { background-color: rgb(255, 255, 255)}");
		propertyTests.JPut("td { background-color: #fff}", "td { background-color: #fff}");
		propertyTests.JPut("td { background-color: #ffffff}", "td { background-color: #ffffff}");
		propertyTests.JPut("td { background-color: rgb(100%,0%,50%)}", "td { background-color: rgb(100%,0%,50%)}");
		propertyTests.JPut("td { background-color: rgb(100%, 0%, 50%)}", "td { background-color: rgb(100%, 0%, 50%)}");
		// Values outside the standard RGB device gamut are allowed by the spec, they will be clipped and may be representible on some devices.
		propertyTests.JPut("td { background-color: rgb(300, 0, 0)}", "td { background-color: rgb(300, 0, 0)}");
		propertyTests.JPut("td { background-color: rgb(255, -10, 0)}", "td { background-color: rgb(255, -10, 0)}");
		propertyTests.JPut("td { background-color: rgb(110%, 0%, 0%)}", "td { background-color: rgb(110%, 0%, 0%)}");
		propertyTests.JPut("td { background-color: rgb(5.5%, -100%, 0%)}", "td { background-color: rgb(5.5%, -100%, 0%)}");

		// Invalid element
		propertyTests.JPut("silly { background-attachment: scroll}", "");
		// Percentage in background-position
		propertyTests.JPut("h3 { background-position: 30% top}", "h3 { background-position: 30% top}");
		propertyTests.JPut("h3 { background-position: 120% top}", "h3 { background-position: 120% top}");
		propertyTests.JPut("h3 { background-position: 8.5% top}", "h3 { background-position: 8.5% top}");
		propertyTests.JPut("p { line-height: 120% }", "p { line-height: 120% }");
		// Fractional lengths
		propertyTests.JPut("h3 { background-position: 3.3cm 20%}", "h3 { background-position: 3.3cm 20%}");
		// Negative fractional lengths
		propertyTests.JPut("h3 { background-position: -0.87em 20%}", "h3 { background-position: -0.87em 20%}");

		// Urls
		propertyTests.JPut("li { list-style: url(/KSK@redball.png) disc}", "li { list-style: url(\"/KSK@redball.png\") disc}");

		// Url with an encoded space
		propertyTests.JPut("h3 { background-image: url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page\") }", "h3 { background-image: url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page\") }");
		// Url with a space
		propertyTests.JPut("h3 { background-image: url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test page\") }", "h3 { background-image: url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page\") }");
		// Url with lower case chk@
		propertyTests.JPut("h3 { background-image: url(\"/chk@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page\") }", "h3 { background-image: url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page\") }");

		// url without "" in properties
		propertyTests.JPut("h3 { background-image: url(/chk@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page) }", "h3 { background-image: url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page\") }");

		// Escapes in strings
		propertyTests.JPut("h3 { background-image: url(/KSK@\\something.png);}", "h3 { background-image: url(\"/KSK@something.png\");}");
		propertyTests.JPut("h3 { background-image: url(/KSK@\\something.png?type=image/png\\26 force=true);}", "h3 { background-image: url(\"/KSK@something.png?type=image/png\");}");
		propertyTests.JPut("h3 { background-image: url(/KSK@\\something.png?type=image/png\\000026force=true);}", "h3 { background-image: url(\"/KSK@something.png?type=image/png\");}");
		propertyTests.JPut("h3 { background-image: url(/KSK@\\\"something\\\".png?type=image/png\\000026force=true);}", "h3 { background-image: url(\"/KSK@%22something%22.png?type=image/png\");}");
		// urls with whitespace after url(
		propertyTests.JPut("h3 { background-image: url( /KSK@\\\"something\\\".png?type=image/png\\000026force=true );}", "h3 { background-image: url(\"/KSK@%22something%22.png?type=image/png\");}");
		propertyTests.JPut("h3 { background-image: url( \"/KSK@\\\"something\\\".png?type=image/png\\000026force=true\" );}", "h3 { background-image: url(\"/KSK@%22something%22.png?type=image/png\");}");

		// Invalid because sabotages tokenisation with the standard grammar (CSS2.1 4.3.4)
		propertyTests.JPut("h3 { background-image: url(/KSK@));}", "h3 {}");
		propertyTests.JPut("h3 { background-image: url(/KSK@');}", "h3 {} ");
		propertyTests.JPut("h3 { background-image: url(/KSK@\");}", "h3 {} ");
		propertyTests.JPut("h3 { background-image: url(/KSK@ test ));}", "h3 {}");
		// This *is* valid.
		propertyTests.JPut("h3 { background-image: url(/KSK@ );}", "h3 { background-image: url(\"/KSK@\");}");

		// Quoting the wierd bits
		propertyTests.JPut("h3 { background-image: url(/KSK@\\));}", "h3 { background-image: url(\"/KSK@%29\");}");
		propertyTests.JPut("h3 { background-image: url(/KSK@\\');}", "h3 { background-image: url(\"/KSK@%27\");}");
		propertyTests.JPut("h3 { background-image: url(/KSK@\\\");}", "h3 { background-image: url(\"/KSK@%22\");}");
		propertyTests.JPut("h3 { background-image: url(/KSK@\\ );}", "h3 { background-image: url(\"/KSK@%20\");}");
		// Valid in quoted URLs
		propertyTests.JPut("h3 { background-image: url(\"/KSK@)\");}", "h3 { background-image: url(\"/KSK@%29\");}");
		propertyTests.JPut("h3 { background-image: url(\"/KSK@'\");}", "h3 { background-image: url(\"/KSK@%27\");}");
		propertyTests.JPut("h3 { background-image: url(\"/KSK@\\\"\");}", "h3 { background-image: url(\"/KSK@%22\");}");
		propertyTests.JPut("h3 { background-image: url(\"/KSK@ \");}", "h3 { background-image: url(\"/KSK@%20\");}");


		// Mixed background
		propertyTests.JPut("h3 { background: url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page\") }", "h3 { background: url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page\") }");
		// CSS is case insensitive except for parts not under CSS control.
		propertyTests.JPut("h3 { BACKGROUND: URL(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page\") }", "h3 { BACKGROUND: URL(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page\") }");
		propertyTests.JPut("h3 { BACKGROUND: URL(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test page\") }", "h3 { BACKGROUND: url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page\") }");
		// HTML tags are case insensitive, but we downcase them.
		propertyTests.JPut("H3 { BACKGROUND: URL(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test page\") }", "H3 { BACKGROUND: url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page\") }");
		propertyTests.JPut("h3 { background: scroll url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page\") }", "h3 { background: scroll url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page\") }");
		propertyTests.JPut("h3 { background: scroll #f00 url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page\") }", "h3 { background: scroll #f00 url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page\") }");
		propertyTests.JPut("h3 { background: scroll rgb(100%, 2%, 1%) url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page\") }", "h3 { background: scroll rgb(100%, 2%, 1%) url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page\") }");
		propertyTests.JPut("h3 { background: 3.3cm 20%;}", "h3 { background: 3.3cm 20%;}");
		propertyTests.JPut("h3 { background: scroll 3.3cm 20%;}", "h3 { background: scroll 3.3cm 20%;}");
		propertyTests.JPut("h3 { background: scroll rgb(100%, 2%, 1%) 3.3cm 20%;}", "h3 { background: scroll rgb(100%, 2%, 1%) 3.3cm 20%;}");
		propertyTests.JPut("h3 { background: 3.3cm 20% url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page\");}", "h3 { background: 3.3cm 20% url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page\");}");
		propertyTests.JPut("h3 { background: scroll rgb(100%, 2%, 1%) 3.3cm 20% url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page\") }", "h3 { background: scroll rgb(100%, 2%, 1%) 3.3cm 20% url(\"/CHK@~~vxVQDfC9m8sR~M9zWJQKzCxLeZRWy6T1pWLM2XX74,2LY7xwOdUGv0AeJ2WKRXZG6NmiUL~oqVLKnh3XdviZU,AAIC--8/test%20page\") }");
		// CSS escapes, url escapes, combinations of the two
		propertyTests.JPut("h3 { background: url(\"\\/\\/www.google.com/google.png\");}", "h3 {}");
		propertyTests.JPut("h3 { background: url(\"\\2f \\2f www.google.com/google.png\");}", "h3 {}");
		propertyTests.JPut("h3 { background: url(\"\\00002f\\00002fwww.google.com/google.png\");}", "h3 {}");
		propertyTests.JPut("h3 { background: url(\"%2f%2fwww.google.com/google.png\");}", "h3 {}");
		propertyTests.JPut("h3 { background: url(\"\\25 2f\\25 2fwww.google.com/google.png\");}", "h3 {}");

		// Counters
		propertyTests.JPut("table { counter-increment: counter1 1}", "table { counter-increment: counter1 1}");
		// Counters with whacky identifiers
		propertyTests.JPut("table { counter-increment: \u0202ounter1 1}", "table { counter-increment: \u0202ounter1 1}");
		propertyTests.JPut("table { counter-increment: \\202 ounter1 1}", "table { counter-increment: \\202 ounter1 1}");
		propertyTests.JPut("table { counter-increment: c\\ounter1 1}", "table { counter-increment: c\\ounter1 1}");
		propertyTests.JPut("table { counter-increment: c\\ ounter1 1}", "table { counter-increment: c\\ ounter1 1}");
		propertyTests.JPut("table { counter-increment: c\\ \\}ounter1 1}", "table { counter-increment: c\\ \\}ounter1 1}");
		propertyTests.JPut("table { counter-increment: c\\ \\}oun\\:ter1 1}", "table { counter-increment: c\\ \\}oun\\:ter1 1}");
		propertyTests.JPut("table { counter-increment: c\\ \\}oun\\:ter1\\; 1}", "table { counter-increment: c\\ \\}oun\\:ter1\\; 1}");
		propertyTests.JPut("table { counter-increment: \\2 \\32 \\ c\\ \\}oun\\:ter1\\; 1}", "table { counter-increment: \\2 \\32 \\ c\\ \\}oun\\:ter1\\; 1}");
		propertyTests.JPut("table { counter-increment: \\000032\\2 \\32 \\ c\\ \\}oun\\:ter1\\; 1}", "table { counter-increment: \\000032\\2 \\32 \\ c\\ \\}oun\\:ter1\\; 1}");

		// Varying the number of words matched by each occurrence in a double bar.
		propertyTests.JPut("table { counter-reset: mycounter 1 hiscounter myothercounter 2;}", "table { counter-reset: mycounter 1 hiscounter myothercounter 2;}");

		// Content tests
		propertyTests.JPut("h1 { content: \"string with spaces\" }", "h1 { content: \"string with spaces\" }");
		propertyTests.JPut("h1 { content: attr(\\ \\ attr\\ with\\ spaces) }", "h1 { content: attr(\\ \\ attr\\ with\\ spaces) }");
		propertyTests.JPut("h1 { content: \"string with spaces\" attr(\\ \\ attr\\ with\\ spaces) }", "h1 { content: \"string with spaces\" attr(\\ \\ attr\\ with\\ spaces) }");
		propertyTests.JPut("h1 { content: \"string with curly brackets { }\";}", "h1 { content: \"string with curly brackets { }\";}");
		propertyTests.JPut("h1 { content: \"\\\"\";}", "h1 { content: \"\\\"\";}");
		// Invalid escapes in a string
		propertyTests.JPut("h1 { content: \"\\1\";}", "h1 {}");
		propertyTests.JPut("h1 { content: \"\\f\";}", "h1 {}");
		propertyTests.JPut("h1 { content: \"\\\n\";}", "h1 {}");
		propertyTests.JPut("h1 { content: \"\\\r\";}", "h1 {}");
		propertyTests.JPut("h1 { content: \"\\\f\";}", "h1 {}");
		// Valid escapes in a string
		propertyTests.JPut("h1 { content: \"\\202 \";}", "h1 { content: \"\\202 \";}");
		propertyTests.JPut("h1 { content: \"\\g \";}", "h1 { content: \"\\g \";}");
		propertyTests.JPut("h1 { content: \"\\\t \";}", "h1 { content: \"\\\t \";}");
		propertyTests.JPut("h1 { content: \"\\} \";}", "h1 { content: \"\\} \";}");
		// Valid escapes in an identifier
		propertyTests.JPut("h1 { content: attr(\\202 \\ test);}", "h1 { content: attr(\\202 \\ test);}");
		propertyTests.JPut("h1 { content: attr(\\000202\\ test);}", "h1 { content: attr(\\000202\\ test);}");
		propertyTests.JPut("h1 { content: attr(\\;\\ test);}", "h1 { content: attr(\\;\\ test);}");
		propertyTests.JPut("h1 { content: attr(\\}\\ test);}", "h1 { content: attr(\\}\\ test);}");
		// Refer to counters
		propertyTests.JPut("h1 { content: counter(\\202 \\ \\test, none);}", "h1 { content: counter(\\000202\\000020test, none);}");
		propertyTests.JPut("h1:before {content: counter(chapno, upper-roman) \". \"}", "h1:before {content: counter(chapno, upper-roman) \". \"}");
		propertyTests.JPut("p.special:before {content: \"Special! \"}", "p.special:before {content: \"Special! \"}");

		// Strip nulls
		propertyTests.JPut("h2 { color: red }", "h2 { color: red }");
		propertyTests.JPut("h2 { color: red\0 }", "h2 { color: red }");

		// Lengths must have a unit
		propertyTests.JPut("h2 { border-width: 1.5em;}\n","h2 { border-width: 1.5em;}\n");
		propertyTests.JPut("h2 { border-width: 12px;}\n","h2 { border-width: 12px;}\n");
		propertyTests.JPut("h2 { border-width: -12px;}\n","h2 { border-width: -12px;}\n");
		propertyTests.JPut("h2 { border-width: 1.5;}\n","h2 {}\n");
		propertyTests.JPut("h2 { border-width: 0;}\n","h2 { border-width: 0;}\n");
		propertyTests.JPut("h2 { border-width: 10;}\n","h2 {}\n");
		propertyTests.JPut("h1 { margin: 0.5em;}", "h1 { margin: 0.5em;}");
		propertyTests.JPut("h1 { margin: 1ex;}", "h1 { margin: 1ex;}");
		propertyTests.JPut("p { font-size: 12px;}", "p { font-size: 12px;}");
		propertyTests.JPut("h3 { word-spacing: 4mm }", "h3 { word-spacing: 4mm }");
		// CSS 3.0 Length units (ch, rem, vw, vh, vmin, vmax)
		propertyTests.JPut("img { max-height: 12ch;}\n","img { max-height: 12ch;}\n");
		propertyTests.JPut("img { max-height: 12rem;}\n","img { max-height: 12rem;}\n");
		propertyTests.JPut("img { max-height: 12vw;}\n","img { max-height: 12vw;}\n");
		propertyTests.JPut("img { max-height: 12vh}\n","img { max-height: 12vh}\n");
		propertyTests.JPut("img { max-height: 12vmin }\n","img { max-height: 12vmin }\n");
		propertyTests.JPut("img { max-height: 1.2vmax }\n","img { max-height: 1.2vmax }\n");

		// Fonts
		propertyTests.JPut("h2 { font-family: times new roman;}\n", "h2 { font-family: times new roman;}\n");
		propertyTests.JPut("h2 { font-family: Times New Roman;}\n", "h2 { font-family: Times New Roman;}\n");
		propertyTests.JPut("h2 { font-family: \"Times New Roman\";}\n", "h2 { font-family: \"Times New Roman\";}\n");
		propertyTests.JPut("h2 { font-family: inherit;}\n", "h2 { font-family: inherit;}\n");
		propertyTests.JPut("h2 { font-family: \"Times New Roman\" , \"Arial\";}\n","h2 { font-family: \"Times New Roman\" , \"Arial\";}\n");
		propertyTests.JPut("h2 { font-family: \"Times New Roman\", \"Arial\";}\n","h2 { font-family: \"Times New Roman\", \"Arial\";}\n");
		propertyTests.JPut("h2 { font-family: \"Times New Roman\", \"Arial\", \"Helvetica\";}\n","h2 { font-family: \"Times New Roman\", \"Arial\", \"Helvetica\";}\n");
		propertyTests.JPut("h2 { font-family: \"Times New Roman\", Arial;}\n","h2 { font-family: \"Times New Roman\", Arial;}\n");
		propertyTests.JPut("h2 { font-family: Times New Roman, Arial;}\n","h2 { font-family: Times New Roman, Arial;}\n");
		propertyTests.JPut("h2 { font-family: serif, Times New Roman, Arial;}\n","h2 { font-family: serif, Times New Roman, Arial;}\n");
		propertyTests.JPut("h2 { font: Times New Roman;}\n", "h2 { font: Times New Roman;}\n");
		propertyTests.JPut("h2 { font: \"Times New Roman\";}\n", "h2 { font: \"Times New Roman\";}\n");
		propertyTests.JPut("h2 { font: medium \"Times New Roman\";}\n", "h2 { font: medium \"Times New Roman\";}\n");
		propertyTests.JPut("h2 { font: medium Times New Roman, Arial Black;}\n", "h2 { font: medium Times New Roman, Arial Black;}\n");
		propertyTests.JPut("h2 { font: italic small-caps 500 1.5em Times New Roman, Arial Black;}\n", "h2 { font: italic small-caps 500 1.5em Times New Roman, Arial Black;}\n");
		propertyTests.JPut("h2 { font: 1.5em/12pt Times New Roman, Arial Black;}\n", "h2 { font: 1.5em/12pt Times New Roman, Arial Black;}\n");
		propertyTests.JPut("h2 { font: small-caps 1.5em/12pt Times New Roman, Arial Black;}\n", "h2 { font: small-caps 1.5em/12pt Times New Roman, Arial Black;}\n");
		propertyTests.JPut("h2 { font: 500 1.5em/12pt Times New Roman, Arial Black;}\n", "h2 { font: 500 1.5em/12pt Times New Roman, Arial Black;}\n");
		propertyTests.JPut("h2 { font: small-caps 500 1.5em/12pt Times New Roman, Arial Black;}\n", "h2 { font: small-caps 500 1.5em/12pt Times New Roman, Arial Black;}\n");
		propertyTests.JPut("h2 { font: 500 \"Times New Roman\";}\n", "h2 { font: 500 \"Times New Roman\";}\n");
		propertyTests.JPut("h2 { font-weight: 500;}\n", "h2 { font-weight: 500;}\n");
		propertyTests.JPut("h2 { font: normal \"Times New Roman\";}\n", "h2 { font: normal \"Times New Roman\";}\n");
		propertyTests.JPut("h2 { font: 500 normal \"Times New Roman\";}\n", "h2 { font: 500 normal \"Times New Roman\";}\n");
		propertyTests.JPut("h2 { font: 500 normal Times New Roman;}\n", "h2 { font: 500 normal Times New Roman;}\n");
		propertyTests.JPut("h2 { font: 500 normal Times New Roman, Arial Black;}\n", "h2 { font: 500 normal Times New Roman, Arial Black;}\n");
		propertyTests.JPut("h2 { font: 500 normal 1.5em/12pt Times New Roman, Arial Black;}\n", "h2 { font: 500 normal 1.5em/12pt Times New Roman, Arial Black;}\n");
		propertyTests.JPut("h2 { font: small-caps 500 normal 1.5em/12pt Times New Roman, Arial Black;}\n", "h2 { font: small-caps 500 normal 1.5em/12pt Times New Roman, Arial Black;}\n");
		// There was a point where this worked, it's wrong.
		propertyTests.JPut("h2 { font: times 10pt new roman;}\n", "h2 {}\n");
		propertyTests.JPut("h2 { font: 10pt times new roman;}\n", "h2 { font: 10pt times new roman;}\n");

		// Space is not required either after or before comma!
		propertyTests.JPut("h2 { font-family: Verdana,sans-serif }", "h2 { font-family: Verdana,sans-serif }");
		// Case in generic keywords
		propertyTests.JPut("h2 { font-family: Verdana,Sans-Serif }", "h2 { font-family: Verdana,Sans-Serif }");
		// This one is from the text Activelink Index
		propertyTests.JPut("h2 { font: normal 12px/15px Verdana,sans-serif }", "h2 { font: normal 12px/15px Verdana,sans-serif }");
		// From Activelink Index. This is invalid but browsers will probably change sans to sans-serif; and we will allow it as it might be a generic font family.
		propertyTests.JPut("h2 { font:normal 12px/15px Verdana,sans}", "h2 { font:normal 12px/15px Verdana,sans}");
		// Some fonts that are not on the list but are syntactically valid
		propertyTests.JPut("h2 { font-family: Times New Reman;}\n", "h2 { font-family: Times New Reman;}\n");
		propertyTests.JPut("h2 { font-family: \"Times New Reman\";}\n", "h2 { font-family: \"Times New Reman\";}\n");
		propertyTests.JPut("h2 { font: Times New Reman;}\n", "h2 { font: Times New Reman;}\n");
		propertyTests.JPut("h2 { font-family: zaphod beeblebrox,bitstream vera sans,arial,sans-serif}", "h2 { font-family: zaphod beeblebrox,bitstream vera sans,arial,sans-serif}");
		// NOT syntactically valid
		propertyTests.JPut("h2 { font-family: http://www.badguy.com/myfont.ttf}", "h2 {}");
		propertyTests.JPut("h2 { font-family: times new roman,arial,verdana }", "h2 { font-family: times new roman,arial,verdana }");
		// Misc
		propertyTests.JPut("h2 {\n  font-weight: bold;\n  font-size: 12px;\n  line-height: 14px;\n  font-family: Helvetica;\n  font-variant: normal;\n  font-style: normal\n}", "h2 {\n  font-weight: bold;\n  font-size: 12px;\n  line-height: 14px;\n  font-family: Helvetica;\n  font-variant: normal;\n  font-style: normal\n}");
		propertyTests.JPut("h1 { color: red; font-style: 12pt }", "h1 { color: red; }");
		propertyTests.JPut("p { color: blue; font-vendor: any;\n    font-variant: small-caps }", "p { color: blue;\n    font-variant: small-caps }");
		propertyTests.JPut("em em { font-style: normal }", "em em { font-style: normal }");

		// voice-family
		propertyTests.JPut("@media aural { p[character=romeo]\n     { voice-family: \"Laurence Olivier\", charles, male }}", "@media aural { p[character=romeo] { voice-family: \"Laurence Olivier\", charles, male }}");

		// Short percentage value
		propertyTests.JPut("body { bottom: 1%;}", "body { bottom: 1%;}");
		// Shape
		propertyTests.JPut("p { clip: rect(5px, 40px, 45px, 5px); }", "p { clip: rect(5px, 40px, 45px, 5px); }");
		propertyTests.JPut("p { clip: rect(auto, auto, 45px, 5px); }", "p { clip: rect(auto, auto, 45px, 5px); }");

		// play-during
		propertyTests.JPut("@media speech { blockquote.sad { play-during: url(\"violins.aiff\") }}", "@media speech { blockquote.sad { play-during: url(\"violins.aiff\") }}");
		propertyTests.JPut("@media speech { blockquote Q   { play-during: url(\"harp.wav\") mix }}", "@media speech { blockquote Q { play-during: url(\"harp.wav\") mix }}");
		propertyTests.JPut("@media speech { span.quiet     { play-during: none } }", "@media speech { span.quiet { play-during: none }}");

		// Grandchildren
		propertyTests.JPut("div { color: red;}", "div { color: red;}");
		propertyTests.JPut("div * { color: red;}", "div * { color: red;}");
		propertyTests.JPut("div * p { color: red;}", "div * p { color: red;}");
		propertyTests.JPut("div * p[href] { color: red;}", "div * p[href] { color: red;}");
		propertyTests.JPut("div p *[href] { color: red;}", "div p *[href] { color: red;}");

		// Quotes not allowed around keywords
		propertyTests.JPut("* { width: \"auto\";}", "* {}");
		propertyTests.JPut("* { border: \"none\";}", "* {}");
		propertyTests.JPut("* { background: \"red\";}", "* {}");

		// Keywords may not be quoted
		propertyTests.JPut("* { color: r\\ed; }", "* { }");
		propertyTests.JPut("* { width: au\\to }", "* { }");

		// Block parsing error handling
		propertyTests.JPut("* { causta: \"}\" + ({7} * '\\'') } h2 { color: red;}", "* { } h2 { color: red;}");
		propertyTests.JPut("* { causta: \"}\" + ({inner-property: blahblahblah;} * '\\'') } h2 { color: red;}", "* { } h2 { color: red;}");

		// Auto-close of style sheet. NOT IMPLEMENTED! The first test tests that we handle unclosed sheet sanely, the second is commented out but would test closing it and parsing it.
		propertyTests.JPut("@media screen {\n  p:before { content: 'Hello", "@media screen {\n  p:before {}} ");
		//propertyTests.put("@media screen {\n  p:before { content: 'Hello", "@media screen {\n  p:before { content: 'Hello'; }}");

		// Integers
		propertyTests.JPut("p { line-height: 0;}", "p { line-height: 0;}");
		propertyTests.JPut("p { line-height: -0;}", "p { line-height: -0;}");
		propertyTests.JPut("p { line-height: +0;}", "p { line-height: +0;}");
		propertyTests.JPut("p { line-height: +0.1;}", "p { line-height: +0.1;}");

		// !important
		propertyTests.JPut("body {\n  color: black !important;\n  background: white !important;\n}", "body {\n  color: black !important;\n  background: white !important;\n}");
		propertyTests.JPut("p { text-indent: 1em ! important }", "p { text-indent: 1em ! important }");

		// Box model
		propertyTests.JPut("LI { color: white; background: blue; margin: 12px 12px 12px 12px; padding: 12px 0px 12px 12px; list-style: none }", "LI { color: white; background: blue; margin: 12px 12px 12px 12px; padding: 12px 0px 12px 12px; list-style: none }");
		propertyTests.JPut("LI.withborder { border-style: dashed; border-width: medium; border-color: lime; }", "LI.withborder { border-style: dashed; border-width: medium; border-color: lime; }");
		propertyTests.JPut("li { margin-top: inherit; margin-bottom: auto; margin-right: 12px; margin-left: 33%; }", "li { margin-top: inherit; margin-bottom: auto; margin-right: 12px; margin-left: 33%; }");
		propertyTests.JPut("h3 { padding: 32in 3.3%; }", "h3 { padding: 32in 3.3%; }");
		propertyTests.JPut("h3 { padding: inherit }", "h3 { padding: inherit }");
		propertyTests.JPut("h1 { border-width: thin medium thick 23pc }", "h1 { border-width: thin medium thick 23pc }");
		propertyTests.JPut("div { border-color: red transparent green #f0f }", "div { border-color: red transparent green #f0f }");
		propertyTests.JPut("#xy34 { border-style: none dotted solid inset }", "#xy34 { border-style: none dotted solid inset }");
		propertyTests.JPut("#xy34 { border-style: solid dotted }", "#xy34 { border-style: solid dotted }");
		propertyTests.JPut("h1 { border-bottom: thick solid red }", "h1 { border-bottom: thick solid red }");
		propertyTests.JPut("h1[foo] { border: solid red; }", "h1[foo] { border: solid red; }");
		propertyTests.JPut("div { box-sizing: content-box; }", "div { box-sizing: content-box; }");
		propertyTests.JPut("div { box-sizing: border-box; }", "div { box-sizing: border-box; }");
		propertyTests.JPut("div { box-sizing: invalidValueToTestFilter; }", "div { }");
		propertyTests.JPut("div { box-sizing: inherit; }", "div { box-sizing: inherit; }");

		// Visual formatting
		propertyTests.JPut("body { display: inline }\np { display: block }", "body { display: inline }\np { display: block }");
		propertyTests.JPut("body.abc { display: run-in }", "body.abc { display: run-in }");
		propertyTests.JPut("body.abc { display: none }", "body.abc { display: none }");
		propertyTests.JPut("body.abc { display: inherit }", "body.abc { display: inherit }");
		propertyTests.JPut("div { display: list-item; }", "div { display: list-item; }");
		propertyTests.JPut("div { display: list-item flow; }", "div { display: list-item flow; }");
		propertyTests.JPut("div { display: list-item block flow; }", "div { display: list-item block flow; }");
		propertyTests.JPut("div { display: block list-item flow; }", "div { display: block list-item flow; }");
		propertyTests.JPut("div { display: inline-block; }", "div { display: inline-block; }");
		propertyTests.JPut("div { display: inline-flex; }", "div { display: inline-flex; }");
		propertyTests.JPut("div { display: table; }", "div { display: table; }");
		propertyTests.JPut("div { display: ruby; }", "div { display: ruby; }");
		propertyTests.JPut("div { display: ruby-text-container; }", "div { display: ruby-text-container; }");
		propertyTests.JPut("@media screen { h1#first { position: fixed } }\n@media print { h1#first { position: static } }", "@media screen { h1#first { position: fixed }}\n@media print { h1#first { position: static }}");
		propertyTests.JPut("body { top: auto; left: inherit; right: 23em; bottom: 3.2% }", "body { top: auto; left: inherit; right: 23em; bottom: 3.2% }");
		propertyTests.JPut("EM { padding: 2px; margin: 1em; border-width: medium; border-style: dashed; line-height: 2.4em; }", "EM { padding: 2px; margin: 1em; border-width: medium; border-style: dashed; line-height: 2.4em; }");
		propertyTests.JPut("p { width: 10em; border: solid aqua; }\nspan { float: left; width: 5em; height: 5em; border: solid blue; }", "p { width: 10em; border: solid aqua; }\nspan { float: left; width: 5em; height: 5em; border: solid blue; }");
		propertyTests.JPut("img.icon { float: left; margin-left: 0; }", "img.icon { float: left; margin-left: 0; }");
		propertyTests.JPut("i { float: inherit } b { float: none }", "i { float: inherit } b { float: none }");
		propertyTests.JPut("img { clear: right }", "img { clear: right }");
		propertyTests.JPut("body { display: block; font-size:12px; line-height: 200%; width: 400px; height: 400px }", "body { display: block; font-size:12px; line-height: 200%; width: 400px; height: 400px }");
		propertyTests.JPut("#inner { float: right; width: 130px; color: blue }", "#inner { float: right; width: 130px; color: blue }");
		propertyTests.JPut(".abc { z-index: auto; } h1 p { z-index: 3; } h2 p { z-index: inherit }", ".abc { z-index: auto; } h1 p { z-index: 3; } h2 p { z-index: inherit }");
		propertyTests.JPut("blockquote { direction: rtl; unicode-bidi: BIDI-OVERRIDE }", "blockquote { direction: rtl; unicode-bidi: BIDI-OVERRIDE }");
		propertyTests.JPut("div { border-inline-start-color: transparent; border-inline-start-style: dotted; border-inline-start-width: thick; }", "div { border-inline-start-color: transparent; border-inline-start-style: dotted; border-inline-start-width: thick; }");

		// Visual details
		propertyTests.JPut("p { width: 100px } h1,h2,h3 { width: 150% } body { width: auto }", "p { width: 100px } h1,h2,h3 { width: 150% } body { width: auto }");
		propertyTests.JPut("body { min-width: 80%; max-width: 32px; } table { max-width: none }", "body { min-width: 80%; max-width: 32px; } table { max-width: none }");
		propertyTests.JPut("p { height: 100px; min-height: inherit; max-height: 33% }", "p { height: 100px; min-height: inherit; max-height: 33% }");
		propertyTests.JPut("div { line-height: 1.2; font-size: 10pt }", "div { line-height: 1.2; font-size: 10pt }");
		propertyTests.JPut("div { line-height: 1.2em; font-size: 10pt }", "div { line-height: 1.2em; font-size: 10pt }");
		propertyTests.JPut("div { line-height: 120%; font-size: 10pt }", "div { line-height: 120%; font-size: 10pt }");
		propertyTests.JPut("th { vertical-align: 67%; } td { vertical-align: 33px } li { vertical-align: sub }", "th { vertical-align: 67%; } td { vertical-align: 33px } li { vertical-align: sub }");

		// Visual effects
		propertyTests.JPut("#scroller { overflow: scroll; height: 5em; margin: 5em; }", "#scroller { overflow: scroll; height: 5em; margin: 5em; }");
		propertyTests.JPut("body { clip: auto } h1,h2,h3 { clip: inherit } p { clip: rect(5px, 40px, 45px, 5px); }", "body { clip: auto } h1,h2,h3 { clip: inherit } p { clip: rect(5px, 40px, 45px, 5px); }");
		propertyTests.JPut("#container2 { position: absolute; top: 2in; left: 2in; width: 2in; visibility: hidden; }", "#container2 { position: absolute; top: 2in; left: 2in; width: 2in; visibility: hidden; }");

		// Generated content
		propertyTests.JPut("p.note:before { content: \"Note: \" } p.note { border: solid green }", "p.note:before { content: \"Note: \" } p.note { border: solid green }");
		propertyTests.JPut("q:before { content: open-quote; color: red }", "q:before { content: open-quote; color: red }");
		propertyTests.JPut("body:after { content: \"The End\"; display: block; margin-top: 2em; text-align: center; }", "body:after { content: \"The End\"; display: block; margin-top: 2em; text-align: center; }");
		propertyTests.JPut("h1:before { content: \"Chapter \" counter(test) \" \" open-quote attr(chaptername) close-quote }", "h1:before { content: \"Chapter \" counter(test) \" \" open-quote attr(chaptername) close-quote }");
		propertyTests.JPut("em:before { content: url(\"emphasis.png\") }", "em:before { content: url(\"emphasis.png\") }");
		propertyTests.JPut("body { quotes: none }", "body { quotes: none }");
		propertyTests.JPut("body { quotes: inherit }", "body { quotes: inherit }");
		propertyTests.JPut("body { quotes: \"'\" \"'\" }", "body { quotes: \"'\" \"'\" }");
		propertyTests.JPut("body:lang(en) { quotes: \"'\" \"'\" \"\\\"\" \"\\\"\" }", "body:lang(en) { quotes: \"'\" \"'\" \"\\\"\" \"\\\"\" }");
		propertyTests.JPut("body { quotes: \"'\" \"'\" \"\\\"\" }", "body { }");
		propertyTests.JPut("blockquote p:before     { content: open-quote } blockquote p:after      { content: no-close-quote } blockquote p.last:after { content: close-quote }", "blockquote p:before { content: open-quote } blockquote p:after { content: no-close-quote } blockquote p.last:after { content: close-quote }");
		propertyTests.JPut("H1:before {\n    content: \"Chapter \" counter(chapter) \". \";\n    counter-increment: chapter;  /* Add 1 to chapter */\n}", "H1:before {\n    content: \"Chapter \" counter(chapter) \". \";\n    counter-increment: chapter;  \n}");
		propertyTests.JPut("OL { counter-reset: item }\nLI { display: block }\nLI:before { content: counter(item) \". \"; counter-increment: item }", "OL { counter-reset: item }\nLI { display: block }\nLI:before { content: counter(item) \". \"; counter-increment: item }");
		propertyTests.JPut("LI:before { content: counters(item, \".\") }", "LI:before { content: counters(item, \".\") }");
		propertyTests.JPut("LI:before { content: counters(item, \".\") \" \" }", "LI:before { content: counters(item, \".\") \" \" }");
		propertyTests.JPut("OL { counter-reset: item }\nLI { display: block }\nLI:before { content: counters(item, \".\") \" \"; counter-increment: item }", "OL { counter-reset: item }\nLI { display: block }\nLI:before { content: counters(item, \".\") \" \"; counter-increment: item }");
		propertyTests.JPut("H1:before        { content: counter(chno, upper-latin) \". \" }", "H1:before { content: counter(chno, upper-latin) \". \" }");
		propertyTests.JPut("BLOCKQUOTE:after { content: \" [\" counter(bq, lower-greek) \"]\" }", "BLOCKQUOTE:after { content: \" [\" counter(bq, lower-greek) \"]\" }");
		propertyTests.JPut("ol { list-style-type: lower-roman }   ", "ol { list-style-type: lower-roman }   ");
		propertyTests.JPut("ol { list-style-image: url(ol.png); } ul { list-style-image: none }", "ol { list-style-image: url(\"ol.png\"); } ul { list-style-image: none }");
		propertyTests.JPut("ul         { list-style: outside }\nul.compact { list-style: inside }", "ul { list-style: outside }\nul.compact { list-style: inside }");
		propertyTests.JPut("ul { list-style: upper-roman inside url(ul.png) }", "ul { list-style: upper-roman inside url(\"ul.png\") }");
		propertyTests.JPut("ol.alpha > li { list-style: lower-alpha }", "ol.alpha>li { list-style: lower-alpha }");

		// Paged media
		propertyTests.JPut("@page { margin: 3cm; }", "@page { margin: 3cm; }");
		propertyTests.JPut("@page :left {\n  margin-left: 4cm;\n  margin-right: 3cm;\n}", "@page :left {\n  margin-left: 4cm;\n  margin-right: 3cm;\n}");
		propertyTests.JPut("@page :first { margin-top: 10cm } * { margin: 10px }", "@page :first { margin-top: 10cm } * { margin: 10px }");
		propertyTests.JPut("h1 { page-break-before: always; orphans: 3; widows: 4 } h2 { page-break-after: inherit; orphans: 277; widows: inherit } h3 { page-break-inside: avoid; orphans: inherit; widows: 10 }", "h1 { page-break-before: always; orphans: 3; widows: 4 } h2 { page-break-after: inherit; orphans: 277; widows: inherit } h3 { page-break-inside: avoid; orphans: inherit; widows: 10 }");

		// Colors
		propertyTests.JPut("em { color: rgb(255,0,0) }", "em { color: rgb(255,0,0) }");
		propertyTests.JPut("body { background: url(\"background.jpeg\") }", "body { background: url(\"background.jpeg\") }");
		propertyTests.JPut("body { background-color: green } table { background-color: transparent } h1, h2, h3 { background-color: #F00 }", "body { background-color: green } table { background-color: transparent } h1, h2, h3 { background-color: #F00 }");
		propertyTests.JPut("body { background-image: url(\"marble.png\") } p { background-image: none }", "body { background-image: url(\"marble.png\") } p { background-image: none }");
		propertyTests.JPut("body {\n  background: white url(\"pendant.png\");\n  background-repeat: repeat-y;\n  background-position: center;\n}", "body {\n  background: white url(\"pendant.png\");\n  background-repeat: repeat-y;\n  background-position: center;\n}");
		propertyTests.JPut("body { background-attachment: fixed }", "body { background-attachment: fixed }");
		propertyTests.JPut("body { background: white url(ledger.png) fixed; }", "body { background: white url(\"ledger.png\") fixed; }");
		propertyTests.JPut("body { background-position: 100% 100% } h1 { background-position: 3% bottom } h2 { background-position: 3cm 2mm } h3 { background-position: right } h4 { background-position: center bottom } h5 { background-position: inherit }", "body { background-position: 100% 100% } h1 { background-position: 3% bottom } h2 { background-position: 3cm 2mm } h3 { background-position: right } h4 { background-position: center bottom } h5 { background-position: inherit }");
		propertyTests.JPut("body { background: url(\"banner.jpeg\") right top }", "body { background: url(\"banner.jpeg\") right top }");
		propertyTests.JPut("body { background: url(\"banner.jpeg\") center }", "body { background: url(\"banner.jpeg\") center }");
		propertyTests.JPut("P { background: url(\"chess.png\") gray 50% repeat fixed }", "P { background: url(\"chess.png\") gray 50% repeat fixed }");

		// Text
		propertyTests.JPut("p { text-indent: 3em }", "p { text-indent: 3em }");
		propertyTests.JPut("p { text-indent: 33% }", "p { text-indent: 33% }");
		propertyTests.JPut("div.important { text-align: center }", "div.important { text-align: center }");
		propertyTests.JPut("a:visited,a:link { text-decoration: underline }", "");
		propertyTests.JPut("a:any-link { text-decoration: underline }", "a:any-link { text-decoration: underline }");
		propertyTests.JPut("a:any-link { text-decoration: underline red }", "a:any-link { text-decoration: underline red }");
		propertyTests.JPut("blockquote { text-decoration: underline overline line-through blink } h1 { text-decoration: none } h2 { text-decoration: inherit }","blockquote { text-decoration: underline overline line-through blink } h1 { text-decoration: none } h2 { text-decoration: inherit }");
		propertyTests.JPut("blockquote { letter-spacing: 0.1em }", "blockquote { letter-spacing: 0.1em }");
		propertyTests.JPut("blockquote { letter-spacing: normal }", "blockquote { letter-spacing: normal }");
		propertyTests.JPut("h1 { word-spacing: 1em }", "h1 { word-spacing: 1em }");
		propertyTests.JPut("h1 { word-wrap: normal } h2 { word-wrap: break-word } h1 { word-wrap: anywhere }",
                          "h1 { word-wrap: normal } h2 { word-wrap: break-word } h1 { word-wrap: anywhere }");
		propertyTests.JPut("h1 { text-transform: uppercase }", "h1 { text-transform: uppercase }");
		propertyTests.JPut("pre        { white-space: pre } p          { white-space: normal } td[nowrap] { white-space: nowrap }", "pre { white-space: pre } p { white-space: normal } td[nowrap] { white-space: nowrap }");
		propertyTests.JPut("pre[wrap]  { white-space: pre-wrap }", "pre[wrap] { white-space: pre-wrap }");
		propertyTests.JPut("th { text-align: center; font-weight: bold }", "th { text-align: center; font-weight: bold }");
		propertyTests.JPut("th { vertical-align: baseline } td { vertical-align: middle }", "th { vertical-align: baseline } td { vertical-align: middle }");
		propertyTests.JPut("caption { caption-side: top }", "caption { caption-side: top }");

		// Tables
		propertyTests.JPut("table    { display: table }\ntr       { display: table-row }\nthead    { display: table-header-group }\ntbody    { display: table-row-group }\ntfoot    { display: table-footer-group }\ncol      { display: table-column }\ncolgroup { display: table-column-group }\ntd, th   { display: table-cell }\ncaption  { display: table-caption }",
				"table { display: table }\ntr { display: table-row }\nthead { display: table-header-group }\ntbody { display: table-row-group }\ntfoot { display: table-footer-group }\ncol { display: table-column }\ncolgroup { display: table-column-group }\ntd, th { display: table-cell }\ncaption { display: table-caption }");
		propertyTests.JPut("caption { caption-side: bottom; \n width: auto;\n text-align: left }", "caption { caption-side: bottom; \n width: auto;\n text-align: left }");
		propertyTests.JPut("table { table-layout: fixed; margin-left: 2em;margin-right: 2em }", "table { table-layout: fixed; margin-left: 2em;margin-right: 2em }");
		propertyTests.JPut("table { border-collapse: collapse; border-spacing: 12em 11cm; border-spacing: 10px; border-spacing: 0; border-spacing: inherit }", "table { border-collapse: collapse; border-spacing: 12em 11cm; border-spacing: 10px; border-spacing: 0; border-spacing: inherit }");
		propertyTests.JPut("table      { border: outset 10pt; border-collapse: separate; border-spacing: 15pt } td { border: inset 5pt } td.special { border: inset 10pt }", "table { border: outset 10pt; border-collapse: separate; border-spacing: 15pt } td { border: inset 5pt } td.special { border: inset 10pt }");
		// Checking properties against elements is invalid because of inheritance. empty-cells applies to td, th only, but if set on table it is inherited, this example taken from CSS2.1 spec.
		propertyTests.JPut("table { empty-cells: show }", "table { empty-cells: show }");

		// User interface
		propertyTests.JPut(":link,:visited { cursor: url(example.svg#linkcursor) url(hyper.cur) pointer }", "");
        propertyTests.JPut(":any-link { cursor: url(example.svg#linkcursor) 2, url(hyper.cur), pointer }", ":any-link { }");

		// UI colors
		propertyTests.JPut("p { color: WindowText; background-color: Window }", "p { color: WindowText; background-color: Window }");
		propertyTests.JPut("button { outline : thick solid}", "button { outline: thick solid}");
		propertyTests.JPut(":focus  { outline: thick solid black }", ":focus { outline: thick solid black }");
		propertyTests.JPut(":active { outline: thick solid red }", ":active { outline: thick solid red }");

		// Aural style sheets
		propertyTests.JPut("@media speech {\n  body { voice-family: Paul }\n}", "@media speech {\n  body { voice-family: Paul }}");
		propertyTests.JPut("@media aural {\n  body { voice-family: Paul }\n}", "@media aural {\n  body { voice-family: Paul }}");
		propertyTests.JPut("@media speech { h1, h2, h3, h4, h5, h6 { voice-family: Paul; stress: 20; richness: 90; cue-before: url(\"ping.au\") } p.heidi { azimuth: center-left } p.peter { azimuth: right } p.goat { volume: x-soft }}",
				"@media speech { h1, h2, h3, h4, h5, h6 { voice-family: Paul; stress: 20; richness: 90; cue-before: url(\"ping.au\") } p.heidi { azimuth: center-left } p.peter { azimuth: right } p.goat { volume: x-soft }}");
		propertyTests.JPut("@media speech { body { volume: 10 } h1, h2 { volume: 50% } h3, h4 { volume: silent } p { volume: inherit }}",
				"@media speech { body { volume: 10 } h1, h2 { volume: 50% } h3, h4 { volume: silent } p { volume: inherit }}");
		propertyTests.JPut("@media aural { q { speak: spell-out }}", "@media aural { q { speak: spell-out }}");
		propertyTests.JPut("@media aural { blockquote { pause-after: 1s } h1 { pause-before: 10% } p { pause-after: inherit }}",
				"@media aural { blockquote { pause-after: 1s } h1 { pause-before: 10% } p { pause-after: inherit }}");
		propertyTests.JPut("@media speech { h1 { pause: 10ms 10% } p { pause: inherit }}", "@media speech { h1 { pause: 10ms 10% } p { pause: inherit }}");
		propertyTests.JPut("@media speech { h1 { cue-before: none; cue-after: url(\"h1.au\") } }", "@media speech { h1 { cue-before: none; cue-after: url(\"h1.au\") }}");
		propertyTests.JPut("@media speech { a {cue-before: url(\"bell.aiff\"); cue-after: url(\"dong.wav\") }}","@media speech { a {cue-before: url(\"bell.aiff\"); cue-after: url(\"dong.wav\") }}");
		propertyTests.JPut("@media speech { h1 {cue-before: url(\"pop.au\"); cue-after: url(\"pop.au\") }}", "@media speech { h1 {cue-before: url(\"pop.au\"); cue-after: url(\"pop.au\") }}");
		propertyTests.JPut("@media speech { h1 {cue: url(\"pop.au\") }}", "@media speech { h1 {cue: url(\"pop.au\") }}");
		propertyTests.JPut("@media aural { blockquote.sad { play-during: url(\"violins.aiff\") }}", "@media aural { blockquote.sad { play-during: url(\"violins.aiff\") }}");
		propertyTests.JPut("@media aural { blockquote Q   { play-during: url(\"harp.wav\") mix }}","@media aural { blockquote Q { play-during: url(\"harp.wav\") mix }}");
		propertyTests.JPut("@media speech { span.quiet     { play-during: none }}", "@media speech { span.quiet { play-during: none }}");
		propertyTests.JPut("@media speech { h1   { elevation: above } tr.a { elevation: 60deg } tr.b { elevation: 30deg } tr.c { elevation: level }}", "@media speech { h1 { elevation: above } tr.a { elevation: 60deg } tr.b { elevation: 30deg } tr.c { elevation: level }}");
		propertyTests.JPut("@media speech { body { speech-rate: slow } i,em { speech-rate: 450.1 }}","@media speech { body { speech-rate: slow } i,em { speech-rate: 450.1 }}");
		propertyTests.JPut("@media speech { body { pitch: x-low } i { pitch: 5kHz } b { pitch: 500Hz }}", "@media speech { body { pitch: x-low } i { pitch: 5kHz } b { pitch: 500Hz }}");
		propertyTests.JPut("@media speech { body { pitch-range: 50; stress: 20 } h1,h2,h3 { pitch-range: 10.0; stress: 5.0 } p { pitch-range: inherit; stress: inherit; richness: 20 }}", "@media speech { body { pitch-range: 50; stress: 20 } h1,h2,h3 { pitch-range: 10.0; stress: 5.0 } p { pitch-range: inherit; stress: inherit; richness: 20 }}");
		propertyTests.JPut("@media speech { .phone { speak-punctuation: code; speak-numeral: digits }}", "@media speech { .phone { speak-punctuation: code; speak-numeral: digits }}");
		propertyTests.JPut("@media speech { table { speak-header: always } table.quick { speak-header: once } table.sub { speak-header: inherit }}", "@media speech { table { speak-header: always } table.quick { speak-header: once } table.sub { speak-header: inherit }}");
		propertyTests.JPut("@media speech { h1 { voice-family: announcer, male } p.part.romeo  { voice-family: romeo, male } p.part.juliet { voice-family: juliet, female }}", "@media speech { h1 { voice-family: announcer, male } p.part.romeo { voice-family: romeo, male } p.part.juliet { voice-family: juliet, female }}");

		// Banned selectors
		propertyTests.JPut(":visited { color:red }", "");
		propertyTests.JPut("a:visited { color:red }", "");
		propertyTests.JPut(":visited,:active { color:red }", ":active { color:red }");
		propertyTests.JPut("a:visited,:active { color:red }", ":active { color:red }");
		propertyTests.JPut(":active,:visited { color:red }", ":active { color:red }");
		propertyTests.JPut(":active,a:visited { color:red }", ":active { color:red }");
		propertyTests.JPut(":focus,:visited,:active { color:red }", ":focus,:active { color:red }");
		propertyTests.JPut(":focus,a:visited,:active { color:red }", ":focus,:active { color:red }");

		// Flex-box Test
		propertyTests.JPut("nav > ul { display: flex; }", "nav>ul { display: flex; }");
		propertyTests.JPut("nav > ul > li {\n  min-width: 100px;\n  /* Prevent items from getting too small for their content. */\n  }", "nav>ul>li {\n  min-width: 100px;\n  \n  }");
		propertyTests.JPut("nav > ul > #login {\n  margin-left: auto;\n}", "nav>ul>#login {\n  margin-left: auto;\n}");
		propertyTests.JPut("div { flex-flow: row nowrap; }", "div { flex-flow: row nowrap; }");
		propertyTests.JPut("div { flex-grow: 5; }", "div { flex-grow: 5; }");
		propertyTests.JPut("div { flex: 64 content; }", "div { flex: 64 content; }");
		propertyTests.JPut("div { flex-basis: 5px; }", "div { flex-basis: 5px; }");
		propertyTests.JPut("div { flex-basis: content; }", "div { flex-basis: content; }");
		propertyTests.JPut("div { flex: 64 ; }", "div { flex: 64; }");
		propertyTests.JPut("nav { flex-shrink: 3; }", "nav { flex-shrink: 3; }");
		propertyTests.JPut("div { flex-wrap: nowrap ; }", "div { flex-wrap: nowrap; }");
		propertyTests.JPut("div { flex-wrap: wrap ; }", "div { flex-wrap: wrap; }");
		propertyTests.JPut("div { flex-wrap: wrap-reverse; }", "div { flex-wrap: wrap-reverse; }");
		propertyTests.JPut("div { flex-direction: column-reverse; }", "div { flex-direction: column-reverse; }");
		propertyTests.JPut("div { order: 5; flex-basis: content; }", "div { order: 5; flex-basis: content; }");
		propertyTests.JPut("div { justify-content: flex-start; }", "div { justify-content: flex-start; }");
		propertyTests.JPut("div { justify-content: flex-end; }", "div { justify-content: flex-end; }");
		propertyTests.JPut("div { justify-content: center; }", "div { justify-content: center; }");
		propertyTests.JPut("div { justify-content: space-between; }", "div { justify-content: space-between; }");
		propertyTests.JPut("div { justify-content: space-around; }", "div { justify-content: space-around; }");
		propertyTests.JPut("div { justify-items: legacy center; }", "div { justify-items: legacy center; }");
		propertyTests.JPut("div { justify-items: auto; }", "div { justify-items: auto; }");
		propertyTests.JPut("div { justify-items: baseline; }", "div { justify-items: baseline; }");
		propertyTests.JPut("div { justify-items: true left; }", "div { justify-items: true left; }");
		propertyTests.JPut("div { justify-items: self-start; }", "div { justify-items: self-start; }");
		propertyTests.JPut("div { justify-items: self-start legacy left; }", "div { }");
		propertyTests.JPut("div { justify-items: left; }", "div { justify-items: left; }");
		propertyTests.JPut("div { align-self: true center; }", "div { align-self: true center; }");
		propertyTests.JPut("div { align-self: center true; }", "div { align-self: center true; }");
		propertyTests.JPut("div { align-self: center true center; }", "div { }");
		propertyTests.JPut("div { justify-self: true center; }", "div { justify-self: true center; }");
		propertyTests.JPut("div { justify-self: center true; }", "div { justify-self: center true; }");
		propertyTests.JPut("div { justify-self: center true center; }", "div { }");

		propertyTests.JPut("div { align-content: flex-start; }", "div { align-content: flex-start; }");
		propertyTests.JPut("div { align-content: space-between; }", "div { align-content: space-between; }");
		propertyTests.JPut("div { align-content: true flex-start; }", "div { align-content: true flex-start; }");
		propertyTests.JPut("div { align-content: flex-start safe; }", "div { align-content: flex-start safe; }");
		propertyTests.JPut("div { align-self: baseline; }", "div { align-self: baseline; }");
		propertyTests.JPut("div { align-self: stretch; }", "div { align-self: stretch; }");
		propertyTests.JPut("div { align-items: stretch; }", "div { align-items: stretch; }");
		propertyTests.JPut("div { align-items: flex-end; }", "div { align-items: flex-end; }");
		// all valid properties but too many of them
		propertyTests.JPut("div { display: block list-item flow list-item; }", "div { }");
		// all valid but repeated when repetition is not allowed
		propertyTests.JPut("div { display: list-item flow flow; }", "div { }");
		propertyTests.JPut("div { display: invalidItem; }", "div { }");
		propertyTests.JPut("div { display: block invalidItem; }", "div { }");

		// Navigation Attributes for CSS3 UI
		propertyTests.JPut("body { nav-down: auto; }",  "body { nav-down: auto; }");
		propertyTests.JPut("body { nav-down: h2#java current; }",  "body { nav-down: h2#java current; }");
		propertyTests.JPut("body { nav-up: #java root; }",  "body { nav-up: #java root; }");
		propertyTests.JPut("body { nav-left: div.bold '<target-name>'; }",  "body { }");
		propertyTests.JPut("button#foo { nav-left: #bar \"sidebar\"; }", "button#foo { nav-left: #bar \"sidebar\"; }");
		propertyTests.JPut("button#foo { nav-left: invalidSelector \"sidebar\"; }", "button#foo { }");

		// transition-*
		// valid, 1 value
		propertyTests.JPut("div { transition-duration: 5s; }", "div { transition-duration: 5s; }");
		propertyTests.JPut("div { transition-delay: 1s; }", "div { transition-delay: 1s; }");
		propertyTests.JPut("div { transition-property: width; }", "div { transition-property: width; }");
		propertyTests.JPut("div { transition-timing-function: ease; }", "div { transition-timing-function: ease; }");
		// valid, 2 values
		propertyTests.JPut("div { transition-duration: 5s, 1s; }", "div { transition-duration: 5s, 1s; }");
		propertyTests.JPut("div { transition-delay: 1s, 3s; }", "div { transition-delay: 1s, 3s; }");
		propertyTests.JPut("div { transition-property: width, transform; }", "div { transition-property: width, transform; }");
		propertyTests.JPut("div { transition-timing-function: ease, ease-out; }", "div { transition-timing-function: ease, ease-out; }");
		// invalid, no values
		propertyTests.JPut("div { transition-duration: ; }", "div { }");
		propertyTests.JPut("div { transition-delay: ; }", "div { }");
		propertyTests.JPut("div { transition-property: ; }", "div { }");
		propertyTests.JPut("div { transition-timing-function: ; }", "div { }");
		// invalid, wrong values
		propertyTests.JPut("div { transition-duration: \"test\"; }", "div { }");
		propertyTests.JPut("div { transition-delay: \"test\"; }", "div { }");
		propertyTests.JPut("div { transition-property: \"test\"; }", "div { }");
		propertyTests.JPut("div { transition-timing-function: \"test\"; }", "div { }");
		
		// writing mode
		propertyTests.JPut("#a { writing-mode: vertical-rl; text-underline-position: left; }", "#a { writing-mode: vertical-rl; text-underline-position: left; }");
		propertyTests.JPut("#b { writing-mode: horizontal-tb; text-underline-position: auto; inline-size: max-content; block-size: 200px; }", "#b { writing-mode: horizontal-tb; text-underline-position: auto; inline-size: max-content; block-size: 200px; }");

		// Compositing and Blending
		propertyTests.JPut("#foo { background: url(\"1.png\"); background-blend-mode: darken; }", "#foo { background: url(\"1.png\"); background-blend-mode: darken; }");
		propertyTests.JPut("#foo {mix-blend-mode: luminosity; }", "#foo {mix-blend-mode: luminosity; }");
		
		// new property values
		propertyTests.JPut("div { overflow: clip; clear: inline-end; text-decoration: revert; float: inline-end;}", "div { overflow: clip; clear: inline-end; text-decoration: revert; float: inline-end;}");
		propertyTests.JPut("#a {unicode-bidi: isolate;}", "#a {unicode-bidi: isolate;}");
		propertyTests.JPut("textarea#x {caret-color: currentcolor;}", "textarea#x {caret-color: currentcolor;}");
		propertyTests.JPut("div { word-wrap: anywhere; overflow-wrap: anywhere; }", "div { word-wrap: anywhere; overflow-wrap: anywhere; }");
		propertyTests.JPut("div { white-space-collapse: collapse; }", "div { white-space-collapse: collapse; }");
		propertyTests.JPut("#a { word-break: keep-all; font-kerning: none; }", "#a { word-break: keep-all; font-kerning: none; }");
		propertyTests.JPut("#a { tab-size: 4; }", "#a { tab-size: 4; }");
		propertyTests.JPut("#a { tab-size: 12pt; }", "#a { tab-size: 12pt; }");
		propertyTests.JPut("img#a { object-fit: scale-down; }", "img#a { object-fit: scale-down; }");
		propertyTests.JPut("#x { list-style-type: korean-hanja-formal }", "#x { list-style-type: korean-hanja-formal }");
		propertyTests.JPut("#x { list-style-type: \"*\" }", "#x { list-style-type: \"*\" }");
		propertyTests.JPut("#x { max-inline-size: none; min-block-size: auto; }", "#x { max-inline-size: none; min-block-size: auto; }");
		propertyTests.JPut("#x { text-combine-upright: all; }", "#x { text-combine-upright: all; }");
		propertyTests.JPut("#x { text-decoration-thickness: 5px; }", "#x { text-decoration-thickness: 5px; }");
		propertyTests.JPut("#x { dominant-baseline: alphabetic; }", "#x { dominant-baseline: alphabetic; }");
		propertyTests.JPut("#x { margin-block: 3px 3%; margin-inline: 5%; margin-inline-end: 4px; margin-inline-start: auto; }", "#x { margin-block: 3px 3%; margin-inline: 5%; margin-inline-end: 4px; margin-inline-start: auto; }");
		propertyTests.JPut("#x { padding-block: 3px 3%; padding-inline: 5%; padding-inline-end: 4px; padding-inline-start: 1em; }", "#x { padding-block: 3px 3%; padding-inline: 5%; padding-inline-end: 4px; padding-inline-start: 1em; }");
		propertyTests.JPut("#x { text-orientation: upright; }", "#x { text-orientation: upright; }");
		propertyTests.JPut("#x { scroll-snap-align: start end; }", "#x { scroll-snap-align: start end; }");
		propertyTests.JPut("#x { scroll-snap-stop: always; }", "#x { scroll-snap-stop: always; }");
		propertyTests.JPut("#x { scroll-snap-type: both proximity; } #y { scroll-snap-type: x; }", "#x { scroll-snap-type: both proximity; } #y { scroll-snap-type: x; }");
		propertyTests.JPut("#box1:hover {rotate: 90deg;} #box2:hover {rotate: y 180deg;} #box3:hover {rotate: 1 2 1 360deg;} #box4:hover {rotate: none;}", "#box1:hover {rotate: 90deg;} #box2:hover {rotate: y 180deg;} #box3:hover {rotate: 1 2 1 360deg;} #box4:hover {rotate: none;}");
		propertyTests.JPut("#a {rotate: 1;} #b {rotate: 0.1;} #c {rotate: 1 2 3 4;} #d {rotate: x;}", "#a {} #b {} #c {} #d {}");
		propertyTests.JPut("#a {object-position: top;} #b {object-position: 25% 75%;} #c {object-position: 1cm top;} #d {object-position: bottom 10px right 20px;}", "#a {object-position: top;} #b {object-position: 25% 75%;} #c {object-position: 1cm top;} #d {object-position: bottom 10px right 20px;}");
		propertyTests.JPut("#a {background-position: top;} #b {background-position: 25% 75%;} #c {background-position: 1cm top;} #d {background-position: bottom 10px right 20px;}", "#a {background-position: top;} #b {background-position: 25% 75%;} #c {background-position: 1cm top;} #d {background-position: bottom 10px right 20px;}");
		propertyTests.JPut("#a {object-position: top top;} #b {object-position: 25% top 75% left;} #c {object-position: left 10px right 20px;} #d {object-position: top right bottom left;}", "#a {} #b {} #c {} #d {}");
		propertyTests.JPut("td { border-inline-end: 2px dotted; border-block-start: medium dashed blue }", "td { border-inline-end: 2px dotted; border-block-start: medium dashed blue }");

		// text-emphasis
		propertyTests.JPut("#x { text-emphasis: triangle blue; }", "#x { text-emphasis: triangle blue; }"); // java.lang.NullPointerException
		propertyTests.JPut("#x { text-emphasis: filled triangle blue; }", "#x { text-emphasis: filled triangle blue; }");
		propertyTests.JPut("#x { text-emphasis-style: triangle; text-emphasis-color: blue; }", "#x { text-emphasis-style: triangle; text-emphasis-color: blue; }");
		// text-shadow
		propertyTests.JPut("#x { text-shadow: 1px 1px 2px black; }", "#x { text-shadow: 1px 1px 2px black; }");
		propertyTests.JPut("#x { text-shadow: #fc0 1px 0 10px; }", "#x { text-shadow: #fc0 1px 0 10px; }");
		propertyTests.JPut("#x { text-shadow: 5px 5px #558abb; }", "#x { text-shadow: 5px 5px #558abb; }");
		propertyTests.JPut("#x { text-shadow: white 2px 5px; }", "#x { text-shadow: white 2px 5px; }");
		propertyTests.JPut("#x { text-shadow: 5px 10px; }", "#x { text-shadow: 5px 10px; }");
		propertyTests.JPut("#x { text-shadow: 1px 1px 2px 1px black; }", "#x { }");
		// not possible to parse a comma separated list?
		//propertyTests.put("#x { text-shadow: 1px 1px 2px red, 0 0 1em blue, 0 0 0.2em blue; }", "#x { text-shadow: 1px 1px 2px red, 0 0 1em blue, 0 0 0.2em blue; }");

		// dark mode
		propertyTests.JPut(":root { color-scheme: light dark; }", ":root { color-scheme: light dark; }");
		propertyTests.JPut(":root { color-scheme: only light; }", ":root { color-scheme: only light; }");

		return true;
	}

	FilterMIMEType cssMIMEType;

	public CSSParserTest() => SetUp();

	public void SetUp() {
		new NodeL10n();
		//if (TestProperty.VERBOSE) {
		//	Logger.setupStdoutLogging(LogLevel.MINOR, "freenet.client.filter:DEBUG");
		//}
		ContentFilter.Init();
		cssMIMEType = ContentFilter.GetMIMEType("text/css");
	}

	[Fact]
	public void TestCSS1Selector() {
		TestCssSelectorFiltering(CSS1_SELECTOR);
		Assert.Equal(CSS_DELETE_INVALID_SELECTORC, Filter(CSS_DELETE_INVALID_SELECTOR));
		Assert.Equal("", Filter(CSS_INVALID_MEDIA_CASCADE));
	}

	private void TestCssSelectorFiltering(IDictionary<string, string> cssSelectorMap) {
		foreach (KeyValuePair<string, string> entry in cssSelectorMap) {
			string key = entry.Key;
			string value = entry.Value;
			Assert.True(Filter(key).JContains(value), "key=\"" + key + "\" value=\"" + Filter(key) + "\" should be \"" + value + "\"");
		}
	}

	private void TestBadSelectorFiltering(ISet<string> badSelectorSet) {
		foreach (string key in badSelectorSet) {
			Assert.Equal("", Filter(key));
		}
	}

	[Fact]
	public void TestCSS2Selector() {
		TestCssSelectorFiltering(CSS2_SELECTOR);
		TestBadSelectorFiltering(CSS2_BAD_SELECTOR);
	}

	[Fact]
	public void TestCSS3Selector() {
		TestCssSelectorFiltering(CSS3_SELECTOR);
		TestBadSelectorFiltering(CSS3_BAD_SELECTOR);
	}
	
	[Fact]
	public void TestCSS4Selector() {
		TestCssSelectorFiltering(CSS_SELECTOR_LEVEL4);
	}

	[Fact]
	public void TestCSS4SelectorBad() {
		TestBadSelectorFiltering(CSS_BAD_SELECTOR_LEVEL4);
	}
	
	[Fact]
	public void TestNewlines() {
		Assert.Equal(CSS_STRING_NEWLINESC, Filter(CSS_STRING_NEWLINES));
	}

	[Fact]
	public void TestBackgroundURL() {
		Assert.Equal(CSS_BACKGROUND_URLC, Filter(CSS_BACKGROUND_URL));
		Assert.Equal(CSS_LCASE_BACKGROUND_URLC, Filter(CSS_LCASE_BACKGROUND_URL));
	}

	[Fact]
	public void TestImports() {
		Assert.Equal(CSS_IMPORTC, Filter(CSS_IMPORT));
		Assert.Equal(CSS_IMPORT2C, Filter(CSS_IMPORT2));
		Assert.Equal(CSS_IMPORT_MULTI_MEDIAC, Filter(CSS_IMPORT_MULTI_MEDIA));
		Assert.Equal(CSS_IMPORT_MULTI_MEDIA_BOGUSC, Filter(CSS_IMPORT_MULTI_MEDIA_BOGUS));
		Assert.Equal(CSS_IMPORT_MULTI_MEDIA_ALLC, Filter(CSS_IMPORT_MULTI_MEDIA_ALL));
		Assert.Equal(CSS_IMPORT_TYPEC, Filter(CSS_IMPORT_TYPE));
		Assert.Equal(CSS_IMPORT_SPACE_IN_STRINGC, Filter(CSS_IMPORT_SPACE_IN_STRING));
		Assert.Equal(CSS_IMPORT_QUOTED_STUFFC, Filter(CSS_IMPORT_QUOTED_STUFF));
		Assert.Equal(CSS_IMPORT_QUOTED_STUFF2C, Filter(CSS_IMPORT_QUOTED_STUFF2));
		Assert.Equal(CSS_IMPORT_NOURL_TWOMEDIASC, Filter(CSS_IMPORT_NOURL_TWOMEDIAS));
		Assert.Equal("", Filter(CSS_IMPORT_UNQUOTED));
		Assert.Equal(CSS_IMPORT_NOURLC, Filter(CSS_IMPORT_NOURL));
		Assert.Equal(CSS_IMPORT_BRACKETC, Filter(CSS_IMPORT_BRACKET));
		Assert.Equal(CSS_LATE_IMPORTC, Filter(CSS_LATE_IMPORT));
		Assert.Equal(CSS_LATE_IMPORT2C, Filter(CSS_LATE_IMPORT2));
		Assert.Equal(CSS_LATE_IMPORT3C, Filter(CSS_LATE_IMPORT3));
		Assert.Equal(CSS_BOGUS_AT_RULEC, Filter(CSS_BOGUS_AT_RULE));
		Assert.Equal(PRESERVE_CDO_CDCC, Filter(PRESERVE_CDO_CDC));
		Assert.Equal(BROKEN_BEFORE_IMPORTC, Filter(BROKEN_BEFORE_IMPORT));
		Assert.Equal(BROKEN_BEFORE_MEDIAC, Filter(BROKEN_BEFORE_MEDIA));
	}

	[Fact]
	public void TestEscape() {
		Assert.Equal(CSS_ESCAPED_LINKC, Filter(CSS_ESCAPED_LINK));
		Assert.Equal(CSS_ESCAPED_LINK2C, Filter(CSS_ESCAPED_LINK2));
	}

	[Fact]
	public void TestProperties() {
		foreach (KeyValuePair<string, string> entry in propertyTests) {
			string key = entry.Key;
			string value = entry.Value;
			Assert.Equal(value, Filter(key));
		}
	}

	private string Filter(string css) {
		StringWriter w = new StringWriter();
		GenericReadFilterCallback cb = new GenericReadFilterCallback(new JavaURI("/CHK@OR904t6ylZOwoobMJRmSn7HsPGefHSP7zAjoLyenSPw,x2EzszO4Kqot8akqmKYXJbkD-fSj6noOVGB-K2YisZ4,AAIC--8/1-works.html"), null, null, null);
		CSSParser p = new CSSParser(new StringReader(css), w, false, cb, "UTF-8", false, false);
		p.Parse();
		return w.ToString();
	}

	[Fact]
	public void TestCharset() {
		// Test whether @charset is passed through when it is correct.
		string test = "@charset \"UTF-8\";\nh2 { color: red;}";
		Assert.Equal(Filter(test), test);
		// No quote marks
		string testUnquoted = "@charset UTF-8;\nh2 { color: red;}";
		Assert.Equal(Filter(testUnquoted), test);
		// Test whether the parse fails when @charset is not correct.
		string testFail = "@charset ISO-8859-1;\nh2 { color: red;};";
		Assert.ThrowsAny<IOException>(()=> Filter(testFail));

		// Test charset extraction
		GetCharsetTest("UTF-8");
		GetCharsetTest("UTF-16BE");
		GetCharsetTest("UTF-16LE");
		// FIXME: these next two are not supported or produce errors
		// getCharsetTest("UTF-32BE");
		// getCharsetTest("UTF-32LE");

		GetCharsetTest("ISO-8859-1", "UTF-8");
		GetCharsetTest("ISO-8859-15", "UTF-8");
		// FIXME add more ascii-based code pages?

		// IBM 1141-1144, 1147, 1149 do not use the same EBCDIC codes for the basic english alphabet.
		// But we can support these four EBCDIC variants.

		GetCharsetTest("IBM01140");
		GetCharsetTest("IBM01145", "IBM01140");
		GetCharsetTest("IBM01146", "IBM01140");
		GetCharsetTest("IBM01148", "IBM01140");

		GetCharsetTest("IBM1026");

		// Some unsupported charsets. These should not get through the filter.

		CharsetTestUnsupported("IBM01141");
		CharsetTestUnsupported("IBM01142");
		CharsetTestUnsupported("IBM01143");
		CharsetTestUnsupported("IBM01144");
		CharsetTestUnsupported("IBM01147");
		CharsetTestUnsupported("IBM01149");

		// Late charset is invalid
		Assert.Equal(LATE_CHARSETC, Filter(LATE_CHARSET));
		try {
			string output = Filter(WRONG_CHARSET);
			Assert.Fail("Should complain that detected charset differs from real charset, but returned \"" + output + "\"");
		} catch (IOException e) {
			// Ok.
			// FIXME should have a dedicated exception.
		}
		try {
			string output = Filter(NONSENSE_CHARSET);
			Assert.Fail("wrong charset output is \"" + output + "\" but it should throw!");
		} catch (UnsupportedCharsetInFilterException e) {
			// Ok.
		}

		Assert.Equal(BOM, Filter(BOM));
		Assert.Equal(LATE_BOMC, Filter(LATE_BOM));
	}

	private void GetCharsetTest(string charset) {
		GetCharsetTest(charset, null);
	}

	private void GetCharsetTest(string charset, string family) {
		string original = "@charset \""+charset+"\";\nh2 { color: red;}";
		byte[] bytes = JavaCharsets.ForName(charset).GetBytes(original);
		CSSReadFilter filter = new CSSReadFilter();
		// Detect with original charset.
		string detectedCharset = filter.GetCharset(bytes, bytes.Length, charset);
		Assert.True(charset.JEqualsIgnoreCase(detectedCharset), "Charset detected \""+detectedCharset+"\" should be \""+charset+"\" even when parsing with correct charset");
		BOMDetection bom = filter.GetCharsetByBOM(bytes, bytes.Length);
		string bomCharset = detectedCharset = bom == null ? null : bom.charset;
		Assert.True(detectedCharset == null || charset.JEqualsIgnoreCase(detectedCharset) || (family != null && family.JEqualsIgnoreCase(detectedCharset)), "Charset detected \""+detectedCharset+"\" should be \""+charset+"\" or \""+family+"\" from getCharsetByBOM");
		detectedCharset = ContentFilter.DetectCharset(bytes, bytes.Length, cssMIMEType, null);
		Assert.True(charset.JEqualsIgnoreCase(detectedCharset), "Charset detected \""+detectedCharset+"\" should be \""+charset+"\" from ContentFilter.detectCharset bom=\""+bomCharset+"\"");

		ArrayBucket inputBucket = new ArrayBucket(bytes);
		ArrayBucket outputBucket = new ArrayBucket();
		FilterStatus filterStatus;
		using (Stream inputStream = inputBucket.GetInputStream()) using (Stream outputStream = outputBucket.GetOutputStream()) {
			filterStatus = ContentFilter.Filter(inputStream, outputStream, "text/css", new JavaURI("/CHK@OR904t6ylZOwoobMJRmSn7HsPGefHSP7zAjoLyenSPw,x2EzszO4oobMJRmSn7HsPGefHSP7zAjoLyenSPw,x2EzszO4Kqot8akqmKYXJbkD-fSj6noOVGB-K2YisZ4,AAIC--8/1-works.html"),
				null, null, null, null
			);
		}
		Assert.Equal("text/css", filterStatus.mimeType);
		Assert.Equal(charset, filterStatus.charset);
		string filtered = JavaCharsets.ForName(charset).GetString(BucketTools.ToByteArray(outputBucket));
		Assert.Equal(original, filtered);
	}

	private void CharsetTestUnsupported(string charset) {
		string original = "@charset \""+charset+"\";\nh2 { color: red;}";
		byte[] bytes = JavaCharsets.ForName(charset).GetBytes(original);
		CSSReadFilter filter = new CSSReadFilter();
		string detectedCharset;
		BOMDetection bom = filter.GetCharsetByBOM(bytes, bytes.Length);
		string bomCharset = detectedCharset = bom == null ? null : bom.charset;
		Assert.Null(detectedCharset);
		detectedCharset = ContentFilter.DetectCharset(bytes, bytes.Length, cssMIMEType, null);
		Assert.True("utf-8".JEqualsIgnoreCase(detectedCharset), "Charset detected \""+detectedCharset+"\" should be unknown testing unsupported charset \""+charset+"\" from ContentFilter.detectCharset bom=\""+bomCharset+"\"");
		SimpleReadOnlyArrayBucket inputBucket = new SimpleReadOnlyArrayBucket(bytes);
		IBucket outputBucket = new ArrayBucket();
		FilterStatus filterStatus;
		using (Stream inputStream = inputBucket.GetInputStream()) using (Stream outputStream = outputBucket.GetOutputStream()) {
			filterStatus = ContentFilter.Filter(inputStream, outputStream, "text/css", new JavaURI("/CHK@OR904t6ylZOwoobMJRmSn7HsPGefHSP7zAjoLyenSPw,x2EzszO4Kqot8akqmKYXJbkD-fSj6noOVGB-K2YisZ4,AAIC--8/1-works.html"),
				null, null, null, null);
		}
		// It is safe to return utf-8, as long as we clobber the actual content; utf-8 is the default, but other stuff decoded to it is unlikely to be coherent...
		Assert.True(filterStatus.charset.JEqualsIgnoreCase(charset) || filterStatus.charset.JEqualsIgnoreCase("utf-8"), "ContentFilter.filter() returned charset \""+filterStatus.charset+"\" should be unknown testing  unsupported charset \""+charset+"\"");
		Assert.Equal("text/css", filterStatus.mimeType);
		string filtered = JavaCharsets.ForName(charset).GetString(BucketTools.ToByteArray(outputBucket));
		Assert.Equal("", filtered);
	}

	[Fact]
	public void TestMaybeCharset() {
		TestUseMaybeCharset("UTF-8");
		TestUseMaybeCharset("UTF-16");
		TestUseMaybeCharset("UTF-32LE");
		TestUseMaybeCharset("IBM01140");
	}

	private void TestUseMaybeCharset(string charset) {
		string original = "h2 { color: red;}";
		byte[] bytes = JavaCharsets.ForName(charset).GetBytes(original);
		SimpleReadOnlyArrayBucket inputBucket = new SimpleReadOnlyArrayBucket(bytes);
		IBucket outputBucket = new ArrayBucket();
		FilterStatus filterStatus;
		using (Stream inputStream = inputBucket.GetInputStream()) using (Stream outputStream = outputBucket.GetOutputStream()) {
			filterStatus = ContentFilter.Filter(inputStream, outputStream, "text/css", new JavaURI("/CHK@OR904t6ylZOwoobMJRmSn7HsPGefHSP7zAjoLyenSPw,x2EzszO4Kqot8akqmKYXJbkD-fSj6noOVGB-K2YisZ4,AAIC--8/1-works.html"),
				null, null, null, charset);
		}
		Assert.Equal(charset, filterStatus.charset);
		Assert.Equal("text/css", filterStatus.mimeType);
		string filtered = JavaCharsets.ForName(charset).GetString(BucketTools.ToByteArray(outputBucket));
		Assert.Equal(original, filtered);
	}

	[Fact]
	public void TestComment() {
		Assert.Equal(COMMENTC, Filter(COMMENT));
	}

	[Fact]
	public void TestWhitespace() {
		Assert.Equal(CSS_COMMA_WHITESPACE, Filter(CSS_COMMA_WHITESPACE));
	}

	[Fact]
	public void TestDoubleCommentStart() {
		Assert.Equal(Filter("/*/*"), "");
	}

	[Fact]
	public void TestTripleCommentStart() {
		Assert.Equal(Filter("/*/*/*"), "");
	}
}
