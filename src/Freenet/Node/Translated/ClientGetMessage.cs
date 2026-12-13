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
using ReturnType = Freenet.Clients.Fcp.ClientGet.ReturnType;
using Persistence = Freenet.Clients.Fcp.ClientRequest.Persistence;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Fcp;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * ClientGet message.
 * 
 * Example:
 * 
 * ClientGet
 * IgnoreDS=false // true = ignore the datastore
 * DSOnly=false // true = only check the datastore, don't route (~= htl 0)
 * URI=KSK@sample.txt
 * Identifier=Request Number One
 * Verbosity=0 // no status, just tell us when it's done
 * ReturnType=direct // return all at once over the FCP connection
 * MaxSize=100 // maximum size of returned data 
 * MaxTempSize=1000 // maximum size of intermediary data
 * MaxRetries=100 // automatic retry supported as an option
 * PriorityClass=1 // priority class 1 = interactive
 * Persistence=reboot // continue until node is restarted; report progress while client is
 *    connected, including if it reconnects after losing connection
 * ClientToken=hello // returned in PersistentGet, a hint to the client, so the client 
 *    doesn't need to maintain its own state
 * IgnoreUSKDatehints=false // true = don't use USK datehints
 * EndMessage
 */
public partial class ClientGetMessage : BaseDataCarryingMessage {

	public const string NAME = "ClientGet";
	internal bool ignoreDS;
	internal bool dsOnly;
	internal FreenetURI uri;
	internal string identifier;
	internal int verbosity;
	internal ReturnType returnType;
	internal Persistence persistence;
	internal long maxSize;
	internal long maxTempSize;
	internal int maxRetries;
	internal short priorityClass;
	internal FileInfo diskFile;
	internal string clientToken;
	internal bool global;
	internal bool binaryBlob;
	internal string[] allowedMIMETypes;
	public bool writeToClientCache;
	internal string charset;
	internal bool filterData;
	internal bool realTimeFlag;
	internal bool ignoreUSKDatehints;
	private IBucket initialMetadata;
	private readonly long initialMetadataLength;
	
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(ClientGetMessage));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}
	
	public ClientGetMessage(SimpleFieldSet fs) {
		short defaultPriority;
		clientToken = fs.JGet("ClientToken");
		global = fs.GetBoolean("Global", false);
		ignoreDS = fs.GetBoolean("IgnoreDS", false);
		dsOnly = fs.GetBoolean("DSOnly", false);
		identifier = fs.JGet("Identifier");
		allowedMIMETypes = fs.GetAll("AllowedMIMETypes");
		filterData = fs.GetBoolean("FilterData", false);
		charset = fs.JGet("Charset");
		if(identifier == null)
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "No Identifier", null, global);
		try {
			uri = new FreenetURI(fs.JGet("URI"));
		} catch (MalformedURLException e) {
			throw new MessageInvalidException(ProtocolErrorMessage.FREENET_URI_PARSE_ERROR, e.Message, identifier, global);
		}
		string verbosityString = fs.JGet("Verbosity");
		if(verbosityString == null)
			verbosity = 0;
		else {
			try {
				verbosity = JavaNum.ParseInt(verbosityString, 10);
			} catch (FormatException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.ERROR_PARSING_NUMBER, "Error parsing Verbosity field: "+e.Message, identifier, global);
			}
		}
		string returnTypeString = fs.JGet("ReturnType");
		returnType = ParseReturnTypeFCP(returnTypeString);
		if(returnType == ReturnType.DIRECT) {
			diskFile = null;
			// default just below FProxy
			defaultPriority = RequestStarter.IMMEDIATE_SPLITFILE_PRIORITY_CLASS;
		} else if(returnType == ReturnType.NONE) {
			diskFile = null;
			defaultPriority = RequestStarter.PREFETCH_PRIORITY_CLASS;
		} else if(returnType == ReturnType.DISK) {
			defaultPriority = RequestStarter.BULK_SPLITFILE_PRIORITY_CLASS;
			string filename = fs.JGet("Filename");
			if(filename == null)
				throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "Missing Filename", identifier, global);
			diskFile = new FileInfo(filename);
			if(diskFile.JExists())
				throw new MessageInvalidException(ProtocolErrorMessage.DISK_TARGET_EXISTS, null, identifier, global);
			try {
				// Check whether we can create a temp file in the target directory.
			    FileInfo temp = FileUtil.CreateTempFile(diskFile.GetName(), ".freenet-tmp", diskFile.GetParentFile());
			    temp.JDelete();
			} catch (IOException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.COULD_NOT_CREATE_FILE, e.Message, identifier, global);
			}
		} else
			throw new MessageInvalidException(ProtocolErrorMessage.MESSAGE_PARSE_ERROR, "Unknown return-type", identifier, global);
		string maxSizeString = fs.JGet("MaxSize");
		if(maxSizeString == null)
			// default to unlimited
			maxSize = long.MaxValue;
		else {
			try {
				maxSize = JavaNum.ParseLong(maxSizeString, 10);
				if(maxSize < 0)
				    throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Maximum size must be positive", identifier, global);
			} catch (FormatException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.ERROR_PARSING_NUMBER, "Error parsing MaxSize field: "+e.Message, identifier, global);
			}
		}
		string maxTempSizeString = fs.JGet("MaxTempSize");
		if(maxTempSizeString == null)
			// default to unlimited
			maxTempSize = long.MaxValue;
		else {
			try {
				maxTempSize = JavaNum.ParseLong(maxTempSizeString, 10);
                if(maxTempSize < 0)
                    throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Maximum temp size must be positive", identifier, global);
			} catch (FormatException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.ERROR_PARSING_NUMBER, "Error parsing MaxSize field: "+e.Message, identifier, global);
			}
		}
		string maxRetriesString = fs.JGet("MaxRetries");
		if(maxRetriesString == null)
			// default to 0
			maxRetries = 0;
		else {
			try {
				maxRetries = JavaNum.ParseInt(maxRetriesString, 10);
				if(maxRetries < -1) throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Max retries must be -1 or larger", identifier, global);
			} catch (FormatException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.ERROR_PARSING_NUMBER, "Error parsing MaxSize field: "+e.Message, identifier, global);
			}
		}
		if(logMINOR)
			Logger.Minor(this, "max retries="+maxRetries);
		string priorityString = fs.JGet("PriorityClass");
		if(priorityString == null) {
			// defaults to the one just below FProxy
			priorityClass = defaultPriority;
		} else {
			try {
				priorityClass = Java.ParseShort(priorityString);
				if(!RequestStarter.IsValidPriorityClass(priorityClass))
					throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Invalid priority class "+priorityClass+" - range is "+RequestStarter.PAUSED_PRIORITY_CLASS+" to "+RequestStarter.MAXIMUM_PRIORITY_CLASS, identifier, global);
			} catch (FormatException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.ERROR_PARSING_NUMBER, "Error parsing PriorityClass field: "+e.Message, identifier, global);
			}
		}
		string persistenceString = fs.JGet("Persistence");
		persistence = Persistence.ParseOrThrow(persistenceString, identifier, global);
		if(global && (persistence == Persistence.CONNECTION)) {
			throw new MessageInvalidException(ProtocolErrorMessage.NOT_SUPPORTED, "Global requests must be persistent", identifier, global);
		}
		writeToClientCache = fs.GetBoolean("WriteToClientCache", persistence == Persistence.CONNECTION);
		binaryBlob = fs.GetBoolean("BinaryBlob", false);
		realTimeFlag = fs.GetBoolean("RealTimeFlag", false);
		initialMetadataLength = fs.GetLong("InitialMetadata.DataLength", 0);
		if(initialMetadataLength < 0)
		    throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Invalid data length for initial metadata", identifier, global);
		ignoreUSKDatehints = fs.GetBoolean("IgnoreUSKDatehints", false);
	}

	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet fs = new SimpleFieldSet(true);
		fs.JPut("IgnoreDS", ignoreDS);
		fs.PutSingle("URI", uri.ToString(false, false));
		fs.JPut("FilterData", filterData);
		fs.PutSingle("Charset", charset);
		fs.PutSingle("Identifier", identifier);
		fs.JPut("Verbosity", verbosity);
		fs.PutSingle("ReturnType", GetReturnTypeString());
		fs.JPut("MaxSize", maxSize);
		fs.JPut("MaxTempSize", maxTempSize);
		fs.JPut("MaxRetries", maxRetries);
		fs.JPut("BinaryBlob", binaryBlob);
		return fs;
	}

	private string GetReturnTypeString() {
		return returnType.ToString();
	}

	public override string GetName() {
		return NAME;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
		handler.StartClientGet(this);
	}

	internal virtual ReturnType ParseReturnTypeFCP(string @string) {
		try {
		    if(@string == null) return ReturnType.DIRECT;
		    return ReturnType.ValueOf(@string.JToUpperCase());
		} catch (ArgumentException e) {
			throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Unable to parse ReturnType "+@string+" : "+e, identifier, global);
		}
	}
	
	internal override long DataLength() {
		return initialMetadataLength;
	}

	public override void ReadFrom(Stream @is, IBucketFactory bf, FCPServer server)
			{
		if(initialMetadataLength == 0) return;
		IBucket data;
		data = bf.MakeBucket(initialMetadataLength);
		BucketTools.CopyFrom(data, @is, initialMetadataLength);
		// No need for synchronization here.
		initialMetadata = data;
	}

	protected internal override void WriteData(Stream os) {
		throw new NotSupportedException();
	}

	public virtual IBucket GetInitialMetadata() {
		return initialMetadata;
	}


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
