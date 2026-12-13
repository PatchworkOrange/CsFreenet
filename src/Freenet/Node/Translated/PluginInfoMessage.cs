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
 * @author saces
 *
 */
public partial class PluginInfoMessage : FCPMessage {
	
	internal const string NAME = "PluginInfo";
	
	private readonly string identifier;
	
	private readonly bool detailed;

	private readonly string classname;
	private readonly string originuri;
	private readonly long started;
	private readonly bool isTalkable;
	private readonly long longVersion;
	private readonly string version;

	internal PluginInfoMessage(PluginInfoWrapper pi, string identifier, bool detail) {
		this.identifier = identifier;
		this.detailed = detail;
		classname = pi.GetPluginClassName();
		originuri = pi.GetFilename();
		started = pi.GetStarted();
		// isFCPPlugin() is the deprecated old plugin FCP API, isFCPServerPlugin() the new one.
		// Plugins may implement only the old, or the new, or both. As the on-network format is
		// backwards compatible, we report them as talkable if any is implemented.
		isTalkable = pi.IsFCPPlugin() || pi.IsFCPServerPlugin();
		longVersion = pi.GetPluginLongVersion();
		version = pi.GetPluginVersion();
	}

	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet sfs = new SimpleFieldSet(true);
		if(identifier != null) // is optional on these two only
			sfs.PutSingle("Identifier", identifier);
		sfs.PutSingle("PluginName", classname);
		sfs.JPut("IsTalkable", isTalkable);
		sfs.JPut("LongVersion", longVersion);
		sfs.PutSingle("Version", version);

		if (detailed) {
			sfs.PutSingle("OriginUri", originuri);
			sfs.JPut("Started", started);
			//sfs.putSingle("TempFilename", tempfilename);
		}
		return sfs;
	}

	public override string GetName() {
		return NAME;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
		throw new MessageInvalidException(ProtocolErrorMessage.INVALID_MESSAGE, NAME + " goes from server to client not the other way around", null, false);
	}

}
