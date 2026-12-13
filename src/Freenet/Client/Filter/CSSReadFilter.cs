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
public class CSSReadFilter : IContentDataFilter, ICharsetExtractor {

        private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(CSSReadFilter));
        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(CSSReadFilter));


	/*@Override*/ public void ReadFilter(
      Stream input, Stream output, string charset, IDictionary<string, string> otherParams,
      string schemeHostAndPort, IFilterCallback cb) {
		if (logDEBUG)
			Logger.Debug(
				this,
				"running "
					+ this
					+ "with charset"+charset);
		TextReader r = null;
		TextWriter w = null;
		try {
			try {
				TextReader isr = JavaCharsets.NewReader(input, charset);
				TextWriter osw = JavaCharsets.NewWriter(output, charset);
				r = isr;
				w = osw;

			} catch(ArgumentException e) {
				throw UnknownCharsetException.Create(e, charset);
			}
			CSSParser parser = new CSSParser(r, w, false, cb, charset, false, false);
			parser.Parse();
		}
		finally {
			w.Flush();
		}

	}

	/*@Override*/ public string GetCharset(byte [] input, int length, string charset) {
		if(logDEBUG)
			Logger.Debug(this, "Fetching charset for CSS with initial charset "+charset);
		if(input.Length > GetCharsetBufferSize() && logMINOR) {
			Logger.Minor(this, "More data than was strictly needed was passed to the charset extractor for extraction");
		}
		Stream strm = new MemoryStream(input, 0, length);
		TextWriter w = TextWriter.Null;
		TextReader isr;
		TextReader r = null;
		try {
			try {
				isr = JavaCharsets.NewReader(strm, charset);
				r = isr;
			} catch(ArgumentException e) {
				throw UnknownCharsetException.Create(e, charset);
			}
			CSSParser parser = new CSSParser(r, w, false, new NullFilterCallback(), null, true, false);
			parser.Parse();
			r.Close();
			r = null;
			return parser.DetectedCharset();
		}
		finally {
			Closer.Close(strm);
			Closer.Close(r);
			Closer.Close(w);
		}
	}

	// CSS 2.1 section 4.4.
	// In all cases these will be confirmed by calling getCharset().
	// We do not use all of the BOMs suggested.
	// Also, we do not use true BOMs.

	// We do check for ascii, even though it's the first one to check for anyway, because of the "as specified" rule: if it starts with @charset in ascii, it MUST have a valid charset, or we ignore the whole sheet, as per the spec.
	internal static readonly byte[] ascii = Parse("40 63 68 61 72 73 65 74 20 22");
	internal static readonly byte[] utf16be = Parse("00 40 00 63 00 68 00 61 00 72 00 73 00 65 00 74 00 20 00 22");
	internal static readonly byte[] utf16le = Parse("40 00 63 00 68 00 61 00 72 00 73 00 65 00 74 00 20 00 22 00");
	internal static readonly byte[] utf32_le = Parse("40 00 00 00 63 00 00 00 68 00 00 00 61 00 00 00 72 00 00 00 73 00 00 00 65 00 00 00 74 00 00 00 20 00 00 00 22 00 00 00");
	internal static readonly byte[] utf32_be = Parse("00 00 00 40 00 00 00 63 00 00 00 68 00 00 00 61 00 00 00 72 00 00 00 73 00 00 00 65 00 00 00 74 00 00 00 20 00 00 00 22");
	internal static readonly byte[] ebcdic = Parse("7C 83 88 81 99 A2 85 A3 40 7F");
	internal static readonly byte[] ibm1026 = Parse("AE 83 88 81 99 A2 85 A3 40 FC");

	// Not supported.
	internal static readonly byte[] utf32_2143 = Parse("00 00 40 00 00 00 63 00 00 00 68 00 00 00 61 00 00 00 72 00 00 00 73 00 00 00 65 00 00 00 74 00 00 00 20 00 00 00 22 00");
	internal static readonly byte[] utf32_3412 = Parse("00 40 00 00 00 63 00 00 00 68 00 00 00 61 00 00 00 72 00 00 00 73 00 00 00 65 00 00 00 74 00 00 00 20 00 00 00 22 00 00");
	internal static readonly byte[] gsm = Parse("00 63 68 61 72 73 65 74 20 22");

	internal static readonly int maxBOMLength = Math.Max(utf16be.Length, Math.Max(utf16le.Length, Math.Max(utf32_le.Length, Math.Max(utf32_be.Length, Math.Max(ebcdic.Length, Math.Max(ibm1026.Length, Math.Max(utf32_2143.Length, Math.Max(utf32_3412.Length, gsm.Length))))))));

	internal static byte[] Parse(string s) {
		s = s.JReplaceAll(" ", "");
		return HexUtil.HexToBytes(s);
	}

	/*@Override*/ public BOMDetection GetCharsetByBOM(byte[] input, int length) {
		if(ContentFilter.StartsWith(input, ascii, length))
			return new BOMDetection("UTF-8", true);
		if(ContentFilter.StartsWith(input, utf16be, length))
			return new BOMDetection("UTF-16BE", true);
		if(ContentFilter.StartsWith(input, utf16le, length))
			return new BOMDetection("UTF-16LE", true);
		if(ContentFilter.StartsWith(input, utf32_be, length))
			return new BOMDetection("UTF-32BE", true);
		if(ContentFilter.StartsWith(input, utf32_le, length))
			return new BOMDetection("UTF-32LE", true);
		if(ContentFilter.StartsWith(input, ebcdic, length))
			return new BOMDetection("IBM01140", true);
		if(ContentFilter.StartsWith(input, ibm1026, length))
			return new BOMDetection("IBM1026", true);

		// Unsupported BOMs

		if(ContentFilter.StartsWith(input, utf32_2143, length))
			throw new UnsupportedCharsetInFilterException("UTF-32-2143");
		if(ContentFilter.StartsWith(input, utf32_3412, length))
			throw new UnsupportedCharsetInFilterException("UTF-32-3412");
		if(ContentFilter.StartsWith(input, gsm, length))
			throw new UnsupportedCharsetInFilterException("GSM 03.38");
		return null;
	}

	public static string FilterMediaList(string media) {
		string[] split = media.JSplit(",");
		bool first = true;
		StringBuilder sb = new StringBuilder();
		foreach (string m__ in split) { string m = m__;
			m = m.JTrim();
			int i;
			for(i=0;i<m.Length;i++) {
				char c = m.JCharAt(i);
				if(!('a' <= c && 'z' >= c) || ('A' <= c && 'Z' >= c) || ('0' <= c && '9' >= c) || c == '-')
					break;
			}
			m = m.JSubstring(0, i);
			if(FilterUtils.IsMedia(m)) {
				if(!first) sb.Append(", ");
				sb.Append(m);
				first = false;
			}
		}
		if(sb.Length != 0) return sb.ToString();
		else return null;
	}

	/*@Override*/ public int GetCharsetBufferSize() {
		return 64; //This should be a reasonable number of bytes to read in
	}

}
