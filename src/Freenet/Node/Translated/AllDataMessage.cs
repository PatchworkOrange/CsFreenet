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

namespace Freenet.Clients.Fcp;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * All the data, all in one big chunk. Obviously we must already have
 * all the data to send it. We do not want to have to block on a request,
 * especially as there may be errors.
 */
public partial class AllDataMessage : DataCarryingMessage {
    internal long dataLength;
	internal bool global;
	internal string identifier;
	internal long startupTime, completionTime;
	internal string mimeType;
	
	public AllDataMessage(IBucket bucket, string identifier, bool global, long startupTime, long completionTime, string mimeType) {
		this.bucket = bucket;
		this.dataLength = bucket.Size();
		this.identifier = identifier;
		this.global = global;
		this.startupTime = startupTime;
		this.completionTime = completionTime;
		this.mimeType = mimeType;
	}
	
	protected internal AllDataMessage() {
	    // For serialization.
	    dataLength = 0;
	    global = false;
	    identifier = null;
	    startupTime = 0;
	    completionTime = 0;
	    mimeType = null;
	}

	internal override long DataLength() {
		return dataLength;
	}

	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet fs = new SimpleFieldSet(true);
		fs.JPut("DataLength", dataLength);
		fs.PutSingle("Identifier", identifier);
		fs.JPut("Global", global);
		fs.JPut("StartupTime", startupTime);
		fs.JPut("CompletionTime", completionTime);
		if(mimeType!=null) fs.PutSingle("Metadata.ContentType", mimeType);
		return fs;
	}

	public override string GetName() {
		return "AllData";
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
		throw new MessageInvalidException(ProtocolErrorMessage.INVALID_MESSAGE, "AllData goes from server to client not the other way around", identifier, global);
	}

	internal override string GetIdentifier() {
		return identifier;
	}

	internal override bool IsGlobal() {
		return global;
	}

}
