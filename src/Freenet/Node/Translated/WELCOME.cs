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
 * This step is the first, and provides a small welcome screen and an option to change the language.
 */
public partial class WELCOME : IStep {

	private readonly Freenet.Config.Config config;

	/**
	 * Constructs a new WELCOME GET handler.
	 * @param config Node config; cannot be null. Used to build language drop-down and change language.
	 */
	public WELCOME(Freenet.Config.Config config) {
		this.config = config;
	}
	/**
	 * Renders the first page of the wizard into the given content node.
	 * @param request used to check whether the user is using a browser with incognito mode.
	 */
	public virtual void GetStep(IHTTPRequest request, PageHelper helper) {
		HTMLNode contentNode = helper.GetPageContent(WizardL10n.L10n("homepageTitle"));
		bool incognito = request.IsParameterSet("incognito");

		bool fProxyJavascriptEnabled = config.JGet("fproxy").GetBoolean("javascriptEnabled");
		if (fProxyJavascriptEnabled) {
			contentNode.AddChild("script", "type", "text/javascript")
					.AddChild(
							"%",
							"window.location.replace(\"" + FirstTimeWizardNewToadlet.TOADLET_URL + " \");");
		}

		HTMLNode optionsTable = contentNode.AddChild("table");
		HTMLNode tableHeader = optionsTable.AddChild("tr");
		HTMLNode tableRow = optionsTable.AddChild("tr");

		//Low security option
		AddSecurityTableCell(tableHeader, tableRow, "Low", helper, incognito);

		//High security option
		AddSecurityTableCell(tableHeader, tableRow, "High", helper, incognito);

		//Detailed wizard option
		AddSecurityTableCell(tableHeader, tableRow, "None", helper, incognito);

		HTMLNode languageForm = helper.AddFormChild(contentNode, ".", "languageForm");
		//Add option dropdown for languages
		Option language = config.JGet("node").GetOption("l10n");
		IEnumerableOptionCallback l10nCallback = (IEnumerableOptionCallback)language.GetCallback();
		HTMLNode dropDown = ConfigToadlet.AddComboBox(language.GetValueDisplayString(), l10nCallback, language.GetName(), false);
		//Submit automatically upon selection if Javascript.
		dropDown.AddAttribute("onchange", "this.form.submit()");
		languageForm.AddChild(dropDown);
		//Otherwise fall back to submit button if no Javascript
		languageForm.AddChild("noscript").AddChild("input", "type", "submit");
	}

	public virtual string PostStep(IHTTPRequest request) {
		//The user changed their language on the welcome page. Change the language and re-render the page.
		//Presets are handled within FirstTimeWizardToadlet because it can access all steps.
		string desiredLanguage = request.GetPartAsStringFailsafe("l10n", 4096);
		try {
			config.JGet("node").JSet("l10n", desiredLanguage);
		} catch (Freenet.Config.InvalidConfigValueException e) {
			Logger.Error(this, "Failed to set language to " + desiredLanguage + ". " + e);
		} catch (Freenet.Config.NodeNeedRestartException e) {
			//Changing language doesn't require a restart, at least as of version 1385.
			//Doing so would be really annoying as the node would have to start up again
			//which could be very slow.
		}
		return FirstTimeWizardToadlet.WIZARD_STEP.WELCOME.Name();
	}

	/**
	 * Adds a table cell with information about a given security level and button.
	 * @param row "tr" node to add cell content to
	 * @param header "tr" node to add header to
	 * @param preset suffix for security level keys.
	 * @param helper used to add a form
	 * @param incognito whether incognito mode is enabled
	 */
	private void AddSecurityTableCell(HTMLNode header, HTMLNode row, string preset, PageHelper helper, bool incognito) {
		header.AddChild("th", "width", "33%", WizardL10n.L10n("presetTitle"+preset));
		HTMLNode tableCell = row.AddChild("td");
		tableCell.AddChild("p", WizardL10n.L10n("preset" + preset));
		HTMLNode centerForm = tableCell.AddChild("div", "style", "text-align:center;");
		HTMLNode secForm = helper.AddFormChild(centerForm, ".", "SecForm"+preset);
		secForm.AddChild("input",
		        new string[]{"type", "name", "value", },
		        new string[]{"hidden", "incognito", JavaString.ValueOf(incognito), });
		secForm.AddChild("input",
		        new string[]{"type", "name", "value"},
		        new string[]{"submit", "preset" + preset, WizardL10n.L10n("presetChoose" + preset)});
	}
}
