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
 * This step allows the user to choose between security levels. If opennet is disabled, only high and maximum are shown.
 * If opennet is enabled, only low and normal are shown.
 */
public partial class SECURITY_NETWORK : IStep {

	private readonly NodeClientCore core;

	public SECURITY_NETWORK(NodeClientCore core) {
		this.core = core;
	}

	public virtual void GetStep(IHTTPRequest request, PageHelper helper) {
		HTMLNode contentNode = helper.GetPageContent(WizardL10n.L10n("networkSecurityPageTitle"));
		string opennetParam = request.GetParam("opennet", "false");
		bool opennet = Fields.StringToBool(opennetParam, false);

		if (request.IsParameterSet("confirm")) {
			string networkThreatLevel = request.GetParam("security-levels.networkThreatLevel");
			SecurityLevels.NETWORK_THREAT_LEVEL newThreatLevel = SecurityLevels.ParseNetworkThreatLevel(networkThreatLevel);

			HTMLNode infoboxContent = helper.GetInfobox("infobox-information",
			        WizardL10n.L10n("networkThreatLevelConfirmTitle."+newThreatLevel), contentNode, null, false);

			HTMLNode formNode = helper.AddFormChild(infoboxContent, ".", "configFormSecLevels");
			formNode.AddChild("input",
			        new string[] { "type", "name", "value" },
			        new string[] { "hidden", "security-levels.networkThreatLevel", networkThreatLevel });
			if(newThreatLevel == SecurityLevels.NETWORK_THREAT_LEVEL.MAXIMUM) {
				HTMLNode p = formNode.AddChild("p");
				NodeL10n.GetBase().AddL10nSubstitution(p, "SecurityLevels.maximumNetworkThreatLevelWarning",
				        new string[] { "bold" },
				        new HTMLNode[] { HTMLNode.STRONG });
				p.AddChild("#", " ");
				NodeL10n.GetBase().AddL10nSubstitution(p, "SecurityLevels.maxSecurityYouNeedFriends",
				        new string[] { "bold" },
				        new HTMLNode[] { HTMLNode.STRONG });
				formNode.AddChild("p").AddChild("input",
				        new string[] { "type", "name", "value" },
				        new string[] { "checkbox", "security-levels.networkThreatLevel.confirm", "off" },
				        WizardL10n.L10nSec("maximumNetworkThreatLevelCheckbox"));
			} else /*if(newThreatLevel == NETWORK_THREAT_LEVEL.HIGH)*/ {
				HTMLNode p = formNode.AddChild("p");
				NodeL10n.GetBase().AddL10nSubstitution(p, "FirstTimeWizardToadlet.highNetworkThreatLevelWarning",
				        new string[] { "bold", "addAFriend", "friends" },
				        new HTMLNode[] { HTMLNode.STRONG,
				                new HTMLNode("#", NodeL10n.GetBase().GetString("FProxyToadlet.addFriendTitle")),
				                new HTMLNode("#", NodeL10n.GetBase().GetString("FProxyToadlet.categoryFriends"))});
				HTMLNode checkbox = formNode.AddChild("p").AddChild("input",
				        new string[] { "type", "name", "value" },
				        new string[] { "checkbox", "security-levels.networkThreatLevel.confirm", "off" });
				NodeL10n.GetBase().AddL10nSubstitution(checkbox,
				        "FirstTimeWizardToadlet.highNetworkThreatLevelCheckbox",
				        new string[] { "bold", "addAFriend" },
				        new HTMLNode[] { HTMLNode.STRONG,
				                new HTMLNode("#", NodeL10n.GetBase().GetString("FProxyToadlet.addFriendTitle")),});
			}
			formNode.AddChild("input",
			        new string[] { "type", "name", "value" },
			        new string[] { "hidden", "security-levels.networkThreatLevel.tryConfirm", "on" });
			formNode.AddChild("input",
			        new string[] { "type", "name", "value" },
			        new string[] { "submit", "return-from-confirm", NodeL10n.GetBase().GetString("Toadlet.back")});
			formNode.AddChild("input",
			        new string[] { "type", "name", "value" },
			        new string[] { "submit", "next", NodeL10n.GetBase().GetString("Toadlet.next")});
			return;
		}

		//Add choices and description depending on whether opennet was selected.
		HTMLNode form;
		if(opennet) {
			HTMLNode infoboxContent = helper.GetInfobox("infobox-normal",
			        WizardL10n.L10n("networkThreatLevelHeaderOpennet"), contentNode, null, false);
			infoboxContent.AddChild("p", WizardL10n.L10n("networkThreatLevelIntroOpennet"));

			form = helper.AddFormChild(infoboxContent, ".", "networkSecurityForm");
			HTMLNode div = form.AddChild("div", "class", "opennetDiv");
			foreach (SecurityLevels.NETWORK_THREAT_LEVEL level in SecurityLevels.NETWORK_THREAT_LEVEL.GetOpennetValues()) {
				SecurityLevelChoice(div, level);
			}
		} else {
			HTMLNode infoboxContent = helper.GetInfobox("infobox-normal",
			        WizardL10n.L10n("networkThreatLevelHeaderDarknet"), contentNode, null, false);
			infoboxContent.AddChild("p", WizardL10n.L10n("networkThreatLevelIntroDarknet"));

			form = helper.AddFormChild(infoboxContent, ".", "networkSecurityForm");
			HTMLNode div = form.AddChild("div", "class", "darknetDiv");
			foreach (SecurityLevels.NETWORK_THREAT_LEVEL level in SecurityLevels.NETWORK_THREAT_LEVEL.GetDarknetValues()) {
				SecurityLevelChoice(div, level);
			}
			form.AddChild("p").AddChild("b", WizardL10n.L10nSec("networkThreatLevel.opennetFriendsWarning"));
		}
		form.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "back", NodeL10n.GetBase().GetString("Toadlet.back")});
		form.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "next", NodeL10n.GetBase().GetString("Toadlet.next")});
	}

	/**
	 * Adds to the given parent node description and a radio button for the selected security level.
	 * @param parent to add content to.
	 * @param level to add content about.
	 */
	private void SecurityLevelChoice(HTMLNode parent, SecurityLevels.NETWORK_THREAT_LEVEL level) {
		HTMLNode input = parent.AddChild("p").AddChild("input",
		        new string[] { "type", "name", "value", "id" },
		        new string[] { "radio", "security-levels.networkThreatLevel", level.Name(), "security-levels.networkThreatLevel" + level.Name() });
		input.AddChild("label",
            new string[] { "for" },
            new string[] { "security-levels.networkThreatLevel" + level.Name() }
            ).AddChild("b", WizardL10n.L10nSec("networkThreatLevel.name."+level));
		input.AddChild("#", ": ");
		NodeL10n.GetBase().AddL10nSubstitution(input, "SecurityLevels.networkThreatLevel.choice."+level,
		        new string[] { "bold" },
		        new HTMLNode[] { HTMLNode.STRONG });
		HTMLNode inner = input.AddChild("p").AddChild("i");
		NodeL10n.GetBase().AddL10nSubstitution(inner, "SecurityLevels.networkThreatLevel.desc."+level,
		        new string[] { "bold" },
		        new HTMLNode[] { HTMLNode.STRONG });
	}

	public virtual string PostStep(IHTTPRequest request) {
		string networkThreatLevel = request.GetPartAsStringFailsafe("security-levels.networkThreatLevel", 128);
		SecurityLevels.NETWORK_THREAT_LEVEL newThreatLevel = SecurityLevels.ParseNetworkThreatLevel(networkThreatLevel);

		//Used in case of redirect either for retry or confirmation.
		StringBuilder redirectTo = new StringBuilder(FirstTimeWizardToadlet.WIZARD_STEP.SECURITY_NETWORK.Name());

		/*If the user didn't select a network security level before clicking continue or the selected
		* security level could not be determined, redirect to the same page.*/
		if(newThreatLevel == null || !request.IsPartSet("security-levels.networkThreatLevel")) {
			return redirectTo.ToString();
		}

		PersistFields persistFields = new PersistFields(request);
		bool isInPreset = persistFields.IsUsingPreset();
		if (request.IsPartSet("return-from-confirm")) {
			//User clicked back from a confirmation page
			if (isInPreset) {
				//In a preset, go back a step
				return FirstTimeWizardToadlet.GetPreviousStep(
				        FirstTimeWizardToadlet.WIZARD_STEP.SECURITY_NETWORK, persistFields.preset).Name();
			}

			//Not in a preset, redisplay level choice.
			return FirstTimeWizardToadlet.WIZARD_STEP.SECURITY_NETWORK.Name();
		}
		if((newThreatLevel == SecurityLevels.NETWORK_THREAT_LEVEL.MAXIMUM || newThreatLevel == SecurityLevels.NETWORK_THREAT_LEVEL.HIGH)) {
			//Make the user aware of the effects of high or maximum network threat if selected.
			//They must check a box acknowledging its affects to proceed.
			if((!request.IsPartSet("security-levels.networkThreatLevel.confirm")) &&
			        (!request.IsPartSet("security-levels.networkThreatLevel.tryConfirm"))) {
				DisplayConfirmationBox(redirectTo, networkThreatLevel);
				return redirectTo.ToString();
			} else if((!request.IsPartSet("security-levels.networkThreatLevel.confirm")) &&
				        request.IsPartSet("security-levels.networkThreatLevel.tryConfirm")) {
				//If the user did not check the box and clicked next, redisplay the prompt.
				DisplayConfirmationBox(redirectTo, networkThreatLevel);
				return redirectTo.ToString();
			}
		}
		//The user selected low or normal security, or confirmed high or maximum. Set the configuration
		//and continue to the physical security step.
		SetThreatLevel(newThreatLevel);
		return FirstTimeWizardToadlet.WIZARD_STEP.SECURITY_PHYSICAL.Name();
	}

	private void DisplayConfirmationBox(StringBuilder redirectTo, string networkThreatLevel) {
		redirectTo.Append("&confirm=true&security-levels.networkThreatLevel=").Append(networkThreatLevel);
	}

	public virtual void SetThreatLevel(SecurityLevels.NETWORK_THREAT_LEVEL level) {
		core.GetNode().GetSecurityLevels().SetThreatLevel(level);
		core.StoreConfig();
	}
}
