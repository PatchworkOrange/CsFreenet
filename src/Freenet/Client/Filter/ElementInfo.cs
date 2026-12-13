using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Keys;
using Freenet.Support;

namespace Freenet.Client.Filter;

public class ElementInfo {

	public const bool disallowUnknownSpecificFonts = false;
	/** If true, and above is false, allow font names only if they consist
	 * entirely of spaces, numbers, letters, and ._-,+~
	 */
	public const bool disallowNonAlnumFonts = true;
	
	public const int UPPERLIMIT = 10;
	
	public static readonly ISet<string> VOID_ELEMENTS = 
		JavaArrays.Unmodifiable(new HashSet<string>(JavaArrays.AsList(
			"area",
			"base",
			"basefont",
			"bgsound",
			"br",
			"col",
			"command",
			"embed",
			"event-source",
			"frame",
			"hr",
			"img",
			"input",
			"keygen",
			"link",
			"meta",
			"param",
			"source",
			"spacer",
			"wbr"
	)));

	public static readonly ISet<string> HTML_ELEMENTS = 
		JavaArrays.Unmodifiable(new HashSet<string>(HTMLFilter.GetAllowedHTMLTags()));

	public static readonly ISet<string> REPLACED_ELEMENTS =
		JavaArrays.Unmodifiable(new HashSet<string>(JavaArrays.AsList(
			"img",
			"object",
			"textarea",
			"select",
			"input", // ??? Most input's aren't???
			"applet",
			"button"
	)));

	public static readonly ISet<string> MEDIA = 
		JavaArrays.Unmodifiable(new HashSet<string>(JavaArrays.AsList(
			"all",
			"aural",
			"braille",
			"embossed",
			"handheld",
			"print",
			"projection",
			"screen",
			"speech",
			"tty",
			"tv"
	)));

	public static readonly ISet<string> VISUALMEDIA =
		JavaArrays.Unmodifiable(new HashSet<string>(JavaArrays.AsList(
			"handheld",
			"print",
			"projection",
			"screen",
			"tty",
			"tv"
	)));

	public static readonly ISet<string> AURALMEDIA = 
		JavaArrays.Unmodifiable(new HashSet<string>(JavaArrays.AsList(
			"speech",
			"aural"
	)));

	public static readonly ISet<string> VISUALPAGEDMEDIA = 
		JavaArrays.Unmodifiable(new HashSet<string>(JavaArrays.AsList(
			"embossed",
			"handheld",
			"print",
			"projection",
			"screen",
			"tty",
			"tv"
	)));

	public static readonly ISet<string> VISUALINTERACTIVEMEDIA =
		JavaArrays.Unmodifiable(new HashSet<string>(JavaArrays.AsList(
			"braille",
			"handheld",
			"print",
			"projection",
			"screen",
			"speech",
			"tty",
			"tv"
	)));

	public static readonly ISet<string> FONTS =
		JavaArrays.Unmodifiable(new HashSet<string>(JavaArrays.AsList(
			"arial",
			"helvetica",
			"arial black",
			"gadget",
			"comic sans ms",
			"comic sans ms5",
			"courier new",
			"courier6",
			"monospace georgia1",
			"georgia",
			"impact",
			"impact5",
			"charcoal6",
			"lucida console",
			"monaco5",
			"lucida sans unicode",
			"lucida grande",
			"palatino linotype",
			"book antiqua3",
			"palatino6",
			"tahoma",
			"geneva",
			"times new roman",
			"times",
			"trebuchet ms1",
			"verdana",
			"webdings",
			"webdings2",
			"wingdings",
			"zapf dingbats",
			"wingdings2",
			"zapf dingbats2",
			"ms sans serif4",
			"ms serif4",
			"new york6"
	)));

	// https://developer.mozilla.org/en-US/docs/Web/CSS/font-family
	public static readonly ISet<string> GENERIC_FONT_KEYWORDS = 
		JavaArrays.Unmodifiable(new HashSet<string>(JavaArrays.AsList(
			"serif",
			"sans-serif",
			"cursive",
			"fantasy",
			"monospace",
			"system-ui",
			"ui-serif",
			"ui-sans-serif",
			"ui-monospace",
			"ui-rounded",
			"emoji",
			"math",
			"fangsong"
	)));

	public static readonly ISet<string> GENERIC_VOICE_KEYWORDS = 
		JavaArrays.Unmodifiable(new HashSet<string>(JavaArrays.AsList(
			"male",
			"female",
			"child"
	)));

	public static readonly ISet<string> PSEUDOCLASS =
		JavaArrays.Unmodifiable(new HashSet<string>(JavaArrays.AsList(
			"first-child",
			"last-child",
			"nth-child",
			"nth-last-child",
			"nth-of-type",
			"nth-last-of-type",
			"link", // inverse of visited (see BANNED_PSEUDOCLASS below)
			"visited", // privacy risk (see BANNED_PSEUDOCLASS below)
			"hover",
			"active",
			"checked", // forms
			"focus",
			"focus-within",
			"first-line",
			"first-letter",
			"before",
			"after",
			"target",
			"any-link",
			"default", // forms
			"defined", // Javascript only (BANNED_PSEUDOCLASS)
			"disabled", // forms
			"empty",
			"enabled", // forms
			"focus-visible",
			"indeterminate", // forms
			"in-range", // forms
			"invalid", // forms
			"only-child",
			"only-of-type",
			"optional", // forms
			"out-of-range", // forms
			"placeholder-shown", // forms
			"read-only", // forms
			"read-write", // forms
			"required", // forms
			"root"
	)));

	public static readonly ISet<string> BANNED_PSEUDOCLASS =
		JavaArrays.Unmodifiable(new HashSet<string>(JavaArrays.AsList(
			// :visited is considered harmful as it may leak browser history to an adversary.
			// This may not be obvious immediately, but :visited gives an adversary the
			// opportunity to tailor the page to the user's browser history, and may capture
			// this information based on where the user interacts (e.g. he can alternate the
			// visibility of buttons/links on the page based on browser history to encode
			// exactly which sites of interest a user has visited in the past, and use the
			// click to either 1) send this information somewhere through a reachable social
			// networking plugin, or 2) somehow present this knowledge to the user as a scare
			// tactic)
			//
			// The fact that CSS can do Boolean algebra[1] makes this attack easy: the attacker
			// can query a large number of sites in the browser history using only a limited number
			// of previously mentioned buttons or links.
			//
			// A general lack of :visited does not harm the user experience much; especially on
			// Freenet where we often use USKs to visit sites, which are implemented through
			// permanent redirects. Users should hence already expect :visited not to work
			// occasionally. The downside is that some (if only a few) freesites will look
			// less pretty. Given the lack of harm to the overall user experience, and the
			// effectiveness of potential attacks through :visited, we disallow :visited in
			// CSS selectors (by ignoring it).
			//
			// TL;DR: Protecting the user is the main purpose of the CSS ContentFilter, :visited 
			//        is considered too much of a danger, so we scrub that pseudoclass.
			//
			// [1] http://lcamtuf.coredump.cx/css_calc/
			"link",
			"visited",
			// Javascript only
			"defined"
	)));

	public static bool IsSpecificFontFamily(string font) {
		if(disallowUnknownSpecificFonts) {
			return FONTS.JContains(font);
		} else if(disallowNonAlnumFonts) {
			for(int i=0;i<font.Length;i++) {
				char c = font.JCharAt(i);
				if(!(JavaChar.IsLetterOrDigit(c) || c == ' ' || c == '.' || c == '_' || c == '-' || c == ',' || c == '+' || c == '~')) return false;
			}
			return true;
		}
		// Allow anything. The caller will have enforced that unquoted font names must not contain non-identifier characters.
		return true;
	}
	
	public static bool IsSpecificVoiceFamily(string font) {
//		if(disallowUnknownSpecificFonts) {
//			return FONTS.contains(font);
		//} else 
		if(disallowNonAlnumFonts) {
			for(int i=0;i<font.Length;i++) {
				char c = font.JCharAt(i);
				if(!(JavaChar.IsLetterOrDigit(c) || c == ' ' || c == '.' || c == '_' || c == '-' || c == ',' || c == '+' || c == '~')) return false;
			}
			return true;
		}
		// Allow anything. The caller will have enforced that unquoted font names must not contain non-identifier characters.
		return true;
	}
	
	/** font must be lower-case */
	public static bool IsGenericFontFamily(string font) {
		return GENERIC_FONT_KEYWORDS.JContains(font);
	}
	
	/** font must be lower-case */
	public static bool IsGenericVoiceFamily(string font) {
		return GENERIC_VOICE_KEYWORDS.JContains(font);
	}
	
	public static bool IsWordPrefixOrMatchOfSpecificFontFamily(string prefix) {
		string extraSpace = prefix + " ";
		foreach (string s in FONTS)
			if(s.JEquals(prefix) || s.JStartsWith(extraSpace)) return true;
		return false;
	}
	
	public static bool IsVoidElement(string element) {
		return VOID_ELEMENTS.JContains(element);
	}
	
	/** These elements are frequently used one after the other, and are invalid inside each other.
	 * AFAICS only <li>. */
	public static bool TryAutoClose(string element) {
		if("li".JEquals(element)) return true;
		return false;
	}
	
	public static bool IsValidHTMLTag(string tag)
	{
		return (HTML_ELEMENTS.JContains(tag.JToLowerCase())||VOID_ELEMENTS.JContains(tag.JToLowerCase()));
	}
	
	/**
	 * According to the HTML spec, ID must begin with a letter A-Za-z, and 
	 * may be followed by any number of [a-zA-Z0-9-_:.]. It is not spelled
	 * out what is allowed in class, but we are assuming the same is true
	 * there.
	 * @return Whether the string is a valid ID for HTML purposes.
	 */
	public static bool IsValidName(string name)
	{
		if(name.JIsEmpty())
		{
			return false;
		}
		else
		{
			if(!((name.JCharAt(0)>='a' && name.JCharAt(0)<='z') || (name.JCharAt(0)>='A' && name.JCharAt(0)<='Z')))
			{
				return false;
			}
			else
			{
				
				for(int i=1;i<name.Length;i++)
				{
					if(!((name.JCharAt(i)>='a' && name.JCharAt(i)<='z') || (name.JCharAt(i)>='A' && name.JCharAt(i)<='Z') || (name.JCharAt(i)>='0' && name.JCharAt(i)<='9') || name.JCharAt(i)=='_' || name.JCharAt(i)==':'  || name.JCharAt(i)=='.' || name.JCharAt(i)=='-'))
					{
						return false;
					}
				}
				
			}
			return true;
		}
	}
	
	public static bool IsValidIdentifier(string name)
	{
		if(name.JIsEmpty())
		{
			return false;
		}
		else
		{
			bool escape = false;
			bool escapeNewline = false;
			bool digitsAllowed = false;
			int unicodeChars = 0;
			for(int i=0;i<name.Length;i++) {
				char c = name.JCharAt(i);
				if(escape) {
					// Whitespace after an escape can be \r\n
					if(escapeNewline) {
						escapeNewline = false;
						escape = false;
						if(c == '\n') continue;
					}
					escapeNewline = false;
					if(('0' <= c && '9' >= c) || ('a' <= c && 'f' >= c) || ('A' <= c && 'F' >= c)) {
						if(unicodeChars == 5) {
							// Full 6 character escape.
							unicodeChars = 0;
							escape = false;
							continue;
						} else {
							unicodeChars++;
							continue;
						}
					}
					if(unicodeChars > 0) {
						if(c == '\r') {
							escapeNewline = true;
							unicodeChars = 0;
							continue;
						} else if(!(c == '\n' || c == '\f' || c == '\t' || c == ' ')) {
							// Only whitespace is allowed after a unicode character escape.
							return false;
						}
					}
					if(c == '\r' || c == '\n' || c == '\f')
						// Explicitly not allowed to escape these, see grammar, and 4.1.3.
						return false;
					// Directly escaped character
					escape = false;
					continue;
				}
				if(digitsAllowed && c>='0' && c<='9') {
					continue;
				}
				if(c == '-') continue;
				digitsAllowed = true;
				if(c == '_') continue;
				if(c == '\\') {
					escape = true;
					continue;
				}
				if(c>='a' && c<='z') continue;
				if(c>='A' && c<='Z') continue;
				// Spec strictly speaking allows control chars, but let's disallow them here as a paranoid precaution.
				if(c >= 0xA1 && !JavaChar.IsISOControl(c)) continue;
				return false;
			}
			
			if(escape) {
				// Still in an escape.
				// Might be dangerous e.g. escaping the ] in E[foo=blah] could change the meaning completely.
				return false;
			}
			
			return true;
		}
	}
	
		public static bool IsBannedPseudoClass(string cname)
		{
			if(cname.JIndexOf(':') != -1) {
				// Pseudo-classes can be chained, at least dynamic ones can, see CSS2.1 section 5.11.3
				string[] split = cname.JSplit(":");
				foreach (string s in split)
					if(IsBannedPseudoClass2(s)) return true;
				return false;
			} else {
				return IsBannedPseudoClass2(cname);
			}
		}
		
		private static bool IsBannedPseudoClass2(string cname)
		{
			return BANNED_PSEUDOCLASS.JContains(cname.JToLowerCase());
		}

		public static bool IsValidPseudoClass(string cname)
		{
			if(cname.JIndexOf(':') != -1) {
				// Pseudo-classes can be chained, at least dynamic ones can, see CSS2.1 section 5.11.3
				string[] split = cname.JSplit(":");
				foreach (string s in split)
					if(!IsValidPseudoClass2(s)) return false;
				return true;
			} else {
				return IsValidPseudoClass2(cname);
			}
		}
		
		private static bool IsValidPseudoClass2(string cname)
		{
			cname=cname.JToLowerCase();
			if(PSEUDOCLASS.JContains(cname))
				return true;
			else if(cname.JStartsWith("lang") && JavaPattern.Matches("[\\w\\-*]{1,30}", GetPseudoClassArg(cname, "lang")))
			{
				// More than 8000 valid BCP-47 language codes. Just let through all of them.
				return true;
			}
			else if(cname.JStartsWith("nth-child") && FilterUtils.IsNth(GetPseudoClassArg(cname, "nth-child")))
				return true;
			else if(cname.JStartsWith("nth-last-child") && FilterUtils.IsNth(GetPseudoClassArg(cname, "nth-last-child")))
				return true;
			else if(cname.JStartsWith("nth-of-type") && FilterUtils.IsNth(GetPseudoClassArg(cname, "nth-of-type")))
				return true;
			else if(cname.JStartsWith("nth-last-of-type") && FilterUtils.IsNth(GetPseudoClassArg(cname, "nth-last-of-type")))
				return true;
			else if(cname.JStartsWith("dir")) {
				string arg = GetPseudoClassArg(cname, "dir");
				return arg.JEqualsIgnoreCase("ltr") || arg.JEqualsIgnoreCase("rtl");
			}
			return false;
		}

		public static string GetPseudoClassArg(string cname, string cname_sans_arg) {
			string arg="";
			int cnameIndex=cname.JIndexOf(cname_sans_arg);
			int firstIndex=cname.JIndexOf('(');
			int secondIndex=cname.JLastIndexOf(')');
			if(cnameIndex == -1 || firstIndex == -1 || secondIndex == -1)
				return "";
			if(cname.JSubstring(cnameIndex + cname_sans_arg.Length, firstIndex).JTrim().JIsEmpty() && cname.JSubstring(0, cnameIndex).JTrim().JIsEmpty() && cname.JSubstring(secondIndex + 1, cname.Length).JTrim().JIsEmpty())
			{
				arg=CSSTokenizerFilter.RemoveOuterQuotes(cname.JSubstring(firstIndex+1,secondIndex).JTrim());
			}
			return arg;
		}

		/** Is the string valid and safe?
		 * @param name The string to parse, in its original encoded form.
		 */
		public static bool IsValidString(string name)
		{
			bool escape = false;
			bool escapeNewline = false;
			int unicodeChars = 0;
			for(int i=0;i<name.Length;i++) {
			char c = name.JCharAt(i);
				if(escape) {
					// Whitespace after an escape can be \r\n
					if(escapeNewline) {
						escapeNewline = false;
						escape = false;
						if(c == '\n') continue;
					}
					escapeNewline = false;
					if(('0' <= c && '9' >= c) || ('a' <= c && 'f' >= c) || ('A' <= c && 'F' >= c)) {
						if(unicodeChars == 5) {
							// Full 6 character escape.
							unicodeChars = 0;
							escape = false;
							continue;
						} else {
							unicodeChars++;
							continue;
						}
					}
					if(unicodeChars > 0) {
						if(c == '\r') {
							escapeNewline = true;
							unicodeChars = 0;
							continue;
						} else if(!(c == '\n' || c == '\f' || c == '\t' || c == ' ')) {
							// Only whitespace is allowed after a unicode character escape.
							return false;
						}
					}
					if(c == '\r') {
						escapeNewline = true;
						continue;
					}
					if(c == '\r' || c == '\n' || c == '\f') {
						// Newline is allowed escaped in a string. 
						escape = false;
						continue;
					}
					
					// Directly escaped character
					escape = false;
					continue;
				}
				
				// No unquoted quotes
				if(c == '\'' || c == '\"') return false;
				
				// No unquoted newlines
				if(c == '\r' || c == '\n' || c == '\f') return false;
				
				if(c == '\\') {
					escape = true;
					continue;
				}
				
				// Allow everything else.
				continue;
			}
			
			if(escape) {
				// Still in an escape.
				// Might be dangerous.
				return false;
			}
				
			return true;
		}
		
		// FIXME get rid of ALLOW_ALL_VALID_STRINGS and isValidStringDecoded or implement something.
		// Note this trips up findbugs in CSSTokenizerFilter.
		public const bool ALLOW_ALL_VALID_STRINGS = true;
		
		public static bool IsValidStringDecoded(string s) {
			// REDFLAG: All strings which are parsed and decoded correctly (which has happened before this point) are valid.
			// That is pretty much what the spec says, and there would seem to be no risk, except for with wierd extensions, which can act on plain text so there isn't much we can do.
			return true;
		}

		public static bool IsValidStringWithQuotes(string @string) {
			if(@string.Length < 2) return false;
			if((@string.JCharAt(0) == '\'' && @string.JCharAt(@string.Length-1) == '\'') ||
					(@string.JCharAt(0) == '\"' && @string.JCharAt(@string.Length-1) == '\"')) {
				@string = @string.JSubstring(1, @string.Length-1);
				return IsValidString(@string);
			} else return false;
		}

			
						

}
