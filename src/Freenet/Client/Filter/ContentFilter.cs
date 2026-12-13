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
/**
 * Freenet content filter. This doesn't actually do any filtering,
 * it organizes everything and maintains the database.
 */
public class ContentFilter {

	internal static readonly Dictionary<string, FilterMIMEType> mimeTypesByName = new Dictionary<string, FilterMIMEType>();

	/** The HTML mime types are defined here, to allow other modules to identify it*/
	public static readonly string[] HTML_MIME_TYPES=new string[]{"text/html", "application/xhtml+xml", "text/xml+xhtml", "text/xhtml", "application/xhtml"};

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(ContentFilter));


	private static readonly bool __staticInit2 = StaticInit2();


	private static bool StaticInit2() {
		Init();
		return true;


	}

	public static void Init() {
		// Register known MIME types

		// Plain text
		Register(new FilterMIMEType("text/plain", "txt", new string[0], new string[] { "text", "pot" },
				true, true, null, false, false, false, false, false, false,
				L10n("textPlainReadAdvice"),
				true, "US-ASCII", null, false));

		// Images
		// GIF - has a filter
		Register(new FilterMIMEType("image/gif", "gif", new string[0], new string[0],
				true, false, new GIFFilter(), false, false, false, false, false, false,
				L10n("imageGifReadAdvice"),
				false, null, null, false));

		// JPEG - has a filter
		Register(new FilterMIMEType("image/jpeg", "jpeg", new string[0], new string[] { "jpg" },
				true, false, new JPEGFilter(true, true), false, false, false, false, false, false,
				L10n("imageJpegReadAdvice"),
				false, null, null, false));

		// PNG - has a filter
		Register(new FilterMIMEType("image/png", "png", new string[] { "image/x-png" }, new string[0],
				true, false, new PNGFilter(true, true, true), false, false, false, false, true, false,
				L10n("imagePngReadAdvice"),
				false, null, null, false));

		// BMP - has a filter
		// Reference: http://filext.com/file-extension/BMP
		Register(new FilterMIMEType("image/bmp", "bmp", new string[] { "image/x-bmp","image/x-bitmap","image/x-xbitmap","image/x-win-bitmap","image/x-windows-bmp","image/ms-bmp","image/x-ms-bmp","application/bmp","application/x-bmp","application/x-win-bitmap"  }, new string[0],
				true, false, new BMPFilter(), false, false, false, false, true, false,
				L10n("imageBMPReadAdvice"),
				false, null, null, false));
		
		// WEBP - has a filter
		Register(new FilterMIMEType("image/webp", "webp", new string[] { "image/webp" }, new string[0],
				true, false, new WebPFilter(), false, false, false, false, true, false,
				L10n("imageWebPReadAdvice"),
				false, null, null, false));

		// Audio
		/* Ogg - has a filter
		 * Xiph's container format. Contains one or more logical bitstreams.
		 * Each type of bitstream will likely require additional processing,
		 * on top of that needed for the Ogg container itself.
		 * Reference: http://xiph.org/ogg/doc/rfc3533.txt
		 */
		Register(new FilterMIMEType("application/ogg", "ogx", new string[] {"video/ogg", "audio/ogg"}, new string[]{"ogg", "oga", "ogv"},
				true, false, new OggFilter(), true, true, false, true, false, false,
				L10n("containerOggReadAdvice"),false, null, null, false));

		/* FLAC - has a filter
		 * Lossless audio format. This data is sometimes encapsulated inside
		 * of ogg containers. It is, however, not currently supported, and
		 * is very dangerous, as it may specify URLs from which album art
		 * will be dwonloaded from
		 */
		Register(new FilterMIMEType("audio/flac", "flac", new string[] {"application/x-flac"}, new string[0],
				true, true, new FlacFilter(),  true, true, false, true, false, false,
				L10n("audioFLACReadAdvice"),
				false, null, null, false));

		// M3U - strict filter
		Register(new FilterMIMEType("audio/mpegurl", "m3u", new string[] {"application/vnd.apple.mpegurl","application/mpegurl","application/x-mpegurl","audio/x-mpegurl"}, new string[] {"m3u8"},
				false, false, new M3UFilter(), false, false, false, false, false, false,
				L10n("audioM3UReadAdvice"),
				false, "utf-8", null, false));


		/* MP3
		 *
		 * Reference: http://www.mp3-tech.org/programmer/frame_header.html
		 */
		Register(new FilterMIMEType("audio/mpeg", "mp3", new string[] {"audio/mp3", "audio/x-mp3", "audio/x-mpeg", "audio/mpeg3", "audio/x-mpeg3", "audio/mpg", "audio/x-mpg", "audio/mpegaudio"},
				new string[0], true, false, new MP3Filter(), true, true, false, true, false, false,
				L10n("audioMP3ReadAdvice"), false, null, null, false));
		
		// WAV - has a filter
		Register(new FilterMIMEType("audio/vnd.wave", "wav", new string[] {"audio/x-wav", "audio/wav", "audio/wave"},
				new string[0], true, true, new WAVFilter(), false, false, false, false, false, false,
				L10n("audioWAVReadAdvice"), false, null, null, false));

		// ICO needs filtering.
		// Format is not the same as BMP iirc.
		// DoS: http://www.kb.cert.org/vuls/id/290961
		// Remote code exec: http://www.microsoft.com/technet/security/bulletin/ms09-062.mspx

//		// ICO - probably safe - FIXME check this out, write filters
//		register(new FilterMIMEType("image/x-icon", "ico", new String[] { "image/vnd.microsoft.icon", "image/ico", "application/ico"},
//				new String[0], true, false, null, null, false, false, false, false, false, false,
//				l10n("imageIcoReadAdvice"),
//				false, null, null, false));

		// PDF - very dangerous - FIXME ideally we would have a filter, this is such a common format...
		Register(new FilterMIMEType("application/pdf", "pdf", new string[] { "application/x-pdf" }, new string[0],
				false, false, null, true, true, true, false, true, true,
				L10n("applicationPdfReadAdvice"),
				false, null, null, false));

		// HTML - dangerous if not filtered
		Register(new FilterMIMEType(HTML_MIME_TYPES[0], "html", JavaArrays.AsList(HTML_MIME_TYPES).JSubList(1, HTML_MIME_TYPES.Length).ToArray(), new string[] { "htm" },
				false, false /* maybe? */, new HTMLFilter(),
				true, true, true, true, true, true,
				L10n("textHtmlReadAdvice"),
				true, "iso-8859-1", new HTMLFilter(), false));

		// CSS - danagerous if not filtered, not sure about the filter
		Register(new FilterMIMEType("text/css", "css", new string[0], new string[0],
				false, false /* unknown */, new CSSReadFilter(),
				true, true, true, true, true, false,
				L10n("textCssReadAdvice"),
				true, "utf-8", new CSSReadFilter(), true));

	}

	private static string L10n(string key) {
		return NodeL10n.GetBase().GetString("ContentFilter."+key);
	}

	public static void Register(FilterMIMEType mimeType) {
		lock (mimeTypesByName) {
			mimeTypesByName.JPut(mimeType.primaryMimeType, mimeType);
			string[] alt = mimeType.alternateMimeTypes;
			if(alt != null) {
				foreach (string a in alt)
					mimeTypesByName.JPut(a, mimeType);
			}
		}
	}

	public static string StripMIMEType(string mimeType) {
		if(mimeType == null) return null;
		int x;
		if((x=mimeType.JIndexOf(';')) != -1) {
			mimeType = mimeType.JSubstring(0, x).JTrim();
		}
		return mimeType;
	}

	public static FilterMIMEType GetMIMEType(string mimeType) {
		if(mimeType == null) return null;
		return mimeTypesByName.JGet(StripMIMEType(mimeType));
	}

	/**
	 * Compatibility for plugins: passes schemeHostAndPort null.
	 */
	// please move to filter with schemeHostAndPort, called from this method.
	public static FilterStatus Filter(
			Stream input,
			Stream output,
			string typeName,
			JavaURI baseURI,
			IFoundURICallback cb,
			ITagReplacerCallback trc,
			string maybeCharset) {
		return Filter(input, output, typeName, baseURI, null, cb, trc, maybeCharset, null);
	}

	/**
	 * Filter some data.
	 *
	 * @param input
	 *            Source stream to read data from
	 * @param output
	 *            Stream to write filtered data to
	 * @param typeName
	 *            MIME type for input data
	 * @param schemeHostAndPort
	 *        HOST and PORT from the request
	 * @param maybeCharset
	 * 			  MIME type of the referring document, as a hint, some types,
	 * 			  such as CSS, will inherit it if no other data is available.
	 * @return
	 * @throws IOException
	 *             If an internal error involving s occurred.
	 * @throws UnsafeContentTypeException
	 *             If the MIME type is declared unsafe (e.g. pdf files)
	 * @throws IllegalStateException
	 *             If data is invalid (e.g. corrupted file) and the filter have no way to recover.
	 */
	public static FilterStatus Filter(
			Stream input,
			Stream output,
			string typeName,
			JavaURI baseURI,
			string schemeHostAndPort,
			IFoundURICallback cb,
			ITagReplacerCallback trc,
			string maybeCharset) {
		return Filter(input, output, typeName, baseURI, schemeHostAndPort, cb, trc, maybeCharset, null);
	}

	/**
	 * Filter some data.
	 *
	 * @param input
	 *            Source stream to read data from
	 * @param output
	 *            Stream to write filtered data to
	 * @param typeName
	 *            MIME type for input data
	 * @param schemeHostAndPort
	 *        HOST and PORT from the request
	 * @param maybeCharset
	 * 			  MIME type of the referring document, as a hint, some types,
	 * 			  such as CSS, will inherit it if no other data is available.
	 * @return
	 * @throws IOException
	 *             If an internal error involving s occurred.
	 * @throws UnsafeContentTypeException
	 *             If the MIME type is declared unsafe (e.g. pdf files)
	 * @throws IllegalStateException
	 *             If data is invalid (e.g. corrupted file) and the filter have no way to recover.
	 */
	public static FilterStatus Filter(
			Stream input,
			Stream output,
			string typeName,
			JavaURI baseURI,
			string schemeHostAndPort,
			IFoundURICallback cb,
			ITagReplacerCallback trc,
			string maybeCharset,
			ILinkFilterExceptionProvider linkFilterExceptionProvider) {
		return Filter(input, output, typeName, maybeCharset, schemeHostAndPort, new GenericReadFilterCallback(baseURI, cb, trc, linkFilterExceptionProvider));
	}

	/**
	 * Compatibility for plugins: passes schemeHostAndPort null.
	 */
	// please move to filter with schemeHostAndPort, called from this method.
	public static FilterStatus Filter(Stream input, Stream output, string typeName, string maybeCharset, IFilterCallback filterCallback) {
        return Filter(input, output, typeName, maybeCharset, null, filterCallback);
    }

     /**
	 * Filter some data.
	 *
	 * @param input
	 *            Source stream to read data from
	 * @param output
	 *            Stream to write filtered data to
	 * @param typeName
	 *            MIME type for input data
	 * @param maybeCharset
	 * 			  MIME type of the referring document, as a hint, some types,
	 * 			  such as CSS, will inherit it if no other data is available.
	 * @param schemeHostAndPort
	 *        HOST and PORT from the request
	 * @throws IOException
	 *             If an internal error involving buckets occurred.
	 * @throws UnsafeContentTypeException
	 *             If the MIME type is declared unsafe (e.g. pdf files)
	 * @throws IllegalStateException
	 *             If data is invalid (e.g. corrupted file) and the filter have no way to recover.
	 */
	public static FilterStatus Filter(Stream input, Stream output, string typeName, string maybeCharset, string schemeHostAndPort, IFilterCallback filterCallback) {
		if(logMINOR) Logger.Minor(typeof(ContentFilter), "Filtering data of type"+typeName);
		string type = typeName;
		string options = "";
		string charset = null;
		IDictionary<string, string> otherMimeTypeParams = new OrderedDictionary<string, string>();
		var bufferedInput = new BufferedInputStream(input);
		input = bufferedInput;

		// First parse the MIME type

		int idx = type.JIndexOf(';');
		if(idx != -1) {
			options = type.JSubstring(idx+1);
			type = type.JSubstring(0, idx);
			// Parse options
			// Format: <type>/<subtype>[ optional white space ];[ optional white space ]<param>=<value>; <param2>=<value2>; ...
			string[] rawOpts = options.JSplit(";");
			foreach (string raw in rawOpts) {
				idx = raw.JIndexOf('=');
				if(idx == -1) {
					Logger.Error(typeof(ContentFilter), "idx = -1 for '=' on option: "+raw+" from "+typeName);
					continue;
				}
				string before = raw.JSubstring(0, idx).JTrim();
				string after = raw.JSubstring(idx+1).JTrim();
				if(before.JEquals("charset")) {
					charset = after;
				} else {
					otherMimeTypeParams.JPut(before, after);
				}
			}
		}

		// Now look for a FilterMIMEType handler

		FilterMIMEType handler = GetMIMEType(type);

		if(handler == null)
			throw new UnknownContentTypeException(typeName);
		else {
			// Run the read filter if there is one.
			if(handler.readFilter != null) {
				if(handler.takesACharset && ((charset == null) || (charset.JIsEmpty()))) {
					int bufferSize = handler.charsetExtractor.GetCharsetBufferSize();
					bufferedInput.Mark(bufferSize);
					byte[] charsetBuffer = new byte[bufferSize];
					int bytesRead = 0, offset = 0, toread=0;
					while(true) {
						toread = bufferSize - offset;
						bytesRead = input.JRead(charsetBuffer, offset, toread);
						if(bytesRead == -1 || toread == 0) break;
						offset += bytesRead;
					}
					bufferedInput.Reset();
					charset = DetectCharset(charsetBuffer, offset, handler, maybeCharset);
				}
				try {
					handler.readFilter.ReadFilter(input, output, charset, otherMimeTypeParams, schemeHostAndPort, filterCallback);
				}
				catch(EOFException e) {
					Logger.Error(typeof(ContentFilter), "EOFException caught: "+e,e);
					throw new DataFilterException(L10n("EOFMessage"), L10n("EOFMessage"), L10n("EOFDescription"));
				}
				catch(IOException e) {
					throw e;
				} finally {
					if(filterCallback != null)
						filterCallback.OnFinished();
				}
				if(charset != null) type = type + "; charset="+charset;
				output.Flush();
				return new FilterStatus(charset, typeName);
			}

			if(handler.safeToRead) {
				FileUtil.Copy(input, output, -1);
				output.Flush();
				return new FilterStatus(charset, typeName);
			}

			handler.ThrowUnsafeContentTypeException();
		}
		return null;
	}

	public static string DetectCharset(byte[] input, int length, FilterMIMEType handler, string maybeCharset) {
		// Detect charset
		string charset = DetectBOM(input, length);
		if((charset == null) && (handler.charsetExtractor != null)) {
			BOMDetection bom = handler.charsetExtractor.GetCharsetByBOM(input, length);
			if(bom != null) {
				charset = bom.charset;
				if(charset != null) {
					// These detections are not firm, and can detect a family e.g. ASCII, EBCDIC,
					// so check with the full extractor.
					try {
						if((charset = handler.charsetExtractor.GetCharset(input, length, charset)) != null) {
							if(logMINOR)
								Logger.Minor(typeof(ContentFilter), "Returning charset: "+charset);
							return charset;
						} else if(bom.mustHaveCharset)
							throw new UndetectableCharsetException(bom.charset);
					} catch (DataFilterException e) {
						// Ignore
					}

				}
			}

			// Obviously, this is slow!
			// This is why we need to detect on insert.

			if(handler.defaultCharset != null) {
				try {
					if((charset = handler.charsetExtractor.GetCharset(input, length, handler.defaultCharset)) != null) {
				        if(logMINOR)
				        	Logger.Minor(typeof(ContentFilter), "Returning charset: "+charset);
						return charset;
					}
				} catch (DataFilterException e) {
					// Ignore
				}
			}
			try {
				if((charset = handler.charsetExtractor.GetCharset(input, length, "ISO-8859-1")) != null)
					return charset;
			} catch (DataFilterException e) {
				// Ignore
			}
			try {
				if((charset = handler.charsetExtractor.GetCharset(input, length, "UTF-8")) != null)
					return charset;
			} catch (DataFilterException e) {
				// Ignore
			}
			try {
				if((charset = handler.charsetExtractor.GetCharset(input, length, "UTF-16")) != null)
					return charset;
			} catch (DataFilterException e) {
				// Ignore
			}
			try {
				if((charset = handler.charsetExtractor.GetCharset(input, length, "UTF-32")) != null)
					return charset;
			} catch (ArgumentException e) {
				// Doesn't seem to be supported by prior to 1.6.
		        if(logMINOR)
		        	Logger.Minor(typeof(ContentFilter), "UTF-32 not supported");
			} catch (DataFilterException e) {
				// Ignore
			}

		}

		// If no BOM, use the charset from the referring document.
		if(handler.useMaybeCharset && maybeCharset != null && (!maybeCharset.JIsEmpty()))
			return maybeCharset;

		if(charset != null)
			return charset;

		// If it doesn't have a BOM, then it's *probably* safe to use as default.

		return handler.defaultCharset;
	}

	/**
	 * Detect a Byte Order Mark, a sequence of bytes which identifies a document as encoded with a
	 * specific charset.
	 * @throws IOException
	 */
	private static string DetectBOM(byte[] input, int length) {
		if(StartsWith(input, bom_utf8, length))
			return "UTF-8";
		if(StartsWith(input, bom_utf16_be, length))
			return "UTF-16BE";
		if(StartsWith(input, bom_utf16_le, length))
			return "UTF-16LE";
		if(StartsWith(input, bom_utf32_be, length))
			return "UTF-32BE";
		if(StartsWith(input, bom_utf32_le, length))
			return "UTF-32LE";
		// We do NOT support UTF-32-2143 or UTF-32-3412
		// Java does not have charset support for them, and well,
		// very few people create web content on a PDP-11!

		if(StartsWith(input, bom_utf32_2143, length))
			throw new UnsupportedCharsetInFilterException("UTF-32-2143");
		if(StartsWith(input, bom_utf32_3412, length))
			throw new UnsupportedCharsetInFilterException("UTF-32-3412");

		if(StartsWith(input, bom_scsu, length))
			return "SCSU";
		if(StartsWith(input, bom_utf7_1, length) || StartsWith(input, bom_utf7_2, length) || StartsWith(input, bom_utf7_3, length) || StartsWith(input, bom_utf7_4, length) || StartsWith(input, bom_utf7_5, length))
			return "UTF-7";
		if(StartsWith(input, bom_utf_ebcdic, length))
			return "UTF-EBCDIC";
		if(StartsWith(input, bom_bocu_1, length))
			return "BOCU-1";
		return null;
	}

	// Byte Order Mark's - from Wikipedia. We keep all of them because a rare encoding might
	// be deliberately used by an attacker to confuse the filter, because at present a charset
	// is not mandatory, and because some browsers may pick these up anyway even if one is present.

	internal static byte[] bom_utf8 = new byte[] { (byte)0xEF, (byte)0xBB, (byte)0xBF };
	internal static byte[] bom_utf16_be = new byte[] { (byte)0xFE, (byte)0xFF };
	internal static byte[] bom_utf16_le = new byte[] { (byte)0xFF, (byte)0xFE };
	internal static byte[] bom_utf32_be = new byte[] { (byte)0, (byte)0, (byte)0xFE, (byte)0xFF };
	internal static byte[] bom_utf32_le = new byte[] { (byte)0xFF, (byte)0xFE, (byte)0, (byte)0 };
	internal static byte[] bom_scsu = new byte[] { (byte)0x0E, (byte)0xFE, (byte)0xFF };
	internal static byte[] bom_utf7_1 = new byte[] { (byte)0x2B, (byte)0x2F, (byte)0x76, (byte) 0x38 };
	internal static byte[] bom_utf7_2 = new byte[] { (byte)0x2B, (byte)0x2F, (byte)0x76, (byte) 0x39 };
	internal static byte[] bom_utf7_3 = new byte[] { (byte)0x2B, (byte)0x2F, (byte)0x76, (byte) 0x2B };
	internal static byte[] bom_utf7_4 = new byte[] { (byte)0x2B, (byte)0x2F, (byte)0x76, (byte) 0x2F };
	internal static byte[] bom_utf7_5 = new byte[] { (byte)0x2B, (byte)0x2F, (byte)0x76, (byte) 0x38, (byte) 0x2D };
	internal static byte[] bom_utf_ebcdic = new byte[] { (byte)0xDD, (byte)0x73, (byte)0x66, (byte)0x73 };
	internal static byte[] bom_bocu_1 = new byte[] { (byte)0xFB, (byte)0xEE, (byte)0x28 };

	// These BOMs are invalid. That is, we do not support them, they will produce an unrecoverable error, since we cannot decode them, but the browser might be able to, as e.g. the CSS spec refers to them.
	internal static byte[] bom_utf32_2143 = new byte[] { (byte)0x00, (byte)0x00, (byte)0xff, (byte)0xfe };
	internal static byte[] bom_utf32_3412 = new byte[] { (byte)0xfe, (byte)0xff, (byte)0x00, (byte)0x00 };

	public static bool StartsWith(byte[] data, byte[] cmp, int length) {
		if(cmp.Length > length) return false;
		for(int i=0;i<cmp.Length;i++) {
			if(data[i] != cmp[i]) return false;
		}
		return true;
	}

	public static string MimeTypeForSrc(string uriold) {
		string uriPath = uriold.JContains("?")
				? uriold.JSplit("\\?")[0]
				: uriold;
		string subMimetype;
		if (uriPath.JEndsWith(".m3u") || uriPath.JEndsWith(".m3u8")) {
			subMimetype = "audio/mpegurl";
		} else if (uriPath.JEndsWith(".flac")) {
			subMimetype = "audio/flac";
		} else if (uriPath.JEndsWith(".oga")) {
			subMimetype = "audio/ogg";
		} else if (uriPath.JEndsWith(".ogv")) {
			subMimetype = "video/ogg";
		} else if (uriPath.JEndsWith(".ogg")) {
			subMimetype = "application/ogg";
		} else if (uriPath.JEndsWith(".wav")) {
			subMimetype = "audio/vnd.wave";
		} else { // force mp3 for anything we do not know
			subMimetype = "audio/mpeg";
		}
		return subMimetype;
	}

	public class FilterStatus {
		public readonly string charset;
		public readonly string mimeType;

		internal FilterStatus(string charset, string mimeType) {
			this.charset = charset;
			this.mimeType = mimeType;
		}
	}

	/** Check whether we can safely handle a specific MIME type. Usually
	 * called when we haven't downloaded the data yet so can't filter it,
	 * so we can know whether there will be problems later.
	 * @return An UnsafeContentTypeException if there is a problem. */
	public static UnsafeContentTypeException CheckMIMEType(string expectedMIME) {
		FilterMIMEType handler = GetMIMEType(expectedMIME);
		if(handler == null || (handler.readFilter == null && !handler.safeToRead)) {
			if(handler == null) {
				if(logMINOR) Logger.Minor(typeof(ContentFilter), "Unable to get filter handler for MIME type "+expectedMIME);
				return new UnknownContentTypeException(expectedMIME);
			}
			else {
				if(logMINOR) Logger.Minor(typeof(ContentFilter), "Unable to filter unsafe MIME type "+expectedMIME);
				return new KnownUnsafeContentTypeException(handler);
			}
		}
		return null;
	}
}
