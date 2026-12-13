using Freenet.Keys;
using Freenet.Node;
using Freenet.Client;
using Freenet.Client.Events;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Freenet.Support.Mathematics;
using Freenet.Support.Transport.IP;
using Freenet.Store;
using Freenet.Crypt;
using Freenet.Client.Async;
using Freenet.IO;
using Freenet.IO.Comm;
using Freenet.IO.Xfer;
using Freenet.Config;
using Freenet.L10n;
using Freenet.Node.UserAlerts;
using Freenet.Node.Stats;
using Freenet.Node.Probe;
using Freenet.Client.Filter;
using Freenet.Store.Caching;
using Freenet.Pluginmanager;
using Freenet.Node.Diagnostics;
using Freenet.Node.Diagnostics.Threads;
using Freenet.Clients.Http;
using Freenet.Clients.Fcp;
using Freenet.Node.Updater;
using Freenet.Clients.Http.Bookmark;
using Freenet.Clients.Http.Wizardsteps;
using Freenet.Support.Compress;
using Freenet.Crypt.Ciphers;
using Freenet.Store.SaltedHash;
using Freenet.Clients.Http.Complexhtmlnodes;
using Freenet.Support.Transport.IP;
using Freenet.Store.Caching;
using Freenet.Clients.Http.Updateableelements;
using Freenet.Clients.Http.Ajaxpush;
using Freenet.Clients.Http.Geoip;
using Freenet.Clients.Http.Utils;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * A cookie which the server has received from the client.
 * 
 * This class is not thread-safe!
 * 
 * @author xor (xor@freenetproject.org)
 */
public partial class ReceivedCookie : Cookie {
	
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(ReceivedCookie));
	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(ReceivedCookie));

	
	private string notValidatedName;
	
	private Dictionary<string, string> content;
	

	/**
	 * Constructor for creating cookies from parsed key-value pairs.
	 *
	 * Does not validate the names or values of the keys, each attribute is validated at the first call to it's getter method.
	 * Therefore, no CPU time is wasted if the client sends cookies which we do not use.
	 */
	private ReceivedCookie(string myName, Dictionary<string, string> myContent) {
		// We do not validate the input here, we only parse it if someone actually tries to access this cookie.
		notValidatedName = myName;
		content = myContent;
		
		// We do NOT parse the version even though RFC2965 requires it because Firefox (3.0.14) does not give us a version.
		
		version = 1;
		//version = Integer.parseInt(content.get("$version"));
		
		//if(version != 1)
		//	throw new IllegalArgumentException("Invalid version: " + version);
	}
	
	/**
	 * Parses the value of a "Cookie:" HTTP header and returns a list of received cookies which it contained.
	 * - A single "Cookie:" header is allowed to contain multiple cookies. Further, a HTTP request can contain multiple "Cookie" keys!.
	 * 
	 * @param httpHeader The value of a "Cookie:" header (i.e. the prefix "Cookie:" must not be contained in this parameter!) 
	 * @return A list of {@link ReceivedCookie} objects. The validity of their name/value pairs is not deeply checked, their getName() / getValue() might throw!
	 * @throws ParseException If the general formatting of the cookie is wrong.
	 */
	protected internal static List<ReceivedCookie> ParseHeader(string httpHeader) {

		if(logMINOR)
			Logger.Minor(typeof(ReceivedCookie), "Received HTTP cookie header:" + httpHeader);

		char[] header = httpHeader.ToCharArray();
		
		string currentCookieName = null;
		Dictionary<string,string> currentCookieContent = new Dictionary<string, string>(16);
		
		List<ReceivedCookie> cookies = new List<ReceivedCookie>(4); // TODO: Adjust to the usual amount of cookies which fred uses + 1
		
		// We do manual parsing instead of using regular expressions for two reasons:
		// 1. The value of cookies can be quoted, therefore it is a context-free language and not a regular language - we cannot express it with a regexp!
		// 2. Its very fast :)
		
		// Set to true if a broken browser (Konqueror) specifies a cookie where the name is NOT the first attribute.
		try {
		for(int i = 0; i < header.Length;) {
			// Skip leading whitespace of key, we must do a header.length check because there might be no more key, so we continue;
			if(JavaChar.IsWhitespace(header[i])) {
				++i;
				continue;
			}
			
			string key;
			string value = null;
			
			// Parse key
			{
				int keyBeginIndex = i;
	
				while(i < header.Length && header[i] != '=' && header[i] != ';')
					++i;
				
				int keyEndIndex = i;
				
				if(keyEndIndex >= header.Length || header[keyEndIndex] == ';')
					value = "";
				
				while(JavaChar.IsWhitespace(header[keyEndIndex-1])) // Remove trailing whitespace
					--keyEndIndex;
				
				key = new string(header, keyBeginIndex, keyEndIndex - keyBeginIndex).JToLowerCase();
				
				if(key.JIsEmpty())
					throw new JavaParseException("Invalid cookie: Contains an empty key: " + httpHeader, i);
				
				// We're done parsing the key, continue to the next character.
				++i;
			}
			
			// Parse value (empty values are allowed).
			if(value == null && i < header.Length) {
				while(JavaChar.IsWhitespace(header[i])) // Skip leading whitespace
					++i;
				
				int valueBeginIndex;
				char valueEndChar;
				
				if(header[i] == '\"') { // Value is quoted
					valueEndChar = '\"';
					valueBeginIndex = ++i;
					
					while(header[i] != valueEndChar)
						++i;
					
				} else {
					valueEndChar = ';';
					valueBeginIndex = i;
					
					while(i < header.Length && header[i] != valueEndChar)
						++i;
				}
				

				int valueEndIndex = i;
				
				while(valueEndIndex > valueBeginIndex && JavaChar.IsWhitespace(header[valueEndIndex-1])) // Remove trailing whitespace
					--valueEndIndex;

				value = new string(header, valueBeginIndex, valueEndIndex - valueBeginIndex);
				
				// We're done parsing the value, continue to the next character
				++i;
				
				// Skip whitespace between end of quotation and the semicolon following the quotation.
				if(valueEndChar == '\"') {
					while(i < header.Length && header[i] != ';') {
						if(!JavaChar.IsWhitespace(header[i]))
							throw new JavaParseException("Invalid cookie: Missing terminating semicolon after value quotation: " + httpHeader, i);
						
						++i;
					}
					
					// We found the semicolon, skip it
					++i;
				}
					
			}
			else
				value = "";
			
			// RFC2965: Name MUST be first. Anything key besides the name of the cookie begins with $. The next cookie begins if a key occurs which is not
			// prefixed with $.
			
			if(currentCookieName == null) { // We have not found the name yet, the first key/value pair must be the name and the value of the cookie.
				if(key.JCharAt(0) == '$') {
					// We cannot throw because Konqueror (4.2.2) is broken and specifies $version as the first attribute.
					//throw new IllegalArgumentException("Invalid cookie: Name is not the first attribute: " + httpHeader);
					
					currentCookieContent.JPut(key, value);
				} else {
					currentCookieName = key;
					currentCookieContent.JPut(currentCookieName, value);
				}
			} else {
				if(key.JCharAt(0) == '$')
					currentCookieContent.JPut(key, value);
				else {// We finished parsing of the current cookie, a new one starts here.
					//if(singleCookie)
					//	throw new ParseException("Invalid cookie header: Multiple cookies specified but "
					//			+ " the name of the first cookie was not the first attribute: " + httpHeader, i);
					
					cookies.JAdd(new ReceivedCookie(currentCookieName, currentCookieContent)); // Store the previous cookie.
					
					currentCookieName = key;
					currentCookieContent = new Dictionary<string, string>(16);
					currentCookieContent.JPut(currentCookieName, value);
				}
			}
		}
		}
		catch(IndexOutOfRangeException e) {
			FormatException p = new JavaParseException("Index out of bounds (" + e.Message + ") for cookie " + httpHeader, 0);
			throw p;
		}
		
		// Store the last cookie (the loop only stores the current cookie when a new one starts).
		if(currentCookieName != null)
			cookies.JAdd(new ReceivedCookie(currentCookieName, currentCookieContent));
		
		return cookies;
	}

	
	/**
	 * @throws IllegalArgumentException If the validation of the name fails.
	 */
	public override string GetName() {
		if(name == null) {
			name = ValidateName(notValidatedName);
			notValidatedName = null;
		}
		
		return name;
	}
	
	/**
	 * @throws IllegalArgumentException If the validation of the domain fails.
	 */
	public override JavaURI GetDomain() {
		if(domain == null) {
			try {
				string domainString = content.JGet("$domain");
				if(domainString == null)
					return null;
				
				domain = ValidateDomain(domainString);
			} catch (URISyntaxException e) {
				throw new ArgumentException(e.ToString(), e);
			}
		}
		
		return domain;
	}

	/**
	 * @throws IllegalArgumentException If the validation of the path fails.
	 */
	public override JavaURI GetPath() {
		if(path == null) {
			try {
				path = ValidatePath(content.JGet("$path"));
			} catch (URISyntaxException e) {
				throw new ArgumentException(e.ToString(), e);
			}
		}
		
		return path;
	}

	/**
	 * @throws IllegalArgumentException If the validation of the name fails.
	 */
	public override string GetValue() {
		if(value == null) 
			value = ValidateValue(content.JGet(GetName()));
		
		return value;
	}

// TODO: This is broken because TimeUtil.parseHTTPDate() does not work.
//	public Date getExpirationDate() {
//		if(expirationDate == null) {
//			try {
//				expirationDate = validateExpirationDate(TimeUtil.parseHTTPDate(content.get("$expires")));
//			} catch (ParseException e) {
//				throw new IllegalArgumentException(e);
//			}
//		}
//		
//		return expirationDate;
//	}

	protected internal override string EncodeToHeaderValue() {
		throw new NotSupportedException("ReceivedCookie objects cannot be encoded to a HTTP header value, use Cookie objects!");
	}
	
}
