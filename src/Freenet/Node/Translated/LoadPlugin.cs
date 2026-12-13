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
 * load a plugin
 * 
 */
public partial class LoadPlugin : FCPMessage {

	internal const string NAME = "LoadPlugin";

	internal const string TYPENAME_FILE = "file";
	internal const string TYPENAME_FREENET = "freenet";
	internal const string TYPENAME_OFFICIAL = "official";
	internal const string TYPENAME_URL = "url";

	private readonly string identifier;
	private readonly string pluginURL;
	private readonly string urlType;
	private readonly bool store;

	public LoadPlugin(SimpleFieldSet fs) {
		identifier = fs.JGet("Identifier");
		if(identifier == null)
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "Must contain an Identifier field", null, false);
		pluginURL = fs.JGet("PluginURL");
		if(pluginURL == null)
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "Must contain a PluginURL field", identifier, false);
		string type = fs.JGet("URLType");
		if ((type != null) && !type.JTrim().JIsEmpty())
			urlType = type.JTrim();
		else
			urlType = null;
		if (urlType != null) {
			if (!(TYPENAME_FILE.JEqualsIgnoreCase(urlType) ||
					TYPENAME_FREENET.JEqualsIgnoreCase(urlType) ||
					TYPENAME_OFFICIAL.JEqualsIgnoreCase(urlType) ||
					TYPENAME_URL.JEqualsIgnoreCase(urlType)))
				throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Unknown URL type: '"+urlType+"'", identifier, false);
		}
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
		
		if(!node.GetPluginManager().IsEnabled()) {
			handler.Send(new ProtocolErrorMessage(ProtocolErrorMessage.PLUGINS_DISABLED, false, "Plugins disabled", identifier, false));
			return;
		}

		node.GetExecutor().Execute(new Runnable_Anon1(this, handler, node), "Load Plugin");
	}


	public partial class Runnable_Anon1 : IRunnable {
	internal LoadPlugin outer;

		internal FCPConnectionHandler handler;
		internal Freenet.Node.Node node;
		internal Runnable_Anon1(LoadPlugin outer, FCPConnectionHandler handler, Freenet.Node.Node node) : base() { this.outer = outer; this.handler = handler; this.node = node; }

			public virtual void Run() {
				string type = null;
				if (outer.urlType == null) {
					if (node.GetPluginManager().IsOfficialPlugin(outer.pluginURL) != null) {
						type = TYPENAME_OFFICIAL;
					} else if (new FileInfo(outer.pluginURL).JExists()) {
						type = TYPENAME_FILE;
					} else {
						try {
							new FreenetURI(outer.pluginURL);
							type = TYPENAME_FREENET;
						} catch (MalformedURLException e) {
							// FIXME currently i have no idea how to auto detect a proper url,
							// especially distinguish it from typos/mistakes. 
							// so it is disabled for now. saces.
//							try {
//								URL url = new URL(pluginURL);
//								url.getProtocol();
//								TODO: sanitize checks for proper protocols
//							} catch (MalformedURLException e1) {
//							}
						}
					}
					if (type == null) {
						handler.Send(new ProtocolErrorMessage(ProtocolErrorMessage.INVALID_FIELD, false, "Was not able to guess the URL type from URL, check the URL or add a 'URLType' field", outer.identifier, false));
						return;
					}
				} else {
					type = outer.urlType.JToLowerCase();
				}
				PluginInfoWrapper pi;
				switch (type) {
					case TYPENAME_OFFICIAL:
						pi = node.GetPluginManager().StartPluginOfficial(outer.pluginURL, outer.store);
						break;
					case TYPENAME_FILE:
						pi = node.GetPluginManager().StartPluginFile(outer.pluginURL, outer.store);
						break;
					case TYPENAME_FREENET:
						pi = node.GetPluginManager().StartPluginFreenet(outer.pluginURL, outer.store);
						break;
					case TYPENAME_URL:
						pi = node.GetPluginManager().StartPluginURL(outer.pluginURL, outer.store);
						break;
					default:
						Logger.Error(this, "This should really not happen!", new Exception("FIXME"));
						handler.Send(new ProtocolErrorMessage(ProtocolErrorMessage.INTERNAL_ERROR, false, "This should really not happen! See logs for details.", outer.identifier, false));
						return;
				}
				if (pi == null) {
					handler.Send(new ProtocolErrorMessage(ProtocolErrorMessage.NO_SUCH_PLUGIN, false, "Plugin '"+ outer.pluginURL + "' does not exist or is not a FCP plugin", outer.identifier, false));
				} else {
					handler.Send(new PluginInfoMessage(pi, outer.identifier, true));
				}
			}
		
	}
}
