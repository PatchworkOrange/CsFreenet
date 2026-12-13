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

namespace Freenet.Node.Diagnostics;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 *  @author desyncr
 *
 *  A class to retrieve data to build diagnostic dumps to help in determining
 *  node bottlenecks or misconfiguration.
 *
 *  This class launches various threads at intervals to retrieve information. This information
 *  is available through the public methods.
 *  Some data pointers are obtained from NodeStats object.
 */
public partial class DefaultNodeDiagnostics : INodeDiagnostics {
    private readonly DefaultThreadDiagnostics defaultThreadDiagnostics;

   /**
     * @param nodeStats Used to retrieve data points.
     * @param ticker Used to queue timed jobs.
     */
    public DefaultNodeDiagnostics(NodeStats nodeStats, ITicker ticker) {
        defaultThreadDiagnostics = new DefaultThreadDiagnostics(nodeStats, ticker);
    }

    public virtual void Start() {
        defaultThreadDiagnostics.Start();
    }

    public virtual void Stop() {
        defaultThreadDiagnostics.Stop();
    }

    /**
     * @return List of threads registered in NodeStats.getThreads()
     */
    public virtual IThreadDiagnostics GetThreadDiagnostics() {
        return defaultThreadDiagnostics;
    }
}
