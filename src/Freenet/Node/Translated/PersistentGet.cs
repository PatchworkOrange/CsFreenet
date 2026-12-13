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
 * Sent by the node to a client when it asks for a list of current requests.
 * PersistentGet
 * End
 */
public partial class PersistentGet : FCPMessage {

	internal const string name = "PersistentGet";
	
	internal string identifier;
	internal FreenetURI uri;
	internal int verbosity;
	internal short priorityClass;
	internal ReturnType returnType;
	internal Persistence persistence;
	internal FileInfo targetFile;
	internal string clientToken;
	internal bool global;
	internal bool started;
	internal int maxRetries;
	internal bool binaryBlob;
	internal long maxSize;
	internal bool realTime;
	
	public PersistentGet(string identifier, FreenetURI uri, int verbosity, 
			short priorityClass, ReturnType returnType, Persistence persistence, 
			FileInfo targetFile, string clientToken, bool global, bool started, int maxRetries, bool binaryBlob, long maxSize, bool realTime) {
		this.identifier = identifier;
		this.uri = uri;
		// This has been seen in practice (bug #3606), lets try to get an earlier stack trace...
		if(uri == null) throw new NullReferenceException();
		this.verbosity = verbosity;
		this.priorityClass = priorityClass;
		this.returnType = returnType;
		this.persistence = persistence;
		this.targetFile = targetFile;
		this.clientToken = clientToken;
		this.global = global;
		this.started = started;
		this.maxRetries = maxRetries;
		this.binaryBlob = binaryBlob;
		this.maxSize = maxSize;
		this.realTime = realTime;
	}

	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet fs = new SimpleFieldSet(true);
		fs.PutSingle("Identifier", identifier);
		fs.PutSingle("URI", uri.ToString(false, false));
		fs.JPut("Verbosity", verbosity);
		fs.PutSingle("ReturnType", returnType.ToString().JToLowerCase());
		fs.PutSingle("Persistence", persistence.ToString().JToLowerCase());
		if(returnType == ReturnType.DISK) {
			fs.PutSingle("Filename", targetFile.GetAbsolutePath());
		}
		fs.JPut("PriorityClass", priorityClass);
		if(clientToken != null)
			fs.PutSingle("ClientToken", clientToken);
		fs.JPut("Global", global);
		fs.JPut("Started", started);
		fs.JPut("MaxRetries", maxRetries);
		fs.JPut("BinaryBlob", binaryBlob);
		fs.JPut("MaxSize", maxSize);
		fs.JPut("RealTime", realTime);
		return fs;
	}

	public override string GetName() {
		return name;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node)
			{
		throw new MessageInvalidException(ProtocolErrorMessage.INVALID_MESSAGE, "PersistentGet goes from server to client not the other way around", identifier, global);
	}

}
