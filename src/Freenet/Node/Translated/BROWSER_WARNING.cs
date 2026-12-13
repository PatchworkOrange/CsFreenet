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
 * This step gives the user information about browser usage.
 */
public partial class BROWSER_WARNING : IStep {

	public virtual void GetStep(IHTTPRequest request, PageHelper helper) {
		bool incognito = request.IsParameterSet("incognito");
		// Bug 3376: Opening Chrome in incognito mode from command line will open a new non-incognito window if the browser is already open.
		// See http://code.google.com/p/chromium/issues/detail?id=9636
		// This is fixed upstream but we need to test for fixed versions of Chrome.
		// Bug 5210: Same for Firefox!
		// Note also that Firefox 4 and later are much less vulnerable to css link:visited attacks,
		// but are not completely immune, especially if the bad guy can guess the site url. Ideally
		// the user should turn off link:visited styling altogether.
		// FIXME detect recent firefox and tell the user how they could improve their privacy further.
		// See:
		// http://blog.mozilla.com/security/2010/03/31/plugging-the-css-history-leak/
		// http://dbaron.org/mozilla/visited-privacy#limits
		// http://jeremiahgrossman.blogspot.com/2006/08/i-know-where-youve-been.html
		// https://developer.mozilla.org/en/Firefox_4_for_developers
		// https://developer.mozilla.org/en/CSS/Privacy_and_the_%3avisited_selector
		string ua = request.GetHeader("user-agent");
		bool isFirefox = false;
		bool isOldFirefox = false;
		bool showTabWarning = false;
		if(ua != null) {
			isFirefox = ua.JContains("Firefox/");
			//Firefox 3.6 can destroy tabs, see http://bugs.hyphanet.org/view.php?id=5209
			if(ua.JContains("Firefox/3.6") && incognito) {
				showTabWarning = true;
			} else if (isFirefox) {
				//Versions of Firefox other than 3.6 do not behave properly when going into
				//privacy mode from the command line, so show the warnings about the lack of
				//being in privacy mode.
				incognito = false;
			}
			if(ua.JContains("Firefox/0.") ||
			   ua.JContains("Firefox/1.") ||
			   ua.JContains("Firefox/2.") ||
			   ua.JContains("Firefox/3.")) {
				isOldFirefox = true;
			}
		}
		bool isRelativelySafe = isFirefox && !isOldFirefox;

		HTMLNode contentNode = helper.GetPageContent(WizardL10n.L10n("browserWarningPageTitle"));

		string infoBoxHeader = InfoBoxHeaderText(incognito, isRelativelySafe);
		HTMLNode infoboxContent = helper.GetInfobox("infobox-normal", infoBoxHeader, contentNode, null, false);

		IList<string> oldBrowserWarnings = OldBrowserWarnings(
				incognito,
				isOldFirefox,
				showTabWarning);
		if(!oldBrowserWarnings.JIsEmpty()) {
			HTMLNode p = infoboxContent.AddChild("p");
			p.AddChild("#", oldBrowserWarnings.JRemove(0));
			oldBrowserWarnings.ForEach(s => p.AddChild("#", " " + s));
		}

		if(isRelativelySafe) {
			infoboxContent.AddChild("p", incognito ?
			        WizardL10n.L10n("browserWarningIncognitoMaybeSafe") :
			        WizardL10n.L10n("browserWarningMaybeSafe"));
		} else {
			NodeL10n.GetBase().AddL10nSubstitution(infoboxContent, incognito ?
			        "FirstTimeWizardToadlet.browserWarningIncognito" :
			        "FirstTimeWizardToadlet.browserWarning",
			        new string[] { "bold" },
			        new HTMLNode[] { HTMLNode.STRONG });
		}

		if(incognito) {
			infoboxContent.AddChild("p", WizardL10n.L10n("browserWarningIncognitoSuggestion"));
		} else {
			infoboxContent.AddChild("p", WizardL10n.L10n("browserWarningSuggestion"));
		}
		infoboxContent.AddChild("p", WizardL10n.L10n("browserImeWarning"));
        // voice recognition also used for surveillance
		infoboxContent.AddChild("p", WizardL10n.L10n("browserVoiceRecognitionWarning"));

		HTMLNode form = helper.AddFormChild(infoboxContent.AddChild("p"), ".", "continueForm");
		form.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "back", NodeL10n.GetBase().GetString("Toadlet.back")});
		form.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "next", NodeL10n.GetBase().GetString("Toadlet.next")});
	}

	public virtual IList<string> OldBrowserWarnings(
			bool incognito,
			bool isOldFirefox,
			bool showTabWarning) {
		List<string> oldBrowserWarnings = new List<string>();
		if(isOldFirefox) {
			oldBrowserWarnings.JAdd(WizardL10n.L10n("browserWarningOldFirefox"));
			if (showTabWarning) {
				oldBrowserWarnings.JAdd(WizardL10n.L10n("browserWarningFirefoxMightHaveClobberedTabs"));
			} else if(!incognito) {
				oldBrowserWarnings.JAdd(WizardL10n.L10n("browserWarningOldFirefoxNewerHasPrivacyMode"));
			}
		}
		return oldBrowserWarnings;
	}

	public virtual string InfoBoxHeaderText(bool incognito, bool isRelativelySafe) {
		if(incognito) {
			return WizardL10n.L10n("browserWarningIncognitoShort");
		}
        if (isRelativelySafe) {
			return WizardL10n.L10n("browserWarningShortRelativelySafe");
		}
        return WizardL10n.L10n("browserWarningShort");
	}

	/**
	 * This POST side just continues to the next step.
	 * @param request Unused.
	 */
	public virtual string PostStep(IHTTPRequest request) {
		return FirstTimeWizardToadlet.WIZARD_STEP.MISC.Name();
	}
}
