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
 * This step allows the user to choose between darknet and opennet, explaining each briefly.
 */
public partial class OPENNET : IStep {

	public virtual void GetStep(IHTTPRequest request, PageHelper helper) {
		HTMLNode contentNode = helper.GetPageContent(WizardL10n.L10n("opennetChoicePageTitle"));
		HTMLNode infoboxContent = helper.GetInfobox("infobox-normal", WizardL10n.L10n("opennetChoiceTitle"),
		        contentNode, null, false);

		infoboxContent.AddChild("p", WizardL10n.L10n("opennetChoiceIntroduction"));

		HTMLNode form = helper.AddFormChild(infoboxContent, ".", "opennetForm", false);

		HTMLNode p = form.AddChild("p");
		HTMLNode input = p.AddChild("input",
            new string[] { "type", "name", "value", "id" },
            new string[] { "radio", "opennet", "false", "opennetFalse" });
		input.AddChild("label",
            new string[] { "for" },
            new string[] { "opennetFalse" }
            ).AddChild("b", WizardL10n.L10n("opennetChoiceConnectFriends")+":");
		p.AddChild("br");
		p.AddChild("i", WizardL10n.L10n("opennetChoicePro"));
		p.AddChild("#", ": "+WizardL10n.L10n("opennetChoiceConnectFriendsPRO") + "¹");
		p.AddChild("br");
		p.AddChild("i", WizardL10n.L10n("opennetChoiceCon"));
		p.AddChild("#", ": "+WizardL10n.L10n("opennetChoiceConnectFriendsCON", "minfriends", "5"));

		p = form.AddChild("p");
		input = p.AddChild("input",
            new string[] { "type", "name", "value", "id" },
            new string[] { "radio", "opennet", "true", "opennetTrue" });
		input.AddChild("label",
            new string[] { "for" },
            new string[] { "opennetTrue" }
            ).AddChild("b", WizardL10n.L10n("opennetChoiceConnectStrangers")+":");
		p.AddChild("br");
		p.AddChild("i", WizardL10n.L10n("opennetChoicePro"));
		p.AddChild("#", ": "+WizardL10n.L10n("opennetChoiceConnectStrangersPRO"));
		p.AddChild("br");
		p.AddChild("i", WizardL10n.L10n("opennetChoiceCon"));
		p.AddChild("#", ": "+WizardL10n.L10n("opennetChoiceConnectStrangersCON"));

		form.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "back", NodeL10n.GetBase().GetString("Toadlet.back")});
		form.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "next", NodeL10n.GetBase().GetString("Toadlet.next")});

		HTMLNode foot = infoboxContent.AddChild("div", "class", "toggleable");
		foot.AddChild("i", "¹: " + WizardL10n.L10n("opennetChoiceHowSafeIsFreenetToggle"));
		HTMLNode footHidden = foot.AddChild("div", "class", "hidden");
		HTMLNode footList = footHidden.AddChild("ol");
		footList.AddChild("li", WizardL10n.L10n("opennetChoiceHowSafeIsFreenetStupid"));
		footList.AddChild("li", WizardL10n.L10n("opennetChoiceHowSafeIsFreenetFriends") + "²");
		footList.AddChild("li", WizardL10n.L10n("opennetChoiceHowSafeIsFreenetTrustworthy"));
		footList.AddChild("li", WizardL10n.L10n("opennetChoiceHowSafeIsFreenetNoSuspect"));
		footList.AddChild("li", WizardL10n.L10n("opennetChoiceHowSafeIsFreenetChangeID"));
		footList.AddChild("li", WizardL10n.L10n("opennetChoiceHowSafeIsFreenetSSK"));
		footList.AddChild("li", WizardL10n.L10n("opennetChoiceHowSafeIsFreenetOS"));
		footList.AddChild("li", WizardL10n.L10n("opennetChoiceHowSafeIsFreenetBigPriv"));
		footList.AddChild("li", WizardL10n.L10n("opennetChoiceHowSafeIsFreenetDistant"));
		footList.AddChild("li", WizardL10n.L10n("opennetChoiceHowSafeIsFreenetBugs"));
		HTMLNode foot2 = footHidden.AddChild("p");
		foot2.AddChild("#", "²: " + WizardL10n.L10n("opennetChoiceHowSafeIsFreenetFoot2"));
	}

	/**
	 * Doesn't make any changes, just passes result on to SECURITY_NETWORK.
	 * @param request Checked for "opennet" value.
	 */
	public virtual string PostStep(IHTTPRequest request) {
		if (request.IsPartSet("opennet")) {
			return FirstTimeWizardToadlet.WIZARD_STEP.SECURITY_NETWORK+"&opennet="+
			        request.GetPartAsStringFailsafe("opennet", 5);
		} else {
			//Nothing selected when "next" clicked. Display choice again.
			return FirstTimeWizardToadlet.WIZARD_STEP.OPENNET.Name();
		}
	}
}
