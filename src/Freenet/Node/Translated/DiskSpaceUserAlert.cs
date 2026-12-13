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

/** Tell the user when there is insufficient disk space for either short term (transient requests, 
 * request completion) or long term (starting persistent requests).
 * @author toad
 */
public partial class DiskSpaceUserAlert : IUserAlert {
    
    internal NodeClientCore core;
    private Status status;
    private long lastCheckedStatus;
    internal const int UPDATE_TIME = 100;
    
    public partial class Status : JavaEnum<Status> {
	public static readonly Status OK = new Status(0, "OK");
	public static readonly Status PERSISTENT = new Status(1, "PERSISTENT");
	public static readonly Status TRANSIENT = new Status(2, "TRANSIENT");
	public static readonly Status PERSISTENT_COMPLETION = new Status(3, "PERSISTENT_COMPLETION");

	internal Status(int __ordinal, string __name) : base(__ordinal, __name) { }


        public virtual string GetExplanation() {
            return L10n("explanation."+ToString());
        }
    }
    
    internal virtual Status Evaluate() {
        long shortTermLimit = core.GetMinDiskFreeShortTerm();
        long longTermLimit = core.GetMinDiskFreeLongTerm();
        FileInfo tempDir = core.GetTempFilenameGenerator().GetDirFile();
        if(tempDir.GetUsableSpace() < shortTermLimit)
            return Status.TRANSIENT; // Takes precedence.
        FilenameGenerator fg = core.GetPersistentFilenameGenerator();
        if(fg != null) {
            FileInfo persistentTempDir = fg.GetDirFile();
            long space = persistentTempDir.GetUsableSpace();
            if(space < shortTermLimit)
                return Status.PERSISTENT_COMPLETION;
            if(space < longTermLimit)
                return Status.PERSISTENT;
        }
        return Status.OK;
    }
    
    public DiskSpaceUserAlert(NodeClientCore core) {
        this.core = core;
    }

    public virtual bool UserCanDismiss() {
        return true;
    }

    public virtual string GetTitle() {
        return L10n("title");
    }

    private static string L10n(string key) {
        return NodeL10n.GetBase().GetString("DiskSpaceUserAlert."+key);
    }

    private static string L10n(string key, string pattern, string value) {
        return NodeL10n.GetBase().GetString("DiskSpaceUserAlert."+key, pattern, value);
    }

    public virtual string GetText() {
        Status status = GetStatus();
        StringBuilder sb = new StringBuilder();
        sb.Append(L10n("notEnoughSpaceIn", "where", GetWhere(status).ToString()));
        sb.Append(" ");
        sb.Append(status.GetExplanation());
        sb.Append(" ");
        sb.Append(L10n("action"));
        return sb.ToString();
    }

    private FileInfo GetWhere(Status status) {
        // FIXME return the filesystem rather than the directory. Will need java.nio.file (1.7).
        if(status == Status.PERSISTENT || status == Status.PERSISTENT_COMPLETION) {
            // Be very careful about race conditions!
            FilenameGenerator fg = core.GetPersistentFilenameGenerator();
            if(fg != null) {
                return fg.GetDirFile();
            }
        }
        return core.GetTempFilenameGenerator().GetDirFile();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private Status GetStatus() {
        long now = Java.CurrentTimeMillis();
        if(!(this.status == null || now - lastCheckedStatus > UPDATE_TIME)) return status;
        try {
            status = Evaluate();
            lastCheckedStatus = now;
            return status;
        } catch (Exception t) {
            // This is an alert. If it fails, it can break the web interface completely.
            // So it's essential that we catch Throwable's here.
            Logger.Error(this, "Unable to check disk space: "+t, t);
            return Status.OK;
        }
    }

    public virtual HTMLNode GetHTMLText() {
        return new HTMLNode("#", GetText());
    }

    public virtual string GetShortText() {
        return GetTitle();
    }

    public virtual short GetPriorityClass() {
        return IUserAlert.CRITICAL_ERROR;
    }

    public virtual bool IsValid() {
        Status status = GetStatus();
        return status != Status.OK;
    }

    public virtual void IsValid(bool validity) {
        // Ignore.
    }

    public virtual string DismissButtonText() {
        return NodeL10n.GetBase().GetString("UserAlert.hide");
    }

    public virtual bool ShouldUnregisterOnDismiss() {
        return true;
    }

    public virtual void OnDismiss() {
        // Ignore.
    }

    public virtual string Anchor() {
        return "not-enough-disk-space";
    }

    public virtual bool IsEventNotification() {
        return false;
    }

    public virtual FCPMessage GetFCPMessage() {
        return new FeedMessage(GetTitle(), GetShortText(), GetText(), GetPriorityClass(), GetUpdatedTime());
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetUpdatedTime() {
        return lastCheckedStatus;
    }
}
