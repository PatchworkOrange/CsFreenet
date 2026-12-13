using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Keys;
using Freenet.Support;

namespace Freenet.Client.Filter;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */

/** Comprehensive CSS2.1 filter. The old jflex-based filter was very far
 * from comprehensive.
 * @author kurmiashish
 * @author Matthew Toseland <toad@amphibian.dyndns.org> (0xE43DA450)
 *
 * FIXME: Rewrite to parse properly. This works but is rather spaghettified.
 * JFlex on its own obviously won't work, but JFlex plus a proper grammar
 * should work fine.
 *
 * According to the CSS2.1 spec, in some cases spaces between tokens are
 * optional. We do NOT support this! A grammar-based parser might, although
 * really it's horrible, we shouldn't support it if it's not widely used...
 * See end of 1.4.2.1.
 */
class CSSTokenizerFilter {
	private TextReader r;
	internal TextWriter w = null;
	internal IFilterCallback cb;
	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(CSSTokenizerFilter));
	private readonly string passedCharset;
	private string detectedCharset;
	private readonly bool stopAtDetectedCharset;
	private readonly bool isInline;


	internal CSSTokenizerFilter(){
		passedCharset = "UTF-8";
		stopAtDetectedCharset = false;
		isInline = false;
	}

	internal CSSTokenizerFilter(TextReader r, TextWriter w, IFilterCallback cb, string charset, bool stopAtDetectedCharset, bool isInline) {
		this.r=r;
		this.w = w;
		this.cb=cb;
		passedCharset = charset;
		this.stopAtDetectedCharset = stopAtDetectedCharset;
		this.isInline = isInline;
	}

	public bool IsValidURI(string URI)
	{
		try
		{
			return URI.JEquals(cb.ProcessURI(URI, null));
		}
		catch(CommentException e)
		{
			return false;
		}
	}


	/* To save the memory, only those Verifier objects would be created which are actually present in the CSS document.
	 * allelementVerifiers contains all the CSS property tags as String. All loaded Verifier objects are stored in elementVerifier.
	 * When retrieving a Verifier object, first it is searched in elementVerifiers to see if it is already loaded.
	 * If it is not loaded then allelementVerifiers is checked to see if the property name is valid. If it is valid, then the desired Verifier object is loaded in allelemntVerifiers.
	 */

	// FIXME this is probably overkill, initialising all of them on startup would probably be cleaner code, less synchronization, at very little memory cost.
	// FIXME check how many bytes we save by lazy init here.

	private static readonly IDictionary<string, CSSPropertyVerifier> elementVerifiers = new JavaHashMap<string, CSSPropertyVerifier>();
	private static readonly HashSet<string> allelementVerifiers=new HashSet<string>();
	//Reference http://www.w3.org/TR/CSS2/propidx.html
	private static readonly bool __staticInit2 = StaticInit2();
	private static bool StaticInit2() {
		allelementVerifiers.JAdd("accent-color");
		allelementVerifiers.JAdd("align-content");
		allelementVerifiers.JAdd("align-items");
		allelementVerifiers.JAdd("align-self");
		allelementVerifiers.JAdd("all");
		allelementVerifiers.JAdd("appearance");
		allelementVerifiers.JAdd("azimuth");
		allelementVerifiers.JAdd("backface-visibility");
		allelementVerifiers.JAdd("background-attachment");
		allelementVerifiers.JAdd("background-blend-mode");
		allelementVerifiers.JAdd("background-clip");
		allelementVerifiers.JAdd("background-color");
		allelementVerifiers.JAdd("background-image");
		allelementVerifiers.JAdd("background-origin");
		allelementVerifiers.JAdd("background-position");
		allelementVerifiers.JAdd("background-position-x");
		allelementVerifiers.JAdd("background-position-y");
		allelementVerifiers.JAdd("background-repeat");
		allelementVerifiers.JAdd("background-size");
		allelementVerifiers.JAdd("background");
		allelementVerifiers.JAdd("block-size");
		allelementVerifiers.JAdd("border-collapse");
		allelementVerifiers.JAdd("border-color");
		allelementVerifiers.JAdd("border-top-color");
		allelementVerifiers.JAdd("border-bottom-color");
		allelementVerifiers.JAdd("border-right-color");
		allelementVerifiers.JAdd("border-left-color");
		allelementVerifiers.JAdd("border-block-end-color");
		allelementVerifiers.JAdd("border-block-start-color");
		allelementVerifiers.JAdd("border-inline-end-color");
		allelementVerifiers.JAdd("border-inline-start-color");
		allelementVerifiers.JAdd("border-spacing");
		allelementVerifiers.JAdd("border-style");
		allelementVerifiers.JAdd("border-top-style");
		allelementVerifiers.JAdd("border-bottom-style");
		allelementVerifiers.JAdd("border-left-style");
		allelementVerifiers.JAdd("border-right-style");
		allelementVerifiers.JAdd("border-block-end-style");
		allelementVerifiers.JAdd("border-block-start-style");
		allelementVerifiers.JAdd("border-inline-end-style");
		allelementVerifiers.JAdd("border-inline-start-style");
		allelementVerifiers.JAdd("border-left");
		allelementVerifiers.JAdd("border-top");
		allelementVerifiers.JAdd("border-right");
		allelementVerifiers.JAdd("border-bottom");
		allelementVerifiers.JAdd("border-block-end");
		allelementVerifiers.JAdd("border-block-start");
		allelementVerifiers.JAdd("border-inline-end");
		allelementVerifiers.JAdd("border-inline-start");
		allelementVerifiers.JAdd("border-top-width");
		allelementVerifiers.JAdd("border-right-width");
		allelementVerifiers.JAdd("border-bottom-width");
		allelementVerifiers.JAdd("border-left-width");
		allelementVerifiers.JAdd("border-width");
		allelementVerifiers.JAdd("border-block-end-width");
		allelementVerifiers.JAdd("border-block-start-width");
		allelementVerifiers.JAdd("border-bottom-width");
		allelementVerifiers.JAdd("border-inline-end-width");
		allelementVerifiers.JAdd("border-inline-start-width");
		allelementVerifiers.JAdd("border-left-width");
		allelementVerifiers.JAdd("border-right-width");
		allelementVerifiers.JAdd("border-top-width");
		allelementVerifiers.JAdd("border-radius");
		allelementVerifiers.JAdd("border-bottom-left-radius");
		allelementVerifiers.JAdd("border-bottom-right-radius");
		allelementVerifiers.JAdd("border-end-end-radius");
		allelementVerifiers.JAdd("border-end-start-radius");
		allelementVerifiers.JAdd("border-start-end-radius");
		allelementVerifiers.JAdd("border-start-start-radius");
		allelementVerifiers.JAdd("border-top-left-radius");
		allelementVerifiers.JAdd("border-top-right-radius");
		allelementVerifiers.JAdd("border-image-source");
		allelementVerifiers.JAdd("border-image-slice");
		allelementVerifiers.JAdd("border-image-width");
		allelementVerifiers.JAdd("border-image-outset");
		allelementVerifiers.JAdd("border-image-repeat");
		allelementVerifiers.JAdd("border-image");
		allelementVerifiers.JAdd("border");
		allelementVerifiers.JAdd("bottom");
		allelementVerifiers.JAdd("box-decoration-break");
		allelementVerifiers.JAdd("box-shadow");
		allelementVerifiers.JAdd("box-sizing");
		allelementVerifiers.JAdd("box-suppress");
		allelementVerifiers.JAdd("caption-side");
		allelementVerifiers.JAdd("caret-color");
		allelementVerifiers.JAdd("clear");
		allelementVerifiers.JAdd("clip");
		allelementVerifiers.JAdd("break-before");
		allelementVerifiers.JAdd("break-after");
		allelementVerifiers.JAdd("break-inside");
		allelementVerifiers.JAdd("color-scheme");
		allelementVerifiers.JAdd("column-count");
		allelementVerifiers.JAdd("column-fill");
		allelementVerifiers.JAdd("column-gap");
		allelementVerifiers.JAdd("column-rule-color");
		allelementVerifiers.JAdd("column-rule-style");
		allelementVerifiers.JAdd("column-rule-width");
		allelementVerifiers.JAdd("column-span");
		allelementVerifiers.JAdd("column-rule");
		allelementVerifiers.JAdd("column-width");
		allelementVerifiers.JAdd("columns");
		allelementVerifiers.JAdd("color");
		allelementVerifiers.JAdd("color-interpolation");
		allelementVerifiers.JAdd("color-rendering");
		allelementVerifiers.JAdd("content");
		allelementVerifiers.JAdd("counter-increment");
		allelementVerifiers.JAdd("counter-reset");
		allelementVerifiers.JAdd("cue-after");
		allelementVerifiers.JAdd("cue-before");
		allelementVerifiers.JAdd("cue");
		allelementVerifiers.JAdd("cursor");
		allelementVerifiers.JAdd("direction");
		allelementVerifiers.JAdd("display");
		allelementVerifiers.JAdd("dominant-baseline");
		allelementVerifiers.JAdd("elevation");
		allelementVerifiers.JAdd("empty-cells");
		allelementVerifiers.JAdd("flex");
		allelementVerifiers.JAdd("flex-basis");
		allelementVerifiers.JAdd("flex-direction");
		allelementVerifiers.JAdd("flex-flow");
		allelementVerifiers.JAdd("flex-grow");
		allelementVerifiers.JAdd("flex-shrink");
		allelementVerifiers.JAdd("flex-wrap");
		allelementVerifiers.JAdd("float");
		allelementVerifiers.JAdd("font-family");
		allelementVerifiers.JAdd("font-kerning");
		allelementVerifiers.JAdd("font-optical-sizing");
		allelementVerifiers.JAdd("font-size");
		allelementVerifiers.JAdd("font-style");
		allelementVerifiers.JAdd("font-variant");
		allelementVerifiers.JAdd("font-weight");
		allelementVerifiers.JAdd("font");
		allelementVerifiers.JAdd("hanging-punctuation");
		allelementVerifiers.JAdd("height");
		allelementVerifiers.JAdd("hyphenate-character");
		allelementVerifiers.JAdd("hyphens");
		allelementVerifiers.JAdd("image-orientation");
		allelementVerifiers.JAdd("image-rendering");
		allelementVerifiers.JAdd("inline-size");
		allelementVerifiers.JAdd("isolation");
		allelementVerifiers.JAdd("justify-content");
		allelementVerifiers.JAdd("justify-items");
		allelementVerifiers.JAdd("justify-self");
		allelementVerifiers.JAdd("left");
		allelementVerifiers.JAdd("letter-spacing");
		allelementVerifiers.JAdd("line-break");
		allelementVerifiers.JAdd("line-height");
		allelementVerifiers.JAdd("list-style-image");
		allelementVerifiers.JAdd("list-style-position");
		allelementVerifiers.JAdd("list-style-type");
		allelementVerifiers.JAdd("list-style");
		allelementVerifiers.JAdd("margin-block");
		allelementVerifiers.JAdd("margin-block-end");
		allelementVerifiers.JAdd("margin-block-start");
		allelementVerifiers.JAdd("margin-bottom");
		allelementVerifiers.JAdd("margin-inline");
		allelementVerifiers.JAdd("margin-inline-end");
		allelementVerifiers.JAdd("margin-inline-start");
		allelementVerifiers.JAdd("margin-left");
		allelementVerifiers.JAdd("margin-right");
		allelementVerifiers.JAdd("margin-top");
		allelementVerifiers.JAdd("margin");
		allelementVerifiers.JAdd("math-style");
		allelementVerifiers.JAdd("max-block-size");
		allelementVerifiers.JAdd("max-height");
		allelementVerifiers.JAdd("max-inline-size");
		allelementVerifiers.JAdd("max-width");
		allelementVerifiers.JAdd("min-block-size");
		allelementVerifiers.JAdd("min-height");
		allelementVerifiers.JAdd("min-inline-size");
		allelementVerifiers.JAdd("min-width");
		allelementVerifiers.JAdd("mix-blend-mode");
		allelementVerifiers.JAdd("nav-down");
		allelementVerifiers.JAdd("nav-left");
		allelementVerifiers.JAdd("nav-right");
		allelementVerifiers.JAdd("nav-up");
		allelementVerifiers.JAdd("object-fit");
		allelementVerifiers.JAdd("object-position");
		allelementVerifiers.JAdd("opacity");
		allelementVerifiers.JAdd("order");
		allelementVerifiers.JAdd("orphans");
		allelementVerifiers.JAdd("outline-color");
		allelementVerifiers.JAdd("outline-offset");
		allelementVerifiers.JAdd("outline-style");
		allelementVerifiers.JAdd("outline-width");
		allelementVerifiers.JAdd("outline");
		allelementVerifiers.JAdd("overflow");
		allelementVerifiers.JAdd("overflow-block");
		allelementVerifiers.JAdd("overflow-inline");
		allelementVerifiers.JAdd("overflow-wrap");
		allelementVerifiers.JAdd("overflow-x");
		allelementVerifiers.JAdd("overflow-y");
		allelementVerifiers.JAdd("overscroll-behavior");
		allelementVerifiers.JAdd("overscroll-behavior-block");
		allelementVerifiers.JAdd("overscroll-behavior-inline");
		allelementVerifiers.JAdd("overscroll-behavior-x");
		allelementVerifiers.JAdd("overscroll-behavior-y");
		allelementVerifiers.JAdd("padding-block");
		allelementVerifiers.JAdd("padding-block-end");
		allelementVerifiers.JAdd("padding-block-start");
		allelementVerifiers.JAdd("padding-bottom");
		allelementVerifiers.JAdd("padding-inline");
		allelementVerifiers.JAdd("padding-inline-end");
		allelementVerifiers.JAdd("padding-inline-start");
		allelementVerifiers.JAdd("padding-left");
		allelementVerifiers.JAdd("padding-right");
		allelementVerifiers.JAdd("padding-top");
		allelementVerifiers.JAdd("padding");
		allelementVerifiers.JAdd("page-break-after");
		allelementVerifiers.JAdd("page-break-before");
		allelementVerifiers.JAdd("page-break-inside");
		allelementVerifiers.JAdd("pause-after");
		allelementVerifiers.JAdd("pause-before");
		allelementVerifiers.JAdd("pause");
		allelementVerifiers.JAdd("perspective");
		allelementVerifiers.JAdd("pitch-range");
		allelementVerifiers.JAdd("pitch");
		allelementVerifiers.JAdd("play-during");
		allelementVerifiers.JAdd("punctuation-trim");
		allelementVerifiers.JAdd("pointer-events");
		allelementVerifiers.JAdd("position");
		allelementVerifiers.JAdd("quotes");
		allelementVerifiers.JAdd("resize");
		allelementVerifiers.JAdd("richness");
		allelementVerifiers.JAdd("right");
		allelementVerifiers.JAdd("rotate");
		allelementVerifiers.JAdd("row-gap");
		allelementVerifiers.JAdd("ruby-align");
		allelementVerifiers.JAdd("ruby-position");
		allelementVerifiers.JAdd("scroll-behavior");
		allelementVerifiers.JAdd("scroll-margin");
		allelementVerifiers.JAdd("scroll-margin-block");
		allelementVerifiers.JAdd("scroll-margin-block-end");
		allelementVerifiers.JAdd("scroll-margin-block-start");
		allelementVerifiers.JAdd("scroll-margin-bottom");
		allelementVerifiers.JAdd("scroll-margin-inline");
		allelementVerifiers.JAdd("scroll-margin-inline-end");
		allelementVerifiers.JAdd("scroll-margin-inline-start");
		allelementVerifiers.JAdd("scroll-margin-left");
		allelementVerifiers.JAdd("scroll-margin-right");
		allelementVerifiers.JAdd("scroll-margin-top");
		allelementVerifiers.JAdd("scroll-padding");
		allelementVerifiers.JAdd("scroll-padding-block");
		allelementVerifiers.JAdd("scroll-padding-block-end");
		allelementVerifiers.JAdd("scroll-padding-block-start");
		allelementVerifiers.JAdd("scroll-padding-bottom");
		allelementVerifiers.JAdd("scroll-padding-inline");
		allelementVerifiers.JAdd("scroll-padding-inline-end");
		allelementVerifiers.JAdd("scroll-padding-inline-start");
		allelementVerifiers.JAdd("scroll-padding-left");
		allelementVerifiers.JAdd("scroll-padding-right");
		allelementVerifiers.JAdd("scroll-padding-top");
		allelementVerifiers.JAdd("scroll-snap-align");
		allelementVerifiers.JAdd("scroll-snap-stop");
		allelementVerifiers.JAdd("scroll-snap-type");
		allelementVerifiers.JAdd("speak-header");
		allelementVerifiers.JAdd("speak-numeral");
		allelementVerifiers.JAdd("speak-punctuation");
		allelementVerifiers.JAdd("speak");
		allelementVerifiers.JAdd("speech-rate");
		allelementVerifiers.JAdd("stress");
		allelementVerifiers.JAdd("table-layout");
		allelementVerifiers.JAdd("tab-size");
		allelementVerifiers.JAdd("text-align");
		allelementVerifiers.JAdd("text-align-last");
		allelementVerifiers.JAdd("text-autospace");
		allelementVerifiers.JAdd("text-combine-upright");
		allelementVerifiers.JAdd("text-decoration");
		allelementVerifiers.JAdd("text-decoration-color");
		allelementVerifiers.JAdd("text-decoration-line");
		allelementVerifiers.JAdd("text-decoration-skip");
		allelementVerifiers.JAdd("text-decoration-skip-ink");
		allelementVerifiers.JAdd("text-decoration-style");
		allelementVerifiers.JAdd("text-decoration-thickness");
		allelementVerifiers.JAdd("text-emphasis");
		allelementVerifiers.JAdd("text-emphasis-color");
		allelementVerifiers.JAdd("text-emphasis-position");
		allelementVerifiers.JAdd("text-emphasis-style");
		allelementVerifiers.JAdd("text-indent");
		allelementVerifiers.JAdd("text-justify");
		allelementVerifiers.JAdd("text-orientation");
		allelementVerifiers.JAdd("text-outline");
		allelementVerifiers.JAdd("text-overflow");
		allelementVerifiers.JAdd("text-shadow");
		allelementVerifiers.JAdd("text-transform");
		allelementVerifiers.JAdd("text-underline-offset");
		allelementVerifiers.JAdd("text-underline-position");
		allelementVerifiers.JAdd("text-wrap");
		allelementVerifiers.JAdd("text-wrap-mode");
		allelementVerifiers.JAdd("text-wrap-style");
		allelementVerifiers.JAdd("top");
		allelementVerifiers.JAdd("transform");
		allelementVerifiers.JAdd("transform-origin");
		allelementVerifiers.JAdd("transition-delay");
		allelementVerifiers.JAdd("transition-duration");
		allelementVerifiers.JAdd("transition-property");
		allelementVerifiers.JAdd("transition-timing-function");
		allelementVerifiers.JAdd("translate");
		allelementVerifiers.JAdd("unicode-bidi");
		allelementVerifiers.JAdd("vertical-align");
		allelementVerifiers.JAdd("visibility");
		allelementVerifiers.JAdd("voice-family");
		allelementVerifiers.JAdd("volume");
		allelementVerifiers.JAdd("white-space");
		allelementVerifiers.JAdd("white-space-collapse");
		allelementVerifiers.JAdd("widows");
		allelementVerifiers.JAdd("width");
		allelementVerifiers.JAdd("word-break");
		allelementVerifiers.JAdd("word-spacing");
		allelementVerifiers.JAdd("word-wrap");
		allelementVerifiers.JAdd("writing-mode");
		allelementVerifiers.JAdd("z-index");
		allelementVerifiers.JAdd("zoom");
		return true;
	}

	/*
	 * Array for storing additional Verifier objects for validating Regular expressions in CSS Property value
	 * e.g. [ <color> | transparent]{1,4}. It is explained in detail in CSSPropertyVerifier class
	 */
	private static readonly CSSPropertyVerifier[] auxilaryVerifiers=new CSSPropertyVerifier[149];
	private static readonly bool __staticInit3 = StaticInit3();
	private static bool StaticInit3() {
		/*CSSPropertyVerifier(String[] allowedValues,String[] possibleValues,String expression,boolean onlyValueVerifier)*/
		//for background-position
		auxilaryVerifiers[2]=new CSSPropertyVerifier(JavaArrays.AsList("left","center","right"),JavaArrays.AsList("pe","le"),null,null,true); // FIXME: Side-relative values with 2 tokens
		auxilaryVerifiers[3]=new CSSPropertyVerifier(JavaArrays.AsList("top","center","bottom"),JavaArrays.AsList("pe","le"),null,null,true); // FIXME: Side-relative values with 2 tokens
		auxilaryVerifiers[4]=new CSSPropertyVerifier(JavaArrays.AsList("left","center","right"),null,null,null,true);
		auxilaryVerifiers[5]=new CSSPropertyVerifier(JavaArrays.AsList("top","center","bottom"),null,null,null,true);
		//<border-color>
		auxilaryVerifiers[11]=new CSSPropertyVerifier(null, JavaArrays.AsList("co"), null, null, true);
		//<border-style>
		auxilaryVerifiers[13]=new CSSPropertyVerifier(JavaArrays.AsList("none","hidden","dotted","dashed","solid","double","groove","ridge","inset","outset"),JavaArrays.AsList("le"),null,null,true);
		//<border-width>
		auxilaryVerifiers[14]=new CSSPropertyVerifier(JavaArrays.AsList("thin","medium","thick"),JavaArrays.AsList("le"),null,null,true);

		//list-style-type
		auxilaryVerifiers[35]=new CSSPropertyVerifier(JavaArrays.AsList("disc","circle","square","decimal","decimal-leading-zero","lower-roman","upper-roman","lower-greek","lower-latin","upper-latin","armenian","georgian","lower-alpha","upper-alpha","none","arabic-indic","bengali","cambodian","cjk-decimal","cjk-earthly-branch","cjk-heavenly-stem","cjk-ideographic","devanagari","disclosure-closed","disclosure-open","ethiopic-numeric","gujarati","gurmukhi","hebrew","hiragana","hiragana-iroha","japanese-formal","japanese-informal","kannada","katakana","katakana-iroha","khmer","korean-hangul-formal","korean-hanja-formal","lao","lower-armenian","malayalam","mongolian","myanmar","oriya","persian","simp-chinese-formal","simp-chinese-informal","tamil","telugu","thai","tibetan","trad-chinese-formal","trad-chinese-informal","upper-armenian"),JavaArrays.AsList("st"),null,null,true);

		//margin-width
		auxilaryVerifiers[36]=new CSSPropertyVerifier(JavaArrays.AsList("auto"),JavaArrays.AsList("le","pe"),null,null,true);

		//padding-width
		auxilaryVerifiers[40]=new CSSPropertyVerifier(null,JavaArrays.AsList("le","pe"),null,null,true);
		
		// <background-clip> <background-origin>
		auxilaryVerifiers[61]=new CSSPropertyVerifier(JavaArrays.AsList("border-box", "padding-box", "content-box"),null,null,null,true);
		
		// <shadow>
		auxilaryVerifiers[71]=new CSSPropertyVerifier(JavaArrays.AsList("inset"), null, null, null, true);
		auxilaryVerifiers[72]=new CSSPropertyVerifier(null, JavaArrays.AsList("le"), null, null, true);
		auxilaryVerifiers[74]=new CSSPropertyVerifier(null, null, JavaArrays.AsList("72<1,4>"), null, true);
		auxilaryVerifiers[75]=new CSSPropertyVerifier(null, null, JavaArrays.AsList("71a74a11"), null, true);

		// <border-image-source>
		auxilaryVerifiers[76]=new CSSPropertyVerifier(JavaArrays.AsList("none"),JavaArrays.AsList("ur"),null,null,true);

		// <border-image-slice>
		auxilaryVerifiers[68]=new CSSPropertyVerifier(JavaArrays.AsList("auto"),JavaArrays.AsList("le","pe","in"),null,null,true);
		auxilaryVerifiers[77]=new CSSPropertyVerifier(null,null,JavaArrays.AsList("68<1,4>"),null,true);

		// <border-image-repeat>
		auxilaryVerifiers[70]=new CSSPropertyVerifier(JavaArrays.AsList("stretch","repeat","round"),null,null,null,true);
		auxilaryVerifiers[78]=new CSSPropertyVerifier(null,null,JavaArrays.AsList("70<1,2>"),null,true);

		// <text-shadow>
		auxilaryVerifiers[79]=new CSSPropertyVerifier(null, null, JavaArrays.AsList("11 72 72 72","11 72 72","72 72 72 11","72 72 11","72 72"), null, true);

		// <spacing-limit>
		auxilaryVerifiers[85]=new CSSPropertyVerifier(JavaArrays.AsList("normal"), JavaArrays.AsList("le","pe"), null, null, true);

		// <text-decoration-line>
		auxilaryVerifiers[100] = new CSSPropertyVerifier(JavaArrays.AsList("underline"), null, null, null, true);
		auxilaryVerifiers[101] = new CSSPropertyVerifier(JavaArrays.AsList("overline"), null, null, null, true);
		auxilaryVerifiers[102] = new CSSPropertyVerifier(JavaArrays.AsList("line-through"), null, null, null, true);
		auxilaryVerifiers[115] = new CSSPropertyVerifier(JavaArrays.AsList("none"),null,null,JavaArrays.AsList("100a101a102"));
		auxilaryVerifiers[116] = new CSSPropertyVerifier(JavaArrays.AsList("blink"), null, null, null, true);
		// <text-decoration-style>
		auxilaryVerifiers[104] = new CSSPropertyVerifier(JavaArrays.AsList("solid", "double", "dotted", "dashed", "wavy"), null, null, null, true);

		// <text-emphasis-style>
		auxilaryVerifiers[105]=new CSSPropertyVerifier(JavaArrays.AsList("filled","open"),null,null,null,true);
		auxilaryVerifiers[106]=new CSSPropertyVerifier(JavaArrays.AsList("dot","circle","double-circle","triangle","sesame"),null,null,null,true);
		auxilaryVerifiers[107]=new CSSPropertyVerifier(JavaArrays.AsList("none"),null,JavaArrays.AsList("st"),JavaArrays.AsList("105a106"));

		// <align-content> and <justify-content>
		// auto | <baseline-position> | <content-distribution> || [ <overflow-position>? && <content-position> ]
		// <content-position> = center | start | end | flex-start | flex-end | left | right
		auxilaryVerifiers[121] = new CSSPropertyVerifier(JavaArrays.AsList("auto", "baseline", "last-baseline", "space-between", "space-around", "space-evenly", "stretch"), null, null, null, true);
		// <overflow-position>
		auxilaryVerifiers[122] = new CSSPropertyVerifier(JavaArrays.AsList("true", "safe"), null, null, null, true);
		auxilaryVerifiers[123] = new CSSPropertyVerifier(JavaArrays.AsList("center", "start", "end", "flex-start", "flex-end", "left", "right"), null, null, null, true);
		auxilaryVerifiers[124] = new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("122 123", "123", "123 122"), true,true);

		// <align-items>
		// auto | stretch | <baseline-position> | [ <item-position> && <overflow-position>? ]
		auxilaryVerifiers[125] = new CSSPropertyVerifier(JavaArrays.AsList("auto", "stretch", "baseline", "last-baseline"), null, null, null, true);
		// <item-position> = center | start | end | self-start | self-end | flex-start | flex-end | left | right;
		auxilaryVerifiers[126] = new CSSPropertyVerifier(JavaArrays.AsList("center", "start", "end", "self-start", "self-end", "flex-start", "flex-end", "left", "right"), null, null, null, true);
		// [ <item-position> && <overflow-position>? ]
		auxilaryVerifiers[127] = new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("122 126", "126", "126 122"), true,true);

		// <justify-items>
		// auto | stretch | <baseline-position> | [ <item-position> && <overflow-position>? ] | [ legacy && [ left | right | center ] ]
		auxilaryVerifiers[128] = new CSSPropertyVerifier(JavaArrays.AsList("legacy"), null, null, null, true);
		auxilaryVerifiers[129] = new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("4 128", "128 4"), true,true);
		auxilaryVerifiers[130] = new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("122 126", "126", "126 122"), true,true);

		// used in nav-down, nav-left, nav-right and nav-up
		auxilaryVerifiers[143] = new CSSPropertyVerifier(null, JavaArrays.AsList("se"), null, null, true);
		auxilaryVerifiers[144] = new CSSPropertyVerifier(JavaArrays.AsList("current", "root"), JavaArrays.AsList("st"), null, null, true);
		
		// <transition-delay> & <transition-duration>
		auxilaryVerifiers[145]=new CSSPropertyVerifier(null, JavaArrays.AsList("ti"), null, null, true);
		// <transition-property>
		auxilaryVerifiers[146]=new CSSPropertyVerifier(null, JavaArrays.AsList("id"), null, null, true);
		// <transition-timing-function>
		// TODO: Add function values: steps(...) & cubic-bezier(...) similar to freenet.client.filter.FilterUtils.isCSSTransform(String)
		auxilaryVerifiers[147]=new CSSPropertyVerifier(JavaArrays.AsList("ease","ease-in","ease-out","ease-in-out","linear","step-start","step-end"), null, null, null, true);
		return true;
	}
	/* This function loads a verifier object in elementVerifiers.
	 * After the object has been loaded, property name is removed from allelementVerifier.
	 */
	private static void AddVerifier(string element)
	{
		if("accent-color".JEqualsIgnoreCase(element)){
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("co")));
			allelementVerifiers.JRemove(element);
		} else if ("align-content".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA, null,JavaArrays.AsList("121a124"), true,true));
			allelementVerifiers.JRemove(element);
		} else if("align-items".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element, new CSSPropertyVerifier(null, ElementInfo.VISUALMEDIA, null, JavaArrays.AsList("125", "127"), true, true));
			allelementVerifiers.JRemove(element);
		} else if("align-self".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element, new CSSPropertyVerifier(JavaArrays.AsList("auto", "stretch", "baseline", "last-baseline"), ElementInfo.VISUALMEDIA, null, JavaArrays.AsList("127"), true, true));
			allelementVerifiers.JRemove(element);
		} else if("all".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element, new CSSPropertyVerifier(null, ElementInfo.MEDIA, null, null, true, true));
			allelementVerifiers.JRemove(element);
		} else if("appearance".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element, new CSSPropertyVerifier(JavaArrays.AsList("auto", "none", "base", "searchfield", "textarea", "checkbox", "radio", "menulist", "listbox", "meter", "progress-bar", "button", "textfield", "menulist-button"), ElementInfo.VISUALMEDIA, null, null, true, true));
			allelementVerifiers.JRemove(element);
		} else if("azimuth".JEqualsIgnoreCase(element)) {
			auxilaryVerifiers[0]=new CSSPropertyVerifier(JavaArrays.AsList("left-side","far-left","left","center-left","center","center-right","right","far-right","right-side"),null,null,null,true);
			auxilaryVerifiers[1]=new CSSPropertyVerifier(JavaArrays.AsList("behind"),null,null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("leftwards","rightwards"),ElementInfo.AURALMEDIA,JavaArrays.AsList("an"),JavaArrays.AsList("0a1")));
			allelementVerifiers.JRemove(element);
		} else if("backface-visibility".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element, new CSSPropertyVerifier(JavaArrays.AsList("visible", "hidden"), ElementInfo.VISUALMEDIA, null, null, true, true));
			allelementVerifiers.JRemove(element);
		}
		else if("background-attachment".JEqualsIgnoreCase(element)){
			auxilaryVerifiers[60] = new CSSPropertyVerifier(JavaArrays.AsList("local","scroll","fixed"), null, null, null, true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("60<1,65535>"), true,true));
			allelementVerifiers.JRemove(element);
		}
		else if("background-blend-mode".JEqualsIgnoreCase(element)){
			auxilaryVerifiers[148] = new CSSPropertyVerifier(JavaArrays.AsList("normal","multiply","screen","overlay","darken","lighten","color-dodge","color-burn","hard-light","soft-light","difference","exclusion","hue","saturation","color","luminosity"), null, null, null, true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("148<1,2>"), true,true));
			allelementVerifiers.JRemove(element);
		}
		else if("background-clip".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("61<1,65535>"), true,true));
			allelementVerifiers.JRemove(element);
		}
		else if("background-color".JEqualsIgnoreCase(element)){
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("transparent"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("co")));
			allelementVerifiers.JRemove(element);
		}
		else if("background-image".JEqualsIgnoreCase(element)){
			auxilaryVerifiers[56] = new CSSPropertyVerifier(JavaArrays.AsList("none"),JavaArrays.AsList("ur"),null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("56<1,65535>"), true,true));
			allelementVerifiers.JRemove(element);
		}
		else if("background-origin".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("61<1,65535>"), true,true));
			allelementVerifiers.JRemove(element);

		}
		else if("background-repeat".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[57] = new CSSPropertyVerifier(JavaArrays.AsList("repeat","space","round","no-repeat"),null,null,null,true);
			auxilaryVerifiers[58] = new CSSPropertyVerifier(JavaArrays.AsList("repeat-x","repeat-y"), null, null, null, true);
			auxilaryVerifiers[59] = new CSSPropertyVerifier(null, null, JavaArrays.AsList("58","57<1,2>"), null, true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("59<1,65535>"), true,true));
			allelementVerifiers.JRemove(element);
		}
		else if("background-size".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[62] = new CSSPropertyVerifier(JavaArrays.AsList("cover", "contain"), null, null, null, true);
			auxilaryVerifiers[63] = new CSSPropertyVerifier(null, null, JavaArrays.AsList("36<1,2>", "62"), null, true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("63<1,65535>"), true,true));
			allelementVerifiers.JRemove(element);
		}
		else if("background".JEqualsIgnoreCase(element))
		{    // FIXME: CSS3 http://www.w3.org/TR/css3-background/#background
			//background-attachment
			auxilaryVerifiers[6]=new CSSPropertyVerifier(JavaArrays.AsList("scroll","fixed"),null,null,null,true);
			//background-color
			auxilaryVerifiers[7]=new CSSPropertyVerifier(JavaArrays.AsList("transparent"),JavaArrays.AsList("co"),null,null,true);
			//background-image
			auxilaryVerifiers[8]=new CSSPropertyVerifier(JavaArrays.AsList("none"),JavaArrays.AsList("ur"),null,null,true);
			//background-position
			auxilaryVerifiers[9]=new CSSPropertyVerifier(null,null,JavaArrays.AsList("2 3?","4a5"),null,true);
			//background-repeat
			auxilaryVerifiers[10]=new CSSPropertyVerifier(JavaArrays.AsList("repeat","repeat-x","repeat-y","no-repeat"),null,null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("6a7a8a9a10")));
			allelementVerifiers.JRemove(element);
		}
		else if("block-size".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("le","pe")));
			allelementVerifiers.JRemove(element);
		}
		else if("border-collapse".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("collapse","separate"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);

		}
		else if("border-color".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,JavaArrays.AsList("co"),JavaArrays.AsList("11<1,4>")));
			allelementVerifiers.JRemove(element);
		}
		else if("border-spacing".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[12]=new CSSPropertyVerifier(null,JavaArrays.AsList("le"),null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("12 12?")));
			allelementVerifiers.JRemove(element);
		}
		else if("border-style".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("13<1,4>")));
			allelementVerifiers.JRemove(element);
		}
		else if("border-top-style".JEqualsIgnoreCase(element) || "border-bottom-style".JEqualsIgnoreCase(element) || "border-left-style".JEqualsIgnoreCase(element) || "border-right-style".JEqualsIgnoreCase(element)
				|| "border-block-end-style".JEqualsIgnoreCase(element) || "border-block-start-style".JEqualsIgnoreCase(element) || "border-inline-end-style".JEqualsIgnoreCase(element) || "border-inline-start-style".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null, null, JavaArrays.AsList("13"), ElementInfo.VISUALMEDIA, true));
			allelementVerifiers.JRemove(element);
		}
		else if("border-left".JEqualsIgnoreCase(element) || "border-right".JEqualsIgnoreCase(element) || "border-top".JEqualsIgnoreCase(element) || "border-bottom".JEqualsIgnoreCase(element)
				|| "border-block-end".JEqualsIgnoreCase(element) || "border-block-start".JEqualsIgnoreCase(element) || "border-inline-end".JEqualsIgnoreCase(element) || "border-inline-start".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("13a14a11")));
			allelementVerifiers.JRemove(element);
		}
		else if("border-top-color".JEqualsIgnoreCase(element) || "border-bottom-color".JEqualsIgnoreCase(element) || "border-left-color".JEqualsIgnoreCase(element) || "border-right-color".JEqualsIgnoreCase(element)
				|| "border-inline-end-color".JEqualsIgnoreCase(element) || "border-inline-start-color".JEqualsIgnoreCase(element) || "border-block-start-color".JEqualsIgnoreCase(element) || "border-block-end-color".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,JavaArrays.AsList("co")));
			allelementVerifiers.JRemove(element);
		}
		else if("border-width".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("14<1,4>")));
			allelementVerifiers.JRemove(element);
		}
		else if("border-top-width".JEqualsIgnoreCase(element) || "border-bottom-width".JEqualsIgnoreCase(element) || "border-left-width".JEqualsIgnoreCase(element) || "border-right-width".JEqualsIgnoreCase(element)
				|| "border-block-end-width".JEqualsIgnoreCase(element) || "border-block-start-width".JEqualsIgnoreCase(element) || "border-inline-end-width".JEqualsIgnoreCase(element) || "border-inline-start-width".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("14")));
			allelementVerifiers.JRemove(element);
		}
		else if("border".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("13a14a11")));
			allelementVerifiers.JRemove(element);
		}
		else if("border-radius".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[65]=new CSSPropertyVerifier(JavaArrays.AsList("/"),null,null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("40<1,4>", "40<1,4> 65 40<1,4>")));
			allelementVerifiers.JRemove(element);
		}
		else if("border-bottom-left-radius".JEqualsIgnoreCase(element) || "border-bottom-right-radius".JEqualsIgnoreCase(element) || "border-top-left-radius".JEqualsIgnoreCase(element) || "border-top-right-radius".JEqualsIgnoreCase(element)
				|| "border-start-end-radius".JEqualsIgnoreCase(element) || "border-start-start-radius".JEqualsIgnoreCase(element) || "border-end-end-radius".JEqualsIgnoreCase(element) || "border-end-start-radius".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("40<1,2>")));
			allelementVerifiers.JRemove(element);
		}
		else if("border-image-source".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("76")));
			allelementVerifiers.JRemove(element);
		}
		else if("border-image-slice".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[66]=new CSSPropertyVerifier(null,JavaArrays.AsList("pe","in"),null,null,true);
			auxilaryVerifiers[67]=new CSSPropertyVerifier(JavaArrays.AsList("fill"),null,null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("66<1,4> 67?")));
			allelementVerifiers.JRemove(element);
		}
		else if("border-image-width".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("77")));
			allelementVerifiers.JRemove(element);
		}
		else if("border-image-outset".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[69]=new CSSPropertyVerifier(null,JavaArrays.AsList("le","in"),null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("69<1,4>")));
			allelementVerifiers.JRemove(element);
		}
		else if("border-image-repeat".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("78")));
			allelementVerifiers.JRemove(element);
		}
		else if("border-image".JEqualsIgnoreCase(element))
		{ // FIXME: css3: not sure how to do the rest
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("76a77a78")));
			allelementVerifiers.JRemove(element);
		}
		else if("bottom".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("le","pe")));
			allelementVerifiers.JRemove(element);

		}
		else if("box-decoration-break".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("slice","clone"),ElementInfo.VISUALMEDIA,null));
			allelementVerifiers.JRemove(element);

		}
		else if("box-shadow".JEqualsIgnoreCase(element))
		{ // way more permissive than it should be
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none"), ElementInfo.VISUALMEDIA, null, JavaArrays.AsList("75<1,65535>"), true, true));
			allelementVerifiers.JRemove(element);

		} else if ("box-sizing".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element, new CSSPropertyVerifier(JavaArrays.AsList("content-box", "border-box"), ElementInfo.VISUALMEDIA, null));
			allelementVerifiers.JRemove(element);
		} else if ("box-suppress".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element, new CSSPropertyVerifier(JavaArrays.AsList("show", "discard", "hide"), ElementInfo.VISUALMEDIA, null));
			allelementVerifiers.JRemove(element);
		}
		else if("caption-side".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("top","bottom"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);

		} else if ("caret-color".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element, new CSSPropertyVerifier(JavaArrays.AsList("auto", "transparent", "currentcolor"), ElementInfo.VISUALMEDIA, JavaArrays.AsList("co")));
			allelementVerifiers.JRemove(element);
		}
		else if("clear".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none","left","right","both","inline-start","inline-end"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("clip".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("sh")));
			allelementVerifiers.JRemove(element);
		}
		else if("break-after".JEqualsIgnoreCase(element) || "page-break-after".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto", "always", "avoid", "all", "left", "right", "recto", "verso", "page", "column", "avoid-page", "avoid-column"),ElementInfo.VISUALPAGEDMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("break-before".JEqualsIgnoreCase(element) || "page-break-before".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto", "always", "avoid", "all", "left", "right", "recto", "verso", "page", "column", "avoid-page", "avoid-column"),ElementInfo.VISUALPAGEDMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("break-inside".JEqualsIgnoreCase(element) || "page-break-inside".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto","avoid","avoid-page", "avoid-column"),ElementInfo.VISUALPAGEDMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("color-scheme".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[81]=new CSSPropertyVerifier(JavaArrays.AsList("light","dark","only"),null,null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("normal"),ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("81<1,3>")));
			allelementVerifiers.JRemove(element);
		}
				else if("column-count".JEqualsIgnoreCase(element))
				{
						elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("in")));
			allelementVerifiers.JRemove(element);
				}
				else if("column-fill".JEqualsIgnoreCase(element))
				{
						elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto", "balance"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
				}
				else if("column-gap".JEqualsIgnoreCase(element))
				{
						elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("normal"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("le")));
			allelementVerifiers.JRemove(element);
				}
				else if("column-rule-color".JEqualsIgnoreCase(element))
				{

			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,JavaArrays.AsList("co")));
			allelementVerifiers.JRemove(element);
				}
				else if("column-rule-style".JEqualsIgnoreCase(element))
				{
						elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("13<1,4>")));
			allelementVerifiers.JRemove(element);
				}
				else if("column-rule-width".JEqualsIgnoreCase(element))
				{
						elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("14<1,4>")));
			allelementVerifiers.JRemove(element);
				}
		else if("column-rule".JEqualsIgnoreCase(element))
				{
			// column-rule-width
			auxilaryVerifiers[54] = new CSSPropertyVerifier(null,null,null,JavaArrays.AsList("14<1,4>"));
			// border-style
			auxilaryVerifiers[55] = new CSSPropertyVerifier(null,null,null,JavaArrays.AsList("13<1,4>"));
			// color || transparent 13
						elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("54a55a11")));
			allelementVerifiers.JRemove(element);
				}
				else if("column-span".JEqualsIgnoreCase(element))
				{
						elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("1", "all"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
				}
				else if("column-width".JEqualsIgnoreCase(element))
				{
						elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("le")));
			allelementVerifiers.JRemove(element);
				}
		else if("columns".JEqualsIgnoreCase(element))
		{
			// column-width
			auxilaryVerifiers[52]=new CSSPropertyVerifier(JavaArrays.AsList("auto"),JavaArrays.AsList("le"),null,null,true);
			// column-count
			auxilaryVerifiers[53]=new CSSPropertyVerifier(JavaArrays.AsList("auto"),JavaArrays.AsList("in"),null,null,true);

			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("52a53")));
			allelementVerifiers.JRemove(element);
		}
				else if ("color".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,JavaArrays.AsList("co")));
			allelementVerifiers.JRemove(element);

		}
		else if ("color-interpolation".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto","sRGB","linearRGB"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);

		}
		else if ("color-rendering".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto","optimizeSpeed","optimizeQuality"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);

		}
		else if("content".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[16]=new ContentPropertyVerifier(JavaArrays.AsList("open-quote","close-quote","no-open-quote", "no-close-quote"));
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("normal","none"),ElementInfo.MEDIA,null,JavaArrays.AsList("16<1,"+ ElementInfo.UPPERLIMIT+">")));
			allelementVerifiers.JRemove(element);
		}
		else if("counter-increment".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[17]=new CSSPropertyVerifier(null,JavaArrays.AsList("id"),null,null,true);
			auxilaryVerifiers[18]=new CSSPropertyVerifier(null,JavaArrays.AsList("in"),null,null,true);
			auxilaryVerifiers[19]=new CSSPropertyVerifier(null,null,JavaArrays.AsList("17 18?"),null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none"),ElementInfo.MEDIA,null,JavaArrays.AsList("19<1,"+ElementInfo.UPPERLIMIT+">[1,2]")));
			allelementVerifiers.JRemove(element);
		}
		else if("counter-reset".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[20]=new CSSPropertyVerifier(null,JavaArrays.AsList("id"),null,null,true);
			auxilaryVerifiers[21]=new CSSPropertyVerifier(null,JavaArrays.AsList("in"),null,null,true);
			auxilaryVerifiers[22]=new CSSPropertyVerifier(null,null,JavaArrays.AsList("20 21?"),null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none"),ElementInfo.MEDIA,null,JavaArrays.AsList("22<1,"+ElementInfo.UPPERLIMIT+">[1,2]")));
			allelementVerifiers.JRemove(element);
		}
		else if("cue-after".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none"),ElementInfo.AURALMEDIA,JavaArrays.AsList("ur")));
			allelementVerifiers.JRemove(element);

		}
		else if("cue-before".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none"),ElementInfo.AURALMEDIA,JavaArrays.AsList("ur")));
			allelementVerifiers.JRemove(element);
		}
		else if("cue".JEqualsIgnoreCase(element))
		{
			//cue-before
			auxilaryVerifiers[23]=new CSSPropertyVerifier(JavaArrays.AsList("none"),JavaArrays.AsList("ur"),null,null,true);
			//cue-after
			auxilaryVerifiers[24]=new CSSPropertyVerifier(JavaArrays.AsList("none"),JavaArrays.AsList("ur"),null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.MEDIA,null,JavaArrays.AsList("23a24")));
			allelementVerifiers.JRemove(element);

		}
		else if("cursor".JEqualsIgnoreCase(element))
		{
			// <cursor> = [ [<url> [<x> <y>]?,]*
			// [ auto | default | none |
			//	 context-menu | help | pointer | progress | wait |
			//	 cell | crosshair | text | vertical-text |
			//	 alias | copy | move | no-drop | not-allowed | grab | grabbing |
			//	 e-resize | n-resize | ne-resize | nw-resize | s-resize | se-resize | sw-resize | w-resize | ew-resize | ns-resize | nesw-resize | nwse-resize | col-resize | row-resize | all-scroll | zoom-in | zoom-out
			//	] ]
			auxilaryVerifiers[25]=new CSSPropertyVerifier(null,JavaArrays.AsList("ur"),null,null,true);
			auxilaryVerifiers[141] = new CSSPropertyVerifier(null, JavaArrays.AsList("in", "re"), null, null, true);
			auxilaryVerifiers[142] = new CSSPropertyVerifier(null, null, null, JavaArrays.AsList("25 141 141", "25"), true, true);
			auxilaryVerifiers[26] = new CSSPropertyVerifier(
			JavaArrays.AsList("auto", "default", "none",
					"context-menu", "help", "pointer", "progress", "wait",
					"cell", "crosshair", "text", "vertical-text",
					"alias", "copy", "move", "no-drop", "not-allowed", "grab", "grabbing",
					"e-resize", "n-resize", "ne-resize", "nw-resize", "s-resize", "se-resize", "sw-resize", "w-resize", "ew-resize", "ns-resize", "nesw-resize", "nwse-resize", "col-resize", "row-resize", "all-scroll", "zoom-in", "zoom-out"),null,null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALINTERACTIVEMEDIA,null,JavaArrays.AsList("142<0,"+ElementInfo.UPPERLIMIT+">[1,3] 26"),false,true));
			allelementVerifiers.JRemove(element);
		}
		else if("direction".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("ltr","rtl"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("display".JEqualsIgnoreCase(element))
		{
			// [ <display-outside> || <display-inside> ] | <display-listitem> | <display-internal> | <display-box> | <display-legacy>
			// <display-outside>
			auxilaryVerifiers[131] = new CSSPropertyVerifier(JavaArrays.AsList("block", "inline", "run-in"), null, null, null, true);
			// <display-inside>
			auxilaryVerifiers[132] = new CSSPropertyVerifier(JavaArrays.AsList("flow", "flow-root", "table", "flex", "grid", "ruby"), null, null, null, true);
			// list-item
			auxilaryVerifiers[133] = new CSSPropertyVerifier(JavaArrays.AsList("list-item"), null, null, null, true);
			// flow | flow-root
			auxilaryVerifiers[134] = new CSSPropertyVerifier(JavaArrays.AsList("flow", "flow-root"), null, null, null, true);
			// <display-listitem> = list-item && <display-outside>? && [ flow | flow-root ]?
			auxilaryVerifiers[135] = new CSSPropertyVerifier(null, null, JavaArrays.AsList("131?"), null, true);
			auxilaryVerifiers[136] = new CSSPropertyVerifier(null, null, JavaArrays.AsList("134?"), null, true);
			// <display-internal>
			auxilaryVerifiers[137] = new CSSPropertyVerifier(JavaArrays.AsList("table-row-group", "table-header-group", "table-footer-group", "table-row", "table-cell", "table-column-group", "table-column", "table-caption", "ruby-base", "ruby-text", "ruby-base-container", "ruby-text-container"), null, null, null, true);
			// <display-box>
			auxilaryVerifiers[138] = new CSSPropertyVerifier(JavaArrays.AsList("contents", "none"), null, null, null, true);
			// <display-legacy>
			auxilaryVerifiers[139] = new CSSPropertyVerifier(JavaArrays.AsList("inline-block", "inline-list-item", "inline-table", "inline-flex", "inline-grid"), null, null, null, true);

			auxilaryVerifiers[140] = new CSSPropertyVerifier(null, null, JavaArrays.AsList("133b135b136"), null, true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null, null, JavaArrays.AsList("131a132", "140<0,1>[1,3]", "137", "138", "139"), null, true));
			allelementVerifiers.JRemove(element);
		}
		else if("dominant-baseline".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto", "text-bottom", "alphabetic", "ideographic", "middle", "central", "mathematical", "hanging", "text-top"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("elevation".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("below","level","above","higher","lower"),ElementInfo.AURALMEDIA,JavaArrays.AsList("an")));
			allelementVerifiers.JRemove(element);
		}
		else if("empty-cells".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("show","hide"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("float".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("left","right","none","inline-start","inline-end"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		} else if ("flex".JEqualsIgnoreCase(element)) {
			// flex: none | <flex-grow> <flex-shrink>? || <flex-basis>
			// flex-grow and flex-shrink are both integers so we can use one auxilaryVerifier
			auxilaryVerifiers[119] = new CSSPropertyVerifier(null, null, JavaArrays.AsList("in"));
			auxilaryVerifiers[120] = new CSSPropertyVerifier(JavaArrays.AsList("content", "auto"), null, null, null, true);
			elementVerifiers.JPut(element, new CSSPropertyVerifier(null, ElementInfo.VISUALMEDIA, null, JavaArrays.AsList("119a120")));
			allelementVerifiers.JRemove(element);
		} else if ("flex-basis".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element, new CSSPropertyVerifier(JavaArrays.AsList("content", "auto"), ElementInfo.VISUALMEDIA, JavaArrays.AsList("le", "pe")));
			allelementVerifiers.JRemove(element);
		} else if ("flex-direction".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element, new CSSPropertyVerifier(JavaArrays.AsList("row", "row-reverse", "column", "column-reverse"), ElementInfo.VISUALMEDIA, null));
			allelementVerifiers.JRemove(element);
		} else if ("flex-flow".JEqualsIgnoreCase(element)) {
			// flex-flow: <flex-direction> || <flex-wrap>
			// flex-direction:
			auxilaryVerifiers[117] = new CSSPropertyVerifier(JavaArrays.AsList("row", "row-reverse", "column", "column-reverse"), null, null, null, true);
			// flex-wrap:
			auxilaryVerifiers[118] = new CSSPropertyVerifier(JavaArrays.AsList("nowrap", "wrap", "wrap-reverse"), null, null, null, true);
			elementVerifiers.JPut(element, new CSSPropertyVerifier(null, ElementInfo.VISUALMEDIA, null, JavaArrays.AsList("117a118")));
			allelementVerifiers.JRemove(element);
		} else if ("flex-grow".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element, new CSSPropertyVerifier(null, ElementInfo.VISUALMEDIA, JavaArrays.AsList("in")));
			allelementVerifiers.JRemove(element);
		} else if ("flex-shrink".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element, new CSSPropertyVerifier(null, ElementInfo.VISUALMEDIA, JavaArrays.AsList("in")));
			allelementVerifiers.JRemove(element);
		} else if ("flex-wrap".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element, new CSSPropertyVerifier(JavaArrays.AsList("nowrap", "wrap", "wrap-reverse"), ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("font-family".JEqualsIgnoreCase(element))
		{

			elementVerifiers.JPut(element,new FontPropertyVerifier(false));
			allelementVerifiers.JRemove(element);
		}
		else if("font-kerning".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto","none","normal"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("font-optical-sizing".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto","none"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("font-size".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("xx-small","x-small","small","medium","large","x-large","xx-large","xxx-large","larger","smaller"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("le","pe")));
			allelementVerifiers.JRemove(element);
		}
		else if("font-style".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("normal","italic","oblique"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("font-variant".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("normal","small-caps"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("font-weight".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("normal","bold","bolder","lighter","100","200","300","400","500","600","700","800","900"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("font".JEqualsIgnoreCase(element))
		{

			//font-style
			auxilaryVerifiers[27]=new CSSPropertyVerifier(JavaArrays.AsList("normal","italic","oblique"),null,null,null,true);
			//font-variant
			auxilaryVerifiers[28]=new CSSPropertyVerifier(JavaArrays.AsList("normal","small-caps"),null,null,null,true);
			//font-weight
			auxilaryVerifiers[29]=new CSSPropertyVerifier(JavaArrays.AsList("normal","bold","bolder","lighter","100","200","300","400","500","600","700","800","900"),null,null,null,true);
			//30-32
			auxilaryVerifiers[30]=new CSSPropertyVerifier(null,null,JavaArrays.AsList("27a28a29"),null,true);
			//font-size
			auxilaryVerifiers[31]=new FontPartPropertyVerifier();
			//font-family
			auxilaryVerifiers[59]=new FontPropertyVerifier(true);


			/*
			 * old font family
			auxilaryVerifiers[53]=new CSSPropertyVerifier(ElementInfo.FONTS,null,null,true);
			auxilaryVerifiers[54]=new CSSPropertyVerifier(null,null,Arrays.asList("53 53<0,"+ElementInfo.UPPERLIMIT+">"),true);
			 */
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("caption","icon","menu","message-box","small-caption","status-bar"),ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("30<0,1>[1,3] 31<0,1>[1,3] 59"),false,true));
			allelementVerifiers.JRemove(element);
		}
		else if("gap".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("85<1,2>")));
			allelementVerifiers.JRemove(element);
		}
		else if("hanging-punctuation".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[97]=new CSSPropertyVerifier(JavaArrays.AsList("allow-end","force-end"),null,null,null,true);
			auxilaryVerifiers[98]=new CSSPropertyVerifier(JavaArrays.AsList("first"),null,null,null,true);
			auxilaryVerifiers[99]=new CSSPropertyVerifier(JavaArrays.AsList("last"),null,null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none"),ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("97a98a99")));
			allelementVerifiers.JRemove(element);
		}
		else if("height".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("le","pe")));
			allelementVerifiers.JRemove(element);
		}
		else if("hyphenate-character".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("st")));
			allelementVerifiers.JRemove(element);
		}
		else if("hyphens".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none","auto","manual"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("image-orientation".JEqualsIgnoreCase(element))
		{
			// image-orientation is currently useless in Freenet because EXIF is stripped. However, "from-image" is the browser default so can't be removed by the filter. Therefore it is kept.
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none","from-image"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("image-rendering".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto","smooth","crisp-edges","pixelated"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("inline-size".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("le","pe")));
			allelementVerifiers.JRemove(element);
		}
		else if("isolation".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto","isolate"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if ("justify-content".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("121a124"), true,true));
			allelementVerifiers.JRemove(element);
		} else if ("justify-items".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("125", "130", "129"), true,true));
			allelementVerifiers.JRemove(element);
		} else if ("justify-self".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto", "stretch", "baseline", "last-baseline"), ElementInfo.VISUALMEDIA, null, JavaArrays.AsList("127"), true, true));
			allelementVerifiers.JRemove(element);
		}
		else if("left".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("le","pe")));
			allelementVerifiers.JRemove(element);
		}
		else if("letter-spacing".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,null,ElementInfo.VISUALMEDIA,JavaArrays.AsList("85<1,3>")));
			allelementVerifiers.JRemove(element);
		}
		else if("line-height".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("normal"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("le","pe","re","in")));
			allelementVerifiers.JRemove(element);
		}
		else if("line-break".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto","anywhere","normal","strict","loose"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("list-style-image".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("ur")));
			allelementVerifiers.JRemove(element);
		}
		else if("list-style-position".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("inside","outside"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("list-style-type".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("35")));
			allelementVerifiers.JRemove(element);
		}
		else if("list-style".JEqualsIgnoreCase(element))
		{
			//list-style-image
			auxilaryVerifiers[33]=new CSSPropertyVerifier(JavaArrays.AsList("none"),JavaArrays.AsList("ur"),null,null,true);
			//list-style-position
			auxilaryVerifiers[34]=new CSSPropertyVerifier(JavaArrays.AsList("inside","outside"),null,null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("33a34a35")));
			allelementVerifiers.JRemove(element);
		}
		else if("margin-right".JEqualsIgnoreCase(element) || "margin-left".JEqualsIgnoreCase(element) || "margin-top".JEqualsIgnoreCase(element) || "margin-bottom".JEqualsIgnoreCase(element)
				|| "margin-block-end".JEqualsIgnoreCase(element) || "margin-block-start".JEqualsIgnoreCase(element) || "margin-inline-end".JEqualsIgnoreCase(element) || "margin-inline-start".JEqualsIgnoreCase(element)
				|| "scroll-padding-right".JEqualsIgnoreCase(element) || "scroll-padding-left".JEqualsIgnoreCase(element) || "scroll-padding-top".JEqualsIgnoreCase(element) || "scroll-padding-bottom".JEqualsIgnoreCase(element)
				|| "scroll-padding-block-end".JEqualsIgnoreCase(element) || "scroll-padding-block-start".JEqualsIgnoreCase(element) || "scroll-padding-inline-end".JEqualsIgnoreCase(element) || "scroll-padding-inline-start".JEqualsIgnoreCase(element))
		{
			//margin-width=Length|Percentage|Auto
			// scroll-padding-* can have value auto, so it is the same as margin-*; scroll-margin-* can't have value auto, so it is the same as padding-*
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("36")));
			allelementVerifiers.JRemove(element);
		}
		else if("margin-block".JEqualsIgnoreCase(element) || "margin-inline".JEqualsIgnoreCase(element)
				|| "scroll-padding-block".JEqualsIgnoreCase(element) || "scroll-padding-inline".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("36<1,2>")));
			allelementVerifiers.JRemove(element);
		}
		else if("margin".JEqualsIgnoreCase(element) || "scroll-padding".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("36<1,4>")));
			allelementVerifiers.JRemove(element);
		}
		else if("math-style".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("normal","compact"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("max-width".JEqualsIgnoreCase(element) || "max-height".JEqualsIgnoreCase(element) || "max-block-size".JEqualsIgnoreCase(element) || "max-inline-size".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("le","pe")));
			allelementVerifiers.JRemove(element);
		}
		else if("min-width".JEqualsIgnoreCase(element) || "min-height".JEqualsIgnoreCase(element) || "min-block-size".JEqualsIgnoreCase(element) || "min-inline-size".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("le","pe")));
			allelementVerifiers.JRemove(element);
		}
		else if("mix-blend-mode".JEqualsIgnoreCase(element)){
			auxilaryVerifiers[148] = new CSSPropertyVerifier(JavaArrays.AsList("normal","multiply","screen","overlay","darken","lighten","color-dodge","color-burn","hard-light","soft-light","difference","exclusion","hue","saturation","color","luminosity"), null, null, null, true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("148<1,2>"), true,true));
			allelementVerifiers.JRemove(element);
		}
		else if ("nav-down".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element, new CSSPropertyVerifier(JavaArrays.AsList("auto"), ElementInfo.VISUALINTERACTIVEMEDIA, null, JavaArrays.AsList("143 144?")));
			allelementVerifiers.JRemove(element);
		} else if ("nav-left".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element, new CSSPropertyVerifier(JavaArrays.AsList("auto"), ElementInfo.VISUALINTERACTIVEMEDIA, null, JavaArrays.AsList("143 144?")));
			allelementVerifiers.JRemove(element);
		} else if ("nav-right".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element, new CSSPropertyVerifier(JavaArrays.AsList("auto"), ElementInfo.VISUALINTERACTIVEMEDIA, null, JavaArrays.AsList("143 144?")));
			allelementVerifiers.JRemove(element);
		} else if ("nav-up".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element, new CSSPropertyVerifier(JavaArrays.AsList("auto"), ElementInfo.VISUALINTERACTIVEMEDIA, null, JavaArrays.AsList("143 144?")));
			allelementVerifiers.JRemove(element);
		} else if ("object-fit".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element, new CSSPropertyVerifier(JavaArrays.AsList("contain","cover","fill","none","scale-down"), ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("background-position".JEqualsIgnoreCase(element) || "object-position".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element, new CSSPropertyVerifier(null, ElementInfo.VISUALPAGEDMEDIA,null,JavaArrays.AsList("4a5a40","40 40","4 5","5 4","4 40 5 40","5 40 4 40")));
			allelementVerifiers.JRemove(element);
		} else if("background-position-x".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element, new CSSPropertyVerifier(null, ElementInfo.VISUALPAGEDMEDIA,null,JavaArrays.AsList("2")));
			allelementVerifiers.JRemove(element);
		} else if("background-position-y".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element, new CSSPropertyVerifier(null, ElementInfo.VISUALPAGEDMEDIA,null,JavaArrays.AsList("3")));
			allelementVerifiers.JRemove(element);
		}
		else if("opacity".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALPAGEDMEDIA,JavaArrays.AsList("re")));
			allelementVerifiers.JRemove(element);
		} else if ("order".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALPAGEDMEDIA,JavaArrays.AsList("in")));
			allelementVerifiers.JRemove(element);
		}
		else if("orphans".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALPAGEDMEDIA,JavaArrays.AsList("in")));
			allelementVerifiers.JRemove(element);
		}
		else if("outline-color".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null, ElementInfo.VISUALINTERACTIVEMEDIA,JavaArrays.AsList("co")));
			allelementVerifiers.JRemove(element);
		} else if ("outline-offset".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element, new CSSPropertyVerifier(null, ElementInfo.VISUALMEDIA, JavaArrays.AsList("le")));
			allelementVerifiers.JRemove(element);
		}
		else if("outline-style".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none","hidden","dotted","dashed","solid","double","groove","ridge","inset","outset"),ElementInfo.VISUALINTERACTIVEMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("outline-width".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("thin","medium","thick"),ElementInfo.VISUALINTERACTIVEMEDIA,JavaArrays.AsList("le")));
			allelementVerifiers.JRemove(element);
		}
		else if("outline".JEqualsIgnoreCase(element))
		{
			//outline-color
			auxilaryVerifiers[37]=new CSSPropertyVerifier(JavaArrays.AsList("invert"),JavaArrays.AsList("co"),null,null,true);
			//outline-style
			auxilaryVerifiers[38]=new CSSPropertyVerifier(JavaArrays.AsList("none","hidden","dotted","dashed","solid","double","groove","ridge","inset","outset"),null,null,null,true);
			//outline-width
			auxilaryVerifiers[39]=new CSSPropertyVerifier(JavaArrays.AsList("thin","medium","thick"),JavaArrays.AsList("le"),null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALINTERACTIVEMEDIA,JavaArrays.AsList("le"),JavaArrays.AsList("37a38a39")));
			allelementVerifiers.JRemove(element);
		}
		else if("overflow".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[32]=new CSSPropertyVerifier(JavaArrays.AsList("visible","hidden","scroll","auto","clip"),null,null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("32<1,2>")));
		}
		else if("overflow-x".JEqualsIgnoreCase(element) || "overflow-y".JEqualsIgnoreCase(element) || "overflow-block".JEqualsIgnoreCase(element) || "overflow-inline".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("visible","hidden","scroll","auto","clip"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("overscroll-behavior".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[64]=new CSSPropertyVerifier(JavaArrays.AsList("auto","contain","none"),null,null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("64<1,2>")));
		}
		else if("overscroll-behavior-x".JEqualsIgnoreCase(element) || "overscroll-behavior-y".JEqualsIgnoreCase(element) || "overscroll-behavior-block".JEqualsIgnoreCase(element) || "overscroll-behavior-inline".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto","contain","none"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("padding-top".JEqualsIgnoreCase(element) || "padding-right".JEqualsIgnoreCase(element) || "padding-bottom".JEqualsIgnoreCase(element) || "padding-left".JEqualsIgnoreCase(element)
				|| "padding-block-end".JEqualsIgnoreCase(element) || "padding-block-start".JEqualsIgnoreCase(element) || "padding-inline-end".JEqualsIgnoreCase(element) || "padding-inline-start".JEqualsIgnoreCase(element)
				|| "scroll-margin-top".JEqualsIgnoreCase(element) || "scroll-margin-right".JEqualsIgnoreCase(element) || "scroll-margin-bottom".JEqualsIgnoreCase(element) || "scroll-margin-left".JEqualsIgnoreCase(element)
				|| "scroll-margin-block-end".JEqualsIgnoreCase(element) || "scroll-margin-block-start".JEqualsIgnoreCase(element) || "scroll-margin-inline-end".JEqualsIgnoreCase(element) || "scroll-margin-inline-start".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("40")));
			allelementVerifiers.JRemove(element);
		}
		else if("padding-block".JEqualsIgnoreCase(element) || "padding-inline".JEqualsIgnoreCase(element)
				|| "scroll-margin-block".JEqualsIgnoreCase(element) || "scroll-margin-inline".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("40<1,2>")));
			allelementVerifiers.JRemove(element);
		}
		else if("padding".JEqualsIgnoreCase(element) || "scroll-margin".JEqualsIgnoreCase(element))
		{
			// scroll-padding-* can have value auto, so it is the same as margin-*; scroll-margin-* can't have value auto, so it is the same as padding-*
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("40<1,4>")));
			allelementVerifiers.JRemove(element);
		}
		else if("pause-after".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.AURALMEDIA,JavaArrays.AsList("ti","pe")));
			allelementVerifiers.JRemove(element);
		}
		else if("pause-before".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.AURALMEDIA,JavaArrays.AsList("ti","pe")));
			allelementVerifiers.JRemove(element);
		}
		else if("pause".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[41]=new CSSPropertyVerifier(null,JavaArrays.AsList("ti","pe"),null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,null,null,JavaArrays.AsList("41<1,2>")));
			allelementVerifiers.JRemove(element);
		}
		else if("perspective".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none"),null,JavaArrays.AsList("le")));
			allelementVerifiers.JRemove(element);
		}
		else if("pitch-range".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.AURALMEDIA,JavaArrays.AsList("in","re")));
			allelementVerifiers.JRemove(element);
		}
		else if("pitch".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("x-low","low","medium","high","x-high"),ElementInfo.AURALMEDIA,JavaArrays.AsList("fr")));
			allelementVerifiers.JRemove(element);

		}
		else if("play-during".JEqualsIgnoreCase(element))
		{

			auxilaryVerifiers[42]=new CSSPropertyVerifier(null,JavaArrays.AsList("ur"),null,null,true);
			auxilaryVerifiers[43]=new CSSPropertyVerifier(JavaArrays.AsList("mix"),null,null,null,true);
			auxilaryVerifiers[44]=new CSSPropertyVerifier(JavaArrays.AsList("repeat"),null,null,null,true);
			auxilaryVerifiers[45]=new CSSPropertyVerifier(null,null,JavaArrays.AsList("43a44"),null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto","none"),ElementInfo.AURALMEDIA,null,JavaArrays.AsList("42 45<0,1>[1,2]")));
			allelementVerifiers.JRemove(element);


		}
		else if("punctuation-trim".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[86]=new CSSPropertyVerifier(JavaArrays.AsList("start"),null,null,null,true);
			auxilaryVerifiers[87]=new CSSPropertyVerifier(JavaArrays.AsList("end","allow-end"),null,null,null,true);
			auxilaryVerifiers[88]=new CSSPropertyVerifier(JavaArrays.AsList("adjacent"),null,null,null,true);
			auxilaryVerifiers[89]=new CSSPropertyVerifier(null,null,JavaArrays.AsList("86a87a88"),null,true);

			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none"),ElementInfo.AURALMEDIA,null,JavaArrays.AsList("89")));
			allelementVerifiers.JRemove(element);
		}
		else if("position".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("static","relative","absolute","fixed","sticky"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("pointer-events".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto","none"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("quotes".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[46]=new CSSPropertyVerifier(null,JavaArrays.AsList("st"),null,null,true);
			auxilaryVerifiers[47]=new CSSPropertyVerifier(null,null,JavaArrays.AsList("46 46"),null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none"),null,ElementInfo.VISUALMEDIA,JavaArrays.AsList("47<1,"+ ElementInfo.UPPERLIMIT+">[2,2]")));
			allelementVerifiers.JRemove(element);
		} else if ("resize".JEqualsIgnoreCase(element)) {
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none", "both", "horizontal", "vertical"),ElementInfo.VISUALMEDIA,null));
			allelementVerifiers.JRemove(element);
		}
		else if("richness".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.AURALMEDIA,JavaArrays.AsList("re","in")));
			allelementVerifiers.JRemove(element);
		}
		else if("right".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("le","pe")));
			allelementVerifiers.JRemove(element);
		}
		else if("rotate".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[141] = new CSSPropertyVerifier(null, JavaArrays.AsList("in", "re"), null, null, true);
			auxilaryVerifiers[73]=new CSSPropertyVerifier(null,JavaArrays.AsList("an"),null,null,true);
			auxilaryVerifiers[15]=new CSSPropertyVerifier(JavaArrays.AsList("x","y","z"),null,null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none"),ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("73","15 73","141 141 141 73")));
			allelementVerifiers.JRemove(element);
		}
		else if("ruby-align".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("start","center","space-between","space-around"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("ruby-position".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("over","under"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("row-gap".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("normal"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("le","pe")));
			allelementVerifiers.JRemove(element);
		}
		else if("scroll-behavior".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto","smooth"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("scroll-snap-align".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[82]=new CSSPropertyVerifier(JavaArrays.AsList("none","start","end","center"),null,null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("82<1,2>")));
			allelementVerifiers.JRemove(element);
		}
		else if("scroll-snap-stop".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("normal","always"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("scroll-snap-type".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[103]=new CSSPropertyVerifier(JavaArrays.AsList("x","y","block","inline","both"),null,null,null,true);
			auxilaryVerifiers[80]=new CSSPropertyVerifier(JavaArrays.AsList("mandatory","proximity"),null,null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none"),ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("103","103 80")));
			allelementVerifiers.JRemove(element);
		}
		else if("speak-header".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("once","always"),ElementInfo.AURALMEDIA));
			allelementVerifiers.JRemove(element);

		}
		else if("speak-numeral".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("digits","continuous"),ElementInfo.AURALMEDIA));
			allelementVerifiers.JRemove(element);

		}
		else if("speak-punctuation".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("code", "none"),ElementInfo.AURALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("speak".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("normal","none","spell-out"),ElementInfo.AURALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("speech-rate".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("x-slow","slow","medium","fast","x-fast","faster","slower"),ElementInfo.AURALMEDIA,JavaArrays.AsList("re","in")));
			allelementVerifiers.JRemove(element);
		}
		else if("stress".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.AURALMEDIA,JavaArrays.AsList("re","in")));
			allelementVerifiers.JRemove(element);
		}
		else if("table-layout".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier( JavaArrays.AsList("auto","fixed"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("tab-size".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,JavaArrays.AsList("le","in")));
			allelementVerifiers.JRemove(element);
		}
		else if("text-align".JEqualsIgnoreCase(element))
		{  // FIXME: We don't support "one character" as the spec says http://www.w3.org/TR/css3-text/#text-align0
			elementVerifiers.JPut(element,new CSSPropertyVerifier( JavaArrays.AsList("start","end","left","right","center","justify","match-parent"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("text-align-last".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("start","end","left","right","center","justify"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("text-autospace".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[90]=new CSSPropertyVerifier(JavaArrays.AsList("ideograph-numeric"),null,null,null,true);
			auxilaryVerifiers[91]=new CSSPropertyVerifier(JavaArrays.AsList("ideograph-alpha"),null,null,null,true);
			auxilaryVerifiers[92]=new CSSPropertyVerifier(JavaArrays.AsList("ideograph-space"),null,null,null,true);
			auxilaryVerifiers[93]=new CSSPropertyVerifier(JavaArrays.AsList("ideograph-parenthesis"),null,null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none"),ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("90a91a92a93")));
			allelementVerifiers.JRemove(element);

		}
		else if("text-combine-upright".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none","all"),ElementInfo.VISUALMEDIA,null,null));
			allelementVerifiers.JRemove(element);
		}
		else if("text-decoration".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("115a11a104a116")));
			allelementVerifiers.JRemove(element);

		}
		else if("text-decoration-color".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("11")));
			allelementVerifiers.JRemove(element);

		}
		else if("text-decoration-line".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none"),ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("100a101a102")));
			allelementVerifiers.JRemove(element);

		}
		else if("text-decoration-skip".JEqualsIgnoreCase(element))
		{
			// FIXME: the specified values here are invalid
			auxilaryVerifiers[48]=new CSSPropertyVerifier(JavaArrays.AsList("images"),null,null,null,true);
			auxilaryVerifiers[49]=new CSSPropertyVerifier(JavaArrays.AsList("spaces"),null,null,null,true);
			auxilaryVerifiers[50]=new CSSPropertyVerifier(JavaArrays.AsList("ink"),null,null,null,true);
			auxilaryVerifiers[51]=new CSSPropertyVerifier(JavaArrays.AsList("all"),null,null,null,true);

			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none"),ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("48a49a50a51")));
			allelementVerifiers.JRemove(element);
		}
		else if("text-decoration-skip-ink".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element, new CSSPropertyVerifier(JavaArrays.AsList("none", "auto", "all"), ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("text-decoration-style".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("104")));
			allelementVerifiers.JRemove(element);
		}
		else if("text-decoration-thickness".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element, new CSSPropertyVerifier(JavaArrays.AsList("from-font", "auto"), ElementInfo.VISUALMEDIA, JavaArrays.AsList("le", "pe")));
			allelementVerifiers.JRemove(element);
		}
		else if("text-emphasis".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("11a107")));
			allelementVerifiers.JRemove(element);
		}
		else if("text-emphasis-color".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("11")));
			allelementVerifiers.JRemove(element);

		}
		else if("text-emphasis-position".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("over","under"),ElementInfo.VISUALMEDIA,null,null));
			allelementVerifiers.JRemove(element);

		}
		else if("text-emphasis-style".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("107")));
			allelementVerifiers.JRemove(element);

		}
		else if("text-indent".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[94]=new CSSPropertyVerifier(JavaArrays.AsList("hanging", "each-line"),null,null,null,true);
			auxilaryVerifiers[95]=new CSSPropertyVerifier(null,null,JavaArrays.AsList("94<0,2>"),null,true);
			auxilaryVerifiers[96]=new CSSPropertyVerifier(null,JavaArrays.AsList("le","pe"),null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("96 95")));
			allelementVerifiers.JRemove(element);
		}
		else if("text-justify".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[83]=new CSSPropertyVerifier(JavaArrays.AsList("inter-word","inter-ideograph","inter-cluster","distribute","kashida"),null,null,null,true);
			auxilaryVerifiers[84]=new CSSPropertyVerifier(JavaArrays.AsList("trim"),null,null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto"),ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("84a83")));
			allelementVerifiers.JRemove(element);
		}
		else if("text-orientation".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("mixed","upright","sideways","sideways-right"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("text-outline".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[108]=new CSSPropertyVerifier(null,null,JavaArrays.AsList("11 72 72<0,1>"),null,true);
			auxilaryVerifiers[109]=new CSSPropertyVerifier(null,null,JavaArrays.AsList("72 72<0,1> 11"),null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none"),ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("108a109")));
			allelementVerifiers.JRemove(element);
		}
		else if("text-overflow".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("clip","ellipsis"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("st")));
			allelementVerifiers.JRemove(element);
		}
		else if("text-shadow".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none"),ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("79"),true,true));
			allelementVerifiers.JRemove(element);
		}
		else if("text-transform".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier( JavaArrays.AsList("capitalize","uppercase","lowercase","none","fullwidth","full-size-kana","math-auto"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("text-underline-offset".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("36")));
			allelementVerifiers.JRemove(element);
		}
		else if("text-underline-position".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier( JavaArrays.AsList("auto","under","left","right"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("text-wrap".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier( JavaArrays.AsList("wrap","nowrap","balance"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("text-wrap-mode".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier( JavaArrays.AsList("wrap","nowrap"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("text-wrap-style".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier( JavaArrays.AsList("auto","balance","stable","pretty","avoid-orphans"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("top".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier( JavaArrays.AsList("auto"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("le","pe")));
			allelementVerifiers.JRemove(element);
		}
		else if("transform".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[110]=new CSSPropertyVerifier(null,JavaArrays.AsList("tr"),null,null,true);
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("110<0,65536>"),true, true));
			allelementVerifiers.JRemove(element);
		}
		else if("transform-origin".JEqualsIgnoreCase(element))
		{
			auxilaryVerifiers[111]=new CSSPropertyVerifier(null,null,JavaArrays.AsList("2 3<0,1>"),null,true);
			auxilaryVerifiers[112]=new CSSPropertyVerifier(JavaArrays.AsList("left","center","right"),null,null,null,true);
			auxilaryVerifiers[113]=new CSSPropertyVerifier(JavaArrays.AsList("top","center","bottom"),null,null,null,true);
			auxilaryVerifiers[114]=new CSSPropertyVerifier(null,null,JavaArrays.AsList("112a113"),null,true);

			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("111","114"),true, true));
			allelementVerifiers.JRemove(element);
		}
		else if("unicode-bidi".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("normal", "embed", "bidi-override", "isolate", "isolate-override", "plaintext"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("translate".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("none"),ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("40", "40 40", "40 40 72")));
			allelementVerifiers.JRemove(element);
		}
		else if("vertical-align".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("baseline","sub","super","top","text-top","middle","bottom","text-bottom"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("pe","le")));
			allelementVerifiers.JRemove(element);
		}
		else if("visibility".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("visible","hidden","collapse"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("voice-family".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new VoiceFamilyPropertyVerifier(false));
			allelementVerifiers.JRemove(element);
		}
		else if("volume".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("silent","x-soft","soft","medium","loud","x-loud"),ElementInfo.AURALMEDIA,JavaArrays.AsList("re","le","pe")));
			allelementVerifiers.JRemove(element);
		}
		else if("white-space".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("normal","pre","nowrap","pre-wrap","pre-line"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("white-space-collapse".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("preserve","preserve-break","collapse","discard","break-spaces"),null,ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("widows".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,JavaArrays.AsList("in")));
			allelementVerifiers.JRemove(element);
		}
		else if("width".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("le","pe")));
			allelementVerifiers.JRemove(element);
		}
		else if("word-break".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("normal","break-all","hyphenate","keep-all"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("word-spacing".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,null,ElementInfo.VISUALMEDIA,JavaArrays.AsList("85<1,3>")));
			allelementVerifiers.JRemove(element);
		}
		else if("word-wrap".JEqualsIgnoreCase(element) || "overflow-wrap".JEqualsIgnoreCase(element))
		{
			// word-wrap was a Microsoft extension that got renamed to overflow-wrap in CSS Text Module Level 3.
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("normal", "break-word", "anywhere"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("writing-mode".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("horizontal-tb", "vertical-rl", "vertical-lr", "lr", "lr-tb", "rl", "tb", "tb-lr", "tb-rl"),ElementInfo.VISUALMEDIA));
			allelementVerifiers.JRemove(element);
		}
		else if("z-index".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("auto"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("in")));
			allelementVerifiers.JRemove(element);
		}
		else if("zoom".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(JavaArrays.AsList("normal"),ElementInfo.VISUALMEDIA,JavaArrays.AsList("re","pe")));
			allelementVerifiers.JRemove(element);
		}
		else if("transition-delay".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("145<1,65535>"),false,true));
			allelementVerifiers.JRemove(element);
		}
		else if("transition-duration".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("145<1,65535>"),false,true));
			allelementVerifiers.JRemove(element);
		}
		else if("transition-property".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("146<1,65535>"),false,true));
			allelementVerifiers.JRemove(element);
		}
		else if("transition-timing-function".JEqualsIgnoreCase(element))
		{
			elementVerifiers.JPut(element,new CSSPropertyVerifier(null,ElementInfo.VISUALMEDIA,null,JavaArrays.AsList("147<1,65535>"),false,true));
			allelementVerifiers.JRemove(element);
		}
	}


	/*
	 * This function returns the Verifier for a property. If it is not already loaded in the elementVerifier, then it is loaded and then returned to the caller.
	 * FIXME: Lazy init probably doesn't make sense, but while we are initting lazily, we need to hold a lock here.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private static CSSPropertyVerifier GetVerifier(string element)
	{
		element=element.JToLowerCase();
		if(elementVerifiers.JGet(element)!=null)
			return elementVerifiers.JGet(element);
		else if(allelementVerifiers.JContains(element))
		{
			AddVerifier(element);
			return elementVerifiers.JGet(element);
		}
		else
			return null;
	}
	/*
	 * This function accepts media, list of HTML elements, CSS property and value and determines whether it is valid or not.
	 * @media print
	 * {
	 * h1, h2 , h4, h4 {font-size: 10pt}
	 * }
	 * media: print
	 * elements: [h1, h2, h3, h4]
	 * token: font-size
	 * value: 10pt
	 *
	 */
	private bool VerifyToken(string[] media,string[] elements,CSSPropertyVerifier obj,ParsedWord[] words)
	{
		if(words == null) return false;
		if(logDEBUG) Logger.Debug(this, "verifyToken for "+CSSPropertyVerifier.ToString(words));
		if(obj==null)
		{
			return false;
		}
		int important = CheckImportant(words);
		if(important > 0) {
			if(words.Length == important) return true; // Eh? !important on its own!
			words = JavaArrays.CopyOf(words, words.Length-important);
		}
		return obj.CheckValidity(media, elements, words, cb);

	}

	// FIXME: CSS minimizer often remove space between token and !important
	private int CheckImportant(ParsedWord[] words) {
		if(words.Length == 0) return 0;
		if(words.Length >= 1 && words[words.Length-1] is SimpleParsedWord) {
			if(((SimpleParsedWord)words[words.Length-1]).original.JEqualsIgnoreCase("!important")) return 1;
		}
		if(words.Length >= 2 && words[words.Length-1] is ParsedIdentifier && words[words.Length-2] is SimpleParsedWord) {
			if(((SimpleParsedWord)words[words.Length-2]).original.JEquals("!") &&
				((ParsedIdentifier)words[words.Length-1]).original.JEqualsIgnoreCase("important"))
				return 2;
		}
		return 0;
	}

	/*
	 * This function accepts an HTML element(along with class name, ID, pseudo class or attribute selector or a combinator) and determines whether it is valid or not.
	 * Returns null on failure (invalid selector), empty string on banned (but otherwise valid) selector.
	 * @param elementName A selector which may include an HTML element.
	 * @param isIDSelector True if we only allow an ID selector, which must include an ID, may
	 * include an element name or *, but must not contain anything else.
	 */
	public static string HTMLelementVerifier(string elementString, bool isIDSelector)
	{
		if(logDEBUG) Logger.Debug(typeof(CSSTokenizerFilter), "varifying element/selector: \""+elementString+"\"");
		string HTMLelement="",pseudoClass="",className="",id="";
		StringBuilder fBuffer=new StringBuilder();
		List<string> attSelections = null;
		while(elementString.JIndexOf('[')!=-1 && elementString.JIndexOf(']')!=-1 && (elementString.JIndexOf('[')<elementString.JIndexOf(']')))
		{
			if(isIDSelector) return null;
			string attSelection=elementString.JSubstring(elementString.JIndexOf('[')+1,elementString.JIndexOf(']')).JTrim();
			StringBuilder buf=new StringBuilder(elementString);
			buf.JDelete(elementString.JIndexOf('['), elementString.JIndexOf(']')+1);
			elementString=buf.ToString();
			if(logDEBUG) Logger.Debug(typeof(CSSTokenizerFilter), "attSelection="+attSelection+"  elementString="+elementString);
			if(attSelections == null) attSelections = new List<string>();
			attSelections.JAdd(attSelection);
		}
		if(elementString.JIndexOf(':')!=-1)
		{
			if(isIDSelector) return null;
			int index=elementString.JIndexOf(':');
			if(index!=elementString.Length-1)
			{
				pseudoClass=elementString.JSubstring(index+1,elementString.Length).JTrim();
				HTMLelement=elementString.JSubstring(0,index).JTrim();
				if(logDEBUG) Logger.Debug(typeof(CSSTokenizerFilter), "pseudoclass="+pseudoClass+" HTMLelement="+HTMLelement);
			}
			else
			{
				HTMLelement=elementString.JTrim();
			}
		}
		else
			HTMLelement=elementString.JTrim();

		if(HTMLelement.JIndexOf('.')!=-1)
		{
			if(isIDSelector) return null;
			int index=HTMLelement.JIndexOf('.');
			if(index!=HTMLelement.Length-1)
			{
				className=HTMLelement.JSubstring(index+1,HTMLelement.Length).JTrim();
				HTMLelement=HTMLelement.JSubstring(0,index).JTrim();
				if(logDEBUG) Logger.Debug(typeof(CSSTokenizerFilter), "class="+className+" HTMLelement="+HTMLelement);
			}

		}
		else if(HTMLelement.JIndexOf('#')!=-1)
		{
			// Allowed in an ID selector.
			int index=HTMLelement.JIndexOf('#');
			if(index!=HTMLelement.Length-1)
			{
				id=HTMLelement.JSubstring(index+1,HTMLelement.Length).JTrim();
				HTMLelement=HTMLelement.JSubstring(0,index).JTrim();
				if(logDEBUG) Logger.Debug(typeof(CSSTokenizerFilter), "id="+id+" element="+HTMLelement);
			}

		}
		if(isIDSelector && id.JIsEmpty()) return null; // No ID

		bool elementValid =
		    "*".JEquals(HTMLelement) ||
		    "~".JEquals(HTMLelement) ||
		    (ElementInfo.IsValidHTMLTag(HTMLelement.JToLowerCase())) ||
		    (HTMLelement.JTrim().JIsEmpty() &&
                    ((!className.JIsEmpty()) || (!id.JIsEmpty()) || attSelections!=null ||
                            !pseudoClass.JIsEmpty()));
		if(!elementValid) return null;
		
		if(!className.JIsEmpty()) {
		    // Note that the definition of isValidName() allows chained classes because it allows . in class names.
		    if(!ElementInfo.IsValidName(className))
		        return null;
		} else if(!id.JIsEmpty()) {
		    if(!ElementInfo.IsValidName(id))
		        return null;
		}

		if(!pseudoClass.JIsEmpty()) {
		    if(!ElementInfo.IsValidPseudoClass(pseudoClass)) {
		        return null;
		    } else if(ElementInfo.IsBannedPseudoClass(pseudoClass)) {
		        return "";
		    }
		}

		if(attSelections!=null) {

			foreach (string attSelection in attSelections) {

				// set the default
				string[] attSelectionParts = new string[] { attSelection };

				List<string> operators = JavaArrays.AsList("|=", "~=", "^=", "$=", "*=", "=");
				foreach (string comparisonOperator in operators) {
						if (attSelection.JContains(comparisonOperator)) {
							attSelectionParts = new string[2];
							attSelectionParts[0] = attSelection
									.JSubstring(0, attSelection.JIndexOf(comparisonOperator));
							attSelectionParts[1] = attSelection
									.JSubstring(attSelection.JIndexOf(comparisonOperator) + comparisonOperator.Length);
							break;
						}
					}

				//Verifying whether each character is alphanumeric or _
				if(logDEBUG) Logger.Debug(typeof(CSSTokenizerFilter),
						"HTMLelementVerifier length of attSelectionParts="+
						attSelectionParts.Length);

				if(attSelectionParts[0].JIsEmpty())
					return null;
				else {
					char c=attSelectionParts[0].JCharAt(0);
					if(!((c>='a' && c<='z') || (c>='A' && c<='Z')))
						return null;
					for(int i=1;i<attSelectionParts[0].Length;i++) {
						c=attSelectionParts[0].JCharAt(i);
						if(!((c>='a' && c<='z') || (c>='A' && c<='Z') || c=='_' || c=='-'))
							return null;
					}
				}

				if(attSelectionParts.Length > 1) {
					// What about the right hand side?
					// The grammar says it's an IDENT.
					if(logDEBUG) Logger.Debug(typeof(CSSTokenizerFilter), "RHS is \""+
							attSelectionParts[1]+"\"");
					if(!(ElementInfo.IsValidIdentifier(attSelectionParts[1]) ||
							ElementInfo.IsValidStringWithQuotes(attSelectionParts[1])))
						return null;
				}
			}
		}

		fBuffer.Append(HTMLelement);
		if(!className.JIsEmpty()) {
		    fBuffer.Append('.');
		    fBuffer.Append(className);
		} else if(!id.JIsEmpty()) {
		    fBuffer.Append('#');
		    fBuffer.Append(id);
		}
		if(!pseudoClass.JIsEmpty()) {
		    fBuffer.Append(':');
		    fBuffer.Append(pseudoClass);
		}
		if(attSelections!=null) {
			foreach (string attSelection in attSelections) {
				fBuffer.Append('[');
				fBuffer.Append(attSelection);
				fBuffer.Append(']');
			}
		}
		return fBuffer.ToString();
	}

	/*
	 * This function works with different operators, +, >, " " and verifies each HTML element with HTMLelementVerifier(String elementString)
	 * e.g. div > p:first-child
	 * This would call HTMLelementVerifier with div and p:first-child
	 * Returns null on failure (selector invalid), empty string on banned but otherwise valid selector.
	 */
	public string RecursiveSelectorVerifier(string selectorString)
	{
		if (logDEBUG) Logger.Debug(this, "selector: \""+selectorString+"\"");
		selectorString=selectorString.JTrim();

		// Parse but don't tokenise.

		int index = -1;
		char selector = (char)0;

		char c;
		char quoting = (char)0;
		bool escaping = false;
		int bracketing = 0;
		bool eatLF = false;
		int escapedDigits = 0;
		for(int i=0;i<selectorString.Length;i++) {
			c = selectorString.JCharAt(i);
			if(c == '+' && quoting == 0 && !escaping && bracketing == 0) {
				if(index == -1 || index == i-1 && selector == ' ') {
					index = i;
					selector = c;
				}
			} else if(c == '>' && quoting == 0 && !escaping) {
				if(index == -1 || index == i-1 && selector == ' ') {
					index = i;
					selector = c;
				}
			} else if(c == ' ' && quoting == 0 && !escaping) {
				if(index == -1 || index == i-1 && selector == ' ') {
					index = i;
					selector = c;
				}
			} else if(c == '(' && quoting == 0 && !escaping) {
				bracketing += 1;
			} else if(c == ')' && quoting == 0 && !escaping) {
				bracketing -= 1;
			} else if(c == '\'' && quoting == 0 && !escaping) {
				quoting = c;
			} else if(c == '\"' && quoting == 0 && !escaping) {
				quoting = c;
			} else if(c == quoting && !escaping) {
				quoting = (char)0;
			} else if(c == '\n' && eatLF) {
				// Ok
				escaping = false;
				eatLF = false;
			} else if((c == '\r' || c == '\n' || c == '\f') && !(quoting != 0 && escaping)) {
				// No newlines unless in a string *and* quoted!
				if(logDEBUG) Logger.Debug(this, "no newlines unless in a string *and* quoted at index "+i);
				return null;
			} else if(c == '\r' && escaping && escapedDigits == 0) {
				escaping = false;
				eatLF = true;
			} else if((c == '\n' || c == '\f') && escaping) {
				if(escapedDigits == 0)
					escaping = false;
				else {
					if(logDEBUG) Logger.Debug(this, "invalid newline escaping at char "+i);
					return null; // Invalid
				}
			} else if(escaping && ((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))) {
				escapedDigits++;
				if(escapedDigits == 6)
					escaping = false;
			} else if(escaping && escapedDigits > 0 && (" \t\r\n\f".JIndexOf(c) != -1)) {
				escaping = false;
				if(c == '\r') eatLF = true;
			} else if(c == '\\' && !escaping) {
				escaping = true;
			} else if(c == '\\' && escaping && escapedDigits > 0) {
				if(logDEBUG) Logger.Debug(this, "backslash but already escaping with digits at char "+i);
				return null; // Invalid
			} else if(c == '\\' && escaping) {
				escaping = false;
			} else if(escaping) {
				// Any other character can be escaped.
				escaping = false;
			}
			eatLF = false;
		}

		if(logDEBUG) Logger.Debug(this, "index="+index+" quoting="+quoting+" selector="+selector+" for \""+selectorString+"\"");

		if(quoting != 0) return null; // Mismatched quotes
		if(bracketing != 0) return null; // Mismatched brackets

		if(index == -1)
			return HTMLelementVerifier(selectorString, false);

		string[] parts=new string[2];

		parts[0]=selectorString.JSubstring(0,index).JTrim();
		parts[1]=selectorString.JSubstring(index+1,selectorString.Length).JTrim();
		if(logDEBUG) Logger.Debug(this, "recursiveSelectorVerifier parts[0]=" + parts[0]+" parts[1]="+parts[1]);
		parts[0]=HTMLelementVerifier(parts[0], false);
		parts[1]=RecursiveSelectorVerifier(parts[1]);
		if(parts[0]!=null && parts[1]!=null)
			return parts[0]+selector+parts[1];
		else
			return null;

	}



	// main function
	public void Parse() {

		const int STATE1 = 1; //State corresponding to @page,@media etc
		const int STATE2 = 2; //State corresponding to HTML element like body
		const int STATE3 = 3; //State corresponding to CSS properties

		/* e.g.
		 * STATE1
		 * @media screen {
		 * STATE2	STATE3
		 * h2		{text-align:left;}
		 * }
		 */
		const int STATECOMMENT = 4;
		const int STATE1INQUOTE = 5;
		const int STATE2INQUOTE = 6;
		const int STATE3INQUOTE = 7;
		char currentQuote='"';
		int stateBeforeComment=0;
		int currentState=1;
		bool isState1Present=false;
		string[] elements=null;
		StringBuilder filteredTokens=new StringBuilder();
		StringBuilder buffer=new StringBuilder();
		int openBraces=0;
		string defaultMedia="screen";
		string[] currentMedia=new string[] {defaultMedia};
		string propertyName="",propertyValue="";
		bool ignoreElementsS1=false,ignoreElementsS2=false,ignoreElementsS3=false, closeIgnoredS2=false;
		int x;
		char c = (char)0,prevc=(char)0;
		bool s2Comma=false;
		bool canImport=true; //import statement can occur only in the beginning

		string whitespaceAfterColon = "";
		string whitespaceBeforeProperty = "";

		bool charsetPossible = true;
		bool bomPossible = true;
		int openBracesStartingS3 = 0;
		bool forPage = false;

		if(isInline) {
			currentState = STATE3;
		}

		while(true)
		{
			try
			{
				x=r.JRead();
			}
			catch(IOException e)
			{
				throw e;
			}

			if(x==-1)
			{
				if(currentState == STATE3 && c != ';' && !propertyName.JIsEmpty() && propertyValue.JIsEmpty()) {
					// Finish off the current property.
					// Common for e.g. HTML: style='background-image:url(blah)'
					x = ';';
				} else {
					break;
				}
			}
			if(x == (char) 0xFEFF) {
				if(bomPossible) {
					// BOM
					if(logDEBUG) Logger.Debug(this, "Ignoring BOM");
					w.Write((char)x);
				}
				continue;
			}
			bomPossible = false;
			prevc=c;
			c=(char) x;
			if(logDEBUG) Logger.Debug(this, "Read: "+c+ " 0x"+JavaNum.ToHexString(c));
			if(prevc=='/' && c=='*' && currentState!=STATE1INQUOTE && currentState!=STATE2INQUOTE && currentState!=STATE3INQUOTE&&currentState!=STATECOMMENT)
			{
				stateBeforeComment=currentState;
				currentState=STATECOMMENT;
				if(buffer.JCharAt(buffer.Length-1)=='/')
				{
					buffer.JDeleteCharAt(buffer.Length-1);
				}
				if(logDEBUG) Logger.Debug(this, "Comment detected: buffer="+buffer);
				prevc = (char)0;
			}
			if(c == 0)
				continue; // Strip nulls
			switch(currentState)
			{
			case STATE1:
				switch(c){
				case '\n':
				case ' ':
				case '\t':
					buffer.Append(c);
					if(logDEBUG) Logger.Debug(this, "STATE1 CASE whitespace: "+c);
					break;

				case '@':
					if(prevc != '\\') {
						isState1Present=true;
						if(logDEBUG) Logger.Debug(this, "STATE1 CASE @: "+c);
					}
					buffer.Append(c);
					break;

				case '{':
					charsetPossible=false;
					if(stopAtDetectedCharset)
						return;
					if(prevc == '\\') {
						// Leave in buffer, encoded.
						buffer.Append(c);
						break;
					}
					openBraces++;
					isState1Present=false;

					int i = 0;
					for(i=0;i<buffer.Length;i++) {
						char c1 = buffer.JCharAt(i);
						if(c1 == ' ' || c1 == '\f' || c1 == '\t' || c1 == '\r' || c1 == '\n')
							continue;
						break;
					}
					string braceSpace = buffer.JSubstring(0, i);
					buffer.JDelete(0, i);
					if(buffer.Length > 4 && buffer.JSubstring(0, 4).JEquals("<!--")) {
						braceSpace +=buffer.JSubstring(0, 4);
						if(" \t\r\n".JIndexOf(buffer.JCharAt(4))==-1) {
							Logger.Error(this, "<!-- not followed by whitespace!");
							return;
						}
						buffer.JDelete(0, 4);
						for(i=0;i<buffer.Length;i++) {
							char c1 = buffer.JCharAt(i);
							if(c1 == ' ' || c1 == '\f' || c1 == '\t' || c1 == '\r' || c1 == '\n')
								continue;
							break;
						}
						braceSpace += buffer.JSubstring(0, i);
						buffer.JDelete(0, i);
					}
					for(i=buffer.Length-1;i>=0;i--) {
						char c1 = buffer.JCharAt(i);
						if(c1 == ' ' || c1 == '\f' || c1 == '\t' || c1 == '\r' || c1 == '\n')
							continue;
						break;
					}
					i++;
					string postSpace = buffer.JSubstring(i);
					buffer.JSetLength(i);
					string orig = buffer.ToString().JTrim();
					ParsedWord[] parts=Split(orig, false);
					if(logDEBUG) Logger.Debug(this, "Split: "+CSSPropertyVerifier.ToString(parts));
					buffer.JSetLength(0);
					bool valid = false;
					if(parts != null) {
					if(parts.Length<1)
					{
						ignoreElementsS1=true;
						if(logDEBUG) Logger.Debug(this, "STATE1 CASE {: Does not have one part. ignoring "+buffer.ToString());
						valid = false;
					}
					else if(parts[0] is SimpleParsedWord && "@media".JEquals(((SimpleParsedWord)parts[0]).original.JToLowerCase()))
					{
						if(parts.Length<2)
						{
							ignoreElementsS1=true;
							if(logDEBUG) Logger.Debug(this, "STATE1 CASE {: Does not have two parts. ignoring "+buffer.ToString());
							valid = false;
						} else {
						List<string> medias = CommaListFromIdentifiers(parts, 1);
						if(medias != null && !medias.JIsEmpty()) {
							for(i=0;i<medias.Count;i++) {
								if(!FilterUtils.IsMedia(medias.JGet(i))) {
									// Unrecognised media, don't pass it.
									medias.JRemoveAt(i);
									i--; // Don't skip next
								}
							}
						}
						if(medias != null && !medias.JIsEmpty()) {
							filteredTokens.Append(braceSpace);
							filteredTokens.Append("@media ");
							bool first = true;
							foreach (string media in medias) {
								if(!first) filteredTokens.Append(", ");
								first = false;
								filteredTokens.Append(media);
							}
							filteredTokens.Append(postSpace);
							filteredTokens.Append("{");
							valid = true;
							currentMedia = medias.ToArray();
						}
						}
					} else if(parts[0] is SimpleParsedWord && "@page".JEquals(((SimpleParsedWord)parts[0]).original.JToLowerCase()))
						{
						if(parts.Length == 0) {
							valid = true;
						} else {
							valid = true;
							for(int j=1;j<parts.Length;j++) {
								if(!(parts[j] is SimpleParsedWord)) {
									valid = false;
									break;
								} else {
									string s = ((SimpleParsedWord)parts[j]).original;
									if(!(s.JEqualsIgnoreCase(":left") || s.JEqualsIgnoreCase(":right") || s.JEquals(":first"))) {
										valid = false;
										break;
									}
								}
							}
						}
						if(valid) {
							forPage = true;
							filteredTokens.Append(braceSpace);
							filteredTokens.Append(orig);
							filteredTokens.Append(postSpace);
							filteredTokens.Append("{");
						}
					}
					} // else valid = false
					if(!valid)
					{
						ignoreElementsS1=true;
						// No valid media types.
						if(logDEBUG) Logger.Debug(this, "STATE1 CASE {: Failed verification test. ignoring "+buffer.ToString());
					} else {
						w.Write(filteredTokens.ToString());
						filteredTokens.JSetLength(0);
					}
					buffer.JSetLength(0);
					s2Comma=false;
					if(forPage) {
						currentState=STATE3;
						openBracesStartingS3 = openBraces;
					} else {
						currentState=STATE2;
					}
					buffer.JSetLength(0);
					break;
				case ';':
					if(prevc == '\\') {
						// Leave in buffer, encoded.
						buffer.Append(c);
						break;
					}
					if(logDEBUG) Logger.Debug(this, "buffer in state 1 ; : \""+buffer.ToString()+"\"");
					//should be @import

					for(i=0;i<buffer.Length;i++) {
						char c1 = buffer.JCharAt(i);
						if(c1 == ' ' || c1 == '\f' || c1 == '\t' || c1 == '\r' || c1 == '\n')
							continue;
						break;
					}
					w.Write(buffer.JSubstring(0, i));
					buffer.JDelete(0, i);

					if(buffer.Length > 4 && buffer.JSubstring(0, 4).JEquals("<!--")) {
						w.Write(buffer.JSubstring(0, 4));
						if(" \t\r\n".JIndexOf(buffer.JCharAt(4))==-1) {
							Logger.Error(this, "<!-- not followed by whitespace!");
							return;
						}
						buffer.JDelete(0, 4);
						for(i=0;i<buffer.Length;i++) {
							char c1 = buffer.JCharAt(i);
							if(c1 == ' ' || c1 == '\f' || c1 == '\t' || c1 == '\r' || c1 == '\n')
								continue;
							break;
						}
						w.Write(buffer.JSubstring(0, i));
						buffer.JDelete(0, i);
					}

					// If ignoreElementsS1, then just delete everything up to the semicolon. After that, fresh start.
					if(canImport && !ignoreElementsS1 && buffer.ToString().JContains("@import"))
					{
						if(logDEBUG) Logger.Debug(this, "STATE1 CASE ;statement="+buffer.ToString());

						string strbuffer=buffer.ToString().JTrim();
						int importIndex=strbuffer.JToLowerCase().JIndexOf("@import");
						if("".JEquals(strbuffer.JSubstring(0,importIndex).JTrim()))
						{
							string str1=strbuffer.JSubstring(importIndex+7,strbuffer.Length);
							ParsedWord[] strparts=Split(str1, false);
							if(strparts != null && strparts.Length > 0 && (strparts[0] is ParsedURL || strparts[0] is ParsedString)) {
								string uri;
								if(strparts[0] is ParsedString) {
									uri = ((ParsedString)strparts[0]).GetDecoded();
								} else {
									uri = ((ParsedURL)strparts[0]).GetDecoded();
								}
								List<string> medias = CommaListFromIdentifiers(strparts, 1);

								if(medias != null) { // None gives [0], broke gives null
									StringBuilder output = new StringBuilder();
									output.Append("@import url(\"");
									try {
										// Add ?maybecharset= even though there might be a ?type= with a charset, we will ignore maybecharset if there is.
										// We behave similarly in <link rel=stylesheet...> if there is a ?type= in the URL.
										string s = cb.ProcessURI(uri, "text/css");
										if(passedCharset != null) {
											if(s.JIndexOf('?') == -1)
												s += "?maybecharset="+passedCharset;
											else
												s += "&maybecharset="+passedCharset;
										}
										output.Append(s);
										output.Append("\")");
										bool first = true;
										foreach (string media in medias) {
											if(FilterUtils.IsMedia(media)) {
												if(!first) output.Append(", ");
												else output.Append(' ');
												first = false;
												output.Append(media);
											}
										}
										output.Append(";");
										w.Write(output.ToString());
									} catch (CommentException e) {
										// Don't write anything
									}
								}
							}
						}
					} else if(charsetPossible && buffer.ToString().JStartsWith("@charset ")) {
						// charsetPossible is incompatible with ignoreElementsS1
						string s = buffer.JDelete(0, "@charset ".Length).ToString();
						s = RemoveOuterQuotes(s);
						detectedCharset = s;
						if(logDEBUG) Logger.Debug(this, "Detected charset: \""+detectedCharset+"\"");
						if(!JavaCharsets.IsSupported(detectedCharset)) {
							Logger.Normal(this, "Charset not supported: "+detectedCharset);
							throw new UnsupportedCharsetInFilterException("Charset not supported: "+detectedCharset);
						}
						if(stopAtDetectedCharset) return;
						if(passedCharset != null && !detectedCharset.JEqualsIgnoreCase(passedCharset)) {
							Logger.Normal(this, "Detected charset \""+detectedCharset+"\" differs from passed in charset \""+passedCharset+"\"");
							throw new IOException("Detected charset differs from passed in charset");
						}
						w.Write("@charset \""+detectedCharset+"\";");
					}
					isState1Present=false;
					ignoreElementsS1 = false;
					buffer.JSetLength(0);
					charsetPossible=false;
					break;
				case '"':
				case '\'':
					if(prevc == '\\') {
						// Leave in buffer, encoded.
						buffer.Append(c);
						break;
					}
					buffer.Append(c);
					currentState=STATE1INQUOTE;
					currentQuote=c;
					break;
				default:
					buffer.Append(c);
				if(!isState1Present)
				{
					string s = buffer.ToString().JTrim();
					if(!(s.JIsEmpty() || s.JEquals("/") || s.JEquals("<") || s.JEquals("<!") || s.JEquals("<!-") || s.JEquals("<!--")))
						currentState=STATE2;
				}
				if(logDEBUG) Logger.Debug(this, "STATE1 default CASE: "+c);
				break;

				}
				break;

			case STATE1INQUOTE:
				if(logDEBUG) Logger.Debug(this, "STATE1INQUOTE: "+c);
				switch(c)
				{
				case '"':
					if(currentQuote=='"' && prevc!='\\')
						currentState=STATE1;
					buffer.Append(c);
					break;
				case '\'':
					if(currentQuote=='\'' && prevc!='\\')
						currentState=STATE1;
					buffer.Append(c);
					break;
				case '\n':
					if(prevc == '\r') {
						break;
					}
					// Otherwise same as \r ...
					goto case '\r';
				case '\f':
				case '\r':
					if(prevc != '\\') {
						ignoreElementsS1 = true;
						currentState = STATE1;
						break;
					} else {
						// Wipe out the \ as well.
						buffer.JSetLength(buffer.Length-1);
						break;
					}
				default:
					buffer.Append(c);
				break;
				}
				break;


			case STATE2:
				canImport=false;
				charsetPossible=false;
				if(stopAtDetectedCharset)
					return;
				switch(c)
				{
				case '{':
					if(prevc == '\\') {
						// Leave in buffer, encoded.
						buffer.Append(c);
						break;
					}

					int i = 0;
					for(i=0;i<buffer.Length;i++) {
						char c1 = buffer.JCharAt(i);
						if(c1 == ' ' || c1 == '\f' || c1 == '\t' || c1 == '\r' || c1 == '\n')
							continue;
						break;
					}
					if(logDEBUG) Logger.Debug(this, "Appending whitespace in state2: \""+buffer.JSubstring(0,i)+"\"");
					string ws = buffer.JSubstring(0, i);
					buffer.JDelete(0, i);

					if(buffer.Length > 4 && buffer.JSubstring(0, 4).JEquals("<!--")) {
						ws+=buffer.JSubstring(0, 4);
						if(" \t\r\n".JIndexOf(buffer.JCharAt(4))==-1) {
							Logger.Error(this, "<!-- not followed by whitespace!");
							return;
						}
						buffer.JDelete(0, 4);
						for(i=0;i<buffer.Length;i++) {
							char c1 = buffer.JCharAt(i);
							if(c1 == ' ' || c1 == '\f' || c1 == '\t' || c1 == '\r' || c1 == '\n')
								continue;
							break;
						}
						ws+=buffer.JSubstring(0, i);
						buffer.JDelete(0, i);
					}

					openBraces++;
					if(!buffer.ToString().JTrim().JIsEmpty())
					{
						string filtered=RecursiveSelectorVerifier(buffer.ToString());
						if(filtered!=null && !"".JEquals(filtered))
						{
							if(s2Comma)
							{
								filteredTokens.Append(",");
								s2Comma=false;
							}
							filteredTokens.Append(ws);
							filteredTokens.Append(filtered);
							filteredTokens.Append(" {");
						}
						else if(s2Comma && "".JEquals(filtered))
						{
							// There was a comma, so filteredTokens already contains some tokens.
							// The current selector is valid, yet banned. Ignore it.
							s2Comma=false;
							filteredTokens.Append(ws);
							filteredTokens.Append(" {");
						}
						else
						{
							ignoreElementsS2=true;
							// If there was a comma, filteredTokens may contain some tokens.
							// These are invalid, as per the spec: we wipe the whole selector out.
							// Also, not wiping filteredTokens here does bad things:
							// we would write the filtered tokens, without the { or }, so we end up prepending it to the next rule, which is not what we want as it changes the next rule's meaning.
							filteredTokens.JSetLength(0);
						}
						if(logDEBUG) Logger.Debug(this, "STATE2 CASE { filtered elements"+filtered);
					} else {
						// No valid selector, wipe it out as above.
						ignoreElementsS2=true;
						// If there was a comma, filteredTokens may contain some tokens.
						// These are invalid, as per the spec: we wipe the whole selector out.
						// Also, not wiping filteredTokens here does bad things:
						// we would write the filtered tokens, without the { or }, so we end up prepending it to the next rule, which is not what we want as it changes the next rule's meaning.
						filteredTokens.JSetLength(0);
					}
					currentState=STATE3;
					openBracesStartingS3 = openBraces;
					if(logDEBUG) Logger.Debug(this, "STATE2 -> STATE3, openBracesStartingS3 = "+openBracesStartingS3);
					buffer.JSetLength(0);
					break;

				case ',':
					if(prevc == '\\') {
						// Leave in buffer, encoded.
						buffer.Append(c);
						break;
					}
					for(i=0;i<buffer.Length;i++) {
						char c1 = buffer.JCharAt(i);
						if(c1 == ' ' || c1 == '\f' || c1 == '\t' || c1 == '\r' || c1 == '\n')
							continue;
						break;
					}
					if(logDEBUG) Logger.Debug(this, "Appending whitespace in state2: \""+buffer.JSubstring(0,i)+"\"");
					ws = buffer.JSubstring(0, i);
					buffer.JDelete(0, i);

					if(!s2Comma) {
						if(buffer.Length > 4 && buffer.JSubstring(0, 4).JEquals("<!--")) {
							filteredTokens.Append(buffer.JSubstring(0, 4));
							if(" \t\r\n".JIndexOf(buffer.JCharAt(4))==-1) {
								Logger.Error(this, "<!-- not followed by whitespace!");
								return;
							}
							buffer.JDelete(0, 4);
							for(i=0;i<buffer.Length;i++) {
								char c1 = buffer.JCharAt(i);
								if(c1 == ' ' || c1 == '\f' || c1 == '\t' || c1 == '\r' || c1 == '\n')
									continue;
								break;
							}
							filteredTokens.Append(buffer.JSubstring(0, i));
							buffer.JDelete(0, i);
						}
					}


					string filtered_1=RecursiveSelectorVerifier(buffer.ToString().JTrim());
					if(logDEBUG) Logger.Debug(this, "STATE2 CASE , filtered elements"+filtered_1);
					if(filtered_1!=null && !"".JEquals(filtered_1))
					{
						if(s2Comma)
							filteredTokens.Append(",");
						else
							s2Comma=true;
						filteredTokens.Append(ws);
						filteredTokens.Append(filtered_1);
					}
					else if("".JEquals(filtered_1))
					{
						// This selector was banned. Ignore it.
						filteredTokens.Append(ws);
					}
					buffer.JSetLength(0);
					break;


				case '}':
					if(prevc == '\\') {
						// Leave in buffer, encoded.
						buffer.Append(c);
						break;
					}
					if(openBraces > 0 && !ignoreElementsS1) {
						openBraces--;
						// ignoreElementsS2 is irrelevant here, we are not *adding to* filteredTokens.
						if(openBraces >= 0)
							filteredTokens.Append('}');
						else
							openBraces = 0;
						if(logDEBUG) Logger.Debug(this, "Writing \""+filteredTokens+"\"");
						w.Write(filteredTokens.ToString());
					} else {
						if(openBraces > 0) openBraces--;
						// Ignore.
						// We are going back to STATE1, so reset ignoreElementsS1
						ignoreElementsS1 = false;
					}
					filteredTokens.JSetLength(0);
					buffer.JSetLength(0);
					currentMedia=new string[] {defaultMedia};
					isState1Present=false;
					currentState=STATE1;
					if(isInline) return;
					if(logDEBUG) Logger.Debug(this, "STATE2 CASE }: "+c);
					break;

				case '"':
				case '\'':
					if(prevc == '\\') {
						// Leave in buffer, encoded.
						buffer.Append(c);
						break;
					}
					buffer.Append(c);
					currentState=STATE2INQUOTE;
					currentQuote=c;
					break;

				default:
					buffer.Append(c);
				if(logDEBUG) Logger.Debug(this, "STATE2 default CASE: "+c);
				break;
				}
				break;

			case STATE2INQUOTE:
				if(logDEBUG) Logger.Debug(this, "STATE2INQUOTE: "+c);
				charsetPossible=false;
				switch(c)
				{
				case '"':
					if(currentQuote=='"'&& prevc!='\\')
						currentState=STATE2;
					buffer.Append(c);
					break;
				case '\'':
					if(currentQuote=='\''&& prevc!='\\')
						currentState=STATE2;
					buffer.Append(c);
					break;
				case '\n':
					if(prevc == '\r') {
						break;
					}
					// Otherwise same as \r ...
					goto case '\r';
				case '\f':
				case '\r':
					if(prevc != '\\') {
						ignoreElementsS2 = true;
						closeIgnoredS2 = true;
						currentState = STATE2;
						break;
					} else {
						// Wipe out the \ as well.
						buffer.JSetLength(buffer.Length-1);
						break;
					}
				default:
					buffer.Append(c);
				break;
				}
				break;

			case STATE3:
				charsetPossible=false;
				if(stopAtDetectedCharset)
					return;
				switch(c)
				{
				case ':':
					if(prevc == '\\') {
						// Leave in buffer, encoded.
						buffer.Append(c);
						break;
					}
					if(openBraces > openBracesStartingS3) {
						// Correctly tokenise bogus properties containing {}'s, see CSS2.1 section 4.1.6.
						buffer.Append(c);
						if(logDEBUG) Logger.Debug(this, "openBraces now "+openBraces+" not moving on because openBracesStartingS3="+openBracesStartingS3+" in S3");
						break;
					}
					int i = 0;
					for(i=0;i<buffer.Length;i++) {
						char c1 = buffer.JCharAt(i);
						if(c1 == ' ' || c1 == '\f' || c1 == '\t' || c1 == '\r' || c1 == '\n')
							continue;
						break;
					}
					if(logDEBUG) Logger.Debug(this, "Appending whitespace: "+buffer.JSubstring(0,i));
					whitespaceBeforeProperty = buffer.JSubstring(0, i);
					propertyName=buffer.JDelete(0, i).ToString().JTrim();
					if(logDEBUG) Logger.Debug(this, "Property name: "+propertyName);
					buffer.JSetLength(0);
					if(logDEBUG) Logger.Debug(this, "STATE3 CASE :: "+c);
					break;

				case ';':
					if(prevc == '\\') {
						// Leave in buffer, encoded.
						buffer.Append(c);
						break;
					}
					if(openBraces > openBracesStartingS3) {
						// Correctly tokenise bogus properties containing {}'s, see CSS2.1 section 4.1.6.
						buffer.Append(c);
						if(logDEBUG) Logger.Debug(this, "openBraces now "+openBraces+" not moving on because openBracesStartingS3="+openBracesStartingS3+" in S3");
						break;
					}

					i = 0;
					for(i=0;i<buffer.Length;i++) {
						char c1 = buffer.JCharAt(i);
						if(c1 == ' ' || c1 == '\f' || c1 == '\t' || c1 == '\r' || c1 == '\n')
							continue;
						break;
					}
					if(logDEBUG) Logger.Debug(this, "Appending whitespace after colon: \""+buffer.JSubstring(0,i)+"\"");
					whitespaceAfterColon = buffer.JSubstring(0, i);
					propertyValue=buffer.JDelete(0, i).ToString().JTrim();
					if(logDEBUG) Logger.Debug(this, "Property value: "+propertyValue);
					buffer.JSetLength(0);

					CSSPropertyVerifier obj=GetVerifier(propertyName);
					if(obj != null) {
					ParsedWord[] words = Split(propertyValue, obj.allowCommaDelimiters);
					if(logDEBUG) Logger.Debug(this, "Split: "+CSSPropertyVerifier.ToString(words));
					if(words != null && !ignoreElementsS2 && !ignoreElementsS3 && VerifyToken(currentMedia,elements,obj,words))
					{
						if(ChangedAnything(words)) propertyValue = Reconstruct(words);
						filteredTokens.Append(whitespaceBeforeProperty);
						whitespaceBeforeProperty = "";
						filteredTokens.Append(propertyName);
												filteredTokens.Append(':');
												filteredTokens.Append(whitespaceAfterColon);
												filteredTokens.Append(propertyValue);
												filteredTokens.Append(';');
						if(logDEBUG) Logger.Debug(this, "STATE3 CASE ;: appending "+ propertyName+":"+propertyValue);
						if(logDEBUG) Logger.Debug(this, "filtered tokens now: \""+filteredTokens.ToString()+"\"");
					} else {
						if(logDEBUG) Logger.Debug(this, "filtered tokens now (ignored): \""+filteredTokens.ToString()+"\" words="+CSSPropertyVerifier.ToString(words)+" ignoreS1="+ignoreElementsS1+" ignoreS2="+ignoreElementsS2+" ignoreS3="+ignoreElementsS3);
					}
					} else {
						if(logDEBUG) Logger.Debug(this, "No such property name \""+propertyName+"\"");
					}
					ignoreElementsS3 = false;
					propertyName="";
					propertyValue="";
					break;
				case '}':
					if(prevc == '\\') {
						// Leave in buffer, encoded.
						buffer.Append(c);
						break;
					}
					openBraces--;
					if(openBraces > openBracesStartingS3-1) {
						// Correctly tokenise bogus properties containing {}'s, see CSS2.1 section 4.1.6.
						buffer.Append(c);
						if(logDEBUG) Logger.Debug(this, "openBraces now "+openBraces+" not moving on because openBracesStartingS3="+openBracesStartingS3+" in S3");
						if(openBraces < 0) openBraces = 0;
						break;
					}
					if(openBraces < 0) openBraces = 0;
					for(i=buffer.Length-1;i>=0;i--) {
						char c1 = buffer.JCharAt(i);
						if(c1 == ' ' || c1 == '\f' || c1 == '\t' || c1 == '\r' || c1 == '\n')
							continue;
						break;
					}
					i++;
					string postSpace = buffer.JSubstring(i);
					buffer.JSetLength(i);
					// This (string!=) is okay as we set it directly by propertyName="" to indicate there is no property name.
					if(propertyName!="")
					{

						i = 0;
						for(i=0;i<buffer.Length;i++) {
							char c1 = buffer.JCharAt(i);
							if(c1 == ' ' || c1 == '\f' || c1 == '\t' || c1 == '\r' || c1 == '\n')
								continue;
							break;
						}
						if(logDEBUG) Logger.Debug(this, "Appending whitespace after colon (}): "+buffer.JSubstring(0,i));
						whitespaceAfterColon = buffer.JSubstring(0, i);
						buffer.JDelete(0, i);

						propertyValue=buffer.ToString().JTrim();
						if(logDEBUG) Logger.Debug(this, "Property value: "+propertyValue);
						buffer.JSetLength(0);

						obj=GetVerifier(propertyName);
						if(logDEBUG) Logger.Debug(this, "Found PropertyName:"+propertyName+" propertyValue:"+propertyValue);
						if(obj != null) {
							ParsedWord[] words = Split(propertyValue,obj.allowCommaDelimiters);
							if(logDEBUG) Logger.Debug(this, "Split: "+CSSPropertyVerifier.ToString(words));
							if(!ignoreElementsS2 && !ignoreElementsS3 && VerifyToken(currentMedia,elements,obj,words))
							{
								if(ChangedAnything(words)) propertyValue = Reconstruct(words);
								filteredTokens.Append(whitespaceBeforeProperty);
								whitespaceBeforeProperty = "";
								filteredTokens.Append(propertyName);
																filteredTokens.Append(':');
																filteredTokens.Append(whitespaceAfterColon);
																filteredTokens.Append(propertyValue);
								if(logDEBUG) Logger.Debug(this, "STATE3 CASE }: appending "+ propertyName+":"+propertyValue);
							}
						} else {
							if(logDEBUG) Logger.Debug(this, "No such property name \""+propertyName+"\"");
						}
						propertyName="";
					} else {
						// Whitespace at end
						i = 0;
						for(i=0;i<buffer.Length;i++) {
							char c1 = buffer.JCharAt(i);
							if(c1 == ' ' || c1 == '\f' || c1 == '\t' || c1 == '\r' || c1 == '\n')
								continue;
							break;
						}
						if(logDEBUG) Logger.Debug(this, "Appending whitespace after colon (}): "+buffer.JSubstring(0,i));
						filteredTokens.Append(buffer.JSubstring(0, i));
						buffer.JDelete(0, i);

					}
					ignoreElementsS3 = false;
					if((!ignoreElementsS2) || closeIgnoredS2) {
						filteredTokens.Append(postSpace);
						filteredTokens.Append("}");
						closeIgnoredS2 = false;
						ignoreElementsS2 = false;
					} else
						ignoreElementsS2=false;
					if(!ignoreElementsS1) {
						w.Write(filteredTokens.ToString());
						if(logDEBUG) Logger.Debug(this, "writing filtered tokens: \""+filteredTokens.ToString()+"\"");
					}
					filteredTokens.JSetLength(0);
					whitespaceAfterColon = "";
					if(forPage) {
						forPage = false;
						currentState = STATE1;
					} else {
						currentState=STATE2;
					}
					if(isInline) return;
					buffer.JSetLength(0);
					s2Comma=false;
					if(logDEBUG) Logger.Debug(this, "STATE3 CASE }: "+c);
					break;

				case '{':
					// Correctly tokenise invalid properties including {}, see CSS2 section 4.1.6.
					openBraces++;
					buffer.Append(c);
					if(logDEBUG) Logger.Debug(this, "openBraces now "+openBraces+" in S3");
					break;
				case '"':
				case '\'':
					if(prevc == '\\') {
						// Leave in buffer, encoded.
						buffer.Append(c);
						break;
					}
					buffer.Append(c);
					currentState=STATE3INQUOTE;
					currentQuote=c;
					break;

				default:
					buffer.Append(c);
				if(logDEBUG) Logger.Debug(this, "STATE3 default CASE : "+c);
				break;

				}
				break;

			case STATE3INQUOTE:
				charsetPossible=false;
				if(stopAtDetectedCharset)
					return;
				if(logDEBUG) Logger.Debug(this, "STATE3INQUOTE: "+c);
				switch(c)
				{
				case '"':
					if(currentQuote=='"'&& prevc!='\\')
						currentState=STATE3;
					buffer.Append(c);
					break;
				case '\'':
					if(currentQuote=='\''&& prevc!='\\')
						currentState=STATE3;
					buffer.Append(c);
					break;
				case '\n':
					if(prevc == '\r') {
						break;
					}
					// Otherwise same as \r ...
					goto case '\r';
				case '\r':
				case '\f':
					if(prevc != '\\') {
						ignoreElementsS3 = true;
						currentState = STATE3;
						break;
					} else {
						// Wipe out the \ as well.
						buffer.JSetLength(buffer.Length-1);
						break;
					}
				default:
					buffer.Append(c);
				break;
				}
				break;

			case STATECOMMENT:
				// FIXME sanitize (remove potentially dangerous chars) and preserve comments.
				charsetPossible=false;
				if(stopAtDetectedCharset)
					return;
				switch(c)
				{
				case '/':
					if(prevc=='*')
					{
						currentState=stateBeforeComment;
						c = (char)0;
						if(logDEBUG) Logger.Debug(this, "Exiting the comment state "+currentState);
					}
					break;
				}
				break;
			}
		}

		if(logDEBUG) Logger.Debug(this, "Filtered tokens: \""+filteredTokens+"\"");
		w.Write(filteredTokens.ToString());
		for(int i_1=0;i_1<openBraces;i_1++)
			w.Write('}');

		if(logDEBUG) Logger.Debug(this, "Remaining buffer: \""+buffer+"\"");

		int i_1_1 = 0;
		for(i_1_1=0;i_1_1<buffer.Length;i_1_1++) {
			char c1 = buffer.JCharAt(i_1_1);
			if(c1 == ' ' || c1 == '\f' || c1 == '\t' || c1 == '\r' || c1 == '\n')
				continue;
			break;
		}
		w.Write(buffer.JSubstring(0, i_1_1));
		buffer.JDelete(0, i_1_1);

		while(buffer.ToString().JTrim().JEquals("-->")) {
			w.Write("-->");
			buffer.JDelete(0, 3);
			for(i_1_1=0;i_1_1<buffer.Length;i_1_1++) {
				char c1 = buffer.JCharAt(i_1_1);
				if(c1 == ' ' || c1 == '\f' || c1 == '\t' || c1 == '\r' || c1 == '\n')
					continue;
				break;
			}
			w.Write(buffer.JSubstring(0, i_1_1));
			buffer.JDelete(0, i_1_1);
		}

		// FIXME CSS2.1 section 4.2 "Unexpected end of style sheet".
		// We do NOT auto-close at the end.
		// It might be worth implementing this one day.

	}

	private string Reconstruct(ParsedWord[] words) {
		StringBuilder sb = new StringBuilder();
		bool first = true;
		ParsedWord lastWord = null;
		foreach (ParsedWord word in words) {
			if(lastWord != null && lastWord.postComma)
				sb.Append(',');
			lastWord = word;
			if(!first) sb.Append(" ");
			if(!word.changed) {
				sb.Append(word.original);
				if(logDEBUG) Logger.Debug(this, "Adding word (original): \""+word.original+"\"");
			} else {
				sb.Append(word.Encode(false)); // FIXME check if charset is full unicode, if so pass true
				if(logDEBUG) Logger.Debug(this, "Adding word (new): \""+word.Encode(false)+"\"");
			}
			first = false;
		}
		if(logDEBUG) Logger.Debug(this, "Reconstructed: \""+sb.ToString()+"\"");
		return sb.ToString();
	}


	private bool ChangedAnything(ParsedWord[] words) {
		foreach (ParsedWord word in words) {
			if(word.changed) return true;
		}
		return false;
	}


	private List<string> CommaListFromIdentifiers(ParsedWord[] strparts, int offset) {
		List<string> medias = new List<string>(strparts.Length-1);
		if(strparts.Length <= offset) {
			// Nothing to munch
		} else if(strparts.Length == offset+1 && strparts[1] is ParsedIdentifier) {
			medias.JAdd(((ParsedIdentifier)strparts[1]).GetDecoded());
		} else {
			bool first = true;
			foreach (ParsedWord word in strparts) {
				if(first) {
					first = false;
					continue;
				}
				if(word is ParsedIdentifier) {
					medias.JAdd(((ParsedIdentifier)word).GetDecoded());
				} else if(word is SimpleParsedWord) {
					string data = ((SimpleParsedWord)word).original;
					string[] split = FilterUtils.RemoveWhiteSpace(data.JSplit(","),false);
										medias.JAddAll(JavaArrays.AsList(split));
				} else return null;
			}
		}
		return medias;
	}

	internal abstract class ParsedWord {

		internal string original;
		/** Has decoded changed? If not we can use the original. */
		protected internal bool changed;
		public bool postComma;

		public ParsedWord(string original, bool changed) {
			this.original = original;
			this.changed = changed;
		}

		public string Encode(bool unicode) {
			if(!changed)
				return original;
			else {
				StringBuilder @out = new StringBuilder();
				InnerEncode(unicode, @out);
				return @out.ToString();
			}
		}

				/*@Override*/ public override string ToString() {
			return base.ToString()+":\""+original+"\"";
		}

		protected internal abstract void InnerEncode(bool unicode, StringBuilder @out);

	}

	/** Note that this does not represent functionThingy's.
	 * counter() for example can contain a string, it is difficult to
	 * determine whether to encode strings if we don't know they are strings!
	 * This only handles keywords and strings.
	 */
	internal abstract class BaseParsedWord : ParsedWord {
		private string decoded;

		/**
		 * @param original
		 * @param decoded
		 * @param changed Set this to true if we don't like the original
		 * encoding and have changed something during decode.
		 */
		internal BaseParsedWord(string original, string decoded, bool changed) : base(original, changed) {
			this.decoded = decoded;
		}

		protected internal override void InnerEncode(bool unicode, StringBuilder @out) {
			char prevc = (char)0;
			char c = (char)0;
			for(int i=0;i<decoded.Length;i++) {
				prevc = c;
				c = decoded.JCharAt(i);
				if(!MustEncode(c, i, prevc, unicode)) {
					@out.Append(c);
				} else {
					EncodeChar(c, @out);
				}
			}
		}

		protected internal abstract bool MustEncode(char c, int i, char prevc, bool unicode);

		private void EncodeChar(char c, StringBuilder sb) {
			string s = JavaNum.ToHexString(c);
			sb.Append('\\');
			if(s.Length == 6)
				sb.Append(s);
			else if(s.Length > 6)
				throw new InvalidOperationException();
			else {
				int x = 6 - s.Length;
				for(int i=0;i<x;i++)
					sb.Append('0');
				sb.Append(s);
			}
		}

		public string GetDecoded() {
			return decoded;
		}

		public void SetNewValue(string s) {
			this.changed = true;
			this.decoded = s;
		}

	}

	internal class ParsedIdentifier : BaseParsedWord {

		internal ParsedIdentifier(string original, string decoded, bool changed) : base(original, decoded, changed) {
		}

		protected internal override bool MustEncode(char c, int i, char prevc, bool unicode) {
			// It is an identifier.
			if((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
					(c >= '0' && c <= '9') || c == '-' || c == '_'
						|| (c >= (char)0x00A1 && unicode)) {
				// Cannot start with a digit or a hyphen followed by a digit.
				if(!((i == 0 && (c >= '0' && c <= '9')) ||
						(i == 1 && prevc == '-' &&
								(c >= '0' && c <= '9'))))
					return false;
			}
			return true;
		}

	}

	internal class ParsedString : BaseParsedWord {

		internal ParsedString(string original, string decoded, bool changed, char stringChar) : base(original, decoded, changed) {
			this.stringChar = stringChar;
		}

		/** Is the word quoted? If true, the word is completely enclosed
		 * by the given string character (either ' or "), which are not
		 * included in the decoded string. */
		internal char stringChar;

		protected internal override bool MustEncode(char c, int i, char prevc, bool unicode) {
			// It is a string.
			// Anything is allowed in a string...
			if(c == '\r' || c == '\n' || c == '\f')
				// Except newlines.
				return true;
			else if(c == stringChar)
				// And the quote itself.
				return true;
			else if(c < 32 || (c >= (char)0x0080 && !unicode))
				// And control chars, and anything outside Basic Latin (unless we know the output charset is unicode-complete).
				return true;
			return false;
		}

				protected internal override void InnerEncode(bool unicode, StringBuilder @out) {
			@out.Append(stringChar);
			base.InnerEncode(unicode, @out);
			@out.Append(stringChar);
		}

	}

	internal class ParsedURL : ParsedString {

		internal ParsedURL(string original, string decoded, bool changed, char stringChar) : base(original, decoded, changed || stringChar == 0, stringChar == 0 ? '"' : stringChar) {
		}

				protected internal override void InnerEncode(bool unicode, StringBuilder @out) {
			@out.Append("url(");
			base.InnerEncode(unicode, @out);
			@out.Append(')');
		}

		public void SetNewURL(string s) {
			base.SetNewValue(s);
		}

	}

	internal class ParsedAttr : ParsedIdentifier {

		internal ParsedAttr(string original, string decoded, bool changed) : base(original, decoded, changed) {
		}

				protected internal override void InnerEncode(bool unicode, StringBuilder @out) {
			@out.Append("attr(");
			base.InnerEncode(unicode, @out);
			@out.Append(')');
		}

	}

	/** Simple parsed word, doesn't need encoding, won't be changed. Used
	 * for lengths, percentages, angles, etc. All characters must be safe
	 * and non-problematic. This is used for everything from lengths and
	 * percentages to rgb(...) with spaces in it. Anything we don't
	 * understand gets a SimpleParsedWord.
	 * */
	internal class SimpleParsedWord : ParsedWord {

		public SimpleParsedWord(string original) : base(original, false) {
		}

		protected internal override void InnerEncode(bool unicode, StringBuilder @out) {
			@out.Append(original);
		}

	}

	/** Counters need special handling, partly because they contain
	 * attributes and strings. */
	internal class ParsedCounter : ParsedWord {
		public ParsedCounter(string original, ParsedIdentifier identifier, ParsedIdentifier listType, ParsedString separatorString) : base(original, true) {
			this.identifier = identifier;
			this.listType = listType;
			this.separatorString = separatorString;
		}

		private readonly ParsedIdentifier identifier;
		internal readonly ParsedIdentifier listType;
		internal readonly ParsedString separatorString;

		protected internal override void InnerEncode(bool unicode, StringBuilder @out) {
			if(separatorString != null)
				@out.Append("counters(");
			else
				@out.Append("counter(");
			identifier.InnerEncode(unicode, @out);
			if(separatorString != null) {
				@out.Append(", ");
				separatorString.InnerEncode(unicode, @out);
			}
			if(listType != null) {
				@out.Append(", ");
				listType.InnerEncode(unicode, @out);
			}
			@out.Append(')');
			if(postComma) @out.Append(',');
		}

		protected internal bool AddComma() {
			return false;
		}

	}

	/** Split up a string, taking into account CSS rules for escaping,
	 * strings, identifiers.
	 * @param str1
	 * @return
	 */
	private static ParsedWord[] Split(string input, bool allowCommaDelimiters) {
		if(logDEBUG) Logger.Debug(typeof(CSSTokenizerFilter), "Splitting \""+input+"\" allowCommaDelimiters="+allowCommaDelimiters);
		List<ParsedWord> words = new List<ParsedWord>();
		ParsedWord lastWord = null;
		char c = (char)0;
		// ", ' or 0 (not in string)
		char stringchar = (char)0;
		bool escaping = false;
		/** Eat the next linefeed due to an escape closing. We turned the
		 * \r into a space, so we just ignore the \n. */
		bool eatLF = false;
		/** The original token */
		StringBuilder origToken = new StringBuilder(input.Length);
		/** The decoded token */
		StringBuilder decodedToken = new StringBuilder(input.Length);
		/** We don't like the original token, it bends the spec in unacceptable ways */
		bool dontLikeOrigToken = false;
		StringBuilder escape = new StringBuilder(6);
		bool couldBeIdentifier = true;
		bool addComma = false;
		// Brackets prevent tokenisation, see e.g. rgb().
		int bracketCount = 0;
		for(int i=0;i<input.Length;i++) {
			c = input.JCharAt(i);
			if(stringchar == 0) {
				if(eatLF && c == '\n') {
					eatLF = false;
					continue;
				} else
					eatLF = false;
				// Not in a string
				if(!escaping) {
					if((" \t\r\n\f".JIndexOf(c) != -1 || (allowCommaDelimiters && c == ',')) && bracketCount == 0) {
						if(c == ',') {
							if(decodedToken.Length == 0) {
								if(lastWord == null) {
									if(logDEBUG) Logger.Debug(typeof(CSSTokenizerFilter), "Extra comma before first element in \""+input+"\" i="+i);
									return null;
								} else if(lastWord.postComma) {
									if(logDEBUG) Logger.Debug(typeof(CSSTokenizerFilter), "Extra comma after element "+lastWord+" in \""+input+"\" i="+i);
									// Allow it, delete it.
									lastWord.changed = true;
								} else
									lastWord.postComma = true;
							// Comma is not added to the buffer, so this works even for element , element
							} else {
								if(addComma) {
									if(logDEBUG) Logger.Debug(typeof(CSSTokenizerFilter), "Extra comma after a comma in \""+input+"\" i="+i);
									return null;
								}
								addComma = true;
							}
						}
						// Legal CSS whitespace
						if(decodedToken.Length > 0) {
							ParsedWord word = ParseToken(origToken, decodedToken, dontLikeOrigToken, couldBeIdentifier);
							if(logDEBUG) Logger.Debug(typeof(CSSTokenizerFilter), "Token: orig: \""+origToken.ToString()+"\" decoded: \""+decodedToken.ToString()+"\" dontLike="+dontLikeOrigToken+" couldBeIdentifier="+couldBeIdentifier+" parsed "+word);
							if(word == null) return null;
							if(addComma) {
								word.postComma = true;
								addComma = false;
							}
							words.JAdd(word);
							origToken.JSetLength(0);
							decodedToken.JSetLength(0);
							dontLikeOrigToken = false;
							couldBeIdentifier = true;
							lastWord = word;
						} // Else ignore.
					} else if(c == '\"') {
						stringchar = c;
						origToken.Append(c);
						decodedToken.Append(c);
						couldBeIdentifier = false;
					} else if(c == '\'') {
						stringchar = c;
						origToken.Append(c);
						decodedToken.Append(c);
						couldBeIdentifier = false;
					} else if(c == '\\') {
						origToken.Append(c);
						escape.JSetLength(0);
						escaping = true;
					} else if(c == '(') {
						bracketCount++;
						origToken.Append(c);
						decodedToken.Append(c);
						couldBeIdentifier = false;
					} else if(c == ')') {
						bracketCount--;
						if(bracketCount < 0)
							return null;
						origToken.Append(c);
						decodedToken.Append(c);
						couldBeIdentifier = false;
					} else {
						if(couldBeIdentifier) {
							if(!((c >= '0' && c <= '9' && origToken.Length > 0) || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '-' || c == '_' || c >= 0xA1))
								couldBeIdentifier = false;
							if(origToken.Length == 1 && origToken.JCharAt(0) == '-' && (c >= '0' && c <= '9'))
								couldBeIdentifier = false;
						}
						origToken.Append(c);
						decodedToken.Append(c);
					}
				} else if(escaping && escape.Length == 0) {
					if(c == '\"' || c == '\'') {
						escaping = false;
						origToken.Append(c);
						decodedToken.Append(c);
					} else if((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')) {
						escape.Append(c);
					} else if(c == '\n' || c == '\r' || c == '\f') {
						// Newline. Can only be escaped in a string.
						// Not valid so return null.
						return null;
					} else {
						escaping = false;
						origToken.Append(c);
						decodedToken.Append(c);
					}
				} else /*if(escaping && escape.length() != 0)*/ {
					if((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')) {
						escape.Append(c);
						if(escape.Length == 6) {
							origToken.Append(escape);
							decodedToken.Append((char)JavaNum.ParseInt(escape.ToString(), 16));
							escape.JSetLength(0);
							escaping = false;
						}
					} else if(" \t\r\n\f".JIndexOf(c) != -1) {
						// Whitespace other than CR terminates the escape without any further significance.
						origToken.Append(escape);
						decodedToken.Append((char)JavaNum.ParseInt(escape.ToString(), 16));
						// Convert it to standard whitespace to avoid any complications.
						origToken.Append(" ");
						escape.JSetLength(0);
						escaping = false;
						// \r terminates the escape but might be followed by a \n
						if(c == '\r')
							eatLF = true;
					} else {
						// Already started the escape, anything other than a hex digit or whitespace is invalid.
						return null;
					}
				}
			} else {
				// We are in a string.

				if(eatLF && c == '\n') {
					// Slightly different meaning here.
					// Here we do want to include it in the string.
					eatLF = false;
					origToken.Append(c);
					// Don't add to decoded because it is invisible along with the preceding \
					continue;
				} else
					eatLF = false;

				if(c == stringchar && !escaping) {
					origToken.Append(c);
					decodedToken.Append(c);
					stringchar = (char)0;
				} else if(c == '\f' || c == '\r' || c == '\n' && !escaping) {
					// Invalid end of line in string.
					// The whole construct is invalid.
					// That is, usually everything up to the next semicolon.
					return null;
				} else if(c == '\\' && !escaping) {
					escaping = true;
					escape.JSetLength(0);
					origToken.Append(c);
				} else if(escaping && escape.Length == 0) {
					if(c == '\"' || c == '\'') {
						escaping = false;
						origToken.Append(c);
						decodedToken.Append(c);
					} else if((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')) {
						escape.Append(c);
					} else if(c == '\r' || c == '\n' || c == '\f') {
						// In a string, an escaped newline is equal to nothing.
						origToken.Append(c);
						// Do not add to decodedToken because both the \ and the \n are ignored.
						// Eat the \n if necessary (copy it to the origToken but not the decodedToken)
						if(c == '\r') eatLF = true;
					} else {
						origToken.Append(c);
						decodedToken.Append(c);
						// Escape one character.
						escaping = false;
					}
				} else if(escaping/* && escape.length() > 0*/) {
					if((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')) {
						escape.Append(c);
						if(escape.Length == 6) {
							origToken.Append(escape);
							decodedToken.Append((char)JavaNum.ParseInt(escape.ToString(), 16));
							escape.JSetLength(0);
							escaping = false;
						}
					} else if(" \t\r\n\f".JIndexOf(c) != -1) {
						// Whitespace other than CR terminates the escape without any further significance.
						origToken.Append(escape);
						decodedToken.Append((char)JavaNum.ParseInt(escape.ToString(), 16));
						escape.JSetLength(0);
						escaping = false;
						// \r terminates the escape but might be followed by a \n
						if(c == '\r') {
							eatLF = true;
							// Messy...
							dontLikeOrigToken = true;
						}
					} else {
						// Already started the escape, anything other than a hex digit or whitespace is invalid.
						return null;
					}
				} else { // escaping = false
					origToken.Append(c);
					decodedToken.Append(c);
				}
			}

		}
		if(escaping && escape.Length > 0) {
			origToken.Append(escape);
			decodedToken.Append((char)JavaNum.ParseInt(escape.ToString(), 16));
		} else if(escaping) {
			// Newline rule?
			dontLikeOrigToken = true;
		}
		if(origToken.Length > 0) {
			if(logDEBUG) Logger.Debug(typeof(CSSTokenizerFilter), "Token: orig: \""+origToken.ToString()+"\" decoded: \""+decodedToken.ToString()+"\" dontLike="+dontLikeOrigToken+" couldBeIdentifier="+couldBeIdentifier);
			ParsedWord word = ParseToken(origToken, decodedToken, dontLikeOrigToken, couldBeIdentifier);
			if(word == null) return null;
			words.JAdd(word);
		}
		return words.ToArray();
	}


	private static ParsedWord ParseToken(StringBuilder origToken, StringBuilder decodedToken, bool dontLikeOrigToken, bool couldBeIdentifier) {
		if(origToken.Length > 2) {
			char c = origToken.JCharAt(0);
			if(c == '\'' || c == '\"') {
				char d = origToken.JCharAt(origToken.Length-1);
				if(c == d) {
					// The word is a string.
					decodedToken.JSetLength(decodedToken.Length-1);
					decodedToken.JDeleteCharAt(0);
					return new ParsedString(origToken.ToString(), decodedToken.ToString(), dontLikeOrigToken, c);
				} else {
					if(d != ',') {
						// No whitespace after a string...
						return null;
					} else return new SimpleParsedWord(origToken.ToString());
				}
			}
		}

		string s = origToken.ToString();
		if(couldBeIdentifier)
			return new ParsedIdentifier(s, decodedToken.ToString(), dontLikeOrigToken);

		string sl = s.JToLowerCase();
		if(sl.JStartsWith("url(")) {
			if(s.JEndsWith(")")) {
				decodedToken.JDelete(0, 4);
				decodedToken.JSetLength(decodedToken.Length-1);
				if(logDEBUG) Logger.Debug(typeof(CSSTokenizerFilter), "stripped: "+decodedToken);

				// Trim whitespace from both ends

				string strippedOrig = s.JSubstring(4, s.Length-1);
				int i;
				for(i=0;i<strippedOrig.Length;i++) {
					char c = strippedOrig.JCharAt(i);
					if(!(c == ' ' || c == '\t')) break;
				}
				decodedToken.JDelete(0, i);
				strippedOrig = strippedOrig.JSubstring(i);
				for(i=strippedOrig.Length-1;i>=0;i--) {
					char c = strippedOrig.JCharAt(i);
					if(!(c == ' ' || c == '\t')) break;
					if(i > 0 && strippedOrig.JCharAt(i-1) == '\\') break;
				}
				decodedToken.JSetLength(decodedToken.Length-(strippedOrig.Length-i-1));
				strippedOrig = strippedOrig.JSubstring(0, i+1);

				if(logDEBUG) Logger.Debug(typeof(CSSTokenizerFilter), "whitespace stripped: "+strippedOrig+" decoded "+decodedToken);

				if(strippedOrig.JIsEmpty()) return null;

				if(strippedOrig.Length > 2) {
					char c = strippedOrig.JCharAt(0);
					if(c == '\'' || c == '\"') {
						char d = strippedOrig.JCharAt(strippedOrig.Length-1);
						if(c == d) {
							// The word is a string.
							decodedToken.JSetLength(decodedToken.Length-1);
							decodedToken.JDeleteCharAt(0);
							if(logDEBUG) Logger.Debug(typeof(CSSTokenizerFilter), "creating url(): orig=\""+origToken.ToString()+"\" decoded=\""+decodedToken.ToString()+"\"");
							return new ParsedURL(origToken.ToString(), decodedToken.ToString(), dontLikeOrigToken, c);
						} else
							return null;
					}
				}
				return new ParsedURL(origToken.ToString(), decodedToken.ToString(), dontLikeOrigToken, (char)0);
			} else return null;
		}

		if(sl.JStartsWith("attr(")) {
			if(s.JEndsWith(")")) {
				decodedToken.JDelete(0, 5);
				decodedToken.JSetLength(decodedToken.Length-1);

				// Trim whitespace from both ends

				string strippedOrig = s.JSubstring(4, s.Length-1);
				int i;
				for(i=0;i<strippedOrig.Length;i++) {
					char c = strippedOrig.JCharAt(i);
					if(!(c == ' ' || c == '\t')) break;
				}
				decodedToken.JDelete(0, i);
				strippedOrig = strippedOrig.JSubstring(i);
				for(i=strippedOrig.Length-1;i>=0;i--) {
					char c = strippedOrig.JCharAt(i);
					if(!(c == ' ' || c == '\t')) break;
					if(i > 0 && strippedOrig.JCharAt(i-1) == '\\') break;
				}
				decodedToken.JSetLength(decodedToken.Length-(strippedOrig.Length-i-1));
				strippedOrig = strippedOrig.JSubstring(0, i+1);

				if(strippedOrig.JIsEmpty()) return null;

				return new ParsedAttr(origToken.ToString(), decodedToken.ToString(), dontLikeOrigToken);
			} else return null;
		}

		bool plural = false;
		if(sl.JStartsWith("counter(") || (plural = sl.JStartsWith("counters("))) {
			if(s.JEndsWith(")")) {
				int len = plural ? "counters(".Length : "counter(".Length;
				decodedToken.JDelete(0, len);
				decodedToken.JSetLength(decodedToken.Length-1);

				// Trim whitespace from both ends

				string strippedOrig = s.JSubstring(len, s.Length-1);
				int i;
				for(i=0;i<strippedOrig.Length;i++) {
					char c = strippedOrig.JCharAt(i);
					if(!(c == ' ' || c == '\t')) break;
				}
				decodedToken.JDelete(0, i);
				strippedOrig = strippedOrig.JSubstring(i);
				for(i=strippedOrig.Length-1;i>=0;i--) {
					char c = strippedOrig.JCharAt(i);
					if(!(c == ' ' || c == '\t')) break;
					if(i > 0 && strippedOrig.JCharAt(i-1) == '\\') break;
				}
				decodedToken.JSetLength(decodedToken.Length-(strippedOrig.Length-i-1));
				strippedOrig = strippedOrig.JSubstring(0, i+1);

				if(strippedOrig.JIsEmpty()) return null;

				string[] split = FilterUtils.RemoveWhiteSpace(strippedOrig.JSplit(","),false);
				if(split.Length == 0 || (plural && split.Length > 3) || ((!plural) && split.Length > 2) || (plural && split.Length < 2))
					return null;

				ParsedIdentifier ident = MakeParsedIdentifier(split[0]);
				if(ident == null) return null;
				ParsedString separator = null;
				ParsedIdentifier listType = null;
				if(plural) {
					separator = MakeParsedString(split[1]);
					if(separator == null) return null;
				}
				if(((!plural) && split.Length == 2) || (plural && split.Length == 3)) {
					listType = MakeParsedIdentifier(split[split.Length-1]);
					if(listType == null) return null;
				}
				return new ParsedCounter(origToken.ToString(), ident, listType, separator);
			} else return null;
		}

		return new SimpleParsedWord(origToken.ToString());
	}

	private static ParsedIdentifier MakeParsedIdentifier(string @string) {
		ParsedWord[] words = Split(@string,false);
		if(words == null) return null;
		if(words.Length != 1) return null;
		if(!(words[0] is ParsedIdentifier)) return null;
		return (ParsedIdentifier)words[0];
	}

	private static ParsedString MakeParsedString(string @string) {
		ParsedWord[] words = Split(@string,false);
		if(words == null) return null;
		if(words.Length != 1) return null;
		if(!(words[0] is ParsedString)) return null;
		return (ParsedString)words[0];
	}

	/*
	 * Basic class to verify value for a CSS Property. This class can verify values which are
	 * Integer,Real,Percentage, <Length>, <Angle>, <Color>, <URI>, <Shape> and so on.
	 * parserExpression is used for verifying regular expression for Property value
	 * e.g. [ <color> | transparent]{1,4}.
	 */
	internal class CSSPropertyVerifier
	{
		public readonly bool onlyValueVerifier;
		public readonly bool allowCommaDelimiters;

		public readonly ISet<string> allowedValues; //immutable HashSet for all String constants that this CSS property can assume like "auto"
												// Defaulting Keywords ("initial", "inherit", "unset", "revert", "revert-layer") are always accepted
		public readonly ISet<string> allowedMedia; // immutable HashSet for all valid Media for this CSS property.

		/*
		 * in, re etc stands for different code strings using which these boolean values can be set in
		 * constructor like passing in,re would set isInteger and isReal.
		 */
		public readonly bool isInteger;    //in
		public readonly bool isReal;       //re
		public readonly bool isPercentage; //pe
		public readonly bool isLength;     //le
		public readonly bool isAngle;      //an
		public readonly bool isColor;      //co
		public readonly bool isURI;        //ur
		public readonly bool isIDSelector; //se
		public readonly bool isShape;      //sh
		public readonly bool isString;     //st
		public readonly bool isCounter;    //co
		public readonly bool isIdentifier; //id
		public readonly bool isTime;       //ti
		public readonly bool isFrequency;  //fr
		public readonly bool isTransform;  //tr

		private readonly IList<string> parserExpressions;

		internal CSSPropertyVerifier(bool allowCommaDelimiters) : this(null, null, null, null, false, allowCommaDelimiters) {
		}

		internal CSSPropertyVerifier(ICollection<string> allowedValues,
							ICollection<string> allowedMedia) : this(allowedValues, allowedMedia, null, null) {
		}

		internal CSSPropertyVerifier(ICollection<string> allowedValues,
							ICollection<string> allowedMedia,
							ICollection<string> possibleValues) : this(allowedValues, allowedMedia, possibleValues, null) {
		}

		internal CSSPropertyVerifier(ICollection<string> allowedValues,
							ICollection<string> possibleValues,
							ICollection<string> parseExpression,
							ICollection<string> allowedMedia,
							bool onlyValueVerifier) : this(allowedValues, allowedMedia, possibleValues, parseExpression, onlyValueVerifier, false) {
		}

		internal CSSPropertyVerifier(ICollection<string> allowedValues,
							ICollection<string> allowedMedia,
							ICollection<string> possibleValues,
							ICollection<string> parseExpression) : this(allowedValues, allowedMedia, possibleValues, parseExpression, false, false) {
		}

		internal CSSPropertyVerifier(ICollection<string> allowedValues,
							ICollection<string> allowedMedia,
							ICollection<string> possibleValues,
							ICollection<string> parseExpression,
							bool onlyValueVerifier,
							bool allowCommaDelimiters)
		{
			this.onlyValueVerifier = onlyValueVerifier;
			this.allowCommaDelimiters = allowCommaDelimiters;

			bool isInteger, isReal, isPercentage, isLength, isAngle, isColor,
				isIDSelector, isURI, isShape, isString, isCounter, isIdentifier,
				isTime, isFrequency, isTransform;
			isInteger = isReal = isPercentage = isLength = isAngle = isColor = isURI
				= isShape = isString = isCounter = isIdentifier = isTime = isIDSelector
				= isFrequency = isTransform = false;
			if(possibleValues != null) {
				foreach (string possibleValue in possibleValues) {
					if("in".JEquals(possibleValue))
						isInteger=true; //in
					else if("re".JEquals(possibleValue))
						isReal=true;	//re
					else if("pe".JEquals(possibleValue))
						isPercentage=true;	//pe
					else if("le".JEquals(possibleValue))
						isLength=true;	//le
					else if("an".JEquals(possibleValue))
						isAngle=true;	//an
					else if("co".JEquals(possibleValue))
						isColor=true; //co
					else if("ur".JEquals(possibleValue))
						isURI=true;	//ur
					else if ("se".JEquals(possibleValue)) {
						isIDSelector = true; //se
					}
					else if("sh".JEquals(possibleValue))
						isShape=true;	//sh
					else if("st".JEquals(possibleValue))
						isString=true;//st
					else if("co".JEquals(possibleValue))
						isCounter=true; //co
					else if("id".JEquals(possibleValue))
						isIdentifier=true; //id
					else if("ti".JEquals(possibleValue))
						isTime=true; //ti
					else if("fr".JEquals(possibleValue))
						isFrequency=true; //fr
					else if("tr".JEquals(possibleValue))
						isTransform=true; //tr
				}
			}
			this.isInteger = isInteger;
			this.isReal = isReal;
			this.isPercentage = isPercentage;
			this.isLength = isLength;
			this.isAngle = isAngle;
			this.isColor = isColor;
			this.isURI = isURI;
			this.isIDSelector = isIDSelector;
			this.isShape = isShape;
			this.isString = isString;
			this.isCounter = isCounter;
			this.isIdentifier = isIdentifier;
			this.isTime = isTime;
			this.isFrequency = isFrequency;
			this.isTransform = isTransform;

			if (allowedValues != null) {
				this.allowedValues = JavaArrays.Unmodifiable(new HashSet<string>(allowedValues));
			} else {
				this.allowedValues = null;
			}

			if (allowedMedia != null) {
				this.allowedMedia = JavaArrays.Unmodifiable(new HashSet<string>(allowedMedia));
			} else {
				this.allowedMedia = null;
			}

			if (parseExpression != null) {
				this.parserExpressions = JavaArrays.UnmodifiableList(new List<string>(parseExpression));
			} else {
				this.parserExpressions = new List<string>();
			}
		}

		public static bool IsIntegerChecker(string value)
		{
			try{
				JavaNum.ParseInt(value); //CSS Property has a valid integer.
				return true;
			}
			catch(Exception e) {return false; }

		}


		public static bool IsRealChecker(string value)
		{
			try
			{
				JavaNum.ParseFloat(value); //Valid float
				return true;
			}
			catch(Exception e){return false; }
		}

		public static bool IsValidURI(ParsedURL word, IFilterCallback cb)
		{
			string w = CSSTokenizerFilter.RemoveOuterQuotes(word.GetDecoded());
			//if(debug) Logger.debug(this, "CSSPropertyVerifier isVaildURI called cb="+cb);
			try
			{
				//if(debug) Logger.debug(this, "CSSPropertyVerifier isVaildURI "+cb.processURI(URI, null));
				string s = cb.ProcessURI(w, null);
				if(s == null || s.JIsEmpty()) return false;
				if(s.JEquals(w)) return true;
				if(logDEBUG) Logger.Debug(typeof(CSSTokenizerFilter), "New url: \""+s+"\" from \""+w+"\"");
				word.SetNewURL(s);
				return true;
			}
			catch(CommentException e)
			{
				//if(debug) Logger.debug(this, "CSSPropertyVerifier isVaildURI Exception"+e.toString());
				return false;
			}

		}

		public bool CheckValidity(ParsedWord[] words, IFilterCallback cb)
		{
			return this.CheckValidity(null,null, words, cb);
		}

		public bool CheckValidity(ParsedWord word, IFilterCallback cb)
		{
			return this.CheckValidity(null,null, new ParsedWord[] { word }, cb);
		}

		// Verifies whether this CSS property can have a value under given media and HTML elements
		public virtual bool CheckValidity(string[] media,string[] elements,ParsedWord[] words, IFilterCallback cb)
		{

			if(logDEBUG) Logger.Debug(this, "checkValidity for "+ToString(words)+" for "+this);
			if(!onlyValueVerifier)
			{
				if(allowedMedia!=null) {
					bool allowed = false;
					foreach (string m in media)
						if(allowedMedia.JContains(m)) {
							allowed = true;
							break;
						}
					if(!allowed) {
						if(logDEBUG) Logger.Debug(this, "checkValidity Media of the element is not allowed.Media="+Fields.CommaList(media)+" allowed Media="+allowedMedia.ToString());

						return false;
					}
				}
				// CONFORMANCE: ELEMENT CHECKING DISABLED:
				// We do NOT check whether a property is allowed for a specific element.
				// According to the spec, all properties are defined for all elements,
				// and in many cases they will be set on one element to which they do
				// not apply, and then be inherited to other elements for which they do apply.
				// FOR EXAMPLE, IN THE SPEC:
				// 17.6.1.1 empty-cells Applies to: 'table-cell' elements
				// In 17.2, 'table-cell' is explicitly defined:
				// table-cell (In HTML: TD, TH)		Specifies that an element represents a table cell.
				// Yet the example for empty-cells is:
				// The following rule causes borders and backgrounds to be drawn around all cells:
				// table { empty-cells: show }
				// Hence it is not appropriate to check which property is valid for which element.

				// In security terms, there is no danger in allowing every property on every element.
			}

			if(words.Length == 1) {

			if(words[0] is ParsedIdentifier) {
				string lowerCaseWord = ((ParsedIdentifier)words[0]).original.JToLowerCase();
				if (allowedValues != null && allowedValues.JContains(lowerCaseWord)) {
					// CSS Property has one of the explicitly defined values
					return true;
				}
				if (lowerCaseWord.JEquals("initial") || lowerCaseWord.JEquals("inherit") || lowerCaseWord.JEquals("unset") || lowerCaseWord.JEquals("revert") || lowerCaseWord.JEquals("revert-layer")) {
					// CSS Property is one of the Defaulting Keywords (http://www.w3.org/TR/css3-cascade/#defaulting-keywords)
					return true;
				}
			}


			if(words[0] is SimpleParsedWord) {

				string word = ((SimpleParsedWord)words[0]).original;

				// Numeric explicitly defined value is possible
				if(allowedValues != null && allowedValues.JContains(word))
					return true;

				// These are all numeric so they will have parsed as a SimpleParsedWord.

				if(isInteger && IsIntegerChecker(word))
				{
					return true;
				}

				if(isReal && IsRealChecker(word))
				{
					return true;
				}

				if(isPercentage && FilterUtils.IsPercentage(word)) //Valid percentage X%
				{
					return true;
				}

				if(isLength && FilterUtils.IsLength(word,false)) //Valid unit Vxx where xx is unit or V
				{
					return true;
				}

				if(isAngle && FilterUtils.IsAngle(word))
				{
					return true;
				}
				// This is not numeric but will still have parsed as a SimpleParsedWord, as it either starts with a # or has brackets in.
				if(isColor)
				{
					if(FilterUtils.IsColor(word))
						return true;
				}

				if(isShape)
				{
					if(FilterUtils.IsValidCSSShape(word))
						return true;
				}

				if(isFrequency)
				{
					if(FilterUtils.IsFrequency(word))
						return true;
				}

				if(isTime) {
					if(FilterUtils.IsTime(word))
						return true;
				}

				if(isTransform) {
					if(FilterUtils.IsCSSTransform(word))
						return true;
				}
			}

			if(words[0] is ParsedIdentifier) {
				string value = ((ParsedIdentifier)words[0]).original;
				if(isColor && FilterUtils.IsColor(value)) {
					return true;
				}
				if(isLength && (value.JEqualsIgnoreCase("min-content") || value.JEqualsIgnoreCase("max-content") || value.JEqualsIgnoreCase("fit-content"))) {
					//TODO: support fit-content(20em)
					return true;
				}
			}
			if(isURI && words[0] is ParsedURL)

			{
				return IsValidURI((ParsedURL)words[0], cb);
			}

			if(isIdentifier && words[0] is ParsedIdentifier)
			{
				return true;
			}

			if (isIDSelector) {
				// In accordance with spec for e.g. nav-*, we only allow ID selectors.
				// See http://www.w3.org/TR/css3-ui/
				// REDFLAG If we allow more general selectors (which some browsers may accept) we
				// have two new problems:
				// 1) They may occupy more than one word, which greatly complicates parsing here,
				// 2) We should sanitize the selectors, not just pass them on. Which in turn may
				// cause them to take up more than one word!
				string result = HTMLelementVerifier(words[0].original, true);
				if (!(result == null || result.JIsEmpty())) {
					return true;
				}
			}

			if(isString && words[0] is ParsedString)
			{
				if(ElementInfo.ALLOW_ALL_VALID_STRINGS || ElementInfo.IsValidStringDecoded(((ParsedString)words[0]).GetDecoded()))
					return true;
				else
					return false;
			}

			}

			/*
			 * Parser expressions
			 * Original syntax: http://www.w3.org/TR/CSS2/about.html#value-defs
			 * We encode it a bit differently...
			 * 1 || 2 => 1a2
			 * [1][2] =>1 2
			 * 1 && 2 => 1b2
			 * 1<1,4> => 1<1,4>
			 * 1* => 1<0,65536>
			 * 1? => 1?
			 *
			 * Note that we do not (correctly) implement operator precedence. Brackets must be
			 * implemented using auxiliary expression verifiers. && and || may only join numbered
			 * expressions. There is no support for the single bar, again we use multiple
			 * alternative numbered patterns for this.
			 */
			/*
			 * For each parserExpression, recursiveParserExpressionVerifier() would be called with parserExpression and value.
			 */
			foreach (string parserExpression in parserExpressions)
			{
				bool result=RecursiveParserExpressionVerifier(parserExpression,words,cb);

				if(result)
					return true;
			}
			return false;
		}
		/* parserExpression string would be interpreted as 1 || 2 => 1a2 here 1a2 would be written to parse 1 || 2 where 1 and 2 are auxilaryVerifiers[1] and auxilaryVerifiers[2] respectively i.e. indices in auxilaryVerifiers
		 * [1][2] => 1 2
		 * 1<1,4> => 1<1,4>
		 * 1* => 1<0,65536>
		 * 1? => 1?
		 * 1+ => 1<1,65536>
		 * 1&&2 => 1b2	 (see doubleAmpersandVerifier())
		 * Additional expressions that can be passed to the function
		 * 1 2 => both 1 and 2 should return true where 1 and 2 are again indices in auxiliaryVerifier array.
		 * [a,b]=> give at least a tokens and at the most b tokens(part of values) to this block of expression.
		 * e.g. 1[2,3] and the value is "hello world program" then object 1 would be tested with "hello world"
		 * and "hello world program".
		 * The main logic of this function is find a set of values for different part of the ParserExpression so that each part returns true.
		 * e.g. Suppose the expression is
		 * (1 || 2) 3
		 * where object 1 can consume upto 2 tokens, 2 can consume upto 2 tokens and 3 would consume one and only one token.
		 * This expression would be encoded as
		 * "1a2" for 1 || 2 Using this, third object would be created say 4 e.g. 4="1a2"
		 * Now the main object would be given the parserExpression as
		 * "4<0,4> 3"
		 * This function would call
		 * 4 with 0 tokens and 3 with the remaining
		 * 4 with 1 tokens and 3 with the remaining
		 * and so on.
		 * If all combinations are failed then it would return false. If any combination gives true value
		 * then return value would be true.
		 */
		public bool RecursiveParserExpressionVerifier(string expression,ParsedWord[] words, IFilterCallback cb)
		{
			if(logDEBUG) Logger.Debug(this, "1recursiveParserExpressionVerifier called: with "+expression+" "+ToString(words));
			if((expression==null || (expression.JTrim().JIsEmpty())))
			{
				if(words==null || words.Length == 0)
					return true;
				else
					return false;
			}

			int tokensCanBeGivenLowerLimit=1,tokensCanBeGivenUpperLimit=1;
			for(int i=0;i<expression.Length;i++)
			{
				if(expression.JCharAt(i)=='a') //Identifying ||
				{
					int noOfa=0;
					int endIndex=expression.Length;
					//Detecting the other end
					for(int j=0;j<expression.Length;j++)
					{
						char c = expression.JCharAt(j);
						if(c == 'a') {
							noOfa++;
						} else if(!('0' <= c && '9' >= c)) {
							endIndex=j;
							break;
						}
					}
					string firstPart=expression.JSubstring(0,endIndex);
					string secondPart="";
					if(endIndex!=expression.Length)
						secondPart=expression.JSubstring(endIndex+1,expression.Length);
					int j_1 = 1;
					if((secondPart.JIsEmpty())) {
						// This is an optimisation: If no second part, there cannot be any words assigned to the second part, so the first part must match everything.
						// It is equivalent to running the loop, because each time the second part will fail, because it is trying to match "" to a nonzero number of words.
						// This happens every time we have "1a2a3" with nothing after it, so it is tested by the unit tests already.
						j_1 = words.Length;
					}
					for(;j_1<=words.Length;j_1++)
					{
						if(logDEBUG) Logger.Debug(this, "2Making recursiveDoubleBarVerifier to consume "+j_1+" words");
						ParsedWord[] partToPassToDB = JavaArrays.CopyOf(words, j_1);
						if(logDEBUG) Logger.Debug(this, "3Calling recursiveDoubleBarVerifier with "+firstPart+" "+CSSPropertyVerifier.ToString(partToPassToDB));
						if(RecursiveDoubleBarVerifier(firstPart,partToPassToDB,cb)) //This function is written to verify || operator.
						{
							ParsedWord[] partToPass = JavaArrays.CopyOfRange(words, j_1, words.Length);
							if(logDEBUG) Logger.Debug(this, "4recursiveDoubleBarVerifier true calling itself with "+secondPart+CSSPropertyVerifier.ToString(partToPass));
							if(RecursiveParserExpressionVerifier(secondPart,partToPass,cb))
								return true;
						}
						if(logDEBUG) Logger.Debug(this, "5Back to recursiveDoubleBarVerifier "+j_1+" "+(noOfa+1)+" "+words.Length);
					}
					return false;
				} else if (expression.JCharAt(i) == 'b') {
					// detecting b which is the && operator
					int endIndex = expression.Length;
					// Find the end of a chain of 1b2b3...
					for (int j = 0; j < expression.Length; j++) {
						char c = expression.JCharAt(j);
						if(!(c == 'b' || '0' <= c && '9' >= c)) {
							endIndex=j;
							break;
						}
					}
					string firstPart = expression.JSubstring(0,endIndex);
					string secondPart = "";
					if (endIndex != expression.Length) {
						secondPart = expression.JSubstring(endIndex+1,expression.Length);
					}
					for (int j = words.Length; j >= 1; j--) {
						ParsedWord[] partToPassToDA = JavaArrays.CopyOf(words, j);
						if (DoubleAmpersandVerifier(firstPart, partToPassToDA, cb)) {
							ParsedWord[] partToPass = JavaArrays.CopyOfRange(words, j, words.Length);
							if (RecursiveParserExpressionVerifier(secondPart,partToPass,cb)) {
								return true;
							}
						}
					}
					return false;
				}
				else if(expression.JCharAt(i)==' ')
				{
					string firstPart=expression.JSubstring(0,i);
					string secondPart=expression.JSubstring(i+1,expression.Length);
					if(words!=null && words.Length>0)
					{
						int index=JavaNum.ParseInt(firstPart);
						bool result=CSSTokenizerFilter.auxilaryVerifiers[index].CheckValidity(words[0], cb);
						if(result)
						{
							ParsedWord[] partToPass = JavaArrays.CopyOfRange(words, 1, words.Length);
							if(logDEBUG) Logger.Debug(this, "8First part is true. partToPass="+CSSPropertyVerifier.ToString(partToPass));
							if(RecursiveParserExpressionVerifier(secondPart,partToPass, cb))
								return true;
						}
					}
					return false;
				}
				else if(expression.JCharAt(i)=='?')
				{
					string firstPart=expression.JSubstring(0,i);
					string secondPart=expression.JSubstring(i+1,expression.Length);
					int index=JavaNum.ParseInt(firstPart);
					if(words.Length>0)
					{
						bool result= CSSTokenizerFilter.auxilaryVerifiers[index].CheckValidity(words[0], cb);
						if(result)
						{
							ParsedWord[] partToPass = JavaArrays.CopyOfRange(words, 1, words.Length);
							if(RecursiveParserExpressionVerifier(secondPart,partToPass, cb))
								return true;
						}
					}
					else if(RecursiveParserExpressionVerifier(secondPart,words, cb))
						return true;

					return false;
				}
				else if(expression.JCharAt(i)=='<')
				{
					int tindex=expression.JIndexOf('>');
					if(tindex>i)
					{
						int firstIndex=tindex+1;
						if((tindex!=expression.Length-1) && expression.JCharAt(tindex+1)=='[')
						{
							int indexOfSecondBracket=expression.JIndexOf(']');
							if(indexOfSecondBracket>(tindex+1))
							{
								tokensCanBeGivenLowerLimit=JavaNum.ParseInt(expression.JSubstring(tindex+2,indexOfSecondBracket).JSplit(",")[0]);
								tokensCanBeGivenUpperLimit=JavaNum.ParseInt(expression.JSubstring(tindex+2,indexOfSecondBracket).JSplit(",")[1]);
								firstIndex=expression.JIndexOf(']')+1;
							}
						}
						string firstPart=expression.JSubstring(0,i);
						string secondPart=expression.JSubstring(firstIndex,expression.Length);
						if(!secondPart.JIsEmpty() && secondPart.JCharAt(0) == ' ') {
							secondPart = secondPart.JSubstring(1);
						} else if(!secondPart.JIsEmpty()) {
							throw new InvalidOperationException("Don't know what to do with char after <>[]: "+secondPart.JCharAt(0));
						}
						if(logDEBUG) Logger.Debug(this, "9in < firstPart="+firstPart+" secondPart="+secondPart+" tokensCanBeGivenLowerLimit="+tokensCanBeGivenLowerLimit+" tokensCanBeGivenUpperLimit="+tokensCanBeGivenUpperLimit);
						int index=JavaNum.ParseInt(firstPart);
						string[] strLimits=expression.JSubstring(i+1,tindex).JSplit(",");
						if(strLimits.Length==2)
						{
							int lowerLimit=JavaNum.ParseInt(strLimits[0]);
							int upperLimit=JavaNum.ParseInt(strLimits[1]);

							if(RecursiveVariableOccuranceVerifier(index, words, lowerLimit,upperLimit,tokensCanBeGivenLowerLimit,tokensCanBeGivenUpperLimit, secondPart, cb))
								return true;
						}
					}

					return false;
				}

			}
			//Single verifier object
			if(logDEBUG) Logger.Debug(this, "10Single token:"+expression);
			int index_1=JavaNum.ParseInt(expression);
			return CSSTokenizerFilter.auxilaryVerifiers[index_1].CheckValidity(words, cb);


		}
		/**
		 * Takes b expressions and evaluates them.<br/>
		 * "&&" means all of the expressions must occur in any order.<br/>
		 * CSS Grammar <code>list-item && [ block | nonsense ] && [ more ]?</code><br/>
		 * Will accept the following inputs as valid:<br/>
		 * <code>list-item block</code><br/>
		 * <code>block list-item more</code><br/>
		 * <code>more nonsense list-item</code><br/>
		 * You can model that using the b expression: <code>1b2b3</code> where 1 is ["list-item"] 2 is ["block", "nonsense"] and 3 is "4?" and 4 is ["more"].<br/>
		 * @param expression the expression, explained above
		 * @param words tokens to parse
		 * @param cb
		 * @return true if all the verifiers and all the words were consumed, false otherwise.
		 */
		public bool DoubleAmpersandVerifier(string expression, ParsedWord[] words, IFilterCallback cb) {
			string ignoredParts="";
			string firstPart = "";
			int lastB = -1;
			// Check for invalid patterns.
			// assert(!expression.JIsEmpty());
			// assert(expression.JCharAt(expression.Length-1) != 'b');
			// assert(expression.JCharAt(0) != 'b');

			// Get all the verifiers in one list, we need to check them individually
			List<CSSPropertyVerifier> propertyVerifierList = new List<CSSPropertyVerifier>();
			for (int i = 0; i <= expression.Length; i++) {
				if(i == expression.Length || expression.JCharAt(i)=='b') {
					if(!firstPart.JIsEmpty()) {
						if(ignoredParts.JIsEmpty()) {
							ignoredParts = firstPart;
						} else {
							ignoredParts = ignoredParts+"b"+firstPart;
						}
					}
					else ignoredParts = "";
					firstPart = expression.JSubstring(lastB+1,i);
					lastB = i;

					int index = JavaNum.ParseInt(firstPart);
					propertyVerifierList.JAdd(CSSTokenizerFilter.auxilaryVerifiers[index]);
				}
			}

			// Check each group of words in each verifier a maximum of maxLoops times
			// and only if we have some property verifiers to test against in the list.
			// Since some property verifiers will return a positive match on an empty
			// list we do not want that potential false positive and so here we are
			// forcing the verifier to take at least one word.
			int maxLoops = words.Length;
			while (maxLoops-- > 0 && !propertyVerifierList.JIsEmpty()) {
				for(int i = words.Length; i > 0; i--) {
					ParsedWord[] tokensToVerify = JavaArrays.CopyOf(words, i);
					bool tokenConsumed = false;
					for (int j = 0; j < propertyVerifierList.Count; j++) {
						CSSPropertyVerifier propertyVerifier = propertyVerifierList.JGet(j);
						if (propertyVerifier.CheckValidity(tokensToVerify, cb)) {
							if (words.Length - tokensToVerify.Length > 0) {
								words = JavaArrays.CopyOfRange(words, tokensToVerify.Length, words.Length);
							} else {
								words = new ParsedWord[0];
							}
							propertyVerifierList.JRemoveAt(j);
							tokenConsumed = true;
							break;
						}
					}
					if (tokenConsumed) {
						break;
					}
				}
				if (words.Length == 0) {
					break;
				}
			}

			// Little optimisation to allow us to quit early
			// any propertyVerifiers left will not accept any words in the list or
			// they would have been accepted earlier. We know the next step will fail
			// so we can abort now.
			if (words.Length > 0) {
				return false;
			}

			// Verifiers that still remain in the list may accept an empty word array
			// here we will let those verifiers accept an empty array if they want to.
			bool result = true;
			for (int i = 0; i < propertyVerifierList.Count; i++) {
				CSSPropertyVerifier verifier = propertyVerifierList.JGet(i);
				result = result && verifier.CheckValidity(words, cb);
			}

			return result;
		}
		/*
		 * This function takes an array of string and concatenates everything in a " " seperated string.
		 */
		public static string GetStringFromArray(string[] parts,int lowerIndex,int upperIndex)
		{
			StringBuilder buffer=new StringBuilder();
			if(parts!=null && lowerIndex<parts.Length)
			{
				for(int i=lowerIndex;i<upperIndex && i<parts.Length;i++) {
					buffer.Append(parts[i]);
										buffer.Append(' ');
								}
				return buffer.ToString();
			}
			else
				return "";

		}
		/*
		 * This function takes an array of string and concatenates everything in a " " seperated string.
		 */
		public static string GetStringFromArray(string[] parts) {
			return GetStringFromArray(parts, 0, parts.Length-1);
		}
		//Creates a new sub array from the main array and returns it.
		public static ParsedWord[] GetSubArray(ParsedWord[] array,int lowerIndex,int upperIndex)
		{
			ParsedWord[] arrayToReturn=new ParsedWord[upperIndex-lowerIndex];
			if(array!=null && lowerIndex<array.Length)
			{
				for(int i=lowerIndex;i<upperIndex && i<array.Length;i++)
				{
					arrayToReturn[i-lowerIndex]=array[i];
				}
				return arrayToReturn;
			}
			else
				return new ParsedWord[0];
		}
		/*
		 * For verifying part of the ParseExpression with [] operator.
		 */
		public bool RecursiveVariableOccuranceVerifier(int verifierIndex,ParsedWord[] valueParts,int lowerLimit,int upperLimit,int tokensCanBeGivenLowerLimit,int tokensCanBeGivenUpperLimit, string secondPart, IFilterCallback cb)
		{

			if(logDEBUG) Logger.Debug(this, "recursiveVariableOccurranceVerifier("+verifierIndex+","+ToString(valueParts)+","+lowerLimit+","+upperLimit+","+tokensCanBeGivenLowerLimit+","+tokensCanBeGivenUpperLimit+","+secondPart+")");
			if((valueParts==null || valueParts.Length==0) && lowerLimit == 0)
				return true;

			if(lowerLimit <= 0) {
				// There could be secondPart.
				if(RecursiveParserExpressionVerifier(secondPart, valueParts, cb)) {
					if(logDEBUG) Logger.Debug(this, "recursiveVariableOccurranceVerifier completed by "+secondPart);
					return true;
				}
			}

			// There can be no more parts.
			if(upperLimit == 0) {
				if(logDEBUG) Logger.Debug(this, "recursiveVariableOccurranceVerifier: no more parts");
				return false;
			}

			for(int i=tokensCanBeGivenLowerLimit; i<=tokensCanBeGivenUpperLimit && i <= valueParts.Length;i++) {
				ParsedWord[] before = JavaArrays.CopyOf(valueParts, i);
				if(CSSTokenizerFilter.auxilaryVerifiers[verifierIndex].CheckValidity(before, cb)) {
					if(logDEBUG) Logger.Debug(this, "first "+i+" tokens using "+verifierIndex+" match "+ToString(before));
					if(i == valueParts.Length && lowerLimit <= 1) {
						if(RecursiveParserExpressionVerifier(secondPart, new ParsedWord[0], cb)) {
							if(logDEBUG) Logger.Debug(this, "recursiveVariableOccurranceVerifier completed with no more parts by "+secondPart);
							return true;
						} else {
							if(logDEBUG) Logger.Debug(this, "recursiveVariableOccurranceVerifier: satisfied self but nothing left to match "+secondPart);
							return false;
						}
					} else if(i == valueParts.Length && lowerLimit > 1)
						return false;
					ParsedWord[] after = JavaArrays.CopyOfRange(valueParts, i, valueParts.Length);
					if(logDEBUG) Logger.Debug(this, "rest of tokens: "+ToString(after));
					if(RecursiveVariableOccuranceVerifier(verifierIndex, after, lowerLimit-1, upperLimit-1, tokensCanBeGivenLowerLimit, tokensCanBeGivenUpperLimit, secondPart, cb))
						return true;
				}
			}

			return false;
		}

		internal static string ToString(ParsedWord[] words) {
			if(words == null) return null;
			StringBuilder sb = new StringBuilder();
			bool first = true;
			foreach (ParsedWord word in words) {
				if(!first) sb.Append(",");
				first = false;
				sb.Append(word);
			}
			return sb.ToString();
		}

		/*
		 * This function verifies || operator. This function returns true only if it can consume entire value for the given parseExpression
		 * e.g. expression is [1 || 2 || 3 || 4] and value is "Hello world program"
		 * Then this function would try all combinations of objects so that the expression can consume this value.
		 * 1 would try to consume "Hello" and rest would try to consume "world program"
		 * 2 would try to consume "Hello" and rest would try to consume "world program"
		 * 3 would try to consume "Hello" and rest would try to consume "world program"
		 * and so on.
		 */
		public bool RecursiveDoubleBarVerifier(string expression,ParsedWord[] words,IFilterCallback cb)
		{
			if(logDEBUG) Logger.Debug(this, "11in recursiveDoubleBarVerifier expression="+expression+" value="+ToString(words));
			if(words==null || words.Length == 0)
				return true;

			string ignoredParts="";
			string firstPart = "";
			string secondPart = "";
			int lastA = -1;
			// Check for invalid patterns.
			// assert(!expression.JIsEmpty());
			// assert(expression.JCharAt(expression.Length-1) != 'a');
			// assert(expression.JCharAt(0) != 'a');
			for(int i=0;i<=expression.Length;i++)
			{
				if(i == expression.Length || expression.JCharAt(i)=='a')
				{
					if(!firstPart.JIsEmpty()) {
						if(ignoredParts.JIsEmpty())
							ignoredParts = firstPart;
						else
							ignoredParts = ignoredParts+"a"+firstPart;
					}
					else ignoredParts = "";
					firstPart=expression.JSubstring(lastA+1,i);
					lastA = i;
					if(i == expression.Length)
						secondPart = "";
					else
						secondPart=expression.JSubstring(i+1,expression.Length);
					if(logDEBUG) Logger.Debug(this, "12in a firstPart="+firstPart+" secondPart="+secondPart+" for expression "+expression+" i "+i);

					bool result=false;

					int index=JavaNum.ParseInt(firstPart);
					for(int j=0;j<words.Length;j++)
					{
						// Check the first j+1 words against this verifier: A single verifier can consume more than one word.
						result=CSSTokenizerFilter.auxilaryVerifiers[index].CheckValidity(GetSubArray(words, 0, j+1), cb);
						if(logDEBUG) Logger.Debug(this, "14in for loop result:"+result+" for "+ToString(words)+" for "+firstPart);
						if(result)
						{
							// Check the remaining words...
							ParsedWord[] valueToPass = JavaArrays.CopyOfRange(words, j+1, words.Length);
							if(valueToPass.Length == 0) {
								// We have matched everything against the subset we have considered so far.
								if(logDEBUG) Logger.Debug(this, "14opt No more words to pass, have matched everything");
								return true;
							}
							// Against the rest of the pattern: the part that we've tried and failed plus the part that we haven't tried yet.
							// NOT against the verifier we were just considering, because the double-bar operator expects no more than one match from each component of the pattern.
							string pattern = ignoredParts+(((ignoredParts.JIsEmpty())||(secondPart.JIsEmpty()))?"":"a")+secondPart;
							if(logDEBUG) Logger.Debug(this, "14a "+ToString(GetSubArray(words, 0, j+1))+" can be consumed by "+index+ " passing on expression="+pattern+ " value="+ToString(valueToPass));
							if(pattern.JIsEmpty()) return false;
							result=RecursiveDoubleBarVerifier(pattern,valueToPass, cb);
							if(result)
							{
								if(logDEBUG) Logger.Debug(this, "15else part is true, value consumed="+words[j]);
								return true;
							}
						}
					}
				}
			}

			if(lastA != -1) return false;
			//Single token
			int index_2=JavaNum.ParseInt(expression);
			if(logDEBUG) Logger.Debug(this, "16Single token:"+expression+" with value=*"+Fields.CommaList(words)+"* validity="+CSSTokenizerFilter.auxilaryVerifiers[index_2].CheckValidity(words,cb));
			return CSSTokenizerFilter.auxilaryVerifiers[index_2].CheckValidity(words,cb);


		}





	}
	//CSSPropertyVerifier class extended for verifying content property.
	internal class ContentPropertyVerifier : CSSPropertyVerifier
	{

		internal ContentPropertyVerifier(ICollection<string> allowedValues) : base(allowedValues,null,null,null) {
		}

		public override bool CheckValidity(string[] media,string[] elements,ParsedWord[] value,IFilterCallback cb)
		{
			if(logDEBUG) Logger.Debug(this, "ContentPropertyVerifier checkValidity called: "+ToString(value));

			if(value.Length != 1) return false;

			if(value[0] is ParsedIdentifier && allowedValues!=null && allowedValues.JContains(((ParsedIdentifier)value[0]).GetDecoded()))
				return true;

			//String processing
			if(value[0] is ParsedString) {
				if(ElementInfo.ALLOW_ALL_VALID_STRINGS || ElementInfo.IsValidStringDecoded(((ParsedString)value[0]).GetDecoded()))
					return true;
				else
					return false;
			}

			if(value[0] is ParsedCounter) {
				ParsedCounter counter = (ParsedCounter)value[0];
				if(counter.listType != null) {
					HashSet<string> listStyleType=new HashSet<string>();
					listStyleType.JAddAll(JavaArrays.AsList("disc","circle","square","decimal","decimal-leading-zero","lower-roman","upper-roman","lower-greek","lower-latin","upper-latin","armenian","georgian","lower-alpha","upper-alpha","none","arabic-indic","bengali","cambodian","cjk-decimal","cjk-earthly-branch","cjk-heavenly-stem","cjk-ideographic","devanagari","disclosure-closed","disclosure-open","ethiopic-numeric","gujarati","gurmukhi","hebrew","hiragana","hiragana-iroha","japanese-formal","japanese-informal","kannada","katakana","katakana-iroha","khmer","korean-hangul-formal","korean-hanja-formal","lao","lower-armenian","malayalam","mongolian","myanmar","oriya","persian","simp-chinese-formal","simp-chinese-informal","tamil","telugu","thai","tibetan","trad-chinese-formal","trad-chinese-informal","upper-armenian"));
					if(!listStyleType.JContains(counter.listType.GetDecoded())) return false;
				}
				if(counter.separatorString != null && !(ElementInfo.ALLOW_ALL_VALID_STRINGS || ElementInfo.IsValidStringDecoded(counter.separatorString.GetDecoded())))
					return false;
				return true;
			}

			if(value[0] is ParsedAttr) {
				return true;
			}

			if(value[0] is ParsedURL) {
				// CONFORMANCE: This is required by the spec, and quite useful in practice.
				// Browsers in practice only support images here.
				// However, as long as they respect the MIME type - and if they don't we are screwed anyway - this should be safe even if it allows including text, CSS and HTML.
				// Note also that generated content cannot alter the parse tree, so what can be done is presumably severely limited.
				return IsValidURI((ParsedURL)value[0], cb);
			}

			return false;

		}



	}

	//For verifying ’font-size’[ / ’line-height’]? of Font property

	internal class FontPartPropertyVerifier : CSSPropertyVerifier
	{
		internal FontPartPropertyVerifier() : base(false) {
		}

		public override bool CheckValidity(string[] media,string[] elements,ParsedWord[] value,IFilterCallback cb)
		{

			if(logDEBUG) Logger.Debug(this, "FontPartPropertyVerifier called with "+ToString(value));
			CSSPropertyVerifier fontSize=new CSSPropertyVerifier(JavaArrays.AsList("xx-small","x-small","small","medium","large","x-large","xx-large","larger","smaller"),JavaArrays.AsList("le","pe"),null,null,true);
			if(fontSize.CheckValidity(value, cb)) return true;

			foreach (ParsedWord word in value) {
				// Token by token
				if(fontSize.CheckValidity(word, cb)) continue;
				if(word is SimpleParsedWord) {
					string orig = ((SimpleParsedWord)word).original;
					if(orig.JContains("/"))
					{
						int slashIndex=orig.JIndexOf("/");
						string firstPart=orig.JSubstring(0,slashIndex);
						string secondPart=orig.JSubstring(slashIndex+1,orig.Length);
						if(logDEBUG) Logger.Debug(this, "FontPartPropertyVerifier FirstPart="+firstPart+" secondPart="+secondPart);
						CSSPropertyVerifier lineHeight=new CSSPropertyVerifier(JavaArrays.AsList("normal"),JavaArrays.AsList("le","pe","re","in"),null,null,true);
						ParsedWord[] first = Split(firstPart,false);
						ParsedWord[] second = Split(secondPart,false);
						if(first.Length == 1 && second.Length == 1 &&
								fontSize.CheckValidity(first, cb) && lineHeight.CheckValidity(second,cb))
							continue;
					}
				}
				return false;

			}
			return true;

		}

	}

	internal abstract class FamilyPropertyVerifier : CSSPropertyVerifier {

		internal FamilyPropertyVerifier(bool valueOnly, ISet<string> mediaTypes) : base(null, mediaTypes, null, null, valueOnly, true) {
		}

		// FIXME: We do not change the tokens.
		// We probably should put in quotes around unquoted font family names, put spaces after commas etc, but
		// this may be a bit tricky: we'd have to put spaces etc inside some words, and delete some words...
		// Quite possible, but not a high priority, "verdana,arial,times new roman,sans-serif" is not dangerous, it's just hard to parse.

		public override bool CheckValidity(string[] media,string[] elements,ParsedWord[] value,IFilterCallback cb)
		{
			if(logDEBUG) Logger.Debug(this, "font verifier: "+ToString(value));
			if(value.Length == 1) {
				if(value[0] is ParsedIdentifier && "inherit".JEqualsIgnoreCase(((ParsedIdentifier)value[0]).original)) {
				//CSS Property has one of the explicitly defined values
					if(logDEBUG) Logger.Debug(this, "font: inherit");
					return true;
				}
			}
			if(allowedMedia!=null && !onlyValueVerifier) {
				bool allowed = false;
				foreach (string m in media)
					if(allowedMedia.JContains(m)) {
						allowed = true;
						break;
					}
				if(!allowed) {
					if(logDEBUG) Logger.Debug(this, "checkValidity Media of the element is not allowed.Media="+Fields.CommaList(media)+" allowed Media="+allowedMedia.ToString());

					return false;
				}
			}
			List<string> fontWords = new List<string>();
			// FIXME delete fonts we don't know about but let through ones we do.
			// Or allow unknown fonts given [a-z][A-Z][0-9] ???
			for(int i=0;i<value.Length;i++) {
				ParsedWord word = value[i];
				string s = null;
				if(word is ParsedString) {
					string decoded = (((ParsedString)word).GetDecoded());
					if(logDEBUG) Logger.Debug(this, "decoded: \""+decoded+"\"");
					// It's actually quoted, great.
					if(IsSpecificFamily(decoded.JToLowerCase())) {
						continue;
					} if(IsGenericFamily(decoded.JToLowerCase())) {
						continue;
					} else
						s = decoded;
				} else if(word is ParsedIdentifier) {
					s = (((ParsedIdentifier)word).GetDecoded());
					if(IsGenericFamily(s)) {
						continue;
					}
					if(IsSpecificFamily(s)) {
						continue;
					}
					if(word.postComma) {
						if(logDEBUG) Logger.Debug(this, "Word ends in comma, but is not a valid font on its own: "+word+" (index "+i+")");
						return false;
					}
				} else
					return false;
				// Unquoted multi-word font, or unquoted single-word font.
				// Unfortunately fonts can be ambiguous...
				// Therefore we do not accept a single-word font unless it is either quoted or ends in a comma.
				fontWords.Clear();
				// assert(s != null);
				fontWords.JAdd(s);
				if(logDEBUG) Logger.Debug(this, "first word: \""+s+"\"");
				if(i == value.Length-1) {
					if(logDEBUG) Logger.Debug(this, "last word. font words: "+GetStringFromArray(fontWords.ToArray())+" valid="+ValidFontWords(fontWords));
					return ValidFontWords(fontWords);
				}
				if(!PossiblyValidFontWords(fontWords))
					return false;
				bool last = false;
				for(int j=i+1;j<value.Length;j++) {
					ParsedWord newWord = value[j];
					if (j == value.Length-1) last = true;
					string s1;
					if(newWord is ParsedIdentifier) {
						s1 = ((ParsedIdentifier)newWord).original;
						fontWords.JAdd(s1);
						if(logDEBUG) Logger.Debug(this, "adding word: \""+s1+"\"");
						if(last) {
							if(newWord.postComma) {
								if(logDEBUG) Logger.Debug(this, "not valid: trailing comma at end");
							}
							if(ValidFontWords(fontWords)) {
								// Valid. Good.
								if(logDEBUG) Logger.Debug(this, "font: reached last in inner loop, valid. font words: "+GetStringFromArray(fontWords.ToArray()));
								return true;
							}
						}
						if(newWord.postComma) {
							// Words must be a valid font when put together
							if(ValidFontWords(fontWords)) {
								fontWords.Clear();
								i = j;
								goto continueOuter;
							} else {
								if(logDEBUG) Logger.Debug(this, "comma but can't parse font words: "+Fields.CommaList(fontWords.ToArray()));
								return false;
							}
						}
					} else {
						if(logDEBUG) Logger.Debug(this, "cannot parse "+newWord);
						return false;
					}
				}
				// Still looking for another keyword...
				if(ValidFontWords(fontWords))
					return true;
				return false;
				continueOuter: ;
			}
			if(logDEBUG) Logger.Debug(this, "font: reached end, valid");
			return true;
			}

		private bool PossiblyValidFontWords(List<string> fontWords) {
			if(ElementInfo.disallowUnknownSpecificFonts) {
				StringBuilder sb = new StringBuilder();
				bool first = true;
				foreach (string s in fontWords) {
					if(!first) sb.Append(' ');
					first = false;
					sb.Append(s);
				}
				string s_1 = sb.ToString().JToLowerCase();
				return ElementInfo.IsWordPrefixOrMatchOfSpecificFontFamily(s_1);
			} else {
				foreach (string s in fontWords)
					if(!IsSpecificFamily(s)) return false;
				return true;
			}
		}

		private bool ValidFontWords(List<string> fontWords) {
			foreach (string s in fontWords) {
				if(s == null) throw new NullReferenceException();
			}
			if(fontWords.Count == 1) {
				if(IsGenericFamily(fontWords.JGet(0).JToLowerCase()))
					return true;
			}
			StringBuilder sb = new StringBuilder();
			bool first = true;
			foreach (string s in fontWords) {
				if(!first) sb.Append(' ');
				first = false;
				sb.Append(s);
			}
			return IsSpecificFamily(sb.ToString().JToLowerCase());
		}

		protected internal abstract bool IsSpecificFamily(string s);

		protected internal abstract bool IsGenericFamily(string s);

	}

	internal class FontPropertyVerifier : FamilyPropertyVerifier {

		internal FontPropertyVerifier(bool valueOnly) : base(valueOnly, ElementInfo.VISUALMEDIA) {
		}

		protected internal override bool IsSpecificFamily(string s) {
			return ElementInfo.IsSpecificFontFamily(s);
		}

		protected internal override bool IsGenericFamily(string s) {
			return ElementInfo.IsGenericFontFamily(s);
		}

	}

	internal class VoiceFamilyPropertyVerifier : FamilyPropertyVerifier {

		internal VoiceFamilyPropertyVerifier(bool valueOnly) : base(valueOnly, ElementInfo.AURALMEDIA) {
		}

		protected internal override bool IsSpecificFamily(string s) {
			return ElementInfo.IsSpecificVoiceFamily(s);
		}

		protected internal override bool IsGenericFamily(string s) {
			return ElementInfo.IsGenericVoiceFamily(s);
		}

	}

	public static string RemoveOuterQuotes(string decoded) {
		if(decoded.Length < 2) return decoded;
		char first = decoded.JCharAt(0);
		if(!(first == '\'' || first == '\"')) return decoded;
		if(decoded.JCharAt(decoded.Length-1) == first) {
			return decoded.JSubstring(1, decoded.Length-1);
		}
		return decoded;
	}

	public string DetectedCharset() {
		return detectedCharset;
	}
}
