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
 * Utility class used by bandwidth steps to detect and set bandwidth, and set the wizard completion flag.
 */
public abstract partial class BandwidthManipulator {

	protected internal readonly NodeClientCore core;
	protected internal readonly Freenet.Config.Config config;

	public BandwidthManipulator(NodeClientCore core, Freenet.Config.Config config) {
		this.config = config;
		this.core = core;
	}

	/**
	 * Sets the selected limit type to the given limit.
	 * @param limit To parse limit from. Can include SI or IEC units, but not /s.
	 * @param setOutputLimit If true, output limit is set. If false, input limit is set.
	 * @throws freenet.config.InvalidConfigValueException If the value is negative, a number cannot be parsed from it, or the value is too low to be usable.
	 * @see freenet.node.Node#minimumBandwidth
	 */
	protected internal virtual void SetBandwidthLimit (string limit, bool setOutputLimit) {
		string limitType = setOutputLimit ? "outputBandwidthLimit" : "inputBandwidthLimit";
		try {
			config.JGet("node").JSet(limitType, limit);
			Logger.Normal(this, "The " + limitType + " has been set to " + limit);
		} catch (ConfigException e) {
			if (e is InvalidConfigValueException) {
				//Limit was not readable.
				throw (InvalidConfigValueException)e;
			}
			Logger.Error(this, "Should not happen, please report!" + e, e);
		}
	}

	/**
	 * Creates a titled infobox for a bandwidth setting error.
	 *
	 * @param parent Node to attach warning to.
	 * @param helper Helper to create infobox.
	 * @param message Message to display in the infobox body.
	 *
	 * @return infobox node with the message added.
	 */
	protected internal virtual HTMLNode ParseErrorBox(HTMLNode parent, PageHelper helper, string message) {
		HTMLNode infoBox = helper.GetInfobox("infobox-warning", WizardL10n.L10n("bandwidthErrorSettingTitle"),
		        parent, null, false);

		infoBox.AddChild("p", message);

		return infoBox;
	}

	protected internal virtual BandwidthLimit GetCurrentBandwidthLimitsOrNull() {
		if (!config.JGet("node").GetOption("outputBandwidthLimit").IsDefault()) {
			return new BandwidthLimit(core.GetNode().GetInputBandwidthLimit(), core.GetNode().GetOutputBandwidthLimit(), "bandwidthCurrent", false);
		}
		return null;
	}
	
	/**
	 * Attempts to detect upstream and downstream bandwidth limits.
	 * @return Upstream and downstream bandwidth in bytes per second.
	 * @throws PluginNotFoundException if the UPnP plugin is not loaded or done starting up.
	 * @throws IllegalValueException if a limit is unavailable or nonsensically low.
	 */
	public static BandwidthLimit DetectBandwidthLimits(IFredPluginBandwidthIndicator bwIndicator)
			{
		if (bwIndicator == null) {
			throw new PluginNotFoundException("The node does not have a bandwidthIndicator.");
		}

		int downstreamBits = bwIndicator.GetDownstreamMaxBitRate();
		int upstreamBits = bwIndicator.GetUpstramMaxBitRate();
		Logger.Normal(bwIndicator, "bandwidthIndicator reports downstream " + downstreamBits + " bits/s and upstream " + upstreamBits + " bits/s.");

		if (downstreamBits < 0 || upstreamBits < 0) {
			throw new IllegalValueException("Reported unavailable.");
		}

		//For readability, in bits.
		int KiB = 8192;

		if (downstreamBits < 8 * KiB) {
			throw new IllegalValueException("Detected downstream of " + downstreamBits + " bits/s is nonsensically slow, ignoring.");
		}

		if (upstreamBits < KiB) {
			throw new IllegalValueException("Detected upstream of " + upstreamBits + " bits/s is nonsensically slow, ignoring.");
		}

		int downstreamBytes = downstreamBits / 8;
		int upstreamBytes = upstreamBits / 8;

		return new BandwidthLimit(downstreamBytes, upstreamBytes, "bandwidthDetected", false);
	}

	protected internal virtual void SetWizardComplete() {
		//Set wizard completion flag
		try {
			config.JGet("fproxy").JSet("hasCompletedWizard", true);
			config.Store();
		} catch (ConfigException e) {
			//TODO: Is there anything that can reasonably be done about this? What kind of failures could occur?
			//TODO: Is logging and continuing a reasonable behavior?
			Logger.Error(this, e.Message, e);
		}
	}
}
