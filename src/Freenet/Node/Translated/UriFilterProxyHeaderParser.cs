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

namespace Freenet.Clients.Http.Utils;

public partial class UriFilterProxyHeaderParser {
    private UriFilterProxyHeaderParser() {}

    public static SchemeAndHostWithPort Parse (
        Option fProxyPortConfig,
        Option fProxyBindToConfig,
        string uriScheme,
        string uriHost,
        MultiValueTable<string, string> headers
        ) {
        ISet<string> safeProtocols = new HashSet<string>(JavaArrays.AsList("http", "https"));

        IList<string> bindToHosts = JavaArrays.Stream(fProxyBindToConfig.GetValueString().JSplit(","))
            .Map(host => host.JContains(":") ? "[" + host + "]" : host)
            .Collect(Collectors.ToList());
        string firstBindToHost = bindToHosts.JGet(0);
        // set default values
        if (firstBindToHost.JIsEmpty()) {
            firstBindToHost = "127.0.0.1";
        }
        string port = fProxyPortConfig.GetValueString().JIsEmpty()
            ? "8888"
            : fProxyPortConfig.GetValueString();
        // allow all bindToHosts
        ISet<string> safeHosts = new HashSet<string>(bindToHosts);
        // also allow bindTo hosts with the fProxyPortConfig added
        safeHosts.JAddAll(safeHosts.Stream()
                         .Map(host => host + ":" + port)
                         .Collect(Collectors.ToList()));

        // check uri host and headers
        string protocol = headers.ContainsKey("x-forwarded-proto")
            ? headers.GetFirst("x-forwarded-proto")
            : uriScheme != null && !uriScheme.JTrim().JIsEmpty() ? uriScheme : "http";
        string host = headers.ContainsKey("x-forwarded-host")
            ? headers.GetFirst("x-forwarded-host")
            : uriHost != null && !uriHost.JTrim().JIsEmpty() ? uriHost : headers.GetFirst("host");
        // check allow list
        if (!safeProtocols.JContains(protocol)) {
            protocol = "http";
        }
        if (!safeHosts.JContains(host)) {
            host = firstBindToHost + ":" + port;
        }
        return new SchemeAndHostWithPort(protocol, host);
    }

    public partial class SchemeAndHostWithPort {
        internal readonly string scheme;
        internal readonly string host;

        internal SchemeAndHostWithPort(
            string scheme,
            string host
        ) {
            this.scheme = scheme;
            this.host = host;
        }

        public override string ToString() {
            return scheme + "://" + host;
        }
    }
}
