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
using static Freenet.Compat.TimeUnit;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http;

/**
 * Javascript-based First-Time-Wizard. The regular wizard redirects
 * here if both fproxy and browser have Javascript enabled.
 */
public partial class FirstTimeWizardNewToadlet : WebTemplateToadlet {

    public const string TOADLET_URL = "/wiz/";

    private static readonly long MIN_STORAGE_LIMIT = Freenet.Node.Node.MIN_STORE_SIZE * 5 / 4;  // min store size + 10% for client cache + 10% for slashdot cache

    private readonly NodeClientCore core;

    private readonly Freenet.Config.Config config;

    private const string l10nPrefix = "FirstTimeWizardToadlet.";

    private bool isPasswordAlreadySet;

    private readonly int KiB = 1024;

    internal FirstTimeWizardNewToadlet(IHighLevelSimpleClient client, NodeClientCore core, Freenet.Config.Config config) : base(client) {
        this.core = core;
        this.config = config;
    }

    public override void HandleMethodGET(JavaURI uri, IHTTPRequest request, IToadletContext ctx)
            {
        if(!ctx.CheckFullAccess(this)) {
            return;
        }

        // if threat level is high, the password must already be set: user is running the wizard again?
        isPasswordAlreadySet =
                core.GetNode().GetSecurityLevels().GetPhysicalThreatLevel() == SecurityLevels.PHYSICAL_THREAT_LEVEL.HIGH;
        ShowForm(ctx, new FormModel(this).ToModel());
    }

    public virtual void HandleMethodPOST(JavaURI uri, IHTTPRequest request, IToadletContext ctx)
            {
        if(!ctx.CheckFullAccess(this)) {
            return;
        }

        FormModel formModel = new FormModel(this, request);

        if (formModel.IsValid()) {
            formModel.Save();
            base.WriteTemporaryRedirect(ctx, "Wizard complete", WelcomeToadlet.PATH);
        }

        // form model not valid
        ShowForm(ctx, formModel.ToModel());
    }

    private void ShowForm(IToadletContext ctx, IDictionary<string, object> model)
            {
        model.JPut("formPassword", core.GetToadletContainer().GetFormPassword());
        PageNode page = ctx.GetPageMaker().GetPageNode(L10n("homepageTitle"), ctx,
                new PageMaker.RenderParameters().RenderNavigationLinks(false).RenderStatus(false));
        page.AddCustomStyleSheet("/static/first-time-wizard.css");
        AddChild(page.GetContentNode(), "first-time-wizard", model, l10nPrefix);
        this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
    }

    public override string Path() {
        return TOADLET_URL;
    }

    private static string L10n(string key) {
        return NodeL10n.GetBase().GetString(l10nPrefix + key);
    }

    private static string L10n(string key, string value) {
        return NodeL10n.GetBase().GetString(l10nPrefix + key, value);
    }

    public partial class FormModel {
	internal FirstTimeWizardNewToadlet outer;


        internal string knowSomeone = "";

        internal string connectToStrangers = "";

        internal string haveMonthlyLimit = "";

        internal string downloadLimit = "1024";

        internal string uploadLimit = "160";

        internal string bandwidthMonthlyLimit = "500";

        internal string storageLimit;

        internal readonly string minStorageLimit = JavaString.Format(Locale.ENGLISH, "%.2f", (float) MIN_STORAGE_LIMIT / DatastoreUtil.oneGiB);

        internal string setPassword = "";

        internal string password = "";

        internal string downloadLimitDetected;

        internal string uploadLimitDetected;

        internal IDictionary<string, string> errors = new JavaHashMap<string, string>();

        internal FormModel(FirstTimeWizardNewToadlet outer) { this.outer = outer;
            float storage = 100;
            Option<long> sizeOption = (Option<long>) outer.config.JGet("node").GetOption("storeSize");
            if(!sizeOption.IsDefault()) {
                Option<long> clientCacheSizeOption = (Option<long>) outer.config.JGet("node").GetOption("clientCacheSize");
                Option<long> slashdotCacheSizeOption = (Option<long>) outer.config.JGet("node").GetOption("slashdotCacheSize");
                long totalSize = sizeOption.GetValue() + clientCacheSizeOption.GetValue() + slashdotCacheSizeOption.GetValue();
                storage = (float) totalSize / DatastoreUtil.oneGiB;
            }
            else {
                long autodetectedDatastoreSize = DatastoreUtil.AutodetectDatastoreSize(outer.core, outer.config);
                if (autodetectedDatastoreSize > 0) {
                    storage = (float) autodetectedDatastoreSize / DatastoreUtil.oneGiB;
                }
            }
            // format with English locale to ensure that the decimal point is "." as required for the form value
            storageLimit = JavaString.Format(Locale.ENGLISH, "%.2f", storage);

            DetectBandwidthLimit();
            if (downloadLimitDetected != null) {
                downloadLimit = downloadLimitDetected;
            }
            if (uploadLimitDetected != null) {
                uploadLimit = uploadLimitDetected;
            }
        }

        internal FormModel(FirstTimeWizardNewToadlet outer, IHTTPRequest request) { this.outer = outer;
            knowSomeone = request.GetPartAsStringFailsafe("knowSomeone", 20);
            connectToStrangers = request.GetPartAsStringFailsafe("connectToStrangers", 20);
            haveMonthlyLimit = request.GetPartAsStringFailsafe("haveMonthlyLimit", 20);
            downloadLimit = request.GetPartAsStringFailsafe("downLimit", 100);
            uploadLimit = request.GetPartAsStringFailsafe("upLimit", 100);
            bandwidthMonthlyLimit = request.GetPartAsStringFailsafe("monthlyLimit", 100);
            storageLimit = request.GetPartAsStringFailsafe("storage", 100);
            setPassword = request.GetPartAsStringFailsafe("setPassword", 20);
            password = request.GetPartAsStringFailsafe("password", SecurityLevelsToadlet.MAX_PASSWORD_LENGTH + 1);
            string passwordConfirmation = request.GetPartAsStringFailsafe("confirmPassword", SecurityLevelsToadlet.MAX_PASSWORD_LENGTH);

            // validate
            if (haveMonthlyLimit.JIsEmpty()) {
                try {
                    long downloadLimit = this.downloadLimit.JIsEmpty() ? 0 : Fields.ParseInt(this.downloadLimit + "KiB");
                    if (downloadLimit < Freenet.Node.Node.GetMinimumBandwidth()) {
                        errors.JPut("downloadLimitError",
                                L10n("valid.downloadLimit", JavaString.ValueOf(Freenet.Node.Node.GetMinimumBandwidth() / outer.KiB)));
                    }
                } catch (FormatException e) {
                    errors.JPut("downloadLimitError",
                            L10n("valid.number.prefix.downloadLimit") + " " + e.Message);
                }

                try {
                    long uploadLimit = this.uploadLimit.JIsEmpty() ? 0 : Fields.ParseInt(this.uploadLimit + "KiB");
                    if (uploadLimit < Freenet.Node.Node.GetMinimumBandwidth()) {
                        errors.JPut("uploadLimitError",
                                L10n("valid.uploadLimit", JavaString.ValueOf(Freenet.Node.Node.GetMinimumBandwidth() / outer.KiB)));
                    }
                    int nanosInSecond = (int) TimeUnit.SECONDS.ToNanos(1);
                    if (nanosInSecond < uploadLimit) { // see Node set outputBandwidthLimit
                        errors.JPut("uploadLimitError",
                                L10n("valid.uploadLimitMax", JavaString.ValueOf(nanosInSecond / outer.KiB)));
                    }
                } catch (FormatException e) {
                    errors.JPut("uploadLimitError",
                            L10n("valid.number.prefix.uploadLimit") + " " + e.Message);
                }
            } else {
                try {
                    double monthlyLimit = 0;
                    if (!bandwidthMonthlyLimit.JIsEmpty()) {
                        monthlyLimit = JavaNum.ParseDouble(bandwidthMonthlyLimit);
                    }
                    if (monthlyLimit < BandwidthLimit.minMonthlyLimit) {
                        errors.JPut("bandwidthMonthlyLimitError",
                                L10n("valid.bandwidthMonthlyLimit", JavaString.Format("%.2f", BandwidthLimit.minMonthlyLimit)));
                    }
                } catch (FormatException e) {
                    errors.JPut("bandwidthMonthlyLimitError",
                            L10n("valid.number.prefix.bandwidthMonthlyLimit") + " " + e.Message);
                }
            }

            try {
                long storageLimit = this.storageLimit.JIsEmpty() ? 0 : Fields.ParseLong(this.storageLimit + "GiB");
                if (storageLimit < MIN_STORAGE_LIMIT) { // min store size + 10% for client cache + 10% for slashdot cache
                    errors.JPut("storageLimitError", NodeL10n.GetBase().GetString("Node.invalidMinStoreSizeWithCaches"));
                } else {
                    long maxDatastoreSize = DatastoreUtil.MaxDatastoreSize();
                    if (storageLimit > maxDatastoreSize) {
                        errors.JPut("storageLimitError",
                                NodeL10n.GetBase().GetString("Node.invalidMaxStoreSize",
                                        JavaString.Format("%.2f", (float) maxDatastoreSize / DatastoreUtil.oneGiB)));
                    }
                }
            } catch (FormatException e) {
                errors.JPut("storageLimitError",
                        L10n("valid.number.prefix.storageLimit") + " " + e.Message);
            }

            if (!setPassword.JIsEmpty()) {
                if (password.JIsEmpty()) {
                    errors.JPut("passwordError", NodeL10n.GetBase().GetString("SecurityLevels.passwordNotZeroLength"));
                }
                if (password.Length > SecurityLevelsToadlet.MAX_PASSWORD_LENGTH) {
                    errors.JPut("passwordError", NodeL10n.GetBase().GetString("SecurityLevels.passwordTooLong"));
                }
                if (!password.JEquals(passwordConfirmation)) {
                    errors.JPut("passwordError", NodeL10n.GetBase().GetString("SecurityLevels.passwordsDoNotMatch"));
                }
            }
        }

        internal virtual bool IsValid() {
            return errors.JIsEmpty();
        }

        internal virtual void DetectBandwidthLimit() {
            try {
                BandwidthLimit detected =
                        BandwidthManipulator.DetectBandwidthLimits(outer.core.GetNode().GetIpDetector().GetBandwidthIndicator());

                // Detected limits reasonable; add half of both as recommended option.
                downloadLimitDetected = JavaString.ValueOf(detected.downBytes / 2 / outer.KiB);
                uploadLimitDetected = JavaString.ValueOf(detected.upBytes / 2 / outer.KiB);
            } catch (Exception e) when (e is PluginNotFoundException || e is IllegalValueException) {
                Logger.Normal(this, e.Message, e);
            }
        }

        internal virtual IDictionary<string, object> ToModel() {
            IDictionary<string, object> model = new JavaHashMap<string, object>();
            model.JPut("knowSomeone", knowSomeone.Length > 0 ? "checked" : "");
            model.JPut("connectToStrangers", connectToStrangers.Length > 0 ? "checked" : "");
            model.JPut("haveMonthlyLimit", haveMonthlyLimit.Length > 0 ? "checked" : "");
            model.JPut("downloadLimit", downloadLimit);
            model.JPut("uploadLimit", uploadLimit);
            model.JPut("bandwidthMonthlyLimit", bandwidthMonthlyLimit);
            model.JPut("minBandwidthMonthlyLimit", JavaString.Format("%.2f", BandwidthLimit.minMonthlyLimit));
            model.JPut("storageLimit", storageLimit);
            model.JPut("minStorageLimit", minStorageLimit);
            if (!outer.isPasswordAlreadySet) {
                model.JPut("setPassword", setPassword.Length > 0 ? "checked" : "");
            }
            model.JPut("isPasswordAlreadySet", outer.isPasswordAlreadySet);

            if (downloadLimitDetected == null || uploadLimitDetected == null) {
                DetectBandwidthLimit();
            }
            model.JPut("downloadLimitDetected", downloadLimitDetected != null ? downloadLimitDetected : L10n("bandwidthCommonInternetConnectionSpeedsDetectedUnavailable"));
            model.JPut("uploadLimitDetected", uploadLimitDetected != null ? uploadLimitDetected : L10n("bandwidthCommonInternetConnectionSpeedsDetectedUnavailable"));

            model.JPut("errors", errors);

            return model;
        }

        internal virtual void Save() {
            if (knowSomeone.JIsEmpty()) {
                // Opennet + Darknet (possible)
                outer.core.GetNode().GetSecurityLevels().SetThreatLevel(SecurityLevels.NETWORK_THREAT_LEVEL.NORMAL);
            } else {
                if (connectToStrangers.JIsEmpty()) {
                    // Darknet
                    outer.core.GetNode().GetSecurityLevels().SetThreatLevel(SecurityLevels.NETWORK_THREAT_LEVEL.HIGH);
                } else {
                    // Opennet + Darknet
                    outer.core.GetNode().GetSecurityLevels().SetThreatLevel(SecurityLevels.NETWORK_THREAT_LEVEL.NORMAL);
                }
            }

            try {
                if (haveMonthlyLimit.JIsEmpty()) { // save download & uploadLimit
                    outer.config.JGet("node").JSet("inputBandwidthLimit", downloadLimit + "KiB");
                    outer.config.JGet("node").JSet("outputBandwidthLimit", uploadLimit + "KiB");
                } else { // save bandwidthMonthlyLimit
                    BandwidthLimit bandwidth = new BandwidthLimit(Fields.ParseLong(bandwidthMonthlyLimit + "GiB"));
                    outer.config.JGet("node").JSet("inputBandwidthLimit", JavaString.ValueOf(bandwidth.downBytes));
                    outer.config.JGet("node").JSet("outputBandwidthLimit", JavaString.ValueOf(bandwidth.upBytes));
                }
            } catch (ConfigException e) {
                Logger.Error(this, "Should not happen, please report! " + e, e);
            }

            DATASTORE_SIZE.SetDatastoreSize(storageLimit + "GiB", outer.config, this);

            if (!outer.isPasswordAlreadySet) {
                try {
                    if (setPassword.JIsEmpty()) { // no password protection requested
                        outer.core.GetNode().GetSecurityLevels().SetThreatLevel(SecurityLevels.PHYSICAL_THREAT_LEVEL.NORMAL);
                        outer.core.GetNode().SetMasterPassword("", true);
                    } else {
                        outer.core.GetNode().GetSecurityLevels().SetThreatLevel(SecurityLevels.PHYSICAL_THREAT_LEVEL.HIGH);
                        outer.core.GetNode().SetMasterPassword(password, true);
                    }
                } catch (Exception e) when (e is Freenet.Node.Node.AlreadySetPasswordException || e is MasterKeysWrongPasswordException || e is MasterKeysFileSizeException || e is IOException) {
                    Logger.Error(this, "Should not happen, please report! " + e, e);
                }
            }

            try {
                outer.config.JGet("fproxy").JSet("hasCompletedWizard", true);
            } catch (ConfigException e) {
                Logger.Error(this, "Should not happen, please report! " + e, e);
            }
            outer.core.StoreConfig();
        }
    }
}
