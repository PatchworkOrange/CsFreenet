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

namespace Freenet.Node.Diagnostics.Threads;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * Class to wrap node thread information.
 */
public partial class NodeThreadInfo {
    private readonly long id;
    private readonly long jobId;
    private readonly string name;
    private readonly int prio;
    private readonly string groupName;
    private readonly string state;
    private readonly long cpuTime;

    /**
     * @param id Thread ID
     * @param jobId Job ID
     * @param cpuTime Thread's CPU time in nanoseconds (delta)
     * @param name Thread name, or <noname>
     * @param prio Thread priority
     * @param groupName Thread's group name
     * @param state Thread current state (TIMED_WAITING, RUNNABLE, etc)
     */
    internal NodeThreadInfo(long id, long jobId, long cpuTime, string name, int prio, string groupName, string state) {
        this.id = id;
        this.jobId = jobId;
        this.name = name;
        this.prio = prio;
        this.groupName = groupName;
        this.state = state;
        this.cpuTime = cpuTime;
    }

    public virtual long GetId() {
        return id;
    }

    public virtual long GetJobId() {
        return jobId;
    }

    public virtual string GetName() {
        return name;
    }

    public virtual int GetPrio() {
        return prio;
    }

    public virtual string GetGroupName() {
        return groupName;
    }

    public virtual string GetState() {
        return state;
    }

    public virtual long GetCpuTime() {
        return cpuTime;
    }
}
