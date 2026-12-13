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
 * Node Configuration Toadlet. Accessible from <code>http://.../config/</code>.
 */
// FIXME: add logging, comments
public partial class ConfigToadlet : Toadlet, ILinkEnabledCallback {
	// If a setting has to be more than a meg, something is seriously wrong!
	private static readonly int MAX_PARAM_VALUE_SIZE = 1024 * 1024;
	private string directoryBrowserPath;
	private readonly SubConfig subConfig;
	private readonly Freenet.Config.Config config;
	private readonly NodeClientCore core;
	private readonly Freenet.Node.Node node;
	/** plugin is always null except when this ConfigToadlet serves a plugin */
	private readonly IFredPluginConfigurable plugin;
	private bool needRestart;
	private NeedRestartUserAlert needRestartUserAlert;

	/**
	 * Prompt for node restart
	 */
	public partial class NeedRestartUserAlert : AbstractUserAlert {
	internal ConfigToadlet outer;

		internal readonly string formPassword;
		
		public NeedRestartUserAlert(ConfigToadlet outer, string formPassword) { this.outer = outer;
			this.formPassword = formPassword;
		}
		
		public override string GetTitle() {
			return L10n("needRestartTitle");
		}

		public override string GetText() {
			return GetHTMLText().ToString();
		}

		public override string GetShortText() {
			return L10n("needRestartShort");
		}

		public override HTMLNode GetHTMLText() {
			HTMLNode alertNode = new HTMLNode("div");
			alertNode.AddChild("#", L10n("needRestart"));

			if (outer.node.IsUsingWrapper()) {
				alertNode.AddChild("br");
				HTMLNode restartForm = alertNode.AddChild(
						"form",
						new string[] { "action", "method", "enctype", "id",
								"accept-charset" },
						new string[] { "/", "post", "multipart/form-data",
								"restartForm", "utf-8" }).AddChild("div");
				restartForm.AddChild("input", new string[] { "type", "name",
						"value" }, new string[] { "hidden", "formPassword",
						formPassword });
				restartForm.AddChild("div");
				restartForm.AddChild("input",//
						new string[] { "type", "name" },//
						new string[] { "hidden", "restart" });
				restartForm.AddChild("input", //
						new string[] { "type", "name", "value" },//
						new string[] { "submit", "restart2",
								L10n("restartNode") });
			}

			return alertNode;
		}

		public override short GetPriorityClass() {
			return IUserAlert.WARNING;
		}

		public override bool IsValid() {
			return outer.needRestart;
		}

		public override bool UserCanDismiss() {
			return false;
		}
	}

	/**
	 * Describes which UI element should be used to present an option.
	 */
	public partial class OptionType : JavaEnum<OptionType> {
	public static readonly OptionType DROP_DOWN = new OptionType(0, "DROP_DOWN", "dropdown");
	public static readonly OptionType BOOLEAN = new OptionType(1, "BOOLEAN", "boolean");
	public static readonly OptionType DIRECTORY = new OptionType(2, "DIRECTORY", "directory");
	public static readonly OptionType TEXT = new OptionType(3, "TEXT", "text");
	public static readonly OptionType TEXT_READ_ONLY = new OptionType(4, "TEXT_READ_ONLY", "text readonly");


		/**
		 * A CSS class descriptor for this option type.
		 */
		public readonly string cssClass;

		internal OptionType(int __ordinal, string __name, string cssClass) : base(__ordinal, __name) {
			this.cssClass = cssClass;
		}
	}

	public ConfigToadlet(string directoryBrowserPath,
			IHighLevelSimpleClient client, Freenet.Config.Config conf, SubConfig subConfig,
			Freenet.Node.Node node, NodeClientCore core) : this(directoryBrowserPath, client, conf, subConfig, node, core, null) {
	}

	public ConfigToadlet(IHighLevelSimpleClient client, Freenet.Config.Config conf,
			SubConfig subConfig, Freenet.Node.Node node, NodeClientCore core) : this(client, conf, subConfig, node, core, null) {
	}

	public ConfigToadlet(string directoryBrowserPath,
			IHighLevelSimpleClient client, Freenet.Config.Config conf, SubConfig subConfig,
			Freenet.Node.Node node, NodeClientCore core, IFredPluginConfigurable plugin) : this(client, conf, subConfig, node, core, plugin) {
		this.directoryBrowserPath = directoryBrowserPath;
	}

	public ConfigToadlet(IHighLevelSimpleClient client, Freenet.Config.Config conf,
			SubConfig subConfig, Freenet.Node.Node node, NodeClientCore core,
			IFredPluginConfigurable plugin) : base(client) { this.needRestart = false;
		config = conf;
		this.core = core;
		this.node = node;
		this.subConfig = subConfig;
		this.plugin = plugin;
		this.directoryBrowserPath = "/unset-browser-path/";
	}

	public virtual void HandleMethodPOST(JavaURI uri, IHTTPRequest request,
			IToadletContext ctx) {
	    
        if(!ctx.CheckFullAccess(this))
            return;

		// User requested reset to defaults, so present confirmation page.
		if (request.IsPartSet("confirm-reset-to-defaults")) {
			PageNode page = ctx.GetPageMaker().GetPageNode(
					L10n("confirmResetTitle"), ctx);
			HTMLNode contentNode = page.GetContentNode();

			HTMLNode content = ctx.GetPageMaker().GetInfobox("infobox-warning",
					L10n("confirmResetTitle"), contentNode, "reset-confirm",
					true);
			content.AddChild("#", L10n("confirmReset"));

			HTMLNode formNode = ctx.AddFormChild(content, Path(), "yes-button");
			string subconfig = request.GetPartAsStringFailsafe("subconfig",
					MAX_PARAM_VALUE_SIZE);
			formNode.AddChild("input",
					new string[] { "type", "name", "value" }, new string[] {
							"hidden", "subconfig", subconfig });

			// Persist visible fields so that they are reset to default or
			// unsaved changes are persisted.
			foreach (string part in request.GetParts()) {
				if (part.JStartsWith(subconfig)) {
					formNode.AddChild(
							"input",
							new string[] { "type", "name", "value" },
							new string[] {
									"hidden",
									part,
									request.GetPartAsStringFailsafe(part,
											MAX_PARAM_VALUE_SIZE) });
				}
			}

			formNode.AddChild("input",
					new string[] { "type", "name", "value" }, new string[] {
							"submit", "reset-to-defaults",
							NodeL10n.GetBase().GetString("Toadlet.yes") });

			formNode.AddChild("input",
					new string[] { "type", "name", "value" }, new string[] {
							"submit", "decline-default-reset",
							NodeL10n.GetBase().GetString("Toadlet.no") });
			WriteHTMLReply(ctx, 200, "OK", page.Generate());
			return;
		}

		// Returning from directory selector with a selection or declining
		// resetting settings to defaults.
		// Re-render config page with any changes made in the selector and/or
		// persisting values changed but
		// not applied.
		if (request.IsPartSet(LocalFileBrowserToadlet.selectDir)
				|| request.IsPartSet("decline-default-reset")) {
			HandleMethodGET(uri, request, ctx);
			return;
		}

		// Entering directory selector from config page.
		// This would be two loops if it checked for a redirect
		// (key.startsWith("select-directory.")) before
		// constructing params string. It always constructs it, then redirects
		// if it turns out to be needed.
		bool directorySelector = false;
		StringBuilder paramsBuilder = new StringBuilder();
		paramsBuilder.Append('?');
		string value;
		foreach (string key in request.GetParts()) {
			// Prepare parts for page selection redirect:
			// Extract option and put into "select-for"; preserve others.
			value = request.GetPartAsStringFailsafe(key, MAX_PARAM_VALUE_SIZE);
			if (key.JStartsWith("select-directory.")) {
				paramsBuilder
					.Append("select-for=")
					.Append(URLEncoder.Encode(key.JSubstring("select-directory.".Length), true))
					.Append('&');
				directorySelector = true;
			} else {
				paramsBuilder.Append(URLEncoder.Encode(key, true)).Append('=')
					.Append(URLEncoder.Encode(value, true)).Append('&');
			}
		}
		string @params = paramsBuilder.ToString();
		if (directorySelector) {
			// params ends in &. Download directory browser starts in default
			// download directory.
			MultiValueTable<string, string> headers = MultiValueTable.From(
				"Location",
				directoryBrowserPath + @params + "path=" + core.GetDownloadsDir().GetAbsolutePath()
			);
			ctx.SendReplyHeaders(302, "Found", headers, null, 0);
			return;
		}

		StringBuilder errbuf = new StringBuilder();
		bool logMINOR = Logger.ShouldLog(LogLevel.MINOR, this);

		string prefix = request.GetPartAsStringFailsafe("subconfig",
				MAX_PARAM_VALUE_SIZE);
		if (logMINOR) {
			Logger.Minor(this, "Current config prefix is " + prefix);
		}
		bool resetToDefault = request.IsPartSet("reset-to-defaults");
		if (resetToDefault && logMINOR) {
			Logger.Minor(this, "Resetting to defaults");
		}

		foreach (Option o in config.JGet(prefix).GetOptions()) {
			string configName = o.GetName();
			if (logMINOR) {
				Logger.Minor(this, "Checking option " + prefix + '.'
						+ configName);
			}

			// This ignores unrecognized parameters.
			if (request.IsPartSet(prefix + '.' + configName)) {
				// Current subconfig is to be reset to default.
				if (resetToDefault) {
					// Disallow resetting fproxy port number to default as it
					// might break the link to start fproxy on the system tray,
					// shortcuts etc.
					if (prefix.JEquals("fproxy") && configName.JEquals("port"))
						continue;
					value = o.GetDefault();
				} else {
					value = request.GetPartAsStringFailsafe(prefix + '.'
							+ configName, MAX_PARAM_VALUE_SIZE);
				}

				if (!(o.GetValueDisplayString().JEquals(value))) {

					if (logMINOR) {
						Logger.Minor(this, "Changing " + prefix + '.'
								+ configName + " to " + value);
					}

					try {
						o.SetValue(value);
					} catch (InvalidConfigValueException e) {
						errbuf.Append(o.GetName()).Append(' ')
								.Append(e.Message).Append('\n');
					} catch (NodeNeedRestartException e) {
						needRestart = true;
					} catch (Exception e) {
						errbuf.Append(o.GetName()).Append(' ').Append(e)
								.Append('\n');
						Logger.Error(this, "Caught " + e, e);
					}
				} else if (logMINOR) {
					Logger.Minor(this, prefix + '.' + configName
							+ " not changed");
				}
			}
		}

		// Wrapper params
		string wrapperConfigName = "wrapper.java.maxmemory";
		if (request.IsPartSet(wrapperConfigName)) {
			value = request.GetPartAsStringFailsafe(wrapperConfigName,
					MAX_PARAM_VALUE_SIZE);
			if (!WrapperConfig.GetWrapperProperty(wrapperConfigName).JEquals(
					value)) {
				if (logMINOR) {
					Logger.Minor(this, "Setting " + wrapperConfigName + " to "
							+ value);
				}
				WrapperConfig.SetWrapperProperty(wrapperConfigName, value);
			}
		}

		config.Store();

		PageNode page_1 = ctx.GetPageMaker().GetPageNode(L10n("appliedTitle"),
				ctx);
		HTMLNode contentNode_1 = page_1.GetContentNode();

		if (errbuf.Length == 0) {
			HTMLNode content = ctx.GetPageMaker().GetInfobox("infobox-success",
					L10n("appliedTitle"), contentNode_1, "configuration-applied",
					true);
			content.AddChild("#", L10n("appliedSuccess"));

			if (needRestart) {
				content.AddChild("br");
				content.AddChild("#", L10n("needRestart"));

				if (node.IsUsingWrapper()) {
					content.AddChild("br");
					HTMLNode restartForm = ctx.AddFormChild(content, "/",
							"restartForm");
					restartForm.AddChild("input",//
							new string[] { "type", "name" },//
							new string[] { "hidden", "restart" });
					restartForm.AddChild("input", //
							new string[] { "type", "name", "value" },//
							new string[] { "submit", "restart2",//
									L10n("restartNode") });
				}

				if (needRestartUserAlert == null) {
					needRestartUserAlert = new NeedRestartUserAlert(this, ctx.GetFormPassword());
					ctx.GetAlertManager().Register(needRestartUserAlert);
				}
			}
		} else {
			HTMLNode content = ctx
					.GetPageMaker()
					.GetInfobox("infobox-error", L10n("appliedFailureTitle"),
							contentNode_1, "configuration-error", true)
					.AddChild("div", "class", "infobox-content");
			content.AddChild("#", L10n("appliedFailureExceptions"));
			content.AddChild("br");
			content.AddChild("#", errbuf.ToString());
		}

		HTMLNode content_1 = ctx.GetPageMaker().GetInfobox("infobox-normal",
				L10n("possibilitiesTitle"), contentNode_1,
				"configuration-possibilities", false);
		content_1.AddChild("a", new string[] { "href", "title" }, new string[] {
				Path(), L10n("shortTitle") }, L10n("returnToNodeConfig"));
		content_1.AddChild("br");
		AddHomepageLink(content_1);

		WriteHTMLReply(ctx, 200, "OK", page_1.Generate());

	}

	private static string L10n(string @string) {
		return NodeL10n.GetBase().GetString("ConfigToadlet." + @string);
	}

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest req, IToadletContext ctx)
			{

        if(!ctx.CheckFullAccess(this))
            return;
        
		bool advancedModeEnabled = ctx.IsAdvancedModeEnabled();

		PageNode page = ctx.GetPageMaker().GetPageNode(
				NodeL10n.GetBase().GetString("ConfigToadlet.fullTitle"), ctx);
		HTMLNode contentNode = page.GetContentNode();

		contentNode.AddChild(ctx.GetAlertManager().CreateSummary());

		HTMLNode infobox = contentNode.AddChild("div", "class",
				"infobox infobox-normal");
		infobox.AddChild("div", "class", "infobox-header", L10n("title"));
		HTMLNode configNode = infobox.AddChild("div", "class",
				"infobox-content");
		HTMLNode formNode = ctx.AddFormChild(configNode, Path(), "configForm");

		// Invisible apply button at the top so that an enter keypress will
		// apply settings instead of
		// going to a directory browser if present.
		formNode.AddChild("input", new string[] { "type", "value", "class" },
				new string[] { "submit", L10n("apply"), "invisible" });

		/*
		 * Special case: present an option for the wrapper's maximum memory
		 * under Core configuration, provided the maximum memory property is
		 * defined. (the wrapper is being used)
		 */
		if (subConfig.GetPrefix().JEquals("node")
				&& WrapperConfig.CanChangeProperties()) {
			string configName = "wrapper.java.maxmemory";
			string curValue = WrapperConfig.GetWrapperProperty(configName);
			// If persisted from directory browser, override. This is a POST
			// HTTPRequest.
			if (req.IsPartSet(configName)) {
				curValue = req.GetPartAsStringFailsafe(configName,
						MAX_PARAM_VALUE_SIZE);
			}
			if (curValue != null) {
				formNode.AddChild("div", "class", "configprefix",
						L10n("wrapper"));
				HTMLNode list = formNode.AddChild("ul", "class", "config");
				HTMLNode item = list.AddChild("li", "class",
						OptionType.TEXT.cssClass);
				// FIXME how to get the real default???
				string defaultValue = "256";
				item.AddChild(
						"span",
						new string[] { "class", "title", "style" },
						new string[] {
								"configshortdesc",
								NodeL10n.GetBase().GetString(
										"ConfigToadlet.defaultIs",
										new string[] { "default" },
										new string[] { defaultValue }),
								"cursor: help;" }).AddChild(
						NodeL10n.GetBase().GetHTMLNode(
								"WrapperConfig." + configName + ".short"));
				item.AddChild("span", "class", "config")
						.AddChild(
								"input",
								new string[] { "type", "class", "name", "value" },
								new string[] { "text", "config", configName,
										curValue });
				item.AddChild("span", "class", "configlongdesc").AddChild(
						NodeL10n.GetBase().GetHTMLNode(
								"WrapperConfig." + configName + ".long"));
			}
		}

		short displayedConfigElements = 0;
		HTMLNode configGroupUlNode = new HTMLNode("ul", "class", "config");

		string overriddenOption = null;
		string overriddenValue = null;

		// A value changed by the directory selector takes precedence.
		if (req.IsPartSet("select-for")
				&& req.IsPartSet(LocalFileBrowserToadlet.selectDir)) {
			overriddenOption = req.GetPartAsStringFailsafe("select-for",
					MAX_PARAM_VALUE_SIZE);
			overriddenValue = req.GetPartAsStringFailsafe("filename",
					MAX_PARAM_VALUE_SIZE);
		}

		/*
		 * Present all other options for this subconfig.
		 */
		foreach (Option o in subConfig.GetOptions()) {
			if (!((!advancedModeEnabled) && o.IsExpert())) {
				displayedConfigElements++;
				string configName = o.GetName();
				string fullName = subConfig.GetPrefix() + '.' + configName;
				string value = o.GetValueDisplayString();

				if (value == null) {
					Logger.Error(this, fullName
							+ "has returned null from config!);");
					continue;
				}

				ConfigCallbackBase callback = o.GetCallback();

				OptionType optionType;
				if (callback is IEnumerableOptionCallback) {
					optionType = OptionType.DROP_DOWN;
				} else if (callback is BooleanCallback) {
					optionType = OptionType.BOOLEAN;
				} else if (callback is ProgramDirectory.DirectoryCallback
						&& !callback.IsReadOnly()) {
					optionType = OptionType.DIRECTORY;
				} else if (!callback.IsReadOnly()) {
					optionType = OptionType.TEXT;
				} else /* if (callback.isReadOnly()) */{
					optionType = OptionType.TEXT_READ_ONLY;
				}

				// If ConfigToadlet is serving a plugin, ask the plugin to
				// translate the
				// config descriptions, otherwise use the node's BaseL10n
				// instance like
				// normal.
				HTMLNode shortDesc = o.GetShortDescNode(plugin);
				HTMLNode longDesc = o.GetLongDescNode(plugin);

				HTMLNode configItemNode = configGroupUlNode.AddChild("li");
				string defaultValue;
				if (callback is BooleanCallback) {
					// Only case where values are localised.
					defaultValue = L10n(o.GetDefault());
				} else {
					defaultValue = o.GetDefault();
				}

				configItemNode.AddAttribute("class", optionType.cssClass);
				configItemNode
						.AddChild("a", new string[] { "name", "id" },
								new string[] { configName, configName })
						.AddChild(
								"span",
								new string[] { "class", "title", "style" },
								new string[] {
										"configshortdesc",
										NodeL10n.GetBase().GetString(
												"ConfigToadlet.defaultIs",
												new string[] { "default" },
												new string[] { defaultValue })
												+ (advancedModeEnabled ? " ["
														+ fullName + ']' : ""),
										"cursor: help;" }).AddChild(shortDesc);
				HTMLNode configItemValueNode = configItemNode.AddChild("span",
						"class", "config");

				// Values persisted through browser or backing down from
				// resetting to defaults
				// override the currently applied ones.
				if (req.IsPartSet(fullName)) {
					value = req.GetPartAsStringFailsafe(fullName,
							MAX_PARAM_VALUE_SIZE);
				}
				if (overriddenOption != null
						&& overriddenOption.JEquals(fullName))
					value = overriddenValue;
				switch (optionType) {
				case var _ when optionType == Freenet.Clients.Http.ConfigToadlet.OptionType.DROP_DOWN:
					configItemValueNode.AddChild(AddComboBox(value,
							(IEnumerableOptionCallback) callback, fullName,
							callback.IsReadOnly()));
					break;
				case var _ when optionType == Freenet.Clients.Http.ConfigToadlet.OptionType.BOOLEAN:
					configItemValueNode.AddChild(AddBooleanComboBox(
							JavaNum.ParseBoolean(value), fullName,
							callback.IsReadOnly()));
					break;
				case var _ when optionType == Freenet.Clients.Http.ConfigToadlet.OptionType.DIRECTORY:
					configItemValueNode.AddChild(AddTextBox(value, fullName, o,
							false));
					configItemValueNode.AddChild(
							"input",
							new string[] { "type", "name", "value" },
							new string[] {
									"submit",
									"select-directory." + fullName,
									NodeL10n.GetBase().GetString(
											"QueueToadlet.browseToChange") });
					break;
				case var _ when optionType == Freenet.Clients.Http.ConfigToadlet.OptionType.TEXT_READ_ONLY:
					configItemValueNode.AddChild(AddTextBox(value, fullName, o,
							true));
					break;
				case var _ when optionType == Freenet.Clients.Http.ConfigToadlet.OptionType.TEXT:
					configItemValueNode.AddChild(AddTextBox(value, fullName, o,
							false));
					break;
				}

				configItemNode.AddChild("span", "class", "configlongdesc")
						.AddChild(longDesc);
			}
		}

		if (displayedConfigElements > 0) {
			formNode.AddChild(
					"div",
					"class",
					"configprefix",
					(plugin == null) ? L10n(subConfig.GetPrefix()) : plugin
							.GetString(subConfig.GetPrefix()));
			formNode.AddChild("a", "id", subConfig.GetPrefix());
			formNode.AddChild(configGroupUlNode);
		}

		formNode.AddChild("input", new string[] { "type", "value" },
				new string[] { "submit", L10n("apply") });
		formNode.AddChild("input", new string[] { "type", "value" },
				new string[] { "reset", L10n("undo") });
		formNode.AddChild("input", new string[] { "type", "name", "value" },
				new string[] { "hidden", "subconfig", subConfig.GetPrefix() });
		// 'Node' prefix options should not be reset to defaults as it is a,
		// quoting Toad, "very bad idea".
		// Options whose defaults are not wise to apply include the location of
		// the master keys file,
		// the Darknet port number, and the datastore size.
		if (!subConfig.GetPrefix().JEquals("node")) {
			formNode.AddChild("input",
					new string[] { "type", "name", "value" }, new string[] {
							"submit", "confirm-reset-to-defaults",
							L10n("resetToDefaults") });
		}

		this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
	}

	/**
	 * Generates a text box for the given setting suitable for adding to an
	 * existing form.
	 * 
	 * @param value
	 *            The current value of the option. It is displayed in the text
	 *            box.
	 * @param fullName
	 *            The full name of the option, used to name the text field.
	 * @param o
	 *            The option, used to add the short description as an "alt"
	 *            attribute.
	 * @param disabled
	 *            Whether the text box should be disabled.
	 * @return An input of type "text" and class "config" containing the current
	 *         value of the option.
	 */
	public static HTMLNode AddTextBox(string value, string fullName,
			Option o, bool disabled) {
		HTMLNode result;

		if (disabled) {
			result = new HTMLNode("input", new string[] { "type", "class",
					"disabled", "alt", "name", "value" }, //
					new string[] { "text", "config", "disabled",
							o.GetShortDesc(), fullName, value });
		} else {
			result = new HTMLNode("input", new string[] { "type", "class",
					"alt", "name", "value" }, //
					new string[] { "text", "config", o.GetShortDesc(),
							fullName, value });
		}

		return result;
	}

	/**
	 * Generates a drop-down combobox for the given enumerable option suitable
	 * for adding to an existing form. Its first element is the "select"
	 * element, so any Javascript attributes can be added to the output.
	 * 
	 * @param value
	 *            The currently applied value of the option.
	 * @param o
	 *            The option, used to list all values.
	 * @param fullName
	 *            The full name of the option, used to name the drop-down.
	 * @param disabled
	 *            Whether the drop-down should be disabled.
	 * @return An HTMLNode of a "select" with "option" children for each of the
	 *         possible values. If the value specified in value is one of the
	 *         options, it will be selected.
	 */
	public static HTMLNode AddComboBox(string value,
			IEnumerableOptionCallback o, string fullName, bool disabled) {
		HTMLNode result;

		if (disabled) {
			result = new HTMLNode("select", //
					new string[] { "name", "disabled" }, //
					new string[] { fullName, "disabled" });
		} else {
			result = new HTMLNode("select", "name", fullName);
		}

		foreach (string possibleValue in o.GetPossibleValues()) {
			if (possibleValue.JEquals(value)) {
				result.AddChild("option", new string[] { "value", "selected" },
						new string[] { possibleValue, "selected" },
						possibleValue);
			} else {
				result.AddChild("option", "value", possibleValue, possibleValue);
			}
		}

		return result;
	}

	/**
	 * Generates a drop-down combobox for a true/false option suitable for
	 * adding to an existing form. Its first element is the "select" element, so
	 * any Javascript attributes can be added to the output.
	 * 
	 * @param value
	 *            The current value of the option. This will be selected.
	 * @param fullName
	 *            The full name of the option, used to name the drop-down.
	 * @param disabled
	 *            Whether the drop-down should be disabled.
	 * @return An HTMLNode of a "select" with an "option" child for localized
	 *         "true" and "false", with the current value selected.
	 */
	public static HTMLNode AddBooleanComboBox(bool value, string fullName,
			bool disabled) {
		HTMLNode result;

		if (disabled) {
			result = new HTMLNode("select", //
					new string[] { "name", "disabled" }, //
					new string[] { fullName, "disabled" });
		} else {
			result = new HTMLNode("select", "name", fullName);
		}

		if (value) {
			result.AddChild("option", new string[] { "value", "selected" },
					new string[] { "true", "selected" }, L10n("true"));
			result.AddChild("option", "value", "false", L10n("false"));
		} else {
			result.AddChild("option", "value", "true", L10n("true"));
			result.AddChild("option", new string[] { "value", "selected" },
					new string[] { "false", "selected" }, L10n("false"));
		}

		return result;
	}

	public override string Path() {
		return "/config/" + subConfig.GetPrefix();
	}

	public virtual bool IsEnabled(IToadletContext ctx) {
		Option[] o = subConfig.GetOptions();
		if (ctx.IsAdvancedModeEnabled())
			return true;
		foreach (Option option in o)
			if (!option.IsExpert())
				return true;
		return false;
	}
}
