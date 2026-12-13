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

public partial class DroppedOldPeersUserAlert : IUserAlert {

    private readonly IList<string> droppedOldPeers;
    private int droppedOldPeersBuild;
    private JavaDate droppedOldPeersDate;
    private readonly FileInfo peersBrokenFile;
    private readonly long creationTime;

    public DroppedOldPeersUserAlert(FileInfo droppedPeersFile) {
        this.droppedOldPeers = new List<string>();
        this.peersBrokenFile = droppedPeersFile;
        creationTime = Java.CurrentTimeMillis();
        this.droppedOldPeersBuild = 0;
        this.droppedOldPeersDate = new JavaDate();
    }

    public virtual void Add(PeerTooOldException e, string name) {
        // May or may not have a name...
        if (name == null) {
            name = "(unknown name)";
        } else {
            name = "\"" + name + "\"";
        }
        droppedOldPeers.JAdd(name);
        if (e.buildNumber > droppedOldPeersBuild) {
            droppedOldPeersBuild = e.buildNumber;
            droppedOldPeersDate = e.buildDate;
        }
        string shortError = GetLogWarning(e);
        Console.Error.WriteLine(shortError);
        Logger.Error(this, shortError);
    }

    public virtual bool IsEmpty() {
        return droppedOldPeers.JIsEmpty();
    }

    public virtual bool UserCanDismiss() {
        return true;
    }

    private string GetErrorIntro() {
        string[] keys = new string[] { "count", "buildNumber", "buildDate", "filename" };
        string[] values = new string[] { "" + droppedOldPeers.Size(), "" + droppedOldPeersBuild,
                droppedOldPeersDate.ToString(), peersBrokenFile.ToString() };
        return L10n("droppingOldFriendFull", keys, values);
    }

    public virtual string GetTitle() {
        string[] keys = new string[] { "count", "buildNumber", "buildDate", "filename" };
        string[] values = new string[] { "" + droppedOldPeers.Size(), "" + droppedOldPeersBuild,
                droppedOldPeersDate.ToString(), peersBrokenFile.ToString() };
        return L10n("droppingOldFriendTitle", keys, values);
    }

    public virtual string GetText() {
        StringBuilder longErrorText = new StringBuilder();
        longErrorText.Append(GetErrorIntro());
        longErrorText.Append('\n');
        longErrorText.Append(L10n("droppingOldFriendList"));
        longErrorText.Append('\n');
        foreach (string name in droppedOldPeers) {
            longErrorText.Append(name);
            longErrorText.Append('\n');
        }
        longErrorText.JSetLength(longErrorText.Length - 1);
        return longErrorText.ToString();
    }

    public virtual HTMLNode GetHTMLText() {
        HTMLNode html = new HTMLNode("#");
        html.AddChild("p", GetErrorIntro());
        html.AddChild("p", L10n("droppingOldFriendList"));
        HTMLNode list = html.AddChild("ul");
        foreach (string name in droppedOldPeers) {
            list.AddChild("li", name);
        }
        return html;
    }

    public virtual string GetShortText() {
        return GetTitle();
    }

    public virtual short GetPriorityClass() {
        return IUserAlert.CRITICAL_ERROR;
    }

    public virtual bool IsValid() {
        return true;
    }

    public virtual void IsValid(bool validity) {
        // Ignore, will be unregistered on dismiss.
    }

    public virtual string DismissButtonText() {
        return NodeL10n.GetBase().GetString("UserAlert.hide");
    }

    public virtual bool ShouldUnregisterOnDismiss() {
        return true;
    }

    public virtual void OnDismiss() {
        // Do nothing.
    }

    public virtual string Anchor() {
        return "droppedPeersUserAlert";
    }

    public virtual bool IsEventNotification() {
        return false;
    }

    public virtual FCPMessage GetFCPMessage() {
        return new FeedMessage(GetTitle(), GetShortText(), GetText(), GetPriorityClass(),
                GetUpdatedTime());
    }

    public virtual long GetUpdatedTime() {
        return creationTime;
    }

    private static string L10n(string key) {
        return NodeL10n.GetBase().GetString("DroppedOldPeersUserAlert." + key);
    }

    private static string L10n(string key, string pattern, string value) {
        return NodeL10n.GetBase().GetString("DroppedOldPeersUserAlert." + key, pattern, value);
    }

    private static string L10n(string key, string[] pattern, string[] value) {
        return NodeL10n.GetBase().GetString("DroppedOldPeersUserAlert." + key, pattern, value);
    }

    private string GetLogWarning(PeerTooOldException e) {
        string[] keys = new string[] { "count", "buildNumber", "buildDate", "port" };
        string[] values = new string[] {
                JavaString.ValueOf(droppedOldPeers.Size()),
                JavaString.ValueOf(e.buildNumber),
                e.buildDate.ToString(),
                peersBrokenFile.GetPath()
        };
        return L10n("droppingOldFriendTitle", keys, values);
    }

	public bool JIsEmpty() => IsEmpty();
	public void JAdd(PeerTooOldException e, string name) => Add(e, name);
}
