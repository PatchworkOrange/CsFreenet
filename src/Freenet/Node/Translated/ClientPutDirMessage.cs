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
 * Put a directory, rather than a file.
 * Base class.
 * 
 * Two forms: ClientPutDiskDir and ClientPutComplexDir
 *
 * Both share:
 * Identifier=<identifier>
 * Verbosity=<verbosity as ClientPut>
 * MaxRetries=<max retries as ClientPut>
 * PriorityClass=<priority class>
 * URI=<target URI>
 * GetCHKOnly=<GetCHKOnly as ClientPut>
 * DontCompress=<DontCompress as ClientPut>
 * ClientToken=<ClientToken as ClientPut>
 * Persistence=<Persistence as ClientPut>
 * Global=<Global as ClientPut>
 */
public abstract partial class ClientPutDirMessage : BaseDataCarryingMessage {
	// Some subtypes of this (ClientPutComplexDirMessage) may carry a payload.

	internal string identifier;
	internal FreenetURI uri;
	internal int verbosity;
	internal int maxRetries;
	internal bool getCHKOnly;
	internal short priorityClass;
	internal Persistence persistence;
	internal bool dontCompress;
	internal string clientToken;
	internal bool global;
	internal string defaultName;
	internal bool earlyEncode;
	internal bool canWriteClientCache;
	internal string compressorDescriptor;
	public bool forkOnCacheable;
	internal int extraInsertsSingleBlock;
	internal int extraInsertsSplitfileHeaderBlock;
	internal InsertContext.CompatibilityMode compatibilityMode;
	internal byte[] overrideSplitfileCryptoKey;
	internal bool localRequestOnly;
	internal bool realTimeFlag;
	internal string targetFilename;
	internal bool ignoreUSKDatehints;
	
	public ClientPutDirMessage(SimpleFieldSet fs) {
		identifier = fs.JGet("Identifier");
		global = fs.GetBoolean("Global", false);
		defaultName = fs.JGet("DefaultName");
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
		localRequestOnly = fs.GetBoolean("LocalRequestOnly", false);
		if(identifier == null)
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "No Identifier", null, global);
		try {
			string u = fs.JGet("URI");
			if(u == null)
				throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "No URI", identifier, global);
			FreenetURI uu = new FreenetURI(u);
			// Client is allowed to put a slash at the end if it wants to, but this is discouraged.
			string[] meta = uu.GetAllMetaStrings();
			if(meta != null && meta.Length == 1 && meta[0].JIsEmpty())
				uu = uu.SetMetaString(null);
			uri = uu;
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
		dontCompress = fs.GetBoolean("DontCompress", false);
		string persistenceString = fs.JGet("Persistence");
		persistence = Persistence.ParseOrThrow(persistenceString, identifier, global);
		canWriteClientCache = fs.GetBoolean("WriteToClientCache", false);
		clientToken = fs.JGet("ClientToken");
		targetFilename = fs.JGet("TargetFilename");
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
		ignoreUSKDatehints = fs.GetBoolean("IgnoreUSKDatehints", false);
	}

	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet sfs = new SimpleFieldSet(true);
		sfs.PutSingle("URI", uri.ToString());
		sfs.PutSingle("Identifier", identifier);
		sfs.JPut("Verbosity", verbosity);
		sfs.JPut("MaxRetries", maxRetries);
		sfs.PutSingle("ClientToken", clientToken);
		sfs.JPut("GetCHKOnly", getCHKOnly);
		sfs.JPut("PriorityClass", priorityClass);
		sfs.PutSingle("Persistence", persistence.ToString().JToLowerCase());
		sfs.JPut("DontCompress", dontCompress);
		if (compressorDescriptor != null)
			sfs.PutSingle("Codecs", compressorDescriptor);
		sfs.JPut("Global", global);
		sfs.PutSingle("DefaultName", defaultName);
		return sfs;
	}

}
