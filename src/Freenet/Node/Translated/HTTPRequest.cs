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

namespace Freenet.Support.Api;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/** A parsed HTTP request (GET or POST). Request parameters are parameters
 * encoded into the URI, or part of a POST form which is encoded as 
 * application/x-www-form-urlencoded. Parts are parameters (including files)
 * uploaded in a POST in multipart/form-data. Use of the former encoding for
 * POSTs is strongly discouraged as it has character set issues. We do 
 * support methods other than GET and POST for e.g. WebDAV, but they are not
 * common. */
public partial interface IHTTPRequest {

	/**
	 * The path of this request, where the part of the path the specified the
	 * plugin has already been removed..
	 */
	public string GetPath();

	/**
	 * 
	 * @return false if the query string was totally empty
	 */
	public bool HasParameters();

	/**
	 * Check if a parameter was set in the request at all, either with or
	 * without a value.
	 * 
	 * @param name
	 *            the name of the parameter to check
	 * @return true if the parameter was set in the request, not regarding if
	 *         the value is empty
	 */
	public bool IsParameterSet(string name);

	/**
	 * Get the value of a request parameter, using an empty string as default
	 * value if the parameter was not set. This method will never return null,
	 * so its safe to do things like
	 * 
	 * <p>
	 * <code>
	 *   if (request.getParam(&quot;abc&quot;).equals(&quot;def&quot;))
	 * </code>
	 * </p>
	 * 
	 * @param name
	 *            the name of the parameter to get
	 * @return the parameter value as String, or an empty String if the value
	 *         was missing or empty
	 */
	public string GetParam(string name);

	/**
	 * Get the value of a request parameter, using the specified default value
	 * if the parameter was not set or has an empty value.
	 * 
	 * @param name
	 *            the name of the parameter to get
	 * @param defaultValue
	 *            the default value to be returned if the parameter is missing
	 *            or empty
	 * @return either the parameter value as String, or the default value
	 */
	public string GetParam(string name, string defaultValue);

	/**
	 * Get the value of a request parameter converted to an int, using 0 as
	 * default value. If there are multiple values for this parameter, the first
	 * value is used.
	 * 
	 * @param name
	 *            the name of the parameter to get
	 * @return either the parameter value as int, or 0 if the parameter is
	 *         missing, empty or invalid
	 */
	public int GetIntParam(string name);

	/**
	 * Get the value of a request parameter converted to an <code>int</code>,
	 * using the specified default value. If there are multiple values for this
	 * parameter, the first value is used.
	 * 
	 * @param name
	 *            the name of the parameter to get
	 * @param defaultValue
	 *            the default value to be returned if the parameter is missing,
	 *            empty or invalid
	 * @return either the parameter value as int, or the default value
	 */
	public int GetIntParam(string name, int defaultValue);

	/** Get a part as an integer with a default value if it is not set. */
	public int GetIntPart(string name, int defaultValue);

	/**
	 * Get all values of a request parameter as a string array. If the parameter
	 * was not set at all, an empty array is returned, so this method will never
	 * return <code>null</code>.
	 * 
	 * @param name
	 *            the name of the parameter to get
	 * @return an array of all parameter values that might include empty values
	 */
	public string[] GetMultipleParam(string name);

	/**
	 * Get all values of a request parameter as int array, ignoring all values
	 * that can not be parsed. If the parameter was not set at all, an empty
	 * array is returned, so this method will never return <code>null</code>.
	 * 
	 * @param name
	 *            the name of the parameter to get
	 * @return an int array of all parameter values that could be parsed as int
	 */
	public int[] GetMultipleIntParam(string name);

	/** Get a file uploaded in the HTTP request. */
	public IHTTPUploadedFile GetUploadedFile(string name);

	/** Get a part as a Bucket. Parts can be very large, as they are POST
	 * data from multipart/form-data and can include uploaded files. */
	public IRandomAccessBucket GetPart(string name);

	/** Is a part set with the given name? */
	public bool IsPartSet(string name);

	/**
	 * Get a request part as a String. Parts are passed in through attached
	 * data in a POST in multipart/form-data encoding; parameters are 
	 * passed in through the URI.
	 * Returns an empty String if the length limit is exceeded and therefore is deprecated.
	 */
	public string GetPartAsString(string name, int maxlength);
	
	public string GetPartAsStringThrowing(string name, int maxlength) ;
	
	/**
	 * Gets up to maxLength characters from the part, ignores any characters after the limit.
	 * If no such part exists, an empty String is returned.
	 */
	public string GetPartAsStringFailsafe(string name, int maxlength);

	/**
	 * Get a request part as bytes.
	 * Returns an empty array if the length limit is exceeded and therefore is deprecated.
	 */
	public byte[] GetPartAsBytes(string name, int maxlength);
	
	public byte[] GetPartAsBytesThrowing(string name, int maxlength) ;
	
	/**
	 * Gets up to maxLength bytes from the part, ignores any bytes after the limit.
	 * If no such part exists, a byte[] with size 0 is returned. 
	 */
	public byte[] GetPartAsBytesFailsafe(string name, int maxlength);
	

	/** Free all the parts. They may be stored on disk so it is important
	 * that this be called at some point. */
	public void FreeParts();

	/** Get a part as a long, with a default value if it is not set. */
	public long GetLongParam(string name, long defaultValue);

	/** Get the HTTP method, typically GET or POST. */
	public string GetMethod();

	/** Get the original uploaded raw data for a POST. */
	public IBucket GetRawData();
	
	/** Get the value of a specific header on the request. */
	public string GetHeader(string name);

	/** Get the length of the original uploaded raw data for a POST. */
	public int GetContentLength();

	public string[] GetParts();

	/**
	 * Returns the names of all parameters.
	 *
	 * @return The names of all parameters
	 */
	public ICollection<string> GetParameterNames();

	/** Is the incognito=true boolean set? Sadly this does not prove that
	 * it is actually running incognito mode... */
	public bool IsIncognito();

	/** Is the browser Chrome according to User-Agent? */
	public bool IsChrome();

}
