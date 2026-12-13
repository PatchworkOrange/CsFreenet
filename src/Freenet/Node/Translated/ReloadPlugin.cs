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
 * reload a plugin
 * 
 */
public partial class ReloadPlugin : FCPMessage {

	internal const string NAME = "ReloadPlugin";

	private readonly string identifier;
	private readonly string plugname;
	private readonly int maxWaitTime;
	private readonly bool purge;
	private readonly bool store;

	public ReloadPlugin(SimpleFieldSet fs) {
		identifier = fs.JGet("Identifier");
		if(identifier == null)
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "Must contain an Identifier field", null, false);
		plugname = fs.JGet("PluginName");
		if(plugname == null)
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "Must contain a PluginName field", identifier, false);
		maxWaitTime = fs.GetInt("MaxWaitTime", 0);
		purge = fs.GetBoolean("Purge", false);
		store = fs.GetBoolean("Store", false);
	}

	public override SimpleFieldSet GetFieldSet() {
		return new SimpleFieldSet(true);
	}

	public override string GetName() {
		return NAME;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
		if(!handler.HasFullAccess()) {
			throw new MessageInvalidException(ProtocolErrorMessage.ACCESS_DENIED, "LoadPlugin requires full access", identifier, false);
		}

		node.GetExecutor().Execute(new Runnable(() => {
				PluginInfoWrapper pi = node.GetPluginManager().GetPluginInfo(plugname);
				if (pi == null) {
					handler.Send(new ProtocolErrorMessage(ProtocolErrorMessage.NO_SUCH_PLUGIN, false, "Plugin '"+ plugname + "' does not exist or is not a FCP plugin", identifier, false));
				} else {
					string source = pi.GetFilename();
					pi.StopPlugin(node.GetPluginManager(), maxWaitTime, true);
					if (purge) {
						node.GetPluginManager().RemoveCachedCopy(pi.GetFilename());
					}
					pi = node.GetPluginManager().StartPluginAuto(source, store);
					if (pi == null) {
						handler.Send(new ProtocolErrorMessage(ProtocolErrorMessage.NO_SUCH_PLUGIN, false, "Plugin '"+ plugname + "' does not exist or is not a FCP plugin", identifier, false));
					} else {
						handler.Send(new PluginInfoMessage(pi, identifier, true));
					}
				}
			}), "Reload plugin");
	}

}
