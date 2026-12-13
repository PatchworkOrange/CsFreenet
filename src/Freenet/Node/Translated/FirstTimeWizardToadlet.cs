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

namespace Freenet.Clients.Http;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * A first time wizard aimed to ease the configuration of the node.
 */
public partial class FirstTimeWizardToadlet : Toadlet {
	private readonly NodeClientCore core;
	private readonly JavaEnumMap<WIZARD_STEP, IStep> steps;
	private readonly MISC stepMISC;
	private readonly SECURITY_NETWORK stepSECURITY_NETWORK;
	private readonly SECURITY_PHYSICAL stepSECURITY_PHYSICAL;

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(FirstTimeWizardToadlet));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}

	public partial class WIZARD_STEP : JavaEnum<WIZARD_STEP> {
	public static readonly WIZARD_STEP WELCOME = new WIZARD_STEP(0, "WELCOME");
	public static readonly WIZARD_STEP BROWSER_WARNING = new WIZARD_STEP(1, "BROWSER_WARNING");
	public static readonly WIZARD_STEP MISC = new WIZARD_STEP(2, "MISC");
	public static readonly WIZARD_STEP OPENNET = new WIZARD_STEP(3, "OPENNET");
	public static readonly WIZARD_STEP SECURITY_NETWORK = new WIZARD_STEP(4, "SECURITY_NETWORK");
	public static readonly WIZARD_STEP SECURITY_PHYSICAL = new WIZARD_STEP(5, "SECURITY_PHYSICAL");
	public static readonly WIZARD_STEP NAME_SELECTION = new WIZARD_STEP(6, "NAME_SELECTION");
	public static readonly WIZARD_STEP DATASTORE_SIZE = new WIZARD_STEP(7, "DATASTORE_SIZE");
	public static readonly WIZARD_STEP BANDWIDTH = new WIZARD_STEP(8, "BANDWIDTH");
	public static readonly WIZARD_STEP BANDWIDTH_MONTHLY = new WIZARD_STEP(9, "BANDWIDTH_MONTHLY");
	public static readonly WIZARD_STEP BANDWIDTH_RATE = new WIZARD_STEP(10, "BANDWIDTH_RATE");
	public static readonly WIZARD_STEP COMPLETE = new WIZARD_STEP(11, "COMPLETE");

	internal WIZARD_STEP(int __ordinal, string __name) : base(__ordinal, __name) { }
}

	public partial class WIZARD_PRESET : JavaEnum<WIZARD_PRESET> {
	public static readonly WIZARD_PRESET LOW = new WIZARD_PRESET(0, "LOW");
	public static readonly WIZARD_PRESET HIGH = new WIZARD_PRESET(1, "HIGH");

	internal WIZARD_PRESET(int __ordinal, string __name) : base(__ordinal, __name) { }
}

	internal FirstTimeWizardToadlet(IHighLevelSimpleClient client, Freenet.Node.Node node, NodeClientCore core) : base(client) {
		this.core = core;
		Freenet.Config.Config config = node.GetConfig();

		AddWizardConfiguration(config);

		//Add step handlers that aren't set by presets
		steps = new JavaEnumMap<WIZARD_STEP, IStep>(typeof(WIZARD_STEP));
		steps.JPut(WIZARD_STEP.WELCOME, new WELCOME(config));
		steps.JPut(WIZARD_STEP.BROWSER_WARNING, new BROWSER_WARNING());
		steps.JPut(WIZARD_STEP.NAME_SELECTION, new NAME_SELECTION(config));
		steps.JPut(WIZARD_STEP.DATASTORE_SIZE, new DATASTORE_SIZE(core, config));
		steps.JPut(WIZARD_STEP.OPENNET, new OPENNET());
		steps.JPut(WIZARD_STEP.BANDWIDTH, new BANDWIDTH());
		steps.JPut(WIZARD_STEP.BANDWIDTH_MONTHLY, new BANDWIDTH_MONTHLY(core, config));
		steps.JPut(WIZARD_STEP.BANDWIDTH_RATE, new BANDWIDTH_RATE(core, config));

		//Add step handlers that are set by presets
		stepMISC = new MISC(core, config);
		steps.JPut(WIZARD_STEP.MISC, stepMISC);

		stepSECURITY_NETWORK = new SECURITY_NETWORK(core);
		steps.JPut(WIZARD_STEP.SECURITY_NETWORK, stepSECURITY_NETWORK);

		stepSECURITY_PHYSICAL = new SECURITY_PHYSICAL(core);
		steps.JPut(WIZARD_STEP.SECURITY_PHYSICAL, stepSECURITY_PHYSICAL);
	}

	public const string TOADLET_URL = "/wizard/";

	private void AddWizardConfiguration(Freenet.Config.Config configuration) {
		SubConfig wizardConfiguration = new SubConfig("firstTimeWizard", configuration);
		wizardConfiguration.Register("loadUPnPPlugin", true, 0, true, false, "FirstTimeWizardToadlet.loadUPnPPlugin", "FirstTimeWizardToadlet.loadUPnPPluginLong", CreateLoadUPnPPluginCallback());
		wizardConfiguration.Register("enableAutoUpdater", true, 1, true, false, "FirstTimeWizardToadlet.enableAutoUpdater", "FirstTimeWizardToadlet.enableAutoUpdaterLong", CreateEnableAutoUpdaterCallback());
		loadUPnPPlugin = wizardConfiguration.GetBoolean("loadUPnPPlugin");
		enableAutoUpdater = wizardConfiguration.GetBoolean("enableAutoUpdater");
		wizardConfiguration.FinishedInitialization();
	}

	private bool loadUPnPPlugin;

	private BooleanCallback CreateLoadUPnPPluginCallback() {
		return new BooleanCallback_Anon1(this);
	}

	private bool enableAutoUpdater;

	private BooleanCallback CreateEnableAutoUpdaterCallback() {
		return new BooleanCallback_Anon2(this);
	}

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest request, IToadletContext ctx) {
        if(!ctx.CheckFullAccess(this))
            return;

		//Read the current step from the URL parameter, defaulting to the welcome page if unset or invalid..
		WIZARD_STEP currentStep;
		try {
			currentStep = WIZARD_STEP.ValueOf(request.GetParam("step", WIZARD_STEP.WELCOME.ToString()));
		} catch (ArgumentException e) {
			currentStep = WIZARD_STEP.WELCOME;
		}

		PersistFields persistFields = new PersistFields(request);

		//Skip the browser warning page if using Chrome in incognito mode
		if (currentStep == WIZARD_STEP.BROWSER_WARNING &&
				request.IsChrome() && request.IsIncognito()) {
			base.WriteTemporaryRedirect(ctx, "Skipping unneeded warning",
			        persistFields.AppendTo(TOADLET_URL+"?step=MISC"));
			return;
		} else if (currentStep == WIZARD_STEP.MISC && persistFields.IsUsingPreset()) {
			/*If using a preset, skip the miscellaneous page as both high and low security set those settings.
			 * This overrides the persistence fields.*/
			StringBuilder redirectBase = new StringBuilder(TOADLET_URL+"?step=");
			if (persistFields.preset == WIZARD_PRESET.HIGH) {
				redirectBase.Append("SECURITY_NETWORK&preset=HIGH&confirm=true&opennet=false&security-levels.networkThreatLevel=HIGH");
			} else /*if (persistFields.preset == WIZARD_PRESET.LOW)*/ {
				redirectBase.Append("DATASTORE_SIZE&preset=LOW&opennet=true");
			}
			//addPersistFields() is not used here because the fields are overridden.
			base.WriteTemporaryRedirect(ctx, "Skipping to next necessary step", redirectBase.ToString());
			return;
		} else if (currentStep == WIZARD_STEP.SECURITY_NETWORK && !request.IsParameterSet("opennet")) {
			//If opennet isn't defined when attempting to set network security level, ask again.
			base.WriteTemporaryRedirect(ctx, "Need opennet choice",
			        persistFields.AppendTo(TOADLET_URL+"?step=OPENNET"));
			return;
		} else if (currentStep == WIZARD_STEP.NAME_SELECTION && core.GetNode().IsOpennetEnabled()) {
			//Skip node name selection if not in darknet mode.
			base.WriteTemporaryRedirect(ctx, "Skip name selection",
			        persistFields.AppendTo(StepURL(WIZARD_STEP.DATASTORE_SIZE.Name())));
			return;
		} else if (currentStep == WIZARD_STEP.COMPLETE) {
			base.WriteTemporaryRedirect(ctx, "Wizard complete", WelcomeToadlet.PATH);
			return;
		}

		IStep getStep = steps.JGet(currentStep);
		PageHelper helper = new PageHelper(ctx, persistFields, currentStep);
		getStep.GetStep(request, helper);
		WriteHTMLReply(ctx, 200, "OK", helper.Generate());
	}

	/**
	 * @return whether wizard steps should log minor events.
	 */
	public static bool ShouldLogMinor() {
		return logMINOR;
	}

	public virtual void HandleMethodPOST(JavaURI uri, IHTTPRequest request, IToadletContext ctx) {
        if(!ctx.CheckFullAccess(this))
            return;

		WIZARD_STEP currentStep;
		try {
			//Attempt to parse the current step, defaulting to WELCOME if unspecified or invalid.
			string currentValue = request.GetPartAsStringFailsafe("step", 20);
			currentStep = currentValue.JIsEmpty() ? WIZARD_STEP.WELCOME : WIZARD_STEP.ValueOf(currentValue);
		} catch (ArgumentException e) {
			//Failed to parse enum value, default to welcome.
			//TODO: Should this be an error page instead?
			currentStep = WIZARD_STEP.WELCOME;
		}

		PersistFields persistFields = new PersistFields(request);
		string redirectTarget;

		if (currentStep.JEquals(WIZARD_STEP.WELCOME) &&
		        (request.IsPartSet("presetLow") || request.IsPartSet("presetHigh") || request.IsPartSet("presetNone"))) {

			/*Apply presets and UPnP is enabled first to allow it time to load (and thus enable
			  autodetection) before hitting the bandwidth page. This also effectively sets the preset field.*/
			StringBuilder redirectTo = new StringBuilder(TOADLET_URL+"?step=BROWSER_WARNING&incognito=");
			redirectTo.Append(request.GetPartAsStringFailsafe("incognito", 5));

			//Translate button name to preset value on the query string.
			if (request.IsPartSet("presetLow")) {
				//Low security preset
				stepMISC.SetUPnP(loadUPnPPlugin);
				stepMISC.SetAutoUpdate(enableAutoUpdater);
				redirectTo.Append("&preset=LOW&opennet=true");
				stepSECURITY_NETWORK.SetThreatLevel(SecurityLevels.NETWORK_THREAT_LEVEL.LOW);
				stepSECURITY_PHYSICAL.SetThreatLevel(SecurityLevels.PHYSICAL_THREAT_LEVEL.NORMAL,
				        stepSECURITY_PHYSICAL.GetCurrentLevel());
			} else if (request.IsPartSet("presetHigh")) {
				//High security preset
				stepMISC.SetUPnP(loadUPnPPlugin);
				stepMISC.SetAutoUpdate(enableAutoUpdater);
				redirectTo.Append("&preset=HIGH&opennet=false");
			}

			base.WriteTemporaryRedirect(ctx, "Wizard set preset", redirectTo.ToString());
			return;
		} else if (request.IsPartSet("back")) {
			//User chose back, return to previous page, or cancel if single step.
			if (request.IsPartSet("singlestep")) {
				redirectTarget = WIZARD_STEP.COMPLETE.Name();
			} else {
				redirectTarget = GetPreviousStep(currentStep, persistFields.preset).Name();
			}
		} else {
			try {
				redirectTarget = steps.JGet(currentStep).PostStep(request);
				//Go to complete rather than go to next if single step.
				if (request.IsPartSet("singlestep") && !redirectTarget.JStartsWith(currentStep.Name())) {
					redirectTarget = WIZARD_STEP.COMPLETE.Name();
				}

				//Opennet step can change the persisted value for opennet.
				if (currentStep == WIZARD_STEP.OPENNET) {
					try {
						IHTTPRequest newRequest = new HTTPRequestImpl(new JavaURI(
						        StepURL(redirectTarget)), "GET");
						//Only continue if a value for opennet has been selected.
						if (newRequest.IsPartSet("opennet")) {
							redirectTarget = WIZARD_STEP.SECURITY_NETWORK.Name();
							persistFields = new PersistFields(persistFields.preset, newRequest);
						}
					} catch (URISyntaxException e) {
						Logger.Error(this, "Unexpected invalid query string from OPENNET step! "+e, e);
						redirectTarget = WIZARD_STEP.WELCOME.Name();
					}
				}
			} catch (IOException e) {
				string title;
				if (e.Message.JEquals("cantWriteNewMasterKeysFile")) {
					//Recognized as being unable to write to the master keys file.
					title = NodeL10n.GetBase().GetString("SecurityLevels.cantWriteNewMasterKeysFileTitle");
				} else {
					//Some other error.
					title = NodeL10n.GetBase().GetString("Toadlet.internalErrorPleaseReport");
				}

				//Very loud error message, with descriptive title and header if possible.
				StringBuilder msg = new StringBuilder("<html><head><title>").Append(title).
				        Append("</title></head><body><h1>").Append(title).Append("</h1><pre>");

				//Print stack trace.
				StringWriter sw = new StringWriter();
				PrintWriter pw = new PrintWriter(sw);
				e.PrintStackTrace(pw);
				pw.Flush();
				msg.Append(sw.ToString()).Append("</pre>");

				//Include internal exception if one exists.
				Exception @internal = e.GetCause();
				if (@internal != null) {
					msg.Append("<h1>").
					        Append(NodeL10n.GetBase().GetString("Toadlet.internalErrorPleaseReport")).
					        Append("</h1>").Append("<pre>");

					sw = new StringWriter();
					pw = new PrintWriter(sw);
					@internal.PrintStackTrace(pw);
					pw.Flush();
					msg.Append(sw.ToString()).Append("</pre>");
				}
				msg.Append("</body></html>");
				WriteHTMLReply(ctx, 500, "Internal Error", msg.ToString());
				return;
			}
		}
		base.WriteTemporaryRedirect(ctx, "Wizard redirect", StepURL(persistFields.AppendTo(redirectTarget)));
	}

	private string StepURL(string step) {
		return TOADLET_URL+"?step="+step;
	}

	//FIXME: There really has to be a better way to find the previous step, but with an enum there's no decrement.
	//FIXME: Would a set work better than an enum?
	public static WIZARD_STEP GetPreviousStep(WIZARD_STEP currentStep, WIZARD_PRESET preset) {

		//Might be obvious, but still: No breaks needed in cases because their only contents are returns.

		//First pages for the presets
		if (preset == WIZARD_PRESET.HIGH) {
			switch (currentStep) {
				case var _ when currentStep == Freenet.Clients.Http.FirstTimeWizardToadlet.WIZARD_STEP.SECURITY_NETWORK:
				case var _ when currentStep == Freenet.Clients.Http.FirstTimeWizardToadlet.WIZARD_STEP.SECURITY_PHYSICAL:
					//Go back to the beginning from the warning or the physical security page.
					return WIZARD_STEP.WELCOME;
				default:
					//do nothing
			 break; }
		} else  if (preset == WIZARD_PRESET.LOW) {
			switch (currentStep) {
				case var _ when currentStep == Freenet.Clients.Http.FirstTimeWizardToadlet.WIZARD_STEP.DATASTORE_SIZE:
					//Go back to the beginning from the datastore page.
					return WIZARD_STEP.WELCOME;
				default:
					//do nothing
			 break; }
		}

		//Otherwise normal order.
		switch (currentStep) {
			case var _ when currentStep == Freenet.Clients.Http.FirstTimeWizardToadlet.WIZARD_STEP.MISC:
			case var _ when currentStep == Freenet.Clients.Http.FirstTimeWizardToadlet.WIZARD_STEP.BROWSER_WARNING:
				return WIZARD_STEP.WELCOME;
			case var _ when currentStep == Freenet.Clients.Http.FirstTimeWizardToadlet.WIZARD_STEP.OPENNET:
				return WIZARD_STEP.MISC;
			case var _ when currentStep == Freenet.Clients.Http.FirstTimeWizardToadlet.WIZARD_STEP.SECURITY_NETWORK:
				return WIZARD_STEP.OPENNET;
			case var _ when currentStep == Freenet.Clients.Http.FirstTimeWizardToadlet.WIZARD_STEP.SECURITY_PHYSICAL:
				return WIZARD_STEP.SECURITY_NETWORK;
			case var _ when currentStep == Freenet.Clients.Http.FirstTimeWizardToadlet.WIZARD_STEP.NAME_SELECTION:
				return WIZARD_STEP.SECURITY_PHYSICAL;
			case var _ when currentStep == Freenet.Clients.Http.FirstTimeWizardToadlet.WIZARD_STEP.DATASTORE_SIZE:
				return WIZARD_STEP.NAME_SELECTION;
			case var _ when currentStep == Freenet.Clients.Http.FirstTimeWizardToadlet.WIZARD_STEP.BANDWIDTH:
				return WIZARD_STEP.DATASTORE_SIZE;
			case var _ when currentStep == Freenet.Clients.Http.FirstTimeWizardToadlet.WIZARD_STEP.BANDWIDTH_MONTHLY:
			case var _ when currentStep == Freenet.Clients.Http.FirstTimeWizardToadlet.WIZARD_STEP.BANDWIDTH_RATE:
				return WIZARD_STEP.BANDWIDTH;
			default:
				//do nothing
		 break; }

		//Should be matched by this point, unknown step.
		return WIZARD_STEP.WELCOME;
	}

	public override string Path() {
		return TOADLET_URL;
	}

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}

	public partial class BooleanCallback_Anon1 : BooleanCallback {
	internal FirstTimeWizardToadlet outer;

		internal BooleanCallback_Anon1(FirstTimeWizardToadlet outer) : base() { this.outer = outer; }

			public override bool Get() {
				return outer.loadUPnPPlugin;
			}

			public override void Set(bool value) {
				outer.loadUPnPPlugin = value;
			}
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon2 : BooleanCallback {
	internal FirstTimeWizardToadlet outer;

		internal BooleanCallback_Anon2(FirstTimeWizardToadlet outer) : base() { this.outer = outer; }

			public override bool Get() {
				return outer.enableAutoUpdater;
			}

			public override void Set(bool value) {
				outer.enableAutoUpdater = value;
			}
		
		public bool JGet() => Get();
}
}
