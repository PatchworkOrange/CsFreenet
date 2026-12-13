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
 * Allows the user to choose a node name for Darknet.
 */
public partial class NAME_SELECTION : IStep {

	private readonly Freenet.Config.Config config;

	public NAME_SELECTION(Freenet.Config.Config config) {
		this.config = config;
	}

	public virtual void GetStep(IHTTPRequest request, PageHelper helper) {
		HTMLNode contentNode = helper.GetPageContent(WizardL10n.L10n("step2Title"));
		HTMLNode nnameInfoboxContent = helper.GetInfobox("infobox-normal", WizardL10n.L10n("chooseNodeName"),
		        contentNode, null, false);

		nnameInfoboxContent.AddChild("#", WizardL10n.L10n("chooseNodeNameLong"));
		HTMLNode nnameForm = helper.AddFormChild(nnameInfoboxContent, ".", "nnameForm");
		nnameForm.AddChild("input", "name", "nname");

		HTMLNode lineBelow = nnameForm.AddChild("div");
		lineBelow.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "back", NodeL10n.GetBase().GetString("Toadlet.back")});
		lineBelow.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "next", NodeL10n.GetBase().GetString("Toadlet.next")});
	}

	public virtual string PostStep(IHTTPRequest request) {
		string selectedNName = request.GetPartAsStringFailsafe("nname", 128);

		//Prompt again when provided with a blank node name.
		if (selectedNName.JIsEmpty()) {
			return FirstTimeWizardToadlet.WIZARD_STEP.NAME_SELECTION.Name();
		}

		try {
			config.JGet("node").JSet("name", selectedNName);
			Logger.Normal(this, "The node name has been set to " + selectedNName);
		} catch (ConfigException e) {
			Logger.Error(this, "Should not happen, please report!" + e, e);
		}
		return FirstTimeWizardToadlet.WIZARD_STEP.DATASTORE_SIZE.Name();
	}
}
