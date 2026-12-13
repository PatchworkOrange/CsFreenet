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

namespace Freenet.Clients.Http.Complexhtmlnodes;

public partial class PeerVisibilityInputForAddPeerBoxNode : HTMLNode {

    public PeerVisibilityInputForAddPeerBoxNode() : base("div") {

        this.AddChild("b", L10n("DarknetConnectionsToadlet.peerVisibilityTitle"));
        this.AddChild("#", " ");
        this.AddChild("#", L10n("DarknetConnectionsToadlet.peerVisibilityIntroduction"));
        foreach (DarknetPeerNode.FRIEND_VISIBILITY visibility in DarknetPeerNode.FRIEND_VISIBILITY.Values()) { // FIXME reverse order
            HTMLNode input = this.AddChild("br")
                    .AddChild("input",
                            new string[] { "type", "name", "value", "id" },
                            new string[] { "radio", "visibility", visibility.Name(), "visibility" + visibility.Name() });
            if (visibility.IsDefaultValue())
                input.AddAttribute("checked", "checked");
            input.AddChild("label",
                new string[] { "for" },
                new string[] { "visibility" + visibility.Name() }
                ).AddChild("b", L10n("DarknetConnectionsToadlet.peerVisibility." + visibility.Name()));
            input.AddChild("#", ": ");
            input.AddChild("#", L10n("DarknetConnectionsToadlet.peerVisibilityExplain." + visibility.Name()));
        }
        this.AddChild("br");
    }

    private string L10n(string key) {
        return NodeL10n.GetBase().GetString(key);
    }
}
