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

namespace Freenet.Clients.Http.Wizardsteps;

/**
 * Allows the user to choose whether to enable auto-updating, and what official utility plugins to install.
 */
public partial class MISC : IStep {

	private readonly Freenet.Config.Config config;
	private readonly NodeClientCore core;

	public MISC(NodeClientCore core, Freenet.Config.Config config) {
		this.core = core;
		this.config = config;
	}

	public virtual void GetStep(IHTTPRequest request, PageHelper helper) {
		HTMLNode contentNode = helper.GetPageContent(WizardL10n.L10n("stepMiscTitle"));
		HTMLNode form = helper.AddFormChild(contentNode, ".", "miscForm");

		HTMLNode miscInfoboxContent = helper.GetInfobox("infobox-normal", WizardL10n.L10n("autoUpdate"),
		        form, null, false);

		miscInfoboxContent.AddChild("p", WizardL10n.L10n("autoUpdateLong"));
		miscInfoboxContent.AddChild("p").AddChild("input",
            new string[] { "type", "checked", "name", "value", "id" },
            new string[] { "radio", "on", "autodeploy", "true", "autodeployTrue" }
            ).AddChild("label",
              new string[] { "for" },
              new string[] { "autodeployTrue" }, WizardL10n.L10n("autoUpdateAutodeploy"));
		miscInfoboxContent.AddChild("p").AddChild("input",
            new string[] { "type", "name", "value", "id" },
            new string[] { "radio", "autodeploy", "false", "autodeployFalse" }
            ).AddChild("label",
              new string[] { "for" },
              new string[] { "autodeployFalse" }, WizardL10n.L10n("autoUpdateNoAutodeploy"));

		miscInfoboxContent = helper.GetInfobox("infobox-normal", WizardL10n.L10n("plugins"),
		        form, null, false);

		miscInfoboxContent.AddChild("p", WizardL10n.L10n("pluginsLong"));
		miscInfoboxContent.AddChild("p").AddChild("input",
            new string[] { "type", "checked", "name", "value", "id" },
            new string[] { "checkbox", "on", "upnp", "true", "upnpTrue" }
            ).AddChild("label",
              new string[] { "for" },
              new string[] { "upnpTrue" }, WizardL10n.L10n("enableUPnP"));
		miscInfoboxContent.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "back", NodeL10n.GetBase().GetString("Toadlet.back")});
		miscInfoboxContent.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "next", NodeL10n.GetBase().GetString("Toadlet.next")});
	}

	public virtual string PostStep(IHTTPRequest request) {
		SetAutoUpdate(JavaNum.ParseBoolean(request.GetPartAsStringFailsafe("autodeploy", 10)));
		SetUPnP(request.IsPartSet("upnp"));
		return FirstTimeWizardToadlet.WIZARD_STEP.OPENNET.Name();
	}

	/**
	 * Sets whether auto-update should be enabled.
	 * @param enabled whether auto-update should be enabled.
	 */
	public virtual void SetAutoUpdate(bool enabled) {
		try {
			config.JGet("node.updater").JSet("autoupdate", enabled);
		} catch (ConfigException e) {
			Logger.Error(this, "Should not happen, please report!" + e, e);
		}
	}

	/**
	 * Enables or disables the UPnP plugin asynchronously. If the plugin's state would not change for the given
	 * argument, it does nothing.
	 * @param enableUPnP whether UPnP should be enabled.
	 */
	public virtual void SetUPnP(bool enableUPnP) {
		//If its state would not change, don't do anything.
		if(enableUPnP == core.GetNode().GetPluginManager().IsPluginLoaded("plugins.UPnP.UPnP")) {
				return;
		}

		core.GetNode().GetExecutor().Execute(new Runnable_Anon1(this, enableUPnP));
	}

	public partial class Runnable_Anon1 : IRunnable {
	internal MISC outer;

		internal bool enableUPnP;
		internal Runnable_Anon1(MISC outer, bool enableUPnP) : base() { this.enable = enableUPnP; this.outer = outer; this.enableUPnP = enableUPnP; }


			internal readonly bool enable;

			public virtual void Run() {
				if(enable) {
					outer.core.GetNode().GetPluginManager().StartPluginOfficial("UPnP", true);
				} else {
					outer.core.GetNode().GetPluginManager().KillPluginByClass("plugins.UPnP.UPnP", 5000);
				}
			}

		
	}
}
