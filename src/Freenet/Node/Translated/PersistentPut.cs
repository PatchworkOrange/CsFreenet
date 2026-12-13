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
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Fcp;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class PersistentPut : FCPMessage {

	internal const string name = "PersistentPut";
	
	internal string identifier;
	internal FreenetURI uri;
	internal FreenetURI privateURI;
	internal int verbosity; 
	internal short priorityClass;
	internal UploadFrom uploadFrom;
	internal Persistence persistence; 
	internal FileInfo origFilename;
	internal string mimeType;
	internal bool global;
	internal FreenetURI targetURI;
	internal long size;
	internal string token;
	internal bool started;
	internal int maxRetries;
	internal string targetFilename;
	internal bool binaryBlob;
	internal InsertContext.CompatibilityMode compatMode;
	internal bool dontCompress;
	internal bool realTime;
	internal byte[] splitfileCryptoKey;
	internal string compressorDescriptor;
	
	public PersistentPut(string identifier, FreenetURI publicURI, FreenetURI privateURI, int verbosity, 
			short priorityClass, UploadFrom uploadFrom, FreenetURI targetURI, 
			Persistence persistence, FileInfo origFilename, string mimeType, 
			bool global, long size, string clientToken, bool started, 
			int maxRetries, string targetFilename, bool binaryBlob, InsertContext.CompatibilityMode compatMode, bool dontCompress, string compressorDescriptor, bool realTime, byte[] splitfileCryptoKey) {
		this.identifier = identifier;
		this.uri = publicURI;
		this.privateURI = privateURI;
		this.verbosity = verbosity;
		this.priorityClass = priorityClass;
		this.uploadFrom = uploadFrom;
		this.targetURI = targetURI;
		this.persistence = persistence;
		this.origFilename = origFilename;
		this.mimeType = mimeType;
		this.global = global;
		this.size = size;
		this.token = clientToken;
		this.started = started;
		this.maxRetries = maxRetries;
		this.targetFilename = targetFilename;
		this.binaryBlob = binaryBlob;
		this.compatMode = compatMode;
		this.dontCompress = dontCompress;
		this.compressorDescriptor = compressorDescriptor;
		this.realTime = realTime;
		this.splitfileCryptoKey = splitfileCryptoKey;
	}

	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet fs = new SimpleFieldSet(true);
		fs.PutSingle("Identifier", identifier);
		fs.PutSingle("URI", uri.ToString(false, false));
		if(privateURI != null)
			fs.PutSingle("PrivateURI", privateURI.ToString(false, false));
		fs.JPut("Verbosity", verbosity);
		fs.JPut("PriorityClass", priorityClass);
		fs.PutSingle("UploadFrom", uploadFrom.ToString().JToLowerCase());
		fs.PutSingle("Persistence", persistence.ToString().JToLowerCase());
		if(origFilename != null)
			fs.PutSingle("Filename", origFilename.GetAbsolutePath());
		if(targetURI != null)
			fs.PutSingle("TargetURI", targetURI.ToString());
		if(mimeType != null)
			fs.PutSingle("Metadata.ContentType", mimeType);
		fs.JPut("Global", global);
		if(size != -1)
			fs.JPut("DataLength", size);
		if(token != null)
			fs.PutSingle("ClientToken", token);
		fs.JPut("Started", started);
		fs.JPut("MaxRetries", maxRetries);
		if(targetFilename != null)
			fs.PutSingle("TargetFilename", targetFilename);
		if(binaryBlob)
			fs.JPut("BinaryBlob", binaryBlob);
		fs.PutOverwrite("CompatibilityMode", compatMode.Name());
		fs.JPut("DontCompress", dontCompress);
		if(compressorDescriptor != null)
			fs.PutSingle("Codecs", compressorDescriptor);
		fs.JPut("RealTime", realTime);
		if(splitfileCryptoKey != null)
			fs.PutSingle("SplitfileCryptoKey", HexUtil.BytesToHex(splitfileCryptoKey));
		return fs;
	}

	public override string GetName() {
		return name;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node)
			{
		throw new MessageInvalidException(ProtocolErrorMessage.INVALID_MESSAGE, "PersistentPut goes from server to client not the other way around", identifier, global);
	}

}
