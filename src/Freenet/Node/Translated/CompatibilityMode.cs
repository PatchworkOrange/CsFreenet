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

public partial class CompatibilityMode : FCPMessage {
    
    public CompatibilityMode(string identifier, bool global, CompatibilityAnalyser compat) {
        this.identifier = identifier;
        this.global = global;
        this.compat = compat;
    }
    private readonly CompatibilityAnalyser compat;
    internal string identifier;
    internal bool global;
    
	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet fs = new SimpleFieldSet(false);
		fs.PutOverwrite("Min", compat.Min().Name());
		fs.PutOverwrite("Max", compat.Max().Name());
		fs.JPut("Min.Number", compat.Min().Ordinal());
		fs.JPut("Max.Number", compat.Max().Ordinal());
		fs.PutOverwrite("Identifier", identifier);
		fs.JPut("Global", global);
		byte[] cryptoKey = compat.GetCryptoKey();
		if(cryptoKey != null)
			fs.PutOverwrite("SplitfileCryptoKey", HexUtil.BytesToHex(cryptoKey));
		fs.JPut("DontCompress", compat.DontCompress());
		fs.JPut("Definitive", compat.Definitive());
		return fs;
	}
	
	public override string GetName() {
		return "CompatibilityMode";
	}
	
	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
		throw new NotSupportedException();
	}

	public virtual InsertContext.CompatibilityMode[] GetModes() {
	    return compat.GetModes();
	}

}
