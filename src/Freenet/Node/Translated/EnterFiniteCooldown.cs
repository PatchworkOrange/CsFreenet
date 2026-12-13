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

/** Status message sent when the whole of a request is waiting for a cooldown.
 * Not when it's all running - that would be a different event.
 * @author toad
 */
public partial class EnterFiniteCooldown : FCPMessage {
	
	internal string identifier;
	internal bool global;
	internal long wakeupTime;

	internal EnterFiniteCooldown(string identifier, bool global, long wakeupTime) {
		this.identifier = identifier;
		this.global = global;
		this.wakeupTime = wakeupTime;
	}
	
	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet fs = new SimpleFieldSet(false);
		fs.PutOverwrite("Identifier", identifier);
		fs.JPut("Global", global);
		fs.JPut("WakeupTime", wakeupTime);
		return fs;
	}

	public override string GetName() {
		return "EnterFiniteCooldown";
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node)
			{
		// Not supported
	}

}
