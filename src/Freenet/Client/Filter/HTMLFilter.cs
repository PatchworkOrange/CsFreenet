using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Keys;
using Freenet.Support;

namespace Freenet.Client.Filter;

/* -*- Mode: java; c-basic-indent: 4; tab-width: 4 -*- */

public class HTMLFilter : IContentDataFilter, ICharsetExtractor {

	private const string M3U_PLAYER_TAG_FILE = "freenet/clients/http/staticfiles/js/m3u-player.js";
	/** if true, embed m3u player. Enabled when fproxy javascript is enabled. **/
	public static bool embedM3uPlayer = true;
	private static bool logMINOR;
	private static bool logDEBUG;

	private const bool deleteWierdStuff = true;
	private const bool deleteErrors = true;
	/** If true, allow documents that don't have an <html> tag or have other tags before it.
	 * In all cases we disallow text before the first valid tag. This is because if we don't,
	 * charset detection can be ambiguous, potentially resulting in attacks. */
	private const bool allowNoHTMLTag = true;

	// FIXME make these configurable on a per-document level.
	// Maybe by merging with TagReplacerCallback???
	// For now they're just global.
	/** -1 means don't allow it */
	public static int metaRefreshSamePageMinInterval = 1;
	/** -1 means don't allow it */
	public static int metaRefreshRedirectMinInterval = 30;

	private static readonly string m3uPlayerScriptTagContent = M3uPlayerScriptTagContent();

	public void ReadFilter(
      Stream input, Stream output, string charset, IDictionary<string, string> otherParams,
      string schemeHostAndPort, IFilterCallback cb) {
		if(cb == null) cb = new NullFilterCallback();
		if(logMINOR) Logger.Minor(this, "readFilter(): charset="+charset);
		TextReader r = null;
		TextWriter w = null;
		TextReader isr = null;
		TextWriter osw = null;
		try {
			isr = JavaCharsets.NewReader(input, charset);
			osw = JavaCharsets.NewWriter(output, charset);
			r = isr;
			w = osw;
		} catch(ArgumentException e) {
			throw UnknownCharsetException.Create(e, charset);
		}
		HTMLParseContext pc = new HTMLParseContext(this, r, w, charset, cb, false);
		pc.Run();
		w.Flush();
	}

	public string GetCharset(byte[] input, int length, string parseCharset) {
		if(logMINOR) Logger.Minor(this, "getCharset(): default="+parseCharset);
		if(length > GetCharsetBufferSize() && Logger.ShouldLog(LogLevel.MINOR, this)) {
			Logger.Minor(this, "More data than was strictly needed was passed to the charset extractor for extraction");
		}
		MemoryStream strm = new MemoryStream(input, 0, length);
		TextWriter w = TextWriter.Null;
		TextReader r;
		try {
			r = JavaCharsets.NewReader(strm, parseCharset);
		} catch (ArgumentException e) {
			strm.Close();
			throw e;
		}
		HTMLParseContext pc = new HTMLParseContext(this, r, w, null, new NullFilterCallback(), true);
		try {
			pc.Run();
		} catch (MalformedInputException e) {
			// Not this charset
			return null;
		} catch (IOException e) {
			throw e;
		} catch (Exception t) {
			// Ignore ALL errors
			if(logMINOR) Logger.Minor(this, "Caught "+t+" trying to detect MIME type with "+parseCharset);
		}
		try {
			r.Close();
		} catch (IOException e) {
			throw e;
		} catch (Exception t) {
			if(logMINOR) Logger.Minor(this, "Caught "+t+" closing stream after trying to detect MIME type with "+parseCharset);
		}
		if(logMINOR) Logger.Minor(this, "Returning charset "+pc.detectedCharset);
		return pc.detectedCharset;
	}

	internal class HTMLParseContext {
		internal TextReader r;
		internal TextWriter w;
		internal string charset;
		internal string detectedCharset;
		internal IFilterCallback cb;
		internal bool onlyDetectingCharset;
		internal bool isXHTML=false;
		internal Stack<string> openElements;
		internal bool failedDetectCharset;

		/** If <head> is found, then it is true. It is needed that if <title> or <meta> is found outside <head> or if a <body> is found first, then insert a <head> too*/
		internal bool wasHeadElementFound=false;
		/** We can only have <head> once, and <meta>/<title> can't be outside it. This helps with robustness against charset attacks and allows us to stop looking for <meta> as soon as we see </head> when detecting charset. */
		internal bool headEnded=false;
		/** if a &lt;video&gt; or &lt;audio&gt; tag is present in the file, it makes sense to include the media player. */ 
		internal bool wasMediaElementFound=false;

		internal readonly HTMLFilter outer;
		internal HTMLParseContext(HTMLFilter outer, TextReader r, TextWriter w, string charset, IFilterCallback cb, bool onlyDetectingCharset) {
			this.outer = outer;
			this.r = r;
			this.w = w;
			this.charset = charset;
			this.cb = cb;
			this.onlyDetectingCharset = onlyDetectingCharset;
			openElements=new Stack<string>();
		}

		public void SetisXHTML(bool value) {
			isXHTML=value;
		}

		public bool GetisXHTML() {
			return isXHTML;
		}

		public void PushElementInStack(string element) {
			openElements.Push(element);
		}

		public string PopElementFromStack() {
			if(!openElements.JIsEmpty())
				return openElements.Pop();
			else
				return null;
		}

		public string PeekTopElement() {
			if(openElements.JIsEmpty()) return null;
			return openElements.Peek();
		}

		internal void Run() {

			/**
			 * TOKENIZE Modes:
			 * <p>0) in text transitions: '<' ->(1) 1) in tag, not in
			 * quotes/comment/whitespace transitions: whitespace -> (4) (save
			 * current element) '"' -> (2) '--' at beginning of tag -> (3) '>' ->
			 * process whole tag 2) in tag, in quotes transitions: '"' -> (1)
			 * '>' -> grumble about markup in quotes in tag might confuse older
			 * user-agents (stay in current state) 3) in tag, in comment
			 * transitions: '-->' -> save/ignore comment, go to (0) '<' or '>' ->
			 * grumble about markup in comments 4) in tag, in whitespace
			 * transitions: '"' -> (2) '>' -> save tag, (0) anything else not
			 * whitespace -> (1)
			 * </p>
			 */
			StringBuilder b = new StringBuilder(100);
			StringBuilder balt = new StringBuilder(4000);
			List<string> splitTag = new List<string>();
			string currentTag = null;
			char pprevC = (char)0;
			char prevC = (char)0;
			char c = (char)0;
			mode = INTEXT;

			// No text before <html>
			bool textAllowed = false;

			bool firstChar = true;

			while (true) {
				// If detecting charset, stop after </head> even if haven't found <meta> charset tag.
				if(onlyDetectingCharset && failedDetectCharset)
					return;
				// If detecting charset, and found it, stop afterwards.
				if(onlyDetectingCharset && detectedCharset != null)
					return;
				int x = r.JRead();
				if (x == -1) {
					switch (mode) {
						case INTEXT :
							if(textAllowed) {
								outer.SaveText(b, currentTag, w, this);
							} else {
								if(!b.ToString().JTrim().JIsEmpty())
									ThrowFilterException(L10n("textBeforeHTML"));
							}
							break;
						case INTAG:
							w.Write("<!-- truncated page: last tag not unfinished -->");
							break;
						case INTAGQUOTES:
							w.Write("<!-- truncated page: deleted unfinished tag: still in quotes -->");
							break;
						case INTAGSQUOTES:
							w.Write("<!-- truncated page: deleted unfinished tag: still in single quotes -->");
							break;
						case INTAGWHITESPACE:
							w.Write("<!-- truncated page: deleted unfinished tag: still in whitespace -->");
							break;
						case INTAGCOMMENT:
							w.Write("<!-- truncated page: deleted unfinished comment -->");
							break;
						case INTAGCOMMENTCLOSING:
							w.Write("<!-- truncated page: deleted unfinished comment, might be closing -->");
							break;
						default:
							// Dump unfinished tag
							break;
					}
					break;
				} else {
					pprevC = prevC;
					prevC = c;
					c = (char) x;
					if(c == 0xFEFF) {
						if(firstChar) {
							// BOM
							if(w != null)
								w.Write(c);
						} else {
							// Null character (zero width non breaking space). Get rid.
						}
						continue;
					}
					if(c == 0) {
						// Delete nulls. They can cause all sorts of problems and also can result from messing around with charsets.
						continue;
					}
					firstChar = false;
					switch (mode) {
						case INTEXT :
							if (c == '<') {
								if(textAllowed) {
									outer.SaveText(b, currentTag, w, this);
								} else {
									if(!b.ToString().JTrim().JIsEmpty())
										ThrowFilterException(L10n("textBeforeHTML"));
								}
								b.JSetLength(0);
								balt.JSetLength(0);
								mode = INTAG;
							} else {
								b.Append(c);
							}
							break;
						case INTAG :
							balt.Append(c);
							if (HTMLDecoder.IsWhitespace(c)) {
								splitTag.JAdd(b.ToString());
								mode = INTAGWHITESPACE;
								b.JSetLength(0);
							} else if ((c == '<') && JavaChar.IsWhitespace(balt.JCharAt(0))) {
								// Previous was an un-escaped < in a script.

								if(textAllowed) {
									outer.SaveText(b, currentTag, w, this);
								} else {
									if(!b.ToString().JTrim().JIsEmpty())
										ThrowFilterException(L10n("textBeforeHTML"));
								}

								balt.JSetLength(0);
								b.JSetLength(0);
								splitTag.Clear();
							} else if (c == '>') {
								splitTag.JAdd(b.ToString());
								b.JSetLength(0);
								string s = outer.ProcessTag(splitTag, w, this);
								currentTag = s;
								splitTag.Clear();
								balt.JSetLength(0);
								mode = INTEXT;
								if(s != null && (allowNoHTMLTag || (s.JEquals("html") || (!isXHTML) && s.JEqualsIgnoreCase("html"))))
									textAllowed = true;
							} else if (
								(b.Length == 2)
									&& (c == '-')
									&& (prevC == '-')
									&& (pprevC == '!')) {
								mode = INTAGCOMMENT;
								b.Append(c);
							} else if (c == '"') {
								mode = INTAGQUOTES;
								b.Append(c);
							} else if (c == '\'') {
								mode = INTAGSQUOTES;
								b.Append(c);
							} else if (c == '/') { /* Probable end tag */
								currentTag = null; /* We didn't remember what was the last tag, so ... */
								b.Append(c);
							} else {
								b.Append(c);
							}
							break;
						case INTAGQUOTES :
							// Inside double-quotes, single quotes are just another character, perfectly legal in a URL.
							if (c == '"') {
								mode = INTAG;
								b.Append(c); // Part of the element
							} else if (c == '>') {
								b.Append("&gt;");
							} else if (c == '<') {
								b.Append("&lt;");
//							} else if (c=='&') {
//								b.append("&amp;");
							} else if (c== '\u00A0') {
								b.Append("&nbsp;");
							}
							else {
								b.Append(c);
							}
							break;
						case INTAGSQUOTES :
							if (c == '\'') {
								mode = INTAG;
								b.Append(c); // Part of the element
							} else if (c == '<') {
								b.Append("&lt;");
							} else if (c == '>') {
								b.Append("&gt;");
//							}else if (c=='&') {
//								b.append("&amp;");
							} else if (c== '\u00A0') {
								b.Append("&nbsp;");
							}
							else {
								b.Append(c);
							}
							break;
							/*
							 * Comments are often used to temporarily disable
							 * markup; I shall allow it. (avian) White space is
							 * not permitted between the markup declaration
							 * open delimiter ("
							 * <!") and the comment open delimiter ("--"), but
							 * is permitted between the comment close delimiter
							 * ("--") and the markup declaration close
							 * delimiter (">"). A common error is to include a
							 * string of hyphens ("---") within a comment.
							 * Authors should avoid putting two or more
							 * adjacent hyphens inside comments. However, the
							 * only browser that actually gets it right is IE
							 * (others either don't allow it or allow other
							 * chars as well). The only safe course of action
							 * is to allow any and all chars, but eat them.
							 * (avian)
							 */
						case INTAGCOMMENT :
							if ((b.Length >= 4) && (c == '-') && (prevC == '-')) {
								b.Append(c);
								mode = INTAGCOMMENTCLOSING;
							} else
								b.Append(c);
							break;
						case INTAGCOMMENTCLOSING :
							if (c == '>') {
								outer.SaveComment(b, w, this);
								b.JSetLength(0);
								mode = INTEXT;
							} else {
								b.Append(c);
								if(c != '-')
									mode = INTAGCOMMENT;
							}
							break;
						case INTAGWHITESPACE :
							if (c == '"') {
								mode = INTAGQUOTES;
								b.Append(c);
							} else if (c == '\'') {
								// e.g. <div align = 'center'> (avian)
								// This will be converted automatically to double quotes \"
								// Note that SINGLE QUOTES ARE LEGAL IN URLS ...
								// If we have single quotes inside single quotes, we could get into a major mess here... but that's really malformed code, and it will still be safe, it will just be unreadable.
								mode = INTAGSQUOTES;
								b.Append(c);
							} else if (c == '>') {
								if (!killTag) {
									currentTag = outer.ProcessTag(splitTag, w, this);
								} else {
									currentTag = null;
								}
								killTag = false;
								splitTag.Clear();
								b.JSetLength(0);
								balt.JSetLength(0);
								mode = INTEXT;
								if(currentTag != null && (allowNoHTMLTag || (currentTag.JEquals("html") || (!isXHTML) && currentTag.JEqualsIgnoreCase("html"))))
									textAllowed = true;
							} else if ((c == '<') && JavaChar.IsWhitespace(balt.JCharAt(0))) {
								// Previous was an un-escaped < in a script.

								if(textAllowed) {
									outer.SaveText(b, currentTag, w, this);
								} else {
									if(!b.ToString().JTrim().JIsEmpty())
										ThrowFilterException(L10n("textBeforeHTML"));
								}
								balt.JSetLength(0);
								b.JSetLength(0);
								splitTag.Clear();
								mode = INTAG;
							} else if (HTMLDecoder.IsWhitespace(c)) {
								// More whitespace, what fun
							} else {
								mode = INTAG;
								b.Append(c);
							}
							break;
					}
				}
			}
			/**While detecting the charset, if head is not closed inside
			 * the interval which we are examining, something is wrong, and it's
			 * possible that the file has been given a freakishly large head, so
			 * that we'll miss a charset declaration.*/
			if(onlyDetectingCharset && openElements.JContains("head")) {
				throw new MalformedInputException(1024*64);
			}
			//Writing the remaining tags for XHTML if any
			if(GetisXHTML())
			{
				while(!openElements.JIsEmpty())
					w.Write("</"+openElements.Pop()+">");
			}
			w.Flush();
			return;
		}
		internal int mode;
		internal const int INTEXT = 0;
		internal const int INTAG = 1;
		internal const int INTAGQUOTES = 2;
		internal const int INTAGSQUOTES = 3;
		internal const int INTAGCOMMENT = 4;
		internal const int INTAGCOMMENTCLOSING = 5;
		internal const int INTAGWHITESPACE = 6;
		internal bool killTag = false; // just this one
		internal bool writeStyleScriptWithTag = false; // just this one
		internal bool expectingBadComment = false;
		// has to be set on or off explicitly by tags
		internal bool inStyle = false; // has to be set on or off explicitly by tags
		internal bool inScript = false; // has to be set on or off explicitly by tags
		internal bool killText = false; // has to be set on or off explicitly by tags
		internal bool killStyle = false;
		internal int styleScriptRecurseCount = 0;
		internal string currentStyleScriptChunk = "";
		internal StringBuilder writeAfterTag = new StringBuilder(1024);

		public void CloseXHTMLTag(string element, TextWriter w) {
			// Assume that missing closes are way more common than extra closes.
			if(openElements.JIsEmpty()) return;
			if(element.JEquals(openElements.Peek())) {
				w.Write("</"+openElements.Pop()+">");
			}
			else {
				if(openElements.JContains(element)) {
					while(true) {
						string top = openElements.Pop();
						w.Write("</"+top+">");
						if(top.JEquals(element)) return;
					}
				} // Else it has already been closed.
			}
		}
	}


	internal void SaveText(StringBuilder s, string tagName, TextWriter w, HTMLParseContext pc)
		{

		if(pc.onlyDetectingCharset) return;

		if(logDEBUG) Logger.Debug(this, "Saving text: "+s.ToString());
		if (pc.killText) {
			return;
		}

		StringBuilder @out = new StringBuilder(s.Length*2);

		for(int i=0;i<s.Length;i++) {
			char c = s.JCharAt(i);
			if(c == '<' && !(pc.inStyle || pc.inScript)) {
				//Scripts and styles parsed elsewhere
				@out.Append("&lt;");
			}
			else if((c < 32) && (c != '\t') && (c != '\n') && (c != '\r')) {
				// Not a real character
				// STRONGLY suggests somebody is using a bogus charset.
				// This could be in order to break the filter.
				if(logDEBUG) Logger.Debug(this, "Removing '"+c+"' from the output stream");
				continue;
			}
			else {
				@out.Append(c);
			}
		}
		string sout = @out.ToString();

		if (pc.inStyle || pc.inScript) {
			pc.currentStyleScriptChunk += sout;
			return; // is parsed and written elsewhere
		}
		if(pc.cb != null)
			pc.cb.OnText(HTMLDecoder.Decode(sout), tagName); /* Tag name is given as type for the text */

		w.Write(sout);
	}

	internal static string M3uPlayerScriptTagContent() {
		Stream? m3uPlayerTagStream = typeof(HTMLFilter).Assembly.GetManifestResourceStream(M3U_PLAYER_TAG_FILE);
		string errorTag = "/* Error: could not load " + M3U_PLAYER_TAG_FILE + " */";
		if (m3uPlayerTagStream == null) {
			return errorTag;
		}
		string tagContent;
		try {
			using var bufferedReader = new StreamReader(m3uPlayerTagStream, Encoding.UTF8);
			StringBuilder stringBuilder = new StringBuilder("<script>");
			string? line;
			while ((line = bufferedReader.ReadLine()) != null) {
				stringBuilder.Append(line);
				stringBuilder.Append("\n");
			}
			stringBuilder.Append("</script>");
			tagContent = stringBuilder.ToString();
		} catch (IOException) {
			Logger.Error(typeof(HTMLFilter), "Could not read m3uPlayer inline-script.");
			return errorTag;
		}
		return tagContent;
	}

	internal string ProcessTag(List<string> splitTag, TextWriter w, HTMLParseContext pc)
		{
		// First, check that it is a recognized tag
		if(logDEBUG) {
			for(int i=0;i<splitTag.Count;i++)
				Logger.Debug(this, "Tag["+i+"]="+splitTag.JGet(i));
		}
		ParsedTag t = new ParsedTag(splitTag);
		if (!pc.killTag) {
			t = t.Sanitize(pc);
			if (t != null) {
				// We have to check whether <head> exists etc even if we are just checking the charset.
				// This enables us to quit when we see </head>.

				//We need to make sure that <head> is present in the document. If it is not, then GWT javascript won't get loaded.
				//To achieve this, we keep track whether we processed the <head>
				if(t.element.JCompareTo("head")==0 && !t.startSlash){
					pc.wasHeadElementFound=true;
				} else if ((t.element.JCompareTo("video")==0 || t.element.JCompareTo("audio")==0) && !t.startSlash) {
					pc.wasMediaElementFound=true;
				} else if(t.element.JCompareTo("head")==0 && t.startSlash) {
					pc.headEnded = true;
					if(pc.onlyDetectingCharset) pc.failedDetectCharset = true;
				//If we found a <title> or a <meta> without a <head>, then we need to add them to a <head>
				}else if((t.element.JCompareTo("meta")==0 || t.element.JCompareTo("title")==0) && pc.wasHeadElementFound==false){
					pc.openElements.Push("head");
					pc.wasHeadElementFound=true;
					string headContent=pc.cb.ProcessTag(new ParsedTag("head", new JavaHashMap<string, string>()));
					if(headContent!=null && !pc.onlyDetectingCharset){
						w.Write(headContent);
					}
				}else if((t.element.JCompareTo("meta")==0 || t.element.JCompareTo("title")==0) && pc.headEnded){
					ThrowFilterException(L10n("metaOutsideHead"));
				//If we found a <body> and haven't closed <head> already, then we do
				}else if(t.element.JCompareTo("body") == 0 &&  pc.openElements.JContains("head")){
					if(!pc.onlyDetectingCharset) {
						w.Write("</head>");
					}
					pc.headEnded = true;
					if(pc.onlyDetectingCharset) pc.failedDetectCharset = true;
					pc.openElements.Pop();
				//If we found a <body> and no <head> before it, then we insert it
				}else if(t.element.JCompareTo("body")==0 && pc.wasHeadElementFound==false){
					pc.wasHeadElementFound=true;
					string headContent=pc.cb.ProcessTag(new ParsedTag("head", new JavaHashMap<string, string>()));
					if(headContent!=null){
						if(!pc.onlyDetectingCharset) {
							w.Write(headContent+"</head>");
						}
						pc.headEnded = true;
						if(pc.onlyDetectingCharset) pc.failedDetectCharset = true;
					}
				// if the body is ended and we found a media tag (<video> or <audio>) we include the m3u-player just before the end of the body. 
				}else if(t.element.JCompareTo("body")==0 && t.startSlash && pc.wasMediaElementFound) {
					if (embedM3uPlayer) {
						w.Write(m3uPlayerScriptTagContent);
					}
				}

				if(!pc.onlyDetectingCharset) {

					//If the tag needs replacement, then replace it
					string newContent=pc.cb.ProcessTag(t);
					if(newContent!=null){
						w.Write(newContent);
						if(t.endSlash==false){
							pc.openElements.Push(t.element);
						}
					}else{
						if (pc.writeStyleScriptWithTag) {
							pc.writeStyleScriptWithTag = false;
							string style = pc.currentStyleScriptChunk;
							if ((style == null) || style.JIsEmpty())
								pc.writeAfterTag.Append("<!-- "+L10n("deletedUnknownStyle")+" -->");
							else
								w.Write(style);
							pc.currentStyleScriptChunk = "";
						}

						t.Write(w,pc);
						if (pc.writeAfterTag.Length > 0) {
							w.Write(pc.writeAfterTag.ToString());
							pc.writeAfterTag = new StringBuilder(1024);
						}
					}
				} else
					pc.writeStyleScriptWithTag = false;
			}
			if(t == null || t.startSlash || t.endSlash) {
				if(!pc.openElements.JIsEmpty())
					return pc.openElements.Peek();
				if (pc.writeAfterTag.Length > 0) {
					w.Write(pc.writeAfterTag.ToString());
					pc.writeAfterTag = new StringBuilder(1024);
				}
				return null;
			} else return t.element;
		} else {
			pc.killTag = false;
			pc.writeStyleScriptWithTag = false;
			return null;
		}
	}

	internal void SaveComment(StringBuilder s, TextWriter w, HTMLParseContext pc)
		{
		if(pc.onlyDetectingCharset) return;
		if((s.Length > 3) && (s.JCharAt(0) == '!') && (s.JCharAt(1) == '-') && (s.JCharAt(2) == '-')) {
			s.JDelete(0, 3);
			if(s.JCharAt(s.Length-1) == '-')
				s.JSetLength(s.Length-1);
			if(s.JCharAt(s.Length-1) == '-')
				s.JSetLength(s.Length-1);
		}
		if(logDEBUG) Logger.Debug(this, "Saving comment: "+s.ToString());
		if (pc.expectingBadComment)
			return; // ignore it

		if (pc.inStyle || pc.inScript) {
			pc.currentStyleScriptChunk += s;
			return; // </style> handler should write
		}
		if (pc.killTag) {
			pc.killTag = false;
			return;
		}
		StringBuilder sb = new StringBuilder();
		for(int i=0;i<s.Length;i++) {
			char c = s.JCharAt(i);
			if(c == '<') {
				sb.Append("&lt;");
			} else if(c == '>') {
				sb.Append("&gt;");
			} else {
				sb.Append(c);
			}
		}
		s = sb;
		w.Write("<!-- ");
		w.Write(s.ToString());
		w.Write(" -->");
	}

	internal static void ThrowFilterException(string msg) {
		// FIXME
		string longer = L10n("failedToParseLabel");
		throw new DataFilterException(longer, longer, msg);
	}

	public class ParsedTag {
		public readonly string element;
		public readonly string[] unparsedAttrs;
		internal bool startSlash;
		internal bool endSlash;
		/*
		 * public ParsedTag(ParsedTag t) { this.element = t.element;
		 * this.unparsedAttrs = (String[]) t.unparsedAttrs.clone();
		 * this.startSlash = t.startSlash; this.endSlash = t.endSlash; }
		 */

		public ParsedTag(string elementName,IDictionary<string,string> attributes){
			this.element=elementName;
			startSlash=false;
			endSlash=true;
			string[] attrs=new string[attributes.Count];
			int pos=0;
			foreach (KeyValuePair<string,string> entry in attributes){
				attrs[pos++]=entry.Key+"=\""+entry.Value+"\"";
			}
			this.unparsedAttrs = attrs;
		}

		public ParsedTag(ParsedTag t, string[] outAttrs) {
			this.element = t.element;
			this.unparsedAttrs = outAttrs;
			this.startSlash = t.startSlash;
			this.endSlash = t.endSlash;
		}

		public ParsedTag(ParsedTag t, IDictionary<string,string> attributes){
			string[] attrs=new string[attributes.Count];
			int pos=0;
			foreach (KeyValuePair<string,string> entry in attributes){
				attrs[pos++]=entry.Key+"=\""+entry.Value+"\"";
			}
			this.element = t.element;
			this.unparsedAttrs = attrs;
			this.startSlash = t.startSlash;
			this.endSlash = t.endSlash;
		}

		public ParsedTag(List<string> v) {
			int len = v.Count;
			if (len == 0) {
				element = null;
				unparsedAttrs = new string[0];
				startSlash = endSlash = false;
				return;
			}
			string s = v.JGet(len - 1);
			if (((len - 1 != 0) || (s.Length > 1)) && s.JEndsWith("/")) {
				s = s.JSubstring(0, s.Length - 1);
				v.JSet(len - 1, s);
				if (s.JIsEmpty())
					len--;
				endSlash = true;
				// Don't need to set it back because everything is an I-value
			} else endSlash = false;
			s = v.JGet(0);
			if ((s.Length > 1) && s.JStartsWith("/")) {
				s = s.JSubstring(1);
				v.JSet(0, s);
				startSlash = true;
			} else startSlash = false;
			element = v.JGet(0);
			if (len > 1) {
				unparsedAttrs = new string[len - 1];
				for (int x = 1; x < len; x++)
					unparsedAttrs[x - 1] = v.JGet(x);
			} else
				unparsedAttrs = new string[0];
			if(logDEBUG) Logger.Debug(this, "Element = "+element);
		}

		internal ParsedTag Sanitize(HTMLParseContext pc) {
			TagVerifier tv =
				allowedTagsVerifiers.JGet(element.JToLowerCase());
			if(logDEBUG) Logger.Debug(this, "Got verifier: "+tv+" for "+element);
			if (tv == null) {
				if (deleteWierdStuff) {
					return null;
				} else {
					string err = "<!-- "+HTMLEncoder.Encode(L10n("unknownTag", "tag", element))+ " -->";
					if (!deleteErrors)
						ThrowFilterException(L10n("unknownTagLabel") + ' ' + err);
					return null;
				}
			}
			return tv.Sanitize(this, pc);
		}

		/*@Override*/ public override string ToString() {
			if (element == null)
				return "";
			StringBuilder sb = new StringBuilder("<");
			if (startSlash)
				sb.Append('/');
			sb.Append(element);
			if (unparsedAttrs != null) {
				int n = unparsedAttrs.Length;
				for (int i = 0; i < n; i++) {
					sb.Append(' ').Append(unparsedAttrs[i]);
				}
			}
			if (endSlash)
				sb.Append(" /");
			sb.Append('>');
			return sb.ToString();
		}

		public IDictionary<string,string> GetAttributesAsMap(){
			IDictionary<string,string> map=new JavaHashMap<string, string>();
			foreach (string attr in unparsedAttrs) {
				string name=attr.JSubstring(0,attr.JIndexOf('='));
				string value=attr.JSubstring(attr.JIndexOf('=')+2,attr.Length-1);
				map.JPut(name, value);
			}
			return map;
		}

		internal void Htmlwrite(TextWriter w,HTMLParseContext pc) {
			string s = ToString();
			if(pc.GetisXHTML())
			{
				if(ElementInfo.IsVoidElement(element) && s.JCharAt(s.Length-2)!='/')
				{
					s=s.JSubstring(0,s.Length-1)+" />";
				}
			}
			if (s != null) {
				w.Write(s);
			}
		}

		internal void Write(TextWriter w,HTMLParseContext pc) {
			if(!startSlash)
			{
				if(ElementInfo.TryAutoClose(element) && element.JEquals(pc.PeekTopElement()))
					pc.CloseXHTMLTag(element, w);
				if(pc.GetisXHTML() &&  !ElementInfo.IsVoidElement(element))
					pc.PushElementInStack(element);
				Htmlwrite(w,pc);
			}
			else
			{
				if(pc.GetisXHTML())
				{
					pc.CloseXHTMLTag(element, w);
				}
				else
				{
					Htmlwrite(w,pc);
				}
			}
		}
	}

	public static ISet<string> GetAllowedHTMLTags() {
		return JavaArrays.Unmodifiable(allowedHTMLTags);
	}

	private static readonly ISet<string> allowedHTMLTags = new HashSet<string>();
	internal static readonly IDictionary<string, TagVerifier> allowedTagsVerifiers =
		JavaArrays.UnmodifiableMap(GetAllowedTagVerifiers());
	private static readonly string[] emptyStringArray = new string[0];

	private static IDictionary<string, TagVerifier> GetAllowedTagVerifiers()
	{
		IDictionary<string, TagVerifier> allowedTagsVerifiers = new JavaHashMap<string, TagVerifier>();

		allowedTagsVerifiers.JPut("?xml", new XmlTagVerifier());
		allowedTagsVerifiers.JPut(
			"!doctype",
			new DocTypeTagVerifier("!doctype"));
		allowedTagsVerifiers.JPut("html", new HtmlTagVerifier());
		allowedTagsVerifiers.JPut(
			"head",
			new TagVerifier(
				"head",
				new string[] { "id" },
				// Don't support profiles.
				// We don't know what format they might be in, whether they will be parsed even though they have bogus MIME types (which seems likely), etc.
				new string[] { /*"profile"*/ },
				null,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"title",
			new TagVerifier("title", new string[] { "id" }));
		allowedTagsVerifiers.JPut("meta", new MetaTagVerifier());
		allowedTagsVerifiers.JPut(
			"body",
			new CoreTagVerifier(
				"body",
				new string[] { "bgcolor", "text", "link", "vlink", "alink" },
				null,
				new string[] { "background" },
				new string[] { "onload", "onunload" },
				emptyStringArray));
		string[] group =
			{ "div", "h1", "h2", "h3", "h4", "h5", "h6", "p", "caption" };
		foreach (string x in group)
			allowedTagsVerifiers.JPut(
				x,
				new CoreTagVerifier(
					x,
					new string[] { "align" },
					emptyStringArray,
					emptyStringArray,
					emptyStringArray,
					emptyStringArray));
		string[] group2 =
			{
				"abbr",
				"acronym",
				"address",
				"article",
				"aside",
				"b",
				"bdi",
				"bdo",
				"big",
				"center",
				"cite",
				"code",
				"dd",
				"details",
				"dfn",
				"dt",
				"em",
				"fieldset",
				"figcaption",
				"figure",
				"footer",
				"header",
				"hgroup",
				"i",
				"kbd",
				"listing",
				"main",
				"mark",
				"nav",
				"noframes",
				// Delete <noscript> / </noscript>. So we can at least see the non-scripting code.
				//"noscript",
				"plaintext",
				"rp",
				"rt",
				"ruby",
				"s",
				"samp",
				"section",
				"small",
				"span",
				"strike",
				"strong",
				"sub",
				"summary",
				"sup",
				"tt",
				"u",
				"var",
				"wbr",
				"xmp"};
		foreach (string x in group2)
			allowedTagsVerifiers.JPut(
				x,
				new CoreTagVerifier(
					x,
					emptyStringArray,
					emptyStringArray,
					emptyStringArray,
					emptyStringArray,
					emptyStringArray));
		allowedTagsVerifiers.JPut(
			"blockquote",
			new CoreTagVerifier(
				"blockquote",
				emptyStringArray,
				new string[] { "cite" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"q",
			new CoreTagVerifier(
				"q",
				emptyStringArray,
				new string[] { "cite" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"br",
			new BaseCoreTagVerifier(
				"br",
				new string[] { "clear" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"pre",
			new CoreTagVerifier(
				"pre",
				new string[] { "width", "xml:space" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"ins",
			new CoreTagVerifier(
				"ins",
				new string[] { "datetime" },
				new string[] { "cite" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"del",
			new CoreTagVerifier(
				"del",
				new string[] { "datetime" },
				new string[] { "cite" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"ul",
			new CoreTagVerifier(
				"ul",
				new string[] { "type", "compact" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"ol",
			new CoreTagVerifier(
				"ol",
				new string[] { "type", "compact", "start", "reversed" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"li",
			new CoreTagVerifier(
				"li",
				new string[] { "type", "value" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"dl",
			new CoreTagVerifier(
				"dl",
				new string[] { "compact" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"dir",
			new CoreTagVerifier(
				"dir",
				new string[] { "compact" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"menu",
			new CoreTagVerifier(
				"menu",
				new string[] { "compact" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"table",
			new CoreTagVerifier(
				"table",
				new string[] {
					"summary",
					"width",
					"border",
					"frame",
					"rules",
					"cellspacing",
					"cellpadding",
					"align",
					"bgcolor" },
				emptyStringArray,
				new string[] { "background" },
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"thead",
			new CoreTagVerifier(
				"thead",
				new string[] { "align", "char", "charoff", "valign" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"tfoot",
			new CoreTagVerifier(
				"tfoot",
				new string[] { "align", "char", "charoff", "valign" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"tbody",
			new CoreTagVerifier(
				"tbody",
				new string[] { "align", "char", "charoff", "valign" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"colgroup",
			new CoreTagVerifier(
				"colgroup",
				new string[] {
					"span",
					"width",
					"align",
					"char",
					"charoff",
					"valign" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"col",
			new CoreTagVerifier(
				"col",
				new string[] {
					"span",
					"width",
					"align",
					"char",
					"charoff",
					"valign" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"tr",
			new CoreTagVerifier(
				"tr",
				new string[] {
					"align",
					"char",
					"charoff",
					"valign",
					"bgcolor" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"th",
			new CoreTagVerifier(
				"th",
				new string[] {
					"abbr",
					"axis",
					"headers",
					"scope",
					"rowspan",
					"colspan",
					"align",
					"char",
					"charoff",
					"valign",
					"nowrap",
					"bgcolor",
					"width",
					"height" },
				emptyStringArray,
				new string[] { "background" },
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"td",
			new CoreTagVerifier(
				"td",
				new string[] {
					"abbr",
					"axis",
					"headers",
					"scope",
					"rowspan",
					"colspan",
					"align",
					"char",
					"charoff",
					"valign",
					"nowrap",
					"bgcolor",
					"width",
					"height" },
				emptyStringArray,
				new string[] { "background" },
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"a",
			new LinkTagVerifier(
				"a",
				new string[] {
					"accesskey",
					"tabindex",
					"name",
					"shape",
					"coords",
					"target" },
				emptyStringArray,
				emptyStringArray,
				new string[] { "onfocus", "onblur" }));
		allowedTagsVerifiers.JPut(
			"link",
			new LinkTagVerifier(
				"link",
				new string[] { "media", "target" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"base",
			new BaseHrefTagVerifier(
				"base",
				new string[] { "id", "target" },
				new string[] { /* explicitly sanitized by class */ }));
		allowedTagsVerifiers.JPut(
			"img",
			new CoreTagVerifier(
				"img",
				new string[] {
					"alt",
					"name",
					"height",
					"width",
					"ismap",
					"align",
					"border",
					"hspace",
					"vspace" },
				new string[] { "longdesc", "usemap" },
				new string[] { "src" },
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"map",
			new CoreTagVerifier(
				"map",
				new string[] { "name" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"area",
			new CoreTagVerifier(
				"area",
				new string[] {
					"accesskey",
					"tabindex",
					"shape",
					"coords",
					"nohref",
					"alt",
					"target" },
				new string[] { "href" },
				emptyStringArray,
				new string[] { "onfocus", "onblur" },
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"audio", // currently just minimal support
			new MediaTagVerifier(
				"audio",
				emptyStringArray,
				emptyStringArray, // uris
				new string[] { "src" }, // inline uris
				emptyStringArray,
				new string[] { // boolean attributes
					"preload",
					"controls",
					"loop"}));
		allowedTagsVerifiers.JPut(
			"video", // currently just minimal support
			new MediaTagVerifier(
				"video",
				new string[] {"width", "height" },
				emptyStringArray, // uris
				new string[] { "src", "poster" }, // inline uris
				emptyStringArray,
				new string[] { // boolean attributes
					"preload",
					"controls",
					"loop"}));
		allowedTagsVerifiers.JPut(
			"source", // currently just minimal support
			new MediaTagVerifier(
				"source",
				emptyStringArray, // media is disallowed because it might leak device info, type is disallowed because it could allow tricking a browser into interpreting a file with another mime-type.
				emptyStringArray, // uris
				new string[] { "src" }, // inline uris
				emptyStringArray,
				emptyStringArray));
		// TODO: param tag?
		// http://www.w3.org/TR/html4/struct/objects.html#h-13.3.2
		// applet tag PROHIBITED - we do not support applets
		allowedTagsVerifiers.JPut("style", new StyleTagVerifier());
		allowedTagsVerifiers.JPut(
			"font",
			new BaseCoreTagVerifier(
				"font",
				new string[] { "size", "color", "face" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"basefont",
			new BaseCoreTagVerifier(
				"basefont",
				new string[] { "size", "color", "face" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"hr",
			new CoreTagVerifier(
				"hr",
				new string[] { "align", "noshade", "size", "width" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"frameset",
			new CoreTagVerifier(
				"frameset",
				new string[] { "rows", "cols" },
				emptyStringArray,
				emptyStringArray,
				new string[] { "onload", "onunload" },
				emptyStringArray,
				false));
		allowedTagsVerifiers.JPut(
			"frame",
			new BaseCoreTagVerifier(
				"frame",
				new string[] {
					"name",
					"frameborder",
					"marginwidth",
					"marginheight",
					"noresize",
					"scrolling" },
				new string[]  { "longdesc" },
				new string[] { "src" },
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"iframe",
			new BaseCoreTagVerifier(
				"iframe",
				new string[] {
					"name",
					"frameborder",
					"marginwidth",
					"marginheight",
					"scrolling",
					"align",
					"height",
					"width" },
				new string[] { "longdesc"},
				new string[] { "src" },
				emptyStringArray));

		allowedTagsVerifiers.JPut(
			"form",
			new FormTagVerifier(
				"form",
				new string[] {
					"name" }, // FIXME add a whitelist filter for accept
					// All other attributes are handled by FormTagVerifier.
				new string[] { },
				new string[] { "onsubmit", "onreset" }));
		allowedTagsVerifiers.JPut(
			"input",
			new InputTagVerifier(
				"input",
				new string[] {
					"accesskey",
					"tabindex",
					"type",
					"name",
					"value",
					"checked",
					"disabled",
					"readonly",
					"size",
					"maxlength",
					"alt",
					"ismap",
					"accept",
					"align",
					"form" },
				new string[] { "usemap" },
				new string[] { "src" },
				new string[] { "onfocus", "onblur", "onselect", "onchange" }));
		allowedTagsVerifiers.JPut(
			"button",
			new CoreTagVerifier(
				"button",
				new string[] {
					"accesskey",
					"tabindex",
					"name",
					"value",
					"type",
					"disabled" },
				emptyStringArray,
				emptyStringArray,
				new string[] { "onfocus", "onblur" },
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"select",
			new CoreTagVerifier(
				"select",
				new string[] {
					"name",
					"size",
					"multiple",
					"disabled",
					"tabindex" },
				emptyStringArray,
				emptyStringArray,
				new string[] { "onfocus", "onblur", "onchange" },
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"optgroup",
			new CoreTagVerifier(
				"optgroup",
				new string[] { "disabled", "label" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"option",
			new CoreTagVerifier(
				"option",
				new string[] { "selected", "disabled", "label", "value" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"textarea",
			new CoreTagVerifier(
				"textarea",
				new string[] {
					"accesskey",
					"tabindex",
					"name",
					"rows",
					"cols",
					"disabled",
					"readonly" },
				emptyStringArray,
				emptyStringArray,
				new string[] { "onfocus", "onblur", "onselect", "onchange" },
				emptyStringArray));
		allowedTagsVerifiers.JPut(
				"meter",
				new CoreTagVerifier(
						"meter",
						new string[] {
								"form",
								"high",
								"low",
								"max",
								"min",
								"optimum",
								"value" },
						emptyStringArray,
						emptyStringArray,
						emptyStringArray,
						emptyStringArray));
		allowedTagsVerifiers.JPut(
				"progress",
				new CoreTagVerifier(
						"progress",
						new string[] {
								"max",
								"value" },
						emptyStringArray,
						emptyStringArray,
						emptyStringArray,
						emptyStringArray));
		allowedTagsVerifiers.JPut(
			"isindex",
			new BaseCoreTagVerifier(
				"isindex",
				new string[] { "prompt" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"label",
			new CoreTagVerifier(
				"label",
				new string[] { "for", "accesskey" },
				emptyStringArray,
				emptyStringArray,
				new string[] { "onfocus", "onblur" },
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"legend",
			new CoreTagVerifier(
				"legend",
				new string[] { "accesskey", "align" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut("script", new ScriptTagVerifier());
		/* MathML 3.0 support for presentation markup, deprecated attributes
		 * not included so don't try using them. xref not supported as it is
		 * mainly used to link presentation and content in parallel markup.
		 *
		 * Content markup not supported as it is larger and presumably not
		 * used that much, and **HAS SECURITY ISSUES**: Content markup uses
		 * Content Dictionaries, which by default are loaded from a default
		 * URL on the web.
		 * See attributes: cdgroup, definitionURL, cd.
		 * Elements: csymbol, annotation, annotation-xml. */
		allowedTagsVerifiers.JPut(
			"math",
			new CoreTagVerifier(
				"math",
				new string[] {
					"accent",
					"accentunder",
					"align",
					"alignmentscope",
					"altimg-height",
					"altimg-valign",
					"altimg-width",
					"alttext",
					"bevelled",
					"charalign",
					"charspacing",
					"close",
					"columnalign",
					"columnlines",
					"columnspacing",
					"columnspan",
					"columnwidth",
					"crossout",
					"decimalpoint",
					"depth",
					"denomalign",
					"dir",
					"display",
					"displaystyle",
					"edge",
					"equalcolumns",
					"equalrows",
					"fence",
					"form",
					"frame",
					"framespacing",
					"groupalign",
					"height",
					"indentalign",
					"indentalignfirst",
					"indentalignlast",
					"indentshift",
					"indentshiftfirst",
					"indentshiftlast",
					"indenttarget",
					"infixlinebreakstyle",
					"largeop",
					"leftoverhang",
					"length",
					"linebreak",
					"linebreakmultchar",
					"linebreakstyle",
					"lineleading",
					"location",
					"lquote",
					"lspace",
					"linethickness",
					"longdivstyle",
					"mathbackground",
					"mathcolor",
					"mathsize",
					"mathvariant",
					"maxsize",
					"maxwidth",
					"minlabelspacing",
					"minsize",
					"movablelimits",
					"mslinethickness",
					"notation",
					"numalign",
					"open",
					"overflow",
					"position",
					"rightoverhang",
					"rowalign",
					"rowlines",
					"rowspacing",
					"rowspan",
					"rquote",
					"rspace",
					"scriptlevel",
					"scriptminsize",
					"scriptsizemultiplier",
					"separator",
					"separators",
					"shift",
					"side",
					"stackalign",
					"stretchy",
					"subscriptshift",
					"superscriptshift",
					"symmetric",
					"voffset",
					"width" },
				new string[] { "href" },
				new string[] { "altimg" },
				emptyStringArray,
                emptyStringArray));
		//MathML Presentation tags follow
		string[] mathmlempty =
			{
				"mprescripts",
				"none"};
		foreach (string x in mathmlempty)
			allowedTagsVerifiers.JPut(
				x,
				new CoreTagVerifier(
					x,
					emptyStringArray,
					emptyStringArray,
					emptyStringArray,
					emptyStringArray,
					emptyStringArray));
		string[] mathmlpresent =
			{
				"merror",
				"mphantom",
				"mroot",
				"msqrt"};
		foreach (string x in mathmlpresent)
			allowedTagsVerifiers.JPut(
				x,
				new CoreTagVerifier(
					x,
					new string[] { "mathbackground", "mathcolor" },
					new string[] { "href" },
					emptyStringArray,
					emptyStringArray,
					emptyStringArray));
		allowedTagsVerifiers.JPut(
			"msub",
			new CoreTagVerifier(
				"msub",
				new string[] { "mathbackground", "mathcolor", "subscriptshift" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
                    emptyStringArray));
		allowedTagsVerifiers.JPut(
			"msup",
			new CoreTagVerifier(
				"msup",
				new string[] { "mathbackground", "mathcolor", "superscriptshift" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
					emptyStringArray));
		string[] mathmlscripts =
			{
				"msubsup",
				"mmultiscripts"};
		foreach (string x in mathmlscripts)
			allowedTagsVerifiers.JPut(
				x,
				new CoreTagVerifier(
					x,
					new string[] { "mathbackground", "mathcolor", "subscriptshift", "superscriptshift" },
					new string[] { "href" },
					emptyStringArray,
					emptyStringArray,
					emptyStringArray));
		allowedTagsVerifiers.JPut(
		    "msrow",
			new CoreTagVerifier(
				"msrow",
				new string[] { "mathbackground", "mathcolor", "position" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
					emptyStringArray));
		allowedTagsVerifiers.JPut(
			"msgroup",
			new CoreTagVerifier(
				"msgroup",
				new string[] { "mathbackground", "mathcolor", "position", "shift" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
					emptyStringArray));
		allowedTagsVerifiers.JPut(
			"menclose",
			new CoreTagVerifier(
				"menclose",
				new string[] { "mathbackground", "mathcolor", "notation" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
					emptyStringArray));
		allowedTagsVerifiers.JPut(
			"msline",
			new CoreTagVerifier(
				"msline",
				new string[] { "leftoverhang", "length", "mathbackground", "mathcolor", "mslinethickness", "position", "rightoverhang" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
					emptyStringArray));
		allowedTagsVerifiers.JPut(
			"maligngroup",
			new CoreTagVerifier(
				"maligngroup",
				new string[] { "groupalign", "mathbackground", "mathcolor" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
					emptyStringArray));
		allowedTagsVerifiers.JPut(
			"malignmark",
			new CoreTagVerifier(
				"malignmark",
				new string[] { "edge", "mathbackground", "mathcolor" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
					emptyStringArray));
		allowedTagsVerifiers.JPut(
			"mrow",
			new CoreTagVerifier(
				"mrow",
				new string[] { "dir", "mathbackground", "mathcolor" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
					emptyStringArray));
		string[] mathmlitem =
			{
				"mi",
				"mn",
				"mtext"};
		foreach (string x in mathmlitem)
			allowedTagsVerifiers.JPut(
				x,
				new CoreTagVerifier(
					x,
					new string[] { "dir", "mathbackground", "mathcolor", "mathsize", "mathvariant" },
					new string[] { "href" },
					emptyStringArray,
					emptyStringArray,
					emptyStringArray));
	    allowedTagsVerifiers.JPut(
			"ms",
			new CoreTagVerifier(
				"ms",
				new string[] { "dir", "lquote", "mathbackground", "mathcolor", "mathsize", "mathvariant", "rquote" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
					emptyStringArray));
		allowedTagsVerifiers.JPut(
			"mpadded",
			new CoreTagVerifier(
				"mpadded",
				new string[] { "depth", "height", "lspace", "mathbackground", "mathcolor", "voffset", "width" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
					emptyStringArray));
		allowedTagsVerifiers.JPut(
			"mspace",
			new CoreTagVerifier(
				"mspace",
				new string[] {
					"depth",
					"dir",
					"height",
					"indentalign",
					"indentalignfirst",
					"indentalignlast",
					"indentshift",
					"indentshiftfirst",
					"indentshiftlast",
					"indenttarget",
					"linebreak",
					"mathbackground",
					"mathcolor",
					"mathsize",
					"mathvariant",
					"width" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
					emptyStringArray));
		allowedTagsVerifiers.JPut(
			"mscarry",
			new CoreTagVerifier(
				"mscarry",
				new string[] { "crossout", "location", "mathbackground", "mathcolor" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
					emptyStringArray));
		allowedTagsVerifiers.JPut(
			"mscarries",
			new CoreTagVerifier(
				"mscarries",
				new string[] { "crossout", "location", "mathbackground", "mathcolor", "position", "scriptsizemultiplier" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
					emptyStringArray));
		string[] mathmltr =
			{
				"mtr",
				"mlabeledtr"};
		foreach (string x in mathmltr)
			allowedTagsVerifiers.JPut(
				x,
				new CoreTagVerifier(
					x,
					new string[] { "columnalign", "groupalign", "mathbackground", "mathcolor", "rowalign" },
					new string[] { "href" },
					emptyStringArray,
					emptyStringArray,
					emptyStringArray));
		allowedTagsVerifiers.JPut(
			"mtd",
			new CoreTagVerifier(
				"mtd",
				new string[] { "columnalign", "columnspan", "groupalign", "mathbackground", "mathcolor", "rowalign", "rowspan" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
					emptyStringArray));
		allowedTagsVerifiers.JPut(
			"mfenced",
			new CoreTagVerifier(
				"mfenced",
				new string[] { "close", "mathbackground", "mathcolor", "open", "separators" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
					emptyStringArray));
		allowedTagsVerifiers.JPut(
			"mfrac",
			new CoreTagVerifier(
				"mfrac",
				new string[] { "bevelled", "denomalign", "linethickness", "mathbackground", "mathcolor", "numalign" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"mglyph",
			new CoreTagVerifier(
				"mglyph",
				new string[] { "alt", "height", "mathbackground", "mathcolor", "valign", "width" },
				new string[] { "href" },
				new string[] { "src" },
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"mstack",
			new CoreTagVerifier(
				"mstack",
				new string[] { "align", "charalign", "charspacing", "mathbackground", "mathcolor", "stackalign" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"mlongdiv",
			new CoreTagVerifier(
				"mlongdiv",
				new string[] { "align", "charalign", "charspacing", "longdivstyle", "mathbackground", "mathcolor", "stackalign" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
		    "mtable",
			new CoreTagVerifier(
				"mtable",
				new string[] {
					"align",
					"alignmentscope",
					"columnalign",
					"columnlines",
					"columnspacing",
					"columnwidth",
					"displaystyle",
					"equalcolumns",
					"equalrows",
					"frame",
					"framespacing",
					"groupalign",
					"mathbackground",
					"mathcolor",
					"minlabelspacing",
					"rowalign",
					"rowlines",
					"rowspacing",
					"side",
					"width" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"munder",
			new CoreTagVerifier(
				"munder",
				new string[] { "accentunder", "align", "mathbackground", "mathcolor" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"mo",
			new CoreTagVerifier(
				"mo",
				new string[] {
					"accent",
					"dir",
					"fence",
					"form",
					"indentalign",
					"indentalignfirst",
					"indentalignlast",
					"indentshift",
					"indentshiftfirst",
					"indentshiftlast",
					"indenttarget",
					"largeop",
					"linebreak",
					"linebreakmultchar",
					"linebreakstyle",
					"lineleading",
					"lspace",
					"mathbackground",
					"mathcolor",
					"mathsize",
					"mathvariant",
					"maxsize",
					"minsize",
					"movablelimits",
					"rspace",
					"separator",
					"stretchy",
					"symmetric" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"mover",
			new CoreTagVerifier(
				"mover",
				new string[] { "accent", "align", "mathbackground", "mathcolor" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"munderover",
			new CoreTagVerifier(
				"munderover",
				new string[] { "accent", "accentunder", "align", "mathbackground", "mathcolor" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		allowedTagsVerifiers.JPut(
			"mstyle",
			new CoreTagVerifier(
				"mstyle",
				new string[] {
					"accent",
					"accentunder",
					"align",
					"alignmentscope",
					"bevelled",
					"charalign",
					"charspacing",
					"close",
					"columnalign",
					"columnlines",
					"columnspacing",
					"columnspan",
					"columnwidth",
					"crossout",
					"decimalpoint",
					"depth",
					"denomalign",
					"dir",
					"displaystyle",
					"edge",
					"equalcolumns",
					"equalrows",
					"fence",
					"form",
					"frame",
					"framespacing",
					"groupalign",
					"height",
					"indentalign",
					"indentalignfirst",
					"indentalignlast",
					"indentshift",
					"indentshiftfirst",
					"indentshiftlast",
					"indenttarget",
					"infixlinebreakstyle",
					"largeop",
					"leftoverhang",
					"length",
					"linebreak",
					"linebreakmultchar",
					"linebreakstyle",
					"lineleading",
					"location",
					"lquote",
					"lspace",
					"linethickness",
					"longdivstyle",
					"mathbackground",
					"mathcolor",
					"mathsize",
					"mathvariant",
					"maxsize",
					"minlabelspacing",
					"minsize",
					"movablelimits",
					"mslinethickness",
					"notation",
					"numalign",
					"open",
					"position",
					"rightoverhang",
					"rowalign",
					"rowlines",
					"rowspacing",
					"rowspan",
					"rquote",
					"rspace",
					"scriptlevel",
					"scriptminsize",
					"scriptsizemultiplier",
					"separator",
					"separators",
					"shift",
					"side",
					"stackalign",
					"stretchy",
					"subscriptshift",
					"superscriptshift",
					"symmetric",
					"voffset",
					"width" },
				new string[] { "href" },
				emptyStringArray,
				emptyStringArray,
				emptyStringArray));
		// <maction> would go here though it seems a bit pointless and may require extra filtering
		// MathML content tags would go here if anyone used them

		return allowedTagsVerifiers;
	}

	internal class TagVerifier {
		private readonly string tag;
		//Attributes which need no sanitation
		private readonly HashSet<string> allowedAttrs;
		//Attributes which will be sanitized by child classes
		protected internal readonly HashSet<string> parsedAttrs;
		private readonly HashSet<string> uriAttrs;
		private readonly HashSet<string> inlineURIAttrs;
		internal HashSet<string> booleanAttrs;
		private readonly HashSet<string> allowedRole;

		internal TagVerifier(string tag, string[] allowedAttrs) : this(tag, allowedAttrs, null, null, null) {
		}

		internal TagVerifier(string tag, string[] allowedAttrs, string[] uriAttrs, string[] inlineURIAttrs, string[] booleanAttrs) {
			this.tag = tag;
			this.allowedAttrs = new HashSet<string>();
			this.parsedAttrs = new HashSet<string>();
			if (allowedAttrs != null) {
				this.allowedAttrs.JAddAll(JavaArrays.AsList(allowedAttrs));
			}
			this.uriAttrs = new HashSet<string>();
			if (uriAttrs != null) {
				this.uriAttrs.JAddAll(JavaArrays.AsList(uriAttrs));
			}
			this.inlineURIAttrs = new HashSet<string>();
			if (inlineURIAttrs != null) {
				this.inlineURIAttrs.JAddAll(JavaArrays.AsList(inlineURIAttrs));
			}
			this.booleanAttrs = new HashSet<string>();
			if (booleanAttrs != null) {
				this.booleanAttrs.JAddAll(JavaArrays.AsList(booleanAttrs));
			}
			// https://w3c.github.io/aria/
			this.allowedRole = new HashSet<string>(JavaArrays.AsList("alert","alertdialog","application","article",
				"banner","blockquote","button",
				"caption","cell","checkbox","code","columnheader","combobox","command","comment","complementary","composite","contentinfo",
				"definition","deletion","dialog","directory","document",
				"emphasis",
				"feed","figure","form",
				"generic","grid","gridcell","group",
				"heading",
				"image","img","input","insertion",
				"landmark","link","list","listbox","listitem","log",
				"main","mark","marquee","math","menu","menubar","menuitem","menuitemcheckbox","menuitemradio","meter",
				"navigation","none","note",
				"option",
				"paragraph","presentation","progressbar",
				"radio","radiogroup","range","region","roletype","row","rowgroup","rowheader",
				"scrollbar","search","searchbox","section","sectionhead","select","separator","slider","spinbutton","status","strong","structure","subscript","suggestion","superscript","switch",
				"tab","table","tablist","tabpanel","term","textbox","time","timer","toolbar","tooltip","tree","treegrid","treeitem",
				"widget","window"));
		}

		internal virtual ParsedTag Sanitize(ParsedTag t, HTMLParseContext pc) {
			/** Map contains the attributes, in order. The key is always the name
			 * of the attribute, but the value can be a raw Object if it has no value.
			 * "src" is different to "src=". Arguably we should probably use null in
			 * the first case and "" in the second case ... FIXME */
			IDictionary<string, object> h = new OrderedDictionary<string, object>();
			bool equals = false;
			string prevX = "";
			if (t.unparsedAttrs != null)
				foreach (string s__ in t.unparsedAttrs) { string s = s__;
					if (equals) {
						equals = false;
						s = StripQuotes(s);
						h.JRemove(prevX);
						h.JPut(prevX, s);
						prevX = "";
					} else {
						int idx = s.JIndexOf('=');
						if (idx == s.Length - 1) {
							equals = true;
							if (idx == 0) {
								// prevX already set
							} else {
								prevX = s.JSubstring(0, s.Length - 1);
								prevX = prevX.JToLowerCase();
							}
						} else if (idx > -1) {
							string x = s.JSubstring(0, idx);
							if (x.JIsEmpty())
								x = prevX;
							x = x.JToLowerCase();
							string y;
							if (idx == s.Length - 1)
								y = "";
							else
								y = s.JSubstring(idx + 1, s.Length);
							y = StripQuotes(y);
							h.JRemove(x);
							h.JPut(x, y);
							prevX = x;
						} else {
							h.JRemove(s);
							h.JPut(s, new object());
							prevX = s;
						}
					}
				}
			h = SanitizeHash(h, t, pc);
			if (h == null) return null;
			//Remove any blank entries
			foreach (var key in h.Where(entry => entry.Value == null || entry.Value.JEquals("") && pc.isXHTML).Select(e => e.Key).ToList()) h.Remove(key);
			//If the tag has no attributes, and this is not allowable, remove it
            if(h.JIsEmpty() && ExpungeTagIfNoAttributes()) return null;
			if (t.startSlash)
				return new ParsedTag(t, (string[])null);
			string[] outAttrs = new string[h.Count];
			int i = 0;
			foreach (KeyValuePair<string, object> entry in h) {
				string x = entry.Key;
				object o = entry.Value;
				string y;
				if (o is string)
					y = (string) o;
				else
					y = null;
				StringBuilder @out = new StringBuilder(x);
				if (y != null)
					@out.Append( "=\"" ).Append( y ).Append( '"' );
				outAttrs[i++] = @out.ToString();
			}
			return new ParsedTag(t, outAttrs);
		}

		internal virtual IDictionary<string, object> SanitizeHash(IDictionary<string, object> h,
			ParsedTag p,
			HTMLParseContext pc) {
			IDictionary<string, object> hn = new OrderedDictionary<string, object>();
			foreach (KeyValuePair<string, object> entry in h) {
				if(logDEBUG) Logger.Debug(this, "HTML Filter is sanitizing: "+entry.Key+" = "+entry.Value);
				string x = entry.Key;
				object o = entry.Value;

				bool inline = inlineURIAttrs.JContains(x);

				//URI attributes require additional processing
				if (inline || uriAttrs.JContains(x)) {
					if(!inline) {
						if(logMINOR) Logger.Minor(this, "Non-inline URI attribute: "+x);
					} else {
						if(logMINOR) Logger.Minor(this, "Inline URI attribute: "+x);
					}
					// URI
					if (o is string) {
						// Java's URL handling doesn't seem suitable
						string uri = (string) o;
						uri = HTMLDecoder.Decode(uri);
						uri = HtmlSanitizeURI(uri, null, null, null, pc.cb, pc, inline);
						if (uri == null) {
							continue;
						}
						uri = HTMLEncoder.Encode(uri);
						o = uri;
					}
					// FIXME: rewrite absolute URLs, handle ?date= etc
					if(logDEBUG) Logger.Debug(this, "HTML Filter is putting "+(inline?"inline":"")+" uri attribute: "+x+" =  "+o);
					hn.JPut(x, o);
					continue;
				}

				/*We create a placeholder for each parsed attribute in the
				 * sanitized output. This ensures the order of the attributes.
				 * Subclasses will take care of parsing and replacing these values.
				 * If they don't, we'll remove the placeholder later.*/
				if(parsedAttrs.JContains(x)) {
					hn.JPut(x, null);
					continue;
				}

				/*If the attribute is to be passed through without sanitation*/
				if(allowedAttrs.JContains(x)) {
					hn.JPut(x, o);
					continue;
				}
				/*Boolean attributes must either be empty or equal to their own name*/
				if(booleanAttrs.JContains(x)) {
					string value = null;
					if(o is string ) value = (string) o;
					if((value != null && value.JEqualsIgnoreCase(x)) || (!pc.isXHTML && o == null)) {
						hn.JPut(x, o);
						continue;
					}
				}
				// lang, xml:lang and dir can go on anything
				// lang or xml:lang = language [ "-" country [ "-" variant ] ]
				// The variant can be just about anything; no way to test (avian)
				if (x.JEquals("xml:lang") ||x.JEquals("lang") || (x.JEquals("dir") && (o is string) && (((string)o).JEqualsIgnoreCase("ltr") || ((string)o).JEqualsIgnoreCase("rtl") || ((string)o).JEqualsIgnoreCase("auto")))) {
					if(logDEBUG) Logger.Debug(this, "HTML Filter is putting attribute: "+x+" =  "+o);
					hn.JPut(x, o);
				}
				// ARIA properties
				// role can be set on any element
				if (x.JEquals("role") && o is string) {
					if(allowedRole.JContains((string)o)) {
						hn.JPut(x, o);
					}
				}
			}
			return hn;
		}

		/*If this function returns true, this tag will be removed from
		 * the sanitized output if it has no attributes*/
		protected internal virtual bool ExpungeTagIfNoAttributes() {
			return false;
		}
	}

	internal static string StripQuotes(string s) {
		string quotes = "\"'";
		if (s.Length >= 2) {
			int n = quotes.Length;
			for (int x = 0; x < n; x++) {
				char cc = quotes.JCharAt(x);
				if ((s.JCharAt(0) == cc) && (s.JCharAt(s.Length - 1) == cc)) {
					if (s.Length > 2)
						s = s.JSubstring(1, s.Length - 1);
					else
						s = "";
					break;
				}
			}
		}
		return s;
	}

	//	static String[] titleString = new String[] {"title"};

	internal abstract class ScriptStyleTagVerifier : TagVerifier {
		internal ScriptStyleTagVerifier(
			string tag,
			string[] allowedAttrs,
			string[] uriAttrs) : base(tag, allowedAttrs, uriAttrs, null, null) {
		}

		protected internal abstract void SetStyle(bool b, HTMLParseContext pc);

		protected internal abstract bool GetStyle(HTMLParseContext pc);

		protected internal abstract void ProcessStyle(HTMLParseContext pc);

		internal override IDictionary<string, object> SanitizeHash(IDictionary<string, object> h,
			ParsedTag p,
			HTMLParseContext pc) {
			IDictionary<string, object> hn = base.SanitizeHash(h, p, pc);
			if (p.startSlash) {
				return Finish(h, hn, pc);
			} else {
				return Start(h, hn, pc);
			}
		}

		IDictionary<string, object> Finish(IDictionary<string, object> h, IDictionary<string, object> hn,
			HTMLParseContext pc) {
			if(logDEBUG) Logger.Debug(this, "Finishing script/style");
			// Finishing
			SetStyle(false, pc);
			pc.styleScriptRecurseCount--;
			if (pc.styleScriptRecurseCount < 0) {
				if (deleteErrors)
					pc.writeAfterTag.Append(
						"<!-- " + L10n("tooManyNestedStyleOrScriptTags") + " -->");
				else
					ThrowFilterException(L10n("tooManyNestedStyleOrScriptTagsLong"));
				return null;
			}
			if(!pc.killStyle) {
				ProcessStyle(pc);
				pc.writeStyleScriptWithTag = true;
			} else {
				pc.killStyle = false;
				pc.currentStyleScriptChunk = "";
			}
			pc.expectingBadComment = false;
			// Pass it on, no params for </style>
			return hn;
		}

		IDictionary<string, object> Start(IDictionary<string, object> h, IDictionary<string, object> hn, HTMLParseContext pc)
		        {
			if(logDEBUG) Logger.Debug(this, "Starting script/style");
			pc.styleScriptRecurseCount++;
			if (pc.styleScriptRecurseCount > 1) {
				if (deleteErrors)
					pc.writeAfterTag.Append("<!-- " + L10n("tooManyNestedStyleOrScriptTags") + " -->");
				else
					ThrowFilterException(L10n("tooManyNestedStyleOrScriptTagsLong"));
				return null;
			}
			SetStyle(true, pc);
			string type = GetHashString(h, "type");
			if (type != null) {
				if (!type.JEqualsIgnoreCase("text/css") /* FIXME */
					) {
					pc.killStyle = true;
					pc.expectingBadComment = true;
					return null; // kill the tag
				}
				hn.JPut("type", "text/css");
			}
			return hn;
		}
	}

	internal class StyleTagVerifier : ScriptStyleTagVerifier {
		internal StyleTagVerifier() : base(
				"style",
				new string[] { "id", "media", "title", "xml:space" },
				emptyStringArray) {
		}

		protected internal override void SetStyle(bool b, HTMLParseContext pc) {
			pc.inStyle = b;
		}

		protected internal override bool GetStyle(HTMLParseContext pc) {
			return pc.inStyle;
		}

		protected internal override void ProcessStyle(HTMLParseContext pc) {
			try {
				pc.currentStyleScriptChunk =
					SanitizeStyle(pc.currentStyleScriptChunk, pc.cb, pc, false);
			} catch (DataFilterException e) {
				Logger.Error(this, "Error parsing style: "+e, e);
				pc.currentStyleScriptChunk = "";
			}
		}
	}

	internal class ScriptTagVerifier : ScriptStyleTagVerifier {
		internal ScriptTagVerifier() : base(
				"script",
				new string[] {
					"id",
					"charset",
					"type",
					"language",
					"defer",
					"xml:space" },
				new string[] { "src" }) {
			/*
			 * FIXME: src not supported type ignored (we will need to check
			 * this when if/when we support scripts charset ignored
			 */
		}

		internal override IDictionary<string, object> SanitizeHash(IDictionary<string, object> hn, ParsedTag p, HTMLParseContext pc)
		        {
			// Call parent so we swallow the scripting
			base.SanitizeHash(hn, p, pc);
			return null; // Lose the tags
		}

		protected internal override void SetStyle(bool b, HTMLParseContext pc) {
			pc.inScript = b;
		}

		protected internal override bool GetStyle(HTMLParseContext pc) {
			return pc.inScript;
		}

		protected internal override void ProcessStyle(HTMLParseContext pc) {
			pc.currentStyleScriptChunk =
				SanitizeScripting(pc.currentStyleScriptChunk);
		}
	}

	internal class BaseCoreTagVerifier : TagVerifier {
		private static readonly string[] locallyVerifiedAttrs = new string[] {
			"id",
			"class",
			"style"
		};

		internal BaseCoreTagVerifier(
			string tag,
			string[] allowedAttrs,
			string[] uriAttrs,
			string[] inlineURIAttrs, string[] booleanAttrs) : base(tag, allowedAttrs, uriAttrs, inlineURIAttrs, booleanAttrs) {
			allowedHTMLTags.JAdd(tag);
			this.parsedAttrs.JAddAll(JavaArrays.AsList(locallyVerifiedAttrs));
		}

		internal override IDictionary<string, object> SanitizeHash(IDictionary<string, object> h,
			ParsedTag p,
			HTMLParseContext pc) {
			IDictionary<string, object> hn = base.SanitizeHash(h, p, pc);
			// %i18n dealt with by TagVerifier
			// %coreattrs
			string id = GetHashString(h, "id");
			if (id != null) {
				hn.JPut("id", id);
				// hopefully nobody will be stupid enough to encode URLs into
				// the unique ID... :)
			}
			string classNames = GetHashString(h, "class");
			if (classNames != null) {
				hn.JPut("class", classNames);
				// ditto
			}
			string style = GetHashString(h, "style");
			if (style != null) {
				style = SanitizeStyle(style, pc.cb, pc, true);
				if (style != null)
					style = EscapeQuotes(style);
				if (style != null)
					hn.JPut("style", style);
			}
			string title = GetHashString(h, "title");
			if (title != null) {
				// PARANOIA: title is PLAIN TEXT, right? In all user agents? :)
				hn.JPut("title", title);
			}
			return hn;
		}
	}

	internal class CoreTagVerifier : BaseCoreTagVerifier {
		private readonly HashSet<string> eventAttrs;
		private static readonly string[] stdEvents =
			new string[] {
				"onclick",
				"ondblclick",
				"onmousedown",
				"onmouseup",
				"onmouseover",
				"onmousemove",
				"onmouseout",
				"onkeypress",
				"onkeydown",
				"onkeyup",
				"onload",
				"onfocus",
				"onblur",
				"oncontextmenu",
				"onresize",
				"onscroll",
				"onunload",
				"onmouseenter",
				"onchange",
				"onreset",
				"onselect",
				"onsubmit",
				"onerror",
			};

		internal CoreTagVerifier(
			string tag,
			string[] allowedAttrs,
			string[] uriAttrs,
			string[] inlineURIAttrs,
			string[] eventAttrs,
            string[] booleanAttrs) : this(tag, allowedAttrs, uriAttrs, inlineURIAttrs, eventAttrs, booleanAttrs, true) {
		}

		internal CoreTagVerifier(
			string tag,
			string[] allowedAttrs,
			string[] uriAttrs,
			string[] inlineURIAttrs,
			string[] eventAttrs,
			string[] booleanAttrs, bool addStdEvents) : base(tag, allowedAttrs, uriAttrs, inlineURIAttrs, booleanAttrs) {
			this.eventAttrs = new HashSet<string>();
			if (eventAttrs != null) {
				foreach (string eventAttr in eventAttrs) {
					this.eventAttrs.JAdd(eventAttr);
					this.parsedAttrs.JAdd(eventAttr);
				}
			}
			if (addStdEvents) {
				foreach (string stdEvent in stdEvents) {
					this.eventAttrs.JAdd(stdEvent);
					this.parsedAttrs.JAdd(stdEvent);
				}
			}
		}

		internal override IDictionary<string, object> SanitizeHash(IDictionary<string, object> h,
			ParsedTag p,
			HTMLParseContext pc) {
			IDictionary<string, object> hn = base.SanitizeHash(h, p, pc);
			// events (default and added)
			foreach (string name in eventAttrs) {
				string arg = GetHashString(h, name);
				if (arg != null) {
					arg = SanitizeScripting(arg);
					if (arg != null)
						hn.JPut(name, arg);
				}
			}

			return hn;
		}
	}

	internal class LinkTagVerifier : CoreTagVerifier {
		private static readonly string[] locallyVerifiedAttrs = new string[] {
			"type",
			"charset",
			"rel",
			"rev",
			"media",
			"hreflang",
			"href"
		};

		internal LinkTagVerifier(
			string tag,
			string[] allowedAttrs,
			string[] uriAttrs,
			string[] inlineURIAttrs,
			string[] eventAttrs) : base(tag, allowedAttrs, uriAttrs, inlineURIAttrs, eventAttrs, null) {
			this.parsedAttrs.JAddAll(JavaArrays.AsList(locallyVerifiedAttrs));
		}

		internal override IDictionary<string, object> SanitizeHash(IDictionary<string, object> h,
			ParsedTag p,
			HTMLParseContext pc) {
			IDictionary<string, object> hn = base.SanitizeHash(h, p, pc);
			string hreflang = GetHashString(h, "hreflang");
			string charset = null;
			string maybecharset = null;
			string type = GetHashString(h, "type");
			if (type != null) {
				string[] typesplit = SplitType(type);
				type = typesplit[0];
				if ((typesplit[1] != null) && !typesplit[1].JIsEmpty()) {
					charset = typesplit[1];
				}
				if(logDEBUG)
					Logger.Debug(
							this,
							"Processing link tag, type="
							+ type
							+ ", charset="
							+ charset);
			}
			string c = GetHashString(h, "charset");
			if (c != null)
				charset = c;
			if(charset != null) {
				try {
					charset = URLDecoder.Decode(charset, false);
				} catch (URLEncodedFormatException e) {
					charset = null;
				}
			}
			if(charset != null && charset.JIndexOf('&') != -1)
				charset = null;
			if(charset != null && !JavaCharsets.IsSupported(charset))
				charset = null;

			// Is it a style sheet?
			// Also, sanitise rel type
			// If neither rel nor rev, return null

			string rel = GetHashString(h, "rel");

			string parsedRel = "", parsedRev = "";
			bool isStylesheet = false;
			bool isIcon = false;

			if(rel != null) {

				rel = rel.JToLowerCase();

				JavaStringTokenizer tok = new JavaStringTokenizer(rel, " ");
				int i=0;
				string prevToken = null;
				StringBuilder sb = new StringBuilder(rel.Length);
				while (tok.HasMoreTokens()) {
					string token = tok.NextToken();
					if(token.JEqualsIgnoreCase("stylesheet")) {
						isStylesheet = true;
						if(!((i == 0 || i == 1 && prevToken != null && prevToken.JEqualsIgnoreCase("alternate"))))
							return null;
						if(tok.HasMoreTokens())
							return null; // Disallow extra tokens after "stylesheet"
					} else if (token.JEqualsIgnoreCase("icon")) {
						isIcon = true;
					} else if(!IsStandardLinkType(token)) continue;

					i++;
					if(sb.Length == 0)
						sb.Append(token);
					else {
						sb.Append(' ');
						sb.Append(token);
					}
					prevToken = token;
				}

				parsedRel = sb.ToString();
			}

			string rev = GetHashString(h, "rev");
			if(rev != null) {

				StringBuilder sb = new StringBuilder(rev.Length);
				rev = rev.JToLowerCase();

				JavaStringTokenizer tok = new JavaStringTokenizer(rev, " ");
				sb = new StringBuilder(rev.Length);

				while (tok.HasMoreTokens()) {
					string token = tok.NextToken();
					if(!IsStandardLinkType(token)) continue;
					if(sb.Length == 0)
						sb.Append(token);
					else {
						sb.Append(' ');
						sb.Append(token);
					}
				}


				parsedRev = sb.ToString();

			}

			// Allow no rel or rev, even on <link>, as per HTML spec.

			if(!parsedRel.JIsEmpty())
				hn.JPut("rel", parsedRel);
			if(!parsedRev.JIsEmpty())
				hn.JPut("rev", parsedRev);

			if(rel != null) {
				if(rel.JEquals("stylesheet") || rel.JEquals("alternate stylesheet"))
					isStylesheet = true;
			} else {
				// Not a stylesheet.
				if(type != null && type.JStartsWith("text/css"))
					return null; // Not a stylesheet, so can't take a stylesheet type.
			}

			if(isStylesheet) {
				if(charset == null) {
					// Browser will use the referring document's charset if there
					// is no BOM and we don't specify one in HTTP.
					// So we need to pass this information to the filter.
					// We cannot force the mime type with the charset, because if
					// we do that, we might be wrong - if there is a BOM or @charset
					// we want to use that. E.g. chinese pages might have the
					// page in GB18030 and the borrowed CSS in ISO-8859-1 or UTF-8.
					maybecharset = pc.charset;
				}
				string media = GetHashString(h, "media");
				if(media != null)
					media = CSSReadFilter.FilterMediaList(media);
				if(media != null)
					hn.JPut("media", media);
				if(type != null && !type.JStartsWith("text/css"))
					return null; // Different style language e.g. XSL, not supported.
				type = "text/css";
			}
			string href = GetHashString(h, "href");
			if (href != null) {
				href = HTMLDecoder.Decode(href);
				if (isIcon) {
					href = HtmlSanitizeURI(href, type, null, null, pc.cb, pc, false);
				} else {
					href = HtmlSanitizeURI(href, type, charset, maybecharset, pc.cb, pc, false);
				}
				if (href != null) {
					href = HTMLEncoder.Encode(href);
					hn.JPut("href", href);
					if (type != null)
						hn.JPut("type", type);
					if (charset != null)
						hn.JPut("charset", charset);
					if ((charset != null) && (hreflang != null))
						hn.JPut("hreflang", hreflang);
				}
			}
			// FIXME: allow these if the charset and encoding are encoded into
			// the URL
			return hn;
		}

		// Does not include stylesheet
		private static readonly HashSet<string> standardRelTypes = new HashSet<string>();
		private static readonly bool __staticInit1 = StaticInit1();
		private static bool StaticInit1() {
			// FIXME: more valid values from https://www.iana.org/assignments/link-relations/link-relations.xhtml
			standardRelTypes.JAddAll(JavaArrays.AsList(new string[]{
					"alternate",
					"start",
					"next",
					"prev",
					"contents",
					"index",
					"glossary",
					"copyright",
					"chapter",
					"section",
					"subsection",
					"appendix",
					"help",
					"bookmark"
			}));
			return true;
		}

		private bool IsStandardLinkType(string token) {
			return standardRelTypes.JContains(token.JToLowerCase());
		}
	}

    /** Verify media tags (audio and video). This needs its own
     * verifier, because different from images, browsers use content
     * sniffing to find out whether to display it as media
     * content. Using text/plain as content type would allow
     * exploiting this to run unfiltered files as media files. We fix
     * this by encoding the mime type into the uri.*/
	internal class MediaTagVerifier : CoreTagVerifier {
		private static readonly string[] locallyVerifiedAttrs = new string[] {
			"src"
		};

		internal MediaTagVerifier(
			string tag,
			string[] allowedAttrs,
			string[] uriAttrs,
			string[] inlineURIAttrs,
			string[] eventAttrs,
			string[] booleanAttrs) : base(tag, allowedAttrs, uriAttrs, inlineURIAttrs, eventAttrs, booleanAttrs) {
			this.parsedAttrs.JAddAll(JavaArrays.AsList(locallyVerifiedAttrs));
		}

		internal override IDictionary<string, object> SanitizeHash(IDictionary<string, object> h,
			ParsedTag p,
			HTMLParseContext pc) {
			IDictionary<string, object> hn = base.SanitizeHash(h, p, pc);

			string src = GetHashString(h, "src");
			if (src != null) {
				src = HTMLDecoder.Decode(src);
				string type = ContentFilter.MimeTypeForSrc(src);
				src = HtmlSanitizeURI(src, type, null, null, pc.cb, pc, false);
				if (src != null) {
					src = HTMLEncoder.Encode(src);
					hn.JPut("src", src);
                }
			}
			return hn;
		}
	}

	// We do not allow forms to act anywhere else than on /
	internal class FormTagVerifier : CoreTagVerifier{
		private static readonly string[] locallyVerifiedAttrs = new string[] {
			"method",
			"action",
			"enctype",
			"accept-charset"
		};

		internal FormTagVerifier(
			string tag,
			string[] allowedAttrs,
			string[] uriAttrs,
			string[] eventAttrs) : base(tag, allowedAttrs, uriAttrs, null, eventAttrs, null) {
			this.parsedAttrs.JAddAll(JavaArrays.AsList(locallyVerifiedAttrs));
		}

		internal override IDictionary<string, object> SanitizeHash(IDictionary<string, object> h,
			ParsedTag p,
			HTMLParseContext pc) {
			IDictionary<string, object> hn = base.SanitizeHash(h, p, pc);
			if(p.startSlash) {
				// Allow, but only with standard elements
				return hn;
			}
			string method = GetHashString(h, "method");
			string action = GetHashString(h, "action");
			string finalAction;
			try {
				finalAction = pc.cb.ProcessForm(method, action);
			} catch (CommentException e) {
	            pc.writeAfterTag.Append("<!-- ").Append(HTMLEncoder.Encode(e.ToString())).Append(" -->");
				return null;
			}
			if(finalAction == null) return null;
			hn.JPut("method", method);
			hn.JPut("action", finalAction);
			// Force enctype and accept-charset to acceptable values.
			hn.JPut("enctype", "multipart/form-data");
			hn.JPut("accept-charset", "UTF-8");
			return hn;
		}
	}

	internal class InputTagVerifier : CoreTagVerifier{
		private readonly HashSet<string> allowedTypes;
		private string[] types = new string[]{
			"text",
			"password",
			"checkbox",
			"radio",
			"submit",
			"reset",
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

		internal InputTagVerifier(
			string tag,
			string[] allowedAttrs,
			string[] uriAttrs,
			string[] inlineURIAttrs,
			string[] eventAttrs) : base(tag, allowedAttrs, uriAttrs, inlineURIAttrs, eventAttrs, null) {
			this.allowedTypes = new HashSet<string>();
			if (types != null) {
				this.allowedTypes.JAddAll(JavaArrays.AsList(types));
			}
		}

		internal override IDictionary<string, object> SanitizeHash(IDictionary<string, object> h,
			ParsedTag p,
			HTMLParseContext pc) {
			IDictionary<string, object> hn = base.SanitizeHash(h, p, pc);

			// We drop the whole <input> if type isn't allowed (case-insensitive)
			if(hn.JGet("type") != null && !allowedTypes.JContains(hn.JGet("type").ToString().JToLowerCase())){
				return null;
			}

			return hn;
		}
	}

	internal class MetaTagVerifier : TagVerifier {
		private static readonly string[] allowedContentTypes = ContentFilter.HTML_MIME_TYPES;
		private static readonly string[] locallyVerifiedAttrs = {
			"http-equiv",
			"name",
			"content",
            "charset"
		};

		private static readonly string[] validRobotsValue = {
			"all",
			"follow",
			"index",
			"noarchive",
			"nocache",
			"nofollow",
			"noimageindex",
			"noindex",
			"none",
			"nosnippet"
		};
		private static HashSet<string> validRobotsValues;
		private static readonly bool __staticInit2 = StaticInit2();
		private static bool StaticInit2() {
			validRobotsValues = new HashSet<string>();
			validRobotsValues.JAddAll(JavaArrays.AsList(validRobotsValue));
			return true;
		}

		internal MetaTagVerifier() : base("meta", new string[] { "id" }) {
			this.parsedAttrs.JAddAll(JavaArrays.AsList(locallyVerifiedAttrs));
		}

		internal override IDictionary<string, object> SanitizeHash(IDictionary<string, object> h,
			ParsedTag p,
			HTMLParseContext pc) {
			IDictionary<string, object> hn = base.SanitizeHash(h, p, pc);
			/*
			 * Several possibilities: a) meta http-equiv=X content=Y b) meta
			 * name=X content=Y
			 */
			string http_equiv = GetHashString(h, "http-equiv");
			string name = GetHashString(h, "name");
			string content = GetHashString(h, "content");
			string scheme = GetHashString(h, "scheme");
			if(logMINOR) Logger.Minor(this, "meta: name="+name+", content="+content+", http-equiv="+http_equiv+", scheme="+scheme);
			if (content != null) {
				if ((name != null) && (http_equiv == null)) {
					if (name.JEqualsIgnoreCase("Author")) {
						hn.JPut("name", name);
						hn.JPut("content", content);
					} else if (name.JEqualsIgnoreCase("Keywords")) {
						hn.JPut("name", name);
						hn.JPut("content", content);
					} else if (name.JEqualsIgnoreCase("Description")) {
						hn.JPut("name", name);
						hn.JPut("content", content);
					} else if (name.JEqualsIgnoreCase("Viewport")) {
						hn.JPut("name", name);
						hn.JPut("content", content);
					} else if (name.JEqualsIgnoreCase("robots") || name.JEqualsIgnoreCase("googlebot")) {
						string[] tokens = content.JSplit(",");
						StringBuilder sb = new StringBuilder(content.Length);
						foreach (string token in tokens) {
							if(!validRobotsValues.JContains(token.JTrim().JToLowerCase()))
								continue;
							if(sb.Length != 0)
								sb.Append(',');
							sb.Append(token);
						}
						if(sb.Length > 0) {
							hn.JPut("name", name);
							hn.JPut("content", sb.ToString());
						}
					}
				} else if ((http_equiv != null) && (name == null)) {
					if (http_equiv.JEqualsIgnoreCase("Expires")) {
						try {
							Freenet.Clients.Http.ToadletContextImpl.ParseHTTPDate(content);
							hn.JPut("http-equiv", http_equiv);
							hn.JPut("content", content);
						} catch (FormatException e) {
							// Delete it.
							return null;
						}
					} else if (
						http_equiv.JEqualsIgnoreCase("Content-Script-Type")) {
						// We don't support script at this time.
					} else if (
						http_equiv.JEqualsIgnoreCase("Content-Style-Type")) {
						// FIXME: charsets
						if (content.JEqualsIgnoreCase("text/css")) {
							// FIXME: selectable style languages - only matters
							// when we have implemented more than one
							// FIXME: if we ever do allow it... the spec
							// http://www.w3.org/TR/html4/present/styles.html#h-14.2.1
							// says only the last definition counts...
							//        but it only counts if it's in the HEAD section,
							// so we DONT need to parse the whole doc
							hn.JPut("http-equiv", http_equiv);
							hn.JPut("content", content);
						}
						// FIXME: add some more headers - Dublin Core?
					} else if (http_equiv.JEqualsIgnoreCase("Content-Type")) {
						if(logMINOR) Logger.Minor(this, "Found http-equiv content-type="+content);
						string[] typesplit = SplitType(content);
						if(logDEBUG) {
							for(int i=0;i<typesplit.Length;i++)
								Logger.Debug(this, "["+i+"] = "+typesplit[i]);
						}
						bool detected = false;
						foreach (string allowedContentType in allowedContentTypes) {
							if (typesplit[0].JEqualsIgnoreCase(allowedContentType)) {
								if((typesplit[1] == null) || (pc.charset != null && typesplit[1]
								        .JEqualsIgnoreCase(pc.charset))) {
									hn.JPut("http-equiv", http_equiv);
									hn.JPut("content", typesplit[0]
									    + (typesplit[1] != null ? "; charset="
										+ typesplit[1] : ""));
								} else if(typesplit[1] != null && pc.charset != null && !typesplit[1].JEqualsIgnoreCase(pc.charset)) {
									ThrowFilterException(L10n("wrongCharsetInMeta"));
								} else if(typesplit[1] != null) {
									if(pc.detectedCharset != null)
										ThrowFilterException(L10n("multipleCharsetsInMeta"));
									pc.detectedCharset = typesplit[1].JTrim();
								}
								detected = true;
								break;
							}
						}
						if(!detected)
							ThrowFilterException(L10n("invalidMetaType"));
					} else if (
						http_equiv.JEqualsIgnoreCase("Content-Language")) {
						if(content.JMatches("((?>[a-zA-Z0-9]*)(?>-[A-Za-z0-9]*)*(?>,\\s*)?)*") && !content.JTrim().JIsEmpty()) {
							hn.JPut("http-equiv", "Content-Language");
							hn.JPut("content", content);
						}
					} else if (http_equiv.JEqualsIgnoreCase("refresh")) {
						int idx = content.JIndexOf(';');
						if(idx == -1 && metaRefreshSamePageMinInterval >= 0) {
							try {
								int seconds = JavaNum.ParseInt(content);
								if(seconds < 0) return null;
								if(seconds < metaRefreshSamePageMinInterval)
									seconds = metaRefreshSamePageMinInterval;
								hn.JPut("http-equiv", "refresh");
								hn.JPut("content", JavaNum.ToString(seconds));
							} catch (FormatException e) {
								// Delete.
								pc.writeAfterTag.Append("<!-- doesn't parse as number in meta refresh -->");
								return null;
							}
						} else if(metaRefreshRedirectMinInterval >= 0) {
							int seconds;
							string before = content.JSubstring(0, idx);
							string after = content.JSubstring(idx+1).JTrim();
							try {
								seconds = JavaNum.ParseInt(before);
								if(seconds < 0) return null;
								if(seconds < metaRefreshRedirectMinInterval) seconds = metaRefreshRedirectMinInterval;
								if(!after.JToLowerCase().JStartsWith("url=")) {
									pc.writeAfterTag.Append("<!-- no url but doesn't parse as number in meta refresh -->");
									return null;
								}
								after = after.JSubstring("url=".Length).JTrim();
								try {
									string url = SanitizeURI(after, null, null, null, pc.cb, false);
									hn.JPut("http-equiv", "refresh");
									hn.JPut("content", ""+seconds+"; url="+HTMLEncoder.Encode(url));
								} catch (CommentException e) {
									pc.writeAfterTag.Append("<!-- "+e.Message+"-->");
									// Delete
									return null;
								}
							} catch (FormatException e) {
								pc.writeAfterTag.Append("<!-- doesn't parse as number in meta refresh possibly with url -->");
								// Delete.
								return null;
							}
						}
					}
				}
			}

			/* try HTML5 meta charset declaration. */
			string charset = GetHashString(h, "charset");
			if (charset != null) {
				if ((pc.detectedCharset != null) && !charset.JEqualsIgnoreCase(pc.detectedCharset)) {
					ThrowFilterException(L10n("multipleCharsetsInMeta"));
				}
				pc.detectedCharset = charset;
				hn.JPut("charset", charset);
			}

			return hn;
		}

		protected internal override bool ExpungeTagIfNoAttributes() {
			return true;
		}
	}

	internal class DocTypeTagVerifier : TagVerifier {
		internal DocTypeTagVerifier(string tag) : base(tag, null) {
		}

		private static readonly IDictionary<string, object> DTDs = new JavaHashMap<string, object>();

		private static readonly bool __staticInit3 = StaticInit3();

		private static bool StaticInit3() {
			DTDs.JPut(
				"-//W3C//DTD XHTML 1.0 Strict//EN",
				"http://www.w3.org/TR/xhtml1/DTD/xhtml1-strict.dtd");
			DTDs.JPut(
				"-//W3C//DTD XHTML 1.0 Transitional//EN",
				"http://www.w3.org/TR/xhtml1/DTD/xhtml1-transitional.dtd");
			DTDs.JPut(
				"-//W3C//DTD XHTML 1.0 Frameset//EN",
				"http://www.w3.org/TR/xhtml1/DTD/xhtml1-frameset.dtd");
			DTDs.JPut(
				"-//W3C//DTD XHTML 1.1//EN",
				"http://www.w3.org/TR/xhtml11/DTD/xhtml11.dtd");
			DTDs.JPut(
				"-//W3C//DTD HTML 4.01//EN",
				"http://www.w3.org/TR/html4/strict.dtd");
			DTDs.JPut(
				"-//W3C//DTD HTML 4.01 Transitional//EN",
				"http://www.w3.org/TR/html4/loose.dtd");
			DTDs.JPut(
				"-//W3C//DTD HTML 4.01 Frameset//EN",
				"http://www.w3.org/TR/html4/frameset.dtd");
			DTDs.JPut("-//W3C//DTD HTML 3.2 Final//EN", new object());
			return true;

		}

		internal override ParsedTag Sanitize(ParsedTag t, HTMLParseContext pc) {
			// HTML5 is just <!doctype html>
			if(t.unparsedAttrs.Length == 1) {
				if (!t.unparsedAttrs[0].JEqualsIgnoreCase("html"))
					return null;
				return t;
			}
			if (!((t.unparsedAttrs.Length == 3) || (t.unparsedAttrs.Length == 4)))
				return null;
			if (!t.unparsedAttrs[0].JEqualsIgnoreCase("html"))
				return null;
			if(t.unparsedAttrs[1].JEqualsIgnoreCase("system") && t.unparsedAttrs.Length == 3) {
				// HTML5 allows <!DOCTYPE html SYSTEM "about:legacy-compat"> (either kind of quotes)
				string s = StripQuotes(t.unparsedAttrs[2]);
				if(s.JEquals("about:legacy-compat") && t.unparsedAttrs.Length == 3) {
					return t;
				} else return null;
			}
			if (!t.unparsedAttrs[1].JEqualsIgnoreCase("public"))
				return null;
			string s_1 = StripQuotes(t.unparsedAttrs[2]);
			if (!DTDs.ContainsKey(s_1))
				return null;
			if (t.unparsedAttrs.Length == 4) {
				string ss = StripQuotes(t.unparsedAttrs[3]);
				string spec = GetHashString(DTDs, s_1);
				if ((spec != null) && !spec.JEquals(ss))
					return null;
			}
			return t;
		}
	}

	internal class XmlTagVerifier : TagVerifier {
		internal XmlTagVerifier() : base("?xml", null) {
		}

		internal override ParsedTag Sanitize(ParsedTag t, HTMLParseContext pc) {
			if (t.unparsedAttrs.Length != 2 && t.unparsedAttrs.Length != 3) {
				if (logMINOR) Logger.Minor(this, "Deleting xml declaration, invalid length");
				return null;
			}
			if (t.unparsedAttrs.Length == 3 && !t.unparsedAttrs[2].JEquals("?")) {
				if (logMINOR) Logger.Minor(this, "Deleting xml declaration, invalid ending (length 2)");
				return null;
			}
			if (t.unparsedAttrs.Length == 2 && !t.unparsedAttrs[1].JEndsWith("?")) {
				if (logMINOR) Logger.Minor(this, "Deleting xml declaration, invalid ending (length 3)");
				return null;
			}
			if (!(t.unparsedAttrs[0].JEquals("version=\"1.0\"") || t.unparsedAttrs[0].JEquals("version='1.0'"))) {
				if (logMINOR) Logger.Minor(this, "Deleting xml declaration, invalid version");
				return null;
			}
			string encodingAttr = t.unparsedAttrs[1];
			if(encodingAttr.JStartsWith("encoding=\"")) {
				if(!encodingAttr.JEndsWith("\"")) {
					if (logMINOR) Logger.Minor(this, "Deleting xml declaration, invalid encoding");
					return null;
				}
			} else if(encodingAttr.JStartsWith("encoding='")) {
				if(!encodingAttr.JEndsWith("'")) {
					if (logMINOR) Logger.Minor(this, "Deleting xml declaration, invalid encoding");
					return null;
				}
			} else {
				if (logMINOR) Logger.Minor(this, "Deleting xml declaration, invalid encoding");
				return null;
			}

			string charset = encodingAttr.JSubstring("encoding='".Length, encodingAttr.Length-1);

			if (!charset.JEqualsIgnoreCase(pc.charset)) {
				if(pc.charset != null && !charset.JEqualsIgnoreCase(pc.charset)) {
					if (logMINOR) Logger.Minor(this, "Deleting xml declaration (invalid charset "
							+ charset + " should be "+pc.charset + ")");
					return null;
				} else if(pc.detectedCharset != null) {
					ThrowFilterException(L10n("multipleCharsetsInMeta"));
				} else {
					pc.detectedCharset = charset;
				}
			}
			return t;
		}
	}

	internal class HtmlTagVerifier : TagVerifier {
		private static readonly string[] locallyVerifiedAttrs = new string[] { "xmlns" };
		internal HtmlTagVerifier() : base("html", new string[] { "id", "version" }) {
			this.parsedAttrs.JAddAll(JavaArrays.AsList(locallyVerifiedAttrs));
		}

		internal override IDictionary<string, object> SanitizeHash(IDictionary<string, object> h,
			ParsedTag p,
			HTMLParseContext pc) {
			IDictionary<string, object> hn = base.SanitizeHash(h, p, pc);
			string xmlns = GetHashString(h, "xmlns");
			if ((xmlns != null) && xmlns.JEquals("http://www.w3.org/1999/xhtml")) {
				hn.JPut("xmlns", xmlns);
				pc.SetisXHTML(true);
			}
			return hn;
		}
	}

	internal class BaseHrefTagVerifier : TagVerifier {
		private static readonly string[] locallyVerifiedAttrs = new string[] {
			"href"};

		internal BaseHrefTagVerifier(string tag, string[] allowedAttrs, string[] uriAttrs) : base(tag, allowedAttrs, uriAttrs, null, emptyStringArray) {
			this.parsedAttrs.JAddAll(JavaArrays.AsList(locallyVerifiedAttrs));
		}

		internal override IDictionary<string, object> SanitizeHash(IDictionary<string, object> h,
				ParsedTag p,
				HTMLParseContext pc) {
			IDictionary<string, object> hn = base.SanitizeHash(h, p, pc);
			string baseHref = GetHashString(h, "href");
			if(baseHref != null) {
				// Decode and encode for the same reason we do in sanitizeHash().
				baseHref = HTMLDecoder.Decode(baseHref);
				string @ref = pc.cb.OnBaseHref(baseHref);
				if(@ref != null) {
					hn.JPut("href", HTMLEncoder.Encode(@ref));
					return hn;
				}
			}
			pc.writeAfterTag.Append("<!-- deleted invalid base href -->");
			return null;
		}

	}

	internal static string SanitizeStyle(string style, IFilterCallback cb, HTMLParseContext hpc, bool isInline) {
		if(style == null) return null;
		if(hpc.onlyDetectingCharset) return null;
		TextReader r = new StringReader(style);
		TextWriter w = new StringWriter();
		style = style.JTrim();
		if(logMINOR) Logger.Minor(typeof(HTMLFilter), "Sanitizing style: " + style);
		CSSParser pc = new CSSParser(r, w, false, cb, hpc.charset, false, isInline);
		try {
			pc.Parse();
		} catch (IOException e) {
			Logger.Error(
				typeof(HTMLFilter),
				"IOException parsing inline CSS!");
		} catch (Exception e) {
			if (e.Message.JEquals("Error: could not match input")) {
				// this sucks, it should be a proper exception
				Logger.Normal(
					typeof(HTMLFilter),
					"CSS Parse Error!",
					e);
				return "/* "+L10n("couldNotParseStyle")+" */";
			} else
				throw e;
		}
		string s = w.ToString();
		if ((s == null) || s.JIsEmpty())
			return null;
		//		Core.logger.log(SaferFilter.class, "Style now: " + s, LogLevel.DEBUG);
		if(logMINOR) Logger.Minor(typeof(HTMLFilter), "Style finally: " + s);
		return s;
	}

	internal static string EscapeQuotes(string s) {
		StringBuilder buf = new StringBuilder(s.Length);
		for (int x = 0; x < s.Length; x++) {
			char c = s.JCharAt(x);
			if (c == '\"') {
				buf.Append("&quot;");
			} else {
				buf.Append(c);
			}
		}
		return buf.ToString();
	}

	internal static string SanitizeScripting(string script) {
		// Kill it. At some point we may want to allow certain recipes - FIXME
		return null;
	}

	internal static string SanitizeURI(string uri, IFilterCallback cb, bool inline) {
		return SanitizeURI(uri, null, null, null, cb, inline);
	}

	/*
	 * While we're only interested in the type and the charset, the format is a
	 * lot more flexible than that. (avian) TEXT/PLAIN; format=flowed;
	 * charset=US-ASCII IMAGE/JPEG; name=test.jpeg; x-unix-mode=0644
	 */
	public static string[] SplitType(string type) {
		StringFieldParser sfp;
		string charset = null, param, name, value;
		int x;

		sfp = new StringFieldParser(type, ';');
		type = sfp.NextField().JTrim();
		while (sfp.HasMoreFields()) {
			param = sfp.NextField();
			x = param.JIndexOf('=');
			if (x != -1) {
				name = param.JSubstring(0, x).JTrim();
				value = param.JSubstring(x + 1).JTrim();
				if (name.JEquals("charset"))
					charset = value;
			}
		}
		return new string[] { type, charset };
	}

	// A simple string splitter
	// StringTokenizer doesn't work well for our purpose. (avian)
	internal class StringFieldParser {
		private string str;
		private int maxPos, curPos;
		private char c;

		public StringFieldParser(string str) : this(str, '\t') {
		}

		public StringFieldParser(string str, char c) {
			this.str = str;
			this.maxPos = str.Length;
			this.curPos = 0;
			this.c = c;
		}

		public bool HasMoreFields() {
			return curPos <= maxPos;
		}

		public string NextField() {
			int start, end;

			if (curPos > maxPos)
				return null;
			start = curPos;
			while ((curPos < maxPos) && (str.JCharAt(curPos) != c))
				curPos++;
			end = curPos;
			curPos++;
			return str.JSubstring(start, end);
		}
	}

	internal static string HtmlSanitizeURI(
			string suri,
			string overrideType,
			string overrideCharset,
			string maybeCharset,
			IFilterCallback cb,
			HTMLParseContext pc,
			bool inline) {
		try {
			return SanitizeURI(suri, overrideType, overrideCharset, maybeCharset, cb, inline);
		} catch (CommentException e) {
            pc.writeAfterTag.Append("<!-- ").Append(HTMLEncoder.Encode(e.ToString())).Append(" -->");
			return null;
		}
	}

	internal static string SanitizeURI(
		string suri,
		string overrideType,
		string overrideCharset,
		string maybeCharset,
		IFilterCallback cb, bool inline) {
		if(logMINOR)
			Logger.Minor(typeof(HTMLFilter), "Sanitizing URI: "+suri+" ( override type "+overrideType +" override charset "+overrideCharset+" ) inline="+inline, new Exception("debug"));
		bool addMaybe = false;
		if((overrideCharset != null) && !overrideCharset.JIsEmpty())
			overrideType += "; charset="+overrideCharset;
		else if(maybeCharset != null)
			addMaybe = true;
		string retval = cb.ProcessURI(suri, overrideType, false, inline);
		if(addMaybe) {
			if(retval.JIndexOf('?') != -1)
				retval += "&maybecharset="+maybeCharset;
			else
				retval += "?maybecharset="+maybeCharset;
		}
		return retval;
	}

	internal static string GetHashString(IDictionary<string, object> h, string key) {
		object o = h.JGet(key);
		if (o == null)
			return null;
		if (o is string)
			return (string) o;
		else
			return null;
	}

	private static string L10n(string key) {
		return NodeL10n.GetBase().GetString("HTMLFilter."+key);
	}

	private static string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("HTMLFilter."+key, pattern, value);
	}

	public BOMDetection GetCharsetByBOM(byte[] input, int length) {
		// No enhanced BOMs.
		// FIXME XML BOMs???
		return null;
	}

	public int GetCharsetBufferSize() {
		//Read in 64 kilobytes. The charset could be defined anywhere in the head section
		return 1024*64;
	}
}

