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

namespace Freenet.Node.UserAlerts;

public partial class UpgradeConnectionSpeedUserAlert : AbstractUserAlert {

    private readonly Freenet.Node.Node node;
    private BandwidthLimit bandwidthLimit;
    private bool upgraded;
    private string error;

    private UpgradeConnectionSpeedUserAlert(Freenet.Node.Node node, BandwidthLimit bandwidthLimit) {
        this.node = node;
        this.bandwidthLimit = bandwidthLimit;
    }

    public static void CreateAlert(Freenet.Node.Node node, BandwidthLimit bandwidthLimit) {
        node.GetClientCore().GetAlerts().Register(
                new UpgradeConnectionSpeedUserAlert(node, bandwidthLimit));
    }

    public override string GetTitle() {
        return L10n("title");
    }

    public override HTMLNode GetHTMLText() {
        HTMLNode content = new HTMLNode("div");

        if (upgraded) {
            content.AddChild("p", L10n("upgraded"));
            return content;
        }
        content.AddChild("p", L10n("text",
                new string[] {"input", "output"},
                new string[] {
                        SizeUtil.FormatSize(node.GetConfig().JGet("node").GetInt("inputBandwidthLimit")),
                        SizeUtil.FormatSize(node.GetConfig().JGet("node").GetInt("outputBandwidthLimit"))}));
        if (error != null) {
            content.AddChild("p", error);
            error = null;
        }
        HTMLNode form = content.AddChild("form",
                new string[] {"action", "method"},
                new string[] {"/", "post"});
        HTMLNode bandwidthInput = form.AddChild("div",
                new string[] {"style"},
                new string[] {"display: inline-block; text-align: right;"});
        bandwidthInput.AddChild("span", "style", "margin-right: .5em;", L10n("downloadLimit"));
        bandwidthInput.AddChild("input",
                new string[] {"type", "name", "value"},
                new string[] {"text", "inputBandwidthLimit", SizeUtil.FormatSize(bandwidthLimit.downBytes)});
        bandwidthInput.AddChild("br");
        bandwidthInput.AddChild("span", "style", "margin-right: .5em;", L10n("uploadLimit"));
        bandwidthInput.AddChild("input",
                new string[] {"type", "name", "value"},
                new string[] {"text", "outputBandwidthLimit", SizeUtil.FormatSize(bandwidthLimit.upBytes)});

        form.AddChild("input",
                new string[] {"type", "name", "value"},
                new string[] {"hidden", "upgradeConnectionSpeed", "upgradeConnectionSpeed"});
        form.AddChild("input",
                new string[] {"type", "name", "value"},
                new string[] {"hidden", "formPassword", node.GetClientCore().GetFormPassword()});
        form.AddChild("input",
                new string[] {"type", "value"},
                new string[] {"submit", "Upgrade"});

        return content;
    }

    public override string DismissButtonText() {
        return upgraded ? NodeL10n.GetBase().GetString("Toadlet.ok") : NodeL10n.GetBase().GetString("Toadlet.no");
    }

    public override bool UserCanDismiss() {
        return true;
    }

    public override bool ShouldUnregisterOnDismiss() {
        return true;
    }

    public virtual void SetError(string error) {
        this.error = error;
    }

    public virtual void SetUpgraded(bool upgraded) {
        this.upgraded = upgraded;
    }

    private string L10n(string key) {
        return NodeL10n.GetBase().GetString("UpgradeConnectionSpeedUserAlert." + key);
    }

    private string L10n(string key, string[] patterns, string[] values) {
        return NodeL10n.GetBase().GetString("UpgradeConnectionSpeedUserAlert." + key, patterns, values);
    }
}
