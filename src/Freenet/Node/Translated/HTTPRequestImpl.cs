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
 * Used for passing all HTTP request information to the FredPlugin that handles
 * the request. It parses the query string and has several methods for accessing
 * the request parameter values.
 * 
 * @author nacktschneck
 */
public partial class HTTPRequestImpl : IHTTPRequest {

	/**
	 * This map is used to store all parameter values.
	 *  
	 * Don't access this map directly, use {@link #getParameterValueList(String)} and
	 * {@link #isParameterSet(String)} instead
	 */
	private readonly IDictionary<string, IList<string>> parameterNameValuesMap = new JavaHashMap<string, IList<string>>();

	/**
	 * the original URI as given to the constructor
	 */
	private JavaURI uri;
	
	/**
	 * The headers sent by the client
	 */
	private MultiValueTable<string, string> headers;
	
	/**
	 * The data sent in the connection
	 */
	private IBucket data;
	
	/**
	 * A hashmap of buckets that we use to store all the parts for a multipart/form-data request
	 */
	private IDictionary<string, IRandomAccessBucket> parts;
	
	private bool freedParts;
	
	/** A map for uploaded files. */
	private IDictionary<string, HTTPUploadedFileImpl> uploadedFiles = new JavaHashMap<string, HTTPUploadedFileImpl>();
	
	private readonly IBucketFactory bucketfactory;
	
	private readonly string method;

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(HTTPRequestImpl));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}

	/**
	 * Create a new HTTPRequest for the given URI and parse its request
	 * parameters.
	 * 
	 * @param uri
	 *            the URI being requested
	 */
	public HTTPRequestImpl(JavaURI uri, string method) {
		this.uri = uri;
		this.ParseRequestParameters(uri.GetRawQuery(), true, false);
		this.data = null;
		this.parts = null;
		this.bucketfactory = null;
		this.method = method;
	}

	/**
	 * Creates a new HTTPRequest for the given path and url-encoded query string
	 * 
	 * @param path i.e. /test/test.html
	 * @param encodedQueryString a=some+text&b=abc%40def.de
	 * @throws URISyntaxException if the URI is invalid
	 */
	public HTTPRequestImpl(string path, string encodedQueryString, string method) {
		this.data = null;
		this.parts = null;
		this.bucketfactory = null;
		if ((encodedQueryString!=null) && !encodedQueryString.JIsEmpty()) {
			this.uri = new JavaURI(path+ '?' +encodedQueryString);
		} else {
			this.uri = new JavaURI(path);
		}
		this.method = method;
		this.ParseRequestParameters(uri.GetRawQuery(), true, false);
	}
	
	/**
	 * Creates a new HTTPRequest for the given URI and data.
	 * 
	 * @param uri The URI being requested
	 * @param h Client headers
	 * @param d The data
	 * @param ctx The toadlet context (for headers and bucket factory)
	 * @throws URISyntaxException if the URI is invalid
	 */
	public HTTPRequestImpl(JavaURI uri, IBucket d, IToadletContext ctx, string method) {
		this.uri = uri;
		this.headers = ctx.GetHeaders();
		this.ParseRequestParameters(uri.GetRawQuery(), true, false);
		this.data = d;
		this.parts = new JavaHashMap<string, IRandomAccessBucket>();
		this.bucketfactory = ctx.GetBucketFactory();
		this.method = method;
		if(data != null) {
			try {
				this.ParseMultiPartData();
			} catch (IOException ioe) {
				Logger.Error(this, "Temporary files error ? Could not parse: "+ioe, ioe);
			}
		}
	}
	

	/* (non-Javadoc)
	 * @see freenet.clients.http.HTTPRequest#getPath()
	 */
	public virtual string GetPath() {
		return this.uri.GetPath();
	}


	/* (non-Javadoc)
	 * @see freenet.clients.http.HTTPRequest#hasParameters()
	 */
	public virtual bool HasParameters() {
		return ! this.parameterNameValuesMap.JIsEmpty();
	}

	/**
	 * Returns the names of all parameters.
	 *
	 * @return The names of all parameters
	 */
	public virtual ICollection<string> GetParameterNames() {
		return parameterNameValuesMap.Keys;
	}

	/**
	 * Parse the query string and populate {@link #parameterNameValuesMap} with
	 * the lists of values for each parameter. If this method is not called at
	 * all, all other methods would be useless. Because they rely on the
	 * parameter map to be filled.
	 * 
	 * @param queryString
	 *            the query string in its raw form (not yet url-decoded)
	 * @param doUrlDecoding TODO
	 */
	private void ParseRequestParameters(string queryString, bool doUrlDecoding, bool asParts) {

		if(logMINOR) Logger.Minor(this, "queryString is "+queryString+", doUrlDecoding="+doUrlDecoding);

		IDictionary<string, IList<string>> parameters = ParseUriParameters(queryString, doUrlDecoding);

		if (asParts) {
			foreach (KeyValuePair<string, IList<string>> parameterValues in parameters) {
				IList<string> values = parameterValues.GetValue();
				string value = values.JGet(values.Size() - 1);
				byte[] buf = value.JGetBytesUtf8();
				IRandomAccessBucket b = new SimpleReadOnlyArrayBucket(buf);
				parts.JPut(parameterValues.GetKey(), b);
				if(logMINOR)
					Logger.Minor(this, "Added as part: name="+parameterValues.GetKey()+" value="+value);
			}
		} else {
			parameterNameValuesMap.Clear();
			parameterNameValuesMap.PutAll(parameters);
		}
	}

	/**
	 * Get the first value of the parameter with the given name.
	 * 
	 * @param name
	 *            the name of the parameter to get
	 * @return the first value or <code>null</code> if the parameter was not
	 *         set
	 */
	private string GetParameterValue(string name) {
		if (!this.IsParameterSet(name)) {
			return null;
		}
		IList<string> allValues = this.GetParameterValueList(name);
		return allValues.JGet(0);
	}

	/**
	 * Get the list of all values for the parameter with the given name. When
	 * this method is called for a given parameter for the first time, a new
	 * empty list of values is created and stored in
	 * {@link #parameterNameValuesMap}. This list is returned and should be
	 * used to add parameter values. If you only want to check if a parameter is
	 * set at all, you must use {@link #isParameterSet(String)}.
	 * 
	 * @param name
	 *            the name of the parameter to get
	 * @return the list of all values for this parameter that were parsed so
	 *         far.
	 */
	private IList<string> GetParameterValueList(string name) {
		IList<string> values = this.parameterNameValuesMap.JGet(name);
		if (values == null) {
			values = new JavaLinkedList<string>();
			this.parameterNameValuesMap.JPut(name, values);
		}
		return values;
	}

	/**
	 * Parses the parameters from the given query string, optionally decoding
	 * the parameters using UTF-8.
	 *
	 * @param queryString
	 *            The query string to decode
	 * @param doUrlDecoding
	 *            {@code true} to decode the parameter names and values
	 * @return The decoded parameters
	 */
	public static IDictionary<string, IList<string>> ParseUriParameters(string queryString, bool doUrlDecoding) {
		if(logMINOR) Logger.Minor(typeof(HTTPRequestImpl), "queryString is "+queryString+", doUrlDecoding="+doUrlDecoding);

		/* create result map. */
		IDictionary<string, IList<string>> parameters = new JavaHashMap<string, IList<string>>();

		// nothing to do if there was no query string in the URI
		if ((queryString == null) || queryString.JIsEmpty()) {
			return parameters;
		}

		// iterate over all tokens in the query string (separated by &)
		JavaStringTokenizer tokenizer = new JavaStringTokenizer(queryString, "&");
		while (tokenizer.HasMoreTokens()) {
			string nameValueToken = tokenizer.NextToken();

			if(logMINOR) Logger.Minor(typeof(HTTPRequestImpl), "Token: "+nameValueToken);

			// a token can be either a name, or a name value pair...
			string name = null;
			string value = "";
			int indexOfEqualsChar = nameValueToken.JIndexOf('=');
			if (indexOfEqualsChar < 0) {
				// ...it's only a name, so the value stays emptys
				name = nameValueToken;
				if(logMINOR) Logger.Minor(typeof(HTTPRequestImpl), "Name: "+name);
			} else if (indexOfEqualsChar == nameValueToken.Length - 1) {
				// ...it's a name with an empty value, so remove the '='
				// character
				name = nameValueToken.JSubstring(0, indexOfEqualsChar);
				if(logMINOR) Logger.Minor(typeof(HTTPRequestImpl), "Name: "+name);
			} else {
				// ...it's a name value pair, split into name and value
				name = nameValueToken.JSubstring(0, indexOfEqualsChar);
				value = nameValueToken.JSubstring(indexOfEqualsChar + 1);
				if(logMINOR) Logger.Minor(typeof(HTTPRequestImpl), "Name: "+name+" Value: "+value);
			}

			// url-decode the name and value
			if (doUrlDecoding) {
					try {
						name = JavaURLDecoder.Decode(name);
						value = JavaURLDecoder.Decode(value);
					} catch (ArgumentException e) {
						throw new Exception("Impossible: JVM doesn't support UTF-8: " + e, e);
					}
				if(logMINOR) {
					Logger.Minor(typeof(HTTPRequestImpl), "Decoded name: "+name);
					Logger.Minor(typeof(HTTPRequestImpl), "Decoded value: "+value);
				}
			}

			IList<string> values = parameters.JGet(name);
			if (values == null) {
				values = new List<string>();
				parameters.JPut(name, values);
			}
			values.JAdd(value);
		}

		return parameters;
	}

	/**
	 * Creates a query string from the given parameters.
	 *
	 * @param parameterValues
	 *            The parameters to create a query string from
	 * @param doUrlEncoding
	 *            {@code true} if encoding for HTTP headers, {@code false} to
	 *            only encode unsafe characters
	 * @return The query string
	 */
	public static string CreateQueryString(IDictionary<string, IList<string>> parameterValues, bool doUrlEncoding) {
		StringBuilder queryString = new StringBuilder();
		foreach (KeyValuePair<string, IList<string>> parameter in parameterValues) {
			foreach (string value in parameter.GetValue()) {
				if (queryString.Length > 0) {
					queryString.Append('&');
				}
				queryString.Append(URLEncoder.Encode(parameter.GetKey(), doUrlEncoding));
				queryString.Append('=');
				queryString.Append(URLEncoder.Encode(value, doUrlEncoding));
			}
		}
		return queryString.ToString();
	}

	/* (non-Javadoc)
	 * @see freenet.clients.http.HTTPRequest#isParameterSet(java.lang.String)
	 */
	public virtual bool IsParameterSet(string name) {
		return this.parameterNameValuesMap.ContainsKey(name);
	}

	/* (non-Javadoc)
	 * @see freenet.clients.http.HTTPRequest#getParam(java.lang.String)
	 */
	public virtual string GetParam(string name) {
		return this.GetParam(name, "");
	}

	/* (non-Javadoc)
	 * @see freenet.clients.http.HTTPRequest#getParam(java.lang.String, java.lang.String)
	 */
	public virtual string GetParam(string name, string defaultValue) {
		string value = this.GetParameterValue(name);
		if (value == null || value.JIsEmpty()) {
			return defaultValue;
		}
		return value;
	}

	/* (non-Javadoc)
	 * @see freenet.clients.http.HTTPRequest#getIntParam(java.lang.String)
	 */
	public virtual int GetIntParam(string name) {
		return this.GetIntParam(name, 0);
	}

	/* (non-Javadoc)
	 * @see freenet.clients.http.HTTPRequest#getIntParam(java.lang.String, int)
	 */
	public virtual int GetIntParam(string name, int defaultValue) {
		if (!this.IsParameterSet(name)) {
			return defaultValue;
		}
		string value = this.GetParameterValue(name);
		try {
			return JavaNum.ParseInt(value);
		} catch (FormatException e) {
			return defaultValue;
		}
	}

	/* (non-Javadoc)
	 * @see freenet.clients.http.HTTPRequest#getIntPart(java.lang.String, int)
	 */
	public virtual int GetIntPart(string name, int defaultValue) {
		if (!this.IsPartSet(name)) {
			return defaultValue;
		}
		string value = this.GetPartAsString(name, 32);
		try {
			return JavaNum.ParseInt(value);
		} catch (FormatException e) {
			return defaultValue;
		}
	}

	// TODO: add similar methods for long, boolean etc.

	/* (non-Javadoc)
	 * @see freenet.clients.http.HTTPRequest#getMultipleParam(java.lang.String)
	 */
	public virtual string[] GetMultipleParam(string name) {
		IList<string> valueList = this.GetParameterValueList(name);
		string[] values = new string[valueList.Size()];
		valueList.ToArray();
		return values;
	}

	/* (non-Javadoc)
	 * @see freenet.clients.http.HTTPRequest#getMultipleIntParam(java.lang.String)
	 */
	public virtual int[] GetMultipleIntParam(string name) {
		IList<string> valueList = this.GetParameterValueList(name);

		// try parsing all values and put the valid Integers in a new list
		IList<int> intValueList = new List<int>();
		for (int i = 0; i < valueList.Size(); i++) {
			try {
				intValueList.JAdd(JavaNum.ParseInt(valueList.JGet(i)));
			} catch (Exception e) {
				// ignore invalid parameter values
			}
		}

		// convert the valid Integers to an array of ints
		int[] values = new int[intValueList.Size()];
		for (int i = 0; i < intValueList.Size(); i++) {
			values[i] = intValueList.JGet(i);
		}
		return values;
	}


	// TODO: add similar methods for multiple long, boolean etc.
	
	
	/**
	 * Parse submitted data from a bucket.
	 * Note that if this is application/x-www-form-urlencoded, it will come out as
	 * params, whereas if it is multipart/form-data it will be separated into buckets.
	 */
	private void ParseMultiPartData() {
		Stream @is = null;
		LineReadingInputStream lis = null;
		Stream bucketos = null;

		try {
			if(data == null)
				return;
			string ctype = this.headers.GetFirst("content-type");
			if(ctype == null)
				return;
			if(logMINOR)
				Logger.Minor(this, "Uploaded content-type: " + ctype);
			string[] ctypeparts = ctype.JSplit(";");
			if(ctypeparts[0].JEqualsIgnoreCase("application/x-www-form-urlencoded")) {
				// Completely different encoding, but easy to handle
				if(data.Size() > 1024 * 1024)
					throw new IOException("Too big");
				byte[] buf = BucketTools.ToByteArray(data);
				string s = Encoding.ASCII.GetString(buf);
				ParseRequestParameters(s, true, true);
			}
			if(!ctypeparts[0].JTrim().JEqualsIgnoreCase("multipart/form-data") || (ctypeparts.Length < 2))
				return;

			string boundary = null;
			foreach (string ctypepart in ctypeparts) {
				string[] subparts = ctypepart.JSplit("=");
				if((subparts.Length == 2) && subparts[0].JTrim().JEqualsIgnoreCase("boundary"))
					boundary = subparts[1];
			}

			if((boundary == null) || boundary.JIsEmpty())
				return;
			if(boundary.JCharAt(0) == '"')
				boundary = boundary.JSubstring(1);
			if(boundary.JCharAt(boundary.Length - 1) == '"')
				boundary = boundary.JSubstring(0, boundary.Length - 1);

			boundary = "--" + boundary;

			if(logMINOR)
				Logger.Minor(this, "Boundary is: " + boundary);

			@is = this.data.GetInputStream();
			lis = new LineReadingInputStream(@is);

			string line;
			line = lis.ReadLine(100, 100, false); // really it's US-ASCII, but ISO-8859-1 is close enough.
			while((@is.Available() > 0) && !line.JEquals(boundary)) {
				line = lis.ReadLine(100, 100, false);
			}

			boundary = "\r\n" + boundary;

			IRandomAccessBucket filedata = null;
			string name = null;
			string filename = null;
			string contentType = null;

			while(@is.Available() > 0) {
				name = null;
				filename = null;
				contentType = null;
				// chomp headers
				while((line = lis.ReadLine(200, 200, true)) /* should be UTF-8 as we told the browser to send UTF-8 */ != null) {
					if(line.JIsEmpty())
						break;

					string[] lineparts = line.JSplit(":");
					if(lineparts == null || lineparts.Length == 0)
						continue;
					string hdrname = lineparts[0].JTrim();

					if(hdrname.JEqualsIgnoreCase("Content-Disposition")) {
						if(lineparts.Length < 2)
							continue;
						string[] valueparts = lineparts[1].JSplit(";");

						for(int i = 0; i < valueparts.Length; i++) {
							string[] subparts = valueparts[i].JSplit("=");
							if(subparts.Length != 2)
								continue;
							string fieldname = subparts[0].JTrim();
							string value = subparts[1].JTrim();
							if(value.JStartsWith("\"") && value.JEndsWith("\""))
								value = value.JSubstring(1, value.Length - 1);
							if(fieldname.JEqualsIgnoreCase("name"))
								name = value;
							else if(fieldname.JEqualsIgnoreCase("filename"))
								filename = value;
						}
					}
					else if(hdrname.JEqualsIgnoreCase("Content-Type")) {
						contentType = lineparts[1].JTrim();
						if(logMINOR)
							Logger.Minor(this, "Parsed type: " + contentType);
					}
					else {
					// Do nothing, irrelevant header
					}
				}

				if(name == null)
					continue;

				// we should be at the data now. Start reading it in, checking for the
			// boundary string

				// we can only give an upper bound for the size of the bucket
				filedata = this.bucketfactory.MakeBucket(@is.Available());
				bucketos = filedata.GetOutputStream();
				// buffer characters that match the boundary so far
			// FIXME use whatever charset was used
				byte[] bbound = boundary.JGetBytesUtf8(); // ISO-8859-1? boundary should be in US-ASCII
				int offset = 0;
				while((@is.Available() > 0) && (offset < bbound.Length)) {
					byte b = (byte) @is.JRead();

					if(b == bbound[offset])
						offset++;
					else if((b != bbound[offset]) && (offset > 0)) {
						// offset bytes matched, but no more
					// write the bytes that matched, then the non-matching byte
						bucketos.Write(bbound, 0, offset);
						offset = 0;
						if(b == bbound[0])
							offset = 1;
						else
							bucketos.Write(b);
					}
					else
						bucketos.Write(b);
				}

				bucketos.Close();
				bucketos = null;
			
				parts.JPut(name, filedata);
				if(logMINOR)
					Logger.Minor(this, "Name = " + name + " length = " + filedata.Size() + " filename = " + filename);
				if(filename != null)
					uploadedFiles.JPut(name, new HTTPUploadedFileImpl(filename, contentType, filedata));
			}
		}
		finally {
			Closer.Close(bucketos);
			Closer.Close(lis);
			Closer.Close(@is);
			Closer.Close(@is);
		}
	}
	
	/* (non-Javadoc)
	 * @see freenet.clients.http.HTTPRequest#getUploadedFile(java.lang.String)
	 */
	public virtual IHTTPUploadedFile GetUploadedFile(string name) {
		return uploadedFiles.JGet(name);
	}
	
	/* (non-Javadoc)
	 * @see freenet.clients.http.HTTPRequest#getPart(java.lang.String)
	 */
	public virtual IRandomAccessBucket GetPart(string name) {
		if(freedParts) throw new InvalidOperationException("Already freed");
		return this.parts.JGet(name);
	}
	
	/* (non-Javadoc)
	 * @see freenet.clients.http.HTTPRequest#isPartSet(java.lang.String)
	 */
	public virtual bool IsPartSet(string name) {
		if(freedParts) throw new InvalidOperationException("Already freed");
		if(parts == null)
			return false;

		return this.parts.ContainsKey(name);
	}

	public virtual string GetPartAsString(string name, int maxlength) {
		return Encoding.UTF8.GetString(GetPartAsBytes(name, maxlength));
	}
	
	public virtual string GetPartAsStringThrowing(string name, int maxLength) {
		if(freedParts) throw new InvalidOperationException("Already freed");
		IBucket part = this.parts.JGet(name);
		
		if(part == null)
			throw new NoSuchElementException(name);
		
		if(part.Size() > maxLength)
			throw new SizeLimitExceededException();
		
		return GetPartAsLimitedString(part, maxLength);
	}
	
	public virtual string GetPartAsStringFailsafe(string name, int maxLength) {
		if(freedParts) throw new InvalidOperationException("Already freed");
		IBucket part = this.parts.JGet(name);
		return part == null ? "" : GetPartAsLimitedString(part, maxLength);
	}
	
	private string GetPartAsLimitedString(IBucket part, int maxLength) {
		return Encoding.UTF8.GetString(GetPartAsLimitedBytes(part, maxLength));
	}

	/* (non-Javadoc)
	 * @see freenet.clients.http.HTTPRequest#getPartAsString(java.lang.String, int)
	 */
	public virtual byte[] GetPartAsBytes(string name, int maxlength) {
		if(freedParts) throw new InvalidOperationException("Already freed");
		IBucket part = this.parts.JGet(name);
		if(part == null) return new byte[0];
		
		if (part.Size() > maxlength) return new byte[0];
		
		Stream @is = null;
		DataInputStream dis = null;
		try {
			@is = part.GetInputStream();
			dis = new DataInputStream(@is);
			byte[] buf = new byte[(int)Math.Min(part.Size(), maxlength)];
			dis.ReadFully(buf);
			return buf;
		} catch (IOException ioe) {
	         Logger.Error(this, "Caught IOE:" + ioe.Message);
		} finally {
			Closer.Close(dis);
			if(dis == null) Closer.Close(@is); // DataInputStream.close() does this for us normally
		}
		
		return new byte[0];
	}
	
	public virtual byte[] GetPartAsBytesThrowing(string name, int maxLength) {
		if(freedParts) throw new InvalidOperationException("Already freed");
		IBucket part = this.parts.JGet(name);
		
		if(part == null)
			throw new NoSuchElementException(name);
		
		if(part.Size() > maxLength)
			throw new SizeLimitExceededException();
		
		return GetPartAsLimitedBytes(part, maxLength);
	}
	
	public virtual byte[] GetPartAsBytesFailsafe(string name, int maxLength) {
		if(freedParts) throw new InvalidOperationException("Already freed");
		IBucket part = this.parts.JGet(name);
		return part == null ? new byte[0] : GetPartAsLimitedBytes(part, maxLength);
	}
	
	private byte[] GetPartAsLimitedBytes(IBucket part, int maxLength) {
		Stream @is = null;
		DataInputStream dis = null;
		try {
			@is = part.GetInputStream();
			dis = new DataInputStream(@is);
			byte[] buf = new byte[(int)Math.Min(part.Size(), maxLength)];
			dis.ReadFully(buf, 0, buf.Length);
			return buf;
		} catch (IOException ioe) {
	         Logger.Error(this, "Caught IOE:" + ioe.Message);
	         return new byte[0];
		} finally {
			Closer.Close(dis);
			if(dis == null) Closer.Close(@is); // DataInputStream.close() does this for us normally
		}
	}
	
	/* (non-Javadoc)
	 * @see freenet.clients.http.HTTPRequest#freeParts()
	 */
	public virtual void FreeParts() {
		if (this.parts == null) return;
		
		foreach (IBucket b in this.parts.Values) {
			b.Free();
		}
		parts.Clear();
		freedParts = true;
		// Do not free data. Caller is responsible for that.
	}

	/* (non-Javadoc)
	 * @see freenet.clients.http.HTTPRequest#getLongParam(java.lang.String, long)
	 */
	public virtual long GetLongParam(string name, long defaultValue) {
		if (!this.IsParameterSet(name)) {
			return defaultValue;
		}
		string value = this.GetParameterValue(name);
		try {
			return Fields.ParseLong(value);
		} catch (FormatException e) {
			return defaultValue;
		}
	}

	/**
	 * Container for uploaded files in HTTP POST requests.
	 * 
	 * @author David 'Bombe' Roden &lt;bombe@freenetproject.org&gt;
	 * @version $Id$
	 */
	public partial class HTTPUploadedFileImpl : IHTTPUploadedFile {

		/** The filename. */
		internal readonly string filename;

		/** The content type. */
		internal readonly string contentType;

		/** The data. */
		internal readonly IBucket data;

		/**
		 * Creates a new file with the specified filename, content type, and
		 * data.
		 * 
		 * @param filename
		 *            The name of the file
		 * @param contentType
		 *            The content type of the file
		 * @param data
		 *            The data of the file
		 */
		public HTTPUploadedFileImpl(string filename, string contentType, IBucket data) {
			this.filename = filename;
			this.contentType = contentType;
			this.data = data;
		}

		/* (non-Javadoc)
		 * @see freenet.clients.http.HTTPUploadedFile#getContentType()
		 */
		public virtual string GetContentType() {
			return contentType;
		}

		/* (non-Javadoc)
		 * @see freenet.clients.http.HTTPUploadedFile#getData()
		 */
		public virtual IBucket GetData() {
			return data;
		}

		/* (non-Javadoc)
		 * @see freenet.clients.http.HTTPUploadedFile#getFilename()
		 */
		public virtual string GetFilename() {
			return filename;
		}

	}

	public virtual string GetMethod() {
		return method;
	}

	public virtual IBucket GetRawData() {
		return data;
	}

	public virtual string GetHeader(string name) {
		; // Assert(name.JEquals(name.JToLowerCase()))
		return this.headers.GetFirst(name.JToLowerCase());
	}

	public virtual int GetContentLength() {
		string slen = headers.GetFirst("content-length");
		if (slen == null)
			return -1;
		// it is already parsed, so NumberFormatException can not happens here
		return JavaNum.ParseInt(slen);
	}

	public virtual string[] GetParts() {
		if(freedParts) throw new InvalidOperationException("Already freed");
		return parts.Keys.JToArray<string>();
	}

	public virtual bool IsIncognito() {
		if(IsParameterSet("incognito"))
			return JavaNum.ParseBoolean(GetParam("incognito"));
		return false;
	}

	public virtual bool IsChrome() {
		string ua = GetHeader("user-agent");
		if(ua != null) {
			if(ua.JContains("Chrome")) return true;
		}
		return false;
	}


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
