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

public partial class ExpectedHashes : FCPMessage {
    internal HashResult[] hashes;
	internal string identifier;
	internal bool global;
	
	public ExpectedHashes(ExpectedHashesEvent @event, string identifier, bool global) {
		this.identifier = identifier;
		this.global = global;
		this.hashes = @event.hashes;
	}
	
    internal ExpectedHashes(HashResult[] hashes, string identifier, bool global) {
        this.identifier = identifier;
        this.global = global;
        this.hashes = hashes;
    }
    
	protected internal ExpectedHashes() {
	    // For serialization.
	    hashes = null;
	    identifier = null;
	    global = false;
	}

	public override SimpleFieldSet GetFieldSet() {
		if(hashes == null) {
			Logger.Error(this, "Hashes == null, possibly persistence issue caused prior to build 1411 on "+this);
			return null;
		}
		SimpleFieldSet fs = new SimpleFieldSet(false);
		SimpleFieldSet values = new SimpleFieldSet(false);
		foreach (HashResult hash in hashes) {
			if(hash == null) {
				Logger.Error(this, "Hash == null, possibly persistence issue caused prior to build 1411 on "+this);
				return null;
			}
			values.PutOverwrite(hash.type.Name(), hash.HashAsHex());
		}
		fs.JPut("Hashes", values);
		fs.PutOverwrite("Identifier", identifier);
		fs.JPut("Global", global);
		return fs;
	}

	public override string GetName() {
		return "ExpectedHashes";
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node)
			{
		throw new NotSupportedException();
	}

}
