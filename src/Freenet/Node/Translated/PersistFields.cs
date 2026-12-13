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
 * Handles fields that should be persisted, making them available through public properties.
 * Able to parse these fields from an HTTPRequest.
 */
public partial class PersistFields {

	public readonly FirstTimeWizardToadlet.WIZARD_PRESET preset;
	public readonly bool opennet;
	public readonly bool singleStep;

	/**
	 * @param request Parsed for persistence fields, checking parameters (GET) first, then parts (POST).
	 */
	public PersistFields(IHTTPRequest request) {
		this.preset = ParsePreset(request);
		this.opennet = ParseOpennet(request);
		this.singleStep = ParseSingleStep(request);
	}

	/**
	 * @param opennet Set manually
	 * @param request Parsed for remaining fields. (preset)
	 */
	public PersistFields(bool opennet, IHTTPRequest request) {
		this.preset = ParsePreset(request);
		this.opennet = opennet;
		this.singleStep = ParseSingleStep(request);
	}

	/**
	 * @param preset Set manually
	 * @param request Parsed for remaining fields. (opennet)
	 */
	public PersistFields(FirstTimeWizardToadlet.WIZARD_PRESET preset, IHTTPRequest request) {
		this.preset = preset;
		this.opennet = ParseOpennet(request);
		this.singleStep = ParseSingleStep(request);
	}

	private FirstTimeWizardToadlet.WIZARD_PRESET ParsePreset(IHTTPRequest request) {
		string presetRaw;
		FirstTimeWizardToadlet.WIZARD_PRESET preset;

		if (request.HasParameters()) {
			presetRaw = request.GetParam("preset");
		} else {
			presetRaw = request.GetPartAsStringFailsafe("preset", 4);
		}

		try {
			preset = FirstTimeWizardToadlet.WIZARD_PRESET.ValueOf(presetRaw);
		} catch (ArgumentException e) {
			preset = null;
		}

		return preset;
	}

	private bool ParseOpennet(IHTTPRequest request) {
		string opennetRaw;

		if (request.HasParameters()) {
			opennetRaw = request.GetParam("opennet", "false");
		} else {
			opennetRaw = request.GetPartAsStringFailsafe("opennet", 5);
		}

		return Fields.StringToBool(opennetRaw, false);
	}

	private bool ParseSingleStep(IHTTPRequest request) {
		string singleStepRaw;

		if (request.HasParameters()) {
			singleStepRaw = request.GetParam("singlestep", "false");
		} else {
			singleStepRaw = request.GetPartAsStringFailsafe("singlestep", 5);
		}

		return Fields.StringToBool(singleStepRaw, false);
	}

	public virtual bool IsUsingPreset() {
		return preset != null;
	}

	public virtual bool IsSingleStep() {
		return singleStep;
	}

	/**
	 * Appends any defined persistence fields to the given URL.
	 * @param baseURL The URL to append fields to.
	 * @return URL with persistence fields included.
	 */
	public virtual string AppendTo(string baseURL) {
		StringBuilder url = new StringBuilder(baseURL).Append("&opennet=").Append(opennet);
		if (IsUsingPreset()) {
			url.Append("&preset=").Append(preset);
		}
		if (IsSingleStep()) {
			url.Append("&singlestep=").Append(singleStep);
		}
		return url.ToString();
	}
}
