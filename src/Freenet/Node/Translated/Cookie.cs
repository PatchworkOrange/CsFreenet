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
 * @author xor (xor@freenetproject.org)
 */
public partial class Cookie {
	/**
	 * FIXME: Where was this taken from?
	 */
	private static readonly HashSet<char> invalidValueCharacters =
		new HashSet<char>(JavaArrays.AsList(new char[] { '(', ')', '[', ']', '{', '}', '=', ',', '\"', '/', '\\', '?', '@', ':', ';' }));
	
	/**
	 * Taken from this discussion:
		<TheSeeker>        CTL            = <any US-ASCII control character
		<TheSeeker>                         (octets 0 - 31) and DEL (127)>
		<TheSeeker>        CHAR           = <any US-ASCII character (octets 0 - 127)>
		<TheSeeker>        token          = 1*<any CHAR except CTLs or separators>
		<TheSeeker>        separators     = "(" | ")" | "<" | ">" | "@" | "," | ";" | ":" | "\" | <"> | "/" | "[" | "]" | "?" | "=" | "{" | "}" | SP | HT
		<TheSeeker> so, anything from 32-126 that isn't in that list of seperators is valid.
		<p0s> TheSeeker: where did you copy that from?
		<TheSeeker> http://www.ietf.org/rfc/rfc2616.txt
	*/
	public static readonly HashSet<char> httpSeparatorCharacters =
		new HashSet<char>(JavaArrays.AsList(new char[] { '(', ')', '<', '>', '@', ',', ';', ':', '\\', '\"', '/', '[', ']', '?', '=', '{', '}', ' ', '\t' }));
	
	
	protected internal int version;
	
	protected internal JavaURI domain;
	
	protected internal JavaURI path;
	
	protected internal string name;
	
	protected internal string value;
	
	protected internal JavaDate expirationDate;
	
	protected internal bool discard;
	
	
	/**
	 * Constructor for creating cookies which are to be used in {@link ToadletContext.setCookie}.
	 * 
	 * @param myPath The path of the cookie. Must be absolute.
	 * @param myName The name of the cookie. Must be latin letters and numbers only and is converted to lowercase.
	 * @param myValue The value of the cookie. Must not contain any linebreaks. May be null, null means empty value.
	 * @throws URISyntaxException 
	 */
	public Cookie(JavaURI myPath, string myName, string myValue, JavaDate myExpirationDate) {
		version = 1;
		
		domain = null;
		path = ValidatePath(myPath);
		name = ValidateName(myName);
		value = myValue != null ? ValidateValue(myValue) : "";
		expirationDate = ValidateExpirationDate(myExpirationDate);
		discard = true; // Freenet cookies shall always be discarded when the browser is closed;
	}
	
	protected internal Cookie() {
		
	}

	/**
	 * Returns true if two Cookies have equal domain, path and name. Does not check the value!
	 */
	public bool Equals(object obj) {
		if(obj == this)
			return true;
		
		if(!(obj is Cookie))
			return false;
		
		Cookie other = (Cookie)obj;
		
		// RFC2965: Two cookies are equal if name and domain are equal with case-insensitive comparison and path is equal with case-sensitive comparison.
		// We don't have to do anything about the case here though because getName() / getDomain() returns lowercase and getPath() returns the original path.
		
		JavaURI myDomain = GetDomain(); JavaURI otherDomain = other.GetDomain();
		
		if(myDomain != null) {
			if(otherDomain == null || !otherDomain.ToString().JEquals(myDomain.ToString()))
				return false;
		} else if(otherDomain != null)
			return false;
		
		
		if(!GetPath().ToString().JEquals(other.GetPath().ToString()))
			return false;
		
		if(!GetName().JEquals(other.GetName()))
			return false;
		
		return true;
	}
	
	public int GetHashCode() {
		return domain.GetHashCode() + path.GetHashCode() + name.GetHashCode();
	}

	public static JavaURI ValidateDomain(string domainString) {
		return ValidateDomain(new JavaURI(domainString.JToLowerCase()));	
	}
	
	public static JavaURI ValidateDomain(JavaURI domain) {
		string scheme = domain.GetScheme().JToLowerCase();
		
		if(!"http".JEquals(scheme) && !"https".JEquals(scheme))
			throw new ArgumentException("Illegal cookie domain, must be http or https: " + domain);
		
		string path = domain.GetPath();
		
		if(!"".JEquals(path) && !"/".JEquals(path))
			throw new ArgumentException("Illegal cookie domain, contains a path: " + domain);
		
		return domain;
	}
	
	public static JavaURI ValidatePath(string stringPath) {
		return ValidatePath(new JavaURI(stringPath));
	}
	
	public static JavaURI ValidatePath(JavaURI path) {
		// FIXME: Be more restrictive.
		
		if(path.IsAbsolute())
			throw new ArgumentException("Illegal cookie path, must be relative: " + path);
		
		if(path.ToString().JStartsWith("/") == false)
			throw new ArgumentException("Illegal cookie path, must start with /: " + path);
		
		// RFC2965: Path is case sensitive!
		
		return path;
	}
	

	/**
	 * Validates the name of a cookie against a mixture of RFC2965, RFC2616 (from IETF.org) and personal choice :|
	 * The personal choice is mostly that it uses isISOControl for determining control characters instead of the
	 * list in the RFC - therefore, more characters are considered as control characters. 
	 * So effectively this function is more restrictive than the RFCs.
	 * TODO: Read the RFCs in depth and make this function fully compatible.
	 */
	public static string ValidateName(string name) {
		if("".JEquals(name))
			throw new ArgumentException("Name is empty.");
		
		if(!IsUSASCII(name))
			throw new ArgumentException("Invalid name, contains non-US-ASCII characters: " + name);
		
		name = name.JTrim().JToLowerCase(); // RFC2965: Name is case insensitive
		
		/*
		<TheSeeker>        CTL            = <any US-ASCII control character
		<TheSeeker>                         (octets 0 - 31) and DEL (127)>
		<TheSeeker>        CHAR           = <any US-ASCII character (octets 0 - 127)>
		<TheSeeker>        token          = 1*<any CHAR except CTLs or separators>
		<TheSeeker>        separators     = "(" | ")" | "<" | ">" | "@" | "," | ";" | ":" | "\" | <"> | "/" | "[" | "]" | "?" | "=" | "{" | "}" | SP | HT
		<TheSeeker> so, anything from 32-126 that isn't in that list of seperators is valid.
		<p0s> TheSeeker: where did you copy that from?
		<TheSeeker> http://www.ietf.org/rfc/rfc2616.txt
		<TheSeeker> The following grammar uses the notation, and tokens DIGIT (decimal digits), token (informally, a sequence of non-special, non-white space characters), and http_URL from the HTTP/1.1 specification [RFC2616] to describe their syntax.
		<TheSeeker>        quoted-string  = ( <"> *(qdtext | quoted-pair ) <"> )
		<TheSeeker>        qdtext         = <any TEXT except <">>
		<TheSeeker>        TEXT           = <any OCTET except CTLs, but including LWS>
		<TheSeeker>        LWS            = [CRLF] 1*( SP | HT )
		<TheSeeker>        OCTET          = <any 8-bit sequence of data>
		<TheSeeker> so, if it's quoted, it can be anything 32-126 and 128-255 (except a quote char, obviously)
		*/

		foreach (char c in name.ToCharArray()) {
			if(JavaChar.IsWhitespace(c))
				throw new ArgumentException("Invalid name, contains whitespace: " + name);
			
			// From isISOControl javadoc: A character is considered to be an ISO control character if its in the range [0,31] or [127,159]
			if(JavaChar.IsISOControl(c))
				throw new ArgumentException("Invalid name, contains control characters.");
			
			if(httpSeparatorCharacters.JContains(c))
				throw new ArgumentException("Invalid name, contains one of the explicitely disallowed characters: " + name);
		}
		
		if(		name.JStartsWith("$")
				|| "comment".JEquals(name)
				|| "discard".JEquals(name)
				|| "domain".JEquals(name)
				|| "expires".JEquals(name)
				|| "max-age".JEquals(name)
				|| "path".JEquals(name)
				|| "secure".JEquals(name)
				|| "version".JEquals(name)
				)
			throw new ArgumentException("Name is reserved: " + name);
		
		return name;
	}
	
	private static bool IsUSASCII(string name) {
		for(int i=0;i<name.Length;i++) {
			char c = name.JCharAt(i);
			// Java chars are unicode. Unicode is a superset of US-ASCII.
			if(c < 32 || c > 126)
				return false;
		}
		return true;
	}

	/**
	 * Validates the value of a cookie against a mixture of RFC2965, RFC2616 (from IETF.org) and personal choice :|
	 * The personal choice is mostly that it uses isISOControl for determining control characters instead of the
	 * list in the RFC - therefore, more characters are considered as control characters. 
	 * So effectively this function is more restrictive than the RFCs.
	 * TODO: Read the RFCs in depth and make this function fully compatible.
	 */
	public static string ValidateValue(string value) {
		if(!IsUSASCII(value))
			throw new ArgumentException("Invalid value, contains non-US-ASCII characters: " + value);
		
		value = value.JTrim();

		/*
		<TheSeeker>        CTL            = <any US-ASCII control character
		<TheSeeker>                         (octets 0 - 31) and DEL (127)>
		<TheSeeker>        CHAR           = <any US-ASCII character (octets 0 - 127)>
		<TheSeeker>        token          = 1*<any CHAR except CTLs or separators>
		<TheSeeker>        separators     = "(" | ")" | "<" | ">" | "@" | "," | ";" | ":" | "\" | <"> | "/" | "[" | "]" | "?" | "=" | "{" | "}" | SP | HT
		<TheSeeker> so, anything from 32-126 that isn't in that list of seperators is valid.
		<p0s> TheSeeker: where did you copy that from?
		<TheSeeker> http://www.ietf.org/rfc/rfc2616.txt
		<TheSeeker> The following grammar uses the notation, and tokens DIGIT (decimal digits), token (informally, a sequence of non-special, non-white space characters), and http_URL from the HTTP/1.1 specification [RFC2616] to describe their syntax.
		<TheSeeker>        quoted-string  = ( <"> *(qdtext | quoted-pair ) <"> )
		<TheSeeker>        qdtext         = <any TEXT except <">>
		<TheSeeker>        TEXT           = <any OCTET except CTLs, but including LWS>
		<TheSeeker>        LWS            = [CRLF] 1*( SP | HT )
		<TheSeeker>        OCTET          = <any 8-bit sequence of data>
		<TheSeeker> so, if it's quoted, it can be anything 32-126 and 128-255 (except a quote char, obviously)
		*/

		foreach (char c in value.ToCharArray()) {
			// We allow whitespace in the value because quotation is allowed and supported by the parser in ReceivedCookie

			if(JavaChar.IsISOControl(c))
				throw new ArgumentException("Invalid value, contains control characters.");
			
			// TODO: The source of the invalid value characters list is not mentioned in its javadoc - it has to be re-validated
			if(invalidValueCharacters.JContains(c))
				throw new ArgumentException("Invalid value, contains one of the explicitely disallowed characters: " + value);
		}
		
		return value;
	}
	
	public static JavaDate ValidateExpirationDate(JavaDate expirationDate) {
		if(new JavaDate().After(expirationDate))
			throw new ArgumentException("Illegal expiration date, is in past: " + expirationDate);
		
		return expirationDate;
	}
	
	public virtual JavaURI GetDomain() {
		return domain;
	}

	public virtual JavaURI GetPath() {
		return path;
	}

	public virtual string GetName() {
		return name;
	}

	public virtual string GetValue() {
		return value;
	}
	
// TODO: This is broken in ReceivedCookie so it is also commented out here. See ReceivedCookie for the explanation.
//	public Date getExpirationDate() {
//		return expirationDate;
//	}

	
	/**
	 * Encodes the content of this cookie to the HTTP header value representation as of RFC2965.
	 * Does not quote any of the values as Firefox 4 does not support quotation and the latest IETF draft for cookies does not contain
	 * quotation: http://tools.ietf.org/html/draft-ietf-httpstate-cookie-23
	 * The key "set-cookie2:" is not prefixed to the returned String!
	 */
	protected internal virtual string EncodeToHeaderValue() {
		StringBuilder sb = new StringBuilder(512); // TODO: As soon as something else besides Freetalk uses cookies, adjust this value.
		
		// RFC2965: Name MUST be first.
		sb.Append(name); sb.Append("="); sb.Append(value); sb.Append(';');
		
		sb.Append("version="); sb.Append(version); sb.Append(';');
		
		if(domain != null) {
			sb.Append("domain="); sb.Append(domain); sb.Append(';');
		}
		
		sb.Append("path="); sb.Append(path); sb.Append(';');
		
		sb.Append("expires="); sb.Append(TimeUtil.MakeHTTPDate(expirationDate.GetTime())); sb.Append(';');
		
		if(discard) {
			sb.Append("discard="); sb.Append(discard); sb.Append(';');
		}
		
		return sb.ToString();
	}

}
