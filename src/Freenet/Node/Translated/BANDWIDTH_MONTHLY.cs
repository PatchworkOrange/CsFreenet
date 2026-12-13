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
 * Allows the user to set bandwidth limits with an emphasis on capping to a monthly total.
 */
public partial class BANDWIDTH_MONTHLY : BandwidthManipulator, IStep {

	private static readonly long[] caps = { (long)Math.Ceiling(BandwidthLimit.minMonthlyLimit), 100, 150, 250, 500 };

	public BANDWIDTH_MONTHLY(NodeClientCore core, Freenet.Config.Config config) : base(core, config) {
	}

	public virtual void GetStep(IHTTPRequest request, PageHelper helper) {
		HTMLNode contentNode = helper.GetPageContent(WizardL10n.L10n("bandwidthLimit"));

		// Check for and display any errors.
		string parseTarget = request.GetParam("parseTarget");
		if (request.IsParameterSet("parseError")) {
			ParseErrorBox(contentNode, helper, WizardL10n.L10n("bandwidthCouldNotParse", "limit", parseTarget));
		} else if (request.IsParameterSet("tooLow")) {
			HTMLNode errorBox = ParseErrorBox(contentNode, helper, WizardL10n.L10n("bandwidthMonthlyLow",
			                                  new string[] { "requested", "minimum", "useMinimum" },
			                                  new string[] { parseTarget, JavaString.ValueOf(JavaMath.Round(BandwidthLimit.minMonthlyLimit)), WizardL10n.L10n("bandwidthMonthlyUseMinimum")}));

			HTMLNode minimumForm = helper.AddFormChild(errorBox, ".", "use-minimum");
			minimumForm.AddChild("input",
				new string[]{"type", "name", "value"},
				new string[]{"hidden", "capTo", JavaString.ValueOf(BandwidthLimit.minMonthlyLimit)});
			minimumForm.AddChild("input",
				new string[]{"type", "value"},
				new string[]{"submit", WizardL10n.L10n("bandwidthMonthlyUseMinimum")});
		}

		// Explain this step's operation.
		HTMLNode infoBox = helper.GetInfobox("infobox-normal", WizardL10n.L10n("bandwidthLimitMonthlyTitle"),
		        contentNode, null, false);
		NodeL10n.GetBase().AddL10nSubstitution(infoBox, "FirstTimeWizardToadlet.bandwidthLimitMonthly",
		        new string[] { "bold", "coreSettings" }, new HTMLNode[] { HTMLNode.STRONG, 
		                new HTMLNode("#", NodeL10n.GetBase().GetString("ConfigToadlet.node"))});

		//TODO: Might want to detect bandwidth limit and hide those too high to reach.
		//TODO: The user can always set a custom limit. At least one limit should be displayed in order to
		//TODO: demonstrate how to specify the limit, though.

		// Table header
		HTMLNode table = infoBox.AddChild("table");
		HTMLNode headerRow = table.AddChild("tr");
		headerRow.AddChild("th", WizardL10n.L10n("bandwidthLimitMonthlyTitle"));
		headerRow.AddChild("th", WizardL10n.L10n("bandwidthSelect"));

		// Row for each cap
		foreach (long cap in caps) {
			HTMLNode row = table.AddChild("tr");
			//ISPs are likely to list limits in GB instead of GiB, so display GB here.
			row.AddChild("td", JavaString.ValueOf(cap) +" GB");
			HTMLNode selectForm = helper.AddFormChild(row.AddChild("td"), ".", "limit");
			selectForm.AddChild("input",
			        new string[] { "type", "name", "value" },
			        new string[] { "hidden", "capTo", JavaString.ValueOf(cap)});
			selectForm.AddChild("input",
			        new string[] { "type", "value" },
			        new string[] { "submit", WizardL10n.L10n("bandwidthSelect")});
		}

		// Row for custom entry
		HTMLNode customForm = helper.AddFormChild(table.AddChild("tr"), ".", "custom-form");
		HTMLNode capInput = customForm.AddChild("td");
		capInput.AddChild("input",
			new string[]{"type", "name"},
			new string[]{"text", "capTo"});
		capInput.AddChild("#", " GB");
		customForm.AddChild("td").AddChild("input",
			new string[]{"type", "value"},
			new string[]{"submit", WizardL10n.L10n("bandwidthSelect")});

		// Back / next buttons
		HTMLNode backForm = helper.AddFormChild(infoBox, ".", "backForm");
		backForm.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "back", NodeL10n.GetBase().GetString("Toadlet.back")});
	}

	public virtual string PostStep(IHTTPRequest request)  {
		double GBPerMonth;
		long bytesPerMonth;
		// capTo is specified as floating point GB.
		string capTo = request.GetPartAsStringFailsafe("capTo", 4096);
		// Target for an error page.
		StringBuilder target = new StringBuilder(FirstTimeWizardToadlet.WIZARD_STEP.BANDWIDTH_MONTHLY.Name()).Append("&parseTarget=");
		try {
			GBPerMonth = JavaNum.ParseDouble(capTo);
			bytesPerMonth = JavaMath.Round(GBPerMonth * DatastoreUtil.oneGiB);
		} catch (FormatException e) {
			target.Append(URLEncoder.Encode(capTo, true));
			target.Append("&parseError=true");
			return target.ToString();
		}
		BandwidthLimit bandwidth = new BandwidthLimit(bytesPerMonth);

		try {
			SetBandwidthLimit(JavaString.ValueOf(bandwidth.downBytes), false);
			SetBandwidthLimit(JavaString.ValueOf(bandwidth.upBytes), true);
		} catch (InvalidConfigValueException e) {
			target.Append(URLEncoder.Encode(JavaString.ValueOf(GBPerMonth), true));
			target.Append("&tooLow=true");
			return target.ToString();
		}

		SetWizardComplete();

		return FirstTimeWizardToadlet.WIZARD_STEP.COMPLETE.Name();
	}
}
