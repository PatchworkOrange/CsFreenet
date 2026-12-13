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
using FilterStatus = Freenet.Client.Filter.ContentFilter.FilterStatus;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Fcp;

/**
 * Message for testing the content filter on a file.  Server will respond with a FilterResultMessage.
 *
 * Filter
 * Identifier=filter1 // identifier
 * Operation=BOTH // READ/WRITE/BOTH (ignored for now)
 * MimeType=text/html // required if DataSource=DIRECT
 *
 * DataSource=DISK // read a file from disk
 * Filename=/home/bob/file.html // path to the file
 * End
 * or
 * DataSource=DIRECT // the data is in the message
 * DataLength=1000 // 1000 bytes
 * Data
 */
public partial class FilterMessage : DataCarryingMessage {
	public const string NAME = "Filter";

	private readonly string identifier;
	private readonly FilterOperation operation;
	private readonly DataSource dataSource;
	private readonly string mimeType;
	private readonly long dataLength;
	private readonly string filename;

	private readonly IBucketFactory bf;

	public FilterMessage(SimpleFieldSet fs, IBucketFactory bf) {
		try {
			identifier = fs.GetString(IDENTIFIER);
		} catch (FSParseException e) {
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "Must contain an " + IDENTIFIER + " field", null, false);
		}
		string op;
		try {
			op = fs.GetString("Operation");
		} catch (FSParseException e) {
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "Must contain an Operation field", identifier, false);
		}
		try {
			operation = Enum.Parse<FilterOperation>(op);
		} catch (ArgumentException e) {
			throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Illegal Operation value", identifier, false);
		}
		string ds;
		try {
			ds = fs.GetString("DataSource");
		} catch (FSParseException e) {
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "Must contain a DataSource field", identifier, false);
		}
		try {
			dataSource = DataSource.ValueOf(ds);
		} catch (ArgumentException e) {
			throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Illegal DataSource value", identifier, false);
		}
		string inputMimeType = fs.JGet("MimeType");
		filename = fs.JGet("Filename");
		if (dataSource == DataSource.DIRECT) {
			mimeType = inputMimeType;
			if (mimeType == null) {
				throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "Must contain a MimeType field", identifier, false);
			}
			string dl = fs.JGet("DataLength");
			if (dl == null) {
				throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "Must contain a DataLength field", identifier, false);
			}
			try {
				dataLength = fs.GetLong("DataLength");
			} catch (FSParseException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.ERROR_PARSING_NUMBER, "DataLength field must be a long", identifier, false);
			}
		} else if (dataSource == DataSource.DISK) {
			if (filename == null) {
				throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "Must contain a Filename field", identifier, false);
			}
			FileInfo file = new FileInfo(filename);
			if (!file.JExists()) {
				throw new MessageInvalidException(ProtocolErrorMessage.FILE_NOT_FOUND, null, identifier, false);
			}
			if (!file.IsFile()) {
				throw new MessageInvalidException(ProtocolErrorMessage.NOT_A_FILE_ERROR, null, identifier, false);
			}
			if (!file.CanRead()) {
				throw new MessageInvalidException(ProtocolErrorMessage.COULD_NOT_READ_FILE, null, identifier, false);
			}
			if (inputMimeType != null) {
				mimeType = inputMimeType;
			} else {
				mimeType = BestGuessMimeType(filename);
				if (mimeType == null) {
					throw new MessageInvalidException(ProtocolErrorMessage.BAD_MIME_TYPE, "Could not determine MIME type from filename", identifier, false);
				}
			}
			dataLength = -1;
			this.bucket = new FileBucket(file, true, false, false, false);
		} else {
			throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Illegal DataSource value", identifier, false);
		}
		this.bf = bf;
	}

	internal override string GetIdentifier() {
		return identifier;
	}

	internal override bool IsGlobal() {
		return false;
	}

	internal override long DataLength() {
		return dataLength;
	}

	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet fs = new SimpleFieldSet(true);
		fs.PutSingle(IDENTIFIER, identifier);
		fs.PutOverwrite("Operation", operation.Name());
		fs.PutOverwrite("DataSource", dataSource.Name());
		fs.PutOverwrite("MimeType", mimeType);
		fs.PutOverwrite("Filename", filename);
		fs.JPut("DataLength", dataLength);
		return fs;
	}

	public override string GetName() {
		return NAME;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
		if (bucket == null) {
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "Must contain data", identifier, false);
		}
		IBucket resultBucket;
		try {
			resultBucket = bf.MakeBucket(-1);
		} catch (IOException e) {
			Logger.Error(this, "Failed to create temporary bucket", e);
			throw new MessageInvalidException(ProtocolErrorMessage.INTERNAL_ERROR, e.ToString(), identifier, false);
		}
		string resultCharset = null;
		string resultMimeType = null;
		bool @unsafe = false;
		Stream input = null;
		Stream output = null;
		try {
			input = bucket.GetInputStream();
			output = resultBucket.GetOutputStream();
			FilterStatus status = ApplyFilter(input, output, handler.GetServer().GetCore().GetClientContext());
			resultCharset = status.charset;
			resultMimeType = status.mimeType;
		} catch (UnsafeContentTypeException e) {
			@unsafe = true;
		} catch (IOException e) {
			Logger.Error(this, "IO error running content filter", e);
			throw new MessageInvalidException(ProtocolErrorMessage.INTERNAL_ERROR, e.ToString(), identifier, false);
		} finally {
			Closer.Close(input);
			Closer.Close(output);
		}
		FilterResultMessage response = new FilterResultMessage(identifier, resultCharset, resultMimeType, @unsafe, resultBucket);
		handler.Send(response);
	}

	private FilterStatus ApplyFilter(Stream input, Stream output, ClientContext clientContext) {
		JavaURI fakeUri;
		try {
			fakeUri = new JavaURI("http://127.0.0.1:8888/");
		} catch (URISyntaxException e) {
			Logger.Error(this, "Inexplicable URI error", e);
			throw new MessageInvalidException(ProtocolErrorMessage.INTERNAL_ERROR, e.ToString(), identifier, false);
		}
		//TODO: check operation, once ContentFilter supports write filtering
		return ContentFilter.Filter(input, output, mimeType, fakeUri, null, null, null, null, clientContext.linkFilterExceptionProvider);
	}

	private string BestGuessMimeType(string filename)
	{
		string guessedMimeType = null;
		if (filename != null) {
			guessedMimeType = DefaultMIMETypes.GuessMIMEType(filename, true);
		}
		return guessedMimeType;
	}

}
