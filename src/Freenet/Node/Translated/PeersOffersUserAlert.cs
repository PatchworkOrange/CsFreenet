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

public partial class PeersOffersUserAlert : AbstractUserAlert {

    private readonly string frefFiles;

    private readonly Freenet.Node.Node node;

    private PeersOffersUserAlert(Freenet.Node.Node node, string frefFiles) {
        this.frefFiles = frefFiles;
        this.node = node;
    }

    public static void CreateAlert(Freenet.Node.Node node) {
        FileInfo[] files = node.RunDir().File("peers-offers").ListFiles();
        if (files != null && files.Length > 0) {
            StringBuilder frefFiles = new StringBuilder();
            string prefix = "";
            foreach (FileInfo file in files) {
                if (file.IsFile()) {
                    string filename = file.GetName();
                    if (filename.JEndsWith(".fref")) {
                        frefFiles.Append(prefix).Append(file.GetName());
                        prefix = ", ";
                    }
                }
            }
            node.GetClientCore().GetAlerts().Register(new PeersOffersUserAlert(node, frefFiles.ToString()));
        }
    }

    public override string GetTitle() {
        return L10n("title");
    }

    public override HTMLNode GetHTMLText() {
        HTMLNode content = new HTMLNode("div");
        content.AddChild("p", L10n("text"));
        content.AddChild("p", frefFiles);
        HTMLNode form = content.AddChild("form",
                new string[] {"action", "method"},
                new string[] {"/friends/", "post"});
        form.AddChild("input",
                new string[] {"type", "name", "value"},
                new string[] {"hidden", "formPassword", node.GetClientCore().GetFormPassword()});
        form.AddChild("input",
                new string[] {"type", "name", "value"},
                new string[] {"hidden", "peers-offers-files", "true"});

        form.AddChild(new PeerTrustInputForAddPeerBoxNode());
        form.AddChild(new PeerVisibilityInputForAddPeerBoxNode());

        form.AddChild("input",
                        new string[] {"type", "name", "value"},
                        new string[] {"submit", "add", "Connect"});

        return content;
    }

    public override string DismissButtonText() {
        return NodeL10n.GetBase().GetString("Toadlet.no");
    }

    public override void OnDismiss() {
        try {
            node.GetConfig().JGet("node").JSet("peersOffersDismissed", true);
        } catch (Exception e) when (e is InvalidConfigValueException || e is NodeNeedRestartException) {
            if (Logger.ShouldLog(LogLevel.MINOR, this))
                Logger.Minor(this, e.Message);
            valid = false;
        }
    }

    public override bool UserCanDismiss() {
        return true;
    }

    public override bool ShouldUnregisterOnDismiss() {
        return true;
    }

    private string L10n(string key) {
        return NodeL10n.GetBase().GetString("PeersOffersUserAlert." + key);
    }
}
