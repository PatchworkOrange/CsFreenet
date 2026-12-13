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
 * Asks the user whether their connection has a monthly cap to inform how to prompt for bandwidth limits.
 */
public partial class BANDWIDTH : IStep {

	public virtual void GetStep(IHTTPRequest request, PageHelper helper) {
		HTMLNode contentNode = helper.GetPageContent(WizardL10n.L10n("step3Title"));

		HTMLNode bandwidthInfoboxContent = helper.GetInfobox("infobox-normal", WizardL10n.L10n("bandwidthLimit"),
		        contentNode, null, false);

		bandwidthInfoboxContent.AddChild("#", WizardL10n.L10n("bandwidthCapPrompt"));
		HTMLNode bandwidthForm = helper.AddFormChild(bandwidthInfoboxContent, ".", "bwForm");
		bandwidthForm.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "yes", NodeL10n.GetBase().GetString("Toadlet.yes")});
		bandwidthForm.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "no", NodeL10n.GetBase().GetString("Toadlet.no")});
		bandwidthForm.AddChild("div").AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "back", NodeL10n.GetBase().GetString("Toadlet.back")});
	}

	public virtual string PostStep(IHTTPRequest request)  {

		//Yes: Set for monthly data limit.
		if (request.IsPartSet("yes")) return FirstTimeWizardToadlet.WIZARD_STEP.BANDWIDTH_MONTHLY.Name();

		//No: Set for data rate limit. 
		/*else if (request.isPartSet("no"))*/ return FirstTimeWizardToadlet.WIZARD_STEP.BANDWIDTH_RATE.Name();

		//Back: FirstTimeWizardToadlet handles that.
	}
}
