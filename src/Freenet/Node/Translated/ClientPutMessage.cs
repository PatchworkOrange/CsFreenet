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
using UploadFrom = Freenet.Clients.Fcp.ClientPutBase.UploadFrom;
using Persistence = Freenet.Clients.Fcp.ClientRequest.Persistence;
using COMPRESSOR_TYPE = Freenet.Support.Compress.ICompressor.COMPRESSOR_TYPE;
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
 * 
 * ClientPut
 * URI=CHK@ // could as easily be an insertable SSK URI
 * Metadata.ContentType=text/html
 * Identifier=Insert-1 // identifier, as always
 * Verbosity=0 // just report when complete
 * MaxRetries=999999 // lots of retries
 * PriorityClass=1 // FProxy priority level
 * 
 * UploadFrom=direct // attached directly to this message
 * DataLength=100 // 100kB
 * or
 * UploadFrom=disk // upload a file from disk
 * Filename=/home/toad/something.html
 * FileHash=021349568329403123
 * Data
 * 
 * Neither IgnoreDS nor DSOnly make sense for inserts.
 */
public partial class ClientPutMessage : DataCarryingMessage {

	public const string NAME = "ClientPut";
	
	internal FreenetURI uri;
	internal string contentType;
	internal long dataLength;
	internal string identifier;
	internal int verbosity;
	internal int maxRetries;
	internal bool getCHKOnly;
	internal short priorityClass;
	internal Persistence persistence;
	internal UploadFrom uploadFromType;
	/** The hash of the file you want the node to deal with.
	 *  it is MANDATORY to do DDA operations and should be computed like that:
	 *  
	 *  Base64Encode(SHA256( Handler.connectionIdentifer + ClientPutMessage.identifier + content)) 
	 */
	internal string fileHash;
	internal bool dontCompress;
	internal string clientToken;
	internal FileInfo origFilename;
	internal bool global;
	internal FreenetURI redirectTarget;
	/** Filename (hint for the final filename) */
	internal string targetFilename;
	internal bool earlyEncode;
	internal bool binaryBlob;
	internal bool canWriteClientCache;
	internal string compressorDescriptor;
	internal bool forkOnCacheable;
	internal int extraInsertsSingleBlock;
	internal int extraInsertsSplitfileHeaderBlock;
	internal InsertContext.CompatibilityMode compatibilityMode;
	internal byte[] overrideSplitfileCryptoKey;
	internal bool localRequestOnly;
	internal bool realTimeFlag;
	internal long metadataThreshold;
	internal bool ignoreUSKDatehints;
	
	public ClientPutMessage(SimpleFieldSet fs) {
		string fnam = null;
		identifier = fs.JGet("Identifier");
		binaryBlob = fs.GetBoolean("BinaryBlob", false);
		global = fs.GetBoolean("Global", false);
		localRequestOnly = fs.GetBoolean("LocalRequestOnly", false);
		string s = fs.JGet("CompatibilityMode");
		InsertContext.CompatibilityMode cmode = null;
		if(s == null)
			cmode = InsertContext.CompatibilityMode.COMPAT_DEFAULT;
		else {
			try {
				cmode = InsertContext.CompatibilityMode.ValueOf(s);
			} catch (ArgumentException e) {
				try {
					cmode = InsertContext.CompatibilityMode.Values()[JavaNum.ParseInt(s)];
				} catch (FormatException e1) {
					throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Invalid CompatibilityMode (not a name and not a number)", identifier, global);
				} catch (IndexOutOfRangeException e1) {
					throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Invalid CompatibilityMode (not a valid number)", identifier, global);
				}
			}
		}
		compatibilityMode = cmode.Intern();
		s = fs.JGet("OverrideSplitfileCryptoKey");
		if(s == null)
			overrideSplitfileCryptoKey = null;
		else
			try {
				overrideSplitfileCryptoKey = HexUtil.HexToBytes(s);
			} catch (FormatException e1) {
				throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Invalid splitfile crypto key (not hex)", identifier, global);
			} catch (ArgumentOutOfRangeException e1) {
				throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Invalid splitfile crypto key (too short)", identifier, global);
			}
		if(identifier == null)
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "No Identifier", null, global);
		try {
			if(binaryBlob)
				uri = new FreenetURI("CHK@");
			else {
				string u = fs.JGet("URI");
				if(u == null)
					throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "No URI", identifier, global);
				FreenetURI uu = new FreenetURI(u);
				string[] metas = uu.GetAllMetaStrings();
				if(metas != null && metas.Length == 1) {
					fnam = metas[0];
					uu = uu.SetMetaString(null);
				} // if >1, will fail later
				uri = uu;
			}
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
		contentType = fs.JGet("Metadata.ContentType");
		string maxRetriesString = fs.JGet("MaxRetries");
		if(maxRetriesString == null)
			// default to 0
			maxRetries = 0;
		else {
			try {
				maxRetries = JavaNum.ParseInt(maxRetriesString, 10);
			} catch (FormatException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.ERROR_PARSING_NUMBER, "Error parsing MaxSize field: "+e.Message, identifier, global);
			}
		}
		getCHKOnly = fs.GetBoolean("GetCHKOnly", false);
		string priorityString = fs.JGet("PriorityClass");
		if(priorityString == null) {
			// defaults to the one just below FProxy
			priorityClass = RequestStarter.IMMEDIATE_SPLITFILE_PRIORITY_CLASS;
		} else {
			try {
				priorityClass = Java.ParseShort(priorityString);
				if(!RequestStarter.IsValidPriorityClass(priorityClass))
					throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Invalid priority class "+priorityClass+" - range is "+RequestStarter.PAUSED_PRIORITY_CLASS+" to "+RequestStarter.MAXIMUM_PRIORITY_CLASS, identifier, global);
			} catch (FormatException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.ERROR_PARSING_NUMBER, "Error parsing PriorityClass field: "+e.Message, identifier, global);
			}
		}
		// We do *NOT* check that FileHash is valid here for backward compatibility... and to make the override work
		this.fileHash = fs.JGet(ClientPutBase.FILE_HASH);
		string uploadFrom = fs.JGet("UploadFrom");
		if((uploadFrom == null) || uploadFrom.JEqualsIgnoreCase("direct")) {
			uploadFromType = UploadFrom.DIRECT;
			string dataLengthString = fs.JGet("DataLength");
			if(dataLengthString == null)
				throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "Need DataLength on a ClientPut", identifier, global);
			try {
				dataLength = JavaNum.ParseLong(dataLengthString, 10);
			} catch (FormatException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.ERROR_PARSING_NUMBER, "Error parsing DataLength field: "+e.Message, identifier, global);
			}
			this.origFilename = null;
			redirectTarget = null;
		} else if(uploadFrom.JEqualsIgnoreCase("disk")) {
			uploadFromType = UploadFrom.DISK;
			string filename = fs.JGet("Filename");
			if(filename == null)
				throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "Missing field Filename", identifier, global);
			FileInfo f = new FileInfo(filename);
			if(!(f.JExists() && f.IsFile() && f.CanRead()))
				throw new MessageInvalidException(ProtocolErrorMessage.FILE_NOT_FOUND, null, identifier, global);
			dataLength = f.Length;
			FileBucket fileBucket = new FileBucket(f, true, false, false, false);
			this.bucket = fileBucket;
			this.origFilename = f;
			redirectTarget = null;
			if(fnam == null)
				fnam = origFilename.GetName();
		} else if(uploadFrom.JEqualsIgnoreCase("redirect")) {
			uploadFromType = UploadFrom.REDIRECT;
			string target = fs.JGet("TargetURI");
			if(target == null)
				throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "TargetURI missing but UploadFrom=redirect", identifier, global);
			try {
				redirectTarget = new FreenetURI(target);
			} catch (MalformedURLException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Invalid TargetURI: "+e, identifier, global);
			}
			dataLength = 0;
			origFilename = null;
			bucket = null;
		} else
			throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "UploadFrom invalid or unrecognized: "+uploadFrom, identifier, global);
		dontCompress = fs.GetBoolean("DontCompress", false);
		string persistenceString = fs.JGet("Persistence");
		persistence = Persistence.ParseOrThrow(persistenceString, identifier, global);
		canWriteClientCache = fs.GetBoolean("WriteToClientCache", false);
		clientToken = fs.JGet("ClientToken");
		string f_1 = fs.JGet("TargetFilename");
		if(f_1 != null)
			fnam = f_1;
		if(fnam != null && fnam.JIndexOf('/') > -1) {
			throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "TargetFilename must not contain slashes", identifier, global);
		}
		if(fnam != null && fnam.JIsEmpty()) {
			fnam = null; // Deliberate override to tell us not to create one.
		}
		if(uri.GetRoutingKey() == null && !uri.IsKSK())
			targetFilename = fnam;
		else
			targetFilename = null;
		earlyEncode = fs.GetBoolean("EarlyEncode", false);
		string codecs = fs.JGet("Codecs");
		if (codecs != null) {
			COMPRESSOR_TYPE[] ca;
			try {
				ca = COMPRESSOR_TYPE.GetCompressorsArrayNoDefault(codecs);
			} catch (InvalidCompressionCodecException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, e.Message, identifier, global);
			}
			if (ca == null) 
				codecs = null;
		}
		compressorDescriptor = codecs;
		if(fs.JGet("ForkOnCacheable") != null)
			forkOnCacheable = fs.GetBoolean("ForkOnCacheable", false);
		else
			forkOnCacheable = Freenet.Node.Node.FORK_ON_CACHEABLE_DEFAULT;
		extraInsertsSingleBlock = fs.GetInt("ExtraInsertsSingleBlock", HighLevelSimpleClientImpl.EXTRA_INSERTS_SINGLE_BLOCK);
		extraInsertsSplitfileHeaderBlock = fs.GetInt("ExtraInsertsSplitfileHeaderBlock", HighLevelSimpleClientImpl.EXTRA_INSERTS_SPLITFILE_HEADER);
		realTimeFlag = fs.GetBoolean("RealTimeFlag", false);
		metadataThreshold = fs.GetLong("MetadataThreshold", -1);
		ignoreUSKDatehints = fs.GetBoolean("IgnoreUSKDatehints", false);
	}

	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet sfs = new SimpleFieldSet(true);
		sfs.PutSingle("URI", uri.ToString());
		sfs.PutSingle("Identifier", identifier);
		sfs.JPut("Verbosity", verbosity);
		sfs.JPut("MaxRetries", maxRetries);
		sfs.PutSingle("Metadata.ContentType", contentType);
		sfs.PutSingle("ClientToken", clientToken);
		switch(uploadFromType) {
		case var _ when uploadFromType == Freenet.Clients.Fcp.ClientPutBase.UploadFrom.DIRECT:
            sfs.PutSingle("UploadFrom", "direct");
            sfs.JPut("DataLength", dataLength);
		    break;
		case var _ when uploadFromType == Freenet.Clients.Fcp.ClientPutBase.UploadFrom.DISK:
            sfs.PutSingle("UploadFrom", "disk");
            sfs.PutSingle("Filename", origFilename.GetAbsolutePath());
            sfs.JPut("DataLength", dataLength);
            break;
		case var _ when uploadFromType == Freenet.Clients.Fcp.ClientPutBase.UploadFrom.REDIRECT:
            sfs.PutSingle("UploadFrom", "redirect");
            sfs.PutSingle("TargetURI", redirectTarget.ToString());
            break;
		}
		sfs.JPut("GetCHKOnly", getCHKOnly);
		sfs.JPut("PriorityClass", priorityClass);
		sfs.PutSingle("Persistence", persistence.ToString().JToLowerCase());
		sfs.JPut("DontCompress", dontCompress);
		if (compressorDescriptor != null)
			sfs.PutSingle("Codecs", compressorDescriptor);
		sfs.JPut("Global", global);
		sfs.JPut("BinaryBlob", binaryBlob);
		return sfs;
	}

	public override string GetName() {
		return NAME;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node)
			{
		handler.StartClientPut(this);
	}

	/**
	 * Get the length of the trailing field.
	 */
	internal override long DataLength() {
		if(uploadFromType == UploadFrom.DIRECT)
			return dataLength;
		else return -1;
	}

	internal override string GetIdentifier() {
		return identifier;
	}

	internal override IRandomAccessBucket CreateBucket(IBucketFactory bf, long length, FCPServer server) {
		if(persistence == Persistence.FOREVER) {
		    if(server.GetCore().KilledDatabase()) throw new PersistenceDisabledException();
			return server.GetCore().GetPersistentTempBucketFactory().MakeBucket(length);
		} else {
			return base.CreateBucket(bf, length, server);
		}
	}

	internal override bool IsGlobal() {
		return global;
	}

	public virtual void FreeData() {
		if(bucket == null) {
			if(DataLength() <= 0)
				return; // Okay.
			Logger.Error(this, "bucket is null on "+this+" - freed twice?", new Exception("error"));
			return;
		}
		bucket.Free();
	}

}
