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
 * Allows the user to set bandwidth limits with an emphasis on limiting to certain download and upload rates.
 */
public partial class BANDWIDTH_RATE : BandwidthManipulator, IStep {

	private readonly BandwidthLimit[] limits;

	public BANDWIDTH_RATE(NodeClientCore core, Freenet.Config.Config config) : base(core, config) {
		int KiB = 1024;
		limits = new BandwidthLimit[] {
				// FIXME feedback on typical real world ratios on slow connections would be helpful.
				
//				// Dial-up
//				// 57.6/33.6; call it 4KB/sec each way
//				new BandwidthLimit(4*KiB, 4*KiB, "bandwidthConnectionDialUp"),
//				// 128kbps symmetrical = 16KB/sec each way, take half so 8KB/sec each way
//				new BandwidthLimit(8*KiB, 8*KiB, "bandwidthConnectionISDN"),
//				// 256kbps/64kbps developing world broadband
//				new BandwidthLimit(16*KiB, 4*KiB, "bandwidthConnectionSlow256"),
//				// 512kbps/128kbps very slow broadband
//				new BandwidthLimit(32*KiB, 8*KiB, "bandwidthConnectionSlow512"),
//				// 1Mbps/128kbps
//				new BandwidthLimit(64*KiB, 8*KiB, "bandwidthConnection1M"),
//				// 2Mbps/128kbps (slow often => poor ratios)
//				new BandwidthLimit(128*KiB, 8*KiB, "bandwidthConnection2M"),
				// 6Mbps/256kbps - 6Mbps is common in parts of china, as well as being the real value in lots of DSL areas
				new BandwidthLimit(384*KiB, 16*KiB, "bandwidthConnection6M", false),
				// 8Mbps/512kbps - UK DSL1 is either 448k up or 832k up
				new BandwidthLimit(512*KiB, 32*KiB, "bandwidthConnection8M", false),
				// 12Mbps/1Mbps - typical DSL2
				new BandwidthLimit(768*KiB, 64*KiB, "bandwidthConnection12M", false),
				// Typical DSL as of 2024
				new BandwidthLimit(768*KiB, 160*KiB, "bandwidthConnectionHalfVDSL", true),
				// 20Mbps/5Mbps - Slow end of VDSL
				new BandwidthLimit(1280*KiB, 320*KiB, "bandwidthConnectionVDSL", false),
				// 100Mbps fibre etc
				new BandwidthLimit(2048*KiB, 2048*KiB, "bandwidthConnection100M", false)
		};
	}

	public virtual void GetStep(IHTTPRequest request, PageHelper helper) {
		HTMLNode contentNode = helper.GetPageContent(WizardL10n.L10n("bandwidthLimit"));
		
		HTMLNode formNode = helper.AddFormChild(contentNode, ".", "limit");

		if (request.IsParameterSet("parseError")) {
			ParseErrorBox(contentNode, helper, request.GetParam("parseTarget"));
		}

		HTMLNode infoBox = helper.GetInfobox("infobox-normal", WizardL10n.L10n("bandwidthLimitRateTitle"),
		        formNode, null, false);
		NodeL10n.GetBase().AddL10nSubstitution(infoBox, "FirstTimeWizardToadlet.bandwidthLimitRate",
		        new string[] { "bold", "coreSettings" }, new HTMLNode[] { HTMLNode.STRONG, 
		                new HTMLNode("#", NodeL10n.GetBase().GetString("ConfigToadlet.node"))});

		//Table header
		HTMLNode table = infoBox.AddChild("table");
		HTMLNode headerRow = table.AddChild("tr");
		headerRow.AddChild("th", WizardL10n.L10n("bandwidthConnectionHeader"));
		headerRow.AddChild("th", WizardL10n.L10n("bandwidthDownloadHeader"));
		headerRow.AddChild("th", WizardL10n.L10n("bandwidthUploadHeader"));
		headerRow.AddChild("th", WizardL10n.L10n("bandwidthSelect"));

		bool addedDefault = false;

		try {
			BandwidthLimit detected = DetectBandwidthLimits(core.GetNode().GetIpDetector().GetBandwidthIndicator());

			//Detected limits reasonable; add half of both as recommended option.
			BandwidthLimit usable = new BandwidthLimit(detected.downBytes/2, detected.upBytes/2, "bandwidthDetected", true);
			AddLimitRow(table, helper, usable, true, true);
			addedDefault = true;
		} catch (Exception e) when (e is PluginNotFoundException || e is IllegalValueException) {
			Logger.Normal(this, e.Message, e);
		}

		BandwidthLimit current = GetCurrentBandwidthLimitsOrNull();
		if(current != null) {
			AddLimitRow(table, helper, current, false, !addedDefault);
			addedDefault = true;
		}
		
		foreach (BandwidthLimit limit in limits) {
			AddLimitRow(table, helper, limit, false, !addedDefault);
		}

		//Add custom option.
		HTMLNode customForm = table.AddChild("tr");
		customForm.AddChild("td", WizardL10n.L10n("bandwidthCustom"));
		customForm.AddChild("td").AddChild("input",
		        new string[] { "type", "name" },
		        new string[] { "text", "customDown" });
		customForm.AddChild("td").AddChild("input",
		        new string[] { "type", "name" },
		        new string[] { "text", "customUp" });
		// This is valid if it's filled in. So don't show the selector.
		// FIXME javascript to auto-select it?
//		customForm.addChild("td").addChild("input",
//				new String[] { "type", "name", "value" },
//				new String[] { "radio", "bandwidth", "custom" });

		infoBox.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "back", NodeL10n.GetBase().GetString("Toadlet.back")});
		infoBox.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "next", NodeL10n.GetBase().GetString("Toadlet.next")});
	}

	public virtual string PostStep(IHTTPRequest request)  {

		string limitSelected = request.GetPartAsStringFailsafe("bandwidth", 100);

		string down = request.GetPartAsStringFailsafe("customDown", 20);
		string up = request.GetPartAsStringFailsafe("customUp", 20);

		// Try to parse custom limit first.
		if(!down.JIsEmpty() && !up.JIsEmpty()) {
			string failedLimits = AttemptSet(up, down);

			if (!failedLimits.JIsEmpty()) {
				//Some at least one limit failed to parse.
				return "BANDWIDTH_RATE&parseError=true&parseTarget="+
				        URLEncoder.Encode(failedLimits, true);
			}

			//Success
			SetWizardComplete();
			return FirstTimeWizardToadlet.WIZARD_STEP.COMPLETE.Name();
		}

		if(!limitSelected.JIsEmpty()) {
			int x = limitSelected.JIndexOf('/');
			if(x != -1) {
				string downString = limitSelected.JSubstring(0, x);
				string upString = limitSelected.JSubstring(x+1);
				//Pre-defined limit selected.
				string preset = AttemptSet(upString, downString);
				if(!preset.JIsEmpty()) {
					//Error parsing predefined limit.
					//This should not happen, as there are no units to confound the parser.
					Logger.Error(this, "Failed to parse pre-defined limit! Please report.");
					return FirstTimeWizardToadlet.WIZARD_STEP.BANDWIDTH_RATE+"&parseError=true&parseTarget="+
							URLEncoder.Encode(preset, true);
				}
			}
		} else {
			Logger.Error(this, "No bandwidth limit set!");
			return FirstTimeWizardToadlet.WIZARD_STEP.BANDWIDTH_RATE.Name();
		}
		
		SetWizardComplete();
		return FirstTimeWizardToadlet.WIZARD_STEP.COMPLETE.Name();
	}

	/**
	 * Attempts to set bandwidth limits.
	 * @param up output limit
	 * @param down input limit
	 * @return a space-separated string of the messages from any exceptions thrown when setting limits. If both are successful, an empty string.
	 */
	private string AttemptSet(string up, string down) {
		string failedLimits = "";
		try {
			SetBandwidthLimit(down, false);
		} catch (InvalidConfigValueException e) {
			failedLimits = e.Message;
		}
		try {
			SetBandwidthLimit(up, true);
		} catch (InvalidConfigValueException e) {
			if (!failedLimits.JIsEmpty()) failedLimits += ' ';
			failedLimits += e.Message;
		}
		return failedLimits;
	}

	/**
	 * Adds a row to the table for the given limit. Adds download limit, upload limit, and selection button.
	 * @param table Table to add a row to.
	 * @param helper To make a form for the button and hidden fields.
	 * @param limit Limit to display.
	 * @param recommended Whether to mark the limit with (Recommended) next to the select button.
	 */
	private void AddLimitRow(HTMLNode table, PageHelper helper, BandwidthLimit limit, bool recommended, bool useMaybeDefault) {
		HTMLNode row = table.AddChild("tr");
		row.AddChild("td", WizardL10n.L10n(limit.descriptionKey));
		string downColumn = SizeUtil.FormatSize(limit.downBytes)+WizardL10n.L10n("bandwidthPerSecond");
		if(limit.downBytes >= 32*1024) {
			downColumn += " (= ";
			if(limit.downBytes < 256*1024)
				downColumn += new DecimalFormat("0.0").Format(((double)((limit.downBytes*8)))/(1024*1024));
			else
				downColumn += ((limit.downBytes*8)/(1024*1024));
			downColumn+="Mbps)";
		}
		row.AddChild("td", downColumn);
		row.AddChild("td", SizeUtil.FormatSize(limit.upBytes)+WizardL10n.L10n("bandwidthPerSecond"));

		HTMLNode buttonCell = row.AddChild("td");
		
		HTMLNode radio = 
			buttonCell.AddChild("input",
					new string[] { "type", "name", "value" },
					new string[] { "radio", "bandwidth", limit.downBytes+"/"+limit.upBytes });
		if(recommended || (useMaybeDefault && limit.maybeDefault))
			radio.AddAttribute("checked", "checked");
		if (recommended) {
			buttonCell.AddChild("#", WizardL10n.L10n("autodetectedSuggestedLimit"));
		}
	}
}
