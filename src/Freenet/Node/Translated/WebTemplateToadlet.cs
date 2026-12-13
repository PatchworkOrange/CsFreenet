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

public abstract partial class WebTemplateToadlet : Toadlet {

    internal WebTemplateToadlet(IHighLevelSimpleClient client) : base(client) {
    }

    /**
     * Add html from template to {@code parent} node.
     *
     * @param parent Parent html node.
     * @param templateName Html page name (without extension) that located in src/freenet/clients/http/templates.
     * @param model The map with all variables that template should use.
     * @throws IOException If the template cannot be read.
     */
    internal virtual void AddChild(HTMLNode parent, string templateName, IDictionary<string, object> model) {
        PebbleUtils.AddChild(parent, templateName, model, "");
    }

    internal virtual void AddChild(HTMLNode parent, string templateName, IDictionary<string, object> model, string l10nPrefix) {
        PebbleUtils.AddChild(parent, templateName, model, l10nPrefix);
    }

}

