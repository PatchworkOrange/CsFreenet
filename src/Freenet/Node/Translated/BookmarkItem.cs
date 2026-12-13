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

namespace Freenet.Clients.Http.Bookmark;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class BookmarkItem : Bookmark {
    public const string NAME = "Bookmark";
    private readonly BookmarkManager manager;
    private FreenetURI key;
    private bool updated;
    private bool hasAnActivelink;
    private readonly BookmarkUpdatedUserAlert alert;
    private readonly UserAlertManager alerts;
    protected internal string desc;
    protected internal string shortDescription;

    public BookmarkItem(FreenetURI k, string n, string d, string s, bool hasAnActivelink,
            BookmarkManager bm, UserAlertManager uam) { this.hasAnActivelink = false;
        this.key = k;
        this.name = n;
        this.desc = d;
        this.shortDescription = s;
        this.hasAnActivelink = hasAnActivelink;
        this.manager = bm;
        this.alerts = uam;
        alert = new BookmarkUpdatedUserAlert(this);
        ; // Assert(name != null)
        ; // Assert(key != null)
    }

    /** Please call {@link #registerUserAlert()} afterwards. */
    public BookmarkItem(SimpleFieldSet sfs, BookmarkManager bm, UserAlertManager uam)
            { this.hasAnActivelink = false;
        this.name = sfs.JGet("Name");
        if(name == null || name.JIsEmpty()) name = L10n("unnamedBookmark");
        this.desc = sfs.JGet("Description");
        if(desc == null) desc = "";
        this.shortDescription = sfs.JGet("ShortDescription");
        if(shortDescription == null) shortDescription = "";
        this.hasAnActivelink = sfs.GetBoolean("hasAnActivelink");
        // "Updated" was added in 2016-08-19, so we must assume it doesn't exist in previously saved
        // bookmark databases and provide a default to prevent getBoolean() from throwing.
        this.updated = sfs.GetBoolean("Updated", false);
        this.key = new FreenetURI(sfs.JGet("URI"));
        this.manager = bm;
        this.alerts = uam;
        this.alert = new BookmarkUpdatedUserAlert(this);
    }

	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(BookmarkItem));


    public partial class BookmarkUpdatedUserAlert : AbstractUserAlert {
	internal BookmarkItem outer;


        public BookmarkUpdatedUserAlert(BookmarkItem outer) : base(true, null, null, null, null, IUserAlert.MINOR, false, null, true, null) { this.outer = outer;
        }

        public override string GetTitle() {
            return outer.L10n("bookmarkUpdatedTitle", "name", outer.name);
        }

        public override string GetText() {
            return outer.L10n("bookmarkUpdated", new string[]{"name", "edition"},
                    new string[]{outer.name, JavaString.ValueOf(outer.key.GetSuggestedEdition())});
        }

        public override HTMLNode GetHTMLText() {
            HTMLNode n = new HTMLNode("div");
            NodeL10n.GetBase().AddL10nSubstitution(n, "BookmarkItem.bookmarkUpdatedWithLink", new string[]{"link", "name", "edition"},
            		new HTMLNode[] { HTMLNode.Link("/"+outer.key), HTMLNode.Text(outer.name), HTMLNode.Text(outer.key.GetSuggestedEdition()) });
            return n;
        }

        public override bool IsValid() {
            lock (outer) {
                return outer.updated;
            }
        }

        public override void IsValid(bool validity) {
            if (validity) {
                return;
            }
            outer.DisableBookmark();
        }

        public override string DismissButtonText() {
            return outer.L10n("deleteBookmarkUpdateNotification");
        }

        public override void OnDismiss() {
            outer.DisableBookmark();
            outer.manager.StoreBookmarks();
        }

		public override string GetShortText() {
			return outer.L10n("bookmarkUpdatedShort", "name", outer.name);
		}

		public override bool IsEventNotification() {
			return true;
		}
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private void DisableBookmark() {
        updated = false;
        alerts.Unregister(alert);
    }

    private string L10n(string key) {
        return NodeL10n.GetBase().GetString("BookmarkItem." + key);
    }

    private string L10n(string key, string pattern, string value) {
        return NodeL10n.GetBase().GetString("BookmarkItem." + key, new string[]{pattern}, new string[]{value});
    }

    private string L10n(string key, string[] patterns, string[] values) {
        return NodeL10n.GetBase().GetString("BookmarkItem." + key, patterns, values);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private void EnableBookmark() {
        if (updated) {
            return;
        }
        ; // Assert(key.IsUSK())
        updated = true;
        alerts.Register(alert);
    }

    /**
     * If this bookmark is marked as updated, registers a {@link UserAlert} which notifies the user.
     * You usually only need to call this function after having loaded a bookmark from disk using
     * {@link #BookmarkItem(SimpleFieldSet, BookmarkManager, UserAlertManager)}. */
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void RegisterUserAlert() {
        if (key.IsUSK() && updated)
            alerts.Register(alert);
    }

    public virtual IUserAlert GetUserAlert() {
        return alert;
    }

    public virtual string GetKey() {
        return key.ToString();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual FreenetURI GetURI() {
        return key;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void Update(FreenetURI uri, bool hasAnActivelink, string description, string shortDescription) {
        this.key = uri;
        this.desc = description;
        this.shortDescription = shortDescription;
        this.hasAnActivelink = hasAnActivelink;
        if(!key.IsUSK())
        	DisableBookmark();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual string GetKeyType() {
        return key.GetKeyType();
    }

    public override string GetName() {
        return name;
    }

    public override string ToString() {
        return this.name + "###" + (this.desc != null ? this.desc : "") + "###" + this.hasAnActivelink + "###" + this.key.ToString();
    }

    /** @return True if we updated the edition */
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool SetEdition(long ed, NodeClientCore node) {
        if (key.GetSuggestedEdition() >= ed) {
        	if(logMINOR) Logger.Minor(this, "Edition "+ed+" is too old, not updating "+key);
            return false;
        }
        key = key.SetSuggestedEdition(ed);
        EnableBookmark();
        return true;
    }

    public virtual USK GetUSK() {
        return USK.Create(key);
    }

	public int GetHashCode() {
		int hash = base.GetHashCode();
		hash = 31 * hash + this.key.SetSuggestedEdition(0).GetHashCode();
		hash = 31 * hash + (this.hasAnActivelink ? 1 : 0);
		hash = 31 * hash + (this.desc != null ? this.desc.GetHashCode() : 0);
		return hash;
	}

    public bool Equals(object o) {
        if (o == this) {
            return true;
        }
        if (o is BookmarkItem) {
            BookmarkItem b = (BookmarkItem) o;
            if (!base.Equals(o)) {
                return false;
            }
            if (!b.key.JEquals(key)) {
				if ("USK".JEquals(b.key.GetKeyType())) {
                    if (!b.key.SetSuggestedEdition(key.GetSuggestedEdition()).JEquals(key)) {
                        return false;
                    }
                } else {
                    return false;
                }
            }
            if (b.alerts != alerts) {
                return false;
            } // Belongs to a different node???
            if (b.hasAnActivelink != hasAnActivelink) {
                return false;
            }
			if (b.desc.JEquals(desc))
				return true;
			if (b.desc == null || desc == null)
				return false;
		if(!b.desc.JEquals(desc)) {
	                return false;
		}
            return true;
        } else {
            return false;
        }
    }

    public virtual bool HasUpdated() {
        return updated;
    }

    public virtual void ClearUpdated() {
        this.updated = false;
    }

    public virtual bool HasAnActivelink() {
        return hasAnActivelink;
    }
    
    public virtual string GetDescription() {
    	if(desc == null) return "";
		if(desc.JToLowerCase().JStartsWith("l10n:"))
			return NodeL10n.GetBase().GetString("Bookmarks.Defaults.Description."+desc.JSubstring("l10n:".Length));
        return desc;
    }
    
    public virtual string GetShortDescription() {
    	if(shortDescription == null) return "";
		if(shortDescription.JToLowerCase().JStartsWith("l10n:"))
			return NodeL10n.GetBase().GetString("Bookmarks.Defaults.ShortDescription."+shortDescription.JSubstring("l10n:".Length));
        return shortDescription;
    }
    
    public override SimpleFieldSet GetSimpleFieldSet() {
	SimpleFieldSet sfs = new SimpleFieldSet(true);
	sfs.PutSingle("Name", name);
	sfs.PutSingle("Description", desc);
	sfs.PutSingle("ShortDescription", shortDescription);
	sfs.JPut("hasAnActivelink", hasAnActivelink);
	sfs.JPut("Updated", updated);
	sfs.PutSingle("URI", key.ToString());
	return sfs;
    }
}
